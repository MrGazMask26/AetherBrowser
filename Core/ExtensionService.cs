using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed record DiscoveredBrowserExtension(
    string BrowserName,
    string ExtensionId,
    string Name,
    string Version,
    string FolderPath);

public sealed record ExtensionManifestInfo(
    string Name,
    string Version,
    string Description,
    string? PopupPath,
    string? OptionsPath,
    string? IconPath = null,
    int ManifestVersion = 3);

/// <summary>
/// Full-featured Chrome / Edge Extension Compatibility &amp; Acquisition Engine for Aether v2.
/// Supports:
/// - Chrome Web Store &amp; Edge Add-ons URL / 32-char ID direct .CRX download
/// - Exact CRX3 &amp; CRX2 binary header parsing + recursive manifest.json discovery
/// - WebView2 compatibility sanitization (strips _metadata folder that blocks unpacked loading)
/// - 1-click discovery &amp; import of extensions already installed in Chrome, Brave, Edge, Vivaldi, Opera
/// - Manifest v2/v3 metadata + __MSG__ localization + popup/options page discovery
/// </summary>
public static class ExtensionService
{
    private static readonly Regex ExtIdRegex = new(@"\b([a-p]{32})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static readonly (string Name, string Desc, string Id, string Store)[] CuratedExtensions =
    [
        ("uBlock Origin Lite", "Hafif MV3 reklam ve izleyici engelleyici", "ddkjiahejlhfcafbddmgiahcphecmpfh", "chrome"),
        ("7TV", "Twitch, Kick ve YouTube için gelişmiş emote ve sohbet paketi", "ammjkodgmmoknidbanneddgankgfejfh", "chrome"),
        ("BetterTTV (BTTV)", "Twitch ve YouTube canlı yayın sohbet geliştirici", "ajopnjidmegmdimjlfnijceegpefgped", "chrome"),
        ("Augmented Steam", "Steam sayfalarında tarihsel en düşük fiyat ve oyuncu verileri", "dnhpnfgdlenaccegplpojghhmaamnnfp", "chrome"),
        ("SponsorBlock for YouTube", "YouTube sponsorluk ve intro bölümlerini otomatik atla", "mnjggcdmjocbbbhaepdhchncahnbgone", "chrome"),
        ("Return YouTube Dislike", "YouTube beğenmeme sayılarını geri getir", "gebbhagfogifgggkldgodflihgfeippi", "chrome"),
        ("Enhancer for YouTube", "YouTube gelişmiş oynatıcı, hız, tema ve sinema araçları", "ponfpcnoihfmfllpaingbgckeeldkhle", "chrome"),
        ("Dark Reader", "Gelişmiş site bazlı karanlık mod düzenleyici", "eimadpbcbfnmbkopoojfekhnkhdbieeh", "chrome"),
        ("Bitwarden Şifre Yöneticisi", "Açık kaynaklı şifre yöneticisi eklentisi", "nngceckbapebfimnlniiiahkandclblb", "chrome"),
        ("Tampermonkey", "Kullanıcı betikleri (Userscript) yöneticisi", "dhdgffkkebhmkfjojejmpbldmpobfkfo", "chrome"),
        ("Stylus", "Web sitelerine özel CSS temaları uygula", "clngdbkpkpeebahjckkjfobafhncgmne", "chrome"),
        ("JSON Formatter", "Ham JSON yanıtlarını okunaklı ve katlanabilir göster", "bcjindcccaagfpapjjmafapmmgkkhgoa", "chrome"),
    ];

    public static bool IsStoreExtensionPage(string? url, out string? extId)
    {
        extId = null;
        if (string.IsNullOrWhiteSpace(url)) return false;
        bool isCws = url.Contains("chromewebstore.google.com/detail/", StringComparison.OrdinalIgnoreCase) ||
                     url.Contains("chrome.google.com/webstore/detail/", StringComparison.OrdinalIgnoreCase);
        bool isEdge = url.Contains("microsoftedge.microsoft.com/addons/detail/", StringComparison.OrdinalIgnoreCase);
        if (!isCws && !isEdge) return false;
        extId = ExtractExtensionId(url, out _);
        return !string.IsNullOrEmpty(extId);
    }

    public static string? ExtractExtensionId(string input, out bool isEdgeStore)
    {
        isEdgeStore = input.Contains("microsoftedge.microsoft.com", StringComparison.OrdinalIgnoreCase);
        var m = ExtIdRegex.Match(input ?? "");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static async Task<(bool Ok, string FolderOrError)> DownloadFromStoreAsync(string urlOrId, CancellationToken ct = default)
    {
        var extId = ExtractExtensionId(urlOrId, out bool isEdge);
        if (string.IsNullOrEmpty(extId))
            return (false, "Geçerli bir Chrome Web Store / Edge Add-ons linki veya 32 karakterlik eklenti kimliği girin.");

        var chromeVer = "142.0.0.0";
        try
        {
            var wvVer = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (!string.IsNullOrWhiteSpace(wvVer))
            {
                var tok = wvVer.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (tok.Count(c => c == '.') == 3) chromeVer = tok;
            }
        }
        catch { }
        var cwsUrl = $"https://clients2.google.com/service/update2/crx?response=redirect&os=win&arch=x64&os_arch=x86_64&nacl_arch=x86-64&prod=chromecrx&prodchannel=stable&prodversion={chromeVer}&acceptformat=crx2,crx3&x=id%3D{extId}%26installsource%3Dondemand%26uc";
        var edgeUrl = $"https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D{extId}%26installsource%3Dondemand%26uc";
        var urls = isEdge ? new[] { edgeUrl, cwsUrl } : new[] { cwsUrl, edgeUrl };

        using var handler = new HttpClientHandler { AllowAutoRedirect = true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{chromeVer} Safari/537.36");

        byte[]? crxBytes = null;
        string lastErr = "";
        foreach (var u in urls)
        {
            try
            {
                using var resp = await http.GetAsync(u, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) { lastErr = $"HTTP {(int)resp.StatusCode}"; continue; }
                var data = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (data.Length > 256)
                {
                    crxBytes = data;
                    break;
                }
            }
            catch (Exception ex) { lastErr = ex.Message; }
        }

        if (crxBytes == null)
            return (false, $"Mağazadan eklenti indirilemedi ({lastErr}).");

        var destRoot = Path.Combine(App.Settings.ProfileDir, "extensions", $"{extId}_{Guid.NewGuid().ToString("N")[..5]}");
        return UnpackArchiveBytesToFolder(crxBytes, destRoot);
    }

    public static (bool Ok, string FolderOrError) PrepareExtensionFolder(string folderOrArchive)
    {
        if (string.IsNullOrWhiteSpace(folderOrArchive))
            return (false, "Geçersiz eklenti yolu.");

        if (File.Exists(folderOrArchive))
        {
            var ext = Path.GetExtension(folderOrArchive).ToLowerInvariant();
            if (ext is ".crx" or ".zip" or ".nex")
            {
                var bytes = File.ReadAllBytes(folderOrArchive);
                var safeName = Regex.Replace(Path.GetFileNameWithoutExtension(folderOrArchive), @"[^a-zA-Z0-9_\-]", "_");
                var destRoot = Path.Combine(App.Settings.ProfileDir, "extensions", $"{safeName}_{Guid.NewGuid().ToString("N")[..5]}");
                return UnpackArchiveBytesToFolder(bytes, destRoot);
            }
            return (false, "Desteklenen arşiv formatları: .crx, .zip, .nex veya manifest.json içeren klasör.");
        }

        if (Directory.Exists(folderOrArchive))
        {
            var manifestDir = FindManifestDirectory(folderOrArchive, maxDepth: 3);
            if (manifestDir == null)
                return (false, "Seçilen klasörde (ve alt klasörlerinde) manifest.json bulunamadı.");
            SanitizeForWebView2(manifestDir);
            return (true, manifestDir);
        }

        return (false, "Dosya veya klasör bulunamadı.");
    }

    public static (bool Ok, string FolderOrError) CopyAndPrepareFromBrowser(string sourceExtensionDir, string id)
    {
        try
        {
            var destRoot = Path.Combine(App.Settings.ProfileDir, "extensions", $"imp_{id}_{Guid.NewGuid().ToString("N")[..5]}");
            CopyDirectoryRecursive(sourceExtensionDir, destRoot);
            SanitizeForWebView2(destRoot);
            var manifestDir = FindManifestDirectory(destRoot, maxDepth: 2);
            return manifestDir != null
                ? (true, manifestDir)
                : (false, "Kopyalanan eklentide manifest.json bulunamadı.");
        }
        catch (Exception ex)
        {
            return (false, $"İçe aktarma hatası: {ex.Message}");
        }
    }

    private static (bool Ok, string FolderOrError) UnpackArchiveBytesToFolder(byte[] bytes, string destRoot)
    {
        try
        {
            int zipOffset = FindZipOffset(bytes);
            if (zipOffset < 0 || zipOffset >= bytes.Length - 4)
                return (false, "Geçerli bir CRX/ZIP arşivi bulunamadı.");

            Directory.CreateDirectory(destRoot);
            using var ms = new MemoryStream(bytes, zipOffset, bytes.Length - zipOffset);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            zip.ExtractToDirectory(destRoot, overwriteFiles: true);

            var manifestDir = FindManifestDirectory(destRoot, maxDepth: 3);
            if (manifestDir == null)
                return (false, "Arşiv açıldı ancak içinde manifest.json bulunamadı.");

            SanitizeForWebView2(manifestDir);
            return (true, manifestDir);
        }
        catch (Exception ex)
        {
            return (false, $"Arşiv açılamadı: {ex.Message}");
        }
    }

    /// <summary>
    /// Exact CRX3 (Cr24 v3), CRX2 (Cr24 v2), and raw ZIP offset parser.
    /// Handles CRX3 headers of ANY size (even &gt;16KB protobuf signatures).
    /// </summary>
    private static int FindZipOffset(byte[] bytes)
    {
        if (bytes.Length < 16) return -1;
        // Raw ZIP: PK\x03\x04
        if (bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04)
            return 0;

        // CRX magic: "Cr24"
        if (bytes[0] == 0x43 && bytes[1] == 0x72 && bytes[2] == 0x32 && bytes[3] == 0x34)
        {
            uint version = BitConverter.ToUInt32(bytes, 4);
            if (version == 3)
            {
                uint headerLen = BitConverter.ToUInt32(bytes, 8);
                int offset = checked((int)(12 + headerLen));
                if (offset < bytes.Length - 4 && bytes[offset] == 0x50 && bytes[offset + 1] == 0x4B)
                    return offset;
            }
            else if (version == 2)
            {
                uint pubKeyLen = BitConverter.ToUInt32(bytes, 8);
                uint sigLen = BitConverter.ToUInt32(bytes, 12);
                int offset = checked((int)(16 + pubKeyLen + sigLen));
                if (offset < bytes.Length - 4 && bytes[offset] == 0x50 && bytes[offset + 1] == 0x4B)
                    return offset;
            }
        }

        // Fallback scan up to 128 KB for PK\x03\x04
        int limit = Math.Min(bytes.Length - 4, 131072);
        for (int i = 0; i < limit; i++)
        {
            if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 0x03 && bytes[i + 3] == 0x04)
                return i;
        }
        return -1;
    }

    private static string? FindManifestDirectory(string dir, int maxDepth)
    {
        if (File.Exists(Path.Combine(dir, "manifest.json"))) return dir;
        if (maxDepth <= 0) return null;
        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var found = FindManifestDirectory(sub, maxDepth - 1);
                if (found != null) return found;
            }
        }
        catch { }
        return null;
    }

    private static void SanitizeForWebView2(string extDir)
    {
        // 1. Strip Chrome Web Store _metadata folder which causes unpacked extension load errors in WebView2
        try
        {
            var meta = Path.Combine(extDir, "_metadata");
            if (Directory.Exists(meta)) Directory.Delete(meta, recursive: true);
        }
        catch { }

        // 2. Patch manifest.json for maximum Chrome -> WebView2 compatibility (strip store-only keys that block unpacked load)
        try
        {
            var mp = Path.Combine(extDir, "manifest.json");
            if (!File.Exists(mp)) return;
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(mp)) as System.Text.Json.Nodes.JsonObject;
            if (node == null) return;
            bool changed = false;
            foreach (var badKey in new[] { "update_url", "differential_fingerprint" })
            {
                if (node.Remove(badKey)) changed = true;
            }
            if (changed)
                File.WriteAllText(mp, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static ExtensionManifestInfo ReadManifestInfo(string extDir)
    {
        try
        {
            var mp = Path.Combine(extDir, "manifest.json");
            if (!File.Exists(mp)) return new ExtensionManifestInfo(Path.GetFileName(extDir), "", "", null, null);
            using var doc = JsonDocument.Parse(File.ReadAllText(mp));
            var root = doc.RootElement;

            string rawName = root.TryGetProperty("name", out var np) ? (np.GetString() ?? "") : "";
            string ver = root.TryGetProperty("version", out var vp) ? (vp.GetString() ?? "") : "";
            string rawDesc = root.TryGetProperty("description", out var dp) ? (dp.GetString() ?? "") : "";
            int mv = root.TryGetProperty("manifest_version", out var mvp) && mvp.TryGetInt32(out var mvVal) ? mvVal : 3;

            string? popup = null;
            if (root.TryGetProperty("action", out var act) && act.TryGetProperty("default_popup", out var dp1))
                popup = dp1.GetString();
            else if (root.TryGetProperty("browser_action", out var ba) && ba.TryGetProperty("default_popup", out var dp2))
                popup = dp2.GetString();
            else if (root.TryGetProperty("page_action", out var pa) && pa.TryGetProperty("default_popup", out var dp3))
                popup = dp3.GetString();

            string? options = null;
            if (root.TryGetProperty("options_page", out var op1))
                options = op1.GetString();
            else if (root.TryGetProperty("options_ui", out var oui) && oui.TryGetProperty("page", out var op2))
                options = op2.GetString();

            string? iconPath = ResolveBestIconPath(extDir, root);

            var name = ResolveLocaleMessage(extDir, rawName);
            var desc = ResolveLocaleMessage(extDir, rawDesc);
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(extDir);

            return new ExtensionManifestInfo(name, ver, desc, popup, options, iconPath, mv);
        }
        catch
        {
            return new ExtensionManifestInfo(Path.GetFileName(extDir), "", "", null, null);
        }
    }

    private static string? ResolveBestIconPath(string extDir, JsonElement root)
    {
        string? PickFromObj(JsonElement obj)
        {
            if (obj.ValueKind == JsonValueKind.String) return obj.GetString();
            if (obj.ValueKind != JsonValueKind.Object) return null;
            foreach (var sz in new[] { "48", "32", "64", "128", "24", "16" })
                if (obj.TryGetProperty(sz, out var p) && p.ValueKind == JsonValueKind.String)
                    return p.GetString();
            foreach (var prop in obj.EnumerateObject())
                if (prop.Value.ValueKind == JsonValueKind.String)
                    return prop.Value.GetString();
            return null;
        }

        string? rel = null;
        if (root.TryGetProperty("icons", out var ic)) rel = PickFromObj(ic);
        if (string.IsNullOrWhiteSpace(rel) && root.TryGetProperty("action", out var a) && a.TryGetProperty("default_icon", out var ai))
            rel = PickFromObj(ai);
        if (string.IsNullOrWhiteSpace(rel) && root.TryGetProperty("browser_action", out var ba) && ba.TryGetProperty("default_icon", out var bai))
            rel = PickFromObj(bai);

        if (string.IsNullOrWhiteSpace(rel)) return null;
        var full = Path.Combine(extDir, rel.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? full : null;
    }

    private static string ResolveLocaleMessage(string extDir, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith("__MSG_") || !raw.EndsWith("__"))
            return raw;
        var key = raw[6..^2];
        foreach (var loc in new[] { "tr", "en", "en_US", "en_GB" })
        {
            try
            {
                var file = Path.Combine(extDir, "_locales", loc, "messages.json");
                if (!File.Exists(file)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.TryGetProperty("message", out var msg))
                        return msg.GetString() ?? raw;
                }
            }
            catch { }
        }
        return raw;
    }

    /// <summary>
    /// Scans locally installed Chrome, Brave, Edge, Vivaldi, and Opera profiles for extensions
    /// that can be imported into Aether v2 with 1 click!
    /// </summary>
    public static List<DiscoveredBrowserExtension> DiscoverInstalledBrowserExtensions()
    {
        var results = new List<DiscoveredBrowserExtension>();
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var browserUserDirs = new (string Browser, string UserDataDir)[]
        {
            ("Chrome", Path.Combine(localApp, @"Google\Chrome\User Data")),
            ("Brave", Path.Combine(localApp, @"BraveSoftware\Brave-Browser\User Data")),
            ("Brave Nightly", Path.Combine(localApp, @"BraveSoftware\Brave-Browser-Nightly\User Data")),
            ("Edge", Path.Combine(localApp, @"Microsoft\Edge\User Data")),
            ("Vivaldi", Path.Combine(localApp, @"Vivaldi\User Data")),
        };

        var roots = new List<(string Browser, string Path)>
        {
            ("Opera GX", Path.Combine(appData, @"Opera Software\Opera GX Stable\Extensions")),
            ("Opera", Path.Combine(appData, @"Opera Software\Opera Stable\Extensions")),
        };

        foreach (var (browser, userDir) in browserUserDirs)
        {
            if (!Directory.Exists(userDir)) continue;
            var defExt = Path.Combine(userDir, "Default", "Extensions");
            if (Directory.Exists(defExt)) roots.Add((browser, defExt));
            try
            {
                foreach (var prof in Directory.GetDirectories(userDir, "Profile *"))
                {
                    var pExt = Path.Combine(prof, "Extensions");
                    if (Directory.Exists(pExt)) roots.Add(($"{browser} ({Path.GetFileName(prof)})", pExt));
                }
            }
            catch { }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (browser, extRoot) in roots)
        {
            if (!Directory.Exists(extRoot)) continue;
            try
            {
                foreach (var idDir in Directory.GetDirectories(extRoot))
                {
                    var id = Path.GetFileName(idDir);
                    if (string.IsNullOrWhiteSpace(id) || id.Equals("Temp", StringComparison.OrdinalIgnoreCase)) continue;
                    // Pick the newest version subfolder
                    var verDir = Directory.GetDirectories(idDir)
                        .OrderByDescending(d => Directory.GetLastWriteTimeUtc(d))
                        .FirstOrDefault(d => File.Exists(Path.Combine(d, "manifest.json")));
                    if (verDir == null) continue;

                    var info = ReadManifestInfo(verDir);
                    if (string.IsNullOrWhiteSpace(info.Name) || info.Name.StartsWith("__MSG_")) continue;
                    if (seen.Add($"{browser}|{id}"))
                        results.Add(new DiscoveredBrowserExtension(browser, id, info.Name, info.Version, verDir));
                }
            }
            catch { }
        }
        return results.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void CopyDirectoryRecursive(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(dir);
            if (name.Equals("_metadata", StringComparison.OrdinalIgnoreCase)) continue;
            CopyDirectoryRecursive(dir, Path.Combine(dst, name));
        }
    }
}
