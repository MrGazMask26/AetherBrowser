using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace AetherV2.Core;

/// <summary>
/// Chrome / Brave / Edge style live search autocomplete suggestions service.
/// Queries official OpenSearch Suggest JSON endpoints (Google, DuckDuckGo, Bing)
/// with fast in-memory caching and cancellation support.
/// </summary>
public static class SearchSuggestService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private static readonly ConcurrentDictionary<string, List<string>> Cache = new(StringComparer.OrdinalIgnoreCase);

    static SearchSuggestService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36");
    }

    public static async Task<List<string>> GetSuggestionsAsync(string query, string searchEngine, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        if (q.Length < 1 || q.Contains("://") || (q.Contains('.') && !q.Contains(' ')))
            return [];

        string key = $"{searchEngine}|{q}";
        if (Cache.TryGetValue(key, out var cached))
            return cached;

        try
        {
            string enc = Uri.EscapeDataString(q);
            string url = searchEngine switch
            {
                "DuckDuckGo" => $"https://duckduckgo.com/ac/?q={enc}&type=list",
                "Bing" => $"https://api.bing.com/osjson.aspx?query={enc}",
                _ => $"https://suggestqueries.google.com/complete/search?client=firefox&hl=tr&q={enc}"
            };

            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return [];

            var json = await resp.Content.ReadAsStringAsync(ct);
            var results = new List<string>();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2)
            {
                var arr = doc.RootElement[1];
                if (arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var s = (el.GetString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(s) && !s.Equals(q, StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(s);
                            if (results.Count >= 6) break;
                        }
                    }
                }
            }

            if (Cache.Count > 250) Cache.Clear();
            Cache[key] = results;
            return results;
        }
        catch
        {
            return [];
        }
    }
}
