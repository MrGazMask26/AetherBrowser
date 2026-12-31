using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace AetherV2.Core.Idm;

public sealed record IdmSubtitleCandidate(
    string Url,
    string Label,
    string Language,
    string Referer,
    string Origin = "",
    string Cookie = "",
    byte[]? CachedBytes = null);

/// <summary>Browser session handed to the download engine (IDM-style: URL + Referer + User-Agent + Cookies).</summary>
public sealed class IdmRequestContext
{
    public string Url { get; set; } = "";
    public string Referer { get; set; } = "";
    public string UserAgent { get; set; } = IdmHttp.DefaultUserAgent;
    public string Cookie { get; set; } = "";
    /// <summary>Host the Cookie header was collected for; cookies are only sent to the same site.</summary>
    public string CookieHost { get; set; } = "";
    public Dictionary<string, string> ExtraHeaders { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Optional Chromium-native fetch bridge for Cloudflare/JA3-protected HLS playlists &amp; segments.</summary>
    public Func<string, CancellationToken, Task<byte[]?>>? BrowserFetchAsync { get; set; }
    /// <summary>HLS playlists already captured directly from WebView2 responses (bypasses single-use/TLS blocks).</summary>
    public Dictionary<string, string> CachedPlaylists { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Raw subtitle bytes already captured directly from WebView2 / player iframes.</summary>
    public Dictionary<string, byte[]> CachedSubtitles { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>External subtitle tracks (.vtt / .srt / .ass) captured from the page or player iframes.</summary>
    public List<IdmSubtitleCandidate> SubtitleCandidates { get; } = [];
    /// <summary>Preferred subtitle language codes (e.g. "tr,en").</summary>
    public string PreferredSubLangs { get; set; } = "tr,en";
    /// <summary>Whether to automatically fetch and embed subtitles into the output MP4/MKV.</summary>
    public bool IncludeSubtitles { get; set; } = true;

    public IdmRequestContext Clone(string? newUrl = null)
    {
        var c = new IdmRequestContext
        {
            Url = newUrl ?? Url, Referer = Referer, UserAgent = UserAgent, Cookie = Cookie,
            CookieHost = string.IsNullOrEmpty(CookieHost) ? HostOf(Url) : CookieHost,
            BrowserFetchAsync = BrowserFetchAsync,
            PreferredSubLangs = PreferredSubLangs,
            IncludeSubtitles = IncludeSubtitles
        };
        foreach (var kv in ExtraHeaders) c.ExtraHeaders[kv.Key] = kv.Value;
        foreach (var kv in CachedPlaylists) c.CachedPlaylists[kv.Key] = kv.Value;
        foreach (var kv in CachedSubtitles) c.CachedSubtitles[kv.Key] = kv.Value;
        c.SubtitleCandidates.AddRange(SubtitleCandidates);
        return c;
    }

    public static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
}

public sealed record IdmProbeResult(
    bool Ok, string FinalUrl, long Length, bool AcceptRanges, string FileName,
    string ContentType, string? ETag, string? LastModified, string Error, HttpStatusCode Status);

/// <param name="Fraction">0..1, or -1 when unknown.</param>
public readonly record struct IdmProgress(
    long Downloaded, long Total, double Fraction, double BytesPerSecond, int Connections, string Phase);

/// <summary>Callbacks the host (UI) gives to the engine: pause, speed limit, connection count.</summary>
public sealed class IdmControl
{
    public Func<bool> IsPaused { get; set; } = () => false;
    public Func<CancellationToken, Task> WaitResumeAsync { get; set; } = _ => Task.CompletedTask;
    public Func<long> SpeedLimitBytesPerSec { get; set; } = () => 0;
    public Func<int> MaxConnections { get; set; } = () => 8;
}

public sealed class IdmNotSupportedException(string message) : Exception(message);

/// <summary>Token bucket shared by every connection of one download.</summary>
public sealed class IdmThrottle(Func<long> limit)
{
    private readonly object _l = new();
    private double _allow;
    private long _last = Stopwatch.GetTimestamp();

    public async Task WaitAsync(int bytes, CancellationToken ct)
    {
        long lim = limit();
        if (lim <= 0) return;
        double delaySec;
        lock (_l)
        {
            long now = Stopwatch.GetTimestamp();
            double el = (now - _last) / (double)Stopwatch.Frequency;
            _last = now;
            _allow = Math.Min(lim, _allow + el * lim) - bytes;
            delaySec = _allow < 0 ? -_allow / lim : 0;
        }
        if (delaySec > 0.002)
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(delaySec, 2.0)), ct);
    }
}

public static class IdmHttp
{
    public const string DefaultUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36";

    // One client for the whole engine. HTTP/1.1 on purpose: HTTP/2 would multiplex all
    // "connections" on ONE TCP socket, which defeats multi-connection acceleration.
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var h = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None, // byte ranges must stay byte-exact
            AllowAutoRedirect = false,                         // redirects handled manually (cookie scoping + final URL)
            UseCookies = false,
            MaxConnectionsPerServer = 64,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            EnableMultipleHttp2Connections = true
        };
        return new HttpClient(h)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
    }

    private static bool SameSite(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
        static string Root(string h)
        {
            var p = h.ToLowerInvariant().Split('.');
            return p.Length <= 2 ? string.Join('.', p) : string.Join('.', p[^2..]);
        }
        return Root(a) == Root(b);
    }

    public static HttpRequestMessage NewRequest(IdmRequestContext ctx, string url, long? from = null, long? to = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        var ua = string.IsNullOrWhiteSpace(ctx.UserAgent) ? DefaultUserAgent : ctx.UserAgent;
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        req.Headers.TryAddWithoutValidation("Accept-Language", "tr-TR,tr;q=0.9,en-US;q=0.8,en;q=0.7");
        req.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
        req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
        if (!string.IsNullOrEmpty(ctx.Referer))
        {
            req.Headers.TryAddWithoutValidation("Referer", ctx.Referer);
            if (Uri.TryCreate(ctx.Referer, UriKind.Absolute, out var r))
            {
                bool sameSite = SameSite(IdmRequestContext.HostOf(url), r.Host);
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", sameSite ? "same-site" : "cross-site");
                if (!ctx.ExtraHeaders.ContainsKey("Origin") &&
                    (!sameSite || url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)))
                    req.Headers.TryAddWithoutValidation("Origin", $"{r.Scheme}://{r.Authority}");
            }
        }
        var reqHost = IdmRequestContext.HostOf(url);
        var cookieHost = string.IsNullOrEmpty(ctx.CookieHost) ? IdmRequestContext.HostOf(ctx.Url) : ctx.CookieHost;
        if (!string.IsNullOrEmpty(ctx.Cookie) && (string.IsNullOrEmpty(cookieHost) || SameSite(reqHost, cookieHost)))
            req.Headers.TryAddWithoutValidation("Cookie", ctx.Cookie);
        foreach (var kv in ctx.ExtraHeaders) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        if (from.HasValue)
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
        return req;
    }

    /// <summary>GET with manual redirect following. Returns the final response and final URL.</summary>
    public static async Task<(HttpResponseMessage Resp, string FinalUrl)> SendAsync(
        IdmRequestContext ctx, string url, long? from, long? to, CancellationToken ct,
        HttpCompletionOption option = HttpCompletionOption.ResponseHeadersRead)
    {
        string cur = url;
        for (int hop = 0; hop < 12; hop++)
        {
            var req = NewRequest(ctx, cur, from, to);
            var resp = await Client.SendAsync(req, option, ct).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location != null)
            {
                var loc = resp.Headers.Location;
                var next = loc.IsAbsoluteUri ? loc.AbsoluteUri : new Uri(new Uri(cur), loc).AbsoluteUri;
                resp.Dispose();
                cur = next;
                continue;
            }
            return (resp, cur);
        }
        throw new HttpRequestException("Çok fazla yönlendirme (redirect döngüsü).");
    }
}

public static class IdmFileName
{
    private static readonly Regex StarRe = new(@"filename\*\s*=\s*([^']*)'[^']*'([^;]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex QuotedRe = new("filename\\s*=\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PlainRe = new(@"filename\s*=\s*([^;""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? FromContentDisposition(string? cd)
    {
        if (string.IsNullOrWhiteSpace(cd)) return null;
        var m = StarRe.Match(cd);
        if (m.Success)
        {
            try
            {
                var enc = string.IsNullOrWhiteSpace(m.Groups[1].Value) ? Encoding.UTF8 : Encoding.GetEncoding(m.Groups[1].Value.Trim());
                var name = enc.GetString(PercentDecodeBytes(m.Groups[2].Value.Trim().Trim('"')));
                if (!string.IsNullOrWhiteSpace(name)) return Sanitize(name);
            }
            catch { }
        }
        m = QuotedRe.Match(cd);
        string? raw = m.Success ? m.Groups[1].Value.Replace("\\\"", "\"") : null;
        if (raw == null)
        {
            m = PlainRe.Match(cd);
            if (m.Success) raw = m.Groups[1].Value.Trim();
        }
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // HttpClient exposes header bytes as Latin-1; many servers send raw UTF-8 -> repair mojibake.
        if (raw.Any(c => c is >= '\u0080' and <= '\u00FF'))
        {
            try
            {
                var fixedStr = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(raw));
                if (!fixedStr.Contains('\uFFFD')) raw = fixedStr;
            }
            catch { }
        }
        if (raw.Contains('%')) { try { raw = Uri.UnescapeDataString(raw); } catch { } }
        return Sanitize(raw);
    }

    private static byte[] PercentDecodeBytes(string s)
    {
        var out_ = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                out_.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else out_.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
        }
        return out_.ToArray();
    }

    public static string FromUrl(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "";
            var last = Uri.UnescapeDataString(u.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault() ?? "");
            return Sanitize(last);
        }
        catch { return ""; }
    }

    public static string ExtFromContentType(string? ct)
    {
        var t = (ct ?? "").Split(';')[0].Trim().ToLowerInvariant();
        return t switch
        {
            "video/mp4" => ".mp4", "video/webm" => ".webm", "video/x-matroska" => ".mkv",
            "video/mp2t" => ".ts", "video/quicktime" => ".mov", "video/x-msvideo" => ".avi",
            "audio/mpeg" => ".mp3", "audio/mp4" or "audio/x-m4a" => ".m4a", "audio/aac" => ".aac",
            "audio/ogg" or "application/ogg" => ".ogg", "audio/flac" => ".flac", "audio/wav" or "audio/x-wav" => ".wav",
            "application/pdf" => ".pdf", "application/zip" => ".zip", "application/x-rar-compressed" or "application/vnd.rar" => ".rar",
            "application/x-7z-compressed" => ".7z", "application/epub+zip" => ".epub",
            "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", "image/gif" => ".gif",
            "application/vnd.apple.mpegurl" or "application/x-mpegurl" => ".m3u8",
            "text/vtt" => ".vtt", "application/x-subrip" => ".srt",
            _ => ""
        };
    }

    public static string Sanitize(string name)
    {
        var s = name.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '.');
        if (s.Length > 150)
        {
            var ext = Path.GetExtension(s);
            s = s[..Math.Max(1, 150 - ext.Length)] + ext;
        }
        return s;
    }

    public static string UniquePath(string dir, string baseName, string ext)
    {
        var cand = Path.Combine(dir, baseName + ext);
        if (!File.Exists(cand) && !File.Exists(cand + ".aetherdl")) return cand;
        for (int n = 2; n < 1000; n++)
        {
            cand = Path.Combine(dir, $"{baseName} ({n}){ext}");
            if (!File.Exists(cand) && !File.Exists(cand + ".aetherdl")) return cand;
        }
        return Path.Combine(dir, $"{baseName}_{DateTime.Now:HHmmssfff}{ext}");
    }
}
