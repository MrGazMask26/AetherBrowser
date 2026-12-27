using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record SubtitleCue(long StartMs, long EndMs, string Text);

/// <summary>
/// Lightweight SRT / VTT / ASS parser used for the Secondary Subtitle overlay (Dual Subtitles: e.g. TR + EN simultaneously).
/// </summary>
public sealed class SubtitleOverlayService
{
    private readonly List<SubtitleCue> _cues = [];
    public string LoadedFileName { get; private set; } = "";
    public bool HasSubtitles => _cues.Count > 0;

    public void Clear()
    {
        _cues.Clear();
        LoadedFileName = "";
    }

    public bool LoadFile(string path)
    {
        Clear();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var content = File.ReadAllText(path);
            if (ext is ".ass" or ".ssa")
                ParseAss(content);
            else
                ParseSrtOrVtt(content);

            _cues.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
            LoadedFileName = Path.GetFileName(path);
            return _cues.Count > 0;
        }
        catch { return false; }
    }

    public string GetTextAt(long timeMs)
    {
        if (_cues.Count == 0) return "";
        // Binary search to locate first cue whose StartMs <= timeMs, then scan nearby for overlapping cues (e.g. ASS signs + dialogue)
        int lo = 0, hi = _cues.Count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (_cues[mid].StartMs <= timeMs) { idx = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (idx < 0) return "";

        var active = new List<string>(2);
        // Walk backwards up to 16 entries to catch longer overlapping cues started earlier
        int startScan = Math.Max(0, idx - 16);
        for (int i = startScan; i <= idx; i++)
        {
            var c = _cues[i];
            if (timeMs >= c.StartMs && timeMs <= c.EndMs && !active.Contains(c.Text))
                active.Add(c.Text);
        }
        return active.Count switch
        {
            0 => "",
            1 => active[0],
            _ => string.Join("\n", active)
        };
    }

    private void ParseSrtOrVtt(string raw)
    {
        var blocks = Regex.Split(raw.Replace("\r\n", "\n"), @"\n{2,}");
        var timeRx = new Regex(@"(\d{1,2}:)?(\d{2}):(\d{2})[,.](\d{3})\s*-->\s*(\d{1,2}:)?(\d{2}):(\d{2})[,.](\d{3})");
        foreach (var block in blocks)
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            int timeLineIdx = -1;
            Match? m = null;
            for (int i = 0; i < Math.Min(lines.Length, 3); i++)
            {
                var test = timeRx.Match(lines[i]);
                if (test.Success) { timeLineIdx = i; m = test; break; }
            }
            if (timeLineIdx < 0 || m == null) continue;
            long start = ToMs(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            long end = ToMs(m.Groups[5].Value, m.Groups[6].Value, m.Groups[7].Value, m.Groups[8].Value);
            var text = string.Join("\n", lines.Skip(timeLineIdx + 1));
            text = Regex.Replace(text, "<[^>]+>", "").Trim();
            if (!string.IsNullOrEmpty(text))
                _cues.Add(new SubtitleCue(start, end, text));
        }
    }

    private void ParseAss(string raw)
    {
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line[9..].Split(',', 10);
            if (parts.Length < 10) continue;
            long start = ParseAssTime(parts[1].Trim());
            long end = ParseAssTime(parts[2].Trim());
            var text = Regex.Replace(parts[9], @"\{[^}]*\}", "").Replace(@"\N", "\n").Replace(@"\n", "\n").Trim();
            if (!string.IsNullOrEmpty(text))
                _cues.Add(new SubtitleCue(start, end, text));
        }
    }

    private static long ToMs(string hPart, string m, string s, string ms)
    {
        int h = string.IsNullOrEmpty(hPart) ? 0 : int.Parse(hPart.TrimEnd(':'), CultureInfo.InvariantCulture);
        return ((h * 3600L + int.Parse(m, CultureInfo.InvariantCulture) * 60L + int.Parse(s, CultureInfo.InvariantCulture)) * 1000L)
               + int.Parse(ms, CultureInfo.InvariantCulture);
    }

    private static long ParseAssTime(string s)
    {
        var parts = s.Split(':', '.');
        if (parts.Length < 4) return 0;
        int h = int.TryParse(parts[0], out var hv) ? hv : 0;
        int m = int.TryParse(parts[1], out var mv) ? mv : 0;
        int sec = int.TryParse(parts[2], out var sv) ? sv : 0;
        int cs = int.TryParse(parts[3], out var cv) ? cv : 0;
        return ((h * 3600L + m * 60L + sec) * 1000L) + cs * 10L;
    }
}
