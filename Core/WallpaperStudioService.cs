using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed class WallpaperLibraryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "Canlı Sahne";
    public string Kind { get; set; } = "video"; // "video" | "web" | "image"
    public string FilePath { get; set; } = "";
    public string PreviewPath { get; set; } = "";
    public string Source { get; set; } = "local"; // "local" | "wallpaper_engine"
}

/// <summary>
/// Aether Wallpaper Studio backend — manages local Video/Web/Image live wallpaper scenes
/// and automatically discovers Steam Wallpaper Engine workshop items (AppID 431960: video &amp; web scenes).
/// </summary>
public static partial class WallpaperStudioService
{
    public static string InferKindFromPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".webm" or ".mkv" or ".mov" => "video",
            ".html" or ".htm" => "web",
            _ => "image"
        };
    }

    public static List<WallpaperLibraryItem> ScanSteamWallpaperEngine()
    {
        var results = new List<WallpaperLibraryItem>();
        var workshopDirs = DiscoverWallpaperEngineWorkshopDirs();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var wdir in workshopDirs)
        {
            if (!Directory.Exists(wdir)) continue;
            foreach (var itemDir in Directory.EnumerateDirectories(wdir))
            {
                try
                {
                    var projJson = Path.Combine(itemDir, "project.json");
                    if (!File.Exists(projJson)) continue;

                    using var doc = JsonDocument.Parse(File.ReadAllText(projJson));
                    var root = doc.RootElement;
                    string type = root.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "").Trim().ToLowerInvariant() : "";
                    if (type is not ("video" or "web")) continue; // Skip proprietary binary .pkg scenes

                    string fileRel = root.TryGetProperty("file", out var fp) ? (fp.GetString() ?? "").Trim() : "";
                    if (string.IsNullOrEmpty(fileRel)) continue;

                    string fullFile = Path.Combine(itemDir, fileRel.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fullFile) || !seenFiles.Add(fullFile)) continue;

                    string title = root.TryGetProperty("title", out var tt) ? (tt.GetString() ?? "").Trim() : "";
                    if (string.IsNullOrEmpty(title)) title = Path.GetFileNameWithoutExtension(fullFile);

                    string previewRel = root.TryGetProperty("preview", out var pv) ? (pv.GetString() ?? "").Trim() : "";
                    string fullPreview = !string.IsNullOrEmpty(previewRel)
                        ? Path.Combine(itemDir, previewRel.Replace('/', Path.DirectorySeparatorChar))
                        : "";
                    if (!File.Exists(fullPreview)) fullPreview = "";

                    results.Add(new WallpaperLibraryItem
                    {
                        Id = "we_" + Path.GetFileName(itemDir),
                        Title = title.Length > 42 ? title[..42] + "…" : title,
                        Kind = type == "web" ? "web" : "video",
                        FilePath = fullFile,
                        PreviewPath = fullPreview,
                        Source = "wallpaper_engine"
                    });
                }
                catch { }
            }
        }
        return results;
    }

    private static List<string> DiscoverWallpaperEngineWorkshopDirs()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var steamRoots = new List<string>
        {
            @"C:\Program Files (x86)\Steam",
            @"C:\Program Files\Steam",
            @"D:\Steam",
            @"D:\SteamLibrary",
            @"E:\Steam",
            @"E:\SteamLibrary",
            @"F:\SteamLibrary"
        };

        // Parse Steam's libraryfolders.vdf to find custom drive libraries automatically!
        foreach (var candidateRoot in steamRoots.ToList())
        {
            var vdf = Path.Combine(candidateRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                var text = File.ReadAllText(vdf);
                foreach (Match m in SteamPathRegex().Matches(text))
                {
                    var p = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(p)) steamRoots.Add(p);
                }
            }
            catch { }
        }

        foreach (var root in steamRoots)
        {
            var ws = Path.Combine(root, "steamapps", "workshop", "content", "431960");
            if (Directory.Exists(ws)) dirs.Add(ws);
        }
        return dirs.ToList();
    }

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();
}
