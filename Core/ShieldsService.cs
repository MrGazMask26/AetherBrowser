using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace AetherV2.Core;

public sealed class FilterListStatus
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string FileName { get; init; } = "";
    public string Url { get; init; } = "";
    public string FallbackUrl { get; init; } = "";
    public int RuleCount { get; set; }
    public string LastUpdatedText { get; set; } = "Henüz indirilmedi";
    public string LastStatus { get; set; } = "Hazır";
    public bool Enabled { get; set; } = true;
}

public sealed record FilterSyncReport(int SucceededLists, int FailedLists, int TotalRules, string Summary);

/// <summary>
/// Native C# uBlock Origin Filter Engine &amp; Live List Updater.
/// Parses official uBlock Origin, EasyList, EasyPrivacy, Peter Lowe, Pop-up/Annoyances,
/// Turkish filter lists, and Custom User Rules for O(1) network domain blocking (with @@ exceptions),
/// aggressive pop-up/redirect protection, and per-site cosmetic CSS hiding.
/// </summary>
public static class ShieldsService
{
    private static readonly object SyncLock = new();
    private static HashSet<string> _blockedDomains = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _thirdPartyBlocked = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _allowedDomains = new(StringComparer.OrdinalIgnoreCase);
    private static List<string> _globalCosmeticSelectors = [];
    private static Dictionary<string, List<string>> _domainCosmeticSelectors = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, List<string>> _domainStyleRules = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, List<string>> _domainPathBlocks = new(StringComparer.OrdinalIgnoreCase); // key = host or host.* -> list of lowercase path fragments
    private static Dictionary<string, List<string>> _hostUrlPathBlocks = new(StringComparer.OrdinalIgnoreCase); // key = target host or host.* -> list of lowercase path fragments

    public static int TotalRulesCount { get; private set; }
    public static string FilterCacheDir { get; private set; } = "";
    public static DateTime? LastFullSyncUtc { get; private set; }
    public static event Action<int>? FiltersUpdated;

    public static string GetSyncStatusSummary()
    {
        int totalEnabled = 0;
        int cachedReady = 0;
        DateTime? newestLocal = LastFullSyncUtc?.ToLocalTime();

        foreach (var fl in FilterLists)
        {
            if (!fl.Enabled) continue;
            totalEnabled++;
            if (string.IsNullOrEmpty(FilterCacheDir)) continue;
            var file = Path.Combine(FilterCacheDir, fl.FileName);
            if (!File.Exists(file)) continue;
            cachedReady++;
            var wt = File.GetLastWriteTime(file);
            if (!newestLocal.HasValue || wt > newestLocal.Value)
                newestLocal = wt;
        }

        if (totalEnabled == 0)
            return "Tüm filtre listeleri devre dışı";
        if (cachedReady == 0 || !newestLocal.HasValue)
            return "Listeler arka planda hazırlanıyor...";

        var dt = newestLocal.Value;
        var timeText = dt.Date == DateTime.Today ? dt.ToString("HH:mm") : dt.ToString("dd.MM HH:mm");
        return $"✓ {cachedReady}/{totalEnabled} liste güncel • Son: {timeText}";
    }

    public static readonly List<FilterListStatus> FilterLists =
    [
        new() { Id = "ublock_filters", Name = "uBlock Origin Ana Filtreler", FileName = "ublock_filters.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/filters.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt" },
        new() { Id = "ublock_badware", Name = "uBlock Kötü Amaçlı Yazılım", FileName = "ublock_badware.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/badware.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt" },
        new() { Id = "ublock_privacy", Name = "uBlock Gizlilik & İzleyici", FileName = "ublock_privacy.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/privacy.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt" },
        new() { Id = "ublock_quick_fixes", Name = "uBlock Hızlı Düzeltmeler", FileName = "ublock_quick_fixes.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt" },
        new() { Id = "ublock_popups", Name = "uBlock Pop-up & Rahatsız Edici Öğeler", FileName = "ublock_annoyances_other.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/annoyances-others.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/annoyances-others.txt" },
        new() { Id = "peter_lowe", Name = "Peter Lowe Reklam Sunucuları", FileName = "peter_lowe.txt",
            Url = "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=1&mimetype=plaintext",
            FallbackUrl = "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=hosts&showintro=0&mimetype=plaintext" },
        new() { Id = "easylist", Name = "EasyList (Küresel Reklamlar)", FileName = "easylist.txt",
            Url = "https://easylist.to/easylist/easylist.txt",
            FallbackUrl = "https://raw.githubusercontent.com/easylist/easylist/master/easylist/easylist_adservers.txt" },
        new() { Id = "easyprivacy", Name = "EasyPrivacy (İzleyiciler)", FileName = "easyprivacy.txt",
            Url = "https://easylist.to/easylist/easyprivacy.txt",
            FallbackUrl = "https://raw.githubusercontent.com/easylist/easylist/master/easyprivacy/easyprivacy_trackingservers.txt" },
        new() { Id = "turkish_filters", Name = "Türkçe Reklam Filtreleri (AdGuard TR)", FileName = "turkish_filters.txt",
            Url = "https://raw.githubusercontent.com/AdguardTeam/FiltersRegistry/master/filters/filter_13_Turkish/filter.txt",
            FallbackUrl = "https://filters.adtidy.org/extension/ublock/filters/13.txt" },
    ];

    private static readonly string[] BuiltinFallbackDomains =
    [
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com",
        "googletagmanager.com", "adservice.google.com", "pagead2.googlesyndication.com",
        "adnxs.com", "adsrvr.org", "criteo.com", "outbrain.com", "taboola.com",
        "popads.net", "popcash.net", "propellerads.com", "exoclick.com", "juicyads.com",
        "mgid.com", "revcontent.com", "scorecardresearch.com", "quantserve.com",
        "hotjar.com", "mixpanel.com", "segment.io", "amazon-adsystem.com", "pubmatic.com",
        "rubiconproject.com", "openx.net", "casalemedia.com", "inkvm.com",
        "adsterra.com", "monetag.com", "clickadu.com", "hilltopads.net", "trafficjunky.net",
        "onclickalgo.com", "betteradsystem.com", "popunder.net", "adskeeper.com", "zedo.com"
    ];

    private static readonly string[] KnownPopupRedirectKeywords =
    [
        "popads", "popcash", "propellerads", "exoclick", "juicyads", "clickadu", "hilltopads",
        "adsterra", "monetag", "onclickalgo", "betteradsystem", "popunder", "trafficjunky",
        "doubleclick.net", "googlesyndication", "outbrain", "taboola", "mgid.com", "adskeeper",
        "/afu.php", "/pop.js", "/redirect?ad", "utm_campaign=pop"
    ];

    public static void Initialize(string cacheDir)
    {
        FilterCacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);

        LoadCachedLists();
        _ = SyncOfficialListsAsync(forceRefresh: false);
    }

    public static void LoadCachedLists()
    {
        var blocked = new HashSet<string>(BuiltinFallbackDomains, StringComparer.OrdinalIgnoreCase);
        var tpBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var globalCosmetic = new List<string>(256);
        var domainCosmetic = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var domainStyles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var domainPathBlocks = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var hostUrlPathBlocks = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        var disabledIds = App.Settings?.Data.DisabledFilterLists ?? [];

        foreach (var fl in FilterLists)
        {
            fl.Enabled = !disabledIds.Any(x => x.Equals(fl.Id, StringComparison.OrdinalIgnoreCase));
            var file = string.IsNullOrEmpty(FilterCacheDir) ? "" : Path.Combine(FilterCacheDir, fl.FileName);
            if (!File.Exists(file))
            {
                fl.RuleCount = 0;
                fl.LastUpdatedText = "Henüz indirilmedi";
                continue;
            }

            fl.LastUpdatedText = File.GetLastWriteTime(file).ToString("dd.MM.yyyy HH:mm");
            if (!fl.Enabled)
            {
                fl.RuleCount = 0;
                fl.LastStatus = "Devre Dışı";
                continue;
            }

            int listRules = 0;
            try
            {
                foreach (var rawLine in File.ReadLines(file))
                {
                    if (ParseFilterLine(rawLine, blocked, tpBlocked, allowed, globalCosmetic, domainCosmetic, domainStyles, domainPathBlocks, hostUrlPathBlocks))
                        listRules++;
                }
                fl.RuleCount = listRules;
                if (fl.LastStatus == "Devre Dışı") fl.LastStatus = "Aktif";
            }
            catch
            {
                fl.LastStatus = "Okuma hatası";
            }
        }

        // Parse Custom User Rules (Brave Content Filtering: domain.com, ||domain.com^, @@||allow.com^, site.com##.ad, site.com##+js(...))
        var customRaw = App.Settings?.Data.CustomShieldRules ?? "";
        if (string.IsNullOrWhiteSpace(customRaw) && App.Settings != null)
        {
            customRaw = ContentFilterEngine.DefaultStarterRules;
            App.Settings.Data.CustomShieldRules = customRaw;
            App.Settings.Save();
        }
        ContentFilterEngine.ReloadFromRules(customRaw);
        if (!string.IsNullOrWhiteSpace(customRaw))
        {
            foreach (var rawLine in customRaw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('!') || trimmed.Contains("##+js(", StringComparison.OrdinalIgnoreCase)) continue;
                if (!trimmed.Contains("##") && !trimmed.StartsWith("||") && !trimmed.StartsWith("@@") && trimmed.Contains('.'))
                    blocked.Add(trimmed.ToLowerInvariant());
                else
                    ParseFilterLine(trimmed, blocked, tpBlocked, allowed, globalCosmetic, domainCosmetic, domainStyles, domainPathBlocks, hostUrlPathBlocks);
            }
        }

        lock (SyncLock)
        {
            _blockedDomains = blocked;
            _thirdPartyBlocked = tpBlocked;
            _allowedDomains = allowed;
            _globalCosmeticSelectors = globalCosmetic;
            _domainCosmeticSelectors = domainCosmetic;
            _domainStyleRules = domainStyles;
            _domainPathBlocks = domainPathBlocks;
            _hostUrlPathBlocks = hostUrlPathBlocks;
            TotalRulesCount = blocked.Count + tpBlocked.Count + globalCosmetic.Count +
                              domainCosmetic.Values.Sum(l => l.Count) +
                              domainStyles.Values.Sum(l => l.Count) +
                              domainPathBlocks.Values.Sum(l => l.Count) +
                              hostUrlPathBlocks.Values.Sum(l => l.Count);
        }

        FiltersUpdated?.Invoke(TotalRulesCount);
    }

    private static bool ParseFilterLine(
        string rawLine,
        HashSet<string> blocked,
        HashSet<string> tpBlocked,
        HashSet<string> allowed,
        List<string> globalCosmetic,
        Dictionary<string, List<string>> domainCosmetic,
        Dictionary<string, List<string>> domainStyles,
        Dictionary<string, List<string>> domainPathBlocks,
        Dictionary<string, List<string>> hostUrlPathBlocks)
    {
        var line = rawLine.Trim();
        if (line.Length < 4 || line[0] == '!' || line[0] == '[' || line[0] == '#') return false;

        // AdGuard CSS injection rules: domain1,domain2#$#body { background-image: none !important; }
        int styleIdx = line.IndexOf("#$#", StringComparison.Ordinal);
        if (styleIdx > 0 && !line.Contains("#@$#") && !line.Contains("#%#"))
        {
            var cssRule = line[(styleIdx + 3)..].Trim();
            if (cssRule.Length >= 5 && cssRule.Contains('{') && cssRule.Contains('}'))
            {
                var domPart = line[..styleIdx];
                bool added = false;
                foreach (var d in domPart.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var dom = NormalizeFilterDomainKey(d);
                    if (dom == null) continue;
                    if (!domainStyles.TryGetValue(dom, out var list))
                    {
                        list = [];
                        domainStyles[dom] = list;
                    }
                    if (list.Count < 60) { list.Add(cssRule); added = true; }
                }
                return added;
            }
            return false;
        }

        // Cosmetic hiding rules: ##selector or domain1,domain2##selector (including wildcard TLDs like filmmakinesi.*)
        int hashIdx = line.IndexOf("##", StringComparison.Ordinal);
        if (hashIdx >= 0 && !line.Contains("#@#") && !line.Contains("#?#") && !line.Contains("#%#"))
        {
            var sel = line[(hashIdx + 2)..].Trim();
            if (string.IsNullOrEmpty(sel) ||
                sel.Contains(":xpath(", StringComparison.OrdinalIgnoreCase) ||
                sel.Contains(":has-text(", StringComparison.OrdinalIgnoreCase) ||
                sel.Contains(":-abp-", StringComparison.OrdinalIgnoreCase) ||
                sel.Contains(":matches-css(", StringComparison.OrdinalIgnoreCase) ||
                sel.Contains(":upward(", StringComparison.OrdinalIgnoreCase) ||
                sel.StartsWith("+js(", StringComparison.OrdinalIgnoreCase))
                return false;

            if (hashIdx == 0)
            {
                if (globalCosmetic.Count < 450 && !sel.Contains(":has(", StringComparison.OrdinalIgnoreCase))
                {
                    globalCosmetic.Add(sel);
                    return true;
                }
            }
            else
            {
                var domPart = line[..hashIdx];
                bool added = false;
                foreach (var d in domPart.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var dom = NormalizeFilterDomainKey(d);
                    if (dom == null) continue;
                    if (!domainCosmetic.TryGetValue(dom, out var list))
                    {
                        list = [];
                        domainCosmetic[dom] = list;
                    }
                    if (list.Count < 120) { list.Add(sel); added = true; }
                }
                return added;
            }
            return false;
        }

        // Exception allow rules: @@||domain.com^
        if (line.StartsWith("@@||", StringComparison.Ordinal))
        {
            var dom = ExtractRuleDomain(line[4..], out _);
            if (dom != null) { allowed.Add(dom); return true; }
            return false;
        }

        // Path-scoped domain rules: /wp-content/tanitim/*$domain=filmmakinesi.* or /binanceps.jpg$domain=filmmakinesi.*|site.org
        if (line[0] == '/' && line.Contains("$domain=", StringComparison.OrdinalIgnoreCase))
        {
            int dol = line.IndexOf('$');
            if (dol > 2)
            {
                var pathPart = line[..dol].Trim().TrimEnd('*').ToLowerInvariant();
                if (pathPart.Length >= 4 && !pathPart.Contains('*'))
                {
                    var optsPart = line[(dol + 1)..];
                    foreach (var opt in optsPart.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!opt.StartsWith("domain=", StringComparison.OrdinalIgnoreCase)) continue;
                        bool added = false;
                        foreach (var d in opt[7..].Split('|', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var dom = NormalizeFilterDomainKey(d);
                            if (dom == null) continue;
                            if (!domainPathBlocks.TryGetValue(dom, out var list))
                            {
                                list = [];
                                domainPathBlocks[dom] = list;
                            }
                            if (list.Count < 60) { list.Add(pathPart); added = true; }
                        }
                        return added;
                    }
                }
            }
            return false;
        }

        // Standard uBlock / ABP domain block rules: ||domain.com^, ||domain.com^$third-party, AND ||domain.com/path/to/ad
        if (line.StartsWith("||", StringComparison.Ordinal))
        {
            var tail = line[2..];
            var dom = ExtractRuleDomain(tail, out string opts);
            if (dom != null)
            {
                if (opts.Contains("third-party") || opts.Contains("3p"))
                {
                    tpBlocked.Add(dom);
                    return true;
                }
                if (string.IsNullOrEmpty(opts) || opts.Contains("script") || opts.Contains("image") ||
                    opts.Contains("subdocument") || opts.Contains("xmlhttprequest") || opts.Contains("popup"))
                {
                    blocked.Add(dom);
                    return true;
                }
                return false;
            }

            // Host + URL path block rule: ||filmmakinesi.*/ucurbeni/lazyload-ucurbeni.js or ||filmmakinesi.de/uploads/malker/*.mp4
            int dol = tail.IndexOf('$');
            var cleanTail = dol >= 0 ? tail[..dol] : tail;
            int slash = cleanTail.IndexOf('/');
            if (slash > 3 && slash < cleanTail.Length - 2)
            {
                var hostKey = NormalizeFilterDomainKey(cleanTail[..slash]);
                var pathFrag = cleanTail[slash..].ToLowerInvariant();
                int star = pathFrag.IndexOf('*');
                if (star >= 0) pathFrag = pathFrag[..star];
                if (hostKey != null && pathFrag.Length >= 4)
                {
                    if (!hostUrlPathBlocks.TryGetValue(hostKey, out var list))
                    {
                        list = [];
                        hostUrlPathBlocks[hostKey] = list;
                    }
                    if (list.Count < 60) { list.Add(pathFrag); return true; }
                }
            }
        }
        return false;
    }

    private static string? NormalizeFilterDomainKey(string raw)
    {
        var dom = raw.Trim().ToLowerInvariant();
        if (dom.Length < 3 || dom.StartsWith('~')) return null;
        if (dom.StartsWith("www.")) dom = dom[4..];
        // Allow exact domain (site.com) or wildcard TLD (filmmakinesi.*)
        if (dom.EndsWith(".*", StringComparison.Ordinal))
        {
            var stem = dom[..^2];
            return (stem.Length >= 3 && !stem.Contains('*') && !stem.Contains('/')) ? dom : null;
        }
        if (dom.Contains('*') || dom.Contains('/') || !dom.Contains('.')) return null;
        return dom;
    }

    private static IEnumerable<string> EnumerateHostLookupKeys(string host)
    {
        var h = (host ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith("www.")) h = h[4..];
        if (h.Length < 3) yield break;

        yield return h;
        int lastDot = h.LastIndexOf('.');
        if (lastDot > 2)
            yield return h[..lastDot] + ".*";

        int firstDot = h.IndexOf('.');
        if (firstDot > 0 && firstDot < lastDot)
        {
            var parent = h[(firstDot + 1)..];
            yield return parent;
            int pLastDot = parent.LastIndexOf('.');
            if (pLastDot > 2)
                yield return parent[..pLastDot] + ".*";
        }
    }

    private static string? ExtractRuleDomain(string tail, out string opts)
    {
        opts = "";
        int dollar = tail.IndexOf('$');
        if (dollar >= 0)
        {
            opts = tail[(dollar + 1)..].ToLowerInvariant();
            tail = tail[..dollar];
        }
        int caret = tail.IndexOf('^');
        if (caret < 0 || caret < tail.Length - 1) return null;

        var dom = tail[..caret].Trim().ToLowerInvariant();
        if (dom.Length < 4 || !dom.Contains('.') || dom.Contains('/') || dom.Contains('*') || dom.Contains(':'))
            return null;
        return dom;
    }

    public static async Task<FilterSyncReport> SyncOfficialListsAsync(bool forceRefresh = false, Action<string>? onProgress = null)
    {
        if (string.IsNullOrEmpty(FilterCacheDir))
            return new FilterSyncReport(0, 0, TotalRulesCount, "Önbellek klasörü hazır değil.");

        using var handler = new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(22) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AetherBrowser/2.0");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };

        int succeeded = 0;
        int failed = 0;
        int idx = 0;
        bool anyDownloaded = false;

        foreach (var fl in FilterLists)
        {
            idx++;
            var dest = Path.Combine(FilterCacheDir, fl.FileName);
            if (!forceRefresh && File.Exists(dest) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(dest)).TotalHours < 24)
            {
                succeeded++;
                continue;
            }

            onProgress?.Invoke($"⏳ ({idx}/{FilterLists.Count}) {fl.Name} indiriliyor...");
            string? content = null;
            string? lastErr = null;

            foreach (var candidateUrl in new[] { fl.Url, fl.FallbackUrl })
            {
                if (string.IsNullOrWhiteSpace(candidateUrl)) continue;
                try
                {
                    // Cache-bust query param on forceRefresh so CDNs return the freshest list
                    var reqUrl = forceRefresh
                        ? (candidateUrl.Contains('?') ? $"{candidateUrl}&_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}" : $"{candidateUrl}?_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}")
                        : candidateUrl;
                    using var resp = await http.GetAsync(reqUrl).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (body.Length > 200)
                    {
                        content = body;
                        break;
                    }
                }
                catch (Exception ex) { lastErr = ex.Message; }
            }

            if (content != null)
            {
                try
                {
                    await File.WriteAllTextAsync(dest, content, Encoding.UTF8).ConfigureAwait(false);
                    fl.LastStatus = "✓ Güncel";
                    fl.LastUpdatedText = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
                    succeeded++;
                    anyDownloaded = true;
                    App.ActivityLog?.Log("SHIELD", "SUCCESS", $"Filtre listesi güncellendi: {fl.Name} ({content.Length / 1024:N0} KB)");
                }
                catch (Exception ex)
                {
                    fl.LastStatus = $"Hata: {ex.Message}";
                    failed++;
                }
            }
            else
            {
                fl.LastStatus = "İndirilemedi";
                failed++;
                App.ActivityLog?.Log("SHIELD", "WARN", $"Filtre listesi indirilemedi ({fl.Name}): {lastErr}");
            }
        }

        if (anyDownloaded || forceRefresh)
        {
            LastFullSyncUtc = DateTime.UtcNow;
            LoadCachedLists();
        }

        var summary = failed == 0
            ? $"✓ {succeeded}/{FilterLists.Count} liste güncellendi — {TotalRulesCount:N0} aktif kural"
            : $"⚠ {succeeded} liste güncellendi, {failed} başarısız — {TotalRulesCount:N0} aktif kural";
        onProgress?.Invoke(summary);
        return new FilterSyncReport(succeeded, failed, TotalRulesCount, summary);
    }

    public static bool ShouldBlock(string url, string pageHost)
    {
        if (string.IsNullOrEmpty(url)) return false;
        // Fast host extraction without Uri allocation when possible
        int schemeIdx = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeIdx < 0) return false;
        int hostStart = schemeIdx + 3;
        int hostEnd = url.IndexOfAny(['/', '?', '#', ':'], hostStart);
        string host = (hostEnd < 0 ? url[hostStart..] : url[hostStart..hostEnd]).ToLowerInvariant();
        if (host.Length < 4 || !host.Contains('.')) return false;

        var pHost = string.IsNullOrEmpty(pageHost) ? "" : pageHost.ToLowerInvariant();
        bool isThirdParty = pHost.Length > 0 && host != pHost && !host.EndsWith("." + pHost, StringComparison.Ordinal);
        string urlPath = hostEnd >= 0 ? url[hostEnd..].ToLowerInvariant() : "/";

        // Zero-Split / Zero-Join subdomain walking + host/page path rules
        lock (SyncLock)
        {
            int pos = 0;
            while (pos >= 0 && pos < host.Length)
            {
                var cand = pos == 0 ? host : host[pos..];
                if (!cand.Contains('.')) break;
                if (_allowedDomains.Contains(cand)) return false;
                if (_blockedDomains.Contains(cand)) return true;
                if (isThirdParty && _thirdPartyBlocked.Contains(cand)) return true;
                int dot = host.IndexOf('.', pos);
                pos = dot >= 0 ? dot + 1 : -1;
            }

            // Target-host path rules (e.g. ||filmmakinesi.*/ucurbeni/lazyload-ucurbeni.js)
            if (_hostUrlPathBlocks.Count > 0 && urlPath.Length > 1)
            {
                foreach (var hk in EnumerateHostLookupKeys(host))
                {
                    if (_hostUrlPathBlocks.TryGetValue(hk, out var paths))
                    {
                        foreach (var pf in paths)
                            if (urlPath.Contains(pf, StringComparison.Ordinal)) return true;
                    }
                }
            }

            // Page-domain path rules (e.g. /wp-content/tanitim/*$domain=filmmakinesi.*)
            if (_domainPathBlocks.Count > 0 && pHost.Length > 3 && urlPath.Length > 1)
            {
                foreach (var pk in EnumerateHostLookupKeys(pHost))
                {
                    if (_domainPathBlocks.TryGetValue(pk, out var paths))
                    {
                        foreach (var pf in paths)
                            if (urlPath.Contains(pf, StringComparison.Ordinal)) return true;
                    }
                }
            }
        }

        if (url.Contains("/pagead/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/adserver/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("youtube.com/api/stats/ads", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    /// <summary>
    /// Strong Pop-up &amp; Ad-Redirect detector: blocks non-user-initiated popups AND known
    /// ad/popunder redirect domains even when disguised as user-initiated clicks!
    /// </summary>
    public static bool ShouldBlockPopup(string targetUrl, string sourceHost, bool isUserInitiated, bool aggressive)
    {
        if (!isUserInitiated) return true;
        if (!aggressive || string.IsNullOrWhiteSpace(targetUrl)) return false;

        var low = targetUrl.ToLowerInvariant();
        if (low.StartsWith("about:blank")) return true;
        foreach (var kw in KnownPopupRedirectKeywords)
            if (low.Contains(kw)) return true;

        if (ShouldBlock(targetUrl, sourceHost)) return true;
        return false;
    }

    public static string GetCosmeticCssForHost(string host)
    {
        var selectors = new List<string>();
        var rawStyles = new List<string>();

        lock (SyncLock)
        {
            foreach (var key in EnumerateHostLookupKeys(host))
            {
                if (_domainCosmeticSelectors.TryGetValue(key, out var list))
                    selectors.AddRange(list);
                if (_domainStyleRules.TryGetValue(key, out var stList))
                    rawStyles.AddRange(stList);
            }
        }

        var sb = new StringBuilder();
        if (selectors.Count > 0)
        {
            sb.Append(string.Join(", ", selectors.Distinct().Take(140)));
            sb.Append(" { display: none !important; visibility: hidden !important; }");
        }
        if (rawStyles.Count > 0)
        {
            foreach (var r in rawStyles.Distinct().Take(60))
                sb.Append('\n').Append(r);
        }
        return sb.ToString();
    }

    public const string YoutubeAdHelperJs = """
        (function(){
          if (!location.hostname.includes('youtube.com')) return;
          if (window.__aetherYtAdHelper) return;
          window.__aetherYtAdHelper = true;
          const style = document.createElement('style');
          style.textContent = 'ytd-ad-slot-renderer, ytd-banner-promo-renderer, #masthead-ad, ytd-promoted-sparkles-web-renderer, .ytp-ad-overlay-container, .ytp-ad-message-container { display: none !important; }';
          (document.head || document.documentElement).appendChild(style);
          setInterval(() => {
            try {
              const skip = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern');
              if (skip) skip.click();
              const adShowing = document.querySelector('.ad-showing');
              const v = document.querySelector('video.html5-main-video');
              if (adShowing && v && isFinite(v.duration) && v.duration > 0) {
                v.muted = true;
                v.currentTime = v.duration;
              }
            } catch(_) {}
          }, 350);
        })();
        """;
}
