using System.IO;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public static class EpisodeDetector
{
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv", ".wmv", ".m4v", ".mpg", ".mpeg"
    };

    public static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac", ".wma"
    };

    public static readonly HashSet<string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ass", ".ssa", ".srt", ".vtt"
    };

    public static bool IsAudioFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && AudioExtensions.Contains(Path.GetExtension(path));

    public static bool IsMediaFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        (VideoExtensions.Contains(Path.GetExtension(path)) || AudioExtensions.Contains(Path.GetExtension(path)));

    public static bool IsSubtitleFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && SubtitleExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Returns all media files in the same folder sorted naturally (e.g. Ep 1, Ep 2, ..., Ep 10).
    /// </summary>
    public static List<string> GetFolderPlaylist(string currentFile)
    {
        try
        {
            var dir = Path.GetDirectoryName(currentFile);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return [currentFile];
            bool audioOnly = IsAudioFile(currentFile);
            var files = Directory.EnumerateFiles(dir)
                .Where(f => audioOnly ? IsAudioFile(f) : IsMediaFile(f))
                .OrderBy(f => NaturalSortKey(Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase)
                .ToList();
            return files.Count > 0 ? files : [currentFile];
        }
        catch { return [currentFile]; }
    }

    public static string? FindNextEpisode(string currentFile, IReadOnlyList<string> playlist)
    {
        if (playlist.Count <= 1) return null;
        for (int i = 0; i < playlist.Count - 1; i++)
        {
            if (string.Equals(playlist[i], currentFile, StringComparison.OrdinalIgnoreCase))
                return playlist[i + 1];
        }
        return null;
    }

    private static string NaturalSortKey(string name) =>
        Regex.Replace(name, @"\d+", m => m.Value.PadLeft(10, '0'));
}
