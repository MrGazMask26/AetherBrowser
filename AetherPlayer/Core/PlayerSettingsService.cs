using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace AetherPlayer.Core;

public sealed record ShortcutDef(string ActionId, string Label, string DefaultCombo);

public sealed class PlayerSettingsData
{
    public int ShortSeekSeconds { get; set; } = 5;       // 3 | 5 | 10
    public int LongSeekSeconds { get; set; } = 30;       // 15 | 30 | 60
    public string DoubleClickAction { get; set; } = "fullscreen"; // fullscreen | play_pause
    public bool DoubleClickEnabled { get; set; } = true;
    public string WheelAction { get; set; } = "volume";           // volume | seek
    public bool WheelEnabled { get; set; } = true;
    public bool AutoSkipIntro { get; set; } = false;
    public bool ShowSkipIntroButton { get; set; } = true;
    public int LastVolume { get; set; } = 100;
    public bool IsMuted { get; set; } = false;
    public bool EqEnabled { get; set; } = false;
    public float EqPreamp { get; set; } = 0f;
    public float[] EqBands { get; set; } = new float[10];
    public string EqPresetName { get; set; } = "Düz (Flat)";
    public bool ShuffleEnabled { get; set; } = false;
    public int RepeatMode { get; set; } = 0; // 0 = Off, 1 = One, 2 = All
    public double SubFontSize { get; set; } = 19.0;
    public string SubTextColor { get; set; } = "#FDE68A";
    public double SubBgOpacity { get; set; } = 0.80;
    public string SidebarDockSide { get; set; } = "right"; // right | left
    public double SidebarWidth { get; set; } = 384;
    public string WindowShadeEdge { get; set; } = "top"; // top | bottom | left | right
    public string LastSeenVersion { get; set; } = "";

    // ── Rich Appearance & Customization Settings (Live-Applied) ──
    public string ThemeKey { get; set; } = "obsidian";          // obsidian | midnight | crimson | emerald | amber | cyber | sakura | mono
    public string AccentHex { get; set; } = "#8B5CF6";          // primary accent hex
    public string SeekBarStyle { get; set; } = "gradient";      // gradient | solid | neon
    public string ControlBarStyle { get; set; } = "floating";   // floating | docked | compact
    public double HudOpacity { get; set; } = 0.89;              // 0.55 .. 1.00
    public int CornerStyleRadius { get; set; } = 18;            // 6 | 18 | 24
    public double AutoHideSeconds { get; set; } = 3.0;          // 1.5 | 3.0 | 5.0 | 0 (never)
    public bool ShowTopQuickTools { get; set; } = true;
    public bool ShowBottomExtraTools { get; set; } = true;
    public bool ShowVolumePercent { get; set; } = true;
    public bool ShowMediaBadges { get; set; } = true;
    public bool ShowCenterOsd { get; set; } = true;
    public bool ShowHoverPreview { get; set; } = true;
    public bool ShowRemainingTime { get; set; } = false;
    public string MusicBgStyle { get; set; } = "glow";          // glow | oled | gradient
    public string AlbumArtShape { get; set; } = "rounded";      // rounded | sharp | circle
    public bool ShowMusicQuickBar { get; set; } = true;
    public bool ShowShadeVisualizer { get; set; } = true;
    public bool AutoResumePlayback { get; set; } = true;
    public bool AutoPlayNextEpisode { get; set; } = true;
    public int MaxVolumeBoost { get; set; } = 200;              // 100 | 150 | 200
    public bool NormalizeAudio { get; set; } = false;           // ReplayGain / loudness normalizer
    public bool VideoDeinterlace { get; set; } = false;
    public double VideoSharpen { get; set; } = 0.0;             // 0.0 .. 1.0

    public Dictionary<string, string> Shortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Persists all customizable keyboard shortcuts and mouse actions in %LOCALAPPDATA%\AetherPlayer\settings.json
/// with instant live reload (zero restart required).
/// </summary>
public sealed class PlayerSettingsService
{
    public static readonly IReadOnlyList<ShortcutDef> Definitions =
    [
        new("play_pause", "Oynat / Duraklat", "Space"),
        new("fullscreen", "Tam Ekran Aç / Kapa", "F"),
        new("pip_mini", "Mini Oynatıcı (Üstte Tut)", "P"),
        new("sidebar_mode", "Kenar Çubuğu Modu (Sidebar)", "Alt+S"),
        new("window_shade", "WindowShade Şerit Modu (4 Kenar)", "Alt+W"),
        new("mute", "Sesi Sustur / Aç", "M"),
        new("seek_back_short", "Kısa Geri Sar", "Left"),
        new("seek_fwd_short", "Kısa İleri Sar", "Right"),
        new("seek_back_long", "Uzun Geri Sar", "Shift+Left"),
        new("seek_fwd_long", "Uzun İleri Sar", "Shift+Right"),
        new("vol_up", "Sesi Artır (+%5)", "Up"),
        new("vol_down", "Sesi Azalt (-%5)", "Down"),
        new("speed_up", "Hızı Artır (+0.25x)", "OemCloseBrackets"),
        new("speed_down", "Hızı Azalt (-0.25x)", "OemOpenBrackets"),
        new("speed_reset", "Hızı Sıfırla (1.0x)", "Back"),
        new("cycle_sub", "Altyazı Değiştir", "V"),
        new("toggle_dual_sub", "İkincil Altyazıyı Aç / Kapa", "Shift+V"),
        new("sub_delay_minus", "Altyazı Gecikmesi (-50ms)", "G"),
        new("sub_delay_plus", "Altyazı Gecikmesi (+50ms)", "H"),
        new("cycle_audio", "Ses Kanalı Değiştir", "B"),
        new("next_ep", "Sonraki Bölüm", "N"),
        new("prev_ep", "Önceki Bölüm", "Shift+P"),
        new("next_frame", "Kare Kare İleri (+1 Kare)", "OemPeriod"),
        new("ab_loop", "A-B Döngü İşaretle", "L"),
        new("snapshot", "Kayıpsız PNG Kare Yakala", "Shift+S"),
        new("toggle_playlist", "Oynatma Listesi", "Q"),
        new("open_studio", "Ses & Görüntü Stüdyosu", "E"),
        new("open_file", "Dosya Aç", "Ctrl+O"),
        new("open_url", "URL / Yayın Aç (YouTube / M3U8)", "Ctrl+U"),
        new("open_shortcuts", "Kısayol Ayarları", "Ctrl+K"),
        new("add_bookmark", "Sahne Yer İmi Ekle", "Ctrl+B"),
        new("toggle_stats", "Medya İstatistikleri (Stats for Nerds)", "Tab"),
        new("rotate_video", "Videoyu 90° Döndür", "R"),
        new("export_clip", "A-B Aralığını Klip (MP4) Kaydet", "Ctrl+E"),
        new("open_sub_search", "Online Altyazı Ara", "Ctrl+D"),
        new("open_watch_together", "Birlikte İzle (Oda Senkron)", "Ctrl+W")
    ];

    private readonly string _settingsPath;
    public PlayerSettingsData Data { get; private set; } = new();

    public PlayerSettingsService()
    {
        PlayerPaths.EnsureInitializedAndMigrated();
        var dir = PlayerPaths.UserDataDir;
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var parsed = JsonSerializer.Deserialize<PlayerSettingsData>(File.ReadAllText(_settingsPath));
                if (parsed != null) Data = parsed;
            }
        }
        catch { Data = new PlayerSettingsData(); }

        Data.Shortcuts ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Data.DisabledShortcuts = Data.DisabledShortcuts != null
            ? new HashSet<string>(Data.DisabledShortcuts, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Data.EqBands == null || Data.EqBands.Length != 10)
            Data.EqBands = new float[10];
        Data.LastVolume = Math.Clamp(Data.LastVolume, 0, 200);
        Data.SidebarWidth = Math.Clamp(Data.SidebarWidth <= 0 ? 384 : Data.SidebarWidth, 330, 560);
        if (Data.SidebarDockSide != "left" && Data.SidebarDockSide != "right")
            Data.SidebarDockSide = "right";
        if (Data.WindowShadeEdge is not ("top" or "bottom" or "left" or "right"))
            Data.WindowShadeEdge = "top";
        EnsureDefaults();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch { }
    }

    public void ResetDefaults()
    {
        Data.ShortSeekSeconds = 5;
        Data.LongSeekSeconds = 30;
        Data.DoubleClickAction = "fullscreen";
        Data.DoubleClickEnabled = true;
        Data.WheelAction = "volume";
        Data.WheelEnabled = true;
        Data.AutoSkipIntro = false;
        Data.Shortcuts.Clear();
        Data.DisabledShortcuts.Clear();
        EnsureDefaults();
        Save();
    }

    public bool IsShortcutEnabled(string actionId) =>
        Data.DisabledShortcuts == null || !Data.DisabledShortcuts.Contains(actionId);

    public void SetShortcutEnabled(string actionId, bool enabled)
    {
        Data.DisabledShortcuts ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (enabled) Data.DisabledShortcuts.Remove(actionId);
        else Data.DisabledShortcuts.Add(actionId);
        Save();
    }

    private void EnsureDefaults()
    {
        foreach (var def in Definitions)
        {
            if (!Data.Shortcuts.ContainsKey(def.ActionId) || string.IsNullOrWhiteSpace(Data.Shortcuts[def.ActionId]))
                Data.Shortcuts[def.ActionId] = def.DefaultCombo;
        }
    }

    public string GetCombo(string actionId)
    {
        if (Data.Shortcuts.TryGetValue(actionId, out var c) && !string.IsNullOrWhiteSpace(c)) return c;
        var def = Definitions.FirstOrDefault(d => d.ActionId == actionId);
        return def?.DefaultCombo ?? "";
    }

    public static string FormatKeyCombo(ModifierKeys mod, Key key)
    {
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System)
            return "";

        var parts = new List<string>(4);
        if (mod.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mod.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mod.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public static string PrettyCombo(string combo) =>
        (combo ?? "")
            .Replace("OemOpenBrackets", "[")
            .Replace("OemCloseBrackets", "]")
            .Replace("OemPeriod", ".")
            .Replace("OemComma", ",")
            .Replace("Back", "Backspace")
            .Replace("Left", "←")
            .Replace("Right", "→")
            .Replace("Up", "↑")
            .Replace("Down", "↓");

    public bool TryMatchAction(ModifierKeys mod, Key key, out string actionId)
    {
        actionId = "";
        var combo = FormatKeyCombo(mod, key);
        if (string.IsNullOrEmpty(combo)) return false;

        foreach (var kv in Data.Shortcuts)
        {
            if (!IsShortcutEnabled(kv.Key)) continue;
            if (string.Equals(kv.Value, combo, StringComparison.OrdinalIgnoreCase))
            {
                actionId = kv.Key;
                return true;
            }
        }
        return false;
    }
}
