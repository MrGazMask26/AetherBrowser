using Microsoft.Data.Sqlite;

namespace AetherV2.Core;

public record HistoryEntry(long Id, string Url, string Title, string Domain, DateTime VisitedAt);

public class HistoryService
{
    private readonly string _connString;
    private readonly object _lock = new();

    public HistoryService(string dbPath)
    {
        _connString = $"Data Source={dbPath}";
        InitDb();
    }

    private void InitDb()
    {
        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                PRAGMA temp_store=MEMORY;
                PRAGMA cache_size=-4000;
                CREATE TABLE IF NOT EXISTS visits (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    url TEXT NOT NULL,
                    title TEXT NOT NULL,
                    domain TEXT NOT NULL,
                    visited_at REAL NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_visits_time ON visits(visited_at DESC);
                CREATE INDEX IF NOT EXISTS idx_visits_domain ON visits(domain);
                CREATE INDEX IF NOT EXISTS idx_visits_url ON visits(url);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    private static bool IsTrackable(string url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private static string ExtractDomain(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u))
        {
            var host = u.Host.ToLowerInvariant();
            return host.StartsWith("www.") ? host[4..] : host;
        }
        return url;
    }

    public void RecordVisit(string url, string title)
    {
        if (!IsTrackable(url)) return;
        var domain = ExtractDomain(url);
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? domain : title.Trim();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var check = conn.CreateCommand();
            check.CommandText = "SELECT id, url, visited_at FROM visits ORDER BY visited_at DESC LIMIT 1";
            using var rdr = check.ExecuteReader();
            if (rdr.Read() && rdr.GetString(1) == url && (now - rdr.GetDouble(2)) < 15)
            {
                var id = rdr.GetInt64(0);
                rdr.Close();
                using var upd = conn.CreateCommand();
                upd.CommandText = "UPDATE visits SET title = $t, visited_at = $ts WHERE id = $id";
                upd.Parameters.AddWithValue("$t", cleanTitle);
                upd.Parameters.AddWithValue("$ts", (double)now);
                upd.Parameters.AddWithValue("$id", id);
                upd.ExecuteNonQuery();
                return;
            }
            rdr.Close();
            using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO visits (url, title, domain, visited_at) VALUES ($u, $t, $d, $ts)";
            ins.Parameters.AddWithValue("$u", url);
            ins.Parameters.AddWithValue("$t", cleanTitle);
            ins.Parameters.AddWithValue("$d", domain);
            ins.Parameters.AddWithValue("$ts", (double)now);
            ins.ExecuteNonQuery();
        }
    }

    public void UpdateTitle(string url, string title)
    {
        if (!IsTrackable(url) || string.IsNullOrWhiteSpace(title)) return;
        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE visits SET title = $t
                WHERE id = (SELECT id FROM visits WHERE url = $u ORDER BY visited_at DESC LIMIT 1)
                """;
            cmd.Parameters.AddWithValue("$t", title.Trim());
            cmd.Parameters.AddWithValue("$u", url);
            cmd.ExecuteNonQuery();
        }
    }

    public List<HistoryEntry> Search(string query = "", string dateFilter = "all", int limit = 400)
    {
        var clauses = new List<string>();
        var list = new List<HistoryEntry>();
        var todayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();

        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();

            if (dateFilter == "today")
            {
                clauses.Add("visited_at >= $d1");
                cmd.Parameters.AddWithValue("$d1", (double)todayStart);
            }
            else if (dateFilter == "yesterday")
            {
                clauses.Add("visited_at >= $d1 AND visited_at < $d2");
                cmd.Parameters.AddWithValue("$d1", (double)(todayStart - 86400));
                cmd.Parameters.AddWithValue("$d2", (double)todayStart);
            }
            else if (dateFilter == "week")
            {
                clauses.Add("visited_at >= $d1");
                cmd.Parameters.AddWithValue("$d1", (double)(todayStart - 7 * 86400));
            }
            else if (dateFilter == "month")
            {
                clauses.Add("visited_at >= $d1");
                cmd.Parameters.AddWithValue("$d1", (double)(todayStart - 30 * 86400));
            }

            var tokens = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                var p = $"$q{i}";
                clauses.Add($"(LOWER(title) LIKE {p} OR LOWER(url) LIKE {p} OR LOWER(domain) LIKE {p})");
                cmd.Parameters.AddWithValue(p, $"%{tokens[i].ToLowerInvariant()}%");
            }

            var where = clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : "";
            cmd.CommandText = $"SELECT id, url, title, domain, visited_at FROM visits {where} ORDER BY visited_at DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);

            using var rdr = cmd.ExecuteReader();
            while (rdr.Read())
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds((long)rdr.GetDouble(4)).LocalDateTime;
                list.Add(new HistoryEntry(rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2), rdr.GetString(3), dt));
            }
        }
        return list;
    }

    public void DeleteEntry(long id)
    {
        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM visits WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteDomain(string domain)
    {
        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM visits WHERE LOWER(domain) = $d";
            cmd.Parameters.AddWithValue("$d", domain.ToLowerInvariant());
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearRange(string rangeKey)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var todayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();
        lock (_lock)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            if (rangeKey == "all") cmd.CommandText = "DELETE FROM visits";
            else if (rangeKey is "hour" or "1h") { cmd.CommandText = "DELETE FROM visits WHERE visited_at >= $t"; cmd.Parameters.AddWithValue("$t", (double)(now - 3600)); }
            else if (rangeKey == "today") { cmd.CommandText = "DELETE FROM visits WHERE visited_at >= $t"; cmd.Parameters.AddWithValue("$t", (double)todayStart); }
            else if (rangeKey == "24h") { cmd.CommandText = "DELETE FROM visits WHERE visited_at >= $t"; cmd.Parameters.AddWithValue("$t", (double)(now - 86400)); }
            else if (rangeKey is "week" or "7d") { cmd.CommandText = "DELETE FROM visits WHERE visited_at >= $t"; cmd.Parameters.AddWithValue("$t", (double)(now - 7 * 86400)); }
            else if (rangeKey is "month" or "30d") { cmd.CommandText = "DELETE FROM visits WHERE visited_at >= $t"; cmd.Parameters.AddWithValue("$t", (double)(now - 30 * 86400)); }
            if (!string.IsNullOrEmpty(cmd.CommandText)) cmd.ExecuteNonQuery();
        }
    }
}
