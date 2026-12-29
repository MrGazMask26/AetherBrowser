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
    private static HashSet<string> _threatDomains = new(StringComparer.OrdinalIgnoreCase);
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
        new() { Id = "ublock_quick_fixes", Name = "uBlock Origin Hızlı Düzeltmeler (YouTube & Anti-Adblock)", FileName = "ublock_quick_fixes.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt" },
        new() { Id = "ublock_privacy", Name = "uBlock Origin Gizlilik & İzleyici", FileName = "ublock_privacy.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/privacy.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt" },
        new() { Id = "ublock_badware", Name = "uBlock Origin Kötü Amaçlı Yazılım", FileName = "ublock_badware.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/badware.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt" },
        new() { Id = "ublock_popups", Name = "uBlock Origin Pop-up & Rahatsız Edici Öğeler", FileName = "ublock_annoyances_other.txt",
            Url = "https://ublockorigin.github.io/uAssets/filters/annoyances-others.txt",
            FallbackUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/annoyances-others.txt" },
        new() { Id = "phishing_army", Name = "Phishing Army (Oltalama & Sahte Site Kalkanı)", FileName = "phishing_army.txt",
            Url = "https://phishing.army/download/phishing_army_blocklist_extended.txt",
            FallbackUrl = "https://phishing.army/download/phishing_army_blocklist.txt" },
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
        "/afu.php", "/pop.js", "/redirect?ad", "utm_campaign=pop",
        "admaven", "ad-maven", "galaksion", "onclkds", "acscdn", "rtmark", "realsrv",
        "tsyndicate", "trafficstars", "highperformanceformat", "profitablegate", "effectivegate",
        "alwingulla", "thaudray", "dolohen", "gloaphoo", "outoctillery", "whugesto",
        "zoneid=", "clickid=", "click_id=", "bannerid=", "subid=", "aff_id=", "offer_id=",
        "1xbet", "mostbet", "melbet", "pin-up", "betwinner", "casino", "bahis"
    ];

    private static readonly string[] DisposableAdTlds =
    [
        ".xyz", ".top", ".click", ".buzz", ".icu", ".cfd", ".sbs", ".cyou",
        ".mom", ".loan", ".rest", ".gq", ".tk", ".ml", ".ga", ".cf", ".pw", ".bid"
    ];

    public static void Initialize(string cacheDir)
    {
        FilterCacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);

        try
        {
            if (Directory.GetFiles(cacheDir, "*.txt").Length == 0)
            {
                var v1Cache = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".gemini", "antigravity", "scratch", "media_browser", "profile_data", "ublock_filters");
                if (Directory.Exists(v1Cache))
                {
                    foreach (var f in Directory.GetFiles(v1Cache, "*.txt"))
                        File.Copy(f, Path.Combine(cacheDir, Path.GetFileName(f)), overwrite: true);
                }
            }
        }
        catch { }

        // Auto-clean stale legacy non-uBlock filter cache files (EasyList, EasyPrivacy, Peter Lowe, AdGuard TR)
        try
        {
            var activeNames = new HashSet<string>(FilterLists.Select(f => f.FileName), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(cacheDir, "*.txt"))
            {
                var name = Path.GetFileName(f);
                if (!activeNames.Contains(name))
                    try { File.Delete(f); } catch { }
            }
        }
        catch { }

        LoadCachedLists();
        _ = SyncOfficialListsAsync(forceRefresh: false);
    }

    public static void LoadCachedLists()
    {
        var blocked = new HashSet<string>(BuiltinFallbackDomains, StringComparer.OrdinalIgnoreCase);
        var tpBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var threats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            bool isThreatList = fl.Id is "ublock_badware" or "phishing_army";
            try
            {
                foreach (var rawLine in File.ReadLines(file))
                {
                    if (fl.Id == "phishing_army")
                    {
                        var dom = rawLine.Trim().ToLowerInvariant();
                        if (dom.Length >= 4 && dom[0] != '#' && dom[0] != '!' && dom.Contains('.') && !dom.Contains('/') && !dom.Contains(' '))
                        {
                            threats.Add(dom);
                            blocked.Add(dom);
                            listRules++;
                        }
                        continue;
                    }
                    if (ParseFilterLine(rawLine, blocked, tpBlocked, allowed, globalCosmetic, domainCosmetic, domainStyles, domainPathBlocks, hostUrlPathBlocks))
                    {
                        listRules++;
                        if (isThreatList && rawLine.StartsWith("||", StringComparison.Ordinal))
                        {
                            var td = ExtractRuleDomain(rawLine[2..], out var tOpts);
                            if (td != null && string.IsNullOrEmpty(tOpts))
                                threats.Add(td);
                        }
                    }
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
            _threatDomains = threats;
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

    private static bool HasUnsupportedOrNonBlockingOptions(string opts)
    {
        if (string.IsNullOrEmpty(opts)) return false;
        return opts.Contains("domain=") || opts.Contains("badfilter") ||
               opts.Contains("removeparam") || opts.Contains("urlskip") ||
               opts.Contains("uritransform") || opts.Contains("csp=") ||
               opts.Contains("redirect=") || opts.Contains("redirect-rule=") ||
               opts.Contains("permissions=") || opts.Contains("header=") ||
               opts.Contains("replace=") || opts.Contains("ping") ||
               opts.Contains("beacon") || opts.Contains("doc") ||
               opts.Contains("document") || opts.Contains("denyallow=") ||
               opts.Contains("from=") || opts.Contains("to=") ||
               opts.Contains("method=") || opts.Contains("1p") ||
               opts.Contains("first-party") || opts.Contains("strict1p");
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
                // Never promote domain-scoped rules (e.g. ||twitch.tv^$xhr,3p,domain=controlc.com)
                // or non-blocking modifiers ($csp, $removeparam, $urlskip, $badfilter, $redirect) into global domain blocks!
                if (HasUnsupportedOrNonBlockingOptions(opts))
                    return false;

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
            var pathOpts = dol >= 0 ? tail[(dol + 1)..].ToLowerInvariant() : "";
            if (HasUnsupportedOrNonBlockingOptions(pathOpts))
                return false;

            var cleanTail = dol >= 0 ? tail[..dol] : tail;
            int slash = cleanTail.IndexOf('/');
            if (slash > 3 && slash < cleanTail.Length - 2)
            {
                var hostKey = NormalizeFilterDomainKey(cleanTail[..slash]);
                var pathFrag = cleanTail[slash..].TrimEnd('^').TrimEnd('*').ToLowerInvariant();
                // Never add query-only / generic search or root-asset paths as hard path blocks
                if (pathFrag.EndsWith('?') ||
                    pathFrag is "/url" or "/url?" or "/search" or "/search?" or "/redirect"
                        or "/shreddit/" or "/assets/" or "/static/" or "/js/" or "/css/"
                        or "/api/" or "/v1/" or "/v2/" or "/cdn/" or "/media/" or "/img/" or "/images/"
                        or "/scripts/" or "/styles/" or "/wp-content/" or "/wp-includes/")
                    return false;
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
        // Allow exact domain (site.com), wildcard TLD (filmmakinesi.*), or mid-wildcard (filmmakinesi*.com -> filmmakinesi.*)
        if (dom.EndsWith(".*", StringComparison.Ordinal))
        {
            var stem = dom[..^2];
            return (stem.Length >= 3 && !stem.Contains('*') && !stem.Contains('/')) ? dom : null;
        }
        int starIdx = dom.IndexOf('*');
        if (starIdx >= 3 && !dom.Contains('/'))
        {
            var stem = dom[..starIdx].TrimEnd('.');
            if (stem.Length >= 3 && !stem.Contains('*'))
                return stem + ".*";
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
        string pRoot = GetRegistrableDomain(pHost);
        string hRoot = GetRegistrableDomain(host);
        bool isThirdParty = pRoot.Length > 0 && !hRoot.Equals(pRoot, StringComparison.Ordinal);
        string urlPath = hostEnd >= 0 ? url[hostEnd..].ToLowerInvariant() : "/";

        // Never block core Google Search navigation/redirect endpoints
        if ((host == "google.com" || host.EndsWith(".google.com") || host.Contains(".google.")) &&
            (urlPath.StartsWith("/search", StringComparison.Ordinal) ||
             urlPath.StartsWith("/url?", StringComparison.Ordinal) ||
             urlPath.StartsWith("/imghp", StringComparison.Ordinal) ||
             urlPath.StartsWith("/maps", StringComparison.Ordinal)))
            return false;

        // On YouTube, avoid blanket third-party/bait domain blocking that triggers YouTube's anti-adblock;
        // let uBlock Origin's quick-fixes JSON pruner + playback recovery handle YouTube ads cleanly.
        if (pHost.Contains("youtube.com"))
        {
            return url.Contains("youtube.com/pagead/", StringComparison.OrdinalIgnoreCase) ||
                   url.Contains("youtube.com/api/stats/ads", StringComparison.OrdinalIgnoreCase) ||
                   url.Contains("youtube.com/ptracking", StringComparison.OrdinalIgnoreCase) ||
                   url.Contains("youtube.com/get_midroll_info", StringComparison.OrdinalIgnoreCase);
        }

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

            // Target-host path rules (e.g. ||filmmakinesi.*/ucurbeni/lazyload-ucurbeni.js or ||redditstatic.com/shreddit/*/xpromo-...)
            if (_hostUrlPathBlocks.Count > 0 && urlPath.Length > 1)
            {
                foreach (var hk in EnumerateHostLookupKeys(host))
                {
                    if (_hostUrlPathBlocks.TryGetValue(hk, out var paths))
                    {
                        foreach (var pf in paths)
                            if (MatchesPathPattern(urlPath, pf)) return true;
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
                            if (MatchesPathPattern(urlPath, pf)) return true;
                    }
                }
            }
        }

        if (url.Contains("/pagead/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/adserver/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("youtube.com/api/stats/ads", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("youtube.com/ptracking", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("youtube.com/get_midroll_info", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/ucurbeni/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/uploads/malker/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("adbetnetwork", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static bool MatchesPathPattern(string urlPath, string pattern)
    {
        if (!pattern.Contains('*'))
            return urlPath.Contains(pattern, StringComparison.Ordinal);

        int cursor = 0;
        int start = 0;
        while (start <= pattern.Length)
        {
            int nextStar = pattern.IndexOf('*', start);
            int len = (nextStar < 0 ? pattern.Length : nextStar) - start;
            if (len > 0)
            {
                var seg = pattern.AsSpan(start, len);
                int hit = urlPath.AsSpan(cursor).IndexOf(seg, StringComparison.Ordinal);
                if (hit < 0) return false;
                cursor += hit + len;
            }
            if (nextStar < 0) break;
            start = nextStar + 1;
        }
        return true;
    }

    private static string GetRegistrableDomain(string host)
    {
        if (string.IsNullOrEmpty(host)) return "";
        var h = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        int lastDot = h.LastIndexOf('.');
        if (lastDot <= 0) return h;
        int prevDot = h.LastIndexOf('.', lastDot - 1);
        if (prevDot < 0) return h;
        // Handle common 2-level TLDs like .com.tr, .co.uk, .org.tr, .net.tr
        var tld = h[(lastDot + 1)..];
        var sld = h[(prevDot + 1)..lastDot];
        if (tld.Length == 2 && (sld is "com" or "co" or "org" or "net" or "gov" or "edu" or "gen" or "web"))
        {
            int prev2 = h.LastIndexOf('.', prevDot - 1);
            return prev2 < 0 ? h : h[(prev2 + 1)..];
        }
        return h[(prevDot + 1)..];
    }

    /// <summary>
    /// Returns a stealthy 200 OK neutral stub (instead of 403 Blocked) for anti-adblock sensitive
    /// requests (YouTube ad/telemetry endpoints, adsbygoogle.js, gpt.js, Turkish movie site bait scripts)
    /// so script onerror / fetch().catch() anti-adblock checks cannot detect Aether Shields.
    /// </summary>
    public static bool TryGetStealthStub(string url, string pageHost, bool isScript, bool isXhrOrFetch, out string contentType, out string body)
    {
        var lowUrl = url.ToLowerInvariant();
        var lowPage = (pageHost ?? "").ToLowerInvariant();

        bool isYoutube = lowPage.Contains("youtube.com") || lowUrl.Contains("youtube.com/") || lowUrl.Contains("googlevideo.com/pagead");
        bool isBaitScript = lowUrl.Contains("adsbygoogle") || lowUrl.Contains("gpt.js") ||
                            lowUrl.Contains("doubleclick.net") || lowUrl.Contains("googlesyndication.com") ||
                            lowUrl.Contains("googleadservices.com") || lowUrl.Contains("ucurbeni") ||
                            lowUrl.Contains("adbetnetwork") || lowUrl.Contains("fuckadblock") ||
                            lowUrl.Contains("blockadblock") || lowUrl.Contains("adblock");

        if (isYoutube || isBaitScript || isScript || isXhrOrFetch)
        {
            if (isScript || lowUrl.Contains(".js"))
            {
                contentType = "application/javascript; charset=utf-8";
                body = "/* aether-shield */ (function(){try{window.adsbygoogle=window.adsbygoogle||{loaded:true,push:function(){return 0;}};window.canRunAds=true;window.isAdBlockActive=false;}catch(e){}})();";
                return true;
            }
            if (isXhrOrFetch || lowUrl.Contains("/api/") || lowUrl.Contains("json"))
            {
                contentType = "application/json; charset=utf-8";
                body = "{}";
                return true;
            }
            contentType = "text/plain; charset=utf-8";
            body = "";
            return true;
        }

        contentType = "";
        body = "";
        return false;
    }

    /// <summary>
    /// Strong Pop-up &amp; Ad-Redirect detector: blocks non-user-initiated popups AND known
    /// ad/popunder redirect domains even when disguised as user-initiated clicks!
    /// </summary>
    public static bool ShouldBlockPopup(string targetUrl, string sourceHost, bool isUserInitiated, bool aggressive)
    {
        if (!isUserInitiated) return true;
        if (string.IsNullOrWhiteSpace(targetUrl)) return true;

        var low = targetUrl.ToLowerInvariant();
        if (low.StartsWith("about:blank") || low.StartsWith("javascript:")) return true;

        // Always block known popunder/ad-network redirect URLs even when ShieldsAggressivePopups is off
        foreach (var kw in KnownPopupRedirectKeywords)
            if (low.Contains(kw)) return true;

        if (ShouldBlock(targetUrl, sourceHost)) return true;

        if (!aggressive) return false;

        // Aggressive mode: block cross-origin popups to disposable spam/popunder TLDs or deep tracking redirect paths
        if (Uri.TryCreate(targetUrl, UriKind.Absolute, out var tu))
        {
            var tHost = tu.Host.ToLowerInvariant();
            var sRoot = GetRegistrableDomain((sourceHost ?? "").ToLowerInvariant());
            var tRoot = GetRegistrableDomain(tHost);
            bool crossOrigin = !string.IsNullOrEmpty(sRoot) && !sRoot.Equals(tRoot, StringComparison.Ordinal);

            if (crossOrigin)
            {
                foreach (var tld in DisposableAdTlds)
                    if (tHost.EndsWith(tld, StringComparison.Ordinal)) return true;

                // Long opaque tracking redirect URLs (>160 chars with random token/redirect paths) opened as cross-origin popups
                var path = tu.AbsolutePath.ToLowerInvariant();
                if (path.Contains("/redir") || path.Contains("/click") || path.Contains("/go/") ||
                    path.Contains("/out/") || path.Contains("/trk") || path.Contains("/jump") ||
                    (tu.Query.Length > 140 && (path.Length <= 3 || path.EndsWith(".php"))))
                    return true;
            }
        }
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
          const host = (location.hostname || '').toLowerCase();
          if (!host.includes('youtube.com')) return;
          if (window.__aetherYtAdHelper) return;
          window.__aetherYtAdHelper = true;

          // ── uBlock Origin Quick-Fixes YouTube Anti-Adblock Playback Recovery State ──
          // Cycles outbound /youtubei/v1/player requests through ['channel', 'oaeb', 'eafg']
          // whenever YouTube returns UNPLAYABLE (answer/3037019) or stalls at 0.00 s / 0x0.
          const isEmbed = location.href.startsWith('https://www.youtube.com/embed/');
          const ALL_MODES = isEmbed ? ['channel', 'eafg'] : ['channel', 'oaeb', 'eafg'];
          let activeMode = '';
          let modeIndex = -1;
          let lastVideoId = '';
          let lastReloadTs = 0;
          let bufferSignal = false;

          // 1. Recursive JSON pruner for ytInitialPlayerResponse & JSON.parse
          const AD_KEYS = new Set(['adPlacements', 'playerAds', 'adSlots', 'adBreakHeartbeatParams', 'adBreakParams']);
          function pruneAds(obj, depth) {
            if (!obj || typeof obj !== 'object' || depth > 8) return obj;
            if (Array.isArray(obj)) {
              for (let i = obj.length - 1; i >= 0; i--) {
                const it = obj[i];
                if (it && typeof it === 'object' && (it.adSlotRenderer || it.promotedSparklesWebRenderer || it.inFeedAdLayoutRenderer || it.bannerPromoRenderer || it.statementBannerRenderer)) {
                  obj.splice(i, 1);
                } else {
                  pruneAds(it, depth + 1);
                }
              }
              return obj;
            }
            for (const k of AD_KEYS) {
              if (k in obj) {
                try { delete obj[k]; } catch(_) { obj[k] = []; }
              }
            }
            if (obj.playerResponse && typeof obj.playerResponse === 'object') pruneAds(obj.playerResponse, depth + 1);
            if (obj.contents && typeof obj.contents === 'object') pruneAds(obj.contents, depth + 1);
            if (obj.onResponseReceivedEndpoints && Array.isArray(obj.onResponseReceivedEndpoints)) pruneAds(obj.onResponseReceivedEndpoints, depth + 1);
            if (obj.entries && Array.isArray(obj.entries)) {
              for (let i = obj.entries.length - 1; i >= 0; i--) {
                if (obj.entries[i]?.command?.reelWatchEndpoint?.adClientParams?.isAd) obj.entries.splice(i, 1);
              }
            }
            return obj;
          }

          // Raw text replacement (works on both JSON and chunked web_streaming_watch / get_watch payloads)
          function stripAdKeysRaw(txt) {
            if (!txt || typeof txt !== 'string') return txt;
            if (!txt.includes('adPlacements') && !txt.includes('adSlots') && !txt.includes('playerAds')) return txt;
            return txt
              .replace(/"adPlacements"\s*:/g, '"no_ads":')
              .replace(/"adSlots"\s*:/g, '"no_ads_s":')
              .replace(/"playerAds"\s*:/g, '"no_ads_p":');
          }

          // 2. Patch JSON.stringify to inject uBlock's clientScreen=CHANNEL / oaeb / eafg fallback on /player requests
          try {
            const origStringify = JSON.stringify;
            JSON.stringify = function(value, replacer, space) {
              if (activeMode && value && typeof value === 'object' && !value.createCommentParams &&
                  value.context && value.context.client && value.context.client.clientName === 'WEB' &&
                  (value.playbackContext || value.videoId || value.attestationRequest)) {
                try {
                  if (activeMode === 'channel') {
                    value.context.client.clientScreen = 'CHANNEL';
                  } else if (activeMode === 'oaeb') {
                    value.params = 'oAEBogYBLg';
                  } else if (activeMode === 'eafg') {
                    value.params = 'eAFgAQ';
                  }
                  const cpc = value.playbackContext && value.playbackContext.contentPlaybackContext;
                  if (cpc && typeof cpc.referer === 'string' && !cpc.referer.endsWith('#reloadxhr')) {
                    cpc.referer = cpc.referer + '#reloadxhr';
                  }
                } catch(_) {}
              }
              return origStringify.call(this, value, replacer, space);
            };
          } catch(_) {}

          // 3. Trap window.ytInitialPlayerResponse BEFORE YouTube scripts read it
          try {
            let _ytInitResp = window.ytInitialPlayerResponse;
            if (_ytInitResp) pruneAds(_ytInitResp, 0);
            Object.defineProperty(window, 'ytInitialPlayerResponse', {
              configurable: true,
              get: () => _ytInitResp,
              set: (val) => { _ytInitResp = pruneAds(val, 0); }
            });
          } catch(_) {}

          // 4. Patch JSON.parse to strip YouTube player ad payloads
          try {
            const origParse = JSON.parse;
            JSON.parse = function(text, reviver) {
              const res = origParse.call(this, text, reviver);
              if (res && typeof res === 'object' && typeof text === 'string' &&
                  (text.includes('adPlacements') || text.includes('playerAds') || text.includes('adSlots') || text.includes('adSlotRenderer'))) {
                try { pruneAds(res, 0); } catch(_) {}
              }
              return res;
            };
          } catch(_) {}

          // 5. Patch fetch() for /youtubei/v1/player, /next, /reel, get_watch, playlist (raw text replace handles chunked responses too!)
          const origFetch = window.fetch;
          async function aetherFetch(input, init) {
            const url = typeof input === 'string' ? input : (input && input.url ? input.url : '');
            const resp = await origFetch.apply(this, arguments);
            if (url && (url.includes('/youtubei/v1/player') || url.includes('/youtubei/v1/next') ||
                        url.includes('/youtubei/v1/reel/') || url.includes('get_watch') || url.includes('playlist?'))) {
              try {
                const clone = resp.clone();
                const txt = await clone.text();
                const cleaned = stripAdKeysRaw(txt);
                if (cleaned !== txt) {
                  const headers = new Headers(resp.headers);
                  headers.delete('content-length');
                  return new Response(cleaned, { status: resp.status, statusText: resp.statusText, headers });
                }
              } catch(_) {}
            }
            return resp;
          }
          try {
            if (origFetch) window.fetch = aetherFetch;
          } catch(_) {}

          // 6. Prevent YouTube's hidden-iframe fetch bypass (trusted-prevent-dom-bypass)
          try {
            const origAppend = Node.prototype.appendChild;
            Node.prototype.appendChild = function(child) {
              const res = origAppend.call(this, child);
              if (child && child.tagName === 'IFRAME') {
                try {
                  if (child.contentWindow && child.contentWindow.fetch && origFetch) {
                    child.contentWindow.fetch = aetherFetch;
                  }
                } catch(_) {}
              }
              return res;
            };
          } catch(_) {}

          // 7. Patch XMLHttpRequest for /player, /next, watch?, playlist?
          try {
            const origOpen = XMLHttpRequest.prototype.open;
            XMLHttpRequest.prototype.open = function(method, url) {
              this.__aetherUrl = typeof url === 'string' ? url : '';
              return origOpen.apply(this, arguments);
            };
            const rtDesc = Object.getOwnPropertyDescriptor(XMLHttpRequest.prototype, 'responseText');
            if (rtDesc && rtDesc.get) {
              Object.defineProperty(XMLHttpRequest.prototype, 'responseText', {
                configurable: true,
                get: function() {
                  const raw = rtDesc.get.call(this);
                  const u = this.__aetherUrl || '';
                  if (raw && (u.includes('/youtubei/v1/player') || u.includes('/youtubei/v1/next') || u.includes('watch?') || u.includes('playlist?'))) {
                    return stripAdKeysRaw(raw);
                  }
                  return raw;
                }
              });
            }
          } catch(_) {}

          // 8. Neutralize YouTube anti-adblock onAbnormalityDetected + stall detection hooks (uBlock quick-fixes)
          try {
            window.Promise.prototype.then = new Proxy(window.Promise.prototype.then, {
              apply(target, thisArg, args) {
                if (typeof args[0] === 'function' && args[0].toString().includes('onAbnormalityDetected')) {
                  args[0] = function() {};
                }
                return Reflect.apply(target, thisArg, args);
              }
            });
            window.Map.prototype.has = new Proxy(window.Map.prototype.has, {
              apply(target, thisArg, args) {
                if (args && args[0] === 'onSnackbarMessage') bufferSignal = true;
                return Reflect.apply(target, thisArg, args);
              }
            });
          } catch(_) {}

          // 9. Comprehensive CSS hiding (ads + anti-adblock enforcement popup + keep player visible)
          function injectCss() {
            if (document.getElementById('__aether_yt_adcss')) return;
            const style = document.createElement('style');
            style.id = '__aether_yt_adcss';
            style.textContent = [
              'ytd-ad-slot-renderer, ytd-in-feed-ad-layout-renderer, ytd-banner-promo-renderer, #masthead-ad,',
              'ytd-promoted-sparkles-web-renderer, ytd-promoted-video-renderer, ytd-display-ad-renderer,',
              'ytd-companion-slot-renderer, ytd-action-companion-ad-renderer, #player-ads,',
              'ytd-player-legacy-desktop-watch-ads-renderer, ytd-statement-banner-renderer,',
              'ytd-engagement-panel-section-list-renderer[target-id="engagement-panel-ads"],',
              '.ytp-ad-overlay-container, .ytp-ad-message-container, .ytp-ad-action-interstitial,',
              'ytd-enforcement-message-view-model, tp-yt-paper-dialog:has(ytd-enforcement-message-view-model),',
              'tp-yt-iron-overlay-backdrop.opened { display: none !important; }',
              'ytd-watch-flexy[player-unavailable]:has(a[href*="3037019"]) :is(#player-container-outer, #ytd-player > #container) { visibility: visible !important; }'
            ].join('\n');
            (document.head || document.documentElement)?.appendChild(style);
          }
          injectCss();
          document.addEventListener('DOMContentLoaded', injectCss, { once: true });

          // 10. Anti-adblock playback recovery (channel -> oaeb -> eafg) + SSAP fast-skip
          let savedMute = null;
          let savedRate = null;

          function triggerFallbackReload(player, vid, startSec) {
            if (!player || !vid || typeof player.loadVideoById !== 'function') return;
            if (Date.now() - lastReloadTs < 2200) return;
            modeIndex++;
            if (modeIndex >= ALL_MODES.length) {
              // All fallback modes tried for this video; reset to clean mode once
              activeMode = '';
              return;
            }
            activeMode = ALL_MODES[modeIndex];
            lastReloadTs = Date.now();
            bufferSignal = false;
            try {
              const flexy = document.querySelector('ytd-watch-flexy[player-unavailable]');
              if (flexy) flexy.removeAttribute('player-unavailable');
              const errEl = document.querySelector('yt-playability-error-supported-renderers#error-screen');
              if (errEl) errEl.style.display = 'none';
            } catch(_) {}
            try {
              player.loadVideoById(vid, startSec || 0);
            } catch(_) {}
          }

          setInterval(() => {
            try {
              injectCss();

              const isWatch = location.href.includes('/watch?') || location.href.includes('/embed/');
              const currentVid = new URLSearchParams(location.search).get('v') || '';
              if (!isWatch) {
                modeIndex = -1;
                activeMode = '';
                lastVideoId = '';
              } else if (currentVid && currentVid !== lastVideoId) {
                lastVideoId = currentVid;
                modeIndex = -1;
                activeMode = '';
                bufferSignal = false;
              }

              // Dismiss anti-adblock enforcement popup & resume video
              const enf = document.querySelector('ytd-enforcement-message-view-model');
              if (enf) {
                const dlg = enf.closest('tp-yt-paper-dialog');
                if (dlg) dlg.remove(); else enf.remove();
                document.querySelectorAll('tp-yt-iron-overlay-backdrop').forEach(b => b.remove());
                const v = document.querySelector('video.html5-main-video');
                if (v && v.paused) v.play().catch(() => {});
              }

              const player = document.getElementById('movie_player');
              if (isWatch && player && typeof player.getPlayerResponse === 'function') {
                const resp = player.getPlayerResponse();
                const stats = typeof player.getStatsForNerds === 'function' ? player.getStatsForNerds() : null;
                const stateObj = typeof player.getPlayerStateObject === 'function' ? player.getPlayerStateObject() : null;
                const isBuffering = !!(stateObj && stateObj.isBuffering);
                const status = resp?.playabilityStatus?.status;
                const errScreen = resp?.playabilityStatus?.errorScreen;
                const vid = currentVid || resp?.videoDetails?.videoId || '';
                const startSec = resp?.playerConfig?.playbackStartConfig?.startSeconds || parseInt(new URLSearchParams(location.search).get('t') || '0', 10) || 0;

                // Case A: YouTube returned UNPLAYABLE / ERROR anti-adblock screen (3037019 or enforcement)
                if ((status === 'UNPLAYABLE' || status === 'ERROR') && !errScreen?.playerErrorMessageRenderer?.playerCaptchaViewModel) {
                  const errTxt = JSON.stringify(errScreen || '').toLowerCase();
                  if (errTxt.includes('3037019') || errTxt.includes('ad blocker') || errTxt.includes('reklam engelleyici') || errTxt.includes('enforcement') || errTxt.includes('interstitial')) {
                    triggerFallbackReload(player, vid, startSec);
                  }
                }
                // Case B: Anti-adblock infinite spinner (0.00 s buffer & 0x0 resolution)
                else if (isBuffering && bufferSignal && stats && stats.buffer_health_seconds === '0.00 s' && stats.resolution === '0x0') {
                  triggerFallbackReload(player, vid, startSec);
                }
                // Case C: DOM shows enforcement error screen inside player even if getPlayerResponse is stale
                else {
                  const errLink = document.querySelector('#player-error-message-container a[href*="3037019"], #error-screen a[href*="3037019"]');
                  if (errLink) {
                    triggerFallbackReload(player, vid, startSec);
                  }
                }
              }

              // Skip any residual SSAP server-side ad smoothly and restore audio/speed
              const skip = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button');
              if (skip) skip.click();

              const adShowing = document.querySelector('.ad-showing, .ad-interrupting');
              const v = document.querySelector('video.html5-main-video');
              if (adShowing && v) {
                if (savedMute === null) savedMute = v.muted;
                if (savedRate === null) savedRate = v.playbackRate || 1;
                v.muted = true;
                try { v.playbackRate = 16; } catch(_) {}
                if (isFinite(v.duration) && v.duration > 0.2) {
                  v.currentTime = Math.max(v.currentTime, v.duration - 0.05);
                }
                if (player && typeof player.seekTo === 'function' && isFinite(v.duration) && v.duration > 0) {
                  try { player.seekTo(v.duration, true); } catch(_) {}
                }
              } else if (!adShowing && v && (savedMute !== null || savedRate !== null)) {
                if (savedMute !== null) { v.muted = savedMute; savedMute = null; }
                if (savedRate !== null) { try { v.playbackRate = savedRate; } catch(_) {} savedRate = null; }
              }
            } catch(_) {}
          }, 250);
        })();
        """;

    /// <summary>
    /// Universal Anti-Adblock, Popunder &amp; Streaming-Site Shield (filmmakinesi.*, Turkish movie sites &amp; embedded video player iframes).
    /// Runs at DocumentCreated in both top-level documents and cross-origin player iframes.
    /// </summary>
    public const string StreamingAntiAdblockJs = """
        (function(){
          const host = (location.hostname || '').toLowerCase();
          if (!host || host.includes('youtube.com')) return;
          if (window.__aetherStreamingShield) return;
          window.__aetherStreamingShield = true;

          const ref = (document.referrer || '').toLowerCase();
          const isInIframe = (function(){ try { return window.self !== window.top; } catch(_) { return true; } })();
          const isTrustedPlatform = /(google\.|youtube\.|github\.|microsoft\.|apple\.|discord\.|twitch\.|spotify\.|netflix\.|primevideo\.|disneyplus\.|vimeo\.|cloudflare\.|hcaptcha\.|recaptcha\.|stripe\.|paypal\.)/.test(host);
          const isFilmmakinesi = host.includes('filmmakinesi') || ref.includes('filmmakinesi');
          const isStreamingHost = isFilmmakinesi ||
            /hdfilm|filmizle|fullhdfilm|dizipal|dizibox|dizigom|yabancidizi|cehennem|closeload|vidmoly|filemoon|streamtape|hdvid|rapidvid|sibnet|ok\.ru|molystream|vidoza|mixdrop|dood|miraculous\.to|aniwatch|hianime|gogoanime|9anime|aniwave|fmovies|soap2day|vidsrc|vidhide|streamwish|filelions|luluvdo|voe\.|mp4upload|megacloud|rabbitstream|uqload|upstream|streamhub|supervideo|turbovid|embed/.test(host);

          // 1. Stealth anti-adblock bait variables (defeats adsbygoogle / fuckAdBlock / canRunAds checks)
          try {
            window.canRunAds = true;
            window.isAdBlockActive = false;
            window.adblock = false;
            window.adBlockDetected = false;
            window.adsbygoogle = window.adsbygoogle || { loaded: true, push: function(){ return 0; } };
            const fakeFab = {
              onDetected: function(){ return this; },
              onNotDetected: function(fn){ try { if (typeof fn === 'function') setTimeout(fn, 0); } catch(_){} return this; },
              on: function(detected, fn){ if (!detected && typeof fn === 'function') try { setTimeout(fn, 0); } catch(_){} return this; },
              check: function(){ return false; },
              setOption: function(){ return this; }
            };
            window.fuckAdBlock = window.fuckAdBlock || fakeFab;
            window.blockAdBlock = window.blockAdBlock || fakeFab;
          } catch(_) {}

          // 1B. Universal Popunder & Cross-Origin Embed Click-Hijack Blocker
          // Runs on ALL streaming sites AND ALL non-trusted embedded video/player iframes (e.g. miraculous.to embeds!)
          const shouldShieldPopunders = isStreamingHost || (isInIframe && !isTrustedPlatform);
          if (shouldShieldPopunders) {
            const fakeWin = { closed: false, focus(){}, blur(){}, close(){}, postMessage(){}, location: { href: 'about:blank' } };
            const adPopupRx = /t\.me\/|bit\.ly\/|cutt\.ly\/|tinyurl\.|1xbet|mostbet|melbet|bet|casino|bahis|bonus|slot|popads|popcash|propeller|monetag|clickadu|adsterra|exoclick|adbetnetwork|ucurbeni|admaven|galaksion|onclkds|rtmark|realsrv|tsyndicate|highperformanceformat|profitablegate|effectivegate|zoneid=|clickid=|click_id=|subid=/i;
            try {
              const origOpen = window.open;
              window.open = function(url, name, specs) {
                const u = (url || '').toString().trim();
                if (!u || u.toLowerCase() === 'about:blank' || adPopupRx.test(u)) return fakeWin;
                try {
                  const targetHost = new URL(u, location.href).hostname.toLowerCase();
                  if (targetHost && targetHost !== host && !targetHost.endsWith('.' + host)) return fakeWin;
                } catch(_) { return fakeWin; }
                return origOpen.apply(this, arguments);
              };
            } catch(_) {}

            // Defuse synthetic detached <a target="_blank"> popunder .click() tricks
            try {
              const origAnchorClick = HTMLAnchorElement.prototype.click;
              HTMLAnchorElement.prototype.click = function() {
                try {
                  const href = (this.getAttribute('href') || this.href || '').trim();
                  const tgt = (this.getAttribute('target') || '').toLowerCase();
                  if ((tgt === '_blank' || !this.isConnected) && href) {
                    if (adPopupRx.test(href)) return;
                    const th = new URL(href, location.href).hostname.toLowerCase();
                    if (th && th !== host && !th.endsWith('.' + host)) return;
                  }
                } catch(_) {}
                return origAnchorClick.apply(this, arguments);
              };
            } catch(_) {}

            // Strip invisible click-hijack overlays sitting directly on top of <video> or player <iframe>
            function stripTransparentOverlays() {
              try {
                const hasPlayer = document.querySelector('video, iframe[src*="embed"], iframe[src*="player"], iframe[src*="stream"], iframe[src*="vid"], .jwplayer, .plyr, .video-js');
                if (!hasPlayer && !isInIframe) return;
                document.querySelectorAll('a[target="_blank"], div').forEach(el => {
                  if (!el || el.tagName === 'BODY' || el.tagName === 'HTML') return;
                  if (el.querySelector('video, iframe')) return;
                  const cs = getComputedStyle(el);
                  if (cs.position !== 'fixed' && cs.position !== 'absolute') return;
                  const z = parseInt(cs.zIndex, 10) || 0;
                  if (z < 50) return;
                  const r = el.getBoundingClientRect();
                  if (r.width < 220 || r.height < 140) return;
                  const isBlank = (el.innerText || '').trim().length === 0 && !el.querySelector('img, svg, button, input');
                  const isTransparent = cs.opacity === '0' || cs.backgroundColor === 'rgba(0, 0, 0, 0)' || cs.backgroundColor === 'transparent';
                  if (isBlank && isTransparent) {
                    el.style.setProperty('display', 'none', 'important');
                    el.style.setProperty('pointer-events', 'none', 'important');
                  }
                });
              } catch(_) {}
            }
            setTimeout(stripTransparentOverlays, 500);
            setTimeout(stripTransparentOverlays, 1600);
            setTimeout(stripTransparentOverlays, 3200);
          }

          if (!isStreamingHost) return;

          // 2. Defuse click-hijack / popunder event listeners (e.g. AdGuard TR: prevent-addEventListener click checkTarget)
          try {
            const origAdd = EventTarget.prototype.addEventListener;
            EventTarget.prototype.addEventListener = function(type, listener, options) {
              if ((type === 'click' || type === 'mousedown' || type === 'pointerdown' || type === 'mouseup') && typeof listener === 'function') {
                try {
                  const src = Function.prototype.toString.call(listener);
                  if (/checkTarget|ucurbeni|popunder|adbetnetwork|onclickalgo|clickadu|propellerads|popads|monetag|betlink|bahis/i.test(src)) {
                    return;
                  }
                } catch(_) {}
              }
              return origAdd.apply(this, arguments);
            };
          } catch(_) {}

          // 3. Block popunder / betting / cross-origin ad window.open() on streaming sites & player iframes
          try {
            const origOpen = window.open;
            const fakeWin = { closed: false, focus(){}, blur(){}, close(){}, postMessage(){}, location: { href: 'about:blank' } };
            window.open = function(url, name, specs) {
              const u = (url || '').toString().trim().toLowerCase();
              if (!u || u === 'about:blank' ||
                  /t\.me\/|bit\.ly\/|cutt\.ly\/|tinyurl\.|1xbet|bet|casino|bahis|bonus|slot|popads|popcash|propeller|monetag|clickadu|adsterra|exoclick|adbetnetwork|ucurbeni/.test(u)) {
                return fakeWin;
              }
              try {
                const targetHost = new URL(u, location.href).hostname.toLowerCase();
                if (targetHost && targetHost !== host && !targetHost.endsWith('.' + host)) {
                  return fakeWin;
                }
              } catch(_) { return fakeWin; }
              return origOpen.apply(this, arguments);
            };
          } catch(_) {}

          // 4. Immediate CSS cleaning for filmmakinesi.* and Turkish streaming sites (zero-flash at document_start)
          function injectStreamingCss() {
            if (document.getElementById('__aether_stream_css')) return;
            const st = document.createElement('style');
            st.id = '__aether_stream_css';
            const rules = [
              '.ps-head-container, .malker, #benzerler, .adbetnetwork, #single_1_aciklama_alt,',
              '#film > div[class*="-metin"], #fixedreklam, .fixedreklam, .reklam, .reklam-alani,',
              '.reklam-ust, .reklam-alt, .reklam-sag, .reklam-sol, .splash-reklam, .preroll-ad,',
              '[id*="fixedreklam"], [class*="adbet"], [id*="adbet"], [class*="malker"],',
              'a[target="_blank"] > img[src*=".gif"], a[href*="bet"] > img, a[href*="bahis"] > img,',
              'a[href*="t.me/"] > img, a[href*="cutt.ly"] > img, a[href*="bit.ly"] > img { display: none !important; visibility: hidden !important; pointer-events: none !important; }'
            ];
            if (isFilmmakinesi) {
              rules.push('body { background-image: none !important; padding-top: 0 !important; overflow: auto !important; }');
              rules.push('.wrapper { margin-top: 0 !important; }');
            }
            st.textContent = rules.join('\n');
            (document.head || document.documentElement)?.appendChild(st);
          }
          injectStreamingCss();
          document.addEventListener('DOMContentLoaded', injectStreamingCss, { once: true });

          // 5. DOM anti-adblock modal remover, transparent click-overlay cleaner & pre-roll ad video skipper
          function cleanStreamingDom() {
            try {
              injectStreamingCss();

              // Remove full-screen anti-adblock overlays & unblur player
              document.querySelectorAll('div, section, aside').forEach(el => {
                if (!el || el.id === 'film' || el.tagName === 'BODY' || el.tagName === 'HTML') return;
                const cs = getComputedStyle(el);
                if (cs.position === 'fixed' || cs.position === 'absolute') {
                  const z = parseInt(cs.zIndex, 10) || 0;
                  const txt = (el.innerText || '').toLowerCase();
                  if (z >= 99 && txt.length > 10 && txt.length < 700 &&
                      (/reklam engelleyici|adblock|ad blocker|reklamlar[ıi] kapat|devre d[ıi][şs][ıi] b[ıi]rak|engelleyiciyi kapat/.test(txt))) {
                    el.remove();
                    if (document.body) document.body.style.overflow = 'auto';
                  }
                }
              });

              // Remove transparent click-hijack overlays placed over video/iframe players
              document.querySelectorAll('a[target="_blank"], div[onclick]').forEach(el => {
                const cs = getComputedStyle(el);
                if ((cs.position === 'fixed' || cs.position === 'absolute') && (parseInt(cs.zIndex, 10) || 0) >= 50) {
                  const r = el.getBoundingClientRect();
                  const hasMedia = el.querySelector('video, iframe');
                  if (!hasMedia && r.width > 200 && r.height > 150 && (parseFloat(cs.opacity) < 0.15 || cs.backgroundColor === 'rgba(0, 0, 0, 0)')) {
                    el.remove();
                  }
                }
              });

              // Skip pre-roll ad videos (e.g. uploads/malker/*.mp4, tanitim, reklam) & click skip buttons
              document.querySelectorAll('video').forEach(v => {
                const src = ((v.currentSrc || v.src || '') + ' ' + (v.className || '') + ' ' + (v.id || '')).toLowerCase();
                if (/malker|tanitim|reklam|preroll|advideo|vast/.test(src)) {
                  v.muted = true;
                  if (isFinite(v.duration) && v.duration > 0) v.currentTime = v.duration;
                  v.pause();
                }
              });
              document.querySelectorAll('button, a, div, span').forEach(btn => {
                const t = (btn.textContent || '').trim().toLowerCase();
                if (t === 'reklamı geç' || t === 'reklami gec' || t === 'skip ad' || t === 'reklamı atla') {
                  try { btn.click(); } catch(_) {}
                }
              });
            } catch(_) {}
          }

          let cleanTimer = null;
          function scheduleClean() {
            if (cleanTimer) return;
            cleanTimer = setTimeout(() => { cleanTimer = null; cleanStreamingDom(); }, 250);
          }

          document.addEventListener('DOMContentLoaded', () => {
            cleanStreamingDom();
            try {
              new MutationObserver(scheduleClean).observe(document.documentElement, { childList: true, subtree: true });
            } catch(_) {}
          }, { once: true });
          setTimeout(cleanStreamingDom, 1200);
        })();
        """;

    public static int ThreatDomainsCount
    {
        get { lock (SyncLock) return _threatDomains.Count; }
    }

    /// <summary>
    /// Top-level navigation threat shield: detects known phishing/malware domains,
    /// credential-in-URL phishing (https://brand.com@evil.xyz), and IDN Homograph (Punycode xn--) spoofing.
    /// </summary>
    public static bool CheckNavigationThreat(string url, out string category, out string reason)
    {
        category = "";
        reason = "";
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        // 1. Credential-in-URL spoofing (e.g. https://accounts.google.com@evil.xyz/login)
        if (!string.IsNullOrEmpty(uri.UserInfo) && uri.UserInfo.Contains('.'))
        {
            category = "Kimlik Avı (Sahte URL)";
            reason = $"Bu bağlantı adres çubuğunda başka bir siteyi taklit ediyor ('{uri.UserInfo}@' ile '{uri.Host}' sunucusuna yönlendirme).";
            return true;
        }

        var host = (uri.IdnHost ?? uri.Host ?? "").Trim().ToLowerInvariant();
        if (host.Length < 4 || host == "localhost" || host == "127.0.0.1")
            return false;

        // 2. Known Phishing / Malware / Badware domain match
        lock (SyncLock)
        {
            int pos = 0;
            while (pos >= 0 && pos < host.Length)
            {
                var cand = pos == 0 ? host : host[pos..];
                if (!cand.Contains('.')) break;
                if (_allowedDomains.Contains(cand)) return false;
                if (_threatDomains.Contains(cand))
                {
                    category = "Oltalama / Zararlı Site";
                    reason = $"'{cand}' alanı Phishing Army / uBlock Kötü Amaçlı Yazılım veritabanında tehlikeli olarak işaretli.";
                    return true;
                }
                int dot = host.IndexOf('.', pos);
                pos = dot >= 0 ? dot + 1 : -1;
            }
        }

        // 3. IDN Homograph / Punycode spoofing detector (mixed Latin + Cyrillic/Greek lookalikes in xn-- labels)
        if (host.Contains("xn--", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var idn = new System.Globalization.IdnMapping();
                var unicodeHost = idn.GetUnicode(host);
                bool hasLatin = false, hasCyrillic = false, hasGreek = false;
                foreach (char ch in unicodeHost)
                {
                    if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) hasLatin = true;
                    else if (ch >= '\u0400' && ch <= '\u04FF') hasCyrillic = true;
                    else if (ch >= '\u0370' && ch <= '\u03FF') hasGreek = true;
                }
                if ((hasLatin && (hasCyrillic || hasGreek)) || (hasCyrillic && hasGreek))
                {
                    category = "Sahte Alan Adı (IDN Homograph)";
                    reason = $"Bu alan adı ({unicodeHost} / {host}) farklı alfabeleri karıştırarak bilindik bir markayı taklit ediyor olabilir.";
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    /// <summary>
    /// Computes Aether's live 0-100 Security &amp; Privacy Fortress score.
    /// </summary>
    public static (int Score, string Grade, string ColorHex) ComputePrivacyScore(SettingsData d)
    {
        int s = 0;
        if (d.ShieldsAdBlock) s += 16;
        if (d.ShieldsPopups) s += 7;
        if (d.ShieldsAggressivePopups) s += 5;
        if (d.ShieldsPhishingGuard) s += 14;
        if (d.AntiFingerprint || d.AntiFingerprintingEnabled) s += 12;
        if (d.BlockWebRtcLeak) s += 10;
        if (d.StripTrackingParams) s += 7;
        if (d.CookieBannerBlocker) s += 5;
        if (d.SendGpcAndDnt) s += 5;
        if (d.StrictRefererPrivacy) s += 5;
        if (d.BlockBeaconAndPings) s += 4;
        if (d.ShieldsHttpsOnly) s += 5;
        s += d.TrackingPreventionLevel switch
        {
            "strict" => 5,
            "balanced" => 3,
            "basic" => 1,
            _ => 0
        };
        if (d.DnsOverHttpsProvider != "system") s = Math.Min(100, s + 4);
        s = Math.Clamp(s, 0, 100);

        return s switch
        {
            >= 92 => (s, "S+", "#10B981"),
            >= 82 => (s, "A+", "#34D399"),
            >= 70 => (s, "A", "#38BDF8"),
            >= 55 => (s, "B", "#FBBF24"),
            _ => (s, "C", "#F87171")
        };
    }
}
