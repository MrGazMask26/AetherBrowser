using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace AetherPlayer.Core;

public sealed class PlaylistEntry
{
    public string Source { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsStream { get; set; }
    public string DurationText { get; set; } = "";

    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title;
            if (IsStream) return Source;
            try { return Path.GetFileNameWithoutExtension(Source); } catch { return Source; }
        }
    }

    public string FormatBadge
    {
        get
        {
            if (IsStream) return "URL";
            try
            {
                var ext = Path.GetExtension(Source).TrimStart('.').ToUpperInvariant();
                return string.IsNullOrEmpty(ext) ? "MEDYA" : ext;
            }
            catch { return "MEDYA"; }
        }
    }
}

public sealed class SavedPlaylist
{
    public string Name { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<PlaylistEntry> Items { get; set; } = [];
}

/// <summary>
/// Full Playlist &amp; Music Library service:
/// - Create, save, load, rename, and delete named playlists in %LOCALAPPDATA%\AetherPlayer\playlists\
/// - Import/Pull playlists from .m3u / .m3u8 / .pls / .xspf files and local music/video folders
/// - Export standard UTF-8 .m3u8 playlists
/// - Pure-C# embedded album art extractor for MP3 (ID3v2 APIC), FLAC (PICTURE), and M4A/MP4 (covr)
/// </summary>
public static class PlaylistManagerService
{
    private static readonly string PlaylistsDir = Path.Combine(PlayerPaths.UserDataDir, "playlists");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string SafeFileName(string name)
    {
        var clean = string.Concat((name ?? "").Trim().Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (string.IsNullOrWhiteSpace(clean)) clean = "Oynatma Listesi";
        return clean.Length > 64 ? clean[..64] : clean;
    }

    public static bool IsPlaylistFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".m3u" or ".m3u8" or ".pls" or ".xspf";
    }

    public static List<string> ListSavedPlaylistNames()
    {
        try
        {
            Directory.CreateDirectory(PlaylistsDir);
            return Directory.GetFiles(PlaylistsDir, "*.json")
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch { return []; }
    }

    public static List<(string Name, int Count)> ListSavedPlaylistsSummary()
    {
        var list = new List<(string Name, int Count)>();
        try
        {
            Directory.CreateDirectory(PlaylistsDir);
            foreach (var file in Directory.GetFiles(PlaylistsDir, "*.json").OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
            {
                try
                {
                    var pl = JsonSerializer.Deserialize<SavedPlaylist>(File.ReadAllText(file, Encoding.UTF8), JsonOpts);
                    var name = !string.IsNullOrWhiteSpace(pl?.Name) ? pl.Name : Path.GetFileNameWithoutExtension(file);
                    list.Add((name, pl?.Items?.Count ?? 0));
                }
                catch
                {
                    list.Add((Path.GetFileNameWithoutExtension(file), 0));
                }
            }
        }
        catch { }
        return list;
    }

    public static bool RenameSavedPlaylist(string oldName, string newName)
    {
        try
        {
            var pl = LoadSavedPlaylist(oldName);
            if (pl == null) return false;
            var safeOld = SafeFileName(oldName);
            var safeNew = SafeFileName(newName);
            if (string.Equals(safeOld, safeNew, StringComparison.OrdinalIgnoreCase)) return true;
            pl.Name = safeNew;
            pl.UpdatedUtc = DateTime.UtcNow;
            var oldPath = Path.Combine(PlaylistsDir, safeOld + ".json");
            var newPath = Path.Combine(PlaylistsDir, safeNew + ".json");
            if (File.Exists(newPath) && !string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
                return false;
            File.WriteAllText(newPath, JsonSerializer.Serialize(pl, JsonOpts), Encoding.UTF8);
            if (File.Exists(oldPath) && !string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
                File.Delete(oldPath);
            return true;
        }
        catch { return false; }
    }

    public static bool AddEntryToSavedPlaylist(string playlistName, PlaylistEntry entry)
    {
        try
        {
            var pl = LoadSavedPlaylist(playlistName) ?? new SavedPlaylist { Name = SafeFileName(playlistName) };
            if (!pl.Items.Any(p => string.Equals(p.Source, entry.Source, StringComparison.OrdinalIgnoreCase)))
            {
                pl.Items.Add(new PlaylistEntry
                {
                    Source = entry.Source,
                    Title = entry.Title,
                    IsStream = entry.IsStream,
                    DurationText = entry.DurationText
                });
                return SavePlaylist(pl.Name, pl.Items);
            }
            return true;
        }
        catch { return false; }
    }

    public static SavedPlaylist? LoadSavedPlaylist(string name)
    {
        try
        {
            var path = Path.Combine(PlaylistsDir, SafeFileName(name) + ".json");
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<SavedPlaylist>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
        }
        catch { return null; }
    }

    public static bool SavePlaylist(string name, IEnumerable<PlaylistEntry> items)
    {
        try
        {
            Directory.CreateDirectory(PlaylistsDir);
            var safe = SafeFileName(name);
            var pl = new SavedPlaylist
            {
                Name = safe,
                UpdatedUtc = DateTime.UtcNow,
                Items = items.Select(x => new PlaylistEntry
                {
                    Source = x.Source,
                    Title = x.Title,
                    IsStream = x.IsStream,
                    DurationText = x.DurationText
                }).ToList()
            };
            var path = Path.Combine(PlaylistsDir, safe + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(pl, JsonOpts), Encoding.UTF8);
            return true;
        }
        catch { return false; }
    }

    public static bool DeleteSavedPlaylist(string name)
    {
        try
        {
            var path = Path.Combine(PlaylistsDir, SafeFileName(name) + ".json");
            if (File.Exists(path)) { File.Delete(path); return true; }
        }
        catch { }
        return false;
    }

    public static List<PlaylistEntry> ImportPlaylistFile(string filePath)
    {
        if (!File.Exists(filePath)) return [];
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".m3u" or ".m3u8" => ImportM3u(filePath),
            ".pls" => ImportPls(filePath),
            ".xspf" => ImportXspf(filePath),
            _ => []
        };
    }

    private static List<PlaylistEntry> ImportM3u(string filePath)
    {
        var result = new List<PlaylistEntry>();
        var baseDir = Path.GetDirectoryName(filePath) ?? "";
        string pendingTitle = "";
        foreach (var rawLine in SubtitleOverlayService.ReadTextAutoEncoding(filePath).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = line.IndexOf(',');
                if (comma >= 0 && comma + 1 < line.Length)
                    pendingTitle = line[(comma + 1)..].Trim();
                continue;
            }
            if (line.StartsWith('#')) continue;

            var entry = ResolveEntry(line, baseDir, pendingTitle);
            pendingTitle = "";
            if (entry != null) result.Add(entry);
        }
        return result;
    }

    private static List<PlaylistEntry> ImportPls(string filePath)
    {
        var files = new Dictionary<int, string>();
        var titles = new Dictionary<int, string>();
        var baseDir = Path.GetDirectoryName(filePath) ?? "";
        foreach (var rawLine in SubtitleOverlayService.ReadTextAutoEncoding(filePath).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (key.StartsWith("File", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[4..], out int fi))
                files[fi] = val;
            else if (key.StartsWith("Title", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[5..], out int ti))
                titles[ti] = val;
        }
        var result = new List<PlaylistEntry>();
        foreach (var kv in files.OrderBy(k => k.Key))
        {
            titles.TryGetValue(kv.Key, out var title);
            var entry = ResolveEntry(kv.Value, baseDir, title ?? "");
            if (entry != null) result.Add(entry);
        }
        return result;
    }

    private static List<PlaylistEntry> ImportXspf(string filePath)
    {
        var result = new List<PlaylistEntry>();
        try
        {
            var baseDir = Path.GetDirectoryName(filePath) ?? "";
            var doc = XDocument.Load(filePath);
            foreach (var track in doc.Descendants().Where(x => x.Name.LocalName == "track"))
            {
                var loc = track.Elements().FirstOrDefault(x => x.Name.LocalName == "location")?.Value?.Trim() ?? "";
                var title = track.Elements().FirstOrDefault(x => x.Name.LocalName == "title")?.Value?.Trim() ?? "";
                if (string.IsNullOrEmpty(loc)) continue;
                var entry = ResolveEntry(loc, baseDir, title);
                if (entry != null) result.Add(entry);
            }
        }
        catch { }
        return result;
    }

    private static PlaylistEntry? ResolveEntry(string raw, string baseDir, string title)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase))
        {
            return new PlaylistEntry { Source = raw, Title = title, IsStream = true };
        }

        string path = raw;
        if (raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            path = uri.LocalPath;
        else if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(baseDir))
            path = Path.GetFullPath(Path.Combine(baseDir, path));

        if (!File.Exists(path)) return null;
        return new PlaylistEntry
        {
            Source = path,
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(path) : title,
            IsStream = false
        };
    }

    public static List<PlaylistEntry> ImportFolder(string folderPath, bool includeSubfolders = true)
    {
        if (!Directory.Exists(folderPath)) return [];
        try
        {
            var opt = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var files = Directory.EnumerateFiles(folderPath, "*.*", opt)
                .Where(EpisodeDetector.IsMediaFile)
                .OrderBy(f => f, NaturalOrderComparer.Instance)
                .Take(2000)
                .ToList();
            return files.Select(f => new PlaylistEntry
            {
                Source = f,
                Title = Path.GetFileNameWithoutExtension(f),
                IsStream = false
            }).ToList();
        }
        catch { return []; }
    }

    public static bool ExportM3u8(string outputPath, IEnumerable<PlaylistEntry> items)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("#EXTM3U");
            foreach (var it in items)
            {
                sb.AppendLine($"#EXTINF:-1,{it.DisplayTitle}");
                sb.AppendLine(it.Source);
            }
            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(false));
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Fast pure-C# embedded album art extractor for MP3 (ID3v2 APIC), FLAC (PICTURE), and M4A/MP4 (covr).
    /// Returns a frozen BitmapImage ready for UI display with zero external dependencies.
    /// </summary>
    public static BitmapImage? TryExtractEmbeddedCoverArt(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            byte[]? imgBytes = ext switch
            {
                ".mp3" => ExtractId3Apic(filePath),
                ".flac" => ExtractFlacPicture(filePath),
                ".m4a" or ".mp4" or ".aac" => ExtractMp4Covr(filePath),
                _ => null
            };
            if (imgBytes == null || imgBytes.Length < 64) return null;

            using var ms = new MemoryStream(imgBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 420;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static byte[]? ExtractId3Apic(string path)
    {
        using var fs = File.OpenRead(path);
        var hdr = new byte[10];
        if (fs.Read(hdr, 0, 10) < 10) return null;
        if (hdr[0] != 'I' || hdr[1] != 'D' || hdr[2] != '3') return null;
        int ver = hdr[3];
        int tagSize = ((hdr[6] & 0x7F) << 21) | ((hdr[7] & 0x7F) << 14) | ((hdr[8] & 0x7F) << 7) | (hdr[9] & 0x7F);
        int maxRead = Math.Min(tagSize, 8 * 1024 * 1024);
        var buf = new byte[maxRead];
        int got = fs.Read(buf, 0, maxRead);

        int pos = 0;
        while (pos + 10 < got)
        {
            if (buf[pos] == 0) break;
            string frameId = Encoding.ASCII.GetString(buf, pos, 4);
            int frameSize = ver == 4
                ? ((buf[pos + 4] & 0x7F) << 21) | ((buf[pos + 5] & 0x7F) << 14) | ((buf[pos + 6] & 0x7F) << 7) | (buf[pos + 7] & 0x7F)
                : (buf[pos + 4] << 24) | (buf[pos + 5] << 16) | (buf[pos + 6] << 8) | buf[pos + 7];
            pos += 10;
            if (frameSize <= 0 || pos + frameSize > got) break;

            if (frameId == "APIC")
            {
                int end = pos + frameSize;
                byte enc = buf[pos];
                int p = pos + 1;
                while (p < end && buf[p] != 0) p++; // mime string
                p += 2; // null + picture type
                if (enc == 1 || enc == 2)
                {
                    while (p + 1 < end && !(buf[p] == 0 && buf[p + 1] == 0)) p += 2;
                    p += 2;
                }
                else
                {
                    while (p < end && buf[p] != 0) p++;
                    p += 1;
                }
                if (p < end)
                {
                    var img = new byte[end - p];
                    Buffer.BlockCopy(buf, p, img, 0, img.Length);
                    return img;
                }
            }
            pos += frameSize;
        }
        return null;
    }

    private static byte[]? ExtractFlacPicture(string path)
    {
        using var fs = File.OpenRead(path);
        var magic = new byte[4];
        if (fs.Read(magic, 0, 4) < 4 || Encoding.ASCII.GetString(magic) != "fLaC") return null;

        while (fs.Position < fs.Length)
        {
            var bh = new byte[4];
            if (fs.Read(bh, 0, 4) < 4) break;
            bool isLast = (bh[0] & 0x80) != 0;
            int blockType = bh[0] & 0x7F;
            int len = (bh[1] << 16) | (bh[2] << 8) | bh[3];
            if (len < 0 || len > 10 * 1024 * 1024) break;

            if (blockType == 6) // PICTURE
            {
                var data = new byte[len];
                if (fs.Read(data, 0, len) < len) return null;
                int p = 4; // picture type
                int mimeLen = ReadBE32(data, p); p += 4 + mimeLen;
                int descLen = ReadBE32(data, p); p += 4 + descLen;
                p += 16; // width, height, depth, indexed colors
                int imgLen = ReadBE32(data, p); p += 4;
                if (imgLen > 0 && p + imgLen <= data.Length)
                {
                    var img = new byte[imgLen];
                    Buffer.BlockCopy(data, p, img, 0, imgLen);
                    return img;
                }
            }
            else
            {
                fs.Seek(len, SeekOrigin.Current);
            }
            if (isLast) break;
        }
        return null;
    }

    private static byte[]? ExtractMp4Covr(string path)
    {
        // Scan first 4 MB for 'covr' -> 'data' atom (covers 99% of M4A/MP4 files)
        using var fs = File.OpenRead(path);
        int maxRead = (int)Math.Min(fs.Length, 4 * 1024 * 1024);
        var buf = new byte[maxRead];
        int got = fs.Read(buf, 0, maxRead);
        for (int i = 4; i + 24 < got; i++)
        {
            if (buf[i] == 'c' && buf[i + 1] == 'o' && buf[i + 2] == 'v' && buf[i + 3] == 'r')
            {
                int dataIdx = i + 4;
                if (dataIdx + 16 < got && buf[dataIdx + 4] == 'd' && buf[dataIdx + 5] == 'a' && buf[dataIdx + 6] == 't' && buf[dataIdx + 7] == 'a')
                {
                    int atomLen = ReadBE32(buf, dataIdx);
                    int imgStart = dataIdx + 16;
                    int imgLen = atomLen - 16;
                    if (imgLen > 64 && imgStart + imgLen <= got)
                    {
                        var img = new byte[imgLen];
                        Buffer.BlockCopy(buf, imgStart, img, 0, imgLen);
                        return img;
                    }
                }
            }
        }
        return null;
    }

    private static int ReadBE32(byte[] b, int o) =>
        (o + 4 <= b.Length) ? ((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]) : 0;

    private sealed class NaturalOrderComparer : IComparer<string>
    {
        public static readonly NaturalOrderComparer Instance = new();
        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int StrCmpLogicalW(string x, string y);
        public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? "", y ?? "");
    }
}
