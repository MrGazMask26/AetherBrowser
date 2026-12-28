using System.IO;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record LyricLine(long TimeMs, string Text);

/// <summary>
/// Parses synced .lrc lyric files located alongside audio tracks for live karaoke-style Music Mode display.
/// </summary>
public sealed class LyricsService
{
    private static readonly Regex TagRx = new(@"\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private readonly List<LyricLine> _lines = [];

    public bool HasLyrics => _lines.Count > 0;

    public void Clear() => _lines.Clear();

    public bool TryLoadForAudio(string audioPath)
    {
        Clear();
        try
        {
            var lrcPath = Path.ChangeExtension(audioPath, ".lrc");
            if (string.IsNullOrEmpty(lrcPath) || !File.Exists(lrcPath)) return false;

            foreach (var raw in SubtitleOverlayService.ReadTextAutoEncoding(lrcPath).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var matches = TagRx.Matches(raw);
                if (matches.Count == 0) continue;
                var text = TagRx.Replace(raw, "").Trim();
                if (string.IsNullOrEmpty(text)) continue;

                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups[1].Value);
                    int sec = int.Parse(m.Groups[2].Value);
                    int ms = 0;
                    if (m.Groups[3].Success)
                    {
                        var frac = m.Groups[3].Value;
                        ms = frac.Length == 2 ? int.Parse(frac) * 10 : int.Parse(frac.PadRight(3, '0')[..3]);
                    }
                    _lines.Add(new LyricLine((min * 60L + sec) * 1000L + ms, text));
                }
            }
            _lines.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
            return _lines.Count > 0;
        }
        catch { return false; }
    }

    public (string Current, string Next) GetAt(long timeMs)
    {
        if (_lines.Count == 0) return ("", "");
        int lo = 0, hi = _lines.Count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (_lines[mid].TimeMs <= timeMs) { idx = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (idx < 0) return ("", _lines[0].Text);
        var next = (idx + 1 < _lines.Count) ? _lines[idx + 1].Text : "";
        return (_lines[idx].Text, next);
    }
}
