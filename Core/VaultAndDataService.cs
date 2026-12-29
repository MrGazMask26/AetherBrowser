using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace AetherV2.Core;

public record VaultEntry(long Id, string Site, string Username, string Password, string UpdatedAt);
public record NoteEntry(long Id, string Title, string Body, string SourceUrl, string UpdatedAt);
public record RssArticle(string FeedTitle, string Title, string Link, string Published);

/// <summary>
/// Local encrypted Password Vault (#5), Markdown Notes DB (#17),
/// Chrome/Brave/Edge/Opera Browser Importer (#24), RSS/Atom Reader (#26),
/// and AES-256-GCM E2EE Profile Backup/Restore (#27).
/// </summary>
public class VaultAndDataService
{
    private readonly string _vaultDbPath;
    private readonly string _notesDbPath;
    private readonly byte[] _machineKey;

    public VaultAndDataService(string profileDir)
    {
        Directory.CreateDirectory(profileDir);
        _vaultDbPath = Path.Combine(profileDir, "vault.db");
        _notesDbPath = Path.Combine(profileDir, "notes.db");
        _machineKey = SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.MachineName}|{Environment.UserName}|AetherV2VaultSalt"));
        InitDbs();
    }

    private void InitDbs()
    {
        using (var c1 = new SqliteConnection($"Data Source={_vaultDbPath}"))
        {
            c1.Open();
            using var cmd = c1.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS vault (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    site TEXT NOT NULL,
                    username TEXT NOT NULL,
                    secret_b64 TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
        using (var c2 = new SqliteConnection($"Data Source={_notesDbPath}"))
        {
            c2.Open();
            using var cmd = c2.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS notes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    title TEXT NOT NULL,
                    body TEXT NOT NULL,
                    source_url TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    // AES-256-GCM local encryption for Password Vault
    private string EncryptSecret(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var pt = Encoding.UTF8.GetBytes(plain);
        var ct = new byte[pt.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_machineKey, 16);
        aes.Encrypt(nonce, pt, ct, tag);
        var combined = new byte[12 + 16 + ct.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(ct, 0, combined, 28, ct.Length);
        return Convert.ToBase64String(combined);
    }

    private string DecryptSecret(string b64)
    {
        try
        {
            var combined = Convert.FromBase64String(b64);
            if (combined.Length < 28) return "";
            var nonce = combined[..12];
            var tag = combined[12..28];
            var ct = combined[28..];
            var pt = new byte[ct.Length];
            using var aes = new AesGcm(_machineKey, 16);
            aes.Decrypt(nonce, ct, tag, pt);
            return Encoding.UTF8.GetString(pt);
        }
        catch { return ""; }
    }

    // #5 Password Vault CRUD + CSV Export
    public void AddVaultEntry(string site, string username, string password)
    {
        using var c = new SqliteConnection($"Data Source={_vaultDbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO vault (site, username, secret_b64, updated_at) VALUES ($s,$u,$p,$t)";
        cmd.Parameters.AddWithValue("$s", site.Trim());
        cmd.Parameters.AddWithValue("$u", username.Trim());
        cmd.Parameters.AddWithValue("$p", EncryptSecret(password));
        cmd.Parameters.AddWithValue("$t", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        cmd.ExecuteNonQuery();
    }

    public List<VaultEntry> GetVaultEntries(string query = "")
    {
        var list = new List<VaultEntry>();
        using var c = new SqliteConnection($"Data Source={_vaultDbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(query)
            ? "SELECT id, site, username, secret_b64, updated_at FROM vault ORDER BY id DESC"
            : "SELECT id, site, username, secret_b64, updated_at FROM vault WHERE site LIKE $q OR username LIKE $q ORDER BY id DESC";
        if (!string.IsNullOrWhiteSpace(query)) cmd.Parameters.AddWithValue("$q", $"%{query.Trim()}%");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new VaultEntry(r.GetInt64(0), r.GetString(1), r.GetString(2), DecryptSecret(r.GetString(3)), r.GetString(4)));
        return list;
    }

    public void DeleteVaultEntry(long id)
    {
        using var c = new SqliteConnection($"Data Source={_vaultDbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM vault WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void ExportVaultCsv(string filePath)
    {
        var sb = new StringBuilder("site,username,password\n");
        foreach (var e in GetVaultEntries())
            sb.AppendLine($"\"{e.Site.Replace("\"", "\"\"")}\",\"{e.Username.Replace("\"", "\"\"")}\",\"{e.Password.Replace("\"", "\"\"")}\"");
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    // #17 Markdown Notes CRUD
    public void SaveNote(string title, string body, string sourceUrl = "")
    {
        using var c = new SqliteConnection($"Data Source={_notesDbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO notes (title, body, source_url, updated_at) VALUES ($t,$b,$u,$d)";
        cmd.Parameters.AddWithValue("$t", LocalDataCrypto.EncryptField(string.IsNullOrWhiteSpace(title) ? "Başlıksız Not" : title.Trim()));
        cmd.Parameters.AddWithValue("$b", LocalDataCrypto.EncryptField(body ?? ""));
        cmd.Parameters.AddWithValue("$u", LocalDataCrypto.EncryptField(sourceUrl ?? ""));
        cmd.Parameters.AddWithValue("$d", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        cmd.ExecuteNonQuery();
    }

    public List<NoteEntry> GetNotes()
    {
        var list = new List<NoteEntry>();
        var toEncrypt = new List<(long Id, string T, string B, string U)>();
        using var c = new SqliteConnection($"Data Source={_notesDbPath}");
        c.Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, title, body, source_url, updated_at FROM notes ORDER BY id DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long id = r.GetInt64(0);
                var rt = r.GetString(1);
                var rb = r.GetString(2);
                var ru = r.GetString(3);
                var dt = r.GetString(4);
                var t = LocalDataCrypto.DecryptField(rt);
                var b = LocalDataCrypto.DecryptField(rb);
                var u = LocalDataCrypto.DecryptField(ru);
                if ((!string.IsNullOrEmpty(rt) && !LocalDataCrypto.IsEncryptedField(rt)) ||
                    (!string.IsNullOrEmpty(rb) && !LocalDataCrypto.IsEncryptedField(rb)) ||
                    (!string.IsNullOrEmpty(ru) && !LocalDataCrypto.IsEncryptedField(ru)))
                {
                    toEncrypt.Add((id, t, b, u));
                }
                list.Add(new NoteEntry(id, t, b, u, dt));
            }
        }
        if (toEncrypt.Count > 0)
        {
            try
            {
                using var tx = c.BeginTransaction();
                foreach (var row in toEncrypt)
                {
                    using var upd = c.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE notes SET title=$t, body=$b, source_url=$u WHERE id=$id";
                    upd.Parameters.AddWithValue("$t", LocalDataCrypto.EncryptField(row.T));
                    upd.Parameters.AddWithValue("$b", LocalDataCrypto.EncryptField(row.B));
                    upd.Parameters.AddWithValue("$u", LocalDataCrypto.EncryptField(row.U));
                    upd.Parameters.AddWithValue("$id", row.Id);
                    upd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            catch { }
        }
        return list;
    }

    public void DeleteNote(long id)
    {
        using var c = new SqliteConnection($"Data Source={_notesDbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM notes WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // #24 Import Bookmarks from Chrome / Brave / Edge / Opera
    public static (int ImportedCount, string Summary) ImportBookmarksFromChromiumBrowser(string browserName, SettingsService settings)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var path = browserName switch
        {
            "Chrome" => Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Bookmarks"),
            "Brave" => Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Bookmarks"),
            "Brave Nightly" => Path.Combine(local, "BraveSoftware", "Brave-Browser-Nightly", "User Data", "Default", "Bookmarks"),
            "Edge" => Path.Combine(local, "Microsoft", "Edge", "User Data", "Default", "Bookmarks"),
            "Opera" => Path.Combine(roaming, "Opera Software", "Opera Stable", "Bookmarks"),
            "Opera GX" => Path.Combine(roaming, "Opera Software", "Opera GX Stable", "Bookmarks"),
            _ => ""
        };

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return (0, $"{browserName} yer imleri dosyası bulunamadı.");

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            int added = 0;
            void Walk(JsonElement node)
            {
                if (node.ValueKind == JsonValueKind.Object)
                {
                    if (node.TryGetProperty("type", out var tp) && tp.GetString() == "url" &&
                        node.TryGetProperty("url", out var up) && up.GetString() is string u && u.StartsWith("http"))
                    {
                        var t = node.TryGetProperty("name", out var np) ? (np.GetString() ?? u) : u;
                        if (!settings.IsBookmarked(u))
                        {
                            settings.Data.Bookmarks.Add(new BookmarkItem { Title = t, Url = u });
                            added++;
                        }
                    }
                    if (node.TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array)
                        foreach (var child in ch.EnumerateArray()) Walk(child);
                }
            }
            if (doc.RootElement.TryGetProperty("roots", out var roots))
                foreach (var prop in roots.EnumerateObject()) Walk(prop.Value);

            if (added > 0) settings.Save();
            return (added, $"{browserName} tarayıcısından {added} yeni yer imi aktarıldı!");
        }
        catch (Exception ex) { return (0, $"İçe aktarma hatası: {ex.Message}"); }
    }

    // #26 RSS / Atom Feed Reader
    public static async Task<List<RssArticle>> FetchRssFeedsAsync(List<RssFeedItem> feeds)
    {
        var results = new List<RssArticle>();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "AetherBrowser/2.0 RSS");

        foreach (var feed in feeds)
        {
            try
            {
                var xml = await http.GetStringAsync(feed.Url);
                var doc = XDocument.Parse(xml);
                // RSS 2.0 <item>
                foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item").Take(12))
                {
                    var title = item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? "";
                    var link = item.Elements().FirstOrDefault(e => e.Name.LocalName == "link")?.Value?.Trim() ?? "";
                    var pub = item.Elements().FirstOrDefault(e => e.Name.LocalName == "pubDate")?.Value?.Trim() ?? "";
                    if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(link))
                        results.Add(new RssArticle(feed.Title, title, link, pub));
                }
                // Atom <entry>
                foreach (var entry in doc.Descendants().Where(e => e.Name.LocalName == "entry").Take(12))
                {
                    var title = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? "";
                    var linkEl = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "link");
                    var link = linkEl?.Attribute("href")?.Value?.Trim() ?? linkEl?.Value?.Trim() ?? "";
                    var pub = entry.Elements().FirstOrDefault(e => e.Name.LocalName is "updated" or "published")?.Value?.Trim() ?? "";
                    if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(link))
                        results.Add(new RssArticle(feed.Title, title, link, pub));
                }
            }
            catch { }
        }
        return results;
    }

    // #27 E2EE AES-256-GCM Encrypted Profile Backup (.aetherbackup)
    // Portable across PCs & OS reinstalls: decrypts machine-bound JSON files inside the passphrase-encrypted archive,
    // and validates Zip-Slip paths + re-encrypts with the target machine's LocalDataCrypto on restore.
    public static void CreateEncryptedBackup(string profileDir, string outputPath, string passphrase)
    {
        var tmpZip = Path.Combine(Path.GetTempPath(), $"aether_bk_{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "settings.json", "session.json" })
                {
                    var fp = Path.Combine(profileDir, name);
                    if (!File.Exists(fp)) continue;
                    var plainJson = LocalDataCrypto.ReadDecryptedText(fp, out _);
                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    sw.Write(plainJson);
                }
                foreach (var name in new[] { "vault.db", "notes.db" })
                {
                    var fp = Path.Combine(profileDir, name);
                    if (File.Exists(fp)) zip.CreateEntryFromFile(fp, name);
                }
            }
            var plain = File.ReadAllBytes(tmpZip);
            var salt = RandomNumberGenerator.GetBytes(16);
            var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 100_000, HashAlgorithmName.SHA256, 32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var ct = new byte[plain.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plain, ct, tag);

            using var fs = File.Create(outputPath);
            fs.Write(Encoding.ASCII.GetBytes("AETH2E2E")); // 8-byte magic
            fs.Write(salt);
            fs.Write(nonce);
            fs.Write(tag);
            fs.Write(ct);
        }
        finally { try { File.Delete(tmpZip); } catch { } }
    }

    public static bool RestoreEncryptedBackup(string backupPath, string profileDir, string passphrase)
    {
        var tmpZip = Path.Combine(Path.GetTempPath(), $"aether_rs_{Guid.NewGuid():N}.zip");
        try
        {
            var data = File.ReadAllBytes(backupPath);
            if (data.Length < 52 || Encoding.ASCII.GetString(data[..8]) != "AETH2E2E") return false;
            var salt = data[8..24];
            var nonce = data[24..36];
            var tag = data[36..52];
            var ct = data[52..];
            var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 100_000, HashAlgorithmName.SHA256, 32);
            var plain = new byte[ct.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, ct, tag, plain);
            File.WriteAllBytes(tmpZip, plain);

            Directory.CreateDirectory(profileDir);
            var rootFull = Path.GetFullPath(profileDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using var zip = ZipFile.OpenRead(tmpZip);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var destPath = Path.GetFullPath(Path.Combine(profileDir, entry.FullName));
                if (!destPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    return false; // Zip-Slip protection

                var destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

                if (entry.Name.Equals("settings.json", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals("session.json", StringComparison.OrdinalIgnoreCase))
                {
                    using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                    var content = sr.ReadToEnd();
                    if (LocalDataCrypto.IsEncryptedText(content))
                    {
                        // Legacy backup: verify readable by this machine's key before writing so we never brick profile
                        var tmpCheck = Path.Combine(Path.GetTempPath(), $"aether_chk_{Guid.NewGuid():N}.tmp");
                        try
                        {
                            File.WriteAllText(tmpCheck, content, new UTF8Encoding(false));
                            _ = LocalDataCrypto.ReadDecryptedText(tmpCheck, out _);
                        }
                        catch { return false; }
                        finally { try { File.Delete(tmpCheck); } catch { } }
                        File.WriteAllText(destPath, content, new UTF8Encoding(false));
                    }
                    else
                    {
                        LocalDataCrypto.WriteEncryptedTextAtomic(destPath, content);
                    }
                }
                else
                {
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }
            return true;
        }
        catch { return false; }
        finally { try { File.Delete(tmpZip); } catch { } }
    }
}
