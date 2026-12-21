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
                var raw = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                if (raw.Length == 32)
                {
                    _masterKey = raw;
                    return _masterKey;
                }
            }
        }
        catch { }

        var fresh = RandomNumberGenerator.GetBytes(32);
        try
        {
            var enc = ProtectedData.Protect(fresh, null, DataProtectionScope.CurrentUser);
            var tmp = _keyPath + ".tmp";
            File.WriteAllBytes(tmp, enc);
            File.Move(tmp, _keyPath, overwrite: true);
        }
        catch { }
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
            if (combined.Length < 28) return "";
            var nonce = combined.AsSpan(0, 12);
            var tag = combined.AsSpan(12, 16);
            var cipher = combined.AsSpan(28);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(GetKey(), 16))
                aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch { return ""; }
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
