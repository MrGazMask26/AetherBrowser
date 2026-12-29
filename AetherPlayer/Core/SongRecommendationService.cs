using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record SongRecommendation(
    string Title,
    string Artist,
    string YouTubeUrl,
    string SpotifyUrl)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Artist} — {Title}";
}

/// <summary>
/// Live real-time Song Recommendation Engine powered by Deezer Public API (related artists + top tracks)
/// with iTunes Search API fallback (zero API keys required).
/// </summary>
public static partial class SongRecommendationService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, List<SongRecommendation>> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AetherPulse/1.5");
        return c;
    }

    public static async Task<List<SongRecommendation>> GetRecommendationsAsync(
        string? rawTitle, string? rawArtist, CancellationToken ct = default)
    {
        var (cleanTitle, cleanArtist) = ParseCleanTrackInfo(rawTitle, rawArtist);
        if (string.IsNullOrWhiteSpace(cleanTitle) && string.IsNullOrWhiteSpace(cleanArtist))
            return [];

        var cacheKey = $"{cleanArtist}|{cleanTitle}";
        if (Cache.TryGetValue(cacheKey, out var cached))
            return cached;

        var results = new List<SongRecommendation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(cleanTitle))
            seen.Add(NormalizeKey(cleanTitle));

        // 1. Deezer Public API: find track -> get artist -> fetch related artists' top tracks
        try
        {
            var query = string.IsNullOrWhiteSpace(cleanArtist) ? cleanTitle : $"{cleanArtist} {cleanTitle}";
            var searchUrl = $"https://api.deezer.com/search?q={Uri.EscapeDataString(query)}&limit=5";
            using var searchDoc = JsonDocument.Parse(await Http.GetStringAsync(searchUrl, ct));

            long artistId = 0;
            if (searchDoc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.GetArrayLength() > 0)
            {
                var first = dataArr[0];
                if (first.TryGetProperty("artist", out var artEl) && artEl.TryGetProperty("id", out var idEl))
                    artistId = idEl.GetInt64();
            }

            if (artistId > 0)
            {
                // Fetch related artists
                var relUrl = $"https://api.deezer.com/artist/{artistId}/related?limit=6";
                using var relDoc = JsonDocument.Parse(await Http.GetStringAsync(relUrl, ct));
                var relatedIds = new List<long>();
                if (relDoc.RootElement.TryGetProperty("data", out var relArr))
                {
                    foreach (var r in relArr.EnumerateArray())
                    {
                        if (r.TryGetProperty("id", out var rid))
                            relatedIds.Add(rid.GetInt64());
                    }
                }

                // Fetch top tracks from up to 4 related artists
                foreach (var relId in relatedIds.Take(4))
                {
                    if (ct.IsCancellationRequested || results.Count >= 5) break;
                    try
                    {
                        var topUrl = $"https://api.deezer.com/artist/{relId}/top?limit=3";
                        using var topDoc = JsonDocument.Parse(await Http.GetStringAsync(topUrl, ct));
                        if (!topDoc.RootElement.TryGetProperty("data", out var topArr)) continue;
                        foreach (var tr in topArr.EnumerateArray())
                        {
                            var tTitle = tr.TryGetProperty("title_short", out var ts) ? ts.GetString()
                                : (tr.TryGetProperty("title", out var tt) ? tt.GetString() : null);
                            var tArtist = tr.TryGetProperty("artist", out var ta) && ta.TryGetProperty("name", out var tn)
                                ? tn.GetString() : "";
                            if (TryAdd(results, seen, tTitle, tArtist) && results.Count >= 5)
                                break;
                        }
                    }
                    catch { }
                }

                // Top up with same artist's other popular tracks if fewer than 4 related found
                if (results.Count < 4)
                {
                    try
                    {
                        var selfTopUrl = $"https://api.deezer.com/artist/{artistId}/top?limit=8";
                        using var selfDoc = JsonDocument.Parse(await Http.GetStringAsync(selfTopUrl, ct));
                        if (selfDoc.RootElement.TryGetProperty("data", out var selfArr))
                        {
                            foreach (var tr in selfArr.EnumerateArray())
                            {
                                var tTitle = tr.TryGetProperty("title_short", out var ts) ? ts.GetString()
                                    : (tr.TryGetProperty("title", out var tt) ? tt.GetString() : null);
                                var tArtist = tr.TryGetProperty("artist", out var ta) && ta.TryGetProperty("name", out var tn)
                                    ? tn.GetString() : cleanArtist;
                                if (TryAdd(results, seen, tTitle, tArtist) && results.Count >= 5)
                                    break;
                            }
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 2. iTunes Search API fallback if Deezer yielded too few
        if (results.Count < 3 && !ct.IsCancellationRequested)
        {
            try
            {
                var term = !string.IsNullOrWhiteSpace(cleanArtist) ? cleanArtist : cleanTitle;
                var itunesUrl = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=music&entity=song&limit=10";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(itunesUrl, ct));
                if (doc.RootElement.TryGetProperty("results", out var arr))
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        var tTitle = item.TryGetProperty("trackName", out var tn) ? tn.GetString() : null;
                        var tArtist = item.TryGetProperty("artistName", out var an) ? an.GetString() : null;
                        if (TryAdd(results, seen, tTitle, tArtist) && results.Count >= 5)
                            break;
                    }
                }
            }
            catch { }
        }

        if (results.Count > 0)
            Cache[cacheKey] = results;

        return results;
    }

    private static bool TryAdd(List<SongRecommendation> list, HashSet<string> seen, string? title, string? artist)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        var t = title.Trim();
        var a = (artist ?? "").Trim();
        var key = NormalizeKey(t);
        if (string.IsNullOrEmpty(key) || !seen.Add(key)) return false;

        var fullQuery = string.IsNullOrWhiteSpace(a) ? t : $"{a} - {t}";
        var yt = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(fullQuery)}";
        var sp = $"https://open.spotify.com/search/{Uri.EscapeDataString(fullQuery)}";
        list.Add(new SongRecommendation(t, a, yt, sp));
        return true;
    }

    private static (string Title, string Artist) ParseCleanTrackInfo(string? rawTitle, string? rawArtist)
    {
        var title = (rawTitle ?? "").Trim();
        var artist = (rawArtist ?? "").Trim();

        // Strip common filename noise like "03. ", "(MP3_160K)", "[Official Video]", underscores
        title = TrackPrefixRx().Replace(title, "");
        title = NoiseTagRx().Replace(title, "");
        title = title.Replace('_', ' ').Trim();
        title = MultiSpaceRx().Replace(title, " ");

        if (artist.Contains('•'))
            artist = artist.Split('•')[0].Trim();

        if (string.IsNullOrWhiteSpace(artist))
        {
            var dashIdx = title.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 1 && dashIdx < title.Length - 3)
            {
                artist = title[..dashIdx].Trim();
                title = title[(dashIdx + 3)..].Trim();
            }
        }
        return (title, artist);
    }

    private static string NormalizeKey(string s) =>
        NonAlnumRx().Replace(s.ToLowerInvariant(), "");

    [GeneratedRegex(@"^\s*\d{1,3}[\.\-\s]+", RegexOptions.Compiled)]
    private static partial Regex TrackPrefixRx();

    [GeneratedRegex(@"\s*[\(\[](mp3[_\-\s]?\d+k?|flac|wav|official\s*(music\s*)?(video|audio|mv|lyric\s*video)|hd|4k|lyrics?|audio)[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NoiseTagRx();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRx();

    [GeneratedRegex(@"[^a-z0-9\p{L}]", RegexOptions.Compiled)]
    private static partial Regex NonAlnumRx();
}
