using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AetherV2.Core;

/// <summary>
/// Transparent Encryption-at-Rest engine (AES-256-GCM + Windows DPAPI CurrentUser Master Key).
/// Protects all local user data files (settings.json, session.json, clipboard_history.json,
/// history.db, notes.db, reading progress) so no other user or external machine can read them.
/// Seamlessly reads legacy plaintext files/rows and upgrades them on next write (zero data loss).
/// </summary>
public static class LocalDataCrypto
{
    private const string FilePrefix = "AETHER_ENC_V1:";
    private const string FieldPrefix = "aenc1:";
    private static readonly object KeyLock = new();
    private static byte[]? _masterKey;
    private static string _keyPath = "";

    public static void Initialize(string profileDir)
    {
        lock (KeyLock)
        {
            Directory.CreateDirectory(profileDir);
            _keyPath = Path.Combine(profileDir, "aether_master.key");
            if (!File.Exists(_keyPath))
            {
                foreach (var jsonPath in Directory.EnumerateFiles(profileDir, "*.json", SearchOption.TopDirectoryOnly))
                {
                    if (IsEncryptedText(File.ReadAllText(jsonPath, Encoding.UTF8)))
                        throw new CryptographicException($"'{Path.GetFileName(jsonPath)}' şifreli, ancak profil anahtarı bulunamadı. Yeni anahtar oluşturulmadı; mevcut dosyaları koruyun ve yedekten aether_master.key dosyasını geri yükleyin.");
                }
            }
            EnsureMasterKeyLocked();
        }
    }

    private static byte[] EnsureMasterKeyLocked()
    {
        if (_masterKey != null) return _masterKey;

        if (string.IsNullOrEmpty(_keyPath))
        {
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(localApp, "AetherV2", "profile_data");
            Directory.CreateDirectory(dir);
            _keyPath = Path.Combine(dir, "aether_master.key");
        }

        try
        {
            if (File.Exists(_keyPath))
            {
                var protectedBytes = File.ReadAllBytes(_keyPath);
                byte[] raw;
                try { raw = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser); }
                catch (Exception ex)
                {
                    throw new CryptographicException("Aether profil şifreleme anahtarı açılamadı. Veri korunması için yeni anahtar oluşturulmadı; profil dosyalarınızı yedekleyip aynı Windows kullanıcısıyla tekrar deneyin.", ex);
                }
                if (raw.Length != 32)
                    throw new CryptographicException("Aether profil şifreleme anahtarının biçimi geçersiz. Mevcut profil verileri değiştirilmedi.");
                _masterKey = raw;
                return _masterKey;
            }
        }
        catch (CryptographicException) { throw; }
        catch (Exception ex)
        {
            throw new CryptographicException("Aether profil şifreleme anahtarı okunamadı. Mevcut profil verileri değiştirilmedi.", ex);
        }

        var fresh = RandomNumberGenerator.GetBytes(32);
        var protectedFresh = ProtectedData.Protect(fresh, null, DataProtectionScope.CurrentUser);
        var tmp = _keyPath + ".tmp";
        File.WriteAllBytes(tmp, protectedFresh);
        File.Move(tmp, _keyPath, overwrite: true);
        _masterKey = fresh;
        return _masterKey;
    }

    private static byte[] GetKey()
    {
        if (_masterKey != null) return _masterKey;
        lock (KeyLock) return EnsureMasterKeyLocked();
    }

    public static bool IsEncryptedText(string? raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(FilePrefix, StringComparison.Ordinal);

    public static bool IsEncryptedField(string? raw) =>
        !string.IsNullOrEmpty(raw) && raw.StartsWith(FieldPrefix, StringComparison.Ordinal);

    public static string EncryptString(string plain, string prefix)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var key = GetKey();
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plainBytes, cipher, tag);

        var combined = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(cipher, 0, combined, 28, cipher.Length);
        return prefix + Convert.ToBase64String(combined);
    }

    public static string DecryptString(string stored, string prefix)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        if (!stored.StartsWith(prefix, StringComparison.Ordinal)) return stored;
        try
        {
            var combined = Convert.FromBase64String(stored[prefix.Length..].Trim());
            if (combined.Length < 28)
                throw new CryptographicException("Şifreli profil verisi eksik veya bozuk.");
            var nonce = combined.AsSpan(0, 12);
            var tag = combined.AsSpan(12, 16);
            var cipher = combined.AsSpan(28);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(GetKey(), 16))
                aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            throw new CryptographicException("Şifreli profil verisi açılamadı. Dosyanın üzerine yazılmasını önlemek için işlem durduruldu.", ex);
        }
    }

    public static string EncryptField(string? plain) =>
        string.IsNullOrEmpty(plain) ? "" : (IsEncryptedField(plain) ? plain : EncryptString(plain, FieldPrefix));

    public static string DecryptField(string? stored) =>
        string.IsNullOrEmpty(stored) ? "" : (IsEncryptedField(stored) ? DecryptString(stored, FieldPrefix) : stored);

    public static void WriteEncryptedTextAtomic(string path, string plainText)
    {
        var enc = EncryptString(plainText, FilePrefix);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, enc, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    public static string ReadDecryptedText(string path, out bool wasPlaintext)
    {
        wasPlaintext = false;
        if (!File.Exists(path)) return "";
        var raw = File.ReadAllText(path, Encoding.UTF8);
        if (IsEncryptedText(raw))
            return DecryptString(raw, FilePrefix);
        wasPlaintext = !string.IsNullOrWhiteSpace(raw);
        return raw;
    }
}
