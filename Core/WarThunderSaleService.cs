using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed class WarThunderSaleItem
{
    public string Name { get; set; } = "";
    public string DiscountBadge { get; set; } = "";
    public string OldPrice { get; set; } = "";
    public string NewPrice { get; set; } = "";
    public string Url { get; set; } = "";
    public string Source { get; set; } = "Gaijin Store";
}

public sealed class WarThunderNewsSale
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class WarThunderSaleSnapshot
{
    public DateTime CheckedUtc { get; set; } = DateTime.MinValue;
    public List<WarThunderSaleItem> DiscountedPacks { get; set; } = [];
    public List<WarThunderNewsSale> SaleNews { get; set; } = [];
    public string StatusNote { get; set; } = "";
}

/// <summary>
/// Daily War Thunder / Gaijin.Net Store sale tracker.
/// Checks store.gaijin.net War Thunder packs + warthunder.com/en/news/ for active discounts,
/// caches results locally for 12 hours (or refreshes on demand), and feeds the New Tab widget.
/// </summary>
public static partial class WarThunderSaleService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        return c;
    }

    public static string CachePath(string profileDir) => Path.Combine(profileDir, "wt_sales_cache.json");

    public static WarThunderSaleSnapshot LoadCached(string profileDir)
    {
        try
        {
            var p = CachePath(profileDir);
            if (File.Exists(p))
            {
                var snap = JsonSerializer.Deserialize<WarThunderSaleSnapshot>(File.ReadAllText(p));
                if (snap != null) return snap;
            }
        }
        catch { }
        return new WarThunderSaleSnapshot();
    }

    public static bool IsStale(WarThunderSaleSnapshot snap) =>
        snap.CheckedUtc == DateTime.MinValue || (DateTime.UtcNow - snap.CheckedUtc).TotalHours >= 12;

    public static async Task<WarThunderSaleSnapshot> RefreshAsync(string profileDir, bool force = false)
    {
        var existing = LoadCached(profileDir);
        if (!force && !IsStale(existing)) return existing;

        var snap = new WarThunderSaleSnapshot { CheckedUtc = DateTime.UtcNow };
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Scan Gaijin.Net Store War Thunder Packs & Specials
        string[] storeUrls =
        [
            "https://store.gaijin.net/catalog.php?category=WarThunderPacks",
            "https://store.gaijin.net/catalog.php?category=WarThunder"
        ];
        int storeOk = 0;
        foreach (var storeUrl in storeUrls)
        {
            try
            {
                var html = await Http.GetStringAsync(storeUrl);
                storeOk++;
                ParseGaijinStoreHtml(html, snap.DiscountedPacks, seenUrls);
            }
            catch { }
        }

        // 2. Scan War Thunder Official News for Store / In-Game Sale Announcements
        try
        {
            var newsHtml = await Http.GetStringAsync("https://warthunder.com/en/news/");
            ParseWarThunderNewsHtml(newsHtml, snap.SaleNews);
        }
        catch { }

        snap.StatusNote = storeOk == 0 && snap.SaleNews.Count == 0
            ? "Gaijin mağazasına şu an ulaşılamadı (internet/güvenlik duvarı kontrol et)."
            : (snap.DiscountedPacks.Count > 0 || snap.SaleNews.Count > 0
                ? $"{snap.DiscountedPacks.Count} paket + {snap.SaleNews.Count} indirim duyurusu bulundu."
                : "Şu an aktif mağaza indirimi tespit edilmedi.");

        try
        {
            Directory.CreateDirectory(profileDir);
            await File.WriteAllTextAsync(CachePath(profileDir), JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }

        return snap;
    }

    private static void ParseGaijinStoreHtml(string html, List<WarThunderSaleItem> target, HashSet<string> seenUrls)
    {
        if (string.IsNullOrWhiteSpace(html)) return;

        // Split by real Gaijin Store card containers: <div class="showcase__item product-widget ...
        var cardBlocks = StoreCardSplitRegex().Split(html);
        for (int i = 1; i < cardBlocks.Length; i++)
        {
            string block = cardBlocks[i];
            if (block.Length > 4000) block = block[..4000];

            var linkMatch = StoryLinkRegex().Match(block);
            if (!linkMatch.Success) continue;

            string rel = linkMatch.Groups[1].Value;
            string fullUrl = rel.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? rel
                : "https://store.gaijin.net/" + rel.TrimStart('/');

            // Decode HTML entities first so &#8378; (₺), &euro; (€), etc. match cleanly!
            string decodedBlock = WebUtility.HtmlDecode(block);
            // Strip HTML tags & attributes before checking for -XX% so URL-encoded hrefs like "F%2F-18%D0%A1" NEVER false-match "-18%"!
            string visibleText = CleanHtmlText(decodedBlock);

            var discMatch = DiscountPercentRegex().Match(visibleText);
            bool hasOldPriceClass = decodedBlock.Contains("price_old", StringComparison.OrdinalIgnoreCase)
                                 || decodedBlock.Contains("price__old", StringComparison.OrdinalIgnoreCase)
                                 || decodedBlock.Contains("old-price", StringComparison.OrdinalIgnoreCase);

            // Extract prices from the price wrapper section
            var priceSection = PriceSectionRegex().Match(decodedBlock);
            string priceSource = priceSection.Success ? priceSection.Value : decodedBlock;
            var prices = PriceRegex().Matches(priceSource).Select(p => WhitespaceRegex().Replace(p.Value, " ").Trim()).Distinct().ToList();

            // Must have a real discount badge in visible text OR an old+new price pair (prevents false positives!)
            if ((!discMatch.Success && !hasOldPriceClass) || (prices.Count < 2 && !hasOldPriceClass)) continue;

            if (!seenUrls.Add(fullUrl)) continue;

            string discBadge = discMatch.Success ? discMatch.Value.Trim().Replace(" ", "") : "İNDİRİM";
            if (discMatch.Success && !discBadge.StartsWith('-')) discBadge = "-" + discBadge;

            string title = "";
            var titleMatch = CardTitleRegex().Match(decodedBlock);
            if (titleMatch.Success)
                title = CleanHtmlText(titleMatch.Groups[1].Value);
            if (string.IsNullOrWhiteSpace(title))
            {
                var altMatch = ImgAltRegex().Match(decodedBlock);
                if (altMatch.Success) title = CleanHtmlText(altMatch.Groups[1].Value);
            }
            if (string.IsNullOrWhiteSpace(title))
                title = "War Thunder Paketi";

            string oldPrice = prices.Count >= 2 ? prices[0] : "";
            string newPrice = prices.Count >= 2 ? prices[1] : (prices.Count == 1 ? prices[0] : "");

            target.Add(new WarThunderSaleItem
            {
                Name = title,
                DiscountBadge = discBadge,
                OldPrice = oldPrice,
                NewPrice = newPrice,
                Url = fullUrl,
                Source = "Gaijin Store"
            });
        }
    }

    private static void ParseWarThunderNewsHtml(string html, List<WarThunderNewsSale> target)
    {
        if (string.IsNullOrWhiteSpace(html)) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // War Thunder news uses <div class="showcase__item widget"> with empty <a class="widget__link" href="..."></a>
        // and sibling <div class="widget__title">Title</div>!
        var blocks = NewsCardSplitRegex().Split(html);
        for (int i = 1; i < blocks.Length; i++)
        {
            string block = blocks[i];
            if (block.Length > 3500) block = block[..3500];

            var hrefMatch = NewsHrefRegex().Match(block);
            if (!hrefMatch.Success) continue;
            string rel = hrefMatch.Groups[1].Value;

            var titleMatch = NewsTitleRegex().Match(block);
            string title = titleMatch.Success ? CleanHtmlText(titleMatch.Groups[1].Value) : "";
            if (string.IsNullOrWhiteSpace(title)) continue;

            string lower = (title + " " + rel).ToLowerInvariant();
            bool isSale = lower.Contains("-shop-") || lower.Contains("sale") || lower.Contains("discount")
                          || lower.Contains("% off") || lower.Contains("50%") || lower.Contains("30%")
                          || lower.Contains("black friday") || lower.Contains("gaijin.net store")
                          || lower.Contains("special bundle") || lower.Contains("anniversary")
                          || lower.Contains("may sale") || lower.Contains("summer sale")
                          || lower.Contains("winter sale") || lower.Contains("golden eagles");
            if (!isSale) continue;

            string fullUrl = rel.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? rel
                : "https://warthunder.com" + rel;
            if (!seen.Add(fullUrl)) continue;

            target.Add(new WarThunderNewsSale { Title = title, Url = fullUrl });
            if (target.Count >= 5) break;
        }
    }

    private static string CleanHtmlText(string raw)
    {
        var noTags = HtmlTagRegex().Replace(raw, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex("""<div\s+class="[^"]*showcase__item\s+product-widget""", RegexOptions.IgnoreCase)]
    private static partial Regex StoreCardSplitRegex();

    [GeneratedRegex("""href\s*=\s*["']((?:https?://store\.gaijin\.net)?/?story\.php\?id=[^"'#\s]+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex StoryLinkRegex();

    [GeneratedRegex("""(?<!\w)-\s*(?:[1-9]\d?)%(?![0-9A-Za-z])""", RegexOptions.IgnoreCase)]
    private static partial Regex DiscountPercentRegex();

    [GeneratedRegex("""(?:product-widget-description__title|product-widget-mobile__title|showcase-item-title|product-title)[^>]*>(.*?)</div>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CardTitleRegex();

    [GeneratedRegex("""alt\s*=\s*["']([^"']{4,120})["']""", RegexOptions.IgnoreCase)]
    private static partial Regex ImgAltRegex();

    [GeneratedRegex("""product-widget__price.*?</div>\s*</div>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex PriceSectionRegex();

    [GeneratedRegex("""(?:\$|€|£|₽|₺)\s*\d+(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?\s*(?:₺|€|\$|£|₽|GJN|USD|EUR|TRY)""", RegexOptions.IgnoreCase)]
    private static partial Regex PriceRegex();

    [GeneratedRegex("""<div\s+class="[^"]*showcase__item\s+widget""", RegexOptions.IgnoreCase)]
    private static partial Regex NewsCardSplitRegex();

    [GeneratedRegex("""href\s*=\s*["'](/en/news/\d+[^"'#]*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex NewsHrefRegex();

    [GeneratedRegex("""class="widget__title"[^>]*>(.*?)</div>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NewsTitleRegex();

    [GeneratedRegex("""<[^>]+>""")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("""\s+""")]
    private static partial Regex WhitespaceRegex();
}
