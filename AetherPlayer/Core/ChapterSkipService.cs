using System.Text.RegularExpressions;
using LibVLCSharp.Shared.Structures;

namespace AetherPlayer.Core;

public sealed record SkippableChapter(string Label, long StartMs, long EndMs, bool IsIntro);

/// <summary>
/// Detects Intro / Opening / Recap / Ending / Outro / Credits chapters in MKV &amp; MP4 files
/// for 1-click "Skip Intro" or automatic skipping.
/// </summary>
public static class ChapterSkipService
{
    private static readonly Regex IntroRx = new(@"\b(intro|opening|op|op\s*\d+|recap|previously|title\s*sequence)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex OutroRx = new(@"\b(outro|ending|ed|ed\s*\d+|credits|preview|next\s*episode)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static SkippableChapter? FindActiveSkippable(ChapterDescription[]? chapters, long currentMs, long totalLengthMs)
    {
        if (chapters == null || chapters.Length == 0 || totalLengthMs <= 0) return null;

        for (int i = 0; i < chapters.Length; i++)
        {
            var ch = chapters[i];
            var name = (ch.Name ?? "").Trim();
            if (string.IsNullOrEmpty(name)) continue;

            long start = ch.TimeOffset;
            long end = (i + 1 < chapters.Length) ? chapters[i + 1].TimeOffset : totalLengthMs;
            if (end <= start) continue;

            if (currentMs >= start && currentMs < end - 1500)
            {
                if (IntroRx.IsMatch(name))
                    return new SkippableChapter(name, start, end, true);
                if (OutroRx.IsMatch(name))
                    return new SkippableChapter(name, start, end, false);
            }
        }
        return null;
    }
}
