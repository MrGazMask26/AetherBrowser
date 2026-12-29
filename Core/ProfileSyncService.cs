using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public sealed class AetherSyncBundle
{
    public int FormatVersion { get; set; } = 1;
    public long UpdatedUnix { get; set; }
    public string UpdatedUtc { get; set; } = "";
    public string Theme { get; set; } = "";
    public string CustomAccent { get; set; } = "";
    public string UiLanguage { get; set; } = "";
    public string SearchEngine { get; set; } = "";
    public string NewTabStyle { get; set; } = "";
    public int NewTabCanvasFps { get; set; } = 60;
    public List<BookmarkItem> Bookmarks { get; set; } = [];
    public List<WorkspaceDef> Workspaces { get; set; } = [];
    public List<NamedSession> SavedSessions { get; set; } = [];
    public List<string> NeverSleepDomains { get; set; } = [];
    public Dictionary<string, string> CustomShortcuts { get; set; } = [];
    public Dictionary<string, string> CustomKeybindings { get; set; } = [];
    public List<KeywordEngineItem> KeywordSearchEngines { get; set; } = [];
    public List<ThemePreset> CustomThemes { get; set; } = [];
}

/// <summary>
/// AES-256-GCM encrypted folder synchronization (Aether Sync).
/// Syncs Bookmarks, Workspaces, Workspace Snapshots, Shortcuts, Themes, and Core Preferences
/// into a user-selected cloud-synced folder (OneDrive, Google Drive, Dropbox, or local network share)
/// via a single authenticated encrypted archive (aether_sync_v1.enc).
/// </summary>
public static class ProfileSyncService
{
    public const string SyncFileName = "aether_sync_v1.enc";
    private const string MagicPrefix = "AETHER_SYNC_V1:";
    private const string DefaultSyncSecret = "AetherBrowser::FolderSync::AES256GCM::v1";
    private const int Pbkdf2Iterations = 120_000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private static byte[] DeriveKey(string? passphrase, byte[] salt)
    {
        var secret = string.IsNullOrWhiteSpace(passphrase) ? DefaultSyncSecret : passphrase.Trim();
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(secret),
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            32);
    }

    public static string EncryptBundle(AetherSyncBundle bundle, string? passphrase = null)
    {
        var json = JsonSerializer.Serialize(bundle, JsonOpts);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = DeriveKey(passphrase, salt);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];

        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plainBytes, cipher, tag);

        // Layout: [16 salt][12 nonce][16 tag][N cipher]
        var blob = new byte[16 + 12 + 16 + cipher.Length];
        Buffer.BlockCopy(salt, 0, blob, 0, 16);
        Buffer.BlockCopy(nonce, 0, blob, 16, 12);
        Buffer.BlockCopy(tag, 0, blob, 28, 16);
        Buffer.BlockCopy(cipher, 0, blob, 44, cipher.Length);
        return MagicPrefix + Convert.ToBase64String(blob);
    }

    public static AetherSyncBundle? DecryptBundle(string stored, string? passphrase = null)
    {
        if (string.IsNullOrWhiteSpace(stored) || !stored.StartsWith(MagicPrefix, StringComparison.Ordinal))
            return null;

        try
        {
            var blob = Convert.FromBase64String(stored[MagicPrefix.Length..].Trim());
            if (blob.Length < 45) return null;
            var salt = blob.AsSpan(0, 16).ToArray();
            var nonce = blob.AsSpan(16, 12);
            var tag = blob.AsSpan(28, 16);
            var cipher = blob.AsSpan(44);
            var key = DeriveKey(passphrase, salt);
            var plain = new byte[cipher.Length];

            using (var aes = new AesGcm(key, 16))
                aes.Decrypt(nonce, cipher, tag, plain);

            var json = Encoding.UTF8.GetString(plain);
            return JsonSerializer.Deserialize<AetherSyncBundle>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static string GetStoredPassphrase(SettingsData d)
    {
        if (string.IsNullOrWhiteSpace(d.SyncPassphraseProtected)) return "";
        return LocalDataCrypto.DecryptField(d.SyncPassphraseProtected);
    }

    public static void SetStoredPassphrase(SettingsData d, string? plainPassphrase)
    {
        d.SyncPassphraseProtected = string.IsNullOrWhiteSpace(plainPassphrase)
            ? ""
            : LocalDataCrypto.EncryptField(plainPassphrase.Trim());
    }

    public static AetherSyncBundle BuildBundle(SettingsData d)
    {
        var now = DateTimeOffset.UtcNow;
        return new AetherSyncBundle
        {
            FormatVersion = 1,
            UpdatedUnix = now.ToUnixTimeSeconds(),
            UpdatedUtc = now.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"),
            Theme = d.Theme,
            CustomAccent = d.CustomAccent,
            UiLanguage = d.UiLanguage,
            SearchEngine = d.SearchEngine,
            NewTabStyle = d.NewTabStyle,
            NewTabCanvasFps = d.NewTabCanvasFps,
            Bookmarks = d.Bookmarks.Select(b => new BookmarkItem { Title = b.Title, Url = b.Url }).ToList(),
            Workspaces = d.Workspaces.Select(w => new WorkspaceDef { Id = w.Id, Name = w.Name, Icon = w.Icon, Color = w.Color }).ToList(),
            SavedSessions = d.SavedSessions.ToList(),
            NeverSleepDomains = d.NeverSleepDomains.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            CustomShortcuts = new Dictionary<string, string>(d.CustomShortcuts, StringComparer.OrdinalIgnoreCase),
            CustomKeybindings = new Dictionary<string, string>(d.CustomKeybindings, StringComparer.OrdinalIgnoreCase),
            KeywordSearchEngines = d.KeywordSearchEngines.ToList(),
            CustomThemes = d.CustomThemes.ToList()
        };
    }

    public static (bool Ok, string Message) ExportToFolder(SettingsService settings, string? folderOverride = null, string? passphraseOverride = null)
    {
        try
        {
            var d = settings.Data;
            var folder = string.IsNullOrWhiteSpace(folderOverride) ? d.SyncFolderPath : folderOverride.Trim();
            if (string.IsNullOrWhiteSpace(folder))
                return (false, "Önce bir senkronizasyon klasörü seçin.");

            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, SyncFileName);
            var pass = passphraseOverride ?? GetStoredPassphrase(d);
            var bundle = BuildBundle(d);
            var enc = EncryptBundle(bundle, pass);

            if (File.Exists(target))
            {
                try { File.Copy(target, target + ".bak", overwrite: true); } catch { }
            }

            var tmp = target + ".tmp";
            File.WriteAllText(tmp, enc, Encoding.UTF8);
            File.Move(tmp, target, overwrite: true);

            d.FolderSyncLastUtc = bundle.UpdatedUtc;
            settings.Save();
            return (true, $"Şifreli senkron dosyası kaydedildi ({bundle.Bookmarks.Count} yer imi, {bundle.Workspaces.Count} alan, {bundle.SavedSessions.Count} anlık görüntü).");
        }
        catch (Exception ex)
        {
            return (false, $"Senkronizasyon yazma hatası: {ex.Message}");
        }
    }

    public static (bool Ok, string Message, bool AppliedChanges) ImportFromFolder(SettingsService settings, string? folderOverride = null, string? passphraseOverride = null, bool applyPrefs = true)
    {
        try
        {
            var d = settings.Data;
            var folder = string.IsNullOrWhiteSpace(folderOverride) ? d.SyncFolderPath : folderOverride.Trim();
            if (string.IsNullOrWhiteSpace(folder))
                return (false, "Önce bir senkronizasyon klasörü seçin.", false);

            var target = Path.Combine(folder, SyncFileName);
            if (!File.Exists(target))
                return (false, "Seçili klasörde henüz şifreli senkron dosyası (aether_sync_v1.enc) bulunamadı.", false);

            var raw = File.ReadAllText(target, Encoding.UTF8);
            var pass = passphraseOverride ?? GetStoredPassphrase(d);
            var bundle = DecryptBundle(raw, pass);
            if (bundle == null)
                return (false, "Şifre çözülemedi — senkronizasyon parolasını kontrol edin veya dosya bozuk.", false);

            bool changed = false;

            // Merge Bookmarks (deduplicate by URL)
            var existingUrls = new HashSet<string>(d.Bookmarks.Select(b => b.Url), StringComparer.OrdinalIgnoreCase);
            foreach (var bm in bundle.Bookmarks)
            {
                if (!string.IsNullOrWhiteSpace(bm.Url) && existingUrls.Add(bm.Url))
                {
                    d.Bookmarks.Add(new BookmarkItem { Title = bm.Title, Url = bm.Url });
                    changed = true;
                }
            }

            // Merge Workspaces (deduplicate by Id)
            var existingWs = new HashSet<string>(d.Workspaces.Select(w => w.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var ws in bundle.Workspaces)
            {
                if (!string.IsNullOrWhiteSpace(ws.Id) && existingWs.Add(ws.Id))
                {
                    d.Workspaces.Add(ws);
                    changed = true;
                }
            }

            // Merge Workspace Snapshots (deduplicate by Id or Name+CreatedAt)
            var existingSnaps = new HashSet<string>(
                d.SavedSessions.Select(s => $"{s.Name}|{s.CreatedAt}"),
                StringComparer.OrdinalIgnoreCase);
            foreach (var snap in bundle.SavedSessions)
            {
                if (existingSnaps.Add($"{snap.Name}|{snap.CreatedAt}"))
                {
                    d.SavedSessions.Add(snap);
                    changed = true;
                }
            }

            // Merge NeverSleepDomains
            var existingNever = new HashSet<string>(d.NeverSleepDomains, StringComparer.OrdinalIgnoreCase);
            foreach (var dom in bundle.NeverSleepDomains)
            {
                if (!string.IsNullOrWhiteSpace(dom) && existingNever.Add(dom))
                {
                    d.NeverSleepDomains.Add(dom);
                    changed = true;
                }
            }

            // Merge CustomShortcuts & CustomKeybindings
            foreach (var kv in bundle.CustomShortcuts)
            {
                if (!d.CustomShortcuts.ContainsKey(kv.Key))
                {
                    d.CustomShortcuts[kv.Key] = kv.Value;
                    changed = true;
                }
            }
            foreach (var kv in bundle.CustomKeybindings)
            {
                if (!d.CustomKeybindings.ContainsKey(kv.Key))
                {
                    d.CustomKeybindings[kv.Key] = kv.Value;
                    changed = true;
                }
            }

            // Merge CustomThemes
            var existingThemes = new HashSet<string>(d.CustomThemes.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var th in bundle.CustomThemes)
            {
                if (!string.IsNullOrWhiteSpace(th.Name) && existingThemes.Add(th.Name))
                {
                    d.CustomThemes.Add(th);
                    changed = true;
                }
            }

            // Merge KeywordSearchEngines (deduplicated by Keyword, case-insensitive)
            if (bundle.KeywordSearchEngines != null)
            {
                d.KeywordSearchEngines ??= [];
                var existingKw = new HashSet<string>(d.KeywordSearchEngines.Select(k => k.Keyword ?? ""), StringComparer.OrdinalIgnoreCase);
                foreach (var kw in bundle.KeywordSearchEngines)
                {
                    if (!string.IsNullOrWhiteSpace(kw.Keyword) && existingKw.Add(kw.Keyword))
                    {
                        d.KeywordSearchEngines.Add(kw);
                        changed = true;
                    }
                }
            }

            if (applyPrefs)
            {
                if (!string.IsNullOrWhiteSpace(bundle.UiLanguage) && d.UiLanguage != bundle.UiLanguage) { d.UiLanguage = bundle.UiLanguage; changed = true; }
                if (!string.IsNullOrWhiteSpace(bundle.Theme) && d.Theme != bundle.Theme) { d.Theme = bundle.Theme; changed = true; }
                if (d.CustomAccent != bundle.CustomAccent) { d.CustomAccent = bundle.CustomAccent; changed = true; }
                if (!string.IsNullOrWhiteSpace(bundle.SearchEngine) && d.SearchEngine != bundle.SearchEngine) { d.SearchEngine = bundle.SearchEngine; changed = true; }
                if (!string.IsNullOrWhiteSpace(bundle.NewTabStyle) && d.NewTabStyle != bundle.NewTabStyle) { d.NewTabStyle = bundle.NewTabStyle; changed = true; }
                if (bundle.NewTabCanvasFps >= 0 && d.NewTabCanvasFps != bundle.NewTabCanvasFps) { d.NewTabCanvasFps = bundle.NewTabCanvasFps; changed = true; }
            }

            d.FolderSyncLastUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'");
            settings.Save();
            return (true, $"Senkron klasöründen başarıyla birleştirildi ({bundle.Bookmarks.Count} yer imi, {bundle.SavedSessions.Count} anlık görüntü).", changed);
        }
        catch (Exception ex)
        {
            return (false, $"Senkronizasyon okuma hatası: {ex.Message}", false);
        }
    }

    public static (bool Ok, string Message, bool NeedsUiRefresh) SyncBidirectional(SettingsService settings, bool isShutdown = false)
    {
        var d = settings.Data;
        if (string.IsNullOrWhiteSpace(d.SyncFolderPath) || !Directory.Exists(d.SyncFolderPath))
            return (false, "Senkron klasörü ayarlı değil veya erişilemiyor.", false);

        if (isShutdown)
        {
            var exp = ExportToFolder(settings);
            return (exp.Ok, exp.Message, false);
        }

        bool needsUi = false;
        var target = Path.Combine(d.SyncFolderPath, SyncFileName);
        if (File.Exists(target))
        {
            var imp = ImportFromFolder(settings, applyPrefs: true);
            if (!imp.Ok) return (false, imp.Message, false);
            needsUi = imp.AppliedChanges;
        }

        var expRes = ExportToFolder(settings);
        return (expRes.Ok, expRes.Ok ? $"Çift yönlü şifreli senkron tamamlandı ({d.FolderSyncLastUtc})." : expRes.Message, needsUi);
    }
}
