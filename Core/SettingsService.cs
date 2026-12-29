using System.IO;
using System.Text.Json;

namespace AetherV2.Core;

public record ThemePreset(
    string Name,
    string Bg,
    string Surface,
    string Card,
    string Border,
    string Accent1,
    string Accent2,
    string AccentBright,
    string Highlight
);

public class BookmarkItem
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public class WorkspaceDef
{
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Genel";
    public string Icon { get; set; } = "◈";
    public string Color { get; set; } = "#8F95F7";
}

public class ContainerDef
{
    public string Name { get; set; } = "Kişisel";
    public string Icon { get; set; } = "◈";
    public string Color { get; set; } = "#38BDF8";
    public string Theme { get; set; } = "";
}

public class BrowserModeDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Özel Mod";
    public string Icon { get; set; } = "✧";
    public string Theme { get; set; } = ""; // empty = keep user's default theme
    public bool DisableLiveWallpaper { get; set; } = false;
    public bool ShowWarThunderWidgets { get; set; } = true;
    public bool ShowBookmarksBar { get; set; } = true;
    public bool CompactMode { get; set; } = false;
    public bool MuteUiSounds { get; set; } = false;
    public bool EcoMode { get; set; } = false;
    public string TargetWorkspaceId { get; set; } = ""; // empty = don't switch workspace
    public bool FocusBlockerEnabled { get; set; } = false;
    public List<string> FocusBlockDomains { get; set; } = [];
    public bool IsBuiltIn { get; set; } = false;
}

public class NormalModeSnapshot
{
    public string Theme { get; set; } = "Obsidian Graphite";
    public bool ShowBookmarksBar { get; set; } = true;
    public bool CompactMode { get; set; } = false;
    public string SoundPack { get; set; } = "off";
    public bool EcoMode { get; set; } = false;
    public bool NewTabShowWarThunderSales { get; set; } = true;
    public bool NewTabShowWarThunderEvents { get; set; } = true;
    public bool NewTabShowWarThunderProfile { get; set; } = true;
    public bool NewTabShowFreeGames { get; set; } = true;
    public string WorkspaceId { get; set; } = "default";
}

public class UserScriptItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string DomainPattern { get; set; } = "*";
    public string Css { get; set; } = "";
    public string Js { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public class WebPanelItem
{
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "💬";
    public string Url { get; set; } = "";
    public bool MobileMode { get; set; } = false;
    public int ZoomPercent { get; set; } = 100;
    public int VolumePercent { get; set; } = 100;
    public string LastUrl { get; set; } = "";
    public double LastMediaTimeSec { get; set; } = 0;
}

public class NamedSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string WorkspaceName { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public List<SavedTabState> Tabs { get; set; } = [];
}

public class RssFeedItem
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public class ReadingListItem
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string LocalPath { get; set; } = "";
    public string SavedAt { get; set; } = "";
}

public class CustomWidgetItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "Özel Widget";
    public string Icon { get; set; } = "✦";
    public string Kind { get; set; } = "note"; // note | checklist | links | link | countdown | progress | iframe | html
    public string Content { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Size { get; set; } = "md"; // sm | md | lg
    public int HeightPx { get; set; } = 190;
    public string AccentColor { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public class CommandChainItem
{
    public string Name { get; set; } = "";
    public List<string> Actions { get; set; } = [];
}

public class KeywordEngineItem
{
    public string Keyword { get; set; } = "";
    public string Name { get; set; } = "";
    public string UrlTemplate { get; set; } = "";
}

public class SnoozedTabItem
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public long WakeAtUnix { get; set; }
}

public class SiteProfileRule
{
    public int? ZoomPercent { get; set; } // null = default, 50..200
    public int? VolumePercent { get; set; } // null = default, 0..300
    public string DarkModeOverride { get; set; } = "default"; // default | on | off
    public string Camera { get; set; } = "ask"; // ask | allow | deny
    public string Microphone { get; set; } = "ask"; // ask | allow | deny
    public string Notifications { get; set; } = "ask"; // ask | allow | deny

    public bool IsDefault() =>
        !ZoomPercent.HasValue &&
        !VolumePercent.HasValue &&
        DarkModeOverride == "default" &&
        Camera == "ask" &&
        Microphone == "ask" &&
        Notifications == "ask";
}

public class SettingsData
{
    public string Theme { get; set; } = "Obsidian Graphite";
    public string CustomAccent { get; set; } = ""; // empty = theme default
    public string TabStyle { get; set; } = "brave"; // brave | pill | minimal | gx
    public string IconStyle { get; set; } = "fluent"; // fluent | minimal | classic
    public string OmniboxAlign { get; set; } = "left"; // left | center
    public int TabMaxWidth { get; set; } = 210; // 150 | 210 | 260
    public string TabCloseMode { get; set; } = "always"; // always | active_only | hidden
    public string TabCloseBehavior { get; set; } = "mru"; // mru | right | left
    public string TabAccentLine { get; set; } = "top"; // top | bottom | none
    public bool ShowTabHoverPreview { get; set; } = true;
    public int VerticalTabsWidth { get; set; } = 215; // 180 | 220 | 270
    public bool AutoHideTopChrome { get; set; } = false;
    public int DefaultPageZoom { get; set; } = 100; // 80..150
    public bool CustomSlimScrollbar { get; set; } = false;
    public bool SelectionMiniToolbar { get; set; } = true;
    public bool AutoPipOnTabSwitch { get; set; } = false;
    public bool HoverZoomEnabled { get; set; } = false;
    public string BrowserLockPin { get; set; } = "";
    public string LockAlertEmail { get; set; } = "";
    public string LockAlertSmtpHost { get; set; } = "smtp.gmail.com";
    public int LockAlertSmtpPort { get; set; } = 587;
    public string LockAlertSmtpUser { get; set; } = "";
    public string LockAlertSmtpPass { get; set; } = "";
    public string LockAlertWebhookUrl { get; set; } = "";
    public List<SnoozedTabItem> SnoozedTabs { get; set; } = [];
    public string LastSeenReleaseId { get; set; } = "";
    public string LastKnownVersion { get; set; } = "";
    public bool LastShutdownWasClean { get; set; } = true;
    public double UiFontSize { get; set; } = 12.5; // 11.5 | 12.5 | 13.5
    public string CornerStyle { get; set; } = "subtle"; // sharp | subtle | rounded
    public string CustomNewTabCss { get; set; } = "";
    public string UiDensity { get; set; } = "normal"; // compact | normal | comfy
    public int OmniboxRadius { get; set; } = 8; // 4 | 8 | 16
    public string FontFamily { get; set; } = "Segoe UI"; // Segoe UI | Inter | Cascadia Code | Georgia
    public string NewTabStyle { get; set; } = "minimal"; // minimal | aurora | mesh | stars | matrix | waves | constellation | rain | fluid | grid3d | video | wallpaper
    public string NewTabWallpaperUrl { get; set; } = "";
    public string NewTabVideoUrl { get; set; } = "";
    public int NewTabBgOpacity { get; set; } = 68; // 20..100
    public int NewTabBgBlur { get; set; } = 0; // 0..20 px
    public int NewTabBgSaturation { get; set; } = 100; // 0..200 %
    public int NewTabBgHue { get; set; } = 0; // 0..360 deg
    public double NewTabVideoSpeed { get; set; } = 1.0; // 0.25..2.0
    public int NewTabCanvasFps { get; set; } = 60; // 30 | 60 | 120 | 0 (Native Hz)
    public int NewTabVideoVolume { get; set; } = 0; // 0..100 %
    public bool NewTabParallax { get; set; } = true;
    public string ActiveWallpaperId { get; set; } = "";
    public string WallpaperPlaylistMode { get; set; } = "off"; // off | per_newtab
    public List<WallpaperLibraryItem> WallpaperLibrary { get; set; } = [];
    public bool NewTabShowClock { get; set; } = true;
    public string NewTabClockFormat { get; set; } = "24h"; // 24h | 12h
    public bool NewTabClockSeconds { get; set; } = false;
    public bool NewTabShowDate { get; set; } = true;
    public string NewTabClockStyle { get; set; } = "minimal"; // minimal | bold | mono | digital
    public string NewTabGreeting { get; set; } = "";
    public bool NewTabShowStats { get; set; } = true;
    public bool NewTabShowPomodoro { get; set; } = false;
    public bool NewTabShowMediaControl { get; set; } = true;
    public bool NewTabShowTodo { get; set; } = false;
    public bool NewTabShowQuote { get; set; } = false;
    public bool NewTabShowWarThunderSales { get; set; } = true;
    public bool NewTabShowWarThunderEvents { get; set; } = true;
    public bool NewTabShowWarThunderProfile { get; set; } = true;
    public bool NewTabShowFreeGames { get; set; } = true;
    public bool NewTabShowWarThunderSaleCalendar { get; set; } = true;
    public bool NewTabShowGitHubRepos { get; set; } = false;
    public string GitHubReposUsername { get; set; } = "";
    public List<CustomWidgetItem> CustomWidgets { get; set; } = [];
    public string WarThunderNickname { get; set; } = "";
    public string WarThunderWishlist { get; set; } = "";
    public int NewTabTileSize { get; set; } = 104; // 88 | 104 | 124
    public int NewTabTileCols { get; set; } = 5; // 4 | 5 | 6 | 8
    public string NewTabTileStyle { get; set; } = "card"; // card | icon_only | compact
    public bool NewTabUseFavicons { get; set; } = true;
    public int NewTabCardOpacity { get; set; } = 80; // 30..100
    public List<KeywordEngineItem> KeywordSearchEngines { get; set; } =
    [
        new() { Keyword = "@yt", Name = "YouTube", UrlTemplate = "https://www.youtube.com/results?search_query={q}" },
        new() { Keyword = "@gh", Name = "GitHub", UrlTemplate = "https://github.com/search?q={q}" },
        new() { Keyword = "@rd", Name = "Reddit", UrlTemplate = "https://www.reddit.com/search/?q={q}" },
        new() { Keyword = "@wk", Name = "Wikipedia", UrlTemplate = "https://tr.wikipedia.org/w/index.php?search={q}" },
        new() { Keyword = "@tr", Name = "Google TR", UrlTemplate = "https://www.google.com/search?lr=lang_tr&q={q}" },
    ];
    public string CustomBrandTitle { get; set; } = "AETHER";
    public string CustomLogoPath { get; set; } = "";
    public string BackdropMode { get; set; } = "none"; // none | mica | acrylic | mica_alt
    public bool AccentWindowBorder { get; set; } = true;
    public string AnimationStyle { get; set; } = "smooth"; // smooth | spring | instant
    public string SoundPack { get; set; } = "off"; // off | gx | mech | glass
    public int SoundVolume { get; set; } = 60;
    public string TabBarPosition { get; set; } = "top"; // top | bottom | left | right
    public bool AutoCollapseVerticalTabs { get; set; } = false;
    public bool AutoThemeSchedule { get; set; } = false;
    public string DayTheme { get; set; } = "Nordic Frost";
    public string NightTheme { get; set; } = "AMOLED Pitch";
    public int DayStartHour { get; set; } = 8;
    public int NightStartHour { get; set; } = 20;
    public Dictionary<string, string> WorkspaceThemes { get; set; } = [];
    public List<ThemePreset> CustomThemes { get; set; } = [];
    public bool ShowBackForwardBtns { get; set; } = true;
    public bool ShowReloadBtn { get; set; } = true;
    public bool ShowHomeBtn { get; set; } = true;
    public bool ShowTranslateBtn { get; set; } = true;
    public bool ShowStarBtn { get; set; } = true;
    public bool ShowWorkspaceBtn { get; set; } = true;
    public bool ShowShieldsBtn { get; set; } = true;
    public bool ShowMediaCtrlBtn { get; set; } = true;
    public bool ShowVolumeBtn { get; set; } = true;
    public bool ShowMediaPanelBtn { get; set; } = true;
    public bool ShowStatusPill { get; set; } = true;
    public string GestureLeft { get; set; } = "nav_back";
    public string GestureRight { get; set; } = "nav_forward";
    public string GestureDown { get; set; } = "new_tab";
    public string GestureUp { get; set; } = "scroll_top";
    public Dictionary<string, string> CustomShortcuts { get; set; } = [];
    public string SearchEngine { get; set; } = "Google";
    public string StartupMode { get; set; } = "restore"; // restore | speed_dial | home_url
    public string HomeUrl { get; set; } = "https://www.google.com";
    public bool ShowBookmarksBar { get; set; } = true;
    public bool ShowSidebarRail { get; set; } = true;
    public string SidebarPosition { get; set; } = "right"; // right | left | top | bottom
    public bool VerticalTabs { get; set; } = false;
    public bool CompactMode { get; set; } = false;
    public bool ShieldsAdBlock { get; set; } = true;
    public bool ShieldsPopups { get; set; } = true;
    public bool ShieldsAggressivePopups { get; set; } = true;
    public bool ShieldsHttpsOnly { get; set; } = false;
    public List<string> DisabledFilterLists { get; set; } = [];
    public string CustomShieldRules { get; set; } = ContentFilterEngine.DefaultStarterRules;
    public bool CookieBannerBlocker { get; set; } = true;
    public bool StripTrackingParams { get; set; } = true;
    public bool AntiFingerprint { get; set; } = true;
    public bool BlockWebRtcLeak { get; set; } = true;
    public bool SendGpcAndDnt { get; set; } = true;
    public bool StrictRefererPrivacy { get; set; } = true;
    public bool ShieldsPhishingGuard { get; set; } = true;
    public bool BlockBeaconAndPings { get; set; } = true;
    public string TrackingPreventionLevel { get; set; } = "balanced"; // off | basic | balanced | strict
    public string DnsOverHttpsProvider { get; set; } = "system"; // system | cloudflare | quad9 | adguard | google
    public bool ClearDataOnExit { get; set; } = false;
    public bool OfferSavePasswords { get; set; } = true;
    public List<string> NeverSavePasswordDomains { get; set; } = [];
    public bool BlockAutoplay { get; set; } = false;
    public bool ForceDarkModeGlobal { get; set; } = false;
    public List<string> ForceDarkDomains { get; set; } = [];
    public string TranslateTargetLang { get; set; } = "tr";
    public List<string> AlwaysTranslateDomains { get; set; } = [];
    public List<string> DisabledShieldDomains { get; set; } = [];
    public List<string> InstalledExtensionPaths { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> SitePermissions { get; set; } = [];
    public Dictionary<string, SiteProfileRule> SiteProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WorkspaceDef> Workspaces { get; set; } =
    [
        new() { Id = "default", Name = "Genel", Icon = "◈", Color = "#8F95F7" },
        new() { Id = "work", Name = "İş / Okul", Icon = "⟐", Color = "#38BDF8" },
        new() { Id = "media", Name = "Medya", Icon = "◇", Color = "#F472B6" },
        new() { Id = "gaming", Name = "Oyun", Icon = "❖", Color = "#FA1E4E" },
    ];
    public string ActiveWorkspaceId { get; set; } = "default";
    public string ActiveBrowserModeId { get; set; } = "";
    public NormalModeSnapshot? SavedNormalMode { get; set; }
    public bool ModesMigratedNoNormalV1 { get; set; } = false;
    public List<BrowserModeDef> BrowserModes { get; set; } = CreateDefaultBrowserModes();

    public static List<BrowserModeDef> CreateDefaultBrowserModes() =>
    [
        new()
        {
            Id = "work", Name = "İş / Ofis", Icon = "⟐", Theme = "Obsidian Graphite",
            DisableLiveWallpaper = true, ShowWarThunderWidgets = false, ShowBookmarksBar = false,
            CompactMode = false, MuteUiSounds = true, EcoMode = false, TargetWorkspaceId = "work",
            FocusBlockerEnabled = true,
            FocusBlockDomains = ["youtube.com", "twitch.tv", "instagram.com", "tiktok.com", "x.com", "reddit.com", "kick.com"],
            IsBuiltIn = false
        },
        new()
        {
            Id = "fun", Name = "Eğlence / Oyun", Icon = "❖", Theme = "Opera GX Red",
            DisableLiveWallpaper = false, ShowWarThunderWidgets = true, ShowBookmarksBar = true,
            CompactMode = false, MuteUiSounds = false, EcoMode = true, TargetWorkspaceId = "gaming",
            FocusBlockerEnabled = false, IsBuiltIn = false
        },
        new()
        {
            Id = "custom", Name = "Kişisel Modum", Icon = "✧", Theme = "Tokyo Night",
            DisableLiveWallpaper = false, ShowWarThunderWidgets = true, ShowBookmarksBar = true,
            CompactMode = false, MuteUiSounds = false, EcoMode = false, TargetWorkspaceId = "",
            FocusBlockerEnabled = false, IsBuiltIn = false
        },
    ];
    public List<ContainerDef> Containers { get; set; } =
    [
        new() { Name = "Kişisel", Icon = "◈", Color = "#38BDF8" },
        new() { Name = "İş", Icon = "⟐", Color = "#A855F7" },
        new() { Name = "Okul", Icon = "◇", Color = "#34D399" },
        new() { Name = "Oyun", Icon = "❖", Color = "#F43F5E" },
        new() { Name = "Alışveriş", Icon = "⬡", Color = "#FB923C" },
    ];
    public List<WebPanelItem> WebPanels { get; set; } =
    [
        new() { Name = "WhatsApp", Icon = "W", Url = "https://web.whatsapp.com" },
        new() { Name = "Discord", Icon = "D", Url = "https://discord.com/app" },
        new() { Name = "Spotify", Icon = "♪", Url = "https://open.spotify.com" },
        new() { Name = "YouTube", Icon = "▶", Url = "https://www.youtube.com" },
        new() { Name = "YT Music", Icon = "♫", Url = "https://music.youtube.com" },
        new() { Name = "ChatGPT", Icon = "◈", Url = "https://chatgpt.com" },
    ];
    public bool WebPanelsYouTubeSeeded { get; set; } = false;
    public bool GlyphsRefinedV1 { get; set; } = false;
    public int WebPanelWidth { get; set; } = 410;
    public double WindowWidth { get; set; } = 1380;
    public double WindowHeight { get; set; } = 860;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; } = false;
    public List<UserScriptItem> UserScripts { get; set; } = [];
    public List<NamedSession> SavedSessions { get; set; } = [];
    public List<RssFeedItem> RssFeeds { get; set; } =
    [
        new() { Title = "Hacker News", Url = "https://hnrss.org/frontpage" },
        new() { Title = "The Verge", Url = "https://www.theverge.com/rss/index.xml" },
    ];
    public List<ReadingListItem> ReadingList { get; set; } = [];
    public List<CommandChainItem> CommandChains { get; set; } =
    [
        new() { Name = "Odak Modu (Compact + Karanlık + RAM Temizle)", Actions = ["compact_on", "sleep_bg"] },
        new() { Name = "Araştırma Düzeni (Split View + Notlar)", Actions = ["split_view", "open_notes"] },
    ];
    public string AiProvider { get; set; } = "web_ai"; // web_ai | gemini | groq | openai_compat | ollama
    public string AiEndpoint { get; set; } = "http://localhost:11434/api/generate";
    public string AiModel { get; set; } = "gemini-2.5-flash";
    public string AiApiKey { get; set; } = "";
    public string AiSystemPrompt { get; set; } = "";
    public string AiWebService { get; set; } = "chatgpt"; // chatgpt | gemini | claude | deepseek | perplexity | grok | copilot
    public string AiGeminiKey { get; set; } = "";
    public string AiGroqKey { get; set; } = "";
    public string AiCustomKey { get; set; } = "";
    public string AiCustomBaseUrl { get; set; } = "https://openrouter.ai/api/v1";
    public double AiTemperature { get; set; } = 0.7;
    public string AiPersona { get; set; } = "default"; // default | coder | researcher | translator | concise

    // Eco / Low-RAM & GPU Preference (Intel Iris Xe / Power Saving / Zero GPU)
    public bool EcoMode { get; set; } = false;
    public bool AutoGameModeEnabled { get; set; } = true;
    public List<string> CustomGameProcesses { get; set; } = [];
    public bool SponsorBlockEnabled { get; set; } = true;
    public bool AutoSuspendBackgroundTabs { get; set; } = true;
    public bool SuspendOnMinimize { get; set; } = true;
    public string GpuPreference { get; set; } = "low_power"; // auto | low_power (Intel Iris Xe) | no_gpu

    // v2.25.0 Power Suite: Anti-Fingerprinting, Clean URLs, Mouse Gestures, Search Keywords, Site CSS Boosts, Keybindings, Hover Preview
    public bool AntiFingerprintingEnabled { get; set; } = true;
    public List<string> FingerprintAllowlist { get; set; } = [];
    public bool CleanTrackingUrlsEnabled { get; set; } = true;
    public bool MouseGesturesEnabled { get; set; } = true;
    public bool TabHoverPreviewEnabled { get; set; } = true;
    public Dictionary<string, string> SearchKeywords { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yt"] = "https://www.youtube.com/results?search_query=%s",
        ["gh"] = "https://github.com/search?q=%s",
        ["w"] = "https://tr.wikipedia.org/wiki/Special:Search?search=%s",
        ["tr"] = "https://translate.google.com/?sl=auto&tl=tr&text=%s&op=translate",
        ["r"] = "https://www.reddit.com/search/?q=%s",
        ["g"] = "https://www.google.com/search?q=%s",
        ["ddg"] = "https://duckduckgo.com/?q=%s",
        ["maps"] = "https://www.google.com/maps/search/%s"
    };
    public Dictionary<string, string> SiteCustomCss { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomKeybindings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string DownloadsDir { get; set; } = "";
    public string DirVideos { get; set; } = "";
    public string DirMusic { get; set; } = "";
    public string DirManhwa { get; set; } = "";
    public string DirEbooks { get; set; } = "";
    public bool AskDownloadLocation { get; set; } = false;
    public bool OpenDownloadsInAetherPlayer { get; set; } = true;
    public string DefaultVideoQuality { get; set; } = "best"; // best | 2160 | 1080 | 720 | 480 | 360
    public int IdmSpeedLimitKBps { get; set; } = 0; // 0 = unlimited, 2048 = 2 MB/s, 5120 = 5 MB/s, 10240 = 10 MB/s
    public string GitHubUpdateRepo { get; set; } = "MrGazMask26/AetherBrowser";
    public string CloudSyncTokenProtected { get; set; } = "";
    public string CloudSyncGistId { get; set; } = "";
    public string CloudSyncLastUtc { get; set; } = "";
    public string SyncFolderPath { get; set; } = "";
    public bool AutoSyncOnStartStop { get; set; } = false;
    public string SyncPassphraseProtected { get; set; } = "";
    public string FolderSyncLastUtc { get; set; } = "";
    public string UiLanguage { get; set; } = "auto"; // auto | tr | en | de | es | fr | ru
    public bool AutoDownloadSubtitles { get; set; } = true;
    public bool ShowIdmVideoBadge { get; set; } = true;
    public string SubtitleLangs { get; set; } = "tr,en";
    public int ParallelFragments { get; set; } = 12;
    public bool ManhwaPackCbz { get; set; } = true;
    public bool ManhwaDeleteRaw { get; set; } = true;
    public int MediaCenterWidth { get; set; } = 430;
    public bool MediaCenterShowLog { get; set; } = true;
    public bool MediaCenterAutoOpenOnDownload { get; set; } = true;
    public bool MediaCenterCompactCards { get; set; } = false;
    public int AutoSleepMinutes { get; set; } = 15; // 0 = off, or custom minutes (1..240)
    public string SleepMemoryPreset { get; set; } = "balanced"; // off | balanced | aggressive | ultra | custom
    public int SleepMaxAwakeTabs { get; set; } = 0; // 0 = unlimited, or max live tabs before sleeping oldest
    public bool SleepOnStartup { get; set; } = true;
    public bool SleepProtectAudioTabs { get; set; } = true;
    public bool SleepProtectPinnedTabs { get; set; } = true;
    public bool SleepProtectActiveWorkspace { get; set; } = false;
    public bool AutoSleepInactiveWorkspaces { get; set; } = false;
    public bool SleepFadeVisual { get; set; } = true;
    public List<string> NeverSleepDomains { get; set; } =
    [
        "open.spotify.com",
        "music.youtube.com",
        "web.whatsapp.com",
        "discord.com"
    ];
    public int TotalAdsBlocked { get; set; } = 0;
    public List<BookmarkItem> Bookmarks { get; set; } =
    [
        new() { Title = "YouTube", Url = "https://www.youtube.com" },
        new() { Title = "Spotify", Url = "https://open.spotify.com" },
        new() { Title = "AsuraScans", Url = "https://asuracomic.net" },
        new() { Title = "Google", Url = "https://www.google.com" },
    ];
    public bool SpeedDialInitialized { get; set; } = false;
    public List<BookmarkItem> SpeedDialItems { get; set; } = [];
}

public class SavedNavEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
}

public class SavedClosedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string ContainerName { get; set; } = "";
    public string GroupName { get; set; } = "";
    public string GroupColor { get; set; } = "";
    public string WorkspaceId { get; set; } = "default";
    public int OriginalIndex { get; set; }
    public long ClosedAtUnix { get; set; }
}

public class SavedTabState
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsPinned { get; set; }
    public string GroupName { get; set; } = "";
    public string GroupColor { get; set; } = "";
    public string WorkspaceId { get; set; } = "default";
    public string ContainerName { get; set; } = "";
    public List<SavedNavEntry> NavHistory { get; set; } = [];
    public int NavHistoryIndex { get; set; } = -1;
}

public class SessionData
{
    public List<string> Tabs { get; set; } = [];
    public List<SavedTabState> RichTabs { get; set; } = [];
    public int ActiveIndex { get; set; } = 0;
    public List<SavedClosedTab> ClosedTabs { get; set; } = [];
}

public class SessionSnapshot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Reason { get; set; } = "Önceki Oturum";
    public string AppVersion { get; set; } = "";
    public long SavedAtUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public int ActiveIndex { get; set; } = 0;
    public List<SavedTabState> Tabs { get; set; } = [];
}

public class SettingsService
{
    public static readonly Dictionary<string, string> SearchEngines = new()
    {
        ["Google"] = "https://www.google.com/search?q={q}",
        ["Brave Search"] = "https://search.brave.com/search?q={q}",
        ["DuckDuckGo"] = "https://duckduckgo.com/?q={q}",
        ["Bing"] = "https://www.bing.com/search?q={q}",
        ["Yandex"] = "https://yandex.com/search/?text={q}",
        ["Startpage"] = "https://www.startpage.com/sp/search?query={q}",
    };

    public static readonly Dictionary<string, ThemePreset> Themes = new()
    {
        ["Obsidian Graphite"] = new("Obsidian Graphite", "#0E1014", "#15181E", "#1D212A", "#282D38", "#5B76A8", "#748EC0", "#7E9AD0", "#A5B8DC"),
        ["Velvet Noir"] = new("Velvet Noir", "#0B0914", "#140E24", "#1E1136", "#2E1C4E", "#5E3B9E", "#8B6AD1", "#9B7BE0", "#BFA6F5"),
        ["Cyber Glow"] = new("Cyber Glow", "#050505", "#0E0C14", "#171324", "#2D1F4A", "#7C3AED", "#A855F7", "#A855F7", "#C084FC"),
        ["Cosmic Smoke"] = new("Cosmic Smoke", "#0F0C1D", "#1B1330", "#3B1E54", "#4D2C6B", "#7E5CAD", "#9E7FCF", "#A584D4", "#CBB6EB"),
        ["Arc Ink"] = new("Arc Ink", "#0C0F14", "#131720", "#1B212E", "#273042", "#6378B8", "#7B90CF", "#8EA3E0", "#B4C3F0"),
        ["Warm Charcoal"] = new("Warm Charcoal", "#121110", "#1A1816", "#23201D", "#322E2A", "#B89A6E", "#C9AE85", "#D4BC96", "#E5D3B3"),
        ["Nordic Matte"] = new("Nordic Matte", "#141820", "#1B212B", "#232B38", "#303A4B", "#6B96BA", "#81A9CA", "#8FB7D6", "#B3D0E6"),
        ["Brave Nightly"] = new("Brave Nightly", "#12141A", "#1E2029", "#262936", "#323648", "#737ADE", "#A855F7", "#8F95F7", "#C084FC"),
        ["Opera GX Red"] = new("Opera GX Red", "#0D0B12", "#16121F", "#211B2E", "#3A233C", "#FA1E4E", "#FF477E", "#FF2E63", "#FF7597"),
        ["Obsidian Indigo"] = new("Obsidian Indigo", "#0B0E15", "#111521", "#161C2C", "#242D45", "#5B54F0", "#7C3AED", "#818CF8", "#38BDF8"),
        ["AMOLED Pitch"] = new("AMOLED Pitch", "#000000", "#0A0A0E", "#14141C", "#232330", "#6B7280", "#9CA3AF", "#9CA3AF", "#D1D5DB"),
        ["Catppuccin Mocha"] = new("Catppuccin Mocha", "#11111B", "#1E1E2E", "#2A2B3D", "#45475A", "#CBA6F7", "#F5C2E7", "#B4BEFE", "#89DCEB"),
        ["Tokyo Night"] = new("Tokyo Night", "#16161E", "#1A1B26", "#24283B", "#3B4261", "#7AA2F7", "#BB9AF7", "#7DCFFF", "#BB9AF7"),
        ["Dracula Pro"] = new("Dracula Pro", "#1E1F29", "#282A36", "#343746", "#44475A", "#BD93F9", "#FF79C6", "#BD93F9", "#8BE9FD"),
        ["Sakura Velvet"] = new("Sakura Velvet", "#130D14", "#1D1420", "#2A1D2E", "#422E47", "#D9779B", "#E58EAA", "#ECACC2", "#F4CAD8"),
        ["Brave Sunset"] = new("Brave Sunset", "#0E0C10", "#17131A", "#201A24", "#362B3D", "#D97736", "#E05A47", "#E89255", "#F0B96B"),
        ["Cyber Emerald"] = new("Cyber Emerald", "#091012", "#0F191D", "#152329", "#233942", "#10B981", "#06B6D4", "#34D399", "#22D3EE"),
        ["Nordic Frost"] = new("Nordic Frost", "#0C1118", "#131B26", "#1A2534", "#2B3B52", "#3888B8", "#5A9EC7", "#6EB3DC", "#9DD0ED"),
    };

    public static readonly (string Name, string Hex)[] AccentSwatches =
    [
        ("Tema Varsayılanı", ""),
        ("Brave Blurple", "#737ADE"),
        ("Neon Mor", "#A855F7"),
        ("Gül Pembe", "#EC4899"),
        ("Günbatımı Turuncu", "#F97316"),
        ("Zümrüt Yeşil", "#10B981"),
        ("Buz Mavisi", "#38BDF8"),
        ("Altın Sarı", "#FBBF24"),
        ("Kızıl", "#F43F5E"),
    ];

    public string ProfileDir { get; }
    public string WebView2ProfileDir { get; }
    public string SettingsPath { get; }
    public string SessionPath { get; }
    public string SessionSnapshotsPath { get; }
    public string HistoryDbPath { get; }
    public string FaviconCacheDir { get; }
    public string NewTabHtmlPath { get; }
    public string SettingsHtmlPath { get; }
    public SettingsData Data { get; private set; } = new();

    public SettingsService()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profName = PowerSuiteService.ActiveProfileName;
        ProfileDir = string.IsNullOrWhiteSpace(profName) || profName.Equals("Default", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(localApp, "AetherV2", "profile_data")
            : Path.Combine(localApp, "AetherV2", "profiles", profName);
        WebView2ProfileDir = Path.Combine(ProfileDir, "webview2_profile");
        SettingsPath = Path.Combine(ProfileDir, "settings.json");
        SessionPath = Path.Combine(ProfileDir, "session.json");
        SessionSnapshotsPath = Path.Combine(ProfileDir, "session_snapshots.json");
        HistoryDbPath = Path.Combine(ProfileDir, "history.db");
        FaviconCacheDir = Path.Combine(ProfileDir, "favicons");
        NewTabHtmlPath = Path.Combine(ProfileDir, "newtab.html");
        SettingsHtmlPath = Path.Combine(ProfileDir, "settings.html");

        Directory.CreateDirectory(ProfileDir);
        Directory.CreateDirectory(WebView2ProfileDir);
        Directory.CreateDirectory(FaviconCacheDir);
        LocalDataCrypto.Initialize(ProfileDir);

        Load();
        EnsureDownloadDirs();
    }

    public void EnsureDownloadDirs()
    {
        var defaultDl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Aether");
        if (string.IsNullOrWhiteSpace(Data.DownloadsDir)) Data.DownloadsDir = defaultDl;
        if (string.IsNullOrWhiteSpace(Data.DirVideos)) Data.DirVideos = Path.Combine(Data.DownloadsDir, "Videolar");
        if (string.IsNullOrWhiteSpace(Data.DirMusic)) Data.DirMusic = Path.Combine(Data.DownloadsDir, "Muzik");
        if (string.IsNullOrWhiteSpace(Data.DirManhwa)) Data.DirManhwa = Path.Combine(Data.DownloadsDir, "Manhwa");
        if (string.IsNullOrWhiteSpace(Data.DirEbooks)) Data.DirEbooks = Path.Combine(Data.DownloadsDir, "E-Kitap");
    }

    public void ResetDownloadDirsToDefault()
    {
        var defaultDl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Aether");
        Data.DownloadsDir = defaultDl;
        Data.DirVideos = Path.Combine(defaultDl, "Videolar");
        Data.DirMusic = Path.Combine(defaultDl, "Muzik");
        Data.DirManhwa = Path.Combine(defaultDl, "Manhwa");
        Data.DirEbooks = Path.Combine(defaultDl, "E-Kitap");
        Save();
    }

    public string ResolveDownloadDirForFile(string fileName)
    {
        EnsureDownloadDirs();
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".ts" => Data.DirVideos,
            ".mp3" or ".m4a" or ".flac" or ".ogg" or ".opus" or ".wav" or ".aac" => Data.DirMusic,
            ".cbz" or ".cbr" => Data.DirManhwa,
            ".epub" or ".pdf" or ".mobi" => Data.DirEbooks,
            _ => Data.DownloadsDir
        };
    }

    public static bool ThemeExists(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (Themes.ContainsKey(name)) return true;
        return App.Settings?.Data.CustomThemes?.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
    }

    public static ThemePreset GetTheme(string name)
    {
        if (Themes.TryGetValue(name, out var t)) return t;
        var custom = App.Settings?.Data.CustomThemes.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return custom ?? Themes["Brave Nightly"];
    }

    public string BuildSearchUrl(string query)
    {
        var q = (query ?? "").Trim();
        int sp = q.IndexOf(' ');
        if (sp > 0)
        {
            var kw = q[..sp].Trim();
            var rest = q[(sp + 1)..].Trim();
            var match = Data.KeywordSearchEngines.FirstOrDefault(k => k.Keyword.Equals(kw, StringComparison.OrdinalIgnoreCase));
            if (match != null && !string.IsNullOrWhiteSpace(match.UrlTemplate))
                return match.UrlTemplate.Replace("{q}", Uri.EscapeDataString(rest));
        }
        var tpl = SearchEngines.TryGetValue(Data.SearchEngine, out var v) ? v : SearchEngines["Google"];
        return tpl.Replace("{q}", Uri.EscapeDataString(q));
    }

    public bool IsBookmarked(string url) =>
        Data.Bookmarks.Any(b => string.Equals(b.Url.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

    public bool ToggleBookmark(string title, string url)
    {
        var existing = Data.Bookmarks.FirstOrDefault(b =>
            string.Equals(b.Url.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            Data.Bookmarks.Remove(existing);
            Save();
            return false;
        }
        Data.Bookmarks.Add(new BookmarkItem { Title = string.IsNullOrWhiteSpace(title) ? url : title, Url = url });
        Save();
        return true;
    }

    public void Load()
    {
        bool dirty = false;
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = LocalDataCrypto.ReadDecryptedText(SettingsPath, out bool wasPlain);
                var parsed = JsonSerializer.Deserialize<SettingsData>(json);
                if (parsed != null)
                {
                    // Re-wrap dictionaries with OrdinalIgnoreCase (System.Text.Json deserializes case-sensitive by default)
                    parsed.SiteProfiles = parsed.SiteProfiles != null
                        ? new Dictionary<string, SiteProfileRule>(parsed.SiteProfiles, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, SiteProfileRule>(StringComparer.OrdinalIgnoreCase);
                    parsed.SearchKeywords = parsed.SearchKeywords != null
                        ? new Dictionary<string, string>(parsed.SearchKeywords, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    parsed.SiteCustomCss = parsed.SiteCustomCss != null
                        ? new Dictionary<string, string>(parsed.SiteCustomCss, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    parsed.CustomKeybindings = parsed.CustomKeybindings != null
                        ? new Dictionary<string, string>(parsed.CustomKeybindings, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    Data = parsed;
                }
                if (wasPlain) dirty = true; // Auto-upgrade legacy plaintext settings.json to AES-256-GCM
            }
        }
        catch (Exception ex)
        {
            // Never continue with defaults after a protected settings file failed to decrypt:
            // the migration/default save below would otherwise overwrite the user's ciphertext.
            try
            {
                if (File.Exists(SettingsPath) && LocalDataCrypto.IsEncryptedText(File.ReadAllText(SettingsPath, System.Text.Encoding.UTF8)))
                    throw new InvalidOperationException("Şifreli Aether ayarları açılamadı. Profil verilerini korumak için başlatma durduruldu; settings.json ve aether_master.key dosyalarını silmeyin.", ex);
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }
        if (Data.Containers == null || Data.Containers.Count == 0)
        {
            Data.Containers =
            [
                new() { Name = "Kişisel", Icon = "👤", Color = "#38BDF8" },
                new() { Name = "İş", Icon = "💼", Color = "#A855F7" },
                new() { Name = "Okul", Icon = "🎓", Color = "#34D399" },
                new() { Name = "Oyun", Icon = "🎮", Color = "#F43F5E" },
                new() { Name = "Alışveriş", Icon = "🛒", Color = "#FB923C" },
            ];
            dirty = true;
        }
        if (!Data.WebPanelsYouTubeSeeded)
        {
            Data.WebPanels ??= [];
            if (!Data.WebPanels.Any(p => p.Url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) && !p.Url.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase)))
                Data.WebPanels.Add(new WebPanelItem { Name = "YouTube", Icon = "▶", Url = "https://www.youtube.com" });
            if (!Data.WebPanels.Any(p => p.Url.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase)))
                Data.WebPanels.Add(new WebPanelItem { Name = "YT Music", Icon = "🎧", Url = "https://music.youtube.com" });
            Data.WebPanelsYouTubeSeeded = true;
            dirty = true;
        }
        Data.BrowserModes ??= [];
        if (!Data.ModesMigratedNoNormalV1)
        {
            // Remove legacy "normal" built-in mode; users manage their own custom modes and can reset via dedicated button
            int removed = Data.BrowserModes.RemoveAll(m => m.Id.Equals("normal", StringComparison.OrdinalIgnoreCase));
            foreach (var m in Data.BrowserModes) m.IsBuiltIn = false;
            if (Data.BrowserModes.Count == 0)
                Data.BrowserModes = SettingsData.CreateDefaultBrowserModes();
            if (string.Equals(Data.ActiveBrowserModeId, "normal", StringComparison.OrdinalIgnoreCase))
                Data.ActiveBrowserModeId = "";
            Data.SavedNormalMode = null;
            Data.ModesMigratedNoNormalV1 = true;
            dirty = true;
            _ = removed;
        }
        if (!string.IsNullOrWhiteSpace(Data.ActiveBrowserModeId) &&
            !Data.BrowserModes.Any(m => m.Id.Equals(Data.ActiveBrowserModeId, StringComparison.OrdinalIgnoreCase)))
        {
            Data.ActiveBrowserModeId = "";
            dirty = true;
        }
        if (string.IsNullOrWhiteSpace(Data.GitHubUpdateRepo))
        {
            Data.GitHubUpdateRepo = "MrGazMask26/AetherBrowser";
            dirty = true;
        }
        if (!Data.GlyphsRefinedV1)
        {
            static string RefineIcon(string? ic, string fallback) => ic switch
            {
                "🌐" => "◈", "💼" => "⟐", "🎬" => "◇", "🎮" => "❖", "✨" => "✧",
                "👤" => "◈", "🎓" => "◇", "🛒" => "⬡", "📦" => "◈",
                "💬" => "W", "🎵" => "♪", "🎧" => "♫", "🤖" => "◈",
                "✈" => "T", "📷" => "I", "🟣" => "T", "📝" => "N",
                null or "" => fallback,
                _ => ic
            };
            foreach (var w in Data.Workspaces) w.Icon = RefineIcon(w.Icon, "◈");
            foreach (var c in Data.Containers) c.Icon = RefineIcon(c.Icon, "◈");
            foreach (var m in Data.BrowserModes) m.Icon = RefineIcon(m.Icon, "◇");
            foreach (var p in Data.WebPanels) p.Icon = RefineIcon(p.Icon, "◈");
            Data.GlyphsRefinedV1 = true;
            dirty = true;
        }
        if (dirty) Save();
    }

    public BrowserModeDef? GetActiveBrowserMode()
    {
        if (string.IsNullOrWhiteSpace(Data.ActiveBrowserModeId)) return null;
        return Data.BrowserModes?.FirstOrDefault(m => m.Id.Equals(Data.ActiveBrowserModeId, StringComparison.OrdinalIgnoreCase));
    }

    public ContainerDef GetContainerDef(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return new ContainerDef { Name = "", Icon = "📦", Color = "#38BDF8" };
        var found = Data.Containers?.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (found != null) return found;
        return new ContainerDef { Name = name, Icon = "📦", Color = "#38BDF8" };
    }

    private static readonly object SettingsSaveLock = new();

    public void Save()
    {
        lock (SettingsSaveLock)
        {
            try
            {
                var json = JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true });
                LocalDataCrypto.WriteEncryptedTextAtomic(SettingsPath, json);
            }
            catch { }
        }
    }

    public SessionData LoadSession()
    {
        try
        {
            if (File.Exists(SessionPath))
            {
                var json = LocalDataCrypto.ReadDecryptedText(SessionPath, out bool wasPlain);
                var parsed = JsonSerializer.Deserialize<SessionData>(json);
                if (parsed != null)
                {
                    if (wasPlain)
                        try { LocalDataCrypto.WriteEncryptedTextAtomic(SessionPath, json); } catch { }
                    return parsed;
                }
            }
        }
        catch { }
        return new SessionData();
    }

    public bool IsShieldsEnabledForHost(string host)
    {
        if (!Data.ShieldsAdBlock) return false;
        var h = (host ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith("www.")) h = h[4..];
        if (string.IsNullOrEmpty(h)) return true;
        return !Data.DisabledShieldDomains.Any(d => string.Equals(d, h, StringComparison.OrdinalIgnoreCase));
    }

    public bool ToggleShieldsForHost(string host)
    {
        var h = (host ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith("www.")) h = h[4..];
        if (string.IsNullOrEmpty(h)) return Data.ShieldsAdBlock;
        var idx = Data.DisabledShieldDomains.FindIndex(d => string.Equals(d, h, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            Data.DisabledShieldDomains.RemoveAt(idx);
            Save();
            return true;
        }
        Data.DisabledShieldDomains.Add(h);
        Save();
        return false;
    }

    public void SaveSession(IEnumerable<SavedTabState> richTabs, int activeIndex, IEnumerable<SavedClosedTab>? closedTabs = null)
    {
        try
        {
            var list = richTabs.ToList();
            var s = new SessionData
            {
                Tabs = list.Select(t => t.Url).ToList(),
                RichTabs = list,
                ActiveIndex = activeIndex,
                ClosedTabs = closedTabs?.ToList() ?? []
            };
            LocalDataCrypto.WriteEncryptedTextAtomic(SessionPath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
            if (list.Count > 0)
                SaveSessionSnapshot("Otomatik Yedek", list, activeIndex, replaceLive: true);
        }
        catch { }
    }

    public List<SessionSnapshot> LoadSessionSnapshots()
    {
        try
        {
            if (File.Exists(SessionSnapshotsPath))
            {
                var json = LocalDataCrypto.ReadDecryptedText(SessionSnapshotsPath, out _);
                return JsonSerializer.Deserialize<List<SessionSnapshot>>(json) ?? [];
            }
        }
        catch { }
        return [];
    }

    public void SaveSessionSnapshot(string reason, IEnumerable<SavedTabState> tabs, int activeIndex, bool replaceLive = false)
    {
        try
        {
            var validTabs = tabs.Where(t => !string.IsNullOrWhiteSpace(t.Url) && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
            if (validTabs.Count == 0) return;

            var list = LoadSessionSnapshots();
            var curVer = typeof(SettingsService).Assembly.GetName().Version?.ToString(3) ?? "2.38.0";

            if (replaceLive && list.Count > 0 && list[0].Reason == "Otomatik Yedek" && list[0].AppVersion == curVer)
            {
                list[0].Tabs = validTabs;
                list[0].ActiveIndex = Math.Clamp(activeIndex, 0, validTabs.Count - 1);
                list[0].SavedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }
            else
            {
                // Avoid duplicate consecutive snapshot with identical URLs & reason
                if (list.Count > 0 &&
                    list[0].Reason == reason &&
                    list[0].Tabs.Select(x => x.Url).SequenceEqual(validTabs.Select(x => x.Url), StringComparer.OrdinalIgnoreCase))
                {
                    list[0].SavedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                }
                else
                {
                    list.Insert(0, new SessionSnapshot
                    {
                        Reason = reason,
                        AppVersion = curVer,
                        SavedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                        ActiveIndex = Math.Clamp(activeIndex, 0, validTabs.Count - 1),
                        Tabs = validTabs
                    });
                }
            }

            if (list.Count > 12) list = list.Take(12).ToList();
            LocalDataCrypto.WriteEncryptedTextAtomic(SessionSnapshotsPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void DeleteSessionSnapshot(string id)
    {
        try
        {
            var list = LoadSessionSnapshots();
            if (list.RemoveAll(x => x.Id == id) > 0)
                LocalDataCrypto.WriteEncryptedTextAtomic(SessionSnapshotsPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void EnsureSpeedDialInitialized()
    {
        if (Data.SpeedDialInitialized) return;
        Data.SpeedDialInitialized = true;
        if (Data.SpeedDialItems.Count == 0 && Data.Bookmarks.Count > 0)
        {
            foreach (var b in Data.Bookmarks.Take(6))
                Data.SpeedDialItems.Add(new BookmarkItem { Title = b.Title, Url = b.Url });
        }
        Save();
    }

    public string WriteSpeedDialHtml(bool advancePlaylist = false)
    {
        var t = GetTheme(Data.Theme);
        var acc1 = !string.IsNullOrWhiteSpace(Data.CustomAccent) ? Data.CustomAccent : t.Accent1;
        var accBright = !string.IsNullOrWhiteSpace(Data.CustomAccent) ? Data.CustomAccent : t.AccentBright;
        var font = string.IsNullOrWhiteSpace(Data.FontFamily) ? "Segoe UI" : Data.FontFamily;
        var brand = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(Data.CustomBrandTitle) ? "AETHER" : Data.CustomBrandTitle);
        int tileSz = Math.Clamp(Data.NewTabTileSize, 82, 136);
        string cardAlphaHex = Math.Clamp((int)(Data.NewTabCardOpacity / 100.0 * 255), 40, 255).ToString("X2");

        string StageLocalOrWebMediaSrc(string raw, string stagedPrefix)
        {
            var s = (raw ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(s)) return "";
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return s;

            // Convert file:/// URI to local path if needed
            string localPath = s;
            if (s.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(s, UriKind.Absolute, out var fu))
                localPath = fu.LocalPath;

            try
            {
                if (File.Exists(localPath))
                {
                    var ext = Path.GetExtension(localPath);
                    if (string.IsNullOrWhiteSpace(ext)) ext = stagedPrefix.Contains("video") ? ".mp4" : ".jpg";
                    var stagedName = $"{stagedPrefix}{ext.ToLowerInvariant()}";
                    var stagedFull = Path.Combine(ProfileDir, stagedName);
                    // Clean up any stale staged files with a different extension (e.g. old bg_video.mp4 after switching to .gif)
                    try
                    {
                        foreach (var oldFile in Directory.GetFiles(ProfileDir, $"{stagedPrefix}.*"))
                        {
                            if (!Path.GetFileName(oldFile).Equals(stagedName, StringComparison.OrdinalIgnoreCase))
                                File.Delete(oldFile);
                        }
                    }
                    catch { }
                    // Only copy if source is newer or different size (fast, avoids re-copying 20MB video every time!)
                    var srcInfo = new FileInfo(localPath);
                    bool needCopy = !File.Exists(stagedFull) ||
                                    new FileInfo(stagedFull).Length != srcInfo.Length ||
                                    File.GetLastWriteTimeUtc(stagedFull) < srcInfo.LastWriteTimeUtc;
                    if (needCopy && !Path.GetFullPath(localPath).Equals(Path.GetFullPath(stagedFull), StringComparison.OrdinalIgnoreCase))
                        File.Copy(localPath, stagedFull, overwrite: true);
                    // Relative path inside same directory as newtab.html = 100% immune to cross-folder file:// restrictions & spaces!
                    return $"{stagedName}?v={srcInfo.LastWriteTimeUtc.Ticks}";
                }
            }
            catch { }
            return s;
        }

        double bgOp = Math.Clamp(Data.NewTabBgOpacity, 20, 100) / 100.0;
        int bgBlur = Math.Clamp(Data.NewTabBgBlur, 0, 20);
        int bgSat = Math.Clamp(Data.NewTabBgSaturation, 0, 200);
        int bgHue = Math.Clamp(Data.NewTabBgHue, 0, 360);
        double vidSpeed = Math.Clamp(Data.NewTabVideoSpeed, 0.25, 2.0);
        double vidVol = Math.Clamp(Data.NewTabVideoVolume, 0, 100) / 100.0;
        bool useParallax = Data.NewTabParallax;

        var filterParts = new List<string>();
        if (bgBlur > 0) filterParts.Add($"blur({bgBlur}px)");
        if (bgSat != 100) filterParts.Add($"saturate({bgSat}%)");
        if (bgHue != 0) filterParts.Add($"hue-rotate({bgHue}deg)");
        string bgFilterCss = (filterParts.Count > 0 ? $"filter:{string.Join(" ", filterParts)};" : "") +
                             (bgBlur > 0 || useParallax ? "transform:scale(1.06);" : "");

        // Wallpaper Engine Studio: resolve active library scene (only advance playlist on genuine new-tab creation!)
        var activeMode = GetActiveBrowserMode();
        bool suppressLiveBg = activeMode != null && activeMode.DisableLiveWallpaper;
        WallpaperLibraryItem? activeScene = null;
        var validLib = suppressLiveBg
            ? new List<WallpaperLibraryItem>()
            : Data.WallpaperLibrary.Where(w => !string.IsNullOrWhiteSpace(w.FilePath) && File.Exists(w.FilePath)).ToList();
        if (advancePlaylist && Data.WallpaperPlaylistMode == "per_newtab" && validLib.Count > 1)
        {
            int curIdx = validLib.FindIndex(w => w.Id == Data.ActiveWallpaperId);
            activeScene = validLib[(curIdx + 1) % validLib.Count];
            Data.ActiveWallpaperId = activeScene.Id;
        }
        else if (!string.IsNullOrWhiteSpace(Data.ActiveWallpaperId))
        {
            activeScene = validLib.FirstOrDefault(w => w.Id == Data.ActiveWallpaperId);
        }

        // Only stage legacy bg_wallpaper / bg_video when actually active (prevents orphaned multi-MB copies when Studio is active)
        var normalizedWallpaper = (activeScene == null && Data.NewTabStyle == "wallpaper")
            ? StageLocalOrWebMediaSrc(Data.NewTabWallpaperUrl, "bg_wallpaper")
            : "";
        var normalizedVideo = (activeScene == null && Data.NewTabStyle == "video")
            ? StageLocalOrWebMediaSrc(Data.NewTabVideoUrl, "bg_video")
            : "";

        string effectiveStyle = suppressLiveBg ? "minimal" : (activeScene != null ? ("studio_" + activeScene.Kind) : Data.NewTabStyle);
        var bgCss = effectiveStyle switch
        {
            "minimal" => t.Bg,
            "mesh" => $"radial-gradient(circle at 20% 20%, {acc1}38, transparent 45%), radial-gradient(circle at 80% 80%, {t.Accent2}30, transparent 45%), repeating-linear-gradient(0deg, {t.Border}55 0 1px, transparent 1px 42px), repeating-linear-gradient(90deg, {t.Border}55 0 1px, transparent 1px 42px), {t.Bg}",
            "stars" or "matrix" or "waves" or "constellation" or "rain" or "fluid" or "grid3d" or "video" or "wallpaper" or "studio_video" or "studio_web" or "studio_image" => t.Bg,
            _ => $"radial-gradient(circle at 20% 18%, {acc1}48, transparent 48%), radial-gradient(circle at 82% 80%, {t.Accent2}3e, transparent 50%), radial-gradient(circle at 55% 40%, {accBright}1c, transparent 45%), {t.Bg}"
        };

        var videoBgHtml = "";
        string? sceneUri = activeScene != null && activeScene.Kind != "web"
            ? StageLocalOrWebMediaSrc(activeScene.FilePath, "studio_" + activeScene.Kind)
            : null;
        if (activeScene != null && activeScene.Kind == "web" && File.Exists(activeScene.FilePath))
        {
            var webUri = new Uri(activeScene.FilePath).AbsoluteUri;
            videoBgHtml =
                $"<iframe id='bgvid' src='{System.Net.WebUtility.HtmlEncode(webUri)}' style='position:fixed;inset:0;width:100vw;height:100vh;border:0;opacity:{bgOp.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)};{bgFilterCss}z-index:0;'></iframe>" +
                "<div id='bgOverlay' style='position:fixed;inset:0;background:radial-gradient(circle at center,rgba(10,12,18,.12),rgba(10,12,18,.48));z-index:1;pointer-events:none;'></div>";
        }
        else if ((activeScene != null && activeScene.Kind == "image" && !string.IsNullOrWhiteSpace(sceneUri)) || (Data.NewTabStyle == "wallpaper" && !string.IsNullOrWhiteSpace(normalizedWallpaper)))
        {
            var imgSrc = activeScene != null ? sceneUri! : normalizedWallpaper;
            videoBgHtml =
                $"<img id='bgvid' src='{System.Net.WebUtility.HtmlEncode(imgSrc)}' style='position:fixed;inset:0;width:100vw;height:100vh;object-fit:cover;opacity:{bgOp.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)};{bgFilterCss}z-index:0;pointer-events:none;'/>" +
                "<div id='bgOverlay' style='position:fixed;inset:0;background:radial-gradient(circle at center,rgba(10,12,18,.22),rgba(10,12,18,.64));z-index:1;pointer-events:none;'></div>";
        }
        else if ((activeScene != null && activeScene.Kind == "video" && !string.IsNullOrWhiteSpace(sceneUri)) || Data.NewTabStyle == "video")
        {
            var vidSrc = activeScene != null ? sceneUri! : normalizedVideo;
            if (!string.IsNullOrWhiteSpace(vidSrc))
            {
                var speedStr = vidSpeed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                var volStr = vidVol.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                videoBgHtml =
                    $"<video id='bgvid' autoplay loop muted playsinline preload='metadata' src='{System.Net.WebUtility.HtmlEncode(vidSrc)}' style='position:fixed;inset:0;width:100vw;height:100vh;object-fit:cover;opacity:{bgOp.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)};{bgFilterCss}z-index:0;pointer-events:none;'></video>" +
                    "<div id='bgOverlay' style='position:fixed;inset:0;background:radial-gradient(circle at center,rgba(10,12,18,.18),rgba(10,12,18,.58));z-index:1;pointer-events:none;'></div>" +
                    "<div id='bgvidErr' style='display:none;position:fixed;bottom:52px;right:16px;z-index:9;background:rgba(127,29,29,.9);color:#fecaca;font-size:11.5px;padding:6px 12px;border-radius:8px;border:1px solid #ef4444;'></div>" +
                    $"<script>(function(){{const v=document.getElementById('bgvid');if(!v)return;const targetVol={volStr};v.muted=true;v.defaultMuted=true;v.playbackRate={speedStr};const tryPlay=()=>{{if(document.hidden||window.__aetherWpPaused)return;v.playbackRate={speedStr};const p=v.play();if(p&&p.catch)p.catch(()=>{{}});}};const pauseVid=()=>{{try{{v.pause();}}catch{{}}}};v.addEventListener('canplay',tryPlay);v.addEventListener('loadeddata',tryPlay);v.addEventListener('error',()=>{{const e=document.getElementById('bgvidErr');if(e){{e.style.display='block';e.textContent='Video oynatılamadı (H.264 .mp4 veya .webm dosyası seçin).';}}}});if(targetVol>0){{const unmute=()=>{{v.muted=false;v.volume=targetVol;window.removeEventListener('pointerdown',unmute);}};window.addEventListener('pointerdown',unmute);}}document.addEventListener('visibilitychange',()=>{{if(document.hidden)pauseVid();else tryPlay();}});tryPlay();setTimeout(tryPlay,120);}})();</script>";
            }
            else
            {
                videoBgHtml = "<div id='bgvidErr' style='position:fixed;bottom:52px;right:16px;z-index:9;background:rgba(30,41,59,.92);color:#cbd5e1;font-size:11.5px;padding:6px 12px;border-radius:8px;border:1px solid #475569;'>Canlı video seçilmedi — Ayarlar → Wallpaper Studio'dan sahne ekleyin.</div>";
            }
        }
        var canvasBgHtml = effectiveStyle is "stars" or "matrix" or "waves" or "constellation" or "rain" or "fluid" or "grid3d"
            ? "<canvas id='bgCanvas' style='position:fixed;inset:0;width:100vw;height:100vh;z-index:0;pointer-events:none;'></canvas>"
            : "";

        static string BuildWidgetToggleRow(string label, string key, bool isOn) =>
            $"<label style='display:flex;justify-content:space-between;align-items:center;padding:6px 2px;cursor:pointer;border-bottom:1px solid rgba(255,255,255,.06);font-size:12px;color:#d8dee9;'><span>{System.Net.WebUtility.HtmlEncode(label)}</span><input type='checkbox' {(isOn ? "checked" : "")} onchange=\"toggleNtWidget('{key}', this.checked)\" style='accent-color:#7e9ad0;width:14px;height:14px;cursor:pointer;'/></label>";

        bool disableBlur = Data.EcoMode || effectiveStyle is "video" or "studio_video" or "studio_web" or "stars" or "matrix" or "waves" or "constellation" or "rain" or "fluid" or "grid3d";
        string ecoBlurOverrideStyle = disableBlur
            ? "<style>.tile,.widget,.search-box,.search,.stats,#wpDock,#widgetPanel{backdrop-filter:none!important;-webkit-backdrop-filter:none!important;background-color:rgba(14,17,24,.86)!important;}</style>"
            : "";

        string widgetUxStyle =
            "<style>" +
            ".cw-edit-tools{display:none;gap:4px;align-items:center;}" +
            "body.widget-edit-mode .cw-edit-tools{display:flex;}" +
            "body.widget-edit-mode .cw-card{outline:1px dashed rgba(148,163,184,.42);cursor:grab;}" +
            "body.widget-edit-mode .cw-card.drag-over{outline:2px solid #38bdf8;transform:scale(1.015);}" +
            ".cw-mini-btn{background:rgba(255,255,255,.07);border:1px solid rgba(255,255,255,.12);color:#cbd5e1;border-radius:6px;padding:2px 6px;font-size:10.5px;cursor:pointer;line-height:1.2;}" +
            ".cw-mini-btn:hover{background:rgba(255,255,255,.15);color:#fff;}" +
            ".cw-mini-btn.del:hover{background:rgba(239,68,68,.28);border-color:rgba(248,113,113,.5);color:#fecaca;}" +
            ".cw-add-card{display:none;min-width:220px;max-width:260px;min-height:128px;border:1.5px dashed rgba(148,163,184,.35);border-radius:14px;background:rgba(15,20,30,.45);color:#cbd5e1;cursor:pointer;align-items:center;justify-content:center;flex-direction:column;gap:6px;font-size:12.5px;font-weight:600;transition:all .16s;}" +
            "body.widget-edit-mode .cw-add-card{display:flex;}" +
            ".cw-add-card:hover{border-color:#38bdf8;color:#fff;background:rgba(56,189,248,.12);}" +
            "#widgetGalleryBackdrop{display:none;position:fixed;inset:0;z-index:45;background:rgba(6,9,15,.68);backdrop-filter:blur(8px);align-items:center;justify-content:center;padding:18px;}" +
            "#widgetGalleryModal{width:min(680px,94vw);max-height:86vh;overflow:auto;background:rgba(17,21,30,.97);border:1px solid rgba(255,255,255,.12);border-radius:16px;padding:18px 20px;box-shadow:0 24px 60px rgba(0,0,0,.6);color:#e2e8f0;}" +
            ".wg-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(190px,1fr));gap:10px;margin-top:10px;}" +
            ".wg-tpl{display:flex;flex-direction:column;gap:4px;text-align:left;padding:11px 12px;border-radius:11px;border:1px solid rgba(255,255,255,.09);background:rgba(255,255,255,.04);color:#e2e8f0;cursor:pointer;transition:all .15s;}" +
            ".wg-tpl:hover{border-color:#38bdf8;background:rgba(56,189,248,.12);transform:translateY(-1px);}" +
            ".wg-sys-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(195px,1fr));gap:6px 12px;margin-top:8px;}" +
            ".cw-note-edit{font-size:12px;color:#e2e8f0;line-height:1.48;white-space:pre-wrap;word-break:break-word;outline:none;border-radius:7px;padding:4px 5px;min-height:42px;transition:background .15s;}" +
            ".cw-note-edit:focus{background:rgba(255,255,255,.06);box-shadow:inset 0 0 0 1px rgba(56,189,248,.45);}" +
            ".cw-inline-add{display:flex;gap:5px;margin-top:7px;}" +
            ".cw-inline-add input{flex:1;min-width:0;background:rgba(255,255,255,.06);border:1px solid rgba(255,255,255,.11);border-radius:7px;padding:4px 8px;color:#e2e8f0;font-size:11.5px;outline:none;}" +
            ".cw-inline-add input:focus{border-color:#38bdf8;}" +
            "</style>";

        string studioDockHtml = ecoBlurOverrideStyle + widgetUxStyle +
            "<div id='wpDock' style='position:fixed;bottom:14px;right:16px;z-index:12;display:flex;gap:4px;align-items:center;background:rgba(16,18,24,.78);backdrop-filter:blur(14px);border:1px solid rgba(255,255,255,.09);border-radius:10px;padding:4px 8px;opacity:.82;transition:opacity .18s;' onmouseenter='this.style.opacity=1' onmouseleave='this.style.opacity=.82'>" +
            "<button type='button' id='wpPauseBtn' title='Canlı Sahneyi Duraklat / Oynat' onclick='toggleWpPause()' style='background:none;border:none;color:#cbd5e1;cursor:pointer;font-size:11px;padding:3px 6px;border-radius:6px;'>⏸</button>" +
            (validLib.Count > 1 ? "<button type='button' title='Sonraki Duvar Kağıdı' onclick=\"window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'cycle_wallpaper_next'}))\" style='background:none;border:none;color:#cbd5e1;cursor:pointer;font-size:11px;padding:3px 6px;border-radius:6px;'>⏭</button>" : "") +
            "<span style='width:1px;height:12px;background:rgba(255,255,255,.1);margin:0 2px;'></span>" +
            "<button type='button' id='wgEditBtn' title='Widget Düzenleme Modu (Sürükle, Boyutlandır, Kaldır)' onclick='toggleWidgetEditMode()' style='background:none;border:none;color:#cbd5e1;cursor:pointer;font-size:11.5px;font-weight:500;padding:3px 7px;border-radius:6px;'>✎ Düzenle</button>" +
            "<button type='button' title='Birleşik Widget Galerisi' onclick='openWidgetGallery()' style='background:rgba(56,189,248,.16);border:1px solid rgba(56,189,248,.35);color:#e0f2fe;cursor:pointer;font-size:11.5px;font-weight:600;padding:3px 8px;border-radius:7px;'>⊞ Widget Galerisi</button>" +
            "<button type='button' title='Yeni Sekme Özelleştirme Ayarları' onclick=\"window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'open_settings_page',section:'newtab'}))\" style='background:none;border:none;color:#cbd5e1;cursor:pointer;font-size:11.5px;font-weight:500;padding:3px 7px;border-radius:6px;'>Özelleştir</button>" +
            "</div>" +
            "<div id='widgetGalleryBackdrop' onclick=\"if(event.target===this)closeWidgetGallery()\">" +
            "<div id='widgetGalleryModal'>" +
            "<div style='display:flex;justify-content:space-between;align-items:center;margin-bottom:12px;'>" +
            "<div><div style='font-size:16px;font-weight:700;color:#f8fafc;'>⊞ Widget Galerisi</div><div style='font-size:11.5px;color:#94a3b8;'>Tek tıkla yeni widget ekle veya yerleşik widget'ları aç/kapat</div></div>" +
            "<div style='display:flex;gap:8px;align-items:center;'>" +
            "<button type='button' onclick=\"closeWidgetGallery();window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'open_custom_widgets'}))\" style='padding:5px 10px;border-radius:8px;border:1px solid rgba(255,255,255,.14);background:rgba(255,255,255,.06);color:#cbd5e1;font-size:11.5px;cursor:pointer;'>⚙ Gelişmiş Stüdyo</button>" +
            "<button type='button' onclick='closeWidgetGallery()' style='background:none;border:none;color:#94a3b8;cursor:pointer;font-size:16px;padding:2px 6px;'>✕</button>" +
            "</div></div>" +
            "<div style='font-size:11px;font-weight:700;letter-spacing:.06em;text-transform:uppercase;color:#7dd3fc;'>Tek Tıkla Özel Widget Ekle</div>" +
            "<div class='wg-grid'>" +
            "<button type='button' class='wg-tpl' onclick=\"quickAddWidget('note','Hızlı Not','📝','Buraya tıklayıp notunu yazabilirsin...','Kart üstünde düzenlenebilir','#38bdf8','md')\"><b style='font-size:12.5px;'>📝 Hızlı Not</b><span style='font-size:11px;color:#94a3b8;'>Kart üstünde doğrudan yaz, otomatik kaydedilsin</span></button>" +
            "<button type='button' class='wg-tpl' onclick=\"quickAddWidget('checklist','Kontrol Listesi','✅','Örnek görev 1\\nÖrnek görev 2','Karttan madde ekle','#34d399','md')\"><b style='font-size:12.5px;'>✅ Kontrol Listesi</b><span style='font-size:11px;color:#94a3b8;'>Karttan yeni madde ekle ve tik at</span></button>" +
            "<button type='button' class='wg-tpl' onclick=\"quickAddWidget('links','Hızlı Linkler','🔗','GitHub | https://github.com\\nYouTube | https://youtube.com','Favori siteler','#a78bfa','md')\"><b style='font-size:12.5px;'>🔗 Hızlı Link Kartı</b><span style='font-size:11px;color:#94a3b8;'>Sık kullandığın bağlantıları grupla</span></button>" +
            "<button type='button' class='wg-tpl' onclick=\"quickAddWidget('progress','Hedef İlerlemesi','📊','40%','Doğrudan - / + ile güncelle','#f59e0b','sm')\"><b style='font-size:12.5px;'>📊 İlerleme Çubuğu</b><span style='font-size:11px;color:#94a3b8;'>Hedef veya proje yüzdesini takip et</span></button>" +
            "<button type='button' class='wg-tpl' onclick=\"openInlineForm('countdown')\"><b style='font-size:12.5px;'>⏳ Geri Sayım</b><span style='font-size:11px;color:#94a3b8;'>Tarih ve başlık seçerek sayaç ekle</span></button>" +
            "<button type='button' class='wg-tpl' onclick=\"openInlineForm('iframe')\"><b style='font-size:12.5px;'>🌐 Web / Gömülü Kart</b><span style='font-size:11px;color:#94a3b8;'>İstediğin web adresini (URL) kart olarak göm</span></button>" +
            "</div>" +
            "<div id='wgInlineForm' style='display:none;margin-top:12px;padding:12px 14px;border-radius:11px;border:1px solid rgba(56,189,248,.4);background:rgba(15,23,42,.85);'>" +
            "<div id='wgFormTitle' style='font-size:12.5px;font-weight:700;color:#7dd3fc;margin-bottom:8px;'>🌐 Web Kartı Ekle</div>" +
            "<div style='display:flex;gap:8px;flex-wrap:wrap;'>" +
            "<input id='wgFormName' type='text' placeholder='Kart Başlığı (ör. Canlı Borsa)' style='flex:1;min-width:150px;background:rgba(255,255,255,.06);border:1px solid rgba(255,255,255,.14);border-radius:8px;padding:7px 10px;color:#f8fafc;font-size:12px;outline:none;'/>" +
            "<input id='wgFormVal' type='text' placeholder='https://...' style='flex:1.5;min-width:210px;background:rgba(255,255,255,.06);border:1px solid rgba(255,255,255,.14);border-radius:8px;padding:7px 10px;color:#f8fafc;font-size:12px;outline:none;' onkeydown=\"if(event.key==='Enter')submitInlineForm()\"/>" +
            "</div>" +
            "<div style='display:flex;justify-content:flex-end;gap:8px;margin-top:9px;'>" +
            "<button type='button' onclick='closeInlineForm()' style='padding:5px 12px;border-radius:7px;border:1px solid rgba(255,255,255,.12);background:rgba(255,255,255,.06);color:#cbd5e1;font-size:11.5px;cursor:pointer;'>İptal</button>" +
            "<button type='button' onclick='submitInlineForm()' style='padding:5px 14px;border-radius:7px;border:none;background:#38bdf8;color:#0f172a;font-size:11.5px;font-weight:700;cursor:pointer;'>✓ Kartı Ekle</button>" +
            "</div></div>" +
            "<div style='font-size:11px;font-weight:700;letter-spacing:.06em;text-transform:uppercase;color:#94a3b8;margin-top:16px;'>Yerleşik Sistem Widget'ları</div>" +
            "<div class='wg-sys-grid'>" +
            BuildWidgetToggleRow("Saat ve Tarih", "newTabShowClock", Data.NewTabShowClock) +
            BuildWidgetToggleRow("Reklam Sayacı", "newTabShowStats", Data.NewTabShowStats) +
            BuildWidgetToggleRow("Günün Sözü", "newTabShowQuote", Data.NewTabShowQuote) +
            BuildWidgetToggleRow("Pomodoro Odak", "newTabShowPomodoro", Data.NewTabShowPomodoro) +
            BuildWidgetToggleRow("Mini Medya Kontrol", "newTabShowMediaControl", Data.NewTabShowMediaControl) +
            BuildWidgetToggleRow("Yapılacaklar", "newTabShowTodo", Data.NewTabShowTodo) +
            BuildWidgetToggleRow("War Thunder İndirimleri", "newTabShowWarThunderSales", Data.NewTabShowWarThunderSales) +
            BuildWidgetToggleRow("War Thunder İndirim Takvimi", "newTabShowWarThunderSaleCalendar", Data.NewTabShowWarThunderSaleCalendar) +
            BuildWidgetToggleRow("War Thunder Etkinlikleri", "newTabShowWarThunderEvents", Data.NewTabShowWarThunderEvents) +
            BuildWidgetToggleRow("War Thunder Hesap & Canlı", "newTabShowWarThunderProfile", Data.NewTabShowWarThunderProfile) +
            BuildWidgetToggleRow("Ücretsiz Oyun Radarı (Epic)", "newTabShowFreeGames", Data.NewTabShowFreeGames) +
            BuildWidgetToggleRow("GitHub Repoları", "newTabShowGitHubRepos", Data.NewTabShowGitHubRepos) +
            "</div></div></div>" +
            $"<script>(function(){{window.__aetherWpPaused=false;let __wgFormKind='';window.openWidgetGallery=function(){{const b=document.getElementById('widgetGalleryBackdrop');if(b)b.style.display='flex';}};window.closeWidgetGallery=function(){{const b=document.getElementById('widgetGalleryBackdrop');if(b)b.style.display='none';closeInlineForm();}};window.openInlineForm=function(kind){{__wgFormKind=kind;const f=document.getElementById('wgInlineForm'),t=document.getElementById('wgFormTitle'),n=document.getElementById('wgFormName'),v=document.getElementById('wgFormVal');if(!f||!n||!v)return;f.style.display='block';if(kind==='iframe'){{t.textContent='🌐 Web / Gömülü Kart Ekle';n.value='';n.placeholder='Kart Başlığı (ör. TradingView, Hava Durumu)';v.type='url';v.value='';v.placeholder='https://... (gömülecek site adresi)';}}else{{t.textContent='⏳ Geri Sayım Kartı Ekle';n.value='';n.placeholder='Etkinlik Adı (ör. Sınav, Tatil)';v.type='date';v.value=new Date(Date.now()+30*86400000).toISOString().slice(0,10);}}v.focus();}};window.closeInlineForm=function(){{const f=document.getElementById('wgInlineForm');if(f)f.style.display='none';__wgFormKind='';}};window.submitInlineForm=function(){{const n=(document.getElementById('wgFormName')?.value||'').trim();let v=(document.getElementById('wgFormVal')?.value||'').trim();if(!v)return;if(__wgFormKind==='iframe'){{if(!/^https?:\\/\\//i.test(v))v='https://'+v;let lbl=n;if(!lbl){{try{{lbl=new URL(v).hostname.replace(/^www\\./,'');}}catch(_){{lbl='Web Kartı';}}}}quickAddWidget('iframe',lbl,'🌐',v,v,'#60a5fa','lg');}}else if(__wgFormKind==='countdown'){{quickAddWidget('countdown',n||'Geri Sayım','⏳',v,'Hedef: '+v,'#f472b6','sm');}}}};window.cwEditIframeUrl=function(id,cur){{const u=prompt('Gömülecek web adresini girin (https://...):',cur||'https://');if(!u||!u.trim())return;let clean=u.trim();if(!/^https?:\\/\\//i.test(clean))clean='https://'+clean;cwSaveContent(id,clean);location.reload();}};window.toggleWidgetPanel=window.openWidgetGallery;window.toggleWidgetEditMode=function(){{const on=document.body.classList.toggle('widget-edit-mode');const b=document.getElementById('wgEditBtn');if(b){{b.textContent=on?'✓ Bitti':'✎ Düzenle';b.style.color=on?'#34d399':'#cbd5e1';}}document.querySelectorAll('.cw-card').forEach(c=>c.setAttribute('draggable',on?'true':'false'));}};window.quickAddWidget=function(kind,title,icon,content,subtitle,accent,size){{closeWidgetGallery();window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'cw_quick_add',kind,title,icon,content,subtitle,accent,size}}));}};window.cwCycleSize=function(id){{window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'cw_cycle_size',id}}));}};window.cwDelete=function(id){{window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'cw_delete',id}}));}};window.cwSaveContent=function(id,content){{window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'cw_update_content',id,content}}));}};window.toggleNtWidget=function(k,val){{window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'set_field',key:k,value:!!val}}));}};let dragCwId=null;document.addEventListener('dragstart',e=>{{const c=e.target.closest?.('.cw-card');if(!c||!document.body.classList.contains('widget-edit-mode'))return;dragCwId=c.dataset.cwid;e.dataTransfer.effectAllowed='move';}});document.addEventListener('dragover',e=>{{const c=e.target.closest?.('.cw-card');if(!c||!dragCwId||c.dataset.cwid===dragCwId)return;e.preventDefault();c.classList.add('drag-over');}});document.addEventListener('dragleave',e=>{{const c=e.target.closest?.('.cw-card');if(c)c.classList.remove('drag-over');}});document.addEventListener('drop',e=>{{const c=e.target.closest?.('.cw-card');if(!c||!dragCwId||c.dataset.cwid===dragCwId)return;e.preventDefault();c.classList.remove('drag-over');window.chrome?.webview?.postMessage(JSON.stringify({{type:'settings_action',action:'cw_reorder',fromId:dragCwId,toId:c.dataset.cwid}}));dragCwId=null;}});document.addEventListener('keydown',e=>{{if(e.key==='Escape')closeWidgetGallery();}});window.toggleWpPause=function(){{window.__aetherWpPaused=!window.__aetherWpPaused;const b=document.getElementById('wpPauseBtn');if(b)b.textContent=window.__aetherWpPaused?'▶':'⏸';const v=document.getElementById('bgvid');if(v&&v.tagName==='VIDEO'){{if(window.__aetherWpPaused)v.pause();else v.play().catch(()=>{{}});}}if(!window.__aetherWpPaused)window.dispatchEvent(new Event('aether-wp-resume'));}};const useParallax={(useParallax ? "true" : "false")};if(useParallax){{let tx=0,ty=0,cx=0,cy=0,pRaf=0;function pLoop(){{pRaf=0;if(document.hidden||window.__aetherWpPaused)return;cx+=(tx-cx)*0.12;cy+=(ty-cy)*0.12;const el=document.getElementById('bgvid')||document.getElementById('bgCanvas');if(el)el.style.transform=`translate3d(${{cx.toFixed(1)}}px,${{cy.toFixed(1)}}px,0) scale(1.06)`;if(Math.abs(tx-cx)>0.08||Math.abs(ty-cy)>0.08)pRaf=requestAnimationFrame(pLoop);}}window.addEventListener('mousemove',e=>{{tx=((e.clientX/window.innerWidth)-0.5)*-22;ty=((e.clientY/window.innerHeight)-0.5)*-14;if(!pRaf&&!document.hidden&&!window.__aetherWpPaused)pRaf=requestAnimationFrame(pLoop);}},{{passive:true}});}}}})();</script>";

        var clockClass = Data.NewTabClockStyle switch
        {
            "bold" => "clock clock-bold",
            "mono" => "clock clock-mono",
            "digital" => "clock clock-digital",
            _ => "clock"
        };
        var clockHtml = Data.NewTabShowClock
            ? $"<div id='clock' class='{clockClass}'>00:00</div>" + (Data.NewTabShowDate ? "<div id='dateLbl' class='date-lbl'></div>" : "")
            : "";
        var greetingHtml = !string.IsNullOrWhiteSpace(Data.NewTabGreeting)
            ? $"<div class='greeting'>{System.Net.WebUtility.HtmlEncode(Data.NewTabGreeting)}</div>"
            : "";
        var statsHtml = Data.NewTabShowStats ? $"<div class='stats'><b>{Data.TotalAdsBlocked:N0}</b> reklam &amp; izleyici engellendi</div>" : "";
        var quoteHtml = Data.NewTabShowQuote ? "<div id='quote' class='quote' title='Yeni söz için tıkla' onclick='nextQuote()'></div>" : "";

        var widgets = new List<string>();
        if (Data.NewTabShowPomodoro)
        {
            widgets.Add("""
                <div class="widget">
                  <div class="w-title">🍅 Pomodoro Odak</div>
                  <div id="pomoTime" class="pomo-time">25:00</div>
                  <div class="w-row">
                    <button type="button" class="w-btn" onclick="pomoToggle()">▶ Başlat / Durdur</button>
                    <button type="button" class="w-btn" onclick="pomoReset()">↺</button>
                  </div>
                </div>
                """);
        }
        if (Data.NewTabShowMediaControl)
        {
            widgets.Add("""
                <div class="widget" id="ntMediaWidget">
                  <div class="w-title" style="display:flex;justify-content:space-between;align-items:center;gap:8px;">
                    <span>🎵 Mini Medya</span>
                    <span id="ntMediaHost" style="font-size:10.5px;opacity:.78;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:140px;">Boşta</span>
                  </div>
                  <div id="ntMediaTitle" style="font-size:12px;color:#e2e8f0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;margin:6px 0 9px;min-height:17px;">Arka planda aktif medya yok</div>
                  <div class="w-row" style="gap:5px;justify-content:space-between;flex-wrap:nowrap;">
                    <button type="button" class="w-btn" style="padding:5px 8px;" title="10 sn Geri" onclick="ntMediaCmd('prev')">⏪</button>
                    <button type="button" id="ntMediaPlayBtn" class="w-btn" style="flex:1;padding:5px 8px;font-weight:600;" title="Oynat / Duraklat" onclick="ntMediaCmd('toggle')">▶ Oynat</button>
                    <button type="button" class="w-btn" style="padding:5px 8px;" title="10 sn İleri" onclick="ntMediaCmd('next')">⏩</button>
                    <button type="button" id="ntMediaMuteBtn" class="w-btn" style="padding:5px 8px;" title="Sesi Aç / Kapat" onclick="ntMediaCmd('mute')">🔇</button>
                    <button type="button" class="w-btn" style="padding:5px 8px;" title="Medya Sekmesine Git" onclick="ntMediaCmd('focus')">↗</button>
                  </div>
                  <script>
                    (function(){
                      function syncMedia(){
                        try { window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'nt_media_sync'})); } catch {}
                      }
                      window.ntMediaCmd = function(cmd){
                        try { window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'nt_media_cmd',cmd:cmd})); } catch {}
                      };
                      window.__aetherUpdateMediaWidget = function(title, host, playing, muted){
                        const t = document.getElementById('ntMediaTitle');
                        const h = document.getElementById('ntMediaHost');
                        const pb = document.getElementById('ntMediaPlayBtn');
                        const mb = document.getElementById('ntMediaMuteBtn');
                        if (t) t.textContent = title || 'Arka planda aktif medya yok';
                        if (h) h.textContent = host ? (playing ? ('🔊 ' + host) : (muted ? ('🔇 ' + host) : ('⏸ ' + host))) : 'Boşta';
                        if (pb) pb.textContent = playing ? '⏸ Duraklat' : '▶ Oynat';
                        if (mb) mb.textContent = muted ? '🔊' : '🔇';
                      };
                      setTimeout(syncMedia, 120);
                      setTimeout(syncMedia, 700);
                      document.addEventListener('visibilitychange', () => { if (!document.hidden) syncMedia(); });
                      window.addEventListener('focus', syncMedia);
                    })();
                  </script>
                </div>
                """);
        }
        if (Data.NewTabShowTodo)
        {
            widgets.Add("""
                <div class="widget">
                  <div class="w-title">✅ Hızlı Yapılacaklar</div>
                  <div class="w-row"><input id="todoIn" class="w-input" placeholder="Görev ekle + Enter..." onkeydown="if(event.key==='Enter')addTodo()"/></div>
                  <div id="todoList" class="todo-list"></div>
                </div>
                """);
        }
        if (Data.NewTabShowWarThunderSales)
        {
            var wtSnap = WarThunderSaleService.LoadCached(ProfileDir);
            var wishTerms = (Data.WarThunderWishlist ?? "")
                .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(w => w.Length >= 2).ToList();

            var orderedPacks = wtSnap.DiscountedPacks
                .OrderByDescending(p => wishTerms.Any(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            bool hasAnySale = orderedPacks.Count > 0 || wtSnap.SaleNews.Count > 0;
            string badgeText = hasAnySale
                ? (orderedPacks.Count > 0 ? $"🔥 {orderedPacks.Count} Paket İndirimde" : $"📢 {wtSnap.SaleNews.Count} İndirim Duyurusu")
                : (wtSnap.CheckedUtc == DateTime.MinValue ? "⏳ Kontrol ediliyor..." : "✅ Şu an aktif indirim yok");
            string badgeCls = hasAnySale ? "wt-badge hot" : "wt-badge";
            string checkedStr = wtSnap.CheckedUtc == DateTime.MinValue
                ? "Henüz kontrol edilmedi"
                : wtSnap.CheckedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

            var wtSb = new System.Text.StringBuilder();
            wtSb.Append($"<div class='widget wt-widget'>");
            wtSb.Append("<div class='wt-hdr'><div class='w-title' style='margin:0'>🎖 War Thunder İndirimleri</div>");
            wtSb.Append("<div style='display:flex;gap:5px;align-items:center'>");
            wtSb.Append($"<span class='{badgeCls}'>{System.Net.WebUtility.HtmlEncode(badgeText)}</span>");
            wtSb.Append("<button type='button' class='w-btn' title='Gaijin Mağazasını Şimdi Kontrol Et' onclick=\"window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'refresh_wt_sales'}));this.textContent='⏳';\">↻</button>");
            wtSb.Append("</div></div>");

            if (wtSnap.SaleNews.Count > 0)
            {
                wtSb.Append("<div class='wt-news'>");
                foreach (var n in wtSnap.SaleNews.Take(3))
                    wtSb.Append($"<a class='wt-news-item' href='{System.Net.WebUtility.HtmlEncode(n.Url)}'>📢 {System.Net.WebUtility.HtmlEncode(n.Title)}</a>");
                wtSb.Append("</div>");
            }

            if (orderedPacks.Count > 0)
            {
                wtSb.Append("<div class='wt-list'>");
                foreach (var p in orderedPacks.Take(16))
                {
                    bool isWish = wishTerms.Any(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
                    string wishTag = isWish ? "<span class='wt-wish'>⭐ TAKİPTE</span> " : "";
                    string priceHtml = !string.IsNullOrEmpty(p.OldPrice)
                        ? $"<s class='wt-old'>{System.Net.WebUtility.HtmlEncode(p.OldPrice)}</s> <b>{System.Net.WebUtility.HtmlEncode(p.NewPrice)}</b>"
                        : $"<b>{System.Net.WebUtility.HtmlEncode(p.NewPrice)}</b>";
                    wtSb.Append($"<a class='wt-item{(isWish ? " wish" : "")}' href='{System.Net.WebUtility.HtmlEncode(p.Url)}'>");
                    wtSb.Append($"<div class='wt-name'>{wishTag}{System.Net.WebUtility.HtmlEncode(p.Name)}</div>");
                    wtSb.Append($"<div class='wt-meta'><span class='wt-disc'>{System.Net.WebUtility.HtmlEncode(p.DiscountBadge)}</span><span class='wt-price'>{priceHtml}</span></div>");
                    wtSb.Append("</a>");
                }
                wtSb.Append("</div>");
            }
            else if (wtSnap.SaleNews.Count == 0)
            {
                wtSb.Append($"<div class='wt-empty'>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(wtSnap.StatusNote) ? "Gaijin.Net Store günlük olarak taranır. İndirim başladığında paketler burada listelenir." : wtSnap.StatusNote)}</div>");
            }

            wtSb.Append($"<div class='wt-foot'><span>Son kontrol: {checkedStr}</span><a href='https://store.gaijin.net/catalog.php?category=WarThunderPacks'>🛒 Gaijin Store →</a></div>");
            wtSb.Append("</div>");
            widgets.Add(wtSb.ToString());
        }
        if (Data.NewTabShowWarThunderEvents)
        {
            var evSnap = WarThunderEventService.LoadCached(ProfileDir);
            var nowUtc = DateTime.UtcNow;
            int activeCount = evSnap.Events.Count(e => e.StartUtc.HasValue && e.EndUtc.HasValue && nowUtc >= e.StartUtc.Value && nowUtc <= e.EndUtc.Value);
            string evBadge = activeCount > 0
                ? $"🟢 {activeCount} Aktif Etkinlik"
                : (evSnap.Events.Count > 0 ? $"📋 {evSnap.Events.Count} Etkinlik" : (evSnap.CheckedUtc == DateTime.MinValue ? "⏳ Kontrol ediliyor..." : "Aktif etkinlik yok"));
            string evCheckedStr = evSnap.CheckedUtc == DateTime.MinValue
                ? "Henüz kontrol edilmedi"
                : evSnap.CheckedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

            var evSb = new System.Text.StringBuilder();
            evSb.Append("<div class='widget wt-widget'>");
            evSb.Append("<div class='wt-hdr'><div class='w-title' style='margin:0'>🏆 War Thunder Etkinlik Araçları</div>");
            evSb.Append("<div style='display:flex;gap:5px;align-items:center'>");
            evSb.Append($"<span class='wt-badge{(activeCount > 0 ? " hot" : "")}'>{System.Net.WebUtility.HtmlEncode(evBadge)}</span>");
            evSb.Append("<button type='button' class='w-btn' title='War Thunder Etkinliklerini Şimdi Kontrol Et' onclick=\"window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'refresh_wt_events'}));this.textContent='⏳';\">↻</button>");
            evSb.Append("</div></div>");

            if (evSnap.Events.Count > 0)
            {
                evSb.Append("<div class='wt-list'>");
                foreach (var ev in evSnap.Events)
                {
                    string dayPill = "📅 Duyuru";
                    string subDates = "";
                    int pct = 0;
                    bool isActive = false;
                    long startMs = ev.StartUtc.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(ev.StartUtc.Value, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : 0;
                    long endMs = ev.EndUtc.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(ev.EndUtc.Value, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : 0;
                    string evKindTag = ev.Title.Contains("Pages of History", StringComparison.OrdinalIgnoreCase)
                        ? "📜 Tarih Sayfaları"
                        : (ev.Title.Contains("Test", StringComparison.OrdinalIgnoreCase) ? "🧪 Test" : "🏆 Araç Etkinliği");

                    if (ev.StartUtc.HasValue && ev.EndUtc.HasValue)
                    {
                        var stLoc = ev.StartUtc.Value.ToLocalTime();
                        var enLoc = ev.EndUtc.Value.ToLocalTime();
                        double totalDays = Math.Max(1.0, (ev.EndUtc.Value - ev.StartUtc.Value).TotalDays);
                        int totalDaysInt = Math.Max(1, (int)Math.Round(totalDays));

                        if (nowUtc < ev.StartUtc.Value)
                        {
                            var wait = ev.StartUtc.Value - nowUtc;
                            dayPill = $"⏳ {(int)Math.Ceiling(wait.TotalDays)} gün sonra başlıyor";
                        }
                        else if (nowUtc <= ev.EndUtc.Value)
                        {
                            isActive = true;
                            int curDay = Math.Clamp((int)Math.Floor((nowUtc - ev.StartUtc.Value).TotalDays) + 1, 1, totalDaysInt);
                            var rem = ev.EndUtc.Value - nowUtc;
                            string remTxt = rem.TotalDays >= 1 ? $"{(int)rem.TotalDays}g {rem.Hours}s kaldı" : $"{Math.Max(1, (int)rem.TotalHours)}s {rem.Minutes}dk kaldı";
                            string stageTxt = (totalDaysInt >= 12 && totalDaysInt <= 24 && !ev.Title.Contains("Pages of History", StringComparison.OrdinalIgnoreCase))
                                ? $" • Aşama {Math.Clamp((curDay + 1) / 2, 1, Math.Max(1, totalDaysInt / 2))}/{Math.Max(1, totalDaysInt / 2)}"
                                : "";
                            dayPill = $"🔥 {curDay}. Gün / {totalDaysInt}{stageTxt} • {remTxt}";
                            pct = Math.Clamp((int)Math.Round(((nowUtc - ev.StartUtc.Value).TotalSeconds / Math.Max(1.0, (ev.EndUtc.Value - ev.StartUtc.Value).TotalSeconds)) * 100.0), 4, 100);
                        }
                        else
                        {
                            dayPill = "⚪ Sona Erdi";
                            pct = 100;
                        }
                        subDates = $"{stLoc:dd.MM HH:mm} → {enLoc:dd.MM HH:mm}";
                    }
                    else if (!string.IsNullOrEmpty(ev.RawDateRange))
                    {
                        subDates = ev.RawDateRange;
                    }

                    evSb.Append($"<a class='wt-ev-card{(isActive ? " active" : "")}' data-start='{startMs}' data-end='{endMs}' href='{System.Net.WebUtility.HtmlEncode(ev.Url)}'>");
                    evSb.Append($"<div style='display:flex;justify-content:space-between;align-items:center;gap:6px;'><span style='font-size:9.5px;font-weight:700;color:#94a3b8;text-transform:uppercase;letter-spacing:.04em;'>{evKindTag}</span><span class='wt-ev-dates'>{System.Net.WebUtility.HtmlEncode(subDates)}</span></div>");
                    evSb.Append($"<div class='wt-ev-title'>{System.Net.WebUtility.HtmlEncode(ev.Title)}</div>");
                    evSb.Append($"<div class='wt-ev-pill'>{System.Net.WebUtility.HtmlEncode(dayPill)}</div>");
                    if (pct > 0 || (startMs > 0 && endMs > startMs))
                        evSb.Append($"<div class='wt-ev-bar'><div class='wt-ev-fill' style='width:{pct}%'></div></div>");
                    evSb.Append("</a>");
                }
                evSb.Append("</div>");
                evSb.Append("""
                    <script>(function(){
                      function tickEvents(){
                        const now = Date.now();
                        document.querySelectorAll('.wt-ev-card[data-start][data-end]').forEach(card => {
                          const s = Number(card.dataset.start||0), e = Number(card.dataset.end||0);
                          if(!s || !e || e <= s) return;
                          const pill = card.querySelector('.wt-ev-pill');
                          const fill = card.querySelector('.wt-ev-fill');
                          if(now >= s && now <= e){
                            const totDays = Math.max(1, Math.round((e - s) / 86400000));
                            const curDay = Math.min(totDays, Math.max(1, Math.floor((now - s) / 86400000) + 1));
                            const remMs = e - now;
                            const d = Math.floor(remMs / 86400000), h = Math.floor((remMs % 86400000) / 3600000), m = Math.floor((remMs % 3600000) / 60000);
                            const remTxt = d >= 1 ? `${d}g ${h}s kaldı` : `${h}s ${m}dk kaldı`;
                            const pct = Math.min(100, Math.max(4, Math.round(((now - s) / (e - s)) * 100)));
                            if(pill) pill.textContent = `🔥 ${curDay}. Gün / ${totDays} • ${remTxt}`;
                            if(fill) fill.style.width = pct + '%';
                          }
                        });
                      }
                      setInterval(tickEvents, 60000);
                    })();</script>
                    """);
            }
            else
            {
                evSb.Append($"<div class='wt-empty'>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(evSnap.StatusNote) ? "War Thunder etkinlik araçları günlük taranır. Yeni etkinlik başladığında gün sayacı burada görünür." : evSnap.StatusNote)}</div>");
            }

            evSb.Append($"<div class='wt-foot'><span>Son kontrol: {evCheckedStr}</span><a href='https://warthunder.com/en/news/?tags=Event'>🏆 Tüm Etkinlikler →</a></div>");
            evSb.Append("</div>");
            widgets.Add(evSb.ToString());
        }
        if (Data.NewTabShowWarThunderProfile)
        {
            var nick = (Data.WarThunderNickname ?? "").Trim();
            var profSnap = WarThunderProfileService.LoadCached(ProfileDir);
            var prSb = new System.Text.StringBuilder();
            prSb.Append("<div class='widget wt-widget'>");
            prSb.Append("<div class='wt-hdr'><div class='w-title' style='margin:0'>War Thunder Hesabım</div>");
            prSb.Append("<div style='display:flex;gap:5px;align-items:center'>");
            prSb.Append("<span id='wtLiveBadge' class='wt-badge'>Oyun Kapalı</span>");
            if (!string.IsNullOrEmpty(nick))
            {
                prSb.Append("<button type='button' class='w-btn' title='Kullanıcı Adını Değiştir' onclick='toggleWtNickEdit()'>✎</button>");
                prSb.Append("<button type='button' class='w-btn' title='Profili Şimdi Güncelle' onclick=\"window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'refresh_wt_profile'}));this.textContent='…';\">↻</button>");
            }
            prSb.Append("</div></div>");

            prSb.Append("<div id='wtLiveBox' class='wt-live-box' style='display:none;'></div>");

            if (string.IsNullOrEmpty(nick))
            {
                prSb.Append("<div class='wt-empty' style='margin-bottom:6px;'>Oyun içi kullanıcı adını (nickname) girerek hesabını ve canlı maç telemetrini takip et:</div>");
                prSb.Append("<div class='w-row'><input id='wtNickInline' class='w-input' placeholder='War Thunder Nickname...' onkeydown=\"if(event.key==='Enter')saveWtNick()\"/><button type='button' class='w-btn' onclick='saveWtNick()'>Bağla</button></div>");
            }
            else
            {
                string encNick = Uri.EscapeDataString(nick);
                string htmlNick = System.Net.WebUtility.HtmlEncode(profSnap.Nickname is { Length: > 0 } sn ? sn : nick);
                string sqText = !string.IsNullOrEmpty(profSnap.Squadron) ? $" <span style='color:#c4b5fd;font-size:11px;'>[{System.Net.WebUtility.HtmlEncode(profSnap.Squadron)}]</span>" : "";
                string badgeRight = !string.IsNullOrEmpty(profSnap.Level)
                    ? $"<span class='wt-disc' style='background:#7c3aed;'>Lv.{System.Net.WebUtility.HtmlEncode(profSnap.Level)}</span>"
                    : (!string.IsNullOrEmpty(profSnap.RankLabel)
                        ? $"<span class='wt-badge'>{System.Net.WebUtility.HtmlEncode(profSnap.RankLabel)}</span>"
                        : "");

                prSb.Append($"<div id='wtNickEditRow' class='w-row' style='display:none;margin-bottom:8px;'><input id='wtNickInline' class='w-input' value='{System.Net.WebUtility.HtmlEncode(nick)}' placeholder='War Thunder Nickname...' onkeydown=\"if(event.key==='Enter')saveWtNick()\"/><button type='button' class='w-btn' onclick='saveWtNick()'>Kaydet</button></div>");
                prSb.Append($"<div style='display:flex;justify-content:space-between;align-items:center;margin-bottom:8px;gap:6px;'><b style='font-size:13.5px;color:#fff;'>{htmlNick}{sqText}</b>{badgeRight}</div>");

                bool hasModes = profSnap.Arcade != null || profSnap.Realistic != null || profSnap.Simulator != null;
                if (hasModes)
                {
                    prSb.Append("<div class='wt-mode-tabs' id='wtModeTabs'>");
                    if (profSnap.Realistic != null) prSb.Append("<button type='button' class='wt-mode-btn' data-mode='r' onclick=\"setWtMode('r')\">RB · Gerçekçi</button>");
                    if (profSnap.Arcade != null) prSb.Append("<button type='button' class='wt-mode-btn' data-mode='a' onclick=\"setWtMode('a')\">AB · Basit</button>");
                    if (profSnap.Simulator != null) prSb.Append("<button type='button' class='wt-mode-btn' data-mode='s' onclick=\"setWtMode('s')\">SB · Sim</button>");
                    prSb.Append("</div>");
                    prSb.Append("<div id='wtStatsGrid' style='display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:6px;margin-bottom:7px;'></div>");
                    prSb.Append("<div id='wtEffBarWrap' style='margin-bottom:7px;'></div>");
                    prSb.Append("<div id='wtStatsSub' class='wt-sub'></div>");
                }
                else if (!string.IsNullOrEmpty(profSnap.Battles) || !string.IsNullOrEmpty(profSnap.WinRate) || !string.IsNullOrEmpty(profSnap.Kills))
                {
                    prSb.Append("<div style='display:grid;grid-template-columns:repeat(3,1fr);gap:6px;margin-bottom:8px;'>");
                    prSb.Append($"<div class='wt-stat'><span>Savaş</span><b>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(profSnap.Battles) ? "—" : profSnap.Battles)}</b></div>");
                    prSb.Append($"<div class='wt-stat'><span>Kazanma</span><b>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(profSnap.WinRate) ? "—" : profSnap.WinRate)}</b></div>");
                    prSb.Append($"<div class='wt-stat'><span>İmha</span><b>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(profSnap.Kills) ? "—" : profSnap.Kills)}</b></div>");
                    prSb.Append("</div>");
                }
                else
                {
                    prSb.Append($"<div class='wt-empty' style='margin-bottom:6px;'>{System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(profSnap.StatusNote) ? "Profil bağlantısı aktif." : profSnap.StatusNote)}</div>");
                }

                var footNote = !string.IsNullOrEmpty(profSnap.LastStatDate) && profSnap.LastStatDate.Length >= 10
                    ? $"<span style='opacity:.75'>{System.Net.WebUtility.HtmlEncode(profSnap.LastStatDate[..10])}</span>"
                    : "<span>Profil</span>";
                prSb.Append($"<div class='wt-foot'>{footNote}<div style='display:flex;gap:8px;flex-wrap:wrap;'><a href='https://warthunder.com/en/community/userinfo/?nick={encNick}'>Resmi</a><a href='https://statshark.net/player/{encNick}'>StatShark</a><a href='https://thunderskill.com/en/stat/{encNick}'>ThunderSkill ↗</a></div></div>");
            }
            prSb.Append("</div>");

            var modesPayload = JsonSerializer.Serialize(new
            {
                nick = nick,
                pref = string.IsNullOrWhiteSpace(profSnap.PreferredMode) ? "r" : profSnap.PreferredMode,
                a = profSnap.Arcade,
                r = profSnap.Realistic,
                s = profSnap.Simulator
            });

            prSb.Append($$"""
                <script>(function(){
                  const WT_DATA = {{modesPayload}};
                  window.toggleWtNickEdit = function(){
                    const row = document.getElementById('wtNickEditRow');
                    if(!row) return;
                    row.style.display = row.style.display === 'none' ? 'flex' : 'none';
                    if(row.style.display === 'flex') document.getElementById('wtNickInline')?.focus();
                  };
                  window.saveWtNick = function(){
                    const v = (document.getElementById('wtNickInline')?.value || '').trim();
                    if(!v) return;
                    window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'set_wt_nickname',value:v}));
                  };
                  function fmtNum(n){ return Number(n || 0).toLocaleString('tr-TR'); }
                  function fmtDec(n, d){ return Number(n || 0).toFixed(d).replace('.', ','); }
                  window.setWtMode = function(mode){
                    const m = WT_DATA[mode] || WT_DATA.r || WT_DATA.a || WT_DATA.s;
                    const grid = document.getElementById('wtStatsGrid');
                    const sub = document.getElementById('wtStatsSub');
                    if(!m || !grid) return;
                    document.querySelectorAll('#wtModeTabs .wt-mode-btn').forEach(b => {
                      b.classList.toggle('active', b.dataset.mode === mode);
                    });
                    const wrDelta = (m.WinRate || 0) - (m.PrevWinRate || m.WinRate || 0);
                    const deltaHtml = Math.abs(wrDelta) >= 0.05
                      ? `<em style="font-style:normal;font-size:9.5px;margin-left:3px;color:${wrDelta>0?'#34d399':'#f87171'}">${wrDelta>0?'+':''}${fmtDec(wrDelta,1)}</em>` : '';
                    const effColor = m.Efficiency >= 65 ? '#34d399' : (m.Efficiency >= 50 ? '#fbbf24' : '#e2e8f0');
                    grid.innerHTML =
                      `<div class="wt-stat"><span>Savaş</span><b>${fmtNum(m.Missions)}</b></div>` +
                      `<div class="wt-stat"><span>Kazanma</span><b>%${fmtDec(m.WinRate,1)}${deltaHtml}</b></div>` +
                      `<div class="wt-stat"><span>K/D</span><b>${fmtDec(m.Kd,2)}</b></div>` +
                      `<div class="wt-stat"><span>Verim</span><b style="color:${effColor}">${m.Efficiency > 0 ? '%' + fmtDec(m.Efficiency,1) : '—'}</b></div>`;
                    const effWrap = document.getElementById('wtEffBarWrap');
                    if(effWrap && m.Efficiency > 0){
                      const effPct = Math.min(100, Math.max(5, Math.round(m.Efficiency)));
                      effWrap.innerHTML = `<div class="wt-ev-bar" title="Verimlilik: %${fmtDec(m.Efficiency,1)}"><div class="wt-ev-fill" style="width:${effPct}%;background:${effColor};"></div></div>`;
                    }
                    if(sub){
                      sub.innerHTML =
                        `<span>Maç/İmha: <b>${fmtDec(m.KillsPerBattle,1)}</b></span>` +
                        `<span>Hava K/D: <b>${fmtDec(m.KdAir,1)}</b></span>` +
                        `<span>Kara K/D: <b>${fmtDec(m.KdGround,1)}</b></span>` +
                        `<span>Zafer: <b>${fmtNum(m.Wins)}</b></span>`;
                    }
                  };
                  if (WT_DATA.r || WT_DATA.a || WT_DATA.s) setWtMode(WT_DATA.pref || 'r');

                  // Live War Thunder localhost:8111 Telemetry + Match Kill/Death/Award Feed
                  const NATIONS = { germ:'DE', ussr:'USSR', us:'US', uk:'UK', jp:'JP', cn:'CN', it:'IT', fr:'FR', sw:'SE', il:'IL' };
                  function formatVehicle(raw){
                    if(!raw) return 'War Thunder';
                    let s = String(raw).replace(/^(tankModels|ships|helicopters|aircraft)\//i, '');
                    let nat = '';
                    const parts = s.split('_');
                    if(parts.length > 1 && NATIONS[parts[0].toLowerCase()]){
                      nat = NATIONS[parts.shift().toLowerCase()] + ' · ';
                    }
                    const pretty = parts.map(w => {
                      const lw = w.toLowerCase();
                      if(lw === 'pzkpfw') return 'Pz.Kpfw.';
                      if(lw === 'ausf') return 'Ausf.';
                      if(lw === 'stug') return 'StuG';
                      if(lw === 'sdkfz') return 'Sd.Kfz.';
                      if(/^(i|ii|iii|iv|v|vi|vii|viii|ix|x)$/.test(lw)) return w.toUpperCase();
                      if(w.length <= 2) return w.toUpperCase();
                      return w.charAt(0).toUpperCase() + w.slice(1);
                    }).join(' ');
                    return nat + pretty;
                  }
                  function cleanObj(txt){
                    if(!txt) return '';
                    return String(txt)
                      .replace(/â•¸|╠╝/g, 'A').replace(/â•¹|╠╣/g, 'B').replace(/â•º|╠║/g, 'C')
                      .replace(/[^\x20-\x7E\u00C0-\u024F\u0400-\u04FF]/g, '').replace(/\s+/g, ' ').trim();
                  }
                  async function fetchJson(url, ms){
                    const ctl = new AbortController();
                    const tm = setTimeout(() => ctl.abort(), ms || 1100);
                    try {
                      const r = await fetch(url, { signal: ctl.signal });
                      clearTimeout(tm);
                      if(!r.ok) return null;
                      return await r.json();
                    } catch { clearTimeout(tm); return null; }
                  }

                  let lastEvtId = 0, lastDmgId = 0, matchKills = 0, matchDeaths = 0, matchAwards = 0;
                  let recentFeed = [];
                  let wasInBattle = false;
                  const nickLow = (WT_DATA.nick || '').toLowerCase();

                  function resetMatch(){
                    lastEvtId = 0; lastDmgId = 0; matchKills = 0; matchDeaths = 0; matchAwards = 0; recentFeed = [];
                  }

                  async function pollWtLocal(){
                    if(document.hidden || !document.hasFocus()) return;
                    const badge = document.getElementById('wtLiveBadge');
                    const box = document.getElementById('wtLiveBox');
                    if(!badge || !box) return;

                    const ind = await fetchJson('http://127.0.0.1:8111/indicators', 1000);
                    if(!ind){
                      badge.textContent = 'Oyun Kapalı';
                      badge.className = 'wt-badge';
                      box.style.display = 'none';
                      if(wasInBattle){ wasInBattle = false; resetMatch(); }
                      return;
                    }
                    if(!ind.valid){
                      badge.textContent = 'Hangarda';
                      badge.className = 'wt-badge hangar';
                      box.style.display = 'block';
                      box.innerHTML = '<div style="color:#fde68a;">Oyun açık (Hangarda) — maça girdiğinde canlı araç ve skor takibi otomatik başlar.</div>';
                      if(wasInBattle){ wasInBattle = false; resetMatch(); }
                      return;
                    }

                    if(!wasInBattle){ wasInBattle = true; resetMatch(); }
                    const army = (ind.army || '').toLowerCase();
                    const armyLabel = army === 'tank' ? 'Tank' : (army === 'air' ? 'Uçak' : (army === 'ship' ? 'Gemi' : 'Savaşta'));
                    badge.textContent = 'Savaşta · ' + armyLabel;
                    badge.className = 'wt-badge live';

                    const [st, mis, hud] = await Promise.all([
                      army !== 'tank' ? fetchJson('http://127.0.0.1:8111/state', 900) : Promise.resolve(null),
                      fetchJson('http://127.0.0.1:8111/mission.json', 900),
                      fetchJson(`http://127.0.0.1:8111/hudmsg?lastEvt=${lastEvtId}&lastDmg=${lastDmgId}`, 900)
                    ]);

                    if(hud && Array.isArray(hud.damage)){
                      for(const d of hud.damage){
                        if(d.id > lastDmgId) lastDmgId = d.id;
                        const msg = String(d.msg || '');
                        const low = msg.toLowerCase();
                        if(nickLow && low.includes(nickLow)){
                          if(low.includes(' has achieved ')) matchAwards++;
                          else if(low.startsWith(nickLow) && (low.includes(' destroyed ') || low.includes(' shot down '))) matchKills++;
                          else if(low.includes(' destroyed ' + nickLow) || low.includes(' shot down ' + nickLow)) matchDeaths++;
                          recentFeed.unshift(msg);
                          if(recentFeed.length > 2) recentFeed.pop();
                        }
                      }
                    }
                    if(hud && Array.isArray(hud.events)){
                      for(const ev of hud.events){ if(ev.id > lastEvtId) lastEvtId = ev.id; }
                    }

                    const veh = formatVehicle(ind.type || ind.army);
                    const chips = [];
                    if(army === 'tank'){
                      if(ind.speed != null) chips.push(`Hız: ${Math.round(Math.abs(ind.speed))} km/s`);
                      if(ind.gear != null){
                        const n = ind.gear_neutral || 0;
                        const g = ind.gear === 0 ? 'R' : (ind.gear === n ? 'N' : (ind.gear > n ? (ind.gear - n) : ('R' + (n - ind.gear))));
                        chips.push(`Vites: ${g}`);
                      }
                      if(ind.rpm != null && ind.rpm > 0) chips.push(`${Math.round(ind.rpm)} RPM`);
                      if(ind.crew_total > 0) chips.push(`Mürettebat: ${Math.round(ind.crew_current ?? ind.crew_total)}/${Math.round(ind.crew_total)}`);
                      if(ind.stabilizer > 0) chips.push('STAB');
                      if(ind.lws > 0) chips.push('LWS');
                    } else {
                      const ias = st && st['IAS, km/h'] != null ? Math.round(st['IAS, km/h']) : (ind.speed != null ? Math.round(ind.speed * 3.6) : null);
                      const alt = st && st['H, m'] != null ? Math.round(st['H, m']) : (ind.altitude_hour != null ? Math.round(ind.altitude_hour) : null);
                      const thr = st && st['throttle 1, %'] != null ? Math.round(st['throttle 1, %']) : null;
                      if(ias != null) chips.push(`IAS: ${ias} km/s`);
                      if(alt != null) chips.push(`İrtifa: ${alt} m`);
                      if(thr != null) chips.push(`Gaz: %${thr}`);
                    }

                    let html = `<div style="display:flex;justify-content:space-between;align-items:center;gap:6px;margin-bottom:4px;"><b style="color:#ecfdf5;font-size:12px;">${veh}</b>`;
                    if(nickLow){
                      html += `<span style="font-size:11px;color:#6ee7b7;font-weight:600;">Maç: ${matchKills} İmha · ${matchDeaths} Ölüm${matchAwards>0?' · '+matchAwards+' Ödül':''}</span>`;
                    }
                    html += `</div>`;
                    if(chips.length) html += `<div style="font-size:11px;color:#a7f3d0;opacity:.92;">${chips.join('  •  ')}</div>`;
                    const obj = mis && Array.isArray(mis.objectives) && mis.objectives[0] ? cleanObj(mis.objectives[0].text) : '';
                    if(obj) html += `<div class="wt-live-feed" style="color:#94a3b8;">Görev: ${obj}</div>`;
                    if(recentFeed.length) html += `<div class="wt-live-feed">${recentFeed[0]}</div>`;

                    box.style.display = 'block';
                    box.innerHTML = html;
                  }
                  pollWtLocal();
                  setInterval(pollWtLocal, 2500);
                })();</script>
                """);
            widgets.Add(prSb.ToString());
        }
        if (Data.NewTabShowFreeGames && !suppressLiveBg)
        {
            var fgList = FreeGamesService.GetCached();
            var fgSb = new System.Text.StringBuilder();
            fgSb.Append("<div class='widget' style='min-width:290px;max-width:340px;'>");
            fgSb.Append("<div class='w-title' style='display:flex;justify-content:space-between;align-items:center;'><span>◈ Ücretsiz Oyun Radarı</span><span class='wt-badge live'>Epic Games</span></div>");
            if (fgList.Count == 0)
            {
                fgSb.Append("<div style='font-size:12px;color:#94a3b8;padding:4px 0;'>Haftalık ücretsiz oyunlar yükleniyor...</div>");
            }
            else
            {
                fgSb.Append("<div style='display:flex;flex-direction:column;gap:7px;'>");
                foreach (var g in fgList.Take(4))
                {
                    var safeT = System.Net.WebUtility.HtmlEncode(g.Title);
                    var safeU = System.Net.WebUtility.HtmlEncode(g.Url);
                    var safeSt = System.Net.WebUtility.HtmlEncode(g.StatusText);
                    var safePr = System.Net.WebUtility.HtmlEncode(g.OriginalPrice);
                    var badgeStyle = g.IsActiveNow
                        ? "background:#16a34a;color:#fff;"
                        : "background:rgba(148,163,184,.2);color:#cbd5e1;";
                    var badgeLbl = g.IsActiveNow ? "ÜCRETSİZ" : "YAKINDA";
                    var thumbHtml = !string.IsNullOrEmpty(g.ImageUrl)
                        ? $"<img src='{System.Net.WebUtility.HtmlEncode(g.ImageUrl)}' style='width:52px;height:34px;object-fit:cover;border-radius:6px;flex-shrink:0;' onerror=\"this.style.display='none'\"/>"
                        : "";
                    fgSb.Append(
                        $"<a class='wt-item' href='{safeU}' style='gap:8px;align-items:center;'>" +
                        thumbHtml +
                        $"<div style='min-width:0;flex:1;'>" +
                        $"<div style='font-size:12px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;'>{safeT}</div>" +
                        $"<div style='font-size:10.5px;color:#94a3b8;'>{safeSt}" + (!string.IsNullOrEmpty(safePr) ? $" • <span style='text-decoration:line-through;opacity:.7;'>{safePr}</span>" : "") + "</div>" +
                        "</div>" +
                        $"<span style='font-size:9.5px;font-weight:800;padding:2px 6px;border-radius:6px;flex-shrink:0;{badgeStyle}'>{badgeLbl}</span>" +
                        "</a>");
                }
                fgSb.Append("</div>");
            }
            fgSb.Append("</div>");
            widgets.Add(fgSb.ToString());
        }
        if (Data.NewTabShowWarThunderSaleCalendar)
        {
            widgets.Add("""
                <div class="widget wt-widget" id="wtCalWidget">
                  <div class="wt-hdr">
                    <div class="w-title" style="margin:0">📅 War Thunder İndirim Takvimi</div>
                    <a href="https://store.gaijin.net/catalog.php?category=WarThunderPacks" style="font-size:10.5px;color:#7e9ad0;text-decoration:none;font-weight:600;flex-shrink:0;">Mağaza ↗</a>
                  </div>
                  <div id="wtCalNext" style="background:rgba(245,158,11,.13);border:1px solid rgba(245,158,11,.38);border-radius:8px;padding:7px 10px;margin-bottom:8px;font-size:11.5px;color:#fde68a;font-weight:600;line-height:1.35;">Hesaplanıyor...</div>
                  <div id="wtCalList" class="wt-list"></div>
                  <div class="wt-foot"><span>Yıllık Gaijin Takvimi</span><a href="https://warthunder.com/en/news/?tags=Sale">İndirim Haberleri ↗</a></div>
                  <script>(function(){
                    const now = new Date();
                    const y = now.getFullYear();
                    const events = [
                      { icon:'🧧', name:'Ay Yeni Yılı İndirimi', sm:1, sd:29, em:2, ed:5, disc:'%30–50 Paket', label:'29 Oca – 5 Şub' },
                      { icon:'🎖', name:'Mayıs / Zafer Günü', sm:4, sd:29, em:5, ed:13, disc:'%30 SL/GE • %50 Paket', label:'29 Nis – 13 May' },
                      { icon:'☀', name:'Yaz İndirimi (Summer)', sm:6, sd:24, em:7, ed:8, disc:'%50 Mağaza Paketi', label:'24 Haz – 8 Tem' },
                      { icon:'🎂', name:'WT Yıldönümü', sm:10, sd:29, em:11, ed:12, disc:'%50 SL/GE/Prem/Paket', label:'29 Eki – 12 Kas' },
                      { icon:'🖤', name:'Black Friday', sm:11, sd:24, em:11, ed:30, disc:'Özel Siyah Araçlar', label:'24 – 30 Kas' },
                      { icon:'❄', name:'Kış / Yılbaşı (Oyun İçi)', sm:12, sd:18, em:12, ed:26, disc:'%50 SL/GE/Premium', label:'18 – 26 Ara' },
                      { icon:'🎁', name:'Kış / Yılbaşı (Mağaza)', sm:12, sd:26, em:1, ed:2, disc:'%50 Mağaza Paketi', label:'26 Ara – 2 Oca' }
                    ];
                    function resolve(ev){
                      const wraps = ev.em < ev.sm;
                      let s, e;
                      // Handle Jan 1-2 for Dec->Jan cross-year sales first!
                      if (wraps) {
                        const prevS = new Date(y - 1, ev.sm - 1, ev.sd, 0, 0, 0);
                        const prevE = new Date(y, ev.em - 1, ev.ed, 23, 59, 59);
                        if (now >= prevS && now <= prevE) { s = prevS; e = prevE; }
                      }
                      if (!s) {
                        s = new Date(y, ev.sm - 1, ev.sd, 0, 0, 0);
                        e = new Date(wraps ? y + 1 : y, ev.em - 1, ev.ed, 23, 59, 59);
                        if (now > e) {
                          s = new Date(y + 1, ev.sm - 1, ev.sd, 0, 0, 0);
                          e = new Date(wraps ? y + 2 : y + 1, ev.em - 1, ev.ed, 23, 59, 59);
                        }
                      }
                      const active = now >= s && now <= e;
                      const daysToStart = Math.max(0, Math.ceil((s - now) / 86400000));
                      const daysLeft = active ? Math.max(1, Math.ceil((e - now) / 86400000)) : 0;
                      const pct = active ? Math.min(100, Math.max(5, Math.round(((now - s) / Math.max(1, e - s)) * 100))) : 0;
                      return { ...ev, s, e, active, daysToStart, daysLeft, pct };
                    }
                    const items = events.map(resolve).sort((a,b) => (a.active !== b.active ? (a.active ? -1 : 1) : a.daysToStart - b.daysToStart));
                    const next = items[0];
                    const nextEl = document.getElementById('wtCalNext');
                    if (nextEl && next) {
                      if (next.active) {
                        nextEl.style.background = 'rgba(220,38,38,.16)';
                        nextEl.style.borderColor = 'rgba(248,113,113,.45)';
                        nextEl.style.color = '#fecaca';
                        nextEl.innerHTML = `🔥 <b>${next.name}</b> şu an AKTİF — <b>${next.daysLeft} gün kaldı</b> (${next.disc})<div class="wt-ev-bar" style="margin-top:5px;"><div class="wt-ev-fill" style="width:${next.pct}%;background:#f87171;"></div></div>`;
                      } else {
                        nextEl.innerHTML = `⏳ Sıradaki: <b>${next.name}</b> — <b>${next.daysToStart} gün</b> kaldı (${next.disc})`;
                      }
                    }
                    const listEl = document.getElementById('wtCalList');
                    if (listEl) {
                      listEl.innerHTML = items.map(it => {
                        const badge = it.active
                          ? `<span style="background:#dc2626;color:#fff;padding:2px 6px;border-radius:5px;font-size:9.5px;font-weight:800;flex-shrink:0;">AKTİF • ${it.daysLeft}g</span>`
                          : `<span style="background:rgba(148,163,184,.16);color:#cbd5e1;padding:2px 6px;border-radius:5px;font-size:9.5px;font-weight:600;flex-shrink:0;">${it.daysToStart}g</span>`;
                        return `<a class="wt-item${it.active ? ' wish' : ''}" href="https://warthunder.com/en/news/?tags=Sale" style="display:flex;justify-content:space-between;align-items:center;gap:8px;padding:6px 8px;">` +
                               `<div style="min-width:0;flex:1;"><div style="font-weight:600;color:#e2e8f0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${it.icon} ${it.name}</div>` +
                               `<div style="font-size:10px;color:#94a3b8;">${it.label} • ${it.disc}</div></div>${badge}</a>`;
                      }).join('');
                    }
                  })();</script>
                </div>
                """);
        }
        if (Data.NewTabShowGitHubRepos)
        {
            var ghUser = (Data.GitHubReposUsername ?? "").Trim().TrimStart('@');
            var safeGhUser = System.Net.WebUtility.HtmlEncode(ghUser);
            var jsGhUser = System.Text.Json.JsonSerializer.Serialize(ghUser);
            var ghSb = new System.Text.StringBuilder();
            ghSb.Append("<div class='widget' style='min-width:300px;max-width:360px;'>");
            ghSb.Append("<div class='w-title' style='display:flex;justify-content:space-between;align-items:center;'>" +
                        "<span>⌘ GitHub Repoları</span>" +
                        $"<button type='button' onclick='editGhUser()' title='GitHub kullanıcı adını değiştir' style='background:rgba(255,255,255,.07);border:1px solid rgba(255,255,255,.12);color:#cbd5e1;border-radius:6px;padding:2px 7px;font-size:10.5px;cursor:pointer;'>{(string.IsNullOrEmpty(ghUser) ? "Ayarla" : "@" + safeGhUser)}</button>" +
                        "</div>");
            ghSb.Append("<div id='ghUserForm' style='display:" + (string.IsNullOrEmpty(ghUser) ? "flex" : "none") + ";gap:6px;margin-bottom:8px;'>" +
                        $"<input id='ghUserInput' type='text' value='{safeGhUser}' placeholder='GitHub kullanıcı adı (örn. octocat)' style='flex:1;min-width:0;background:rgba(0,0,0,.32);border:1px solid rgba(255,255,255,.14);border-radius:7px;padding:5px 8px;color:#fff;font-size:11.5px;outline:none;'/>" +
                        "<button type='button' onclick='saveGhUser()' style='background:#5b76a8;border:none;color:#fff;border-radius:7px;padding:5px 10px;font-size:11.5px;font-weight:600;cursor:pointer;'>Kaydet</button>" +
                        "</div>");
            ghSb.Append("<div id='ghRepoList' style='display:flex;flex-direction:column;gap:6px;font-size:12px;color:#94a3b8;'>" +
                        (string.IsNullOrEmpty(ghUser) ? "Public repolarını görmek için yukarıya GitHub kullanıcı adını gir." : "Repolar yükleniyor...") +
                        "</div>");
            ghSb.Append("</div>");
            ghSb.Append($$"""
                <script>(function(){
                  const user = {{jsGhUser}};
                  window.editGhUser = function(){
                    const f = document.getElementById('ghUserForm');
                    if(f){ f.style.display = f.style.display === 'none' ? 'flex' : 'none'; const i=document.getElementById('ghUserInput'); if(i && f.style.display==='flex') i.focus(); }
                  };
                  window.saveGhUser = function(){
                    const i = document.getElementById('ghUserInput');
                    const v = (i ? i.value : '').trim().replace(/^@+/, '');
                    try { localStorage.removeItem('aether_gh_repos_' + user); } catch(e){}
                    window.chrome?.webview?.postMessage(JSON.stringify({type:'settings_action',action:'set_field',key:'gitHubReposUsername',value:v}));
                  };
                  if(!user) return;
                  const box = document.getElementById('ghRepoList');
                  function esc(s){ return String(s||'').replace(/[&<>'"]/g, c=>({'&':'&amp;','<':'&lt;','>':'&gt;',"'":'&#39;','"':'&quot;'}[c])); }
                  function render(repos){
                    if(!Array.isArray(repos) || repos.length === 0){ box.innerHTML = '<div>Public repo bulunamadı.</div>'; return; }
                    box.innerHTML = repos.slice(0,6).map(r => {
                      const lang = r.language ? `<span style="opacity:.8;">${esc(r.language)}</span>` : '';
                      const stars = `<span>★ ${Number(r.stargazers_count||0)}</span>`;
                      const desc = r.description ? `<div style="font-size:10.5px;color:#94a3b8;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;margin-top:1px;">${esc(r.description)}</div>` : '';
                      return `<a class="wt-item" href="${esc(r.html_url)}" style="display:flex;justify-content:space-between;align-items:center;gap:8px;padding:6px 8px;">` +
                             `<div style="min-width:0;flex:1;"><div style="font-size:12px;font-weight:600;color:#e2e8f0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${esc(r.name)}</div>${desc}</div>` +
                             `<div style="display:flex;flex-direction:column;align-items:flex-end;font-size:10px;color:#cbd5e1;flex-shrink:0;gap:1px;">${stars}${lang}</div></a>`;
                    }).join('');
                  }
                  const cacheKey = 'aether_gh_repos_' + user;
                  try {
                    const cached = JSON.parse(localStorage.getItem(cacheKey) || 'null');
                    if(cached && (Date.now() - cached.t) < 300000 && Array.isArray(cached.d)){ render(cached.d); return; }
                  } catch(e){}
                  fetch('https://api.github.com/users/' + encodeURIComponent(user) + '/repos?sort=updated&per_page=6', { headers: { 'Accept': 'application/vnd.github+json' } })
                    .then(r => r.ok ? r.json() : Promise.reject('HTTP ' + r.status))
                    .then(d => { try { localStorage.setItem(cacheKey, JSON.stringify({t:Date.now(), d})); } catch(e){} render(d); })
                    .catch(err => { box.innerHTML = `<div style="color:#fca5a5;">Yüklenemedi (${esc(err)}).</div>`; });
                })();</script>
                """);
            widgets.Add(ghSb.ToString());
        }
        if (Data.CustomWidgets != null && Data.CustomWidgets.Count > 0)
        {
            foreach (var cw in Data.CustomWidgets.Where(w => w.Enabled))
            {
                var safeId = System.Text.RegularExpressions.Regex.Replace(cw.Id ?? "cw", "[^a-zA-Z0-9_-]", "");
                var safeIcon = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(cw.Icon) ? "✦" : cw.Icon);
                var safeTitle = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(cw.Title) ? "Özel Widget" : cw.Title);
                var safeSub = System.Net.WebUtility.HtmlEncode(cw.Subtitle ?? "");
                var kind = (cw.Kind ?? "note").Trim().ToLowerInvariant();
                var (minW, maxW) = (cw.Size ?? "md").ToLowerInvariant() switch
                {
                    "sm" => ("220px", "260px"),
                    "lg" => ("380px", "480px"),
                    _ => ("280px", "350px")
                };
                int hPx = Math.Clamp(cw.HeightPx <= 0 ? 190 : cw.HeightPx, 100, 480);
                var accent = !string.IsNullOrWhiteSpace(cw.AccentColor) && cw.AccentColor.StartsWith('#') ? cw.AccentColor : accBright;
                var borderStyle = $"border-top:2px solid {System.Net.WebUtility.HtmlEncode(accent)};";

                var cwSb = new System.Text.StringBuilder();
                var safeRawId = System.Net.WebUtility.HtmlEncode(cw.Id ?? safeId);
                cwSb.Append($"<div class='widget cw-card' data-cwid='{safeRawId}' style='min-width:{minW};max-width:{maxW};{borderStyle}'>");
                cwSb.Append($"<div class='w-title' style='display:flex;justify-content:space-between;align-items:center;gap:6px;'><span>{safeIcon} {safeTitle}</span><div class='cw-edit-tools'><span style='font-size:11px;opacity:.6;cursor:grab;' title='Sürükleyerek sırala'>⠿</span><button type='button' class='cw-mini-btn' title='Boyut Değiştir (S/M/L)' onclick=\"cwCycleSize('{safeRawId}')\">⇄</button><button type='button' class='cw-mini-btn del' title='Widget Kaldır' onclick=\"cwDelete('{safeRawId}')\">×</button></div></div>");

                if (kind == "link" || kind == "links")
                {
                    var lines = (cw.Content ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (lines.Length == 0)
                    {
                        cwSb.Append("<div style='font-size:11.5px;color:#94a3b8;'>Bağlantı eklenmedi.</div>");
                    }
                    else
                    {
                        cwSb.Append("<div style='display:flex;flex-direction:column;gap:5px;'>");
                        foreach (var rawLine in lines.Take(12))
                        {
                            var parts = rawLine.Split('|', 2, StringSplitOptions.TrimEntries);
                            string lbl = parts.Length == 2 ? parts[0] : (string.IsNullOrEmpty(safeSub) ? rawLine : safeSub);
                            string href = parts.Length == 2 ? parts[1] : rawLine;
                            if (!href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                                href = "https://" + href;
                            cwSb.Append($"<a class='wt-item' href='{System.Net.WebUtility.HtmlEncode(href)}' style='display:flex;justify-content:space-between;align-items:center;gap:8px;padding:6px 9px;'>" +
                                        $"<div style='min-width:0;flex:1;'><div style='font-size:12px;font-weight:600;color:#e2e8f0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;'>{System.Net.WebUtility.HtmlEncode(lbl)}</div>" +
                                        $"<div style='font-size:10px;color:#94a3b8;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;'>{System.Net.WebUtility.HtmlEncode(href)}</div></div>" +
                                        $"<span style='font-size:12px;color:{System.Net.WebUtility.HtmlEncode(accent)};'>↗</span></a>");
                        }
                        cwSb.Append("</div>");
                    }
                }
                else if (kind == "checklist")
                {
                    var lines = (cw.Content ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var jsItems = System.Text.Json.JsonSerializer.Serialize(lines.Take(20));
                    cwSb.Append($"<div id='cw_chk_{safeId}' style='display:flex;flex-direction:column;gap:5px;font-size:12px;'></div>");
                    cwSb.Append($"<div class='cw-inline-add'><input id='cw_chk_in_{safeId}' type='text' placeholder='+ Madde ekle...' onkeydown=\"if(event.key==='Enter')window.__cwAddChk_{safeId}()\"/><button type='button' class='cw-mini-btn' onclick=\"window.__cwAddChk_{safeId}()\">+</button></div>");
                    cwSb.Append($$"""
                        <script>(function(){
                          const items = {{jsItems}};
                          const key = 'aether_cw_chk_{{safeId}}';
                          let st = {}; try { st = JSON.parse(localStorage.getItem(key)||'{}'); } catch(e){}
                          const host = document.getElementById('cw_chk_{{safeId}}');
                          function draw(){
                            host.innerHTML = '';
                            if(!items.length){ host.innerHTML = '<div style="color:#94a3b8;font-size:11.5px;">Madde eklenmedi.</div>'; return; }
                            items.forEach((txt, idx) => {
                              const done = !!st[idx];
                              const lbl = document.createElement('label');
                              lbl.style.cssText = 'display:flex;align-items:center;gap:7px;cursor:pointer;padding:3px 2px;color:' + (done ? '#64748b;text-decoration:line-through;' : '#e2e8f0;');
                              const cb = document.createElement('input');
                              cb.type = 'checkbox'; cb.checked = done; cb.style.cssText = 'accent-color:{{accent}};cursor:pointer;';
                              cb.onchange = () => { st[idx] = cb.checked; try{localStorage.setItem(key, JSON.stringify(st));}catch(e){} draw(); };
                              const sp = document.createElement('span'); sp.textContent = txt;
                              lbl.append(cb, sp); host.append(lbl);
                            });
                          }
                          window.__cwAddChk_{{safeId}} = function(){
                            const inp = document.getElementById('cw_chk_in_{{safeId}}');
                            const val = (inp?.value || '').trim();
                            if(!val) return;
                            items.push(val);
                            inp.value = '';
                            draw();
                            cwSaveContent('{{safeRawId}}', items.join('\n'));
                          };
                          draw();
                        })();</script>
                        """);
                }
                else if (kind == "countdown")
                {
                    var jsTarget = System.Text.Json.JsonSerializer.Serialize((cw.Content ?? "").Trim());
                    cwSb.Append($"<div id='cw_cd_{safeId}' style='font-size:19px;font-weight:800;letter-spacing:.02em;color:#f8fafc;padding:4px 0;'>...</div>");
                    if (!string.IsNullOrEmpty(safeSub))
                        cwSb.Append($"<div style='font-size:11px;color:#94a3b8;'>{safeSub}</div>");
                    cwSb.Append($$"""
                        <script>(function(){
                          const raw = {{jsTarget}};
                          const el = document.getElementById('cw_cd_{{safeId}}');
                          const tgt = Date.parse(raw);
                          if(!el || isNaN(tgt)){ if(el) el.textContent = 'Geçersiz tarih (YYYY-AA-GG)'; return; }
                          function tick(){
                            const diff = tgt - Date.now();
                            if(diff <= 0){ el.textContent = '🎉 Süre doldu!'; return; }
                            const d = Math.floor(diff/86400000);
                            const h = Math.floor((diff%86400000)/3600000);
                            const m = Math.floor((diff%3600000)/60000);
                            el.textContent = `${d}g  ${h}s  ${m}dk`;
                          }
                          tick(); setInterval(tick, 30000);
                        })();</script>
                        """);
                }
                else if (kind == "progress")
                {
                    var raw = (cw.Content ?? "").Trim().Replace("%", "");
                    double pct = 0;
                    string label = cw.Content ?? "0%";
                    if (raw.Contains('/'))
                    {
                        var p = raw.Split('/');
                        if (double.TryParse(p[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var a) &&
                            double.TryParse(p[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var b) && b > 0)
                            pct = Math.Clamp(a / b * 100.0, 0, 100);
                    }
                    else if (double.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v))
                    {
                        pct = Math.Clamp(v, 0, 100);
                        label = $"{pct:0}%";
                    }
                    if (!string.IsNullOrEmpty(safeSub))
                        cwSb.Append($"<div style='font-size:11px;color:#94a3b8;margin-bottom:6px;'>{safeSub}</div>");
                    cwSb.Append($"<div style='display:flex;justify-content:space-between;align-items:center;font-size:11.5px;color:#e2e8f0;font-weight:600;margin-bottom:5px;'><span>İlerleme</span><div style='display:flex;align-items:center;gap:5px;'><button type='button' class='cw-mini-btn' onclick=\"window.__cwProg_{safeId}(-10)\">−10</button><span id='cw_plbl_{safeId}'>{System.Net.WebUtility.HtmlEncode(label)}</span><button type='button' class='cw-mini-btn' onclick=\"window.__cwProg_{safeId}(+10)\">+10</button></div></div>");
                    cwSb.Append($"<div style='width:100%;height:9px;border-radius:99px;background:rgba(255,255,255,.1);overflow:hidden;'><div id='cw_pbar_{safeId}' style='width:{pct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}%;height:100%;background:{System.Net.WebUtility.HtmlEncode(accent)};border-radius:99px;transition:width .2s;'></div></div>");
                    cwSb.Append($"<script>(function(){{let p={pct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)};window.__cwProg_{safeId}=function(d){{p=Math.max(0,Math.min(100,Math.round(p+d)));const b=document.getElementById('cw_pbar_{safeId}');const l=document.getElementById('cw_plbl_{safeId}');if(b)b.style.width=p+'%';if(l)l.textContent=p+'%';cwSaveContent('{safeRawId}',p+'%');}};}})();</script>");
                }
                else if (kind == "iframe")
                {
                    var srcUrl = (cw.Content ?? "").Trim();
                    var jsSrc = System.Text.Json.JsonSerializer.Serialize(srcUrl);
                    cwSb.Append($"<div style='display:flex;justify-content:space-between;align-items:center;margin-bottom:6px;gap:6px;'><span style='font-size:10.5px;color:#94a3b8;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;'>{System.Net.WebUtility.HtmlEncode(srcUrl)}</span><button type='button' class='cw-mini-btn' title='Web adresini değiştir' onclick='cwEditIframeUrl(\"{safeRawId}\", {jsSrc})'>🔗 URL</button></div>");
                    if (srcUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || srcUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    {
                        cwSb.Append($"<iframe src='{System.Net.WebUtility.HtmlEncode(srcUrl)}' style='width:100%;height:{hPx}px;border:1px solid rgba(255,255,255,.08);border-radius:8px;background:rgba(0,0,0,.25);' sandbox='allow-scripts allow-same-origin allow-forms allow-popups' loading='lazy'></iframe>");
                    }
                    else
                    {
                        cwSb.Append("<div style='font-size:11.5px;color:#94a3b8;'>Geçerli bir https:// adresi girin.</div>");
                    }
                }
                else if (kind == "html")
                {
                    cwSb.Append($"<div class='cw-html' style='font-size:12px;color:#e2e8f0;max-height:{hPx}px;overflow:auto;'>{cw.Content}</div>");
                }
                else // note (inline editable right on the New Tab card!)
                {
                    var body = System.Net.WebUtility.HtmlEncode(cw.Content ?? "");
                    if (!string.IsNullOrEmpty(safeSub))
                        cwSb.Append($"<div style='font-size:11px;color:#94a3b8;margin-bottom:4px;'>{safeSub}</div>");
                    cwSb.Append($"<div class='cw-note-edit' contenteditable='true' spellcheck='false' title='Düzenlemek için tıkla (otomatik kaydedilir)' onblur=\"cwSaveContent('{safeRawId}', this.innerText)\">{body}</div>");
                }
                cwSb.Append("</div>");
                widgets.Add(cwSb.ToString());
            }
        }
        widgets.Add("<button type='button' class='cw-add-card' onclick='openWidgetGallery()'><span style='font-size:24px;line-height:1;'>+</span><span>Yeni Widget Ekle</span></button>");
        var widgetsHtml = $"<div class='widgets'>{string.Join("\n", widgets)}</div>";

        EnsureSpeedDialInitialized();
        int tileCols = Math.Clamp(Data.NewTabTileCols, 4, 8);
        var tileCls = Data.NewTabTileStyle switch
        {
            "icon_only" => "tile tile-icon-only",
            "compact" => "tile tile-compact",
            _ => "tile"
        };
        var sdList = Data.SpeedDialItems.Take(24).ToList();
        var tilesHtml = string.Join("\n", sdList.Select((b, idx) =>
        {
            var ch = string.IsNullOrWhiteSpace(b.Title) ? "A" : b.Title.Trim()[0].ToString().ToUpperInvariant();
            var safeTitle = System.Net.WebUtility.HtmlEncode(b.Title);
            var safeUrl = System.Net.WebUtility.HtmlEncode(b.Url);
            string iconInner = ch;
            if (Data.NewTabUseFavicons && Uri.TryCreate(b.Url, UriKind.Absolute, out var bu) && bu.Scheme.StartsWith("http"))
            {
                var favUrl = $"https://www.google.com/s2/favicons?sz=64&domain={Uri.EscapeDataString(bu.Host)}";
                iconInner = $"<img src='{favUrl}' style='width:24px;height:24px;border-radius:6px;' onerror=\"this.replaceWith(document.createTextNode('{ch}'))\"/>";
            }
            return $"<div class='tile-wrap'><a class='{tileCls}' href='{safeUrl}' title='{safeTitle}'><div class='tile-icon'>{iconInner}</div><div class='tile-label'>{safeTitle}</div></a><button type='button' class='tile-del' title='Hızlı Erişimden Kaldır' onclick='removeSd({idx})'>×</button></div>";
        }));
        tilesHtml += $"\n<button type='button' class='{tileCls} tile-add' title='Hızlı Erişim Kısayolu Ekle' onclick='openSdModal()'><div class='tile-icon'>+</div><div class='tile-label'>Ekle</div></button>";

        var sdUrls = new HashSet<string>(sdList.Select(x => x.Url), StringComparer.OrdinalIgnoreCase);
        var bmOptsHtml = string.Join("", Data.Bookmarks
            .Where(b => !sdUrls.Contains(b.Url))
            .Select(b => $"<option value='{System.Net.WebUtility.HtmlEncode(b.Url)}' data-title='{System.Net.WebUtility.HtmlEncode(b.Title)}'>{System.Net.WebUtility.HtmlEncode(b.Title)}</option>"));

        var html = $$"""
<!DOCTYPE html>
<html lang="{{LocalizationService.CurrentCode}}" dir="{{(LocalizationService.IsRtlLanguage() ? "rtl" : "ltr")}}">
<head>
<meta charset="utf-8"/>
<title>{{brand}} — Hızlı Başlangıç</title>
<style>
  * { box-sizing: border-box; }
  body {
    margin: 0; min-height: 100vh; background: {{bgCss}};
    color: #f1f5f9; font-family: "{{font}}", "Segoe UI", system-ui, sans-serif;
    display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 20px; padding: 28px 18px;
    overflow-x: hidden;
  }
  body > *:not(#bgCanvas):not(#bgvid):not(#bgOverlay):not(#bgvidErr):not(#wpDock):not(#widgetPanel):not(#aetherOrbs) { position: relative; z-index: 2; }
  /* Ambient drifting radial glow orbs (pure GPU transform, pauses when tab hidden!) */
  #aetherOrbs { position: fixed; inset: 0; pointer-events: none; z-index: 1; overflow: hidden; }
  .a-orb { position: absolute; border-radius: 999px; filter: blur(90px); will-change: transform; opacity: 0.72; }
  .a-orb-1 {
    width: 460px; height: 460px; top: -110px; left: -80px;
    background: radial-gradient(circle, rgba(139, 92, 246, 0.24) 0%, rgba(168, 85, 247, 0.08) 45%, transparent 72%);
    animation: orbDrift1 24s ease-in-out infinite alternate;
  }
  .a-orb-2 {
    width: 420px; height: 420px; bottom: -120px; right: -70px;
    background: radial-gradient(circle, rgba(249, 115, 22, 0.16) 0%, rgba(225, 29, 72, 0.07) 48%, transparent 72%);
    animation: orbDrift2 28s ease-in-out infinite alternate;
  }
  body.tab-hidden .a-orb { animation-play-state: paused !important; }
  @keyframes orbDrift1 { from { transform: translate3d(0, 0, 0) scale(1); } to { transform: translate3d(70px, 45px, 0) scale(1.08); } }
  @keyframes orbDrift2 { from { transform: translate3d(0, 0, 0) scale(1); } to { transform: translate3d(-65px, -40px, 0) scale(1.06); } }
  .clock { font-size: 64px; font-weight: 300; letter-spacing: -0.03em; font-variant-numeric: tabular-nums; color: #f8fafc; opacity: .96; margin-bottom: -10px; text-shadow: 0 6px 32px rgba(139, 92, 246, 0.24); }
  .clock-bold { font-weight: 600; letter-spacing: -0.02em; }
  .clock-mono { font-family: "Cascadia Code", Consolas, monospace; font-weight: 400; letter-spacing: 0.02em; }
  .clock-digital { font-family: "Cascadia Code", Consolas, monospace; font-weight: 600; letter-spacing: 0.04em; }
  .date-lbl { font-size: 12.5px; color: #94a3b8; letter-spacing: .02em; margin-top: -4px; }
  .greeting { font-size: 14.5px; color: #cbd5e1; font-weight: 400; margin-top: -6px; }
  .brand { font-size: 22px; font-weight: 600; letter-spacing: 0.16em; text-transform: uppercase; color: rgba(248, 250, 252, .88); }
  .stats { font-size: 12px; color: #a1a9bd; background: rgba(12, 12, 18, .78); border: 1px solid rgba(168, 85, 247, .24);
           padding: 6px 16px; border-radius: 999px; backdrop-filter: blur(12px); font-variant-numeric: tabular-nums;
           box-shadow: 0 6px 24px rgba(0, 0, 0, .35), inset 0 1px 0 rgba(255, 255, 255, .06); }
  .stats b { color: #f1f5f9; font-weight: 600; }
  .quote { font-size: 12.5px; color: #cbd5e1; opacity: .82; font-style: italic; text-align: center; max-width: 560px; cursor: pointer; transition: opacity .18s; user-select: none; }
  .quote:hover { opacity: 1; }
  .quote small { display: block; margin-top: 3px; font-style: normal; font-size: 11px; color: #8a93a2; }
  .search-form { width: min(600px, 88vw); }
  .search-box {
    width: 100%; padding: 13px 20px; border-radius: 12px;
    border: 1px solid rgba(255, 255, 255, .11); background: rgba(13, 13, 19, .82); color: #f8fafc; font-size: 14.5px; outline: none;
    backdrop-filter: blur(14px); box-shadow: 0 10px 34px rgba(0, 0, 0, .42), inset 0 1px 0 rgba(255, 255, 255, .05);
    transition: border-color .16s, background .16s, box-shadow .16s;
  }
  .search-box:focus {
    border-color: rgba(192, 132, 252, .55); background: rgba(16, 16, 24, .94);
    box-shadow: 0 0 0 3px rgba(139, 92, 246, .16), 0 12px 38px rgba(0, 0, 0, .52);
  }
  .tiles { display: grid; grid-template-columns: repeat({{tileCols}}, minmax(0, {{tileSz}}px)); justify-content: center; gap: 12px; max-width: min(92vw, {{tileCols * (tileSz + 16)}}px); }
  .tile-wrap { position: relative; width: 100%; }
  .tile-del {
    position: absolute; top: 5px; right: 5px; width: 20px; height: 20px; border-radius: 999px;
    border: 1px solid rgba(255,255,255,.14); background: rgba(15,18,26,.85); color: #cbd5e1;
    font-size: 13px; line-height: 1; cursor: pointer; opacity: 0; pointer-events: none;
    display: flex; align-items: center; justify-content: center; transition: opacity .14s, background .14s, color .14s;
  }
  .tile-wrap:hover .tile-del { opacity: 1; pointer-events: auto; }
  .tile-del:hover { background: rgba(239,68,68,.88); color: #fff; border-color: transparent; }
  .tile-add { border-style: dashed; opacity: .72; cursor: pointer; font-family: inherit; }
  .tile-add:hover { opacity: 1; }
  .sd-modal-bg {
    position: fixed; inset: 0; z-index: 99; background: rgba(5, 7, 12, .65); backdrop-filter: blur(6px);
    display: none; align-items: center; justify-content: center;
  }
  .sd-modal-bg.open { display: flex; }
  .sd-modal {
    width: min(370px, 92vw); background: #13161f; border: 1px solid rgba(255,255,255,.12);
    border-radius: 14px; padding: 18px 20px; box-shadow: 0 20px 60px rgba(0,0,0,.55);
    display: flex; flex-direction: column; gap: 10px;
  }
  .sd-modal h4 { margin: 0 0 2px; font-size: 14px; font-weight: 600; color: #f8fafc; }
  .sd-modal label { font-size: 11px; color: #94a3b8; display: block; margin-bottom: 3px; }
  .sd-modal input, .sd-modal select {
    width: 100%; background: #0c0e14; color: #f1f5f9; border: 1px solid rgba(255,255,255,.12);
    border-radius: 8px; padding: 8px 10px; font-size: 12.5px; outline: none; font-family: inherit;
  }
  .sd-modal input:focus, .sd-modal select:focus { border-color: {{accBright}}; }
  .sd-modal-btns { display: flex; justify-content: flex-end; gap: 8px; margin-top: 4px; }
  .tile {
    position: relative; overflow: hidden; transform-style: preserve-3d; will-change: transform;
    width: 100%; padding: 13px 10px; background: {{t.Card}}{{cardAlphaHex}}; border: 1px solid rgba(255, 255, 255, .09);
    border-radius: 12px; text-decoration: none; color: #e2e8f0; backdrop-filter: blur(12px);
    box-shadow: 0 8px 24px rgba(0, 0, 0, .32), inset 0 1px 0 rgba(255, 255, 255, .06);
    display: flex; flex-direction: column; align-items: center; gap: 8px;
    transition: transform .18s cubic-bezier(.22, 1, .36, 1), border-color .16s, box-shadow .18s;
  }
  .tile::after, .widget::after {
    content: ""; position: absolute; inset: 0; border-radius: inherit; pointer-events: none; opacity: 0;
    background: radial-gradient(220px circle at var(--mx, 50%) var(--my, 50%), rgba(192, 132, 252, .16), transparent 68%);
    transition: opacity .16s;
  }
  .tile:hover::after, .widget:hover::after { opacity: 1; }
  .tile-icon-only { padding: 12px; border-radius: 14px; }
  .tile-icon-only .tile-label { display: none; }
  .tile-compact { flex-direction: row; padding: 8px 12px; gap: 10px; }
  .tile-compact .tile-icon { width: 26px; height: 26px; border-radius: 7px; font-size: 12px; flex-shrink: 0; }
  .tile-compact .tile-label { text-align: left; }
  .tile:hover {
    border-color: rgba(192, 132, 252, .45);
    box-shadow: 0 14px 32px rgba(0, 0, 0, .48), 0 0 18px rgba(139, 92, 246, .16);
  }
  .tile-icon {
    width: 40px; height: 40px; border-radius: 10px;
    background: rgba(255, 255, 255, .08); border: 1px solid rgba(255, 255, 255, .10);
    display: flex; align-items: center; justify-content: center; font-size: 16px; font-weight: 600; color: #f1f5f9;
  }
  .tile-label { font-size: 11.5px; color: #cbd5e1; text-align: center; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; width: 100%; }
  .widgets { display: flex; flex-wrap: wrap; justify-content: center; align-items: stretch; gap: 14px; width: min(1160px, 94vw); }
  .widget {
    position: relative; overflow: hidden; transform-style: preserve-3d; will-change: transform;
    flex: 1 1 280px; max-width: 380px; min-width: 260px; box-sizing: border-box;
    display: flex; flex-direction: column;
    background: {{t.Surface}}{{cardAlphaHex}}; border: 1px solid rgba(255, 255, 255, .10);
    border-radius: 14px; padding: 15px 16px; backdrop-filter: blur(12px);
    box-shadow: 0 10px 30px rgba(0, 0, 0, .34), inset 0 1px 0 rgba(255, 255, 255, .05);
    transition: transform .2s cubic-bezier(.22, 1, .36, 1), border-color .16s, box-shadow .2s;
  }
  .widget:hover { border-color: rgba(192, 132, 252, .34); box-shadow: 0 16px 38px rgba(0, 0, 0, .48); }
  .w-title { font-size: 11px; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; color: #cbd5e1; margin-bottom: 8px; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .pomo-time { font-size: 30px; font-weight: 400; font-variant-numeric: tabular-nums; letter-spacing: 0.02em; margin-bottom: 8px; color: #f8fafc; }
  .w-row { display: flex; gap: 6px; }
  .w-btn { background: rgba(255, 255, 255, .06); color: #e2e8f0; border: 1px solid rgba(255, 255, 255, .09); border-radius: 7px; padding: 5px 10px; cursor: pointer; font-size: 11.5px; transition: background .14s, border-color .14s; }
  .w-btn:hover { background: rgba(255, 255, 255, .12); border-color: rgba(255, 255, 255, .18); color: #fff; }
  .w-input { flex: 1; background: rgba(10, 12, 16, .6); color: #fff; border: 1px solid rgba(255, 255, 255, .10); border-radius: 7px; padding: 6px 10px; font-size: 12px; outline: none; }
  .todo-list { margin-top: 8px; display: flex; flex-direction: column; gap: 4px; max-height: 110px; overflow-y: auto; }
  .todo-item { display: flex; justify-content: space-between; align-items: center; font-size: 12px; background: {{t.Card}}aa; padding: 4px 8px; border-radius: 6px; }
  .todo-item button { background: none; border: none; color: #f87171; cursor: pointer; }
  .wt-widget { flex: 1 1 340px; min-width: 310px; max-width: 390px; width: auto; }
  .wt-hdr { display: flex; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 10px; min-width: 0; }
  .wt-badge { font-size: 10px; font-weight: 700; padding: 3px 8px; border-radius: 999px; background: {{t.Card}}; color: #94a3b8; border: 1px solid {{t.Border}}; white-space: nowrap; flex-shrink: 0; }
  .wt-badge.hot { background: rgba(234, 88, 12, .22); color: #fb923c; border-color: #f97316; }
  .wt-badge.live { background: rgba(16, 185, 129, .2); color: #34d399; border-color: rgba(52, 211, 153, .55); }
  .wt-badge.hangar { background: rgba(245, 158, 11, .16); color: #fbbf24; border-color: rgba(251, 191, 36, .45); }
  .wt-live-box { background: rgba(16, 185, 129, .10); border: 1px solid rgba(52, 211, 153, .38); border-radius: 9px; padding: 8px 10px; margin-bottom: 8px; font-size: 11.5px; }
  .wt-live-feed { margin-top: 4px; font-size: 10.5px; color: #cbd5e1; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .wt-mode-tabs { display: flex; gap: 4px; margin-bottom: 7px; }
  .wt-mode-btn { flex: 1; background: {{t.Card}}aa; color: #94a3b8; border: 1px solid {{t.Border}}; border-radius: 7px; padding: 4px 6px; font-size: 10.5px; font-weight: 600; cursor: pointer; transition: .12s; }
  .wt-mode-btn:hover { color: #f8fafc; border-color: {{accBright}}; }
  .wt-mode-btn.active { background: {{accBright}}28; color: #f8fafc; border-color: {{accBright}}; }
  .wt-sub { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 4px 8px; font-size: 10.5px; color: #94a3b8; margin-bottom: 8px; background: rgba(255,255,255,.03); border: 1px solid rgba(255,255,255,.06); border-radius: 8px; padding: 6px 8px; }
  .wt-sub b { color: #e2e8f0; font-weight: 600; }
  .wt-news { display: flex; flex-direction: column; gap: 4px; margin-bottom: 8px; }
  .wt-news-item { display: block; font-size: 11.5px; color: #fde68a; background: rgba(245, 158, 11, .12); border: 1px solid rgba(245, 158, 11, .35); padding: 5px 8px; border-radius: 8px; text-decoration: none; }
  .wt-news-item:hover { background: rgba(245, 158, 11, .22); }
  .wt-list { display: flex; flex-direction: column; gap: 6px; max-height: 225px; overflow-y: auto; padding-right: 3px; }
  .wt-item { display: flex; justify-content: space-between; align-items: center; gap: 8px; padding: 6px 8px; background: {{t.Card}}bb; border: 1px solid {{t.Border}}; border-radius: 8px; text-decoration: none; color: #e2e8f0; transition: border-color .15s; }
  .wt-item:hover { border-color: {{accBright}}; }
  .wt-item.wish { border-color: #facc15; background: rgba(250, 204, 21, .10); }
  .wt-name { font-size: 11.5px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 215px; }
  .wt-wish { background: #facc15; color: #0b0e17; font-size: 9.5px; font-weight: 800; padding: 1px 5px; border-radius: 4px; }
  .wt-meta { display: flex; align-items: center; gap: 6px; flex-shrink: 0; }
  .wt-disc { background: #16a34a; color: #fff; font-size: 10.5px; font-weight: 800; padding: 2px 6px; border-radius: 6px; }
  .wt-price { font-size: 11px; color: #e2e8f0; }
  .wt-old { color: #94a3b8; font-size: 10px; margin-right: 3px; }
  .wt-empty { font-size: 11.5px; color: #94a3b8; padding: 6px 2px; }
  .wt-foot { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 6px; margin-top: auto; padding-top: 8px; border-top: 1px solid {{t.Border}}; font-size: 10.5px; color: #94a3b8; }
  .wt-foot a { color: {{accBright}}; text-decoration: none; font-weight: 600; }
  .wt-ev-card { display: flex; flex-direction: column; gap: 5px; padding: 9px 10px; background: {{t.Card}}cc; border: 1px solid {{t.Border}}; border-radius: 10px; text-decoration: none; color: #e2e8f0; transition: border-color .15s, background .15s; }
  .wt-ev-card:hover { border-color: {{accBright}}; }
  .wt-ev-card.active { border-color: rgba(52, 211, 153, .55); background: rgba(16, 185, 129, .09); }
  .wt-ev-title { font-size: 12px; font-weight: 700; color: #f8fafc; line-height: 1.35; }
  .wt-ev-pill { font-size: 11px; font-weight: 700; color: #34d399; }
  .wt-ev-bar { width: 100%; height: 5px; background: rgba(148, 163, 184, .18); border-radius: 99px; overflow: hidden; }
  .wt-ev-fill { height: 100%; background: linear-gradient(90deg, {{acc1}}, #34d399); border-radius: 99px; }
  .wt-ev-dates { font-size: 10px; color: #94a3b8; white-space: nowrap; }
  .wt-stat { background: {{t.Card}}cc; border: 1px solid {{t.Border}}; border-radius: 9px; padding: 7px 4px; text-align: center; min-width: 0; overflow: hidden; }
  .wt-stat span { display: block; font-size: 10px; color: #94a3b8; margin-bottom: 2px; }
  .wt-stat b { font-size: 12.5px; color: #f8fafc; white-space: nowrap; }
  {{Data.CustomNewTabCss}}
</style>
</head>
<body>
  <div id="aetherOrbs" aria-hidden="true"><div class="a-orb a-orb-1"></div><div class="a-orb a-orb-2"></div></div>
  {{videoBgHtml}}
  {{canvasBgHtml}}
  {{studioDockHtml}}
  {{clockHtml}}
  {{greetingHtml}}
  <div class="brand">{{brand}}</div>
  {{statsHtml}}
  {{quoteHtml}}
  <form class="search-form" onsubmit="event.preventDefault(); const q=document.getElementById('q').value.trim(); if(!q)return; if(q.includes('.')&&!q.includes(' ')){location.href=q.startsWith('http')?q:'https://'+q;}else{location.href='{{SearchEngines.GetValueOrDefault(Data.SearchEngine, SearchEngines["Google"]).Replace("{q}", "")}}'+encodeURIComponent(q);}">
    <input id="q" class="search-box" type="text" placeholder="{{System.Net.WebUtility.HtmlEncode(LocalizationService.T("nt.search_placeholder"))}}" autocomplete="off"/>
  </form>
  <div class="tiles">{{tilesHtml}}</div>
  <div id="sdModalBg" class="sd-modal-bg" onclick="if(event.target===this)closeSdModal()">
    <div class="sd-modal">
      <h4>Hızlı Erişim Kısayolu Ekle</h4>
      <div>
        <label>Yer İmlerinden Seç (isteğe bağlı)</label>
        <select id="sdBmPick" onchange="pickSdBookmark(this)">
          <option value="">— Yer imi seç veya aşağıya kendin yaz —</option>
          {{bmOptsHtml}}
        </select>
      </div>
      <div>
        <label>Başlık</label>
        <input id="sdTitleIn" placeholder="Örn: YouTube" onkeydown="if(event.key==='Enter')submitSdAdd()"/>
      </div>
      <div>
        <label>Web Adresi (URL)</label>
        <input id="sdUrlIn" placeholder="https://..." onkeydown="if(event.key==='Enter')submitSdAdd()"/>
      </div>
      <div class="sd-modal-btns">
        <button type="button" class="w-btn" onclick="closeSdModal()">İptal</button>
        <button type="button" class="w-btn" style="background:{{accBright}}33;border-color:{{accBright}};color:#fff;" onclick="submitSdAdd()">Ekle</button>
      </div>
    </div>
  </div>
  {{widgetsHtml}}
  <script>
    window.openSdModal = function() {
      const bg = document.getElementById('sdModalBg');
      if (!bg) return;
      document.getElementById('sdTitleIn').value = '';
      document.getElementById('sdUrlIn').value = '';
      const sel = document.getElementById('sdBmPick');
      if (sel) sel.selectedIndex = 0;
      bg.classList.add('open');
      setTimeout(() => document.getElementById('sdTitleIn')?.focus(), 40);
    };
    window.closeSdModal = function() {
      document.getElementById('sdModalBg')?.classList.remove('open');
    };
    window.pickSdBookmark = function(sel) {
      const opt = sel.options[sel.selectedIndex];
      if (!opt || !opt.value) return;
      document.getElementById('sdUrlIn').value = opt.value;
      document.getElementById('sdTitleIn').value = opt.dataset.title || opt.textContent || '';
    };
    window.submitSdAdd = function() {
      const title = (document.getElementById('sdTitleIn')?.value || '').trim();
      const url = (document.getElementById('sdUrlIn')?.value || '').trim();
      if (!url) return;
      window.chrome?.webview?.postMessage(JSON.stringify({ type: 'settings_action', action: 'sd_add', title, url }));
      closeSdModal();
    };
    window.removeSd = function(index) {
      window.chrome?.webview?.postMessage(JSON.stringify({ type: 'settings_action', action: 'sd_remove', index }));
    };
    const clk = document.getElementById('clock');
    const dtLbl = document.getElementById('dateLbl');
    const uiLocale = '{{LocalizationService.GetWebViewLocale()}}';
    const use12h = {{(Data.NewTabClockFormat == "12h" ? "true" : "false")}};
    const showSec = {{(Data.NewTabClockSeconds ? "true" : "false")}};
    if (clk) {
      const tick = () => {
        const d = new Date();
        clk.textContent = d.toLocaleTimeString(uiLocale, { hour:'2-digit', minute:'2-digit', second: showSec ? '2-digit' : undefined, hour12: use12h });
        if (dtLbl) dtLbl.textContent = d.toLocaleDateString(uiLocale, { weekday:'long', day:'numeric', month:'long', year:'numeric' });
      };
      tick();
      setInterval(tick, showSec ? 1000 : 10000);
    }

    // GPU-accelerated 3D spatial parallax tilt + cursor glare on speed-dial cards & widgets
    (function(){
      document.addEventListener('visibilitychange', () => document.body.classList.toggle('tab-hidden', document.hidden));
      function bindTilt(selector, maxDeg, liftPx) {
        document.querySelectorAll(selector).forEach(card => {
          card.addEventListener('mousemove', e => {
            const r = card.getBoundingClientRect();
            const px = (e.clientX - r.left) / Math.max(1, r.width);
            const py = (e.clientY - r.top) / Math.max(1, r.height);
            const rx = ((0.5 - py) * maxDeg).toFixed(2);
            const ry = ((px - 0.5) * maxDeg).toFixed(2);
            card.style.setProperty('--mx', (px * 100).toFixed(1) + '%');
            card.style.setProperty('--my', (py * 100).toFixed(1) + '%');
            card.style.transform = `perspective(780px) rotateX(${rx}deg) rotateY(${ry}deg) translate3d(0, -${liftPx}px, 0)`;
          });
          card.addEventListener('mouseleave', () => { card.style.transform = ''; });
        });
      }
      bindTilt('.tile', 9, 3);
      bindTilt('.widget', 4, 2);
    })();

    // Daily-rotating Quote of the Day (auto-changes every calendar day + click to shuffle!)
    const qEl = document.getElementById('quote');
    const QUOTES = [
      ["Büyük işler, küçük detayların mükemmel birleşimidir.", "Aether"],
      ["İnsanlar acı çekmeden bir ders alamaz; çünkü fedakârlık olmadan hiçbir şey kazanılamaz.", "Edward Elric • Fullmetal Alchemist"],
      ["Gerçek bir savaşçının kılıca ihtiyacı yoktur.", "Thors • Vinland Saga"],
      ["Düşmanın yok. Hiç kimsenin düşmanı yoktur.", "Thorfinn • Vinland Saga"],
      ["Bilgi ve farkındalık muğlaktır; belki de gerçeklik sandığımız şey yalnızca bir yanılsamadır.", "Itachi Uchiha • Naruto"],
      ["Eğer bir şeyi değiştirmek için hiçbir şeyden vazgeçmeye cesaretin yoksa, hiçbir şeyi değiştiremezsin.", "Armin Arlert • Attack on Titan"],
      ["Ateş etmeye yalnızca kendisi de vurulmaya hazır olanlar cüret etmelidir.", "Lelouch vi Britannia • Code Geass"],
      ["Herkes bir şeyin kölesidir; sarhoş olmadan bu dünyaya katlanmak imkânsızdır.", "Kenny Ackerman • Attack on Titan"],
      ["Karanlıkta yürümekten korkma; gölgeler ancak ışığın olduğu yerde doğar.", "Guts • Berserk"],
      ["İnsanlar birbirini anlamak için değil, birbirlerinin acısını paylaşmak için vardır.", "Nagato (Pain) • Naruto"],
      ["Ölüm yalnızca kurşunla ya da hastalıkla gelmez; bir insan ancak unutulduğunda ölür.", "Dr. Hiriluk • One Piece"],
      ["Geçmişi değiştiremezsin, ama geçmişin seni nasıl şekillendireceğine hâlâ sen karar verirsin.", "Spike Spiegel • Cowboy Bebop"],
      ["Kendi yolunu seçmeyen herkes, başkalarının hayallerinin gölgesinde yaşamaya mahkûmdur.", "Griffith • Berserk"],
      ["İnsanların gerçek doğası, ellerine mutlak güç geçtiğinde değil, her şeylerini kaybettiklerinde ortaya çıkar.", "Shogo Makishima • Psycho-Pass"],
      ["Ne kadar güçlü olursan ol, her yükü tek başına taşımaya kalkarsan bir gün mutlaka kırılırsın.", "Itachi Uchiha • Naruto"],
      ["Zaman kimseyi beklemez; ama güzel anılar zamanın ötesinde yaşamaya devam eder.", "Frieren • Sousou no Frieren"],
      ["Geleceği değiştirmek istiyorsan, önce bugün aldığın kararlardan pişman olmamayı öğren.", "Levi Ackerman • Attack on Titan"],
      ["Korku kötü bir şey değildir; sana kendi zayıflığını gösterir. Zayıflığını bilen insan ise daha güçlü ve daha nazik olur.", "Gildarts Clive • Fairy Tail"],
      ["İnsanlar barışı ister ama aynı zamanda savaşı da; iki çelişkiyi aynı kalpte taşırlar.", "Madara Uchiha • Naruto"],
      ["Bazen varacağın yer değil, oraya giderken yol kenarında karşılaştığın küçük sapmalar önemlidir.", "Ging Freecss • Hunter x Hunter"],
      ["Hayatın anlamı, onu başkalarının gözünde değil kendi adımlarında bulmaktır.", "Miyamoto Musashi • Vagabond"],
      ["Bir yaprağa fazla odaklanırsan ağacı göremezsin; bir ağaca fazla odaklanırsan ormanı kaçırırsın.", "Takuan Soho • Vagabond"],
      ["Kader, insanın üzerine çöken kaçınılmaz bir gölge değildir; her seçimde yeniden dövülen bir çeliktir.", "Skull Knight • Berserk"],
      ["Gerçek cesaret, korkmamak değil; korkunun ağırlığına rağmen kılıcını kaldırmaktır.", "Erwin Smith • Attack on Titan"],
      ["Dünyanın gürültüsünü susturduğunda, aslında neyin peşinden koştuğunu duyabilirsin.", "Ginko • Mushishi"],
      ["İnsanlar arasındaki tek gerçek eşitlik ölümdür; bu yüzden yaşadığın her anı anlamlı kıl.", "Johan Liebert • Monster"],
      ["Bir şeyi kaybetmekten korktuğun için hiç adım atmazsan, onu en başından kaybetmiş sayılırsın.", "Rintaro Okabe • Steins;Gate"],
      ["Zaman ne kadar akarsa aksın, birine dokunduğun küçük bir iyilik yüzyıllar sonra bile yankılanır.", "Himmel • Sousou no Frieren"],
      ["Güçlü olanlar ayakta kalanlar değildir; ayakta kalanlar güçlü olanlardır.", "Meruem • Hunter x Hunter"],
      ["Mükemmellik, hiçbir şeyin eklenemeyeceği değil, gelişmenin durduğu andır; bu yüzden arayış hiç bitmez.", "Mayuri Kurotsuchi • Bleach"],
      ["Kendi kurallarını çiğneyenler değersizdir; ama dostlarını terk edenler onlardan da değersizdir.", "Kakashi Hatake • Naruto"],
      ["Ağlamak zayıflık değildir; taşıdığın yükün ağırlığını inkâr etmemektir.", "Roy Mustang • Fullmetal Alchemist"],
      ["İnsanlar ancak acı çektiklerinde gerçeklerin değerini anlar; huzur, çoğu zaman körlük getirir.", "Sosuke Aizen • Bleach"],
      ["Hayat bir satranç tahtası gibidir; hamleni yapmadan önce üç adım sonrasını görmelisin.", "L Lawliet • Death Note"],
      ["Kral, halkının önünde yürüyen değil; kendi tutkusuyla herkesin gözünü kamaştıran kişidir.", "Iskandar • Fate/Zero"],
      ["Gerçek özgürlük, ne yapabileceğin değil, neyi yapmamayı seçebileceğindir.", "Motoko Kusanagi • Ghost in the Shell"],
      ["Yalnızlık bazen acı verir, ama insanın kendi ruhunu tanıması için en dürüst aynadır.", "Kaworu Nagisa • Neon Genesis Evangelion"],
      ["Eğer bir rüya uğruna yanmaya hazırsan, küllerin bile başkalarına yol gösterir.", "Jiraiya • Naruto"],
      ["Zayıflar kendi kaderini seçemez; kaderini seçmek istiyorsan önce güçlenmelisin.", "Trafalgar D. Water Law • One Piece"],
      ["Küçük umutsuzlukların birikmesi insanı yetişkin yapar.", "Kento Nanami • Jujutsu Kaisen"],
      ["Şüphe etmeden yürüyenler ya bilgedir ya da kör; önemli olan ikisi arasındaki farkı bilmektir.", "Silvers Rayleigh • One Piece"],
      ["İnsan kalbi, en keskin kılıçtan daha kırılgan ama en sert zırhtan daha dayanıklıdır.", "Kenshin Himura • Rurouni Kenshin"],
      ["Bir hayali yaşatmanın bedeli ağırdır; ama hayalsiz yaşamanın bedeli çok daha ağırdır.", "Askeladd • Vinland Saga"],
      ["Zaman çizgisinde ne kadar geriye gidersen git, bugünü değiştirecek olan yine senin iradendir.", "Makise Kurisu • Steins;Gate"],
      ["Hazırlıklı olmak, şansa güvenmekten her zaman üstündür.", "Kisuke Urahara • Bleach"],
      ["Karanlık ne kadar derin olursa olsun, tek bir kararlı adım onu yarmaya yeter.", "Sung Jin-Woo • Solo Leveling"]
    ];
    let qIdx = 0;
    function renderQuote(idx) {
      if (!qEl) return;
      const [txt, author] = QUOTES[((idx % QUOTES.length) + QUOTES.length) % QUOTES.length];
      qEl.innerHTML = `"${txt}"<small>— ${author}</small>`;
    }
    function nextQuote() {
      qIdx = (qIdx + 1) % QUOTES.length;
      renderQuote(qIdx);
    }
    if (qEl) {
      const now = new Date();
      const dayNum = Math.floor(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate()) / 86400000);
      qIdx = dayNum % QUOTES.length;
      renderQuote(qIdx);
    }

    // Pomodoro widget
    let pomoSec = 1500, pomoInt = null;
    function pomoRender() { const el = document.getElementById('pomoTime'); if (el) el.textContent = String(Math.floor(pomoSec/60)).padStart(2,'0') + ':' + String(pomoSec%60).padStart(2,'0'); }
    function pomoToggle() { if (pomoInt) { clearInterval(pomoInt); pomoInt = null; } else { pomoInt = setInterval(() => { if (pomoSec > 0) { pomoSec--; pomoRender(); } else { clearInterval(pomoInt); pomoInt = null; } }, 1000); } }
    function pomoReset() { clearInterval(pomoInt); pomoInt = null; pomoSec = 1500; pomoRender(); }

    // To-Do widget
    const todoKey = 'aether_newtab_todos';
    function renderTodos() {
      const box = document.getElementById('todoList'); if (!box) return;
      const list = JSON.parse(localStorage.getItem(todoKey) || '[]');
      box.innerHTML = '';
      list.forEach((txt, i) => {
        const d = document.createElement('div'); d.className = 'todo-item';
        const sp = document.createElement('span'); sp.textContent = txt;
        const btn = document.createElement('button'); btn.textContent = '✕'; btn.onclick = () => delTodo(i);
        d.appendChild(sp); d.appendChild(btn);
        box.appendChild(d);
      });
    }
    function addTodo() {
      const inp = document.getElementById('todoIn'); if (!inp || !inp.value.trim()) return;
      const list = JSON.parse(localStorage.getItem(todoKey) || '[]');
      list.unshift(inp.value.trim()); localStorage.setItem(todoKey, JSON.stringify(list.slice(0, 20)));
      inp.value = ''; renderTodos();
    }
    function delTodo(i) { const list = JSON.parse(localStorage.getItem(todoKey) || '[]'); list.splice(i, 1); localStorage.setItem(todoKey, JSON.stringify(list)); renderTodos(); }
    renderTodos();

    // Animated Canvas Backgrounds (stars | matrix | waves) — responsive resize-safe!
    const bgMode = '{{Data.NewTabStyle}}';
    const cv = document.getElementById('bgCanvas');
    if (cv) {
      const ctx = cv.getContext('2d');
      let stars = [];
      let drops = [];
      const initForSize = () => {
        cv.width = window.innerWidth;
        cv.height = window.innerHeight;
        if (bgMode === 'stars') {
          stars = Array.from({length: 160}, () => ({
            x: Math.random() * cv.width,
            y: Math.random() * cv.height,
            r: Math.random() * 1.9 + 0.5,
            v: Math.random() * 0.55 + 0.12,
            a: Math.random() * Math.PI * 2
          }));
        } else if (bgMode === 'matrix') {
          const cols = Math.max(10, Math.ceil(cv.width / 18));
          drops = Array.from({length: cols}, () => Math.floor(Math.random() * (cv.height / 18)));
        }
      };
      initForSize();
      window.addEventListener('resize', initForSize);

      const targetFps = {{Data.NewTabCanvasFps}};
      const userMinMs = targetFps <= 0 ? 0 : Math.max(0, (1000 / targetFps) - 1.5);
      const runCappedLoop = (drawFn) => {
        let rafId = 0, lastTs = 0;
        const tick = (ts) => {
          rafId = 0;
          if (document.hidden || window.__aetherWpPaused) { lastTs = 0; return; }
          if (!lastTs) { lastTs = ts; drawFn(0.5); }
          else if (userMinMs === 0 || (ts - lastTs) >= userMinMs) {
            const dt = Math.min(3.0, Math.max(0.12, (ts - lastTs) / 33.333));
            lastTs = ts;
            drawFn(dt);
          }
          rafId = requestAnimationFrame(tick);
        };
        const kick = () => { if (!rafId && !document.hidden && !window.__aetherWpPaused) { lastTs = 0; rafId = requestAnimationFrame(tick); } };
        document.addEventListener('visibilitychange', () => { if (!document.hidden) kick(); });
        window.addEventListener('aether-wp-resume', kick);
        kick();
      };

      if (bgMode === 'stars') {
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height);
          for (const s of stars) {
            s.y += s.v * 1.4 * dt;
            s.a += 0.035 * dt;
            if (s.y > cv.height) { s.y = 0; s.x = Math.random() * cv.width; }
            const alpha = 0.35 + 0.55 * (0.5 + 0.5 * Math.sin(s.a));
            ctx.globalAlpha = alpha;
            ctx.fillStyle = '{{accBright}}';
            ctx.beginPath();
            ctx.arc(s.x, s.y, s.r, 0, Math.PI * 2);
            ctx.fill();
          }
          ctx.globalAlpha = 1;
        });
      } else if (bgMode === 'matrix') {
        let mAcc = 0;
        runCappedLoop((dt) => {
          mAcc += dt;
          if (mAcc < 1.35) return;
          mAcc = 0;
          ctx.fillStyle = 'rgba(10,12,18,0.12)';
          ctx.fillRect(0, 0, cv.width, cv.height);
          ctx.fillStyle = '{{accBright}}';
          ctx.font = '14px Consolas, monospace';
          for (let i = 0; i < drops.length; i++) {
            const y = drops[i];
            ctx.fillText(String.fromCharCode(0x30A0 + Math.floor(Math.random() * 96)), i * 18, y * 18);
            if (y * 18 > cv.height && Math.random() > 0.97) drops[i] = 0;
            drops[i]++;
          }
        });
      } else if (bgMode === 'waves') {
        let t = 0;
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height);
          t += 0.022 * dt;
          const colors = ['{{acc1}}38', '{{t.Accent2}}2c', '{{accBright}}24'];
          for (let w = 0; w < 3; w++) {
            ctx.beginPath();
            ctx.moveTo(0, cv.height);
            for (let x = 0; x <= cv.width + 28; x += 28) {
              const y = cv.height * (0.52 + w * 0.11) + Math.sin(x * 0.0038 + t + w * 1.5) * 42;
              ctx.lineTo(x, y);
            }
            ctx.lineTo(cv.width + 28, cv.height);
            ctx.closePath();
            ctx.fillStyle = colors[w];
            ctx.fill();
          }
        });
      } else if (bgMode === 'constellation') {
        let pts = Array.from({length: 52}, () => ({ x: Math.random()*cv.width, y: Math.random()*cv.height, vx: (Math.random()-.5)*0.85, vy: (Math.random()-.5)*0.85 }));
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height);
          for (const p of pts) {
            p.x += p.vx * dt; p.y += p.vy * dt;
            if (p.x < 0 || p.x > cv.width) p.vx *= -1;
            if (p.y < 0 || p.y > cv.height) p.vy *= -1;
            ctx.fillStyle = '{{accBright}}cc';
            ctx.beginPath(); ctx.arc(p.x, p.y, 1.8, 0, Math.PI*2); ctx.fill();
          }
          ctx.strokeStyle = '{{accBright}}30'; ctx.lineWidth = 1;
          for (let i = 0; i < pts.length; i++) {
            for (let j = i + 1; j < pts.length; j++) {
              const dx = pts[i].x - pts[j].x, dy = pts[i].y - pts[j].y;
              if (dx*dx + dy*dy < 16500) { ctx.beginPath(); ctx.moveTo(pts[i].x, pts[i].y); ctx.lineTo(pts[j].x, pts[j].y); ctx.stroke(); }
            }
          }
        });
      } else if (bgMode === 'rain') {
        let rain = Array.from({length: 95}, () => ({ x: Math.random()*cv.width, y: Math.random()*cv.height, l: Math.random()*18+10, v: Math.random()*8+7 }));
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height);
          ctx.strokeStyle = '{{accBright}}55'; ctx.lineWidth = 1.1;
          for (const r of rain) {
            ctx.beginPath(); ctx.moveTo(r.x, r.y); ctx.lineTo(r.x - 2.5, r.y + r.l); ctx.stroke();
            r.y += r.v * dt; r.x -= 1.0 * dt;
            if (r.y > cv.height) { r.y = -20; r.x = Math.random() * (cv.width + 80); }
          }
        });
      } else if (bgMode === 'fluid') {
        let ft = 0;
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height); ft += 0.014 * dt;
          const blobs = [
            { x: cv.width*(0.3 + 0.22*Math.sin(ft)), y: cv.height*(0.35 + 0.18*Math.cos(ft*1.1)), r: Math.min(cv.width,cv.height)*0.42, c: '{{acc1}}42' },
            { x: cv.width*(0.7 + 0.2*Math.cos(ft*0.9)), y: cv.height*(0.65 + 0.2*Math.sin(ft*0.8)), r: Math.min(cv.width,cv.height)*0.46, c: '{{t.Accent2}}38' },
            { x: cv.width*(0.5 + 0.25*Math.sin(ft*0.6+2)), y: cv.height*(0.5 + 0.2*Math.cos(ft*0.7+1)), r: Math.min(cv.width,cv.height)*0.36, c: '{{accBright}}28' }
          ];
          for (const b of blobs) {
            const g = ctx.createRadialGradient(b.x, b.y, 10, b.x, b.y, b.r);
            g.addColorStop(0, b.c); g.addColorStop(1, 'transparent');
            ctx.fillStyle = g; ctx.fillRect(0, 0, cv.width, cv.height);
          }
        });
      } else if (bgMode === 'grid3d') {
        let gt = 0;
        runCappedLoop((dt) => {
          ctx.clearRect(0, 0, cv.width, cv.height); gt = (gt + 1.0 * dt) % 40;
          const hz = cv.height * 0.56;
          ctx.strokeStyle = '{{accBright}}33'; ctx.lineWidth = 1;
          for (let i = -14; i <= 14; i++) {
            ctx.beginPath(); ctx.moveTo(cv.width/2 + i*38, hz); ctx.lineTo(cv.width/2 + i*190, cv.height); ctx.stroke();
          }
          for (let y = 0; y < 14; y++) {
            const p = Math.pow((y*40 + gt) / 560, 2);
            const py = hz + p * (cv.height - hz);
            ctx.beginPath(); ctx.moveTo(0, py); ctx.lineTo(cv.width, py); ctx.stroke();
          }
        });
      }
    }
  </script>
<script>
(async function translateNewTabWorldLang() {
  const lang = (document.documentElement.lang || 'tr').toLowerCase();
  if (lang === 'tr') return;
  const cacheKey = 'aether_nt_world_' + lang + '_v1';
  let dict = {};
  try { dict = JSON.parse(localStorage.getItem(cacheKey) || '{}') || {}; } catch(_) { dict = {}; }
  const nodes = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = walker.nextNode())) {
    const p = n.parentElement;
    if (!p || p.tagName === 'SCRIPT' || p.tagName === 'STYLE' || p.tagName === 'INPUT' || p.tagName === 'TEXTAREA') continue;
    const t = (n.nodeValue || '').trim();
    if (t.length < 2 || /^[\d\s:%+\-×•◈✦⚙/]+$/.test(t)) continue;
    nodes.push({ node: n, orig: t });
  }
  const missing = [];
  const seen = new Set();
  for (const item of nodes) {
    if (dict[item.orig]) item.node.nodeValue = item.node.nodeValue.replace(item.orig, dict[item.orig]);
    else if (!seen.has(item.orig)) { seen.add(item.orig); missing.push(item.orig); }
  }
  if (missing.length === 0) return;
  for (let i = 0; i < missing.length; i += 35) {
    const chunk = missing.slice(i, i + 35);
    try {
      const sep = '\n@@@\n';
      const url = 'https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=' + encodeURIComponent(lang) + '&dt=t&q=' + encodeURIComponent(chunk.join(sep));
      const r = await fetch(url);
      if (!r.ok) break;
      const j = await r.json();
      const full = (j && j[0]) ? j[0].map(x => x[0] || '').join('') : '';
      const parts = full.split(/\s*@@@\s*/);
      if (parts.length === chunk.length) {
        for (let k = 0; k < chunk.length; k++) { const tr = (parts[k] || '').trim(); if (tr) dict[chunk[k]] = tr; }
        for (const item of nodes) { if (dict[item.orig]) item.node.nodeValue = item.node.nodeValue.replace(item.orig, dict[item.orig]); }
      }
    } catch(_) { break; }
  }
  try { localStorage.setItem(cacheKey, JSON.stringify(dict)); } catch(_) {}
})();
</script>
</body>
</html>
""";
        File.WriteAllText(NewTabHtmlPath, html);
        return new Uri(NewTabHtmlPath).AbsoluteUri;
    }
}
