using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed class WarThunderEventItem
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public string RawDateRange { get; set; } = "";
}

public sealed class WarThunderEventSnapshot
{
    public DateTime CheckedUtc { get; set; } = DateTime.MinValue;
    public List<WarThunderEventItem> Events { get; set; } = [];
    public string StatusNote { get; set; } = "";
}

/// <summary>
/// Tracks live War Thunder vehicle/special events directly from warthunder.com/en/news/.
/// Extracts exact Start/End UTC timestamps ("From December 2nd (11:00 GMT) until December 14th (11:00 GMT)")
/// so the New Tab widget can display exact Day X / Total Days, start/end dates, remaining countdown, and progress bar.
/// </summary>
public static partial class WarThunderEventService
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

    public static string CachePath(string profileDir) => Path.Combine(profileDir, "wt_events_cache.json");

    public static WarThunderEventSnapshot LoadCached(string profileDir)
    {
        try
        {
            var p = CachePath(profileDir);
            if (File.Exists(p))
            {
                var snap = JsonSerializer.Deserialize<WarThunderEventSnapshot>(File.ReadAllText(p));
                if (snap != null) return snap;
            }
        }
        catch { }
        return new WarThunderEventSnapshot();
    }

    public static bool IsStale(WarThunderEventSnapshot snap) =>
        snap.CheckedUtc == DateTime.MinValue || (DateTime.UtcNow - snap.CheckedUtc).TotalHours >= 12;

    public static async Task<WarThunderEventSnapshot> RefreshAsync(string profileDir, bool force = false)
    {
        var existing = LoadCached(profileDir);
        if (!force && !IsStale(existing)) return existing;

        var snap = new WarThunderEventSnapshot { CheckedUtc = DateTime.UtcNow };
        var candidates = new List<(string Title, string Url)>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string[] listUrls =
        [
            "https://warthunder.com/en/news/",
            "https://warthunder.com/en/news/?tags=Event"
        ];

        foreach (var listUrl in listUrls)
        {
            try
            {
                var html = await Http.GetStringAsync(listUrl);
                var blocks = NewsCardSplitRegex().Split(html);
                for (int i = 1; i < blocks.Length; i++)
                {
                    string block = blocks[i];
                    if (block.Length > 3500) block = block[..3500];

                    var hm = EventHrefRegex().Match(block);
                    if (!hm.Success) continue;
                    string rel = hm.Groups[1].Value;
                    string fullUrl = "https://warthunder.com" + rel;
                    if (!seenUrls.Add(fullUrl)) continue;

                    var tm = NewsTitleRegex().Match(block);
                    string title = tm.Success ? CleanHtmlText(tm.Groups[1].Value) : "";
                    if (string.IsNullOrWhiteSpace(title)) continue;

                    candidates.Add((title, fullUrl));
                    if (candidates.Count >= 6) break;
                }
            }
            catch { }
            if (candidates.Count >= 6) break;
        }

        // Fetch each event article to extract exact Start & End UTC dates
        foreach (var (title, url) in candidates)
        {
            try
            {
                var artHtml = await Http.GetStringAsync(url);
                var plain = CleanHtmlText(artHtml);
                var (startUtc, endUtc, rawRange) = ExtractEventDateRange(plain);

                // Skip events that ended more than 4 days ago
                if (endUtc.HasValue && (DateTime.UtcNow - endUtc.Value).TotalDays > 4)
                    continue;

                snap.Events.Add(new WarThunderEventItem
                {
                    Title = title,
                    Url = url,
                    StartUtc = startUtc,
                    EndUtc = endUtc,
                    RawDateRange = rawRange
                });
            }
            catch
            {
                snap.Events.Add(new WarThunderEventItem { Title = title, Url = url });
            }
        }

        // Order: currently active events first, then upcoming, then recently ended
        var now = DateTime.UtcNow;
        snap.Events = snap.Events
            .OrderByDescending(e => e.StartUtc.HasValue && e.EndUtc.HasValue && now >= e.StartUtc.Value && now <= e.EndUtc.Value)
            .ThenByDescending(e => e.Title.Contains("get the", StringComparison.OrdinalIgnoreCase) || e.Title.Contains("event", StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.EndUtc ?? DateTime.MaxValue)
            .Take(5)
            .ToList();

        snap.StatusNote = snap.Events.Count > 0
            ? $"{snap.Events.Count} etkinlik bulundu."
            : "Şu an aktif War Thunder araç etkinliği tespit edilmedi.";

        try
        {
            Directory.CreateDirectory(profileDir);
            await File.WriteAllTextAsync(CachePath(profileDir), JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }

        return snap;
    }

    public static (DateTime? StartUtc, DateTime? EndUtc, string RawRange) ExtractEventDateRange(string plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText)) return (null, null, "");

        var m = DateRangeMonthFirstRegex().Match(plainText);
        if (!m.Success) m = DateRangeBetweenRegex().Match(plainText);
        if (m.Success)
        {
            string m1 = m.Groups["m1"].Value;
            int d1 = int.Parse(m.Groups["d1"].Value, CultureInfo.InvariantCulture);
            string t1 = m.Groups["t1"].Success ? m.Groups["t1"].Value : "11:00";

            string m2 = m.Groups["m2"].Value;
            int d2 = int.Parse(m.Groups["d2"].Value, CultureInfo.InvariantCulture);
            string t2 = m.Groups["t2"].Success ? m.Groups["t2"].Value : "11:00";

            var start = BuildUtcDate(m1, d1, t1, DateTime.UtcNow.Year);
            var end = BuildUtcDate(m2, d2, t2, start?.Year ?? DateTime.UtcNow.Year);
            if (start.HasValue && end.HasValue && end.Value < start.Value)
                end = BuildUtcDate(m2, d2, t2, start.Value.Year + 1);

            // Handle Dec->Jan year boundary when checked in early January
            if (start.HasValue && end.HasValue && (start.Value - DateTime.UtcNow).TotalDays > 180)
            {
                start = start.Value.AddYears(-1);
                end = end.Value.AddYears(-1);
            }

            return (start, end, m.Value.Trim());
        }
        return (null, null, "");
    }

    private static DateTime? BuildUtcDate(string monthName, int day, string hhmm, int year)
    {
        try
        {
            int month = DateTime.ParseExact(monthName, "MMMM", CultureInfo.InvariantCulture).Month;
            var tp = hhmm.Split(':');
            int hr = tp.Length >= 1 && int.TryParse(tp[0], out var h) ? Math.Clamp(h, 0, 23) : 11;
            int min = tp.Length >= 2 && int.TryParse(tp[1], out var mi) ? Math.Clamp(mi, 0, 59) : 0;
            int safeDay = Math.Clamp(day, 1, DateTime.DaysInMonth(year, month));
            return new DateTime(year, month, safeDay, hr, min, 0, DateTimeKind.Utc);
        }
        catch { return null; }
    }

    private static string CleanHtmlText(string raw)
    {
        var noTags = HtmlTagRegex().Replace(raw, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex("""<div\s+class="[^"]*showcase__item\s+widget""", RegexOptions.IgnoreCase)]
    private static partial Regex NewsCardSplitRegex();

    [GeneratedRegex("""href\s*=\s*["'](/en/news/\d+-event-[^"'#]*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex EventHrefRegex();

    [GeneratedRegex("""class="widget__title"[^>]*>(.*?)</div>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NewsTitleRegex();

    [GeneratedRegex("""From\s+(?<m1>January|February|March|April|May|June|July|August|September|October|November|December)\s+(?<d1>\d{1,2})(?:st|nd|rd|th)?(?:\s*\((?<t1>\d{1,2}:\d{2})\s*(?:GMT|UTC)\))?\s+(?:until|to)\s+(?<m2>January|February|March|April|May|June|July|August|September|October|November|December)\s+(?<d2>\d{1,2})(?:st|nd|rd|th)?(?:\s*\((?<t2>\d{1,2}:\d{2})\s*(?:GMT|UTC)\))?""", RegexOptions.IgnoreCase)]
    private static partial Regex DateRangeMonthFirstRegex();

    [GeneratedRegex("""(?:between|from)\s+(?<m1>January|February|March|April|May|June|July|August|September|October|November|December)\s+(?<d1>\d{1,2})(?:st|nd|rd|th)?(?:\s*\((?<t1>\d{1,2}:\d{2})\s*(?:GMT|UTC)\))?\s*(?:and|–|-|—)\s*(?<m2>January|February|March|April|May|June|July|August|September|October|November|December)\s+(?<d2>\d{1,2})(?:st|nd|rd|th)?(?:\s*\((?<t2>\d{1,2}:\d{2})\s*(?:GMT|UTC)\))?""", RegexOptions.IgnoreCase)]
    private static partial Regex DateRangeBetweenRegex();

    [GeneratedRegex("""<[^>]+>""")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("""\s+""")]
    private static partial Regex WhitespaceRegex();
}
