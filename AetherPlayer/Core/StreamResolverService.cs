using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;

namespace AetherPlayer.Core;

public sealed record ResolvedStreamResult(
    bool Ok,
    string MediaUrl,
    string? AudioSlaveUrl,
    string Title,
    bool IsAudioOnly,
    string Error);

/// <summary>
/// Resolves direct media/HLS/radio streams and web video/music URLs (YouTube, Twitch, SoundCloud, Vimeo, etc.)
/// plus full online playlists via yt-dlp (auto-bootstrapped on first web URL use into %LOCALAPPDATA%\AetherPlayer\tools\yt-dlp.exe).
/// </summary>
public static class StreamResolverService
{
    private const string YtDlpDownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    private static readonly string[] DirectMediaExts =
    [
        ".m3u8", ".mp4", ".mkv", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv",
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac", ".pls", ".m3u"
    ];

    private static readonly string[] DirectAudioExts =
    [
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac"
    ];

    public static async Task<ResolvedStreamResult> ResolveAsync(string rawUrl, Action<string>? onStatus = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return new(false, "", null, "", false, "Geçerli bir URL girin.");

        var url = rawUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return new(false, "", null, "", false, "Geçersiz URL biçimi.");

        // 1. Direct media / HLS / RTSP / RTMP streams play natively in LibVLC without yt-dlp
        var pathLower = uri.AbsolutePath.ToLowerInvariant();
        if (DirectMediaExts.Any(ext => pathLower.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            || uri.Scheme is "rtsp" or "rtmp" or "mms")
        {
            bool isAudio = DirectAudioExts.Any(ext => pathLower.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            var name = Path.GetFileName(uri.AbsolutePath);
            return new(true, url, null, string.IsNullOrWhiteSpace(name) ? uri.Host : name, isAudio, "");
        }

        // 2. Web video / music platforms (YouTube, SoundCloud, Twitch, etc.) -> ensure yt-dlp
        var ytdlp = await EnsureYtDlpAsync(onStatus);
        if (string.IsNullOrEmpty(ytdlp))
        {
            return new(false, "", null, "", false, "Akış çözücü (yt-dlp) indirilemedi. İnternet bağlantısını kontrol edip tekrar deneyin.");
        }

        onStatus?.Invoke("🌐 Yayın bağlantısı çözümleniyor...");
        try
        {
            // Request single progressive MP4/WebM first, falling back to separate bestvideo+bestaudio (LibVLC :input-slave!)
            var psi = new ProcessStartInfo
            {
                FileName = ytdlp,
                Arguments = $"--no-warnings --no-playlist -f \"best[ext=mp4][height<=1080]/bestvideo[ext=mp4][height<=1080]+bestaudio[ext=m4a]/best\" --print \"%(title)s\" --get-url \"{url}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
                return new(false, "", null, "", false, "yt-dlp başlatılamadı.");

            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new(false, "", null, "", false, "Yayın çözümleme zaman aşımına uğradı.");
            }

            var stdout = await outTask;
            var stderr = await errTask;
            var lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                              .Select(l => l.Trim())
                              .Where(l => !string.IsNullOrEmpty(l))
                              .ToList();

            var urls = lines.Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || l.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).ToList();
            var titleLine = lines.FirstOrDefault(l => !l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !l.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ?? uri.Host;

            if (urls.Count >= 2)
                return new(true, urls[0], urls[1], titleLine, false, "");
            if (urls.Count == 1)
            {
                bool audioOnly = url.Contains("soundcloud.com", StringComparison.OrdinalIgnoreCase) ||
                                 url.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase);
                return new(true, urls[0], null, titleLine, audioOnly, "");
            }

            var shortErr = string.IsNullOrWhiteSpace(stderr) ? "Bu bağlantıdan oynatılabilir akış bulunamadı." : stderr.Split('\n').LastOrDefault()?.Trim() ?? "Çözümleme hatası";
            if (shortErr.Length > 120) shortErr = shortErr[..120];
            return new(false, "", null, "", false, shortErr);
        }
        catch (Exception ex)
        {
            return new(false, "", null, "", false, ex.Message);
        }
    }

    /// <summary>
    /// Pulls an entire online playlist (YouTube / YouTube Music / SoundCloud / etc.) into PlaylistEntry items.
    /// </summary>
    public static async Task<(bool Ok, List<PlaylistEntry> Items, string Error)> ResolvePlaylistAsync(string rawUrl, Action<string>? onStatus = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out _))
            return (false, [], "Geçerli bir oynatma listesi URL'si girin.");

        var ytdlp = await EnsureYtDlpAsync(onStatus);
        if (string.IsNullOrEmpty(ytdlp))
            return (false, [], "yt-dlp bulunamadı veya indirilemedi.");

        onStatus?.Invoke("🌐 Online oynatma listesi çekiliyor...");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytdlp,
                Arguments = $"--flat-playlist --no-warnings --print \"%(title)s\t%(webpage_url)s\t%(duration_string)s\" \"{rawUrl.Trim()}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return (false, [], "yt-dlp başlatılamadı.");

            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, [], "Liste çekme zaman aşımına uğradı.");
            }

            var stdout = await outTask;
            var items = new List<PlaylistEntry>();
            foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = raw.Split('\t');
                if (parts.Length < 2) continue;
                var title = parts[0].Trim();
                var itemUrl = parts[1].Trim();
                var dur = parts.Length >= 3 ? parts[2].Trim() : "";
                if (dur == "NA") dur = "";
                if (!itemUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new PlaylistEntry
                {
                    Source = itemUrl,
                    Title = string.IsNullOrWhiteSpace(title) || title == "NA" ? itemUrl : title,
                    IsStream = true,
                    DurationText = dur
                });
            }

            if (items.Count == 0)
            {
                var err = (await errTask).Trim();
                return (false, [], string.IsNullOrWhiteSpace(err) ? "Listede oynatılabilir öğe bulunamadı." : err.Split('\n').LastOrDefault()?.Trim() ?? "Hata");
            }
            return (true, items, "");
        }
        catch (Exception ex)
        {
            return (false, [], ex.Message);
        }
    }

    private static async Task<string?> EnsureYtDlpAsync(Action<string>? onStatus)
    {
        var existing = FindYtDlp();
        if (!string.IsNullOrEmpty(existing)) return existing;

        try
        {
            var toolsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer", "tools");
            Directory.CreateDirectory(toolsDir);
            var target = Path.Combine(toolsDir, "yt-dlp.exe");
            var tmp = target + ".downloading";

            onStatus?.Invoke("⬇ Akış çözücü (yt-dlp) ilk kez indiriliyor...");
            using var req = new HttpRequestMessage(HttpMethod.Get, YtDlpDownloadUrl);
            req.Headers.UserAgent.ParseAdd("AetherPlayer/1.3");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) return null;

            await using (var s = await resp.Content.ReadAsStreamAsync())
            await using (var fs = File.Create(tmp))
                await s.CopyToAsync(fs);

            if (new FileInfo(tmp).Length > 1_000_000)
            {
                File.Move(tmp, target, overwrite: true);
                return target;
            }
            try { File.Delete(tmp); } catch { }
        }
        catch { }
        return null;
    }

    public static string? FindYtDlp()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            [
                Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe"),
                Path.Combine(local, "AetherPlayer", "tools", "yt-dlp.exe"),
                Path.Combine(local, "AetherBrowser", "bin", "yt-dlp.exe"),
                Path.Combine(local, "AetherV2", "tools", "yt-dlp.exe"),
                Path.Combine(local, "Microsoft", "WinGet", "Links", "yt-dlp.exe")
            ];
            foreach (var c in candidates)
                if (File.Exists(c)) return c;

            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = Path.Combine(dir.Trim(), "yt-dlp.exe");
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return null;
    }
}
