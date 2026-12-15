using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AetherV2.Core.Idm;

/// <summary>
/// IDM / JDownloader style HTTP engine:
///  - probe (final URL, size, Range support, ETag, filename from Content-Disposition)
///  - N parallel HTTP/1.1 connections writing into one pre-allocated file (RandomAccess)
///  - DYNAMIC segmentation: an idle connection splits the largest remaining segment in half
///  - resume state sidecar (.aetherdl) validated with ETag / Last-Modified / length
///  - pause = connections are closed, resume = new Range requests from saved offsets
///  - throttling (429/503) auto-reduces connection count, retries with backoff + Retry-After
/// </summary>
public sealed class IdmSegmentedDownloader
{
    private sealed class Seg { public long Start, Pos, End; public bool Active; }
    public sealed class SegDto { public long Start { get; set; } public long Pos { get; set; } public long End { get; set; } }
    public sealed class StateDto
    {
        public string Url { get; set; } = "";
        public long Length { get; set; }
        public string? ETag { get; set; }
        public string? LastModified { get; set; }
        public List<SegDto> Segments { get; set; } = [];
    }
    private sealed class RetireException : Exception { }

    private const long MinSplit = 256 * 1024;
    private const int MaxRetries = 8;

    private readonly IdmRequestContext _ctx;
    private readonly string _dest;
    private readonly IdmControl _ctl;
    private readonly Action<IdmProgress>? _onProgress;
    private readonly IdmThrottle _throttle;
    private readonly object _gate = new();
    private readonly List<Seg> _segs = [];

    private string _url = "";
    private long _length;
    private long _downloaded;
    private int _alive;
    private int _allowedConn;
    private int _activeConn;
    private string _phase = "";
    private IdmProbeResult _probe = null!;

    public IdmSegmentedDownloader(IdmRequestContext ctx, string destPath, IdmControl ctl, Action<IdmProgress>? onProgress = null)
    {
        _ctx = ctx; _dest = destPath; _ctl = ctl; _onProgress = onProgress;
        _throttle = new IdmThrottle(ctl.SpeedLimitBytesPerSec);
    }

    public static string PartPath(string dest) => dest + ".aetherpart";
    public static string StatePath(string dest) => dest + ".aetherdl";
    public static void DeleteArtifacts(string dest)
    {
        try { File.Delete(PartPath(dest)); } catch { }
        try { File.Delete(StatePath(dest)); } catch { }
        try { File.Delete(StatePath(dest) + ".tmp"); } catch { }
    }

    // ------------------------------------------------------------------ probe
    public static async Task<IdmProbeResult> ProbeAsync(IdmRequestContext ctx, CancellationToken ct)
    {
        IdmProbeResult Fail(string err, HttpStatusCode st = 0) =>
            new(false, ctx.Url, -1, false, "", "", null, null, err, st);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            var (resp, finalUrl) = await IdmHttp.SendAsync(ctx, ctx.Url, 0, 0, cts.Token);
            using (resp)
            {
                var status = resp.StatusCode;
                long len = -1; bool ranges = false;
                var h = resp.Content.Headers;
                if (status == HttpStatusCode.PartialContent)
                {
                    ranges = true;
                    len = h.ContentRange?.Length ?? -1;
                }
                else if (status == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    len = h.ContentRange?.Length ?? 0; ranges = true;
                }
                else if (status == HttpStatusCode.OK)
                {
                    len = h.ContentLength ?? -1;
                    ranges = false;
                    bool claims = resp.Headers.AcceptRanges.Any(r => r.Equals("bytes", StringComparison.OrdinalIgnoreCase));
                    if (claims && len > 1)
                    {
                        // Some servers ignore "bytes=0-0" but honour other ranges: verify with bytes=1-1.
                        try
                        {
                            var (r2, _) = await IdmHttp.SendAsync(ctx, finalUrl, 1, 1, cts.Token);
                            using (r2) ranges = r2.StatusCode == HttpStatusCode.PartialContent;
                        }
                        catch { ranges = false; }
                    }
                }
                else
                {
                    return Fail($"Sunucu {(int)status} {resp.ReasonPhrase} döndürdü", status);
                }

                string? cd = h.ContentDisposition?.ToString();
                if (resp.Content.Headers.TryGetValues("Content-Disposition", out var cdv)) cd = cdv.FirstOrDefault();
                var name = IdmFileName.FromContentDisposition(cd);
                if (string.IsNullOrWhiteSpace(name)) name = IdmFileName.FromUrl(finalUrl);
                var ct0 = h.ContentType?.ToString() ?? "";
                return new IdmProbeResult(true, finalUrl, len, ranges && len > 0, name ?? "", ct0,
                    resp.Headers.ETag?.Tag, h.LastModified?.ToString("R"), "", status);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    // ------------------------------------------------------------------ run
    public async Task<string> RunAsync(IdmProbeResult probe, CancellationToken ct)
    {
        _probe = probe;
        _url = probe.FinalUrl;
        _length = probe.Length;
        var part = PartPath(_dest);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_dest))!);

        using var progCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var progTask = Task.Run(() => ProgressLoopAsync(progCts.Token));
        try
        {
            if (probe.AcceptRanges && probe.Length > 0)
                await RunSegmentedAsync(part, ct);
            else
                await RunSingleStreamAsync(part, ct);

            if (File.Exists(_dest)) File.Delete(_dest);
            File.Move(part, _dest);
            try { File.Delete(StatePath(_dest)); } catch { }
            _phase = "done";
            Report(force: true);
            return _dest;
        }
        finally
        {
            progCts.Cancel();
            try { await progTask; } catch { }
        }
    }

    private async Task RunSegmentedAsync(string part, CancellationToken ct)
    {
        bool resumed = TryLoadState(part);
        if (!resumed)
        {
            DeleteArtifacts(_dest);
            CreateInitialSegments();
            Interlocked.Exchange(ref _downloaded, 0);
        }

        using var handle = File.OpenHandle(part,
            resumed ? FileMode.Open : FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite,
            FileOptions.Asynchronous, resumed ? 0 : _length);
        if (!resumed) RandomAccess.SetLength(handle, _length);
        SaveState();

        int stalled = 0;
        Exception? lastError = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!HasRemaining()) break;

            bool pausedStop = false;
            using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var watcher = Task.Run(async () =>
            {
                try
                {
                    while (!runCts.IsCancellationRequested)
                    {
                        if (_ctl.IsPaused()) { pausedStop = true; runCts.Cancel(); return; }
                        await Task.Delay(120, runCts.Token);
                    }
                }
                catch (OperationCanceledException) { }
            });

            long before = Interlocked.Read(ref _downloaded);
            int workers = Math.Clamp(_ctl.MaxConnections(), 1, 32);
            _allowedConn = workers;
            _phase = "download";
            var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(() => WorkerAsync(handle, runCts.Token))).ToArray();
            foreach (var t in tasks)
            {
                try { await t; }
                catch (OperationCanceledException) { }
                catch (Exception ex) { lastError = ex; }
            }
            runCts.Cancel();
            await watcher;
            ReleaseAllActive();
            SaveState();

            ct.ThrowIfCancellationRequested();
            if (pausedStop)
            {
                _phase = "paused";
                Report(force: true);
                await _ctl.WaitResumeAsync(ct);
                stalled = 0;
                continue;
            }
            if (HasRemaining())
            {
                if (Interlocked.Read(ref _downloaded) == before)
                {
                    if (++stalled >= 3) throw lastError ?? new IOException("İndirme ilerlemedi (sunucu bağlantıları reddediyor).");
                    await Task.Delay(1000 * stalled, ct);
                }
                else stalled = 0;
            }
        }

        if (RandomAccess.GetLength(handle) != _length)
            throw new IOException("Dosya boyutu sunucudaki boyutla eşleşmiyor.");
    }

    // ------------------------------------------------------------------ segments
    private void CreateInitialSegments()
    {
        _segs.Clear();
        int maxConn = Math.Clamp(_ctl.MaxConnections(), 1, 32);
        int n = (int)Math.Clamp(Math.Min(maxConn, _length / (1L << 20)), 1, 32);
        long size = _length / n;
        for (int i = 0; i < n; i++)
        {
            long s = i * size;
            long e = i == n - 1 ? _length - 1 : s + size - 1;
            _segs.Add(new Seg { Start = s, Pos = s, End = e });
        }
    }

    private bool HasRemaining() { lock (_gate) return _segs.Any(s => s.Pos <= s.End); }
    private void ReleaseAllActive() { lock (_gate) foreach (var s in _segs) s.Active = false; }

    private Seg? AcquireSegment()
    {
        lock (_gate)
        {
            foreach (var s in _segs)
                if (!s.Active && s.Pos <= s.End) { s.Active = true; return s; }

            // IDM rule: split the largest remaining segment in half.
            Seg? best = null; long bestRem = 0;
            foreach (var s in _segs)
            {
                if (!s.Active) continue;
                long rem = s.End - s.Pos + 1;
                if (rem >= 2 * MinSplit && rem > bestRem) { best = s; bestRem = rem; }
            }
            if (best == null) return null;
            long splitAt = best.Pos + bestRem / 2;
            var ns = new Seg { Start = splitAt, Pos = splitAt, End = best.End, Active = true };
            best.End = splitAt - 1;
            _segs.Add(ns);
            return ns;
        }
    }

    private void ReleaseSegment(Seg s) { lock (_gate) s.Active = false; }

    private bool ReduceConnections()
    {
        lock (_gate)
        {
            if (_allowedConn > 1) _allowedConn--;
            return _alive > _allowedConn;
        }
    }

    private async Task WorkerAsync(SafeFileHandle handle, CancellationToken ct)
    {
        Interlocked.Increment(ref _alive);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                lock (_gate) { if (_alive > _allowedConn) return; }
                var seg = AcquireSegment();
                if (seg == null) return;
                Interlocked.Increment(ref _activeConn);
                try { await RunSegmentAsync(seg, handle, ct); }
                catch (RetireException) { return; }
                finally { Interlocked.Decrement(ref _activeConn); ReleaseSegment(seg); }
            }
        }
        finally { Interlocked.Decrement(ref _alive); }
    }

    private static bool IsRetryable(Exception ex) => ex switch
    {
        HttpRequestException h when h.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
            or HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.UnavailableForLegalReasons => false,
        HttpRequestException => true,
        IOException => true,
        OperationCanceledException => true, // idle read timeout
        TimeoutException => true,
        _ => false
    };

    private static TimeSpan Backoff(int attempt, TimeSpan? retryAfter)
    {
        var d = TimeSpan.FromMilliseconds(Math.Min(30000, 400 * Math.Pow(2, attempt - 1)) + Random.Shared.Next(0, 250));
        if (retryAfter.HasValue && retryAfter.Value > d) d = retryAfter.Value > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : retryAfter.Value;
        return d;
    }

    private async Task RunSegmentAsync(Seg seg, SafeFileHandle handle, CancellationToken ct)
    {
        int attempt = 0;
        var buf = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                long from, to;
                lock (_gate) { from = seg.Pos; to = seg.End; }
                if (from > to) return;

                bool gotBytes = false;
                TimeSpan? retryAfter = null;
                try
                {
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    readCts.CancelAfter(TimeSpan.FromSeconds(30));
                    var (resp, _) = await IdmHttp.SendAsync(_ctx, _url, from, to, readCts.Token);
                    using (resp)
                    {
                        if (resp.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                        {
                            var ra = resp.Headers.RetryAfter;
                            retryAfter = ra?.Delta ?? (ra?.Date.HasValue == true ? ra.Date!.Value - DateTimeOffset.UtcNow : null);
                            if (ReduceConnections()) throw new RetireException();
                            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                        }
                        bool whole = resp.StatusCode == HttpStatusCode.OK && from == 0;
                        if (resp.StatusCode != HttpStatusCode.PartialContent && !whole)
                            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                        if (resp.StatusCode == HttpStatusCode.PartialContent &&
                            resp.Content.Headers.ContentRange?.From is long cf && cf != from)
                            throw new IOException("Sunucu yanlış byte aralığı döndürdü.");

                        await using var stream = await resp.Content.ReadAsStreamAsync(readCts.Token);
                        while (true)
                        {
                            readCts.CancelAfter(TimeSpan.FromSeconds(30));
                            int n = await stream.ReadAsync(buf.AsMemory(0, buf.Length), readCts.Token);
                            if (n <= 0) break;

                            long wpos; int w;
                            lock (_gate)
                            {
                                long rem = seg.End - seg.Pos + 1;
                                if (rem <= 0) { w = 0; wpos = 0; }
                                else { w = (int)Math.Min(n, rem); wpos = seg.Pos; seg.Pos += w; }
                            }
                            if (w <= 0) return; // the tail of this range was taken over by another connection
                            // Writes are never cancelled: Pos was already advanced, so a cancelled write would leave a hole.
                            await RandomAccess.WriteAsync(handle, buf.AsMemory(0, w), wpos, CancellationToken.None);
                            Interlocked.Add(ref _downloaded, w);
                            gotBytes = true;
                            await _throttle.WaitAsync(w, ct);
                            if (w < n) return;
                        }
                        lock (_gate) { if (seg.Pos > seg.End) return; }
                        throw new IOException("Bağlantı beklenmedik şekilde kapandı.");
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (RetireException) { throw; }
                catch (Exception ex) when (IsRetryable(ex))
                {
                    if (gotBytes) attempt = 0;
                    if (++attempt > MaxRetries) throw;
                    await Task.Delay(Backoff(attempt, retryAfter), ct);
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    // ------------------------------------------------------------------ single stream (no Range support / unknown size)
    private async Task RunSingleStreamAsync(string part, CancellationToken ct)
    {
        DeleteArtifacts(_dest);
        Interlocked.Exchange(ref _downloaded, 0);
        int attempt = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_ctl.IsPaused()) { _phase = "paused"; Report(force: true); await _ctl.WaitResumeAsync(ct); }
            Interlocked.Exchange(ref _downloaded, 0);
            _phase = "download";
            Interlocked.Exchange(ref _activeConn, 1);
            try
            {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(TimeSpan.FromSeconds(30));
                var (resp, _) = await IdmHttp.SendAsync(_ctx, _url, null, null, readCts.Token);
                using (resp)
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                    await using var stream = await resp.Content.ReadAsStreamAsync(readCts.Token);
                    await using var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, true);
                    var buf = ArrayPool<byte>.Shared.Rent(128 * 1024);
                    try
                    {
                        while (true)
                        {
                            readCts.CancelAfter(TimeSpan.FromSeconds(30));
                            int n = await stream.ReadAsync(buf.AsMemory(0, buf.Length), readCts.Token);
                            if (n <= 0) break;
                            await fs.WriteAsync(buf.AsMemory(0, n), CancellationToken.None);
                            Interlocked.Add(ref _downloaded, n);
                            await _throttle.WaitAsync(n, ct);
                            if (_ctl.IsPaused())
                            {
                                // A plain stream cannot be resumed: keep it simple, restart after un-pausing.
                                throw new IOException("__paused__");
                            }
                        }
                    }
                    finally { ArrayPool<byte>.Shared.Return(buf); }
                }
                Interlocked.Exchange(ref _activeConn, 0);
                if (_length > 0 && new FileInfo(part).Length != _length)
                    throw new IOException("İndirilen boyut beklenenden farklı.");
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (IOException io) when (io.Message == "__paused__") { continue; }
            catch (Exception ex) when (IsRetryable(ex))
            {
                if (++attempt > 3) throw;
                await Task.Delay(Backoff(attempt, null), ct);
            }
        }
    }

    // ------------------------------------------------------------------ state / progress
    private bool TryLoadState(string part)
    {
        try
        {
            var sp = StatePath(_dest);
            if (!File.Exists(part) || !File.Exists(sp)) return false;
            var st = JsonSerializer.Deserialize<StateDto>(File.ReadAllText(sp));
            if (st == null || st.Length != _length || st.Segments.Count == 0) return false;
            if (!string.IsNullOrEmpty(st.ETag) && !string.IsNullOrEmpty(_probe.ETag) && st.ETag != _probe.ETag) return false;
            if (!string.IsNullOrEmpty(st.LastModified) && !string.IsNullOrEmpty(_probe.LastModified) && st.LastModified != _probe.LastModified) return false;
            if (new FileInfo(part).Length != _length) return false;
            long done = 0;
            foreach (var s in st.Segments)
            {
                if (s.Start < 0 || s.End >= _length || s.Pos < s.Start || s.Pos > s.End + 1) return false;
                done += s.Pos - s.Start;
            }
            _segs.Clear();
            foreach (var s in st.Segments) _segs.Add(new Seg { Start = s.Start, Pos = s.Pos, End = s.End });
            Interlocked.Exchange(ref _downloaded, done);
            return true;
        }
        catch { return false; }
    }

    private void SaveState()
    {
        try
        {
            var st = new StateDto { Url = _url, Length = _length, ETag = _probe.ETag, LastModified = _probe.LastModified };
            lock (_gate)
            {
                if (_segs.Count == 0) return;
                foreach (var s in _segs) st.Segments.Add(new SegDto { Start = s.Start, Pos = s.Pos, End = s.End });
            }
            var sp = StatePath(_dest);
            File.WriteAllText(sp + ".tmp", JsonSerializer.Serialize(st));
            File.Move(sp + ".tmp", sp, overwrite: true);
        }
        catch { }
    }

    private double _bps;
    private long _repTick, _repBytes;
    private void Report(bool force = false)
    {
        long now = Environment.TickCount64;
        long cur = Interlocked.Read(ref _downloaded);
        if (_repTick == 0) { _repTick = now; _repBytes = cur; }
        long dt = now - _repTick;
        if (!force && dt < 250) return;
        if (dt > 0)
        {
            double inst = Math.Max(0, cur - _repBytes) * 1000.0 / dt;
            _bps = _bps <= 0 ? inst : _bps * 0.6 + inst * 0.4;
            if (_phase == "paused") _bps = 0;
            _repTick = now; _repBytes = cur;
        }
        double frac = _length > 0 ? Math.Clamp((double)cur / _length, 0, 1) : -1;
        _onProgress?.Invoke(new IdmProgress(cur, _length, frac, _bps, Math.Max(0, Volatile.Read(ref _activeConn)), _phase));
    }

    private async Task ProgressLoopAsync(CancellationToken ct)
    {
        long lastSave = Environment.TickCount64;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(250, ct);
                Report();
                if (_length > 0 && Environment.TickCount64 - lastSave > 1000)
                {
                    SaveState();
                    lastSave = Environment.TickCount64;
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
