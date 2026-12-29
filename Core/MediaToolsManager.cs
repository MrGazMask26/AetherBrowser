using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace AetherV2.Core;

public sealed record MediaToolsStatus(bool HasYtDlp, bool HasFfmpeg, string? YtDlpPath, string? FfmpegPath)
{
    public bool AllReady => HasYtDlp && HasFfmpeg;
    public string Summary => AllReady
        ? "✓ yt-dlp & FFmpeg hazır"
        : $"Eksik araç: {(!HasYtDlp ? "yt-dlp " : "")}{(!HasFfmpeg ? "FFmpeg" : "")}".Trim();
}

/// <summary>
/// Manages standalone media binaries (yt-dlp.exe, ffmpeg.exe, ffprobe.exe) for Media Center
/// so Aether Browser works out-of-the-box on any Windows PC without pre-installed tools.
/// </summary>
public static class MediaToolsManager
{
    private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private static readonly string[] FfmpegZipUrls =
    [
        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
    ];

    private static readonly SemaphoreSlim YtDlpLock = new(1, 1);
    private static readonly SemaphoreSlim FfmpegLock = new(1, 1);

    public static string ToolsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "tools");

    public static string? FindTool(string exeName)
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        [
            Path.Combine(ToolsDir, exeName),
            Path.Combine(AppContext.BaseDirectory, "tools", exeName),
            Path.Combine(AppContext.BaseDirectory, "bin", exeName),
            Path.Combine(AppContext.BaseDirectory, exeName),
            Path.Combine(localApp, "AetherPlayer", "tools", exeName),
            Path.Combine(localApp, "AetherBrowser", "tools", exeName),
            Path.Combine(localApp, "AetherBrowser", "bin", exeName),
            Path.Combine(localApp, "Microsoft", "WinGet", "Links", exeName)
        ];

        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var cand = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(cand)) return cand;
            }
            catch { }
        }

        return null;
    }

    public static MediaToolsStatus GetStatus()
    {
        var y = FindTool("yt-dlp.exe");
        var f = FindTool("ffmpeg.exe");
        return new MediaToolsStatus(y != null, f != null, y, f);
    }

    public static async Task<string?> EnsureYtDlpAsync(Action<string>? onStatus = null, bool forceUpdate = false, CancellationToken ct = default)
    {
        if (!forceUpdate)
        {
            var existing = FindTool("yt-dlp.exe");
            if (existing != null) return existing;
        }

        await YtDlpLock.WaitAsync(ct);
        try
        {
            if (!forceUpdate)
            {
                var existing = FindTool("yt-dlp.exe");
                if (existing != null) return existing;
            }

            Directory.CreateDirectory(ToolsDir);
            var target = Path.Combine(ToolsDir, "yt-dlp.exe");
            var tmp = target + ".downloading";

            onStatus?.Invoke("⬇ yt-dlp indiriliyor...");
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(4) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AetherBrowser/2.38");

            using var resp = await http.GetAsync(YtDlpUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return FindTool("yt-dlp.exe");

            await using (var net = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fs = File.Create(tmp))
                await net.CopyToAsync(fs, ct);

            if (new FileInfo(tmp).Length > 1_000_000)
            {
                File.Move(tmp, target, overwrite: true);
                onStatus?.Invoke("✓ yt-dlp kuruldu.");
                return target;
            }
            try { File.Delete(tmp); } catch { }
        }
        catch { }
        finally
        {
            YtDlpLock.Release();
        }
        return FindTool("yt-dlp.exe");
    }

    public static async Task<string?> EnsureFfmpegAsync(Action<string>? onStatus = null, bool forceUpdate = false, CancellationToken ct = default)
    {
        if (!forceUpdate)
        {
            var existing = FindTool("ffmpeg.exe");
            if (existing != null) return existing;
        }

        await FfmpegLock.WaitAsync(ct);
        try
        {
            if (!forceUpdate)
            {
                var existing = FindTool("ffmpeg.exe");
                if (existing != null) return existing;
            }

            Directory.CreateDirectory(ToolsDir);
            var zipPath = Path.Combine(ToolsDir, "ffmpeg_pkg.zip.tmp");

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AetherBrowser/2.38");

            foreach (var url in FfmpegZipUrls)
            {
                try
                {
                    onStatus?.Invoke("⬇ FFmpeg indiriliyor (~80 MB, tek seferlik)...");
                    using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!resp.IsSuccessStatusCode) continue;

                    var total = resp.Content.Headers.ContentLength ?? -1L;
                    await using (var net = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var fs = File.Create(zipPath))
                    {
                        var buf = new byte[65536];
                        long read = 0;
                        int lastPct = -1;
                        int n;
                        while ((n = await net.ReadAsync(buf, ct)) > 0)
                        {
                            await fs.WriteAsync(buf.AsMemory(0, n), ct);
                            read += n;
                            if (total > 0)
                            {
                                int pct = (int)Math.Clamp(read * 100 / total, 0, 100);
                                if (pct != lastPct && pct % 10 == 0)
                                {
                                    lastPct = pct;
                                    onStatus?.Invoke($"⬇ FFmpeg indiriliyor... %{pct}");
                                }
                            }
                        }
                    }

                    onStatus?.Invoke("📦 FFmpeg çıkarılıyor...");
                    bool extractedFfmpeg = false;
                    using (var zip = ZipFile.OpenRead(zipPath))
                    {
                        foreach (var entry in zip.Entries)
                        {
                            if (entry.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                                entry.Name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                var dest = Path.Combine(ToolsDir, entry.Name.ToLowerInvariant());
                                entry.ExtractToFile(dest, overwrite: true);
                                if (entry.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                                    extractedFfmpeg = true;
                            }
                        }
                    }

                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    if (extractedFfmpeg)
                    {
                        onStatus?.Invoke("✓ FFmpeg & FFprobe kuruldu.");
                        return Path.Combine(ToolsDir, "ffmpeg.exe");
                    }
                }
                catch
                {
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                }
            }
        }
        finally
        {
            FfmpegLock.Release();
        }
        return FindTool("ffmpeg.exe");
    }

    public static async Task<MediaToolsStatus> EnsureAllToolsAsync(Action<string>? onStatus = null, bool forceUpdate = false, CancellationToken ct = default)
    {
        await EnsureYtDlpAsync(onStatus, forceUpdate, ct);
        await EnsureFfmpegAsync(onStatus, forceUpdate, ct);
        return GetStatus();
    }
}
