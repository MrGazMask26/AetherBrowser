using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AetherV2.Core.Idm;

public sealed record HlsVariant(string Url, int Width, int Height, long Bandwidth, string? AudioGroup, string Codecs)
{
    public string Label
    {
        get
        {
            var bw = Bandwidth >= 1_000_000 ? $"{Bandwidth / 1_000_000.0:0.0} Mbps" : (Bandwidth >= 1000 ? $"{Bandwidth / 1000} Kbps" : "");
            if (Height > 0) return string.IsNullOrEmpty(bw) ? $"{Height}p" : $"{Height}p ({bw})";
            return string.IsNullOrEmpty(bw) ? "HLS Akışı" : $"HLS ({bw})";
        }
    }
}
public sealed record HlsRendition(string Type, string GroupId, string Name, string? Uri, bool IsDefault, string Language);
public sealed class HlsMaster
{
    public List<HlsVariant> Variants { get; } = [];
    public List<HlsRendition> Renditions { get; } = [];
}
public sealed record HlsKey(string Method, string? Uri, byte[]? Iv);
public sealed record HlsSegment(int Index, long Sequence, string Url, double Duration, long ByteStart, long ByteLen, HlsKey? Key);
public sealed class HlsMedia
{
    public List<HlsSegment> Segments { get; } = [];
    public string? MapUrl { get; set; }
    public long MapByteStart { get; set; } = -1;
    public long MapByteLen { get; set; } = -1;
    public bool EndList { get; set; }
    public double TotalDuration => Segments.Sum(s => s.Duration);
}
public sealed record IdmHlsResult(string Path, string? Warning, int AudioCount = 0, int SubtitleCount = 0, bool SubsEmbedded = false);

/// <summary>
/// Native HLS engine (what IDM / JDownloader do internally):
/// master playlist -> pick variant -> media playlist -> N parallel segment downloads (AES-128 decrypt, retry, resume
/// through per-segment temp files) -> ordered concat -> separate audio rendition muxed with ffmpeg -c copy.
/// </summary>
public sealed class IdmHlsDownloader
{
    private static readonly Regex AttrRe = new("(?<k>[A-Z0-9\\-]+)=(?<v>\"[^\"]*\"|[^,]*)", RegexOptions.Compiled);

    public sealed record Options(int TargetHeight, bool OutputMp4, string? FfmpegPath, int Workers);

    private readonly IdmRequestContext _ctx;
    private readonly string _destBase; // path WITHOUT extension
    private readonly Options _opt;
    private readonly IdmControl _ctl;
    private readonly Action<IdmProgress>? _onProgress;
    private readonly IdmThrottle _throttle;
    private readonly Dictionary<string, byte[]> _keyCache = new();
    private readonly object _keyLock = new();

    private long _bytes;
    private int _segDone, _segTotal, _active;
    private volatile bool _useBrowserFetch;
    private string _phase = "";
    private double _bps;
    private long _repTick, _repBytes;

    public IdmHlsDownloader(IdmRequestContext ctx, string destBasePathNoExt, Options opt, IdmControl ctl, Action<IdmProgress>? onProgress = null)
    {
        _ctx = ctx; _destBase = destBasePathNoExt; _opt = opt; _ctl = ctl; _onProgress = onProgress;
        _throttle = new IdmThrottle(ctl.SpeedLimitBytesPerSec);
    }

    public static string TempDir(string destBaseNoExt) => destBaseNoExt + ".aetherhls";
    public static void DeleteArtifacts(string destBaseNoExt)
    {
        try { if (Directory.Exists(TempDir(destBaseNoExt))) Directory.Delete(TempDir(destBaseNoExt), true); } catch { }
    }

    // ------------------------------------------------------------------ parsing
    public static bool LooksLikeHls(string url) =>
        url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> ParseAttrs(string s)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AttrRe.Matches(s))
            d[m.Groups["k"].Value] = m.Groups["v"].Value.Trim().Trim('"');
        return d;
    }

    private static string Resolve(string baseUrl, string rel) =>
        Uri.TryCreate(new Uri(baseUrl), rel, out var u) ? u.AbsoluteUri : rel;

    public static HlsMaster ParseMaster(string text, string baseUrl)
    {
        var m = new HlsMaster();
        var lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.OrdinalIgnoreCase))
            {
                var a = ParseAttrs(line[18..]);
                string? uri = null;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    var n = lines[j].Trim();
                    if (n.Length == 0 || n.StartsWith('#')) continue;
                    uri = n; break;
                }
                if (uri == null) continue;
                int w = 0, h = 0;
                if (a.TryGetValue("RESOLUTION", out var res))
                {
                    var p = res.Split('x', 'X');
                    if (p.Length == 2) { int.TryParse(p[0], out w); int.TryParse(p[1], out h); }
                }
                long bw = 0;
                if (a.TryGetValue("AVERAGE-BANDWIDTH", out var ab)) long.TryParse(ab, out bw);
                if (bw == 0 && a.TryGetValue("BANDWIDTH", out var b)) long.TryParse(b, out bw);
                a.TryGetValue("AUDIO", out var ag);
                a.TryGetValue("CODECS", out var codecs);
                m.Variants.Add(new HlsVariant(Resolve(baseUrl, uri), w, h, bw, ag, codecs ?? ""));
            }
            else if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase))
            {
                var a = ParseAttrs(line[13..]);
                a.TryGetValue("TYPE", out var type);
                a.TryGetValue("GROUP-ID", out var gid);
                a.TryGetValue("NAME", out var name);
                a.TryGetValue("URI", out var uri);
                a.TryGetValue("LANGUAGE", out var lang);
                bool def = a.TryGetValue("DEFAULT", out var d) && d.Equals("YES", StringComparison.OrdinalIgnoreCase);
                m.Renditions.Add(new HlsRendition(type ?? "", gid ?? "", name ?? "", uri == null ? null : Resolve(baseUrl, uri), def, lang ?? ""));
            }
        }
        return m;
    }

    public static HlsMedia ParseMedia(string text, string baseUrl)
    {
        var media = new HlsMedia();
        long seq = 0;
        HlsKey? key = null;
        double dur = 0;
        long brLen = -1, brStart = -1, lastEnd = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.OrdinalIgnoreCase))
                    long.TryParse(line[22..].Trim(), out seq);
                else if (line.StartsWith("#EXT-X-KEY:", StringComparison.OrdinalIgnoreCase))
                {
                    var a = ParseAttrs(line[11..]);
                    a.TryGetValue("METHOD", out var method);
                    method ??= "NONE";
                    if (method.Equals("NONE", StringComparison.OrdinalIgnoreCase)) key = null;
                    else
                    {
                        a.TryGetValue("URI", out var ku);
                        byte[]? iv = null;
                        if (a.TryGetValue("IV", out var ivs) && ivs.Length > 2)
                        {
                            var hex = ivs.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? ivs[2..] : ivs;
                            hex = hex.PadLeft(32, '0');
                            try { iv = Convert.FromHexString(hex); } catch { }
                        }
                        key = new HlsKey(method.ToUpperInvariant(), ku == null ? null : Resolve(baseUrl, ku), iv);
                    }
                }
                else if (line.StartsWith("#EXT-X-MAP:", StringComparison.OrdinalIgnoreCase))
                {
                    var a = ParseAttrs(line[11..]);
                    if (a.TryGetValue("URI", out var mu)) media.MapUrl = Resolve(baseUrl, mu);
                    if (a.TryGetValue("BYTERANGE", out var br))
                    {
                        var p = br.Split('@');
                        if (long.TryParse(p[0], out var l)) { media.MapByteLen = l; media.MapByteStart = p.Length > 1 && long.TryParse(p[1], out var o) ? o : 0; }
                    }
                }
                else if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
                {
                    var d = line[8..].Split(',')[0];
                    double.TryParse(d, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dur);
                }
                else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.OrdinalIgnoreCase))
                {
                    var p = line[17..].Trim().Split('@');
                    if (long.TryParse(p[0], out var l))
                    {
                        brLen = l;
                        brStart = p.Length > 1 && long.TryParse(p[1], out var o) ? o : lastEnd;
                        lastEnd = brStart + brLen;
                    }
                }
                else if (line.StartsWith("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase)) media.EndList = true;
                continue;
            }
            int idx = media.Segments.Count;
            media.Segments.Add(new HlsSegment(idx, seq + idx, Resolve(baseUrl, line), dur, brStart, brLen, key));
            dur = 0; brLen = -1; brStart = -1;
        }
        return media;
    }

    public static HlsVariant? PickVariant(HlsMaster master, int targetHeight)
    {
        var v = master.Variants;
        if (v.Count == 0) return null;
        bool anyHeight = v.Any(x => x.Height > 0);
        if (!anyHeight) return v.OrderByDescending(x => x.Bandwidth).First();
        var withVideo = v.Where(x => x.Height > 0).ToList();
        if (targetHeight > 0)
        {
            var under = withVideo.Where(x => x.Height <= targetHeight).OrderByDescending(x => x.Height).ThenByDescending(x => x.Bandwidth).FirstOrDefault();
            return under ?? withVideo.OrderBy(x => x.Height).ThenByDescending(x => x.Bandwidth).First();
        }
        return withVideo.OrderByDescending(x => x.Height).ThenByDescending(x => x.Bandwidth).First();
    }

    private static async Task<string> ReadDecompressedStringAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var raw = await resp.Content.ReadAsByteArrayAsync(ct);
        if (raw.Length == 0) return "";

        var enc = string.Join(",", resp.Content.Headers.ContentEncoding).ToLowerInvariant();
        byte[] data = raw;
        try
        {
            if (enc.Contains("gzip") || (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B))
            {
                using var ms = new MemoryStream(raw);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await gz.CopyToAsync(outMs, ct);
                data = outMs.ToArray();
            }
            else if (enc.Contains("br"))
            {
                using var ms = new MemoryStream(raw);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await br.CopyToAsync(outMs, ct);
                data = outMs.ToArray();
            }
            else if (enc.Contains("deflate"))
            {
                using var ms = new MemoryStream(raw);
                using var df = new DeflateStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                await df.CopyToAsync(outMs, ct);
                data = outMs.ToArray();
            }
        }
        catch { data = raw; }

        return Encoding.UTF8.GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
    }

    public static async Task<string> FetchTextAsync(IdmRequestContext ctx, string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        var (resp, _) = await IdmHttp.SendAsync(ctx, url, null, null, cts.Token, HttpCompletionOption.ResponseContentRead);
        using (resp)
        {
            resp.EnsureSuccessStatusCode();
            return await ReadDecompressedStringAsync(resp, cts.Token);
        }
    }

    public static async Task<(HlsMaster? Master, HlsMedia? Media, string FinalUrl)> LoadPlaylistAsync(IdmRequestContext ctx, string url, CancellationToken ct, bool allowDecryptedFallback = true, bool preferMaster = true)
    {
        // 0. Use exact playlist already captured by WebView2 if available (bypasses single-use tokens & Cloudflare!)
        if (ctx.CachedPlaylists.TryGetValue(url, out var cachedText) && !string.IsNullOrWhiteSpace(cachedText))
        {
            int cIdx = cachedText.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase);
            if (cIdx >= 0 && cIdx <= 256)
            {
                var cleanCached = cIdx > 0 ? cachedText[cIdx..] : cachedText;
                if (cleanCached.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase))
                    return (ParseMaster(cleanCached, url), null, url);
                return (null, ParseMedia(cleanCached, url), url);
            }
        }

        async Task<(string Text, string FinalUrl)> TryFetch(IdmRequestContext reqCtx)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            var (resp, fu) = await IdmHttp.SendAsync(reqCtx, url, null, null, cts.Token, HttpCompletionOption.ResponseContentRead);
            using (resp)
            {
                resp.EnsureSuccessStatusCode();
                return (await ReadDecompressedStringAsync(resp, cts.Token), fu);
            }
        }

        string text = "";
        string finalUrl = url;
        try
        {
            (text, finalUrl) = await TryFetch(ctx);
        }
        catch when (!string.IsNullOrWhiteSpace(ctx.Referer))
        {
            try
            {
                var noRef = ctx.Clone(url);
                noRef.Referer = "";
                (text, finalUrl) = await TryFetch(noRef);
            }
            catch { }
        }
        catch { }

        int m3uIdx = text.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase);
        if ((m3uIdx < 0 || m3uIdx > 256) && !string.IsNullOrWhiteSpace(ctx.Referer))
        {
            try
            {
                var noRef = ctx.Clone(url);
                noRef.Referer = "";
                var retry = await TryFetch(noRef);
                int retryIdx = retry.Text.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase);
                if (retryIdx >= 0 && retryIdx <= 256)
                {
                    text = retry.Text;
                    finalUrl = retry.FinalUrl;
                    m3uIdx = retryIdx;
                }
            }
            catch { }
        }

        // Fallback: fetch directly through WebView2 Chromium engine (real Chrome TLS + cookies + zstd/br)
        if ((m3uIdx < 0 || m3uIdx > 256) && ctx.BrowserFetchAsync != null)
        {
            try
            {
                var bytes = await ctx.BrowserFetchAsync(url, ct);
                if (bytes != null && bytes.Length > 0)
                {
                    var bText = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                    int bIdx = bText.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase);
                    if (bIdx >= 0 && bIdx <= 256)
                    {
                        text = bText;
                        finalUrl = url;
                        m3uIdx = bIdx;
                    }
                }
            }
            catch { }
        }

        // Fallback 2: use JS-decrypted HLS playlist captured live from the page/iframe player!
        // (Handles sites that serve Base64/AES-obfuscated master.m3u8 and decrypt it inside HLS.js/JWPlayer)
        if (allowDecryptedFallback && (m3uIdx < 0 || m3uIdx > 256))
        {
            string? decText = null;
            if (preferMaster && ctx.CachedPlaylists.TryGetValue("__decrypted_master__", out var dms) && !string.IsNullOrWhiteSpace(dms))
                decText = dms;
            else if (ctx.CachedPlaylists.TryGetValue("__decrypted_media__", out var dm) && !string.IsNullOrWhiteSpace(dm))
                decText = dm;
            else if (!preferMaster && ctx.CachedPlaylists.TryGetValue("__decrypted_master__", out var dms2) && !string.IsNullOrWhiteSpace(dms2))
                decText = dms2;
            else
            {
                foreach (var kv in ctx.CachedPlaylists)
                {
                    if (kv.Key.StartsWith("__", StringComparison.Ordinal)) continue;
                    if (!string.IsNullOrWhiteSpace(kv.Value) && kv.Value.Contains("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                    {
                        decText = kv.Value;
                        break;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(decText))
            {
                int dIdx = decText.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase);
                if (dIdx >= 0 && dIdx <= 256)
                {
                    text = decText;
                    m3uIdx = dIdx;
                    finalUrl = url;
                    if (ctx.CachedPlaylists.TryGetValue("__decrypted_base__", out var db) &&
                        Uri.TryCreate(db, UriKind.Absolute, out _))
                    {
                        // Prefer url as base unless url is missing; Resolve() handles full http(s) URLs directly
                        if (!Uri.TryCreate(finalUrl, UriKind.Absolute, out _)) finalUrl = db;
                    }
                }
            }
        }

        if (m3uIdx < 0 || m3uIdx > 256)
        {
            var preview = text.Length == 0 ? "boş/403" : text[..Math.Min(60, text.Length)].Replace("\r", "").Replace("\n", " ");
            throw new IdmNotSupportedException($"Bu adres geçerli bir HLS (.m3u8) listesi değil (yanıt: {preview}).");
        }
        if (m3uIdx > 0) text = text[m3uIdx..];
        if (text.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase))
            return (ParseMaster(text, finalUrl), null, finalUrl);
        return (null, ParseMedia(text, finalUrl), finalUrl);
    }

    // ------------------------------------------------------------------ run
    private sealed record AudioTrackDownload(HlsRendition Rendition, HlsMedia Media, string FilePath, bool IsFmp4, string IsoLang, string Title);

    private HlsMaster? TryRecoverCachedMaster(string fallbackBaseUrl)
    {
        if (_ctx.CachedPlaylists == null || _ctx.CachedPlaylists.Count == 0) return null;
        string baseUrl = _ctx.CachedPlaylists.TryGetValue("__decrypted_base__", out var b) && !string.IsNullOrWhiteSpace(b)
            ? b : fallbackBaseUrl;
        if (_ctx.CachedPlaylists.TryGetValue("__decrypted_master__", out var dm) && !string.IsNullOrWhiteSpace(dm))
        {
            var m = ParseMaster(dm, baseUrl);
            if (m != null && (m.Renditions.Count > 0 || m.Variants.Count > 0)) return m;
        }
        foreach (var kv in _ctx.CachedPlaylists)
        {
            if (kv.Key.StartsWith("__", StringComparison.Ordinal)) continue;
            if (string.IsNullOrWhiteSpace(kv.Value)) continue;
            if (kv.Value.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase) ||
                kv.Value.Contains("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase))
            {
                var m = ParseMaster(kv.Value, kv.Key.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? kv.Key : baseUrl);
                if (m != null && (m.Renditions.Count > 0 || m.Variants.Count > 0)) return m;
            }
        }
        return null;
    }

    public async Task<IdmHlsResult> RunAsync(CancellationToken ct)
    {
        _phase = "playlist";
        Report(true);
        var (master, media0, finalUrl) = await LoadPlaylistAsync(_ctx, _ctx.Url, ct);

        // If user clicked a sub-playlist URL, recover cached master playlist so ALL AUDIO & SUBTITLES renditions are still discovered!
        var effectiveMaster = master ?? TryRecoverCachedMaster(finalUrl);

        string videoUrl = finalUrl;
        var audioRenditions = new List<HlsRendition>();
        HlsMedia? videoMedia = media0;
        string? preferredAudioGroup = null;

        if (master != null)
        {
            var v = PickVariant(master, _opt.TargetHeight) ?? throw new IdmNotSupportedException("HLS listesinde oynatılabilir kalite bulunamadı.");
            videoUrl = v.Url;
            preferredAudioGroup = v.AudioGroup;
            var (_, vm, vfinal) = await LoadPlaylistAsync(_ctx, videoUrl, ct, allowDecryptedFallback: true, preferMaster: false);
            videoMedia = vm ?? throw new IdmNotSupportedException("İç içe master listesi desteklenmiyor.");
            videoUrl = vfinal;
        }

        // Collect ALL distinct AUDIO renditions (Turkish/English/Japanese/Dub/Original — never drop extra audio tracks!)
        if (effectiveMaster != null)
        {
            var allAuds = effectiveMaster.Renditions
                .Where(r => r.Type.Equals("AUDIO", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(r.Uri))
                .ToList();

            var seenAudUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var orderedAuds = allAuds
                .OrderByDescending(r => !string.IsNullOrEmpty(preferredAudioGroup) && r.GroupId == preferredAudioGroup)
                .ThenByDescending(r => r.IsDefault)
                .ThenBy(r =>
                {
                    var l = IdmSubtitleHelper.NormalizeShortLang(!string.IsNullOrWhiteSpace(r.Language) ? r.Language : IdmSubtitleHelper.InferLangFromText(r.Name + " " + r.Uri));
                    return l switch { "tr" => 0, "en" => 1, "ja" => 2, _ => 10 };
                })
                .ToList();

            foreach (var r in orderedAuds)
            {
                if (!string.IsNullOrEmpty(r.Uri) && seenAudUris.Add(r.Uri) && audioRenditions.Count < 12)
                    audioRenditions.Add(r);
            }
        }

        if (videoMedia == null || videoMedia.Segments.Count == 0)
            throw new IdmNotSupportedException("HLS listesinde segment yok.");
        if (!videoMedia.EndList)
            throw new IdmNotSupportedException("Canlı yayın (ENDLIST yok) — canlı kayıt motoru kullanılacak.");

        // Load ALL distinct audio track playlists
        var audioMedias = new List<(HlsRendition Rendition, HlsMedia Media)>();
        var seenFirstAudioSeg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var audRend in audioRenditions)
        {
            try
            {
                if (string.IsNullOrEmpty(audRend.Uri)) continue;
                var (_, am, _) = await LoadPlaylistAsync(_ctx, audRend.Uri, ct, allowDecryptedFallback: false);
                if (am == null || !am.EndList || am.Segments.Count == 0) continue;
                // Guard against duplicate track pointing to the exact same segments as video or another audio track
                if (videoMedia.Segments.Count > 0 &&
                    string.Equals(am.Segments[0].Url, videoMedia.Segments[0].Url, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!seenFirstAudioSeg.Add(am.Segments[0].Url)) continue;
                audioMedias.Add((audRend, am));
            }
            catch { /* Continue loading remaining audio tracks if one rendition fails */ }
        }

        if (videoMedia.Segments.Any(s => s.Key != null && s.Key.Method != "AES-128"))
            throw new IdmNotSupportedException("Bu akış SAMPLE-AES/DRM ile şifreli.");
        foreach (var (_, am) in audioMedias)
            if (am.Segments.Any(s => s.Key != null && s.Key.Method != "AES-128"))
                throw new IdmNotSupportedException("Bu ses akışı SAMPLE-AES/DRM ile şifreli.");

        var tmp = TempDir(_destBase);
        Directory.CreateDirectory(tmp);
        _segTotal = videoMedia.Segments.Count + audioMedias.Sum(x => x.Media.Segments.Count);
        _segDone = 0; _bytes = 0;

        _phase = "download";
        bool fmp4 = videoMedia.MapUrl != null || LooksFmp4(videoMedia.Segments[0].Url);
        var vFile = Path.Combine(tmp, "video" + (fmp4 ? ".mp4" : ".ts"));
        await DownloadTrackAsync(videoMedia, Path.Combine(tmp, "v"), vFile, ct);

        var downloadedAudios = new List<AudioTrackDownload>();
        for (int ai = 0; ai < audioMedias.Count; ai++)
        {
            var (rend, am) = audioMedias[ai];
            bool aFmp4 = am.MapUrl != null || LooksFmp4(am.Segments[0].Url);
            var aPath = Path.Combine(tmp, $"audio_{ai}" + (aFmp4 ? ".m4a" : ".ts"));
            try
            {
                await DownloadTrackAsync(am, Path.Combine(tmp, $"a_{ai}"), aPath, ct);
                if (File.Exists(aPath) && new FileInfo(aPath).Length > 0)
                {
                    var shortLang = IdmSubtitleHelper.NormalizeShortLang(rend.Language);
                    if (string.IsNullOrEmpty(shortLang)) shortLang = IdmSubtitleHelper.InferLangFromText(rend.Name + " " + rend.Uri);
                    var iso = IdmSubtitleHelper.ToIso639_2(shortLang);
                    var lbl = !string.IsNullOrWhiteSpace(rend.Name) ? IdmSubtitleHelper.CleanMeta(rend.Name)
                        : (!string.IsNullOrEmpty(shortLang) ? IdmSubtitleHelper.LangDisplayName(shortLang) : $"Ses {ai + 1}");
                    downloadedAudios.Add(new AudioTrackDownload(rend, am, aPath, aFmp4, iso, lbl));
                }
            }
            catch { /* Keep other downloaded audio tracks even if one fails */ }
        }

        // Download ALL HLS SUBTITLES renditions (from master or recovered cached master) & ALL page/iframe captured subtitles
        List<DownloadedSubtitle> subtitles = [];
        try
        {
            subtitles = await IdmSubtitleHelper.DownloadSubtitlesAsync(_ctx, effectiveMaster, Path.Combine(tmp, "subs"), ct);
        }
        catch { subtitles = []; }

        // ------------------------------------------------------------ finalize
        _phase = "mux";
        Report(true);
        string? warning = null;
        string ffmpeg = _opt.FfmpegPath ?? "";
        bool haveFfmpeg = ffmpeg.Length > 0 && File.Exists(ffmpeg);
        string finalPath;
        bool subsEmbedded = false;
        bool hasAssSubs = subtitles.Any(s => s.IsAss);
        long vFileSize = File.Exists(vFile) ? new FileInfo(vFile).Length : 0;
        long minValidBytes = vFileSize > 256 * 1024 ? Math.Max(128 * 1024, (long)(vFileSize * 0.45)) : 1;
        bool IsValidMux(string p) => File.Exists(p) && new FileInfo(p).Length >= minValidBytes;

        if (downloadedAudios.Count > 0)
        {
            if (haveFfmpeg)
            {
                string lastErr = "";
                bool ok = false;
                bool allAudioFmp4 = downloadedAudios.All(a => a.IsFmp4);
                var bsf = allAudioFmp4 ? "" : " -bsf:a aac_adtstoasc";

                // Build inputs, maps & metadata for ALL downloaded audio tracks (input indices 1..N)
                var audInputsSb = new StringBuilder();
                var audMapsSb = new StringBuilder();
                var audMetaSb = new StringBuilder();
                for (int i = 0; i < downloadedAudios.Count; i++)
                {
                    var a = downloadedAudios[i];
                    audInputsSb.Append($" -i \"{a.FilePath}\"");
                    audMapsSb.Append($" -map {i + 1}:a:0?");
                    audMetaSb.Append($" -metadata:s:a:{i} language={a.IsoLang}");
                    if (!string.IsNullOrWhiteSpace(a.Title))
                        audMetaSb.Append($" -metadata:s:a:{i} title=\"{a.Title}\"");
                    audMetaSb.Append(i == 0 ? " -disposition:a:0 default" : $" -disposition:a:{i} 0");
                }
                string audInputs = audInputsSb.ToString();
                string audMaps = audMapsSb.ToString();
                string audMeta = audMetaSb.ToString();
                int subFirstIdx = 1 + downloadedAudios.Count;

                // Attempt 0: Single self-contained file with Video + ALL Audio Tracks + ALL Subtitles!
                // When .ass/.ssa fansub tracks exist, prefer .mkv (-c:s copy) to preserve full styling & guarantee 100% mux success.
                if (subtitles.Count > 0 && hasAssSubs)
                {
                    finalPath = UniqueOut(".mkv");
                    var (subInMkv, subMapMkv) = IdmSubtitleHelper.BuildFfmpegSubArgs(subtitles, firstInputIdx: subFirstIdx, isMkv: true);
                    var argsMkv = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs}{subInMkv} -map 0:v:0{audMaps} -c:v copy -c:a copy{audMeta}{subMapMkv} \"{finalPath}\"";
                    (ok, lastErr) = await RunFfmpegAsync(ffmpeg, argsMkv, ct);
                    if (ok && IsValidMux(finalPath))
                        subsEmbedded = true;
                    else
                        ok = false;
                }
                else
                {
                    finalPath = UniqueOut(".mp4");
                    if (subtitles.Count > 0)
                    {
                        var (subIn, subMap) = IdmSubtitleHelper.BuildFfmpegSubArgs(subtitles, firstInputIdx: subFirstIdx, isMkv: false);
                        var argsSub = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs}{subIn} -map 0:v:0{audMaps} -c:v copy -c:a copy{bsf}{audMeta}{subMap} -movflags +faststart \"{finalPath}\"";
                        (ok, lastErr) = await RunFfmpegAsync(ffmpeg, argsSub, ct);
                        if (!ok || !IsValidMux(finalPath))
                        {
                            try { File.Delete(finalPath); } catch { }
                            var argsSub2 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs}{subIn} -map 0:v:0{audMaps} -c:v copy -c:a aac -b:a 192k{audMeta}{subMap} -movflags +faststart \"{finalPath}\"";
                            (ok, lastErr) = await RunFfmpegAsync(ffmpeg, argsSub2, ct);
                        }
                        if (ok && IsValidMux(finalPath))
                            subsEmbedded = true;
                        else
                            ok = false;
                    }
                }

                // Attempt 1: Fast lossless MP4 mux with ALL audio tracks (+genpts/igndts + aac_adtstoasc)
                if (!ok || !IsValidMux(finalPath))
                {
                    try { File.Delete(finalPath); } catch { }
                    finalPath = UniqueOut(".mp4");
                    var args1 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs} -map 0:v:0?{audMaps} -c copy{bsf}{audMeta} -movflags +faststart \"{finalPath}\"";
                    (ok, lastErr) = await RunFfmpegAsync(ffmpeg, args1, ct);
                }
                if (!ok || !IsValidMux(finalPath))
                {
                    try { File.Delete(finalPath); } catch { }
                    // Attempt 2: MP4 copy without aac_adtstoasc (in case audio is already ASC/MP4 or mixed)
                    var args2 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs} -map 0:v:0?{audMaps} -c copy{audMeta} -movflags +faststart \"{finalPath}\"";
                    (ok, lastErr) = await RunFfmpegAsync(ffmpeg, args2, ct);
                }
                if (!ok || !IsValidMux(finalPath))
                {
                    try { File.Delete(finalPath); } catch { }
                    // Attempt 3: Video stream copy + clean AAC audio re-encode for ALL audio tracks
                    var args3 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs} -map 0:v:0?{audMaps} -c:v copy -c:a aac -b:a 192k{audMeta} -movflags +faststart \"{finalPath}\"";
                    (ok, lastErr) = await RunFfmpegAsync(ffmpeg, args3, ct);
                }
                if (!ok || !IsValidMux(finalPath))
                {
                    try { File.Delete(finalPath); } catch { }
                    // Attempt 4: MKV container (accepts ANY combination of codecs + ALL audio tracks + ALL subtitles!)
                    finalPath = UniqueOut(".mkv");
                    var (subInMkv, subMapMkv) = IdmSubtitleHelper.BuildFfmpegSubArgs(subtitles, firstInputIdx: subFirstIdx, isMkv: true);
                    var args4 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{audInputs}{subInMkv} -map 0:v:0{audMaps} -c:v copy -c:a copy{audMeta}{subMapMkv} \"{finalPath}\"";
                    (ok, lastErr) = await RunFfmpegAsync(ffmpeg, args4, ct);
                    if (ok && IsValidMux(finalPath) && subtitles.Count > 0) subsEmbedded = true;
                    else if (!IsValidMux(finalPath)) ok = false;
                }
                if (!ok || !IsValidMux(finalPath))
                {
                    try { File.Delete(finalPath); } catch { }
                    // Attempt 5: Fallback remux vFile alone (in case vFile already contains muxed audio)
                    finalPath = UniqueOut(".mp4");
                    var args5 = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\" -map 0:v? -map 0:a? -c copy -movflags +faststart \"{finalPath}\"";
                    (ok, _) = await RunFfmpegAsync(ffmpeg, args5, ct);
                    if (ok && IsValidMux(finalPath))
                    {
                        warning = "Ayrı ses akışları birleştirilemediği için ana video akışı kaydedildi.";
                    }
                    else
                    {
                        try { File.Delete(finalPath); } catch { }
                        var errSnippet = string.IsNullOrWhiteSpace(lastErr) ? "" : $" ({lastErr.Replace("\r", " ").Replace("\n", " ").Trim()[..Math.Min(140, lastErr.Trim().Length)]})";
                        throw new IOException("ffmpeg ses ve görüntüyü birleştiremedi" + errSnippet);
                    }
                }
            }
            else
            {
                finalPath = UniqueOut(fmp4 ? ".mp4" : ".ts");
                File.Move(vFile, finalPath);
                for (int i = 0; i < downloadedAudios.Count; i++)
                {
                    var a = downloadedAudios[i];
                    var suffix = downloadedAudios.Count == 1 ? ".ses" : $".ses_{i + 1}_{a.IsoLang}";
                    File.Move(a.FilePath, Path.ChangeExtension(finalPath, null) + suffix + Path.GetExtension(a.FilePath));
                }
                warning = $"ffmpeg bulunamadı: görüntü ve {downloadedAudios.Count} ses dosyası ayrı kaydedildi.";
            }
        }
        else if (!fmp4 && _opt.OutputMp4 && haveFfmpeg)
        {
            bool ok = false;
            if (subtitles.Count > 0 && hasAssSubs)
            {
                finalPath = UniqueOut(".mkv");
                var (subInMkv, subMapMkv) = IdmSubtitleHelper.BuildFfmpegSubArgs(subtitles, firstInputIdx: 1, isMkv: true);
                var argsMkv = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{subInMkv} -map 0:v? -map 0:a? -c:v copy -c:a copy{subMapMkv} \"{finalPath}\"";
                (ok, _) = await RunFfmpegAsync(ffmpeg, argsMkv, ct);
                if (ok && IsValidMux(finalPath))
                    subsEmbedded = true;
                else
                    ok = false;
            }
            else
            {
                finalPath = UniqueOut(".mp4");
                if (subtitles.Count > 0)
                {
                    var (subIn, subMap) = IdmSubtitleHelper.BuildFfmpegSubArgs(subtitles, firstInputIdx: 1, isMkv: false);
                    var argsSub = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{subIn} -map 0:v? -map 0:a? -c:v copy -c:a copy -bsf:a aac_adtstoasc{subMap} -movflags +faststart \"{finalPath}\"";
                    (ok, _) = await RunFfmpegAsync(ffmpeg, argsSub, ct);
                    if (!ok || !IsValidMux(finalPath))
                    {
                        try { File.Delete(finalPath); } catch { }
                        var argsSubNoBsf = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\"{subIn} -map 0:v? -map 0:a? -c:v copy -c:a copy{subMap} -movflags +faststart \"{finalPath}\"";
                        (ok, _) = await RunFfmpegAsync(ffmpeg, argsSubNoBsf, ct);
                    }
                    if (ok && IsValidMux(finalPath))
                        subsEmbedded = true;
                    else
                        ok = false;
                }
            }
            if (!ok || !IsValidMux(finalPath))
            {
                try { File.Delete(finalPath); } catch { }
                finalPath = UniqueOut(".mp4");
                var args = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\" -map 0:v? -map 0:a? -c copy -bsf:a aac_adtstoasc -movflags +faststart \"{finalPath}\"";
                (ok, _) = await RunFfmpegAsync(ffmpeg, args, ct);
            }
            if (!ok || !IsValidMux(finalPath))
            {
                try { File.Delete(finalPath); } catch { }
                var argsNoBsf = $"-y -hide_banner -loglevel error -fflags +genpts+igndts+discardcorrupt -i \"{vFile}\" -map 0:v? -map 0:a? -c copy -movflags +faststart \"{finalPath}\"";
                (ok, _) = await RunFfmpegAsync(ffmpeg, argsNoBsf, ct);
            }
            if (!ok || !IsValidMux(finalPath))
            {
                try { File.Delete(finalPath); } catch { }
                finalPath = UniqueOut(".ts");
                File.Move(vFile, finalPath);
                warning = "MP4'e dönüştürme başarısız oldu, .ts olarak kaydedildi.";
            }
        }
        else
        {
            finalPath = UniqueOut(fmp4 ? ".mp4" : ".ts");
            File.Move(vFile, finalPath);
            if (subtitles.Count > 0 && haveFfmpeg && fmp4)
            {
                var muxed = await IdmSubtitleHelper.EmbedSubtitlesIntoVideoAsync(ffmpeg, finalPath, subtitles, ct);
                if (!string.IsNullOrEmpty(muxed)) { finalPath = muxed; subsEmbedded = true; }
            }
        }

        if (subtitles.Count > 0)
        {
            if (!subsEmbedded && haveFfmpeg && (finalPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || finalPath.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)))
            {
                var muxed = await IdmSubtitleHelper.EmbedSubtitlesIntoVideoAsync(ffmpeg, finalPath, subtitles, ct);
                if (!string.IsNullOrEmpty(muxed)) { finalPath = muxed; subsEmbedded = true; }
            }
            // Always also save clean sidecar .srt/.ass files next to the video so EVERY player (WMP, VLC, TV, Pulse) picks them up immediately
            IdmSubtitleHelper.SaveSidecarSubtitles(subtitles, finalPath);
        }

        try { Directory.Delete(tmp, true); } catch { }
        _phase = "done";
        Report(true);
        return new IdmHlsResult(finalPath, warning, downloadedAudios.Count, subtitles.Count, subsEmbedded);
    }

    private string UniqueOut(string ext)
    {
        var dir = Path.GetDirectoryName(_destBase)!;
        var name = Path.GetFileName(_destBase);
        return IdmFileName.UniquePath(dir, name, ext);
    }

    private static bool LooksFmp4(string url)
    {
        var p = url.Split('?')[0].ToLowerInvariant();
        return p.EndsWith(".m4s") || p.EndsWith(".mp4") || p.EndsWith(".cmfv") || p.EndsWith(".cmfa") || p.EndsWith(".m4a") || p.EndsWith(".m4v");
    }

    // ------------------------------------------------------------------ tracks
    private async Task DownloadTrackAsync(HlsMedia media, string segDir, string outFile, CancellationToken ct)
    {
        Directory.CreateDirectory(segDir);
        string? initFile = null;
        if (media.MapUrl != null)
        {
            initFile = Path.Combine(segDir, "init.bin");
            if (!File.Exists(initFile))
            {
                var data = await FetchBytesWithRetryAsync(media.MapUrl, media.MapByteStart, media.MapByteLen, ct);
                await File.WriteAllBytesAsync(initFile + ".part", data, ct);
                File.Move(initFile + ".part", initFile, true);
            }
        }

        int total = media.Segments.Count;
        int next = -1;
        using var failCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? fatal = null;
        int workers = Math.Clamp(_opt.Workers, 1, 32);
        var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            try
            {
                while (!failCts.IsCancellationRequested)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= total) return;
                    if (_ctl.IsPaused()) { _phase = "paused"; Report(true); await _ctl.WaitResumeAsync(failCts.Token); _phase = "download"; }
                    var seg = media.Segments[i];
                    var file = Path.Combine(segDir, $"{i:D6}.seg");
                    if (File.Exists(file))
                    {
                        Interlocked.Add(ref _bytes, new FileInfo(file).Length);
                        Interlocked.Increment(ref _segDone);
                        continue;
                    }
                    Interlocked.Increment(ref _active);
                    try { await DownloadSegmentAsync(seg, file, failCts.Token); }
                    finally { Interlocked.Decrement(ref _active); }
                    Interlocked.Increment(ref _segDone);
                    Report();
                }
            }
            catch (OperationCanceledException) when (failCts.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref fatal, ex, null);
                failCts.Cancel();
            }
        }, CancellationToken.None)).ToArray();
        await Task.WhenAll(tasks);
        ct.ThrowIfCancellationRequested();
        if (fatal != null) throw fatal;

        // ordered concat
        await using var outFs = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
        var copyBuf = new byte[1 << 20];
        async Task Append(string f)
        {
            await using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
            int n;
            while ((n = await fs.ReadAsync(copyBuf, ct)) > 0) await outFs.WriteAsync(copyBuf.AsMemory(0, n), ct);
        }
        if (initFile != null) await Append(initFile);
        for (int i = 0; i < total; i++) await Append(Path.Combine(segDir, $"{i:D6}.seg"));
        await outFs.FlushAsync(ct);
        try { Directory.Delete(segDir, true); } catch { }
    }

    private async Task<byte[]> FetchBytesWithRetryAsync(string url, long byteStart, long byteLen, CancellationToken ct)
    {
        if (_useBrowserFetch && _ctx.BrowserFetchAsync != null && byteStart < 0)
        {
            var fast = await _ctx.BrowserFetchAsync(url, ct);
            if (fast != null && fast.Length > 0) return fast;
        }
        int attempt = 0;
        while (true)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(45));
                long? from = byteStart >= 0 ? byteStart : null;
                long? to = byteStart >= 0 && byteLen > 0 ? byteStart + byteLen - 1 : null;
                var (resp, _) = await IdmHttp.SendAsync(_ctx, url, from, to, cts.Token, HttpCompletionOption.ResponseContentRead);
                using (resp)
                {
                    if (resp.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
                        throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
                    return await resp.Content.ReadAsByteArrayAsync(cts.Token);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (HttpRequestException h) when (h.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized && _ctx.BrowserFetchAsync != null && byteStart < 0)
            {
                var viaBrowser = await _ctx.BrowserFetchAsync(url, ct);
                if (viaBrowser != null && viaBrowser.Length > 0)
                {
                    _useBrowserFetch = true;
                    return viaBrowser;
                }
                throw;
            }
            catch (HttpRequestException h) when (h.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && attempt >= 2) { throw; }
            catch (Exception) when (++attempt <= 6)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(15000, 500 * Math.Pow(2, attempt - 1))), ct);
            }
        }
    }

    private async Task DownloadSegmentAsync(HlsSegment seg, string file, CancellationToken ct)
    {
        int attempt = 0;
        while (true)
        {
            try
            {
                var data = await FetchBytesWithRetryAsync(seg.Url, seg.ByteStart, seg.ByteLen, ct);
                if (seg.Key != null && seg.Key.Method == "AES-128")
                {
                    var key = await GetKeyAsync(seg.Key.Uri!, ct);
                    var iv = seg.Key.Iv ?? SequenceIv(seg.Sequence);
                    using var aes = Aes.Create();
                    aes.Key = key;
                    data = aes.DecryptCbc(data, iv, PaddingMode.PKCS7);
                }
                data = StripFakeImageHeaderIfMpegTs(data);
                await _throttle.WaitAsync(data.Length, ct);
                await File.WriteAllBytesAsync(file + ".part", data, ct);
                File.Move(file + ".part", file, true);
                Interlocked.Add(ref _bytes, data.Length);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (CryptographicException) when (++attempt <= 3)
            {
                await Task.Delay(400 * attempt, ct); // truncated download -> bad padding -> re-fetch
            }
        }
    }

    private static byte[] StripFakeImageHeaderIfMpegTs(byte[] data)
    {
        // Some obfuscated HLS hosts prepend a fake PNG/GIF/JPEG header before the real 188-byte MPEG-TS stream (0x47 sync byte)
        if (data.Length < 564 || data[0] == 0x47) return data;
        int limit = Math.Min(512, data.Length - 377);
        for (int i = 1; i <= limit; i++)
        {
            if (data[i] == 0x47 && data[i + 188] == 0x47 && data[i + 376] == 0x47)
            {
                var trimmed = new byte[data.Length - i];
                Buffer.BlockCopy(data, i, trimmed, 0, trimmed.Length);
                return trimmed;
            }
        }
        return data;
    }

    private static byte[] SequenceIv(long seq)
    {
        var iv = new byte[16];
        for (int i = 0; i < 8; i++) iv[15 - i] = (byte)(seq >> (8 * i));
        return iv;
    }

    private async Task<byte[]> GetKeyAsync(string uri, CancellationToken ct)
    {
        lock (_keyLock) { if (_keyCache.TryGetValue(uri, out var k)) return k; }
        var key = await FetchBytesWithRetryAsync(uri, -1, -1, ct);
        if (key.Length != 16) throw new IOException("Geçersiz AES-128 anahtarı (16 bayt değil).");
        lock (_keyLock) _keyCache[uri] = key;
        return key;
    }

    private static async Task<(bool Ok, string StdErr)> RunFfmpegAsync(string ffmpeg, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        using var p = Process.Start(psi);
        if (p == null) return (false, "ffmpeg başlatılamadı");
        var errTask = p.StandardError.ReadToEndAsync();
        var outTask = p.StandardOutput.ReadToEndAsync();
        using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch { } });
        await p.WaitForExitAsync(CancellationToken.None);
        var err = await errTask;
        await outTask;
        ct.ThrowIfCancellationRequested();
        return (p.ExitCode == 0, err);
    }

    private void Report(bool force = false)
    {
        long now = Environment.TickCount64;
        long cur = Interlocked.Read(ref _bytes);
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
        double frac = _segTotal > 0 ? Math.Clamp((double)_segDone / _segTotal, 0, 1) : -1;
        long est = _segDone > 0 ? (long)(cur / (double)_segDone * _segTotal) : 0;
        _onProgress?.Invoke(new IdmProgress(cur, est, frac, _bps, Volatile.Read(ref _active), _phase));
    }
}
