using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record SubtitleCue(long StartMs, long EndMs, string Text);

/// <summary>
/// Lightweight SRT / VTT / ASS parser used for the Secondary Subtitle overlay (Dual Subtitles: e.g. TR + EN simultaneously),
/// plus automatic UTF-8 / Turkish Windows-1254 (ANSI) encoding detection &amp; UTF-8 conversion for LibVLC external subtitles.
/// </summary>
public sealed class SubtitleOverlayService
{
    private readonly List<SubtitleCue> _cues = [];
    public string LoadedFileName { get; private set; } = "";
    public bool HasSubtitles => _cues.Count > 0;

    // Complete Turkish Windows-1254 (CP1254) upper-byte map (0x80..0xFF) — zero external NuGet needed!
    private static readonly char[] Win1254Upper =
    [
        '\u20AC','\u0081','\u201A','\u0192','\u201E','\u2026','\u2020','\u2021','\u02C6','\u2030','\u0160','\u2039','\u0152','\u008D','\u008E','\u008F',
        '\u0090','\u2018','\u2019','\u201C','\u201D','\u2022','\u2013','\u2014','\u02DC','\u2122','\u0161','\u203A','\u0153','\u009D','\u009E','\u0178',
        '\u00A0','\u00A1','\u00A2','\u00A3','\u00A4','\u00A5','\u00A6','\u00A7','\u00A8','\u00A9','\u00AA','\u00AB','\u00AC','\u00AD','\u00AE','\u00AF',
        '\u00B0','\u00B1','\u00B2','\u00B3','\u00B4','\u00B5','\u00B6','\u00B7','\u00B8','\u00B9','\u00BA','\u00BB','\u00BC','\u00BD','\u00BE','\u00BF',
        '\u00C0','\u00C1','\u00C2','\u00C3','\u00C4','\u00C5','\u00C6','\u00C7','\u00C8','\u00C9','\u00CA','\u00CB','\u00CC','\u00CD','\u00CE','\u00CF',
        '\u011E','\u00D1','\u00D2','\u00D3','\u00D4','\u00D5','\u00D6','\u00D7','\u00D8','\u00D9','\u00DA','\u00DB','\u00DC','\u0130','\u015E','\u00DF',
        '\u00E0','\u00E1','\u00E2','\u00E3','\u00E4','\u00E5','\u00E6','\u00E7','\u00E8','\u00E9','\u00EA','\u00EB','\u00EC','\u00ED','\u00EE','\u00EF',
        '\u011F','\u00F1','\u00F2','\u00F3','\u00F4','\u00F5','\u00F6','\u00F7','\u00F8','\u00F9','\u00FA','\u00FB','\u00FC','\u0131','\u015F','\u00FF'
    ];

    /// <summary>
    /// Reads any subtitle / lyric / playlist file automatically handling UTF-8 (with or without BOM), UTF-16,
    /// and legacy Turkish ANSI (Windows-1254) so Turkish characters (ç, ğ, ı, İ, ö, ş, ü) never corrupt.
    /// </summary>
    public static string ReadTextAutoEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Legacy ANSI (Turkish Windows-1254) fallback
            var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                chars[i] = b < 0x80 ? (char)b : Win1254Upper[b - 0x80];
            }
            return new string(chars);
        }
    }

    /// <summary>
    /// If an external subtitle file is saved in legacy ANSI (Windows-1254), converts it to a clean UTF-8 BOM
    /// cached copy in %LOCALAPPDATA%\AetherPlayer\subtitles\utf8\ so LibVLC renders Turkish characters crisply.
    /// </summary>
    public static string EnsureUtf8SubtitleCopy(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return path;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return path; // Already UTF-8 with BOM
            try
            {
                _ = new UTF8Encoding(false, true).GetString(bytes);
                return path; // Already valid UTF-8
            }
            catch (DecoderFallbackException)
            {
                var decoded = ReadTextAutoEncoding(path);
                var cacheDir = Path.Combine(PlayerPaths.UserDataDir, "subtitles", "utf8");
                Directory.CreateDirectory(cacheDir);
                var normKey = Path.GetFullPath(path).ToLowerInvariant();
                var hashPrefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normKey)))[..8].ToLowerInvariant();
                var outPath = Path.Combine(cacheDir, $"{hashPrefix}_{Path.GetFileName(path)}");
                File.WriteAllText(outPath, decoded, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                return outPath;
            }
        }
        catch { return path; }
    }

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
            var content = ReadTextAutoEncoding(path);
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
