using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherPlayer.Core;

public sealed record PlayerReleaseInfo(string VersionTag, string Title, string DownloadUrl, string HtmlUrl);
public sealed record PlayerStagedUpdate(string VersionTag, string StageDir, string VerifiedVersion);

/// <summary>
/// Setup-less GitHub Releases In-Place Auto-Updater for Aether Pulse:
/// - Conditional ETag (If-None-Match -> 304 Not Modified) polling on MrGazMask26/AetherBrowser player-latest release.
/// - Background download &amp; extraction into %LOCALAPPDATA%\AetherPlayer\updater\stage\ with Zip-Slip &amp; FileVersion verification.
/// - Atomic robocopy swap with automatic rollback backup and seamless relaunch.
/// </summary>
public static class PlayerUpdateService
{
    private const string RepoSlug = "MrGazMask26/AetherBrowser";
    private const string ReleaseTag = "player-latest";
    private static readonly HttpClient Http = CreateClient();
    private static readonly object ETagLock = new();
    private static readonly SemaphoreSlim StageLock = new(1, 1);
    private static string? _lastETag;
    private static PlayerReleaseInfo? _cachedRel;

    public static string UpdaterDir => Path.Combine(PlayerPaths.UserDataDir, "updater");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        })
        { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherPlayer-Updater/{GetInstalledVersion()}");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return c;
    }

    public static string GetInstalledVersion()
    {
        try
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v != null && (v.Major > 0 || v.Minor > 0))
                return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
        catch { }
        return "1.3.0";
    }

    public static bool IsNewerVersion(string remote, string current)
    {
        static Version Parse(string s)
        {
            var clean = (s ?? "").Trim().TrimStart('v', 'V').Split('-', '+')[0];
            if (!Version.TryParse(clean, out var v)) return new Version(0, 0, 0);
            return new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }
        return Parse(remote) > Parse(current);
    }

    public static async Task<(bool UpdateAvailable, PlayerReleaseInfo? Release, bool NotModified, string Message)> CheckForUpdateAsync(bool bypassETag = false)
    {
        var curVer = GetInstalledVersion();
        try
        {
            string? knownETag = null;
            PlayerReleaseInfo? cached = null;
            lock (ETagLock)
            {
                if (!bypassETag) { knownETag = _lastETag; cached = _cachedRel; }
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{RepoSlug}/releases/tags/{ReleaseTag}");
            if (!string.IsNullOrEmpty(knownETag))
                req.Headers.TryAddWithoutValidation("If-None-Match", knownETag);

            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode == HttpStatusCode.NotModified && cached != null)
            {
                bool newerCached = IsNewerVersion(cached.VersionTag, curVer);
                return (newerCached, cached, true, newerCached ? $"Yeni Aether Pulse sürümü hazır: {cached.VersionTag}" : $"Aether Pulse güncel (v{curVer})");
            }
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                // Fallback: check unified latest release for AetherPulse.zip
                using var latestResp = await Http.GetAsync($"https://api.github.com/repos/{RepoSlug}/releases/latest");
                if (!latestResp.IsSuccessStatusCode)
                    return (false, null, false, $"Aether Pulse güncel (v{curVer})");
                var lJson = await latestResp.Content.ReadAsStringAsync();
                using var lDoc = JsonDocument.Parse(lJson);
                var lRoot = lDoc.RootElement;
                string? lZip = null;
                if (lRoot.TryGetProperty("assets", out var lAssets) && lAssets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in lAssets.EnumerateArray())
                    {
                        var an = a.TryGetProperty("name", out var anp) ? (anp.GetString() ?? "") : "";
                        var dl = a.TryGetProperty("browser_download_url", out var dlp) ? (dlp.GetString() ?? "") : "";
                        if ((an.Equals("AetherPulse.zip", StringComparison.OrdinalIgnoreCase) ||
                             (an.Contains("Pulse", StringComparison.OrdinalIgnoreCase) && an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))) &&
                            !string.IsNullOrEmpty(dl))
                        { lZip = dl; break; }
                    }
                }
                var lBody = lRoot.TryGetProperty("body", out var lbp) ? (lbp.GetString() ?? "") : "";
                var lTitle = lRoot.TryGetProperty("name", out var lnp) ? (lnp.GetString() ?? "") : "";
                var lHtml = lRoot.TryGetProperty("html_url", out var lhp) ? (lhp.GetString() ?? "") : "";
                var lvm = Regex.Match(lBody + " " + lTitle, @"Aether\s+Pulse\s+v?(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
                var lVer = lvm.Success ? "v" + lvm.Groups[1].Value : "";
                if (!string.IsNullOrEmpty(lZip) && !string.IsNullOrEmpty(lVer))
                {
                    var lInfo = new PlayerReleaseInfo(lVer, lTitle, lZip, lHtml);
                    bool lNewer = IsNewerVersion(lVer, curVer);
                    return (lNewer, lInfo, false, lNewer ? $"Yeni Aether Pulse sürümü hazır: {lVer}" : $"Aether Pulse güncel (v{curVer})");
                }
                return (false, null, false, $"Aether Pulse güncel (v{curVer})");
            }
            if (!resp.IsSuccessStatusCode)
                return (false, null, false, $"Güncelleme kontrol edilemedi ({(int)resp.StatusCode})");

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var title = root.TryGetProperty("name", out var np) ? (np.GetString() ?? "") : "";
            var body = root.TryGetProperty("body", out var bp) ? (bp.GetString() ?? "") : "";
            var htmlUrl = root.TryGetProperty("html_url", out var hp) ? (hp.GetString() ?? "") : "";

            string? zipUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var an = a.TryGetProperty("name", out var anp) ? (anp.GetString() ?? "") : "";
                    var dl = a.TryGetProperty("browser_download_url", out var dlp) ? (dlp.GetString() ?? "") : "";
                    if (an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                    {
                        zipUrl = dl;
                        break;
                    }
                }
            }

            var vm = Regex.Match(title, @"v?(\d+\.\d+\.\d+)");
            if (!vm.Success)
                vm = Regex.Match(body, @"Aether\s+Pulse\s+v?(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
            var verTag = vm.Success ? "v" + vm.Groups[1].Value : "";
            if (string.IsNullOrEmpty(verTag) || string.IsNullOrEmpty(zipUrl))
                return (false, null, false, $"Aether Pulse güncel (v{curVer})");

            var info = new PlayerReleaseInfo(verTag, title, zipUrl, htmlUrl);
            lock (ETagLock)
            {
                _lastETag = resp.Headers.ETag?.ToString();
                _cachedRel = info;
            }

            bool isNewer = IsNewerVersion(verTag, curVer);
            PulseLogger.Info("Updater", $"Check finished: cur=v{curVer}, remote={verTag}, isNewer={isNewer}");
            return (isNewer, info, false, isNewer ? $"Yeni Aether Pulse sürümü hazır: {verTag}" : $"Aether Pulse güncel (v{curVer})");
        }
        catch (Exception ex)
        {
            return (false, null, false, $"Güncelleme kontrol hatası: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, PlayerStagedUpdate? Staged, string Error)> StageUpdateAsync(PlayerReleaseInfo rel, Action<int>? onProgress = null)
    {
        await StageLock.WaitAsync();
        try
        {
            return await StageUpdateCoreAsync(rel, onProgress);
        }
        finally
        {
            StageLock.Release();
        }
    }

    private static async Task<(bool Ok, PlayerStagedUpdate? Staged, string Error)> StageUpdateCoreAsync(PlayerReleaseInfo rel, Action<int>? onProgress)
    {
        Directory.CreateDirectory(UpdaterDir);
        var zipFile = Path.Combine(UpdaterDir, "player_update.zip");
        var stageDir = Path.Combine(UpdaterDir, "stage");
        try
        {
            using var dl = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(6) };
            dl.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherPlayer-Updater/{GetInstalledVersion()}");
            using (var resp = await dl.GetAsync(rel.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? -1L;
                await using var ns = await resp.Content.ReadAsStreamAsync();
                await using var fs = File.Create(zipFile);
                var buf = new byte[65536];
                long read = 0;
                int lastPct = -1;
                int n;
                while ((n = await ns.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n));
                    read += n;
                    if (total > 0 && onProgress != null)
                    {
                        int pct = (int)Math.Clamp(read * 92 / total, 0, 92);
                        if (pct != lastPct) { lastPct = pct; onProgress(pct); }
                    }
                }
            }

            if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true);
            Directory.CreateDirectory(stageDir);

            string fullRoot = Path.GetFullPath(stageDir) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var dest = Path.GetFullPath(Path.Combine(stageDir, entry.FullName));
                    if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
            }
            try { File.Delete(zipFile); } catch { }

            var exe = Path.Combine(stageDir, "AetherPlayer.exe");
            var dll = Path.Combine(stageDir, "AetherPlayer.dll");
            if (!File.Exists(exe) || !File.Exists(dll))
                return (false, null, "İndirilen paket geçersiz.");

            var fvi = FileVersionInfo.GetVersionInfo(exe);
            var ver = fvi.FileVersion ?? rel.VersionTag;
            if (!IsNewerVersion(ver, GetInstalledVersion()))
                return (false, null, "İndirilen paket mevcut sürümden yeni değil.");
            onProgress?.Invoke(100);
            return (true, new PlayerStagedUpdate(rel.VersionTag, stageDir, ver), "");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(zipFile)) File.Delete(zipFile); } catch { }
            return (false, null, ex.Message);
        }
    }

    public static bool LaunchAtomicSwap(PlayerStagedUpdate staged, string? resumeFilePath = null, double resumeSec = 0)
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AetherPlayer.exe");
            var installDir = (Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory).TrimEnd('\\', '/');
            var stageDir = staged.StageDir.TrimEnd('\\', '/');
            var backupDir = Path.Combine(UpdaterDir, "backup");
            int pid = Environment.ProcessId;

            if (!Directory.Exists(stageDir) || !File.Exists(Path.Combine(stageDir, "AetherPlayer.exe")))
                return false;

            var scriptPath = Path.Combine(UpdaterDir, $"apply_player_{pid}.cmd");
            var relaunchArgs = !string.IsNullOrWhiteSpace(resumeFilePath) && File.Exists(resumeFilePath)
                ? $"\"{resumeFilePath.Replace("%", "%%")}\" --start={(int)Math.Max(0, resumeSec)}"
                : "";
            var escapedInstallDir = installDir.Replace("%", "%%");
            var escapedExePath = Path.Combine(installDir, "AetherPlayer.exe").Replace("%", "%%");

            var logPath = Path.Combine(UpdaterDir, "last_update.log");
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("setlocal enabledelayedexpansion");
            sb.AppendLine($"set \"STAGE={stageDir}\"");
            sb.AppendLine($"set \"DEST={installDir}\"");
            sb.AppendLine($"set \"BACKUP={backupDir}\"");
            sb.AppendLine($"set \"LOG={logPath}\"");
            sb.AppendLine($"echo [%DATE% %TIME%] Starting Aether Pulse update to {staged.VersionTag} > \"%LOG%\"");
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
            sb.AppendLine("if exist \"%BACKUP%\" rmdir /S /Q \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine("mkdir \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\AetherPlayer.exe\" copy /Y \"%DEST%\\AetherPlayer.exe\" \"%BACKUP%\\\" >NUL 2>&1");
            sb.AppendLine("if exist \"%DEST%\\AetherPlayer.dll\" copy /Y \"%DEST%\\AetherPlayer.dll\" \"%BACKUP%\\\" >NUL 2>&1");
            sb.AppendLine("del /F /Q \"%DEST%\\AetherPlayer.exe.old_*\" >NUL 2>&1");
            sb.AppendLine("del /F /Q \"%DEST%\\AetherPlayer.dll.old_*\" >NUL 2>&1");
            sb.AppendLine($"if exist \"%DEST%\\AetherPlayer.exe\" ren \"%DEST%\\AetherPlayer.exe\" \"AetherPlayer.exe.old_{pid}\" >NUL 2>&1");
            sb.AppendLine($"if exist \"%DEST%\\AetherPlayer.dll\" ren \"%DEST%\\AetherPlayer.dll\" \"AetherPlayer.dll.old_{pid}\" >NUL 2>&1");
            sb.AppendLine("robocopy \"%STAGE%\" \"%DEST%\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP >> \"%LOG%\" 2>&1");
            sb.AppendLine("if errorlevel 8 goto rollback");
            sb.AppendLine($"del /F /Q \"%DEST%\\AetherPlayer.exe.old_{pid}\" >NUL 2>&1");
            sb.AppendLine($"del /F /Q \"%DEST%\\AetherPlayer.dll.old_{pid}\" >NUL 2>&1");
            sb.AppendLine("rmdir /S /Q \"%STAGE%\" >NUL 2>&1");
            sb.AppendLine("rmdir /S /Q \"%BACKUP%\" >NUL 2>&1");
            sb.AppendLine("endlocal");
            sb.AppendLine($"start \"\" /D \"{escapedInstallDir}\" \"{escapedExePath}\" {relaunchArgs}");
            sb.AppendLine("del \"%~f0\" >NUL 2>&1");
            sb.AppendLine("exit /b 0");
            sb.AppendLine(":rollback");
            sb.AppendLine("if exist \"%BACKUP%\\AetherPlayer.exe\" copy /Y \"%BACKUP%\\*\" \"%DEST%\\\" >NUL 2>&1");
            sb.AppendLine("endlocal");
            sb.AppendLine($"start \"\" /D \"{escapedInstallDir}\" \"{escapedExePath}\" {relaunchArgs}");
            sb.AppendLine("del \"%~f0\" >NUL 2>&1");
            sb.AppendLine("exit /b 1");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo("cmd.exe", $"/V:ON /C \"{scriptPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = UpdaterDir
            });
            return true;
        }
        catch { return false; }
    }
}
