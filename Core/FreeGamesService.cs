using System.Net.Http;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record FreeGameEntry(
    string Title,
    string Store,
    string Url,
    string ImageUrl,
    string OriginalPrice,
    string StatusText,
    bool IsActiveNow);

/// <summary>
/// Fetches live weekly free PC games from the official Epic Games Store promotions endpoint.
/// Cached in-memory for 2 hours so New Tab opens instantaneously with zero network blocking.
/// </summary>
public static class FreeGamesService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly object CacheLock = new();
    private static List<FreeGameEntry> _cache = [];
    private static DateTime _lastFetchUtc = DateTime.MinValue;
    private static bool _fetching;

    static FreeGamesService()
    {
        try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AetherBrowser/2.16"); } catch { }
    }

    public static List<FreeGameEntry> GetCached()
    {
        lock (CacheLock) return _cache.ToList();
    }

    public static async Task<List<FreeGameEntry>> RefreshAsync(bool force = false)
    {
        lock (CacheLock)
        {
            if (!force && _cache.Count > 0 && (DateTime.UtcNow - _lastFetchUtc) < TimeSpan.FromHours(2))
                return _cache.ToList();
            if (_fetching) return _cache.ToList();
            _fetching = true;
        }

        try
        {
            var url = "https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=tr&country=TR&allowCountries=TR";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            var elements = doc.RootElement
                .GetProperty("data")
                .GetProperty("Catalog")
                .GetProperty("searchStore")
                .GetProperty("elements");

            var results = new List<FreeGameEntry>();
            var now = DateTimeOffset.UtcNow;

            foreach (var el in elements.EnumerateArray())
            {
                if (!el.TryGetProperty("promotions", out var promos) || promos.ValueKind != JsonValueKind.Object)
                    continue;

                bool isActiveNow = false;
                DateTimeOffset? startDt = null;
                DateTimeOffset? endDt = null;

                if (promos.TryGetProperty("promotionalOffers", out var activeGroups) && activeGroups.ValueKind == JsonValueKind.Array)
                {
                    foreach (var grp in activeGroups.EnumerateArray())
                    {
                        if (!grp.TryGetProperty("promotionalOffers", out var offers) || offers.ValueKind != JsonValueKind.Array) continue;
                        foreach (var off in offers.EnumerateArray())
                        {
                            int discPct = 100;
                            if (off.TryGetProperty("discountSetting", out var ds) && ds.TryGetProperty("discountPercentage", out var dp))
                                discPct = dp.GetInt32();
                            if (discPct != 0) continue; // 0% of original price = 100% free on Epic API

                            if (off.TryGetProperty("startDate", out var sd) && DateTimeOffset.TryParse(sd.GetString(), out var sParsed))
                                startDt = sParsed;
                            if (off.TryGetProperty("endDate", out var ed) && DateTimeOffset.TryParse(ed.GetString(), out var eParsed))
                                endDt = eParsed;
                            if (startDt.HasValue && endDt.HasValue && now >= startDt.Value && now <= endDt.Value)
                                isActiveNow = true;
                        }
                    }
                }

                if (!isActiveNow && promos.TryGetProperty("upcomingPromotionalOffers", out var upGroups) && upGroups.ValueKind == JsonValueKind.Array)
                {
                    foreach (var grp in upGroups.EnumerateArray())
                    {
                        if (!grp.TryGetProperty("promotionalOffers", out var offers) || offers.ValueKind != JsonValueKind.Array) continue;
                        foreach (var off in offers.EnumerateArray())
                        {
                            int discPct = 100;
                            if (off.TryGetProperty("discountSetting", out var ds) && ds.TryGetProperty("discountPercentage", out var dp))
                                discPct = dp.GetInt32();
                            if (discPct != 0) continue;

                            if (off.TryGetProperty("startDate", out var sd) && DateTimeOffset.TryParse(sd.GetString(), out var sParsed))
                                startDt = sParsed;
                            if (off.TryGetProperty("endDate", out var ed) && DateTimeOffset.TryParse(ed.GetString(), out var eParsed))
                                endDt = eParsed;
                        }
                    }
                }

                if (!isActiveNow && !startDt.HasValue) continue;

                string title = el.TryGetProperty("title", out var tProp) ? (tProp.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(title)) continue;

                string slug = "";
                if (el.TryGetProperty("catalogNs", out var ns) && ns.TryGetProperty("mappings", out var maps) && maps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in maps.EnumerateArray())
                    {
                        if (m.TryGetProperty("pageSlug", out var ps) && !string.IsNullOrWhiteSpace(ps.GetString()))
                        { slug = ps.GetString()!; break; }
                    }
                }
                if (string.IsNullOrEmpty(slug) && el.TryGetProperty("productSlug", out var pSlug))
                    slug = (pSlug.GetString() ?? "").Split('/')[0];
                string gameUrl = string.IsNullOrEmpty(slug)
                    ? "https://store.epicgames.com/tr/free-games"
                    : $"https://store.epicgames.com/tr/p/{slug}";

                string img = "";
                if (el.TryGetProperty("keyImages", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var im in imgs.EnumerateArray())
                    {
                        var type = im.TryGetProperty("type", out var tp) ? tp.GetString() : "";
                        var u = im.TryGetProperty("url", out var up) ? up.GetString() : "";
                        if (!string.IsNullOrEmpty(u))
                        {
                            if (type is "OfferImageWide" or "DieselStoreFrontWide" or "Thumbnail")
                            { img = u; break; }
                            if (string.IsNullOrEmpty(img)) img = u;
                        }
                    }
                }

                string origPrice = "";
                if (el.TryGetProperty("price", out var pr) && pr.TryGetProperty("totalPrice", out var tpObj) &&
                    tpObj.TryGetProperty("fmtPrice", out var fp) && fp.TryGetProperty("originalPrice", out var op))
                    origPrice = op.GetString() ?? "";

                string status = isActiveNow
                    ? (endDt.HasValue ? $"ÜCRETSİZ • {endDt.Value.ToLocalTime():dd MMM HH:mm}'e kadar" : "ŞU AN ÜCRETSİZ")
                    : (startDt.HasValue ? $"Yakında • {startDt.Value.ToLocalTime():dd MMM}" : "Yakında Ücretsiz");

                results.Add(new FreeGameEntry(title, "Epic Games", gameUrl, img, origPrice, status, isActiveNow));
            }

            results = results
                .OrderByDescending(r => r.IsActiveNow)
                .Take(6)
                .ToList();

            lock (CacheLock)
            {
                _cache = results;
                _lastFetchUtc = DateTime.UtcNow;
            }
            return results;
        }
        catch
        {
            lock (CacheLock) return _cache.ToList();
        }
        finally
        {
            lock (CacheLock) _fetching = false;
        }
    }
}
