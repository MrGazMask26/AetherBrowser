using System.Collections.Concurrent;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record SponsorSegment(double Start, double End, string Category);

/// <summary>
/// Privacy-preserving YouTube SponsorBlock client using SHA-256 4-char hash prefix lookup.
/// Automatically caches segments per videoId in memory with zero CORS overhead.
/// </summary>
public static class SponsorBlockService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly ConcurrentDictionary<string, List<SponsorSegment>> Cache = new(StringComparer.Ordinal);

    static SponsorBlockService()
    {
        try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("AetherBrowser/2.16 (SponsorBlock)"); } catch { }
    }

    public static string? ExtractYouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        var host = u.Host.ToLowerInvariant();
        if (!host.Contains("youtube.com")) return null;
        if (!u.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase)) return null;

        var q = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var kv in q)
        {
            if (kv.StartsWith("v=", StringComparison.OrdinalIgnoreCase))
            {
                var id = Uri.UnescapeDataString(kv[2..]).Trim();
                if (id.Length >= 8 && id.Length <= 16) return id;
            }
        }
        return null;
    }

    public static async Task<List<SponsorSegment>> GetSegmentsAsync(string videoId)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return [];
        if (Cache.TryGetValue(videoId, out var cached)) return cached;

        try
        {
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(videoId));
            var prefix = Convert.ToHexString(hashBytes)[..4].ToLowerInvariant();
            var url = $"https://sponsor.ajay.app/api/skipSegments/{prefix}?categories=[\"sponsor\",\"selfpromo\",\"interaction\",\"intro\",\"outro\"]";

            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
            {
                Cache[videoId] = [];
                return [];
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var list = new List<SponsorSegment>();

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var vidObj in doc.RootElement.EnumerateArray())
                {
                    if (!vidObj.TryGetProperty("videoID", out var vidProp) ||
                        !string.Equals(vidProp.GetString(), videoId, StringComparison.Ordinal))
                        continue;

                    if (vidObj.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var s in segs.EnumerateArray())
                        {
                            if (!s.TryGetProperty("segment", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() < 2)
                                continue;
                            double st = arr[0].GetDouble();
                            double en = arr[1].GetDouble();
                            string cat = s.TryGetProperty("category", out var c) ? (c.GetString() ?? "sponsor") : "sponsor";
                            if (en - st >= 1.5)
                                list.Add(new SponsorSegment(st, en, cat));
                        }
                    }
                    break;
                }
            }

            if (Cache.Count > 150) Cache.Clear();
            Cache[videoId] = list;
            return list;
        }
        catch
        {
            return [];
        }
    }
}
