using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record SongRecommendation(
    string Title,
    string Artist,
    string YouTubeUrl,
    string SpotifyUrl,
    string CoverUrl = "",
    string PreviewUrl = "")
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Artist} — {Title}";
}

/// <summary>
/// Live real-time Song Recommendation Engine powered by Deezer Public API (related artists + top tracks + album art + 30s preview)
/// with iTunes Search API fallback (zero API keys required).
/// Guarantees artist diversity and deduplication across remix/featuring variants.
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
        string? rawTitle, string? rawArtist, bool shuffle = false, CancellationToken ct = default)
    {
        var (cleanTitle, cleanArtist) = ParseCleanTrackInfo(rawTitle, rawArtist);
        if (string.IsNullOrWhiteSpace(cleanTitle) && string.IsNullOrWhiteSpace(cleanArtist))
            return [];

        var cacheKey = $"{cleanArtist}|{cleanTitle}";
        if (!shuffle && Cache.TryGetValue(cacheKey, out var cached) && cached.Count > 0)
            return cached.Take(6).ToList();

        var pool = new List<SongRecommendation>();
        var seenSongs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var artistCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(cleanTitle))
            seenSongs.Add(NormalizeSongKey(cleanTitle));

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
                var relUrl = $"https://api.deezer.com/artist/{artistId}/related?limit=12";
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

                if (shuffle && relatedIds.Count > 1)
                {
                    var rng = Random.Shared;
                    for (int i = relatedIds.Count - 1; i > 0; i--)
                    {
                        int j = rng.Next(i + 1);
                        (relatedIds[i], relatedIds[j]) = (relatedIds[j], relatedIds[i]);
                    }
                }

                // Fetch 1-2 top tracks from up to 6 distinct related artists (max 1 per artist for variety!)
                foreach (var relId in relatedIds.Take(7))
                {
                    if (ct.IsCancellationRequested || pool.Count >= 6) break;
                    try
                    {
                        var topUrl = $"https://api.deezer.com/artist/{relId}/top?limit=5";
                        using var topDoc = JsonDocument.Parse(await Http.GetStringAsync(topUrl, ct));
                        if (!topDoc.RootElement.TryGetProperty("data", out var topArr)) continue;
                        var candidates = topArr.EnumerateArray().ToList();
                        if (shuffle && candidates.Count > 1)
                            candidates = candidates.OrderBy(_ => Random.Shared.Next()).ToList();

                        foreach (var tr in candidates)
                        {
                            var tTitle = tr.TryGetProperty("title_short", out var ts) ? ts.GetString()
                                : (tr.TryGetProperty("title", out var tt) ? tt.GetString() : null);
                            var tArtist = tr.TryGetProperty("artist", out var ta) && ta.TryGetProperty("name", out var tn)
                                ? tn.GetString() : "";
                            var cover = tr.TryGetProperty("album", out var al) && al.TryGetProperty("cover_medium", out var cm)
                                ? (cm.GetString() ?? "") : "";
                            var preview = tr.TryGetProperty("preview", out var pv) ? (pv.GetString() ?? "") : "";

                            if (TryAdd(pool, seenSongs, artistCounts, tTitle, tArtist, cover, preview, maxPerArtist: 1))
                                break;
                        }
                    }
                    catch { }
                }

                // Top up with same artist's other popular tracks if fewer than 4 related found
                if (pool.Count < 4)
                {
                    try
                    {
                        var selfTopUrl = $"https://api.deezer.com/artist/{artistId}/top?limit=10";
                        using var selfDoc = JsonDocument.Parse(await Http.GetStringAsync(selfTopUrl, ct));
                        if (selfDoc.RootElement.TryGetProperty("data", out var selfArr))
                        {
                            foreach (var tr in selfArr.EnumerateArray())
                            {
                                var tTitle = tr.TryGetProperty("title_short", out var ts) ? ts.GetString()
                                    : (tr.TryGetProperty("title", out var tt) ? tt.GetString() : null);
                                var tArtist = tr.TryGetProperty("artist", out var ta) && ta.TryGetProperty("name", out var tn)
                                    ? tn.GetString() : cleanArtist;
                                var cover = tr.TryGetProperty("album", out var al) && al.TryGetProperty("cover_medium", out var cm)
                                    ? (cm.GetString() ?? "") : "";
                                var preview = tr.TryGetProperty("preview", out var pv) ? (pv.GetString() ?? "") : "";

                                if (TryAdd(pool, seenSongs, artistCounts, tTitle, tArtist, cover, preview, maxPerArtist: 2) && pool.Count >= 6)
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
        if (pool.Count < 4 && !ct.IsCancellationRequested)
        {
            try
            {
                var term = !string.IsNullOrWhiteSpace(cleanArtist) ? cleanArtist : cleanTitle;
                var itunesUrl = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=music&entity=song&limit=15";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(itunesUrl, ct));
                if (doc.RootElement.TryGetProperty("results", out var arr))
                {
                    var items = arr.EnumerateArray().ToList();
                    if (shuffle && items.Count > 1)
                        items = items.OrderBy(_ => Random.Shared.Next()).ToList();

                    foreach (var item in items)
                    {
                        var tTitle = item.TryGetProperty("trackName", out var tn) ? tn.GetString() : null;
                        var tArtist = item.TryGetProperty("artistName", out var an) ? an.GetString() : null;
                        var cover = item.TryGetProperty("artworkUrl100", out var aw) ? (aw.GetString() ?? "") : "";
                        var preview = item.TryGetProperty("previewUrl", out var pv) ? (pv.GetString() ?? "") : "";
                        if (TryAdd(pool, seenSongs, artistCounts, tTitle, tArtist, cover, preview, maxPerArtist: 1) && pool.Count >= 6)
                            break;
                    }
                }
            }
            catch { }
        }

        if (pool.Count > 0 && !shuffle)
            Cache[cacheKey] = pool;

        return pool.Take(6).ToList();
    }

    private static bool TryAdd(
        List<SongRecommendation> list,
        HashSet<string> seenSongs,
        Dictionary<string, int> artistCounts,
        string? title,
        string? artist,
        string coverUrl,
        string previewUrl,
        int maxPerArtist)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        var t = title.Trim();
        var a = (artist ?? "").Trim();

        var songKey = NormalizeSongKey(t);
        if (string.IsNullOrEmpty(songKey) || !seenSongs.Add(songKey)) return false;

        if (!string.IsNullOrWhiteSpace(a))
        {
            artistCounts.TryGetValue(a, out int cur);
            if (cur >= maxPerArtist) return false;
            artistCounts[a] = cur + 1;
        }

        var fullQuery = string.IsNullOrWhiteSpace(a) ? t : $"{a} - {t}";
        var yt = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(fullQuery)}";
        var sp = $"https://open.spotify.com/search/{Uri.EscapeDataString(fullQuery)}";
        list.Add(new SongRecommendation(t, a, yt, sp, coverUrl, previewUrl));
        return true;
    }

    private static (string Title, string Artist) ParseCleanTrackInfo(string? rawTitle, string? rawArtist)
    {
        var title = (rawTitle ?? "").Trim();
        var artist = (rawArtist ?? "").Trim();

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

    // Strips parenthetical/bracketed suffixes like (feat. X), (Remix), (Radio Edit) before deduplicating
    private static string NormalizeSongKey(string s)
    {
        var stripped = ParenSuffixRx().Replace(s, "");
        stripped = DashVersionRx().Replace(stripped, "");
        return NonAlnumRx().Replace(stripped.ToLowerInvariant(), "");
    }

    [GeneratedRegex(@"^\s*\d{1,3}[\.\-\s]+", RegexOptions.Compiled)]
    private static partial Regex TrackPrefixRx();

    [GeneratedRegex(@"\s*[\(\[](mp3[_\-\s]?\d+k?|flac|wav|official\s*(music\s*)?(video|audio|mv|lyric\s*video)|hd|4k|lyrics?|audio)[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NoiseTagRx();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.Compiled)]
    private static partial Regex ParenSuffixRx();

    [GeneratedRegex(@"\s*-\s*(remaster(ed)?|remix|radio\s*edit|acoustic|live|single\s*version|instrumental).*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DashVersionRx();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRx();

    [GeneratedRegex(@"[^a-z0-9\p{L}]", RegexOptions.Compiled)]
    private static partial Regex NonAlnumRx();
}
