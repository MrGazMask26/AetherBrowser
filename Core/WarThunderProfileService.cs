using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public sealed class WarThunderModeStats
{
    public int Missions { get; set; }
    public int Wins { get; set; }
    public int Deaths { get; set; }
    public double WinRate { get; set; }
    public double PrevWinRate { get; set; }
    public double Efficiency { get; set; }
    public double Kd { get; set; }
    public double KillsPerBattle { get; set; }
    public double KdAir { get; set; }
    public double KdGround { get; set; }
    public double LifetimeMin { get; set; }
}

public sealed class WarThunderProfileSnapshot
{
    public string Nickname { get; set; } = "";
    public DateTime CheckedUtc { get; set; } = DateTime.MinValue;
    public string Source { get; set; } = "";
    public string Level { get; set; } = "";
    public string Squadron { get; set; } = "";
    public string RegisteredDate { get; set; } = "";
    public string RankLabel { get; set; } = "";
    public string LastStatDate { get; set; } = "";
    public string PreferredMode { get; set; } = "r";
    public string Battles { get; set; } = "";
    public string WinRate { get; set; } = "";
    public string Kills { get; set; } = "";
    public string StatusNote { get; set; } = "";
    public WarThunderModeStats? Arcade { get; set; }
    public WarThunderModeStats? Realistic { get; set; }
    public WarThunderModeStats? Simulator { get; set; }

    public bool HasValidStats =>
        (Arcade?.Missions > 0) ||
        (Realistic?.Missions > 0) ||
        (Simulator?.Missions > 0) ||
        !string.IsNullOrEmpty(Battles) ||
        !string.IsNullOrEmpty(WinRate);
}

/// <summary>
/// Fetches public War Thunder player profile statistics by nickname (no login/password required).
/// Primary source: ThunderSkill public JSON export (AB/RB/SB full stats, K/D, Efficiency, WinRate).
/// Fallback source: Official warthunder.com public userinfo page.
/// Caches valid snapshots for 6 hours and retries failed snapshots after 5 minutes.
/// </summary>
public static partial class WarThunderProfileService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(14) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json,text/html;q=0.9,*/*;q=0.8");
        return c;
    }

    public static string CachePath(string profileDir) => Path.Combine(profileDir, "wt_profile_cache.json");

    public static WarThunderProfileSnapshot LoadCached(string profileDir)
    {
        try
        {
            var p = CachePath(profileDir);
            if (File.Exists(p))
            {
                var snap = JsonSerializer.Deserialize<WarThunderProfileSnapshot>(File.ReadAllText(p));
                if (snap != null) return snap;
            }
        }
        catch { }
        return new WarThunderProfileSnapshot();
    }

    public static bool IsStale(WarThunderProfileSnapshot snap, string nickname)
    {
        if (string.IsNullOrWhiteSpace(snap.Nickname) ||
            !snap.Nickname.Equals(nickname, StringComparison.OrdinalIgnoreCase) ||
            snap.CheckedUtc == DateTime.MinValue)
            return true;

        var age = DateTime.UtcNow - snap.CheckedUtc;
        // Retry failed/empty snapshots quickly (5 min) instead of locking them for 6 hours
        if (!snap.HasValidStats)
            return age.TotalMinutes >= 5;

        return age.TotalHours >= 6;
    }

    public static async Task<WarThunderProfileSnapshot> RefreshAsync(string profileDir, string nickname, bool force = false)
    {
        var nick = (nickname ?? "").Trim();
        if (string.IsNullOrEmpty(nick))
            return new WarThunderProfileSnapshot { StatusNote = "Oyun içi kullanıcı adını (nickname) girerek profilini bağla." };

        var existing = LoadCached(profileDir);
        if (!force && !IsStale(existing, nick)) return existing;

        var snap = new WarThunderProfileSnapshot
        {
            Nickname = nick,
            CheckedUtc = DateTime.UtcNow
        };

        // 1. Primary: ThunderSkill public JSON export API (reliable, zero Cloudflare block, full AB/RB/SB breakdown)
        bool fetchedTs = await TryFetchThunderSkillAsync(nick, snap);

        // 2. Fallback: Official warthunder.com public userinfo (if ThunderSkill has no record yet)
        if (!fetchedTs)
        {
            bool fetchedOfficial = await TryFetchOfficialAsync(nick, snap);
            if (!fetchedOfficial)
            {
                // Preserve previous valid stats for the same nickname on temporary network errors
                if (existing.HasValidStats && existing.Nickname.Equals(nick, StringComparison.OrdinalIgnoreCase))
                {
                    existing.CheckedUtc = DateTime.UtcNow;
                    existing.StatusNote = "Anlık yenileme başarısız — son kayıtlı veriler gösteriliyor.";
                    snap = existing;
                }
                else
                {
                    snap.StatusNote = "Oyuncu verisi bulunamadı. İlk kez sorguluyorsan aşağıdaki ThunderSkill bağlantısından profilini 1 kez indeksle.";
                }
            }
        }

        try
        {
            Directory.CreateDirectory(profileDir);
            await File.WriteAllTextAsync(CachePath(profileDir), JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }

        return snap;
    }

    private static async Task<bool> TryFetchThunderSkillAsync(string nick, WarThunderProfileSnapshot snap)
    {
        try
        {
            var url = $"https://thunderskill.com/en/stat/{Uri.EscapeDataString(nick)}/export/json";
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return false;

            var json = await resp.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith('{')) return false;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("stats", out var stats) || stats.ValueKind != JsonValueKind.Object)
                return false;

            if (stats.TryGetProperty("nick", out var nickEl) && !string.IsNullOrWhiteSpace(nickEl.GetString()))
                snap.Nickname = nickEl.GetString()!.Trim();

            if (stats.TryGetProperty("rank", out var rankEl))
                snap.RankLabel = TranslateRank(rankEl.GetString() ?? "");

            if (stats.TryGetProperty("last_stat", out var lsEl))
                snap.LastStatDate = (lsEl.GetString() ?? "").Trim();

            snap.Arcade = ParseModeStats(stats, "a");
            snap.Realistic = ParseModeStats(stats, "r");
            snap.Simulator = ParseModeStats(stats, "s");

            int mA = snap.Arcade?.Missions ?? 0;
            int mR = snap.Realistic?.Missions ?? 0;
            int mS = snap.Simulator?.Missions ?? 0;
            int totalMissions = mA + mR + mS;
            if (totalMissions <= 0) return false;

            // Auto-pick preferred mode by highest battle count
            snap.PreferredMode = mR >= mA && mR >= mS ? "r" : (mA >= mS ? "a" : "s");
            var primary = snap.PreferredMode switch
            {
                "a" => snap.Arcade,
                "s" => snap.Simulator,
                _ => snap.Realistic
            } ?? snap.Realistic ?? snap.Arcade ?? snap.Simulator!;

            int totalWins = (snap.Arcade?.Wins ?? 0) + (snap.Realistic?.Wins ?? 0) + (snap.Simulator?.Wins ?? 0);
            int estKills = (int)Math.Round(
                (snap.Arcade != null ? snap.Arcade.Missions * snap.Arcade.KillsPerBattle : 0) +
                (snap.Realistic != null ? snap.Realistic.Missions * snap.Realistic.KillsPerBattle : 0) +
                (snap.Simulator != null ? snap.Simulator.Missions * snap.Simulator.KillsPerBattle : 0));

            snap.Source = "ThunderSkill";
            snap.Battles = totalMissions.ToString("N0", CultureInfo.GetCultureInfo("tr-TR"));
            snap.WinRate = $"{primary.WinRate.ToString("0.0", CultureInfo.InvariantCulture)}%";
            snap.Kills = estKills > 0 ? estKills.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")) : $"{primary.Kd:0.00} K/D";
            var datePart = snap.LastStatDate.Length >= 10 ? snap.LastStatDate[..10] : "güncel";
            snap.StatusNote = $"ThunderSkill verisi ({datePart}) • Toplam {totalWins:N0} galibiyet";
            return true;
        }
        catch (Exception ex)
        {
            App.ActivityLog?.Log("WT", "WARN", $"ThunderSkill profil sorgusu başarısız ({nick}): {ex.Message}");
            return false;
        }
    }

    private static WarThunderModeStats? ParseModeStats(JsonElement stats, string key)
    {
        if (!stats.TryGetProperty(key, out var m) || m.ValueKind != JsonValueKind.Object)
            return null;

        int missions = GetInt(m, "mission");
        if (missions <= 0) return null;

        return new WarThunderModeStats
        {
            Missions = missions,
            Wins = GetInt(m, "win"),
            Deaths = Math.Max(0, GetInt(m, "death")),
            WinRate = GetDouble(m, "winrate"),
            PrevWinRate = GetDouble(m, "prev_winrate"),
            Efficiency = GetDouble(m, "kpd"),
            Kd = GetDouble(m, "kd"),
            KillsPerBattle = GetDouble(m, "kb"),
            KdAir = GetDouble(m, "kd_air"),
            KdGround = GetDouble(m, "kd_ground"),
            LifetimeMin = GetDouble(m, "lifetime")
        };
    }

    private static int GetInt(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return 0;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v)) return v;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d)) return (int)Math.Round(d);
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var s)) return s;
        return 0;
    }

    private static double GetDouble(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el)) return 0;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d)) return d;
        if (el.ValueKind == JsonValueKind.String && double.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s)) return s;
        return 0;
    }

    private static string TranslateRank(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "outstanding player" => "Üstün Oyuncu",
        "excellent player" => "Mükemmel",
        "very good player" => "Çok İyi",
        "good player" => "İyi Oyuncu",
        "average player" => "Ortalama",
        "below average" => "Ortalama Altı",
        "bad player" => "Gelişmekte",
        _ => raw.Trim()
    };

    private static async Task<bool> TryFetchOfficialAsync(string nick, WarThunderProfileSnapshot snap)
    {
        try
        {
            var url = $"https://warthunder.com/en/community/userinfo/?nick={Uri.EscapeDataString(nick)}";
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return false;

            var html = await resp.Content.ReadAsStringAsync();
            var plain = CleanText(html);

            var lvl = LevelRegex().Match(plain);
            if (lvl.Success) snap.Level = lvl.Groups[1].Value;

            var reg = RegDateRegex().Match(plain);
            if (reg.Success) snap.RegisteredDate = reg.Groups[1].Value.Trim();

            var sq = SquadronRegex().Match(html);
            if (sq.Success) snap.Squadron = CleanText(sq.Groups[1].Value);

            var wr = WinRateRegex().Match(plain);
            if (wr.Success) snap.WinRate = wr.Groups[1].Value + "%";

            var bat = BattlesRegex().Match(plain);
            if (bat.Success) snap.Battles = bat.Groups[1].Value;

            var kills = KillsRegex().Match(plain);
            if (kills.Success) snap.Kills = kills.Groups[1].Value;

            bool gotAny = !string.IsNullOrEmpty(snap.Level) || !string.IsNullOrEmpty(snap.WinRate) || !string.IsNullOrEmpty(snap.Battles);
            if (gotAny)
            {
                snap.Source = "WarThunder";
                snap.StatusNote = "Resmi War Thunder profilinden güncellendi.";
            }
            return gotAny;
        }
        catch
        {
            return false;
        }
    }

    private static string CleanText(string raw)
    {
        var noTags = HtmlTagRegex().Replace(raw, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex(@"Level\s+(\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex LevelRegex();

    [GeneratedRegex(@"Registration\s+date[:\s]+([0-9./-]{6,14}|[A-Za-z]+\s+\d{1,2},?\s+\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex RegDateRegex();

    [GeneratedRegex(@"user-profile__data-link[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SquadronRegex();

    [GeneratedRegex(@"Victories\s+to\s+battles\s+ratio\s+(\d{1,3}(?:[.,]\d)?)\s*%", RegexOptions.IgnoreCase)]
    private static partial Regex WinRateRegex();

    [GeneratedRegex(@"Completed\s+missions\s+([\d\s,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex BattlesRegex();

    [GeneratedRegex(@"(?:Total\s+targets\s+destroyed|Ground\s+targets\s+destroyed)\s+([\d\s,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex KillsRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
