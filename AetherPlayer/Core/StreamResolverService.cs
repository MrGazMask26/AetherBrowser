using System.Diagnostics;
using System.IO;

namespace AetherPlayer.Core;

/// <summary>
/// Resolves direct stream URLs (MP4/M3U8/HLS/RTSP) or web video URLs (YouTube, Twitch, etc.) via yt-dlp when installed.
/// </summary>
public static class StreamResolverService
{
    public static async Task<(bool Ok, string MediaUrl, string Title, string Error)> ResolveAsync(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return (false, "", "", "Geçerli bir URL girin.");

        var url = rawUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return (false, "", "", "Geçersiz URL biçimi.");

        // Direct media/HLS streams play natively in LibVLC without yt-dlp
        var pathLower = uri.AbsolutePath.ToLowerInvariant();
        if (pathLower.EndsWith(".m3u8") || pathLower.EndsWith(".mp4") || pathLower.EndsWith(".mkv")
            || pathLower.EndsWith(".webm") || pathLower.EndsWith(".mp3") || pathLower.EndsWith(".flac")
            || uri.Scheme is "rtsp" or "rtmp" or "mms")
        {
            return (true, url, Path.GetFileName(uri.AbsolutePath), "");
        }

        // Try yt-dlp for YouTube / Twitch / Vimeo / web streams
        var ytdlp = FindYtDlp();
        if (string.IsNullOrEmpty(ytdlp))
        {
            // Fallback: try passing directly to LibVLC (works for many direct links)
            return (true, url, uri.Host, "");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytdlp,
                Arguments = $"-f \"best[ext=mp4]/best\" --get-title --get-url --no-playlist \"{url}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return (true, url, uri.Host, "");

            var stdout = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();

            var lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length >= 2 && lines[^1].StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return (true, lines[^1].Trim(), lines[0].Trim(), "");
            if (lines.Length == 1 && lines[0].StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return (true, lines[0].Trim(), uri.Host, "");

            return (true, url, uri.Host, "");
        }
        catch (Exception ex)
        {
            return (false, "", "", ex.Message);
        }
    }

    private static string? FindYtDlp()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            [
                Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe"),
                Path.Combine(local, "Microsoft", "WinGet", "Links", "yt-dlp.exe"),
                Path.Combine(local, "AetherV2", "tools", "yt-dlp.exe")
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
