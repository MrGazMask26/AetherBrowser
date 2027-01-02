using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using AetherV2.Core.Idm;

namespace AetherV2.Core;

public record VideoProbeResult(bool Ok, string Title, string Summary, string Error = "", List<int>? AvailableHeights = null, string Uploader = "");

public class DownloadItem : INotifyPropertyChanged
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "Video";
    public string OutputPath { get; set; } = "";
    public string ResumeUrl { get; set; } = "";
    public CancellationTokenSource Cts { get; } = new();

    public string CategoryColor => NormalizeCategory(Kind) switch
    {
        "Video" => "#2563EB",
        "Müzik" => "#7C3AED",
        "Kitap" => "#D97706",
        "Görsel" => "#0891B2",
        "Belge" => "#059669",
        "Arşiv" => "#4F46E5",
        "Program" => "#DC2626",
        "Altyazı" => "#0D9488",
        _ => "#475569"
    };

    public string DisplayCategory => NormalizeCategory(Kind);

    public static string NormalizeCategory(string? raw)
    {
        var k = (raw ?? "").Trim().ToLowerInvariant();
        if (k is "video" or "mp4" or "hls" or "dash" or "webm") return "Video";
        if (k is "müzik" or "muzik" or "mp3" or "audio" or "ses" or "playlist") return "Müzik";
        if (k is "kitap" or "manhwa" or "manga" or "cbz" or "ebook" or "epub") return "Kitap";
        if (k is "görsel" or "gorsel" or "image" or "png" or "jpg") return "Görsel";
        if (k is "belge" or "pdf" or "doc") return "Belge";
        if (k is "arşiv" or "arsiv" or "zip") return "Arşiv";
        if (k is "program" or "exe") return "Program";
        if (k is "altyazı" or "altyazi" or "sub") return "Altyazı";
        return "Diğer";
    }

    public void OpenFile()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(OutputPath) && File.Exists(OutputPath))
                Process.Start(new ProcessStartInfo(OutputPath) { UseShellExecute = true });
            else
                OpenLocation();
        }
        catch { }
    }

    private int _percent;
    public int Percent { get => _percent; set { _percent = value; OnChanged(nameof(Percent)); } }

    private string _status = "Başlatılıyor...";
    public string Status { get => _status; set { _status = value; OnChanged(nameof(Status)); } }

    private bool _isDone;
    public bool IsDone { get => _isDone; set { _isDone = value; OnChanged(nameof(IsDone)); } }

    private bool _isError;
    public bool IsError { get => _isError; set { _isError = value; OnChanged(nameof(IsError)); } }

    private bool _isPaused;
    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (_isPaused == value) return;
            _isPaused = value;
            OnChanged(nameof(IsPaused));
            OnChanged(nameof(PauseGlyph));
        }
    }
    public string PauseGlyph => _isPaused ? "▸" : "‖";

    private readonly SemaphoreSlim _pauseGate = new(1, 1);
    private volatile TaskCompletionSource<bool>? _resumeTcs;

    public void TogglePause()
    {
        if (IsDone || IsError) return;
        if (!IsPaused)
        {
            _resumeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            IsPaused = true;
            Status = $"Duraklatıldı (%{Percent})";
        }
        else
        {
            IsPaused = false;
            _resumeTcs?.TrySetResult(true);
            _resumeTcs = null;
        }
    }

    public async Task WaitIfPausedAsync(CancellationToken ct)
    {
        var tcs = _resumeTcs;
        if (tcs != null && IsPaused)
        {
            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            await tcs.Task;
        }
    }

    public void Cancel()
    {
        try
        {
            _resumeTcs?.TrySetCanceled();
            if (!Cts.IsCancellationRequested) Cts.Cancel();
        }
        catch { }
    }

    public void OpenLocation()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(OutputPath) && File.Exists(OutputPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{OutputPath}\"") { UseShellExecute = true });
            else if (!string.IsNullOrWhiteSpace(OutputPath) && Directory.Exists(OutputPath))
                Process.Start(new ProcessStartInfo(OutputPath) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(App.Settings.Data.DownloadsDir) { UseShellExecute = true });
        }
        catch { }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged(string name) =>
        Application.Current?.Dispatcher.BeginInvoke(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)));
}

public class DownloadService
{
    public ObservableCollection<DownloadItem> Items { get; } = [];
    public event Action<string, string>? LogEmitted;

    private static readonly Regex PctRe = new(@"\[download\]\s+(\d+(?:\.\d+)?)%", RegexOptions.Compiled);
    private static readonly Regex FragRe = new(@"\(frag\s+(\d+)/(\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SpeedRe = new(@"at\s+([0-9.]+\s*[KMG]i?B/s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EtaRe = new(@"ETA\s+(\d{2}:\d{2}(?::\d{2})?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ImgTagRe = new(@"<img[^>]+?(?:data-src|data-lazy-src|data-original|src)\s*=\s*[""'](https?://[^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HttpClient SharedHttp = CreateSharedHttp();

    private static HttpClient CreateSharedHttp()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 12,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return client;
    }

    private void Log(string level, string msg) => LogEmitted?.Invoke(level, msg);

    /// <summary>Non-blocking, shutdown-safe UI post (background download threads must never block on the UI thread or throw during app exit).</summary>
    private static void UiPost(Action action)
    {
        try
        {
            var d = Application.Current?.Dispatcher;
            if (d == null || d.HasShutdownStarted) return;
            if (d.CheckAccess()) action();
            else _ = d.BeginInvoke(action);
        }
        catch { }
    }

    public static string CategorizeByExtension(string? fileNameOrUrl)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrUrl)) return "Diğer";
        var clean = fileNameOrUrl.Split('?')[0];
        var ext = Path.GetExtension(clean).ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".m4v" or ".m3u8" or ".mpd" => "Video",
            ".mp3" or ".flac" or ".wav" or ".ogg" or ".m4a" or ".opus" or ".aac" => "Müzik",
            ".cbz" or ".cbr" or ".epub" or ".mobi" => "Kitap",
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".svg" or ".bmp" or ".ico" => "Görsel",
            ".pdf" or ".docx" or ".doc" or ".xlsx" or ".xls" or ".pptx" or ".txt" or ".md" or ".csv" => "Belge",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Arşiv",
            ".exe" or ".msi" or ".msix" or ".bat" or ".ps1" => "Program",
            ".srt" or ".vtt" or ".ass" or ".ssa" => "Altyazı",
            _ => "Diğer"
        };
    }

    public static string SanitizeName(string raw, string fallback = "Video")
    {
        var t = Regex.Replace(raw ?? "", @"^\(\d+\)\s*", "");
        t = Regex.Replace(t, @"\s*[-|•]\s*(YouTube|Spotify).*$", "", RegexOptions.IgnoreCase).Trim();
        foreach (var ch in Path.GetInvalidFileNameChars())
            t = t.Replace(ch, '_');
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', '.', '_');
        if (t.Length > 110) t = t[..110].Trim();
        return string.IsNullOrWhiteSpace(t) ? fallback : t;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "";
        string[] units = ["B", "KB", "MB", "GB"];
        double val = bytes;
        int idx = 0;
        while (val >= 1024 && idx < units.Length - 1) { val /= 1024; idx++; }
        return $"{val:0.0} {units[idx]}";
    }

    public static string FormatDuration(double seconds)
    {
        if (seconds <= 0) return "";
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }

    public static async Task<string?> ResolveSpotifyTrackQueryAsync(string spotifyUrl)
    {
        if (string.IsNullOrWhiteSpace(spotifyUrl)) return null;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

            string? trackTitle = null;
            string? artistName = null;

            // 1. Official Spotify oEmbed API (fast & reliable)
            try
            {
                var oeJson = await http.GetStringAsync($"https://open.spotify.com/oembed?url={Uri.EscapeDataString(spotifyUrl)}");
                using var doc = JsonDocument.Parse(oeJson);
                if (doc.RootElement.TryGetProperty("title", out var tp))
                    trackTitle = tp.GetString()?.Trim();
            }
            catch { }

            // 2. Fetch page metadata for Artist + Track name
            try
            {
                var html = await http.GetStringAsync(spotifyUrl);
                var ogTitleM = Regex.Match(html, @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                if (ogTitleM.Success && string.IsNullOrWhiteSpace(trackTitle))
                    trackTitle = System.Net.WebUtility.HtmlDecode(ogTitleM.Groups[1].Value).Trim();

                var ogDescM = Regex.Match(html, @"<meta[^>]+(?:property=[""']og:description[""']|name=[""']description[""'])[^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                if (ogDescM.Success)
                {
                    var desc = System.Net.WebUtility.HtmlDecode(ogDescM.Groups[1].Value).Trim();
                    // Formats: "Artist · Song · 2024" or "Listen to Track on Spotify. Artist · Song · 2024."
                    var m1 = Regex.Match(desc, @"(?:Spotify\.\s*)?([^·•\.]+?)\s*[·•]\s*(?:Song|Şarkı|Track|Single|Album|Albüm)", RegexOptions.IgnoreCase);
                    if (m1.Success) artistName = m1.Groups[1].Value.Trim();
                }

                if (string.IsNullOrWhiteSpace(artistName))
                {
                    var titleTagM = Regex.Match(html, @"<title>([^<]+)</title>", RegexOptions.IgnoreCase);
                    if (titleTagM.Success)
                    {
                        var tt = System.Net.WebUtility.HtmlDecode(titleTagM.Groups[1].Value).Trim();
                        var byM = Regex.Match(tt, @"(?:song and lyrics by|by)\s+([^|\-•]+)", RegexOptions.IgnoreCase);
                        if (byM.Success) artistName = byM.Groups[1].Value.Trim();
                    }
                }
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(trackTitle))
            {
                var cleanTitle = trackTitle.Replace("\"", "").Trim();
                var cleanArtist = (artistName ?? "").Replace("\"", "").Trim();
                return !string.IsNullOrWhiteSpace(cleanArtist) && !cleanTitle.Contains(cleanArtist, StringComparison.OrdinalIgnoreCase)
                    ? $"{cleanArtist} - {cleanTitle}"
                    : cleanTitle;
            }
        }
        catch { }
        return null;
    }

    public static string? FindTool(string exeName) => MediaToolsManager.FindTool(exeName);

    public static (string Exe, string PrefixArgs)? FindYtDlp()
    {
        var exe = FindTool("yt-dlp.exe");
        return exe != null ? (exe, "") : null;
    }

    private static string BuildNodeArgs()
    {
        var nodeExe = FindTool("node.exe") ?? (File.Exists(@"C:\Program Files\nodejs\node.exe") ? @"C:\Program Files\nodejs\node.exe" : null);
        return nodeExe != null ? $"--js-runtimes \"node:{nodeExe}\" --remote-components ejs:github " : "";
    }

    // ------------------------------------------------------------------
    // 1. Video Probe (Rich format & resolution discovery + Cookie/UA support)
    // ------------------------------------------------------------------
    public async Task<VideoProbeResult> ProbeVideoAsync(string url, string? referer = null, string? cookie = null, string? userAgent = null)
    {
        var ytdlp = FindYtDlp();
        if (ytdlp == null)
        {
            var bootstrapped = await MediaToolsManager.EnsureYtDlpAsync(msg => Log("INFO", msg));
            if (bootstrapped != null) ytdlp = (bootstrapped, "");
        }
        if (ytdlp == null) return new(false, "yt-dlp bulunamadı", "", "yt-dlp indirilemedi. İnternet bağlantısını kontrol edin.");

        return await Task.Run(() =>
        {
            try
            {
                var sbArgs = new StringBuilder();
                if (!string.IsNullOrEmpty(ytdlp.Value.PrefixArgs)) sbArgs.Append(ytdlp.Value.PrefixArgs).Append(' ');
                sbArgs.Append($"--dump-single-json --no-download --no-warnings --no-playlist {BuildNodeArgs()}");
                bool isYt = url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) || url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
                if (!isYt && !string.IsNullOrWhiteSpace(referer))
                    sbArgs.Append($"--add-header \"Referer:{referer.Replace("\"", "")}\" ");
                if (!string.IsNullOrWhiteSpace(userAgent))
                    sbArgs.Append($"--user-agent \"{userAgent.Replace("\"", "")}\" ");
                if (!string.IsNullOrWhiteSpace(cookie))
                    sbArgs.Append($"--add-header \"Cookie:{cookie.Replace("\"", "")}\" ");
                sbArgs.Append($"-f \"bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/b\" \"{url}\"");

                var psi = new ProcessStartInfo(ytdlp.Value.Exe, sbArgs.ToString().Trim())
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                using var proc = Process.Start(psi);
                if (proc == null) return new VideoProbeResult(false, "Başlatılamadı", "");
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(22000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return new VideoProbeResult(false, "Zaman aşımı", "Video bilgisi alma zaman aşımına uğradı.");
                }
                var stdout = outTask.GetAwaiter().GetResult();
                _ = errTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
                    return new VideoProbeResult(false, "Video bilgisi alınamadı", "Bu sayfada desteklenen bir video akışı bulunamadı.");

                var lastLine = stdout.Trim().Split('\n').LastOrDefault(l => l.TrimStart().StartsWith('{')) ?? stdout;
                using var doc = JsonDocument.Parse(lastLine);
                var root = doc.RootElement;
                var title = root.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "Video") : "Video";
                var extractor = root.TryGetProperty("extractor_key", out var ep) ? (ep.GetString() ?? "Video") : "Video";
                var uploader = root.TryGetProperty("uploader", out var up) ? (up.GetString() ?? "") : "";
                double dur = root.TryGetProperty("duration", out var dp) && dp.ValueKind == JsonValueKind.Number ? dp.GetDouble() : 0;
                int height = root.TryGetProperty("height", out var hp) && hp.ValueKind == JsonValueKind.Number ? hp.GetInt32() : 0;

                // Discover all standard available heights from formats[]
                var heightsSet = new HashSet<int>();
                if (root.TryGetProperty("formats", out var fmtsArr) && fmtsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in fmtsArr.EnumerateArray())
                    {
                        if (f.TryGetProperty("height", out var fh) && fh.ValueKind == JsonValueKind.Number)
                        {
                            int h = fh.GetInt32();
                            if (h >= 240 && h <= 4320) heightsSet.Add(h);
                        }
                    }
                }
                if (height >= 240) heightsSet.Add(height);
                var availHeights = heightsSet.OrderByDescending(x => x).Take(6).ToList();

                long totalBytes = 0;
                if (root.TryGetProperty("requested_formats", out var rfArr) && rfArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rf in rfArr.EnumerateArray())
                    {
                        long sz = 0;
                        if (rf.TryGetProperty("filesize", out var fsp) && fsp.ValueKind == JsonValueKind.Number) sz = fsp.GetInt64();
                        else if (rf.TryGetProperty("filesize_approx", out var fap) && fap.ValueKind == JsonValueKind.Number) sz = fap.GetInt64();
                        else if (rf.TryGetProperty("tbr", out var tbrp) && tbrp.ValueKind == JsonValueKind.Number && dur > 0)
                            sz = (long)(tbrp.GetDouble() * 1000.0 / 8.0 * dur);
                        totalBytes += sz;
                        if (height == 0 && rf.TryGetProperty("height", out var rhp) && rhp.ValueKind == JsonValueKind.Number)
                            height = rhp.GetInt32();
                    }
                }
                else
                {
                    if (root.TryGetProperty("filesize", out var fsp) && fsp.ValueKind == JsonValueKind.Number) totalBytes = fsp.GetInt64();
                    else if (root.TryGetProperty("filesize_approx", out var fap) && fap.ValueKind == JsonValueKind.Number) totalBytes = fap.GetInt64();
                    else if (root.TryGetProperty("tbr", out var tbrp) && tbrp.ValueKind == JsonValueKind.Number && dur > 0)
                        totalBytes = (long)(tbrp.GetDouble() * 1000.0 / 8.0 * dur);
                }

                var parts = new List<string> { extractor };
                if (!string.IsNullOrWhiteSpace(uploader)) parts.Add(uploader);
                if (height > 0) parts.Add($"{height}p");
                if (dur > 0) parts.Add(FormatDuration(dur));
                if (totalBytes > 0) parts.Add($"~{FormatBytes(totalBytes)}");
                var summary = string.Join(" • ", parts);
                if (availHeights.Count > 1)
                    summary += "\nMevcut: " + string.Join(" · ", availHeights.Select(h => $"{h}p"));
                return new VideoProbeResult(true, $"▸ {title}", summary, "", availHeights, uploader);
            }
            catch (Exception ex)
            {
                return new VideoProbeResult(false, "İnceleme hatası", ex.Message);
            }
        });
    }

    // ------------------------------------------------------------------
    // 2. Video / HLS / MP3 / Spotify Single Track Download + Subtitle Sanitizer
    // ------------------------------------------------------------------
    private static string? PromptDownloadDirIfAsked(string defaultDir, string suggestedTitle)
    {
        if (!App.Settings.Data.AskDownloadLocation) return defaultDir;
        string? chosen = null;
        Application.Current.Dispatcher.Invoke(() =>
        {
            Directory.CreateDirectory(defaultDir);
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = $"İndirme Klasörünü Seç — {suggestedTitle}",
                InitialDirectory = Directory.Exists(defaultDir) ? defaultDir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            var owner = App.OpenWindows.FirstOrDefault(w => w.IsActive) ?? App.OpenWindows.FirstOrDefault();
            bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
            if (ok == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
                chosen = dlg.FolderName.Trim();
        });
        return chosen;
    }

    public DownloadItem StartVideoDownload(
        string url,
        string rawTitle,
        string referer,
        bool audioOnly = false,
        string? quality = null,
        bool? downloadSubs = null,
        bool isSearchQuery = false,
        string? customSubfolder = null,
        string? containerFormat = null,
        string? clipRange = null,
        bool allowPlaylist = false,
        string? extraCookie = null,
        string? extraUserAgent = null,
        IdmRequestContext? capturedSubCtx = null)
    {
        var fmtClean = (containerFormat ?? (audioOnly ? "mp3" : "mp4")).Trim().ToLowerInvariant();
        bool effectiveAudioOnly = audioOnly || fmtClean is "mp3" or "m4a" or "flac" or "opus" or "wav";
        var title = SanitizeName(rawTitle, effectiveAudioOnly ? "Sarki" : "Video");
        var baseDir = effectiveAudioOnly ? App.Settings.Data.DirMusic : App.Settings.Data.DirVideos;
        var destDir = string.IsNullOrWhiteSpace(customSubfolder) ? baseDir : Path.Combine(baseDir, SanitizeName(customSubfolder, "Liste"));
        if (string.IsNullOrWhiteSpace(customSubfolder))
        {
            var picked = PromptDownloadDirIfAsked(destDir, title);
            if (picked == null) return new DownloadItem { Title = title, Kind = fmtClean.ToUpperInvariant(), Status = "İptal edildi.", IsDone = true };
            destDir = picked;
        }
        Directory.CreateDirectory(destDir);

        var q = string.IsNullOrWhiteSpace(quality) ? App.Settings.Data.DefaultVideoQuality : quality;
        var subs = downloadSubs ?? App.Settings.Data.AutoDownloadSubtitles;

        var item = new DownloadItem { Title = title, Kind = fmtClean.ToUpperInvariant() };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            var ok = await RunYtDlpAsync(item, url, title, referer, destDir, effectiveAudioOnly, q, subs, isSearchQuery,
                extraUserAgent: extraUserAgent, extraCookie: extraCookie,
                containerFormat: fmtClean, clipRange: clipRange, allowPlaylist: allowPlaylist);
            if (ok && !effectiveAudioOnly && capturedSubCtx != null && capturedSubCtx.IncludeSubtitles && capturedSubCtx.SubtitleCandidates.Count > 0 &&
                !string.IsNullOrWhiteSpace(item.OutputPath) && File.Exists(item.OutputPath))
            {
                var outVideo = item.OutputPath;
                var subTmp = outVideo + ".aethersubs";
                try
                {
                    var dlSubs = await IdmSubtitleHelper.DownloadSubtitlesAsync(capturedSubCtx, null, subTmp, item.Cts.Token);
                    if (dlSubs.Count > 0)
                    {
                        var ff = FindTool("ffmpeg.exe");
                        string? muxed = !string.IsNullOrWhiteSpace(ff)
                            ? await IdmSubtitleHelper.EmbedSubtitlesIntoVideoAsync(ff, outVideo, dlSubs, item.Cts.Token)
                            : null;
                        if (!string.IsNullOrEmpty(muxed)) outVideo = muxed!;
                        IdmSubtitleHelper.SaveSidecarSubtitles(dlSubs, outVideo);
                        item.OutputPath = outVideo;
                        var sz = File.Exists(outVideo) ? new FileInfo(outVideo).Length : 0;
                        item.Status = $"✓ Tamamlandı ({FormatBytes(sz)} • {dlSubs.Count} altyazı gömüldü + eklendi)";
                    }
                }
                catch { }
                finally { try { if (Directory.Exists(subTmp)) Directory.Delete(subTmp, true); } catch { } }
            }
        });
        return item;
    }

    public DownloadItem StartLocalMediaConvert(string inputPath, string targetFormat)
    {
        var fmt = (targetFormat ?? "mp3").Trim().ToLowerInvariant();
        bool isAudio = fmt is "mp3" or "m4a" or "flac" or "opus" or "wav";
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var destDir = isAudio ? App.Settings.Data.DirMusic : App.Settings.Data.DirVideos;
        Directory.CreateDirectory(destDir);
        var outPath = Path.Combine(destDir, $"{SanitizeName(baseName, "donusturulen")}_converted.{fmt}");
        int n = 2;
        while (File.Exists(outPath))
            outPath = Path.Combine(destDir, $"{SanitizeName(baseName, "donusturulen")}_converted ({n++}).{fmt}");

        var item = new DownloadItem { Title = $"{baseName} → {fmt.ToUpperInvariant()}", Kind = "FFmpeg", Status = "Hazırlanıyor..." };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            try
            {
                var ffmpeg = FindTool("ffmpeg.exe") ?? await MediaToolsManager.EnsureFfmpegAsync(msg => { item.Status = msg; Log("INFO", msg); });
                if (string.IsNullOrEmpty(ffmpeg))
                {
                    item.IsError = true;
                    item.Status = "FFmpeg indirilemedi.";
                    return;
                }

                item.Status = $"FFmpeg ile {fmt.ToUpperInvariant()} dönüştürülüyor...";
                string extra = fmt switch
                {
                    "mp3" => "-vn -c:a libmp3lame -q:a 2",
                    "m4a" => "-vn -c:a aac -b:a 192k",
                    "flac" => "-vn -c:a flac",
                    "opus" => "-vn -c:a libopus -b:a 160k",
                    "wav" => "-vn -c:a pcm_s16le",
                    "gif" => "-vf \"fps=12,scale=640:-1:flags=lanczos\"",
                    "mkv" => "-c copy",
                    "webm" => "-c:v libvpx-vp9 -crf 30 -b:v 0 -c:a libopus",
                    _ => "-c:v libx264 -preset fast -crf 22 -c:a aac -b:a 192k -movflags +faststart"
                };
                var psi = new ProcessStartInfo(ffmpeg, $"-y -hide_banner -loglevel error -i \"{inputPath}\" {extra} \"{outPath}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) { item.IsError = true; item.Status = "FFmpeg başlatılamadı."; return; }
                var err = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                if (proc.ExitCode == 0 && File.Exists(outPath))
                {
                    item.Percent = 100;
                    item.IsDone = true;
                    item.OutputPath = outPath;
                    item.Status = $"✓ Dönüştürüldü ({FormatBytes(new FileInfo(outPath).Length)})";
                    Log("INFO", $"Dönüştürme tamamlandı: {outPath}");
                }
                else
                {
                    item.IsError = true;
                    item.Status = string.IsNullOrWhiteSpace(err) ? "Dönüştürme başarısız." : err.Trim().Split('\n')[0];
                }
            }
            catch (Exception ex)
            {
                item.IsError = true;
                item.Status = $"Hata: {ex.Message}";
            }
        });
        return item;
    }

    private async Task<bool> RunYtDlpAsync(
        DownloadItem item, string url, string title, string referer, string destDir,
        bool audioOnly, string quality, bool downloadSubs, bool isSearchQuery,
        string? extraUserAgent = null, string? extraCookie = null,
        string? containerFormat = null, string? clipRange = null, bool allowPlaylist = false)
    {
        var ytdlp = FindYtDlp();
        if (ytdlp == null)
        {
            item.Status = "yt-dlp otomatik indiriliyor...";
            var bootstrapped = await MediaToolsManager.EnsureYtDlpAsync(msg => { item.Status = msg; Log("INFO", msg); });
            if (bootstrapped != null) ytdlp = (bootstrapped, "");
        }
        var ffmpeg = FindTool("ffmpeg.exe");
        if (ffmpeg == null)
        {
            item.Status = "FFmpeg otomatik kuruluyor (ilk kez)...";
            ffmpeg = await MediaToolsManager.EnsureFfmpegAsync(msg => { item.Status = msg; Log("INFO", msg); });
        }
        if (ytdlp == null)
        {
            item.IsError = true;
            item.Status = "yt-dlp indirilemedi. İnternet bağlantısını kontrol edin.";
            Log("ERROR", "yt-dlp bulunamadı ve indirilemedi.");
            return false;
        }

        string prefix = title;
        int counter = 2;
        while (File.Exists(Path.Combine(destDir, $"{prefix}.mp4")) ||
               File.Exists(Path.Combine(destDir, $"{prefix}.mp3")) ||
               File.Exists(Path.Combine(destDir, $"{prefix}.mp4.part")))
        {
            prefix = $"{title} ({counter++})";
        }

        string targetInput = isSearchQuery ? $"ytsearch1:{url.Replace("\"", "").Trim()}" : url;
        bool isYt = isSearchQuery || url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                    url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
        bool isHls = !isSearchQuery && url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

        int frags = Math.Clamp(App.Settings.Data.ParallelFragments, 2, 16);
        var args = new StringBuilder();
        if (!string.IsNullOrEmpty(ytdlp.Value.PrefixArgs))
            args.Append(ytdlp.Value.PrefixArgs).Append(' ');

        args.Append($"--newline {(allowPlaylist ? "--yes-playlist" : "--no-playlist")} --concurrent-fragments {(isHls ? Math.Min(8, frags) : frags)} --retries 5 --fragment-retries 5 --file-access-retries 10 --socket-timeout 15 ");
        if (!isHls) args.Append("--http-chunk-size 10M ");
        args.Append(BuildNodeArgs());

        var cleanClip = (clipRange ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(cleanClip) && cleanClip.Contains('-'))
            args.Append($"--download-sections \"*{cleanClip.Replace("\"", "")}\" --force-keyframes-at-cuts ");

        if (!isYt && !string.IsNullOrEmpty(referer))
            args.Append($"--add-header \"Referer:{referer}\" ");
        if (!string.IsNullOrEmpty(extraUserAgent))
            args.Append($"--user-agent \"{extraUserAgent.Replace("\"", "")}\" ");
        if (!string.IsNullOrEmpty(extraCookie))
            args.Append($"--add-header \"Cookie:{extraCookie.Replace("\"", "")}\" ");

        if (ffmpeg != null)
            args.Append($"--ffmpeg-location \"{Path.GetDirectoryName(ffmpeg)}\" ");

        var fmtNorm = (containerFormat ?? (audioOnly ? "mp3" : "mp4")).Trim().ToLowerInvariant();
        var outTpl = allowPlaylist
            ? Path.Combine(destDir, "%(playlist_index,00)s - %(title).120s.%(ext)s")
            : Path.Combine(destDir, $"{prefix}.%(ext)s");
        if (audioOnly)
        {
            var audioFmt = fmtNorm is "mp3" or "m4a" or "flac" or "opus" or "wav" ? fmtNorm : "mp3";
            args.Append($"-f \"bestaudio/best\" -x --audio-format {audioFmt} --audio-quality 0 --add-metadata -o \"{outTpl}\" \"{targetInput}\"");
        }
        else
        {
            var videoFmt = fmtNorm is "mp4" or "mkv" or "webm" ? fmtNorm : "mp4";
            var qNorm = (quality ?? "").Trim().TrimEnd('p', 'P');
            string fmt = qNorm switch
            {
                "2160" => "bv*[height<=2160]+ba/b[height<=2160]/bv*+ba/b",
                "1440" => "bv*[height<=1440]+ba/b[height<=1440]/bv*+ba/b",
                "1080" => "bv*[height<=1080]+ba/b[height<=1080]/bv*+ba/b",
                "720" => "bv*[height<=720]+ba/b[height<=720]/bv*+ba/b",
                "480" => "bv*[height<=480]+ba/b[height<=480]/bv*+ba/b",
                "360" => "bv*[height<=360]+ba/b[height<=360]/bv*+ba/b",
                _ => "bv*+ba/b"
            };
            if (downloadSubs)
            {
                var langs = string.IsNullOrWhiteSpace(App.Settings.Data.SubtitleLangs) ? "tr,en" : App.Settings.Data.SubtitleLangs;
                args.Append($"--embed-subs --write-auto-subs --sub-langs \"{langs}\" --sub-format vtt/srt ");
            }
            args.Append($"-f \"{fmt}\" --merge-output-format {videoFmt} --remux-video {videoFmt} -o \"{outTpl}\" \"{targetInput}\"");
        }

        Log("INFO", $"İndirme başladı: {prefix}");
        item.Status = "yt-dlp başlatılıyor...";

        var psi = new ProcessStartInfo(ytdlp.Value.Exe, args.ToString())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        using var reg = item.Cts.Token.Register(() => { try { proc.Kill(true); } catch { } });
        var stderrTask = proc.StandardError.ReadToEndAsync();

        string lastErr = "";
        while (!proc.StandardOutput.EndOfStream)
        {
            var line = await proc.StandardOutput.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var pm = PctRe.Match(line);
            var fm = FragRe.Match(line);
            if (pm.Success || fm.Success)
            {
                int pct = fm.Success
                    ? Math.Clamp((int)(double.Parse(fm.Groups[1].Value, CultureInfo.InvariantCulture) / Math.Max(1, double.Parse(fm.Groups[2].Value, CultureInfo.InvariantCulture)) * 96), 4, 97)
                    : Math.Clamp((int)double.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture), 0, 97);
                var sp = SpeedRe.Match(line);
                var eta = EtaRe.Match(line);
                var extra = (sp.Success ? $" • {sp.Groups[1].Value}" : "") + (eta.Success ? $" • {eta.Groups[1].Value}" : "");
                item.Percent = pct;
                item.Status = $"İndiriliyor %{pct}{extra}";
            }
            else if (line.Contains("[Merger]") || line.Contains("[Fixup"))
            {
                item.Percent = 98;
                item.Status = "ffmpeg ile birleştiriliyor...";
            }
            else if (line.Contains("ERROR:"))
            {
                lastErr = line;
                Log("ERROR", line);
            }
        }

        var stderr = await stderrTask;
        await proc.WaitForExitAsync();

        if (item.Cts.IsCancellationRequested)
        {
            item.IsError = true;
            item.Status = "İptal edildi.";
            return false;
        }

        if (proc.ExitCode == 0)
        {
            // Sanitize any downloaded .vtt subtitle files to clean .srt (port of v1 _sanitize_sub_to_srt)
            if (!audioOnly && downloadSubs)
                ConvertDownloadedVttsToSrt(destDir, prefix);

            var expectedExt = "." + fmtNorm;
            var exactFile = Path.Combine(destDir, $"{prefix}{expectedExt}");
            string resolvedOut = exactFile;
            if (!File.Exists(resolvedOut))
            {
                try
                {
                    var match = Directory.GetFiles(destDir, $"{prefix}.*")
                        .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(File.GetLastWriteTimeUtc)
                        .FirstOrDefault();
                    resolvedOut = match ?? destDir;
                }
                catch { resolvedOut = destDir; }
            }
            item.OutputPath = resolvedOut;
            item.Percent = 100;
            item.IsDone = true;
            var sizeStr = File.Exists(resolvedOut) ? $" ({FormatBytes(new FileInfo(resolvedOut).Length)})" : "";
            item.Status = $"✓ Tamamlandı{sizeStr}";
            Log("SUCCESS", $"İndirildi: {item.OutputPath}");
            return true;
        }

        item.IsError = true;
        item.Status = !string.IsNullOrEmpty(lastErr) ? lastErr : (stderr.Split('\n').FirstOrDefault(l => l.Contains("ERROR:")) ?? $"Hata kodu ({proc.ExitCode})");
        return false;
    }

    public static void ConvertDownloadedVttsToSrt(string dir, string prefix)
    {
        try
        {
            foreach (var vtt in Directory.GetFiles(dir, $"{prefix}*.vtt"))
            {
                var srtPath = Path.ChangeExtension(vtt, ".srt");
                var clean = SanitizeVttToSrt(File.ReadAllText(vtt, Encoding.UTF8));
                File.WriteAllText(srtPath, clean, new UTF8Encoding(false));
                try { File.Delete(vtt); } catch { }
            }
        }
        catch { }
    }

    public static string SanitizeVttToSrt(string vtt)
    {
        var lines = vtt.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        int cue = 1;
        bool inNote = false;
        var buf = new List<string>();
        string? timeLine = null;

        void Flush()
        {
            if (timeLine == null || buf.Count == 0) { timeLine = null; buf.Clear(); return; }
            var text = string.Join("\n", buf).Trim();
            if (!string.IsNullOrEmpty(text))
            {
                sb.AppendLine(cue.ToString());
                sb.AppendLine(timeLine);
                sb.AppendLine(text);
                sb.AppendLine();
                cue++;
            }
            timeLine = null;
            buf.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Kind:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Language:", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase)) { inNote = true; continue; }
            if (string.IsNullOrEmpty(line)) { inNote = false; Flush(); continue; }
            if (inNote) continue;

            if (line.Contains("-->"))
            {
                Flush();
                var t = Regex.Replace(line, @"(\d{2}:\d{2}:\d{2})\.(\d{3})", "$1,$2");
                t = Regex.Replace(t, @"(?<!\d:)(\d{2}:\d{2})\.(\d{3})", "00:$1,$2");
                t = Regex.Replace(t, @"\s+(align|position|line|size):[^\s]+", "", RegexOptions.IgnoreCase);
                timeLine = t;
            }
            else if (timeLine != null)
            {
                var clean = Regex.Replace(line, @"<[^>]+>", "").Trim();
                if (!string.IsNullOrEmpty(clean) && (buf.Count == 0 || buf[^1] != clean))
                    buf.Add(clean);
            }
        }
        Flush();
        return sb.ToString();
    }

    // ------------------------------------------------------------------
    // 3. Universal Playlist / Album Batch MP3 Downloader (YouTube, YT Music, Spotify, SoundCloud, Bandcamp)
    // ------------------------------------------------------------------
    public record PlaylistProbeResult(string PlaylistTitle, List<(string Title, string Url)> Entries);

    public async Task<PlaylistProbeResult> ProbePlaylistAsync(string url)
    {
        var ytdlp = FindYtDlp();
        if (ytdlp == null) return new("Playlist", []);

        return await Task.Run(() =>
        {
            try
            {
                var args = $"{ytdlp.Value.PrefixArgs} --flat-playlist --dump-single-json --no-warnings {BuildNodeArgs()}\"{url}\"".Trim();
                var psi = new ProcessStartInfo(ytdlp.Value.Exe, args)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                    CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
                };
                using var proc = Process.Start(psi);
                if (proc == null) return new PlaylistProbeResult("Playlist", []);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(25000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return new PlaylistProbeResult("Playlist", []);
                }
                var stdout = outTask.GetAwaiter().GetResult();
                _ = errTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return new PlaylistProbeResult("Playlist", []);

                var lastLine = stdout.Trim().Split('\n').LastOrDefault(l => l.TrimStart().StartsWith('{')) ?? stdout;
                using var doc = JsonDocument.Parse(lastLine);
                var root = doc.RootElement;
                var plTitle = root.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "Playlist") : "Playlist";
                var entries = new List<(string Title, string Url)>();
                if (root.TryGetProperty("entries", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var t = el.TryGetProperty("title", out var et) ? (et.GetString() ?? "") : "";
                        var u = el.TryGetProperty("url", out var eu) ? (eu.GetString() ?? "") : "";
                        if (string.IsNullOrWhiteSpace(u) && el.TryGetProperty("webpage_url", out var wu)) u = wu.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(u) && !u.StartsWith("http") && url.Contains("youtube", StringComparison.OrdinalIgnoreCase))
                            u = $"https://www.youtube.com/watch?v={u}";
                        if (!string.IsNullOrWhiteSpace(u) && !string.Equals(t, "[Deleted video]", StringComparison.OrdinalIgnoreCase))
                            entries.Add((string.IsNullOrWhiteSpace(t) ? u : t, u));
                    }
                }
                return new PlaylistProbeResult(plTitle, entries);
            }
            catch { return new PlaylistProbeResult("Playlist", []); }
        });
    }

    public DownloadItem StartUniversalPlaylistMp3Download(string playlistTitle, List<(string Title, string Input, bool IsSearch)> tracks)
    {
        var cleanTitle = SanitizeName(playlistTitle, "Playlist");
        var destDir = Path.Combine(App.Settings.Data.DirMusic, cleanTitle);
        Directory.CreateDirectory(destDir);

        var item = new DownloadItem { Title = $"[MP3 Liste • {tracks.Count} Parça] {cleanTitle}", Kind = "MP3", OutputPath = destDir };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            var ytdlp = FindYtDlp();
            var ffmpeg = FindTool("ffmpeg.exe");
            if (ytdlp == null) { item.IsError = true; item.Status = "yt-dlp bulunamadı."; return; }

            int total = tracks.Count;
            int done = 0, ok = 0;
            using var sem = new SemaphoreSlim(3);
            var tasks = tracks.Select(async tr =>
            {
                bool acquired = false;
                try
                {
                    await sem.WaitAsync(item.Cts.Token);
                    acquired = true;
                    if (item.Cts.IsCancellationRequested) return;
                    var safeName = SanitizeName(tr.Title, "Sarki");
                    var outTpl = Path.Combine(destDir, $"{safeName}.%(ext)s");
                    var target = tr.IsSearch ? $"ytsearch1:{tr.Input.Replace("\"", "")}" : tr.Input;
                    var args = $"{ytdlp.Value.PrefixArgs} --no-playlist --retries 3 {BuildNodeArgs()}" +
                               (ffmpeg != null ? $"--ffmpeg-location \"{Path.GetDirectoryName(ffmpeg)}\" " : "") +
                               $"-f \"bestaudio[ext=m4a]/bestaudio/best\" -x --audio-format mp3 --audio-quality 2 --add-metadata -o \"{outTpl}\" \"{target}\"";
                    var psi = new ProcessStartInfo(ytdlp.Value.Exe, args.Trim())
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = false, RedirectStandardError = false
                    };
                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        using var reg = item.Cts.Token.Register(() => { try { p.Kill(true); } catch { } });
                        await p.WaitForExitAsync(item.Cts.Token);
                        if (p.ExitCode == 0) Interlocked.Increment(ref ok);
                    }
                }
                catch { }
                finally
                {
                    if (acquired)
                    {
                        int c = Interlocked.Increment(ref done);
                        item.Percent = Math.Min(99, (int)((double)c / Math.Max(1, total) * 100));
                        item.Status = $"Parça {c}/{total} (Başarılı: {ok})";
                        sem.Release();
                    }
                }
            }).ToArray();

            try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
            if (item.Cts.IsCancellationRequested) { item.IsError = true; item.Status = "İptal edildi."; return; }
            item.Percent = 100;
            item.IsDone = true;
            item.Status = $"✓ Liste tamamlandı ({ok}/{total} MP3)";
            Log("SUCCESS", $"MP3 Playlist indirildi: {destDir}");
        });

        return item;
    }

    public DownloadItem StartSpotifyPlaylistDownload(string playlistTitle, List<string> tracks) =>
        StartUniversalPlaylistMp3Download(playlistTitle, tracks.Select(t => (t, t, true)).ToList());

    // ------------------------------------------------------------------
    // 4. Direct File / E-Book / Subtitle / Audio Downloader (v1 GenericFileDownloadWorker)
    // ------------------------------------------------------------------
    // IDM-Grade HLS Master Playlist Quality Extractor (Native IdmHlsDownloader)
    // ------------------------------------------------------------------
    public async Task<List<HlsVariant>> ParseHlsVariantsAsync(string m3u8Url, string referer, string cookie = "")
    {
        try
        {
            var ctx = new IdmRequestContext
            {
                Url = m3u8Url,
                Referer = referer,
                Cookie = cookie,
                CookieHost = IdmRequestContext.HostOf(string.IsNullOrEmpty(referer) ? m3u8Url : referer)
            };
            var (master, _, _) = await IdmHlsDownloader.LoadPlaylistAsync(ctx, m3u8Url, CancellationToken.None);
            if (master == null || master.Variants.Count == 0) return [];
            return master.Variants
                .GroupBy(v => v.Height > 0 ? v.Height.ToString() : v.Url, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(x => x.Bandwidth).First())
                .OrderByDescending(v => v.Height)
                .ThenByDescending(v => v.Bandwidth)
                .ToList();
        }
        catch { return []; }
    }

    private static string FormatSpeed(double bps) =>
        bps >= 1_048_576 ? $"{bps / 1_048_576.0:0.0} MB/s" : (bps >= 1024 ? $"{bps / 1024.0:0} KB/s" : "...");

    private static IdmControl CreateIdmControl(DownloadItem item) => new()
    {
        IsPaused = () => item.IsPaused,
        WaitResumeAsync = ct => item.WaitIfPausedAsync(ct),
        SpeedLimitBytesPerSec = () => Math.Max(0, App.Settings.Data.IdmSpeedLimitKBps) * 1024L,
        MaxConnections = () => Math.Clamp(App.Settings.Data.ParallelFragments, 4, 16)
    };

    /// <summary>
    /// Scans Downloads &amp; Videos folders for interrupted .aetherdl sidecars so the user can resume them in 1 click after restart.
    /// </summary>
    public int RestoreInterruptedIdmDownloads()
    {
        int restored = 0;
        var dirs = new[] { App.Settings.Data.DownloadsDir, App.Settings.Data.DirVideos, App.Settings.Data.DirMusic }
            .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in dirs)
        {
            try
            {
                foreach (var sp in Directory.GetFiles(dir, "*.aetherdl"))
                {
                    var st = JsonSerializer.Deserialize<IdmSegmentedDownloader.StateDto>(File.ReadAllText(sp));
                    if (st == null || string.IsNullOrWhiteSpace(st.Url) || st.Length <= 0) continue;
                    var destFile = sp[..^".aetherdl".Length];
                    if (!File.Exists(IdmSegmentedDownloader.PartPath(destFile))) continue;

                    long done = st.Segments.Sum(s => Math.Max(0, s.Pos - s.Start));
                    int pct = Math.Clamp((int)(done * 100 / st.Length), 0, 99);
                    var item = new DownloadItem
                    {
                        Title = Path.GetFileName(destFile),
                        Kind = CategorizeByExtension(destFile),
                        OutputPath = destFile,
                        Percent = pct,
                        IsPaused = true,
                        Status = $"Yarım kaldı (%{pct}) — Devam etmek için ▸ tıkla",
                        ResumeUrl = st.Url
                    };
                    UiPost(() => Items.Add(item));
                    restored++;
                }
            }
            catch { }
        }
        return restored;
    }

    /// <summary>
    /// True IDM Native HLS Downloader: parallel segments + AES-128 decryption + separate audio track muxing into 1 MP4.
    /// Automatically falls back to yt-dlp for live streams or DRM-protected manifests.
    /// </summary>
    public DownloadItem StartIdmHlsDownload(IdmRequestContext ctx, string rawTitle, int targetHeight = 0, bool audioOnly = false)
    {
        var title = SanitizeName(rawTitle, audioOnly ? "Ses" : "Video");
        var defaultRoot = audioOnly ? App.Settings.Data.DirMusic : App.Settings.Data.DirVideos;
        var destDir = PromptDownloadDirIfAsked(defaultRoot, title);
        var defaultExt = audioOnly ? ".mp3" : ".mp4";
        var kind = audioOnly ? "MP3" : "Video";
        if (destDir == null) return new DownloadItem { Title = $"{title}{defaultExt}", Kind = kind, Status = "İptal edildi.", IsDone = true };
        Directory.CreateDirectory(destDir);
        var basePath = Path.Combine(destDir, title);
        if (audioOnly) ctx.IncludeSubtitles = false;
        var item = new DownloadItem { Title = $"{title}{defaultExt}", Kind = kind, OutputPath = basePath + defaultExt, Status = audioOnly ? "Ses akışı çözülüyor (IDM)..." : "HLS listesi çözülüyor (IDM)..." };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            var ctl = CreateIdmControl(item);
            var ffmpegPath = FindTool("ffmpeg.exe");
            var opt = new IdmHlsDownloader.Options(
                TargetHeight: targetHeight,
                OutputMp4: true,
                FfmpegPath: ffmpegPath,
                Workers: Math.Clamp(App.Settings.Data.ParallelFragments, 4, 16));

            var hls = new IdmHlsDownloader(ctx, basePath, opt, ctl, prog =>
            {
                if (prog.Phase == "playlist") { item.Status = "HLS listesi okunuyor..."; return; }
                if (prog.Phase == "mux") { item.Percent = 96; item.Status = audioOnly ? "Ses MP3 formatına dönüştürülüyor..." : "Ses ve görüntü birleştiriliyor (MP4)..."; return; }
                if (prog.Phase == "paused") { item.Status = $"Duraklatıldı (%{item.Percent})"; return; }
                int pct = prog.Fraction >= 0 ? Math.Clamp((int)(prog.Fraction * 95), 0, 95) : item.Percent;
                item.Percent = pct;
                var eta = prog.BytesPerSecond > 512 && prog.Total > prog.Downloaded
                    ? FormatEta((prog.Total - prog.Downloaded) / prog.BytesPerSecond) : "";
                item.Status = $"%{pct} • {FormatBytes(prog.Downloaded)} • {FormatSpeed(prog.BytesPerSecond)}" +
                              (string.IsNullOrEmpty(eta) ? "" : $" • {eta}") +
                              (prog.Connections > 1 ? $" • {prog.Connections}×" : "");
            });

            async Task AttachCapturedSubtitlesAfterFallbackAsync()
            {
                if (audioOnly || !ctx.IncludeSubtitles || ctx.SubtitleCandidates.Count == 0) return;
                var outVideo = item.OutputPath;
                if (string.IsNullOrWhiteSpace(outVideo) || !File.Exists(outVideo)) return;
                var subTmp = outVideo + ".aethersubs";
                try
                {
                    item.Status = $"Altyazılar indiriliyor ({ctx.SubtitleCandidates.Count} aday)...";
                    var subs = await IdmSubtitleHelper.DownloadSubtitlesAsync(ctx, null, subTmp, item.Cts.Token);
                    if (subs.Count > 0)
                    {
                        var ff = FindTool("ffmpeg.exe");
                        string? muxed = !string.IsNullOrWhiteSpace(ff)
                            ? await IdmSubtitleHelper.EmbedSubtitlesIntoVideoAsync(ff, outVideo, subs, item.Cts.Token)
                            : null;
                        bool emb = !string.IsNullOrEmpty(muxed);
                        if (emb) outVideo = muxed!;
                        IdmSubtitleHelper.SaveSidecarSubtitles(subs, outVideo);
                        item.OutputPath = outVideo;
                        item.Title = Path.GetFileName(outVideo);
                        var sz = File.Exists(outVideo) ? new FileInfo(outVideo).Length : 0;
                        item.Status = $"✓ Tamamlandı ({FormatBytes(sz)} • {subs.Count} altyazı{(emb ? " gömüldü + eklendi" : " eklendi")})";
                        Log("SUCCESS", $"Yakalanan {subs.Count} altyazı eklendi: {outVideo}");
                    }
                }
                catch { }
                finally { try { if (Directory.Exists(subTmp)) Directory.Delete(subTmp, true); } catch { } }
            }

            try
            {
                var res = await hls.RunAsync(item.Cts.Token);
                var finalPath = res.Path;
                if (audioOnly && !string.IsNullOrWhiteSpace(ffmpegPath) && File.Exists(ffmpegPath) && File.Exists(finalPath) &&
                    !finalPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    item.Percent = 98;
                    item.Status = "MP3 sesi çıkartılıyor (ffmpeg)...";
                    var mp3Path = IdmFileName.UniquePath(destDir, title, ".mp3");
                    var psi = new ProcessStartInfo(ffmpegPath, $"-y -hide_banner -loglevel error -i \"{finalPath}\" -vn -c:a libmp3lame -q:a 2 \"{mp3Path}\"")
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = false, RedirectStandardOutput = false
                    };
                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        using var killReg = item.Cts.Token.Register(() => { try { p.Kill(true); } catch { } });
                        await p.WaitForExitAsync(item.Cts.Token);
                        if (p.ExitCode == 0 && File.Exists(mp3Path) && new FileInfo(mp3Path).Length > 0)
                        {
                            try { File.Delete(finalPath); } catch { }
                            finalPath = mp3Path;
                        }
                        else
                        {
                            try { if (File.Exists(mp3Path)) File.Delete(mp3Path); } catch { }
                        }
                    }
                }
                item.OutputPath = finalPath;
                item.Title = Path.GetFileName(finalPath);
                item.Percent = 100;
                item.IsDone = true;
                var finalSize = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;
                var trackInfo = new List<string> { FormatBytes(finalSize) };
                if (!audioOnly && res.AudioCount > 0) trackInfo.Add($"{res.AudioCount} ses");
                if (!audioOnly && res.SubtitleCount > 0) trackInfo.Add(res.SubsEmbedded ? $"{res.SubtitleCount} altyazı gömüldü" : $"{res.SubtitleCount} altyazı eklendi");
                item.Status = string.IsNullOrEmpty(res.Warning)
                    ? (audioOnly ? $"✓ Tamamlandı — Sadece Ses ({FormatBytes(finalSize)})" : $"✓ Tamamlandı ({string.Join(" • ", trackInfo)})")
                    : $"✓ {res.Warning}";
                Log("SUCCESS", $"IDM HLS tamamlandı: {finalPath} ({string.Join(" • ", trackInfo)})");
            }
            catch (HttpRequestException hre) when (hre.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
            {
                // Cloudflare / strict CDN 403 -> seamlessly retry via yt-dlp with exact browser UA, Referer & Cookies!
                Log("WARN", $"IDM HLS 403 aldı, yt-dlp + tarayıcı başlıkları ile yeniden deneniyor...");
                item.Status = "403 koruması aşılıyor (yt-dlp)...";
                var qStr = targetHeight > 0 ? targetHeight.ToString() : "best";
                var ok = await RunYtDlpAsync(item, ctx.Url, title, ctx.Referer, destDir, audioOnly: audioOnly, quality: qStr, downloadSubs: !audioOnly && App.Settings.Data.AutoDownloadSubtitles, isSearchQuery: false,
                    extraUserAgent: ctx.UserAgent, extraCookie: ctx.Cookie);
                if (ok) await AttachCapturedSubtitlesAfterFallbackAsync();
            }
            catch (IdmNotSupportedException nse)
            {
                // Live broadcast or special playlist -> hand off seamlessly to yt-dlp
                Log("INFO", $"Yerel HLS desteklemiyor ({nse.Message}), yt-dlp devralıyor...");
                item.Status = "yt-dlp devralıyor...";
                var qStr = targetHeight > 0 ? targetHeight.ToString() : "best";
                var ok = await RunYtDlpAsync(item, ctx.Url, title, ctx.Referer, destDir, audioOnly: audioOnly, quality: qStr, downloadSubs: !audioOnly && App.Settings.Data.AutoDownloadSubtitles, isSearchQuery: false,
                    extraUserAgent: ctx.UserAgent, extraCookie: ctx.Cookie);
                if (ok) await AttachCapturedSubtitlesAfterFallbackAsync();
            }
            catch (Exception ex)
            {
                item.IsError = true;
                item.Status = item.Cts.IsCancellationRequested ? "İptal edildi." : $"Hata: {ex.Message}";
                if (item.Cts.IsCancellationRequested) IdmHlsDownloader.DeleteArtifacts(basePath);
            }
        });
        return item;
    }

    /// <summary>
    /// True IDM Dynamic Multi-Connection Segmented HTTP Downloader with ETag-validated .aetherdl resume &amp; Cookie hand-off.
    /// </summary>
    public DownloadItem StartIdmDirectDownload(IdmRequestContext ctx, string rawTitle, string kind, string? targetDir = null)
    {
        var safeTitle = SanitizeName(rawTitle, "Dosya");
        var defaultDir = targetDir ?? (kind is "MP4" or "Video" ? App.Settings.Data.DirVideos
            : (kind == "EBOOK" ? App.Settings.Data.DirEbooks
            : (kind == "AUDIO" ? App.Settings.Data.DirMusic : App.Settings.Data.DownloadsDir)));
        var destDir = targetDir != null ? targetDir : PromptDownloadDirIfAsked(defaultDir, safeTitle);
        if (destDir == null) return new DownloadItem { Title = safeTitle, Kind = kind, Status = "İptal edildi.", IsDone = true };
        Directory.CreateDirectory(destDir);
        var item = new DownloadItem { Title = safeTitle, Kind = kind, OutputPath = destDir, Status = "Sunucu sorgulanıyor (IDM)..." };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            string? outFile = null;
            try
            {
                var ct = item.Cts.Token;
                var probe = await IdmSegmentedDownloader.ProbeAsync(ctx, ct);
                if (!probe.Ok && probe.Status == System.Net.HttpStatusCode.Forbidden)
                {
                    // Retry without Referer if CDN rejects hotlink referer, or hand off to yt-dlp for video streams
                    var altCtx = ctx.Clone();
                    altCtx.Referer = "";
                    var altProbe = await IdmSegmentedDownloader.ProbeAsync(altCtx, ct);
                    if (altProbe.Ok) { ctx = altCtx; probe = altProbe; }
                    else if (kind is "MP4" or "Video" or "WEBM" or "MEDIA")
                    {
                        Log("WARN", "Doğrudan akış 403 döndü, yt-dlp devralıyor...");
                        item.Status = "403 koruması aşılıyor (yt-dlp)...";
                        await RunYtDlpAsync(item, ctx.Url, safeTitle, ctx.Referer, destDir, audioOnly: false, quality: "best", downloadSubs: App.Settings.Data.AutoDownloadSubtitles, isSearchQuery: false,
                            extraUserAgent: ctx.UserAgent, extraCookie: ctx.Cookie);
                        return;
                    }
                }
                if (!probe.Ok)
                {
                    item.IsError = true;
                    item.Status = $"Hata: {probe.Error}";
                    return;
                }

                // Resolve exact filename & extension from Content-Disposition / URL / Content-Type
                string resolvedName = !string.IsNullOrWhiteSpace(rawTitle) && rawTitle != "Dosya" && rawTitle != "Video"
                    ? safeTitle
                    : (string.IsNullOrWhiteSpace(probe.FileName) ? safeTitle : Path.GetFileNameWithoutExtension(probe.FileName));
                string ext = Path.GetExtension(probe.FileName);
                if (string.IsNullOrWhiteSpace(ext) || ext.Length > 6) ext = IdmFileName.ExtFromContentType(probe.ContentType);
                if (string.IsNullOrWhiteSpace(ext))
                    ext = kind is "MP4" or "Video" ? ".mp4" : (kind == "EBOOK" ? ".pdf" : (kind == "SUB" ? ".srt" : (kind == "AUDIO" ? ".mp3" : ".bin")));

                outFile = IdmFileName.UniquePath(destDir, IdmFileName.Sanitize(resolvedName), ext);
                item.OutputPath = outFile;
                item.Title = Path.GetFileName(outFile);
                item.Kind = CategorizeByExtension(outFile);

                var ctl = CreateIdmControl(item);
                var sw = Stopwatch.StartNew();
                var dl = new IdmSegmentedDownloader(ctx, outFile, ctl, prog =>
                {
                    if (prog.Phase == "paused") { item.Status = $"Duraklatıldı (%{item.Percent})"; return; }
                    if (prog.Total > 0)
                    {
                        int pct = Math.Clamp((int)(prog.Fraction * 100), 0, 99);
                        var eta = prog.BytesPerSecond > 512 ? FormatEta((prog.Total - prog.Downloaded) / prog.BytesPerSecond) : "";
                        item.Percent = pct;
                        item.Status = $"%{pct} • {FormatBytes(prog.Downloaded)}/{FormatBytes(prog.Total)} • {FormatSpeed(prog.BytesPerSecond)}" +
                                      (string.IsNullOrEmpty(eta) ? "" : $" • {eta}") +
                                      (prog.Connections > 1 ? $" • {prog.Connections}×" : "");
                    }
                    else
                    {
                        item.Status = $"{FormatBytes(prog.Downloaded)} • {FormatSpeed(prog.BytesPerSecond)}";
                    }
                });

                var finalPath = await dl.RunAsync(probe, ct);
                string subNote = "";
                if (DownloadItem.NormalizeCategory(item.Kind) == "Video" && ctx.IncludeSubtitles && ctx.SubtitleCandidates.Count > 0)
                {
                    var subTmp = finalPath + ".aethersubs";
                    try
                    {
                        item.Status = "Altyazılar indiriliyor & videoya gömülüyor...";
                        var subs = await IdmSubtitleHelper.DownloadSubtitlesAsync(ctx, null, subTmp, ct);
                        if (subs.Count > 0)
                        {
                            var ffmpeg = FindTool("ffmpeg.exe");
                            string? muxedPath = !string.IsNullOrWhiteSpace(ffmpeg)
                                ? await IdmSubtitleHelper.EmbedSubtitlesIntoVideoAsync(ffmpeg, finalPath, subs, ct)
                                : null;
                            bool embedded = !string.IsNullOrEmpty(muxedPath);
                            if (embedded) finalPath = muxedPath!;
                            IdmSubtitleHelper.SaveSidecarSubtitles(subs, finalPath);
                            subNote = embedded ? $" • {subs.Count} altyazı gömüldü + eklendi" : $" • {subs.Count} altyazı eklendi";
                        }
                    }
                    catch { }
                    finally { try { if (Directory.Exists(subTmp)) Directory.Delete(subTmp, true); } catch { } }
                }
                item.OutputPath = finalPath;
                item.Percent = 100;
                item.IsDone = true;
                long sz = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;
                double avgMb = sz / 1_048_576.0 / Math.Max(0.1, sw.Elapsed.TotalSeconds);
                item.Status = $"✓ Tamamlandı ({FormatBytes(sz)} • ort. {avgMb:0.0} MB/s{subNote})";
                Log("SUCCESS", $"IDM indirme tamamlandı: {finalPath}{subNote}");
            }
            catch (Exception ex)
            {
                item.IsError = true;
                item.Status = item.Cts.IsCancellationRequested ? "İptal edildi." : $"Hata: {ex.Message}";
                if (item.Cts.IsCancellationRequested && outFile != null)
                    IdmSegmentedDownloader.DeleteArtifacts(outFile);
            }
        });
        return item;
    }

    public DownloadItem StartDirectFileDownload(string url, string rawTitle, string kind, string referer, string? targetDir = null, string cookie = "")
    {
        var ctx = new IdmRequestContext
        {
            Url = url,
            Referer = referer,
            Cookie = cookie,
            CookieHost = IdmRequestContext.HostOf(string.IsNullOrEmpty(referer) ? url : referer)
        };
        return StartIdmDirectDownload(ctx, rawTitle, kind, targetDir);
    }

    private static string GetUniqueFilePath(string dir, string baseName, string ext)
    {
        var candidate = Path.Combine(dir, $"{baseName}{ext}");
        if (!File.Exists(candidate)) return candidate;
        for (int n = 2; n < 999; n++)
        {
            var next = Path.Combine(dir, $"{baseName} ({n}){ext}");
            if (!File.Exists(next)) return next;
        }
        return Path.Combine(dir, $"{baseName}_{DateTime.Now:HHmmss}{ext}");
    }

    private static string FormatEta(double remainingSeconds)
    {
        if (double.IsNaN(remainingSeconds) || double.IsInfinity(remainingSeconds) || remainingSeconds <= 0) return "";
        if (remainingSeconds >= 3600)
        {
            var ts = TimeSpan.FromSeconds(Math.Min(remainingSeconds, 359999));
            return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
        var t = TimeSpan.FromSeconds(remainingSeconds);
        return $"{t.Minutes:D2}:{t.Seconds:D2}";
    }

    // ------------------------------------------------------------------
    // IDM-Style Split Video + Audio Muxer (Uses full IdmRequestContext: Cookies + Real UA + Referer + FFmpeg mux!)
    // ------------------------------------------------------------------
    public DownloadItem StartMuxedAvDownload(string videoUrl, string audioUrl, string rawTitle, string referer, string? userAgent = null, string? videoCookie = null, string? audioCookie = null)
    {
        var destDir = App.Settings.Data.DirVideos;
        Directory.CreateDirectory(destDir);
        var title = SanitizeName(rawTitle, "Video");
        var outFile = GetUniqueFilePath(destDir, title, ".mp4");
        var item = new DownloadItem { Title = Path.GetFileName(outFile), Kind = "Video", OutputPath = outFile, Status = "Ses + Görüntü indiriliyor (IDM)..." };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            var tmpVid = outFile + ".vid.tmp";
            var tmpAud = outFile + ".aud.tmp";
            try
            {
                var ct = item.Cts.Token;
                var ua = string.IsNullOrWhiteSpace(userAgent) ? IdmHttp.DefaultUserAgent : userAgent;
                async Task DownloadTrackAsync(string trackUrl, string? trackCookie, string destPath, int pctBase, int pctSpan, string label)
                {
                    var tCtx = new IdmRequestContext
                    {
                        Url = trackUrl,
                        Referer = referer,
                        UserAgent = ua,
                        Cookie = trackCookie ?? "",
                        CookieHost = IdmRequestContext.HostOf(trackUrl)
                    };
                    var (resp, _) = await IdmHttp.SendAsync(tCtx, trackUrl, null, null, ct);
                    if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden && !string.IsNullOrEmpty(referer))
                    {
                        resp.Dispose();
                        tCtx.Referer = "";
                        (resp, _) = await IdmHttp.SendAsync(tCtx, trackUrl, null, null, ct);
                    }
                    using (resp)
                    {
                        resp.EnsureSuccessStatusCode();
                        var total = resp.Content.Headers.ContentLength ?? 0;
                        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                        await using var fs = File.Create(destPath);
                        var buf = new byte[65536];
                        long read = 0;
                        int n;
                        while ((n = await stream.ReadAsync(buf, ct)) > 0)
                        {
                            await item.WaitIfPausedAsync(ct);
                            await fs.WriteAsync(buf.AsMemory(0, n), ct);
                            read += n;
                            if (total > 0)
                            {
                                int p = pctBase + Math.Clamp((int)(read * pctSpan / total), 0, pctSpan);
                                item.Percent = p;
                                item.Status = $"{label} %{p} ({FormatBytes(read)} / {FormatBytes(total)})";
                            }
                        }
                    }
                }

                await DownloadTrackAsync(videoUrl, videoCookie, tmpVid, 0, 72, "Görüntü indiriliyor");
                await DownloadTrackAsync(audioUrl, audioCookie, tmpAud, 72, 20, "Ses indiriliyor");

                var ffmpeg = FindTool("ffmpeg.exe");
                if (ffmpeg == null)
                {
                    File.Move(tmpVid, outFile, overwrite: true);
                    item.Percent = 100;
                    item.IsDone = true;
                    item.Status = "✓ Görüntü indirildi (ffmpeg eksik olduğu için ses birleştirilemedi)";
                    return;
                }

                item.Percent = 94;
                item.Status = "Ses ve görüntü birleştiriliyor (MP4)...";
                var psi = new ProcessStartInfo(ffmpeg, $"-y -hide_banner -loglevel error -i \"{tmpVid}\" -i \"{tmpAud}\" -c copy -movflags +faststart \"{outFile}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardError = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    using var killReg = ct.Register(() => { try { proc.Kill(true); } catch { } });
                    await proc.WaitForExitAsync(ct);
                }

                if (File.Exists(outFile) && new FileInfo(outFile).Length > 0)
                {
                    item.Percent = 100;
                    item.IsDone = true;
                    item.Status = $"✓ Tamamlandı — Ses+Görüntü ({FormatBytes(new FileInfo(outFile).Length)})";
                    Log("SUCCESS", $"IDM Ses+Görüntü birleştirildi: {outFile}");
                }
                else
                {
                    item.IsError = true;
                    item.Status = "Ses ve görüntü birleştirilemedi.";
                }
            }
            catch (Exception ex)
            {
                item.IsError = true;
                item.Status = item.Cts.IsCancellationRequested ? "İptal edildi." : $"Hata: {ex.Message}";
            }
            finally
            {
                try { if (File.Exists(tmpVid)) File.Delete(tmpVid); } catch { }
                try { if (File.Exists(tmpAud)) File.Delete(tmpAud); } catch { }
            }
        });
        return item;
    }

    // ------------------------------------------------------------------
    // 5. Manhwa / Manga Single Chapter & Batch Series CBZ Downloader
    // ------------------------------------------------------------------
    private static string? DetectImageExtension(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 12) return null;
        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return ".png";
        // WEBP: RIFF....WEBP
        if (bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
            bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return ".webp";
        // GIF: GIF87a / GIF89a
        if (bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == '8') return ".gif";
        // BMP
        if (bytes[0] == 'B' && bytes[1] == 'M') return ".bmp";
        // AVIF / HEIF: ....ftypavif / ftypmif1
        if (bytes[4] == 'f' && bytes[5] == 't' && bytes[6] == 'y' && bytes[7] == 'p') return ".avif";
        return null;
    }

    private static async Task<(byte[]? Bytes, string? Ext)> DownloadImageBytesSafeAsync(
        string url,
        string referer,
        string? cookieHeader,
        string? userAgent,
        Func<string, CancellationToken, Task<byte[]?>>? browserFetchFallback,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)) return (null, null);

        // Handle data:image/...;base64,... (from <canvas> readers)
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = url.IndexOf(',');
            if (comma > 0)
            {
                try
                {
                    var raw = Convert.FromBase64String(url[(comma + 1)..]);
                    var ext = DetectImageExtension(raw);
                    if (ext != null) return (raw, ext);
                }
                catch { }
            }
            return (null, null);
        }

        static bool IsSameSite(string urlA, string urlB)
        {
            if (!Uri.TryCreate(urlA, UriKind.Absolute, out var a) || !Uri.TryCreate(urlB, UriKind.Absolute, out var b)) return false;
            var ha = a.Host.ToLowerInvariant();
            var hb = b.Host.ToLowerInvariant();
            if (ha == hb) return true;
            var pa = ha.Split('.');
            var pb = hb.Split('.');
            return pa.Length >= 2 && pb.Length >= 2 && pa[^1] == pb[^1] && pa[^2] == pb[^2];
        }

        async Task<(byte[]? Bytes, string? Ext)> TryHttp(string? customReferer, bool sendCookie)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(25));
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8");
                req.Headers.TryAddWithoutValidation("Accept-Language", "tr-TR,tr;q=0.9,en-US;q=0.8,en;q=0.7");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "image");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "no-cors");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", IsSameSite(url, customReferer ?? referer) ? "same-site" : "cross-site");
                if (!string.IsNullOrWhiteSpace(userAgent))
                {
                    req.Headers.Remove("User-Agent");
                    req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
                }
                if (sendCookie && !string.IsNullOrWhiteSpace(cookieHeader) && IsSameSite(url, customReferer ?? referer))
                    req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                if (!string.IsNullOrWhiteSpace(customReferer))
                    req.Headers.TryAddWithoutValidation("Referer", customReferer);
                using var resp = await SharedHttp.SendAsync(req, cts.Token);
                if (!resp.IsSuccessStatusCode) return (null, null);
                var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token);
                var ext = DetectImageExtension(bytes);
                if (ext == null) return (null, null); // Reject Cloudflare HTML / error pages!
                return (bytes, ext);
            }
            catch { return (null, null); }
        }

        // 1) Primary HTTP with exact chapter Referer + same-site Cookie
        var r1 = await TryHttp(referer, sendCookie: true);
        if (r1.Bytes != null) return r1;

        // 2) Retry with site root Origin Referer (e.g. https://asuracomic.net/) & no foreign cookie
        if (Uri.TryCreate(referer, UriKind.Absolute, out var refUri))
        {
            var rootRef = $"{refUri.Scheme}://{refUri.Host}/";
            if (!string.Equals(rootRef, referer, StringComparison.OrdinalIgnoreCase))
            {
                var rOrigin = await TryHttp(rootRef, sendCookie: false);
                if (rOrigin.Bytes != null) return rOrigin;
            }
        }

        // 3) Retry without Referer & without Cookie (for CDNs that block hotlink Referers)
        if (!string.IsNullOrWhiteSpace(referer))
        {
            var r2 = await TryHttp(null, sendCookie: false);
            if (r2.Bytes != null) return r2;
        }

        // 4) Live WebView2 in-page fetch fallback (inherits exact Cloudflare cf_clearance & browser session)
        if (browserFetchFallback != null && !ct.IsCancellationRequested)
        {
            try
            {
                var b = await browserFetchFallback(url, ct);
                var ext = DetectImageExtension(b);
                if (b != null && ext != null) return (b, ext);
            }
            catch { }
        }

        return (null, null);
    }

    private static async Task<(byte[]? Bytes, string? Ext)> DownloadImageWithRetryAsync(
        string url, string referer, string? cookieHeader, string? userAgent,
        Func<string, CancellationToken, Task<byte[]?>>? browserFetchFallback, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var res = await DownloadImageBytesSafeAsync(url, referer, cookieHeader, userAgent, browserFetchFallback, ct);
            if (res.Bytes != null) return res;
            if (attempt < 3 && !ct.IsCancellationRequested)
                try { await Task.Delay(350 * attempt, ct); } catch { break; }
        }
        return (null, null);
    }

    private static void WriteComicInfoXml(string dir, string series, string title, int pageCount, string? webUrl)
    {
        try
        {
            string Esc(string? s) => System.Security.SecurityElement.Escape(s ?? "") ?? "";
            var xml =
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <ComicInfo xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
                  <Series>{Esc(series)}</Series>
                  <Title>{Esc(title)}</Title>
                  <PageCount>{pageCount}</PageCount>
                  <Web>{Esc(webUrl)}</Web>
                  <Notes>Aether Browser Kitap İndirici tarafından oluşturuldu</Notes>
                </ComicInfo>
                """;
            File.WriteAllText(Path.Combine(dir, "ComicInfo.xml"), xml, new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>
    /// Pure-C# zero-dependency multi-page PDF compiler: embeds every image page at its exact aspect ratio.
    /// </summary>
    private static void BuildPdfFromImageDir(string imageDir, string pdfPath)
    {
        var files = Directory.GetFiles(imageDir)
            .Where(f => !f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0) throw new InvalidOperationException("PDF için görsel bulunamadı.");

        var pages = new List<(byte[] Jpeg, int W, int H)>();
        foreach (var f in files)
        {
            try
            {
                var raw = File.ReadAllBytes(f);
                using var ms = new MemoryStream(raw);
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                    ms,
                    System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                if (dec.Frames.Count == 0) continue;
                var frame = dec.Frames[0];
                int w = frame.PixelWidth;
                int h = frame.PixelHeight;
                if (w <= 0 || h <= 0) continue;

                byte[] jpgBytes;
                if (DetectImageExtension(raw) == ".jpg")
                {
                    jpgBytes = raw;
                }
                else
                {
                    var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 88 };
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
                    using var outMs = new MemoryStream();
                    enc.Save(outMs);
                    jpgBytes = outMs.ToArray();
                }
                pages.Add((jpgBytes, w, h));
            }
            catch { }
        }
        if (pages.Count == 0) throw new InvalidOperationException("Geçerli görsel sayfası dönüştürülemedi.");

        // Minimal, spec-compliant PDF 1.4 writer with DCTDecode image XObjects
        using var fs = new FileStream(pdfPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var offsets = new List<long> { 0 }; // obj 0 (free)
        void WriteAscii(string s)
        {
            var b = Encoding.ASCII.GetBytes(s);
            fs.Write(b, 0, b.Length);
        }

        WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // Obj 1: Catalog, Obj 2: Pages, then for each page i:
        // imgObj = 3 + i*3, contentObj = 4 + i*3, pageObj = 5 + i*3
        var pageObjIds = Enumerable.Range(0, pages.Count).Select(i => 5 + i * 3).ToList();

        // Obj 1: Catalog
        offsets.Add(fs.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // Obj 2: Pages
        offsets.Add(fs.Position);
        WriteAscii($"2 0 obj\n<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ", pageObjIds.Select(id => $"{id} 0 R"))}] >>\nendobj\n");

        for (int i = 0; i < pages.Count; i++)
        {
            var (jpg, pw, ph) = pages[i];
            int imgId = 3 + i * 3;
            int cntId = 4 + i * 3;
            int pgId  = 5 + i * 3;

            // Normalize page width to 595 pt (A4 width) preserving exact image aspect ratio
            double ptW = 595.0;
            double ptH = Math.Max(100.0, ptW * ph / Math.Max(1, pw));
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string sW = ptW.ToString("0.##", inv);
            string sH = ptH.ToString("0.##", inv);

            // Image XObject
            offsets.Add(fs.Position);
            WriteAscii($"{imgId} 0 obj\n<< /Type /XObject /Subtype /Image /Width {pw} /Height {ph} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpg.Length} >>\nstream\n");
            fs.Write(jpg, 0, jpg.Length);
            WriteAscii("\nendstream\nendobj\n");

            // Page Content Stream
            var contentStr = $"q\n{sW} 0 0 {sH} 0 0 cm\n/Im0 Do\nQ\n";
            var contentBytes = Encoding.ASCII.GetBytes(contentStr);
            offsets.Add(fs.Position);
            WriteAscii($"{cntId} 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
            fs.Write(contentBytes, 0, contentBytes.Length);
            WriteAscii("endstream\nendobj\n");

            // Page Object
            offsets.Add(fs.Position);
            WriteAscii($"{pgId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {sW} {sH}] /Resources << /XObject << /Im0 {imgId} 0 R >> >> /Contents {cntId} 0 R >>\nendobj\n");
        }

        long xrefPos = fs.Position;
        WriteAscii($"xref\n0 {offsets.Count}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            WriteAscii($"{offsets[i]:D10} 00000 n \n");

        WriteAscii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }

    public async Task<List<(string Title, string Url)>> FetchMangaDexChaptersAsync(string titleUrl)
    {
        var result = new List<(string Title, string Url)>();
        var m = Regex.Match(titleUrl ?? "", @"mangadex\.org/title/([0-9a-f\-]{36})", RegexOptions.IgnoreCase);
        if (!m.Success) return result;
        var mangaId = m.Groups[1].Value;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int offset = 0; offset < 5000; offset += 100)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var api = $"https://api.mangadex.org/manga/{mangaId}/feed?limit=100&offset={offset}&translatedLanguage[]=tr&translatedLanguage[]=en&order[chapter]=asc&contentRating[]=safe&contentRating[]=suggestive&contentRating[]=erotica";
                var json = await SharedHttp.GetStringAsync(api, cts.Token);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var arr) || arr.ValueKind != System.Text.Json.JsonValueKind.Array || arr.GetArrayLength() == 0)
                    break;

                int added = 0;
                foreach (var ch in arr.EnumerateArray())
                {
                    var id = ch.TryGetProperty("id", out var idp) ? (idp.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    var attr = ch.GetProperty("attributes");
                    var num = attr.TryGetProperty("chapter", out var np) && np.ValueKind == System.Text.Json.JsonValueKind.String ? (np.GetString() ?? "") : "";
                    var tit = attr.TryGetProperty("title", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.String ? (tp.GetString() ?? "") : "";
                    var lang = attr.TryGetProperty("translatedLanguage", out var lp) && lp.ValueKind == System.Text.Json.JsonValueKind.String ? (lp.GetString() ?? "") : "";
                    var key = $"{lang}:{num}:{id}";
                    if (!seen.Add(key)) continue;
                    var label = $"[{lang.ToUpperInvariant()}] Bölüm {(string.IsNullOrWhiteSpace(num) ? "?" : num)}" + (string.IsNullOrWhiteSpace(tit) ? "" : $" — {tit}");
                    result.Add((label, $"https://mangadex.org/chapter/{id}"));
                    added++;
                }
                if (added == 0 || arr.GetArrayLength() < 100) break;
            }
            catch { break; }
        }
        return result;
    }

    private static async Task<List<string>> FetchMangaDexChapterImagesAsync(string chapterUrl, CancellationToken ct)
    {
        var m = Regex.Match(chapterUrl ?? "", @"mangadex\.org/chapter/([0-9a-f\-]{36})", RegexOptions.IgnoreCase);
        if (!m.Success) return [];
        try
        {
            var id = m.Groups[1].Value;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            var json = await SharedHttp.GetStringAsync($"https://api.mangadex.org/at-home/server/{id}", cts.Token);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var baseUrl = doc.RootElement.GetProperty("baseUrl").GetString() ?? "";
            var ch = doc.RootElement.GetProperty("chapter");
            var hash = ch.GetProperty("hash").GetString() ?? "";
            var list = new List<string>();
            if (ch.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var f in dataArr.EnumerateArray())
                    if (f.GetString() is string fn && !string.IsNullOrWhiteSpace(fn))
                        list.Add($"{baseUrl}/data/{hash}/{fn}");
            }
            return list;
        }
        catch { return []; }
    }

    private static string ExtractNextJsRscPayload(string html)
    {
        // Fast O(N) non-backtracking scanner for Next.js App Router self.__next_f.push([1, "..."]) chunks
        var sb = new StringBuilder();
        const string marker = "__next_f.push(";
        int pos = 0;
        while (pos < html.Length)
        {
            int idx = html.IndexOf(marker, pos, StringComparison.Ordinal);
            if (idx < 0) break;
            int p = idx + marker.Length;
            int limit = Math.Min(html.Length, p + 40);
            int quoteStart = -1;
            while (p < limit)
            {
                if (html[p] == '"') { quoteStart = p + 1; break; }
                p++;
            }
            if (quoteStart < 0) { pos = idx + marker.Length; continue; }

            int i = quoteStart;
            while (i < html.Length)
            {
                char c = html[i];
                if (c == '\\' && i + 1 < html.Length)
                {
                    char nx = html[i + 1];
                    switch (nx)
                    {
                        case '"': sb.Append('"'); break;
                        case '/': sb.Append('/'); break;
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': break;
                        case 't': sb.Append('\t'); break;
                        default: sb.Append('\\').Append(nx); break;
                    }
                    i += 2;
                }
                else if (c == '"')
                {
                    i++;
                    break;
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            pos = i;
        }
        return sb.ToString();
    }

    private static List<string> ExtractChapterImagesFromHtml(string html, string chapterUrl)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Uri.TryCreate(chapterUrl, UriKind.Absolute, out var baseUri);

        static bool IsBadImg(string u) =>
            u.Contains("logo", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("avatar", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("gravatar", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("favicon", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("banner", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("loading.gif", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("loader.gif", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("spinner", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("discord", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("patreon", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("ko-fi", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("paypal", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("/ads/", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("/icon", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("icon.", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("-icon", StringComparison.OrdinalIgnoreCase) ||
            u.Contains("_icon", StringComparison.OrdinalIgnoreCase);

        void TryAddTo(List<string> target, HashSet<string> targetSeen, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var s = System.Net.WebUtility.HtmlDecode(raw)
                .Replace("\\u002F", "/", StringComparison.OrdinalIgnoreCase)
                .Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase)
                .Replace("\\/", "/")
                .Trim();
            if (string.IsNullOrWhiteSpace(s) || s.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            if (s.StartsWith("//")) s = (baseUri?.Scheme ?? "https") + ":" + s;
            else if (!s.StartsWith("http", StringComparison.OrdinalIgnoreCase) && baseUri != null && Uri.TryCreate(baseUri, s, out var abs))
                s = abs.AbsoluteUri;
            if (!s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            if (IsBadImg(s)) return;
            if (targetSeen.Add(s)) target.Add(s);
        }

        void TryAdd(string raw) => TryAddTo(list, seen, raw);

        // Reassemble Next.js App Router streamed RSC chunks via O(N) non-backtracking scanner
        string combinedSource = html;
        if (html.Contains("__next_f", StringComparison.OrdinalIgnoreCase))
        {
            var rsc = ExtractNextJsRscPayload(html);
            if (rsc.Length > 0)
                combinedSource = rsc + "\n" + html;
        }

        // CRITICAL: HtmlDecode FIRST so Astro <astro-island props="{&quot;pages&quot;:[...]}">
        // and Inertia <div data-page="{&quot;props&quot;:...}"> turn into real JSON quotes!
        var decodedHtml = System.Net.WebUtility.HtmlDecode(combinedSource);

        // Normalize single/double/triple-escaped JS & Next.js RSC strings (\" / \\\" -> ", \/ / \\\/ -> /)
        var normHtml = Regex.Replace(decodedHtml, @"\\+u002F", "/", RegexOptions.IgnoreCase);
        normHtml = Regex.Replace(normHtml, @"\\+u0026", "&", RegexOptions.IgnoreCase);
        normHtml = Regex.Replace(normHtml, @"\\+/", "/");
        normHtml = Regex.Replace(normHtml, @"\\+""", "\"");

        // Balanced-bracket JSON array slicer (never truncates early on nested [...] inside page objects!)
        static IEnumerable<string> SliceBalancedArrays(string text, string keyRegex)
        {
            foreach (Match km in Regex.Matches(text, keyRegex, RegexOptions.IgnoreCase))
            {
                int openIdx = km.Index + km.Length - 1;
                if (openIdx < 0 || openIdx >= text.Length || text[openIdx] != '[') continue;
                int depth = 0;
                bool inStr = false;
                bool esc = false;
                int limit = Math.Min(text.Length, openIdx + 450_000);
                for (int i = openIdx; i < limit; i++)
                {
                    char c = text[i];
                    if (inStr)
                    {
                        if (esc) esc = false;
                        else if (c == '\\') esc = true;
                        else if (c == '"') inStr = false;
                    }
                    else
                    {
                        if (c == '"') inStr = true;
                        else if (c == '[') depth++;
                        else if (c == ']')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                yield return text[(openIdx + 1)..i];
                                break;
                            }
                        }
                    }
                }
            }
        }

        static string GetPatternDirKey(string u)
        {
            if (Uri.TryCreate(u, UriKind.Absolute, out var pu))
            {
                var hostNorm = Regex.Replace(pu.Host.ToLowerInvariant(), @"^[a-z]{0,4}\d+\.", "*.");
                var segs = pu.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segs.Length > 0) segs = segs[..^1]; // strip filename
                var normPath = string.Join('/', segs.Select(s => s.All(char.IsAsciiDigit) ? "#" : s.ToLowerInvariant()));
                return $"{hostNorm}/{normPath}";
            }
            int q = u.IndexOf('?');
            var clean = q > 0 ? u[..q] : u;
            int sl = clean.LastIndexOf('/');
            return sl > 8 ? Regex.Replace(clean[..sl].ToLowerInvariant(), @"/\d+(?=/|$)", "/#") : clean.ToLowerInvariant();
        }

        // 1) Structured JSON arrays: "pages":[{"order":1,"url":"..."}], "images":["..."], ts_reader.run, chapter_preloaded_images
        //    Pick the LARGEST valid array across all keys so a small carousel array never truncates the real 50-page chapter!
        List<string> bestJsonArray = [];
        foreach (var keyPat in new[]
        {
            @"""pages""\s*:\s*\[",
            @"""images""\s*:\s*\[",
            @"""chapter_images""\s*:\s*\[",
            @"""page_list""\s*:\s*\[",
            @"chapter_preloaded_images\s*=\s*\["
        })
        {
            foreach (var body in SliceBalancedArrays(normHtml, keyPat))
            {
                var batch = new List<string>();
                var batchSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match um in Regex.Matches(body, @"""((?:https?://|//|/[^/""\r\n<>])[^""\r\n<>]{3,450}?\.(?:jpe?g|png|webp|avif|gif)(?:\?[^""\r\n<>]*)?)""", RegexOptions.IgnoreCase))
                {
                    var val = um.Groups[1].Value;
                    if (!val.Contains("thumb", StringComparison.OrdinalIgnoreCase))
                        TryAddTo(batch, batchSeen, val);
                }

                if (batch.Count > bestJsonArray.Count)
                    bestJsonArray = batch;
            }
        }

        // 2) Universal Framework State Clusterer (Astro <astro-island>, Next.js, Laravel MediaLibrary /storage/media/<id>/conversions, sharded CDNs)
        List<string> bestClusterArray = [];
        {
            var candidates = new List<string>();
            var candSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match um in Regex.Matches(normHtml, @"https?://[^""'\s<>\\,\)\]]+?\.(?:jpe?g|png|webp|avif)(?:\?[^""'\s<>\\,\)\]]*)?", RegexOptions.IgnoreCase))
            {
                var u = um.Value;
                if (u.Contains("thumb", StringComparison.OrdinalIgnoreCase)) continue;
                TryAddTo(candidates, candSeen, u);
            }

            var byDir = candidates
                .GroupBy(GetPatternDirKey)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            if (byDir != null && byDir.Count() >= 5)
                bestClusterArray = byDir.ToList();
        }

        // 3) Per-<img> tag priority extraction: ALWAYS check data-src / data-lazy-src / data-original BEFORE src
        var priorityAttrs = new[] { "data-src", "data-lazy-src", "data-original", "data-url", "data-cfsrc", "data-echo", "src" };
        var imgCandidates = new List<string>();
        var imgSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match tagM in Regex.Matches(html, @"<img\b[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var tag = tagM.Value;
            if (tag.Contains("avatar", StringComparison.OrdinalIgnoreCase) || tag.Contains("logo", StringComparison.OrdinalIgnoreCase))
                continue;
            string? picked = null;
            foreach (var attr in priorityAttrs)
            {
                var am = Regex.Match(tag, $@"\b{attr}\s*=\s*[""']\s*([^""']+?)\s*[""']", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (am.Success)
                {
                    var val = am.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(val) && !val.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !IsBadImg(val))
                    {
                        picked = val;
                        break;
                    }
                }
            }
            if (picked != null) TryAddTo(imgCandidates, imgSeen, picked);
        }

        List<string> bestImgTagArray = [];
        if (imgCandidates.Count >= 4)
        {
            var dominantDir = imgCandidates
                .GroupBy(GetPatternDirKey)
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .OrderByDescending(g => g.Count())
                .FirstOrDefault();

            // Require >= 4 clustered chapter images so 2-3 stray static cover/header <img> tags in SPA SSR HTML
            // NEVER masquerade as a complete chapter and skip headless WebView2 hydration!
            if (dominantDir != null && dominantDir.Count() >= 4)
                bestImgTagArray = dominantDir.ToList();
        }

        // Choose the most complete valid chapter image sequence across all 3 extractors!
        var winner = bestJsonArray;
        if (bestClusterArray.Count > winner.Count) winner = bestClusterArray;
        if (bestImgTagArray.Count > winner.Count) winner = bestImgTagArray;

        if (winner.Count >= 3)
        {
            foreach (var u in winner) TryAdd(u);
        }
        return list;
    }

    public DownloadItem StartManhwaCbzDownload(
        string chapterTitle, List<string> imageUrls, string referer,
        bool? packCbz = null, bool? deleteRaw = null, string? customSubfolder = null,
        string? cookieHeader = null, string? userAgent = null,
        Func<string, CancellationToken, Task<byte[]?>>? browserFetchFallback = null,
        string? outputFormat = null)
    {
        var title = SanitizeName(chapterTitle, "Bolum");
        var destDir = string.IsNullOrWhiteSpace(customSubfolder)
            ? App.Settings.Data.DirManhwa
            : Path.Combine(App.Settings.Data.DirManhwa, SanitizeName(customSubfolder, "Seri"));
        Directory.CreateDirectory(destDir);

        string fmt = (outputFormat ?? ((packCbz ?? App.Settings.Data.ManhwaPackCbz) ? "cbz" : "folder")).ToLowerInvariant();
        bool doCbz = fmt == "cbz";
        bool doPdf = fmt == "pdf";
        bool doDelRaw = deleteRaw ?? App.Settings.Data.ManhwaDeleteRaw;

        var item = new DownloadItem { Title = title, Kind = doPdf ? "EBOOK" : (doCbz ? "CBZ" : "Manhwa"), Status = $"Hazırlanıyor (0/{imageUrls.Count})..." };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            var rawDir = (doCbz || doPdf)
                ? Path.Combine(destDir, title + "_tmp_" + Guid.NewGuid().ToString("N")[..4])
                : Path.Combine(destDir, title);
            Directory.CreateDirectory(rawDir);

            int done = 0;
            int failed = 0;
            var uniqueUrls = new List<string>();
            var seenUrlSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in imageUrls)
                if (!string.IsNullOrWhiteSpace(u) && seenUrlSet.Add(u.Trim()))
                    uniqueUrls.Add(u.Trim());

            int total = uniqueUrls.Count;
            using var sem = new SemaphoreSlim(6);
            var tasks = uniqueUrls.Select(async (u, idx) =>
            {
                await sem.WaitAsync(item.Cts.Token);
                try
                {
                    var (bytes, ext) = await DownloadImageWithRetryAsync(u, referer, cookieHeader, userAgent, browserFetchFallback, item.Cts.Token);
                    if (bytes == null || ext == null || bytes.Length < 700)
                    {
                        Interlocked.Increment(ref failed);
                        return;
                    }
                    var fp = Path.Combine(rawDir, $"{idx + 1:D4}{ext}");
                    await File.WriteAllBytesAsync(fp, bytes, item.Cts.Token);
                    int cur = Interlocked.Increment(ref done);
                    item.Percent = Math.Min(94, (int)((double)cur / Math.Max(1, total) * 94));
                    item.Status = $"Görsel {cur}/{total}" + (failed > 0 ? $" ({failed} atlandı)" : "");
                }
                catch { Interlocked.Increment(ref failed); }
                finally { sem.Release(); }
            }).ToArray();

            await Task.WhenAll(tasks);
            if (item.Cts.IsCancellationRequested)
            {
                try { if (doCbz || doPdf) Directory.Delete(rawDir, true); } catch { }
                item.IsError = true;
                item.Status = "İptal edildi.";
                return;
            }

            if (done == 0)
            {
                try { Directory.Delete(rawDir, true); } catch { }
                item.IsError = true;
                item.Status = "Hata: Görseller indirilemedi (site koruma/403).";
                Log("WARN", $"Manhwa indirme başarısız (0/{total} görsel): {title}");
                return;
            }

            if (doPdf)
            {
                var pdfPath = IdmFileName.UniquePath(destDir, title, ".pdf");
                item.Status = "PDF kitabı derleniyor...";
                BuildPdfFromImageDir(rawDir, pdfPath);
                if (doDelRaw) try { Directory.Delete(rawDir, true); } catch { }
                item.OutputPath = pdfPath;
                item.Status = $"✓ PDF hazır ({done} sayfa)";
                Log("SUCCESS", $"Kitap PDF kaydedildi: {pdfPath} ({done} sayfa)");
            }
            else if (doCbz)
            {
                WriteComicInfoXml(rawDir, customSubfolder ?? title, title, done, referer);
                var cbzPath = IdmFileName.UniquePath(destDir, title, ".cbz");
                item.Status = "CBZ paketleniyor...";
                ZipFile.CreateFromDirectory(rawDir, cbzPath, CompressionLevel.NoCompression, false);
                if (doDelRaw) try { Directory.Delete(rawDir, true); } catch { }
                item.OutputPath = cbzPath;
                item.Status = failed > 0 ? $"✓ CBZ hazır ({done}/{total} sayfa)" : $"✓ CBZ hazır ({done} sayfa)";
                Log("SUCCESS", $"Manhwa CBZ kaydedildi: {cbzPath} ({done}/{total} sayfa)");
            }
            else
            {
                item.OutputPath = rawDir;
                item.Status = $"✓ Klasör hazır ({done}/{total} sayfa)";
            }
            item.Percent = 100;
            item.IsDone = true;
        });
        return item;
    }

    public async Task<List<(string Title, string Url)>> FetchWebtoonsEpisodesAsync(string listUrl)
    {
        var result = new List<(string Title, string Url)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var baseUrl = Regex.Replace(listUrl, @"[&?]page=\d+", "");
        var sep = baseUrl.Contains('?') ? "&" : "?";
        var linkRe = new Regex(@"<a[^>]+href=""(https?://www\.webtoons\.com/[^""]+viewer[^""]+)""[^>]*>.*?<span class=""subj""><span>([^<]+)</span>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        for (int page = 1; page <= 120; page++)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var html = await SharedHttp.GetStringAsync($"{baseUrl}{sep}page={page}", cts.Token);
                int added = 0;
                foreach (Match m in linkRe.Matches(html))
                {
                    var u = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                    var t = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
                    if (seen.Add(u)) { result.Add((t, u)); added++; }
                }
                if (added == 0) break;
            }
            catch { break; }
        }
        result.Reverse();
        return result;
    }

    public DownloadItem StartSeriesBatchDownload(
        string seriesTitle, List<(string Title, string Url)> chapters, bool packCbz, bool deleteRaw,
        string? cookieHeader = null, string? userAgent = null,
        Func<string, CancellationToken, Task<string?>>? browserHtmlFallback = null,
        Func<string, CancellationToken, Task<byte[]?>>? browserFetchFallback = null,
        string? outputFormat = null, bool mergeSingleVolume = false,
        Func<string, CancellationToken, Task<List<string>>>? browserRenderChapterFallback = null,
        Action? onBatchFinished = null)
    {
        var cleanSeries = SanitizeName(seriesTitle, "Seri");
        var seriesDir = Path.Combine(App.Settings.Data.DirManhwa, cleanSeries);
        Directory.CreateDirectory(seriesDir);

        string fmt = (outputFormat ?? (packCbz ? "cbz" : "folder")).ToLowerInvariant();
        bool doCbz = fmt == "cbz";
        bool doPdf = fmt == "pdf";

        var item = new DownloadItem
        {
            Title = $"[{(mergeSingleVolume ? "Tek Cilt" : "Seri")} • {chapters.Count} Bölüm] {cleanSeries}",
            Kind = doPdf ? "EBOOK" : "CBZ",
            OutputPath = seriesDir
        };
        UiPost(() => Items.Insert(0, item));

        _ = Task.Run(async () =>
        {
            int okCh = 0;
            int finishedCh = 0;
            string? mergedDir = mergeSingleVolume ? Path.Combine(seriesDir, $"_vol_{Guid.NewGuid():N}"[..12]) : null;
            if (mergedDir != null) Directory.CreateDirectory(mergedDir);
            int mergedPageCounter = 0;
            var seenGlobalHashes = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();

            // Process up to 3 chapters concurrently for 3x faster batch throughput!
            using var chSem = new SemaphoreSlim(3);
            var chapterTasks = Enumerable.Range(0, chapters.Count).Select(async i =>
            {
                await chSem.WaitAsync(item.Cts.Token);
                try
                {
                    if (item.Cts.IsCancellationRequested) return;
                    var (chTitle, chUrl) = chapters[i];
                    var safeCh = SanitizeName(chTitle, $"Bolum_{i + 1:D3}");
                    item.Status = $"Bölüm {finishedCh + 1}/{chapters.Count}: {safeCh} indiriliyor...";

                    List<string> imgs;
                    if (chUrl.Contains("mangadex.org/chapter/", StringComparison.OrdinalIgnoreCase))
                    {
                        imgs = await FetchMangaDexChapterImagesAsync(chUrl, item.Cts.Token);
                    }
                    else
                    {
                        string? html = null;
                        try
                        {
                            using var chCts = CancellationTokenSource.CreateLinkedTokenSource(item.Cts.Token);
                            chCts.CancelAfter(TimeSpan.FromSeconds(20));
                            using var req = new HttpRequestMessage(HttpMethod.Get, chUrl);
                            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                            req.Headers.TryAddWithoutValidation("Accept-Language", "tr-TR,tr;q=0.9,en-US;q=0.8,en;q=0.7");
                            req.Headers.TryAddWithoutValidation("Referer", chUrl);
                            if (!string.IsNullOrWhiteSpace(cookieHeader))
                                req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                            if (!string.IsNullOrWhiteSpace(userAgent))
                            {
                                req.Headers.Remove("User-Agent");
                                req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
                            }
                            using var chResp = await SharedHttp.SendAsync(req, chCts.Token);
                            if (chResp.IsSuccessStatusCode)
                                html = await chResp.Content.ReadAsStringAsync(chCts.Token);
                        }
                        catch { }

                        imgs = !string.IsNullOrWhiteSpace(html) ? ExtractChapterImagesFromHtml(html, chUrl) : [];

                        if (imgs.Count < 6 && browserHtmlFallback != null)
                        {
                            var liveHtml = await browserHtmlFallback(chUrl, item.Cts.Token);
                            if (!string.IsNullOrWhiteSpace(liveHtml))
                            {
                                var liveImgs = ExtractChapterImagesFromHtml(liveHtml, chUrl);
                                if (liveImgs.Count > imgs.Count) imgs = liveImgs;
                            }
                        }

                        // Ultimate Fallback: Render + Turbo-Scroll the chapter inside the off-screen WebView2 tab
                        // whenever static HTML found fewer than 6 pages (catches SPA / lazy / virtualized chapters completely!)
                        if (imgs.Count < 6 && browserRenderChapterFallback != null && !item.Cts.IsCancellationRequested)
                        {
                            item.Status = $"Bölüm {i + 1}/{chapters.Count}: {safeCh} tam sayfa taranıyor...";
                            var rendered = await browserRenderChapterFallback(chUrl, item.Cts.Token);
                            if (rendered != null && rendered.Count > imgs.Count)
                                imgs = rendered;
                        }
                    }

                    // Deduplicate by URL only (preserve exact reading order & legitimate repeated black/white transition panels!)
                    var cleanImgs = new List<string>();
                    var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var u in imgs)
                        if (!string.IsNullOrWhiteSpace(u) && seenUrls.Add(u.Trim()))
                            cleanImgs.Add(u.Trim());
                    imgs = cleanImgs;

                    if (imgs.Count == 0)
                    {
                        Log("WARN", $"Bölümde görsel bulunamadı ({i + 1}/{chapters.Count}): {chUrl}");
                        return;
                    }

                    var rawDir = mergedDir ?? Path.Combine(seriesDir, safeCh + ((doCbz || doPdf) ? "_tmp" : ""));
                    Directory.CreateDirectory(rawDir);
                    int pageIdx = 0;
                    using var sem = new SemaphoreSlim(8);
                    var tasks = imgs.Select(async (imgUrl, idx) =>
                    {
                        await sem.WaitAsync(item.Cts.Token);
                        try
                        {
                            var (bytes, ext) = await DownloadImageWithRetryAsync(imgUrl, chUrl, cookieHeader, userAgent, browserFetchFallback, item.Cts.Token);
                            if (bytes == null || ext == null || bytes.Length < 700) return;

                            string fileName = mergeSingleVolume
                                ? $"{i + 1:D4}_{idx + 1:D4}{ext}"
                                : $"{idx + 1:D4}{ext}";
                            await File.WriteAllBytesAsync(Path.Combine(rawDir, fileName), bytes, item.Cts.Token);
                            int curP = Interlocked.Increment(ref pageIdx);
                            if (mergeSingleVolume) Interlocked.Increment(ref mergedPageCounter);
                            item.Status = $"Bölüm {finishedCh + 1}/{chapters.Count}: {safeCh} ({curP}/{imgs.Count} sayfa)";
                        }
                        catch { }
                        finally { sem.Release(); }
                    }).ToArray();
                    await Task.WhenAll(tasks);

                    if (pageIdx > 0)
                    {
                        if (!mergeSingleVolume)
                        {
                            if (doPdf)
                            {
                                var pdf = IdmFileName.UniquePath(seriesDir, safeCh, ".pdf");
                                BuildPdfFromImageDir(rawDir, pdf);
                                if (deleteRaw) try { Directory.Delete(rawDir, true); } catch { }
                            }
                            else if (doCbz)
                            {
                                WriteComicInfoXml(rawDir, cleanSeries, safeCh, pageIdx, chUrl);
                                var cbz = IdmFileName.UniquePath(seriesDir, safeCh, ".cbz");
                                ZipFile.CreateFromDirectory(rawDir, cbz, CompressionLevel.NoCompression, false);
                                if (deleteRaw) try { Directory.Delete(rawDir, true); } catch { }
                            }
                        }
                        Interlocked.Increment(ref okCh);
                    }
                    else
                    {
                        Log("WARN", $"Bölüm görselleri indirilemedi (0/{imgs.Count} sayfa): {chUrl}");
                        if (!mergeSingleVolume)
                            try { Directory.Delete(rawDir, true); } catch { }
                    }
                }
                catch { }
                finally
                {
                    int doneNow = Interlocked.Increment(ref finishedCh);
                    item.Percent = (int)((double)doneNow / Math.Max(1, chapters.Count) * 94);
                    chSem.Release();
                }
            }).ToArray();

            try { await Task.WhenAll(chapterTasks); } catch { }

            if (item.Cts.IsCancellationRequested)
            {
                if (mergedDir != null) try { Directory.Delete(mergedDir, true); } catch { }
                try { onBatchFinished?.Invoke(); } catch { }
                item.IsError = true;
                item.Status = "İptal edildi.";
                return;
            }
            if (okCh == 0)
            {
                if (mergedDir != null) try { Directory.Delete(mergedDir, true); } catch { }
                try { onBatchFinished?.Invoke(); } catch { }
                item.IsError = true;
                item.Status = $"Hata: Hiçbir bölüm indirilemedi (0/{chapters.Count} — Cloudflare/JS koruması).";
                Log("WARN", $"Seri indirme başarısız (0/{chapters.Count}): {cleanSeries}");
                return;
            }

            if (mergeSingleVolume && mergedDir != null)
            {
                var volName = $"{cleanSeries}_Cilt_{chapters.Count}_Bolum";
                if (doPdf)
                {
                    item.Status = $"Tek cilt PDF derleniyor ({mergedPageCounter} sayfa)...";
                    var volPdf = IdmFileName.UniquePath(seriesDir, volName, ".pdf");
                    BuildPdfFromImageDir(mergedDir, volPdf);
                    if (deleteRaw) try { Directory.Delete(mergedDir, true); } catch { }
                    item.OutputPath = volPdf;
                    item.Status = $"✓ Tek Cilt PDF hazır ({okCh} bölüm • {mergedPageCounter} sayfa)";
                }
                else
                {
                    item.Status = $"Tek cilt CBZ paketleniyor ({mergedPageCounter} sayfa)...";
                    WriteComicInfoXml(mergedDir, cleanSeries, volName, mergedPageCounter, chapters[0].Url);
                    var volCbz = IdmFileName.UniquePath(seriesDir, volName, ".cbz");
                    ZipFile.CreateFromDirectory(mergedDir, volCbz, CompressionLevel.NoCompression, false);
                    if (deleteRaw) try { Directory.Delete(mergedDir, true); } catch { }
                    item.OutputPath = volCbz;
                    item.Status = $"✓ Tek Cilt CBZ hazır ({okCh} bölüm • {mergedPageCounter} sayfa)";
                }
            }
            else
            {
                item.Status = $"✓ Seri tamamlandı ({okCh}/{chapters.Count} bölüm)";
            }

            item.Percent = 100;
            item.IsDone = true;
            Log("SUCCESS", $"Seri indirildi ({okCh}/{chapters.Count}): {item.OutputPath}");
            try { onBatchFinished?.Invoke(); } catch { }
        });

        return item;
    }
}
