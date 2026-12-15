using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AetherV2.Core;

public record BrowserAgentCommand(string Action, string Target, string Summary, string EngineUsed, string? ExtraUrl = null);

/// <summary>
/// Pure-text Browser Agent command router used by Aether AI Studio (Ctrl+Shift+O):
/// handles chained browser actions, timers, math/units/currency, open tab control,
/// YouTube long-form video selection, and live War Thunder sales/events Q&A.
/// </summary>
public static class BrowserAgentRouter
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(12) };

    private static readonly Dictionary<string, string> KnownSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com",
        ["twitch"] = "https://www.twitch.tv",
        ["spotify"] = "https://open.spotify.com",
        ["google"] = "https://www.google.com",
        ["gmail"] = "https://mail.google.com",
        ["github"] = "https://github.com",
        ["reddit"] = "https://www.reddit.com",
        ["discord"] = "https://discord.com/app",
        ["whatsapp"] = "https://web.whatsapp.com",
        ["chatgpt"] = "https://chatgpt.com",
        ["instagram"] = "https://www.instagram.com",
        ["twitter"] = "https://x.com",
        ["x"] = "https://x.com",
        ["war thunder"] = "https://warthunder.com",
        ["war thunder haber"] = "https://warthunder.com/en/news",
        ["war thunder wiki"] = "https://wiki.warthunder.com",
        ["war thunder market"] = "https://trade.gaijin.net/",
        ["war thunder pazar"] = "https://trade.gaijin.net/",
        ["gaijin market"] = "https://trade.gaijin.net/",
        ["gaijin pazar"] = "https://trade.gaijin.net/",
        ["gaijin trade"] = "https://trade.gaijin.net/",
        ["war thunder mağaza"] = "https://store.gaijin.net/",
        ["war thunder store"] = "https://store.gaijin.net/",
        ["gaijin mağaza"] = "https://store.gaijin.net/",
        ["gaijin store"] = "https://store.gaijin.net/",
        ["gaijin"] = "https://store.gaijin.net/",
        ["netflix"] = "https://www.netflix.com",
        ["wikipedia"] = "https://tr.wikipedia.org",
        ["vikipedi"] = "https://tr.wikipedia.org",
        ["translate"] = "https://translate.google.com",
        ["çeviri"] = "https://translate.google.com",
        ["haritalar"] = "https://maps.google.com",
        ["maps"] = "https://maps.google.com",
        ["steam"] = "https://store.steampowered.com",
        ["amazon"] = "https://www.amazon.com.tr",
        ["hepsiburada"] = "https://www.hepsiburada.com",
        ["trendyol"] = "https://www.trendyol.com"
    };

    private static string NormalizeTurkishCommand(string text)
    {
        var s = text.ToLower(new System.Globalization.CultureInfo("tr-TR")).Trim('.', '!', '?', ',', ' ');
        s = Regex.Replace(s, @"\bmarket(?:i|ini|ine|inde|ten|te)?\b", "market");
        s = Regex.Replace(s, @"\bmağaza(?:sı|sını|sına|sında|yı|ya|da)?\b", "mağaza");
        s = Regex.Replace(s, @"\bpazar(?:ı|ını|ına|ında)?\b", "pazar");
        s = Regex.Replace(s, @"\bstore(?:'u|u|unu|a)?\b", "store");
        s = Regex.Replace(s, @"\bhaberler(?:i|ini)?\b", "haber");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public static async Task<string?> FindYouTubeVideoUrlAsync(string query, bool pickRandom, bool allowShorts = false)
    {
        try
        {
            var spParam = allowShorts ? "" : "&sp=EgIQAQ%3D%3D";
            using var req = new HttpRequestMessage(HttpMethod.Get,
                "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query) + spParam);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "tr-TR,tr;q=0.9,en;q=0.8");
            req.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+cb; SOCS=CAESEwgDEgk0ODE3Nzk3MjQaAmVuIAEaBgiA_LyaBg");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var resp = await SharedHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync(cts.Token);

            List<string> ids;
            if (!allowShorts)
            {
                ids = Regex.Matches(html, @"""videoRenderer""\s*:\s*\{\s*""videoId""\s*:\s*""([A-Za-z0-9_-]{11})""")
                    .Select(m => (Id: m.Groups[1].Value, Index: m.Index))
                    .Where(x =>
                    {
                        int end = Math.Min(html.Length, x.Index + 1600);
                        var slice = html.Substring(x.Index, end - x.Index);
                        return !slice.Contains("/shorts/", StringComparison.OrdinalIgnoreCase) &&
                               !slice.Contains("\"SHORTS\"", StringComparison.OrdinalIgnoreCase);
                    })
                    .Select(x => x.Id)
                    .Distinct()
                    .Take(15)
                    .ToList();
            }
            else
            {
                ids = Regex.Matches(html, @"""videoId""\s*:\s*""([A-Za-z0-9_-]{11})""")
                    .Select(m => m.Groups[1].Value)
                    .Distinct()
                    .Take(15)
                    .ToList();
            }

            if (ids.Count == 0) return null;
            string chosen = pickRandom ? ids[Random.Shared.Next(ids.Count)] : ids[0];
            return $"https://www.youtube.com/watch?v={chosen}";
        }
        catch { return null; }
    }

    private static async Task<BrowserAgentCommand> AnswerWarThunderSalesAsync()
    {
        try
        {
            var snap = await WarThunderSaleService.RefreshAsync(App.Settings.ProfileDir);
            var sb = new StringBuilder();
            if (snap.DiscountedPacks.Count > 0)
            {
                sb.AppendLine($"Gaijin Store'da şu an {snap.DiscountedPacks.Count} paket indirimde:");
                foreach (var p in snap.DiscountedPacks.Take(8))
                    sb.AppendLine($"• {p.Name} ({p.DiscountBadge} • {p.NewPrice})");
                if (snap.DiscountedPacks.Count > 8)
                    sb.AppendLine($"...ve {snap.DiscountedPacks.Count - 8} paket daha.");
            }
            else
            {
                sb.AppendLine("Gaijin Store'da şu an aktif indirimli araç paketi görünmüyor.");
            }

            if (snap.SaleNews.Count > 0)
            {
                sb.AppendLine("\nResmi İndirim Duyuruları:");
                foreach (var n in snap.SaleNews.Take(3))
                    sb.AppendLine($"• {n.Title}");
            }
            return new("answer", sb.ToString().Trim(), "War Thunder güncel indirim durumu", "Aether Canlı Veri", "https://store.gaijin.net/catalog.php?category=WarThunder&partner=News");
        }
        catch
        {
            return new("open_url", "https://store.gaijin.net/", "Gaijin Mağazası açılıyor", "Yerel Kural");
        }
    }

    private static async Task<BrowserAgentCommand> AnswerWarThunderEventsAsync()
    {
        try
        {
            var snap = await WarThunderEventService.RefreshAsync(App.Settings.ProfileDir);
            if (snap.Events.Count == 0)
                return new("answer", "Şu an aktif War Thunder araç etkinliği bulunamadı.", "War Thunder etkinlik durumu", "Aether Canlı Veri", "https://warthunder.com/en/news");

            var sb = new StringBuilder();
            sb.AppendLine($"War Thunder'da {snap.Events.Count} aktif / güncel etkinlik:");
            var now = DateTime.UtcNow;
            foreach (var ev in snap.Events.Take(5))
            {
                string info = ev.RawDateRange;
                if (ev.StartUtc.HasValue && ev.EndUtc.HasValue)
                {
                    int totalDays = Math.Max(1, (int)Math.Ceiling((ev.EndUtc.Value - ev.StartUtc.Value).TotalDays));
                    if (now < ev.StartUtc.Value)
                        info = $"Başlamasına {(int)Math.Ceiling((ev.StartUtc.Value - now).TotalDays)} gün var";
                    else if (now > ev.EndUtc.Value)
                        info = "Sona erdi";
                    else
                    {
                        int curDay = Math.Clamp((int)Math.Floor((now - ev.StartUtc.Value).TotalDays) + 1, 1, totalDays);
                        var rem = ev.EndUtc.Value - now;
                        info = $"{curDay}. Gün / {totalDays} Gün (Kalan: {(int)rem.TotalDays}g {rem.Hours}s)";
                    }
                }
                sb.AppendLine($"• {ev.Title} — {info}");
            }
            return new("answer", sb.ToString().Trim(), "War Thunder etkinlik araçları", "Aether Canlı Veri", snap.Events[0].Url);
        }
        catch
        {
            return new("open_url", "https://warthunder.com/en/news", "War Thunder haberleri açılıyor", "Yerel Kural");
        }
    }

    public static async Task<List<BrowserAgentCommand>> InterpretChainedCommandsAsync(string input)
    {
        var text = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text)) return [];

        bool isCompoundYtPlay = Regex.IsMatch(text, @"youtube\s+aç\s+ve\s+(?:bana\s+)?.*(?:video|skeç|şarkı|klip|aç|oynat)", RegexOptions.IgnoreCase);
        if (!isCompoundYtPlay)
        {
            var parts = Regex.Split(text, @"\s+(?:ve sonra|ardından|sonra|ve)\s+", RegexOptions.IgnoreCase)
                .Select(p => p.Trim())
                .Where(p => p.Length >= 3)
                .ToList();
            if (parts.Count >= 2 && parts.Count <= 4)
            {
                var list = new List<BrowserAgentCommand>();
                foreach (var part in parts)
                    list.Add(await InterpretCommandAsync(part));
                return list;
            }
        }
        return [await InterpretCommandAsync(text)];
    }

    public static async Task<BrowserAgentCommand> InterpretCommandAsync(string input)
    {
        var raw = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return new("none", "", "Boş komut.", "Yerel Kural");

        var lower = raw.ToLower(new System.Globalization.CultureInfo("tr-TR")).Trim('.', '!', '?', ',');
        var norm = NormalizeTurkishCommand(raw);

        var timerM = Regex.Match(lower, @"(\d+)\s*(saniye|sn|dakika|dk|saat)(?:lik|lık)?\s*(?:sonra\s+)?(?:(.*?)\s+)?(?:hatırlat|sayaç|zamanlayıcı|alarm|haber ver|kur)(?:\s+kur)?");
        if (timerM.Success && int.TryParse(timerM.Groups[1].Value, out int amt) && amt > 0)
        {
            string unit = timerM.Groups[2].Value;
            int totalSec = unit.StartsWith("saat") ? amt * 3600 : (unit.StartsWith("da") || unit == "dk" ? amt * 60 : amt);
            string label = timerM.Groups[3].Value.Trim();
            if (string.IsNullOrWhiteSpace(label) || label == "bana") label = $"{amt} {unit} zamanlayıcısı";
            return new("set_timer", $"{totalSec}|{label}", $"Zamanlayıcı kuruldu: {amt} {unit} ({label})", "Aether Zamanlayıcı");
        }

        var mathAns = AssistantPowerTools.TryEvaluateMathOrUnit(raw);
        if (!string.IsNullOrEmpty(mathAns))
            return new("answer", mathAns, "Anlık hesaplama", "Aether Hesap Motoru");

        var fxAns = await AssistantPowerTools.TryConvertCurrencyAsync(raw);
        if (!string.IsNullOrEmpty(fxAns))
            return new("answer", fxAns, "Canlı döviz çevirisi", "Aether Canlı Kur");

        if (MatchesAny(lower, "açık sekmeleri listele", "sekmeleri listele", "hangi sekmeler açık"))
            return new("tab_list", "", "Açık sekmeler listeleniyor", "Aether Tarayıcı Kontrol");

        var tabFocusM = Regex.Match(lower, @"^(.+?)\s+sekmesine\s+(?:geç|git|odaklan|aç)$");
        if (tabFocusM.Success)
            return new("tab_focus", tabFocusM.Groups[1].Value.Trim(), $"Sekmeye geçiliyor: {tabFocusM.Groups[1].Value.Trim()}", "Aether Tarayıcı Kontrol");

        var tabCloseM = Regex.Match(lower, @"^(.+?)\s+sekmesini\s+kapat$");
        if (tabCloseM.Success)
            return new("tab_close", tabCloseM.Groups[1].Value.Trim(), $"Sekme kapatılıyor: {tabCloseM.Groups[1].Value.Trim()}", "Aether Tarayıcı Kontrol");

        var tabMuteM = Regex.Match(lower, @"^(.+?)(?:'ı|'i|'u|'ü|'yı|'yi| sekmesini)?\s+(?:sustur|sessize al)$");
        if (tabMuteM.Success && tabMuteM.Groups[1].Value.Trim().Length >= 2 && !tabMuteM.Groups[1].Value.Contains("ses"))
            return new("tab_mute", tabMuteM.Groups[1].Value.Trim(), $"Sekme susturuluyor: {tabMuteM.Groups[1].Value.Trim()}", "Aether Tarayıcı Kontrol");

        var volM = Regex.Match(lower, @"(?:sesi|ses)\s*%?\s*(\d{1,3})\s*%?\s*(?:yap|olsun|ayarla)");
        if (volM.Success && int.TryParse(volM.Groups[1].Value, out int volPct))
            return new("set_volume", Math.Clamp(volPct, 0, 300).ToString(), $"Sekme sesi %{Math.Clamp(volPct, 0, 300)} yapılıyor", "Aether Medya Kontrol");

        if (MatchesAny(lower, "videoyu durdur", "müziği durdur", "duraklat", "videoyu başlat", "devam ettir", "oynat"))
            return new("media_toggle", "", "Medya oynat / duraklat", "Aether Medya Kontrol");

        var seekM = Regex.Match(lower, @"(\d+)\s*(saniye|sn|dakika|dk)\s*(ileri|geri)\s*(?:sar|atla|git)");
        if (seekM.Success && int.TryParse(seekM.Groups[1].Value, out int sAmt))
        {
            int deltaSec = (seekM.Groups[2].Value.StartsWith("da") || seekM.Groups[2].Value == "dk" ? sAmt * 60 : sAmt)
                           * (seekM.Groups[3].Value == "geri" ? -1 : 1);
            return new("media_seek", deltaSec.ToString(), $"Video {(deltaSec > 0 ? "+" : "")}{deltaSec} sn sarılıyor", "Aether Medya Kontrol");
        }

        var speedM = Regex.Match(lower, @"(?:hızı|hızını|oynatma hızını)\s*(\d+(?:[.,]\d+)?)\s*(?:x|kat)?\s*(?:yap|ayarla)");
        if (speedM.Success)
            return new("media_speed", speedM.Groups[1].Value.Replace(',', '.'), $"Oynatma hızı {speedM.Groups[1].Value}x yapılıyor", "Aether Medya Kontrol");
        if (MatchesAny(lower, "hızı normale al", "normal hız"))
            return new("media_speed", "1.0", "Oynatma hızı 1.0x yapılıyor", "Aether Medya Kontrol");

        if (MatchesAny(lower, "yer imlerine ekle", "favorilere ekle", "bu sayfayı kaydet"))
            return new("browser_cmd", "bookmark_add", "Sayfa yer imlerine ekleniyor", "Aether Tarayıcı Kontrol");

        if (MatchesAny(lower, "indirilenler klasörünü aç", "indirmeler klasörünü aç", "indirilenleri aç"))
            return new("launch_app", "folder:downloads", "İndirilenler klasörü açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "kareler klasörünü aç", "ekran görüntülerini aç"))
            return new("launch_app", "folder:frames", "Yakalanan kareler klasörü açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "masaüstünü aç", "masaüstü klasörünü aç"))
            return new("launch_app", "folder:desktop", "Masaüstü klasörü açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "not defteri aç", "notepad aç"))
            return new("launch_app", "app:notepad.exe", "Not Defteri açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "hesap makinesi aç", "hesap makinesini aç"))
            return new("launch_app", "app:calc.exe", "Hesap Makinesi açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "windows görev yöneticisi"))
            return new("launch_app", "app:taskmgr.exe", "Windows Görev Yöneticisi açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "steam uygulaması aç", "steam istemcisi aç"))
            return new("launch_app", "uri:steam://open/main", "Steam uygulaması açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "spotify uygulaması aç"))
            return new("launch_app", "uri:spotify:", "Spotify uygulaması açılıyor", "Windows Sistem");
        if (MatchesAny(lower, "discord uygulaması aç"))
            return new("launch_app", "uri:discord://", "Discord uygulaması açılıyor", "Windows Sistem");

        if ((lower.Contains("war thunder") || lower.Contains("gaijin")) &&
            (lower.Contains("indirim") || lower.Contains("kampanya") || lower.Contains("sale")))
        {
            if (lower.Contains("mağaza") || lower.Contains("store") || lower.Contains("sitesini aç"))
                return new("open_url", "https://store.gaijin.net/catalog.php?category=WarThunder", "War Thunder Mağazası açılıyor", "Yerel Kural");
            return await AnswerWarThunderSalesAsync();
        }
        if (lower.Contains("war thunder") && (lower.Contains("etkinlik") || lower.Contains("event") || lower.Contains("araç")))
            return await AnswerWarThunderEventsAsync();

        bool wantsRandom = Regex.IsMatch(lower, @"\b(rastgele|rasgele|random|herhangi bir|karışık)\b");
        bool wantsShorts = Regex.IsMatch(lower, @"\b(short|shorts)\b");
        bool mentionsVideoOrYt = lower.Contains("video") || lower.Contains("skeç") || lower.Contains("skec") || lower.Contains("bölüm") || lower.Contains("şarkı") || lower.Contains("müzik") || lower.Contains("klip") || lower.Contains("youtube");
        bool wantsOpenPlay = Regex.IsMatch(lower, @"\b(aç|oynat|çal|izle|getir)\b");
        if ((wantsRandom && (mentionsVideoOrYt || wantsOpenPlay)) ||
            (mentionsVideoOrYt && wantsOpenPlay && !lower.Equals("youtube aç") && !lower.Equals("youtube")))
        {
            var q = lower;
            q = Regex.Replace(q, @"\b(youtube(?:'da|'dan|'a|da|dan|a)?|aç ve|ve bana|bana|rastgele|rasgele|random|herhangi|bir|şu|bu|videosunu|videosu|videoyu|video|şarkısını|şarkısı|klibini|klip|aç|oynat|çal|izle|getir|ara)\b", " ");
            q = Regex.Replace(q, @"\s+", " ").Trim();
            if (q.Length >= 2)
            {
                var vidUrl = await FindYouTubeVideoUrlAsync(q, pickRandom: wantsRandom, allowShorts: wantsShorts);
                if (!string.IsNullOrEmpty(vidUrl))
                {
                    return new("open_url", vidUrl,
                        wantsRandom ? $"Rastgele video açılıyor: {q}" : $"YouTube videosu açılıyor: {q}",
                        "YouTube Akıllı Seçici");
                }
                return new("open_url", "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(q),
                    $"YouTube'da aranıyor: {q}", "Yerel Kural");
            }
        }

        if (MatchesAny(lower, "yeni sekme", "new tab", "sekme aç"))
            return new("browser_cmd", "new_tab", "Yeni sekme açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "gizli pencere", "gizli sekme", "incognito", "private window"))
            return new("browser_cmd", "new_private", "Gizli pencere açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "sekmeyi kapat", "bu sekmeyi kapat", "close tab", "kapat"))
            return new("browser_cmd", "close_tab", "Aktif sekme kapatılıyor", "Yerel Kural");
        if (MatchesAny(lower, "kapattığım sekmeyi aç", "son sekmeyi geri aç", "sekmeyi geri getir", "reopen tab"))
            return new("browser_cmd", "reopen_tab", "Son kapatılan sekme geri açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "geri git", "önceki sayfa", "go back"))
            return new("browser_cmd", "go_back", "Önceki sayfaya dönülüyor", "Yerel Kural");
        if (MatchesAny(lower, "ileri git", "sonraki sayfa", "go forward"))
            return new("browser_cmd", "go_forward", "Sonraki sayfaya geçiliyor", "Yerel Kural");
        if (MatchesAny(lower, "sayfayı yenile", "yenile", "reload", "refresh"))
            return new("browser_cmd", "reload", "Sayfa yenileniyor", "Yerel Kural");
        if (MatchesAny(lower, "sayfayı çevir", "türkçeye çevir", "çevir", "translate page"))
            return new("browser_cmd", "translate", "Sayfa Türkçeye çevriliyor", "Yerel Kural");
        if (MatchesAny(lower, "yüzen video", "pip aç", "pip kapat", "picture in picture"))
            return new("browser_cmd", "pip", "Yüzen video (PiP) değiştiriliyor", "Yerel Kural");
        if (MatchesAny(lower, "kare yakala", "videodan kare", "capture frame"))
            return new("browser_cmd", "frame_capture", "Videodan PNG kare yakalanıyor", "Yerel Kural");
        if (MatchesAny(lower, "ekran görüntüsü", "tam sayfa ekran", "screenshot"))
            return new("browser_cmd", "full_screenshot", "Tam sayfa ekran görüntüsü alınıyor", "Yerel Kural");
        if (MatchesAny(lower, "bölünmüş ekran", "split view", "ekranı böl"))
            return new("browser_cmd", "split_view", "Bölünmüş ekran açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "karanlık mod", "dark mode"))
            return new("browser_cmd", "force_dark", "Karanlık mod değiştiriliyor", "Yerel Kural");
        if (MatchesAny(lower, "sesi kapat", "sustur", "sessize al", "mute"))
            return new("browser_cmd", "mute_toggle", "Sekme sesi değiştiriliyor", "Yerel Kural");
        if (MatchesAny(lower, "tarayıcıyı kilitle", "kilitle", "lock browser"))
            return new("browser_cmd", "lock", "Tarayıcı kilitleniyor", "Yerel Kural");
        if (MatchesAny(lower, "görev yöneticisi", "task manager", "ram kullanımı"))
            return new("browser_cmd", "task_manager", "Görev Yöneticisi açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "pano geçmişi", "panoyu aç", "clipboard"))
            return new("browser_cmd", "clipboard_history", "Pano Geçmişi açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "ayarları aç", "ayarlar", "settings"))
            return new("browser_cmd", "settings", "Ayarlar açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "geçmişi aç", "tarama geçmişi", "history"))
            return new("browser_cmd", "history", "Tarama geçmişi açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "kitap okuyucu", "book reader", "manga okuyucu"))
            return new("browser_cmd", "book_reader", "Book Reader V2 açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "pdf stüdyosu", "pdf not"))
            return new("browser_cmd", "pdf_studio", "PDF Not Alma Stüdyosu açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "eklentileri aç", "uzantıları aç", "eklentiler", "uzantılar", "extensions"))
            return new("browser_cmd", "extensions", "Eklenti Yöneticisi açılıyor", "Yerel Kural");
        if (MatchesAny(lower, "sekmeleri uyut", "ram temizle", "arka planı uyut"))
            return new("browser_cmd", "sleep_bg", "Arka plan sekmeleri uyutuluyor", "Yerel Kural");
        if (MatchesAny(lower, "tam ekran", "fullscreen"))
            return new("browser_cmd", "fullscreen", "Tam ekran değiştiriliyor", "Yerel Kural");

        foreach (var extDir in App.Settings.Data.InstalledExtensionPaths)
        {
            var extName = TryReadExtensionName(extDir);
            if (!string.IsNullOrWhiteSpace(extName) && lower.Contains(extName.ToLowerInvariant()))
                return new("open_extension", extDir, $"Eklenti açılıyor: {extName}", "Yerel Kural");
        }

        foreach (var bm in App.Settings.Data.Bookmarks)
        {
            var bt = (bm.Title ?? "").Trim().ToLowerInvariant();
            if (bt.Length >= 3 && (lower == bt || lower == bt + " aç" || lower == "aç " + bt || lower.Contains(bt + " aç")))
                return new("open_url", bm.Url, $"Yer imi açılıyor: {bm.Title}", "Yerel Kural");
        }

        var cleanedOpen = Regex.Replace(norm, @"\b(aç|sitesini aç|sayfasını aç|sitesini|sayfasını|bana|lütfen|git|open)\b", " ");
        cleanedOpen = Regex.Replace(cleanedOpen, @"\s+", " ").Trim();
        if (KnownSites.TryGetValue(cleanedOpen, out var knownUrl))
            return new("open_url", knownUrl, $"Açılıyor: {cleanedOpen}", "Yerel Kural");

        foreach (var kv in KnownSites.OrderByDescending(k => k.Key.Length))
        {
            if (kv.Key.Length >= 4 && (cleanedOpen.Equals(kv.Key, StringComparison.OrdinalIgnoreCase) ||
                (Regex.IsMatch(lower, @"\b(aç|git|open)\b") && cleanedOpen.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))))
                return new("open_url", kv.Value, $"Açılıyor: {kv.Key}", "Yerel Kural");
        }

        if (Regex.IsMatch(lower, @"\b(aç|git|open)\b") && cleanedOpen.Length >= 3)
        {
            try
            {
                var hist = App.History.Search(cleanedOpen, "all", 5);
                var bestHist = hist.FirstOrDefault(h =>
                    h.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    (h.Title.Contains(cleanedOpen, StringComparison.OrdinalIgnoreCase) ||
                     h.Url.Contains(cleanedOpen.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)));
                if (bestHist != null)
                    return new("open_url", bestHist.Url, $"Geçmişten açılıyor: {bestHist.Title}", "Yerel Geçmiş");
            }
            catch { }
        }

        if (Regex.IsMatch(cleanedOpen, @"^[a-z0-9\-]+\.(com|org|net|tv|io|gg|tr|com\.tr|edu|gov)$"))
            return new("open_url", "https://" + cleanedOpen, $"Açılıyor: {cleanedOpen}", "Yerel Kural");

        return new("search", raw, $"Aranıyor: {raw}", "Yerel Kural");
    }

    private static bool MatchesAny(string input, params string[] phrases) =>
        phrases.Any(p => input.Equals(p, StringComparison.OrdinalIgnoreCase) || input.Contains(p, StringComparison.OrdinalIgnoreCase));

    private static string TryReadExtensionName(string extDir)
    {
        try
        {
            var manifest = Path.Combine(extDir, "manifest.json");
            if (!File.Exists(manifest)) return Path.GetFileName(extDir);
            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            if (doc.RootElement.TryGetProperty("name", out var n))
            {
                var s = n.GetString() ?? "";
                if (!s.StartsWith("__MSG_")) return s;
            }
            return Path.GetFileName(extDir);
        }
        catch { return ""; }
    }
}
