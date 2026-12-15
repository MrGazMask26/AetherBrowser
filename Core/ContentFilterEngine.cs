using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed record ScriptletRule(string[] Domains, string Name, string[] Args);

/// <summary>
/// Brave Nightly-style Content Filtering &amp; uBlock Scriptlet Engine.
/// Parses `domain##+js(scriptlet, arg1, ...)` rules from `SettingsData.CustomShieldRules`:
/// - `##+js(no-fetch-if, pattern)` -> neutralizes matching fetch/network requests with empty 200 OK
/// - `##+js(vaft-ublock-origin)` -> native C# WebResourceRequested HLS .m3u8 ad-free backup stream swapper + safe ad cleaner
/// - `##+js(set-constant, propPath, value)` -> sets JS property to constant value
/// - `##+js(abort-on-property-read, propPath)` -> aborts script execution on property read
/// </summary>
public static partial class ContentFilterEngine
{
    public const string DefaultStarterRules =
        "twitch.tv##+js(vaft-ublock-origin)\n" +
        "twitch.tv##+js(no-fetch-if, edge.ads.twitch.tv)";

    private const string BraveVaftPrimaryUrl = "https://raw.githubusercontent.com/brave/adblock-resources/master/resources/vaft-ublock-origin.js";
    private const string BraveVaftFallbackUrl = "https://raw.githubusercontent.com/pixeltris/TwitchAdSolutions/master/vaft/vaft-ublock-origin.js";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly ConcurrentDictionary<string, (string BackupUrl, DateTime ExpiresUtc)> VaftBackupCache = new(StringComparer.OrdinalIgnoreCase);
    private static volatile List<ScriptletRule> _scriptlets = [];
    private static volatile string _cachedBraveVaftJs = "";
    private static string _profileDir = "";

    public static bool HasRealBraveVaftLoaded => !string.IsNullOrEmpty(_cachedBraveVaftJs);

    public static void LoadCachedBraveScriptlets(string profileDir)
    {
        _profileDir = profileDir;
        try
        {
            var p = Path.Combine(profileDir, "scriptlets", "vaft-ublock-origin.js");
            if (File.Exists(p))
            {
                var txt = File.ReadAllText(p);
                if (txt.Length > 5000) _cachedBraveVaftJs = txt;
            }
        }
        catch { }
    }

    /// <summary>
    /// Downloads &amp; caches Brave Nightly's official open-source `vaft-ublock-origin.js` scriptlet
    /// from brave/adblock-resources (refreshes every 24h or on force).
    /// </summary>
    public static async Task<bool> SyncBraveScriptletsAsync(string profileDir, bool force = false)
    {
        _profileDir = profileDir;
        var dir = Path.Combine(profileDir, "scriptlets");
        var path = Path.Combine(dir, "vaft-ublock-origin.js");
        try
        {
            if (!force && File.Exists(path))
            {
                var fi = new FileInfo(path);
                if (fi.Length > 5000 && (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalHours < 24)
                {
                    _cachedBraveVaftJs = await File.ReadAllTextAsync(path);
                    return true;
                }
            }

            string? js = null;
            try
            {
                var txt = await Http.GetStringAsync(BraveVaftPrimaryUrl);
                if (!string.IsNullOrWhiteSpace(txt) && txt.Length > 10000) js = txt;
            }
            catch { }

            if (js == null)
            {
                try
                {
                    var txt = await Http.GetStringAsync(BraveVaftFallbackUrl);
                    if (!string.IsNullOrWhiteSpace(txt) && txt.Length > 5000)
                    {
                        // Strip uBO resource header line if present
                        int idx = txt.IndexOf("(function", StringComparison.Ordinal);
                        js = idx >= 0 ? txt[idx..] : txt;
                    }
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(js))
            {
                Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(path, js, Encoding.UTF8);
                _cachedBraveVaftJs = js;
                return true;
            }
        }
        catch { }
        return !string.IsNullOrEmpty(_cachedBraveVaftJs);
    }

    private const string TwitchClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";
    private static readonly (string PlayerType, string Platform)[] VaftProfiles =
    [
        ("embed", "web"),
        ("popout", "web"),
        ("autoplay", "web"),
        ("frontpage", "web"),
        ("picture-by-picture", "web"),
        ("thunderdome", "web"),
        ("site", "android")
    ];

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return c;
    }

    public static void ReloadFromRules(string? rawRules)
    {
        var parsed = new List<ScriptletRule>();
        if (!string.IsNullOrWhiteSpace(rawRules))
        {
            foreach (var rawLine in rawRules.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('!')) continue;
                var m = ScriptletLineRegex().Match(line);
                if (!m.Success) continue;

                var domains = m.Groups[1].Value
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(d => d.ToLowerInvariant())
                    .ToArray();
                var inner = m.Groups[2].Value.Trim();
                if (string.IsNullOrEmpty(inner)) continue;

                var parts = inner.Split(',', StringSplitOptions.TrimEntries);
                var name = parts[0].ToLowerInvariant();
                var args = parts.Length > 1 ? parts[1..] : [];
                parsed.Add(new ScriptletRule(domains, name, args));
            }
        }
        _scriptlets = parsed;
    }

    public static int ActiveScriptletCount => _scriptlets.Count;

    private static bool DomainMatches(string[] ruleDomains, string? pageHost)
    {
        if (ruleDomains.Length == 0) return true;
        if (string.IsNullOrWhiteSpace(pageHost)) return false;
        var h = pageHost.Trim().ToLowerInvariant();
        foreach (var d in ruleDomains)
        {
            if (d.StartsWith('~'))
            {
                var ex = d[1..];
                if (h == ex || h.EndsWith("." + ex, StringComparison.Ordinal)) return false;
            }
        }
        bool hasPositive = false;
        foreach (var d in ruleDomains)
        {
            if (d.StartsWith('~')) continue;
            hasPositive = true;
            if (h == d || h.EndsWith("." + d, StringComparison.Ordinal)) return true;
        }
        return !hasPositive;
    }

    /// <summary>
    /// Checks if any active `domain##+js(no-fetch-if, pattern)` rule matches this request.
    /// </summary>
    public static bool ShouldNeutralizeWithNoFetchIf(string requestUrl, string pageHost, out string matchedPattern)
    {
        matchedPattern = "";
        if (string.IsNullOrEmpty(requestUrl)) return false;
        foreach (var r in _scriptlets)
        {
            if (r.Name != "no-fetch-if" || r.Args.Length == 0) continue;
            if (!DomainMatches(r.Domains, pageHost)) continue;
            var pat = r.Args[0];
            if (!string.IsNullOrWhiteSpace(pat) && requestUrl.Contains(pat, StringComparison.OrdinalIgnoreCase))
            {
                matchedPattern = pat;
                return true;
            }
        }
        return false;
    }

    public static bool IsVaftEnabledForHost(string? pageHost)
    {
        if (string.IsNullOrWhiteSpace(pageHost)) return false;
        foreach (var r in _scriptlets)
        {
            if ((r.Name == "vaft-ublock-origin" || r.Name == "vaft") && DomainMatches(r.Domains, pageHost))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Builds combined JS for all active `##+js(...)` scriptlets matching the current page host.
    /// </summary>
    public static string BuildScriptletsJsForHost(string? pageHost)
    {
        if (string.IsNullOrWhiteSpace(pageHost)) return "";
        var matching = _scriptlets.Where(r => DomainMatches(r.Domains, pageHost)).ToList();
        return BuildScriptletsJsFromList(matching);
    }

    private static string BuildScriptletsJsFromList(List<ScriptletRule> matching)
    {
        if (matching.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("(function(){");

        // 1. Collect all no-fetch-if patterns for this host
        var noFetchPatterns = matching
            .Where(r => r.Name == "no-fetch-if" && r.Args.Length > 0 && !string.IsNullOrWhiteSpace(r.Args[0]))
            .Select(r => r.Args[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (noFetchPatterns.Count > 0)
        {
            var jsonPats = JsonSerializer.Serialize(noFetchPatterns);
            sb.AppendLine($$"""
                if (!window.__aetherNoFetchIfPatched) {
                  window.__aetherNoFetchIfPatched = true;
                  const pats = {{jsonPats}};
                  const origFetch = window.fetch;
                  if (origFetch) {
                    window.fetch = function(input, init) {
                      try {
                        const u = typeof input === 'string' ? input : (input && input.url ? input.url : '');
                        for (const p of pats) {
                          if (u.toLowerCase().includes(p.toLowerCase()))
                            return Promise.resolve(new Response('', { status: 200, statusText: 'OK' }));
                        }
                      } catch {}
                      return origFetch.apply(this, arguments);
                    };
                  }
                }
            """);
        }

        // 2. vaft-ublock-origin -> inject Brave Nightly's REAL official 428KB vaft-ublock-origin.js scriptlet!
        if (matching.Any(r => r.Name == "vaft-ublock-origin" || r.Name == "vaft"))
        {
            if (string.IsNullOrEmpty(_cachedBraveVaftJs) && !string.IsNullOrEmpty(_profileDir))
                LoadCachedBraveScriptlets(_profileDir);

            if (!string.IsNullOrEmpty(_cachedBraveVaftJs))
            {
                sb.AppendLine(_cachedBraveVaftJs);
            }
            else
            {
                // Minimal safe fallback only until SyncBraveScriptletsAsync completes (~1s on first run)
                sb.AppendLine("""
                    if (!window.__aetherVaftDomGuard) {
                      window.__aetherVaftDomGuard = true;
                      if (!document.getElementById('aether-vaft-css')) {
                        const st = document.createElement('style');
                        st.id = 'aether-vaft-css';
                        st.textContent = '.stream-display-ad__wrapper,.channel-leaderboard-ad,[data-test-selector="ad-banner-default-text"],.tw-ad-banner,[aria-label="Advertisement"]{display:none!important;}';
                        (document.head || document.documentElement).appendChild(st);
                      }
                    }
                """);
            }
        }

        // 3. set-constant(prop, val)
        foreach (var r in matching.Where(r => r.Name == "set-constant" && r.Args.Length >= 2))
        {
            var propJson = JsonSerializer.Serialize(r.Args[0]);
            var valExpr = r.Args[1] switch
            {
                "true" => "true",
                "false" => "false",
                "null" => "null",
                "undefined" => "undefined",
                "0" => "0",
                "1" => "1",
                "emptyObj" => "{}",
                "emptyArr" => "[]",
                "noopFunc" => "function(){}",
                "trueFunc" => "function(){return true;}",
                "falseFunc" => "function(){return false;}",
                _ => JsonSerializer.Serialize(r.Args[1])
            };
            sb.AppendLine($"try {{ const parts = {propJson}.split('.'); let o = window; for (let i = 0; i < parts.length - 1; i++) o = o[parts[i]] = o[parts[i]] || {{}}; Object.defineProperty(o, parts[parts.length - 1], {{ get: () => ({valExpr}), set: () => {{}}, configurable: true }}); }} catch {{}}");
        }

        // 4. abort-on-property-read(prop)
        foreach (var r in matching.Where(r => r.Name == "abort-on-property-read" && r.Args.Length >= 1))
        {
            var propJson = JsonSerializer.Serialize(r.Args[0]);
            sb.AppendLine($"try {{ const parts = {propJson}.split('.'); let o = window; for (let i = 0; i < parts.length - 1; i++) o = o[parts[i]] = o[parts[i]] || {{}}; Object.defineProperty(o, parts[parts.length - 1], {{ get: () => {{ throw new ReferenceError('Aether Content Filter abort'); }}, set: () => {{}}, configurable: true }}); }} catch {{}}");
        }

        sb.AppendLine("})();");
        return sb.ToString();
    }

    /// <summary>
    /// Builds a self-contained DocumentCreated script that checks location.hostname at true document_start
    /// (BEFORE any page scripts execute) so set-constant, abort-on-property-read, and no-fetch-if run in time!
    /// </summary>
    public static string BuildUniversalDocumentCreatedJs()
    {
        var rules = _scriptlets;
        if (rules.Count == 0) return "";

        var grouped = new Dictionary<string, List<ScriptletRule>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules)
        {
            var key = r.Domains.Length == 0 ? "*" : string.Join(",", r.Domains);
            if (!grouped.TryGetValue(key, out var list)) { list = []; grouped[key] = list; }
            list.Add(r);
        }

        var sb = new StringBuilder();
        sb.AppendLine("(function(){ try { const __h = (location.hostname || '').toLowerCase(); if (!__h) return;");
        sb.AppendLine("function __domOk(ds){ if (!ds || ds.length === 0) return true; let hasPos = false, matched = false; for (const d of ds){ if (d.startsWith('~')){ const ex = d.slice(1); if (__h === ex || __h.endsWith('.' + ex)) return false; } else { hasPos = true; if (__h === d || __h.endsWith('.' + d)) matched = true; } } return hasPos ? matched : true; }");

        foreach (var kv in grouped)
        {
            var domArr = kv.Key == "*" ? "[]" : JsonSerializer.Serialize(kv.Value[0].Domains);
            var innerJs = BuildScriptletsJsFromList(kv.Value);
            if (!string.IsNullOrWhiteSpace(innerJs))
            {
                sb.AppendLine($"if (__domOk({domArr})) {{ {innerJs} }}");
            }
        }

        sb.AppendLine("} catch {} })();");
        return sb.ToString();
    }

    // ═══════════════════════════════════════════════════════════
    // VAFT Native C# HLS (.m3u8) Backup Stream Swapper
    // ═══════════════════════════════════════════════════════════

    public static string? ExtractChannelFromUsherUrl(string url)
    {
        var m = UsherChannelRegex().Match(url);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static bool IsTwitchMediaPlaylistUrl(string url) =>
        !string.IsNullOrEmpty(url) &&
        url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) &&
        (url.Contains("video-weaver", StringComparison.OrdinalIgnoreCase) ||
         url.Contains("hls.ttvnw.net", StringComparison.OrdinalIgnoreCase));

    private static bool ContainsStitchedAd(string m3u8)
    {
        if (string.IsNullOrEmpty(m3u8)) return false;
        return m3u8.Contains("twitch-stitched-ad", StringComparison.OrdinalIgnoreCase)
            || m3u8.Contains("stitched-ad", StringComparison.OrdinalIgnoreCase)
            || m3u8.Contains("EXT-X-TWITCH-AD", StringComparison.OrdinalIgnoreCase)
            || (m3u8.Contains("EXT-X-DATERANGE", StringComparison.OrdinalIgnoreCase) &&
                (m3u8.Contains("stitched", StringComparison.OrdinalIgnoreCase) ||
                 m3u8.Contains("amazon-adsystem", StringComparison.OrdinalIgnoreCase) ||
                 m3u8.Contains("MIDROLL", StringComparison.OrdinalIgnoreCase) ||
                 m3u8.Contains("PREROLL", StringComparison.OrdinalIgnoreCase)));
    }

    public static async Task<(string? Body, bool WasSwapped)> ProcessVaftMediaPlaylistAsync(string playlistUrl, string? channelName)
    {
        try
        {
            using var resp = await Http.GetAsync(playlistUrl);
            if (!resp.IsSuccessStatusCode) return (null, false);
            var originalM3u8 = await resp.Content.ReadAsStringAsync();

            if (!ContainsStitchedAd(originalM3u8) || string.IsNullOrWhiteSpace(channelName))
                return (originalM3u8, false);

            var clean = await GetCleanBackupPlaylistAsync(channelName);
            if (!string.IsNullOrEmpty(clean))
                return (clean, true);

            return (originalM3u8, false);
        }
        catch { return (null, false); }
    }

    private static async Task<string?> GetCleanBackupPlaylistAsync(string channel)
    {
        if (VaftBackupCache.TryGetValue(channel, out var cached) && DateTime.UtcNow < cached.ExpiresUtc)
        {
            try
            {
                using var r = await Http.GetAsync(cached.BackupUrl);
                if (r.IsSuccessStatusCode)
                {
                    var txt = await r.Content.ReadAsStringAsync();
                    if (!string.IsNullOrEmpty(txt) && !ContainsStitchedAd(txt)) return txt;
                }
            }
            catch { }
            VaftBackupCache.TryRemove(channel, out _);
        }

        foreach (var (pType, platform) in VaftProfiles)
        {
            try
            {
                var (token, sig) = await FetchAccessTokenAsync(channel, pType, platform);
                if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(sig)) continue;

                var rand = Random.Shared.Next(1000000, 9999999);
                var usherUrl = $"https://usher.ttvnw.net/api/channel/hls/{Uri.EscapeDataString(channel)}.m3u8" +
                               $"?acmb=e30%3D&allow_source=true&fast_bread=true&p={rand}&player_backend=mediaplayer" +
                               $"&playlist_include_framerate=true&reassignments_supported=true&cdm=wv&player_version=1.31.0" +
                               $"&sig={Uri.EscapeDataString(sig)}&token={Uri.EscapeDataString(token)}";

                using var mResp = await Http.GetAsync(usherUrl);
                if (!mResp.IsSuccessStatusCode) continue;
                var masterM3u8 = await mResp.Content.ReadAsStringAsync();

                var mediaUrls = masterM3u8.Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (mediaUrls.Count == 0) continue;

                foreach (var candidateUrl in mediaUrls.Take(2))
                {
                    using var pResp = await Http.GetAsync(candidateUrl);
                    if (!pResp.IsSuccessStatusCode) continue;
                    var mediaTxt = await pResp.Content.ReadAsStringAsync();
                    if (!string.IsNullOrEmpty(mediaTxt) && !ContainsStitchedAd(mediaTxt))
                    {
                        VaftBackupCache[channel] = (candidateUrl, DateTime.UtcNow.AddSeconds(25));
                        return mediaTxt;
                    }
                }
            }
            catch { }
        }
        return null;
    }

    private static async Task<(string? Token, string? Sig)> FetchAccessTokenAsync(string channel, string playerType, string platform)
    {
        // Live-verified clean inline GraphQL query (old @include/persistedQuery returned empty {"data":{}}!)
        var safeChannel = channel.Replace("\"", "").Replace("\\", "");
        string gqlQuery =
            $"{{ streamPlaybackAccessToken(channelName: \"{safeChannel}\", params: {{platform: \"{platform}\", playerBackend: \"mediaplayer\", playerType: \"{playerType}\"}}) {{ value signature }} }}";

        var payload = JsonSerializer.Serialize(new { query = gqlQuery });

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Client-ID", TwitchClientId);

        using var resp = await Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return (null, null);

        var json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var data) &&
            data.TryGetProperty("streamPlaybackAccessToken", out var tok) &&
            tok.ValueKind == JsonValueKind.Object)
        {
            var val = tok.TryGetProperty("value", out var vp) ? vp.GetString() : null;
            var sig = tok.TryGetProperty("signature", out var sp) ? sp.GetString() : null;
            return (val, sig);
        }
        return (null, null);
    }

    [GeneratedRegex(@"^([^#]*)##\+js\((.+)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptletLineRegex();

    [GeneratedRegex(@"/api/channel/hls/([^./?]+)\.m3u8", RegexOptions.IgnoreCase)]
    private static partial Regex UsherChannelRegex();
}
