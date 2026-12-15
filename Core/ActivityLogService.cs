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
    private int _writesSinceRotationCheck;
    private const long MaxLogBytes = 2 * 1024 * 1024;

    public event Action<ActivityLogEntry>? EntryAdded;

    public ActivityLogService(string profileDir)
    {
        Directory.CreateDirectory(profileDir);
        _logFilePath = Path.Combine(profileDir, "activity.log");
        RotateIfOversized();
    }

    private void RotateIfOversized()
    {
        try
        {
            if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length > MaxLogBytes)
                File.WriteAllText(_logFilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [SYS] Log rotated.\n");
        }
        catch { }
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
            if (++_writesSinceRotationCheck >= 200)
            {
                _writesSinceRotationCheck = 0;
                RotateIfOversized();
            }
            try
            {
                File.AppendAllText(_logFilePath, $"[{entry.Time}] [{entry.Category}] [{entry.Level}] {entry.Message}\n");
            }
            catch { }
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
