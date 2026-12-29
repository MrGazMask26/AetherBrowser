using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;
using AetherV2.Core.Idm;
using AetherV2.Engine;
using AetherV2.UI;

namespace AetherV2;

public partial class MainWindow
{
    private BrowserTab? _splitTab;
    private readonly Dictionary<string, BrowserTab> _webPanelTabs = new(StringComparer.OrdinalIgnoreCase);
    private WebPanelItem? _activeWebPanelItem;
    private BrowserTab? ActiveWebPanelTab =>
        _activeWebPanelItem != null && _webPanelTabs.TryGetValue(_activeWebPanelItem.Url, out var t) ? t : null;
    private string _activeWorkspaceId = "default";
    private bool _compactModeActive;

    // ------------------------------------------------------------------
    // #3 Workspaces (Genel / İş-Okul / Medya / Oyun + Özel)
    // ------------------------------------------------------------------
    private readonly HashSet<string> _focusAllowedHosts = new(StringComparer.OrdinalIgnoreCase);
    private string _currentFocusBlockedHost = "";

    private void UpdateModeButton()
    {
        var m = App.Settings.GetActiveBrowserMode();
        if (m != null)
        {
            ModeBtn.Content = $"{m.Icon} {LocalizationService.TranslateBuiltInName(m.Name)} ▾";
            ModeBtn.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
            ModeBtn.Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"];
        }
        else
        {
            ModeBtn.Content = "✧ Modlar ▾";
            ModeBtn.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
            ModeBtn.Foreground = (Brush)Application.Current.Resources["TextPrimaryBrush"];
        }
    }

    private void ModeBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var activeId = App.Settings.Data.ActiveBrowserModeId ?? "";

        if (App.Settings.Data.BrowserModes.Count == 0)
        {
            var emptyItem = new MenuItem { Header = "Henüz özel mod yok", IsEnabled = false };
            menu.Items.Add(emptyItem);
        }
        else
        {
            foreach (var mode in App.Settings.Data.BrowserModes)
            {
                var m = mode;
                bool isActive = m.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
                var tags = new List<string>();
                if (m.EcoMode) tags.Add("Eko");
                if (m.FocusBlockerEnabled) tags.Add("Odak");
                if (m.ForceDarkMode) tags.Add("Karanlık");
                if (m.SleepOtherWorkspaces) tags.Add("RAM");
                if ((m.AutoOpenUrls?.Count ?? 0) > 0) tags.Add($"+{m.AutoOpenUrls!.Count} URL");
                string suffix = tags.Count > 0 ? $"  ({string.Join(" · ", tags)})" : "";
                var mi = new MenuItem
                {
                    Header = $"{m.Icon} {LocalizationService.TranslateBuiltInName(m.Name)}{suffix}",
                    ToolTip = string.IsNullOrWhiteSpace(m.Description) ? null : m.Description,
                    IsCheckable = true,
                    IsChecked = isActive
                };
                mi.Click += (_, _) =>
                {
                    if (isActive) DeactivateBrowserMode(restoreSnapshot: true);
                    else ApplyBrowserMode(m.Id);
                };
                menu.Items.Add(mi);
            }
        }

        if (!string.IsNullOrWhiteSpace(activeId))
        {
            menu.Items.Add(new Separator());
            var mRestore = new MenuItem { Header = "↺ Aktif Modu Kapat (Önceki Duruma Dön)" };
            mRestore.Click += (_, _) => DeactivateBrowserMode(restoreSnapshot: true);
            menu.Items.Add(mRestore);

            var mOff = new MenuItem { Header = "× Aktif Modu Kapat (Temayı Koru)" };
            mOff.Click += (_, _) => DeactivateBrowserMode(restoreSnapshot: false);
            menu.Items.Add(mOff);
        }

        menu.Items.Add(new Separator());
        var mEdit = new MenuItem { Header = "✦ Mod Stüdyosunu Aç ve Yönet..." };
        mEdit.Click += (_, _) => OpenBrowserModesManagerDialog();
        menu.Items.Add(mEdit);

        var mReset = new MenuItem { Header = "↺ Varsayılan Ayarlara Dön" };
        mReset.Click += (_, _) => ResetToDefaultSettings();
        menu.Items.Add(mReset);

        menu.PlacementTarget = ModeBtn;
        menu.IsOpen = true;
    }

    public void DeactivateBrowserMode(bool restoreSnapshot = false)
    {
        var d = App.Settings.Data;
        if (string.IsNullOrWhiteSpace(d.ActiveBrowserModeId)) return;
        d.ActiveBrowserModeId = "";
        _focusAllowedHosts.Clear();

        if (restoreSnapshot && d.SavedNormalMode != null)
        {
            var s = d.SavedNormalMode;
            if (SettingsService.ThemeExists(s.Theme)) d.Theme = s.Theme;
            d.ShowBookmarksBar = s.ShowBookmarksBar;
            d.ShowSidebarRail = s.ShowSidebarRail;
            d.CompactMode = s.CompactMode;
            d.SoundPack = s.SoundPack;
            d.EcoMode = s.EcoMode;
            d.ForceDarkModeGlobal = s.ForceDarkModeGlobal;
            if (!string.IsNullOrWhiteSpace(s.WorkspaceId) && d.Workspaces.Any(w => w.Id == s.WorkspaceId))
                SwitchWorkspace(s.WorkspaceId);
            d.SavedNormalMode = null;
            App.ApplyTheme(d.Theme);
        }

        App.Settings.Save();
        App.Settings.WriteSpeedDialHtml();

        foreach (var w in App.OpenWindows)
        {
            w._compactModeActive = d.CompactMode;
            w.BookmarksBarBorder.Visibility = (!d.CompactMode && d.ShowBookmarksBar) ? Visibility.Visible : Visibility.Collapsed;
            w.SidebarRail.Visibility = (!d.CompactMode && d.ShowSidebarRail) ? Visibility.Visible : Visibility.Collapsed;
            w.RootGrid.RowDefinitions[1].Height = new GridLength(d.CompactMode ? 36 : 44);
            foreach (var t in w._tabs) t.ApplyMemoryTargetLevel(d.EcoMode || (t != w.ActiveTab && !t.IsAudible));
            w.ApplyEffectiveThemeForActiveTab(force: true);
            w.UpdateModeButton();
            w.RebuildTabStrips();
            w.RefreshOpenNewTabs();
            w.CheckFocusBlockerForTab(w.ActiveTab);
        }

        ShowQuickToast(restoreSnapshot ? "↺ Mod kapatıldı — önceki tarayıcı durumuna dönüldü." : "Aktif mod kapatıldı — mevcut teman korundu.");
        App.ActivityLog.Log("MODE", "INFO", restoreSnapshot ? "Tarayıcı modu kapatıldı ve önceki duruma dönüldü." : "Aktif tarayıcı modu kapatıldı (tema korundu).");
    }

    public void ResetToDefaultSettings()
    {
        var d = App.Settings.Data;
        d.ActiveBrowserModeId = "";
        d.SavedNormalMode = null;
        d.WorkspaceThemes.Clear();
        d.Theme = "Obsidian Graphite";
        d.CustomAccent = "";
        d.ShowBookmarksBar = true;
        d.CompactMode = false;
        d.EcoMode = false;
        d.SoundPack = "off";
        _focusAllowedHosts.Clear();

        App.Settings.Save();
        App.ApplyTheme(d.Theme);
        App.Settings.WriteSpeedDialHtml();

        foreach (var w in App.OpenWindows)
        {
            w._compactModeActive = false;
            w.BookmarksBarBorder.Visibility = Visibility.Visible;
            w.SidebarRail.Visibility = d.ShowSidebarRail ? Visibility.Visible : Visibility.Collapsed;
            w.RootGrid.RowDefinitions[1].Height = new GridLength(44);
            foreach (var t in w._tabs) t.ApplyMemoryTargetLevel(t != w.ActiveTab && !t.IsAudible);
            w.ApplyEffectiveThemeForActiveTab(force: true);
            w.UpdateModeButton();
            w.RebuildTabStrips();
            w.RefreshOpenNewTabs();
            w.CheckFocusBlockerForTab(w.ActiveTab);
        }

        ShowQuickToast("↺ Varsayılan tema ve ayarlara dönüldü.");
        App.ActivityLog.Log("MODE", "INFO", "Tarayıcı varsayılan tema ve ayarlara sıfırlandı.");
    }

    public void ApplyBrowserMode(string? modeId)
    {
        if (string.IsNullOrWhiteSpace(modeId))
        {
            DeactivateBrowserMode();
            return;
        }
        var d = App.Settings.Data;
        var target = d.BrowserModes.FirstOrDefault(m => m.Id.Equals(modeId, StringComparison.OrdinalIgnoreCase));
        if (target == null) return;

        // Snapshot normal settings before entering a mode for the first time
        if (string.IsNullOrWhiteSpace(d.ActiveBrowserModeId))
        {
            d.SavedNormalMode = new NormalModeSnapshot
            {
                Theme = d.Theme,
                ShowBookmarksBar = d.ShowBookmarksBar,
                ShowSidebarRail = d.ShowSidebarRail,
                CompactMode = d.CompactMode,
                SoundPack = d.SoundPack,
                EcoMode = d.EcoMode,
                ForceDarkModeGlobal = d.ForceDarkModeGlobal,
                WorkspaceId = _activeWorkspaceId
            };
        }

        d.ActiveBrowserModeId = target.Id;
        _focusAllowedHosts.Clear();

        if (SettingsService.ThemeExists(target.Theme))
            d.Theme = target.Theme;

        d.ShowBookmarksBar = target.ShowBookmarksBar;
        d.ShowSidebarRail = !target.HideSidebarRail;
        d.CompactMode = target.CompactMode;
        if (target.MuteUiSounds) d.SoundPack = "off";
        else if (d.SoundPack == "off") d.SoundPack = "cyber";
        d.EcoMode = target.EcoMode;
        if (target.ForceDarkMode) d.ForceDarkModeGlobal = true;

        if (!string.IsNullOrWhiteSpace(target.TargetWorkspaceId) && d.Workspaces.Any(w => w.Id == target.TargetWorkspaceId))
            SwitchWorkspace(target.TargetWorkspaceId);

        App.Settings.Save();
        App.ApplyTheme(d.Theme);
        App.Settings.WriteSpeedDialHtml();

        foreach (var w in App.OpenWindows)
        {
            w._compactModeActive = d.CompactMode;
            w.BookmarksBarBorder.Visibility = (!d.CompactMode && d.ShowBookmarksBar) ? Visibility.Visible : Visibility.Collapsed;
            w.SidebarRail.Visibility = (!d.CompactMode && d.ShowSidebarRail) ? Visibility.Visible : Visibility.Collapsed;
            w.RootGrid.RowDefinitions[1].Height = new GridLength(d.CompactMode ? 36 : 44);
            foreach (var t in w._tabs)
            {
                t.ApplyMemoryTargetLevel(d.EcoMode || (t != w.ActiveTab && !t.IsAudible));
                if (target.MuteAllTabs && !t.IsMuted) t.SetVolume(t.VolumePercent, true);
                if (target.SleepOtherWorkspaces && t.WorkspaceId != w._activeWorkspaceId && !t.IsPinned && !t.IsSleeping)
                    t.SleepTab();
            }
            w.ApplyEffectiveThemeForActiveTab(force: true);
            w.UpdateModeButton();
            w.RebuildTabStrips();
            w.RefreshOpenNewTabs();
            w.CheckFocusBlockerForTab(w.ActiveTab);
        }

        // Auto-open mode startup URLs (only if not already open in the active workspace)
        if (target.AutoOpenUrls != null && target.AutoOpenUrls.Count > 0)
        {
            foreach (var rawUrl in target.AutoOpenUrls)
            {
                var u = (rawUrl ?? "").Trim();
                if (string.IsNullOrWhiteSpace(u)) continue;
                if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    u = "https://" + u;
                bool alreadyOpen = _tabs.Any(t => t.WorkspaceId == _activeWorkspaceId && t.CurrentUrl.Contains(u.Replace("https://", "").Replace("http://", "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
                if (!alreadyOpen) AddNewTab(u, switchTo: false);
            }
        }

        ShowQuickToast($"{target.Icon} {LocalizationService.TranslateBuiltInName(target.Name)}");
        App.ActivityLog.Log("MODE", "INFO", $"Tarayıcı modu değiştirildi: {target.Name}");
    }

    private void OnDetectedGameChanged(string? gameName)
    {
        var d = App.Settings.Data;
        if (!d.AutoGameModeEnabled) return;

        if (!string.IsNullOrEmpty(gameName))
        {
            var funMode = d.BrowserModes.FirstOrDefault(m => m.Id.Equals("fun", StringComparison.OrdinalIgnoreCase) || m.EcoMode);
            if (funMode != null && !d.ActiveBrowserModeId.Equals(funMode.Id, StringComparison.OrdinalIgnoreCase))
            {
                _preAutoGameModeId = d.ActiveBrowserModeId ?? "";
                ApplyBrowserMode(funMode.Id);
            }
            // Immediately suspend non-audible background tabs for maximum FPS!
            foreach (var w in App.OpenWindows)
            {
                foreach (var t in w._tabs)
                {
                    if (t != w.ActiveTab && !t.IsSleeping && !t.IsAudible)
                        _ = t.SuspendTabAsync();
                }
            }
            ShowQuickToast($"{gameName} algılandı — Otomatik Oyun ve Eko Modu aktif.");
            App.ActivityLog.Log("GAME", "INFO", $"Oyun algılandı ({gameName}): Otomatik Oyun & Eko Modu etkinleştirildi.");
        }
        else if (_preAutoGameModeId != null)
        {
            var restoreId = _preAutoGameModeId;
            _preAutoGameModeId = null;
            if (string.IsNullOrEmpty(restoreId))
                DeactivateBrowserMode();
            else
                ApplyBrowserMode(restoreId);
            ShowQuickToast("Oyun kapandı — önceki tarayıcı durumuna dönüldü.");
        }
    }

    private void CheckFocusBlockerForTab(BrowserTab? tab)
    {
        if (tab == null || tab != ActiveTab) { FocusBlockPopup.IsOpen = false; return; }
        var mode = App.Settings.GetActiveBrowserMode();
        if (mode == null || !mode.FocusBlockerEnabled || mode.FocusBlockDomains == null || mode.FocusBlockDomains.Count == 0)
        {
            FocusBlockPopup.IsOpen = false;
            return;
        }
        if (!Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            FocusBlockPopup.IsOpen = false;
            return;
        }
        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (_focusAllowedHosts.Contains(host))
        {
            FocusBlockPopup.IsOpen = false;
            return;
        }

        bool blocked = mode.FocusBlockDomains.Any(dom =>
        {
            var d = (dom ?? "").Trim().ToLowerInvariant();
            if (d.StartsWith("www.")) d = d[4..];
            return !string.IsNullOrEmpty(d) && (host == d || host.EndsWith("." + d));
        });

        if (blocked)
        {
            _currentFocusBlockedHost = host;
            FocusBlockTitle.Text = $"{mode.Icon} {mode.Name} Modu — Odak Koruması";
            FocusBlockDesc.Text = $"'{host}' şu anki {mode.Name} modunda dikkat dağıtıcı site olarak işaretli. Odaklanmaya devam etmek ister misin?";
            FocusBlockPopup.IsOpen = true;
        }
        else
        {
            FocusBlockPopup.IsOpen = false;
        }
    }

    private void FocusBlockBack_Click(object sender, RoutedEventArgs e)
    {
        FocusBlockPopup.IsOpen = false;
        var tab = ActiveTab;
        if (tab == null) return;
        if (tab.SafeCore?.CanGoBack == true) tab.GoBack();
        else tab.Navigate(App.Settings.WriteSpeedDialHtml());
    }

    private void FocusBlockSwitchNormal_Click(object sender, RoutedEventArgs e)
    {
        FocusBlockPopup.IsOpen = false;
        DeactivateBrowserMode();
    }

    private void FocusBlockAllowOnce_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_currentFocusBlockedHost))
            _focusAllowedHosts.Add(_currentFocusBlockedHost);
        FocusBlockPopup.IsOpen = false;
    }

    // ------------------------------------------------------------------
    // IDM-Style Floating "Bu Videoyu İndir" Bar + HLS Quality Menu + URL Accelerator
    // ------------------------------------------------------------------
    private readonly HashSet<string> _idmDismissedUrls = new(StringComparer.OrdinalIgnoreCase);

    private void OnTabVideoRectChanged(BrowserTab tab)
    {
        if (tab == ActiveTab) UpdateIdmVideoBadge();
    }

    public void UpdateIdmVideoBadge()
    {
        var tab = ActiveTab;
        if (!App.Settings.Data.ShowIdmVideoBadge ||
            tab == null || !IsActive || WindowState == WindowState.Minimized ||
            _isWebFullscreen || tab.IsHtmlFullscreen || _isBrowserLocked)
        {
            if (IdmVideoBadgePopup.IsOpen) IdmVideoBadgePopup.IsOpen = false;
            return;
        }
        var url = tab.CurrentUrl ?? "";
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || _idmDismissedUrls.Contains(url))
        {
            if (IdmVideoBadgePopup.IsOpen) IdmVideoBadgePopup.IsOpen = false;
            return;
        }

        bool isYtWatch = SponsorBlockService.ExtractYouTubeVideoId(url) != null;
        var videoStreams = tab.CapturedVideos
            .Where(m => m.StreamType is "MP4" or "HLS" or "DASH" or "WEBM" or "VIDEO")
            .ToList();

        if (!isYtWatch && videoStreams.Count == 0)
        {
            if (IdmVideoBadgePopup.IsOpen) IdmVideoBadgePopup.IsOpen = false;
            return;
        }

        var rect = tab.LastVideoRect;
        double rw = rect.Right - rect.Left;
        double rh = rect.Bottom - rect.Top;
        if (!rect.Visible || rw < 180 || rh < 100)
        {
            // Hide when the video/player scrolls out of view (never float over page header or comments!)
            if (IdmVideoBadgePopup.IsOpen) IdmVideoBadgePopup.IsOpen = false;
            return;
        }

        string label = isYtWatch
            ? "◈ Bu Videoyu İndir ▾"
            : (videoStreams.Count > 1 ? $"◈ Bu Videoyu İndir ({videoStreams.Count}) ▾" : "◈ Bu Videoyu İndir ▾");
        if (!Equals(IdmVideoBadgeBtn.Content, label))
            IdmVideoBadgeBtn.Content = label;

        double z = (tab.WebView != null && tab.WebView.ZoomFactor > 0.1) ? tab.WebView.ZoomFactor : 1.0;
        double badgeW = IdmVideoBadgePopup.Child is FrameworkElement fe && fe.ActualWidth > 40
            ? fe.ActualWidth
            : (videoStreams.Count > 1 && !isYtWatch ? 196 : 176);

        double targetX = Math.Clamp(rect.Right * z - badgeW - 8, 6, Math.Max(6, ViewportHost.ActualWidth - badgeW - 6));
        double targetY = Math.Clamp(rect.Top * z + 8, 4, Math.Max(4, ViewportHost.ActualHeight - 36));

        if (Math.Abs(IdmVideoBadgePopup.HorizontalOffset - targetX) >= 2.0)
            IdmVideoBadgePopup.HorizontalOffset = targetX;
        if (Math.Abs(IdmVideoBadgePopup.VerticalOffset - targetY) >= 2.0)
            IdmVideoBadgePopup.VerticalOffset = targetY;
        if (!IdmVideoBadgePopup.IsOpen)
            IdmVideoBadgePopup.IsOpen = true;
    }

    private void IdmVideoBadgeClose_Click(object sender, RoutedEventArgs e)
    {
        var url = ActiveTab?.CurrentUrl;
        if (!string.IsNullOrWhiteSpace(url)) _idmDismissedUrls.Add(url);
        IdmVideoBadgePopup.IsOpen = false;
    }

    private async void IdmVideoBadgeBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        var menu = new ContextMenu();
        var url = tab.CurrentUrl ?? "";
        var pageTitle = string.IsNullOrWhiteSpace(tab.CurrentTitle) ? "Video" : tab.CurrentTitle;
        var pageUa = tab.GetEffectiveUserAgent();

        async Task<IdmRequestContext> BuildCtxAsync(string targetUrl, string? refUrl)
        {
            var streamCookies = await tab.GetCookieHeaderAsync(targetUrl);
            if (string.IsNullOrEmpty(streamCookies)) streamCookies = await tab.GetCookieHeaderAsync(url);
            var ctx = new IdmRequestContext
            {
                Url = targetUrl,
                Referer = string.IsNullOrWhiteSpace(refUrl) ? url : refUrl,
                UserAgent = pageUa,
                Cookie = streamCookies,
                CookieHost = IdmRequestContext.HostOf(targetUrl),
                BrowserFetchAsync = (u, ct) => tab.FetchBytesViaBrowserAsync(u, ct),
                PreferredSubLangs = string.IsNullOrWhiteSpace(App.Settings.Data.SubtitleLangs) ? "tr,en" : App.Settings.Data.SubtitleLangs,
                IncludeSubtitles = true
            };
            foreach (var kv in tab.GetCachedHlsPlaylistsSnapshot())
                ctx.CachedPlaylists[kv.Key] = kv.Value;
            foreach (var sub in tab.CapturedVideos.Where(v => v.StreamType == "SUB"))
            {
                if (!string.IsNullOrWhiteSpace(sub.Url) && !ctx.SubtitleCandidates.Any(x => x.Url.Equals(sub.Url, StringComparison.OrdinalIgnoreCase)))
                    ctx.SubtitleCandidates.Add(new IdmSubtitleCandidate(sub.Url, sub.Title, "", string.IsNullOrWhiteSpace(sub.Referer) ? ctx.Referer : sub.Referer));
            }
            return ctx;
        }

        void OpenDownloadsTabAfterStart()
        {
            if (App.Settings.Data.MediaCenterAutoOpenOnDownload)
                MediaCenterPane.Visibility = Visibility.Visible;
            ShowQuickToast("IDM indirmesi başlatıldı.");
        }

        // 1. YouTube direct quality choices (always muxes video + audio into a single MP4!)
        bool isYt = SponsorBlockService.ExtractYouTubeVideoId(url) != null;
        if (isYt)
        {
            foreach (var (lbl, q, audio) in new[]
            {
                ("En İyi Kalite — Ses + Görüntü (MP4)", "best", false),
                ("1080p Full HD — Ses + Görüntü (MP4)", "1080", false),
                ("720p HD — Ses + Görüntü (MP4)", "720", false),
                ("480p — Ses + Görüntü (MP4)", "480", false),
                ("Sadece Ses (MP3)", "best", true)
            })
            {
                var qCap = q; var aCap = audio;
                var mi = new MenuItem { Header = $"◈ {lbl}" };
                mi.Click += (_, _) =>
                {
                    _downloads.StartVideoDownload(url, pageTitle, url, audioOnly: aCap, quality: qCap);
                    OpenDownloadsTabAfterStart();
                };
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
        }

        // 2. Direct MP4 / WebM streams (skip raw video-only googlevideo.com chunks on YouTube; auto-mux if separate audio track is captured!)
        var directStreams = tab.CapturedVideos
            .Where(m => m.StreamType is "MP4" or "WEBM" or "VIDEO")
            .Where(m => !isYt || !m.Url.Contains("googlevideo.com", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.SizeBytes)
            .Take(6)
            .ToList();
        var pairedAudio = tab.CapturedVideos
            .Where(m => m.StreamType is "AUDIO" or "MP3")
            .OrderByDescending(m => m.SizeBytes)
            .FirstOrDefault();

        foreach (var st in directStreams)
        {
            var captured = st;
            var sizeTxt = st.SizeBytes > 0 ? $" • {DownloadService.FormatBytes(st.SizeBytes)}" : "";
            bool looksSplitVideo = pairedAudio != null &&
                (st.Url.Contains("DASH_", StringComparison.OrdinalIgnoreCase) ||
                 st.Url.Contains("video", StringComparison.OrdinalIgnoreCase) ||
                 st.Url.Contains("avc1", StringComparison.OrdinalIgnoreCase));
            var mi = new MenuItem
            {
                Header = looksSplitVideo
                    ? $"IDM İndir — Ses + Görüntü Birleşik ({st.StreamType}{sizeTxt})"
                    : $"IDM Hızlı İndir ({st.StreamType}{sizeTxt})"
            };
            mi.Click += async (_, _) =>
            {
                if (looksSplitVideo && pairedAudio != null)
                {
                    var vCook = await tab.GetCookieHeaderAsync(captured.Url);
                    var aCook = await tab.GetCookieHeaderAsync(pairedAudio.Url);
                    _downloads.StartMuxedAvDownload(captured.Url, pairedAudio.Url, pageTitle, captured.Referer, pageUa, vCook, aCook);
                }
                else
                {
                    var c = await BuildCtxAsync(captured.Url, captured.Referer);
                    _downloads.StartIdmDirectDownload(c, pageTitle, "MP4");
                }
                OpenDownloadsTabAfterStart();
            };
            menu.Items.Add(mi);
        }

        // 3. HLS (.m3u8) / DASH (.mpd) streams — Native IDM HLS Engine (parallel segments + AES-128 + separate audio muxing!)
        var hlsStreams = tab.CapturedVideos
            .Where(m => m.StreamType is "HLS" or "DASH")
            .Take(3)
            .ToList();
        foreach (var hls in hlsStreams)
        {
            var captured = hls;
            if (hls.StreamType == "HLS")
            {
                var hlsCook = await tab.GetCookieHeaderAsync(hls.Url);
                var variants = await _downloads.ParseHlsVariantsAsync(hls.Url, hls.Referer, hlsCook);
                if (variants.Count > 0)
                {
                    foreach (var v in variants.Take(5))
                    {
                        var vCap = v;
                        var mi = new MenuItem { Header = $"◈ {v.Label} — Ses + Görüntü (MP4)" };
                        mi.Click += async (_, _) =>
                        {
                            var c = await BuildCtxAsync(captured.Url, captured.Referer);
                            _downloads.StartIdmHlsDownload(c, pageTitle, targetHeight: vCap.Height);
                            OpenDownloadsTabAfterStart();
                        };
                        menu.Items.Add(mi);
                    }
                    continue;
                }
                var mHlsBest = new MenuItem { Header = "◈ HLS — En İyi Kalite Ses + Görüntü (MP4)" };
                mHlsBest.Click += async (_, _) =>
                {
                    var c = await BuildCtxAsync(captured.Url, captured.Referer);
                    _downloads.StartIdmHlsDownload(c, pageTitle, targetHeight: 0);
                    OpenDownloadsTabAfterStart();
                };
                menu.Items.Add(mHlsBest);
                continue;
            }
            var mRaw = new MenuItem { Header = $"◈ {hls.StreamType} — Ses + Görüntü (MP4)" };
            mRaw.Click += (_, _) =>
            {
                _downloads.StartVideoDownload(captured.Url, pageTitle, captured.Referer, audioOnly: false, quality: "best");
                OpenDownloadsTabAfterStart();
            };
            menu.Items.Add(mRaw);
        }

        if (menu.Items.Count == 0)
        {
            var mFallback = new MenuItem { Header = "Sayfadaki Videoyu Tara ve İndir" };
            mFallback.Click += (_, _) =>
            {
                _downloads.StartVideoDownload(url, pageTitle, url, audioOnly: false, quality: "best");
                OpenDownloadsTabAfterStart();
            };
            menu.Items.Add(mFallback);
        }

        menu.Items.Add(new Separator());
        var mOpenPanel = new MenuItem { Header = "Medya Merkezini Aç" };
        mOpenPanel.Click += (_, _) => MediaCenterPane.Visibility = Visibility.Visible;
        menu.Items.Add(mOpenPanel);

        var mDisableBadge = new MenuItem { Header = "✕ Bu Rozeti Tamamen Kapat (Ayarlardan Açılabilir)" };
        mDisableBadge.Click += (_, _) =>
        {
            App.Settings.Data.ShowIdmVideoBadge = false;
            App.Settings.Save();
            foreach (var w in App.OpenWindows) w.UpdateIdmVideoBadge();
            ShowQuickToast("Yüzen video indirme rozeti kapatıldı (Ayarlar → Video & Altyazı'dan açabilirsin).");
        };
        menu.Items.Add(mDisableBadge);

        menu.PlacementTarget = IdmVideoBadgeBtn;
        menu.IsOpen = true;
    }

    private void IdmAddUrlDownload_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Owner = this,
            Title = "Aether IDM — Yeni Doğrudan İndirme",
            Width = 460, Height = 200,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = "İndirilecek dosya, MP4, HLS (.m3u8) veya YouTube bağlantısı:", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });
        var tbUrl = new TextBox
        {
            Height = 32, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 12),
            Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        try
        {
            var clip = Clipboard.GetText()?.Trim();
            if (!string.IsNullOrEmpty(clip) && clip.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                tbUrl.Text = clip;
        }
        catch { }
        sp.Children.Add(tbUrl);

        var startBtn = new Button
        {
            Style = (Style)Application.Current.Resources["PillButton"],
            Content = "IDM Hızlandırıcı ile İndir", Height = 34, FontWeight = FontWeights.SemiBold,
            Background = (Brush)Application.Current.Resources["Accent1Brush"], Foreground = Brushes.White, BorderThickness = new Thickness(0)
        };
        startBtn.Click += async (_, _) =>
        {
            var u = tbUrl.Text.Trim();
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            var cookies = ActiveTab != null ? await ActiveTab.GetCookieHeaderAsync(u) : "";
            var ctx = new IdmRequestContext { Url = u, Referer = ActiveTab?.CurrentUrl ?? u, Cookie = cookies, CookieHost = IdmRequestContext.HostOf(u) };
            if (IdmHlsDownloader.LooksLikeHls(u))
                _downloads.StartIdmHlsDownload(ctx, "Video", targetHeight: 0);
            else if (u.Contains(".mpd", StringComparison.OrdinalIgnoreCase) ||
                     u.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                     u.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) ||
                     u.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
                _downloads.StartVideoDownload(u, "Video", u, audioOnly: false, quality: "best");
            else
                _downloads.StartIdmDirectDownload(ctx, "", "Diğer");
            dlg.Close();
        };
        sp.Children.Add(startBtn);
        dlg.Content = sp;
        dlg.ShowDialog();
    }

    // ------------------------------------------------------------------
    // Tab & Recently Closed Tabs Quick Search (Ctrl+Shift+A)
    // ------------------------------------------------------------------
    private void OpenTabAndClosedSearchDialog()
    {
        var dlg = new Window
        {
            Owner = this,
            Title = "◈ Sekme & Kapatılan Sekme Arama (Ctrl+Shift+A)",
            Width = 540,
            Height = 470,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White
        };

        var root = new DockPanel { Margin = new Thickness(16) };
        var searchBox = new TextBox
        {
            Height = 34, Padding = new Thickness(10, 6, 10, 6), FontSize = 13,
            Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"], BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(searchBox, Dock.Top);
        root.Children.Add(searchBox);

        var list = new ListBox
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            Foreground = Brushes.White,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        root.Children.Add(list);

        void Populate(string q)
        {
            list.Items.Clear();
            var filter = (q ?? "").Trim();
            bool Match(string a, string b) =>
                string.IsNullOrEmpty(filter) ||
                a.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                b.Contains(filter, StringComparison.OrdinalIgnoreCase);

            var openMatches = _tabs
                .Select((t, i) => (Tab: t, Idx: i))
                .Where(x => Match(x.Tab.CurrentTitle ?? "", x.Tab.CurrentUrl ?? ""))
                .ToList();
            if (openMatches.Count > 0)
            {
                list.Items.Add(new ListBoxItem { Content = $"AÇIK SEKMELER ({openMatches.Count})", IsEnabled = false, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Padding = new Thickness(8, 6, 8, 3) });
                foreach (var (t, i) in openMatches)
                {
                    int idxCap = i;
                    var host = Uri.TryCreate(t.CurrentUrl, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
                    var sp = new StackPanel();
                    sp.Children.Add(new TextBlock { Text = (i == _activeIndex ? "● " : "") + (t.CurrentTitle ?? "Yeni Sekme"), FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
                    if (!string.IsNullOrEmpty(host))
                        sp.Children.Add(new TextBlock { Text = host + (string.IsNullOrEmpty(t.GroupName) ? "" : $"  •  Grup: {t.GroupName}"), FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)) });
                    list.Items.Add(new ListBoxItem { Content = sp, Tag = (Action)(() => { SwitchToTab(idxCap); dlg.Close(); }), Padding = new Thickness(10, 6, 10, 6) });
                }
            }

            var closedMatches = _closedTabsHistory
                .Where(x => Match(x.Title, x.Url))
                .Take(20)
                .ToList();
            if (closedMatches.Count > 0)
            {
                list.Items.Add(new ListBoxItem { Content = $"SON KAPATILANLAR ({closedMatches.Count})", IsEnabled = false, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Padding = new Thickness(8, 10, 8, 3) });
                foreach (var c in closedMatches)
                {
                    var urlCap = c.Url;
                    var sp = new StackPanel();
                    sp.Children.Add(new TextBlock { Text = "↺ " + c.Title, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), TextTrimming = TextTrimming.CharacterEllipsis });
                    sp.Children.Add(new TextBlock { Text = $"{c.Url}  •  {c.ClosedAt:HH:mm}", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)), TextTrimming = TextTrimming.CharacterEllipsis });
                    list.Items.Add(new ListBoxItem { Content = sp, Tag = (Action)(() => { AddNewTab(urlCap, switchTo: true); dlg.Close(); }), Padding = new Thickness(10, 5, 10, 5) });
                }
            }
        }

        void ActivateSelected()
        {
            if (list.SelectedItem is ListBoxItem li && li.Tag is Action act) act();
        }

        searchBox.TextChanged += (_, _) => Populate(searchBox.Text);
        searchBox.PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; }
            else if (ke.Key == Key.Enter)
            {
                var first = list.Items.OfType<ListBoxItem>().FirstOrDefault(x => x.Tag is Action);
                if (first != null) { list.SelectedItem = first; ActivateSelected(); ke.Handled = true; }
            }
            else if (ke.Key == Key.Down) { list.Focus(); ke.Handled = true; }
        };
        list.MouseDoubleClick += (_, _) => ActivateSelected();
        list.MouseLeftButtonUp += (_, _) => ActivateSelected();
        list.PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ActivateSelected(); ke.Handled = true; }
            else if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; }
        };

        Populate("");
        dlg.Content = root;
        dlg.Loaded += (_, _) => searchBox.Focus();
        dlg.ShowDialog();
    }

    // ------------------------------------------------------------------
    // 1-Click Profile Backup & Restore (.aetherbackup)
    // ------------------------------------------------------------------
    private void ExportAetherProfileBackup()
    {
        var sd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Aether Profil Yedeğini Kaydet",
            Filter = "Aether Profil Yedeği (*.aetherbackup)|*.aetherbackup",
            FileName = $"Aether_Backup_{DateTime.Now:yyyyMMdd_HHmm}.aetherbackup"
        };
        if (sd.ShowDialog(this) != true) return;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(App.Settings.Data, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(sd.FileName, json);
            ShowQuickToast("Profil yedeği kaydedildi (.aetherbackup).");
            App.ActivityLog.Log("BACKUP", "SUCCESS", $"Profil yedeği dışa aktarıldı: {sd.FileName}");
        }
        catch (Exception ex) { MessageBox.Show($"Yedek kaydedilemedi: {ex.Message}", "Profil Yedeği"); }
    }

    private void ImportAetherProfileBackup()
    {
        var od = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Aether Profil Yedeğini Geri Yükle",
            Filter = "Aether Profil Yedeği (*.aetherbackup;*.json)|*.aetherbackup;*.json"
        };
        if (od.ShowDialog(this) != true) return;
        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(od.FileName));
            if (parsed == null) { MessageBox.Show("Geçersiz yedek dosyası.", "Profil Yedeği"); return; }
            File.WriteAllText(App.Settings.SettingsPath, File.ReadAllText(od.FileName));
            App.Settings.Load();
            App.ApplyTheme(App.Settings.Data.Theme);
            RebuildBookmarksBar();
            UpdateWorkspaceButton();
            UpdateModeButton();
            RefreshOpenNewTabs();
            ShowQuickToast("Profil yedeği geri yüklendi.");
            App.ActivityLog.Log("BACKUP", "SUCCESS", $"Profil yedeği içe aktarıldı: {od.FileName}");
        }
        catch (Exception ex) { MessageBox.Show($"Yedek yüklenemedi: {ex.Message}", "Profil Yedeği"); }
    }

    private void UpdateVersionBadge(string status, string? remoteTag = null, int? progressPct = null)
    {
        try
        {
            var cur = GitHubUpdateService.GetInstalledAppVersion();
            if (VersionBadgeText != null)
            {
                VersionBadgeText.Text = status switch
                {
                    "downloading" => progressPct.HasValue ? $"v{cur} • %{progressPct.Value}" : $"v{cur} • …",
                    "update_available" or "ready" when !string.IsNullOrWhiteSpace(remoteTag) => $"v{cur} → {remoteTag}",
                    _ => $"v{cur}"
                };
            }
            if (VersionStatusDot != null)
            {
                VersionStatusDot.Fill = status switch
                {
                    "ready" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129)),
                    "update_available" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(249, 115, 22)),
                    "downloading" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(168, 85, 247)),
                    "checking" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)),
                    "error" => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(234, 179, 8)),
                    _ => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153))
                };
            }
            if (VersionBadgeBtn != null)
            {
                VersionBadgeBtn.ToolTip = status switch
                {
                    "ready" => $"Aether {remoteTag} indirildi ve hazır!\nSekmeleriniz korunarak anında güncellemek için tıklayın",
                    "downloading" => $"Aether {remoteTag} arka planda indiriliyor (%{progressPct ?? 0})...",
                    "update_available" => $"Mevcut Sürüm: v{cur}  •  Yeni Sürüm: {remoteTag}\nArka planda indirmek için tıklayın",
                    "checking" => $"Mevcut Sürüm: v{cur}  •  GitHub kontrol ediliyor...",
                    _ => string.IsNullOrWhiteSpace(remoteTag)
                        ? $"Mevcut Sürüm: v{cur}  •  Güncel\nGitHub güncellemesi kontrol etmek için tıklayın"
                        : $"Mevcut Sürüm: v{cur}  •  Güncel (GitHub: {remoteTag})\nTekrar kontrol etmek için tıklayın"
                };
            }
        }
        catch { }
    }

    private GitHubReleaseInfo? _pendingRelease;
    private StagedUpdateInfo? _stagedUpdate;
    private bool _isStagingUpdate;

    private void ShowStagedUpdateReadyUi(StagedUpdateInfo staged)
    {
        UpdateVersionBadge("ready", staged.TagVersion);
        UpdateBannerText.Text = $"Aether {staged.TagVersion} indirildi ve doğrulandı — sekmeleriniz korunarak anında güncellenecek.";
        UpdatePillBtn.Content = $"Yeniden Başlat ({staged.TagVersion})";
        UpdatePillBtn.IsEnabled = true;
        UpdatePillBtn.Visibility = Visibility.Visible;
        if (_isWebFullscreen)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            if (staged.TagVersion != _fsNotifiedSignature)
            {
                _fsNotifiedSignature = staged.TagVersion;
                ShowFullscreenUpdateToast();
            }
        }
        else
        {
            UpdateBanner.Visibility = Visibility.Visible;
        }
    }

    private void VersionBadgeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_stagedUpdate != null)
        {
            _ = ApplyStagedUpdateAndRestartAsync(_stagedUpdate);
            return;
        }
        if (_pendingRelease != null && !_isStagingUpdate)
        {
            _ = StageAndPrepareReleaseAsync(_pendingRelease, autoApplyAfterStage: false);
            return;
        }
        _ = CheckGitHubUpdatesAsync(manual: true);
    }

    private async Task StageAndPrepareReleaseAsync(GitHubReleaseInfo rel, bool autoApplyAfterStage)
    {
        if (_isStagingUpdate || _isUpdating) return;
        _isStagingUpdate = true;
        try
        {
            UpdateVersionBadge("downloading", rel.TagVersion, 0);
            int lastPct = -10;
            var (ok, staged, err) = await GitHubUpdateService.StageInPlaceUpdateAsync(rel, pct =>
            {
                if (pct - lastPct >= 8 || pct == 100)
                {
                    lastPct = pct;
                    Dispatcher.BeginInvoke(() =>
                    {
                        UpdateVersionBadge("downloading", rel.TagVersion, pct);
                        if (UpdateBanner.Visibility == Visibility.Visible)
                            UpdateBannerText.Text = $"Aether {rel.TagVersion} arka planda indiriliyor ve doğrulanıyor: %{pct}";
                    });
                }
            });

            if (ok && staged != null)
            {
                _stagedUpdate = staged;
                _hasPendingUpdate = true;
                ShowStagedUpdateReadyUi(staged);
                App.ActivityLog.Log("UPDATE", "SUCCESS", $"Aether {staged.TagVersion} arka planda indirildi ve doğrulandı (v{staged.VerifiedFileVersion}).");
                if (autoApplyAfterStage)
                {
                    await ApplyStagedUpdateAndRestartAsync(staged);
                }
                else
                {
                    ShowQuickToast($"Aether {staged.TagVersion} hazır — uygulamak için 'Yeniden Başlat'a tıklayın.");
                }
            }
            else
            {
                UpdateVersionBadge("update_available", rel.TagVersion);
                App.ActivityLog.Log("UPDATE", "WARN", $"Arka plan güncelleme hazırlanamadı ({rel.TagVersion}): {err}");
                if (autoApplyAfterStage)
                    ShowQuickToast($"Güncelleme indirilemedi: {err}");
            }
        }
        catch (Exception ex)
        {
            UpdateVersionBadge("update_available", rel.TagVersion);
            App.ActivityLog.Log("UPDATE", "ERROR", $"Güncelleme hatası: {ex.Message}");
        }
        finally
        {
            _isStagingUpdate = false;
        }
    }

    private async Task ApplyStagedUpdateAndRestartAsync(StagedUpdateInfo staged)
    {
        if (_isUpdating) return;
        _isUpdating = true;
        try
        {
            UpdateBannerText.Text = $"Aether {staged.TagVersion} uygulanıyor — sekmeler kaydediliyor...";
            UpdatePillBtn.Content = "Uygulanıyor...";
            UpdatePillBtn.IsEnabled = false;

            // Persist ALL open non-private windows' tabs combined into a single session.json before shutting down!
            PersistCombinedSessionAcrossAllWindows();
            App.Settings.Save();

            bool launched = GitHubUpdateService.LaunchAtomicInPlaceSwap(staged);
            if (!launched)
            {
                _isUpdating = false;
                UpdatePillBtn.Content = $"Yeniden Başlat ({staged.TagVersion})";
                UpdatePillBtn.IsEnabled = true;
                ShowQuickToast("Güncelleme uygulayıcısı başlatılamadı.");
                return;
            }

            await Task.Delay(220);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _isUpdating = false;
            UpdatePillBtn.Content = $"Yeniden Başlat ({staged.TagVersion})";
            UpdatePillBtn.IsEnabled = true;
            ShowQuickToast($"Güncelleme hatası: {ex.Message}");
        }
    }

    private async Task CheckGitHubUpdatesAsync(bool manual = false)
    {
        if (_isStagingUpdate || _isUpdating) return;
        if (_stagedUpdate != null && !manual)
        {
            ShowStagedUpdateReadyUi(_stagedUpdate);
            return;
        }

        if (manual) UpdateVersionBadge("checking");
        var rawRepo = App.Settings.Data.GitHubUpdateRepo;
        var slug = GitHubUpdateService.NormalizeRepoSlug(rawRepo);
        var check = await GitHubUpdateService.CheckLatestReleaseDetailedAsync(slug, bypassETag: manual);
        if (check.Status == "no_repo")
        {
            UpdateVersionBadge("up_to_date");
            if (manual)
                ShowQuickToast("GitHub repo adı ayarlı değil (Ayarlar → Sürüm Geçmişi'nden ekle).");
            return;
        }
        if (check.Status != "update_available" || check.Release == null)
        {
            if (_stagedUpdate == null)
            {
                _pendingRelease = null;
                UpdateVersionBadge(check.Status == "error" ? "error" : "up_to_date", check.Release?.TagVersion);
            }
            if (manual) ShowQuickToast(check.Message);
            return;
        }

        var rel = check.Release;
        _pendingRelease = rel;
        _hasPendingUpdate = true;

        // If this exact version is already staged & verified on disk, show Ready immediately!
        var existingStaged = GitHubUpdateService.TryGetValidStagedUpdate(rel.TagVersion);
        if (existingStaged != null)
        {
            _stagedUpdate = existingStaged;
            ShowStagedUpdateReadyUi(existingStaged);
            if (manual) ShowQuickToast($"Aether {existingStaged.TagVersion} zaten indirildi — uygulamak için 'Yeniden Başlat'a tıklayın.");
            return;
        }

        // Automatically stage (download + extract + verify in pure C#) silently in the background!
        if (manual) ShowQuickToast($"Yeni sürüm bulundu ({rel.TagVersion}) — arka planda indiriliyor...");
        await StageAndPrepareReleaseAsync(rel, autoApplyAfterStage: false);
    }

    private void ImportChromiumBookmarks()
    {
        try
        {
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var sources = new (string Name, string Path)[]
            {
                ("Chrome", Path.Combine(localApp, "Google", "Chrome", "User Data", "Default", "Bookmarks")),
                ("Edge", Path.Combine(localApp, "Microsoft", "Edge", "User Data", "Default", "Bookmarks")),
                ("Brave", Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Bookmarks"))
            };

            var existingUrls = new HashSet<string>(
                App.Settings.Data.Bookmarks.Select(b => b.Url ?? ""),
                StringComparer.OrdinalIgnoreCase);

            int added = 0;
            var foundBrowsers = new List<string>();

            void WalkNode(System.Text.Json.JsonElement el)
            {
                if (el.ValueKind != System.Text.Json.JsonValueKind.Object) return;
                if (el.TryGetProperty("type", out var tp) && tp.GetString() == "url")
                {
                    var url = el.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                    var title = el.TryGetProperty("name", out var np) ? (np.GetString() ?? url) : url;
                    if (!string.IsNullOrWhiteSpace(url) &&
                        (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
                        existingUrls.Add(url))
                    {
                        App.Settings.Data.Bookmarks.Add(new BookmarkItem { Title = title, Url = url });
                        added++;
                    }
                    return;
                }
                if (el.TryGetProperty("children", out var ch) && ch.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var child in ch.EnumerateArray()) WalkNode(child);
                }
            }

            foreach (var src in sources)
            {
                if (!File.Exists(src.Path)) continue;
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(src.Path));
                    if (doc.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        foreach (var prop in roots.EnumerateObject())
                            WalkNode(prop.Value);
                        foundBrowsers.Add(src.Name);
                    }
                }
                catch { }
            }

            if (added > 0)
            {
                App.Settings.Save();
                RebuildBookmarksBar();
                ShowQuickToast($"{string.Join(", ", foundBrowsers)} üzerinden {added} yeni yer imi içe aktarıldı.");
                App.ActivityLog.Log("BOOKMARKS", "IMPORT", $"{string.Join(", ", foundBrowsers)} -> {added} yeni yer imi");
            }
            else if (foundBrowsers.Count > 0)
            {
                ShowQuickToast($"{string.Join(", ", foundBrowsers)} yer imleri zaten güncel.");
            }
            else
            {
                ShowQuickToast("Chrome, Edge veya Brave yer imi dosyası bulunamadı.");
            }
        }
        catch (Exception ex)
        {
            ShowQuickToast($"Yer imi içe aktarma hatası: {ex.Message}");
        }
    }

    private Window? _browserModesStudioWin;

    private void OpenBrowserModesManagerDialog()
    {
        if (_browserModesStudioWin != null && _browserModesStudioWin.IsLoaded)
        {
            if (_browserModesStudioWin.WindowState == WindowState.Minimized)
                _browserModesStudioWin.WindowState = WindowState.Normal;
            _browserModesStudioWin.Activate();
            _browserModesStudioWin.Focus();
            return;
        }

        static SolidColorBrush SafeBrush(string hex, string fallback = "#7C3AED")
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallback)); }
        }

        var dlg = new Window
        {
            Owner = this,
            Title = "Aether — Tarayıcı Modları Stüdyosu",
            Width = 790,
            Height = 620,
            MinWidth = 720,
            MinHeight = 540,
            ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Foreground = Brushes.White
        };
        dlg.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        _browserModesStudioWin = dlg;
        dlg.Closed += (_, _) => _browserModesStudioWin = null;

        var root = new Grid { Margin = new Thickness(18) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: header + mode list + New Mode + Reset to Defaults
        var leftDock = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };

        var leftHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        leftHeader.Children.Add(new TextBlock
        {
            Text = "Özel Modlarım",
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        var countBadge = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        var countLbl = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)) };
        countBadge.Child = countLbl;
        DockPanel.SetDock(countBadge, Dock.Right);
        leftHeader.Children.Add(countBadge);
        DockPanel.SetDock(leftHeader, Dock.Top);
        leftDock.Children.Add(leftHeader);

        var leftFooter = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var newModeBtn = new Button
        {
            Style = (Style)Application.Current.Resources["PillButton"],
            Content = "+ Yeni Mod Oluştur",
            Height = 34,
            Margin = new Thickness(0, 0, 0, 8),
            Background = (Brush)Application.Current.Resources["Accent1Brush"],
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold
        };
        var resetDefaultsBtn = new Button
        {
            Style = (Style)Application.Current.Resources["PillButton"],
            Content = "↺ Varsayılan Ayarlara Dön",
            Height = 32,
            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            ToolTip = "Aktif modu kapatır ve tarayıcıyı varsayılan tema ile ayarlara sıfırlar"
        };
        leftFooter.Children.Add(newModeBtn);
        leftFooter.Children.Add(resetDefaultsBtn);
        DockPanel.SetDock(leftFooter, Dock.Bottom);
        leftDock.Children.Add(leftFooter);

        var modeList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            Padding = new Thickness(4)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(modeList, ScrollBarVisibility.Disabled);
        var modeListBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Child = modeList
        };
        modeListBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        modeListBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        leftDock.Children.Add(modeListBorder);
        Grid.SetColumn(leftDock, 0);
        root.Children.Add(leftDock);

        // Right: editor scroll
        var editorScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var editorPanel = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
        editorScroll.Content = editorPanel;
        Grid.SetColumn(editorScroll, 1);
        root.Children.Add(editorScroll);

        BrowserModeDef? selectedMode = App.Settings.GetActiveBrowserMode() ?? App.Settings.Data.BrowserModes.FirstOrDefault();
        bool suppressSelect = false;

        Border MakeInputBox(TextBox tb, Thickness margin = default)
        {
            tb.Background = Brushes.Transparent;
            tb.BorderThickness = new Thickness(0);
            tb.Foreground = Brushes.White;
            tb.CaretBrush = Brushes.White;
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            var b = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Height = tb.Height > 0 ? tb.Height : 34,
                Margin = margin,
                Child = tb
            };
            b.SetResourceReference(Border.BackgroundProperty, "BgBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            tb.GotKeyboardFocus += (_, _) => b.SetResourceReference(Border.BorderBrushProperty, "AccentBrightBrush");
            tb.LostKeyboardFocus += (_, _) => b.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return b;
        }

        Border MakeCard(string heading, UIElement body)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = heading,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(0, 0, 0, 10)
            });
            sp.Children.Add(body);
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 12),
                Child = sp
            };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return card;
        }

        void PopulateList(string? selectId = null)
        {
            suppressSelect = true;
            try
            {
                modeList.Items.Clear();
                countLbl.Text = $"{App.Settings.Data.BrowserModes.Count} mod";
                var activeId = App.Settings.Data.ActiveBrowserModeId ?? "";

            foreach (var m in App.Settings.Data.BrowserModes)
            {
                bool isAct = m.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
                var th = SettingsService.GetTheme(SettingsService.ThemeExists(m.Theme) ? m.Theme : App.Settings.Data.Theme);

                var itemGrid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                    Background = SafeBrush(th.AccentBright),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Grid.SetColumn(dot, 0);
                itemGrid.Children.Add(dot);

                var txtStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                txtStack.Children.Add(new TextBlock
                {
                    Text = $"{m.Icon} {m.Name}",
                    Foreground = isAct ? (Brush)Application.Current.Resources["AccentBrightBrush"] : Brushes.White,
                    FontWeight = isAct ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var subText = string.IsNullOrWhiteSpace(m.Theme) ? "Mevcut Temayı Koru" : m.Theme;
                txtStack.Children.Add(new TextBlock
                {
                    Text = subText,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    FontSize = 10.5,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(txtStack, 1);
                itemGrid.Children.Add(txtStack);

                if (isAct)
                {
                    var badge = new Border
                    {
                        Background = SafeBrush(th.Accent1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(6, 2, 6, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6, 0, 0, 0),
                        Child = new TextBlock { Text = "AKTİF", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White }
                    };
                    Grid.SetColumn(badge, 2);
                    itemGrid.Children.Add(badge);
                }

                var li = new ListBoxItem
                {
                    Content = itemGrid,
                    Tag = m,
                    Padding = new Thickness(8, 7, 8, 7),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                modeList.Items.Add(li);
                if (m.Id.Equals(selectId ?? selectedMode?.Id, StringComparison.OrdinalIgnoreCase))
                    modeList.SelectedItem = li;
            }
            }
            finally { suppressSelect = false; }
        }

        void RenderEditor(BrowserModeDef? m)
        {
            editorPanel.Children.Clear();
            if (m == null)
            {
                var emptyCard = new Border
                {
                    Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                    BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(28),
                    Margin = new Thickness(0, 20, 0, 0)
                };
                var es = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                es.Children.Add(new TextBlock { Text = "✧", FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"] });
                es.Children.Add(new TextBlock { Text = "Henüz bir özel mod seçili değil", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 6) });
                es.Children.Add(new TextBlock { Text = "Sol alttaki '+ Yeni Mod Oluştur' butonuna tıklayarak kendine özel tema, çalışma alanı, performans ve odak kuralları içeren modlar yaratabilirsin.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 12.5, MaxWidth = 380 });
                emptyCard.Child = es;
                editorPanel.Children.Add(emptyCard);
                return;
            }

            bool isActive = m.Id.Equals(App.Settings.Data.ActiveBrowserModeId, StringComparison.OrdinalIgnoreCase);
            var previewTheme = SettingsService.GetTheme(SettingsService.ThemeExists(m.Theme) ? m.Theme : App.Settings.Data.Theme);

            // Live Preview Banner
            var banner = new Border
            {
                Background = SafeBrush(previewTheme.Surface),
                BorderBrush = SafeBrush(previewTheme.AccentBright),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var bannerDock = new DockPanel();
            var toggleActiveBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = isActive ? "✕ Modu Kapat" : "▸ Aktif Et",
                Height = 32,
                Padding = new Thickness(14, 0, 14, 0),
                Background = isActive ? (Brush)Application.Current.Resources["CardBrush"] : SafeBrush(previewTheme.Accent1),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(isActive ? 1 : 0),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(toggleActiveBtn, Dock.Right);
            toggleActiveBtn.Click += (_, _) =>
            {
                if (isActive) DeactivateBrowserMode();
                else ApplyBrowserMode(m.Id);
                PopulateList(m.Id);
                RenderEditor(m);
            };
            bannerDock.Children.Add(toggleActiveBtn);

            var bannerTitle = new TextBlock
            {
                Text = $"{m.Icon} {m.Name}",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            };
            var bannerSub = new TextBlock
            {
                Text = (isActive ? "● Şu an aktif  •  " : "Pasif  •  ") + (string.IsNullOrWhiteSpace(m.Theme) ? "Mevcut Temayı Koru" : $"Tema: {m.Theme}"),
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                Margin = new Thickness(0, 3, 0, 0)
            };
            var bannerLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bannerLeft.Children.Add(bannerTitle);
            bannerLeft.Children.Add(bannerSub);
            bannerDock.Children.Add(bannerLeft);
            banner.Child = bannerDock;
            editorPanel.Children.Add(banner);

            // Card 1: Identity & Appearance
            var idPanel = new StackPanel();
            var nameGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var iconBox = new TextBox
            {
                Text = m.Icon, Height = 34, Padding = new Thickness(4, 0, 4, 0),
                TextAlignment = TextAlignment.Center, FontSize = 15
            };
            var nameBox = new TextBox
            {
                Text = m.Name, Height = 34, Padding = new Thickness(10, 0, 10, 0), FontSize = 13
            };
            iconBox.TextChanged += (_, _) => bannerTitle.Text = $"{(string.IsNullOrWhiteSpace(iconBox.Text) ? "✧" : iconBox.Text.Trim())} {(string.IsNullOrWhiteSpace(nameBox.Text) ? "Özel Mod" : nameBox.Text)}";
            nameBox.TextChanged += (_, _) => bannerTitle.Text = $"{(string.IsNullOrWhiteSpace(iconBox.Text) ? "✧" : iconBox.Text.Trim())} {(string.IsNullOrWhiteSpace(nameBox.Text) ? "Özel Mod" : nameBox.Text)}";
            var iconWrap = MakeInputBox(iconBox, new Thickness(0, 0, 8, 0));
            var nameWrap = MakeInputBox(nameBox);
            Grid.SetColumn(iconWrap, 0); Grid.SetColumn(nameWrap, 1);
            nameGrid.Children.Add(iconWrap); nameGrid.Children.Add(nameWrap);
            idPanel.Children.Add(nameGrid);

            // Quick icon chips
            var chipWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var ic in new[] { "◈", "⟐", "❖", "✧", "☾", "◈", "◎", "◈", "♫", "◈" })
            {
                var glyph = ic;
                var chip = new Button
                {
                    Style = (Style)Application.Current.Resources["PillButton"],
                    Content = glyph, Width = 30, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 4),
                    FontSize = 12
                };
                chip.Click += (_, _) => { iconBox.Text = glyph; bannerTitle.Text = $"{glyph} {nameBox.Text}"; };
                chipWrap.Children.Add(chip);
            }
            idPanel.Children.Add(chipWrap);

            // Theme + Workspace 2-column row
            var twGrid = new Grid();
            twGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            twGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            twGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var themeCol = new StackPanel();
            themeCol.Children.Add(new TextBlock { Text = "Mod Teması", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
            var themeCombo = new ComboBox
            {
                Height = 32,
                Background = (Brush)Application.Current.Resources["BgBrush"], Foreground = Brushes.White,
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
            };
            themeCombo.Items.Add("Mevcut Temayı Koru");
            foreach (var tk in SettingsService.Themes.Keys) themeCombo.Items.Add(tk);
            foreach (var ct in App.Settings.Data.CustomThemes)
                if (!SettingsService.Themes.ContainsKey(ct.Name)) themeCombo.Items.Add(ct.Name);
            themeCombo.SelectedItem = SettingsService.ThemeExists(m.Theme) ? m.Theme : "Mevcut Temayı Koru";
            themeCombo.SelectionChanged += (_, _) =>
            {
                var chosen = themeCombo.SelectedItem as string ?? "";
                var pt = SettingsService.GetTheme(chosen == "Mevcut Temayı Koru" ? App.Settings.Data.Theme : chosen);
                banner.Background = SafeBrush(pt.Surface);
                banner.BorderBrush = SafeBrush(pt.AccentBright);
                if (!isActive) toggleActiveBtn.Background = SafeBrush(pt.Accent1);
                bannerSub.Text = (isActive ? "● Şu an aktif  •  " : "Pasif  •  ") + (chosen == "Mevcut Temayı Koru" ? "Mevcut Temayı Koru" : $"Tema: {chosen}");
            };
            themeCol.Children.Add(themeCombo);
            Grid.SetColumn(themeCol, 0);
            twGrid.Children.Add(themeCol);

            var wsCol = new StackPanel();
            wsCol.Children.Add(new TextBlock { Text = "Otomatik Çalışma Alanı", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
            var wsCombo = new ComboBox
            {
                Height = 32,
                Background = (Brush)Application.Current.Resources["BgBrush"], Foreground = Brushes.White,
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
            };
            wsCombo.Items.Add(new ComboBoxItem { Content = "Değiştirme (Mevcut Alan)", Tag = "" });
            int wsSelIdx = 0, wi = 1;
            foreach (var ws in App.Settings.Data.Workspaces)
            {
                wsCombo.Items.Add(new ComboBoxItem { Content = $"{ws.Icon} {ws.Name}", Tag = ws.Id });
                if (ws.Id.Equals(m.TargetWorkspaceId, StringComparison.OrdinalIgnoreCase)) wsSelIdx = wi;
                wi++;
            }
            wsCombo.SelectedIndex = wsSelIdx;
            wsCol.Children.Add(wsCombo);
            Grid.SetColumn(wsCol, 2);
            twGrid.Children.Add(wsCol);
            idPanel.Children.Add(twGrid);
            editorPanel.Children.Add(MakeCard("KİMLİK & GÖRÜNÜM", idPanel));

            // Card 2: Behavior & Performance
            var behPanel = new StackPanel();
            CheckBox MakeChk(string label, bool val) => new()
            {
                Content = label, IsChecked = val, Foreground = Brushes.White, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8)
            };
            var chkNoLiveBg = MakeChk("Canlı Duvar Kağıdını Gizle (Sade / Ofis Arka Planı)", m.DisableLiveWallpaper);
            var chkBm = MakeChk("Yer İmleri Çubuğunu Göster", m.ShowBookmarksBar);
            var chkHideRail = MakeChk("Kenar Çubuğunu (Sidebar) Gizle", m.HideSidebarRail);
            var chkCompact = MakeChk("Kompakt Modu Aç (Üst Araç Çubuğunu Daralt)", m.CompactMode);
            var chkMuteUi = MakeChk("Arayüz Seslerini Sustur", m.MuteUiSounds);
            var chkMuteTabs = MakeChk("Moda Geçince Tüm Sekmeleri Sustur", m.MuteAllTabs);
            var chkEco = MakeChk("Eko / Düşük RAM ve GPU Modunu Aç (Oyunlar için)", m.EcoMode);
            var chkSleepWs = MakeChk("Diğer Çalışma Alanlarındaki Sekmeleri Otomatik Uyut (RAM Tasarrufu)", m.SleepOtherWorkspaces);
            var chkForceDark = MakeChk("Tüm Web Sitelerinde Karanlık Modu Zorla (Gece Okuma)", m.ForceDarkMode);
            behPanel.Children.Add(chkNoLiveBg);
            behPanel.Children.Add(chkBm);
            behPanel.Children.Add(chkHideRail);
            behPanel.Children.Add(chkCompact);
            behPanel.Children.Add(chkMuteUi);
            behPanel.Children.Add(chkMuteTabs);
            behPanel.Children.Add(chkEco);
            behPanel.Children.Add(chkSleepWs);
            behPanel.Children.Add(chkForceDark);
            editorPanel.Children.Add(MakeCard("DAVRANIŞ & PERFORMANS", behPanel));

            // Card 3: Focus Protection & Auto-Open URLs
            var focPanel = new StackPanel();
            var chkFocus = MakeChk("Odak Korumasını Aç (Dikkat Dağıtıcı Site Uyarısı)", m.FocusBlockerEnabled);
            focPanel.Children.Add(chkFocus);
            focPanel.Children.Add(new TextBlock { Text = "Engellenecek Siteler (virgülle ayırın)", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 2, 0, 4) });
            var domainsBox = new TextBox
            {
                Text = string.Join(", ", m.FocusBlockDomains ?? []),
                Height = 34, Padding = new Thickness(10, 0, 10, 0), FontSize = 12.5
            };
            focPanel.Children.Add(MakeInputBox(domainsBox));
            focPanel.Children.Add(new TextBlock { Text = "Moda Geçince Otomatik Açılacak Siteler (virgülle ayırın, örn: mail.google.com, github.com)", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 10, 0, 4) });
            var autoOpenBox = new TextBox
            {
                Text = string.Join(", ", m.AutoOpenUrls ?? []),
                Height = 34, Padding = new Thickness(10, 0, 10, 0), FontSize = 12.5
            };
            focPanel.Children.Add(MakeInputBox(autoOpenBox));
            editorPanel.Children.Add(MakeCard("ODAK KORUMASI & OTOMATİK SİTELER", focPanel));

            // Action Bar
            var actionRow = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
            var leftActions = new StackPanel { Orientation = Orientation.Horizontal };

            var saveBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = "✓ Kaydet ve Uygula", Height = 34, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 8, 0),
                Background = (Brush)Application.Current.Resources["Accent1Brush"], Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold
            };
            saveBtn.Click += (_, _) =>
            {
                m.Icon = string.IsNullOrWhiteSpace(iconBox.Text) ? "✧" : iconBox.Text.Trim();
                m.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "Özel Mod" : nameBox.Text.Trim();
                var th = themeCombo.SelectedItem as string ?? "";
                m.Theme = th == "Mevcut Temayı Koru" ? "" : th;
                m.TargetWorkspaceId = (wsCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                m.DisableLiveWallpaper = chkNoLiveBg.IsChecked == true;
                m.ShowBookmarksBar = chkBm.IsChecked == true;
                m.HideSidebarRail = chkHideRail.IsChecked == true;
                m.CompactMode = chkCompact.IsChecked == true;
                m.MuteUiSounds = chkMuteUi.IsChecked == true;
                m.MuteAllTabs = chkMuteTabs.IsChecked == true;
                m.EcoMode = chkEco.IsChecked == true;
                m.SleepOtherWorkspaces = chkSleepWs.IsChecked == true;
                m.ForceDarkMode = chkForceDark.IsChecked == true;
                m.FocusBlockerEnabled = chkFocus.IsChecked == true;
                m.FocusBlockDomains = domainsBox.Text
                    .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim().ToLowerInvariant())
                    .Distinct()
                    .ToList();
                m.AutoOpenUrls = autoOpenBox.Text
                    .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => s.Length >= 3)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                App.Settings.Save();
                ApplyBrowserMode(m.Id);
                PopulateList(m.Id);
                RenderEditor(m);
            };
            leftActions.Children.Add(saveBtn);

            var dupBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = "⧉ Kopyala", Height = 34, Padding = new Thickness(12, 0, 12, 0)
            };
            dupBtn.Click += (_, _) =>
            {
                var copy = new BrowserModeDef
                {
                    Id = "mode_" + Guid.NewGuid().ToString("N")[..6],
                    Name = m.Name + " (Kopya)",
                    Icon = m.Icon,
                    Theme = m.Theme,
                    DisableLiveWallpaper = m.DisableLiveWallpaper,
                    ShowBookmarksBar = m.ShowBookmarksBar,
                    HideSidebarRail = m.HideSidebarRail,
                    CompactMode = m.CompactMode,
                    MuteUiSounds = m.MuteUiSounds,
                    MuteAllTabs = m.MuteAllTabs,
                    EcoMode = m.EcoMode,
                    SleepOtherWorkspaces = m.SleepOtherWorkspaces,
                    ForceDarkMode = m.ForceDarkMode,
                    TargetWorkspaceId = m.TargetWorkspaceId,
                    FocusBlockerEnabled = m.FocusBlockerEnabled,
                    FocusBlockDomains = [.. (m.FocusBlockDomains ?? [])],
                    AutoOpenUrls = [.. (m.AutoOpenUrls ?? [])],
                    IsBuiltIn = false
                };
                App.Settings.Data.BrowserModes.Add(copy);
                App.Settings.Save();
                selectedMode = copy;
                PopulateList(copy.Id);
                RenderEditor(copy);
            };
            leftActions.Children.Add(dupBtn);

            var delBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = "× Modu Sil", Height = 34, Padding = new Thickness(14, 0, 14, 0),
                Background = new SolidColorBrush(Color.FromRgb(127, 29, 29)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += (_, _) =>
            {
                bool wasActive = App.Settings.Data.ActiveBrowserModeId.Equals(m.Id, StringComparison.OrdinalIgnoreCase);
                App.Settings.Data.BrowserModes.Remove(m);
                App.Settings.Save();
                if (wasActive) DeactivateBrowserMode();
                selectedMode = App.Settings.Data.BrowserModes.FirstOrDefault();
                PopulateList(selectedMode?.Id);
                RenderEditor(selectedMode);
            };
            actionRow.Children.Add(delBtn);
            actionRow.Children.Add(leftActions);
            editorPanel.Children.Add(actionRow);
        }

        modeList.SelectionChanged += (_, _) =>
        {
            if (suppressSelect) return;
            if (modeList.SelectedItem is ListBoxItem li && li.Tag is BrowserModeDef m)
            {
                selectedMode = m;
                RenderEditor(m);
            }
        };

        newModeBtn.Click += (_, _) =>
        {
            var created = new BrowserModeDef
            {
                Id = "mode_" + Guid.NewGuid().ToString("N")[..6],
                Name = $"Özel Mod {App.Settings.Data.BrowserModes.Count + 1}",
                Icon = "✧",
                Theme = App.Settings.Data.Theme,
                IsBuiltIn = false
            };
            App.Settings.Data.BrowserModes.Add(created);
            App.Settings.Save();
            selectedMode = created;
            PopulateList(created.Id);
            RenderEditor(created);
        };

        resetDefaultsBtn.Click += (_, _) =>
        {
            ResetToDefaultSettings();
            PopulateList(selectedMode?.Id);
            RenderEditor(selectedMode);
        };

        PopulateList(selectedMode?.Id);
        RenderEditor(selectedMode);
        dlg.Content = root;
        dlg.Show();
    }

    private void UpdateWorkspaceButton()
    {
        var ws = App.Settings.Data.Workspaces.FirstOrDefault(w => w.Id == _activeWorkspaceId)
                 ?? App.Settings.Data.Workspaces.FirstOrDefault()
                 ?? new WorkspaceDef();
        WorkspaceBtn.Content = $"{ws.Icon} {LocalizationService.TranslateBuiltInName(ws.Name)} ▾";
    }

    private void WorkspaceBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var ws in App.Settings.Data.Workspaces)
        {
            var w = ws;
            int cnt = _tabs.Count(t => t.WorkspaceId == w.Id);
            int awake = _tabs.Count(t => t.WorkspaceId == w.Id && !t.IsSleeping);
            string suffix = cnt == 0 ? "(0)" : (awake < cnt ? $"({cnt} • {awake} aktif)" : $"({cnt})");
            var mi = new MenuItem { Header = $"{w.Icon} {LocalizationService.TranslateBuiltInName(w.Name)} {suffix}", IsCheckable = true, IsChecked = w.Id == _activeWorkspaceId };
            mi.Click += (_, _) => SwitchWorkspace(w.Id);
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());

        int otherAwakeCount = _tabs.Count(t => t.WorkspaceId != _activeWorkspaceId && !t.IsSleeping && !t.IsAudible);
        var mSleepOthers = new MenuItem
        {
            Header = otherAwakeCount > 0
                ? $"☾ Diğer Alanları Şimdi Uyut ({otherAwakeCount} sekme • RAM Tasarrufu)"
                : "☾ Diğer Alanlar Zaten Uykuda",
            IsEnabled = otherAwakeCount > 0
        };
        mSleepOthers.Click += (_, _) => SleepInactiveWorkspaces(manual: true);
        menu.Items.Add(mSleepOthers);

        var mAutoSleepWs = new MenuItem
        {
            Header = "☾ Alan Değiştirince Diğerlerini Otomatik Uyut",
            IsCheckable = true,
            IsChecked = App.Settings.Data.AutoSleepInactiveWorkspaces
        };
        mAutoSleepWs.Click += (_, _) =>
        {
            App.Settings.Data.AutoSleepInactiveWorkspaces = !App.Settings.Data.AutoSleepInactiveWorkspaces;
            App.Settings.Save();
            if (App.Settings.Data.AutoSleepInactiveWorkspaces)
            {
                SleepInactiveWorkspaces(manual: false);
                ShowQuickToast("Alan değiştirince diğer alanlar otomatik uyutulacak.");
            }
            else
            {
                ShowQuickToast("Otomatik alan uyutma kapatıldı.");
            }
        };
        menu.Items.Add(mAutoSleepWs);

        menu.Items.Add(new Separator());
        var mContainer = new MenuItem { Header = "Yeni Konteyner Sekmesi Aç (İzole Hesap)" };
        foreach (var cDef in App.Settings.Data.Containers)
        {
            var cn = cDef.Name;
            int openInC = _tabs.Count(t => t.ContainerName.Equals(cn, StringComparison.OrdinalIgnoreCase));
            var sub = new MenuItem { Header = openInC > 0 ? $"{cDef.Icon} {cn} ({openInC} sekme)" : $"{cDef.Icon} {cn}" };
            sub.Click += (_, _) =>
            {
                AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true, containerName: cn);
                ScheduleSessionSave();
            };
            mContainer.Items.Add(sub);
        }
        mContainer.Items.Add(new Separator());
        var curContainer = ActiveTab?.ContainerName ?? "";
        int otherContainerAwake = _tabs.Count(t => t != ActiveTab && !t.IsSleeping && !t.IsAudible &&
            !t.ContainerName.Equals(curContainer, StringComparison.OrdinalIgnoreCase));
        var mSleepOtherContainers = new MenuItem
        {
            Header = otherContainerAwake > 0
                ? $"☾ Diğer Konteynerleri Şimdi Uyut ({otherContainerAwake} sekme)"
                : "☾ Diğer Konteynerler Zaten Uykuda",
            IsEnabled = otherContainerAwake > 0
        };
        mSleepOtherContainers.Click += (_, _) => SleepOtherContainers(curContainer);
        mContainer.Items.Add(mSleepOtherContainers);
        var mManageContainers = new MenuItem { Header = "Konteynerleri Yönet..." };
        mManageContainers.Click += (_, _) => OpenContainersManagerDialog();
        mContainer.Items.Add(mManageContainers);
        menu.Items.Add(mContainer);

        var mSnap = new MenuItem { Header = $"◎ {LocalizationService.T("snap.save")}" };
        mSnap.Click += (_, _) => SaveNamedSessionSnapshot();
        menu.Items.Add(mSnap);

        var mRestore = new MenuItem
        {
            Header = $"▤ {LocalizationService.T("snap.list")} ({App.Settings.Data.SavedSessions.Count})"
        };
        if (App.Settings.Data.SavedSessions.Count > 0)
        {
            foreach (var s in App.Settings.Data.SavedSessions.Take(12))
            {
                var snap = s;
                var wsLabel = string.IsNullOrWhiteSpace(snap.WorkspaceName) ? "" : $" [{snap.WorkspaceName}]";
                var sm = new MenuItem { Header = $"◈ {snap.Name}{wsLabel} ({snap.Tabs.Count} • {snap.CreatedAt})" };
                var miOpen = new MenuItem { Header = $"▸ {LocalizationService.T("snap.restore")}" };
                miOpen.Click += (_, _) => RestoreNamedSession(snap);
                var miDel = new MenuItem { Header = $"× {LocalizationService.T("snap.delete")}" };
                miDel.Click += (_, _) => DeleteNamedSession(snap);
                sm.Items.Add(miOpen);
                sm.Items.Add(miDel);
                mRestore.Items.Add(sm);
            }
            mRestore.Items.Add(new Separator());
        }
        var miManage = new MenuItem { Header = $"⌘ {LocalizationService.T("snap.manage")}" };
        miManage.Click += (_, _) => OpenWorkspaceSnapshotsManagerDialog();
        mRestore.Items.Add(miManage);
        menu.Items.Add(mRestore);
        menu.IsOpen = true;
    }

    private void SleepInactiveWorkspaces(bool manual)
    {
        int slept = 0;
        foreach (var t in _tabs)
        {
            if (t == ActiveTab || t.WorkspaceId == _activeWorkspaceId) continue;
            if (t.IsSleeping) continue;
            if (App.Settings.Data.SleepProtectAudioTabs && t.IsAudible) continue;
            if (!manual && App.Settings.Data.SleepProtectPinnedTabs && t.IsPinned) continue;
            t.SleepTab();
            slept++;
        }
        if (slept > 0)
        {
            RebuildTabStrips();
            if (manual) ShowQuickToast($"{slept} arka plan sekmesi (diğer alanlar) uykuya alındı — RAM & GPU boşaltıldı.");
            App.ActivityLog.Log("PERF", "INFO", $"Diğer çalışma alanlarındaki {slept} sekme uykuya alındı.");
        }
        else if (manual)
        {
            ShowQuickToast("Uyutulacak aktif arka plan sekmesi yok.");
        }
    }

    private void SleepOtherContainers(string keepContainerName)
    {
        int slept = 0;
        foreach (var t in _tabs)
        {
            if (t == ActiveTab || t.IsSleeping) continue;
            if (t.ContainerName.Equals(keepContainerName ?? "", StringComparison.OrdinalIgnoreCase)) continue;
            if (App.Settings.Data.SleepProtectAudioTabs && t.IsAudible) continue;
            t.SleepTab();
            slept++;
        }
        if (slept > 0)
        {
            RebuildTabStrips();
            ShowQuickToast($"Diğer konteynerlerdeki {slept} sekme uykuya alındı — RAM & GPU boşaltıldı.");
            App.ActivityLog.Log("PERF", "INFO", $"Diğer konteynerlerdeki {slept} sekme uykuya alındı.");
        }
        else
        {
            ShowQuickToast("Diğer konteynerlerde uyutulacak sekme yok.");
        }
    }

    private void SwitchWorkspace(string workspaceId)
    {
        _activeWorkspaceId = workspaceId;
        App.Settings.Data.ActiveWorkspaceId = workspaceId;
        App.Settings.Save();
        UpdateWorkspaceButton();
        App.ActivityLog.Log("TAB", "INFO", $"Çalışma alanı değiştirildi: {workspaceId}");

        // Non-destructive effective theme refresh (never overwrites user's global theme or active mode theme!)
        ApplyEffectiveThemeForActiveTab(force: true);
        ApplyAestheticPreferences();

        int firstInWs = _tabs.FindIndex(t => t.WorkspaceId == workspaceId);
        if (firstInWs >= 0) SwitchToTab(firstInWs);
        else AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);

        if (App.Settings.Data.AutoSleepInactiveWorkspaces)
            SleepInactiveWorkspaces(manual: false);

        RebuildTabStrips();
    }

    // ------------------------------------------------------------------
    // #2 Split View (Side-by-Side Dual Pane with GridSplitter)
    // ------------------------------------------------------------------
    private void ToggleSplitView_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab != null) { CloseSplitView_Click(sender, e); return; }
        OpenInSplitView(App.Settings.WriteSpeedDialHtml());
    }

    private void OpenInSplitView(string url)
    {
        CloseSplitView();
        var st = new BrowserTab(_profileDir, url, _activeWorkspaceId);
        st.TitleChanged += OnSplitTabTitleChanged;
        st.PeekLinkRequested += OnTabPeekLinkRequested;
        st.EngineCrashed += OnTabEngineCrashed;
        _splitTab = st;
        SplitTabHost.Children.Clear();
        SplitTabHost.Children.Add(st);
        SplitTabTitleLbl.Text = $"◫ {url}";
        SplitViewSplitter.Visibility = Visibility.Visible;
        SplitTabContainer.Visibility = Visibility.Visible;
        PrimarySplitCol.Width = new GridLength(1, GridUnitType.Star);
        SecondarySplitCol.Width = new GridLength(1, GridUnitType.Star);
        ActiveTab?.SyncViewportBounds();
        st.SyncViewportBounds();
        App.ActivityLog.Log("UI", "INFO", $"Bölünmüş ekran (Split View) açıldı: {url}");
    }

    private void OnSplitTabTitleChanged(BrowserTab tab, string title)
    {
        if (tab == _splitTab)
            SplitTabTitleLbl.Text = $"◫ {title}";
    }

    private void CloseSplitView()
    {
        var oldSplit = _splitTab;
        _splitTab = null;

        if (oldSplit != null)
        {
            oldSplit.TitleChanged -= OnSplitTabTitleChanged;
            oldSplit.PeekLinkRequested -= OnTabPeekLinkRequested;
            oldSplit.EngineCrashed -= OnTabEngineCrashed;
            SplitTabHost.Children.Clear();
            // Defer native WebView2 HWND disposal to Background priority so it never races
            // with an incoming click/focus transition on the primary tab!
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                try { oldSplit.CloseEngine(); } catch { }
            });
        }

        SplitViewSplitter.Visibility = Visibility.Collapsed;
        SplitTabContainer.Visibility = Visibility.Collapsed;
        PrimarySplitCol.Width = new GridLength(1, GridUnitType.Star);
        SecondarySplitCol.Width = new GridLength(0);
        ActiveTab?.SyncViewportBounds();
    }

    private void CloseSplitView_Click(object sender, RoutedEventArgs e) => CloseSplitView();

    // ------------------------------------------------------------------
    // #8 Customizable Resizable Sidebar Web Panels (Persistent Multi-Panel + Mobile UA + Zoom + Mute)
    // ------------------------------------------------------------------
    private UIElement BuildWebPanelLogoElement(WebPanelItem item, double size)
    {
        var fav = App.Favicons.GetIcon(item.Url);
        if (fav != null)
        {
            return new Image
            {
                Source = fav,
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true
            };
        }
        var ch = !string.IsNullOrWhiteSpace(item.Name)
            ? item.Name.Trim()[..1].ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(item.Icon) ? item.Icon : "◈");
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(4),
            Background = (Brush)Application.Current.Resources["CardBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = ch,
                FontSize = Math.Max(9, size * 0.62),
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private void RebuildWebPanelSwitcher()
    {
        WebPanelSwitcher.Children.Clear();
        var panels = App.Settings.Data.WebPanels;
        bool onHome = WebPanelHomeView.Visibility == Visibility.Visible;
        WebPanelHomeBtn.Foreground = onHome
            ? (Brush)Application.Current.Resources["AccentBrightBrush"]
            : (Brush)Application.Current.Resources["TextMutedBrush"];

        for (int i = 0; i < panels.Count; i++)
        {
            int idx = i;
            var item = panels[i];
            bool isActive = !onHome && _activeWebPanelItem != null &&
                            _activeWebPanelItem.Url.Equals(item.Url, StringComparison.OrdinalIgnoreCase);
            bool isLoaded = _webPanelTabs.TryGetValue(item.Url, out var loadedTab);
            bool isAudible = isLoaded && loadedTab!.IsAudible && !loadedTab.IsMuted;

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var logo = BuildWebPanelLogoElement(item, 14);
            if (logo is FrameworkElement lfe) lfe.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(logo);
            row.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 11,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (isAudible)
            {
                row.Children.Add(new TextBlock
                {
                    Text = " ♪",
                    FontSize = 10.5,
                    Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"],
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (isLoaded)
            {
                row.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                    Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            var b = new Button
            {
                Content = row,
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 0),
                BorderBrush = isActive
                    ? (Brush)Application.Current.Resources["AccentBrightBrush"]
                    : (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(isActive ? 1.4 : 1),
                ToolTip = $"{item.Name} ({item.Url})" + (isLoaded ? " • Bellekte Açık" : " • Hazır") + "\nSağ tık: Düzenle / Sırala / Sil"
            };
            b.Click += (_, _) => OpenWebPanelItem(item);

            var cm = new ContextMenu();
            var mEdit = new MenuItem { Header = "Düzenle..." };
            mEdit.Click += (_, _) => ShowAddOrEditWebPanelDialog(item);
            cm.Items.Add(mEdit);

            var mMob = new MenuItem { Header = item.MobileMode ? "Masaüstü Görünüme Geç" : "Mobil Görünüme Geç" };
            mMob.Click += (_, _) =>
            {
                item.MobileMode = !item.MobileMode;
                App.Settings.Save();
                if (_webPanelTabs.TryGetValue(item.Url, out var tab))
                    tab.SetMobileUserAgent(item.MobileMode, reloadIfReady: true);
                UpdateWebPanelToolbarState();
            };
            cm.Items.Add(mMob);

            if (idx > 0)
            {
                var mLeft = new MenuItem { Header = "← Sola Taşı" };
                mLeft.Click += (_, _) => MoveWebPanel(idx, -1);
                cm.Items.Add(mLeft);
            }
            if (idx < panels.Count - 1)
            {
                var mRight = new MenuItem { Header = "→ Sağa Taşı" };
                mRight.Click += (_, _) => MoveWebPanel(idx, +1);
                cm.Items.Add(mRight);
            }
            cm.Items.Add(new Separator());
            if (isLoaded)
            {
                var mUnload = new MenuItem { Header = "Bellekten Boşalt (Kapat)" };
                mUnload.Click += (_, _) => UnloadWebPanelTab(item.Url);
                cm.Items.Add(mUnload);
            }
            var mDel = new MenuItem { Header = "Paneli Sil" };
            mDel.Click += (_, _) => DeleteWebPanel(idx);
            cm.Items.Add(mDel);
            b.ContextMenu = cm;

            WebPanelSwitcher.Children.Add(b);
        }

        if (WebPanelHomeView.Visibility == Visibility.Visible)
            RebuildWebPanelLauncherGrid();
    }

    private void RebuildWebPanelLauncherGrid()
    {
        WebPanelLauncherGrid.Children.Clear();
        foreach (var item in App.Settings.Data.WebPanels)
        {
            var captured = item;
            bool isLoaded = _webPanelTabs.TryGetValue(item.Url, out var loadedTab);
            bool isAudible = isLoaded && loadedTab!.IsAudible && !loadedTab.IsMuted;
            string host = Uri.TryCreate(item.Url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : item.Url;

            var card = new Border
            {
                Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 10, 10, 10),
                Margin = new Thickness(4),
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var logo = BuildWebPanelLogoElement(item, 24);
            DockPanel.SetDock(logo, Dock.Left);
            top.Children.Add(logo);

            var statusPill = new Border
            {
                Background = isLoaded ? new SolidColorBrush(Color.FromArgb(45, 52, 211, 153)) : new SolidColorBrush(Color.FromArgb(24, 148, 163, 184)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isAudible ? "♪ Ses" : (isLoaded ? "● Açık" : "Hazır"),
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isLoaded ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(148, 163, 184))
                }
            };
            DockPanel.SetDock(statusPill, Dock.Right);
            top.Children.Add(statusPill);
            sp.Children.Add(top);

            sp.Children.Add(new TextBlock
            {
                Text = item.Name,
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = host,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            });

            card.Child = sp;
            card.MouseEnter += (_, _) => card.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
            card.MouseLeave += (_, _) => card.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
            card.MouseLeftButtonUp += (_, _) => OpenWebPanelItem(captured);
            WebPanelLauncherGrid.Children.Add(card);
        }

        // "+ Yeni Panel Ekle" card
        var addCard = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 14, 10, 14),
            Margin = new Thickness(4),
            Cursor = Cursors.Hand
        };
        var addSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        addSp.Children.Add(new TextBlock { Text = "+", FontSize = 18, FontWeight = FontWeights.Light, Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"], HorizontalAlignment = HorizontalAlignment.Center });
        addSp.Children.Add(new TextBlock { Text = "Yeni Panel Ekle", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
        addCard.Child = addSp;
        addCard.MouseEnter += (_, _) => addCard.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
        addCard.MouseLeave += (_, _) => addCard.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
        addCard.MouseLeftButtonUp += (_, _) => ShowAddOrEditWebPanelDialog(null);
        WebPanelLauncherGrid.Children.Add(addCard);
    }

    private void ShowWebPanelHome()
    {
        WebPanelPane.Width = Math.Clamp(App.Settings.Data.WebPanelWidth, 280, 780);
        foreach (var kv in _webPanelTabs)
            kv.Value.Visibility = Visibility.Collapsed;
        WebPanelHomeView.Visibility = Visibility.Visible;
        WebPanelStatusStrip.Visibility = Visibility.Collapsed;
        WebPanelControlsRow.Visibility = Visibility.Collapsed;
        WebPanelPane.Visibility = Visibility.Visible;
        RebuildWebPanelSwitcher();
        ActiveTab?.SyncViewportBounds();
    }

    private void WebPanelHome_Click(object sender, RoutedEventArgs e) => ShowWebPanelHome();
    private void WebPanelForward_Click(object sender, RoutedEventArgs e) => ActiveWebPanelTab?.GoForward();

    private void UpdateWebPanelToolbarState()
    {
        var item = _activeWebPanelItem;
        var tab = ActiveWebPanelTab;
        if (item == null || WebPanelHomeView.Visibility == Visibility.Visible)
        {
            WebPanelStatusStrip.Visibility = Visibility.Collapsed;
            WebPanelControlsRow.Visibility = Visibility.Collapsed;
            return;
        }
        WebPanelStatusStrip.Visibility = Visibility.Visible;
        WebPanelControlsRow.Visibility = Visibility.Visible;
        WebPanelActiveTitle.Text = item.Name;
        var curUrl = tab?.CurrentUrl;
        if (string.IsNullOrWhiteSpace(curUrl)) curUrl = item.Url;
        WebPanelActiveHost.Text = Uri.TryCreate(curUrl, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
        WebPanelLiveDot.Fill = tab?.IsAudible == true && !tab.IsMuted
            ? (Brush)Application.Current.Resources["AccentBrightBrush"]
            : new SolidColorBrush(Color.FromRgb(52, 211, 153));
        WebPanelMobileBtn.Content = item.MobileMode ? "Mobil" : "Masaüstü";
        WebPanelZoomLbl.Text = $"%{Math.Clamp(item.ZoomPercent <= 0 ? 100 : item.ZoomPercent, 60, 150)}";
        int vol = tab != null ? tab.VolumePercent : Math.Clamp(item.VolumePercent <= 0 ? 100 : item.VolumePercent, 0, 200);
        bool muted = tab?.IsMuted == true || vol == 0;
        WebPanelMuteBtn.Content = muted ? "⊘ %0" : $"◉ %{vol}";
    }

    private void ToggleWebPanel_Click(object sender, RoutedEventArgs e)
    {
        if (WebPanelPane.Visibility == Visibility.Visible)
        {
            CloseWebPanel_Click(sender, e);
            return;
        }
        WebPanelPane.Width = Math.Clamp(App.Settings.Data.WebPanelWidth, 280, 780);
        // On first open (no panel selected yet), show the Launcher Home so the user chooses which app to open!
        if (_activeWebPanelItem != null)
            OpenWebPanelItem(_activeWebPanelItem);
        else
            ShowWebPanelHome();
    }

    private System.Windows.Threading.DispatcherTimer? _webPanelResumeTimer;

    private void EnsureWebPanelResumeTimer()
    {
        if (_webPanelResumeTimer != null) return;
        _webPanelResumeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _webPanelResumeTimer.Tick += async (_, _) =>
        {
            if (_webPanelTabs.Count == 0) { _webPanelResumeTimer?.Stop(); return; }
            foreach (var t in _webPanelTabs.Values.ToList())
            {
                if (t.Visibility == Visibility.Visible || t.IsAudible)
                    await CaptureWebPanelMediaStateAsync(t);
            }
        };
        _webPanelResumeTimer.Start();
    }

    private static bool IsSameWebPanelMedia(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        if (Uri.TryCreate(a, UriKind.Absolute, out var ua) && Uri.TryCreate(b, UriKind.Absolute, out var ub))
        {
            // Compare YouTube video IDs regardless of &t=, &list=, or m.youtube.com/www.youtube.com redirects
            var va = System.Text.RegularExpressions.Regex.Match(ua.Query, @"[?&]v=([^&]+)").Groups[1].Value;
            var vb = System.Text.RegularExpressions.Regex.Match(ub.Query, @"[?&]v=([^&]+)").Groups[1].Value;
            if (!string.IsNullOrEmpty(va) && va == vb) return true;
            // Same host+path (ignoring hash/query reorder)
            var ha = ua.Host.Replace("www.", "").Replace("m.", "");
            var hb = ub.Host.Replace("www.", "").Replace("m.", "");
            if (ha.Equals(hb, StringComparison.OrdinalIgnoreCase) &&
                ua.AbsolutePath.Equals(ub.AbsolutePath, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string ApplyYouTubeResumeParam(string url, double sec)
    {
        if (sec < 3 || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        if (!u.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            !u.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
            return url;
        var clean = System.Text.RegularExpressions.Regex.Replace(url, @"([?&])t=\d+s?&?", "$1").TrimEnd('?', '&');
        var sep = clean.Contains('?') ? "&" : "?";
        return $"{clean}{sep}t={(int)sec}s";
    }

    private void OpenWebPanelItem(WebPanelItem item)
    {
        var prevTab = ActiveWebPanelTab;
        _activeWebPanelItem = item;
        WebPanelPane.Width = Math.Clamp(App.Settings.Data.WebPanelWidth, 280, 780);
        WebPanelHomeView.Visibility = Visibility.Collapsed;

        if (!_webPanelTabs.TryGetValue(item.Url, out var tab))
        {
            var startUrl = !string.IsNullOrWhiteSpace(item.LastUrl) && item.LastUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? item.LastUrl
                : item.Url;
            double savedSec = item.LastMediaTimeSec;
            if (savedSec >= 3)
                startUrl = ApplyYouTubeResumeParam(startUrl, savedSec);

            long openedAtTick = Environment.TickCount64;
            tab = new BrowserTab(_profileDir, startUrl, _activeWorkspaceId);
            tab.SetMobileUserAgent(item.MobileMode, reloadIfReady: false);
            tab.SetZoom(Math.Clamp((item.ZoomPercent <= 0 ? 100 : item.ZoomPercent) / 100.0, 0.6, 1.5));
            int savedVol = Math.Clamp(item.VolumePercent < 0 ? 100 : item.VolumePercent, 0, 200);
            if (savedVol != 100) tab.SetVolume(savedVol, savedVol == 0);
            if (savedSec >= 3)
            {
                tab.ScheduleMediaSeek(savedSec);
                var ts = TimeSpan.FromSeconds(savedSec);
                ShowQuickToast($"{item.Name}: kaldığı yerden devam ({(int)ts.TotalMinutes:D2}:{ts.Seconds:D2})");
            }
            tab.EngineCrashed += OnTabEngineCrashed;
            tab.AudioStateChanged += _ => Dispatcher.BeginInvoke(() => { RebuildWebPanelSwitcher(); UpdateWebPanelToolbarState(); });
            tab.UrlChanged += (_, newUrl) => Dispatcher.BeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(newUrl) && newUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    bool sameMedia = IsSameWebPanelMedia(item.LastUrl, newUrl);
                    bool initialRedirect = Environment.TickCount64 - openedAtTick < 6000;
                    if (!string.Equals(item.LastUrl, newUrl, StringComparison.Ordinal))
                    {
                        item.LastUrl = newUrl;
                        if (!sameMedia && !initialRedirect)
                            item.LastMediaTimeSec = 0;
                        App.Settings.Save();
                    }
                }
                UpdateWebPanelToolbarState();
            });
            _webPanelTabs[item.Url] = tab;
            WebPanelHost.Children.Add(tab);
        }

        EnsureWebPanelResumeTimer();

        foreach (var kv in _webPanelTabs)
            kv.Value.Visibility = ReferenceEquals(kv.Value, tab) ? Visibility.Visible : Visibility.Collapsed;

        tab.ResumeTab();
        tab.ApplyMemoryTargetLevel(App.Settings.Data.EcoMode);
        tab.SyncViewportBounds();

        if (prevTab != null && !ReferenceEquals(prevTab, tab))
        {
            _ = CaptureAndMaybeSuspendWebPanelAsync(prevTab);
        }

        WebPanelPane.Visibility = Visibility.Visible;
        RebuildWebPanelSwitcher();
        UpdateWebPanelToolbarState();
        ActiveTab?.SyncViewportBounds();
    }

    private async Task CaptureAndMaybeSuspendWebPanelAsync(BrowserTab wpTab)
    {
        await CaptureWebPanelMediaStateAsync(wpTab);
        if (!wpTab.IsAudible)
        {
            wpTab.ApplyMemoryTargetLevel(true);
            if (App.Settings.Data.AutoSuspendBackgroundTabs || App.Settings.Data.EcoMode)
                await wpTab.SuspendTabAsync();
        }
    }

    private async Task CaptureWebPanelMediaStateAsync(BrowserTab wpTab)
    {
        try
        {
            var kv = _webPanelTabs.FirstOrDefault(p => ReferenceEquals(p.Value, wpTab));
            if (string.IsNullOrEmpty(kv.Key)) return;
            var item = App.Settings.Data.WebPanels.FirstOrDefault(p => p.Url.Equals(kv.Key, StringComparison.OrdinalIgnoreCase));
            if (item == null) return;
            if (!string.IsNullOrWhiteSpace(wpTab.CurrentUrl) && wpTab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                item.LastUrl = wpTab.CurrentUrl;
            double sec = await wpTab.GetActiveMediaTimeSecondsAsync();
            if (sec >= 3) item.LastMediaTimeSec = Math.Round(sec, 1);
            App.Settings.Save();
        }
        catch { }
    }

    private void WebPanelSiteHome_Click(object sender, RoutedEventArgs e)
    {
        if (_activeWebPanelItem == null || ActiveWebPanelTab == null) return;
        _activeWebPanelItem.LastUrl = _activeWebPanelItem.Url;
        _activeWebPanelItem.LastMediaTimeSec = 0;
        App.Settings.Save();
        ActiveWebPanelTab.Navigate(_activeWebPanelItem.Url);
    }

    private void CloseWebPanel_Click(object sender, RoutedEventArgs e)
    {
        WebPanelPane.Visibility = Visibility.Collapsed;
        foreach (var t in _webPanelTabs.Values.ToList())
            _ = CaptureAndMaybeSuspendWebPanelAsync(t);
        ActiveTab?.SyncViewportBounds();
    }

    private void CloseAllWebPanels()
    {
        _webPanelResumeTimer?.Stop();
        foreach (var kv in _webPanelTabs)
        {
            try
            {
                var item = App.Settings.Data.WebPanels.FirstOrDefault(p => p.Url.Equals(kv.Key, StringComparison.OrdinalIgnoreCase));
                if (item != null && !string.IsNullOrWhiteSpace(kv.Value.CurrentUrl) && kv.Value.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    item.LastUrl = kv.Value.CurrentUrl;
                kv.Value.CloseEngine();
            }
            catch { }
        }
        App.Settings.Save();
        _webPanelTabs.Clear();
        WebPanelHost.Children.Clear();
    }

    private void UnloadWebPanelTab(string url)
    {
        if (_webPanelTabs.TryGetValue(url, out var tab))
        {
            WebPanelHost.Children.Remove(tab);
            tab.CloseEngine();
            _webPanelTabs.Remove(url);
        }
        RebuildWebPanelSwitcher();
    }

    private void MoveWebPanel(int idx, int delta)
    {
        var list = App.Settings.Data.WebPanels;
        int target = idx + delta;
        if (idx < 0 || idx >= list.Count || target < 0 || target >= list.Count) return;
        var it = list[idx];
        list.RemoveAt(idx);
        list.Insert(target, it);
        App.Settings.Save();
        RebuildWebPanelSwitcher();
    }

    private void DeleteWebPanel(int idx)
    {
        var list = App.Settings.Data.WebPanels;
        if (idx < 0 || idx >= list.Count) return;
        var it = list[idx];
        UnloadWebPanelTab(it.Url);
        list.RemoveAt(idx);
        App.Settings.Save();
        if (_activeWebPanelItem == it)
        {
            _activeWebPanelItem = list.FirstOrDefault();
            if (_activeWebPanelItem != null) OpenWebPanelItem(_activeWebPanelItem);
            else CloseWebPanel_Click(this, new RoutedEventArgs());
        }
        else RebuildWebPanelSwitcher();
    }

    private void WebPanelSwitcher_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.5);
            e.Handled = true;
        }
    }

    private void WebPanelResizeThumb_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        double nextW = Math.Clamp(WebPanelPane.Width - e.HorizontalChange, 280, 780);
        WebPanelPane.Width = nextW;
    }

    private void WebPanelResizeThumb_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        App.Settings.Data.WebPanelWidth = (int)Math.Round(WebPanelPane.Width);
        App.Settings.Save();
        ActiveTab?.SyncViewportBounds();
        ActiveWebPanelTab?.SyncViewportBounds();
    }

    private void WebPanelBack_Click(object sender, RoutedEventArgs e) => ActiveWebPanelTab?.GoBack();
    private void WebPanelReload_Click(object sender, RoutedEventArgs e) => ActiveWebPanelTab?.Reload();

    private void WebPanelMobileToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_activeWebPanelItem == null) return;
        _activeWebPanelItem.MobileMode = !_activeWebPanelItem.MobileMode;
        App.Settings.Save();
        ActiveWebPanelTab?.SetMobileUserAgent(_activeWebPanelItem.MobileMode, reloadIfReady: true);
        UpdateWebPanelToolbarState();
    }

    private bool _syncingWebPanelVol;

    private void WebPanelMute_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveWebPanelTab;
        if (tab == null) return;
        _syncingWebPanelVol = true;
        int cur = tab.IsMuted ? 0 : tab.VolumePercent;
        WebPanelVolSlider.Value = Math.Clamp(cur, 0, 200);
        WebPanelVolPctLbl.Text = $"%{cur}";
        WebPanelMuteToggleBtn.Content = tab.IsMuted ? "◉ Sesi Aç" : "⊘ Sesi Kapat";
        _syncingWebPanelVol = false;
        WebPanelVolumePopup.IsOpen = !WebPanelVolumePopup.IsOpen;
    }

    private void WebPanelVolSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingWebPanelVol) return;
        var tab = ActiveWebPanelTab;
        if (tab == null) return;
        int pct = (int)Math.Round(e.NewValue);
        tab.SetVolume(pct, pct == 0);
        if (_activeWebPanelItem != null)
        {
            _activeWebPanelItem.VolumePercent = pct;
            App.Settings.Save();
        }
        WebPanelVolPctLbl.Text = $"%{pct}";
        WebPanelMuteToggleBtn.Content = tab.IsMuted ? "◉ Sesi Aç" : "⊘ Sesi Kapat";
        UpdateWebPanelToolbarState();
    }

    private void WebPanelVolPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int pct))
            WebPanelVolSlider.Value = pct;
    }

    private void WebPanelMuteToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveWebPanelTab;
        if (tab == null) return;
        bool newMuted = !tab.IsMuted;
        int restoreVol = !newMuted && tab.VolumePercent == 0 ? 100 : tab.VolumePercent;
        tab.SetVolume(restoreVol, newMuted);
        if (_activeWebPanelItem != null)
        {
            _activeWebPanelItem.VolumePercent = newMuted ? 0 : restoreVol;
            App.Settings.Save();
        }
        _syncingWebPanelVol = true;
        int disp = newMuted ? 0 : restoreVol;
        WebPanelVolSlider.Value = Math.Clamp(disp, 0, 200);
        WebPanelVolPctLbl.Text = $"%{disp}";
        WebPanelMuteToggleBtn.Content = newMuted ? "♫ Sesi Aç" : "× Sesi Kapat";
        _syncingWebPanelVol = false;
        UpdateWebPanelToolbarState();
    }

    private void WebPanelZoomIn_Click(object sender, RoutedEventArgs e) => AdjustActiveWebPanelZoom(+10);
    private void WebPanelZoomOut_Click(object sender, RoutedEventArgs e) => AdjustActiveWebPanelZoom(-10);

    private void AdjustActiveWebPanelZoom(int deltaPct)
    {
        if (_activeWebPanelItem == null) return;
        int cur = _activeWebPanelItem.ZoomPercent <= 0 ? 100 : _activeWebPanelItem.ZoomPercent;
        _activeWebPanelItem.ZoomPercent = Math.Clamp(cur + deltaPct, 60, 150);
        App.Settings.Save();
        ActiveWebPanelTab?.SetZoom(_activeWebPanelItem.ZoomPercent / 100.0);
        UpdateWebPanelToolbarState();
    }

    private void WebPanelOpenFullTab_Click(object sender, RoutedEventArgs e)
    {
        var url = ActiveWebPanelTab?.CurrentUrl;
        if (string.IsNullOrWhiteSpace(url)) url = _activeWebPanelItem?.Url;
        if (!string.IsNullOrWhiteSpace(url))
            AddNewTab(url, switchTo: true);
    }

    private void AddWebPanelBtn_Click(object sender, RoutedEventArgs e) => ShowAddOrEditWebPanelDialog(null);

    private void ShowAddOrEditWebPanelDialog(WebPanelItem? editing)
    {
        bool isEdit = editing != null;
        var dlg = new Window
        {
            Title = isEdit ? "Web Panelini Düzenle" : "Yeni Web Paneli Ekle",
            Owner = this,
            Width = 400,
            Height = 310,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White,
            ResizeMode = ResizeMode.NoResize
        };

        var sp = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        var nameBox = new TextBox
        {
            Text = editing?.Name ?? "",
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 3, 0, 8),
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        var iconBox = new TextBox
        {
            Text = editing?.Icon ?? "◎",
            Width = 64,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 3, 8, 8),
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        var urlBox = new TextBox
        {
            Text = editing?.Url ?? "",
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 3, 0, 10),
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        var mobileChk = new CheckBox
        {
            Content = "Mobil görünüm kullan (dar yan panelde daha okunaklı)",
            IsChecked = editing?.MobileMode ?? false,
            Foreground = Brushes.LightGray,
            Margin = new Thickness(0, 0, 0, 12)
        };

        if (!isEdit && ActiveTab != null && ActiveTab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var fillBtn = new Button
            {
                Content = "Aktif Sekmeyi Doldur",
                Style = (Style)Application.Current.Resources["PillButton"],
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            };
            fillBtn.Click += (_, _) =>
            {
                urlBox.Text = ActiveTab.CurrentUrl;
                var t = ActiveTab.CurrentTitle ?? "";
                nameBox.Text = t.Length > 18 ? t[..18].Trim() : t;
            };
            sp.Children.Add(fillBtn);
        }

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var iconCol = new StackPanel();
        iconCol.Children.Add(new TextBlock { Text = "Simge", FontSize = 11, Foreground = Brushes.Gray });
        iconCol.Children.Add(iconBox);
        var nameCol = new StackPanel();
        nameCol.Children.Add(new TextBlock { Text = "Panel Adı", FontSize = 11, Foreground = Brushes.Gray });
        nameCol.Children.Add(nameBox);
        Grid.SetColumn(nameCol, 1);
        topRow.Children.Add(iconCol);
        topRow.Children.Add(nameCol);
        sp.Children.Add(topRow);

        sp.Children.Add(new TextBlock { Text = "Web Adresi (URL)", FontSize = 11, Foreground = Brushes.Gray });
        sp.Children.Add(urlBox);
        sp.Children.Add(mobileChk);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "İptal", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 8, 0) };
        cancelBtn.Click += (_, _) => dlg.Close();
        var saveBtn = new Button { Content = isEdit ? "Kaydet" : "Ekle", Style = (Style)Application.Current.Resources["PillButton"] };
        saveBtn.Click += (_, _) =>
        {
            var u = (urlBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(u)) return;
            if (!u.Contains("://")) u = "https://" + u;
            var n = (nameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(n))
                n = Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Host.Replace("www.", "") : u;
            var ic = (iconBox.Text ?? "").Trim();
            bool mob = mobileChk.IsChecked == true;

            if (editing != null)
            {
                string oldUrl = editing.Url;
                editing.Name = n;
                editing.Icon = ic;
                editing.Url = u;
                editing.MobileMode = mob;
                if (!oldUrl.Equals(u, StringComparison.OrdinalIgnoreCase))
                    UnloadWebPanelTab(oldUrl);
                else if (_webPanelTabs.TryGetValue(u, out var tab))
                    tab.SetMobileUserAgent(mob, reloadIfReady: true);
                App.Settings.Save();
                OpenWebPanelItem(editing);
            }
            else
            {
                var created = new WebPanelItem { Name = n, Icon = ic, Url = u, MobileMode = mob, ZoomPercent = 100 };
                App.Settings.Data.WebPanels.Add(created);
                App.Settings.Save();
                OpenWebPanelItem(created);
            }
            dlg.Close();
        };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(saveBtn);
        sp.Children.Add(btnRow);

        dlg.Content = sp;
        dlg.Loaded += (_, _) => nameBox.Focus();
        dlg.ShowDialog();
    }

    // ------------------------------------------------------------------
    // #9 Arc Peek / Zen Glance Floating Preview
    // ------------------------------------------------------------------
    private void OnTabPeekLinkRequested(BrowserTab _, string url)
    {
        var peek = new PeekPreviewWindow(_profileDir, url) { Owner = this };
        peek.OpenInFullTabRequested += targetUrl => AddNewTab(targetUrl, switchTo: true);
        peek.Show();
    }

    // ------------------------------------------------------------------
    // #10 Live Tab Hover Thumbnail Preview
    // ------------------------------------------------------------------
    private CancellationTokenSource? _tabPreviewCts;
    private BrowserTab? _hoveredPreviewTab;

    private async void ShowTabPreview(UIElement target, BrowserTab tab)
    {
        try
        {
            _tabPreviewCts?.Cancel();
            _tabPreviewCts = new CancellationTokenSource();
            var ct = _tabPreviewCts.Token;
            _hoveredPreviewTab = tab;

            TabPreviewTitle.Text = tab.CurrentTitle;
            TabPreviewUrl.Text = tab.CurrentUrl.EndsWith("newtab.html") ? "Aether Hızlı Başlangıç" : tab.CurrentUrl;
            TabPreviewImg.Source = tab.LastThumbnail;
            TabPreviewPopup.PlacementTarget = target;
            TabPreviewPopup.IsOpen = true;

            if (tab.IsSleeping) return;

            // Live frame loop while hovering (captures real-time <video> frames even on background tabs!)
            while (!ct.IsCancellationRequested && TabPreviewPopup.IsOpen && _hoveredPreviewTab == tab && !tab.IsSleeping)
            {
                var (frame, isLiveVideo) = await tab.CaptureLiveHoverFrameAsync();
                if (ct.IsCancellationRequested || !TabPreviewPopup.IsOpen || _hoveredPreviewTab != tab) break;
                if (frame != null) TabPreviewImg.Source = frame;

                // Keep streaming live at ~3 FPS if media/video is active; otherwise single fresh capture is enough
                if (!isLiveVideo && !tab.IsAudible) break;
                try { await Task.Delay(340, ct); } catch (OperationCanceledException) { break; }
            }
        }
        catch { }
    }

    private void HideTabPreview()
    {
        _tabPreviewCts?.Cancel();
        _hoveredPreviewTab = null;
        TabPreviewPopup.IsOpen = false;
    }

    // ------------------------------------------------------------------
    // #11 Full-Page Screenshot & #19 Offline Archiver (.mhtml / PDF)
    // ------------------------------------------------------------------
    private async void FullPageScreenshot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ActiveTab == null) return;
            var dir = Path.Combine(App.Settings.Data.DownloadsDir, "EkranGoruntuleri");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DownloadService.SanitizeName(ActiveTab.CurrentTitle, "Sayfa")}_{DateTime.Now:HHmmss}.png");
            bool ok = await ActiveTab.CaptureFullPageScreenshotAsync(file);
            if (ok)
            {
                AppendMediaLog("SUCCESS", $"Tam sayfa ekran görüntüsü kaydedildi: {file}");
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
            }
            else MessageBox.Show("Ekran görüntüsü alınamadı.", "Ekran Görüntüsü");
        }
        catch (Exception ex)
        {
            App.LogError("FullPageScreenshot", ex);
        }
    }

    private async Task SaveActivePageOfflineAsync()
    {
        if (ActiveTab == null) return;
        var dir = Path.Combine(App.Settings.Data.DownloadsDir, "OkumaListesi");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DownloadService.SanitizeName(ActiveTab.CurrentTitle, "Makale")}_{DateTime.Now:yyyyMMdd_HHmm}.mhtml");
        bool ok = await ActiveTab.SaveOfflineMhtmlAsync(file);
        if (ok)
        {
            App.Settings.Data.ReadingList.Insert(0, new ReadingListItem
            {
                Title = ActiveTab.CurrentTitle,
                Url = ActiveTab.CurrentUrl,
                LocalPath = file,
                SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            });
            App.Settings.Save();
            MessageBox.Show($"Sayfa çevrimdışı okuma listesine kaydedildi!\n{file}", "Çevrimdışı Arşiv");
        }
    }

    // ------------------------------------------------------------------
    // #13 Smart Force Dark Mode, #20 Auto-Group by Domain, #25 Snapshots, #28 Chains, #30 Compact Mode
    // ------------------------------------------------------------------
    internal static bool IsTabForceDarkEffective(BrowserTab? tab)
    {
        if (tab == null || !Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var u)) return false;
        if (!u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
        var host = u.Host;
        var d = App.Settings.Data;
        bool forceDark = d.ForceDarkModeGlobal ||
            d.ForceDarkDomains.Any(dom => host.Equals(dom, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + dom, StringComparison.OrdinalIgnoreCase));
        var prof = d.SiteProfiles.FirstOrDefault(kv => kv.Key.Equals(host, StringComparison.OrdinalIgnoreCase)).Value;
        if (prof != null)
        {
            if (prof.DarkModeOverride == "on") forceDark = true;
            else if (prof.DarkModeOverride == "off") forceDark = false;
        }
        return forceDark;
    }

    private void ApplyForceDarkToAllWindows()
    {
        foreach (var w in App.OpenWindows)
        {
            foreach (var t in w._tabs)
            {
                if (!t.IsSleeping && t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    t.SetForceDarkMode(IsTabForceDarkEffective(t));
            }
            w.UpdateForceDarkButtonVisual();
        }
    }

    private void UpdateForceDarkButtonVisual()
    {
        if (ForceDarkBtn == null) return;
        try
        {
            bool isHttp = ActiveTab != null && ActiveTab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            bool on = isHttp ? IsTabForceDarkEffective(ActiveTab) : App.Settings.Data.ForceDarkModeGlobal;
            var onBrush = TryFindResource("AccentBrightBrush") as System.Windows.Media.Brush
                ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(167, 139, 250));
            var offBrush = TryFindResource("TextMutedBrush") as System.Windows.Media.Brush
                ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(156, 163, 175));
            ForceDarkBtn.Foreground = on ? onBrush : offBrush;
            ForceDarkBtn.Opacity = on ? 1.0 : 0.72;
            ForceDarkBtn.ToolTip = on
                ? "Karanlık Sayfa Zorlama: AÇIK — Sol tık: Bu sitede kapat • Sağ tık: Tüm sitelerde aç/kapa"
                : "Karanlık Sayfa Zorlama: KAPALI — Sol tık: Bu sitede aç • Sağ tık: Tüm sitelerde aç/kapa";
        }
        catch { }
    }

    private void ForceDarkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab != null && ActiveTab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            ToggleForceDarkForActiveSite();
        else
            ToggleGlobalForceDarkMode();
    }

    private void ForceDarkBtn_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ToggleGlobalForceDarkMode();
    }

    private void ToggleGlobalForceDarkMode()
    {
        var d = App.Settings.Data;
        d.ForceDarkModeGlobal = !d.ForceDarkModeGlobal;
        App.Settings.Save();
        ApplyForceDarkToAllWindows();
        ShowQuickToast(d.ForceDarkModeGlobal
            ? "☾ Karanlık sayfa zorlama (Tüm siteler): AÇIK"
            : "○ Karanlık sayfa zorlama (Tüm siteler): KAPALI");
    }

    private void ToggleForceDarkForActiveSite()
    {
        if (ActiveTab == null || !Uri.TryCreate(ActiveTab.CurrentUrl, UriKind.Absolute, out var u)) return;
        if (!u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        var host = u.Host;
        var d = App.Settings.Data;
        bool currentlyDark = IsTabForceDarkEffective(ActiveTab);

        if (currentlyDark)
        {
            d.ForceDarkDomains.RemoveAll(dom => string.Equals(dom, host, StringComparison.OrdinalIgnoreCase));
            if (d.ForceDarkModeGlobal)
            {
                if (!d.SiteProfiles.TryGetValue(host, out var prof))
                {
                    prof = new SiteProfileRule();
                    d.SiteProfiles[host] = prof;
                }
                prof.DarkModeOverride = "off";
            }
            else if (d.SiteProfiles.TryGetValue(host, out var prof) && prof.DarkModeOverride == "on")
            {
                prof.DarkModeOverride = "default";
            }
            ActiveTab.SetForceDarkMode(false);
            ShowQuickToast($"○ Karanlık zorlama kapatıldı: {host}");
        }
        else
        {
            if (d.ForceDarkModeGlobal)
            {
                if (d.SiteProfiles.TryGetValue(host, out var prof) && prof.DarkModeOverride == "off")
                    prof.DarkModeOverride = "default";
            }
            else
            {
                if (!d.ForceDarkDomains.Any(dom => string.Equals(dom, host, StringComparison.OrdinalIgnoreCase)))
                    d.ForceDarkDomains.Add(host);
                if (d.SiteProfiles.TryGetValue(host, out var prof) && prof.DarkModeOverride == "off")
                    prof.DarkModeOverride = "on";
            }
            ActiveTab.SetForceDarkMode(true, respectNativeDark: false);
            ShowQuickToast($"☾ Karanlık zorlama açıldı: {host}");
        }
        App.Settings.Save();
        UpdateForceDarkButtonVisual();
    }

    private void AutoGroupTabsByDomain()
    {
        string[] palette = ["#8F95F7", "#38BDF8", "#F472B6", "#34D399", "#FBBF24", "#FB923C"];
        var groups = _tabs
            .Where(t => t.WorkspaceId == _activeWorkspaceId && Uri.TryCreate(t.CurrentUrl, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http"))
            .GroupBy(t => new Uri(t.CurrentUrl).Host.Replace("www.", ""), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 2).ToList();
        int ci = 0;
        foreach (var g in groups)
        {
            var col = palette[ci++ % palette.Length];
            foreach (var t in g) { t.GroupName = g.Key; t.GroupColor = col; }
        }
        NormalizeContiguousTabGroups();
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void OpenContainersManagerDialog()
    {
        var dlg = new Window
        {
            Owner = this,
            Title = "Aether — Çoklu Hesap Konteyner Yöneticisi",
            Width = 540,
            Height = 530,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White
        };

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hdr = new TextBlock
        {
            Text = "Her konteyner tamamen izole çerez ve oturum profili kullanır (aynı sitede birden fazla hesap açabilirsiniz).",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(hdr, 0);
        root.Children.Add(hdr);

        var listHost = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = listHost,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        void RefreshList()
        {
            listHost.Children.Clear();
            foreach (var c in App.Settings.Data.Containers.ToList())
            {
                var def = c;
                Color cc;
                try { cc = (Color)ColorConverter.ConvertFromString(def.Color); }
                catch { cc = Color.FromRgb(56, 189, 248); }

                var card = new Border
                {
                    Background = (Brush)Application.Current.Resources["CardBrush"],
                    BorderBrush = new SolidColorBrush(Color.FromArgb(110, cc.R, cc.G, cc.B)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                int openCnt = _tabs.Count(t => t.ContainerName.Equals(def.Name, StringComparison.OrdinalIgnoreCase));
                var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(cc), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
                });
                info.Children.Add(new TextBlock
                {
                    Text = $"{def.Icon} {def.Name}" + (openCnt > 0 ? $"  ({openCnt} açık sekme)" : ""),
                    Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(info, 0);
                row.Children.Add(info);

                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                var openBtn = new Button
                {
                    Style = (Style)Application.Current.Resources["PillButton"],
                    Content = "+ Sekme", Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0)
                };
                openBtn.Click += (_, _) =>
                {
                    AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true, containerName: def.Name);
                    ScheduleSessionSave();
                    dlg.Close();
                };
                btns.Children.Add(openBtn);

                var clearBtn = new Button
                {
                    Style = (Style)Application.Current.Resources["PillButton"],
                    Content = "Temizle", Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = "Bu konteynerin çerez & oturum verilerini temizle"
                };
                clearBtn.Click += async (_, _) =>
                {
                    var sampleTab = _tabs.FirstOrDefault(t => t.ContainerName.Equals(def.Name, StringComparison.OrdinalIgnoreCase));
                    if (sampleTab == null)
                    {
                        ShowQuickToast($"'{def.Name}' çerezlerini temizlemek için önce bu konteynerde bir sekme açın.");
                        return;
                    }
                    if (await sampleTab.ClearContainerBrowsingDataAsync())
                    {
                        foreach (var ct in _tabs.Where(t => t.ContainerName.Equals(def.Name, StringComparison.OrdinalIgnoreCase)))
                            ct.Reload();
                        ShowQuickToast($"◌ '{def.Name}' konteyner çerezleri temizlendi.");
                    }
                };
                btns.Children.Add(clearBtn);

                if (App.Settings.Data.Containers.Count > 1)
                {
                    var delBtn = new Button
                    {
                        Style = (Style)Application.Current.Resources["PillButton"],
                        Content = "Sil", Height = 26, Padding = new Thickness(8, 0, 8, 0),
                        ToolTip = "Konteyneri sil"
                    };
                    delBtn.Click += (_, _) =>
                    {
                        App.Settings.Data.Containers.Remove(def);
                        App.Settings.Save();
                        RefreshList();
                        RebuildTabStrips();
                    };
                    btns.Children.Add(delBtn);
                }

                Grid.SetColumn(btns, 1);
                row.Children.Add(btns);

                // Per-container theme selector row
                var themeRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                themeRow.Children.Add(new TextBlock
                {
                    Text = "Özel Tema:",
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                var themeCombo = new ComboBox
                {
                    Height = 26,
                    FontSize = 11.5,
                    Background = (Brush)Application.Current.Resources["BgBrush"],
                    Foreground = Brushes.White,
                    BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
                };
                themeCombo.Items.Add("Tarayıcı Varsayılanı");
                foreach (var tk in SettingsService.Themes.Keys) themeCombo.Items.Add(tk);
                foreach (var ct in App.Settings.Data.CustomThemes)
                    if (!SettingsService.Themes.ContainsKey(ct.Name)) themeCombo.Items.Add(ct.Name);
                themeCombo.SelectedItem = string.IsNullOrWhiteSpace(def.Theme) || !SettingsService.ThemeExists(def.Theme)
                    ? "Tarayıcı Varsayılanı"
                    : def.Theme;
                themeCombo.SelectionChanged += (_, _) =>
                {
                    var sel = themeCombo.SelectedItem as string ?? "";
                    def.Theme = sel == "Tarayıcı Varsayılanı" ? "" : sel;
                    App.Settings.Save();
                    foreach (var w in App.OpenWindows)
                    {
                        w.ApplyEffectiveThemeForActiveTab(force: true);
                        w.RebuildTabStrips();
                    }
                };
                themeRow.Children.Add(themeCombo);

                var cardStack = new StackPanel();
                cardStack.Children.Add(row);
                cardStack.Children.Add(themeRow);
                card.Child = cardStack;
                listHost.Children.Add(card);
            }
        }
        RefreshList();

        // Add new custom container form
        var addBox = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10)
        };
        var addSp = new StackPanel();
        addSp.Children.Add(new TextBlock { Text = "Yeni Özel Konteyner Ekle", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) });

        var inputRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });

        var iconBox = new TextBox
        {
            Text = "◈", Height = 30, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 6, 0),
            Background = (Brush)Application.Current.Resources["BgBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        var nameBox = new TextBox
        {
            Text = "", Height = 30, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 0),
            Background = (Brush)Application.Current.Resources["BgBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"], ToolTip = "Konteyner adı (örn: Banka, Sosyal, Yan Hesap)"
        };
        var colorBox = new TextBox
        {
            Text = "#22D3EE", Height = 30, Padding = new Thickness(6, 4, 6, 4),
            Background = (Brush)Application.Current.Resources["BgBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        Grid.SetColumn(iconBox, 0); Grid.SetColumn(nameBox, 1); Grid.SetColumn(colorBox, 2);
        inputRow.Children.Add(iconBox); inputRow.Children.Add(nameBox); inputRow.Children.Add(colorBox);
        addSp.Children.Add(inputRow);

        var newThemeCombo = new ComboBox
        {
            Height = 28,
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8),
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };
        newThemeCombo.Items.Add("Tema: Tarayıcı Varsayılanı");
        foreach (var tk in SettingsService.Themes.Keys) newThemeCombo.Items.Add(tk);
        newThemeCombo.SelectedIndex = 0;
        addSp.Children.Add(newThemeCombo);

        var addBtn = new Button
        {
            Style = (Style)Application.Current.Resources["PillButton"],
            Content = "+ Konteyner Oluştur", Height = 32, FontWeight = FontWeights.SemiBold,
            Background = (Brush)Application.Current.Resources["Accent1Brush"], Foreground = Brushes.White, BorderThickness = new Thickness(0)
        };
        addBtn.Click += (_, _) =>
        {
            var n = nameBox.Text.Trim();
            if (string.IsNullOrEmpty(n)) return;
            if (App.Settings.Data.Containers.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            {
                ShowQuickToast($"'{n}' adında bir konteyner zaten var.");
                return;
            }
            var hex = colorBox.Text.Trim();
            try { _ = (Color)ColorConverter.ConvertFromString(hex); } catch { hex = "#38BDF8"; }
            var ic = string.IsNullOrWhiteSpace(iconBox.Text) ? "⬡" : iconBox.Text.Trim();
            var chosenTheme = newThemeCombo.SelectedIndex <= 0 ? "" : (newThemeCombo.SelectedItem as string ?? "");
            App.Settings.Data.Containers.Add(new ContainerDef { Name = n, Icon = ic, Color = hex, Theme = chosenTheme });
            App.Settings.Save();
            nameBox.Text = "";
            newThemeCombo.SelectedIndex = 0;
            RefreshList();
            RebuildTabStrips();
        };
        addSp.Children.Add(addBtn);
        addBox.Child = addSp;
        Grid.SetRow(addBox, 2);
        root.Children.Add(addBox);

        dlg.Content = root;
        dlg.ShowDialog();
    }

    private void SaveNamedSessionSnapshot()
    {
        var wsTabs = _tabs.Where(t => t.WorkspaceId == _activeWorkspaceId && t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
        if (wsTabs.Count == 0)
        {
            ShowQuickToast("Bu çalışma alanında kaydedilecek web sekmesi yok.");
            return;
        }

        var wsObj = App.Settings.Data.Workspaces.FirstOrDefault(w => w.Id == _activeWorkspaceId);
        var wsName = wsObj != null ? LocalizationService.TranslateBuiltInName(wsObj.Name) : "Genel";
        var defaultName = $"{wsName} — {DateTime.Now:dd.MM HH:mm}";

        var dlg = new Window
        {
            Title = LocalizationService.T("snap.save"),
            Owner = this,
            Width = 420,
            Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)FindResource("BgBrush"),
            Foreground = Brushes.White
        };
        Win11Dwm.ApplyDarkTitleBar(dlg);

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = $"{wsName} • {wsTabs.Count} sekme anlık görüntü olarak kaydedilecek:",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 208)),
            Margin = new Thickness(0, 0, 0, 10)
        });
        var nameBox = new TextBox
        {
            Text = defaultName,
            FontSize = 13,
            Padding = new Thickness(10, 7, 10, 7),
            Background = (Brush)FindResource("SurfaceBrush"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)FindResource("AccentBrightBrush"),
            BorderThickness = new Thickness(1)
        };
        root.Children.Add(nameBox);

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var cancelBtn = new Button
        {
            Content = LocalizationService.T("btn.close"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0),
            Style = (Style)FindResource("PillButton")
        };
        var okBtn = new Button
        {
            Content = LocalizationService.T("btn.save"),
            Padding = new Thickness(18, 6, 18, 6),
            Background = (Brush)FindResource("AccentBrightBrush"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        cancelBtn.Click += (_, _) => dlg.DialogResult = false;
        okBtn.Click += (_, _) => dlg.DialogResult = true;
        nameBox.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { dlg.DialogResult = true; ke.Handled = true; }
            else if (ke.Key == Key.Escape) { dlg.DialogResult = false; ke.Handled = true; }
        };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);
        root.Children.Add(btnRow);
        dlg.Content = root;
        dlg.Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };

        if (dlg.ShowDialog() != true) return;
        var finalName = string.IsNullOrWhiteSpace(nameBox.Text) ? defaultName : nameBox.Text.Trim();

        App.Settings.Data.SavedSessions.Insert(0, new NamedSession
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = finalName,
            WorkspaceName = wsName,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Tabs = wsTabs.Select(t => new SavedTabState
            {
                Url = t.CurrentUrl,
                IsPinned = t.IsPinned,
                GroupName = t.GroupName,
                GroupColor = t.GroupColor,
                WorkspaceId = t.WorkspaceId,
                ContainerName = t.ContainerName
            }).ToList()
        });
        App.Settings.Save();
        App.ActivityLog.Log("TAB", "INFO", $"Sekme anlık görüntüsü kaydedildi: {finalName} ({wsTabs.Count} sekme)");
        ShowQuickToast($"◎ {LocalizationService.T("snap.saved_toast")}: {finalName} ({wsTabs.Count})");
    }

    private void RestoreNamedSession(NamedSession snap)
    {
        if (snap.Tabs == null || snap.Tabs.Count == 0) return;
        int firstNewIdx = -1;
        foreach (var st in snap.Tabs)
        {
            if (string.IsNullOrWhiteSpace(st.Url)) continue;
            var t = AddNewTab(st.Url, switchTo: false, containerName: st.ContainerName);
            t.IsPinned = st.IsPinned;
            t.GroupName = st.GroupName;
            t.GroupColor = st.GroupColor;
            t.WorkspaceId = _activeWorkspaceId;
            if (firstNewIdx < 0) firstNewIdx = _tabs.IndexOf(t);
        }
        RebuildTabStrips();
        if (firstNewIdx >= 0) SwitchToTab(firstNewIdx);
        ScheduleSessionSave();
        ShowQuickToast($"▸ {LocalizationService.T("snap.restored_toast")}: {snap.Name} ({snap.Tabs.Count})");
    }

    private void DeleteNamedSession(NamedSession snap)
    {
        App.Settings.Data.SavedSessions.Remove(snap);
        App.Settings.Save();
        ShowQuickToast($"× {LocalizationService.T("snap.deleted_toast")}: {snap.Name}");
    }

    private void OpenWorkspaceSnapshotsManagerDialog()
    {
        var dlg = new Window
        {
            Title = $"▤ {LocalizationService.T("snap.list")}",
            Owner = this,
            Width = 560,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("BgBrush"),
            Foreground = Brushes.White
        };
        Win11Dwm.ApplyDarkTitleBar(dlg);

        var root = new DockPanel { Margin = new Thickness(16) };
        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var saveNewBtn = new Button
        {
            Content = $"+ {LocalizationService.T("snap.save")}",
            Padding = new Thickness(12, 6, 12, 6),
            Background = (Brush)FindResource("AccentBrightBrush"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        DockPanel.SetDock(saveNewBtn, Dock.Right);
        topBar.Children.Add(saveNewBtn);
        topBar.Children.Add(new TextBlock
        {
            Text = LocalizationService.T("snap.list"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        var listPanel = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = listPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        root.Children.Add(scroll);

        void Rebuild()
        {
            listPanel.Children.Clear();
            var list = App.Settings.Data.SavedSessions;
            if (list.Count == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = "Henüz kayıtlı sekme anlık görüntüsü yok. Üstteki butondan aktif çalışma alanını kaydedebilirsin.",
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(4, 18, 4, 4)
                });
                return;
            }
            foreach (var item in list.ToList())
            {
                var snap = item;
                var card = new Border
                {
                    Background = (Brush)FindResource("SurfaceBrush"),
                    BorderBrush = (Brush)FindResource("LineBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var dp = new DockPanel();
                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var bRestore = new Button
                {
                    Content = $"▸ {LocalizationService.T("snap.restore")}",
                    Style = (Style)FindResource("PillButton"),
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                bRestore.Click += (_, _) => { RestoreNamedSession(snap); dlg.Close(); };
                var bDel = new Button
                {
                    Content = $"× {LocalizationService.T("snap.delete")}",
                    Style = (Style)FindResource("PillButton"),
                    Padding = new Thickness(10, 4, 10, 4)
                };
                bDel.Click += (_, _) => { DeleteNamedSession(snap); Rebuild(); };
                btns.Children.Add(bRestore);
                btns.Children.Add(bDel);
                DockPanel.SetDock(btns, Dock.Right);
                dp.Children.Add(btns);

                var info = new StackPanel();
                var wsBadge = string.IsNullOrWhiteSpace(snap.WorkspaceName) ? "" : $"  •  {snap.WorkspaceName}";
                info.Children.Add(new TextBlock
                {
                    Text = snap.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                });
                info.Children.Add(new TextBlock
                {
                    Text = $"{snap.Tabs.Count} sekme{wsBadge}  •  {snap.CreatedAt}",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Margin = new Thickness(0, 2, 0, 0)
                });
                var previewUrls = string.Join(" • ", snap.Tabs.Take(3).Select(t =>
                {
                    try { return new Uri(t.Url).Host; } catch { return t.Url; }
                }));
                if (!string.IsNullOrEmpty(previewUrls))
                {
                    info.Children.Add(new TextBlock
                    {
                        Text = previewUrls,
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(124, 138, 162)),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                }
                dp.Children.Add(info);
                card.Child = dp;
                listPanel.Children.Add(card);
            }
        }

        saveNewBtn.Click += (_, _) => { SaveNamedSessionSnapshot(); Rebuild(); };
        Rebuild();
        dlg.Content = root;
        dlg.ShowDialog();
    }

    private void RunCommandChain(CommandChainItem chain)
    {
        foreach (var act in chain.Actions)
        {
            switch (act)
            {
                case "compact_on": if (!_compactModeActive) ToggleCompactMode(); break;
                case "sleep_bg": SleepAllBackgroundTabs(); break;
                case "split_view": if (_splitTab == null) OpenInSplitView(App.Settings.WriteSpeedDialHtml()); break;
                case "open_notes": OpenNotes_Click(this, new RoutedEventArgs()); break;
            }
        }
    }

    private void ToggleCompactMode()
    {
        _compactModeActive = !_compactModeActive;
        App.Settings.Data.CompactMode = _compactModeActive;
        App.Settings.Save();
        if (_compactModeActive)
        {
            BookmarksBarBorder.Visibility = Visibility.Collapsed;
            SidebarRail.Visibility = Visibility.Collapsed;
            RootGrid.RowDefinitions[1].Height = new GridLength(36);
        }
        else
        {
            ApplyAestheticPreferences();
        }
        ActiveTab?.SyncViewportBounds();
    }

    // ------------------------------------------------------------------
    // Single-Instance Child Window Guard (Prevents duplicate tool windows!)
    // ------------------------------------------------------------------
    private T OpenOrFocusWindow<T>(Func<T> factory) where T : Window
    {
        var existing = Application.Current.Windows.OfType<T>().FirstOrDefault(w => w.IsLoaded || w.IsVisible);
        if (existing != null)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            existing.Focus();
            return existing;
        }
        var win = factory();
        if (win.Owner == null && win != this) win.Owner = this;
        win.Show();
        return win;
    }

    // ------------------------------------------------------------------
    // Sidebar Studio Window Launchers (#1, #5, #12, #16, #17, #24, #26, #27, #29)
    // ------------------------------------------------------------------
    private void OpenExtensions_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab != null) OpenOrFocusWindow(() => new ExtensionsWindow(ActiveTab));
    }
    private void OpenVault_Click(object sender, RoutedEventArgs e) =>
        OpenOrFocusWindow(() => new PasswordVaultWindow());
    private void OpenGxControl_Click(object sender, RoutedEventArgs e) =>
        OpenOrFocusWindow(() => new GxControlWindow(
            _tabs,
            getActiveTab: () => ActiveTab,
            sleepBg: SleepAllBackgroundTabs,
            sleepOtherWorkspaces: () => SleepInactiveWorkspaces(manual: true),
            wakeAll: () =>
            {
                foreach (var t in _tabs)
                    if (t.IsSleeping) t.WakeTab();
                RebuildTabStrips();
            },
            closeTab: t => { int idx = _tabs.IndexOf(t); if (idx >= 0) CloseTab(idx); },
            onToggleTabSleep: t =>
            {
                if (t == ActiveTab) return;
                if (t.IsSleeping) t.WakeTab(); else t.SleepTab();
                RebuildTabStrips();
            }));
    public void OpenOrFocusUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        static string Norm(string u)
        {
            var s = (u ?? "").Trim();
            int hash = s.IndexOf('#');
            if (hash >= 0) s = s[..hash];
            return s.TrimEnd('/').ToLowerInvariant();
        }
        var target = Norm(url);
        foreach (var win in App.OpenWindows)
        {
            for (int i = 0; i < win._tabs.Count; i++)
            {
                var t = win._tabs[i];
                if (Norm(t.CurrentUrl) == target)
                {
                    if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
                    win.Activate();
                    if (t.WorkspaceId != win._activeWorkspaceId)
                        win.SwitchWorkspace(t.WorkspaceId);
                    win.SwitchToTab(i);
                    win.RebuildTabStrips();
                    return;
                }
            }
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        AddNewTab(url, switchTo: true);
    }

    private Window? _customWidgetsWin;

    public void OpenCustomWidgetsManagerDialog()
    {
        if (_customWidgetsWin != null && _customWidgetsWin.IsLoaded)
        {
            if (_customWidgetsWin.WindowState == WindowState.Minimized) _customWidgetsWin.WindowState = WindowState.Normal;
            _customWidgetsWin.Activate();
            return;
        }

        static SolidColorBrush SafeB(string hex, string fb = "#7E9AD0")
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fb)); }
        }

        var dlg = new Window
        {
            Owner = this,
            Title = "Aether — Widget Stüdyosu & Özel Kartlar",
            Width = 850,
            Height = 640,
            MinWidth = 740,
            MinHeight = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Foreground = Brushes.White
        };
        dlg.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        _customWidgetsWin = dlg;
        dlg.Closed += (_, _) => _customWidgetsWin = null;

        void SyncNewTabs()
        {
            App.Settings.Save();
            App.Settings.WriteSpeedDialHtml();
            foreach (var w in App.OpenWindows) w.RefreshOpenNewTabs();
        }

        var root = new DockPanel { Margin = new Thickness(16) };

        // Top: Built-in quick toggles (GitHub Repos + War Thunder Sale Calendar)
        var topBar = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12)
        };
        topBar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        topBar.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        var topStack = new StackPanel();
        var ghDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var ghChk = new CheckBox
        {
            Content = "⌘ GitHub Repoları",
            IsChecked = App.Settings.Data.NewTabShowGitHubRepos,
            Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
        };
        var ghSaveBtn = new Button
        {
            Style = (Style)Application.Current.Resources["PillButton"],
            Content = "Kaydet", Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(6, 0, 0, 0)
        };
        var ghUserBox = new TextBox
        {
            Text = App.Settings.Data.GitHubReposUsername ?? "",
            Width = 190, Height = 28, Padding = new Thickness(8, 3, 8, 3),
            Foreground = Brushes.White, CaretBrush = Brushes.White, VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "GitHub kullanıcı adı (örn. octocat)"
        };
        ghUserBox.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        ghUserBox.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
        ghSaveBtn.Click += (_, _) =>
        {
            App.Settings.Data.NewTabShowGitHubRepos = ghChk.IsChecked == true;
            App.Settings.Data.GitHubReposUsername = (ghUserBox.Text ?? "").Trim().TrimStart('@');
            SyncNewTabs();
            ShowQuickToast("GitHub widget ayarları güncellendi.");
        };
        ghChk.Checked += (_, _) => { App.Settings.Data.NewTabShowGitHubRepos = true; SyncNewTabs(); };
        ghChk.Unchecked += (_, _) => { App.Settings.Data.NewTabShowGitHubRepos = false; SyncNewTabs(); };
        DockPanel.SetDock(ghSaveBtn, Dock.Right);
        DockPanel.SetDock(ghUserBox, Dock.Right);
        ghDock.Children.Add(ghSaveBtn);
        ghDock.Children.Add(ghUserBox);
        ghDock.Children.Add(ghChk);

        topStack.Children.Add(ghDock);
        topBar.Child = topStack;
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        // Main 2-column grid
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(255) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftDock = new DockPanel { Margin = new Thickness(0, 0, 14, 0) };

        // Quick Templates section at top of left panel
        var tplBox = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        tplBox.Children.Add(new TextBlock
        {
            Text = "HAZIR ŞABLONDAN EKLE", FontSize = 10.5, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(2, 0, 0, 6)
        });
        var tplWrap = new WrapPanel();
        tplBox.Children.Add(tplWrap);
        DockPanel.SetDock(tplBox, Dock.Top);
        leftDock.Children.Add(tplBox);

        // Reorder bar at bottom
        var reorderRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        var upBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "↑ Yukarı", Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0) };
        var dnBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "↓ Aşağı", Height = 28, Padding = new Thickness(10, 0, 10, 0) };
        reorderRow.Children.Add(upBtn);
        reorderRow.Children.Add(dnBtn);
        DockPanel.SetDock(reorderRow, Dock.Bottom);
        leftDock.Children.Add(reorderRow);

        var list = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, Padding = new Thickness(4) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var listBorder = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = list };
        listBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        listBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        leftDock.Children.Add(listBorder);
        Grid.SetColumn(leftDock, 0);
        grid.Children.Add(leftDock);

        var editorPanel = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
        var editorScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = editorPanel };
        Grid.SetColumn(editorScroll, 1);
        grid.Children.Add(editorScroll);
        root.Children.Add(grid);

        App.Settings.Data.CustomWidgets ??= [];
        CustomWidgetItem? selected = App.Settings.Data.CustomWidgets.FirstOrDefault();
        bool suppress = false;

        static string KindHelp(string kind) => kind switch
        {
            "checklist" => "✧ Her satıra bir görev yaz. Yeni Sekmede işaretlediklerin otomatik kaydedilir.\nÖrnek:\nMatematik ödevini bitir\nGitHub güncellemesini yayınla",
            "links" or "link" => "✧ Her satıra:  Ad | https://site.com  şeklinde birden fazla bağlantı yazabilirsin.\nÖrnek:\nYouTube | https://youtube.com\nGitHub | https://github.com",
            "countdown" => "✧ Hedef tarihi YYYY-AA-GG (veya YYYY-AA-GG HH:MM) formatında gir.\nÖrnek: 2027-05-08",
            "progress" => "✧ Mevcut/Hedef veya yüzde değeri gir.\nÖrnek: 65/100  veya  72%",
            "iframe" => "✧ Gömülecek sayfanın/widget'ın https:// adresini yapıştır (örn. hava durumu, Spotify/YouTube embed, takvim).",
            "html" => "✧ Kendi HTML, inline CSS veya <script> kodunu yazabilirsin. Örnek:\n<div style='font-size:18px;font-weight:700;'>Merhaba!</div>",
            _ => "✧ İstediğin düz metin, hatırlatma veya kısa notu buraya yazabilirsin."
        };

        void Populate(string? selId = null)
        {
            suppress = true;
            try
            {
                list.Items.Clear();
                foreach (var cw in App.Settings.Data.CustomWidgets)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(new Border
                    {
                        Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                        Background = SafeB(cw.AccentColor), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = $"{cw.Icon} {cw.Title}" + (cw.Enabled ? "" : " (Gizli)"),
                        Foreground = cw.Enabled ? Brushes.White : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    var li = new ListBoxItem { Content = row, Tag = cw, Padding = new Thickness(8, 7, 8, 7) };
                    list.Items.Add(li);
                    if (cw.Id == (selId ?? selected?.Id)) list.SelectedItem = li;
                }
            }
            finally { suppress = false; }
        }

        void Render(CustomWidgetItem? cw)
        {
            editorPanel.Children.Clear();
            if (cw == null)
            {
                editorPanel.Children.Add(new TextBlock
                {
                    Text = "Henüz özel widget eklemedin.\n\nSol üstteki 'HAZIR ŞABLONDAN EKLE' butonlarından birine (Not, Liste, Linkler, Sayaç, Hedef, Embed veya HTML) tıklayarak saniyeler içinde kendi widget'ını oluşturabilirsin.",
                    TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    FontSize = 13, LineHeight = 20, Margin = new Thickness(10, 28, 10, 0)
                });
                return;
            }

            TextBox StyledTb(string text, int height = 32, bool multi = false)
            {
                var tb = new TextBox
                {
                    Text = text, Height = height, Padding = new Thickness(8, 5, 8, 5),
                    Foreground = Brushes.White, CaretBrush = Brushes.White,
                    AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    VerticalScrollBarVisibility = multi ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                    VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center
                };
                tb.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
                tb.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
                return tb;
            }

            // Icon + Title + quick icon chips
            var topRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var iconTb = StyledTb(cw.Icon); iconTb.TextAlignment = TextAlignment.Center; iconTb.FontSize = 14; iconTb.Margin = new Thickness(0, 0, 8, 0);
            var titleTb = StyledTb(cw.Title);
            Grid.SetColumn(iconTb, 0); Grid.SetColumn(titleTb, 1);
            topRow.Children.Add(iconTb); topRow.Children.Add(titleTb);
            editorPanel.Children.Add(new TextBlock { Text = "Simge & Başlık", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
            editorPanel.Children.Add(topRow);

            var iconChips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var g in new[] { "✦", "✎", "✓", "↗", "⏳", "▤", "◎", "▭", "❖", "♪", "▤", "◈" })
            {
                var glyph = g;
                var b = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = glyph, Width = 28, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 4), FontSize = 11.5 };
                b.Click += (_, _) => iconTb.Text = glyph;
                iconChips.Children.Add(b);
            }
            editorPanel.Children.Add(iconChips);

            // Type + Size + Height row
            var metaGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });

            var kindCol = new StackPanel();
            kindCol.Children.Add(new TextBlock { Text = "Widget Türü", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
            var kindCombo = new ComboBox { Height = 32 };
            var kinds = new[] { ("note", "✎ Mini Not"), ("checklist", "✓ Kontrol Listesi"), ("links", "↗ Hızlı Bağlantılar"), ("countdown", "⏳ Geri Sayım"), ("progress", "▤ Hedef / İlerleme"), ("iframe", "◎ Gömülü Web (iframe)"), ("html", "▭ Özel HTML / CSS") };
            foreach (var (k, lbl) in kinds) kindCombo.Items.Add(new ComboBoxItem { Content = lbl, Tag = k });
            var curKind = (cw.Kind ?? "note").ToLowerInvariant() == "link" ? "links" : (cw.Kind ?? "note").ToLowerInvariant();
            kindCombo.SelectedIndex = Math.Max(0, Array.FindIndex(kinds, x => x.Item1 == curKind));
            kindCol.Children.Add(kindCombo);
            Grid.SetColumn(kindCol, 0); metaGrid.Children.Add(kindCol);

            var sizeCol = new StackPanel();
            sizeCol.Children.Add(new TextBlock { Text = "Genişlik", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
            var sizeCombo = new ComboBox { Height = 32 };
            sizeCombo.Items.Add(new ComboBoxItem { Content = "Dar", Tag = "sm" });
            sizeCombo.Items.Add(new ComboBoxItem { Content = "Orta", Tag = "md" });
            sizeCombo.Items.Add(new ComboBoxItem { Content = "Geniş", Tag = "lg" });
            sizeCombo.SelectedIndex = (cw.Size ?? "md").ToLowerInvariant() switch { "sm" => 0, "lg" => 2, _ => 1 };
            sizeCol.Children.Add(sizeCombo);
            Grid.SetColumn(sizeCol, 2); metaGrid.Children.Add(sizeCol);

            var hCol = new StackPanel();
            hCol.Children.Add(new TextBlock { Text = "Yükseklik", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
            var hTb = StyledTb((cw.HeightPx <= 0 ? 190 : cw.HeightPx).ToString(), 32);
            hCol.Children.Add(hTb);
            Grid.SetColumn(hCol, 4); metaGrid.Children.Add(hCol);
            editorPanel.Children.Add(metaGrid);

            // Accent color picker
            var chosenAccent = cw.AccentColor ?? "";
            var accRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            accRow.Children.Add(new TextBlock { Text = "Vurgu Rengi:", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            foreach (var hex in new[] { "", "#7E9AD0", "#A855F7", "#34D399", "#F59E0B", "#F43F5E", "#38BDF8", "#E2E8F0" })
            {
                var hx = hex;
                var dotBtn = new Button
                {
                    Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(0),
                    Background = string.IsNullOrEmpty(hx) ? (Brush)Application.Current.Resources["AccentBrightBrush"] : SafeB(hx),
                    BorderBrush = string.Equals(chosenAccent, hx, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent,
                    BorderThickness = new Thickness(2),
                    ToolTip = string.IsNullOrEmpty(hx) ? "Tema Rengi" : hx
                };
                dotBtn.Click += (_, _) => { chosenAccent = hx; cw.AccentColor = hx; Render(cw); };
                accRow.Children.Add(dotBtn);
            }
            editorPanel.Children.Add(accRow);

            // Contextual help banner
            var helpBanner = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(38, 126, 154, 208)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 126, 154, 208)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 10)
            };
            var helpTxt = new TextBlock { Text = KindHelp(curKind), FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), TextWrapping = TextWrapping.Wrap, LineHeight = 16 };
            helpBanner.Child = helpTxt;
            editorPanel.Children.Add(helpBanner);
            hCol.Visibility = curKind is "iframe" or "html" ? Visibility.Visible : Visibility.Collapsed;
            kindCombo.SelectionChanged += (_, _) =>
            {
                var k = (kindCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "note";
                helpTxt.Text = KindHelp(k);
                hCol.Visibility = k is "iframe" or "html" ? Visibility.Visible : Visibility.Collapsed;
            };

            editorPanel.Children.Add(new TextBlock { Text = "Alt Başlık / Açıklama (isteğe bağlı)", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
            var subTb = StyledTb(cw.Subtitle ?? ""); subTb.Margin = new Thickness(0, 0, 0, 10);
            editorPanel.Children.Add(subTb);

            editorPanel.Children.Add(new TextBlock { Text = "İçerik", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
            var contentTb = StyledTb(cw.Content ?? "", height: 120, multi: true); contentTb.Margin = new Thickness(0, 0, 0, 10);
            editorPanel.Children.Add(contentTb);

            var enabledChk = new CheckBox { Content = "Yeni Sekmede Göster", IsChecked = cw.Enabled, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 14) };
            editorPanel.Children.Add(enabledChk);

            var actions = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var leftActs = new StackPanel { Orientation = Orientation.Horizontal };
            var saveBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = "✓ Kaydet", Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 8, 0),
                Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0)
            };
            saveBtn.SetResourceReference(Control.BackgroundProperty, "Accent1Brush");
            saveBtn.Click += (_, _) =>
            {
                cw.Icon = string.IsNullOrWhiteSpace(iconTb.Text) ? "✦" : iconTb.Text.Trim();
                cw.Title = string.IsNullOrWhiteSpace(titleTb.Text) ? "Özel Widget" : titleTb.Text.Trim();
                cw.Kind = (kindCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "note";
                cw.Size = (sizeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "md";
                cw.HeightPx = int.TryParse(hTb.Text, out var parsedH) ? Math.Clamp(parsedH, 100, 480) : 190;
                cw.Subtitle = subTb.Text ?? "";
                cw.Content = contentTb.Text ?? "";
                cw.Enabled = enabledChk.IsChecked == true;
                SyncNewTabs();
                Populate(cw.Id);
                ShowQuickToast($"'{cw.Title}' widget'ı kaydedildi.");
            };
            var dupBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "⧉ Kopyala", Height = 32, Padding = new Thickness(12, 0, 12, 0) };
            dupBtn.Click += (_, _) =>
            {
                var copy = new CustomWidgetItem { Title = (cw.Title ?? "Özel Widget") + " (Kopya)", Icon = cw.Icon ?? "✦", Kind = cw.Kind ?? "note", Size = cw.Size ?? "md", HeightPx = cw.HeightPx, AccentColor = cw.AccentColor ?? "", Subtitle = cw.Subtitle ?? "", Content = cw.Content ?? "", Enabled = cw.Enabled };
                App.Settings.Data.CustomWidgets.Add(copy);
                SyncNewTabs();
                selected = copy;
                Populate(copy.Id);
                Render(copy);
            };
            leftActs.Children.Add(saveBtn);
            leftActs.Children.Add(dupBtn);

            var delBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = "× Sil", Height = 32, Padding = new Thickness(12, 0, 12, 0),
                Background = new SolidColorBrush(Color.FromRgb(127, 29, 29)), Foreground = Brushes.White, BorderThickness = new Thickness(0)
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += (_, _) =>
            {
                App.Settings.Data.CustomWidgets.Remove(cw);
                SyncNewTabs();
                selected = App.Settings.Data.CustomWidgets.FirstOrDefault();
                Populate(selected?.Id);
                Render(selected);
            };
            actions.Children.Add(delBtn);
            actions.Children.Add(leftActs);
            editorPanel.Children.Add(actions);
        }

        // Populate 1-click template buttons
        void AddTemplateBtn(string label, Func<CustomWidgetItem> factory)
        {
            var b = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = label, Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 5, 5), FontSize = 11 };
            b.Click += (_, _) =>
            {
                var created = factory();
                App.Settings.Data.CustomWidgets.Add(created);
                SyncNewTabs();
                selected = created;
                Populate(created.Id);
                Render(created);
            };
            tplWrap.Children.Add(b);
        }
        AddTemplateBtn("+ ✎ Not", () => new() { Icon = "✎", Title = "Hızlı Not", Kind = "note", Content = "Buraya hatırlatmanı yaz...", AccentColor = "#7E9AD0" });
        AddTemplateBtn("+ ✓ Liste", () => new() { Icon = "✓", Title = "Günlük Liste", Kind = "checklist", Content = "İlk görev\nİkinci görev\nÜçüncü görev", AccentColor = "#34D399" });
        AddTemplateBtn("+ ↗ Linkler", () => new() { Icon = "↗", Title = "Sık Kullanılanlar", Kind = "links", Content = "GitHub | https://github.com\nYouTube | https://youtube.com", AccentColor = "#38BDF8" });
        AddTemplateBtn("+ ⏳ Sayaç", () => new() { Icon = "⏳", Title = "Geri Sayım", Kind = "countdown", Subtitle = "Büyük gün!", Content = DateTime.Now.AddDays(30).ToString("yyyy-MM-dd"), AccentColor = "#F59E0B" });
        AddTemplateBtn("+ ▤ Hedef", () => new() { Icon = "▤", Title = "Hedef Takibi", Kind = "progress", Subtitle = "Tamamlanan", Content = "40/100", AccentColor = "#A855F7" });
        AddTemplateBtn("+ ◎ Embed", () => new() { Icon = "◎", Title = "Web Embed", Kind = "iframe", HeightPx = 210, Content = "https://wttr.in/?format=3", AccentColor = "#38BDF8" });
        AddTemplateBtn("+ ▭ HTML", () => new() { Icon = "▭", Title = "Özel HTML", Kind = "html", HeightPx = 160, Content = "<div style='font-size:15px;font-weight:700;'>Özel Widget</div><div style='color:#94a3b8;font-size:12px;margin-top:4px;'>HTML ve CSS ile dilediğini tasarla.</div>", AccentColor = "#F43F5E" });

        upBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            int idx = App.Settings.Data.CustomWidgets.IndexOf(selected);
            if (idx > 0)
            {
                App.Settings.Data.CustomWidgets.RemoveAt(idx);
                App.Settings.Data.CustomWidgets.Insert(idx - 1, selected);
                SyncNewTabs();
                Populate(selected.Id);
            }
        };
        dnBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            int idx = App.Settings.Data.CustomWidgets.IndexOf(selected);
            if (idx >= 0 && idx < App.Settings.Data.CustomWidgets.Count - 1)
            {
                App.Settings.Data.CustomWidgets.RemoveAt(idx);
                App.Settings.Data.CustomWidgets.Insert(idx + 1, selected);
                SyncNewTabs();
                Populate(selected.Id);
            }
        };

        list.SelectionChanged += (_, _) =>
        {
            if (suppress) return;
            if (list.SelectedItem is ListBoxItem li && li.Tag is CustomWidgetItem cw)
            {
                selected = cw;
                Render(cw);
            }
        };

        Populate(selected?.Id);
        Render(selected);
        dlg.Content = root;
        dlg.Show();
    }

    private void OpenNotes_Click(object sender, RoutedEventArgs e) =>
        OpenOrFocusWindow(() => new NotesAndReadingWindow(ActiveTab?.CurrentUrl ?? "", ActiveTab?.CurrentTitle ?? "", OpenOrFocusUrl));
    private void OpenUserScripts() => OpenOrFocusWindow(() => new UserScriptsWindow());
    private void OpenImportAndBackup() => OpenOrFocusWindow(() => new ImportAndBackupWindow(RebuildBookmarksBar));
    private void OpenRss_Click(object sender, RoutedEventArgs e) => OpenOrFocusWindow(() => new RssReaderWindow(u => AddNewTab(u, true)));
    private void OpenAi_Click(object sender, RoutedEventArgs e) =>
        OpenOrFocusWindow(() => new AiAssistantWindow(
            getPageContext: async () =>
            {
                if (ActiveTab == null) return ("", "", "");
                var txt = await ActiveTab.GetPageTextForAiAsync();
                return (ActiveTab.CurrentTitle ?? "", ActiveTab.CurrentUrl ?? "", txt);
            },
            onExecuteBrowserAction: ExecuteAgentCommand));
}
