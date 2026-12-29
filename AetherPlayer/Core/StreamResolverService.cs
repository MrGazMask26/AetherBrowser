using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Xml.Linq;

namespace AetherPlayer.Core;

public sealed record ResolvedStreamResult(
    bool Ok,
    string MediaUrl,
    string? AudioSlaveUrl,
    string Title,
    bool IsAudioOnly,
    string Error,
    string? FallbackWebUrl = null);

public sealed record RadioStationSearchItem(string Name, string StreamUrl, string Country, string Tags, int Bitrate);
public sealed record PodcastSearchItem(string Name, string Artist, string FeedUrl);

/// <summary>
/// Resolves direct media/HLS/radio streams and web video/music URLs (YouTube, Twitch, SoundCloud, Vimeo, etc.)
/// plus full online playlists via yt-dlp (auto-bootstrapped on first web URL use into %LOCALAPPDATA%\AetherPlayer\tools\yt-dlp.exe).
/// </summary>
public static class StreamResolverService
{
    private const string YtDlpDownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim YtDlpDownloadLock = new(1, 1);

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml, text/html, */*;q=0.8");
        return client;
    }

    private static readonly string[] DirectMediaExts =
    [
        ".m3u8", ".mp4", ".mkv", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv",
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac", ".pls", ".m3u",
        ".mpd", ".m4v", ".oga", ".xspf", ".wma", ".3gp"
    ];

    // Known yt-dlp platforms: skip the HTTP content-type probe for speed.
    private static readonly string[] KnownPlatformHosts =
    [
        "youtube.com", "youtu.be", "soundcloud.com", "twitch.tv", "vimeo.com", "dailymotion.com",
        "bandcamp.com", "kick.com", "twitter.com", "x.com", "reddit.com", "bilibili.com", "instagram.com", "tiktok.com"
    ];

    private static readonly string[] DirectAudioExts =
    [
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac", ".oga", ".wma"
    ];

    public static async Task<ResolvedStreamResult> ResolveAsync(string rawUrl, Action<string>? onStatus = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return new(false, "", null, "", false, "Geçerli bir URL girin.");

        var url = rawUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return new(false, "", null, "", false, "Geçersiz URL biçimi.");
        if (uri.Scheme is not ("http" or "https" or "rtsp" or "rtmp" or "mms"))
            return new(false, "", null, "", false, "Yalnızca HTTP/HTTPS medya bağlantıları ve desteklenen RTSP/RTMP radyo akışları açılabilir.");

        // 0. WatchTogether LAN HTTP Range Stream (:47821/media) -> play directly in LibVLC with zero delay!
        if (url.Contains(":47821/media", StringComparison.OrdinalIgnoreCase))
            return new(true, url, null, "WatchTogether Yayını", false, "");

        // 1. Direct media / HLS / RTSP / RTMP streams play natively in LibVLC without yt-dlp
        var pathLower = uri.AbsolutePath.ToLowerInvariant();
        if (DirectMediaExts.Any(ext => pathLower.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            || uri.Scheme is "rtsp" or "rtmp" or "mms")
        {
            bool isAudio = DirectAudioExts.Any(ext => pathLower.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            var name = Path.GetFileName(uri.AbsolutePath);
            return new(true, url, null, string.IsNullOrWhiteSpace(name) ? uri.Host : name, isAudio, "");
        }

        // 1a. Spotify Podcast link -> look up the podcast's official public RSS feed via oEmbed + iTunes Search (zero DRM bypass!)
        if (uri.Host.Contains("open.spotify.com", StringComparison.OrdinalIgnoreCase) &&
            (pathLower.Contains("/show/") || pathLower.Contains("/episode/")))
        {
            onStatus?.Invoke("🎙 Spotify podcastinin açık RSS beslemesi aranıyor...");
            var spRes = await ResolveSpotifyPublicPodcastAsync(url);
            if (spRes != null) return spRes;
            var embedUrl = url.Replace("open.spotify.com/", "open.spotify.com/embed/", StringComparison.OrdinalIgnoreCase);
            return new(false, "", null, "", true,
                "Bu podcast yalnızca Spotify'a özel (DRM korumalı) ve açık RSS beslemesi bulunmuyor; resmi Spotify oynatıcısında açılabilir.",
                FallbackWebUrl: embedUrl);
        }

        // 1a-2. Apple Podcasts page -> resolve official RSS feedUrl via iTunes Lookup API
        if (uri.Host.Contains("podcasts.apple.com", StringComparison.OrdinalIgnoreCase))
        {
            onStatus?.Invoke("🎙 Apple Podcasts RSS beslemesi bulunuyor...");
            var rssUrl = await ResolveApplePodcastRssAsync(url);
            if (!string.IsNullOrEmpty(rssUrl))
            {
                var feed = await LoadPodcastAsync(rssUrl);
                if (feed.Count > 0)
                {
                    var ep = feed[0];
                    return new(true, ep.Source, null, ep.Title, true, "");
                }
            }
        }

        // 1b. Extensionless open streams: Icecast/Shoutcast radio, HLS/DASH manifests, podcast RSS feeds, and web radio pages
        if ((uri.Scheme is "http" or "https") && !IsKnownPlatform(uri))
        {
            onStatus?.Invoke("🔎 Bağlantı türü ve canlı yayın akışı taranıyor...");
            var probe = await ProbeAsync(uri);
            if (probe.Status is 404 or 410)
                return new(false, "", null, "", false, FriendlyHttp(probe.Status));

            var ct = probe.ContentType;
            if (ct.StartsWith("audio/") || ct.StartsWith("video/") || ct.Contains("mpegurl") || ct.Contains("dash+xml")
                || ct == "application/ogg" || ct == "audio/x-scpls" || !string.IsNullOrEmpty(probe.IcyName))
            {
                var title = !string.IsNullOrWhiteSpace(probe.IcyName) ? probe.IcyName! : uri.Host;
                PulseLogger.Info("Resolver", $"Open stream detected ({ct}) {uri.Host}");
                return new(true, url, null, title, ct.StartsWith("audio/") || !string.IsNullOrEmpty(probe.IcyName), "");
            }

            // Try Podcast RSS / Atom feed first
            bool looksLikeFeed = IsFeedType(ct)
                || pathLower.EndsWith(".rss") || pathLower.EndsWith(".xml")
                || pathLower.Contains("/feed") || pathLower.Contains("rss")
                || uri.Host.Contains("feeds.", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("anchor.fm", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("podbean", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("buzzsprout", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("libsyn", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("megaphone", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("simplecast", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("transistor", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("spreaker", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Contains("omny.fm", StringComparison.OrdinalIgnoreCase);

            if (looksLikeFeed || ct.Contains("text/html") || ct.Contains("text/plain") || string.IsNullOrEmpty(ct))
            {
                var feed = await LoadPodcastAsync(url);
                if (feed.Count > 0)
                {
                    var ep = feed[0];
                    PulseLogger.Info("Resolver", $"Podcast feed resolved: {feed.Count} episodes");
                    return new(true, ep.Source, null, ep.Title, true, "");
                }
            }

            // Try extracting embedded live radio/HLS/MP3/AAC streams directly from HTML/iframe (e.g. kafaradyo.com)
            var embedded = await TryExtractEmbeddedStreamFromHtmlAsync(url);
            if (embedded != null)
            {
                PulseLogger.Info("Resolver", $"Embedded web stream extracted: {embedded.MediaUrl}");
                return embedded;
            }

            // Open Radio-Browser Directory fallback for radio pages (e.g. canliradyodinle.fm/kafa-radyo-dinle.html)
            if (LooksLikeRadioUrl(uri))
            {
                onStatus?.Invoke("📻 Radyo dizininden canlı akış aranıyor...");
                var radioRes = await TryResolveRadioDirectoryAsync(uri, null);
                if (radioRes != null)
                {
                    PulseLogger.Info("Resolver", $"Radio-Browser resolved: {radioRes.Title} -> {radioRes.MediaUrl}");
                    return radioRes;
                }
            }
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
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--no-playlist");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("best[ext=mp4][height<=1080]/bestvideo[ext=mp4][height<=1080]+bestaudio[ext=m4a]/best");
            psi.ArgumentList.Add("--print");
            psi.ArgumentList.Add("%(title)s");
            psi.ArgumentList.Add("--get-url");
            psi.ArgumentList.Add(url);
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

            PulseLogger.Warn("Resolver", $"yt-dlp failed for {uri.Host}: {Trunc(stderr, 300)}");
            return new(false, "", null, "", false, FormatFriendlyError(stderr));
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
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var pUri))
            return (false, [], "Geçerli bir oynatma listesi URL'si girin.");

        // Open podcast feeds and remote radio playlists (.pls / .m3u / .xspf) without yt-dlp
        if ((pUri.Scheme is "http" or "https") && !IsKnownPlatform(pUri))
        {
            var pl = pUri.AbsolutePath.ToLowerInvariant();
            try
            {
                if (pl.EndsWith(".pls") || pl.EndsWith(".m3u"))
                {
                    onStatus?.Invoke("📻 Radyo listesi okunuyor...");
                    var text = await Http.GetStringAsync(pUri);
                    var radio = ParseRadioPlaylist(text, pl.EndsWith(".pls"));
                    if (radio.Count > 0) return (true, radio, "");
                }
                var probe = await ProbeAsync(pUri);
                if (probe.Status is 401 or 403 or 404 or 410) return (false, [], FriendlyHttp(probe.Status));
                if (IsFeedType(probe.ContentType) || pl.EndsWith(".rss") || pl.EndsWith(".xml") || pl.Contains("/feed"))
                {
                    onStatus?.Invoke("🎙 Podcast beslemesi okunuyor...");
                    var eps = await LoadPodcastAsync(pUri.ToString());
                    if (eps.Count > 0) return (true, eps, "");
                }
            }
            catch (Exception ex) { PulseLogger.Warn("Resolver", "Feed/radio parse: " + ex.Message); }
        }

        var ytdlp = await EnsureYtDlpAsync(onStatus);
        if (string.IsNullOrEmpty(ytdlp))
            return (false, [], "yt-dlp bulunamadı veya indirilemedi.");

        onStatus?.Invoke("🌐 Online oynatma listesi çekiliyor...");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytdlp,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--flat-playlist");
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--print");
            psi.ArgumentList.Add("%(title)s\t%(webpage_url)s\t%(duration_string)s");
            psi.ArgumentList.Add(rawUrl.Trim());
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
                return (false, [], string.IsNullOrWhiteSpace(err) ? "Listede oynatılabilir öğe bulunamadı." : FormatFriendlyError(err));
            }
            return (true, items, "");
        }
        catch (Exception ex)
        {
            return (false, [], ex.Message);
        }
    }

    private sealed record ProbeResult(int Status, string ContentType, string? IcyName);

    private static bool IsKnownPlatform(Uri u) =>
        KnownPlatformHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    private static bool IsFeedType(string ct) =>
        ct.Contains("rss") || ct.Contains("atom") || ct == "application/xml" || ct == "text/xml";

    private static bool IsAudioUrl(string u)
    {
        var p = (Uri.TryCreate(u, UriKind.Absolute, out var x) ? x.AbsolutePath : u).ToLowerInvariant();
        return DirectAudioExts.Any(e => p.EndsWith(e));
    }

    private static string Trunc(string s, int n) => s.Length > n ? s[..n] : s;

    /// <summary>Lightweight header probe (HEAD, falls back to ranged GET). Never downloads the body.</summary>
    private static async Task<ProbeResult> ProbeAsync(Uri uri)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Get })
        {
            try
            {
                using var req = new HttpRequestMessage(method, uri);
                req.Headers.UserAgent.ParseAdd("AetherPulse/1.3");
                req.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
                if (method == HttpMethod.Get) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                var status = (int)resp.StatusCode;
                if (method == HttpMethod.Head && (status == 405 || status == 501 || status == 400)) continue;
                var ct = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
                string? icy = resp.Headers.TryGetValues("icy-name", out var v) ? v.FirstOrDefault() : null;
                return new(status, ct, icy);
            }
            catch (Exception) when (method == HttpMethod.Head) { }
            catch (Exception) { break; }
        }
        return new(0, "", null);
    }

    private static bool LooksLikeRadioUrl(Uri u)
    {
        var full = (u.Host + u.AbsolutePath).ToLowerInvariant();
        return full.Contains("radyo") || full.Contains("radio") || full.Contains(".fm") || full.Contains("dinle");
    }

    private static async Task<ResolvedStreamResult?> ResolveSpotifyPublicPodcastAsync(string spotifyUrl)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(16));
            string? oembedTitle = null;
            string? pageTitle = null;
            string? showName = null;
            string? episodeName = null;

            // 1. Official Spotify oEmbed API (works reliably even when Spotify HTML is JS-rendered!)
            try
            {
                var oeJson = await Http.GetStringAsync($"https://open.spotify.com/oembed?url={Uri.EscapeDataString(spotifyUrl)}", cts.Token);
                using var oeDoc = System.Text.Json.JsonDocument.Parse(oeJson);
                if (oeDoc.RootElement.TryGetProperty("title", out var tp))
                    oembedTitle = tp.GetString()?.Trim();
            }
            catch { }

            // 2. Fetch HTML metadata to extract Show + Episode names cleanly
            try
            {
                var html = await Http.GetStringAsync(spotifyUrl, cts.Token);
                var titleMatch = System.Text.RegularExpressions.Regex.Match(
                    html,
                    @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)[""']|<title>([^<]+)</title>",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (titleMatch.Success)
                {
                    pageTitle = System.Net.WebUtility.HtmlDecode(
                        !string.IsNullOrEmpty(titleMatch.Groups[1].Value) ? titleMatch.Groups[1].Value : titleMatch.Groups[2].Value).Trim();
                }
                var descMatch = System.Text.RegularExpressions.Regex.Match(
                    html,
                    @"<meta[^>]+(?:property=[""']og:description[""']|name=[""']description[""'])[^>]+content=[""']([^""']+)[""']",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (descMatch.Success)
                {
                    var desc = System.Net.WebUtility.HtmlDecode(descMatch.Groups[1].Value).Trim();
                    // Spotify episode descriptions often start with "Listen to this episode from <Show Name> on Spotify."
                    var fromM = System.Text.RegularExpressions.Regex.Match(desc, @"from\s+(.+?)\s+on\s+Spotify", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (fromM.Success) showName = fromM.Groups[1].Value.Trim();
                }
            }
            catch { }

            var rawTitle = !string.IsNullOrWhiteSpace(oembedTitle) ? oembedTitle : (pageTitle ?? "");
            rawTitle = System.Text.RegularExpressions.Regex.Replace(rawTitle, @"\s*[\|\-]\s*Podcast on Spotify.*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            if (spotifyUrl.Contains("/episode/", StringComparison.OrdinalIgnoreCase))
            {
                episodeName = rawTitle;
                if (string.IsNullOrWhiteSpace(showName) && rawTitle.Contains(" - "))
                {
                    var parts = rawTitle.Split(" - ", 2);
                    episodeName = parts[0].Trim();
                    showName = parts[1].Trim();
                }
            }
            else
            {
                showName = string.IsNullOrWhiteSpace(showName) ? rawTitle : showName;
            }

            // 3. Search iTunes Podcast directory by Show name first, then by Episode name (podcastEpisode entity!)
            var searchAttempts = new List<(string Term, string Entity)>();
            if (!string.IsNullOrWhiteSpace(showName))
                searchAttempts.Add((showName!, "podcast"));
            if (!string.IsNullOrWhiteSpace(episodeName))
            {
                searchAttempts.Add((episodeName!, "podcastEpisode"));
                searchAttempts.Add((episodeName!, "podcast"));
            }

            foreach (var (term, entity) in searchAttempts)
            {
                try
                {
                    var itunesJson = await Http.GetStringAsync(
                        $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=podcast&entity={entity}&limit=6", cts.Token);
                    using var doc = System.Text.Json.JsonDocument.Parse(itunesJson);
                    if (!doc.RootElement.TryGetProperty("results", out var arr)) continue;

                    foreach (var item in arr.EnumerateArray())
                    {
                        // Direct episode audio URL from iTunes podcastEpisode result!
                        if (entity == "podcastEpisode" && item.TryGetProperty("episodeUrl", out var epUrlEl))
                        {
                            var epUrl = epUrlEl.GetString();
                            var epTitle = item.TryGetProperty("trackName", out var tn) ? tn.GetString() : episodeName;
                            if (!string.IsNullOrWhiteSpace(epUrl) && epUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                                return new(true, epUrl.Trim(), null, string.IsNullOrWhiteSpace(epTitle) ? term : epTitle!.Trim(), true, "");
                        }

                        var feedUrl = item.TryGetProperty("feedUrl", out var fu) ? fu.GetString() : null;
                        if (string.IsNullOrWhiteSpace(feedUrl)) continue;
                        var eps = await LoadPodcastAsync(feedUrl);
                        if (eps.Count == 0) continue;

                        if (!string.IsNullOrWhiteSpace(episodeName))
                        {
                            var exact = eps.FirstOrDefault(e =>
                                e.Title.Contains(episodeName!, StringComparison.OrdinalIgnoreCase) ||
                                episodeName!.Contains(e.Title, StringComparison.OrdinalIgnoreCase));
                            if (exact != null)
                                return new(true, exact.Source, null, exact.Title, true, "");
                        }
                        return new(true, eps[0].Source, null, eps[0].Title, true, "");
                    }
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static readonly string[] RadioStreamHostHints =
    [
        "radyotvonline", "mediatriple", "radyonom", "karnaval", "moondigital", "powerapp",
        "yayin.com.tr", "icecast", "shoutcast", "stream.", "listen.", "edge.", "live.", "radio", "radyo"
    ];

    private static async Task<ResolvedStreamResult?> TryExtractEmbeddedStreamFromHtmlAsync(string pageUrl, int depth = 0)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var req = new HttpRequestMessage(HttpMethod.Get, pageUrl);
            req.Headers.Referrer = new Uri(pageUrl);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var pageUri = new Uri(pageUrl);
            var pageTitle = ExtractHtmlTitle(raw);
            var title = !string.IsNullOrWhiteSpace(pageTitle) ? pageTitle : pageUri.Host;

            var hit = ExtractBestStreamUrlFromText(raw, pageUri);
            if (!string.IsNullOrWhiteSpace(hit))
            {
                bool isAudio = !hit.Contains(".mp4", StringComparison.OrdinalIgnoreCase) &&
                               (LooksLikeRadioUrl(pageUri) || IsAudioUrl(hit) || hit.Contains("radyo", StringComparison.OrdinalIgnoreCase) || hit.Contains("radio", StringComparison.OrdinalIgnoreCase) || hit.Contains(".m3u8", StringComparison.OrdinalIgnoreCase));
                return new(true, hit, null, title, isAudio, "");
            }

            if (depth == 0)
            {
                // 1. Follow embedded player <iframe> (up to 3)
                var iframeRx = new System.Text.RegularExpressions.Regex(@"<iframe[^>]+src=[""']([^""']+)[""']", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int followed = 0;
                foreach (System.Text.RegularExpressions.Match im in iframeRx.Matches(raw))
                {
                    if (followed >= 3) break;
                    var src = System.Net.WebUtility.HtmlDecode(im.Groups[1].Value).Trim();
                    if (string.IsNullOrEmpty(src) || src.Contains("google", StringComparison.OrdinalIgnoreCase) || src.Contains("facebook", StringComparison.OrdinalIgnoreCase) || src.Contains("doubleclick", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (Uri.TryCreate(pageUri, src, out var absIframe) && (absIframe.Scheme == "http" || absIframe.Scheme == "https"))
                    {
                        followed++;
                        var inner = await TryExtractEmbeddedStreamFromHtmlAsync(absIframe.AbsoluteUri, depth + 1);
                        if (inner != null) return inner;
                    }
                }

                // 2. Inspect player-related external <script src="..."> on the same host (e.g. player.js, radio.js, app.js)
                var scriptRx = new System.Text.RegularExpressions.Regex(@"<script[^>]+src=[""']([^""']+)[""']", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                int scriptsChecked = 0;
                foreach (System.Text.RegularExpressions.Match sm in scriptRx.Matches(raw))
                {
                    if (scriptsChecked >= 3) break;
                    var src = System.Net.WebUtility.HtmlDecode(sm.Groups[1].Value).Trim();
                    if (string.IsNullOrEmpty(src)) continue;
                    var low = src.ToLowerInvariant();
                    if (low.Contains("jquery") || low.Contains("bootstrap") || low.Contains("google") || low.Contains("gtag") || low.Contains("analytics") || low.Contains("ads") || low.Contains("fontawesome"))
                        continue;
                    if (!(low.Contains("player") || low.Contains("radio") || low.Contains("radyo") || low.Contains("stream") || low.Contains("audio") || low.Contains("main") || low.Contains("app") || low.Contains("custom")))
                        continue;
                    if (Uri.TryCreate(pageUri, src, out var absJs) && (absJs.Scheme == "http" || absJs.Scheme == "https"))
                    {
                        scriptsChecked++;
                        try
                        {
                            var jsText = await Http.GetStringAsync(absJs, cts.Token);
                            var jsHit = ExtractBestStreamUrlFromText(jsText, pageUri);
                            if (!string.IsNullOrWhiteSpace(jsHit))
                                return new(true, jsHit, null, title, true, "");
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static string? ExtractBestStreamUrlFromText(string raw, Uri baseUri)
    {
        var clean = raw.Replace("\\/", "/").Replace("\\u002F", "/").Replace("&amp;", "&");

        // 1. Direct media extensions (.m3u8, .mpd, .mp3, .aac, .ogg, .opus, .pls, ;stream.mp3)
        var rxExt = new System.Text.RegularExpressions.Regex(
            @"https?://[^\s""'<>\\`]+?(?:\.m3u8|\.mpd|\.mp3|\.aac|\.ogg|\.opus|\.pls|;stream\.mp3)(?:\?[^\s""'<>\\`]*)?",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in rxExt.Matches(clean))
        {
            var cand = m.Value.TrimEnd('\\', '"', '\'', ')', ',', ';', '}');
            if (IsJunkAssetUrl(cand)) continue;
            return cand;
        }

        // 2. HTML5 <audio>/<source> & data-stream / JSON streamUrl / file / mp3 / hls attributes (including extensionless Icecast/Shoutcast!)
        var rxAttr = new System.Text.RegularExpressions.Regex(
            @"(?:data-stream|data-url|data-src|streamUrl|stream_url|audioUrl|mp3Url|hlsUrl|radioUrl|""file""|""stream""|""src"")\s*[:=]\s*[""'](https?://[^""'\s<>]+)[""']",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in rxAttr.Matches(clean))
        {
            var cand = m.Groups[1].Value.Trim();
            if (IsJunkAssetUrl(cand)) continue;
            if (LooksLikeStreamEndpoint(cand)) return cand;
        }

        // 3. Extensionless known radio CDN / Icecast / Shoutcast URLs anywhere in HTML/JS
        var rxIce = new System.Text.RegularExpressions.Regex(
            @"https?://[^\s""'<>\\`]+?(?::\d{4,5}/[^\s""'<>\\`]*|/stream(?:/|\?|$)|/live(?:/|\?|$)|/;(?:\?|$))",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in rxIce.Matches(clean))
        {
            var cand = m.Value.TrimEnd('\\', '"', '\'', ')', ',', ';', '}');
            if (IsJunkAssetUrl(cand)) continue;
            return cand;
        }

        var rxHost = new System.Text.RegularExpressions.Regex(@"https?://[^\s""'<>\\`]{10,220}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in rxHost.Matches(clean))
        {
            var cand = m.Value.TrimEnd('\\', '"', '\'', ')', ',', ';', '}');
            if (IsJunkAssetUrl(cand)) continue;
            if (RadioStreamHostHints.Any(h => cand.Contains(h, StringComparison.OrdinalIgnoreCase)) &&
                (cand.Contains("radyotvonline", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("mediatriple", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("radyonom", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("moondigital", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("icecast", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("shoutcast", StringComparison.OrdinalIgnoreCase) ||
                 cand.Contains("yayin.com.tr", StringComparison.OrdinalIgnoreCase)))
            {
                return cand;
            }
        }

        // 4. Base64-encoded stream URLs inside atob('...') or data-stream
        var rxB64 = new System.Text.RegularExpressions.Regex(@"atob\(\s*[""']([A-Za-z0-9+/=]{20,260})[""']\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in rxB64.Matches(clean))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value)).Trim();
                if (decoded.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !IsJunkAssetUrl(decoded) && LooksLikeStreamEndpoint(decoded))
                    return decoded;
            }
            catch { }
        }

        _ = baseUri;
        return null;
    }

    private static bool IsJunkAssetUrl(string u)
    {
        var low = u.ToLowerInvariant();
        return low.Contains(".js") || low.Contains(".css") || low.Contains(".png") || low.Contains(".jpg") ||
               low.Contains(".jpeg") || low.Contains(".webp") || low.Contains(".svg") || low.Contains(".ico") ||
               low.Contains(".woff") || low.Contains(".ttf") || low.Contains("fonts.googleapis") ||
               low.Contains("googletagmanager") || low.Contains("schema.org") || low.Contains("w3.org");
    }

    private static bool LooksLikeStreamEndpoint(string u)
    {
        var low = u.ToLowerInvariant();
        return DirectMediaExts.Any(e => low.Contains(e)) ||
               RadioStreamHostHints.Any(h => low.Contains(h)) ||
               low.Contains("/stream") || low.Contains("/live") || low.Contains(";stream");
    }

    private static readonly string[] RadioBrowserMirrors =
    [
        "https://all.api.radio-browser.info",
        "https://de1.api.radio-browser.info",
        "https://nl1.api.radio-browser.info",
        "https://at1.api.radio-browser.info"
    ];

    public static async Task<List<RadioStationSearchItem>> SearchRadioStationsAsync(string query, int limit = 15)
    {
        var results = new List<RadioStationSearchItem>();
        var q = (query ?? "").Trim();
        if (q.Length < 2) return results;

        foreach (var mirror in RadioBrowserMirrors)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                var apiUrl = $"{mirror}/json/stations/byname/{Uri.EscapeDataString(q)}?limit={limit}&order=clickcount&reverse=true&hidebroken=true";
                var json = await Http.GetStringAsync(apiUrl, cts.Token);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) continue;

                foreach (var st in doc.RootElement.EnumerateArray())
                {
                    var u = st.TryGetProperty("url_resolved", out var ur) ? ur.GetString() : null;
                    if (string.IsNullOrWhiteSpace(u)) u = st.TryGetProperty("url", out var u2) ? u2.GetString() : null;
                    if (string.IsNullOrWhiteSpace(u) || !u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = st.TryGetProperty("name", out var nm) ? (nm.GetString() ?? q) : q;
                    var country = st.TryGetProperty("countrycode", out var cc) ? (cc.GetString() ?? "") : "";
                    var tags = st.TryGetProperty("tags", out var tg) ? (tg.GetString() ?? "") : "";
                    var br = st.TryGetProperty("bitrate", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.Number ? b.GetInt32() : 0;
                    results.Add(new RadioStationSearchItem(name.Trim(), u.Trim(), country.Trim(), tags.Trim(), br));
                }
                if (results.Count > 0) return results;
            }
            catch { }
        }
        return results;
    }

    public static async Task<List<PodcastSearchItem>> SearchPodcastsAsync(string query, int limit = 12)
    {
        var results = new List<PodcastSearchItem>();
        var q = (query ?? "").Trim();
        if (q.Length < 2) return results;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var json = await Http.GetStringAsync(
                $"https://itunes.apple.com/search?term={Uri.EscapeDataString(q)}&media=podcast&entity=podcast&limit={limit}", cts.Token);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("results", out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var feed = item.TryGetProperty("feedUrl", out var fu) ? fu.GetString() : null;
                    if (string.IsNullOrWhiteSpace(feed)) continue;
                    var name = item.TryGetProperty("collectionName", out var cn) ? (cn.GetString() ?? q) : q;
                    var artist = item.TryGetProperty("artistName", out var an) ? (an.GetString() ?? "") : "";
                    results.Add(new PodcastSearchItem(name.Trim(), artist.Trim(), feed.Trim()));
                }
            }
        }
        catch { }
        return results;
    }

    private static async Task<ResolvedStreamResult?> TryResolveRadioDirectoryAsync(Uri uri, string? pageTitle)
    {
        try
        {
            // Build smart search candidates: e.g. kafaradyo.com -> ["kafa radyo", "kafaradyo"], /kafa-radyo-dinle.html -> ["kafa radyo"]
            var slug = Path.GetFileNameWithoutExtension(uri.AbsolutePath.Trim('/'));
            if (string.IsNullOrWhiteSpace(slug))
            {
                var host = uri.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase);
                slug = host.Split('.')[0];
            }
            var rawQ = !string.IsNullOrWhiteSpace(pageTitle) ? pageTitle! : slug;
            var cleaned = System.Text.RegularExpressions.Regex.Replace(rawQ, @"[-_]+", " ");
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\b(dinle|canli|canlı|online|live|stream|com|net|org|html|php)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s{2,}", " ").Trim();

            var candidates = new List<string>();
            // Split compound Turkish radio names like "kafaradyo" -> "kafa radyo", "powerturk" -> "power turk"
            var splitRadio = System.Text.RegularExpressions.Regex.Replace(cleaned, @"(radyo|radio|fm)", " $1 ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            splitRadio = System.Text.RegularExpressions.Regex.Replace(splitRadio, @"\s{2,}", " ").Trim();
            if (splitRadio.Length >= 3) candidates.Add(splitRadio);
            if (cleaned.Length >= 3 && !candidates.Contains(cleaned, StringComparer.OrdinalIgnoreCase)) candidates.Add(cleaned);
            var noFm = System.Text.RegularExpressions.Regex.Replace(splitRadio, @"\bfm\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            if (noFm.Length >= 3 && !candidates.Contains(noFm, StringComparer.OrdinalIgnoreCase)) candidates.Add(noFm);

            foreach (var q in candidates)
            {
                var stations = await SearchRadioStationsAsync(q, limit: 8);
                if (stations.Count == 0) continue;
                // Prefer TR stations when URL/query looks Turkish
                var best = stations.OrderByDescending(s => s.Country.Equals("TR", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                                   .ThenByDescending(s => s.Bitrate)
                                   .First();
                return new(true, best.StreamUrl, null, best.Name, true, "");
            }
        }
        catch { }
        return null;
    }

    private static string ExtractHtmlTitle(string html)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            html,
            @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)[""']|<title[^>]*>([^<]+)</title>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        var raw = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
        return System.Net.WebUtility.HtmlDecode(raw).Trim();
    }

    private static async Task<string?> ResolveApplePodcastRssAsync(string appleUrl)
    {
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(appleUrl, @"/id(\d+)");
            if (!m.Success) return null;
            var id = m.Groups[1].Value;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var json = await Http.GetStringAsync($"https://itunes.apple.com/lookup?id={id}", cts.Token);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("results", out var res) && res.GetArrayLength() > 0)
            {
                if (res[0].TryGetProperty("feedUrl", out var fu))
                    return fu.GetString();
            }
        }
        catch { }
        return null;
    }

    /// <summary>Parses an open podcast RSS/Atom feed's enclosures (or auto-discovers RSS from HTML) into playlist entries.</summary>
    private static async Task<List<PlaylistEntry>> LoadPodcastAsync(string feedUrl, int depth = 0)
    {
        var list = new List<PlaylistEntry>();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var resp = await Http.GetAsync(feedUrl, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return list;
            var raw = await resp.Content.ReadAsStringAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(raw)) return list;

            var trimmed = raw.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');

            // Auto-discover <link rel="alternate" type="application/rss+xml" href="..."> from HTML podcast pages
            if (depth == 0 && (trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)))
            {
                var rssMatch = System.Text.RegularExpressions.Regex.Match(
                    raw,
                    @"<link[^>]+type=[""']application/(rss|atom)\+xml[""'][^>]+href=[""']([^""']+)[""']|<link[^>]+href=[""']([^""']+)[""'][^>]+type=[""']application/(rss|atom)\+xml[""']",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (rssMatch.Success)
                {
                    var href = !string.IsNullOrEmpty(rssMatch.Groups[2].Value) ? rssMatch.Groups[2].Value : rssMatch.Groups[3].Value;
                    if (Uri.TryCreate(new Uri(feedUrl), System.Net.WebUtility.HtmlDecode(href), out var resolvedRss))
                        return await LoadPodcastAsync(resolvedRss.AbsoluteUri, depth + 1);
                }
                return list;
            }

            if (!trimmed.StartsWith('<')) return list;
            var doc = XDocument.Parse(trimmed, LoadOptions.None);
            foreach (var item in doc.Descendants().Where(e => e.Name.LocalName is "item" or "entry"))
            {
                string? media = item.Elements().FirstOrDefault(e => e.Name.LocalName == "enclosure")?.Attribute("url")?.Value
                    ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "content" && !string.IsNullOrWhiteSpace(e.Attribute("url")?.Value))?.Attribute("url")?.Value
                    ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "link" && (string?)e.Attribute("rel") == "enclosure")?.Attribute("href")?.Value;
                if (string.IsNullOrWhiteSpace(media) || !media.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                var title = item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim();
                var dur = item.Elements().FirstOrDefault(e => e.Name.LocalName == "duration")?.Value?.Trim() ?? "";
                if (int.TryParse(dur, out var secs)) dur = TimeSpan.FromSeconds(secs).ToString(secs >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
                list.Add(new PlaylistEntry { Source = media.Trim(), Title = string.IsNullOrWhiteSpace(title) ? media : title!, IsStream = true, DurationText = dur });
                if (list.Count >= 60) break;
            }
        }
        catch (Exception ex) { PulseLogger.Warn("Resolver", "Podcast parse failed: " + ex.Message); }
        return list;
    }

    private static List<PlaylistEntry> ParseRadioPlaylist(string text, bool pls)
    {
        var list = new List<PlaylistEntry>();
        var titles = new Dictionary<string, string>();
        string? pendingTitle = null;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (pls)
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].ToLowerInvariant(); var val = line[(eq + 1)..].Trim();
                if (key.StartsWith("title")) titles[key[5..]] = val;
                else if (key.StartsWith("file") && val.Contains("://"))
                    list.Add(new PlaylistEntry { Source = val, Title = key[4..], IsStream = true });
            }
            else if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                var c = line.IndexOf(','); pendingTitle = c >= 0 ? line[(c + 1)..].Trim() : null;
            }
            else if (!line.StartsWith('#') && line.Contains("://"))
            {
                list.Add(new PlaylistEntry { Source = line, Title = string.IsNullOrWhiteSpace(pendingTitle) ? line : pendingTitle!, IsStream = true });
                pendingTitle = null;
            }
        }
        if (pls)
            foreach (var e in list)
                e.Title = titles.TryGetValue(e.Title, out var t) && !string.IsNullOrWhiteSpace(t) ? t : e.Source;
        return list;
    }

    private static string FriendlyHttp(int status) => status switch
    {
        401 or 403 => $"Erişim reddedildi (HTTP {status}): Bu içerik özel, bölgesel kısıtlı veya oturum/abonelik gerektiriyor. Aether Pulse yalnızca herkese açık içerikleri oynatır.",
        404 => "İçerik bulunamadı (HTTP 404): Bağlantı yanlış veya içerik kaldırılmış.",
        410 => "İçeriğin süresi dolmuş (HTTP 410): Bağlantı artık geçerli değil.",
        _ => $"Sunucu hatası (HTTP {status})."
    };

    /// <summary>Translates raw yt-dlp/HTTP errors into clear Turkish diagnostics.</summary>
    public static string FormatFriendlyError(string raw)
    {
        var e = (raw ?? "").ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(e)) return "Bu bağlantıdan oynatılabilir akış bulunamadı.";
        if (e.Contains("drm")) return "Bu içerik DRM korumalı; korumalı içerikler desteklenmez.";
        if (e.Contains("members-only") || e.Contains("subscriber") || e.Contains("premium") || e.Contains("paid") || e.Contains("purchase"))
            return "Bu içerik abonelere/üyelere özel; yalnızca herkese açık içerikler oynatılabilir.";
        if (e.Contains("private") || e.Contains("sign in") || e.Contains("login") || e.Contains("401") || e.Contains("403") || e.Contains("forbidden"))
            return "Erişim kısıtlı: İçerik özel, yaş/bölge kısıtlı veya oturum gerektiriyor.";
        if (e.Contains("not available in your country") || e.Contains("geo")) return "Bu içerik bulunduğunuz bölgede kullanılamıyor.";
        if (e.Contains("404") || e.Contains("not found") || e.Contains("does not exist") || e.Contains("removed") || e.Contains("unavailable"))
            return "İçerik bulunamadı veya kaldırılmış.";
        if (e.Contains("410") || e.Contains("expired")) return "Bağlantının süresi dolmuş.";
        if (e.Contains("unsupported url")) return "Bu site desteklenmiyor. Doğrudan medya, HLS/DASH, radyo veya podcast bağlantısı deneyin.";
        if (e.Contains("timed out") || e.Contains("timeout") || e.Contains("getaddrinfo") || e.Contains("connection") || e.Contains("network"))
            return "Ağ hatası/zaman aşımı: İnternet bağlantınızı kontrol edip tekrar deneyin.";
        if (e.Contains("live event will begin") || e.Contains("premieres")) return "Canlı yayın henüz başlamadı.";
        var last = raw!.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "Çözümleme hatası";
        return Trunc(last, 140);
    }

    private static async Task<string?> EnsureYtDlpAsync(Action<string>? onStatus)
    {
        var existing = FindYtDlp();
        if (!string.IsNullOrEmpty(existing)) return existing;

        await YtDlpDownloadLock.WaitAsync();
        try
        {
            existing = FindYtDlp();
            if (!string.IsNullOrEmpty(existing)) return existing;

            var toolsDir = Path.Combine(PlayerPaths.UserDataDir, "tools");
            Directory.CreateDirectory(toolsDir);
            var target = Path.Combine(toolsDir, "yt-dlp.exe");
            var tmp = target + ".downloading";

            onStatus?.Invoke("⬇ Akış çözücü (yt-dlp) ilk kez indiriliyor...");
            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            using var req = new HttpRequestMessage(HttpMethod.Get, YtDlpDownloadUrl);
            req.Headers.UserAgent.ParseAdd("AetherPlayer/1.3");
            using var resp = await dlClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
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
        finally
        {
            YtDlpDownloadLock.Release();
        }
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
                Path.Combine(PlayerPaths.UserDataDir, "tools", "yt-dlp.exe"),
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
