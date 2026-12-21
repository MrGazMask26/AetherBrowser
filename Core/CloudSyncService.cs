using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record CloudSyncResult(bool Ok, string Message, string? GistId = null);

/// <summary>
/// Zero-server End-to-End Encrypted (AES-256-GCM + PBKDF2-SHA256) Cross-Device Sync
/// backed by the user's own Private GitHub Gist.
/// Syncs Bookmarks, Reading List, Custom Themes, Custom Widgets, Workspaces, Containers,
/// Web Panels, and core preferences without exposing plaintext data to GitHub.
/// </summary>
public static class CloudSyncService
{
    private const string SyncFileName = "aether_sync_v1.enc.json";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"AetherBrowser-CloudSync/{WhatsNewPageGenerator.CurrentReleaseId}");
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    public static string ProtectToken(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return "";
        try
        {
            var bytes = Encoding.UTF8.GetBytes(rawToken.Trim());
            var enc = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return "dpapi:" + Convert.ToBase64String(enc);
        }
        catch { return ""; }
    }

    public static string UnprotectToken(string stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return "";
        try
        {
            if (stored.StartsWith("dpapi:", StringComparison.Ordinal))
            {
                var enc = Convert.FromBase64String(stored[6..]);
                var raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(raw);
            }
            return stored.Trim();
        }
        catch { return ""; }
    }

    private sealed class SyncEnvelope
    {
        public int Version { get; set; } = 1;
        public string Salt { get; set; } = "";
        public string Nonce { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string UpdatedUtc { get; set; } = "";
    }

    private sealed class SyncPayload
    {
        public string AppVersion { get; set; } = "";
        public string Theme { get; set; } = "midnight";
        public string CustomAccent { get; set; } = "";
        public string UiLanguage { get; set; } = "auto";
        public List<BookmarkItem> Bookmarks { get; set; } = [];
        public List<ReadingListItem> ReadingList { get; set; } = [];
        public List<ThemePreset> CustomThemes { get; set; } = [];
        public List<CustomWidgetItem> CustomWidgets { get; set; } = [];
        public List<WorkspaceDef> Workspaces { get; set; } = [];
        public List<ContainerDef> Containers { get; set; } = [];
        public List<WebPanelItem> WebPanels { get; set; } = [];
    }

    private static string EncryptPayload(SyncPayload payload, string passphrase)
    {
        var plainBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 120_000, HashAlgorithmName.SHA256, 32);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];

        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plainBytes, cipher, tag);

        var env = new SyncEnvelope
        {
            Version = 1,
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag),
            Ciphertext = Convert.ToBase64String(cipher),
            UpdatedUtc = DateTime.UtcNow.ToString("O")
        };
        return JsonSerializer.Serialize(env, new JsonSerializerOptions { WriteIndented = true });
    }

    private static SyncPayload? DecryptPayload(string envelopeJson, string passphrase)
    {
        var env = JsonSerializer.Deserialize<SyncEnvelope>(envelopeJson);
        if (env == null || string.IsNullOrEmpty(env.Salt) || string.IsNullOrEmpty(env.Ciphertext))
            return null;

        var salt = Convert.FromBase64String(env.Salt);
        var nonce = Convert.FromBase64String(env.Nonce);
        var tag = Convert.FromBase64String(env.Tag);
        var cipher = Convert.FromBase64String(env.Ciphertext);
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 120_000, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, 16))
            aes.Decrypt(nonce, cipher, tag, plain);

        return JsonSerializer.Deserialize<SyncPayload>(Encoding.UTF8.GetString(plain));
    }

    public static async Task<CloudSyncResult> PushAsync(string githubToken, string? existingGistId, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(githubToken))
            return new CloudSyncResult(false, "GitHub Personal Access Token (gist izinli) gerekli.");
        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < 4)
            return new CloudSyncResult(false, "Uçtan uca şifreleme (E2EE) parolası en az 4 karakter olmalı.");

        try
        {
            var d = App.Settings.Data;
            var payload = new SyncPayload
            {
                AppVersion = WhatsNewPageGenerator.CurrentReleaseId,
                Theme = d.Theme,
                CustomAccent = d.CustomAccent,
                UiLanguage = d.UiLanguage,
                Bookmarks = d.Bookmarks,
                ReadingList = d.ReadingList,
                CustomThemes = d.CustomThemes,
                CustomWidgets = d.CustomWidgets,
                Workspaces = d.Workspaces,
                Containers = d.Containers,
                WebPanels = d.WebPanels
            };
            var encryptedText = EncryptPayload(payload, passphrase);

            var bodyObj = new Dictionary<string, object>
            {
                ["description"] = "Aether Browser E2EE Cloud Sync (AES-256-GCM)",
                ["public"] = false,
                ["files"] = new Dictionary<string, object>
                {
                    [SyncFileName] = new Dictionary<string, string> { ["content"] = encryptedText }
                }
            };

            bool isUpdate = !string.IsNullOrWhiteSpace(existingGistId);
            var url = isUpdate
                ? $"https://api.github.com/gists/{Uri.EscapeDataString(existingGistId!.Trim())}"
                : "https://api.github.com/gists";
            using var req = new HttpRequestMessage(isUpdate ? HttpMethod.Patch : HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(bodyObj), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", githubToken.Trim());

            using var resp = await Http.SendAsync(req).ConfigureAwait(false);
            var respText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new CloudSyncResult(false, $"GitHub API hatası (HTTP {(int)resp.StatusCode}). Token 'gist' iznine sahip mi?");

            using var doc = JsonDocument.Parse(respText);
            var gistId = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : existingGistId;
            return new CloudSyncResult(true, $"✓ Şifreli yedek buluta gönderildi ({d.Bookmarks.Count} yer imi, {d.ReadingList.Count} okuma listesi, {d.CustomWidgets.Count} widget).", gistId);
        }
        catch (Exception ex)
        {
            return new CloudSyncResult(false, $"Bulut gönderim hatası: {ex.Message}");
        }
    }

    public static async Task<CloudSyncResult> PullAsync(string githubToken, string gistId, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(githubToken))
            return new CloudSyncResult(false, "GitHub Personal Access Token gerekli.");
        if (string.IsNullOrWhiteSpace(gistId))
            return new CloudSyncResult(false, "Gist ID gerekli.");
        if (string.IsNullOrWhiteSpace(passphrase))
            return new CloudSyncResult(false, "Şifre çözme parolası gerekli.");

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/gists/{Uri.EscapeDataString(gistId.Trim())}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", githubToken.Trim());

            using var resp = await Http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new CloudSyncResult(false, $"Gist indirilemedi (HTTP {(int)resp.StatusCode}).");

            var respText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(respText);
            if (!doc.RootElement.TryGetProperty("files", out var filesEl) ||
                !filesEl.TryGetProperty(SyncFileName, out var fileEl) ||
                !fileEl.TryGetProperty("content", out var contentEl))
            {
                return new CloudSyncResult(false, $"Bu Gist içinde '{SyncFileName}' bulunamadı.");
            }

            SyncPayload? payload;
            try
            {
                payload = DecryptPayload(contentEl.GetString() ?? "", passphrase);
            }
            catch (CryptographicException)
            {
                return new CloudSyncResult(false, "Şifre çözme başarısız — E2EE parolası yanlış!");
            }

            if (payload == null)
                return new CloudSyncResult(false, "Bulut verisi boş veya geçersiz.");

            var d = App.Settings.Data;
            if (!string.IsNullOrWhiteSpace(payload.Theme)) d.Theme = payload.Theme;
            d.CustomAccent = payload.CustomAccent ?? "";
            if (!string.IsNullOrWhiteSpace(payload.UiLanguage)) d.UiLanguage = payload.UiLanguage;
            if (payload.Bookmarks.Count > 0) d.Bookmarks = payload.Bookmarks;
            if (payload.ReadingList.Count > 0) d.ReadingList = payload.ReadingList;
            if (payload.CustomThemes.Count > 0) d.CustomThemes = payload.CustomThemes;
            if (payload.CustomWidgets.Count > 0) d.CustomWidgets = payload.CustomWidgets;
            if (payload.Workspaces.Count > 0) d.Workspaces = payload.Workspaces;
            if (payload.Containers.Count > 0) d.Containers = payload.Containers;
            if (payload.WebPanels.Count > 0) d.WebPanels = payload.WebPanels;
            d.CloudSyncLastUtc = DateTime.UtcNow.ToString("O");
            App.Settings.Save();

            return new CloudSyncResult(true, $"✓ Bulut verisi indirildi ve çözüldü ({d.Bookmarks.Count} yer imi, {d.ReadingList.Count} okuma listesi, {d.CustomWidgets.Count} widget).", gistId);
        }
        catch (Exception ex)
        {
            return new CloudSyncResult(false, $"Bulut indirme hatası: {ex.Message}");
        }
    }
}
