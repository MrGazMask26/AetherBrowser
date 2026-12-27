using System.Globalization;
using System.IO;
using System.Text.Json;

namespace AetherPlayer.Core;

/// <summary>
/// Syncs Aether Player's UI language and accent theme with Aether Browser v2
/// (%LOCALAPPDATA%\AetherV2\profile_data\settings.json) or Windows locale.
/// </summary>
public static class PlayerLocalization
{
    public static string LangCode { get; private set; } = "tr";

    public static void InitializeFromAetherBrowser()
    {
        try
        {
            var sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            LangCode = Dictionaries.ContainsKey(sys) ? sys : "en";

            var aetherSettings = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AetherV2", "profile_data", "settings.json");
            if (File.Exists(aetherSettings))
            {
                var raw = File.ReadAllText(aetherSettings);
                if (!raw.StartsWith("AETHER_ENC", StringComparison.Ordinal))
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.TryGetProperty("UiLanguage", out var lp))
                    {
                        var l = (lp.GetString() ?? "").Trim().ToLowerInvariant();
                        if (!string.IsNullOrEmpty(l) && l != "auto" && Dictionaries.ContainsKey(l))
                            LangCode = l;
                    }
                }
            }
        }
        catch { }
    }

    public static string T(string key)
    {
        if (Dictionaries.TryGetValue(LangCode, out var d) && d.TryGetValue(key, out var v)) return v;
        if (Dictionaries["en"].TryGetValue(key, out var ev)) return ev;
        return key;
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Dictionaries = new()
    {
        ["tr"] = new()
        {
            ["drop.title"] = "Aether Media Player",
            ["drop.sub"] = "Video veya ses dosyasını buraya sürükleyip bırakın ya da Dosya Aç'a tıklayın",
            ["btn.open"] = "Dosya Aç (Ctrl+O)",
            ["btn.playlist"] = "Oynatma Listesi",
            ["btn.studio"] = "Ses & Görüntü Stüdyosu",
            ["btn.pip"] = "Mini Oynatıcı (Üstte Tut)",
            ["btn.fullscreen"] = "Tam Ekran (F)",
            ["btn.sub"] = "Altyazı",
            ["btn.audio"] = "Ses Kanalı",
            ["btn.snap"] = "Kare Yakala (Shift+S)",
            ["btn.ab"] = "A-B Döngü",
            ["lbl.next_ep"] = "Sonraki Bölüm",
            ["btn.play_now"] = "Şimdi Oynat",
            ["btn.cancel"] = "İptal",
            ["lbl.recent"] = "Son İzlenenler",
            ["lbl.music_mode"] = "Yüksek Çözünürlüklü Ses Modu"
        },
        ["en"] = new()
        {
            ["drop.title"] = "Aether Media Player",
            ["drop.sub"] = "Drag & drop any video or audio file here, or click Open File",
            ["btn.open"] = "Open File (Ctrl+O)",
            ["btn.playlist"] = "Playlist",
            ["btn.studio"] = "Audio & Video Studio",
            ["btn.pip"] = "Mini Player (Always on Top)",
            ["btn.fullscreen"] = "Fullscreen (F)",
            ["btn.sub"] = "Subtitles",
            ["btn.audio"] = "Audio Track",
            ["btn.snap"] = "Snapshot (Shift+S)",
            ["btn.ab"] = "A-B Loop",
            ["lbl.next_ep"] = "Up Next",
            ["btn.play_now"] = "Play Now",
            ["btn.cancel"] = "Cancel",
            ["lbl.recent"] = "Continue Watching",
            ["lbl.music_mode"] = "Hi-Res Audio Mode"
        }
    };
}
