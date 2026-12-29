using System.Text.RegularExpressions;
using LibVLCSharp.Shared.Structures;

namespace AetherPlayer.Core;

public sealed record SkippableChapter(string Label, long StartMs, long EndMs, bool IsIntro, bool IsHeuristic = false);

/// <summary>
/// Detects Intro / Opening / Recap / Ending / Outro / Credits chapters in MKV &amp; MP4 files
/// (English, Turkish, Japanese &amp; anime chapter-duration heuristics + chapterless manual +85s intro skip).
/// </summary>
public static class ChapterSkipService
{
    private static readonly Regex IntroRx = new(
        @"\b(intro|opening|op|op\s*\d+|recap|previously|title\s*sequence|theme\s*song|giri[şs]|jenerik|a[çc][ıi]l[ıi][şs]|[öo]zet|ba[şs]lang[ıi][çc])\b|オープニング",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex OutroRx = new(
        @"\b(outro|ending|ed|ed\s*\d+|credits|preview|next\s*episode|kapan[ıi][şs]|biti[şs]|jenerik\s*son|sonraki\s*b[öo]l[üu]m)\b|エンディング",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericChapterRx = new(
        @"^(chapter|b[öo]l[üu]m|part|track)?\s*\d+$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static SkippableChapter? FindActiveSkippable(ChapterDescription[]? chapters, long currentMs, long totalLengthMs)
    {
        if (totalLengthMs <= 0) return null;

        if (chapters is { Length: > 0 })
        {
            for (int i = 0; i < chapters.Length; i++)
            {
                var ch = chapters[i];
                var name = (ch.Name ?? "").Trim();
                long start = ch.TimeOffset;
                long end = (i + 1 < chapters.Length) ? chapters[i + 1].TimeOffset : totalLengthMs;
                long dur = end - start;
                if (dur <= 1500) continue;

                if (currentMs >= start && currentMs < end - 1200)
                {
                    if (!string.IsNullOrEmpty(name))
                    {
                        if (IntroRx.IsMatch(name))
                            return new SkippableChapter(name, start, end, IsIntro: true, IsHeuristic: false);
                        if (OutroRx.IsMatch(name))
                            return new SkippableChapter(name, start, end, IsIntro: false, IsHeuristic: false);
                    }

                    // Anime / TV unnamed chapter heuristic: 65s-115s chapter in the first 6 minutes of a 12-75 min episode
                    bool isUnnamed = string.IsNullOrEmpty(name) || GenericChapterRx.IsMatch(name);
                    if (isUnnamed && totalLengthMs >= 12 * 60_000 && totalLengthMs <= 75 * 60_000)
                    {
                        if (start <= 6 * 60_000 && dur >= 65_000 && dur <= 115_000)
                            return new SkippableChapter("Opening", start, end, IsIntro: true, IsHeuristic: false);
                        if (start >= totalLengthMs - 4 * 60_000 && dur >= 65_000 && dur <= 115_000)
                            return new SkippableChapter("Ending", start, end, IsIntro: false, IsHeuristic: false);
                    }
                }
            }
            return null;
        }

        // Chapterless video fallback (>= 10 min): offer a clean manual "+85 sn" Skip Intro button during the first 3.5 minutes
        if (totalLengthMs >= 10 * 60_000 && currentMs >= 3_000 && currentMs <= 210_000)
        {
            long targetEnd = Math.Min(totalLengthMs - 2_000, currentMs + 85_000);
            return new SkippableChapter("+85 sn", currentMs, targetEnd, IsIntro: true, IsHeuristic: true);
        }

        return null;
    }
}
