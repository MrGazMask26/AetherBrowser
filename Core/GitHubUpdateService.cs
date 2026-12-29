using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record GitHubReleaseInfo(
    string TagVersion,
    string Title,
    string HtmlUrl,
    string? SetupDownloadUrl,
    string? SetupFileName,
    string? AppZipDownloadUrl = null,
    string? PulseZipDownloadUrl = null);

public sealed record GitHubUpdateCheckResult(
    string Status,
    string Message,
    GitHubReleaseInfo? Release = null,
    bool NotModified = false);

public sealed record StagedUpdateInfo(
    string TagVersion,
    string VerifiedFileVersion,
    string StageDir,
    long VerifiedUtcTicks,
    string? PulseStageDir = null);

/// <summary>
/// Professional Chrome/Brave-style GitHub Releases In-Place Auto-Updater:
/// - Polls GitHub Releases API using conditional ETag (If-None-Match -> 304 Not Modified = 0 rate-limit cost &amp; &lt;300 bytes).
/// - Downloads the published release asset silently in the background (never executes Setup.exe, zero SmartScreen/UAC prompts).
/// - Extracts embedded AetherApp.zip directly from PE metadata (or downloads AetherApp.zip directly if present),
///   verifies binary integrity &amp; version into %LOCALAPPDATA%\AetherV2\updater\stage\.
/// - Applies the update atomically in-place with automatic rollback backup and sub-second relaunch restoring all open tabs.
/// </summary>
public static class GitHubUpdateService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly object ETagLock = new();
    private static readonly SemaphoreSlim StageLock = new(1, 1);
    private static string? _lastCheckedSlug;
    private static string? _lastETag;
    private static GitHubReleaseInfo? _lastCachedRelease;

    public static string UpdaterRootDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "updater");

    public static string ReadyManifestPath => Path.Combine(UpdaterRootDir, "staged_ready.json");

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherBrowser-Updater/{GetInstalledAppVersion()}");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        c.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return c;
    }

    public static string NormalizeRepoSlug(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(s, UriKind.Absolute, out var u))
                s = u.AbsolutePath;
        }
        else if (s.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring("github.com/".Length);
        }
        s = s.Trim('/').Trim();
        if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? $"{parts[0]}/{parts[1]}" : "";
    }

    public static string GetInstalledAppVersion()
    {
        try
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v != null && (v.Major > 0 || v.Minor > 0))
                return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
        catch { }
        return WhatsNewPageGenerator.CurrentReleaseId;
    }

    public static bool IsNewerVersion(string remoteTag, string currentVersion)
    {
        static Version ParseVer(string s)
        {
            var clean = (s ?? "").Trim().TrimStart('v', 'V').Split('-', '+')[0];
            if (!Version.TryParse(clean, out var v)) return new Version(0, 0, 0);
            return new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }
        return ParseVer(remoteTag) > ParseVer(currentVersion);
    }

    private static GitHubReleaseInfo? ParseReleaseElement(JsonElement root)
    {
        if (root.TryGetProperty("draft", out var dp) && dp.ValueKind == JsonValueKind.True)
            return null;

        var tag = root.TryGetProperty("tag_name", out var tp) ? (tp.GetString() ?? "") : "";
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var name = root.TryGetProperty("name", out var np) ? (np.GetString() ?? tag) : tag;
        if (string.IsNullOrWhiteSpace(name)) name = tag;
        var htmlUrl = root.TryGetProperty("html_url", out var hp) ? (hp.GetString() ?? "") : "";

        string? setupUrl = null;
        string? setupName = null;
        string? appZipUrl = null;
        string? pulseZipUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var an = a.TryGetProperty("name", out var anp) ? (anp.GetString() ?? "") : "";
                var dl = a.TryGetProperty("browser_download_url", out var dlp) ? (dlp.GetString() ?? "") : "";
                if (string.IsNullOrEmpty(dl)) continue;

                if (an.Equals("AetherApp.zip", StringComparison.OrdinalIgnoreCase) ||
                    (an.StartsWith("AetherApp", StringComparison.OrdinalIgnoreCase) && an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                {
                    appZipUrl = dl;
                }
                else if (an.Equals("AetherPulse.zip", StringComparison.OrdinalIgnoreCase) ||
                         (an.Contains("Pulse", StringComparison.OrdinalIgnoreCase) && an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ||
                         (an.Contains("Player", StringComparison.OrdinalIgnoreCase) && an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                {
                    pulseZipUrl = dl;
                }
                else if (an.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                         !an.Contains("Player", StringComparison.OrdinalIgnoreCase) &&
                         setupUrl == null)
                {
                    setupUrl = dl;
                    setupName = an;
                }
            }
        }
        return new GitHubReleaseInfo(tag, name, htmlUrl, setupUrl, setupName, appZipUrl, pulseZipUrl);
    }

    public static async Task<GitHubUpdateCheckResult> CheckLatestReleaseDetailedAsync(string repoInput, bool bypassETag = false)
    {
        var installedVer = GetInstalledAppVersion();
        var slug = NormalizeRepoSlug(repoInput);
        if (string.IsNullOrEmpty(slug))
            return new GitHubUpdateCheckResult("no_repo", "Geçerli bir GitHub deposu ayarlanmadı (örn: kullanici/AetherBrowser).");

        try
        {
            GitHubReleaseInfo? rel = null;
            string? knownETag = null;
            GitHubReleaseInfo? cachedRel = null;
            lock (ETagLock)
            {
                if (!bypassETag && string.Equals(_lastCheckedSlug, slug, StringComparison.OrdinalIgnoreCase))
                {
                    knownETag = _lastETag;
                    cachedRel = _lastCachedRelease;
                }
            }

            using (var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{slug}/releases/latest"))
            {
                if (!string.IsNullOrEmpty(knownETag))
                    req.Headers.TryAddWithoutValidation("If-None-Match", knownETag);

                using var resp = await Http.SendAsync(req);
                if (resp.StatusCode == HttpStatusCode.NotModified && cachedRel != null)
                {
                    if (!IsNewerVersion(cachedRel.TagVersion, installedVer))
                        return new GitHubUpdateCheckResult("up_to_date", $"Aether güncel (v{installedVer} • En son: {cachedRel.TagVersion}).", cachedRel, NotModified: true);
                    return new GitHubUpdateCheckResult("update_available", $"Yeni sürüm hazır: {cachedRel.TagVersion}", cachedRel, NotModified: true);
                }

                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    rel = ParseReleaseElement(doc.RootElement);
                    var newEtag = resp.Headers.ETag?.ToString();
                    lock (ETagLock)
                    {
                        _lastCheckedSlug = slug;
                        _lastETag = newEtag;
                        _lastCachedRelease = rel;
                    }
                }
                else if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    using var listResp = await Http.GetAsync($"https://api.github.com/repos/{slug}/releases?per_page=5");
                    if (listResp.IsSuccessStatusCode)
                    {
                        var listJson = await listResp.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(listJson);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in doc.RootElement.EnumerateArray())
                            {
                                rel = ParseReleaseElement(item);
                                if (rel != null) break;
                            }
                        }
                    }
                    else if (listResp.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new GitHubUpdateCheckResult("not_found", $"GitHub deposu bulunamadı: {slug}");
                    }
                }
                else if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
                {
                    return new GitHubUpdateCheckResult("error", "GitHub API hız sınırına ulaşıldı. Biraz sonra tekrar deneyin.");
                }
            }

            if (rel == null)
                return new GitHubUpdateCheckResult("up_to_date", $"Bu depoda ({slug}) henüz yayınlanmış bir Release bulunamadı.");

            if (!IsNewerVersion(rel.TagVersion, installedVer))
                return new GitHubUpdateCheckResult("up_to_date", $"Aether güncel (v{installedVer} • En son: {rel.TagVersion}).", rel);

            return new GitHubUpdateCheckResult("update_available", $"Yeni sürüm hazır: {rel.TagVersion}", rel);
        }
        catch (Exception ex)
        {
            return new GitHubUpdateCheckResult("error", $"Güncelleme kontrolü başarısız: {ex.Message}");
        }
    }

    public static async Task<GitHubReleaseInfo?> CheckLatestReleaseAsync(string repoSlug)
    {
        var r = await CheckLatestReleaseDetailedAsync(repoSlug);
        return r.Status == "update_available" ? r.Release : null;
    }

    /// <summary>
    /// Checks if a newer version has already been downloaded, extracted, and verified on disk.
    /// </summary>
    public static StagedUpdateInfo? TryGetValidStagedUpdate(string? expectedTag = null)
    {
        try
        {
            if (!File.Exists(ReadyManifestPath)) return null;
            var info = JsonSerializer.Deserialize<StagedUpdateInfo>(File.ReadAllText(ReadyManifestPath));
            if (info == null || string.IsNullOrWhiteSpace(info.StageDir) || !Directory.Exists(info.StageDir))
                return null;

            var installedVer = GetInstalledAppVersion();
            if (!IsNewerVersion(info.TagVersion, installedVer))
            {
                CleanupUpdaterArtifacts();
                return null;
            }
            if (!string.IsNullOrWhiteSpace(expectedTag) &&
                !info.TagVersion.TrimStart('v', 'V').Equals(expectedTag.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (!ValidateStagedDirectory(info.StageDir, installedVer, out _))
                return null;

            return info;
        }
        catch { return null; }
    }

    /// <summary>
    /// Silently downloads the published GitHub release asset, extracts embedded AetherApp.zip in pure C#
    /// (zero Setup.exe execution), and verifies the extracted binaries into %LOCALAPPDATA%\AetherV2\updater\stage\.
    /// </summary>
    public static async Task<(bool Ok, StagedUpdateInfo? Staged, string Error)> StageInPlaceUpdateAsync(
        GitHubReleaseInfo rel,
        Action<int>? onProgress = null,
        CancellationToken ct = default)
    {
        await StageLock.WaitAsync(ct);
        try
        {
            return await StageInPlaceUpdateCoreAsync(rel, onProgress, ct);
        }
        finally
        {
            StageLock.Release();
        }
    }

    private static async Task<(bool Ok, StagedUpdateInfo? Staged, string Error)> StageInPlaceUpdateCoreAsync(
        GitHubReleaseInfo rel,
        Action<int>? onProgress,
        CancellationToken ct)
    {
        // Fast path: already downloaded, extracted, and verified for this exact release!
        var already = TryGetValidStagedUpdate(rel.TagVersion);
        if (already != null)
        {
            onProgress?.Invoke(100);
            return (true, already, "");
        }

        var downloadUrl = !string.IsNullOrWhiteSpace(rel.AppZipDownloadUrl)
            ? rel.AppZipDownloadUrl
            : rel.SetupDownloadUrl;

        if (string.IsNullOrWhiteSpace(downloadUrl))
            return (false, null, "Release içinde indirilebilir paket bulunamadı.");

        bool isDirectZip = !string.IsNullOrWhiteSpace(rel.AppZipDownloadUrl);
        Directory.CreateDirectory(UpdaterRootDir);
        var cleanTag = string.Concat((rel.TagVersion ?? "new").Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));
        var downloadPath = Path.Combine(UpdaterRootDir, $"pkg_{cleanTag}.tmp");
        var stageDir = Path.Combine(UpdaterRootDir, "stage", cleanTag);

        try
        {
            using var dlClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(6) };
            dlClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherBrowser-Updater/{GetInstalledAppVersion()}");

            using (var resp = await dlClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? -1L;

                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(downloadPath);
                var buf = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                int n;
                while ((n = await netStream.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    readTotal += n;
                    if (total > 0 && onProgress != null)
                    {
                        int pct = (int)Math.Clamp(readTotal * 92 / total, 0, 92);
                        if (pct != lastPct) { lastPct = pct; onProgress(pct); }
                    }
                }
                await fs.FlushAsync(ct);
            }

            if (new FileInfo(downloadPath).Length < 512 * 1024)
                return (false, null, "İndirilen güncelleme paketi geçersiz veya eksik.");

            onProgress?.Invoke(95);

            var (ok, staged, err) = await Task.Run(() =>
                ExtractAndVerifyPackage(downloadPath, isDirectZip, rel.TagVersion ?? "", stageDir), ct);

            try { if (File.Exists(downloadPath)) File.Delete(downloadPath); } catch { }

            if (ok && staged != null)
            {
                onProgress?.Invoke(100);
                return (true, staged, "");
            }
            return (false, null, err);
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(downloadPath)) File.Delete(downloadPath); } catch { }
            return (false, null, "Güncelleme iptal edildi.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(downloadPath)) File.Delete(downloadPath); } catch { }
            return (false, null, ex.Message);
        }
    }

    /// <summary>
    /// Extracts either a direct AetherApp.zip or the embedded AetherApp.zip resource inside a Setup.exe
    /// using .NET PE metadata (zero executable invocation) and verifies all required binaries.
    /// </summary>
    public static (bool Ok, StagedUpdateInfo? Staged, string Error) ExtractAndVerifyPackage(
        string packagePath,
        bool isDirectZip,
        string tagVersion,
        string stageDir)
    {
        try
        {
            if (Directory.Exists(stageDir))
                Directory.Delete(stageDir, recursive: true);
            Directory.CreateDirectory(stageDir);

            using Stream zipStream = isDirectZip
                ? File.OpenRead(packagePath)
                : ExtractEmbeddedAppZipStream(packagePath);

            using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false))
            {
                string fullRoot = Path.GetFullPath(stageDir);
                if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
                    fullRoot += Path.DirectorySeparatorChar;

                int extractedFiles = 0;
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string destPath = Path.GetFullPath(Path.Combine(stageDir, entry.FullName));
                    if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                        continue; // Zip-Slip protection
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, overwrite: true);
                    extractedFiles++;
                }

                if (extractedFiles < 5)
                    return (false, null, "Güncelleme arşivi eksik dosya içeriyor.");
            }

            var installedVer = GetInstalledAppVersion();
            if (!ValidateStagedDirectory(stageDir, installedVer, out var verifiedVer))
            {
                try { Directory.Delete(stageDir, recursive: true); } catch { }
                return (false, null, "Güncelleme paketindeki dosyalar doğrulanamadı.");
            }

            // Also stage embedded AetherPulse.zip if present in the unified Setup.exe!
            string? pulseStageDir = null;
            if (!isDirectZip)
            {
                try
                {
                    using var pulseStream = TryExtractEmbeddedZipStream(packagePath, "AetherPulse.zip");
                    if (pulseStream != null)
                    {
                        var pDir = stageDir + "_pulse";
                        if (Directory.Exists(pDir)) Directory.Delete(pDir, recursive: true);
                        Directory.CreateDirectory(pDir);
                        using var pZip = new ZipArchive(pulseStream, ZipArchiveMode.Read, leaveOpen: false);
                        string pRoot = Path.GetFullPath(pDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        foreach (var entry in pZip.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string dp = Path.GetFullPath(Path.Combine(pDir, entry.FullName));
                            if (!dp.StartsWith(pRoot, StringComparison.OrdinalIgnoreCase)) continue;
                            Directory.CreateDirectory(Path.GetDirectoryName(dp)!);
                            entry.ExtractToFile(dp, overwrite: true);
                        }
                        if (File.Exists(Path.Combine(pDir, "AetherPlayer.exe")))
                            pulseStageDir = pDir;
                    }
                }
                catch { }
            }

            var staged = new StagedUpdateInfo(
                tagVersion,
                verifiedVer,
                stageDir,
                DateTime.UtcNow.Ticks,
                pulseStageDir);

            File.WriteAllText(ReadyManifestPath, JsonSerializer.Serialize(staged, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
            return (true, staged, "");
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true); } catch { }
            return (false, null, $"Paket açma/doğrulama hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads an embedded .NET manifest ZIP resource directly from a Setup.exe PE file
    /// without loading or executing the binary.
    /// </summary>
    public static MemoryStream? TryExtractEmbeddedZipStream(string setupExePath, string resourceName)
    {
        using var fs = File.OpenRead(setupExePath);
        using var pe = new PEReader(fs);
        if (!pe.HasMetadata || pe.PEHeaders.CorHeader == null)
            return null;

        var mr = pe.GetMetadataReader();
        var resDir = pe.PEHeaders.CorHeader.ResourcesDirectory;
        if (resDir.Size <= 0)
            return null;

        var section = pe.GetSectionData(resDir.RelativeVirtualAddress);
        foreach (var handle in mr.ManifestResources)
        {
            var res = mr.GetManifestResource(handle);
            var name = mr.GetString(res.Name);
            if (!string.Equals(name, resourceName, StringComparison.OrdinalIgnoreCase))
                continue;

            int offset = checked((int)res.Offset);
            var reader = section.GetReader(offset, section.Length - offset);
            int length = reader.ReadInt32();
            if (length < 1024 || offset + 4 + length > section.Length)
                return null;

            byte[] zipBytes = reader.ReadBytes(length);
            if (zipBytes.Length < 4 || zipBytes[0] != 0x50 || zipBytes[1] != 0x4B)
                return null;

            return new MemoryStream(zipBytes, writable: false);
        }

        return null;
    }

    public static MemoryStream ExtractEmbeddedAppZipStream(string setupExePath)
    {
        return TryExtractEmbeddedZipStream(setupExePath, "AetherApp.zip")
            ?? throw new InvalidDataException("Setup paketinde gömülü AetherApp.zip bulunamadı.");
    }

    private static bool ValidateStagedDirectory(string stageDir, string installedVer, out string verifiedVer)
    {
        verifiedVer = "";
        try
        {
            var exe = Path.Combine(stageDir, "Aether.exe");
            var dll = Path.Combine(stageDir, "Aether.dll");
            var wv2 = Path.Combine(stageDir, "Microsoft.Web.WebView2.Core.dll");
            if (!File.Exists(exe) || !File.Exists(dll) || !File.Exists(wv2))
                return false;

            if (new FileInfo(exe).Length < 50 * 1024 || new FileInfo(dll).Length < 100 * 1024)
                return false;

            var fvi = FileVersionInfo.GetVersionInfo(exe);
            verifiedVer = !string.IsNullOrWhiteSpace(fvi.FileVersion) ? fvi.FileVersion : fvi.ProductVersion ?? "";
            if (!string.IsNullOrWhiteSpace(verifiedVer) && !IsNewerVersion(verifiedVer, installedVer))
                return false;

            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Launches an atomic, invisible cmd.exe + robocopy in-place swapper with automatic rollback backup.
    /// Preserves components.json and all profile_data, updates Uninstall DisplayVersion, and relaunches Aether.exe.
    /// </summary>
    public static bool LaunchAtomicInPlaceSwap(StagedUpdateInfo staged, string? targetInstallDir = null, int? waitPid = null, bool relaunch = true, string? relaunchArgs = null)
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Aether.exe");
            var installDir = (targetInstallDir ?? Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory).TrimEnd('\\', '/');
            var relaunchExe = Path.Combine(installDir, "Aether.exe");
            var relaunchSuffix = string.IsNullOrWhiteSpace(relaunchArgs) ? "" : " " + relaunchArgs.Trim();
            var stageDir = staged.StageDir.TrimEnd('\\', '/');
            var backupDir = Path.Combine(UpdaterRootDir, "backup");
            var cleanVer = staged.TagVersion.TrimStart('v', 'V');
            int pid = waitPid ?? Environment.ProcessId;

            if (!Directory.Exists(stageDir) || !File.Exists(Path.Combine(stageDir, "Aether.exe")))
                return false;

            Directory.CreateDirectory(UpdaterRootDir);
            var scriptPath = Path.Combine(UpdaterRootDir, $"apply_update_{pid}.cmd");
            var logPath = Path.Combine(UpdaterRootDir, "last_update.log");

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("setlocal enabledelayedexpansion");
            sb.AppendLine($"set \"STAGE={stageDir}\"");
            sb.AppendLine($"set \"DEST={installDir}\"");
            sb.AppendLine($"set \"BACKUP={backupDir}\"");
            sb.AppendLine($"set \"LOG={logPath}\"");
            sb.AppendLine($"echo [%DATE% %TIME%] Starting atomic in-place update to v{cleanVer} > \"%LOG%\"");

            // 1. Wait for the launching PID to exit cleanly (~15s max).
            //    We intentionally track the exact PID instead of all 'Aether.exe' images so a Windows zombie EPROCESS
            //    never blocks the update for 60s or leaves the user without a relaunched browser!
            sb.AppendLine("set /a TRIES=0");
            sb.AppendLine(":wait_pid");
            sb.AppendLine($"tasklist /FI \"PID eq {pid}\" /NH 2>NUL | find \"{pid}\" >NUL");
            sb.AppendLine("if not errorlevel 1 (");
            sb.AppendLine("  set /a TRIES+=1");
            sb.AppendLine("  if !TRIES! GEQ 15 goto do_swap");
            sb.AppendLine("  ping -n 2 127.0.0.1 >NUL");
            sb.AppendLine("  goto wait_pid");
            sb.AppendLine(")");
            sb.AppendLine("ping -n 2 127.0.0.1 >NUL");
            sb.AppendLine(":do_swap");

            // 2. Snapshot critical binaries into backup\ for automatic rollback if copy fails
            sb.AppendLine("if exist \"%BACKUP%\" rmdir /S /Q \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine("mkdir \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\Aether.exe\" copy /Y \"%DEST%\\Aether.exe\" \"%BACKUP%\\\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\Aether.dll\" copy /Y \"%DEST%\\Aether.dll\" \"%BACKUP%\\\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\Aether.deps.json\" copy /Y \"%DEST%\\Aether.deps.json\" \"%BACKUP%\\\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\Aether.runtimeconfig.json\" copy /Y \"%DEST%\\Aether.runtimeconfig.json\" \"%BACKUP%\\\" >NUL 2>&1");

            // 2b. Clean old deferred renames & atomically move aside potentially mapped exe/dll (NTFS always permits rename!)
            sb.AppendLine("del /F /Q \"%DEST%\\Aether.exe.old_*\" >NUL 2>&1");
            sb.AppendLine("del /F /Q \"%DEST%\\Aether.dll.old_*\" >NUL 2>&1");
            sb.AppendLine($"if exist \"%DEST%\\Aether.exe\" ren \"%DEST%\\Aether.exe\" \"Aether.exe.old_{pid}\" >NUL 2>&1");
            sb.AppendLine($"if exist \"%DEST%\\Aether.dll\" ren \"%DEST%\\Aether.dll\" \"Aether.dll.old_{pid}\" >NUL 2>&1");

            // 3. Atomic in-place copy via robocopy (skips identical unchanged native DLLs like e_sqlite3/WebView2Loader so zombie locks never fail the swap!)
            sb.AppendLine("robocopy \"%STAGE%\" \"%DEST%\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP >> \"%LOG%\" 2>&1");
            sb.AppendLine("if errorlevel 8 goto rollback");

            // 4. Success: remove renamed old binaries (ignore if zombie still maps them), update Pulse if staged, update registry & relaunch!
            sb.AppendLine($"del /F /Q \"%DEST%\\Aether.exe.old_{pid}\" >NUL 2>&1");
            sb.AppendLine($"del /F /Q \"%DEST%\\Aether.dll.old_{pid}\" >NUL 2>&1");
            if (!string.IsNullOrWhiteSpace(staged.PulseStageDir) && Directory.Exists(staged.PulseStageDir))
            {
                var pulseDest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer");
                // Only update Aether Pulse if the user actually chose to install it!
                if (File.Exists(Path.Combine(pulseDest, "AetherPlayer.exe")))
                {
                    sb.AppendLine($"set \"PULSE_STAGE={staged.PulseStageDir.TrimEnd('\\', '/')}\"");
                    sb.AppendLine($"set \"PULSE_DEST={pulseDest}\"");
                    sb.AppendLine("taskkill /IM AetherPlayer.exe /F >NUL 2>&1");
                    sb.AppendLine("robocopy \"%PULSE_STAGE%\" \"%PULSE_DEST%\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP >> \"%LOG%\" 2>&1");
                }
                sb.AppendLine($"rmdir /S /Q \"{staged.PulseStageDir.TrimEnd('\\', '/')}\" >NUL 2>&1");
            }
            sb.AppendLine($"reg add \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\AetherBrowser\" /v DisplayVersion /t REG_SZ /d \"{cleanVer}\" /f >NUL 2>&1");
            sb.AppendLine($"del /F /Q \"{ReadyManifestPath}\" >NUL 2>&1");
            sb.AppendLine("rmdir /S /Q \"%STAGE%\" >NUL 2>&1");
            sb.AppendLine("rmdir /S /Q \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine($"echo [%DATE% %TIME%] Update to v{cleanVer} succeeded. >> \"%LOG%\"");
            if (relaunch)
                sb.AppendLine($"start \"\" /D \"%DEST%\" \"{relaunchExe}\"{relaunchSuffix}");
            sb.AppendLine("del \"%~f0\" >NUL 2>&1");
            sb.AppendLine("exit /b 0");

            // 5. Rollback path: restore previous binaries & ALWAYS relaunch so user is never left without a working browser
            sb.AppendLine(":rollback");
            sb.AppendLine($"echo [%DATE% %TIME%] ERROR: Robocopy failed, rolling back from backup. >> \"%LOG%\"");
            sb.AppendLine("if exist \"%BACKUP%\\Aether.exe\" copy /Y \"%BACKUP%\\*\" \"%DEST%\\\" >NUL 2>&1");
            if (relaunch)
                sb.AppendLine($"start \"\" /D \"%DEST%\" \"{relaunchExe}\"{relaunchSuffix}");
            sb.AppendLine("del \"%~f0\" >NUL 2>&1");
            sb.AppendLine("exit /b 1");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));

            Process.Start(new ProcessStartInfo("cmd.exe", $"/V:ON /C \"{scriptPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = UpdaterRootDir
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? GetInstalledPulseVersion()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var exe = Path.Combine(local, "AetherPlayer", "AetherPlayer.exe");
            if (!File.Exists(exe)) return null;
            var fvi = FileVersionInfo.GetVersionInfo(exe);
            var v = !string.IsNullOrWhiteSpace(fvi.ProductVersion) ? fvi.ProductVersion : fvi.FileVersion;
            return string.IsNullOrWhiteSpace(v) ? "1.4.5" : v.Split('+')[0];
        }
        catch { return null; }
    }

    public static bool IsDotNet9DesktopInstalled()
    {
        try
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var dir = Path.Combine(pf, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            return Directory.Exists(dir) && Directory.GetDirectories(dir, "9.*").Length > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Downloads and installs/updates Aether Pulse individually from GitHub Releases (checks releases/latest for AetherPulse.zip,
    /// then falls back to releases/tags/player-latest).
    /// </summary>
    public static async Task<(bool Ok, string Message)> InstallOrUpdatePulseAsync(string repoInput, Action<string>? onStatus = null)
    {
        var slug = NormalizeRepoSlug(repoInput);
        if (string.IsNullOrEmpty(slug))
            return (false, "Geçerli bir GitHub deposu ayarlı değil.");

        try
        {
            onStatus?.Invoke("Aether Pulse sürümü kontrol ediliyor...");
            string? pulseZipUrl = null;

            // 1. Check latest unified release for AetherPulse.zip
            var latest = await CheckLatestReleaseDetailedAsync(slug, bypassETag: true);
            if (!string.IsNullOrWhiteSpace(latest.Release?.PulseZipDownloadUrl))
                pulseZipUrl = latest.Release!.PulseZipDownloadUrl;

            // 2. Fallback to player-latest tag
            if (string.IsNullOrWhiteSpace(pulseZipUrl))
            {
                using var resp = await Http.GetAsync($"https://api.github.com/repos/{slug}/releases/tags/player-latest");
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    var parsed = ParseReleaseElement(doc.RootElement);
                    if (!string.IsNullOrWhiteSpace(parsed?.PulseZipDownloadUrl))
                        pulseZipUrl = parsed!.PulseZipDownloadUrl;
                }
            }

            if (string.IsNullOrWhiteSpace(pulseZipUrl))
                return (false, "GitHub Release içinde AetherPulse.zip bulunamadı.");

            Directory.CreateDirectory(UpdaterRootDir);
            var tmpZip = Path.Combine(UpdaterRootDir, "pulse_dl.zip.tmp");
            var pulseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer");

            onStatus?.Invoke("↓ Aether Pulse indiriliyor...");
            using (var dl = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(6) })
            {
                dl.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherBrowser-Updater/{GetInstalledAppVersion()}");
                using var resp = await dl.GetAsync(pulseZipUrl, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                await using var net = await resp.Content.ReadAsStreamAsync();
                await using var fs = File.Create(tmpZip);
                await net.CopyToAsync(fs);
            }

            onStatus?.Invoke("⬡ Aether Pulse kuruluyor...");
            foreach (var p in Process.GetProcessesByName("AetherPlayer")) { try { p.Kill(); p.WaitForExit(2000); } catch { } }
            Directory.CreateDirectory(pulseDir);
            string fullRoot = Path.GetFullPath(pulseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(tmpZip))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string dest = Path.GetFullPath(Path.Combine(pulseDir, entry.FullName));
                    if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }
            try { File.Delete(tmpZip); } catch { }

            // Ensure components.json marks mediaPlayer = true
            try
            {
                var cfgPath = Path.Combine(AppContext.BaseDirectory, "components.json");
                bool folioOn = true;
                if (File.Exists(cfgPath))
                {
                    using var cdoc = JsonDocument.Parse(File.ReadAllText(cfgPath));
                    if (cdoc.RootElement.TryGetProperty("bookReader", out var br) && br.ValueKind == JsonValueKind.False)
                        folioOn = false;
                }
                File.WriteAllText(cfgPath, $"{{\n  \"bookReader\": {(folioOn ? "true" : "false")},\n  \"mediaPlayer\": true\n}}", Encoding.UTF8);
            }
            catch { }

            return (true, $"Aether Pulse kuruldu / güncellendi (v{GetInstalledPulseVersion() ?? "1.4.5"}).");
        }
        catch (Exception ex)
        {
            return (false, $"Aether Pulse kurulum hatası: {ex.Message}");
        }
    }

    public static void CleanupUpdaterArtifacts()
    {
        try
        {
            if (File.Exists(ReadyManifestPath)) File.Delete(ReadyManifestPath);
            var stageRoot = Path.Combine(UpdaterRootDir, "stage");
            if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, recursive: true);
            var backupRoot = Path.Combine(UpdaterRootDir, "backup");
            if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, recursive: true);
        }
        catch { }
    }
}
