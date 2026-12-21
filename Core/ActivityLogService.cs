using System.Collections.Concurrent;
using System.IO;

namespace AetherV2.Core;

public record ActivityLogEntry(string Time, string Category, string Level, string Message);

/// <summary>
/// Full-browser structured debug & activity log service covering every browser event:
/// NAV, TAB, MEDIA, DL, SHIELD, VOL, PRIVACY, UI, EXT, ERR.
/// </summary>
public class ActivityLogService
{
    private readonly string _logFilePath;
    private readonly object _lock = new();
    private readonly List<ActivityLogEntry> _entries = [];

    public event Action<ActivityLogEntry>? EntryAdded;

    public ActivityLogService(string profileDir)
    {
        Directory.CreateDirectory(profileDir);
        _logFilePath = Path.Combine(profileDir, "activity.log");
        // Privacy hardening: remove legacy plaintext browsing-URL log from disk (keep in-memory only)
        try { if (File.Exists(_logFilePath)) File.Delete(_logFilePath); } catch { }
    }

    public void Log(string category, string level, string message)
    {
        var entry = new ActivityLogEntry(
            DateTime.Now.ToString("HH:mm:ss"),
            category.ToUpperInvariant(),
            level.ToUpperInvariant(),
            message);

        lock (_lock)
        {
            _entries.Add(entry);
            if (_entries.Count > 1000) _entries.RemoveAt(0);
        }
        EntryAdded?.Invoke(entry);
    }

    public List<ActivityLogEntry> Snapshot(string? categoryFilter = null)
    {
        lock (_lock)
        {
            if (string.IsNullOrEmpty(categoryFilter) || categoryFilter == "ALL")
                return [.. _entries];
            return _entries.Where(e =>
                categoryFilter == "ERR"
                    ? (e.Level is "ERROR" or "WARN" || e.Category == "ERR")
                    : string.Equals(e.Category, categoryFilter, StringComparison.OrdinalIgnoreCase)
            ).ToList();
        }
    }

    public void Clear()
    {
        lock (_lock) _entries.Clear();
    }

    public string ExportToText()
    {
        lock (_lock)
            return string.Join(Environment.NewLine, _entries.Select(e => $"[{e.Time}] [{e.Category}] [{e.Level}] {e.Message}"));
    }
}
