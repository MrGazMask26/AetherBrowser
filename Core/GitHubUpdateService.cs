using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record GitHubReleaseInfo(string TagVersion, string Title, string HtmlUrl, string? SetupDownloadUrl, string? SetupFileName);

public sealed record GitHubUpdateCheckResult(string Status, string Message, GitHubReleaseInfo? Release = null);

/// <summary>
/// Checks GitHub Releases API for newer Aether Browser versions (e.g. "owner/AetherBrowser" or full GitHub URL)
/// and downloads/launches the latest Setup.exe cleanly in 1 click.
/// </summary>
public static class GitHubUpdateService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "AetherBrowser-Updater/2.16.1");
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
            // Normalize to 3-part (Major.Minor.Build) so 2.33.1 vs 2.33.1.0 never miscompares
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
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var an = a.TryGetProperty("name", out var anp) ? (anp.GetString() ?? "") : "";
                var dl = a.TryGetProperty("browser_download_url", out var dlp) ? (dlp.GetString() ?? "") : "";
                if (an.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                {
                    setupUrl = dl;
                    setupName = an;
                    break;
                }
            }
        }
        return new GitHubReleaseInfo(tag, name, htmlUrl, setupUrl, setupName);
    }

    public static async Task<GitHubUpdateCheckResult> CheckLatestReleaseDetailedAsync(string repoInput)
    {
        var installedVer = GetInstalledAppVersion();

        // 0. Developer PC Local Channel: immediately detect newer local builds in C:\AetherGuncelleme
        // without waiting for GitHub Releases! (Zero effect on regular user PCs where folder does not exist.)
        var localDev = TryFindNewerLocalDevSetup(installedVer);
        if (localDev != null)
            return new GitHubUpdateCheckResult("update_available", $"Yerel geliştirici sürümü hazır: {localDev.TagVersion}", localDev);

        var slug = NormalizeRepoSlug(repoInput);
        if (string.IsNullOrEmpty(slug))
            return new GitHubUpdateCheckResult("no_repo", "Geçerli bir GitHub deposu ayarlanmadı (örn: kullanici/AetherBrowser).");

        try
        {
            GitHubReleaseInfo? rel = null;
            using (var resp = await Http.GetAsync($"https://api.github.com/repos/{slug}/releases/latest"))
            {
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    rel = ParseReleaseElement(doc.RootElement);
                }
                else if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    // Fallback to /releases list (in case latest release is prerelease or tag-only)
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

    internal static GitHubReleaseInfo? TryFindNewerLocalDevSetup(string installedVer)
    {
        try
        {
            const string devDir = @"C:\AetherGuncelleme";
            if (!Directory.Exists(devDir)) return null;
            string? bestFile = null;
            string bestTag = "";
            foreach (var f in Directory.GetFiles(devDir, "AetherBrowser-v*-Setup.exe"))
            {
                var name = Path.GetFileName(f);
                const string prefix = "AetherBrowser-";
                const string suffix = "-Setup.exe";
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                var tag = name[prefix.Length..^suffix.Length];
                if (IsNewerVersion(tag, installedVer) && (string.IsNullOrEmpty(bestTag) || IsNewerVersion(tag, bestTag)))
                {
                    bestTag = tag;
                    bestFile = f;
                }
            }
            if (bestFile != null)
                return new GitHubReleaseInfo(bestTag, $"Aether Browser {bestTag} (Yerel)", bestFile, "local://" + bestFile, Path.GetFileName(bestFile));
        }
        catch { }
        return null;
    }

    public static async Task<GitHubReleaseInfo?> CheckLatestReleaseAsync(string repoSlug)
    {
        var r = await CheckLatestReleaseDetailedAsync(repoSlug);
        return r.Status == "update_available" ? r.Release : null;
    }

    public static async Task<bool> DownloadAndLaunchSetupAsync(GitHubReleaseInfo rel, Action<int>? onProgress = null, bool silent = true)
    {
        var launchArgs = silent ? "/silent" : "";
        // Fast path for Local Developer Channel (zero download — launches local Setup.exe directly!)
        if (!string.IsNullOrWhiteSpace(rel.SetupDownloadUrl) &&
            rel.SetupDownloadUrl.StartsWith("local://", StringComparison.OrdinalIgnoreCase))
        {
            var localPath = rel.SetupDownloadUrl["local://".Length..];
            if (File.Exists(localPath))
            {
                onProgress?.Invoke(100);
                try
                {
                    Process.Start(new ProcessStartInfo(localPath, launchArgs) { UseShellExecute = true });
                    return true;
                }
                catch { return false; }
            }
        }
        if (string.IsNullOrWhiteSpace(rel.SetupDownloadUrl))
        {
            if (!string.IsNullOrWhiteSpace(rel.HtmlUrl))
                Process.Start(new ProcessStartInfo(rel.HtmlUrl) { UseShellExecute = true });
            return false;
        }
        try
        {
            var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(rel.SetupFileName) ? "AetherSetup.exe" : rel.SetupFileName);
            var outFile = Path.Combine(Path.GetTempPath(), safeName);
            using var dlClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(5) };
            dlClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"AetherBrowser-Updater/{WhatsNewPageGenerator.CurrentReleaseId}");

            using var resp = await dlClient.GetAsync(rel.SetupDownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? -1L;

            await using (var s = await resp.Content.ReadAsStreamAsync())
            await using (var fs = File.Create(outFile))
            {
                var buf = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                int n;
                while ((n = await s.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n));
                    readTotal += n;
                    if (total > 0 && onProgress != null)
                    {
                        int pct = (int)Math.Clamp(readTotal * 100 / total, 0, 100);
                        if (pct != lastPct) { lastPct = pct; onProgress(pct); }
                    }
                }
                await fs.FlushAsync();
            }

            if (new FileInfo(outFile).Length < 256 * 1024)
            {
                // Corrupt or HTML redirect error page — open release page instead
                if (!string.IsNullOrWhiteSpace(rel.HtmlUrl))
                    Process.Start(new ProcessStartInfo(rel.HtmlUrl) { UseShellExecute = true });
                return false;
            }

            Process.Start(new ProcessStartInfo(outFile, launchArgs) { UseShellExecute = true });
            return true;
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(rel.HtmlUrl))
                try { Process.Start(new ProcessStartInfo(rel.HtmlUrl) { UseShellExecute = true }); } catch { }
            return false;
        }
    }
}
