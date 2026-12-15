using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

/// <summary>
/// Local cryptographic helper for Browser Lock PIN (salted SHA-256 hash)
/// and SMTP App Password (AES-256 machine+user key) so no secrets sit in plaintext in settings.json.
/// </summary>
public static class LockSecurityCrypto
{
    private const string PinPrefix = "sha256:";
    private const string EncPrefix = "aes256:";

    public static string HashPin(string plainPin)
    {
        if (string.IsNullOrWhiteSpace(plainPin)) return "";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"AetherLockV2|{Environment.UserName}|{plainPin.Trim()}"));
        return PinPrefix + Convert.ToBase64String(bytes);
    }

    public static bool VerifyPin(string inputPin, string storedPin)
    {
        if (string.IsNullOrWhiteSpace(storedPin)) return false;
        var clean = inputPin.Trim();
        if (storedPin.StartsWith(PinPrefix, StringComparison.Ordinal))
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(HashPin(clean)),
                Encoding.UTF8.GetBytes(storedPin));
        // Transparent backward-compatibility for legacy plaintext PINs
        return string.Equals(clean, storedPin, StringComparison.Ordinal);
    }

    public static string ProtectSecret(string plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return "";
        if (plain.StartsWith(EncPrefix, StringComparison.Ordinal)) return plain;
        using var aes = Aes.Create();
        aes.Key = DeriveLocalKey();
        aes.GenerateIV();
        using var enc = aes.CreateEncryptor();
        var pt = Encoding.UTF8.GetBytes(plain);
        var ct = enc.TransformFinalBlock(pt, 0, pt.Length);
        var combined = new byte[aes.IV.Length + ct.Length];
        Buffer.BlockCopy(aes.IV, 0, combined, 0, aes.IV.Length);
        Buffer.BlockCopy(ct, 0, combined, aes.IV.Length, ct.Length);
        return EncPrefix + Convert.ToBase64String(combined);
    }

    public static string UnprotectSecret(string stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return "";
        if (!stored.StartsWith(EncPrefix, StringComparison.Ordinal)) return stored;
        try
        {
            var combined = Convert.FromBase64String(stored[EncPrefix.Length..]);
            if (combined.Length <= 16) return "";
            using var aes = Aes.Create();
            aes.Key = DeriveLocalKey();
            aes.IV = combined[..16];
            using var dec = aes.CreateDecryptor();
            var pt = dec.TransformFinalBlock(combined, 16, combined.Length - 16);
            return Encoding.UTF8.GetString(pt);
        }
        catch { return ""; }
    }

    private static byte[] DeriveLocalKey()
    {
        var entropy = $"AetherV2LocalSecret|{Environment.MachineName}|{Environment.UserName}|{Environment.OSVersion.Platform}";
        return SHA256.HashData(Encoding.UTF8.GetBytes(entropy));
    }
}

/// <summary>
/// Sends intrusion / failed-PIN security alerts (3+ failed unlock attempts) via:
/// - Native SMTP Email (Gmail App Password, Outlook, custom SMTP)
/// - SMS / WhatsApp / Telegram / Discord Webhook HTTP API
/// Also records every failed-unlock alert locally in %LocalAppData%\AetherV2\security_alerts.log.
/// </summary>
public static class LockAlertService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static async Task<(bool AnySent, string Summary)> SendFailedAttemptAlertAsync(SettingsService settings, int attemptCount, bool isTest = false)
    {
        var d = settings.Data;
        string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string host = Environment.MachineName;
        string user = Environment.UserName;

        string subject = isTest
            ? "🔒 Aether Tarayıcı Kilidi — Test Güvenlik Uyarısı"
            : $"⚠ Aether Güvenlik Uyarısı: {attemptCount} Hatalı Kilit Denemesi!";

        string body = isTest
            ? $"Aether v2 Tarayıcı Kilidi uyarı sistemi başarıyla doğrulandı.\nBilgisayar: {host} ({user})\nTarih: {now}"
            : $"UYARI: Aether tarayıcınızda art arda {attemptCount} kez hatalı kilit PIN'i girildi!\nBilgisayar: {host} ({user})\nTarih: {now}\n\nTarayıcı kilitli tutulmaya devam ediyor ve 30 saniyelik koruma kilidi devreye alındı.";

        // Always write local audit log
        try
        {
            var logPath = Path.Combine(settings.ProfileDir, "security_alerts.log");
            await File.AppendAllTextAsync(logPath, $"[{now}] {(isTest ? "TEST" : $"ALERT ({attemptCount} fails)")} host={host} user={user}\n");
        }
        catch { }

        var results = new List<string>();
        bool anyOk = false;

        // 1. SMTP Email Alert
        if (!string.IsNullOrWhiteSpace(d.LockAlertEmail) &&
            !string.IsNullOrWhiteSpace(d.LockAlertSmtpHost) &&
            !string.IsNullOrWhiteSpace(d.LockAlertSmtpUser) &&
            !string.IsNullOrWhiteSpace(d.LockAlertSmtpPass))
        {
            try
            {
                int port = d.LockAlertSmtpPort > 0 ? d.LockAlertSmtpPort : 587;
                var smtpPass = LockSecurityCrypto.UnprotectSecret(d.LockAlertSmtpPass);
                using var client = new SmtpClient(d.LockAlertSmtpHost.Trim(), port)
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false,
                    Credentials = new NetworkCredential(d.LockAlertSmtpUser.Trim(), smtpPass.Trim()),
                    Timeout = 12000
                };
                using var mail = new MailMessage(d.LockAlertSmtpUser.Trim(), d.LockAlertEmail.Trim(), subject, body);
                await client.SendMailAsync(mail);
                anyOk = true;
                results.Add($"E-posta gönderildi ({d.LockAlertEmail.Trim()})");
            }
            catch (Exception ex)
            {
                results.Add($"E-posta hatası: {ex.Message}");
            }
        }

        // 2. SMS / WhatsApp / Telegram / Discord Webhook Alert
        if (!string.IsNullOrWhiteSpace(d.LockAlertWebhookUrl))
        {
            try
            {
                var url = d.LockAlertWebhookUrl.Trim();
                if (url.Contains("{msg}", StringComparison.OrdinalIgnoreCase) || url.Contains("{text}", StringComparison.OrdinalIgnoreCase))
                {
                    var encoded = Uri.EscapeDataString(body);
                    var target = url
                        .Replace("{msg}", encoded, StringComparison.OrdinalIgnoreCase)
                        .Replace("{text}", encoded, StringComparison.OrdinalIgnoreCase);
                    using var resp = await Http.GetAsync(target);
                    if (resp.IsSuccessStatusCode)
                    {
                        anyOk = true;
                        results.Add("SMS/Bildirim URL tetiklendi");
                    }
                    else
                    {
                        results.Add($"SMS/Webhook HTTP {(int)resp.StatusCode}");
                    }
                }
                else
                {
                    // JSON POST (works out of the box with Discord webhooks, Slack, Make/Zapier, ntfy, custom SMS gateways)
                    var payload = JsonSerializer.Serialize(new { content = body, text = body, message = body, subject, host, user, attempts = attemptCount, timestamp = now });
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using var resp = await Http.PostAsync(url, content);
                    if (resp.IsSuccessStatusCode)
                    {
                        anyOk = true;
                        results.Add("SMS/Webhook bildirimi gönderildi");
                    }
                    else
                    {
                        results.Add($"Webhook HTTP {(int)resp.StatusCode}");
                    }
                }
            }
            catch (Exception ex)
            {
                results.Add($"SMS/Webhook hatası: {ex.Message}");
            }
        }

        if (results.Count == 0)
            return (false, "E-posta (SMTP) veya SMS/Webhook adresi henüz ayarlanmadı (yalnızca yerel günlüğe kaydedildi).");

        return (anyOk, string.Join(" • ", results));
    }
}
