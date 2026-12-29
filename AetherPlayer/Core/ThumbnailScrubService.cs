using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;

namespace AetherPlayer.Core;

/// <summary>
/// Fast GPU/keyframe thumbnail extractor using ffmpeg for Hover Timeline Scrubbing.
/// Quantizes timestamps to 3-second buckets, kills superseded ffmpeg processes cleanly, and caches frames in memory.
/// </summary>
public sealed class ThumbnailScrubService
{
    private readonly ConcurrentDictionary<string, BitmapImage> _cache = new();
    private volatile string? _ffmpegPath;
    private CancellationTokenSource? _cts;

    public bool IsAvailable => !string.IsNullOrEmpty(_ffmpegPath);
    public string? FfmpegPath => _ffmpegPath;

    public ThumbnailScrubService()
    {
        // Resolve ffmpeg asynchronously off the UI thread so MainWindow constructor stays instant (<1ms)
        _ = Task.Run(() => _ffmpegPath = FindFfmpeg());
    }

    public void ClearCache()
    {
        CancelPending();
        _cache.Clear();
    }

    public void CancelPending()
    {
        var old = Interlocked.Exchange(ref _cts, null);
        try { old?.Cancel(); } catch { }
    }

    public async Task<BitmapImage?> GetFrameAsync(string filePath, double seconds)
    {
        if (string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        int bucketSec = Math.Max(0, ((int)Math.Round(seconds) / 3) * 3);
        string key = $"{filePath}|{bucketSec}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var cts = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref _cts, cts);
        try { prev?.Cancel(); } catch { }
        Process? proc = null;

        try
        {
            await Task.Delay(55, cts.Token);
            if (cts.IsCancellationRequested) return null;

            var secStr = bucketSec.ToString(CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = $"-nostdin -hide_banner -loglevel quiet -ss {secStr} -i \"{filePath}\" -frames:v 1 -vf scale=220:-1 -q:v 6 -f image2pipe -vcodec mjpeg -",
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            proc = Process.Start(psi);
            if (proc == null) return null;

            using var killReg = cts.Token.Register(() =>
            {
                try { if (proc != null && !proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });
            using var ms = new MemoryStream();
            await proc.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
            await proc.WaitForExitAsync(cts.Token);

            if (cts.IsCancellationRequested || ms.Length < 100) return null;

            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            if (_cache.Count > 120) _cache.Clear();
            _cache[key] = bmp;
            return bmp;
        }
        catch
        {
            try { if (proc != null && !proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
        finally
        {
            try { proc?.Dispose(); } catch { }
            Interlocked.CompareExchange(ref _cts, null, cts);
            try { cts.Dispose(); } catch { }
        }
    }

    private static string? FindFfmpeg()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            [
                Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
                Path.Combine(PlayerPaths.UserDataDir, "tools", "ffmpeg.exe"),
                Path.Combine(local, "AetherPlayer", "tools", "ffmpeg.exe"),
                Path.Combine(local, "AetherBrowser", "bin", "ffmpeg.exe"),
                Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
                Path.Combine(local, "AetherV2", "tools", "ffmpeg.exe"),
                Path.Combine(local, "AetherV2", "profile_data", "tools", "ffmpeg.exe"),
                Path.Combine(local, "AetherBrowser", "ffmpeg.exe")
            ];
            foreach (var c in candidates)
                if (File.Exists(c)) return c;

            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return null;
    }
}
