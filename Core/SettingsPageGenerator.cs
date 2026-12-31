using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public static class SettingsPageGenerator
{
    public static string WriteSettingsHtml(SettingsService svc)
    {
        svc.EnsureSpeedDialInitialized();
        var d = svc.Data;
        var t = SettingsService.GetTheme(d.Theme);
        var acc1 = !string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : t.Accent1;
        var accBright = !string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : t.AccentBright;

        var allThemes = SettingsService.Themes.Values.Concat(d.CustomThemes).ToList();
        var themesJson = JsonSerializer.Serialize(allThemes);
        var swatchesJson = JsonSerializer.Serialize(SettingsService.AccentSwatches.Select(s => new { name = s.Name, hex = s.Hex }));
        var enginesJson = JsonSerializer.Serialize(SettingsService.SearchEngines.Keys.ToList());
        var stateJson = JsonSerializer.Serialize(new
        {
            theme = d.Theme,
            customAccent = d.CustomAccent,
            tabStyle = d.TabStyle,
            iconStyle = d.IconStyle,
            omniboxAlign = d.OmniboxAlign,
            tabMaxWidth = d.TabMaxWidth,
            tabCloseMode = d.TabCloseMode,
            tabCloseBehavior = d.TabCloseBehavior,
            tabAccentLine = d.TabAccentLine,
            showTabHoverPreview = d.ShowTabHoverPreview,
            mouseGesturesEnabled = d.MouseGesturesEnabled,
            verticalTabsWidth = d.VerticalTabsWidth,
            autoHideTopChrome = d.AutoHideTopChrome,
            defaultPageZoom = d.DefaultPageZoom,
            customSlimScrollbar = d.CustomSlimScrollbar,
            selectionMiniToolbar = d.SelectionMiniToolbar,
            autoPipOnTabSwitch = d.AutoPipOnTabSwitch,
            hoverZoomEnabled = d.HoverZoomEnabled,
            hasLockPin = !string.IsNullOrWhiteSpace(d.BrowserLockPin),
            lockAlertEmail = d.LockAlertEmail,
            lockAlertSmtpHost = d.LockAlertSmtpHost,
            lockAlertSmtpPort = d.LockAlertSmtpPort,
            lockAlertSmtpUser = d.LockAlertSmtpUser,
            hasLockSmtpPass = !string.IsNullOrWhiteSpace(d.LockAlertSmtpPass),
            lockAlertWebhookUrl = d.LockAlertWebhookUrl,
            newTabBgOpacity = d.NewTabBgOpacity,
            newTabBgBlur = d.NewTabBgBlur,
            newTabBgSaturation = d.NewTabBgSaturation,
            newTabBgHue = d.NewTabBgHue,
            newTabVideoSpeed = d.NewTabVideoSpeed,
            newTabCanvasFps = d.NewTabCanvasFps,
            newTabVideoVolume = d.NewTabVideoVolume,
            newTabParallax = d.NewTabParallax,
            activeWallpaperId = d.ActiveWallpaperId,
            wallpaperPlaylistMode = d.WallpaperPlaylistMode,
            wallpaperLibrary = d.WallpaperLibrary.Select(w =>
            {
                string thumbRel = "";
                if (!string.IsNullOrWhiteSpace(w.PreviewPath) && File.Exists(w.PreviewPath))
                {
                    try
                    {
                        var thumbDir = Path.Combine(svc.ProfileDir, "wp_thumbs");
                        Directory.CreateDirectory(thumbDir);
                        var ext = Path.GetExtension(w.PreviewPath);
                        if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";
                        var thumbName = $"{w.Id}{ext.ToLowerInvariant()}";
                        var dest = Path.Combine(thumbDir, thumbName);
                        if (!File.Exists(dest)) File.Copy(w.PreviewPath, dest, overwrite: true);
                        thumbRel = $"wp_thumbs/{thumbName}";
                    }
                    catch { }
                }
                return new
                {
                    id = w.Id,
                    title = w.Title,
                    kind = w.Kind,
                    source = w.Source,
                    previewUrl = thumbRel
                };
            }).ToList(),
            newTabClockFormat = d.NewTabClockFormat,
            newTabClockSeconds = d.NewTabClockSeconds,
            newTabShowDate = d.NewTabShowDate,
            newTabClockStyle = d.NewTabClockStyle,
            newTabGreeting = d.NewTabGreeting,
            newTabTileCols = d.NewTabTileCols,
            newTabTileStyle = d.NewTabTileStyle,
            newTabUseFavicons = d.NewTabUseFavicons,
            keywordSearchEngines = d.KeywordSearchEngines,
            uiFontSize = d.UiFontSize,
            customNewTabCss = d.CustomNewTabCss,
            showBackForwardBtns = d.ShowBackForwardBtns,
            showReloadBtn = d.ShowReloadBtn,
            showTranslateBtn = d.ShowTranslateBtn,
            showStarBtn = d.ShowStarBtn,
            showWorkspaceBtn = d.ShowWorkspaceBtn,
            showStatusPill = d.ShowStatusPill,
            uiDensity = d.UiDensity,
            omniboxRadius = d.OmniboxRadius,
            fontFamily = d.FontFamily,
            backdropMode = d.BackdropMode,
            accentWindowBorder = d.AccentWindowBorder,
            animationStyle = d.AnimationStyle,
            soundPack = d.SoundPack,
            soundVolume = d.SoundVolume,
            customBrandTitle = d.CustomBrandTitle,
            autoCollapseVerticalTabs = d.AutoCollapseVerticalTabs,
            autoThemeSchedule = d.AutoThemeSchedule,
            dayTheme = d.DayTheme,
            nightTheme = d.NightTheme,
            showHomeBtn = d.ShowHomeBtn,
            showShieldsBtn = d.ShowShieldsBtn,
            showMediaCtrlBtn = d.ShowMediaCtrlBtn,
            showVolumeBtn = d.ShowVolumeBtn,
            showMediaPanelBtn = d.ShowMediaPanelBtn,
            gestureLeft = d.GestureLeft,
            gestureRight = d.GestureRight,
            gestureDown = d.GestureDown,
            gestureUp = d.GestureUp,
            customShortcuts = d.CustomShortcuts,
            newTabStyle = d.NewTabStyle,
            newTabWallpaperUrl = d.NewTabWallpaperUrl,
            newTabVideoUrl = d.NewTabVideoUrl,
            newTabShowClock = d.NewTabShowClock,
            newTabShowStats = d.NewTabShowStats,
            newTabShowPomodoro = d.NewTabShowPomodoro,
            newTabShowTodo = d.NewTabShowTodo,
            newTabShowQuote = d.NewTabShowQuote,
            newTabTileSize = d.NewTabTileSize,
            newTabCardOpacity = d.NewTabCardOpacity,
            nativePageBgMode = d.NativePageBgMode,
            nativePageBgColor1 = d.NativePageBgColor1,
            nativePageBgColor2 = d.NativePageBgColor2,
            nativePageBgColor3 = d.NativePageBgColor3,
            nativePageGradientAngle = d.NativePageGradientAngle,
            nativePageSurfaceColor = d.NativePageSurfaceColor,
            nativePageCardOpacity = d.NativePageCardOpacity,
            startupMode = d.StartupMode,
            homeUrl = d.HomeUrl,
            searchEngine = d.SearchEngine,
            showBookmarksBar = d.ShowBookmarksBar,
            showSidebarRail = d.ShowSidebarRail,
            sidebarPosition = d.SidebarPosition,
            verticalTabs = d.VerticalTabs,
            shieldsAdBlock = d.ShieldsAdBlock,
            shieldsPopups = d.ShieldsPopups,
            shieldsAggressivePopups = d.ShieldsAggressivePopups,
            shieldsHttpsOnly = d.ShieldsHttpsOnly,
            customShieldRules = d.CustomShieldRules,
            filterLists = ShieldsService.FilterLists.Select(f => new { id = f.Id, name = f.Name, enabled = f.Enabled, rules = f.RuleCount, updated = f.LastUpdatedText, status = f.LastStatus }).ToList(),
            cookieBannerBlocker = d.CookieBannerBlocker,
            sponsorBlockEnabled = d.SponsorBlockEnabled,
            autoGameModeEnabled = d.AutoGameModeEnabled,
            stripTrackingParams = d.StripTrackingParams,
            antiFingerprint = d.AntiFingerprint,
            blockWebRtcLeak = d.BlockWebRtcLeak,
            sendGpcAndDnt = d.SendGpcAndDnt,
            strictRefererPrivacy = d.StrictRefererPrivacy,
            shieldsPhishingGuard = d.ShieldsPhishingGuard,
            blockBeaconAndPings = d.BlockBeaconAndPings,
            trackingPreventionLevel = d.TrackingPreventionLevel,
            dnsOverHttpsProvider = d.DnsOverHttpsProvider,
            clearDataOnExit = d.ClearDataOnExit,
            privacyScore = ShieldsService.ComputePrivacyScore(d).Score,
            privacyGrade = ShieldsService.ComputePrivacyScore(d).Grade,
            privacyColor = ShieldsService.ComputePrivacyScore(d).ColorHex,
            threatDomainsCount = ShieldsService.ThreatDomainsCount,
            offerSavePasswords = d.OfferSavePasswords,
            blockAutoplay = d.BlockAutoplay,
            forceDarkModeGlobal = d.ForceDarkModeGlobal,
            disabledShieldDomains = d.DisabledShieldDomains,
            totalAdsBlocked = d.TotalAdsBlocked,
            ublockRuleCount = ShieldsService.TotalRulesCount,
            defaultVideoQuality = d.DefaultVideoQuality,
            autoDownloadSubtitles = d.AutoDownloadSubtitles,
            showIdmVideoBadge = d.ShowIdmVideoBadge,
            subtitleLangs = d.SubtitleLangs,
            parallelFragments = d.ParallelFragments,
            manhwaPackCbz = d.ManhwaPackCbz,
            manhwaDeleteRaw = d.ManhwaDeleteRaw,
            autoSleepMinutes = d.AutoSleepMinutes,
            sleepMemoryPreset = d.SleepMemoryPreset,
            sleepMaxAwakeTabs = d.SleepMaxAwakeTabs,
            sleepOnStartup = d.SleepOnStartup,
            sleepProtectAudioTabs = d.SleepProtectAudioTabs,
            sleepProtectPinnedTabs = d.SleepProtectPinnedTabs,
            sleepProtectActiveWorkspace = d.SleepProtectActiveWorkspace,
            ecoMode = d.EcoMode,
            autoSuspendBackgroundTabs = d.AutoSuspendBackgroundTabs,
            suspendOnMinimize = d.SuspendOnMinimize,
            gpuPreference = d.GpuPreference,
            sleepFadeVisual = d.SleepFadeVisual,
            neverSleepDomains = d.NeverSleepDomains,
            downloadsDir = d.DownloadsDir,
            gitHubUpdateRepo = d.GitHubUpdateRepo,
            syncFolderPath = d.SyncFolderPath,
            autoSyncOnStartStop = d.AutoSyncOnStartStop,
            folderSyncLastUtc = d.FolderSyncLastUtc,
            hasSyncPassphrase = !string.IsNullOrWhiteSpace(d.SyncPassphraseProtected),
            uiLanguage = d.UiLanguage,
            currentReleaseId = GitHubUpdateService.GetInstalledAppVersion(),
            pulseVersion = GitHubUpdateService.GetInstalledPulseVersion() ?? "",
            hasYtDlp = MediaToolsManager.FindTool("yt-dlp.exe") != null,
            hasFfmpeg = MediaToolsManager.FindTool("ffmpeg.exe") != null,
            hasDotNet9 = GitHubUpdateService.IsDotNet9DesktopInstalled(),
            folioEnabled = !File.Exists(Path.Combine(AppContext.BaseDirectory, "components.json")) ||
                           !File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "components.json")).Contains("\"bookReader\": false", StringComparison.OrdinalIgnoreCase),
            releaseHistory = WhatsNewPageGenerator.ReleaseHistory.Select(r => new { version = r.Version, date = r.Date, title = r.Title, tag = r.Tag, highlights = r.Highlights }).ToList(),
            patchHistory = WhatsNewPageGenerator.PatchHistory.Select(p => new { version = p.Version, date = p.Date, category = p.Category, summary = p.Summary }).ToList(),
            plannedRoadmap = WhatsNewPageGenerator.PlannedRoadmap,
            dirVideos = d.DirVideos,
            dirMusic = d.DirMusic,
            dirManhwa = d.DirManhwa,
            dirEbooks = d.DirEbooks,
            askDownloadLocation = d.AskDownloadLocation,
            openDownloadsInAetherPlayer = d.OpenDownloadsInAetherPlayer,
            speedDialItems = d.SpeedDialItems.Select(x => new { title = x.Title, url = x.Url }).ToList(),
            allBookmarks = d.Bookmarks.Select(x => new { title = x.Title, url = x.Url }).ToList(),
            webPanels = d.WebPanels.Select(x => new { name = x.Name, icon = x.Icon, url = x.Url, mobile = x.MobileMode }).ToList(),
        });

        var nativeBgCss = SettingsService.BuildNativePageCssBackground(d, t);
        var nativeSurfaceCss = SettingsService.BuildNativePageSurfaceCss(d, t);
        var nativeCardCss = SettingsService.HexToRgba(!string.IsNullOrWhiteSpace(d.NativePageSurfaceColor) ? d.NativePageSurfaceColor : t.Card, Math.Clamp(d.NativePageCardOpacity, 40, 100) / 100.0);
        var html = $$"""
<!DOCTYPE html>
<html lang="{{LocalizationService.CurrentCode}}" dir="{{(LocalizationService.IsRtlLanguage() ? "rtl" : "ltr")}}">
<head>
<meta charset="utf-8"/>
<title>{{WebUtility.HtmlEncode(LocalizationService.T("set.title"))}}</title>
<style>
  :root {
    color-scheme: dark;
    --bg: {{t.Bg}};
    --native-bg: {{nativeBgCss}};
    --surface: {{nativeSurfaceCss}};
    --card: {{nativeCardCss}};
    --border: rgba(255,255,255,.09);
    --acc1: {{acc1}};
    --acc2: {{t.Accent2}};
    --accBright: {{accBright}};
    --text: #eceef2;
    --muted: #989ea8;
    --font: "Segoe UI Variable", "Segoe UI", "Segoe Fluent Icons", "Segoe MDL2 Assets", system-ui, -apple-system, sans-serif;
  }
  * { box-sizing: border-box; margin: 0; padding: 0; }
  html, body {
    background: var(--native-bg);
    background-attachment: fixed;
    color: var(--text);
    font-family: var(--font);
    min-height: 100vh;
    -webkit-font-smoothing: antialiased;
    line-height: 1.45;
  }
  body {
    display: flex;
    align-items: flex-start;
  }

  /* ── Brave-Style Clean Matte Left Sidebar ── */
  aside {
    width: 256px;
    flex-shrink: 0;
    background: var(--surface);
    border-inline-end: 1px solid var(--border);
    position: sticky;
    top: 0;
    height: 100vh;
    display: flex;
    flex-direction: column;
    overflow-y: auto;
    user-select: none;
  }
  .logo {
    display: flex;
    align-items: center;
    gap: 13px;
    padding: 20px 22px 22px;
  }
  .logo-badge {
    width: 26px;
    height: 26px;
    border-radius: 7px;
    background: var(--acc1);
    display: flex;
    align-items: center;
    justify-content: center;
    font-weight: 800;
    font-size: 13px;
    color: #fff;
    flex-shrink: 0;
  }
  .logo h1 { font-size: 19px; font-weight: 600; letter-spacing: -.015em; color: #fff; }
  .logo small { display: none; }

  .nav-sep {
    height: 1px;
    background: var(--border);
    margin: 10px 0;
    flex-shrink: 0;
  }

  .nav-btn {
    position: relative;
    display: flex;
    align-items: center;
    gap: 15px;
    height: 40px;
    padding: 0 22px;
    border: none;
    background: transparent;
    color: #dadde4;
    font-size: 13.5px;
    font-weight: 400;
    cursor: pointer;
    text-align: start;
    font-family: inherit;
    transition: background .12s, color .12s;
    flex-shrink: 0;
  }
  .nav-btn svg {
    width: 17px;
    height: 17px;
    stroke: currentColor;
    fill: none;
    stroke-width: 1.7;
    stroke-linecap: round;
    stroke-linejoin: round;
    flex-shrink: 0;
    opacity: .78;
  }
  .nav-btn:hover { background: rgba(255,255,255,.045); color: #fff; }
  .nav-btn.active {
    color: var(--accBright);
    font-weight: 500;
    background: transparent;
  }
  .nav-btn.active svg { opacity: 1; color: var(--accBright); }
  .nav-btn.active::before {
    content: "";
    position: absolute;
    inset-inline-start: 0;
    top: 6px;
    bottom: 6px;
    width: 3px;
    border-radius: 0 3px 3px 0;
    background: var(--accBright);
  }

  .sidebar-about {
    margin-top: auto;
    border-top: 1px solid var(--border);
    padding: 14px 22px;
    display: flex;
    align-items: center;
    gap: 13px;
    cursor: pointer;
    background: transparent;
    border-left: none;
    border-right: none;
    border-bottom: none;
    color: var(--text);
    text-align: start;
    font-family: inherit;
    transition: background .12s;
  }
  .sidebar-about:hover { background: rgba(255,255,255,.045); }
  .sidebar-about .ab-title { font-size: 13.5px; font-weight: 500; color: #eceef2; }
  .sidebar-about .ab-ver { font-size: 11.5px; color: var(--muted); margin-top: 1px; }
  .sidebar-stats-hidden { display: none; }

  /* ── Clean Full-Window-Scroll Content Area (Centered 720px Brave Column) ── */
  main {
    flex: 1;
    min-width: 0;
    padding: 24px 40px 80px;
  }
  .settings-search-bar,
  .search-empty,
  .section {
    max-width: 720px;
    margin-left: auto;
    margin-right: auto;
  }
  .section { display: none; }
  .section.active { display: block; }

  .sec-title {
    font-size: 20px;
    font-weight: 600;
    color: #fff;
    margin: 6px 0 4px;
    letter-spacing: -.015em;
  }
  .sec-sub {
    font-size: 13px;
    color: var(--muted);
    margin-bottom: 18px;
    line-height: 1.5;
  }

  /* ── Refined Editorial Settings Cards ── */
  .card {
    background: var(--surface);
    backdrop-filter: blur(16px);
    border: 1px solid rgba(255,255,255,.075);
    box-shadow: 0 1px 0 rgba(255,255,255,.03) inset, 0 8px 24px rgba(0,0,0,.18);
    border-radius: 12px;
    padding: 20px 22px;
    margin-bottom: 18px;
    transition: border-color .16s ease;
  }
  .card:hover { border-color: rgba(255,255,255,.12); }
  .card h3 {
    font-size: 12px;
    font-weight: 600;
    letter-spacing: .04em;
    text-transform: uppercase;
    color: #9ba3b4;
    margin-bottom: 14px;
    padding-bottom: 10px;
    border-bottom: 1px solid rgba(255,255,255,.06);
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 16px;
    padding: 12px 0;
    border-bottom: 1px solid rgba(255,255,255,.06);
    flex-wrap: wrap;
  }
  .row:last-child { border-bottom: none; padding-bottom: 2px; }
  .row:first-of-type { padding-top: 4px; }
  .row-info { flex: 1; min-width: 200px; }
  .row-info b { display: block; font-size: 13.5px; font-weight: 500; color: #eceef2; }
  .row-info span { display: block; font-size: 12px; color: var(--muted); margin-top: 2px; line-height: 1.4; }

  /* ── Theme Cards ── */
  .theme-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(140px, 1fr));
    gap: 10px;
  }
  .theme-card {
    border-radius: 9px;
    padding: 9px;
    cursor: pointer;
    border: 1.5px solid rgba(255,255,255,.08);
    transition: border-color .14s;
    position: relative;
  }
  .theme-card:hover { border-color: rgba(255,255,255,.25); }
  .theme-card.active { border-color: var(--accBright); }
  .mini-win {
    height: 40px; border-radius: 6px; overflow: hidden; margin-bottom: 7px;
    border: 1px solid rgba(255,255,255,.08); display: flex; flex-direction: column;
  }
  .mini-top { height: 12px; display: flex; align-items: center; gap: 4px; padding: 0 6px; }
  .mini-dot { width: 4.5px; height: 4.5px; border-radius: 50%; }
  .mini-bar { flex: 1; display: flex; align-items: center; padding: 0 6px; gap: 5px; }
  .mini-pill { height: 6px; border-radius: 3px; flex: 1; }
  .theme-name { font-size: 11.5px; font-weight: 500; text-align: center; }

  .swatch-row { display: flex; flex-wrap: wrap; align-items: center; gap: 9px; }
  .swatch {
    width: 26px; height: 26px; border-radius: 50%; cursor: pointer;
    border: 2px solid transparent; transition: transform .12s;
    display: flex; align-items: center; justify-content: center; font-size: 12px;
  }
  .swatch:hover { transform: scale(1.1); }
  .swatch.active { border-color: #fff; }

  /* ── Clean Flat Segmented Buttons ── */
  .seg-row { display: flex; flex-wrap: wrap; gap: 6px; }
  .seg-btn {
    padding: 6px 12px;
    border-radius: 7px;
    border: 1px solid rgba(255,255,255,.1);
    background: var(--card);
    color: #d4d8e1;
    font-size: 12px;
    font-weight: 500;
    cursor: pointer;
    font-family: inherit;
    transition: background .12s, border-color .12s, color .12s;
  }
  .seg-btn:hover { border-color: rgba(255,255,255,.24); color: #fff; }
  .seg-btn.active { background: var(--acc1); border-color: var(--acc1); color: #fff; }

  /* ── Clean Brave-Style Flat Toggle ── */
  .toggle {
    width: 38px;
    height: 20px;
    border-radius: 999px;
    background: #3a3d46;
    border: none;
    position: relative;
    cursor: pointer;
    flex-shrink: 0;
    transition: background .16s ease;
  }
  .toggle::after {
    content: "";
    position: absolute;
    top: 2px;
    left: 2px;
    width: 16px;
    height: 16px;
    border-radius: 50%;
    background: #e5e7eb;
    transition: transform .16s ease, background .16s ease;
  }
  .toggle.on { background: var(--acc1); }
  .toggle.on::after { transform: translateX(18px); background: #fff; }

  /* ── Dark-Safe Inputs, Selects & Buttons ── */
  input[type="text"], input[type="password"], input[type="email"], input[type="number"], select, textarea {
    background: #141519;
    color: #eceef2;
    border: 1px solid rgba(255,255,255,.14);
    border-radius: 7px;
    padding: 7px 10px;
    font-size: 12.5px;
    font-family: inherit;
    outline: none;
  }
  select option { background: #1d1e23; color: #eceef2; }
  input:focus, select:focus, textarea:focus { border-color: var(--accBright); }
  input[type="range"] { accent-color: var(--accBright); cursor: pointer; }

  .action-btn {
    padding: 7px 13px;
    border-radius: 7px;
    border: 1px solid rgba(255,255,255,.12);
    background: var(--card);
    color: #e2e5ec;
    font-size: 12px;
    font-weight: 500;
    cursor: pointer;
    font-family: inherit;
    transition: background .12s, border-color .12s;
  }
  .action-btn:hover { background: #2c2e36; border-color: rgba(255,255,255,.22); color: #fff; }
  .action-btn.primary { background: var(--acc1); border-color: transparent; color: #fff; font-weight: 600; }
  .action-btn.primary:hover { filter: brightness(1.08); }
  .action-btn.danger { background: rgba(185, 28, 28, .25); border-color: rgba(239, 68, 68, .45); color: #fecaca; }

  .chip-list { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 8px; }
  .chip {
    display: inline-flex; align-items: center; gap: 7px;
    background: var(--card); border: 1px solid var(--border);
    padding: 5px 10px; border-radius: 6px; font-size: 12px;
  }
  .chip button { background: none; border: none; color: #f87171; cursor: pointer; font-weight: 700; }

  .toast {
    position: fixed; bottom: 20px; inset-inline-end: 24px;
    background: #23252c; border: 1px solid rgba(255,255,255,.14);
    color: #fff; padding: 9px 15px; border-radius: 8px; font-size: 12.5px; font-weight: 500;
    box-shadow: 0 8px 24px rgba(0,0,0,.45); opacity: 0; pointer-events: none; transition: opacity .18s;
  }
  .toast.show { opacity: 1; }

  /* ── Clean Brave-Style Top Search Bar ── */
  .settings-search-bar {
    position: sticky;
    top: 0;
    z-index: 20;
    background: var(--bg);
    padding: 0 0 16px;
  }
  .settings-search-wrap {
    display: flex;
    align-items: center;
    gap: 10px;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 999px;
    padding: 9px 16px;
    transition: border-color .14s;
  }
  .settings-search-wrap:focus-within { border-color: var(--accBright); }
  .settings-search-wrap input {
    flex: 1; background: transparent; border: none; outline: none; padding: 0;
    color: var(--text); font-size: 13.5px; font-family: inherit;
  }
  .settings-search-wrap input::placeholder { color: var(--muted); }
  .search-meta { font-size: 11.5px; color: var(--accBright); font-weight: 600; white-space: nowrap; }
  .search-clear-btn {
    display: none; background: rgba(255,255,255,.08); border: none; color: #e2e5ec;
    border-radius: 999px; padding: 3px 9px; font-size: 11.5px; cursor: pointer; font-family: inherit;
  }
  .search-hit-row {
    background: rgba(143,149,247,.08);
    border-inline-start: 2.5px solid var(--accBright);
    padding-inline-start: 10px !important;
  }
  .search-empty {
    display: none; text-align: center; padding: 44px 20px; color: var(--muted);
    background: var(--surface); border: 1px solid var(--border); border-radius: 10px;
  }

  .subcat-bar { display: none; }
  .card.jump-flash { border-color: var(--accBright) !important; }
</style>
</head>
<body>
  <aside>
    <div class="logo">
      <div class="logo-badge">A</div>
      <h1>{{WebUtility.HtmlEncode(LocalizationService.T("set.title"))}}</h1>
    </div>

    <button class="nav-btn active" data-sec="startup" onclick="showTab('startup', this)"><svg viewBox="0 0 24 24"><path d="M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z"/><path d="m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.startup"))}}</button>
    <button class="nav-btn" data-sec="appearance" onclick="showTab('appearance', this)"><svg viewBox="0 0 24 24"><circle cx="13.5" cy="6.5" r=".5"/><circle cx="17.5" cy="10.5" r=".5"/><circle cx="8.5" cy="7.5" r=".5"/><circle cx="6.5" cy="12.5" r=".5"/><path d="M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10c.9 0 1.6-.7 1.6-1.6 0-.4-.2-.8-.4-1.1-.3-.3-.4-.7-.4-1.1 0-.9.7-1.6 1.6-1.6H16c3.3 0 6-2.7 6-6 0-4.9-4.5-8.6-10-8.6z"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.appearance"))}}</button>
    <button class="nav-btn" data-sec="atmosphere" onclick="showTab('atmosphere', this)"><svg viewBox="0 0 24 24"><rect x="3" y="3" width="18" height="18" rx="2"/><path d="M9 3v18"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.atmosphere"))}}</button>
    <button class="nav-btn" data-sec="newtab" onclick="showTab('newtab', this)"><svg viewBox="0 0 24 24"><rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.newtab"))}}</button>
    <button class="nav-btn" data-sec="shields" onclick="showTab('shields', this)"><svg viewBox="0 0 24 24"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.shields"))}}</button>
    <button class="nav-btn" data-sec="privacy" onclick="showTab('privacy', this)"><svg viewBox="0 0 24 24"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.privacy"))}}</button>

    <div class="nav-sep"></div>

    <button class="nav-btn" data-sec="controls" onclick="showTab('controls', this)"><svg viewBox="0 0 24 24"><rect x="2" y="4" width="20" height="16" rx="2"/><path d="M6 8h.01M10 8h.01M14 8h.01M18 8h.01M7 16h10"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.controls"))}}</button>
    <button class="nav-btn" data-sec="media" onclick="showTab('media', this)"><svg viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.media"))}}</button>
    <button class="nav-btn" data-sec="perf" onclick="showTab('perf', this)"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c.26.6.85 1 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/></svg>{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.perf"))}}</button>

    <button class="sidebar-about" data-sec="changelog" onclick="showTab('changelog', this)">
      <div class="logo-badge" style="width:24px;height:24px;font-size:12px;">A</div>
      <div>
        <div class="ab-title">{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.changelog"))}}</div>
        <div class="ab-ver">v{{GitHubUpdateService.GetInstalledAppVersion()}}</div>
      </div>
    </button>
    <div class="sidebar-stats-hidden"><b id="statAds">0</b><b id="statRules">0</b></div>
  </aside>

  <main>
    <div class="settings-search-bar">
      <div class="settings-search-wrap">
        <span style="color:var(--muted);font-size:13px;">&#xE721;</span>
        <input id="settingsSearchInput" type="text" placeholder="{{WebUtility.HtmlEncode(LocalizationService.T("set.search_placeholder"))}}" oninput="filterSettingsSearch()" onkeydown="if(event.key==='Escape'){clearSettingsSearch();}" />
        <span id="settingsSearchCount" class="search-meta"></span>
        <button id="settingsSearchClear" type="button" class="search-clear-btn" onclick="clearSettingsSearch()">&#xE711; Temizle</button>
      </div>
    </div>
    <div id="settingsSearchEmpty" class="search-empty">
      <div style="font-size:22px;margin-bottom:8px;opacity:.6;">&#xE721;</div>
      <div id="settingsSearchEmptyText" style="font-size:14px;color:var(--text);font-weight:600;margin-bottom:4px;">Eşleşen ayar bulunamadı</div>
      <div style="font-size:12px;">Farklı bir anahtar kelime deneyin veya aramayı temizleyin.</div>
    </div>

    <!-- 1. APPEARANCE -->
    <section id="sec-appearance" class="section">
      <div class="sec-title">{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.appearance"))}}</div>
      <div class="sec-sub">Tarayıcının dilini, renklerini, ikon dilini, sekme düzenini ve araç çubuğunu anında canlı olarak şekillendir.</div>

      <div class="card">
        <div class="row" style="border-bottom:none;padding:2px 0;">
          <div class="row-info">
            <b>{{WebUtility.HtmlEncode(LocalizationService.T("set.lang.title"))}}</b>
            <span>{{WebUtility.HtmlEncode(LocalizationService.T("set.lang.desc"))}}</span>
          </div>
          <select id="uiLangSelect" onchange="send('set_ui_language', { value: this.value })" style="min-width:230px;">
            <option value="auto">Otomatik / Auto (Windows)</option>
            <option value="tr">Türkçe (Turkish)</option>
            <option value="en">English</option>
            <option value="de">Deutsch (German)</option>
            <option value="es">Español (Spanish)</option>
            <option value="fr">Français (French)</option>
            <option value="ru">Русский (Russian)</option>
            <option value="pt">Português (Portuguese)</option>
            <option value="it">Italiano (Italian)</option>
            <option value="zh">中文 (简体 • Chinese)</option>
            <option value="ja">日本語 (Japanese)</option>
            <option value="ko">한국어 (Korean)</option>
            <option value="ar">العربية (Arabic)</option>
            <option value="hi">हिन्दी (Hindi)</option>
            <option value="nl">Nederlands (Dutch)</option>
            <option value="pl">Polski (Polish)</option>
            <option value="uk">Українська (Ukrainian)</option>
          </select>
        </div>
      </div>

      <div class="card">
        <h3>Renk Temaları (15 Küratörlü Tema)</h3>
        <div id="themeGrid" class="theme-grid"></div>
      </div>

      <div class="card">
        <div style="display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:8px;">
          <h3 style="margin:0;">Renk Şemaları Katalogları (Renk Teorisi &amp; Gradyanlar)</h3>
          <input id="schemeSearchInput" type="text" placeholder="Şema ara (Velvet, Cyber, Obsidian)..." oninput="renderSchemeCatalog()" style="width:230px;padding:6px 10px;font-size:12px;" />
        </div>
        <div style="color:var(--muted);font-size:12px;margin-bottom:10px;">Kategori seçip beğendiğin şemaya tıkla — tarayıcı kromu ve Yeni Sekme arka planı anında uyumlu şekilde güncellenir.</div>
        <div class="seg-row" id="schemeCatTabs" style="margin-bottom:12px;"></div>
        <div id="schemeCatalogGrid" style="display:grid;grid-template-columns:repeat(auto-fill,minmax(172px,1fr));gap:10px;max-height:360px;overflow-y:auto;padding:2px 4px 2px 0;"></div>
      </div>

      <div class="card">
        <h3>Vurgu Rengi (Accent)</h3>
        <div class="swatch-row" id="swatchRow"></div>
      </div>

      <div class="card">
        <h3>Krom, İkon Dili &amp; Yerleşim Özelleştirme</h3>
        <div class="row">
          <div class="row-info"><b>İkon Stili</b><span>Doğal Windows 11 Fluent vektör ikonları, minimalist çizgiler veya klasik simgeler</span></div>
          <div class="seg-row" id="iconStyleSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Adres Çubuğu Yerleşimi</b><span>Tam genişlik veya Arc/Safari tarzı ortalanmış minimal adres çubuğu</span></div>
          <div class="seg-row" id="omniAlignSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Sekme Genişliği</b><span>Yatay sekme çubuğunda her sekmenin maksimum genişliği</span></div>
          <div class="seg-row" id="tabWidthSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Sekme Kapatma (×) Butonu</b><span>Daha sade görünüm için kapatma simgesini sadece aktif sekmede göster veya gizle</span></div>
          <div class="seg-row" id="tabCloseSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Sekme Kapatınca Geçiş Kuralı</b><span>Aktif sekme kapandığında hangi sekmeye geçilsin?</span></div>
          <div class="seg-row" id="tabCloseBehSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Dikey Sekme Paneli Genişliği</b><span>Sol/Sağ dikey sekme çubuğu genişliği</span></div>
          <div class="seg-row" id="vertWidthSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Sekme Önizleme Kartı (Hover Preview)</b><span>Fareyi sekmenin üzerine getirince canlı sayfa küçük resmi göster</span></div>
          <div id="tgHoverPrev" class="toggle" onclick="toggleBool('showTabHoverPreview', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Auto-Hide Üst Çubuk (Zen / Arc Modu)</b><span>Adres çubuğunu gizle; fareyi ekranın en üstüne götürünce yumuşakça aç</span></div>
          <div id="tgAutoHideTop" class="toggle" onclick="toggleBool('autoHideTopChrome', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Varsayılan Sayfa Yakınlaştırma</b><span>Yeni açılan tüm web sayfalarında otomatik uygulanacak zoom</span></div>
          <div class="seg-row" id="defZoomSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>İnce Modern Kaydırma Çubuğu</b><span>Tüm web sitelerinde ince karanlık kaydırma çubuğu kullan</span></div>
          <div id="tgSlimSb" class="toggle" onclick="toggleBool('customSlimScrollbar', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Seçili Metin Mini Araç Çubuğu</b><span>Sayfada metin seçince üstünde Çevir / Ara / Kopyala / Not çubuğu göster</span></div>
          <div id="tgSelBar" class="toggle" onclick="toggleBool('selectionMiniToolbar', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Otomatik Yüzen Video (Auto-PiP)</b><span>Video oynayan sekmeden başka sekmeye geçince videoyu otomatik PiP penceresine al</span></div>
          <div id="tgAutoPip" class="toggle" onclick="toggleBool('autoPipOnTabSwitch', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Hover Zoom (Görsel Büyüteç)</b><span>Web sitelerinde görsel/küçük resimlerin üzerine fareyle gelince tam boy önizle</span></div>
          <div id="tgHoverZoom" class="toggle" onclick="toggleBool('hoverZoomEnabled', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Arayüz Yazı Boyutu</b><span>Adres çubuğu ve sekme metinlerinin boyutu</span></div>
          <div class="seg-row" id="fontSizeSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>3D Yenilikler Slayt Sunumu</b><span>Son güncellemede eklenen tüm özellikleri 3D etkileşimli slayt sekmesinde görüntüle</span></div>
          <button class="action-btn primary" onclick="send('open_whatsnew')">3D Yenilikleri Aç</button>
        </div>
        <div class="row">
          <div class="row-info"><b>Tam Stil Profili Yedekle / Paylaş</b><span>Tüm tema, düzen, ikon ve araç çubuğu ayarlarını tek dosyada dışa/içe aktar</span></div>
          <div style="display:flex;gap:8px;">
            <button class="action-btn primary" onclick="send('export_style_profile')">Dışa Aktar (.aetherstyle.json)</button>
            <button class="action-btn" onclick="send('import_style_profile')">İçe Aktar</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Araç Çubuğu Düğme Görünürlüğü</h3>
        <div class="row"><div class="row-info"><b>Geri / İleri Düğmeleri</b><span>Gezinme oklarını göster</span></div><div id="tgBackFwd" class="toggle" onclick="toggleBool('showBackForwardBtns', this)"></div></div>
        <div class="row"><div class="row-info"><b>Yenile Düğmesi</b><span>Sayfa yenileme simgesini göster</span></div><div id="tgReload" class="toggle" onclick="toggleBool('showReloadBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>Yerleşik Çevirmen Düğmesi</b><span>Adres çubuğu içinde çeviri düğmesini göster</span></div><div id="tgTransBtn" class="toggle" onclick="toggleBool('showTranslateBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>Yer İmi Yıldızı</b><span>Adres çubuğunda yer imi simgesini göster</span></div><div id="tgStarBtn" class="toggle" onclick="toggleBool('showStarBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>Çalışma Alanı Seçici</b><span>Üst sekme çubuğunda Workspace düğmesini göster</span></div><div id="tgWsBtn" class="toggle" onclick="toggleBool('showWorkspaceBtn', this)"></div></div>
      </div>

      <div class="card">
        <h3>Özel Yeni Sekme CSS'i</h3>
        <div style="color:var(--muted);font-size:12px;margin-bottom:8px;">Yeni Sekme sayfasına doğrudan kendi CSS kurallarını enjekte et.</div>
        <textarea id="customNewTabCssBox" rows="3" placeholder="/* Örn: .clock { font-weight: 300; letter-spacing: 4px; } */" style="width:100%;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:10px;padding:10px;font-family:Consolas,monospace;font-size:12px;resize:vertical;"></textarea>
        <div style="margin-top:8px;display:flex;justify-content:flex-end;">
          <button class="action-btn primary" onclick="send('set_field', { key: 'customNewTabCss', value: document.getElementById('customNewTabCssBox').value })">CSS'i Uygula</button>
        </div>
      </div>

      <div class="card">
        <h3>Native Sekme Teması &amp; Gradient (Ayarlar, Yenilikler, Yeni Sekme)</h3>
        <div class="row">
          <div class="row-info"><b>Arka Plan Modu</b><span>Ayarlar ve tüm dahili aether:// sekmeleri için düz renk, doğrusal/radyal gradient veya aurora mesh seç</span></div>
          <div class="seg-row" id="nativeBgModeSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Gradient &amp; Yüzey Renkleri</b><span>Renk 1 / 2 / 3 ve kart yüzey rengini canlı olarak ayarla</span></div>
          <div style="display:flex;gap:10px;align-items:center;flex-wrap:wrap;">
            <label style="display:flex;align-items:center;gap:5px;font-size:11.5px;color:var(--muted);">R1 <input type="color" id="npColor1" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageBgColor1', this.value)"/></label>
            <label style="display:flex;align-items:center;gap:5px;font-size:11.5px;color:var(--muted);">R2 <input type="color" id="npColor2" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageBgColor2', this.value)"/></label>
            <label style="display:flex;align-items:center;gap:5px;font-size:11.5px;color:var(--muted);">R3 <input type="color" id="npColor3" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageBgColor3', this.value)"/></label>
            <label style="display:flex;align-items:center;gap:5px;font-size:11.5px;color:var(--muted);">Kart <input type="color" id="npSurf" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageSurfaceColor', this.value)"/></label>
            <button class="action-btn" onclick="resetNativeThemeColors()">↺ Sıfırla</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Gradient Açısı &amp; Kart Opaklığı</b><span>Doğrusal gradient yönü (0°–360°) ve cam kart şeffaflığı</span></div>
          <div style="display:flex;gap:14px;align-items:center;flex-wrap:wrap;">
            <label style="display:flex;align-items:center;gap:6px;font-size:11.5px;color:var(--muted);">Açı: <b id="npAngleLbl" style="color:var(--text);">135°</b>
              <input type="range" id="npAngle" min="0" max="360" step="5" value="135" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageGradientAngle', parseInt(this.value,10))"/>
            </label>
            <label style="display:flex;align-items:center;gap:6px;font-size:11.5px;color:var(--muted);">Opaklık: <b id="npOpLbl" style="color:var(--text);">88%</b>
              <input type="range" id="npOpacity" min="40" max="100" step="2" value="88" oninput="updateNativeThemeLive()" onchange="commitNativeTheme('nativePageCardOpacity', parseInt(this.value,10))"/>
            </label>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Hazır Gradient Ön Ayarları</b><span>Tek tıkla tüm native sekmelere modern gradient uygula</span></div>
          <div style="display:flex;gap:6px;flex-wrap:wrap;" id="nativeGradientPresets"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Fabrika Ayarlarına Sıfırla</b><span>Tüm tarayıcı ayarlarını, temaları ve kişisel tercihleri temiz kurulum varsayılanlarına döndür</span></div>
          <button class="action-btn" style="border-color:rgba(248,113,113,.45);color:#fca5a5;" onclick="if(confirm('Tüm tarayıcı ayarları temiz fabrika varsayılanlarına sıfırlansın mı?')) send('factory_reset_settings')">↺ Fabrika Ayarlarına Sıfırla</button>
        </div>
      </div>

      <div class="card">
        <h3>Kendi Temanı Yarat &amp; Zamanlanmış Gündüz/Gece Teması</h3>
        <div class="row">
          <div class="row-info"><b>Özel Tema Oluştur &amp; Kaydet</b><span>Kendi arka plan, yüzey ve vurgu renklerinle benzersiz tema oluştur</span></div>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap;">
            <input type="text" id="ctName" placeholder="Tema Adı" style="width:120px;"/>
            <input type="color" id="ctBg" value="#0e0f18" title="Arka Plan"/>
            <input type="color" id="ctSurf" value="#191b2a" title="Yüzey"/>
            <input type="color" id="ctAcc" value="#8f95f7" title="Vurgu"/>
            <button class="action-btn primary" onclick="send('create_custom_theme', { name: ctName.value || 'Özel Tema', bg: ctBg.value, surf: ctSurf.value, acc: ctAcc.value })">+ Oluştur</button>
            <button class="action-btn" onclick="send('export_theme')">↑ .aethertheme</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Otomatik Gündüz / Gece Teması (08:00 / 20:00)</b><span>Gündüz Nordic Frost, gece AMOLED Pitch temasına otomatik geç</span></div>
          <div id="tgAutoSched" class="toggle" onclick="toggleBool('autoThemeSchedule', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Çalışma Alanına (Workspace) Özel Tema Bağla</b><span>Oyun'a geçince Opera GX Red, Medya'ya geçince Sakura Velvet yap</span></div>
          <button class="action-btn" onclick="send('apply_default_ws_themes')">&#xE790; Akıllı Workspace Temalarını Aktifleştir</button>
        </div>
      </div>

      <div class="card">
        <h3>Sekme Çubuğu, Yoğunluk, Köşe &amp; Yazı Tipi</h3>
        <div class="row">
          <div class="row-info"><b>Sekme Çubuğu Stili</b><span>Brave yuvarlak, modern hap, minimalist veya Opera GX neon alt çizgi</span></div>
          <div class="seg-row" id="tabStyleSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Arayüz Yoğunluğu</b><span>Üst araç çubuğu ve sekme yüksekliği</span></div>
          <div class="seg-row" id="densitySeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Adres Çubuğu Yuvarlaklığı</b><span>Omnibox köşe stili</span></div>
          <div class="seg-row" id="radiusSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Yazı Tipi Ailesi</b><span>Arayüz ve Yeni Sekme yazı tipi</span></div>
          <div class="seg-row" id="fontSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Dikey Sekmeler (Brave Modu)</b><span>Sekmeleri sol kenar çubuğunda listele</span></div>
          <div id="tgVertical" class="toggle" onclick="toggleBool('verticalTabs', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Yer İmleri Çubuğunu Göster</b><span>Adres çubuğunun altında hızlı erişim çubuğu</span></div>
          <div id="tgBookmarks" class="toggle" onclick="toggleBool('showBookmarksBar', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kenar Çubuğu (Sidebar Rail)</b><span>Hızlı araçlar rayını göster / gizle</span></div>
          <div id="tgSidebar" class="toggle" onclick="toggleBool('showSidebarRail', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kenar Çubuğu Konumu</b><span>Araç çubuğunu Sol, Sağ, Üst veya Alt kenara yerleştir (çubuğa sağ tıklayarak da değişebilir)</span></div>
          <div class="seg-row" id="sidebarPosSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Karanlık Sayfa Zorlama (Tüm Siteler)</b><span>Açık/beyaz web sayfalarını anında karanlık moda çevir (adres çubuğundaki ☾ simgesiyle de tek tıkla açıp kapatabilirsin)</span></div>
          <div id="tgForceDarkApp" class="toggle" onclick="toggleBool('forceDarkModeGlobal', this); const o=document.getElementById('tgForceDark'); if(o) o.classList.toggle('on', this.classList.contains('on'));"></div>
        </div>
      </div>
    </section>

    <!-- 1B. ATMOSPHERE, SOUNDS, TOOLBAR & GESTURES -->
    <section id="sec-atmosphere" class="section">
      <div class="sec-title">Atmosfer, Ses Efektleri &amp; Esnek Düzen</div>
      <div class="sec-sub">Windows 11 Mica/Acrylic cam efektleri, Opera GX ses paketleri, araç çubuğu görünürlüğü ve fare hareketleri.</div>

      <div class="card">
        <h3>Windows 11 Pencere Atmosferi &amp; Marka</h3>
        <div class="row">
          <div class="row-info"><b>Windows 11 Cam Efekti (Backdrop)</b><span>Native DWM Mica veya Acrylic şeffaflık</span></div>
          <div class="seg-row" id="backdropSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Vurgu Renkli Pencere Çerçevesi</b><span>Pencere kenarlığını aktif vurgu renginde parlat</span></div>
          <div id="tgAccentBorder" class="toggle" onclick="toggleBool('accentWindowBorder', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Animasyon Hızı &amp; Hissi</b><span>Sekme ve arayüz geçiş hızı</span></div>
          <div class="seg-row" id="animSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Özel Tarayıcı Başlığı &amp; Logo</b><span>Yeni sekmedeki marka yazısını ve sol üst logoyu kişiselleştir</span></div>
          <div style="display:flex;gap:8px;align-items:center;">
            <input type="text" id="brandTitleInput" style="width:150px;" placeholder="AETHER"/>
            <button class="action-btn primary" onclick="send('set_field', { key: 'customBrandTitle', value: document.getElementById('brandTitleInput').value })">Kaydet</button>
            <button class="action-btn" onclick="send('pick_custom_logo')">&#xEB9F; Logo Seç</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Arayüz Ses Efektleri</h3>
        <div class="row">
          <div class="row-info"><b>Ses Paketi</b><span>Sekme açma/kapama ve tıklama efektleri</span></div>
          <div class="seg-row" id="soundSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Otomatik Daralan Dikey Sekmeler (Zen Compact)</b><span>Fare üzerine gelene kadar 46px ikon şeridi olarak gizlenir</span></div>
          <div id="tgAutoCollapse" class="toggle" onclick="toggleBool('autoCollapseVerticalTabs', this)"></div>
        </div>
      </div>

      <div class="card">
        <h3>Araç Çubuğu Buton Görünürlüğü</h3>
        <div class="row"><div class="row-info"><b>&#xE80F; Ana Sayfa Butonu</b></div><div id="tgShowHome" class="toggle" onclick="toggleBool('showHomeBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>&#xEA18; uBlock Kalkan Butonu</b></div><div id="tgShowShields" class="toggle" onclick="toggleBool('showShieldsBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>&#xE714; Medya / PiP Butonu</b></div><div id="tgShowMediaCtrl" class="toggle" onclick="toggleBool('showMediaCtrlBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>&#xE767; Ses / Hız / EQ Butonu</b></div><div id="tgShowVol" class="toggle" onclick="toggleBool('showVolumeBtn', this)"></div></div>
        <div class="row"><div class="row-info"><b>&#xE896; Medya Merkezi Butonu</b></div><div id="tgShowMediaPanel" class="toggle" onclick="toggleBool('showMediaPanelBtn', this)"></div></div>
      </div>
    </section>

    <!-- 2B. SHORTCUTS & MOUSE GESTURES -->
    <section id="sec-controls" class="section">
      <div class="sec-title">{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.controls"))}}</div>
      <div class="sec-sub">Sağ tık fare hareketlerini, klavye kısayollarını ve hızlı gezinme kontrollerini tek yerden yönetin.</div>

      <div class="card">
        <h3>Sağ Tık Fare Hareketleri (Mouse Gestures)</h3>
        <div class="row">
          <div class="row-info"><b>Fare Hareketlerini Etkinleştir</b><span>Sağ tık basılı tutup sürükleyerek geri/ileri/kapat/yenile yapın</span></div>
          <div id="tgMouseGestures" class="toggle" onclick="toggleBool('mouseGesturesEnabled', this)"></div>
        </div>
        <div class="row"><div class="row-info"><b>← Sola Çekme</b></div><div class="seg-row" id="gestLeftSeg"></div></div>
        <div class="row"><div class="row-info"><b>→ Sağa Çekme</b></div><div class="seg-row" id="gestRightSeg"></div></div>
        <div class="row"><div class="row-info"><b>↓ Aşağı Çekme</b></div><div class="seg-row" id="gestDownSeg"></div></div>
        <div class="row"><div class="row-info"><b>↑ Yukarı Çekme</b></div><div class="seg-row" id="gestUpSeg"></div></div>
      </div>

      <div class="card">
        <h3>Klavye Kısayolları</h3>
        <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;flex-wrap:wrap;margin-bottom:10px;">
          <span style="color:var(--muted);font-size:12px;">Herhangi bir kısayol kutusuna tıklayıp tuş kombinasyonuna basın veya gelişmiş düzenleyiciyi açın.</span>
          <div style="display:flex;gap:6px;">
            <button class="action-btn primary" onclick="send('open_keybindings_editor')">&#xE765; Gelişmiş Kısayollar</button>
            <button class="action-btn" onclick="send('reset_custom_shortcuts')">Varsayılanlara Sıfırla</button>
          </div>
        </div>
        <div id="hotkeyRecorderBox"></div>
      </div>
    </section>

    <!-- 2. NEW TAB STUDIO -->
    <section id="sec-newtab" class="section">
      <div class="sec-title">Yeni Sekme Stüdyosu</div>
      <div class="sec-sub">Hızlı Başlangıç (Speed Dial) sayfasının atmosferini ve bileşenlerini özelleştirin.</div>

      <div class="card">
        <div style="display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:10px;">
          <div>
            <h3 style="margin:0;">&#xEB9F; Aether Wallpaper Studio (Wallpaper Engine Mantığı)</h3>
            <div style="color:var(--muted);font-size:11.5px;margin-top:3px;">Video (.mp4/.webm), İnteraktif HTML5/WebGL sahneleri ve Steam Wallpaper Engine atölye duvar kağıtlarını tek kütüphanede yönet. Başka sekmeye geçince otomatik duraklatır (%0 GPU).</div>
          </div>
          <div style="display:flex;gap:8px;flex-wrap:wrap;">
            <button class="action-btn primary" onclick="send('add_wallpaper_item')">+ Video / HTML / Resim Ekle</button>
            <button class="action-btn" onclick="send('scan_wallpaper_engine')">&#xE777; Steam Wallpaper Engine'den Tara</button>
          </div>
        </div>
        <div id="wpLibraryGrid" style="display:grid;grid-template-columns:repeat(auto-fill,minmax(168px,1fr));gap:10px;max-height:280px;overflow-y:auto;margin-bottom:14px;"></div>
        <div class="row">
          <div class="row-info"><b>Oynatma Listesi (Playlist)</b><span>Kütüphanendeki sahneler arasında otomatik geçiş yap</span></div>
          <div class="seg-row" id="wpPlaylistSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>3D Fare Parallax Efekti</b><span>Fareyi hareket ettirdikçe canlı arka plan derinlik hissiyle yumuşakça kayar</span></div>
          <div id="tgParallax" class="toggle" onclick="toggleBool('newTabParallax', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Renk Doygunluğu &amp; Ton Kaydırma (Hue)</b><span>Wallpaper Engine tarzı canlı renk filtresi</span></div>
          <div style="display:flex;gap:10px;align-items:center;flex-wrap:wrap;">
            <span style="font-size:11.5px;color:var(--muted);">Doygunluk:</span><div class="seg-row" id="bgSatSeg"></div>
            <span style="font-size:11.5px;color:var(--muted);">Ton:</span><div class="seg-row" id="bgHueSeg"></div>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Ortam Video Sesi</b><span>Canlı video duvar kağıdı için kısık ortam sesi (ilk tıklamada etkinleşir)</span></div>
          <div class="seg-row" id="vidVolSeg"></div>
        </div>
      </div>

      <div class="card">
        <h3>Yerleşik Arka Plan Stilleri &amp; İnce Ayarlar</h3>
        <div class="seg-row" id="newTabStyleSeg" style="margin-bottom:14px;"></div>
        <div class="row">
          <div class="row-info"><b>Özel Duvar Kağıdı (.jpg / .png / URL)</b><span>Yerel görsel seç veya bağlantı yapıştır</span></div>
          <div style="display:flex;gap:8px;flex:1;max-width:460px;">
            <input type="text" id="wallpaperInput" placeholder="https://... veya yerel görsel yolu" style="flex:1;"/>
            <button class="action-btn" onclick="send('pick_wallpaper_file')">Dosya Seç</button>
            <button class="action-btn primary" onclick="send('set_field', { key: 'newTabWallpaperUrl', value: document.getElementById('wallpaperInput').value })">Uygula</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Canlı Video Duvar Kağıdı (.mp4 / .webm)</b><span>Yerel video dosyası seç veya doğrudan .mp4/.webm bağlantısı yapıştır</span></div>
          <div style="display:flex;gap:8px;flex:1;max-width:460px;">
            <input type="text" id="videoBgInput" placeholder="https://... veya yerel .mp4 / .webm yolu" style="flex:1;"/>
            <button class="action-btn" onclick="send('pick_video_bg_file')">Video Seç</button>
            <button class="action-btn primary" onclick="send('set_field', { key: 'newTabVideoUrl', value: document.getElementById('videoBgInput').value })">Uygula</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Arka Plan Parlaklığı (Video / Görsel)</b><span>Arka planın görünürlük oranı (%20 – %100)</span></div>
          <div class="seg-row" id="bgOpSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Arka Plan Bulanıklığı (Blur)</b><span>Video veya duvar kağıdına yumuşak cam bulanıklığı uygula</span></div>
          <div class="seg-row" id="bgBlurSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Canlı Video Oynatma Hızı</b><span>Ağır çekim (0.5x) veya hızlandırılmış (1.5x) arka plan videosu</span></div>
          <div class="seg-row" id="vidSpeedSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Canlı Arka Plan Akıcılığı (FPS)</b><span>Takılmasız (stutter olmadan) 60/120 FPS veya monitör yenileme hızı</span></div>
          <div class="seg-row" id="canvasFpsSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Saat Stili &amp; Formatı</b><span>Saat yazı tipi, 24s/12s, saniye ve tarih görünümü</span></div>
          <div class="seg-row" id="clockStyleSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>12 Saat Formatı / Saniye / Tarih</b><span>Saat göstergesini ince ayarla</span></div>
          <div style="display:flex;gap:14px;align-items:center;">
            <span style="font-size:12px;color:var(--muted);">Saniye</span><div id="tgClkSec" class="toggle" onclick="toggleBool('newTabClockSeconds', this)"></div>
            <span style="font-size:12px;color:var(--muted);">Tarih</span><div id="tgClkDate" class="toggle" onclick="toggleBool('newTabShowDate', this)"></div>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kişisel Karşılama Mesajı</b><span>Saatin altında görünecek özel yazı (boş = gizli)</span></div>
          <div style="display:flex;gap:8px;">
            <input type="text" id="greetingInput" placeholder="örn: Hoş geldin" style="width:200px;"/>
            <button class="action-btn primary" onclick="send('set_field', { key: 'newTabGreeting', value: document.getElementById('greetingInput').value })">Kaydet</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Hızlı Erişim Sütun Sayısı &amp; Kart Stili</b><span>Kart düzenini ve gerçek site ikonlarını (favicon) özelleştir</span></div>
          <div class="seg-row" id="tileColsSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kart Görünüm Stili</b><span>Tam kart, sadece ikon veya kompakt liste</span></div>
          <div class="seg-row" id="tileStyleSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Gerçek Site İkonları (Favicon)</b><span>Speed Dial kartlarında baş harf yerine gerçek site logosu göster</span></div>
          <div id="tgTileFav" class="toggle" onclick="toggleBool('newTabUseFavicons', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>&#xE823; Pomodoro Odak Sayacı Widget'ı</b><span>Yeni sekmede 25 dakikalık odak zamanlayıcı</span></div>
          <div id="tgPomo" class="toggle" onclick="toggleBool('newTabShowPomodoro', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>&#xE73E; Hızlı Yapılacaklar (To-Do) Widget'ı</b><span>Yeni sekmede kalıcı görev listesi</span></div>
          <div id="tgTodo" class="toggle" onclick="toggleBool('newTabShowTodo', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>&#xE8BD; Günün Sözü</b><span>Her gün otomatik değişen ilham sözü</span></div>
          <div id="tgQuote" class="toggle" onclick="toggleBool('newTabShowQuote', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kısayol Kartı Boyutu</b><span>Speed Dial simge boyutu</span></div>
          <div class="seg-row" id="tileSizeSeg"></div>
        </div>
        <div class="row" style="flex-direction:column;align-items:stretch;gap:8px;">
          <div class="row-info"><b>Hızlı Erişim Kısayolları (Yeni Sekme)</b><span>Yeni Sekmede yalnızca burada seçtiğin kısayollar görünür; diğer yer imlerin sadece yer imi çubuğunda kalır</span></div>
          <div id="sdManagerList" style="display:flex;flex-direction:column;gap:5px;"></div>
          <div style="display:flex;gap:6px;flex-wrap:wrap;margin-top:4px;">
            <select id="sdSetBmPick" onchange="sdPickFromBm(this)" style="flex:1;min-width:160px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 9px;font-size:12px;"></select>
            <input id="sdSetTitle" type="text" placeholder="Başlık..." style="width:130px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 9px;font-size:12px;" />
            <input id="sdSetUrl" type="text" placeholder="https://..." style="flex:1;min-width:170px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 9px;font-size:12px;" />
            <button class="action-btn primary" onclick="sdAddFromSettings()">Ekle</button>
          </div>
        </div>
        <div class="row" style="flex-direction:column;align-items:stretch;gap:8px;">
          <div class="row-info"><b>Yan Web Panelleri Yöneticisi</b><span>Sağ kenar çubuğundaki kalıcı web panellerini özelleştir (sırala, mobil görünüm aç/kapa, kendi sitelerini ekle)</span></div>
          <div id="wpManagerList" style="display:flex;flex-direction:column;gap:5px;"></div>
          <div id="wpPresetsBar" style="display:flex;gap:5px;flex-wrap:wrap;margin-top:2px;"></div>
          <div style="display:flex;gap:6px;flex-wrap:wrap;margin-top:2px;align-items:center;">
            <input id="wpSetIcon" type="text" value="&#xE774;" style="width:44px;text-align:center;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 6px;font-size:12px;" />
            <input id="wpSetName" type="text" placeholder="Panel adı..." style="width:120px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 9px;font-size:12px;" />
            <input id="wpSetUrl" type="text" placeholder="https://..." style="flex:1;min-width:160px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 9px;font-size:12px;" />
            <label style="display:flex;align-items:center;gap:4px;font-size:11.5px;color:var(--muted);cursor:pointer;"><input id="wpSetMob" type="checkbox"/> Mobil</label>
            <button class="action-btn primary" onclick="wpAddFromSettings()">Ekle</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Kart Cam Şeffaflığı</b><span>Yeni sekme kartlarının opaklığı</span></div>
          <div class="seg-row" id="cardOpSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Canlı Dijital Saat Göster</b><span>Yeni sekme ekranının üstünde minimalist saat</span></div>
          <div id="tgClock" class="toggle" onclick="toggleBool('newTabShowClock', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>uBlock İstatistik Rozetini Göster</b><span>Engellenen reklam ve izleyici sayacını göster</span></div>
          <div id="tgStats" class="toggle" onclick="toggleBool('newTabShowStats', this)"></div>
        </div>
      </div>
    </section>

    <!-- 3. STARTUP & SEARCH -->
    <section id="sec-startup" class="section active">
      <div class="sec-title">Başlangıç &amp; Arama Motoru</div>
      <div class="sec-sub">Tarayıcı açıldığında ne olacağını ve varsayılan arama motorunuzu belirleyin.</div>

      <div class="card">
        <h3>Başlangıç Davranışı</h3>
        <div class="seg-row" id="startupSeg" style="margin-bottom:14px;"></div>
        <div class="row">
          <div class="row-info"><b>Ana Sayfa Adresi</b><span>"Ana Sayfa" modunda veya ⌂ butonuna basıldığında açılır</span></div>
          <div style="display:flex;gap:8px;flex:1;max-width:420px;">
            <input type="text" id="homeUrlInput" style="flex:1;"/>
            <button class="action-btn primary" onclick="send('set_field', { key: 'homeUrl', value: document.getElementById('homeUrlInput').value })">Kaydet</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Varsayılan Arama Motoru &amp; Hızlı Kısayollar</h3>
        <div class="seg-row" id="engineSeg" style="margin-bottom:10px;"></div>
        <div class="row">
          <div class="row-info"><b>Arama Kısayolları (yt, gh, w, tr, maps)</b><span>Adres çubuğunda kısayol + boşluk ile doğrudan site içi arama yapın</span></div>
          <button class="action-btn" onclick="send('open_search_keywords')">&#xE721; Kısayolları Yönet</button>
        </div>
      </div>

      <div class="card">
        <h3>Çoklu Profil &amp; Windows Varsayılan Tarayıcı</h3>
        <div class="row">
          <div class="row-info"><b>Tarayıcı Profilleri (İş / Kişisel / Misafir)</b><span>Ayrı yer imi, geçmiş ve ayarlara sahip profiller oluşturun veya geçiş yapın</span></div>
          <button class="action-btn" onclick="send('open_profile_switcher')">&#xE77B; Profilleri Yönet</button>
        </div>
        <div class="row">
          <div class="row-info"><b>Aether v2'yi Varsayılan Tarayıcı Yap</b><span>Windows HTTP/HTTPS bağlantılarını Aether v2 ile açar</span></div>
          <button class="action-btn primary" onclick="send('register_default_browser')">Varsayılan Yap</button>
        </div>
      </div>
    </section>

    <!-- 4. SHIELDS & UBLOCK -->
    <section id="sec-shields" class="section">
      <div class="sec-title">{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.shields"))}}</div>
      <div class="sec-sub">Saf uBlock Origin (uAssets) motoru — çakışan ekstra listeler olmadan temiz reklam, izleyici ve YouTube anti-adblock koruması.</div>

      <div class="card">
        <h3>Reklam &amp; Pop-up Kalkanları</h3>
        <div class="row">
          <div class="row-info"><b>uBlock Origin Reklam &amp; İzleyici Engelleyici</b><span>Tüm sitelerde reklamları ve takipçileri engelle</span></div>
          <div id="tgAdBlock" class="toggle" onclick="toggleBool('shieldsAdBlock', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Pop-up &amp; İstenmeyen Sekme Engelleyici</b><span>Kullanıcı onayı olmadan açılan reklam pencerelerini durdur</span></div>
          <div id="tgPopups" class="toggle" onclick="toggleBool('shieldsPopups', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Agresif Reklam Yönlendirme &amp; Pop-under Koruması</b><span>Tıklama tuzağıyla açılan reklam/bahis yönlendirmelerini anında engelle</span></div>
          <div id="tgAggPopups" class="toggle" onclick="toggleBool('shieldsAggressivePopups', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>YouTube SponsorBlock (Otomatik Sponsor Atlama)</b><span>YouTube videolarındaki sponsorlu bölümleri gizlilik odaklı SHA-256 sorgusuyla atla</span></div>
          <div id="tgSponsorBlock" class="toggle" onclick="toggleBool('sponsorBlockEnabled', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Filtre Listelerini Şimdi Güncelle</b><span id="filterTotalSub">Resmi uBlock Origin (uAssets) filtre listelerini yeniden indir</span></div>
          <button class="action-btn primary" onclick="send('sync_ublock')">↻ Tüm Listeleri Güncelle</button>
        </div>
      </div>

      <div class="card">
        <h3>Aktif Filtre Listeleri (Aç / Kapat &amp; Güncelleme Durumu)</h3>
        <div id="filterListsBox"></div>
      </div>

      <div class="card">
        <h3>İçerik Filtreleme (Brave Content Filtering &amp; Özel Kurallar)</h3>
        <div style="color:var(--muted);font-size:12px;margin-bottom:8px;">
          Brave Nightly / uBlock Origin sözdizimi desteklenir (her satıra bir kural):<br/>
          <code>twitch.tv##+js(vaft-ublock-origin)</code> • <code>twitch.tv##+js(no-fetch-if, edge.ads.twitch.tv)</code> • <code>site.com##+js(set-constant, prop, false)</code> • <code>site.com##.reklam</code> • <code>||ads.site.com^</code>
        </div>
        <textarea id="customRulesBox" rows="6" style="width:100%;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:10px;padding:10px;font-family:Consolas,monospace;font-size:12px;resize:vertical;"></textarea>
        <div style="margin-top:8px;display:flex;justify-content:flex-end;">
          <button class="action-btn primary" onclick="send('set_field', { key: 'customShieldRules', value: document.getElementById('customRulesBox').value })">↓ İçerik Filtrelerini Kaydet</button>
        </div>
      </div>

      <div class="card">
        <h3>Kalkanın Kapatıldığı Siteler (İstisna Listesi)</h3>
        <div id="whitelistBox" class="chip-list"></div>
      </div>
    </section>

    <!-- 4B. PRIVACY, VAULT & CLOUD SYNC -->
    <section id="sec-privacy" class="section">
      <div class="sec-title">{{WebUtility.HtmlEncode(LocalizationService.T("set.nav.privacy"))}}</div>
      <div class="sec-sub">Gizlilik kalkanları, şifre kasası, eklenti araçları, uçtan uca şifreli bulut senkronizasyonu ve tarayıcı kilidi.</div>

      <div class="card" style="display:flex;align-items:center;justify-content:space-between;gap:14px;flex-wrap:wrap;">
        <div>
          <h3 style="margin-bottom:4px;">&#xEA18; Güvenlik &amp; Gizlilik Skoru</h3>
          <div style="color:var(--muted);font-size:12.5px;" id="privacyScoreSub">Aktif kalkanlar, şifreli DNS ve tehdit istihbaratı durumu hesaplanıyor...</div>
        </div>
        <div style="display:flex;align-items:center;gap:10px;">
          <div id="privacyScoreBadge" style="font-size:18px;font-weight:800;padding:8px 16px;border-radius:12px;border:1px solid #10B981;color:#10B981;background:rgba(16,185,129,0.12);">95/100 • S+</div>
          <button class="action-btn" onclick="send('clear_browsing_data')">&#xE74D; İzleri Şimdi Temizle</button>
        </div>
      </div>

      <div class="card">
        <h3>Ağ Güvenliği &amp; Şifreli DNS (DoH)</h3>
        <div class="row">
          <div class="row-info"><b>DNS-over-HTTPS (Şifreli DNS)</b><span>DNS sorgularını şifreleyerek ISS ve ağ izlemesini engelle (yeniden başlatma gerektirir)</span></div>
          <select id="selDoh" onchange="send('set_field', { key: 'dnsOverHttpsProvider', value: this.value })">
            <option value="system">Sistem Varsayılanı</option>
            <option value="cloudflare">Cloudflare (1.1.1.1 — Hızlı &amp; Gizli)</option>
            <option value="quad9">Quad9 (9.9.9.9 — Zararlı Site Engelleyici)</option>
            <option value="adguard">AdGuard DNS (Reklam &amp; İzleyici Engelleyici)</option>
            <option value="google">Google Public DNS (8.8.8.8)</option>
          </select>
        </div>
        <div class="row">
          <div class="row-info"><b>3. Taraf İzleyici &amp; Çerez Koruması</b><span>Chromium Tracking Prevention koruma seviyesi (anında uygulanır)</span></div>
          <select id="selTrackPrev" onchange="send('set_field', { key: 'trackingPreventionLevel', value: this.value })">
            <option value="strict">Katı (Strict — Maksimum Gizlilik)</option>
            <option value="balanced">Dengeli (Önerilen)</option>
            <option value="basic">Temel (Yalnızca Zararlı İzleyiciler)</option>
            <option value="off">Kapalı</option>
          </select>
        </div>
        <div class="row">
          <div class="row-info"><b>Oltalama, Zararlı Site &amp; Sahte Alan Adı (Homograph) Kalkanı</b><span>Phishing Army + uBlock Badware listeleri ve Punycode (xn--) taklit siteleri anında engelle</span></div>
          <div id="tgPhishing" class="toggle" onclick="toggleBool('shieldsPhishingGuard', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>WebRTC IP Sızıntı Koruması</b><span>VPN kullanırken bile yerel/gerçek IP adresinin WebRTC üzerinden sızmasını engelle</span></div>
          <div id="tgWebRtc" class="toggle" onclick="toggleBool('blockWebRtcLeak', this)"></div>
        </div>
      </div>

      <div class="card">
        <h3>Gizlilik &amp; Web Korumaları</h3>
        <div class="row">
          <div class="row-info"><b>Sadece HTTPS Modu</b><span>HTTP bağlantıları otomatik olarak güvenli HTTPS'ye yükselt</span></div>
          <div id="tgHttps" class="toggle" onclick="toggleBool('shieldsHttpsOnly', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Çerez Onayı (GDPR) Otomatik Reddetme</b><span>"Çerezleri Kabul Et" pencerelerini otomatik reddet ve gizle</span></div>
          <div id="tgCookieBanner" class="toggle" onclick="toggleBool('cookieBannerBlocker', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>URL Takip Parametresi Temizleyici (65+ Parametre)</b><span>Linklerden utm_*, fbclid, gclid, si, mtm_*, pk_*, ved, ei takip kodlarını otomatik sil</span></div>
          <div id="tgStripTrack" class="toggle" onclick="toggleBool('stripTrackingParams', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Gelişmiş Parmak İzi (Anti-Fingerprinting v2) Kalkanı</b><span>Canvas, WebGL GPU, AudioContext, ClientRects, Pil ve donanım kimliği takibini oturum bazlı engelle</span></div>
          <div id="tgAntiFp" class="toggle" onclick="toggleBool('antiFingerprint', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Global Privacy Control (Sec-GPC: 1) &amp; DNT</b><span>Tüm sitelere verilerimin satılmaması ve izlenmemesi için yasal gizlilik sinyali gönder</span></div>
          <div id="tgGpc" class="toggle" onclick="toggleBool('sendGpcAndDnt', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Çapraz Site Referer Kısaltma</b><span>Başka bir siteye geçerken tam URL yerine yalnızca alan adını gönder</span></div>
          <div id="tgReferer" class="toggle" onclick="toggleBool('strictRefererPrivacy', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Hyperlink Ping &amp; Arka Plan Beacon Engelleyici</b><span>Tıklama izleme (&lt;a ping&gt;) ve arka plan telemetri (sendBeacon) isteklerini durdur</span></div>
          <div id="tgBeacon" class="toggle" onclick="toggleBool('blockBeaconAndPings', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Tarayıcı Kapanırken İzleri Otomatik Temizle</b><span>Çıkışta çerezleri, önbelleği ve tarama geçmişini otomatik sil</span></div>
          <div id="tgClearExit" class="toggle" onclick="toggleBool('clearDataOnExit', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Giriş Yapıldığında Şifre Kaydetmeyi Sor</b><span>İsteğe bağlı olarak Şifre Kasasına kaydeder — otomatik doldurma (autofill) kapalıdır</span></div>
          <div id="tgOfferSavePwd" class="toggle" onclick="toggleBool('offerSavePasswords', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Global Oto-Oynatma (Autoplay) Kilidi</b><span>Kullanıcı tıklaması olmadan başlayan video/sesleri durdur</span></div>
          <div id="tgAutoplay" class="toggle" onclick="toggleBool('blockAutoplay', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Akıllı Zorla Karanlık Mod (Tüm Siteler)</b><span>Beyaz siteleri görselleri bozmadan karanlık moda çevir</span></div>
          <div id="tgForceDark" class="toggle" onclick="toggleBool('forceDarkModeGlobal', this); const o=document.getElementById('tgForceDarkApp'); if(o) o.classList.toggle('on', this.classList.contains('on'));"></div>
        </div>
      </div>

      <div class="card">
        <h3>Şifre Kasası, Eklentiler &amp; Bulut Senkronizasyonu</h3>
        <div class="row">
          <div class="row-info"><b>Güç Araçları &amp; Stüdyolar</b><span>Eklentiler, Şifre Kasası, UserScript, İçe Aktarma &amp; E2EE Bulut Sync</span></div>
          <div class="seg-row">
            <button class="action-btn" onclick="send('open_site_permissions')">&#xEA18; Site İzinleri &amp; Parmak İzi</button>
            <button class="action-btn" onclick="send('open_extensions')">&#xEA86; Eklentiler</button>
            <button class="action-btn" onclick="send('open_vault')">&#xE72E; Şifre Kasası</button>
            <button class="action-btn" onclick="send('open_userscripts')">&#xE943; UserScripts</button>
            <button class="action-btn" onclick="send('open_import_backup')">&#xE898; İçe Aktar / E2EE</button>
            <button class="action-btn primary" onclick="send('open_cloud_sync')">&#xE753; Bulut Sync (E2EE)</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Tarayıcı Kilidi (Tam Ekran • Ctrl+Shift+L)</h3>
        <div class="row">
          <div class="row-info">
            <b>Kilit Şifresi / PIN Durumu</b>
            <span id="lockPinStatus">Durum kontrol ediliyor...</span>
          </div>
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;">
            <input id="lockPinInput" type="password" placeholder="Yeni PIN (en az 4 karakter)" style="width:190px;background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:6px 10px;font-size:12px;" />
            <button class="action-btn primary" onclick="saveLockPin()">&#xE74E; PIN Kaydet</button>
            <button class="action-btn" onclick="send('lock_browser')">&#xE72E; Şimdi Kilitle</button>
            <button id="clearLockPinBtn" class="action-btn" onclick="clearLockPin()" style="color:#fda4af;">&#xE711; PIN Kaldır</button>
          </div>
        </div>
        <div style="margin-top:12px;padding-top:12px;border-top:1px solid var(--border);">
          <div style="font-weight:700;font-size:12.5px;margin-bottom:4px;">! 3+ Hatalı Deneme Güvenlik Uyarısı (E-posta / SMS / WhatsApp / Webhook)</div>
          <div style="color:var(--muted);font-size:11.5px;margin-bottom:10px;">
            Art arda 3 kez yanlış PIN girilirse tarayıcı 30 sn kilitlenir ve aşağıda tanımlı e-posta (SMTP) veya SMS/WhatsApp/Telegram/Discord Webhook adresine anında uyarı gönderilir.
          </div>
          <div style="display:grid;grid-template-columns:1fr 1fr;gap:8px;margin-bottom:8px;">
            <input id="lockAlertEmail" type="email" placeholder="Uyarı Alıcı E-posta (ör. ornek@gmail.com)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
            <input id="lockAlertWebhook" type="url" placeholder="SMS / WhatsApp / Telegram / Discord Webhook URL ({msg} destekli)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
            <input id="lockAlertSmtpHost" type="text" placeholder="SMTP Sunucu (ör. smtp.gmail.com)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
            <input id="lockAlertSmtpPort" type="number" placeholder="SMTP Port (587)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
            <input id="lockAlertSmtpUser" type="email" placeholder="Gönderici E-posta (SMTP Kullanıcı)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
            <input id="lockAlertSmtpPass" type="password" placeholder="SMTP Uygulama Şifresi (Gmail App Password)" style="background:var(--bg);color:var(--text);border:1px solid var(--border);border-radius:8px;padding:7px 10px;font-size:12px;" />
          </div>
          <div style="display:flex;gap:8px;justify-content:flex-end;">
            <button class="action-btn" onclick="send('test_lock_alert')">↗ Test Uyarısı Gönder</button>
            <button class="action-btn primary" onclick="saveLockAlertConfig()">↓ Uyarı Ayarlarını Kaydet</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Tarama Verileri</h3>
        <div class="row">
          <div class="row-info"><b>Tüm Çerez, Önbellek ve Geçmişi Temizle</b><span>WebView2 profil önbelleğini ve geçmiş veritabanını sıfırlar</span></div>
          <button class="action-btn danger" onclick="send('clear_browsing_data')">&#xE74D; Verileri Temizle</button>
        </div>
      </div>
    </section>

    <!-- 5. MEDIA & DOWNLOADS -->
    <section id="sec-media" class="section">
      <div class="sec-title">Medya &amp; İndirme Ayarları</div>
      <div class="sec-sub">yt-dlp, ffmpeg, Spotify MP3 ve Manhwa CBZ indiricilerinin varsayılan ayarları.</div>

      <div class="card">
        <h3>Video &amp; Altyazı Ayarları</h3>
        <div class="row">
          <div class="row-info"><b>Varsayılan Video Kalitesi</b><span>Video indirirken otomatik seçilecek hedef çözünürlük</span></div>
          <div class="seg-row" id="qualitySeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Altyazıları Otomatik İndir (.srt)</b><span>WebVTT altyazıları otomatik temizlenip SRT'ye dönüştürülür</span></div>
          <div id="tgSubs" class="toggle" onclick="toggleBool('autoDownloadSubtitles', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Yüzen "Bu Videoyu İndir" Rozeti</b><span>Video oynatıcı çerçevesinin sağ üst köşesinde indirme butonunu göster</span></div>
          <div id="tgIdmBadge" class="toggle" onclick="toggleBool('showIdmVideoBadge', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Altyazı Dilleri</b><span>Virgülle ayrılmış dil kodları (örn: tr,en)</span></div>
          <div style="display:flex;gap:8px;">
            <input type="text" id="subLangsInput" style="width:140px;"/>
            <button class="action-btn primary" onclick="send('set_field', { key: 'subtitleLangs', value: document.getElementById('subLangsInput').value })">Kaydet</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Paralel İndirme Parça Sayısı</b><span>Daha yüksek değer daha hızlı indirme sağlar (Varsayılan: 12)</span></div>
          <div class="seg-row" id="fragSeg"></div>
        </div>
      </div>

      <div class="card">
        <h3>Manhwa / Manga CBZ &amp; İndirme Klasörleri</h3>
        <div class="row">
          <div class="row-info"><b>Otomatik CBZ Paketle</b><span>İndirilen bölüm görsellerini doğrudan .cbz kitabına dönüştür</span></div>
          <div id="tgCbz" class="toggle" onclick="toggleBool('manhwaPackCbz', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>CBZ Sonrası Ham Görsel Klasörünü Sil</b><span>Disk alanı tasarrufu için geçici görsel klasörünü temizle</span></div>
          <div id="tgDelRaw" class="toggle" onclick="toggleBool('manhwaDeleteRaw', this)"></div>
        </div>
      </div>

      <div class="card">
        <h3>İndirme Lokasyonları</h3>
        <div class="row">
          <div class="row-info"><b>Her İndirmeden Önce Konum Sor</b><span>Açıkken her dosya indirmesinde Windows "Farklı Kaydet" penceresi açılır</span></div>
          <div id="tgAskDl" class="toggle" onclick="toggleBool('askDownloadLocation', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>İndirilen Medyaları Aether Player ile Aç</b><span>Tamamlanan video ve ses dosyalarını yerel Aether Player ile oynat</span></div>
          <div id="tgAetherPlayer" class="toggle" onclick="toggleBool('openDownloadsInAetherPlayer', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Genel İndirme Klasörü</b><span id="dlDirLbl" style="word-break:break-all;"></span></div>
          <div style="display:flex;gap:6px;flex-shrink:0;">
            <button class="action-btn primary" onclick="send('pick_download_folder', { value: 'all' })">Değiştir...</button>
            <button class="action-btn" onclick="send('open_folder', { value: 'all' })">Aç</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Video Klasörü</b><span id="dlDirVideosLbl" style="word-break:break-all;"></span></div>
          <div style="display:flex;gap:6px;flex-shrink:0;">
            <button class="action-btn primary" onclick="send('pick_download_folder', { value: 'videos' })">Değiştir...</button>
            <button class="action-btn" onclick="send('open_folder', { value: 'videos' })">Aç</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Müzik Klasörü</b><span id="dlDirMusicLbl" style="word-break:break-all;"></span></div>
          <div style="display:flex;gap:6px;flex-shrink:0;">
            <button class="action-btn primary" onclick="send('pick_download_folder', { value: 'music' })">Değiştir...</button>
            <button class="action-btn" onclick="send('open_folder', { value: 'music' })">Aç</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Manhwa / Manga Klasörü</b><span id="dlDirManhwaLbl" style="word-break:break-all;"></span></div>
          <div style="display:flex;gap:6px;flex-shrink:0;">
            <button class="action-btn primary" onclick="send('pick_download_folder', { value: 'manhwa' })">Değiştir...</button>
            <button class="action-btn" onclick="send('open_folder', { value: 'manhwa' })">Aç</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>E-Kitap Klasörü</b><span id="dlDirEbooksLbl" style="word-break:break-all;"></span></div>
          <div style="display:flex;gap:6px;flex-shrink:0;">
            <button class="action-btn primary" onclick="send('pick_download_folder', { value: 'ebooks' })">Değiştir...</button>
            <button class="action-btn" onclick="send('open_folder', { value: 'ebooks' })">Aç</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Varsayılan Klasörlere Sıfırla</b><span>Tüm indirme yollarını standart Downloads\Aether yapısına geri döndürür</span></div>
          <button class="action-btn" onclick="send('reset_download_dirs')">Varsayılana Sıfırla</button>
        </div>
      </div>
    </section>

    <!-- 6. PERFORMANCE -->
    <section id="sec-perf" class="section">
      <div class="sec-title">Performans, GPU &amp; Akıllı Bellek</div>
      <div class="sec-sub">Bellek (RAM) tasarrufu kurallarını, uyku zamanlayıcısını, canlı sekme limitini ve asla uyutulmayacak siteleri dilediğin gibi özelleştir.</div>

      <div class="card">
        <h3>Hızlı Profiller &amp; Anlık Kontrol</h3>
        <div class="row">
          <div class="row-info"><b>RAM Tasarruf Profili</b><span>Tek tıkla hazır profil uygula veya aşağıdaki ayarlarla kendi özel profilini kur</span></div>
          <div class="seg-row" id="sleepPresetSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Anlık Sekme Kontrolü</b><span>Korunan (ses çalan / sabitli / beyaz liste) sekmeler dışındaki tüm sekmeleri tek tıkla uyut veya uyandır</span></div>
          <div style="display:flex;gap:8px;">
            <button class="action-btn primary" onclick="send('sleep_bg_tabs')">&#xE708; Arka Planı Şimdi Uyut</button>
            <button class="action-btn" onclick="send('wake_all_tabs')">&#xE706; Tümünü Uyandır</button>
          </div>
        </div>
      </div>

      <div class="card">
        <h3>Zamanlayıcı &amp; Canlı Sekme Limiti</h3>
        <div class="row">
          <div class="row-info"><b>Otomatik Uyutma Süresi</b><span>Belirtilen süre kullanılmayan arka plan sekmelerini otomatik uyutur</span></div>
          <div class="seg-row" id="sleepSeg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Özel Uyutma Süresi (Dakika)</b><span>1 ile 240 dakika arasında istediğin tam süreyi belirle (0 = kapalı)</span></div>
          <div style="display:flex;gap:8px;align-items:center;">
            <input type="number" id="customSleepMinInput" min="0" max="240" style="width:90px;"/>
            <button class="action-btn primary" onclick="applyCustomSleepMin()">Uygula</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info"><b>Maksimum Canlı Sekme Limiti</b><span>Bu sayıyı aşan en eski boşta sekmeler otomatik uyku moduna alınır</span></div>
          <div class="seg-row" id="maxAwakeSeg"></div>
        </div>
      </div>

      <div class="card">
        <h3>Akıllı Uyku Koruma Kuralları</h3>
        <div class="row">
          <div class="row-info"><b>Açılışta Arka Plan Sekmelerini Uyku Modunda Başlat</b><span>Tarayıcı açıldığında kaldığın sekmeler RAM harcamaz ve video/ses otomatik başlamaz</span></div>
          <div id="tgSleepStartup" class="toggle" onclick="toggleBool('sleepOnStartup', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Ses / Müzik Çalan Sekmeleri Asla Uyutma</b><span>Spotify, YouTube Music veya video oynatan sekmeleri uykudan korur</span></div>
          <div id="tgSleepAudio" class="toggle" onclick="toggleBool('sleepProtectAudioTabs', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Sabitlenmiş (Pinned) Sekmeleri Koru</b><span>Sabitli sekmeler otomatik uyutulmaz</span></div>
          <div id="tgSleepPinned" class="toggle" onclick="toggleBool('sleepProtectPinnedTabs', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Aktif Çalışma Alanını Koru</b><span>Sadece diğer çalışma alanlarındaki (Workspaces) arka plan sekmelerini uyutur</span></div>
          <div id="tgSleepWs" class="toggle" onclick="toggleBool('sleepProtectActiveWorkspace', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Uyuyan Sekmeleri Soluk + ◌ Göster</b><span>Sekme çubuğunda hangi sekmelerin uykuda olduğunu tek bakışta gör</span></div>
          <div id="tgSleepFade" class="toggle" onclick="toggleBool('sleepFadeVisual', this)"></div>
        </div>
      </div>

      <div class="card">
        <h3>Eko Modu, Ekran Kartı &amp; Oyun Algılama</h3>
        <div class="row">
          <div class="row-info"><b>Ekran Kartı Tercihi (GPU)</b><span>Aether ve WebView2'yi dahili ekran kartına (Intel Iris Xe) atayarak harici GPU'yu (RTX) oyunlara serbest bırakır</span></div>
          <div id="gpuPrefSeg" class="seg"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Eko Modu (Düşük RAM &amp; GPU)</b><span>Chromium bellek hedefini düşük moda alır, süreç sayısını ve V8 belleğini sınırlar</span></div>
          <div id="tgEcoMode" class="toggle" onclick="toggleBool('ecoMode', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Arka Plan Sekmelerini Dondur (TrySuspend)</b><span>Ses çalmayan sekmeleri kapatmadan dondurur (~%0 GPU, geri dönünce 0 ms'de kaldığı yerden açılır)</span></div>
          <div id="tgAutoSuspend" class="toggle" onclick="toggleBool('autoSuspendBackgroundTabs', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Pencere Küçültülünce Bellek &amp; GPU Boşalt</b><span>Oyuna geçerken Aether'ı küçülttüğünde ses çalmayan tüm sekmeleri anında dondurur</span></div>
          <div id="tgSuspendMin" class="toggle" onclick="toggleBool('suspendOnMinimize', this)"></div>
        </div>
        <div class="row">
          <div class="row-info"><b>Otomatik Oyun Algılama (Auto Game Mode)</b><span>Bilgisayarda bir oyun açıldığında otomatik olarak Oyun &amp; Eko Modu'na geçer, oyun kapanınca geri döner</span></div>
          <div id="tgAutoGameMode" class="toggle" onclick="toggleBool('autoGameModeEnabled', this)"></div>
        </div>
      </div>

      <div class="card">
        <h3>Asla Uyutulmayacak Siteler (Beyaz Liste)</h3>
        <div class="row">
          <div class="row-info"><b>Yeni Site Ekle</b><span>Bu listedeki alan adları ne olursa olsun otomatik uyku moduna alınmaz (sekme sağ tık menüsünden de eklenebilir)</span></div>
          <div style="display:flex;gap:8px;">
            <input type="text" id="neverSleepInput" placeholder="örn: mail.google.com" style="width:200px;"/>
            <button class="action-btn primary" onclick="addNeverSleep()">+ Ekle</button>
          </div>
        </div>
        <div id="neverSleepBox" style="display:flex;flex-wrap:wrap;gap:8px;padding-top:10px;"></div>
      </div>
    </section>

    <!-- 7. CHANGELOG & ROADMAP -->
    <section id="sec-changelog" class="section">
      <div class="sec-title">Sürüm Geçmişi &amp; Güncelleme Günlüğü</div>
      <div class="sec-sub">Aether v2'ye bugüne kadar eklenen tüm sürümler ve sıradaki planlanan güncellemeler.</div>

      <div class="card">
        <div class="row" style="border-bottom:none;padding:2px 0;">
          <div class="row-info"><b id="curVerTitle">Aether v{{GitHubUpdateService.GetInstalledAppVersion()}}</b><span>Her güncellemeden sonra yeni özellikler 3D etkileşimli slayt sekmesinde otomatik gösterilir</span></div>
          <button class="action-btn primary" onclick="send('open_whatsnew')">3D Yenilikler Slaytını Aç</button>
        </div>
      </div>

      <div class="card">
        <h3>Aether Ekosistem — Güncelleme &amp; Bileşen Merkezi</h3>
        <div class="row">
          <div class="row-info">
            <b>&#xE774; Aether Browser</b>
            <span id="ucBrowserStatus">v{{GitHubUpdateService.GetInstalledAppVersion()}} — Ana tarayıcı (GitHub Releases otomatik güncelleyici)</span>
          </div>
          <button class="action-btn primary" onclick="saveAndCheckGitHubUpdate()">&#xE72C; Güncelleme Kontrol Et</button>
        </div>
        <div class="row">
          <div class="row-info">
            <b>&#xE82D; Aether Folio (Kitap / Manga / PDF Okuyucu)</b>
            <span id="ucFolioStatus">Durum kontrol ediliyor...</span>
          </div>
          <button class="action-btn" id="ucFolioBtn" onclick="send('toggle_folio_component')">Aç / Kapat</button>
        </div>
        <div class="row">
          <div class="row-info">
            <b>&#xEC4F; Aether Pulse (Medya, Radyo &amp; Podcast Oynatıcı)</b>
            <span id="ucPulseStatus">Durum kontrol ediliyor...</span>
          </div>
          <button class="action-btn primary" id="ucPulseBtn" onclick="this.disabled=true;this.textContent='\uE896 İndiriliyor...';send('install_update_pulse')">&#xE896; Kur / Güncelle</button>
        </div>
        <div class="row">
          <div class="row-info">
            <b>&#xE896; yt-dlp (Medya Merkezi İndirme Motoru)</b>
            <span id="ucYtDlpStatus">Durum kontrol ediliyor...</span>
          </div>
          <button class="action-btn" id="ucYtDlpBtn" onclick="this.disabled=true;this.textContent='\uE896 İndiriliyor...';send('install_update_ytdlp')">&#xE896; Kur / Güncelle</button>
        </div>
        <div class="row">
          <div class="row-info">
            <b>&#xE714; FFmpeg &amp; FFprobe (Birleştirme &amp; Dönüştürücü)</b>
            <span id="ucFfmpegStatus">Durum kontrol ediliyor...</span>
          </div>
          <button class="action-btn" id="ucFfmpegBtn" onclick="this.disabled=true;this.textContent='\uE896 İndiriliyor...';send('install_update_ffmpeg')">&#xE896; Kur / Güncelle</button>
        </div>
        <div class="row">
          <div class="row-info">
            <b>&#xE950; .NET 9 Desktop Runtime</b>
            <span id="ucDotNetStatus">Durum kontrol ediliyor...</span>
          </div>
          <button class="action-btn" id="ucDotNetBtn" onclick="send('install_dotnet9')">&#xE896; İndir &amp; Kur</button>
        </div>
      </div>

      <div class="card">
        <h3>GitHub Otomatik Güncelleme &amp; Veri Yönetimi</h3>
        <div class="row">
          <div class="row-info">
            <b>GitHub Güncelleme Deposu (Auto-Updater)</b>
            <span>Tarayıcı açılışında yeni GitHub sürümünü otomatik kontrol eder (örn: <code>kullanici/AetherBrowser</code> veya tam GitHub linki)</span>
          </div>
          <div style="display:flex;gap:8px;align-items:center;">
            <input type="text" id="githubRepoInput" placeholder="kullanici/AetherBrowser" style="width:220px;"/>
            <button class="action-btn primary" onclick="saveAndCheckGitHubUpdate()">Kaydet &amp; Kontrol Et</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info">
            <b>Profil Yedekleme &amp; Geri Yükleme (.aetherbackup)</b>
            <span>Tüm ayarlar, yer imleri, konteynırlar ve tarayıcı modlarını tek dosyada yedekle veya geri yükle</span>
          </div>
          <div style="display:flex;gap:8px;">
            <button class="action-btn" onclick="send('export_profile_backup')">Yedekle</button>
            <button class="action-btn" onclick="send('import_profile_backup')">Geri Yükle</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info">
            <b>Aether Sync — Şifreli Profil Senkronizasyon Klasörü (AES-256-GCM)</b>
            <span>OneDrive, Google Drive veya yerel paylaşımlı klasör üzerinden yer imleri, ayarlar, çalışma alanları ve sekme anlık görüntülerini şifreli olarak eşitle</span>
            <div id="syncFolderLabel" style="font-size:11.5px;color:var(--accBright);margin-top:4px;word-break:break-all;">Klasör seçilmedi</div>
            <div id="syncLastLabel" style="font-size:11px;color:var(--muted);margin-top:2px;"></div>
          </div>
          <div style="display:flex;gap:6px;flex-wrap:wrap;justify-content:flex-end;">
            <button class="action-btn" onclick="send('pick_sync_folder')">&#xE838; Klasör Seç</button>
            <button class="action-btn primary" onclick="send('run_folder_sync')">⇅ Şimdi Eşitle</button>
            <button class="action-btn" onclick="send('export_folder_sync')" title="Mevcut profili şifreleyip klasöre gönder">↑ Gönder</button>
            <button class="action-btn" onclick="send('import_folder_sync')" title="Klasördeki şifreli profilden birleştir">↓ Al</button>
          </div>
        </div>
        <div class="row">
          <div class="row-info">
            <b>Senkronizasyon Parolası &amp; Açılış/Kapanış Otomatik Eşitleme</b>
            <span>İsteğe bağlı özel AES-256 şifreleme parolası belirle ve tarayıcı açılış/kapanışında otomatik eşitle</span>
          </div>
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;justify-content:flex-end;">
            <input type="password" id="syncPassInput" placeholder="İsteğe bağlı parola..." style="width:170px;"/>
            <button class="action-btn" onclick="saveSyncPassphrase()">Parolayı Kaydet</button>
            <label class="switch" title="Açılış ve kapanışta otomatik şifreli senkronizasyon">
              <input type="checkbox" id="chkAutoFolderSync" onchange="send('set_field',{key:'autoSyncOnStartStop',value:this.checked})"/>
              <span class="slider"></span>
            </label>
          </div>
        </div>
        <div class="row">
          <div class="row-info">
            <b>Chrome / Edge / Brave Yer İmlerini İçe Aktar</b>
            <span>Bilgisayarındaki Chrome, Edge ve Brave profillerindeki yer imlerini tek tıkla Aether'e aktarır</span>
          </div>
          <button class="action-btn primary" onclick="send('import_chromium_bookmarks')">Yer İmlerini İçe Aktar</button>
        </div>
      </div>

      <div class="card">
        <h3>Küçük Yamalar &amp; Hotfix Günlüğü (Patch Takibi)</h3>
        <div style="color:var(--muted);font-size:12px;margin-bottom:10px;">Slayt açmadan sessizce uygulanan tüm ufak düzeltme, tema ve performans yamaları burada kayıt altına alınır.</div>
        <div id="patchLogBox"></div>
      </div>

      <div class="card">
        <h3>Sıradaki Planlanan Güncellemeler (Yol Haritası)</h3>
        <ul id="roadmapList" style="margin:6px 0 0 18px;padding:0;color:var(--muted);font-size:13px;line-height:1.75;"></ul>
      </div>

      <div id="changelogTimeline"></div>
    </section>
  </main>

  <div id="toast" class="toast">✓ Kaydedildi</div>

<script>
  const THEMES = {{themesJson}};
  const SWATCHES = {{swatchesJson}};
  const ENGINES = {{enginesJson}};
  const STATE = {{stateJson}};

  function send(action, extra = {}) {
    try { window.chrome.webview.postMessage(JSON.stringify({ type: 'settings_action', action, ...extra })); } catch(e) {}
    showToast('✓ Ayar uygulandı');
  }

  let toastTimer = null;
  function showToast(msg) {
    const el = document.getElementById('toast');
    el.textContent = msg;
    el.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.remove('show'), 1800);
  }

  function showTab(id, btn) {
    document.querySelectorAll('.section').forEach(s => s.classList.remove('active'));
    document.querySelectorAll('.nav-btn, .sidebar-about').forEach(b => b.classList.remove('active'));
    const sec = document.getElementById('sec-' + id);
    if (sec) sec.classList.add('active');
    if (btn) btn.classList.add('active');
  }

  function applyLocalCss() {
    const t = THEMES.find(x => x.Name === STATE.theme) || THEMES[0];
    const acc1 = STATE.customAccent || t.Accent1;
    const accBright = STATE.customAccent || t.AccentBright;
    const r = document.documentElement.style;
    r.setProperty('--acc1', acc1);
    r.setProperty('--acc2', t.Accent2);
    r.setProperty('--accBright', accBright);
    r.setProperty('--font', `"${STATE.fontFamily}", "Segoe UI Variable", "Segoe UI", "Segoe Fluent Icons", "Segoe MDL2 Assets", system-ui, sans-serif`);
  }

  function toggleBool(key, el) {
    STATE[key] = !STATE[key];
    el.classList.toggle('on', STATE[key]);
    send('set_field', { key, value: STATE[key] });
  }

  function buildSeg(containerId, options, key) {
    const box = document.getElementById(containerId);
    box.innerHTML = '';
    options.forEach(([val, label]) => {
      const b = document.createElement('button');
      b.className = 'seg-btn' + (String(STATE[key]) === String(val) ? ' active' : '');
      b.textContent = label;
      b.onclick = () => {
        STATE[key] = val;
        buildSeg(containerId, options, key);
        applyLocalCss();
        send('set_field', { key, value: val });
      };
      box.appendChild(b);
    });
  }

  function renderThemes() {
    const grid = document.getElementById('themeGrid');
    grid.innerHTML = '';
    THEMES.forEach(t => {
      const c = document.createElement('div');
      c.className = 'theme-card' + (STATE.theme === t.Name ? ' active' : '');
      c.style.background = t.Surface;
      c.innerHTML = `
        <div class="mini-win" style="background:${t.Bg}">
          <div class="mini-top" style="background:${t.Bg}">
            <span class="mini-dot" style="background:${t.Accent1}"></span>
            <span class="mini-dot" style="background:${t.Accent2}"></span>
            <span class="mini-dot" style="background:${t.Highlight}"></span>
          </div>
          <div class="mini-bar" style="background:${t.Surface}">
            <div class="mini-pill" style="background:${t.Card};border:1px solid ${t.AccentBright}"></div>
          </div>
        </div>
        <div class="theme-name">${t.Name}</div>`;
      c.onclick = () => {
        STATE.theme = t.Name;
        renderThemes();
        applyLocalCss();
        send('set_field', { key: 'theme', value: t.Name });
      };
      grid.appendChild(c);
    });
  }

  function renderSwatches() {
    const row = document.getElementById('swatchRow');
    row.innerHTML = '';
    SWATCHES.forEach(sw => {
      const d = document.createElement('div');
      d.className = 'swatch' + (STATE.customAccent === sw.hex ? ' active' : '');
      d.title = sw.name;
      d.style.background = sw.hex || 'linear-gradient(135deg,#737ADE,#A855F7)';
      d.textContent = sw.hex ? '' : '↺';
      d.onclick = () => {
        STATE.customAccent = sw.hex;
        renderSwatches();
        applyLocalCss();
        send('set_field', { key: 'customAccent', value: sw.hex });
      };
      row.appendChild(d);
    });
    const pickerWrap = document.createElement('label');
    pickerWrap.style.cssText = 'display:inline-flex;align-items:center;gap:8px;padding:6px 12px;border-radius:999px;background:var(--card);border:1px solid var(--border);cursor:pointer;font-size:12px;font-weight:600;';
    pickerWrap.innerHTML = `\uE790 Özel Renk <input type="color" value="${STATE.customAccent || '#737ADE'}" style="width:24px;height:24px;border:none;background:none;cursor:pointer;"/>`;
    const inp = pickerWrap.querySelector('input');
    inp.oninput = () => {
      STATE.customAccent = inp.value;
      applyLocalCss();
      send('set_field', { key: 'customAccent', value: inp.value });
    };
    row.appendChild(pickerWrap);
  }

  function renderWhitelist() {
    const box = document.getElementById('whitelistBox');
    box.innerHTML = '';
    if (!STATE.disabledShieldDomains || !STATE.disabledShieldDomains.length) {
      box.innerHTML = '<span style="color:var(--muted);font-size:12.5px;">Şu anda istisna listesinde site yok — tüm sitelerde uBlock Origin aktif.</span>';
      return;
    }
    STATE.disabledShieldDomains.forEach(host => {
      const ch = document.createElement('span');
      ch.className = 'chip';
      ch.innerHTML = `<span>${host}</span><button title="Kalkanı tekrar aç">✕</button>`;
      ch.querySelector('button').onclick = () => {
        STATE.disabledShieldDomains = STATE.disabledShieldDomains.filter(h => h !== host);
        renderWhitelist();
        send('remove_shield_whitelist', { value: host });
      };
      box.appendChild(ch);
    });
  }

  // Hydrate initial UI
  document.getElementById('statAds').textContent = Number(STATE.totalAdsBlocked || 0).toLocaleString('tr-TR');
  document.getElementById('statRules').textContent = Number(STATE.ublockRuleCount || 0).toLocaleString('tr-TR');
  document.getElementById('wallpaperInput').value = STATE.newTabWallpaperUrl || '';
  document.getElementById('videoBgInput').value = STATE.newTabVideoUrl || '';
  document.getElementById('brandTitleInput').value = STATE.customBrandTitle || 'AETHER';
  document.getElementById('homeUrlInput').value = STATE.homeUrl || 'https://www.google.com';
  document.getElementById('subLangsInput').value = STATE.subtitleLangs || 'tr,en';
  function renderDownloadDirs(d) {
    document.getElementById('dlDirLbl').textContent = d.downloadsDir || '';
    document.getElementById('dlDirVideosLbl').textContent = d.dirVideos || '';
    document.getElementById('dlDirMusicLbl').textContent = d.dirMusic || '';
    document.getElementById('dlDirManhwaLbl').textContent = d.dirManhwa || '';
    document.getElementById('dlDirEbooksLbl').textContent = d.dirEbooks || '';
  }
  window.updateDownloadDirs = renderDownloadDirs;
  renderDownloadDirs(STATE);

  const boolMap = [
    ['tgVertical', 'verticalTabs'], ['tgBookmarks', 'showBookmarksBar'], ['tgSidebar', 'showSidebarRail'],
    ['tgAutoSched', 'autoThemeSchedule'], ['tgAccentBorder', 'accentWindowBorder'], ['tgAutoCollapse', 'autoCollapseVerticalTabs'],
    ['tgShowHome', 'showHomeBtn'], ['tgShowShields', 'showShieldsBtn'], ['tgShowMediaCtrl', 'showMediaCtrlBtn'],
    ['tgShowVol', 'showVolumeBtn'], ['tgShowMediaPanel', 'showMediaPanelBtn'],
    ['tgClock', 'newTabShowClock'], ['tgStats', 'newTabShowStats'],
    ['tgPomo', 'newTabShowPomodoro'], ['tgTodo', 'newTabShowTodo'], ['tgQuote', 'newTabShowQuote'],
    ['tgAdBlock', 'shieldsAdBlock'], ['tgPopups', 'shieldsPopups'], ['tgAggPopups', 'shieldsAggressivePopups'], ['tgHttps', 'shieldsHttpsOnly'],
    ['tgCookieBanner', 'cookieBannerBlocker'], ['tgSponsorBlock', 'sponsorBlockEnabled'], ['tgStripTrack', 'stripTrackingParams'],
    ['tgAntiFp', 'antiFingerprint'], ['tgPhishing', 'shieldsPhishingGuard'], ['tgWebRtc', 'blockWebRtcLeak'],
    ['tgGpc', 'sendGpcAndDnt'], ['tgReferer', 'strictRefererPrivacy'], ['tgBeacon', 'blockBeaconAndPings'], ['tgClearExit', 'clearDataOnExit'],
    ['tgOfferSavePwd', 'offerSavePasswords'], ['tgAutoplay', 'blockAutoplay'], ['tgForceDark', 'forceDarkModeGlobal'], ['tgForceDarkApp', 'forceDarkModeGlobal'],
    ['tgSubs', 'autoDownloadSubtitles'], ['tgIdmBadge', 'showIdmVideoBadge'], ['tgCbz', 'manhwaPackCbz'], ['tgDelRaw', 'manhwaDeleteRaw'], ['tgAskDl', 'askDownloadLocation'], ['tgAetherPlayer', 'openDownloadsInAetherPlayer'],
    ['tgSleepStartup', 'sleepOnStartup'], ['tgSleepAudio', 'sleepProtectAudioTabs'],
    ['tgSleepPinned', 'sleepProtectPinnedTabs'], ['tgSleepWs', 'sleepProtectActiveWorkspace'],
    ['tgSleepFade', 'sleepFadeVisual'],
    ['tgEcoMode', 'ecoMode'], ['tgAutoSuspend', 'autoSuspendBackgroundTabs'], ['tgSuspendMin', 'suspendOnMinimize'], ['tgAutoGameMode', 'autoGameModeEnabled'],
    ['tgBackFwd', 'showBackForwardBtns'], ['tgReload', 'showReloadBtn'],
    ['tgTransBtn', 'showTranslateBtn'], ['tgStarBtn', 'showStarBtn'], ['tgWsBtn', 'showWorkspaceBtn'],
    ['tgHoverPrev', 'showTabHoverPreview'], ['tgAutoHideTop', 'autoHideTopChrome'], ['tgMouseGestures', 'mouseGesturesEnabled'],
    ['tgSlimSb', 'customSlimScrollbar'], ['tgSelBar', 'selectionMiniToolbar'],
    ['tgAutoPip', 'autoPipOnTabSwitch'], ['tgHoverZoom', 'hoverZoomEnabled'],
    ['tgClkSec', 'newTabClockSeconds'], ['tgClkDate', 'newTabShowDate'], ['tgTileFav', 'newTabUseFavicons'], ['tgParallax', 'newTabParallax'],
  ];
  boolMap.forEach(([id, k]) => { const el = document.getElementById(id); if (el) el.classList.toggle('on', !!STATE[k]); });

  const selDoh = document.getElementById('selDoh');
  if (selDoh) selDoh.value = STATE.dnsOverHttpsProvider || 'system';
  const selTrackPrev = document.getElementById('selTrackPrev');
  if (selTrackPrev) selTrackPrev.value = STATE.trackingPreventionLevel || 'balanced';
  const pBadge = document.getElementById('privacyScoreBadge');
  if (pBadge) {
    pBadge.textContent = `${STATE.privacyScore || 0}/100 • ${STATE.privacyGrade || 'A'}`;
    if (STATE.privacyColor) { pBadge.style.color = STATE.privacyColor; pBadge.style.borderColor = STATE.privacyColor; }
  }
  const pSub = document.getElementById('privacyScoreSub');
  if (pSub) {
    pSub.textContent = `${(STATE.ublockRuleCount || 0).toLocaleString()} aktif kural • ${(STATE.threatDomainsCount || 0).toLocaleString()} oltalama/zararlı alan adı koruması`;
  }

  function updateLockPinUi() {
    const st = document.getElementById('lockPinStatus');
    const clr = document.getElementById('clearLockPinBtn');
    if (st) st.textContent = STATE.hasLockPin
      ? '✓ PIN ayarlı — Ctrl+Shift+L ile tarayıcıyı tam ekran kilitleyebilirsin.'
      : '○ Henüz PIN belirlenmedi — Aşağıdan yeni bir şifre belirle veya Ctrl+Shift+L kullan.';
    if (clr) clr.style.display = STATE.hasLockPin ? '' : 'none';
    const setVal = (id, v) => { const el = document.getElementById(id); if (el && v !== undefined && v !== null) el.value = v; };
    setVal('lockAlertEmail', STATE.lockAlertEmail || '');
    setVal('lockAlertWebhook', STATE.lockAlertWebhookUrl || '');
    setVal('lockAlertSmtpHost', STATE.lockAlertSmtpHost || 'smtp.gmail.com');
    setVal('lockAlertSmtpPort', STATE.lockAlertSmtpPort || 587);
    setVal('lockAlertSmtpUser', STATE.lockAlertSmtpUser || '');
    const pEl = document.getElementById('lockAlertSmtpPass');
    if (pEl && STATE.hasLockSmtpPass) pEl.placeholder = '•••••••• (kayıtlı — değiştirmek için yaz)';
  }
  function saveLockAlertConfig() {
    const g = id => (document.getElementById(id)?.value || '').trim();
    send('save_lock_alert', {
      email: g('lockAlertEmail'),
      webhookUrl: g('lockAlertWebhook'),
      smtpHost: g('lockAlertSmtpHost') || 'smtp.gmail.com',
      smtpPort: parseInt(g('lockAlertSmtpPort') || '587', 10) || 587,
      smtpUser: g('lockAlertSmtpUser'),
      smtpPass: g('lockAlertSmtpPass')
    });
  }
  function saveLockPin() {
    const inp = document.getElementById('lockPinInput');
    const val = (inp ? inp.value : '').trim();
    if (val.length < 4) { alert('PIN/şifre en az 4 karakter olmalıdır.'); return; }
    send('set_lock_pin', { value: val });
    if (inp) inp.value = '';
    STATE.hasLockPin = true;
    updateLockPinUi();
  }
  function clearLockPin() {
    if (!confirm('Tarayıcı kilidi PIN şifresi kaldırılsın mı?')) return;
    send('clear_lock_pin');
    STATE.hasLockPin = false;
    updateLockPinUi();
  }
  updateLockPinUi();

  const customMinEl = document.getElementById('customSleepMinInput');
  if (customMinEl) customMinEl.value = STATE.autoSleepMinutes || 0;

  function applyCustomSleepMin() {
    const v = Math.max(0, Math.min(240, parseInt(document.getElementById('customSleepMinInput').value || '0', 10)));
    STATE.autoSleepMinutes = v;
    send('set_field', { key: 'autoSleepMinutes', value: v });
  }

  function renderNeverSleep() {
    const box = document.getElementById('neverSleepBox');
    if (!box) return;
    box.innerHTML = '';
    const list = STATE.neverSleepDomains || [];
    if (!list.length) {
      box.innerHTML = '<span style="color:var(--muted);font-size:12px;">Henüz korumalı site yok.</span>';
      return;
    }
    list.forEach(dom => {
      const p = document.createElement('span');
      p.style.cssText = 'display:inline-flex;align-items:center;gap:6px;background:var(--bg);border:1px solid var(--border);border-radius:16px;padding:4px 10px;font-size:12px;color:var(--text);';
      p.innerHTML = `\uE774 ${dom} <button style="background:none;border:none;color:#f87171;cursor:pointer;font-weight:700;padding:0 2px;">✕</button>`;
      p.querySelector('button').onclick = () => {
        STATE.neverSleepDomains = STATE.neverSleepDomains.filter(x => x !== dom);
        send('remove_never_sleep_domain', { value: dom });
        renderNeverSleep();
      };
      box.appendChild(p);
    });
  }

  function addNeverSleep() {
    const inp = document.getElementById('neverSleepInput');
    const val = (inp.value || '').trim();
    if (!val) return;
    send('add_never_sleep_domain', { value: val });
    inp.value = '';
  }

  function renderSleepPresets() {
    const host = document.getElementById('sleepPresetSeg');
    if (!host) return;
    host.innerHTML = '';
    [['off', 'Kapalı'], ['balanced', '\uE9D9 Dengeli'], ['aggressive', '\uE945 Agresif'], ['ultra', '\uEC4A Ultra']].forEach(([val, lbl]) => {
      const b = document.createElement('button');
      b.className = 'seg-btn' + (STATE.sleepMemoryPreset === val ? ' active' : '');
      b.textContent = lbl;
      b.onclick = () => send('apply_sleep_preset', { value: val });
      host.appendChild(b);
    });
  }

  renderSleepPresets();
  renderNeverSleep();

  // ── Native Page Theme & Gradient Studio ──
  function hexToRgbaJs(hex, alpha) {
    const h = (hex || '').replace('#', '').trim();
    if (h.length !== 6) return `rgba(24,26,34,${alpha})`;
    const r = parseInt(h.slice(0,2), 16), g = parseInt(h.slice(2,4), 16), b = parseInt(h.slice(4,6), 16);
    return `rgba(${r},${g},${b},${alpha})`;
  }
  function updateNativeThemeLive() {
    const mode = STATE.nativePageBgMode || 'theme';
    const c1 = document.getElementById('npColor1')?.value || STATE.nativePageBgColor1 || '#0E1014';
    const c2 = document.getElementById('npColor2')?.value || STATE.nativePageBgColor2 || '#1B1530';
    const c3 = document.getElementById('npColor3')?.value || STATE.nativePageBgColor3 || '#0D2233';
    const ang = parseInt(document.getElementById('npAngle')?.value || STATE.nativePageGradientAngle || 135, 10);
    const op = parseInt(document.getElementById('npOpacity')?.value || STATE.nativePageCardOpacity || 88, 10);
    const surf = document.getElementById('npSurf')?.value || STATE.nativePageSurfaceColor || '#15181E';
    const angLbl = document.getElementById('npAngleLbl'); if (angLbl) angLbl.textContent = ang + '°';
    const opLbl = document.getElementById('npOpLbl'); if (opLbl) opLbl.textContent = op + '%';
    let bg = 'var(--bg)';
    if (mode === 'solid') bg = c1;
    else if (mode === 'linear') bg = `linear-gradient(${ang}deg, ${c1} 0%, ${c2} 52%, ${c3} 100%)`;
    else if (mode === 'radial') bg = `radial-gradient(circle at 22% 18%, ${c2} 0%, ${c1} 58%, ${c3} 100%)`;
    else if (mode === 'mesh') bg = `radial-gradient(circle at 14% 16%, ${c2}cc 0%, transparent 48%), radial-gradient(circle at 86% 20%, ${c3}b8 0%, transparent 50%), radial-gradient(circle at 50% 88%, ${c2}99 0%, transparent 55%), ${c1}`;
    document.documentElement.style.setProperty('--native-bg', bg);
    if (mode !== 'theme' || STATE.nativePageSurfaceColor) {
      document.documentElement.style.setProperty('--surface', hexToRgbaJs(surf, op / 100));
    }
  }
  function commitNativeTheme(key, value) {
    STATE[key] = value;
    send('set_field', { key, value });
    updateNativeThemeLive();
  }
  function resetNativeThemeColors() {
    STATE.nativePageBgMode = 'theme';
    STATE.nativePageSurfaceColor = '';
    STATE.nativePageCardOpacity = 88;
    send('set_field', { key: 'nativePageBgMode', value: 'theme' });
    send('set_field', { key: 'nativePageSurfaceColor', value: '' });
    send('set_field', { key: 'nativePageCardOpacity', value: 88 });
    initNativeThemeControls();

  // ── Update & Component Center Status Renderer ──
  function renderUpdateCenterComponents() {
    const fSt = document.getElementById('ucFolioStatus');
    const fBtn = document.getElementById('ucFolioBtn');
    if (fSt) fSt.textContent = STATE.folioEnabled ? '✓ Aktif (Kenar çubuğunda görünür)' : '○ Devre dışı';
    if (fBtn) fBtn.textContent = STATE.folioEnabled ? 'Devre Dışı Bırak' : '✓ Aktifleştir';

    const pSt = document.getElementById('ucPulseStatus');
    const pBtn = document.getElementById('ucPulseBtn');
    if (pSt) pSt.textContent = STATE.pulseVersion ? `✓ Kurulu (v${STATE.pulseVersion})` : '○ Kurulu değil — tek tıkla kurabilirsin';
    if (pBtn) pBtn.textContent = STATE.pulseVersion ? '↻ Güncelle' : '↓ Kur';

    const ySt = document.getElementById('ucYtDlpStatus');
    const yBtn = document.getElementById('ucYtDlpBtn');
    if (ySt) ySt.textContent = STATE.hasYtDlp ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (yBtn) yBtn.textContent = STATE.hasYtDlp ? '↻ Güncelle' : '↓ Kur';

    const ffSt = document.getElementById('ucFfmpegStatus');
    const ffBtn = document.getElementById('ucFfmpegBtn');
    if (ffSt) ffSt.textContent = STATE.hasFfmpeg ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (ffBtn) ffBtn.textContent = STATE.hasFfmpeg ? '↻ Güncelle' : '↓ Kur';

    const dnSt = document.getElementById('ucDotNetStatus');
    const dnBtn = document.getElementById('ucDotNetBtn');
    if (dnSt) dnSt.textContent = STATE.hasDotNet9 ? '✓ Sistemde kurulu' : '! Eksik — kurulum önerilir';
    if (dnBtn) dnBtn.style.display = STATE.hasDotNet9 ? 'none' : '';
  }
  renderUpdateCenterComponents();
    updateNativeThemeLive();
  }
  function initNativeThemeControls() {
    const modeHost = document.getElementById('nativeBgModeSeg');
    if (modeHost) {
      modeHost.innerHTML = '';
      [['theme', 'Tema Varsayılanı'], ['solid', 'Düz Renk'], ['linear', 'Doğrusal Gradient'], ['radial', 'Radyal'], ['mesh', 'Aurora Mesh']].forEach(([val, lbl]) => {
        const b = document.createElement('button');
        b.className = 'seg-btn' + ((STATE.nativePageBgMode || 'theme') === val ? ' active' : '');
        b.textContent = lbl;
        b.onclick = () => { STATE.nativePageBgMode = val; send('set_field', { key: 'nativePageBgMode', value: val }); initNativeThemeControls(); updateNativeThemeLive(); };
        modeHost.appendChild(b);
      });
    }
    const setV = (id, v) => { const el = document.getElementById(id); if (el && v) el.value = v; };
    setV('npColor1', STATE.nativePageBgColor1 || '#0E1014');
    setV('npColor2', STATE.nativePageBgColor2 || '#1B1530');
    setV('npColor3', STATE.nativePageBgColor3 || '#0D2233');
    setV('npSurf', STATE.nativePageSurfaceColor || '#15181E');
    setV('npAngle', String(STATE.nativePageGradientAngle ?? 135));
    setV('npOpacity', String(STATE.nativePageCardOpacity ?? 88));
    const angLbl = document.getElementById('npAngleLbl'); if (angLbl) angLbl.textContent = (STATE.nativePageGradientAngle ?? 135) + '°';
    const opLbl = document.getElementById('npOpLbl'); if (opLbl) opLbl.textContent = (STATE.nativePageCardOpacity ?? 88) + '%';

    const presetHost = document.getElementById('nativeGradientPresets');
    if (presetHost) {
      presetHost.innerHTML = '';
      [
        { name: 'Midnight Violet', mode: 'linear', c1: '#0b0916', c2: '#1f1238', c3: '#0e1b33', ang: 135, surf: '#151226' },
        { name: 'Deep Ocean', mode: 'mesh', c1: '#07111a', c2: '#0f2d46', c3: '#113a42', ang: 145, surf: '#0c1c2a' },
        { name: 'Sunset Ember', mode: 'linear', c1: '#140c14', c2: '#2d1424', c3: '#3b1d14', ang: 130, surf: '#1c121a' },
        { name: 'Emerald Mist', mode: 'radial', c1: '#081211', c2: '#0f332c', c3: '#0a1f2e', ang: 120, surf: '#0d1d1c' },
        { name: 'Obsidian Rose', mode: 'mesh', c1: '#0f0b12', c2: '#33142c', c3: '#1b1433', ang: 135, surf: '#18111f' },
        { name: 'Cyber Aurora', mode: 'mesh', c1: '#070a12', c2: '#25154a', c3: '#0b3545', ang: 150, surf: '#101524' },
      ].forEach(p => {
        const b = document.createElement('button');
        b.className = 'seg-btn';
        b.style.background = `linear-gradient(${p.ang}deg, ${p.c1}, ${p.c2}, ${p.c3})`;
        b.textContent = p.name;
        b.onclick = () => {
          STATE.nativePageBgMode = p.mode;
          STATE.nativePageBgColor1 = p.c1;
          STATE.nativePageBgColor2 = p.c2;
          STATE.nativePageBgColor3 = p.c3;
          STATE.nativePageGradientAngle = p.ang;
          STATE.nativePageSurfaceColor = p.surf;
          send('set_field', { key: 'nativePageBgMode', value: p.mode });
          send('set_field', { key: 'nativePageBgColor1', value: p.c1 });
          send('set_field', { key: 'nativePageBgColor2', value: p.c2 });
          send('set_field', { key: 'nativePageBgColor3', value: p.c3 });
          send('set_field', { key: 'nativePageGradientAngle', value: p.ang });
          send('set_field', { key: 'nativePageSurfaceColor', value: p.surf });
          initNativeThemeControls();

  // ── Update & Component Center Status Renderer ──
  function renderUpdateCenterComponents() {
    const fSt = document.getElementById('ucFolioStatus');
    const fBtn = document.getElementById('ucFolioBtn');
    if (fSt) fSt.textContent = STATE.folioEnabled ? '✓ Aktif (Kenar çubuğunda görünür)' : '○ Devre dışı';
    if (fBtn) fBtn.textContent = STATE.folioEnabled ? 'Devre Dışı Bırak' : '✓ Aktifleştir';

    const pSt = document.getElementById('ucPulseStatus');
    const pBtn = document.getElementById('ucPulseBtn');
    if (pSt) pSt.textContent = STATE.pulseVersion ? `✓ Kurulu (v${STATE.pulseVersion})` : '○ Kurulu değil — tek tıkla kurabilirsin';
    if (pBtn) pBtn.textContent = STATE.pulseVersion ? '↻ Güncelle' : '↓ Kur';

    const ySt = document.getElementById('ucYtDlpStatus');
    const yBtn = document.getElementById('ucYtDlpBtn');
    if (ySt) ySt.textContent = STATE.hasYtDlp ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (yBtn) yBtn.textContent = STATE.hasYtDlp ? '↻ Güncelle' : '↓ Kur';

    const ffSt = document.getElementById('ucFfmpegStatus');
    const ffBtn = document.getElementById('ucFfmpegBtn');
    if (ffSt) ffSt.textContent = STATE.hasFfmpeg ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (ffBtn) ffBtn.textContent = STATE.hasFfmpeg ? '↻ Güncelle' : '↓ Kur';

    const dnSt = document.getElementById('ucDotNetStatus');
    const dnBtn = document.getElementById('ucDotNetBtn');
    if (dnSt) dnSt.textContent = STATE.hasDotNet9 ? '✓ Sistemde kurulu' : '! Eksik — kurulum önerilir';
    if (dnBtn) dnBtn.style.display = STATE.hasDotNet9 ? 'none' : '';
  }
  renderUpdateCenterComponents();
          updateNativeThemeLive();
        };
        presetHost.appendChild(b);
      });
    }
  }
  initNativeThemeControls();

  // ── Update & Component Center Status Renderer ──
  function renderUpdateCenterComponents() {
    const fSt = document.getElementById('ucFolioStatus');
    const fBtn = document.getElementById('ucFolioBtn');
    if (fSt) fSt.textContent = STATE.folioEnabled ? '✓ Aktif (Kenar çubuğunda görünür)' : '○ Devre dışı';
    if (fBtn) fBtn.textContent = STATE.folioEnabled ? 'Devre Dışı Bırak' : '✓ Aktifleştir';

    const pSt = document.getElementById('ucPulseStatus');
    const pBtn = document.getElementById('ucPulseBtn');
    if (pSt) pSt.textContent = STATE.pulseVersion ? `✓ Kurulu (v${STATE.pulseVersion})` : '○ Kurulu değil — tek tıkla kurabilirsin';
    if (pBtn) pBtn.textContent = STATE.pulseVersion ? '↻ Güncelle' : '↓ Kur';

    const ySt = document.getElementById('ucYtDlpStatus');
    const yBtn = document.getElementById('ucYtDlpBtn');
    if (ySt) ySt.textContent = STATE.hasYtDlp ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (yBtn) yBtn.textContent = STATE.hasYtDlp ? '↻ Güncelle' : '↓ Kur';

    const ffSt = document.getElementById('ucFfmpegStatus');
    const ffBtn = document.getElementById('ucFfmpegBtn');
    if (ffSt) ffSt.textContent = STATE.hasFfmpeg ? '✓ Kurulu (%LocalAppData%\\AetherV2\\tools)' : '○ Kurulu değil';
    if (ffBtn) ffBtn.textContent = STATE.hasFfmpeg ? '↻ Güncelle' : '↓ Kur';

    const dnSt = document.getElementById('ucDotNetStatus');
    const dnBtn = document.getElementById('ucDotNetBtn');
    if (dnSt) dnSt.textContent = STATE.hasDotNet9 ? '✓ Sistemde kurulu' : '! Eksik — kurulum önerilir';
    if (dnBtn) dnBtn.style.display = STATE.hasDotNet9 ? 'none' : '';
  }
  renderUpdateCenterComponents();

  const crBox = document.getElementById('customRulesBox');
  if (crBox) crBox.value = STATE.customShieldRules || '';
  const flSub = document.getElementById('filterTotalSub');
  if (flSub) flSub.textContent = `Toplam ${(STATE.ublockRuleCount || 0).toLocaleString('tr-TR')} aktif kural • Resmi listeleri indir ve yenile`;
  const flBox = document.getElementById('filterListsBox');
  if (flBox && Array.isArray(STATE.filterLists)) {
    flBox.innerHTML = '';
    STATE.filterLists.forEach(fl => {
      const row = document.createElement('div');
      row.className = 'row';
      row.innerHTML = `<div class="row-info"><b>${fl.name}</b><span>${(fl.rules || 0).toLocaleString('tr-TR')} kural • Son güncelleme: ${fl.updated} • ${fl.status}</span></div><div class="toggle ${fl.enabled ? 'on' : ''}"></div>`;
      row.querySelector('.toggle').onclick = () => send('toggle_filter_list', { value: fl.id });
      flBox.appendChild(row);
    });
  }

  // Render Changelog & Planned Roadmap
  const curVerEl = document.getElementById('curVerTitle');
  if (curVerEl) curVerEl.textContent = `Mevcut Sürüm: Aether v${STATE.currentReleaseId || '{{GitHubUpdateService.GetInstalledAppVersion()}}'}`;
  const patchBox = document.getElementById('patchLogBox');
  if (patchBox && Array.isArray(STATE.patchHistory)) {
    patchBox.innerHTML = STATE.patchHistory.map(p => `
      <div class="row" style="align-items:flex-start;">
        <div class="row-info">
          <div style="display:flex;align-items:center;gap:8px;margin-bottom:3px;">
            <span style="background:var(--bg);border:1px solid var(--border);color:var(--accBright);font-family:Consolas,monospace;font-size:11px;font-weight:700;padding:2px 8px;border-radius:6px;">v${p.version}</span>
            <span style="background:var(--card);color:var(--text);font-size:10.5px;padding:2px 8px;border-radius:999px;">${p.category}</span>
            <span style="color:var(--muted);font-size:11px;">${p.date}</span>
          </div>
          <span style="color:var(--text);font-size:12.5px;">${p.summary}</span>
        </div>
      </div>
    `).join('');
  }
  const rmList = document.getElementById('roadmapList');
  if (rmList && Array.isArray(STATE.plannedRoadmap)) {
    rmList.innerHTML = STATE.plannedRoadmap.map(item => `<li>${item}</li>`).join('');
  }
  const clBox = document.getElementById('changelogTimeline');
  if (clBox && Array.isArray(STATE.releaseHistory)) {
    clBox.innerHTML = STATE.releaseHistory.map(r => `
      <div class="card">
        <div style="display:flex;align-items:center;justify-content:space-between;margin-bottom:8px;">
          <div style="display:flex;align-items:center;gap:10px;">
            <span style="background:var(--acc1);color:#fff;font-weight:700;font-size:12px;padding:3px 10px;border-radius:999px;">v${r.version}</span>
            <b style="font-size:14.5px;">${r.title}</b>
          </div>
          <div style="display:flex;align-items:center;gap:10px;">
            <span style="font-size:11.5px;color:var(--muted);">${r.date} • ${r.tag}</span>
            <button class="action-btn" style="padding:4px 10px;font-size:11.5px;" onclick="send('open_whatsnew_version', { value: '${r.version}' })">3D Slaytı Aç</button>
          </div>
        </div>
        <ul style="margin:6px 0 0 18px;padding:0;color:var(--muted);font-size:13px;line-height:1.7;">
          ${(r.highlights || []).map(h => `<li>${h}</li>`).join('')}
        </ul>
      </div>
    `).join('');
  }

  renderThemes();
  renderSwatches();
  renderWhitelist();

  // 51-Scheme Full-Spectrum Color Theory & Gradient Catalog (every hue & harmony!)
  const SCHEME_CATALOG = [
    // Custom Signature Violet & Noir Collection
    { cat: 'gradients', name: 'Velvet Noir', sub: 'Özel • #0B0914 → #1E1136', bg: '#0B0914', surf: '#140E24', acc1: '#5E3B9E', acc2: '#8B6AD1', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #0B0914 0%, #1E1136 65%, #3B2369 100%)' },
    { cat: 'gradients', name: 'Cyber Glow', sub: 'Özel • #050505 → #7C3AED → #A855F7', bg: '#050505', surf: '#0F0D16', acc1: '#7C3AED', acc2: '#A855F7', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #050505 0%, #7C3AED 55%, #A855F7 100%)' },
    { cat: 'mesh', name: 'Cosmic Smoke', sub: 'Özel • #0F0C1D → #3B1E54 → #7E5CAD', bg: '#0F0C1D', surf: '#1B1330', acc1: '#7E5CAD', acc2: '#A584D4', ntStyle: 'fluid', preview: 'radial-gradient(at 20% 25%, #7E5CAD 0, transparent 58%), radial-gradient(at 80% 75%, #3B1E54 0, transparent 60%), #0F0C1D' },

    // 1. Linear & Radial Gradients (8 hues)
    { cat: 'gradients', name: 'Yakut Alevi (Doğrusal)', sub: 'Linear • Bordo → Yakut → Mercan', bg: '#130B0D', surf: '#1E1114', acc1: '#E11D48', acc2: '#FB7185', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #130B0D 0%, #9F1239 52%, #FB7185 100%)' },
    { cat: 'gradients', name: 'Gün Batımı (Doğrusal)', sub: 'Linear • Kehribar → Turuncu → Mercan', bg: '#120E10', surf: '#1C1518', acc1: '#F97316', acc2: '#E11D48', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #120E10 0%, #C2410C 52%, #E11D48 100%)' },
    { cat: 'gradients', name: 'Obsidyen Altın (Radyal)', sub: 'Radial • Oniks → Şampanya Altın', bg: '#100F0D', surf: '#191714', acc1: '#D4AF37', acc2: '#8B6D3B', ntStyle: 'aurora', preview: 'radial-gradient(circle at 70% 30%, #EAB308 0%, #713F12 48%, #100F0D 100%)' },
    { cat: 'gradients', name: 'Orman Sisi (Doğrusal)', sub: 'Linear • Çam → Zümrüt → Nane', bg: '#09120E', surf: '#101E17', acc1: '#10B981', acc2: '#34D399', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #09120E 0%, #065F46 52%, #34D399 100%)' },
    { cat: 'gradients', name: 'Derin Okyanus (Radyal)', sub: 'Radial • Gece Mavisi → Turkuaz', bg: '#081018', surf: '#0F1B26', acc1: '#0EA5E9', acc2: '#14B8A6', ntStyle: 'aurora', preview: 'radial-gradient(circle at 30% 30%, #14B8A6 0%, #0369A1 48%, #081018 100%)' },
    { cat: 'gradients', name: 'Kuzey Işığı (Doğrusal)', sub: 'Linear • İndigo → Camgöbeği', bg: '#0C101A', surf: '#131927', acc1: '#3B82F6', acc2: '#06B6D4', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #0C101A 0%, #1E3A8A 50%, #06B6D4 100%)' },
    { cat: 'gradients', name: 'Kraliyet Ametist (Radyal)', sub: 'Radial • Mor → Menekşe → Lavanta', bg: '#100C18', surf: '#191326', acc1: '#8B5CF6', acc2: '#C084FC', ntStyle: 'aurora', preview: 'radial-gradient(circle at 30% 25%, #A855F7 0%, #4C1D95 50%, #100C18 100%)' },
    { cat: 'gradients', name: 'Gül Kuvars (Doğrusal)', sub: 'Linear • Erik → Gül → Pembe', bg: '#140D13', surf: '#1F141D', acc1: '#EC4899', acc2: '#F472B6', ntStyle: 'aurora', preview: 'linear-gradient(135deg, #140D13 0%, #9D174D 52%, #F472B6 100%)' },

    // 2. Mesh Gradients (8 multi-point combinations)
    { cat: 'mesh', name: 'Aura Mesh', sub: 'Mesh • İndigo + Mor + Turkuaz', bg: '#0B0E18', surf: '#131828', acc1: '#6366F1', acc2: '#14B8A6', ntStyle: 'fluid', preview: 'radial-gradient(at 15% 20%, #6366F1 0, transparent 55%), radial-gradient(at 85% 25%, #A855F7 0, transparent 55%), radial-gradient(at 50% 90%, #14B8A6 0, transparent 60%), #0B0E18' },
    { cat: 'mesh', name: 'Neon Tokyo Mesh', sub: 'Mesh • Fuşya + Elektrik Mavi + Mor', bg: '#0E0A16', surf: '#181126', acc1: '#F43F5E', acc2: '#38BDF8', ntStyle: 'fluid', preview: 'radial-gradient(at 20% 20%, #F43F5E 0, transparent 55%), radial-gradient(at 80% 30%, #38BDF8 0, transparent 55%), radial-gradient(at 50% 85%, #8B5CF6 0, transparent 60%), #0E0A16' },
    { cat: 'mesh', name: 'Tropik Gün Batımı Mesh', sub: 'Mesh • Mercan + Altın + Gül', bg: '#140E0E', surf: '#201616', acc1: '#FB923C', acc2: '#F43F5E', ntStyle: 'fluid', preview: 'radial-gradient(at 20% 25%, #F97316 0, transparent 55%), radial-gradient(at 80% 30%, #E11D48 0, transparent 55%), radial-gradient(at 55% 85%, #EAB308 0, transparent 60%), #140E0E' },
    { cat: 'mesh', name: 'Zümrüt Lagün Mesh', sub: 'Mesh • Zümrüt + Camgöbeği + Lime', bg: '#081311', surf: '#10211E', acc1: '#10B981', acc2: '#06B6D4', ntStyle: 'fluid', preview: 'radial-gradient(at 20% 25%, #10B981 0, transparent 55%), radial-gradient(at 80% 25%, #06B6D4 0, transparent 55%), radial-gradient(at 50% 85%, #84CC16 0, transparent 60%), #081311' },
    { cat: 'mesh', name: 'Kuzey Buzul Mesh', sub: 'Mesh • Buzul + Gökyüzü + Adaçayı', bg: '#0E141B', surf: '#161F2A', acc1: '#38BDF8', acc2: '#34D399', ntStyle: 'mesh', preview: 'radial-gradient(at 20% 20%, #38BDF8 0, transparent 55%), radial-gradient(at 80% 75%, #34D399 0, transparent 55%), #0E141B' },
    { cat: 'mesh', name: 'Kadife Orkide Mesh', sub: 'Mesh • Orkide + Menekşe + Gül', bg: '#130D17', surf: '#1E1424', acc1: '#D946EF', acc2: '#8B5CF6', ntStyle: 'fluid', preview: 'radial-gradient(at 25% 20%, #D946EF 0, transparent 55%), radial-gradient(at 80% 75%, #6366F1 0, transparent 55%), #130D17' },
    { cat: 'mesh', name: 'Volkanik Kor Mesh', sub: 'Mesh • Kızıl + Terracotta + Kehribar', bg: '#140D0B', surf: '#211512', acc1: '#EF4444', acc2: '#F59E0B', ntStyle: 'fluid', preview: 'radial-gradient(at 20% 25%, #DC2626 0, transparent 55%), radial-gradient(at 80% 70%, #D97706 0, transparent 55%), #140D0B' },
    { cat: 'mesh', name: 'Bakır & Arduvaz Mesh', sub: 'Mesh • Bakır + Kum + Çelik Mavi', bg: '#101114', surf: '#191B20', acc1: '#C2855A', acc2: '#5B76A8', ntStyle: 'mesh', preview: 'radial-gradient(at 20% 25%, #C2855A 0, transparent 55%), radial-gradient(at 80% 75%, #5B76A8 0, transparent 55%), #101114' },

    // 3. Analogous Color Schemes (8 full-wheel adjacent triplets)
    { cat: 'analogous', name: 'Analog Kızıl & Altın', sub: 'Analog • Kırmızı → Turuncu → Altın', bg: '#140C0C', surf: '#201313', acc1: '#EF4444', acc2: '#F59E0B', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #DC2626 0 33%, #F97316 33% 66%, #FACC15 66% 100%)' },
    { cat: 'analogous', name: 'Analog Narenciye', sub: 'Analog • Kehribar → Sarı → Lime', bg: '#12120B', surf: '#1D1D12', acc1: '#EAB308', acc2: '#84CC16', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #F59E0B 0 33%, #EAB308 33% 66%, #84CC16 66% 100%)' },
    { cat: 'analogous', name: 'Analog Orman', sub: 'Analog • Lime → Zümrüt → Turkuaz', bg: '#0A1310', surf: '#11201B', acc1: '#10B981', acc2: '#14B8A6', ntStyle: 'waves', preview: 'linear-gradient(90deg, #22C55E 0 33%, #10B981 33% 66%, #14B8A6 66% 100%)' },
    { cat: 'analogous', name: 'Analog Okyanus', sub: 'Analog • Turkuaz → Camgöbeği → Gökyüzü', bg: '#091118', surf: '#101E2B', acc1: '#06B6D4', acc2: '#38BDF8', ntStyle: 'waves', preview: 'linear-gradient(90deg, #14B8A6 0 33%, #06B6D4 33% 66%, #38BDF8 66% 100%)' },
    { cat: 'analogous', name: 'Analog Derin Mavi', sub: 'Analog • Gökyüzü → Kobalt → İndigo', bg: '#0A0F1C', surf: '#121A2E', acc1: '#3B82F6', acc2: '#6366F1', ntStyle: 'waves', preview: 'linear-gradient(90deg, #38BDF8 0 33%, #3B82F6 33% 66%, #6366F1 66% 100%)' },
    { cat: 'analogous', name: 'Analog Lavanta', sub: 'Analog • İndigo → Menekşe → Orkide', bg: '#0F0D18', surf: '#181426', acc1: '#8B5CF6', acc2: '#D946EF', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #6366F1 0 33%, #8B5CF6 33% 66%, #D946EF 66% 100%)' },
    { cat: 'analogous', name: 'Analog Gül Bahçesi', sub: 'Analog • Orkide → Pembe → Mercan', bg: '#150C12', surf: '#22131D', acc1: '#EC4899', acc2: '#FB7185', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #D946EF 0 33%, #EC4899 33% 66%, #FB7185 66% 100%)' },
    { cat: 'analogous', name: 'Analog Toprak & Kum', sub: 'Analog • Espresso → Bakır → Kum', bg: '#12100E', surf: '#1D1916', acc1: '#B87A4B', acc2: '#D4B483', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #784B2A 0 33%, #B87A4B 33% 66%, #D4B483 66% 100%)' },

    // 4. Complementary / Opposite Color Schemes (8 distinct opposing pairs)
    { cat: 'complementary', name: 'Kobalt & Kehribar', sub: 'Zıt • Mavi ↔ Turuncu', bg: '#0D111A', surf: '#151C29', acc1: '#3B82F6', acc2: '#F59E0B', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #3B82F6 0 50%, #F59E0B 50% 100%)' },
    { cat: 'complementary', name: 'Zümrüt & Mercan', sub: 'Zıt • Yeşil ↔ Mercan', bg: '#0B1312', surf: '#12201E', acc1: '#10B981', acc2: '#FB7185', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #10B981 0 50%, #FB7185 50% 100%)' },
    { cat: 'complementary', name: 'Menekşe & Altın', sub: 'Zıt • Mor ↔ Sarı', bg: '#100D17', surf: '#1A1526', acc1: '#8B5CF6', acc2: '#EAB308', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #8B5CF6 0 50%, #EAB308 50% 100%)' },
    { cat: 'complementary', name: 'Camgöbeği & Terracotta', sub: 'Zıt • Cyan ↔ Bakır', bg: '#0C1216', surf: '#131D24', acc1: '#06B6D4', acc2: '#F97316', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #06B6D4 0 50%, #F97316 50% 100%)' },
    { cat: 'complementary', name: 'Yakut & Turkuaz', sub: 'Zıt • Kırmızı ↔ Teal', bg: '#120D10', surf: '#1D1519', acc1: '#E11D48', acc2: '#14B8A6', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #E11D48 0 50%, #14B8A6 50% 100%)' },
    { cat: 'complementary', name: 'İndigo & Lime', sub: 'Zıt • İndigo ↔ Lime Yeşil', bg: '#0D0E18', surf: '#161828', acc1: '#6366F1', acc2: '#84CC16', ntStyle: 'constellation', preview: 'linear-gradient(90deg, #6366F1 0 50%, #84CC16 50% 100%)' },
    { cat: 'complementary', name: 'Magenta & Nane', sub: 'Zıt • Pembe ↔ Nane Yeşili', bg: '#130D14', surf: '#1F1520', acc1: '#EC4899', acc2: '#34D399', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #EC4899 0 50%, #34D399 50% 100%)' },
    { cat: 'complementary', name: 'Gece Mavisi & Şeftali', sub: 'Zıt • Lacivert ↔ Şeftali', bg: '#0C1018', surf: '#141B28', acc1: '#60A5FA', acc2: '#FDBA74', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #2563EB 0 50%, #FDBA74 50% 100%)' },

    // 5. Triadic & Split-Complementary (8 rich 3-color harmonies)
    { cat: 'triadic', name: 'Üçlü Editöryel', sub: 'Triadic • Arduvaz + Kum + Adaçayı', bg: '#0F1115', surf: '#171A21', acc1: '#5B76A8', acc2: '#C2A67E', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #5B76A8 0 33%, #C2A67E 33% 66%, #6E9E84 66% 100%)' },
    { cat: 'triadic', name: 'Üçlü Siber', sub: 'Triadic • İndigo + Zümrüt + Kehribar', bg: '#0C0E16', surf: '#141826', acc1: '#6366F1', acc2: '#10B981', ntStyle: 'constellation', preview: 'linear-gradient(90deg, #6366F1 0 33%, #10B981 33% 66%, #F59E0B 66% 100%)' },
    { cat: 'triadic', name: 'Üçlü Neon Retro', sub: 'Triadic • Fuşya + Cyan + Sarı', bg: '#0F0B16', surf: '#181224', acc1: '#EC4899', acc2: '#06B6D4', ntStyle: 'grid3d', preview: 'linear-gradient(90deg, #EC4899 0 33%, #06B6D4 33% 66%, #FACC15 66% 100%)' },
    { cat: 'triadic', name: 'Üçlü Sonbahar', sub: 'Triadic • Bordo + Hardal + Petrol', bg: '#130F0E', surf: '#1E1816', acc1: '#BE123C', acc2: '#D97706', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #BE123C 0 33%, #D97706 33% 66%, #0F766E 66% 100%)' },
    { cat: 'triadic', name: 'Bölünmüş Gece', sub: 'Split • Kraliyet + Nane + Gül', bg: '#0D101A', surf: '#151A2A', acc1: '#4F46E5', acc2: '#34D399', ntStyle: 'stars', preview: 'linear-gradient(90deg, #4F46E5 0 33%, #34D399 33% 66%, #F472B6 66% 100%)' },
    { cat: 'triadic', name: 'Bölünmüş Mercan', sub: 'Split • Mercan + Turkuaz + Kobalt', bg: '#110E12', surf: '#1B161D', acc1: '#FB7185', acc2: '#2DD4BF', ntStyle: 'waves', preview: 'linear-gradient(90deg, #FB7185 0 33%, #2DD4BF 33% 66%, #3B82F6 66% 100%)' },
    { cat: 'triadic', name: 'Bölünmüş Zeytin', sub: 'Split • Zeytin + Menekşe + Bakır', bg: '#10120E', surf: '#191C16', acc1: '#84CC16', acc2: '#A855F7', ntStyle: 'aurora', preview: 'linear-gradient(90deg, #84CC16 0 33%, #A855F7 33% 66%, #EA580C 66% 100%)' },
    { cat: 'triadic', name: 'Bölünmüş Buzul', sub: 'Split • Buzul + Kehribar + Orkide', bg: '#0D1218', surf: '#151D26', acc1: '#38BDF8', acc2: '#F59E0B', ntStyle: 'rain', preview: 'linear-gradient(90deg, #38BDF8 0 33%, #F59E0B 33% 66%, #E879F9 66% 100%)' },

    // 6. Monochromatic & Tonal (8 single-hue palettes across the wheel)
    { cat: 'mono', name: 'Grafit Monokrom', sub: 'Monokrom • Kömür → Arduvaz → Gümüş', bg: '#0E1014', surf: '#16191F', acc1: '#64748B', acc2: '#94A3B8', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #1E242E 0 33%, #64748B 33% 66%, #CBD5E1 66% 100%)' },
    { cat: 'mono', name: 'Gece Mavisi Monokrom', sub: 'Monokrom • Mürekkep → Çelik → Buz', bg: '#0B111D', surf: '#121B2D', acc1: '#3B82F6', acc2: '#93C5FD', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #1E3A8A 0 33%, #3B82F6 33% 66%, #93C5FD 66% 100%)' },
    { cat: 'mono', name: 'Derin Orman Monokrom', sub: 'Monokrom • Çam → Zümrüt → Nane', bg: '#09120E', surf: '#101E17', acc1: '#10B981', acc2: '#6EE7B7', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #064E3B 0 33%, #10B981 33% 66%, #6EE7B7 66% 100%)' },
    { cat: 'mono', name: 'Bordo Şarap Monokrom', sub: 'Monokrom • Bordo → Yakut → Gül', bg: '#140B0E', surf: '#201116', acc1: '#BE123C', acc2: '#FDA4AF', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #881337 0 33%, #E11D48 33% 66%, #FDA4AF 66% 100%)' },
    { cat: 'mono', name: 'Erik Moru Monokrom', sub: 'Monokrom • Erik → Menekşe → Lila', bg: '#100C17', surf: '#1A1326', acc1: '#7C3AED', acc2: '#C4B5FD', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #4C1D95 0 33%, #8B5CF6 33% 66%, #DDD6FE 66% 100%)' },
    { cat: 'mono', name: 'Okyanus Derini Monokrom', sub: 'Monokrom • Petrol → Teal → Turkuaz', bg: '#081214', surf: '#0F1E22', acc1: '#0D9488', acc2: '#5EEAD4', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #115E59 0 33%, #14B8A6 33% 66%, #99F6E4 66% 100%)' },
    { cat: 'mono', name: 'Sıcak Espresso Monokrom', sub: 'Monokrom • Kahve → Bakır → Kum', bg: '#12100E', surf: '#1B1815', acc1: '#8C7A6B', acc2: '#D6C7B2', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #2B2520 0 33%, #8C7A6B 33% 66%, #D6C7B2 66% 100%)' },
    { cat: 'mono', name: 'Kehribar Altın Monokrom', sub: 'Monokrom • Bronz → Altın → Bal', bg: '#12100A', surf: '#1D1910', acc1: '#CA8A04', acc2: '#FDE047', ntStyle: 'minimal', preview: 'linear-gradient(90deg, #713F12 0 33%, #EAB308 33% 66%, #FEF08A 66% 100%)' },
  ];

  const SCHEME_CATS = [
    ['all', 'Tümü (51)'],
    ['gradients', 'Doğrusal & Radyal (10)'],
    ['mesh', 'Ağ Gradyanı / Mesh (9)'],
    ['analogous', 'Analog (8)'],
    ['complementary', 'Zıt / Tamamlayıcı (8)'],
    ['triadic', 'Üçlü & Bölünmüş (8)'],
    ['mono', 'Monokrom (8)'],
  ];
  let activeSchemeCat = 'gradients';

  function renderSchemeCatalog() {
    const tabsHost = document.getElementById('schemeCatTabs');
    const grid = document.getElementById('schemeCatalogGrid');
    const q = (document.getElementById('schemeSearchInput')?.value || '').trim().toLowerCase();
    if (!tabsHost || !grid) return;

    tabsHost.innerHTML = '';
    SCHEME_CATS.forEach(([id, lbl]) => {
      const b = document.createElement('button');
      b.className = 'seg-btn' + (activeSchemeCat === id ? ' active' : '');
      b.textContent = lbl;
      b.onclick = () => { activeSchemeCat = id; renderSchemeCatalog(); };
      tabsHost.appendChild(b);
    });

    grid.innerHTML = '';
    const filtered = SCHEME_CATALOG.filter(s => {
      const catOk = q ? true : (activeSchemeCat === 'all' || s.cat === activeSchemeCat);
      const qOk = !q || s.name.toLowerCase().includes(q) || s.sub.toLowerCase().includes(q);
      return catOk && qOk;
    });
    filtered.forEach(sc => {
      const c = document.createElement('div');
      c.className = 'theme-card' + (STATE.theme === sc.name ? ' active' : '');
      c.style.cssText = 'padding:10px;display:flex;flex-direction:column;justify-content:space-between;min-height:112px;';
      c.innerHTML = `
        <div style="height:46px;border-radius:8px;margin-bottom:8px;background:${sc.preview};border:1px solid rgba(255,255,255,.10);position:relative;">
          <div style="position:absolute;bottom:5px;right:6px;display:flex;gap:3px;">
            <span style="width:10px;height:10px;border-radius:50%;background:${sc.bg};border:1px solid rgba(255,255,255,.35);"></span>
            <span style="width:10px;height:10px;border-radius:50%;background:${sc.acc1};border:1px solid rgba(255,255,255,.35);"></span>
            <span style="width:10px;height:10px;border-radius:50%;background:${sc.acc2};border:1px solid rgba(255,255,255,.35);"></span>
          </div>
        </div>
        <div class="theme-name" style="font-size:12.5px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;" title="${sc.name}">${sc.name}</div>
        <div style="font-size:10.5px;color:var(--muted);margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;" title="${sc.sub}">${sc.sub}</div>`;
      c.onclick = () => {
        STATE.theme = sc.name;
        send('apply_color_scheme', { name: sc.name, bg: sc.bg, surf: sc.surf, acc1: sc.acc1, acc2: sc.acc2, ntStyle: sc.ntStyle });
        renderSchemeCatalog();
      };
      grid.appendChild(c);
    });
  }
  renderSchemeCatalog();

  // Wallpaper Studio Library & Controls
  buildSeg('wpPlaylistSeg', [['off', 'Kapalı'], ['per_newtab', 'Her Yeni Sekmede Değiştir']], 'wallpaperPlaylistMode');
  buildSeg('bgSatSeg', [[60, '%60'], [100, '%100'], [135, '%135'], [170, '%170']], 'newTabBgSaturation');
  buildSeg('bgHueSeg', [[0, '0°'], [45, '+45°'], [120, '+120°'], [220, '+220°']], 'newTabBgHue');
  buildSeg('vidVolSeg', [[0, 'Sessiz'], [15, '%15'], [35, '%35'], [65, '%65']], 'newTabVideoVolume');

  function renderWallpaperLibrary() {
    const grid = document.getElementById('wpLibraryGrid');
    if (!grid) return;
    grid.innerHTML = '';

    // Built-in style card (disables custom library scene)
    const defCard = document.createElement('div');
    defCard.className = 'theme-card' + (!STATE.activeWallpaperId ? ' active' : '');
    defCard.style.cssText = 'padding:10px;cursor:pointer;';
    defCard.innerHTML = `<div style="height:64px;border-radius:8px;margin-bottom:6px;background:linear-gradient(135deg,#1e1b4b,#312e81,#0f172a);display:flex;align-items:center;justify-content:center;font-size:22px;">✦</div><div class="theme-name" style="font-size:12px;">Yerleşik Stil</div><div style="font-size:10px;color:var(--muted);">Aşağıdaki animasyon/tema stili</div>`;
    defCard.onclick = () => { STATE.activeWallpaperId = ''; send('select_wallpaper_item', { value: '' }); renderWallpaperLibrary(); };
    grid.appendChild(defCard);

    (STATE.wallpaperLibrary || []).forEach(wp => {
      const c = document.createElement('div');
      c.className = 'theme-card' + (STATE.activeWallpaperId === wp.id ? ' active' : '');
      c.style.cssText = 'padding:10px;position:relative;cursor:pointer;';
      const badge = wp.kind === 'video' ? '▸ Video' : (wp.kind === 'web' ? '◎ WebGL/HTML' : '▭ Görsel');
      const thumb = wp.previewUrl
        ? `<img src="${wp.previewUrl}" style="width:100%;height:64px;object-fit:cover;border-radius:8px;margin-bottom:6px;display:block;"/>`
        : `<div style="height:64px;border-radius:8px;margin-bottom:6px;background:linear-gradient(135deg,#0f172a,#3b1e54);display:flex;align-items:center;justify-content:center;font-size:20px;">${wp.kind === 'video' ? '▸' : (wp.kind === 'web' ? '◎' : '▭')}</div>`;
      c.innerHTML = `${thumb}<div class="theme-name" style="font-size:11.5px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;" title="${wp.title}">${wp.title}</div><div style="font-size:10px;color:var(--muted);margin-top:2px;">${badge}${wp.source === 'wallpaper_engine' ? ' • Steam WE' : ''}</div>`;
      const del = document.createElement('button');
      del.textContent = '✕';
      del.title = 'Kütüphaneden Kaldır';
      del.style.cssText = 'position:absolute;top:6px;right:6px;background:rgba(15,23,42,.82);border:1px solid rgba(255,255,255,.15);color:#fda4af;border-radius:6px;width:22px;height:22px;cursor:pointer;font-size:11px;';
      del.onclick = (ev) => { ev.stopPropagation(); send('delete_wallpaper_item', { value: wp.id }); };
      c.appendChild(del);
      c.onclick = () => { STATE.activeWallpaperId = wp.id; send('select_wallpaper_item', { value: wp.id }); renderWallpaperLibrary(); };
      grid.appendChild(c);
    });
  }
  renderWallpaperLibrary();

  // Visual Hotkey Recorder — Complete list of all 24 Aether browser shortcuts
  const HOTKEY_DEFS = [
    ['new_tab', 'Yeni Sekme Aç', 'Ctrl+T'],
    ['close_tab', 'Aktif Sekmeyi Kapat', 'Ctrl+W'],
    ['reopen_tab', 'Kapatılan Sekmeyi Geri Aç', 'Ctrl+Shift+T'],
    ['new_private', 'Yeni Gizli Pencere Aç', 'Ctrl+Shift+N'],
    ['tab_search', 'Hızlı Sekme Arama', 'Ctrl+Shift+A'],
    ['command_palette', 'Hızlı Komut Paleti', 'Ctrl+K'],
    ['settings', 'Ayarlar Stüdyosu', 'Ctrl+,'],
    ['ai_studio', 'Aether AI Stüdyosu (Online AI)', 'Ctrl+Shift+O'],
    ['screenshot', 'Tam Sayfa Ekran Görüntüsü Stüdyosu', 'Ctrl+Shift+S'],
    ['tab_switcher', 'Görsel MRU Sekme Değiştirici HUD', 'Ctrl+Tab'],
    ['toggle_bookmarks_bar', 'Yer İmleri Çubuğunu Aç / Kapat', 'Ctrl+Shift+B'],
    ['site_boost', 'Site Özel CSS (Arc Boost)', 'Ctrl+Alt+B'],
    ['video_controls', 'Video Hız & A-B Döngü Çubuğu', 'Ctrl+Shift+G'],
    ['clean_copy', 'Temiz Bağlantı Kopyala (UTM Yok)', 'Ctrl+Shift+C'],
    ['translate', 'Yerleşik Çevirmeni Aç', 'Ctrl+Shift+Y'],
    ['media_center', 'Medya & İndirme Merkezi', 'Ctrl+Shift+M'],
    ['clipboard_history', 'Pano Geçmişi', 'Ctrl+Shift+V'],
    ['book_reader', 'Book Reader V2 Aç', 'Ctrl+Shift+R'],
    ['reader_mode', 'Okuma Modu (Reader Mode)', 'F9'],
    ['toggle_sidebar', 'Kenar Çubuğunu Aç / Kapat', 'Ctrl+Shift+E'],
    ['lock_browser', 'Tarayıcı Kilidi (Tam Ekran)', 'Ctrl+Shift+L'],
    ['clear_data', 'Tarama Verilerini Temizle', 'Ctrl+Shift+Delete'],
    ['find_in_page', 'Sayfada Ara', 'Ctrl+F'],
    ['history', 'Tarama Geçmişi', 'Ctrl+H'],
    ['devtools', 'Geliştirici Araçları (DevTools)', 'F12'],
    ['sleep_bg_tabs', 'Arka Plan Sekmelerini Uyut (RAM)', 'Atanmamış'],
  ];
  const hkBox = document.getElementById('hotkeyRecorderBox');
  if (hkBox) {
    const savedMap = STATE.customShortcuts || {};
    HOTKEY_DEFS.forEach(([cmd, label, defKey]) => {
      const row = document.createElement('div');
      row.className = 'row';
      const curVal = savedMap[cmd] || defKey;
      row.innerHTML = `<div class="row-info"><b>${label}</b><span>Varsayılan: ${defKey}</span></div><button class="action-btn" style="min-width:130px;font-family:Consolas,monospace;">${curVal}</button>`;
      const btn = row.querySelector('button');
      btn.onclick = () => {
        btn.textContent = 'Tuşa basın...';
        btn.style.borderColor = 'var(--accBright)';
        const onKey = ev => {
          ev.preventDefault(); ev.stopPropagation();
          if (['Control','Shift','Alt','Meta'].includes(ev.key)) return;
          if (ev.key === 'Escape') { btn.textContent = savedMap[cmd] || defKey; btn.style.borderColor = ''; window.removeEventListener('keydown', onKey, true); return; }
          const pts = [];
          if (ev.ctrlKey) pts.push('Ctrl');
          if (ev.altKey) pts.push('Alt');
          if (ev.shiftKey) pts.push('Shift');
          const k = ev.key.length === 1 ? ev.key.toUpperCase() : ev.key;
          pts.push(k);
          const combo = pts.join('+');
          savedMap[cmd] = combo;
          btn.textContent = combo;
          btn.style.borderColor = '';
          send('set_custom_shortcut', { cmd, combo });
          window.removeEventListener('keydown', onKey, true);
        };
        window.addEventListener('keydown', onKey, true);
      };
      hkBox.appendChild(row);
    });
  }
  buildSeg('tabStyleSeg', [['brave', 'Brave Yuvarlak'], ['pill', 'Modern Hap'], ['minimal', 'Minimalist'], ['gx', 'Opera GX Neon']], 'tabStyle');
  buildSeg('sidebarPosSeg', [['right', 'Sağ'], ['left', 'Sol'], ['top', 'Üst'], ['bottom', 'Alt']], 'sidebarPosition');
  buildSeg('iconStyleSeg', [['fluent', 'Win11 Fluent'], ['minimal', 'Minimalist'], ['classic', 'Klasik']], 'iconStyle');
  buildSeg('omniAlignSeg', [['left', 'Tam Genişlik'], ['center', 'Ortalanmış (Arc)']], 'omniboxAlign');
  buildSeg('tabWidthSeg', [[150, 'Dar (150px)'], [210, 'Standart (210px)'], [260, 'Geniş (260px)']], 'tabMaxWidth');
  buildSeg('tabCloseSeg', [['always', 'Her Zaman'], ['active_only', 'Sadece Aktif'], ['hidden', 'Gizle']], 'tabCloseMode');
  buildSeg('tabCloseBehSeg', [['mru', 'En Son Kullanılan'], ['right', 'Sağdaki'], ['left', 'Soldaki']], 'tabCloseBehavior');
  buildSeg('vertWidthSeg', [[180, 'Dar (180px)'], [215, 'Normal (215px)'], [270, 'Geniş (270px)']], 'verticalTabsWidth');
  buildSeg('defZoomSeg', [[80, '%80'], [90, '%90'], [100, '%100'], [110, '%110'], [125, '%125'], [150, '%150']], 'defaultPageZoom');
  buildSeg('fontSizeSeg', [[11, 'Çok Küçük'], [11.5, 'Küçük'], [12.5, 'Normal'], [13.5, 'Büyük'], [15, 'Çok Büyük']], 'uiFontSize');
  buildSeg('bgOpSeg', [[35, '%35'], [55, '%55'], [68, '%68'], [85, '%85'], [100, '%100']], 'newTabBgOpacity');
  buildSeg('bgBlurSeg', [[0, 'Yok'], [4, 'Hafif (4px)'], [10, 'Orta (10px)'], [16, 'Yoğun (16px)']], 'newTabBgBlur');
  buildSeg('vidSpeedSeg', [[0.5, '0.5x'], [0.75, '0.75x'], [1.0, '1.0x'], [1.5, '1.5x'], [2.0, '2.0x']], 'newTabVideoSpeed');
  buildSeg('canvasFpsSeg', [[30, '30 FPS (Tasarruf)'], [60, '60 FPS (Akıcı)'], [120, '120 FPS (Ultra)'], [0, 'Sınırsız (Monitör Hz)']], 'newTabCanvasFps');
  buildSeg('clockStyleSeg', [['minimal', 'Minimal İnce'], ['bold', 'Kalın Modern'], ['mono', 'Mono Kod'], ['digital', 'Dijital']], 'newTabClockStyle');
  buildSeg('tileColsSeg', [[4, '4 Sütun'], [5, '5 Sütun'], [6, '6 Sütun'], [8, '8 Sütun']], 'newTabTileCols');
  buildSeg('tileStyleSeg', [['card', 'Kart'], ['icon_only', 'Sadece İkon'], ['compact', 'Kompakt Liste']], 'newTabTileStyle');
  const grIn = document.getElementById('greetingInput');
  if (grIn) grIn.value = STATE.newTabGreeting || '';
  const cssNtBox = document.getElementById('customNewTabCssBox');
  if (cssNtBox) cssNtBox.value = STATE.customNewTabCss || '';
  buildSeg('densitySeg', [['compact', 'Kompakt'], ['normal', 'Normal'], ['comfy', 'Ferah']], 'uiDensity');
  buildSeg('radiusSeg', [[6, 'Keskin (6px)'], [12, 'Yumuşak (12px)'], [16, 'Tam Hap (16px)']], 'omniboxRadius');
  buildSeg('fontSeg', [
    ['Segoe UI Variable', 'Segoe UI Variable'],
    ['Segoe UI', 'Segoe UI'],
    ['Inter', 'Inter'],
    ['Bahnschrift', 'Bahnschrift'],
    ['Calibri', 'Calibri'],
    ['Candara', 'Candara'],
    ['Corbel', 'Corbel'],
    ['Verdana', 'Verdana'],
    ['Trebuchet MS', 'Trebuchet MS'],
    ['Cascadia Code', 'Cascadia Mono'],
    ['Consolas', 'Consolas Mono'],
    ['Georgia', 'Georgia Serif'],
    ['Cambria', 'Cambria Serif'],
    ['Palatino Linotype', 'Palatino Serif']
  ], 'fontFamily');
  // Render each font button in its own actual typeface so users can preview before clicking!
  document.querySelectorAll('#fontSeg .seg-btn').forEach((btn, i) => {
    const fams = ['Segoe UI Variable','Segoe UI','Inter','Bahnschrift','Calibri','Candara','Corbel','Verdana','Trebuchet MS','Cascadia Code','Consolas','Georgia','Cambria','Palatino Linotype'];
    if (fams[i]) btn.style.fontFamily = `"${fams[i]}", sans-serif`;
  });
  buildSeg('backdropSeg', [['none', 'Düz'], ['mica', 'Win11 Mica'], ['acrylic', 'Acrylic Cam'], ['mica_alt', 'Mica Alt']], 'backdropMode');
  buildSeg('animSeg', [['smooth', 'Akıcı'], ['spring', 'Yaylı'], ['instant', 'Anında (0ms)']], 'animationStyle');
  buildSeg('soundSeg', [['off', 'Kapalı'], ['gx', '\uE7FC Opera GX'], ['mech', '\uE765 Mekanik'], ['glass', '\uE767 Cam']], 'soundPack');
  const gestOpts = [['nav_back', '\uE72B Geri'], ['nav_forward', '\uE72A İleri'], ['new_tab', '\uE710 Yeni Sekme'], ['close_tab', '\uE711 Kapat'], ['reload', '\uE72C Yenile'], ['scroll_top', '\uE74A Başa Dön'], ['split_view', '\uE745 Split View']];
  buildSeg('gestLeftSeg', gestOpts, 'gestureLeft');
  buildSeg('gestRightSeg', gestOpts, 'gestureRight');
  buildSeg('gestDownSeg', gestOpts, 'gestureDown');
  buildSeg('gestUpSeg', gestOpts, 'gestureUp');
  buildSeg('newTabStyleSeg', [['minimal', 'Düz'], ['aurora', 'Aurora'], ['mesh', 'Mesh'], ['stars', 'Yıldızlar'], ['constellation', 'Parçacık Ağı'], ['rain', 'Lo-Fi Yağmur'], ['fluid', 'Akışkan'], ['grid3d', '3D Izgara'], ['matrix', 'Matrix'], ['waves', 'Dalgalar'], ['video', 'Canlı Video'], ['wallpaper', 'Özel Görsel']], 'newTabStyle');
  buildSeg('tileSizeSeg', [[88, 'Küçük'], [104, 'Normal'], [124, 'Büyük']], 'newTabTileSize');
  buildSeg('cardOpSeg', [[45, '%45 Cam'], [70, '%70'], [85, '%85'], [100, '%100 Mat']], 'newTabCardOpacity');
  buildSeg('startupSeg', [['restore', 'Kaldığım Sekmede Aç'], ['restore_home', 'Sekmeleri Koru + Ana Sayfada Aç'], ['speed_dial', 'Sadece Hızlı Başlangıç'], ['home_url', 'Özel Ana Sayfa']], 'startupMode');
  buildSeg('engineSeg', ENGINES.map(e => [e, e]), 'searchEngine');
  buildSeg('qualitySeg', [['best', 'En İyi'], ['2160', '4K'], ['1080', '1080p'], ['720', '720p'], ['480', '480p'], ['360', '360p']], 'defaultVideoQuality');
  buildSeg('fragSeg', [[4, '4×'], [8, '8×'], [12, '12× (Önerilen)'], [16, '16× Turbo']], 'parallelFragments');
  buildSeg('sleepSeg', [[0, 'Kapalı'], [2, '2 dk'], [5, '5 dk'], [15, '15 dk'], [30, '30 dk'], [60, '60 dk']], 'autoSleepMinutes');
  buildSeg('maxAwakeSeg', [[0, 'Limitsiz'], [2, '2 Sekme'], [3, '3 Sekme'], [5, '5 Sekme'], [8, '8 Sekme'], [12, '12 Sekme']], 'sleepMaxAwakeTabs');
  buildSeg('gpuPrefSeg', [['low_power', 'Dahili GPU (Intel Iris Xe)'], ['auto', 'Otomatik'], ['no_gpu', 'Sıfır GPU']], 'gpuPreference');

  // Speed Dial (Hızlı Erişim) Manager
  function escHtml(s) {
    return String(s ?? '').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;').replace(/'/g,'&#39;');
  }
  function renderSpeedDialManager() {
    const listEl = document.getElementById('sdManagerList');
    const bmSel = document.getElementById('sdSetBmPick');
    if (listEl) {
      const items = STATE.speedDialItems || [];
      if (!items.length) {
        listEl.innerHTML = '<div style="font-size:12px;color:var(--muted);padding:6px 2px;">Henüz Hızlı Erişim kısayolu yok — aşağıdan veya Yeni Sekmedeki + butonundan ekleyebilirsin.</div>';
      } else {
        listEl.innerHTML = items.map((it, i) => `
          <div style="display:flex;align-items:center;justify-content:space-between;gap:8px;background:var(--bg);border:1px solid var(--border);border-radius:8px;padding:6px 10px;">
            <div style="min-width:0;flex:1;">
              <b style="font-size:12.5px;color:var(--text);">${escHtml(it.title)}</b>
              <div style="font-size:11px;color:var(--muted);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${escHtml(it.url)}</div>
            </div>
            <div style="display:flex;gap:4px;flex-shrink:0;">
              <button class="action-btn" style="padding:3px 7px;" title="Yukarı Taşı" onclick="send('sd_move',{index:${i},delta:-1})">↑</button>
              <button class="action-btn" style="padding:3px 7px;" title="Aşağı Taşı" onclick="send('sd_move',{index:${i},delta:1})">↓</button>
              <button class="action-btn" style="padding:3px 7px;color:#f87171;" title="Kaldır" onclick="send('sd_remove',{index:${i},fromSettings:true})">×</button>
            </div>
          </div>`).join('');
      }
    }
    if (bmSel) {
      const sdUrls = new Set((STATE.speedDialItems || []).map(x => (x.url || '').toLowerCase()));
      const avail = (STATE.allBookmarks || []).filter(b => !sdUrls.has((b.url || '').toLowerCase()));
      bmSel.innerHTML = '<option value="">Yer İmlerinden Seç...</option>' +
        avail.map(b => `<option value="${escHtml(b.url)}" data-title="${escHtml(b.title)}">${escHtml(b.title)}</option>`).join('');
    }
  }
  function sdPickFromBm(sel) {
    const opt = sel.options[sel.selectedIndex];
    if (!opt || !opt.value) return;
    document.getElementById('sdSetUrl').value = opt.value;
    document.getElementById('sdSetTitle').value = opt.dataset.title || opt.textContent || '';
  }
  function sdAddFromSettings() {
    const title = (document.getElementById('sdSetTitle')?.value || '').trim();
    const url = (document.getElementById('sdSetUrl')?.value || '').trim();
    if (!url) return;
    send('sd_add', { title, url, fromSettings: true });
  }
  renderSpeedDialManager();

  // Sidebar Web Panels Manager
  const WP_PRESETS = [
    { icon: '\uE714', name: 'YouTube', url: 'https://www.youtube.com', mobile: false },
    { icon: '\uEC4F', name: 'YT Music', url: 'https://music.youtube.com', mobile: false },
    { icon: '\uE8BD', name: 'Telegram', url: 'https://web.telegram.org', mobile: true },
    { icon: '\uEB9F', name: 'Instagram', url: 'https://www.instagram.com', mobile: true },
    { icon: '\uE90A', name: 'X', url: 'https://x.com', mobile: true },
    { icon: '\uE7FC', name: 'Twitch', url: 'https://www.twitch.tv', mobile: true },
    { icon: '\uE70B', name: 'Notion', url: 'https://www.notion.so', mobile: false },
    { icon: '\uE8C1', name: 'DeepL', url: 'https://www.deepl.com/translator', mobile: false }
  ];
  function renderWebPanelsManager() {
    const listEl = document.getElementById('wpManagerList');
    const preEl = document.getElementById('wpPresetsBar');
    const items = STATE.webPanels || [];
    if (listEl) {
      if (!items.length) {
        listEl.innerHTML = '<div style="font-size:12px;color:var(--muted);padding:4px 2px;">Henüz web paneli ekli değil.</div>';
      } else {
        listEl.innerHTML = items.map((it, i) => `
          <div style="display:flex;align-items:center;justify-content:space-between;gap:8px;background:var(--bg);border:1px solid var(--border);border-radius:8px;padding:6px 10px;">
            <div style="min-width:0;flex:1;">
              <b style="font-size:12.5px;color:var(--text);">${escHtml(it.icon)} ${escHtml(it.name)}</b>
              <div style="font-size:11px;color:var(--muted);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${escHtml(it.url)}</div>
            </div>
            <div style="display:flex;gap:4px;flex-shrink:0;">
              <button class="action-btn" style="padding:3px 7px;${it.mobile ? 'border-color:var(--accent-b);color:#fff;' : ''}" title="Mobil / Masaüstü Görünüm" onclick="send('wp_toggle_mobile',{index:${i} })">${it.mobile ? '\uE8EA Mobil' : '\uE7F4 Masaüstü'}</button>
              <button class="action-btn" style="padding:3px 7px;" title="Yukarı Taşı" onclick="send('wp_move',{index:${i},delta:-1})">↑</button>
              <button class="action-btn" style="padding:3px 7px;" title="Aşağı Taşı" onclick="send('wp_move',{index:${i},delta:1})">↓</button>
              <button class="action-btn" style="padding:3px 7px;color:#f87171;" title="Sil" onclick="send('wp_remove',{index:${i} })">×</button>
            </div>
          </div>`).join('');
      }
    }
    if (preEl) {
      const existing = new Set(items.map(x => (x.url || '').toLowerCase()));
      const avail = WP_PRESETS.filter(p => !existing.has(p.url.toLowerCase()));
      preEl.innerHTML = avail.length
        ? '<span style="font-size:11px;color:var(--muted);align-self:center;margin-right:2px;">Hızlı Ekle:</span>' +
          avail.map((p, idx) => `<button class="action-btn" style="padding:3px 8px;font-size:11px;" onclick="wpAddPreset(${idx})">+ ${escHtml(p.icon)} ${escHtml(p.name)}</button>`).join('')
        : '';
      window._wpAvailPresets = avail;
    }
  }
  function wpAddPreset(idx) {
    const p = (window._wpAvailPresets || [])[idx];
    if (!p) return;
    send('wp_add', p);
  }
  function wpAddFromSettings() {
    const icon = (document.getElementById('wpSetIcon')?.value || '\uE774').trim();
    const name = (document.getElementById('wpSetName')?.value || '').trim();
    const url = (document.getElementById('wpSetUrl')?.value || '').trim();
    const mobile = !!document.getElementById('wpSetMob')?.checked;
    if (!url) return;
    send('wp_add', { icon, name, url, mobile });
  }
  renderWebPanelsManager();

  // Apply full-page i18n BEFORE building jump pills so jump pills inherit the active language!
  (function applySettingsI18n() {
    const MAP = {{SettingsTranslations.GetClientMapJson(LocalizationService.CurrentCode)}};
    if (!MAP || Object.keys(MAP).length === 0) return;
    const tr = (s) => {
      const k = (s || '').replace(/\s+/g, ' ').trim();
      return MAP[k] || null;
    };
    document.querySelectorAll('.logo small, .nav-group-lbl, .sidebar-footer span, .sec-title, .sec-sub, h3, .row-info b, .row-info span, label, small, button, option, .seg-btn, .search-empty div').forEach(el => {
      if (el.children.length === 0) {
        const hit = tr(el.textContent);
        if (hit) el.textContent = hit;
      } else {
        for (const node of el.childNodes) {
          if (node.nodeType === 3) {
            const hit = tr(node.nodeValue);
            if (hit) node.nodeValue = ' ' + hit;
          }
        }
      }
    });
    document.querySelectorAll('input[placeholder]').forEach(inp => {
      const hit = tr(inp.getAttribute('placeholder'));
      if (hit) inp.setAttribute('placeholder', hit);
    });
  })();

  // Auto-generate clickable Sub-Category Jump Pills inside each Settings section
  (function buildSubCategoryBars() {
    document.querySelectorAll('main > section.section').forEach(sec => {
      const cards = Array.from(sec.querySelectorAll(':scope > .card'));
      if (cards.length < 2) return;
      const sub = sec.querySelector(':scope > .sec-sub');
      if (!sub) return;
      const bar = document.createElement('div');
      bar.className = 'subcat-bar';
      cards.forEach(card => {
        const h3 = card.querySelector('h3');
        if (!h3) return;
        const raw = (h3.textContent || '').trim();
        if (!raw) return;
        const shortLbl = raw.replace(/\s*\([^)]*\)\s*/g, '').trim();
        const pill = document.createElement('button');
        pill.type = 'button';
        pill.className = 'subcat-pill';
        pill.textContent = shortLbl.length > 34 ? shortLbl.slice(0, 33) + '…' : shortLbl;
        pill.onclick = () => {
          card.scrollIntoView({ behavior: 'smooth', block: 'center' });
          card.classList.add('jump-flash');
          setTimeout(() => card.classList.remove('jump-flash'), 1100);
        };
        bar.appendChild(pill);
      });
      if (bar.children.length > 1) sub.insertAdjacentElement('afterend', bar);
    });
  })();

  // Also make sure default active section matches first nav item (startup) if no saved section
  let _lastActiveTabId = 'startup';
  const _mainScroller = document.querySelector('main');
  window.__getSettingsViewState = function() {
    const y = Math.round((_mainScroller && _mainScroller.scrollTop > 0) ? _mainScroller.scrollTop : (window.scrollY || document.documentElement.scrollTop || 0));
    return JSON.stringify({ sec: _lastActiveTabId || 'appearance', y });
  };
  const _origShowTab = typeof showTab === 'function' ? showTab : null;
  if (_origShowTab) {
    window.showTab = function(id, btn) {
      _lastActiveTabId = id;
      try { sessionStorage.setItem('aether_settings_sec', id); } catch(_) {}
      const inp = document.getElementById('settingsSearchInput');
      if (inp && inp.value.trim()) {
        inp.value = '';
        resetSearchDom();
      }
      _origShowTab(id, btn);
    };
    try {
      const hashParams = new URLSearchParams((location.hash || '').replace(/^#/, ''));
      const hashSec = hashParams.get('sec');
      const savedSec = hashSec || sessionStorage.getItem('aether_settings_sec');
      const savedY = hashParams.has('y')
        ? (parseInt(hashParams.get('y') || '0', 10) || 0)
        : (parseInt(sessionStorage.getItem('aether_settings_y') || '0', 10) || 0);
      if (hashSec) {
        try { sessionStorage.setItem('aether_settings_sec', hashSec); sessionStorage.setItem('aether_settings_y', String(savedY)); } catch(_) {}
      }
      if (savedSec) {
        const savedBtn = document.querySelector(`[data-sec="${savedSec}"]`);
        if (savedBtn) window.showTab(savedSec, savedBtn);
      }
      if (savedY > 0) {
        requestAnimationFrame(() => {
          if (_mainScroller) _mainScroller.scrollTop = savedY;
          window.scrollTo(0, savedY);
          setTimeout(() => {
            if (_mainScroller) _mainScroller.scrollTop = savedY;
            window.scrollTo(0, savedY);
          }, 60);
        });
      }
    } catch(_) {}
  }
  const _saveScrollPos = () => {
    try {
      const y = Math.round((_mainScroller && _mainScroller.scrollTop > 0) ? _mainScroller.scrollTop : (window.scrollY || 0));
      sessionStorage.setItem('aether_settings_y', String(y));
    } catch(_) {}
  };
  if (_mainScroller) _mainScroller.addEventListener('scroll', _saveScrollPos, { passive: true });
  window.addEventListener('scroll', _saveScrollPos, { passive: true });
  function normTr(s) {
    return (s || '').toLowerCase()
      .replace(/ı/g, 'i').replace(/İ/g, 'i').replace(/ş/g, 's')
      .replace(/ğ/g, 'g').replace(/ü/g, 'u').replace(/ö/g, 'o').replace(/ç/g, 'c');
  }
  function resetSearchDom() {
    document.querySelectorAll('main > section.section').forEach(sec => {
      sec.style.display = '';
      sec.querySelectorAll('.card').forEach(c => { c.style.display = ''; });
      sec.querySelectorAll('.row').forEach(r => { r.style.display = ''; r.classList.remove('search-hit-row'); });
    });
    const cnt = document.getElementById('settingsSearchCount');
    const clr = document.getElementById('settingsSearchClear');
    const emp = document.getElementById('settingsSearchEmpty');
    if (cnt) cnt.textContent = '';
    if (clr) clr.style.display = 'none';
    if (emp) emp.style.display = 'none';
  }
  window.clearSettingsSearch = function() {
    const inp = document.getElementById('settingsSearchInput');
    if (inp) inp.value = '';
    resetSearchDom();
    const activeBtn = document.querySelector('.nav-btn.active');
    if (_origShowTab && activeBtn) _origShowTab(_lastActiveTabId, activeBtn);
  };
  window.filterSettingsSearch = function() {
    const inp = document.getElementById('settingsSearchInput');
    const qRaw = (inp?.value || '').trim();
    const q = normTr(qRaw);
    const cnt = document.getElementById('settingsSearchCount');
    const clr = document.getElementById('settingsSearchClear');
    const emp = document.getElementById('settingsSearchEmpty');
    const empTxt = document.getElementById('settingsSearchEmptyText');

    if (!q) {
      resetSearchDom();
      return;
    }
    if (clr) clr.style.display = 'inline-block';

    const terms = q.split(/\s+/).filter(Boolean);
    const matchesAll = (txt) => {
      const n = normTr(txt);
      return terms.every(t => n.includes(t));
    };

    let totalHits = 0;
    document.querySelectorAll('main > section.section').forEach(sec => {
      const secTitle = sec.querySelector('.sec-title')?.textContent || '';
      let secHasHit = false;
      sec.querySelectorAll('.card').forEach(card => {
        const cardHead = card.querySelector('h3')?.textContent || '';
        const rows = card.querySelectorAll('.row');
        if (rows.length > 0) {
          let cardHits = 0;
          const headMatches = matchesAll(cardHead + ' ' + secTitle);
          rows.forEach(row => {
            const rowMatch = headMatches || matchesAll(row.textContent + ' ' + cardHead);
            row.style.display = rowMatch ? '' : 'none';
            row.classList.toggle('search-hit-row', rowMatch);
            if (rowMatch) { cardHits++; totalHits++; }
          });
          card.style.display = cardHits > 0 ? '' : 'none';
          if (cardHits > 0) secHasHit = true;
        } else {
          const cardMatch = matchesAll(card.textContent + ' ' + secTitle);
          card.style.display = cardMatch ? '' : 'none';
          if (cardMatch) { secHasHit = true; totalHits++; }
        }
      });
      sec.style.display = secHasHit ? 'block' : 'none';
    });

    if (cnt) cnt.textContent = totalHits > 0 ? `${totalHits} sonuç` : '0 sonuç';
    if (emp) {
      emp.style.display = totalHits === 0 ? 'block' : 'none';
      if (empTxt) empTxt.textContent = `"${qRaw}" için eşleşen ayar bulunamadı`;
    }
  };
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey && (e.key === 'f' || e.key === 'F')) || (e.key === '/' && document.activeElement?.tagName !== 'INPUT' && document.activeElement?.tagName !== 'TEXTAREA')) {
      const inp = document.getElementById('settingsSearchInput');
      if (inp) { e.preventDefault(); inp.focus(); inp.select(); }
    }
  });
  (function initGitHubRepoField() {
    const inp = document.getElementById('githubRepoInput');
    if (inp) inp.value = STATE.gitHubUpdateRepo || '';
    const langSel = document.getElementById('uiLangSelect');
    if (langSel) langSel.value = STATE.uiLanguage || 'auto';
    const syncLbl = document.getElementById('syncFolderLabel');
    if (syncLbl) syncLbl.textContent = STATE.syncFolderPath ? ('\uE838 ' + STATE.syncFolderPath) : 'Henüz senkronizasyon klasörü seçilmedi';
    const syncLast = document.getElementById('syncLastLabel');
    if (syncLast) syncLast.textContent = STATE.folderSyncLastUtc ? ('Son eşitleme: ' + STATE.folderSyncLastUtc) : '';
    const syncChk = document.getElementById('chkAutoFolderSync');
    if (syncChk) syncChk.checked = !!STATE.autoSyncOnStartStop;
    const syncPass = document.getElementById('syncPassInput');
    if (syncPass && STATE.hasSyncPassphrase) syncPass.placeholder = '•••••••• (Parola ayarlı)';
  })();
  window.saveSyncPassphrase = function() {
    const inp = document.getElementById('syncPassInput');
    const val = (inp?.value || '').trim();
    send('save_sync_passphrase', { value: val });
    if (inp) { inp.value = ''; inp.placeholder = val ? '•••••••• (Parola ayarlı)' : 'İsteğe bağlı parola...'; }
  };
  window.saveAndCheckGitHubUpdate = function() {
    const inp = document.getElementById('githubRepoInput');
    const val = (inp?.value || '').trim();
    STATE.gitHubUpdateRepo = val;
    send('save_and_check_github_update', { value: val });
  };

  // Auto-translate Settings UI into any of the 10 extended world languages (pt/it/zh/ja/ko/ar/hi/nl/pl/uk) with localStorage cache
  (async function translateExtendedWorldLanguage() {
    const lang = (document.documentElement.lang || 'tr').toLowerCase();
    if (['tr','en','de','es','fr','ru'].includes(lang)) return;
    const cacheKey = 'aether_set_world_' + lang + '_v1';
    let dict = {};
    try { dict = JSON.parse(localStorage.getItem(cacheKey) || '{}') || {}; } catch(_) { dict = {}; }
    const nodes = [];
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    let n;
    while ((n = walker.nextNode())) {
      const p = n.parentElement;
      if (!p || p.tagName === 'SCRIPT' || p.tagName === 'STYLE' || p.closest('#uiLangSelect')) continue;
      const t = (n.nodeValue || '').trim();
      if (t.length < 2 || /^[\d\s.%+\-×•◈✦⌘]+$/.test(t)) continue;
      nodes.push({ node: n, orig: t });
    }
    const missing = [];
    const seen = new Set();
    for (const item of nodes) {
      if (dict[item.orig]) item.node.nodeValue = item.node.nodeValue.replace(item.orig, dict[item.orig]);
      else if (!seen.has(item.orig)) { seen.add(item.orig); missing.push(item.orig); }
    }
    if (missing.length === 0) return;
    const batchSize = 40;
    for (let i = 0; i < missing.length; i += batchSize) {
      const chunk = missing.slice(i, i + batchSize);
      try {
        const sep = '\n@@@\n';
        const url = 'https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=' + encodeURIComponent(lang) + '&dt=t&q=' + encodeURIComponent(chunk.join(sep));
        const r = await fetch(url);
        if (!r.ok) break;
        const j = await r.json();
        const full = (j && j[0]) ? j[0].map(x => x[0] || '').join('') : '';
        const parts = full.split(/\s*@@@\s*/);
        if (parts.length === chunk.length) {
          for (let k = 0; k < chunk.length; k++) {
            const tr = (parts[k] || '').trim();
            if (tr) dict[chunk[k]] = tr;
          }
          for (const item of nodes) {
            if (dict[item.orig]) item.node.nodeValue = item.node.nodeValue.replace(item.orig, dict[item.orig]);
          }
        }
      } catch(_) { break; }
    }
    try { localStorage.setItem(cacheKey, JSON.stringify(dict)); } catch(_) {}
  })();
</script>
</body>
</html>
""";
        File.WriteAllText(svc.SettingsHtmlPath, html, new UTF8Encoding(false));
        return new Uri(svc.SettingsHtmlPath).AbsoluteUri;
    }
}
