using System.IO;
using Microsoft.Data.Sqlite;

namespace AetherPlayer.Core;

public sealed record PlaybackRecord(string FilePath, string Title, long PositionMs, long DurationMs, DateTime UpdatedUtc);
public sealed record SceneBookmark(long Id, string FilePath, long TimeMs, string Label);
public sealed record FolderTrackPref(string AudioTrackName, string SubTrackName);

/// <summary>
/// SQLite-backed playback resume & watch history store (%LOCALAPPDATA%\AetherPlayer\history.db).
/// Automatically remembers the exact playback timestamp for every video/audio file.
/// </summary>
public sealed class ResumeDbService
{
    private readonly string _connStr;
    private readonly object _lock = new();
    private volatile bool _schemaReady;

    public string DataDir { get; }

    public ResumeDbService()
    {
        PlayerPaths.EnsureInitializedAndMigrated();
        DataDir = PlayerPaths.UserDataDir;
        Directory.CreateDirectory(DataDir);
        var dbPath = Path.Combine(DataDir, "history.db");
        _connStr = $"Data Source={dbPath};Cache=Shared";
        // Warm SQLite schema on a background thread so MainWindow paints immediately!
        _ = Task.Run(EnsureSchema);
    }

    private void EnsureSchema()
    {
        if (_schemaReady) return;
        try
        {
            lock (_lock)
            {
                if (_schemaReady) return;
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS playback_history (
                        file_path TEXT PRIMARY KEY,
                        title TEXT NOT NULL,
                        position_ms INTEGER NOT NULL DEFAULT 0,
                        duration_ms INTEGER NOT NULL DEFAULT 0,
                        updated_utc TEXT NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS folder_prefs (
                        folder_path TEXT PRIMARY KEY,
                        audio_name TEXT NOT NULL DEFAULT '',
                        sub_name TEXT NOT NULL DEFAULT ''
                    );
                    CREATE TABLE IF NOT EXISTS video_bookmarks (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        file_path TEXT NOT NULL,
                        time_ms INTEGER NOT NULL,
                        label TEXT NOT NULL,
                        created_utc TEXT NOT NULL
                    );
                    """;
                cmd.ExecuteNonQuery();
                // Safe schema migration: add play_count column for Smart Playlists if not present
                try
                {
                    using var alt = conn.CreateCommand();
                    alt.CommandText = "ALTER TABLE playback_history ADD COLUMN play_count INTEGER NOT NULL DEFAULT 1;";
                    alt.ExecuteNonQuery();
                }
                catch { }
                _schemaReady = true;
            }
        }
        catch (Exception ex) { PulseLogger.Error("SQLite", "EnsureSchema failed", ex); }
    }

    public long GetSavedPositionMs(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return 0;
        EnsureSchema();
        try
        {
            var norm = NormalizeKey(filePath);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT position_ms, duration_ms FROM playback_history WHERE file_path = $p LIMIT 1;";
                cmd.Parameters.AddWithValue("$p", norm);
                using var r = cmd.ExecuteReader();
                if (r.Read())
                {
                    long pos = r.GetInt64(0);
                    long dur = r.GetInt64(1);
                    // Only resume if between 5s and 95% of video
                    if (pos >= 5000 && (dur <= 0 || pos < dur * 0.95))
                        return pos;
                }
            }
        }
        catch { }
        return 0;
    }

    public void SavePosition(string filePath, string title, long positionMs, long durationMs)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureSchema();
        try
        {
            var norm = NormalizeKey(filePath);
            // Reset to 0 if finished (>95%)
            long storedPos = (durationMs > 0 && positionMs >= durationMs * 0.95) ? 0 : Math.Max(0, positionMs);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO playback_history (file_path, title, position_ms, duration_ms, updated_utc)
                    VALUES ($p, $t, $pos, $dur, $u)
                    ON CONFLICT(file_path) DO UPDATE SET
                        title = excluded.title,
                        position_ms = excluded.position_ms,
                        duration_ms = excluded.duration_ms,
                        updated_utc = excluded.updated_utc;
                    """;
                cmd.Parameters.AddWithValue("$p", norm);
                cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? Path.GetFileName(filePath) : title);
                cmd.Parameters.AddWithValue("$pos", storedPos);
                cmd.Parameters.AddWithValue("$dur", Math.Max(0, durationMs));
                cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public List<PlaybackRecord> GetRecent(int limit = 12)
    {
        var list = new List<PlaybackRecord>();
        EnsureSchema();
        try
        {
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT file_path, title, position_ms, duration_ms, updated_utc FROM playback_history ORDER BY updated_utc DESC LIMIT $lim;";
                cmd.Parameters.AddWithValue("$lim", Math.Max(limit * 4, 32));
                using var r = cmd.ExecuteReader();
                while (r.Read() && list.Count < limit)
                {
                    var fp = r.GetString(0);
                    if (File.Exists(fp))
                    {
                        DateTime.TryParse(r.GetString(4), out var dt);
                        list.Add(new PlaybackRecord(fp, r.GetString(1), r.GetInt64(2), r.GetInt64(3), dt));
                    }
                }
            }
        }
        catch { }
        return list;
    }

    public void SaveFolderTrackPref(string filePath, string? audioName, string? subName)
    {
        EnsureSchema();
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(dir)) return;
            var key = NormalizeKey(dir);
            var existing = GetFolderTrackPref(filePath);
            var a = audioName ?? existing?.AudioTrackName ?? "";
            var s = subName ?? existing?.SubTrackName ?? "";
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO folder_prefs (folder_path, audio_name, sub_name)
                    VALUES ($f, $a, $s)
                    ON CONFLICT(folder_path) DO UPDATE SET audio_name = excluded.audio_name, sub_name = excluded.sub_name;
                    """;
                cmd.Parameters.AddWithValue("$f", key);
                cmd.Parameters.AddWithValue("$a", a);
                cmd.Parameters.AddWithValue("$s", s);
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public FolderTrackPref? GetFolderTrackPref(string filePath)
    {
        EnsureSchema();
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(dir)) return null;
            var key = NormalizeKey(dir);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT audio_name, sub_name FROM folder_prefs WHERE folder_path = $f LIMIT 1;";
                cmd.Parameters.AddWithValue("$f", key);
                using var r = cmd.ExecuteReader();
                if (r.Read())
                    return new FolderTrackPref(r.GetString(0), r.GetString(1));
            }
        }
        catch { }
        return null;
    }

    public void AddBookmark(string filePath, long timeMs, string label)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureSchema();
        try
        {
            var key = NormalizeKey(filePath);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO video_bookmarks (file_path, time_ms, label, created_utc) VALUES ($f, $t, $l, $u);";
                cmd.Parameters.AddWithValue("$f", key);
                cmd.Parameters.AddWithValue("$t", Math.Max(0, timeMs));
                cmd.Parameters.AddWithValue("$l", string.IsNullOrWhiteSpace(label) ? "Sahne" : label);
                cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public List<SceneBookmark> GetBookmarks(string filePath)
    {
        var list = new List<SceneBookmark>();
        if (string.IsNullOrWhiteSpace(filePath)) return list;
        EnsureSchema();
        try
        {
            var key = NormalizeKey(filePath);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT id, file_path, time_ms, label FROM video_bookmarks WHERE file_path = $f ORDER BY time_ms ASC;";
                cmd.Parameters.AddWithValue("$f", key);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    list.Add(new SceneBookmark(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3)));
            }
        }
        catch { }
        return list;
    }

    public void DeleteBookmark(long id)
    {
        EnsureSchema();
        try
        {
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM video_bookmarks WHERE id = $id;";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public void IncrementPlayCount(string filePath, string title, long durationMs = 0)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureSchema();
        try
        {
            var norm = NormalizeKey(filePath);
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO playback_history (file_path, title, position_ms, duration_ms, updated_utc, play_count)
                    VALUES ($p, $t, 0, $dur, $u, 1)
                    ON CONFLICT(file_path) DO UPDATE SET
                        title = excluded.title,
                        updated_utc = excluded.updated_utc,
                        play_count = COALESCE(playback_history.play_count, 0) + 1;
                    """;
                cmd.Parameters.AddWithValue("$p", norm);
                cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? Path.GetFileName(filePath) : title);
                cmd.Parameters.AddWithValue("$dur", Math.Max(0, durationMs));
                cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public List<PlaylistEntry> GetSmartPlaylist(string kind, int limit = 40)
    {
        var list = new List<PlaylistEntry>();
        EnsureSchema();
        try
        {
            lock (_lock)
            {
                using var conn = new SqliteConnection(_connStr);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = kind switch
                {
                    "most_played" => "SELECT file_path, title, duration_ms FROM playback_history ORDER BY COALESCE(play_count,1) DESC, updated_utc DESC LIMIT $lim;",
                    "hires" => "SELECT file_path, title, duration_ms FROM playback_history WHERE LOWER(file_path) LIKE '%.flac' OR LOWER(file_path) LIKE '%.wav' OR LOWER(file_path) LIKE '%.opus' OR LOWER(file_path) LIKE '%.alac' ORDER BY updated_utc DESC LIMIT $lim;",
                    "short" => "SELECT file_path, title, duration_ms FROM playback_history WHERE duration_ms > 0 AND duration_ms <= 600000 ORDER BY updated_utc DESC LIMIT $lim;",
                    _ => "SELECT file_path, title, duration_ms FROM playback_history ORDER BY updated_utc DESC LIMIT $lim;"
                };
                cmd.Parameters.AddWithValue("$lim", Math.Max(limit * 3, 60));
                using var r = cmd.ExecuteReader();
                while (r.Read() && list.Count < limit)
                {
                    var fp = r.GetString(0);
                    if (!File.Exists(fp)) continue;
                    long durMs = r.GetInt64(2);
                    string durTxt = durMs > 0 ? TimeSpan.FromMilliseconds(durMs).ToString(durMs >= 3600000 ? @"h\:mm\:ss" : @"mm\:ss") : "";
                    list.Add(new PlaylistEntry { Source = fp, Title = r.GetString(1), IsStream = false, DurationText = durTxt });
                }
            }
        }
        catch { }
        return list;
    }

    private static string NormalizeKey(string path)
    {
        try { return Path.GetFullPath(path).ToLowerInvariant(); }
        catch { return path.Trim().ToLowerInvariant(); }
    }
}
