using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AetherV2.Core;
using AetherV2.Engine;
using AetherV2.UI;

namespace AetherV2;

public partial class MainWindow : Window
{
    public bool IsPrivate { get; }
    private readonly string _profileDir;
    private readonly List<BrowserTab> _tabs = [];
    private sealed record ClosedTabSnapshot(string Url, string Title, string ContainerName, string GroupName, string GroupColor, string WorkspaceId, int OriginalIndex);
    private readonly Stack<ClosedTabSnapshot> _closedTabs = new();
    private readonly List<(string Title, string Url, DateTime ClosedAt)> _closedTabsHistory = [];
    private readonly HashSet<string> _collapsedTabGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<BrowserTab> _selectedTabs = [];
    private readonly DownloadService _downloads = new();
    private readonly DispatcherTimer _sleepTimer;
    private readonly DispatcherTimer _sessionSaveTimer;
    private readonly DispatcherTimer _updateWatchTimer;
    private DispatcherTimer? _ghPeriodicTimer;
    private readonly DispatcherTimer _clipboardPollTimer;
    private string _bootCodeSignature = "";
    private string _dismissedSignature = "";
    private string _fsNotifiedSignature = "";
    private string _lastDetectedSignature = "";
    private int _updateCheckRunning;
    private bool _isUpdating;
    private bool _hasPendingUpdate;
    private DispatcherTimer? _fsUpdateToastTimer;
    private DispatcherTimer? _quickToastTimer;
    private bool _isWebFullscreen;
    private WindowState _preFullscreenState = WindowState.Normal;
    private bool _preFullscreenWebPanelVisible;
    private bool _preFullscreenFindBarVisible;
    private int _activeIndex = -1;
    private bool _isLoading;
    private bool _selectAllOnMouseUp;

    private GameDetectorService? _gameDetector;
    private string? _preAutoGameModeId;

    // Tab Dragging state (reorder, single-tab window move, tear-off detach, cross-window merge)
    private int _dragTabIndex = -1;
    private Point _dragStartScreen;
    private long _dragStartTick;
    private double _dragTabOffsetX = 90;
    private bool _isDraggingTab;
    private bool _isSingleTabDragging;
    private MainWindow? _highlightedDockTarget;
    private int _currentDockGapIndex = -1;
    private long _lastShortcutTick;
    private string _lastShortcutKey = "";

    public MainWindow(string? initialUrl = null, bool isPrivate = false, BrowserTab? adoptedTab = null)
    {
        InitializeComponent();
        IsPrivate = isPrivate;
        _profileDir = isPrivate
            ? Path.Combine(Path.GetTempPath(), $"aether_v2_private_{Guid.NewGuid():N}")
            : App.Settings.WebView2ProfileDir;

        App.OpenWindows.Add(this);
        DownloadsList.ItemsSource = _downloads.Items;
        _downloads.Items.CollectionChanged += (_, _) => SyncDownloadsBadgeAndFilter();
        InitMediaCenterPreferences();
        _ = Task.Run(() => _downloads.RestoreInterruptedIdmDownloads());
        Loaded += (_, _) =>
        {
            UpdateVersionBadge("up_to_date");
            _ = Task.Delay(2000).ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = RefreshExtensionsToolbarAsync()));
            if (!IsPrivate && !string.IsNullOrWhiteSpace(App.Settings.Data.GitHubUpdateRepo))
            {
                // Restore already-staged update if downloaded in a previous session
                var preStaged = GitHubUpdateService.TryGetValidStagedUpdate();
                if (preStaged != null)
                {
                    _stagedUpdate = preStaged;
                    _hasPendingUpdate = true;
                    ShowStagedUpdateReadyUi(preStaged);
                }

                _ = Task.Delay(3500).ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = CheckGitHubUpdatesAsync(manual: false)));
                _ghPeriodicTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
                _ghPeriodicTimer.Tick += (_, _) => _ = CheckGitHubUpdatesAsync(manual: false);
                _ghPeriodicTimer.Start();
            }
            if (!IsPrivate && App.Settings.Data.AutoSyncOnStartStop && !string.IsNullOrWhiteSpace(App.Settings.Data.SyncFolderPath))
            {
                _ = Task.Delay(2200).ContinueWith(_ =>
                {
                    var res = ProfileSyncService.SyncBidirectional(App.Settings, isShutdown: false);
                    if (res.Ok)
                    {
                        App.ActivityLog.Log("SYNC", "INFO", res.Message);
                        if (res.NeedsUiRefresh)
                            Dispatcher.BeginInvoke(() => { RebuildBookmarksBar(); UpdateWorkspaceButton(); ApplyEffectiveThemeForActiveTab(force: true); });
                    }
                });
            }
            InitDownloadSchedulerTimer();
        };

        if (IsPrivate)
        {
            Title = "Aether Browser — Gizli Pencere";
            PrivateBadge.Visibility = Visibility.Visible;
        }

        LoadBrandLogo();
        ApplySavedLayoutState();
        ApplyUiLanguage();
        if (adoptedTab == null) RestoreSavedWindowBounds();
        RebuildBookmarksBar();

        App.Favicons.FaviconLoaded += OnFaviconLoaded;
        SourceInitialized += OnSourceInitialized;
        StateChanged += OnWindowStateChanged;
        PreviewKeyDown += OnWindowKeyDown;
        Closing += OnWindowClosing;
        Deactivated += OnWindowDeactivated;
        Activated += (_, _) => OnWindowActivatedRestoreFocus();
        ViewportHost.SizeChanged += (_, _) => { if (IdmVideoBadgePopup.IsOpen) UpdateIdmVideoBadge(); };

        // Wire persistent tab-strip drag handlers on HorizontalTabsHost (never destroyed on rebuild!)
        HorizontalTabsHost.MouseMove += HorizontalTabsHost_MouseMove;
        HorizontalTabsHost.MouseLeftButtonUp += HorizontalTabsHost_MouseLeftButtonUp;
        HorizontalTabsHost.LostMouseCapture += HorizontalTabsHost_LostMouseCapture;

        // Brave-style Memory Saver + Scheduled Day/Night Auto-Theme check
        _sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _sleepTimer.Tick += (_, _) => { SleepIdleTabs(); WakeDueSnoozedTabs(); ApplyScheduledThemeIfEnabled(); };
        _sleepTimer.Start();
        Dispatcher.BeginInvoke(WakeDueSnoozedTabs, DispatcherPriority.ApplicationIdle);
        // Load cached Brave Nightly official scriptlets (vaft-ublock-origin.js) & sync latest in background
        ContentFilterEngine.LoadCachedBraveScriptlets(App.Settings.ProfileDir);
        _ = Task.Run(async () =>
        {
            bool synced = await ContentFilterEngine.SyncBraveScriptletsAsync(App.Settings.ProfileDir, force: false);
            if (synced)
                _ = Dispatcher.BeginInvoke(() => { foreach (var tabItem in _tabs.ToList()) _ = tabItem.RefreshContentFilterScriptAsync(); });
        });

        // Single combined startup background refresh -> at most ONE RefreshOpenNewTabs() (zero flicker!)
        _ = Task.Run(async () =>
        {
            var tasks = new List<Task<bool>>();
            if (App.Settings.Data.NewTabShowFreeGames && FreeGamesService.GetCached().Count == 0)
                tasks.Add(Task.Run(async () => (await FreeGamesService.RefreshAsync(force: false)).Count > 0));
            if (tasks.Count == 0) return;
            var results = await Task.WhenAll(tasks);
            if (results.Any(r => r))
                _ = Dispatcher.BeginInvoke(RefreshOpenNewTabs);
        });

        // Auto Game Mode Detector & Mode Automation Engine (only on first non-private window to avoid duplicate polling)
        if (!IsPrivate && App.OpenWindows.Count <= 1)
        {
            _gameDetector = new GameDetectorService();
            _gameDetector.GameStateChanged += OnDetectedGameChanged;
            _gameDetector.Start();
            StartModeAutomationEngine();
        }

        // Close Omnibox dropdown cleanly on window move, resize, or Alt+Tab deactivation
        Deactivated += (_, _) => { OmniboxPopup.IsOpen = false; };
        LocationChanged += (_, _) => { if (OmniboxPopup.IsOpen) OmniboxPopup.IsOpen = false; };
        SizeChanged += (_, _) => { if (OmniboxPopup.IsOpen) OmniboxPopup.IsOpen = false; };

        // Zen Auto-Collapsing Vertical Sidebar smooth animated hover expand/collapse (with 220ms leave grace)
        var vCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        void AnimateVerticalPaneWidth(double targetWidth)
        {
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var anim = new System.Windows.Media.Animation.DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
            VerticalTabsPane.BeginAnimation(FrameworkElement.WidthProperty, anim);
        }
        vCollapseTimer.Tick += (_, _) =>
        {
            vCollapseTimer.Stop();
            if (App.Settings.Data.AutoCollapseVerticalTabs && !VerticalTabsPane.IsMouseOver)
                AnimateVerticalPaneWidth(46);
        };
        VerticalTabsPane.MouseEnter += (_, _) =>
        {
            vCollapseTimer.Stop();
            if (App.Settings.Data.AutoCollapseVerticalTabs)
                AnimateVerticalPaneWidth(Math.Clamp(App.Settings.Data.VerticalTabsWidth, 160, 320));
        };
        VerticalTabsPane.MouseLeave += (_, _) =>
        {
            if (App.Settings.Data.AutoCollapseVerticalTabs)
            {
                vCollapseTimer.Stop();
                vCollapseTimer.Start();
            }
        };

        // Debounced auto-save session ("Kaldığın Yerden Devam Et" survives even sudden closes!)
        _sessionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _sessionSaveTimer.Tick += (_, _) => { _sessionSaveTimer.Stop(); PersistCurrentSession(); };

        // Wire v1-exact Media Center live log & full-browser ActivityLog
        _downloads.LogEmitted += (lvl, msg) => App.ActivityLog.Log("DL", lvl, msg);
        _downloads.Items.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(() => { UpdateDownloadsTabBadge(); UpdateTaskbarDownloadProgress(); });
        _taskbarDlTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _taskbarDlTimer.Tick += (_, _) => UpdateTaskbarDownloadProgress();
        // ActivityLog is now viewed cleanly inside the dedicated DiagnosticsLogWindow (outside Media Center)

        // Omnibox Context Menu with "Yapıştır ve Git" (Paste & Go)
        var urlCtx = new ContextMenu();
        var mPasteGo = new MenuItem { Header = LocalizationService.T("ctx.paste_go") };
        mPasteGo.Click += (_, _) =>
        {
            if (Clipboard.ContainsText())
            {
                var txt = Clipboard.GetText().Trim();
                if (!string.IsNullOrEmpty(txt)) { ActiveTab?.Navigate(txt); UnfocusUrlBar(); }
            }
        };
        var mCopyUrl = new MenuItem { Header = LocalizationService.T("ctx.copy_url") };
        mCopyUrl.Click += (_, _) => { if (!string.IsNullOrEmpty(UrlBox.Text)) Clipboard.SetText(UrlBox.Text); };
        var mCleanCopy = new MenuItem { Header = LocalizationService.T("menu.clean_copy") };
        mCleanCopy.Click += (_, _) => CopyCleanActiveUrl();
        var mSelAll = new MenuItem { Header = LocalizationService.T("ctx.select_all") };
        mSelAll.Click += (_, _) => { UrlBox.Focus(); UrlBox.SelectAll(); };
        urlCtx.Items.Add(mPasteGo); urlCtx.Items.Add(mCopyUrl); urlCtx.Items.Add(mCleanCopy); urlCtx.Items.Add(new Separator()); urlCtx.Items.Add(mSelAll);
        UrlBox.ContextMenu = urlCtx;

        // User-controlled Live Update Watcher (checks source changes every 2.5s; never force-restarts!)
        _bootCodeSignature = ComputeSourceSignature();
        _updateWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _updateWatchTimer.Tick += (_, _) => CheckForAvailableUpdate();
        _updateWatchTimer.Start();

        _clipboardPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _clipboardPollTimer.Tick += (_, _) => App.ClipboardHistory.PollClipboard(_isBrowserLocked);
        _clipboardPollTimer.Start();

        LocationChanged += OnWindowLocationChangedForDocking;
        System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;

        // Restore recently closed tabs stack across restarts (so Ctrl+Shift+T & Ctrl+Shift+A work right after launch!)
        if (!IsPrivate && adoptedTab == null)
        {
            var prevSess = App.Settings.LoadSession();
            if (prevSess.ClosedTabs != null && prevSess.ClosedTabs.Count > 0)
            {
                foreach (var ct in prevSess.ClosedTabs.AsEnumerable().Reverse())
                {
                    if (!string.IsNullOrWhiteSpace(ct.Url))
                        _closedTabs.Push(new ClosedTabSnapshot(ct.Url, ct.Title, ct.ContainerName, ct.GroupName, ct.GroupColor, ct.WorkspaceId, ct.OriginalIndex));
                }
                foreach (var ct in prevSess.ClosedTabs.Take(25))
                {
                    if (!string.IsNullOrWhiteSpace(ct.Url))
                    {
                        var dt = ct.ClosedAtUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds(ct.ClosedAtUnix).LocalDateTime : DateTime.Now;
                        _closedTabsHistory.Add((string.IsNullOrWhiteSpace(ct.Title) ? ct.Url : ct.Title, ct.Url, dt));
                    }
                }
            }
        }

        // Adopt an existing live BrowserTab (zero-reload tear-off!), or restore session / open URL
        if (adoptedTab != null)
        {
            AdoptLiveTab(adoptedTab, insertIndex: 0, switchTo: true);
        }
        else if (!string.IsNullOrEmpty(initialUrl))
        {
            AddNewTab(initialUrl, switchTo: true);
        }
        else if (!IsPrivate && (App.Settings.Data.StartupMode == "restore" || App.Settings.Data.StartupMode == "restore_home"))
        {
            bool openOnHome = App.Settings.Data.StartupMode == "restore_home";
            var sess = App.Settings.LoadSession();
            if (sess.RichTabs.Count > 0)
            {
                int targetIdx = Math.Clamp(sess.ActiveIndex, 0, sess.RichTabs.Count - 1);
                for (int i = 0; i < sess.RichTabs.Count; i++)
                {
                    var st = sess.RichTabs[i];
                    bool isTarget = !openOnHome && i == targetIdx;
                    var t = AddNewTab(
                        st.Url,
                        switchTo: false,
                        containerName: st.ContainerName,
                        startSleeping: !isTarget && App.Settings.Data.SleepOnStartup,
                        initialTitle: st.Title,
                        suppressAutoplayOnce: true);
                    t.IsPinned = st.IsPinned;
                    t.GroupName = st.GroupName;
                    t.GroupColor = st.GroupColor;
                    t.WorkspaceId = string.IsNullOrWhiteSpace(st.WorkspaceId) ? "default" : st.WorkspaceId;
                    t.RestoreNavHistory(st.NavHistory, st.NavHistoryIndex);
                }
                if (openOnHome)
                {
                    _activeWorkspaceId = _tabs[targetIdx].WorkspaceId;
                    NormalizeContiguousTabGroups();
                    UpdateWorkspaceButton();
                    UpdateModeButton();
                    AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
                }
                else
                {
                    var targetTab = _tabs[targetIdx];
                    _activeWorkspaceId = targetTab.WorkspaceId;
                    NormalizeContiguousTabGroups();
                    UpdateWorkspaceButton();
                    UpdateModeButton();
                    SwitchToTab(Math.Max(0, _tabs.IndexOf(targetTab)));
                }
            }
            else if (sess.Tabs.Count > 0)
            {
                int targetIdx = Math.Clamp(sess.ActiveIndex, 0, sess.Tabs.Count - 1);
                for (int i = 0; i < sess.Tabs.Count; i++)
                {
                    AddNewTab(
                        sess.Tabs[i],
                        switchTo: false,
                        startSleeping: (openOnHome || i != targetIdx) && App.Settings.Data.SleepOnStartup,
                        suppressAutoplayOnce: true);
                }
                if (openOnHome) AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
                else SwitchToTab(targetIdx);
            }
            else
            {
                AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
            }
        }
        else if (!IsPrivate && App.Settings.Data.StartupMode == "home_url")
        {
            AddNewTab(App.Settings.Data.HomeUrl, switchTo: true);
        }
        else
        {
            AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
        }

        if (!IsPrivate && App.OpenWindows.Count <= 1)
            CheckAndOfferSessionRecovery();

        // Auto-open 3D What's New Slide Deck once after every version update!
        var curAppReleaseId = GitHubUpdateService.GetInstalledAppVersion();
        if (!IsPrivate && !string.Equals(App.Settings.Data.LastSeenReleaseId, curAppReleaseId, StringComparison.Ordinal))
        {
            App.Settings.Data.LastSeenReleaseId = curAppReleaseId;
            App.Settings.Save();
            var wnUri = WhatsNewPageGenerator.WriteWhatsNewHtml(App.Settings);
            AddNewTab($"{wnUri}?v={Uri.EscapeDataString(curAppReleaseId)}&t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}", switchTo: true);
        }

        // Auto-Hide Top Chrome hover reveal (Arc / Zen mode)
        PreviewMouseMove += (_, me) =>
        {
            if (!App.Settings.Data.AutoHideTopChrome || _isWebFullscreen) return;
            var y = me.GetPosition(this).Y;
            if (y <= 10 && RootGrid.RowDefinitions[1].Height.Value == 0)
            {
                RootGrid.RowDefinitions[1].Height = new GridLength(App.Settings.Data.UiDensity == "compact" ? 38 : (App.Settings.Data.UiDensity == "comfy" ? 48 : 44));
            }
            else if (y > 92 && !OmniboxBorder.IsKeyboardFocusWithin && !TranslatePopup.IsOpen && !ShieldsPopup.IsOpen && RootGrid.RowDefinitions[1].Height.Value > 0)
            {
                RootGrid.RowDefinitions[1].Height = new GridLength(0);
            }
        };
    }

    private BrowserTab? ActiveTab => (_activeIndex >= 0 && _activeIndex < _tabs.Count) ? _tabs[_activeIndex] : null;

    private DispatcherTimer? _taskbarDlTimer;

    public void OpenAiStudioFromExternal() => OpenAi_Click(this, new RoutedEventArgs());

    private void UpdateTaskbarDownloadProgress()
    {
        try
        {
            var active = _downloads.Items.Where(d => !d.IsDone).ToList();
            if (active.Count == 0)
            {
                if (TaskbarInfo != null)
                {
                    TaskbarInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                    TaskbarInfo.ProgressValue = 0;
                }
                _taskbarDlTimer?.Stop();
                return;
            }

            if (_taskbarDlTimer != null && !_taskbarDlTimer.IsEnabled)
                _taskbarDlTimer.Start();

            if (TaskbarInfo != null)
            {
                double avg = active.Average(d => Math.Clamp(d.Percent, 0, 100)) / 100.0;
                if (avg <= 0.005)
                {
                    TaskbarInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
                }
                else
                {
                    TaskbarInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
                    TaskbarInfo.ProgressValue = avg;
                }
            }
        }
        catch { }
    }

    private void LoadBrandLogo()
    {
        try
        {
            var png = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.png");
            if (File.Exists(png))
            {
                var lb = new BitmapImage();
                lb.BeginInit(); lb.CacheOption = BitmapCacheOption.OnLoad; lb.DecodePixelWidth = 64; lb.UriSource = new Uri(png); lb.EndInit(); lb.Freeze();
                BrandLogo.Source = lb;
            }

            Win11Dwm.ApplyWindowIconFromIco(this);

            // Load cohesive sibling brand icons (Aether Folio & Aether Pulse) onto the sidebar rail buttons
            var folioPng = Path.Combine(AppContext.BaseDirectory, "Assets", "folio_icon.png");
            if (File.Exists(folioPng) && SidebarBookReaderBtn != null)
            {
                var fb = new BitmapImage();
                fb.BeginInit(); fb.CacheOption = BitmapCacheOption.OnLoad; fb.DecodePixelWidth = 40; fb.UriSource = new Uri(folioPng); fb.EndInit(); fb.Freeze();
                SidebarBookReaderBtn.Content = new Image { Source = fb, Width = 18, Height = 18, Stretch = Stretch.Uniform };
            }
            var pulsePng = Path.Combine(AppContext.BaseDirectory, "Assets", "pulse_icon.png");
            if (File.Exists(pulsePng) && SidebarMediaPlayerBtn != null)
            {
                var pb = new BitmapImage();
                pb.BeginInit(); pb.CacheOption = BitmapCacheOption.OnLoad; pb.DecodePixelWidth = 40; pb.UriSource = new Uri(pulsePng); pb.EndInit(); pb.Freeze();
                SidebarMediaPlayerBtn.Content = new Image { Source = pb, Width = 18, Height = 18, Stretch = Stretch.Uniform };
            }
            else if (File.Exists(png))
                Icon = new BitmapImage(new Uri(png));
        }
        catch { }
    }

    private void ApplySavedLayoutState()
    {
        _activeWorkspaceId = string.IsNullOrWhiteSpace(App.Settings.Data.ActiveWorkspaceId) ? "default" : App.Settings.Data.ActiveWorkspaceId;
        UpdateWorkspaceButton();
        UpdateModeButton();
        BookmarksBarBorder.Visibility = App.Settings.Data.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        SidebarRail.Visibility = App.Settings.Data.ShowSidebarRail ? Visibility.Visible : Visibility.Collapsed;
        ApplyVerticalTabsMode(App.Settings.Data.VerticalTabs);
        ShieldsBtn.Content = $"\uEA18 {App.Settings.Data.TotalAdsBlocked}";
        ApplyAestheticPreferences();
    }

    private void ApplyScheduledThemeIfEnabled()
    {
        var d = App.Settings.Data;
        if (!d.AutoThemeSchedule) return;
        int hr = DateTime.Now.Hour;
        var target = (hr >= d.DayStartHour && hr < d.NightStartHour) ? d.DayTheme : d.NightTheme;
        if (!string.Equals(d.Theme, target, StringComparison.OrdinalIgnoreCase))
        {
            d.Theme = target;
            App.Settings.Save();
            App.ApplyTheme(target);
            ApplyAestheticPreferences();
        }
    }

    public void ApplyAestheticPreferences()
    {
        var d = App.Settings.Data;
        OmniboxBorder.CornerRadius = new CornerRadius(Math.Clamp(d.OmniboxRadius, 4, 17));
        if (d.OmniboxAlign == "center")
        {
            OmniboxBorder.HorizontalAlignment = HorizontalAlignment.Center;
            OmniboxBorder.MaxWidth = 680;
            OmniboxBorder.MinWidth = 200;
        }
        else
        {
            OmniboxBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
            OmniboxBorder.MaxWidth = double.PositiveInfinity;
            OmniboxBorder.MinWidth = 0;
        }

        BookmarksBarBorder.Visibility = d.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        SidebarRail.Visibility = d.ShowSidebarRail ? Visibility.Visible : Visibility.Collapsed;
        ApplySidebarPosition();
        BackBtn.Visibility = d.ShowBackForwardBtns ? Visibility.Visible : Visibility.Collapsed;
        ForwardBtn.Visibility = d.ShowBackForwardBtns ? Visibility.Visible : Visibility.Collapsed;
        ReloadBtn.Visibility = d.ShowReloadBtn ? Visibility.Visible : Visibility.Collapsed;
        HomeBtn.Visibility = d.ShowHomeBtn ? Visibility.Visible : Visibility.Collapsed;
        TranslateBtn.Visibility = d.ShowTranslateBtn ? Visibility.Visible : Visibility.Collapsed;
        StarBtn.Visibility = d.ShowStarBtn ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceBtn.Visibility = d.ShowWorkspaceBtn ? Visibility.Visible : Visibility.Collapsed;
        ShieldsBtn.Visibility = d.ShowShieldsBtn ? Visibility.Visible : Visibility.Collapsed;
        MediaCtrlBtn.Visibility = d.ShowMediaCtrlBtn ? Visibility.Visible : Visibility.Collapsed;
        VolumeBtn.Visibility = d.ShowVolumeBtn ? Visibility.Visible : Visibility.Collapsed;
        MediaPanelBtn.Visibility = d.ShowMediaPanelBtn ? Visibility.Visible : Visibility.Collapsed;

        UrlBox.FontSize = Math.Clamp(d.UiFontSize, 11.0, 15.0);
        try
        {
            var baseFont = string.IsNullOrWhiteSpace(d.FontFamily) ? "Segoe UI Variable, Segoe UI" : d.FontFamily;
            FontFamily = new FontFamily($"{baseFont}, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
        }
        catch { }
        ApplyChromeIconStyle(d.IconStyle);

        // Custom Brand Logo
        try
        {
            var logoPath = !string.IsNullOrWhiteSpace(d.CustomLogoPath) && File.Exists(d.CustomLogoPath)
                ? d.CustomLogoPath
                : Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.png");
            if (File.Exists(logoPath)) BrandLogo.Source = new BitmapImage(new Uri(logoPath));
        }
        catch { }

        // Tab Bar Position & Auto-Collapse Vertical Sidebar (supports left / right vertical tabs + top horizontal)
        int vWidth = Math.Clamp(d.VerticalTabsWidth, 160, 320);
        if (d.TabBarPosition == "left" || d.TabBarPosition == "right")
        {
            ApplyVerticalTabsMode(true);
            VerticalTabsPane.Width = d.AutoCollapseVerticalTabs ? 46 : vWidth;
            if (d.TabBarPosition == "right")
            {
                Grid.SetColumn(VerticalTabsPane, 3);
                Grid.SetColumn(MediaCenterPane, 0);
                VerticalTabsPane.BorderThickness = new Thickness(1, 0, 0, 0);
            }
            else
            {
                Grid.SetColumn(VerticalTabsPane, 0);
                Grid.SetColumn(MediaCenterPane, 3);
                VerticalTabsPane.BorderThickness = new Thickness(0, 0, 1, 0);
            }
        }
        else
        {
            Grid.SetColumn(VerticalTabsPane, 0);
            Grid.SetColumn(MediaCenterPane, 3);
            VerticalTabsPane.BorderThickness = new Thickness(0, 0, 1, 0);
            ApplyVerticalTabsMode(d.VerticalTabs);
            VerticalTabsPane.Width = d.AutoCollapseVerticalTabs ? 46 : vWidth;
        }

        // Win11 Native Backdrop (Mica / Acrylic / MicaAlt) + Accent Window Border
        var th = SettingsService.GetTheme(d.Theme);
        var borderHex = d.AccentWindowBorder ? (!string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : th.AccentBright) : null;
        Win11Dwm.ApplyWin11Frame(this, WindowState == WindowState.Maximized, d.BackdropMode, borderHex);

        // UI Density (top bar & nav bar heights)
        if (RootGrid.RowDefinitions.Count >= 2)
        {
            if (d.UiDensity == "compact")
            {
                RootGrid.RowDefinitions[0].Height = new GridLength(34);
                RootGrid.RowDefinitions[1].Height = new GridLength(d.AutoHideTopChrome ? 0 : 38);
                OmniboxBorder.Height = 29;
            }
            else if (d.UiDensity == "comfy")
            {
                RootGrid.RowDefinitions[0].Height = new GridLength(42);
                RootGrid.RowDefinitions[1].Height = new GridLength(d.AutoHideTopChrome ? 0 : 48);
                OmniboxBorder.Height = 36;
            }
            else
            {
                RootGrid.RowDefinitions[0].Height = new GridLength(38);
                RootGrid.RowDefinitions[1].Height = new GridLength(d.AutoHideTopChrome ? 0 : 44);
                OmniboxBorder.Height = 33;
            }
        }
        RebuildTabStrips();
    }

    private void ApplyChromeIconStyle(string style)
    {
        var fluentFont = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
        var uiFont = new FontFamily((string.IsNullOrWhiteSpace(App.Settings.Data.FontFamily) ? "Segoe UI" : App.Settings.Data.FontFamily) + ", Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");

        if (style == "fluent")
        {
            foreach (var b in new[] { BackBtn, ForwardBtn, ReloadBtn, HomeBtn, AddTabBtn, TabSearchBtn, MediaCtrlBtn, SidebarToggleBtn, SettingsBtn })
                b.FontFamily = fluentFont;

            BackBtn.Content = "\uE72B";
            ForwardBtn.Content = "\uE72A";
            ReloadBtn.Content = "\uE72C";
            HomeBtn.Content = "\uE80F";
            AddTabBtn.Content = "\uE710";
            TabSearchBtn.Content = "\uE70D";
            MediaCtrlBtn.Content = "\uE768";
            SidebarToggleBtn.Content = "\uE8A0";
            SettingsBtn.Content = "\uE713";
            if (ActiveTab == null || !ActiveTab.IsTranslated)
            {
                TranslateBtn.FontFamily = fluentFont;
                TranslateBtn.Content = "\uE8C1";
            }
            StarBtn.FontFamily = fluentFont;
            StarBtn.Content = StarBtn.Content?.ToString() == "★" || StarBtn.Content?.ToString() == "\uE735" ? "\uE735" : "\uE734";
        }
        else if (style == "minimal")
        {
            foreach (var b in new[] { BackBtn, ForwardBtn, ReloadBtn, HomeBtn, AddTabBtn, TabSearchBtn, TranslateBtn, StarBtn, MediaCtrlBtn, SidebarToggleBtn, SettingsBtn })
                b.FontFamily = uiFont;

            BackBtn.Content = "←";
            ForwardBtn.Content = "→";
            ReloadBtn.Content = "↻";
            HomeBtn.Content = "⌂";
            AddTabBtn.Content = "+";
            TabSearchBtn.Content = "⌄";
            if (ActiveTab == null || !ActiveTab.IsTranslated) TranslateBtn.Content = "文";
            StarBtn.Content = "☆";
            MediaCtrlBtn.Content = "▷";
            SidebarToggleBtn.Content = "◨";
            SettingsBtn.Content = "⌘";
        }
        else
        {
            foreach (var b in new[] { BackBtn, ForwardBtn, ReloadBtn, HomeBtn, AddTabBtn, TabSearchBtn, TranslateBtn, StarBtn, MediaCtrlBtn, SidebarToggleBtn, SettingsBtn })
                b.FontFamily = uiFont;

            BackBtn.Content = "◀";
            ForwardBtn.Content = "▸";
            ReloadBtn.Content = "⟳";
            HomeBtn.Content = "⌂";
            AddTabBtn.Content = "+";
            TabSearchBtn.Content = "⌄";
            if (ActiveTab == null || !ActiveTab.IsTranslated) TranslateBtn.Content = "Tr";
            StarBtn.Content = "☆";
            MediaCtrlBtn.Content = "▸‖";
            SidebarToggleBtn.Content = "◨";
            SettingsBtn.Content = "⌘";
        }
        UpdateStarButton();
        ApplyInstalledComponentVisibility();
        UpdateTranslateButton();
        UpdateReloadButtonGlyph(_isLoading);
        if (ActiveTab != null) UpdateOmniboxForTab(ActiveTab);
    }

    private void RestoreSavedWindowBounds()
    {
        try
        {
            var d = App.Settings.Data;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vW = SystemParameters.VirtualScreenWidth;
            double vH = SystemParameters.VirtualScreenHeight;

            if (d.WindowWidth >= MinWidth && d.WindowWidth <= vW + 200)
                Width = d.WindowWidth;
            if (d.WindowHeight >= MinHeight && d.WindowHeight <= vH + 200)
                Height = d.WindowHeight;

            if (d.WindowLeft.HasValue && d.WindowTop.HasValue)
            {
                double l = d.WindowLeft.Value;
                double t = d.WindowTop.Value;
                bool visibleOnScreen = l + 120 > vLeft && l < vLeft + vW - 80 &&
                                       t + 60 > vTop && t < vTop + vH - 60;
                if (visibleOnScreen)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = l;
                    Top = t;
                }
            }

            if (d.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
                MaxBtn.Content = "\uE923";
            }
        }
        catch { }
    }

    private void CaptureWindowBoundsToSettings()
    {
        if (IsPrivate || _isWebFullscreen || _isBrowserLocked) return;
        if (WindowState == WindowState.Minimized) return;
        try
        {
            var d = App.Settings.Data;
            bool isMax = WindowState == WindowState.Maximized;
            d.WindowMaximized = isMax;
            var rect = isMax ? RestoreBounds : new Rect(Left, Top, Width, Height);
            if (!rect.IsEmpty && rect.Width >= MinWidth && rect.Height >= MinHeight &&
                !double.IsNaN(rect.Left) && !double.IsNaN(rect.Top))
            {
                d.WindowWidth = Math.Round(rect.Width);
                d.WindowHeight = Math.Round(rect.Height);
                d.WindowLeft = Math.Round(rect.Left);
                d.WindowTop = Math.Round(rect.Top);
            }
        }
        catch { }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        Win11Dwm.ApplyTaskbarPinProperties(this, Win11Dwm.AppId, Environment.ProcessPath, IsPrivate ? "Aether (Gizli)" : "Aether Browser");
        UpdateWindowChromeForState();
        Win11Dwm.AttachNativeWindowHooks(this, IsScreenPointOverMaxButton, () => MaxBtn_Click(this, new RoutedEventArgs()), () => _isWebFullscreen || _isBrowserLocked);
    }

    private string _activeWindowThemeKey = "";

    private (string ThemeName, bool IsContainerOverride) ResolveEffectiveThemeForTab(BrowserTab? tab)
    {
        var d = App.Settings.Data;
        // 1. Active tab's container custom/built-in theme (highest priority)
        if (tab != null && !string.IsNullOrWhiteSpace(tab.ContainerName))
        {
            var cDef = App.Settings.GetContainerDef(tab.ContainerName);
            if (SettingsService.ThemeExists(cDef.Theme))
                return (cDef.Theme, true);
        }
        // 2. Active user browser mode's theme (consistent across restarts & workspace switches)
        var activeMode = App.Settings.GetActiveBrowserMode();
        if (activeMode != null && SettingsService.ThemeExists(activeMode.Theme))
            return (activeMode.Theme, false);
        // 3. Explicit per-workspace theme override (non-destructive!)
        if (!string.IsNullOrWhiteSpace(_activeWorkspaceId) &&
            d.WorkspaceThemes.TryGetValue(_activeWorkspaceId, out var wsTheme) &&
            SettingsService.ThemeExists(wsTheme))
            return (wsTheme, false);
        // 4. Global user theme
        return (d.Theme, false);
    }

    public void ApplyEffectiveThemeForActiveTab(bool force = false)
    {
        var (targetTheme, isContainerOverride) = ResolveEffectiveThemeForTab(ActiveTab);
        string stateKey = $"{targetTheme}|{(isContainerOverride ? "C" : "G")}|{(isContainerOverride ? "" : App.Settings.Data.CustomAccent)}";
        if (!force && string.Equals(_activeWindowThemeKey, stateKey, StringComparison.Ordinal)) return;
        _activeWindowThemeKey = stateKey;

        var t = SettingsService.GetTheme(targetTheme);
        var customAccent = isContainerOverride ? "" : (App.Settings.Data.CustomAccent ?? "");
        var a1 = string.IsNullOrWhiteSpace(customAccent) ? t.Accent1 : customAccent;
        var ab = string.IsNullOrWhiteSpace(customAccent) ? t.AccentBright : customAccent;

        static SolidColorBrush Frozen(string hex, string fallback = "#0E1014")
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(hex); }
            catch { c = (Color)ColorConverter.ConvertFromString(fallback); }
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        Resources["BgBrush"] = Frozen(t.Bg);
        Resources["SurfaceBrush"] = Frozen(t.Surface);
        Resources["CardBrush"] = Frozen(t.Card);
        Resources["LineBrush"] = Frozen(t.Border);
        Resources["Accent1Brush"] = Frozen(a1);
        Resources["Accent2Brush"] = Frozen(t.Accent2);
        Resources["AccentBrightBrush"] = Frozen(ab);
        Resources["HighlightBrush"] = Frozen(t.Highlight);

        // Sync WebView2 prefers-color-scheme with active theme brightness (Light vs Dark)
        try
        {
            var bgCol = (Color)ColorConverter.ConvertFromString(t.Bg);
            bool isLight = (0.299 * bgCol.R + 0.587 * bgCol.G + 0.114 * bgCol.B) / 255.0 > 0.55;
            ActiveTab?.ApplyPreferredColorScheme(isLight);
        }
        catch { }

        UpdateWindowChromeForState();
    }

    private void UpdateWindowChromeForState()
    {
        bool max = WindowState == WindowState.Maximized;
        // Zero out ResizeBorderThickness when maximized/fullscreen so no 6px border strip bleeds behind the taskbar!
        MainWindowChrome.ResizeBorderThickness = (max || _isWebFullscreen) ? new Thickness(0) : new Thickness(6);
        MainWindowChrome.CaptionHeight = _isWebFullscreen ? 0 : 38;
        RootGrid.Margin = new Thickness(0);

        var d = App.Settings.Data;
        var (effectiveThemeName, isContainerOverride) = ResolveEffectiveThemeForTab(ActiveTab);
        var th = SettingsService.GetTheme(effectiveThemeName);
        var borderHex = d.AccentWindowBorder
            ? (!isContainerOverride && !string.IsNullOrWhiteSpace(d.CustomAccent) ? d.CustomAccent : th.AccentBright)
            : null;
        Win11Dwm.ApplyWin11Frame(this, max || _isWebFullscreen, d.BackdropMode, borderHex);
    }

    private bool IsScreenPointOverMaxButton(Point screenPx)
    {
        try
        {
            if (!MaxBtn.IsLoaded || MaxBtn.ActualWidth <= 0) return false;
            var local = MaxBtn.PointFromScreen(screenPx);
            return local.X >= 0 && local.Y >= 0 && local.X <= MaxBtn.ActualWidth && local.Y <= MaxBtn.ActualHeight;
        }
        catch { return false; }
    }

    private bool _inFullscreenTransition;

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_inFullscreenTransition) return;
        bool max = WindowState == WindowState.Maximized;
        MaxBtn.Content = max ? "\uE923" : "\uE922";
        UpdateWindowChromeForState();
        if (WindowState == WindowState.Minimized)
        {
            HoverUrlPopup.IsOpen = false;
            TabPreviewPopup.IsOpen = false;
            FocusBlockPopup.IsOpen = false;
            QuickToastPopup.IsOpen = false;
            IdmVideoBadgePopup.IsOpen = false;
            if (App.Settings.Data.SuspendOnMinimize || App.Settings.Data.EcoMode)
            {
                foreach (var t in _tabs)
                {
                    if (!t.IsSleeping && !t.IsAudible)
                        _ = t.SuspendTabAsync();
                }
                if (_splitTab != null && !_splitTab.IsAudible)
                    _ = _splitTab.SuspendTabAsync();
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            }
            return;
        }
        ActiveTab?.ResumeTab();
        _splitTab?.ResumeTab();
        ActiveTab?.SyncViewportBounds();
        RestoreActiveTabFocusIfAppropriate();
        if (IsLoaded)
        {
            CaptureWindowBoundsToSettings();
            App.Settings.Save();
        }
    }

    // ------------------------------------------------------------------
    // Tab Management (Horizontal + Vertical + Pinned + Groups + Favicons)
    // ------------------------------------------------------------------
    private void WireTabEvents(BrowserTab tab)
    {
        tab.TitleChanged += OnTabTitleChanged;
        tab.UrlChanged += OnTabUrlChanged;
        tab.LoadingChanged += OnTabLoadingChanged;
        tab.NewTabRequested += OnTabNewTabRequested;
        tab.LinkHovered += OnTabLinkHovered;
        tab.GestureTriggered += OnTabGesture;
        tab.WebViewFocused += OnTabWebViewFocused;
        tab.VideoRectChanged += OnTabVideoRectChanged;
        tab.AdBlocked += OnTabAdBlocked;
        tab.MediaDetected += OnTabMediaDetected;
        tab.FullscreenRequested += OnTabFullscreenRequested;
        tab.NativeDownloadStarted += OnTabNativeDownloadStarted;
        tab.SettingsActionReceived += OnTabSettingsAction;
        tab.PeekLinkRequested += OnTabPeekLinkRequested;
        tab.MouseGestureTriggered += OnTabMouseGesture;
        tab.TranslationStateChanged += OnTabTranslationStateChanged;
        tab.SelectionActionRequested += OnTabSelectionActionRequested;
        tab.LoginSubmitted += OnTabLoginSubmitted;
        tab.AetherDmDownloadRequested += OnTabAetherDmDownloadRequested;
        tab.AudioStateChanged += OnTabAudioStateChanged;
        tab.AutoReloadChanged += OnTabAutoReloadChanged;
        tab.ContextActionRequested += OnTabContextActionRequested;
        tab.ShortcutIntercepted += OnTabShortcutIntercepted;
        tab.EngineCrashed += OnTabEngineCrashed;
    }

    private void UnwireTabEvents(BrowserTab tab)
    {
        tab.TitleChanged -= OnTabTitleChanged;
        tab.UrlChanged -= OnTabUrlChanged;
        tab.LoadingChanged -= OnTabLoadingChanged;
        tab.NewTabRequested -= OnTabNewTabRequested;
        tab.LinkHovered -= OnTabLinkHovered;
        tab.GestureTriggered -= OnTabGesture;
        tab.WebViewFocused -= OnTabWebViewFocused;
        tab.VideoRectChanged -= OnTabVideoRectChanged;
        tab.AdBlocked -= OnTabAdBlocked;
        tab.MediaDetected -= OnTabMediaDetected;
        tab.FullscreenRequested -= OnTabFullscreenRequested;
        tab.NativeDownloadStarted -= OnTabNativeDownloadStarted;
        tab.SettingsActionReceived -= OnTabSettingsAction;
        tab.PeekLinkRequested -= OnTabPeekLinkRequested;
        tab.MouseGestureTriggered -= OnTabMouseGesture;
        tab.TranslationStateChanged -= OnTabTranslationStateChanged;
        tab.SelectionActionRequested -= OnTabSelectionActionRequested;
        tab.LoginSubmitted -= OnTabLoginSubmitted;
        tab.AetherDmDownloadRequested -= OnTabAetherDmDownloadRequested;
        tab.AudioStateChanged -= OnTabAudioStateChanged;
        tab.AutoReloadChanged -= OnTabAutoReloadChanged;
        tab.ContextActionRequested -= OnTabContextActionRequested;
        tab.ShortcutIntercepted -= OnTabShortcutIntercepted;
        tab.EngineCrashed -= OnTabEngineCrashed;
    }

    private static DateTime _lastBrowserProcessRecoveryUtc = DateTime.MinValue;

    private void OnTabEngineCrashed(BrowserTab tab, Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind kind)
    {
        if (kind == Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            // BrowserProcessExited fires for every live WebView2 simultaneously — debounce to run once cleanly.
            var now = DateTime.UtcNow;
            if ((now - _lastBrowserProcessRecoveryUtc).TotalMilliseconds < 1500)
                return;
            _lastBrowserProcessRecoveryUtc = now;

            App.ActivityLog.Log("ERR", "WARN", "WebView2 ana tarayıcı süreci kapandı — tüm sekmeler otomatik kurtarılıyor.");
            BrowserTab.InvalidateEnvironmentCache();

            foreach (var win in App.OpenWindows.ToList())
            {
                win.Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        var active = win.ActiveTab;
                        foreach (var t in win._tabs)
                        {
                            if (t == active)
                                t.RecreateWebViewAfterCrash(clearEnvCache: false);
                            else if (!t.IsSleeping)
                                t.SleepTab();
                        }
                        win._splitTab?.RecreateWebViewAfterCrash(clearEnvCache: false);
                        win.RebuildTabStrips();
                    }
                    catch (Exception ex)
                    {
                        App.LogError("MainWindow.BrowserProcessRecovery", ex);
                    }
                });
            }
            return;
        }

        // Single-tab render crash / unresponsive recovery
        App.ActivityLog.Log("ERR", "WARN", $"Sekme oluşturma süreci kurtarılıyor ({kind}): {tab.CurrentUrl}");
        tab.RecreateWebViewAfterCrash(clearEnvCache: false);
    }

    private void ScheduleSessionSave()
    {
        if (IsPrivate) return;
        _sessionSaveTimer.Stop();
        _sessionSaveTimer.Start();
    }

    private void PersistCurrentSession()
    {
        if (IsPrivate) return;
        var states = new List<SavedTabState>();
        int savedActiveIdx = 0;
        var actTab = ActiveTab;
        foreach (var t in _tabs)
        {
            if (!t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            if (ReferenceEquals(t, actTab)) savedActiveIdx = states.Count;
            var (navEntries, navIdx) = t.ExportNavHistory();
            states.Add(new SavedTabState
            {
                Url = t.CurrentUrl,
                Title = t.CurrentTitle,
                IsPinned = t.IsPinned,
                GroupName = t.GroupName,
                GroupColor = t.GroupColor,
                WorkspaceId = t.WorkspaceId,
                ContainerName = t.ContainerName,
                NavHistory = navEntries,
                NavHistoryIndex = navIdx
            });
        }
        // Prevent a secondary empty/newtab window from wiping out a live main window's saved session!
        if (states.Count == 0 && App.OpenWindows.Any(w => !w.IsPrivate && w != this && w._tabs.Any(t => t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))))
            return;

        var closedList = _closedTabs.Take(25).Select(c => new SavedClosedTab
        {
            Url = c.Url,
            Title = c.Title,
            ContainerName = c.ContainerName,
            GroupName = c.GroupName,
            GroupColor = c.GroupColor,
            WorkspaceId = c.WorkspaceId,
            OriginalIndex = c.OriginalIndex,
            ClosedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        }).ToList();

        App.Settings.SaveSession(states, savedActiveIdx, closedList);
    }

    internal void PersistCombinedSessionAcrossAllWindows()
    {
        var allStates = new List<SavedTabState>();
        int combinedActiveIdx = 0;
        var allClosed = new List<SavedClosedTab>();
        foreach (var w in App.OpenWindows.ToList())
        {
            if (w.IsPrivate) continue;
            var actTab = w.ActiveTab;
            foreach (var t in w._tabs)
            {
                if (!t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                if (ReferenceEquals(w, this) && ReferenceEquals(t, actTab))
                    combinedActiveIdx = allStates.Count;
                var (navEntries, navIdx) = t.ExportNavHistory();
                allStates.Add(new SavedTabState
                {
                    Url = t.CurrentUrl,
                    Title = t.CurrentTitle,
                    IsPinned = t.IsPinned,
                    GroupName = t.GroupName,
                    GroupColor = t.GroupColor,
                    WorkspaceId = t.WorkspaceId,
                    ContainerName = t.ContainerName,
                    NavHistory = navEntries,
                    NavHistoryIndex = navIdx
                });
            }
            allClosed.AddRange(w._closedTabs.Take(25).Select(c => new SavedClosedTab
            {
                Url = c.Url,
                Title = c.Title,
                ContainerName = c.ContainerName,
                GroupName = c.GroupName,
                GroupColor = c.GroupColor,
                WorkspaceId = c.WorkspaceId,
                OriginalIndex = c.OriginalIndex,
                ClosedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }));
        }
        if (allStates.Count > 0)
            App.Settings.SaveSession(allStates, combinedActiveIdx, allClosed.Take(25).ToList());
    }

    private void ExitWebFullscreenIfActive(BrowserTab? tabToExit = null)
    {
        (tabToExit ?? ActiveTab)?.ExitHtmlFullscreen();
        if (!_isWebFullscreen) return;
        _isWebFullscreen = false;
        _inFullscreenTransition = true;
        try
        {
            ApplyAestheticPreferences();
            ApplyVerticalTabsMode(App.Settings.Data.VerticalTabs);
            if (_preFullscreenWebPanelVisible) WebPanelPane.Visibility = Visibility.Visible;
            if (_preFullscreenFindBarVisible) FindBarBorder.Visibility = Visibility.Visible;
            _preFullscreenWebPanelVisible = false;
            _preFullscreenFindBarVisible = false;
            if (WindowState == WindowState.Maximized && _preFullscreenState == WindowState.Maximized)
            {
                // Force WM_GETMINMAXINFO recalculation back from full monitor to work area (above taskbar)
                WindowState = WindowState.Normal;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = _preFullscreenState;
            }
        }
        finally { _inFullscreenTransition = false; }
        UpdateWindowChromeForState();
        HideFullscreenUpdateToast();
        if (_hasPendingUpdate)
        {
            UpdatePillBtn.Visibility = Visibility.Visible;
            UpdateBanner.Visibility = Visibility.Visible;
        }
    }

    private void OnTabFullscreenRequested(BrowserTab tab, bool enterFullscreen)
    {
        if (tab != ActiveTab) return;
        if (enterFullscreen)
        {
            if (_isWebFullscreen) return;
            _isWebFullscreen = true;
            _preFullscreenState = WindowState;
            _inFullscreenTransition = true;
            try
            {
                RootGrid.RowDefinitions[0].Height = new GridLength(0);
                RootGrid.RowDefinitions[1].Height = new GridLength(0);
                BookmarksBarBorder.Visibility = Visibility.Collapsed;
                UpdateBanner.Visibility = Visibility.Collapsed;
                VerticalTabsPane.Visibility = Visibility.Collapsed;
                MediaCenterPane.Visibility = Visibility.Collapsed;
                SidebarRail.Visibility = Visibility.Collapsed;
                _preFullscreenWebPanelVisible = WebPanelPane.Visibility == Visibility.Visible;
                _preFullscreenFindBarVisible = FindBarBorder.Visibility == Visibility.Visible;
                WebPanelPane.Visibility = Visibility.Collapsed;
                FindBarBorder.Visibility = Visibility.Collapsed;
                if (WindowState == WindowState.Maximized)
                {
                    // Force WM_GETMINMAXINFO recalculation so fullscreen covers full monitor (including taskbar)
                    WindowState = WindowState.Normal;
                }
                WindowState = WindowState.Maximized;
            }
            finally { _inFullscreenTransition = false; }
            UpdateWindowChromeForState();
        }
        else
        {
            ExitWebFullscreenIfActive();
        }
        tab.SyncViewportBounds();
        _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(() => tab.SyncViewportBounds()));
    }

    private void OnTabNativeDownloadStarted(BrowserTab tab, Microsoft.Web.WebView2.Core.CoreWebView2DownloadOperation op)
    {
        var fileName = Path.GetFileName(op.ResultFilePath);
        var item = new DownloadItem
        {
            Title = fileName,
            Kind = DownloadService.CategorizeByExtension(fileName),
            OutputPath = op.ResultFilePath,
            Status = "İndiriliyor..."
        };
        item.Cts.Token.Register(() => Dispatcher.BeginInvoke(() => { try { op.Cancel(); } catch { } }));
        _downloads.Items.Insert(0, item);
        if (App.Settings.Data.MediaCenterAutoOpenOnDownload)
        {
            MediaCenterPane.Visibility = Visibility.Visible;
            ActiveTab?.SyncViewportBounds();
        }

        op.BytesReceivedChanged += (_, _) =>
        {
            long rec = op.BytesReceived;
            ulong tot = op.TotalBytesToReceive ?? 0;
            if (tot > 0)
            {
                int pct = (int)Math.Clamp((double)rec / tot * 100.0, 0, 100);
                item.Percent = pct;
                item.Status = $"İndiriliyor %{pct} ({rec / (1024.0 * 1024.0):F1} / {tot / (1024.0 * 1024.0):F1} MB)";
            }
            else
            {
                item.Status = $"İndiriliyor ({rec / (1024.0 * 1024.0):F1} MB)";
            }
        };
        op.StateChanged += (_, _) =>
        {
            if (op.State == Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.Completed)
            {
                item.Percent = 100;
                item.IsDone = true;
                item.Status = "✓ Tamamlandı";
            }
            else if (op.State == Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.Interrupted)
            {
                item.IsError = true;
                item.Status = $"Kesildi ({op.InterruptReason})";
            }
        };
    }

    private void OnTabNewTabRequested(BrowserTab sourceTab, string targetUrl, bool switchTo)
    {
        var newTab = AddNewTab(targetUrl, switchTo: false, containerName: sourceTab.ContainerName);
        if (!string.IsNullOrEmpty(sourceTab.GroupName))
        {
            newTab.GroupName = sourceTab.GroupName;
            newTab.GroupColor = sourceTab.GroupColor;
        }
        // Position the newly opened tab right after sourceTab (or at the end of its group) so groups stay contiguous
        int srcIdx = _tabs.IndexOf(sourceTab);
        int newIdx = _tabs.IndexOf(newTab);
        if (srcIdx >= 0 && newIdx >= 0 && newIdx != srcIdx + 1)
        {
            int insertPos = srcIdx + 1;
            if (!string.IsNullOrEmpty(sourceTab.GroupName))
            {
                while (insertPos < _tabs.Count &&
                       _tabs[insertPos] != newTab &&
                       _tabs[insertPos].WorkspaceId == sourceTab.WorkspaceId &&
                       _tabs[insertPos].GroupName.Equals(sourceTab.GroupName, StringComparison.OrdinalIgnoreCase))
                {
                    insertPos++;
                }
            }
            _tabs.RemoveAt(newIdx);
            if (newIdx < insertPos) insertPos--;
            insertPos = Math.Clamp(insertPos, 0, _tabs.Count);
            _tabs.Insert(insertPos, newTab);
        }

        if (switchTo) SwitchToTab(_tabs.IndexOf(newTab));
        else RebuildTabStrips();
        ScheduleSessionSave();
    }
    private long _newTabFocusGuardUntilTick;
    private void OnTabWebViewFocused(BrowserTab tab)
    {
        // Ignore spurious Win32 HWND GotFocus fired by WebView2 right as a newly opened New Tab initializes
        if (tab == ActiveTab && GetInternalPageKind(tab.CurrentUrl) == "newtab" && Environment.TickCount64 < _newTabFocusGuardUntilTick)
        {
            Dispatcher.BeginInvoke(() => FocusAddressBar(), DispatcherPriority.Input);
            return;
        }
        UnfocusUrlBar();
    }
    private void OnTabAdBlocked(BrowserTab _, string blockedUrl)
    {
        App.Settings.Data.TotalAdsBlocked++;
        ShieldsBtn.Content = $"\uEA18 {App.Settings.Data.TotalAdsBlocked}";
        if (Uri.TryCreate(blockedUrl, UriKind.Absolute, out var bu))
            App.ActivityLog.Log("SHIELD", "INFO", $"Reklam/izleyici engellendi: {bu.Host}");
    }

    public BrowserTab AddNewTab(
        string url,
        bool switchTo = true,
        string containerName = "",
        bool startSleeping = false,
        string? initialTitle = null,
        bool suppressAutoplayOnce = false)
    {
        var tab = new BrowserTab(
            _profileDir,
            url,
            _activeWorkspaceId,
            containerName,
            startSleeping: startSleeping,
            initialTitle: initialTitle,
            suppressAutoplayOnce: suppressAutoplayOnce);
        WireTabEvents(tab);

        _tabs.Add(tab);
        tab.Visibility = Visibility.Collapsed;
        TabContentHost.Children.Add(tab);
        if (!startSleeping) UiSoundService.Play("tab_open");
        App.ActivityLog.Log("TAB", "INFO", $"Yeni sekme açıldı{(startSleeping ? " [Uyku]" : "")}{(string.IsNullOrEmpty(containerName) ? "" : $" [Konteyner: {containerName}]")}: {(url.EndsWith("newtab.html") ? "Hızlı Başlangıç" : url)}");

        if (switchTo) SwitchToTab(_tabs.Count - 1);
        else RebuildTabStrips();
        return tab;
    }

    /// <summary>
    /// Live-adopt an existing BrowserTab from another Aether v2 window with ZERO page reload!
    /// </summary>
    public void AdoptLiveTab(BrowserTab tab, int insertIndex = -1, bool switchTo = true)
    {
        WireTabEvents(tab);
        if (insertIndex < 0 || insertIndex > _tabs.Count)
            insertIndex = _tabs.Count;
        _tabs.Insert(insertIndex, tab);
        tab.Visibility = Visibility.Collapsed;
        TabContentHost.Children.Add(tab);

        if (switchTo) SwitchToTab(insertIndex);
        else RebuildTabStrips();

        // Smooth Chrome/Brave-style slide-in animation when a tab is re-attached from another window!
        Dispatcher.BeginInvoke(() =>
        {
            int childIdx = FindHorizontalChildIndexForTab(insertIndex);
            if (childIdx >= 0 && childIdx < HorizontalTabsHost.Children.Count &&
                HorizontalTabsHost.Children[childIdx] is FrameworkElement fe)
            {
                var tt = new TranslateTransform(-16, 6);
                fe.RenderTransform = tt;
                fe.Opacity = 0.55;
                var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(-16, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
                fe.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            }
        });
    }

    /// <summary>
    /// Remove a live BrowserTab from this window WITHOUT disposing its WebView2 engine.
    /// </summary>
    private BrowserTab? ReleaseLiveTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return null;
        var tab = _tabs[index];
        UnwireTabEvents(tab);
        TabContentHost.Children.Remove(tab);
        _tabs.RemoveAt(index);

        if (_tabs.Count > 0)
            SwitchToTab(Math.Min(index, _tabs.Count - 1));
        else
            _activeIndex = -1;
        return tab;
    }

    public void SwitchToTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        HideTabPreview();
        var prevTab = ActiveTab;
        if (prevTab != null && prevTab != _tabs[index] && !prevTab.IsSleeping)
            _ = prevTab.CaptureThumbnailAsync();
        if (prevTab != null && prevTab != _tabs[index] && (_isWebFullscreen || prevTab.IsHtmlFullscreen))
            ExitWebFullscreenIfActive(prevTab);

        var targetTab = _tabs[index];
        if (!_isWebFullscreen && targetTab.IsHtmlFullscreen)
        {
            targetTab.ExitHtmlFullscreen();
            _ = Task.Delay(100).ContinueWith(_ => Dispatcher.BeginInvoke(() => targetTab.SyncViewportBounds()));
        }
        bool deferHidePrevForAutoPip = false;
        if (prevTab != null && prevTab != _tabs[index] && !prevTab.IsSleeping)
        {
            if (App.Settings.Data.AutoPipOnTabSwitch && prevTab.IsAudible)
            {
                deferHidePrevForAutoPip = true;
                var tabToPip = prevTab;
                _ = Task.Run(async () =>
                {
                    bool enteredPip = false;
                    try
                    {
                        var pipTask = Dispatcher.InvokeAsync(() => tabToPip.TogglePictureInPictureAsync(enterOnly: true)).Task.Unwrap();
                        enteredPip = await pipTask.WaitAsync(TimeSpan.FromSeconds(2));
                    }
                    catch (Exception ex) { App.LogError("AutoPiP", ex); }
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (!enteredPip)
                            App.ActivityLog.Log("MEDIA", "WARN", $"Sekme değişiminde otomatik PiP açılamadı: {tabToPip.CurrentTitle}");
                        if (ActiveTab != tabToPip)
                            tabToPip.Visibility = Visibility.Collapsed;
                    });
                });
            }
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            if (deferHidePrevForAutoPip && _tabs[i] == prevTab) continue;
            _tabs[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }

        _activeIndex = index;
        var tab = _tabs[index];
        if (App.Settings.Data.AutoPipOnTabSwitch && !tab.IsSleeping)
            _ = tab.ExitPictureInPictureAsync();
        if (tab.WorkspaceId != _activeWorkspaceId)
        {
            _activeWorkspaceId = tab.WorkspaceId;
            UpdateWorkspaceButton();
        UpdateModeButton();
        }
        if (tab.IsSleeping) tab.WakeTab();
        tab.ResumeTab();
        tab.ApplyMemoryTargetLevel(App.Settings.Data.EcoMode);
        tab.LastActiveUtc = DateTime.UtcNow;

        if (prevTab != null && prevTab != tab && !prevTab.IsSleeping)
        {
            if (!prevTab.IsAudible) prevTab.ApplyMemoryTargetLevel(true);
            if (App.Settings.Data.AutoSuspendBackgroundTabs || App.Settings.Data.EcoMode)
            {
                var tabToFreeze = prevTab;
                _ = Task.Delay(2500).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (tabToFreeze != ActiveTab && !tabToFreeze.IsSleeping && !tabToFreeze.IsAudible)
                        _ = tabToFreeze.SuspendTabAsync();
                }));
            }
        }

        UpdateOmniboxForTab(tab);
        _isLoading = tab.IsLoading;
        UpdateReloadButtonGlyph(tab.IsLoading);
        ApplyEffectiveThemeForActiveTab();
        CheckFocusBlockerForTab(tab);
        UpdateStoreInstallButton(tab.CurrentUrl);
        UpdateStarButton();
        ApplyInstalledComponentVisibility();
        UpdateTranslateButton();
        UpdateShieldsButton();
        UpdateVolumeButton();
        UpdateZoomPill();
        RefreshCapturedMediaList();
        UpdateIdmVideoBadge();
        RebuildTabStrips();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            int ci = FindHorizontalChildIndexForTab(index);
            if (ci >= 0 && ci < HorizontalTabsHost.Children.Count && HorizontalTabsHost.Children[ci] is FrameworkElement fe)
                fe.BringIntoView();
        });
        ScheduleSessionSave();
    }

    public void ApplyUiLanguage()
    {
        try
        {
            // IMPORTANT: Run LocalizeWpfTree FIRST before explicit LocalizationService.T(...) overrides,
            // so LocalizeWpfTree never caches a non-Turkish string as the "original Turkish" fallback!
            LocalizationService.LocalizeWpfTree(RootGrid);
            LocalizationService.LocalizeWpfTree(ShieldsPopup.Child);
            LocalizationService.LocalizeWpfTree(TranslatePopup.Child);
            LocalizationService.LocalizeWpfTree(SavePasswordPopup.Child);
            LocalizationService.LocalizeWpfTree(FocusBlockPopup.Child);
            LocalizationService.LocalizeWpfTree(FullscreenUpdateToastPopup.Child);

            MinBtn.ToolTip = LocalizationService.T("tip.min");
            MaxBtn.ToolTip = LocalizationService.T("tip.max");
            CloseBtn.ToolTip = LocalizationService.T("tip.close");
            BackBtn.ToolTip = LocalizationService.T("tip.back");
            ForwardBtn.ToolTip = LocalizationService.T("tip.forward");
            ReloadBtn.ToolTip = LocalizationService.T("tip.reload");
            HomeBtn.ToolTip = LocalizationService.T("tip.home");
            SecurityIcon.ToolTip = LocalizationService.T("tip.security");
            ReaderModeBtn.ToolTip = LocalizationService.T("tip.reader");
            TranslateBtn.ToolTip = LocalizationService.T("tip.translate");
            StarBtn.ToolTip = LocalizationService.T("tip.star");
            ZoomPillBtn.ToolTip = LocalizationService.T("tip.zoom");
            ShieldsBtn.ToolTip = LocalizationService.T("tip.shields");
            MediaCtrlBtn.ToolTip = LocalizationService.T("tip.mediactrl");
            VolumeBtn.ToolTip = LocalizationService.T("tip.volume");
            MediaPanelBtn.ToolTip = LocalizationService.T("tip.mediapanel");
            SidebarToggleBtn.ToolTip = LocalizationService.T("tip.sidebar");
            SettingsBtn.ToolTip = LocalizationService.T("tip.settings");
            AddTabBtn.ToolTip = LocalizationService.T("tip.addtab");
            TabSearchBtn.ToolTip = LocalizationService.T("tip.tabsearch");

            UpdatePillBtn.Content = _isUpdating ? LocalizationService.T("upd.btn_preparing") : LocalizationService.T("btn.update");
            UpdatePillBtn.ToolTip = LocalizationService.T("upd.tooltip");
            UpdateBannerText.Text = _isUpdating ? LocalizationService.T("upd.preparing") : LocalizationService.T("upd.banner_ready");
            UpdateRestartBtn.Content = LocalizationService.T("upd.btn_restart");
            UpdateDismissBtn.Content = LocalizationService.T("upd.btn_close");
            FsUpdateToastTitle.Text = LocalizationService.T("upd.toast_title");
            FsUpdateToastSub.Text = LocalizationService.T("upd.toast_sub");
            IdmVideoBadgeBtn.Content = LocalizationService.T("btn.idm_download");
            InstallStoreExtBtn.Content = LocalizationService.T("btn.install_ext");
            SplitTabTitleLbl.Text = LocalizationService.T("lbl.splitview");
            if (IsPrivate) Title = LocalizationService.T("lbl.private");

            UpdateWorkspaceButton();
            UpdateModeButton();
            RefreshCapturedMediaList();
            RebuildTabStrips();
            foreach (var t in _tabs) t.RefreshSelectionMiniToolbarLanguage();
        }
        catch { }
    }

    private void ReopenLastClosedTab()
    {
        if (_closedTabs.Count == 0) return;
        var snap = _closedTabs.Pop();
        var nt = AddNewTab(snap.Url, switchTo: false, containerName: snap.ContainerName);
        nt.WorkspaceId = string.IsNullOrWhiteSpace(snap.WorkspaceId) ? _activeWorkspaceId : snap.WorkspaceId;
        if (!string.IsNullOrWhiteSpace(snap.GroupName))
        {
            nt.GroupName = snap.GroupName;
            nt.GroupColor = snap.GroupColor;
        }
        int curI = _tabs.IndexOf(nt);
        int targetI = Math.Clamp(snap.OriginalIndex, _tabs.Count(x => x.IsPinned), Math.Max(0, _tabs.Count - 1));
        if (curI >= 0 && curI != targetI)
        {
            _tabs.RemoveAt(curI);
            _tabs.Insert(Math.Clamp(targetI, 0, _tabs.Count), nt);
        }
        if (nt.WorkspaceId != _activeWorkspaceId) _activeWorkspaceId = nt.WorkspaceId;
        NormalizeContiguousTabGroups();
        SwitchToTab(_tabs.IndexOf(nt));
        UpdateWorkspaceButton();
        ScheduleSessionSave();
    }

    private void DuplicateTab(BrowserTab? tab)
    {
        if (tab == null) return;
        var dup = AddNewTab(tab.CurrentUrl, switchTo: false, containerName: tab.ContainerName);
        dup.WorkspaceId = tab.WorkspaceId;
        if (!string.IsNullOrEmpty(tab.GroupName))
        {
            AssignTabToGroup(dup, tab.GroupName, tab.GroupColor);
        }
        else
        {
            int srcI = _tabs.IndexOf(tab);
            int dupI = _tabs.IndexOf(dup);
            if (srcI >= 0 && dupI >= 0 && dupI != srcI + 1)
            {
                _tabs.RemoveAt(dupI);
                _tabs.Insert(Math.Min(_tabs.Count, srcI + 1), dup);
            }
        }
        SwitchToTab(_tabs.IndexOf(dup));
        ScheduleSessionSave();
    }

    private TabSwitcherWindow? _tabSwitcher;

    private void CycleWorkspaceTab(int delta)
    {
        var wsIndices = new List<int>();
        for (int i = 0; i < _tabs.Count; i++)
            if (_tabs[i].WorkspaceId == _activeWorkspaceId) wsIndices.Add(i);
        if (wsIndices.Count <= 1) return;
        int curPos = wsIndices.IndexOf(_activeIndex);
        if (curPos < 0) curPos = 0;
        int nextPos = (curPos + delta + wsIndices.Count) % wsIndices.Count;
        SwitchToTab(wsIndices[nextPos]);
    }

    private void OpenOrStepTabSwitcher(int delta)
    {
        if (_tabs.Count <= 1) return;

        if (_tabSwitcher != null && _tabSwitcher.IsVisible)
        {
            _tabSwitcher.Step(delta);
            return;
        }

        // Refresh active tab thumbnail in background if missing
        var cur = ActiveTab;
        if (cur != null && !cur.IsSleeping && cur.LastThumbnail == null)
            _ = cur.CaptureThumbnailAsync();

        HideTabPreview();
        OmniboxPopup.IsOpen = false;

        _tabSwitcher = new TabSwitcherWindow(
            owner: this,
            getTabs: GetSwitcherTabs,
            getWorkspaceName: ResolveWorkspaceDisplayName,
            onCommitTab: tab =>
            {
                int idx = _tabs.IndexOf(tab);
                if (idx >= 0) SwitchToTab(idx);
            },
            onCloseTab: tab =>
            {
                int idx = _tabs.IndexOf(tab);
                if (idx >= 0) CloseTab(idx);
            },
            onToggleMute: tab =>
            {
                tab.SetVolume(tab.VolumePercent == 0 ? 100 : tab.VolumePercent, !tab.IsMuted);
                RebuildTabStrips();
                if (tab == ActiveTab) UpdateVolumeButton();
            },
            onClosedCallback: () => _tabSwitcher = null,
            initialStep: delta);

        _tabSwitcher.Show();
    }

    private IReadOnlyList<BrowserTab> GetSwitcherTabs(bool allWorkspaces, bool mruOrder)
    {
        var list = allWorkspaces
            ? _tabs.ToList()
            : _tabs.Where(t => t.WorkspaceId == _activeWorkspaceId).ToList();

        // If current workspace only has 1 tab, automatically fall back to all tabs so Ctrl+Tab is always useful
        if (!allWorkspaces && list.Count <= 1 && _tabs.Count > 1)
            list = _tabs.ToList();

        var active = ActiveTab;
        if (mruOrder)
        {
            return list
                .OrderBy(t => ReferenceEquals(t, active) ? 0 : 1)
                .ThenByDescending(t => t.LastActiveUtc)
                .ToList();
        }

        // Linear tab-strip order rotated so ActiveTab is at index 0
        if (active != null)
        {
            int pos = list.IndexOf(active);
            if (pos > 0)
                return list.Skip(pos).Concat(list.Take(pos)).ToList();
        }
        return list;
    }

    private static string ResolveWorkspaceDisplayName(string workspaceId)
    {
        var wsDef = App.Settings.Data.Workspaces.FirstOrDefault(w => w.Id == workspaceId);
        return wsDef != null ? LocalizationService.TranslateBuiltInName(wsDef.Name) : "";
    }

    private void SwitchWorkspaceTabSlot(int slotZeroBased, bool lastSlot = false)
    {
        var wsIndices = new List<int>();
        for (int i = 0; i < _tabs.Count; i++)
            if (_tabs[i].WorkspaceId == _activeWorkspaceId) wsIndices.Add(i);
        if (wsIndices.Count == 0) return;
        if (lastSlot) { SwitchToTab(wsIndices[^1]); return; }
        if (slotZeroBased >= 0 && slotZeroBased < wsIndices.Count) SwitchToTab(wsIndices[slotZeroBased]);
    }

    private void MoveTabToWorkspace(BrowserTab tab, string targetWorkspaceId)
    {
        if (string.IsNullOrWhiteSpace(targetWorkspaceId) || tab.WorkspaceId == targetWorkspaceId) return;
        var wsDef = App.Settings.Data.Workspaces.FirstOrDefault(w => w.Id == targetWorkspaceId);
        if (wsDef == null) return;

        bool wasActive = ReferenceEquals(ActiveTab, tab);
        if (wasActive && _isWebFullscreen) ExitWebFullscreenIfActive();

        tab.WorkspaceId = targetWorkspaceId;

        if (wasActive)
        {
            var nextInCur = _tabs.FirstOrDefault(t => t.WorkspaceId == _activeWorkspaceId);
            if (nextInCur != null)
            {
                SwitchToTab(_tabs.IndexOf(nextInCur));
            }
            else
            {
                var fresh = AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
                fresh.WorkspaceId = _activeWorkspaceId;
            }
        }

        NormalizeContiguousTabGroups();
        RebuildTabStrips();
        UpdateWorkspaceButton();
        ScheduleSessionSave();
        ShowQuickToast($"Sekme '{wsDef.Icon} {wsDef.Name}' çalışma alanına taşındı.");
    }

    private void MoveTabToContainer(BrowserTab tab, string containerName)
    {
        var target = (containerName ?? "").Trim();
        if (tab.ContainerName.Equals(target, StringComparison.OrdinalIgnoreCase))
        {
            ShowQuickToast(string.IsNullOrWhiteSpace(target)
                ? "Bu sekme zaten varsayılan profilde."
                : $"Bu sekme zaten '{target}' konteynerinde.");
            return;
        }

        int oldIdx = _tabs.IndexOf(tab);
        if (oldIdx < 0) return;

        var prevActive = ActiveTab;
        bool wasActive = ReferenceEquals(prevActive, tab);
        if (wasActive && _isWebFullscreen) ExitWebFullscreenIfActive();

        string url = string.IsNullOrWhiteSpace(tab.CurrentUrl) ? App.Settings.WriteSpeedDialHtml() : tab.CurrentUrl;
        bool wasPinned = tab.IsPinned;
        string grpName = tab.GroupName;
        string grpColor = tab.GroupColor;
        string wsId = tab.WorkspaceId;

        var nt = AddNewTab(url, switchTo: false, containerName: target);
        nt.IsPinned = wasPinned;
        nt.GroupName = grpName;
        nt.GroupColor = grpColor;
        nt.WorkspaceId = wsId;

        _tabs.Remove(nt);
        _tabs.Insert(Math.Clamp(oldIdx, 0, _tabs.Count), nt);

        UnwireTabEvents(tab);
        TabContentHost.Children.Remove(tab);
        _tabs.Remove(tab);
        tab.CloseEngine();

        if (wasActive)
        {
            SwitchToTab(_tabs.IndexOf(nt));
        }
        else if (prevActive != null)
        {
            int keepIdx = _tabs.IndexOf(prevActive);
            if (keepIdx >= 0) _activeIndex = keepIdx;
        }

        NormalizeContiguousTabGroups();
        RebuildTabStrips();
        ScheduleSessionSave();
        ShowQuickToast(string.IsNullOrWhiteSpace(target)
            ? "Sekme varsayılan profile taşındı."
            : $"Sekme '{target}' konteynerine taşındı.");
    }

    public void CloseTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var tab = _tabs[index];
        if (tab.IsPinned) return;
        if (tab == ActiveTab && _isWebFullscreen)
            ExitWebFullscreenIfActive();

        if (tab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var titleSnap = string.IsNullOrWhiteSpace(tab.CurrentTitle) ? tab.CurrentUrl : tab.CurrentTitle;
            _closedTabs.Push(new ClosedTabSnapshot(tab.CurrentUrl, titleSnap, tab.ContainerName, tab.GroupName, tab.GroupColor, tab.WorkspaceId, index));
            _closedTabsHistory.Insert(0, (titleSnap, tab.CurrentUrl, DateTime.Now));
            if (_closedTabsHistory.Count > 25) _closedTabsHistory.RemoveAt(_closedTabsHistory.Count - 1);
        }

        if (_tabs.Count == 1)
        {
            tab.Navigate(App.Settings.WriteSpeedDialHtml());
            return;
        }

        var closedWs = tab.WorkspaceId;
        var prevActive = ActiveTab;
        bool closedWasActive = ReferenceEquals(prevActive, tab);

        UiSoundService.Play("tab_close");
        App.ActivityLog.Log("TAB", "INFO", $"Sekme kapatıldı: {tab.CurrentTitle}");
        UnwireTabEvents(tab);
        TabContentHost.Children.Remove(tab);
        _tabs.RemoveAt(index);
        tab.CloseEngine();

        // If a background tab was closed (e.g. middle-click), stay on the currently active tab!
        if (!closedWasActive && prevActive != null)
        {
            int keptIdx = _tabs.IndexOf(prevActive);
            if (keptIdx >= 0)
            {
                _activeIndex = keptIdx;
                RebuildTabStrips();
                UpdateWorkspaceButton();
                ScheduleSessionSave();
                return;
            }
        }

        // Active tab was closed -> follow user's TabCloseBehavior (mru | right | left) strictly within closedWs!
        int next = -1;
        DateTime bestUtc = DateTime.MinValue;
        var closeBehavior = App.Settings.Data.TabCloseBehavior;
        if (closeBehavior == "right")
        {
            for (int i = index; i < _tabs.Count; i++)
                if (_tabs[i].WorkspaceId == closedWs) { next = i; break; }
            if (next < 0)
                for (int i = Math.Min(index - 1, _tabs.Count - 1); i >= 0; i--)
                    if (_tabs[i].WorkspaceId == closedWs) { next = i; break; }
        }
        else if (closeBehavior == "left")
        {
            for (int i = Math.Min(index - 1, _tabs.Count - 1); i >= 0; i--)
                if (_tabs[i].WorkspaceId == closedWs) { next = i; break; }
            if (next < 0)
                for (int i = index; i < _tabs.Count; i++)
                    if (_tabs[i].WorkspaceId == closedWs) { next = i; break; }
        }
        else
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (_tabs[i].WorkspaceId == closedWs && _tabs[i].LastActiveUtc > bestUtc)
                {
                    bestUtc = _tabs[i].LastActiveUtc;
                    next = i;
                }
            }
        }
        // If no tabs remain in closedWs, keep user cleanly inside closedWs with a fresh Speed Dial tab!
        if (next < 0)
        {
            var fresh = AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: false);
            fresh.WorkspaceId = closedWs;
            next = _tabs.IndexOf(fresh);
        }
        // Fallback 1: nearest adjacent tab in the same workspace
        if (next < 0)
        {
            int bestDist = int.MaxValue;
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (_tabs[i].WorkspaceId == closedWs)
                {
                    int dist = Math.Abs(i - Math.Min(index, _tabs.Count - 1));
                    if (dist < bestDist) { bestDist = dist; next = i; }
                }
            }
        }
        // Fallback 2: MRU tab across any workspace, then adjacent
        if (next < 0)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (_tabs[i].LastActiveUtc > bestUtc)
                {
                    bestUtc = _tabs[i].LastActiveUtc;
                    next = i;
                }
            }
        }
        if (next < 0) next = Math.Min(index, _tabs.Count - 1);
        SwitchToTab(next);
    }

    private void HorizontalTabsHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragTabIndex >= 0)
        {
            ResetDraggedTabVisual(animate: true);
            _dragTabIndex = -1;
            _isDraggingTab = false;
        }
    }

    private void HorizontalTabsHost_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragTabIndex < 0 || _dragTabIndex >= _tabs.Count) return;

        // Check BOTH WPF button state AND real Win32 hardware button state to prevent stale-click accidental drags!
        if (e.LeftButton != MouseButtonState.Pressed || !Win11Dwm.IsLeftMouseButtonDown())
        {
            ResetDraggedTabVisual(animate: true);
            if (HorizontalTabsHost.IsMouseCaptured) HorizontalTabsHost.ReleaseMouseCapture();
            _dragTabIndex = -1;
            _isDraggingTab = false;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = Math.Max(0.5, dpi.DpiScaleX);
        double scaleY = Math.Max(0.5, dpi.DpiScaleY);

        var curScreen = Win11Dwm.GetCursorScreenPixels();
        double dxDip = (curScreen.X - _dragStartScreen.X) / scaleX;
        double dyDip = (curScreen.Y - _dragStartScreen.Y) / scaleY;

        if (!_isDraggingTab && Math.Sqrt(dxDip * dxDip + dyDip * dyDip) < 8.0) return;
        _isDraggingTab = true;

        long heldMs = Environment.TickCount64 - _dragStartTick;
        var posInStrip = e.GetPosition(HorizontalTabsHost);
        double stripH = Math.Max(28.0, HorizontalTabsHost.ActualHeight);
        double outsideStripY = posInStrip.Y < 0
            ? -posInStrip.Y
            : (posInStrip.Y > stripH ? posInStrip.Y - stripH : 0.0);

        // CASE A: Single-tab window -> only start live DragMove if deliberately dragged (never on quick click!)
        if (_tabs.Count == 1)
        {
            if (heldMs < 80 && Math.Sqrt(dxDip * dxDip + dyDip * dyDip) < 16.0) return;

            if (HorizontalTabsHost.IsMouseCaptured) HorizontalTabsHost.ReleaseMouseCapture();
            _dragTabIndex = -1;
            _isDraggingTab = false;

            if (WindowState == WindowState.Maximized)
            {
                double dipCurX = curScreen.X / scaleX;
                double dipCurY = curScreen.Y / scaleY;
                var relX = e.GetPosition(this).X / Math.Max(1, ActualWidth);
                WindowState = WindowState.Normal;
                Left = dipCurX - Width * Math.Clamp(relX, 0.1, 0.9);
                Top = Math.Max(0, dipCurY - 18);
            }

            RunSingleTabLiveDrag();
            return;
        }

        // CASE B: Multi-tab window deliberately pulled clearly out of the tab strip -> smooth Chrome/Brave tear-off!
        // Requires >=110ms hold AND >=46 DIPs outside the tab bar AND >=58 DIPs vertical travel (prevents ALL accidental click tear-offs!)
        if (heldMs >= 110 && outsideStripY >= 46.0 && Math.Abs(dyDip) >= 58.0 && Win11Dwm.IsLeftMouseButtonDown())
        {
            ResetDraggedTabVisual(animate: false);
            int dragIdx = _dragTabIndex;
            if (HorizontalTabsHost.IsMouseCaptured) HorizontalTabsHost.ReleaseMouseCapture();
            _dragTabIndex = -1;
            _isDraggingTab = false;

            DetachTabToNewWindow(dragIdx, curScreen, startLiveDrag: true, tabOffsetX: _dragTabOffsetX);
            return;
        }

        // Smooth 1:1 horizontal tracking + subtle vertical pull-tension feedback before tear-off
        int visualChildIdx = FindHorizontalChildIndexForTab(_dragTabIndex);
        if (visualChildIdx >= 0 && visualChildIdx < HorizontalTabsHost.Children.Count &&
            HorizontalTabsHost.Children[visualChildIdx] is FrameworkElement draggedFe)
        {
            Panel.SetZIndex(draggedFe, 99);
            double clampedX = Math.Clamp(dxDip, -160.0, 160.0);
            double pullY = outsideStripY > 6.0
                ? Math.Sign(dyDip) * Math.Min(10.0, (outsideStripY - 6.0) * 0.25)
                : 0.0;
            draggedFe.RenderTransform = new TranslateTransform(clampedX, pullY);
            draggedFe.Opacity = outsideStripY > 18.0 ? 0.84 : 0.96;
        }

        // CASE C: Multi-tab horizontal live reorder inside the tab strip (with Chrome/Brave neighbor slide animation!)
        if (outsideStripY <= 36.0)
        {
            for (int target = 0; target < HorizontalTabsHost.Children.Count; target++)
            {
                if (target == visualChildIdx) continue;
                if (HorizontalTabsHost.Children[target] is FrameworkElement fe && fe.Tag is int targetTabIdx)
                {
                    if (targetTabIdx < 0 || targetTabIdx >= _tabs.Count || targetTabIdx == _dragTabIndex) continue;
                    var origin = fe.TranslatePoint(new Point(0, 0), HorizontalTabsHost);
                    double midX = origin.X + fe.ActualWidth * 0.5;
                    bool movingRight = targetTabIdx > _dragTabIndex && posInStrip.X >= midX;
                    bool movingLeft = targetTabIdx < _dragTabIndex && posInStrip.X <= midX;
                    if (!movingRight && !movingLeft) continue;

                    double swapWidthPx = fe.ActualWidth * scaleX;
                    int oldDragIdx = _dragTabIndex;
                    var moved = _tabs[_dragTabIndex];
                    var targetNeighbor = _tabs[targetTabIdx];
                    // Keep Pinned and Unpinned zones strictly separated!
                    if (moved.IsPinned != targetNeighbor.IsPinned) continue;
                    _tabs.RemoveAt(_dragTabIndex);
                    _tabs.Insert(targetTabIdx, moved);
                    _activeIndex = targetTabIdx;
                    _dragTabIndex = targetTabIdx;

                    // Sync tab group membership smoothly on horizontal drag (Chrome/Brave feel!)
                    var leftNb = targetTabIdx > 0 && _tabs[targetTabIdx - 1].WorkspaceId == _activeWorkspaceId ? _tabs[targetTabIdx - 1] : null;
                    var rightNb = targetTabIdx + 1 < _tabs.Count && _tabs[targetTabIdx + 1].WorkspaceId == _activeWorkspaceId ? _tabs[targetTabIdx + 1] : null;
                    if (!string.IsNullOrEmpty(targetNeighbor.GroupName) &&
                        !moved.GroupName.Equals(targetNeighbor.GroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        moved.GroupName = targetNeighbor.GroupName;
                        moved.GroupColor = targetNeighbor.GroupColor;
                    }
                    else if (leftNb != null && rightNb != null &&
                             !string.IsNullOrEmpty(leftNb.GroupName) &&
                             leftNb.GroupName.Equals(rightNb.GroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        moved.GroupName = leftNb.GroupName;
                        moved.GroupColor = leftNb.GroupColor;
                    }
                    else if (!string.IsNullOrEmpty(moved.GroupName))
                    {
                        bool adjacentSame =
                            (leftNb != null && leftNb.GroupName.Equals(moved.GroupName, StringComparison.OrdinalIgnoreCase)) ||
                            (rightNb != null && rightNb.GroupName.Equals(moved.GroupName, StringComparison.OrdinalIgnoreCase));
                        bool othersExist = _tabs.Any(x => x != moved && x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(moved.GroupName, StringComparison.OrdinalIgnoreCase));
                        if (!adjacentSame && othersExist)
                        {
                            moved.GroupName = "";
                            moved.GroupColor = "";
                        }
                    }

                    // Shift anchor by exact swapped tab width so dragged tab stays glued 1:1 under cursor!
                    _dragStartScreen = new Point(
                        _dragStartScreen.X + (movingRight ? swapWidthPx : -swapWidthPx),
                        _dragStartScreen.Y);
                    RebuildTabStrips();
                    ScheduleSessionSave();

                    // Animate the displaced neighbor sliding smoothly into its new position (Chrome/Brave signature feel!)
                    int displacedChildIdx = FindHorizontalChildIndexForTab(oldDragIdx);
                    if (displacedChildIdx >= 0 && displacedChildIdx < HorizontalTabsHost.Children.Count &&
                        HorizontalTabsHost.Children[displacedChildIdx] is FrameworkElement displacedFe)
                    {
                        double fromX = movingRight ? fe.ActualWidth * 0.7 : -fe.ActualWidth * 0.7;
                        var slide = new TranslateTransform(fromX, 0);
                        displacedFe.RenderTransform = slide;
                        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                        slide.BeginAnimation(TranslateTransform.XProperty,
                            new System.Windows.Media.Animation.DoubleAnimation(fromX, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
                    }
                    return;
                }
            }
        }
    }

    private int FindHorizontalChildIndexForTab(int tabIndex)
    {
        for (int i = 0; i < HorizontalTabsHost.Children.Count; i++)
            if (HorizontalTabsHost.Children[i] is FrameworkElement fe && fe.Tag is int ti && ti == tabIndex)
                return i;
        return -1;
    }

    private void ResetDraggedTabVisual(bool animate)
    {
        int childIdx = FindHorizontalChildIndexForTab(_dragTabIndex);
        if (childIdx < 0 || childIdx >= HorizontalTabsHost.Children.Count) return;
        if (HorizontalTabsHost.Children[childIdx] is not FrameworkElement fe) return;
        Panel.SetZIndex(fe, 0);
        if (!animate)
        {
            fe.RenderTransform = Transform.Identity;
            fe.Opacity = 1.0;
            return;
        }
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        fe.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        if (fe.RenderTransform is TranslateTransform directTt)
        {
            directTt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
            directTt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        }
        else if (fe.RenderTransform is TransformGroup tg)
        {
            foreach (var child in tg.Children)
            {
                if (child is TranslateTransform tt)
                {
                    tt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                    tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                }
                else if (child is ScaleTransform st)
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                }
            }
        }
        else
        {
            fe.RenderTransform = Transform.Identity;
        }
    }

    private void HorizontalTabsHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ResetDraggedTabVisual(animate: true);
        if (HorizontalTabsHost.IsMouseCaptured) HorizontalTabsHost.ReleaseMouseCapture();
        _dragTabIndex = -1;
        _isDraggingTab = false;
    }

    private (MainWindow Target, int InsertIndex)? FindTargetWindowForDrop(Point screenPx)
    {
        foreach (var other in App.OpenWindows.ToList())
        {
            if (other == this || !other.IsVisible || other.IsPrivate != IsPrivate) continue;
            try
            {
                var pInOther = other.PointFromScreen(screenPx);
                if (pInOther.X >= -24 && pInOther.X <= other.ActualWidth + 24 && pInOther.Y >= -30 && pInOther.Y <= 84)
                {
                    // Compute exact insertion tab index based on cursor X over target's tab bar
                    int insertIdx = other._tabs.Count;
                    var pInStrip = other.HorizontalTabsHost.PointFromScreen(screenPx);
                    for (int i = 0; i < other.HorizontalTabsHost.Children.Count; i++)
                    {
                        if (other.HorizontalTabsHost.Children[i] is FrameworkElement fe && fe.Tag is int ti)
                        {
                            var origin = fe.TranslatePoint(new Point(0, 0), other.HorizontalTabsHost);
                            if (pInStrip.X < origin.X + fe.ActualWidth * 0.5)
                            {
                                insertIdx = ti;
                                break;
                            }
                        }
                    }
                    return (other, insertIdx);
                }
            }
            catch { }
        }
        return null;
    }

    private void ShowTabDockIndicator(int insertIdx)
    {
        try
        {
            double x = 140;
            if (HorizontalTabsHost.Children.Count > 0)
            {
                int visualIdx = FindHorizontalChildIndexForTab(insertIdx);
                if (visualIdx >= 0 && visualIdx < HorizontalTabsHost.Children.Count && HorizontalTabsHost.Children[visualIdx] is FrameworkElement fe)
                    x = fe.TranslatePoint(new Point(0, 0), RootGrid).X - 2;
                else if (HorizontalTabsHost.Children[^1] is FrameworkElement lastFe)
                    x = lastFe.TranslatePoint(new Point(lastFe.ActualWidth, 0), RootGrid).X + 2;
            }

            double barX = Math.Max(8, x);
            double pillX = Math.Clamp(x + 8, 12, Math.Max(12, ActualWidth - 260));
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };

            if (TabDockOverlay.Visibility != Visibility.Visible)
            {
                Canvas.SetLeft(TabInsertBar, barX);
                Canvas.SetLeft(TabDockPill, pillX);
                TabDockOverlay.Opacity = 0;
                TabDockOverlay.Visibility = Visibility.Visible;
                TabDockOverlay.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1.0, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
            }
            else
            {
                TabInsertBar.BeginAnimation(Canvas.LeftProperty, new System.Windows.Media.Animation.DoubleAnimation(barX, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
                TabDockPill.BeginAnimation(Canvas.LeftProperty, new System.Windows.Media.Animation.DoubleAnimation(pillX, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
            }

            // Brave/Chrome-style live animated tab-strip gap: slide tabs at >= insertIdx smoothly right!
            if (_currentDockGapIndex != insertIdx)
            {
                _currentDockGapIndex = insertIdx;
                for (int i = 0; i < HorizontalTabsHost.Children.Count; i++)
                {
                    if (HorizontalTabsHost.Children[i] is not FrameworkElement childFe) continue;
                    bool shiftRight = childFe.Tag is int ti && ti >= insertIdx;
                    double targetX = shiftRight ? 34.0 : 0.0;
                    if (childFe.RenderTransform is not TranslateTransform tt)
                    {
                        tt = new TranslateTransform(0, 0);
                        childFe.RenderTransform = tt;
                    }
                    tt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(targetX, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
                }
            }
        }
        catch { }
    }

    private void HideTabDockIndicator()
    {
        TabDockOverlay.Visibility = Visibility.Collapsed;
        if (_currentDockGapIndex != -1)
        {
            _currentDockGapIndex = -1;
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            for (int i = 0; i < HorizontalTabsHost.Children.Count; i++)
            {
                if (HorizontalTabsHost.Children[i] is FrameworkElement childFe && childFe.RenderTransform is TranslateTransform tt)
                    tt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            }
        }
    }

    private void ClearAllDockIndicators()
    {
        if (_highlightedDockTarget != null)
        {
            _highlightedDockTarget.HideTabDockIndicator();
            _highlightedDockTarget = null;
        }
    }

    private void OnWindowLocationChangedForDocking(object? sender, EventArgs e)
    {
        if (!_isSingleTabDragging || _tabs.Count != 1) return;
        var curPt = Win11Dwm.GetCursorScreenPixels();
        var hit = FindTargetWindowForDrop(curPt);
        if (hit != null)
        {
            if (_highlightedDockTarget != null && _highlightedDockTarget != hit.Value.Target)
                _highlightedDockTarget.HideTabDockIndicator();
            _highlightedDockTarget = hit.Value.Target;
            _highlightedDockTarget.ShowTabDockIndicator(hit.Value.InsertIndex);
        }
        else
        {
            ClearAllDockIndicators();
        }
    }

    private void RunSingleTabLiveDrag()
    {
        _isSingleTabDragging = true;
        try
        {
            DragMove();
        }
        catch { }
        finally
        {
            _isSingleTabDragging = false;
            ClearAllDockIndicators();
        }
        var dropPt = Win11Dwm.GetCursorScreenPixels();
        TryMergeSingleTabAtScreenPoint(dropPt);
    }

    private void TryMergeSingleTabAtScreenPoint(Point screenPx)
    {
        if (_tabs.Count != 1) return;
        ClearAllDockIndicators();
        var hit = FindTargetWindowForDrop(screenPx);
        if (hit == null) return;

        var liveTab = ReleaseLiveTab(0);
        if (liveTab == null) return;
        hit.Value.Target.HideTabDockIndicator();
        hit.Value.Target.AdoptLiveTab(liveTab, hit.Value.InsertIndex, switchTo: true);
        hit.Value.Target.Activate();
        Close();
    }

    private void DetachTabToNewWindow(int index, Point cursorScreenPx, bool startLiveDrag = false, double tabOffsetX = 90)
    {
        if (index < 0 || index >= _tabs.Count || _tabs.Count <= 1) return;
        var liveTab = ReleaseLiveTab(index);
        if (liveTab == null) return;

        var win = new MainWindow(isPrivate: IsPrivate, adoptedTab: liveTab);
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Width = Math.Min(1200, Math.Max(840, ActualWidth * 0.82));
        win.Height = Math.Min(780, Math.Max(560, ActualHeight * 0.82));

        var dpi = VisualTreeHelper.GetDpi(this);
        double dipX = cursorScreenPx.X / Math.Max(0.5, dpi.DpiScaleX);
        double dipY = cursorScreenPx.Y / Math.Max(0.5, dpi.DpiScaleY);
        // Position the detached window so the tab stays glued to the exact pixel under the cursor!
        double clampedOffset = Math.Clamp(tabOffsetX, 40, 220);
        win.Left = dipX - (54 + clampedOffset);
        win.Top = Math.Max(0, dipY - 18);
        win.Opacity = 0.82;

        win.Show();
        win.Activate();
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        win.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.82, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });

        if (startLiveDrag && Win11Dwm.IsLeftMouseButtonDown())
        {
            win.Dispatcher.BeginInvoke(() =>
            {
                if (Win11Dwm.IsLeftMouseButtonDown())
                    win.RunSingleTabLiveDrag();
            });
        }
    }

    private void RebuildTabStrips()
    {
        HorizontalTabsHost.Children.Clear();
        VerticalTabsList.SelectionChanged -= VerticalTabsList_SelectionChanged;
        VerticalTabsList.Items.Clear();

        var renderedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var renderedVerticalGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static Color ParseHexOrDefault(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try { return (Color)ColorConverter.ConvertFromString(hex); }
            catch { return fallback; }
        }

        ContextMenu BuildGroupContextMenu(string grpName, string curColorHex, bool isCollapsed)
        {
            List<BrowserTab> GetGroupTabs() =>
                _tabs.Where(x => x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(grpName, StringComparison.OrdinalIgnoreCase)).ToList();

            var grpMenu = new ContextMenu();
            var mAddTab = new MenuItem { Header = "+ Gruba Yeni Sekme Ekle" };
            mAddTab.Click += (_, _) =>
            {
                var nt = AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: false);
                AssignTabToGroup(nt, grpName, curColorHex);
                _collapsedTabGroups.Remove(grpName);
                SwitchToTab(_tabs.IndexOf(nt));
            };
            grpMenu.Items.Add(mAddTab);

            var mEditGrp = new MenuItem { Header = "✎ Grup Rengi ve Adını Düzenle..." };
            mEditGrp.Click += (_, _) => OpenCustomGroupDialog(grpName, curColorHex, singleTab: null);
            grpMenu.Items.Add(mEditGrp);

            var mToggleCol = new MenuItem { Header = isCollapsed ? "▾ Grubu Aç" : "▸ Grubu Katla" };
            mToggleCol.Click += (_, _) =>
            {
                if (_collapsedTabGroups.Contains(grpName)) _collapsedTabGroups.Remove(grpName);
                else _collapsedTabGroups.Add(grpName);
                RebuildTabStrips();
            };
            grpMenu.Items.Add(mToggleCol);
            grpMenu.Items.Add(new Separator());

            // Batch Group Power Actions
            var gTabsNow = GetGroupTabs();
            bool anyUnmuted = gTabsNow.Any(x => !x.IsMuted);
            var mMuteGrp = new MenuItem { Header = anyUnmuted ? "× Gruptaki Sekmeleri Sustur" : "♪ Grup Sesini Aç" };
            mMuteGrp.Click += (_, _) =>
            {
                foreach (var x in GetGroupTabs()) x.SetVolume(x.VolumePercent, anyUnmuted);
                RebuildTabStrips();
                UpdateVolumeButton();
                ShowQuickToast(anyUnmuted ? $"× '{grpName}' grubu susturuldu." : $"♪ '{grpName}' grubunun sesi açıldı.");
            };
            grpMenu.Items.Add(mMuteGrp);

            var mSleepGrp = new MenuItem { Header = "◌ Gruptaki Pasif Sekmeleri Uyut" };
            mSleepGrp.Click += (_, _) =>
            {
                int slept = 0;
                foreach (var x in GetGroupTabs())
                {
                    if (x != ActiveTab && !x.IsPinned && !x.IsSleeping) { x.SleepTab(); slept++; }
                }
                RebuildTabStrips();
                ShowQuickToast(slept > 0 ? $"◌ '{grpName}' grubundan {slept} sekme uyutuldu." : "Uyutulacak pasif sekme yok.");
            };
            grpMenu.Items.Add(mSleepGrp);

            var mReloadGrp = new MenuItem { Header = "↻ Grubun Tüm Sekmelerini Yenile" };
            mReloadGrp.Click += (_, _) =>
            {
                foreach (var x in GetGroupTabs()) x.Reload();
            };
            grpMenu.Items.Add(mReloadGrp);

            var mSaveSession = new MenuItem { Header = "◈ Grubu Oturum Olarak Kaydet" };
            mSaveSession.Click += (_, _) =>
            {
                var snapTabs = GetGroupTabs()
                    .Where(x => !string.IsNullOrWhiteSpace(x.CurrentUrl))
                    .Select(x => new SavedTabState
                    {
                        Url = x.CurrentUrl,
                        Title = x.CurrentTitle,
                        IsPinned = x.IsPinned,
                        GroupName = x.GroupName,
                        GroupColor = x.GroupColor,
                        WorkspaceId = x.WorkspaceId,
                        ContainerName = x.ContainerName
                    }).ToList();
                if (snapTabs.Count == 0) return;
                App.Settings.Data.SavedSessions.Insert(0, new NamedSession
                {
                    Name = $"Grup: {grpName}",
                    WorkspaceName = App.Settings.Data.Workspaces.FirstOrDefault(w => w.Id == _activeWorkspaceId)?.Name ?? "Genel",
                    CreatedAt = DateTime.Now.ToString("dd.MM HH:mm"),
                    Tabs = snapTabs
                });
                App.Settings.Save();
                ShowQuickToast($"◈ '{grpName}' ({snapTabs.Count} sekme) oturum olarak kaydedildi.");
            };
            grpMenu.Items.Add(mSaveSession);

            // Move entire group to another Workspace
            if (App.Settings.Data.Workspaces.Count > 1)
            {
                var mMoveWs = new MenuItem { Header = "→ Çalışma Alanına Taşı" };
                foreach (var ws in App.Settings.Data.Workspaces)
                {
                    if (ws.Id == _activeWorkspaceId) continue;
                    var targetWs = ws;
                    var wi = new MenuItem { Header = $"{targetWs.Icon} {targetWs.Name}" };
                    wi.Click += (_, _) =>
                    {
                        var toMove = GetGroupTabs();
                        foreach (var x in toMove) x.WorkspaceId = targetWs.Id;
                        _collapsedTabGroups.Remove(grpName);
                        RebuildTabStrips();
                        ScheduleSessionSave();
                        ShowQuickToast($"→ '{grpName}' ({toMove.Count} sekme) → {targetWs.Name}");
                    };
                    mMoveWs.Items.Add(wi);
                }
                grpMenu.Items.Add(mMoveWs);
            }

            var mOpenNewWin = new MenuItem { Header = "◫ Grubu Yeni Pencerede Aç" };
            mOpenNewWin.Click += (_, _) =>
            {
                var urls = GetGroupTabs().Select(x => x.CurrentUrl).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
                if (urls.Count == 0) return;
                var nw = new MainWindow(isPrivate: IsPrivate, initialUrl: urls[0]);
                nw.Show();
                for (int ui = 1; ui < urls.Count; ui++)
                {
                    var nt = nw.AddNewTab(urls[ui], switchTo: false);
                    nw.AssignTabToGroup(nt, grpName, curColorHex);
                }
                if (nw.ActiveTab != null) nw.AssignTabToGroup(nw.ActiveTab, grpName, curColorHex);
            };
            grpMenu.Items.Add(mOpenNewWin);
            grpMenu.Items.Add(new Separator());

            var mMoveLeft = new MenuItem { Header = "← Grubu Sola Taşı" };
            mMoveLeft.Click += (_, _) => MoveTabGroupByOffset(grpName, -1);
            grpMenu.Items.Add(mMoveLeft);

            var mMoveRight = new MenuItem { Header = "→ Grubu Sağa Taşı" };
            mMoveRight.Click += (_, _) => MoveTabGroupByOffset(grpName, +1);
            grpMenu.Items.Add(mMoveRight);
            grpMenu.Items.Add(new Separator());

            var mUngrp = new MenuItem { Header = "◇ Grubu Dağıt (Sekmeleri Kapatma)" };
            mUngrp.Click += (_, _) =>
            {
                foreach (var x in GetGroupTabs()) { x.GroupName = ""; x.GroupColor = ""; }
                _collapsedTabGroups.Remove(grpName);
                RebuildTabStrips();
                ScheduleSessionSave();
            };
            grpMenu.Items.Add(mUngrp);

            var mCloseGrp = new MenuItem { Header = "× Grubu ve Sekmelerini Kapat" };
            mCloseGrp.Click += (_, _) =>
            {
                var toClose = GetGroupTabs().Where(x => !x.IsPinned).ToList();
                _collapsedTabGroups.Remove(grpName);
                foreach (var x in toClose)
                {
                    int ti = _tabs.IndexOf(x);
                    if (ti >= 0) CloseTab(ti);
                }
                ScheduleSessionSave();
            };
            grpMenu.Items.Add(mCloseGrp);
            return grpMenu;
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            int idx = i;
            var t = _tabs[i];
            if (t.WorkspaceId != _activeWorkspaceId) continue;
            bool active = i == _activeIndex;

            // Collapsible Tab Group Header Pill (1-click collapse/expand + audio/sleep status + tooltip!)
            if (!string.IsNullOrEmpty(t.GroupName))
            {
                bool isCollapsed = _collapsedTabGroups.Contains(t.GroupName);
                var grpName = t.GroupName;
                var curColorHex = string.IsNullOrWhiteSpace(t.GroupColor) ? "#8F95F7" : t.GroupColor;
                var gc = ParseHexOrDefault(curColorHex, Color.FromRgb(143, 149, 247));
                var grpColor = new SolidColorBrush(gc);
                var grpTintBg = new SolidColorBrush(Color.FromArgb(44, gc.R, gc.G, gc.B));

                if (renderedGroups.Add(t.GroupName))
                {
                    var gMembers = _tabs.Where(x => x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(t.GroupName, StringComparison.OrdinalIgnoreCase)).ToList();
                    int grpCount = gMembers.Count;
                    bool anyAudible = gMembers.Any(x => x.IsAudible && !x.IsMuted);
                    bool allSleeping = grpCount > 0 && gMembers.All(x => x.IsSleeping);
                    string statusGlyph = anyAudible ? " ♪" : (allSleeping ? " ◌" : "");
                    string tipLines = string.Join("\n", gMembers.Take(8).Select((m, mi) => $"{mi + 1}. {m.CurrentTitle}"));
                    if (grpCount > 8) tipLines += $"\n… +{grpCount - 8} sekme daha";

                    var grpBtn = new Button
                    {
                        Style = (Style)Application.Current.Resources["PillButton"],
                        Content = isCollapsed ? $"▸ {grpName} ({grpCount}){statusGlyph}" : $"▾ {grpName}{statusGlyph}",
                        ToolTip = $"{grpName} ({grpCount} sekme)\n{tipLines}\n\nSol tık: Katla/Aç · Sağ tık: Grup Menüsü",
                        Height = 24,
                        Padding = new Thickness(9, 0, 9, 0),
                        Margin = new Thickness(4, 0, 4, 4),
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Background = grpTintBg,
                        Foreground = grpColor,
                        BorderBrush = grpColor,
                        BorderThickness = new Thickness(1),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Cursor = Cursors.Hand,
                        AllowDrop = true,
                        Tag = grpName
                    };
                    Point grpDragStart = default;
                    bool grpDragged = false;
                    grpBtn.PreviewMouseLeftButtonDown += (_, me) => { grpDragStart = me.GetPosition(null); grpDragged = false; };
                    grpBtn.PreviewMouseMove += (_, me) =>
                    {
                        if (me.LeftButton != MouseButtonState.Pressed) return;
                        var cur = me.GetPosition(null);
                        if (Math.Abs(cur.X - grpDragStart.X) > 10)
                        {
                            grpDragged = true;
                            DragDrop.DoDragDrop(grpBtn, "AETHER_GROUP:" + grpName, DragDropEffects.Move);
                        }
                    };
                    grpBtn.DragOver += (_, de) =>
                    {
                        if (de.Data.GetDataPresent(DataFormats.StringFormat) &&
                            (de.Data.GetData(DataFormats.StringFormat) as string)?.StartsWith("AETHER_GROUP:") == true)
                        {
                            de.Effects = DragDropEffects.Move;
                            de.Handled = true;
                        }
                    };
                    grpBtn.Drop += (_, de) =>
                    {
                        if (de.Data.GetDataPresent(DataFormats.StringFormat) &&
                            de.Data.GetData(DataFormats.StringFormat) is string payload &&
                            payload.StartsWith("AETHER_GROUP:"))
                        {
                            var srcGroup = payload["AETHER_GROUP:".Length..];
                            MoveTabGroupBefore(srcGroup, grpName);
                            de.Handled = true;
                        }
                    };
                    grpBtn.Click += (_, _) =>
                    {
                        if (grpDragged) { grpDragged = false; return; }
                        if (_collapsedTabGroups.Contains(grpName)) _collapsedTabGroups.Remove(grpName);
                        else _collapsedTabGroups.Add(grpName);
                        RebuildTabStrips();
                    };
                    grpBtn.ContextMenu = BuildGroupContextMenu(grpName, curColorHex, isCollapsed);
                    HorizontalTabsHost.Children.Add(grpBtn);
                }

                // Vertical Tab Group Header Row
                if (renderedVerticalGroups.Add(t.GroupName))
                {
                    int grpCount = _tabs.Count(x => x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(t.GroupName, StringComparison.OrdinalIgnoreCase));
                    var vGrpBtn = new Button
                    {
                        Style = (Style)Application.Current.Resources["PillButton"],
                        Content = isCollapsed ? $"▸ {grpName} ({grpCount})" : $"▾ {grpName} ({grpCount})",
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Height = 26,
                        Padding = new Thickness(8, 0, 8, 0),
                        Background = grpTintBg,
                        Foreground = grpColor,
                        BorderBrush = grpColor,
                        BorderThickness = new Thickness(1),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Cursor = Cursors.Hand,
                        ContextMenu = BuildGroupContextMenu(grpName, curColorHex, isCollapsed)
                    };
                    vGrpBtn.Click += (_, _) =>
                    {
                        if (_collapsedTabGroups.Contains(grpName)) _collapsedTabGroups.Remove(grpName);
                        else _collapsedTabGroups.Add(grpName);
                        RebuildTabStrips();
                    };
                    var vGrpItem = new ListBoxItem
                    {
                        Content = vGrpBtn,
                        Tag = -1,
                        Padding = new Thickness(2, 4, 2, 2),
                        Focusable = false,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };
                    VerticalTabsList.Items.Add(vGrpItem);
                }

                if (isCollapsed && !active) continue;
            }

            // Prefix badges (monochrome dark-fantasy glyphs, no cartoon emojis)
            var prefix = (t.IsPinned ? "• " : "") +
                         (t.IsSleeping ? "⏾ " : "") +
                         (t.IsMuted ? "⊘ " : (t.VolumePercent > 100 ? $"◉{t.VolumePercent}% " : ""));
            var title = t.CurrentTitle ?? "Yeni Sekme";
            int maxChars = App.Settings.Data.TabMaxWidth switch { <= 160 => 13, >= 250 => 28, _ => 20 };
            var shortTitle = title.Length > (t.IsPinned ? 10 : maxChars) ? title[..(t.IsPinned ? 10 : maxChars)] + "…" : title;

            // Horizontal Tab Pill (respects TabStyle: brave | pill | minimal)
            var tabStyle = App.Settings.Data.TabStyle;
            CornerRadius tabCorner;
            Thickness tabBorderThick;
            Thickness tabMargin;
            double tabHeight;
            Brush tabBg;
            Brush tabBorderBrush;

            if (tabStyle == "pill")
            {
                tabCorner = new CornerRadius(10);
                tabBorderThick = active ? new Thickness(1) : new Thickness(0);
                tabMargin = new Thickness(0, 4, 4, 4);
                tabHeight = 29;
                tabBg = active ? (Brush)Application.Current.Resources["CardBrush"] : Brushes.Transparent;
                tabBorderBrush = active ? (Brush)Application.Current.Resources["AccentBrightBrush"] : Brushes.Transparent;
            }
            else if (tabStyle == "minimal")
            {
                tabCorner = new CornerRadius(4, 4, 0, 0);
                tabBorderThick = active ? new Thickness(0, 0, 0, 2) : new Thickness(0);
                tabMargin = new Thickness(0, 0, 3, 0);
                tabHeight = 34;
                tabBg = Brushes.Transparent;
                tabBorderBrush = active ? (Brush)Application.Current.Resources["AccentBrightBrush"] : Brushes.Transparent;
            }
            else if (tabStyle == "gx")
            {
                tabCorner = new CornerRadius(3, 3, 0, 0);
                tabBorderThick = active ? new Thickness(0, 2.5, 0, 0) : new Thickness(0);
                tabMargin = new Thickness(0, 0, 3, 0);
                tabHeight = 35;
                tabBg = active ? (Brush)Application.Current.Resources["CardBrush"] : Brushes.Transparent;
                tabBorderBrush = active ? (Brush)Application.Current.Resources["AccentBrightBrush"] : Brushes.Transparent;
            }
            else
            {
                tabCorner = new CornerRadius(10, 10, 0, 0);
                tabBorderThick = active ? new Thickness(0, 2, 0, 0) : new Thickness(0);
                tabMargin = new Thickness(0, 0, 2, 0);
                tabHeight = 35;
                tabBg = active ? (Brush)Application.Current.Resources["SurfaceBrush"] : Brushes.Transparent;
                tabBorderBrush = active ? (Brush)Application.Current.Resources["AccentBrightBrush"] : Brushes.Transparent;
            }

            if (active && tabStyle != "pill")
            {
                tabBorderThick = App.Settings.Data.TabAccentLine switch
                {
                    "bottom" => new Thickness(0, 0, 0, 2.5),
                    "left" => new Thickness(2.5, 0, 0, 0),
                    "none" => new Thickness(0),
                    _ => new Thickness(0, 2, 0, 0)
                };
            }

            bool isMultiSel = _selectedTabs.Contains(t);
            bool hasContainer = !string.IsNullOrWhiteSpace(t.ContainerName);
            var containerDef = hasContainer ? App.Settings.GetContainerDef(t.ContainerName) : null;
            Color? containerCol = hasContainer ? ParseHexOrDefault(containerDef!.Color, Color.FromRgb(56, 189, 248)) : null;
            Color? groupCol = !string.IsNullOrWhiteSpace(t.GroupName) ? ParseHexOrDefault(t.GroupColor, Color.FromRgb(143, 149, 247)) : null;

            // Give grouped or container tabs a subtle color-coded top/bottom indicator;
            // default active tabs get Brave Nightly's razor-thin glowing electric violet -> crimson/orange bottom bar!
            if (!isMultiSel)
            {
                if (groupCol.HasValue)
                {
                    tabBorderBrush = new SolidColorBrush(groupCol.Value);
                    tabBorderThick = active ? new Thickness(0, 2.5, 0, 0) : new Thickness(0, 2, 0, 0);
                }
                else if (containerCol.HasValue)
                {
                    tabBorderBrush = new SolidColorBrush(containerCol.Value);
                    tabBorderThick = active ? new Thickness(0, 0, 0, 2.5) : new Thickness(0, 0, 0, 2);
                }
                else if (active)
                {
                    if (tabStyle == "pill" || !string.Equals(App.Settings.Data.TabAccentLine, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        var accStart = (Application.Current.TryFindResource("Accent1Brush") as SolidColorBrush)?.Color ?? Color.FromRgb(139, 92, 246);
                        var accEnd = (Application.Current.TryFindResource("HighlightBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(249, 115, 22);
                        tabBorderBrush = new LinearGradientBrush(accStart, accEnd, 0);
                    }
                    else
                    {
                        tabBorderBrush = Brushes.Transparent;
                    }
                }
            }

            var tabBorder = new Border
            {
                Tag = idx,
                Background = tabBg,
                BorderBrush = isMultiSel ? (Brush)Application.Current.Resources["AccentBrightBrush"] : tabBorderBrush,
                BorderThickness = isMultiSel ? new Thickness(1.5) : tabBorderThick,
                CornerRadius = tabCorner,
                Padding = new Thickness(10, 0, 8, 0),
                Height = tabHeight,
                Margin = tabMargin,
                Cursor = Cursors.Hand,
                AllowDrop = true,
                Opacity = (t.IsSleeping && !active && App.Settings.Data.SleepFadeVisual) ? 0.56 : 1.0,
                ToolTip = (hasContainer ? $"[{containerDef!.Icon} {containerDef.Name} Konteyneri] " : "") +
                          (!string.IsNullOrEmpty(t.GroupName) ? $"[Grup: {t.GroupName}] " : "") +
                          (t.IsSleeping ? $"◌ Uyku Modunda (RAM tasarrufu) — {title}" : title)
            };
            tabBorder.DragOver += (_, de) =>
            {
                if (de.Data.GetDataPresent(DataFormats.StringFormat) &&
                    (de.Data.GetData(DataFormats.StringFormat) as string)?.StartsWith("AETHER_GROUP:") == true)
                {
                    de.Effects = DragDropEffects.Move;
                    tabBorder.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
                    tabBorder.BorderThickness = new Thickness(2, 0, 0, 0);
                }
                else if (HasSupportedDropPayload(de.Data))
                {
                    de.Effects = DragDropEffects.Copy;
                    tabBorder.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
                    tabBorder.BorderThickness = new Thickness(1.5);
                }
                else de.Effects = DragDropEffects.None;
                de.Handled = true;
            };
            tabBorder.DragLeave += (_, _) =>
            {
                tabBorder.BorderBrush = tabBorderBrush;
                tabBorder.BorderThickness = tabBorderThick;
            };
            tabBorder.Drop += (_, de) =>
            {
                tabBorder.BorderBrush = tabBorderBrush;
                tabBorder.BorderThickness = tabBorderThick;
                if (de.Data.GetDataPresent(DataFormats.StringFormat) &&
                    de.Data.GetData(DataFormats.StringFormat) is string payload &&
                    payload.StartsWith("AETHER_GROUP:"))
                {
                    var srcGroup = payload["AETHER_GROUP:".Length..];
                    MoveTabGroupBeforeTabIndex(srcGroup, idx);
                    de.Handled = true;
                    return;
                }
                if (HandleDropPayload(de.Data, targetTabIndex: idx))
                    de.Handled = true;
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (hasContainer && containerCol.HasValue)
            {
                row.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(46, containerCol.Value.R, containerCol.Value.G, containerCol.Value.B)),
                    BorderBrush = new SolidColorBrush(containerCol.Value),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = $"{containerDef!.Icon} {containerDef.Name}",
                        Foreground = new SolidColorBrush(containerCol.Value),
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
            if (t.Favicon != null)
                row.Children.Add(new Image { Source = t.Favicon, Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) });

            // Live Animated 3-Bar Audio Wave Indicator (click to mute/unmute!)
            if (t.IsAudible && !t.IsMuted)
                row.Children.Add(BuildLiveAudioWave(t));

            var fg = groupCol.HasValue
                ? new SolidColorBrush(groupCol.Value)
                : (active ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")));

            row.Children.Add(new TextBlock
            {
                Text = prefix + shortTitle,
                Foreground = fg,
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (t.AutoReloadSeconds > 0)
            {
                row.Children.Add(new TextBlock
                {
                    Text = $" ↻{t.AutoReloadRemaining}s",
                    Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0)
                });
            }

            var closeMode = App.Settings.Data.TabCloseMode;
            bool showClose = !t.IsPinned && (closeMode == "always" || (closeMode == "active_only" && active));
            if (showClose)
            {
                var closeBtn = new Button
                {
                    Content = "×",
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
                    BorderThickness = new Thickness(0),
                    FontSize = 14,
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(3, 0, 3, 0),
                    Cursor = Cursors.Hand
                };
                closeBtn.Click += (_, e) => { e.Handled = true; CloseTab(idx); };
                row.Children.Add(closeBtn);
            }

            tabBorder.Child = row;
            tabBorder.MouseEnter += (_, _) => { if (App.Settings.Data.ShowTabHoverPreview) ShowTabPreview(tabBorder, t); };
            tabBorder.MouseLeave += (_, _) => HideTabPreview();
            tabBorder.MouseLeftButtonDown += (s, e) =>
            {
                HideTabPreview();
                if (e.ClickCount >= 2) { e.Handled = true; return; }
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    if (!_selectedTabs.Add(t)) _selectedTabs.Remove(t);
                    RebuildTabStrips();
                    e.Handled = true;
                    return;
                }
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _activeIndex >= 0)
                {
                    int a = Math.Min(_activeIndex, idx), b = Math.Max(_activeIndex, idx);
                    for (int k = a; k <= b; k++)
                    {
                        if (_tabs[k].WorkspaceId == _activeWorkspaceId)
                            _selectedTabs.Add(_tabs[k]);
                    }
                    RebuildTabStrips();
                    e.Handled = true;
                    return;
                }
                if (_selectedTabs.Count > 0) _selectedTabs.Clear();
                var downPt = Win11Dwm.GetCursorScreenPixels();
                var downOffset = e.GetPosition(tabBorder).X;
                if (idx != _activeIndex) SwitchToTab(idx);
                // Only arm drag + capture mouse if the physical left button is STILL held after SwitchToTab()!
                // Prevents fast clicks + downward wrist movement from ever accidentally tearing off a tab!
                if (Win11Dwm.IsLeftMouseButtonDown())
                {
                    _dragTabIndex = idx;
                    _dragStartScreen = downPt;
                    _dragStartTick = Environment.TickCount64;
                    _dragTabOffsetX = downOffset;
                    _isDraggingTab = false;
                    HorizontalTabsHost.CaptureMouse();
                }
                else
                {
                    _dragTabIndex = -1;
                    _isDraggingTab = false;
                }
                e.Handled = true;
            };
            tabBorder.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { CloseTab(idx); e.Handled = true; } };
            // Lazy ContextMenu: only allocate 18+ MenuItems when user actually right-clicks (cuts RebuildTabStrips GC by ~80%!)
            tabBorder.ContextMenu = new ContextMenu();
            tabBorder.ContextMenuOpening += (s, _) =>
            {
                if (s is Border b && idx >= 0 && idx < _tabs.Count)
                    b.ContextMenu = BuildTabContextMenu(idx);
            };
            HorizontalTabsHost.Children.Add(tabBorder);

            // Vertical Tab Item (stores real _tabs index in Tag so Workspaces never mismatch!)
            var vRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (hasContainer && containerCol.HasValue)
            {
                vRow.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(46, containerCol.Value.R, containerCol.Value.G, containerCol.Value.B)),
                    BorderBrush = new SolidColorBrush(containerCol.Value),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(3, 0, 3, 0),
                    Margin = new Thickness(0, 0, 5, 0),
                    Child = new TextBlock { Text = containerDef!.Icon, FontSize = 10, Foreground = new SolidColorBrush(containerCol.Value) }
                });
            }
            if (t.Favicon != null)
                vRow.Children.Add(new Image { Source = t.Favicon, Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) });
            vRow.Children.Add(new TextBlock { Text = prefix + title, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, Width = groupCol.HasValue ? 148 : 162 });
            var vItem = new ListBoxItem
            {
                Content = vRow,
                Tag = idx,
                Padding = new Thickness(groupCol.HasValue ? 14 : 6, 6, 6, 6),
                BorderBrush = groupCol.HasValue ? new SolidColorBrush(groupCol.Value) : (containerCol.HasValue ? new SolidColorBrush(containerCol.Value) : Brushes.Transparent),
                BorderThickness = (groupCol.HasValue || containerCol.HasValue) ? new Thickness(2.5, 0, 0, 0) : new Thickness(0),
                ContextMenu = new ContextMenu()
            };
            vItem.ContextMenuOpening += (s, _) =>
            {
                if (s is ListBoxItem li && idx >= 0 && idx < _tabs.Count)
                    li.ContextMenu = BuildTabContextMenu(idx);
            };
            vItem.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { CloseTab(idx); e.Handled = true; } };
            VerticalTabsList.Items.Add(vItem);
            if (active) VerticalTabsList.SelectedItem = vItem;
        }

        VerticalTabsList.SelectionChanged += VerticalTabsList_SelectionChanged;
    }

    private ContextMenu BuildTabContextMenu(int idx)
    {
        var tab = _tabs[idx];
        var m = new ContextMenu();

        static TextBlock TabGlyph(string g, string hex = "#9AA6B8") => new()
        {
            Text = g switch
            {
                "+" => "\uE710", "↻" => "\uE72C", "⧉" => "\uE8C8", "◈" => "\uE718",
                "♪" => "\uE767", "×" => "\uE711", "◌" => "\uE74F", "◫" => "\uE745",
                "↗" => "\uE8A7", "❖" => "\uE8F1", "⌘" => "\uE713", "↺" => "\uE7A7",
                "☾" => "\uE708", _ => g
            },
            FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 12,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (_selectedTabs.Count > 1)
        {
            var selSnap = _selectedTabs.ToList();
            var mSelSleep = new MenuItem { Header = $"Seçili {selSnap.Count} Sekmeyi Uyut", Icon = TabGlyph("☾") };
            mSelSleep.Click += (_, _) => { foreach (var st in selSnap) if (st != ActiveTab && !st.IsPinned) st.SleepTab(); _selectedTabs.Clear(); RebuildTabStrips(); };
            var mSelClose = new MenuItem { Header = $"Seçili {selSnap.Count} Sekmeyi Kapat", Icon = TabGlyph("×") };
            mSelClose.Click += (_, _) => { foreach (var st in selSnap) { int ti = _tabs.IndexOf(st); if (ti >= 0 && !st.IsPinned) CloseTab(ti); } _selectedTabs.Clear(); };
            var mSelClear = new MenuItem { Header = "Seçimi Temizle", Icon = TabGlyph("◌") };
            mSelClear.Click += (_, _) => { _selectedTabs.Clear(); RebuildTabStrips(); };
            m.Items.Add(mSelSleep); m.Items.Add(mSelClose); m.Items.Add(mSelClear);
            m.Items.Add(new Separator());
        }

        // Brave-familiar top section: New Tab -> Reload -> Duplicate -> Pin -> Mute
        var mNewTab = new MenuItem { Header = "Yeni sekme", Icon = TabGlyph("+"), InputGestureText = "Ctrl+T" };
        mNewTab.Click += (_, _) => AddNewTab("", true);
        m.Items.Add(mNewTab);

        var mReloadTab = new MenuItem { Header = "Yenile", Icon = TabGlyph("↻"), InputGestureText = "Ctrl+R" };
        mReloadTab.Click += (_, _) => tab.Reload();
        m.Items.Add(mReloadTab);

        var mDup = new MenuItem { Header = LocalizationService.T("menu.duplicate_tab"), Icon = TabGlyph("⧉") };
        mDup.Click += (_, _) => DuplicateTab(tab);
        m.Items.Add(mDup);

        var mPin = new MenuItem { Header = tab.IsPinned ? LocalizationService.T("menu.unpin_tab") : LocalizationService.T("menu.pin_tab"), Icon = TabGlyph("◈") };
        mPin.Click += (_, _) =>
        {
            var prevAct = ActiveTab;
            tab.IsPinned = !tab.IsPinned;
            int curI = _tabs.IndexOf(tab);
            if (curI >= 0)
            {
                _tabs.RemoveAt(curI);
                int pos = _tabs.Count(x => x.IsPinned);
                _tabs.Insert(Math.Clamp(pos, 0, _tabs.Count), tab);
            }
            if (prevAct != null) _activeIndex = Math.Max(0, _tabs.IndexOf(prevAct));
            NormalizeContiguousTabGroups();
            RebuildTabStrips();
            ScheduleSessionSave();
        };
        m.Items.Add(mPin);

        var mMute = new MenuItem { Header = tab.IsMuted ? LocalizationService.T("menu.unmute_tab") : LocalizationService.T("menu.mute_tab"), Icon = TabGlyph(tab.IsMuted ? "♪" : "×") };
        mMute.Click += (_, _) => { tab.SetVolume(tab.VolumePercent, !tab.IsMuted); RebuildTabStrips(); UpdateVolumeButton(); };
        m.Items.Add(mMute);

        var mMuteOthers = new MenuItem { Header = LocalizationService.T("menu.mute_others"), Icon = TabGlyph("◌") };
        mMuteOthers.Click += (_, _) =>
        {
            foreach (var other in _tabs)
                if (other != tab) other.SetVolume(other.VolumePercent, true);
            RebuildTabStrips();
            UpdateVolumeButton();
        };
        m.Items.Add(mMuteOthers);

        var mVol = new MenuItem { Header = $"{LocalizationService.T("menu.tab_volume")} ({tab.VolumePercent}%)", Icon = TabGlyph("♪") };
        foreach (var pct in new[] { 25, 50, 100, 150, 200 })
        {
            var vp = pct;
            var mi = new MenuItem { Header = $"{vp}%{(tab.VolumePercent == vp ? " ✓" : "")}" };
            mi.Click += (_, _) => { tab.SetVolume(vp, false); _ = tab.SafeCore?.ExecuteScriptAsync(PowerSuiteService.BuildTabVolumeJs(vp)); UpdateVolumeButton(); };
            mVol.Items.Add(mi);
        }
        m.Items.Add(mVol);

        m.Items.Add(new Separator());

        var mSplit = new MenuItem { Header = LocalizationService.T("menu.split_view"), Icon = TabGlyph("◫") };
        mSplit.Click += (_, _) => OpenInSplitView(tab.CurrentUrl);
        m.Items.Add(mSplit);

        var mNewWin = new MenuItem { Header = LocalizationService.T("menu.new_window"), Icon = TabGlyph("↗"), IsEnabled = _tabs.Count > 1 };
        mNewWin.Click += (_, _) => DetachTabToNewWindow(idx);
        m.Items.Add(mNewWin);

        var mGrp = new MenuItem { Header = LocalizationService.T("menu.tab_group"), Icon = TabGlyph("❖") };
        // List existing custom groups in current workspace first so user can quickly join them
        var existingGroups = _tabs
            .Where(x => x.WorkspaceId == _activeWorkspaceId && !string.IsNullOrWhiteSpace(x.GroupName))
            .GroupBy(x => x.GroupName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Color: g.First().GroupColor))
            .ToList();
        if (existingGroups.Count > 0)
        {
            foreach (var eg in existingGroups)
            {
                var n = eg.Name; var c = string.IsNullOrWhiteSpace(eg.Color) ? "#8F95F7" : eg.Color;
                bool isCurrent = tab.GroupName.Equals(n, StringComparison.OrdinalIgnoreCase);
                var gItem = new MenuItem { Header = (isCurrent ? "✓ " : "● ") + n };
                gItem.Click += (_, _) => AssignTabToGroup(tab, n, c);
                mGrp.Items.Add(gItem);
            }
            mGrp.Items.Add(new Separator());
        }
        foreach (var (name, color) in new[]
        {
            ("Çalışma", "#C084FC"), ("Medya", "#38BDF8"), ("Okuma", "#34D399"),
            ("Alışveriş", "#FB923C"), ("Önemli", "#F87171")
        })
        {
            if (existingGroups.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            var gItem = new MenuItem { Header = name };
            var n = name; var c = color;
            gItem.Click += (_, _) => AssignTabToGroup(tab, n, c);
            mGrp.Items.Add(gItem);
        }
        if (!string.IsNullOrWhiteSpace(tab.GroupName))
        {
            var mLeave = new MenuItem { Header = "✕ Gruptan Çıkar" };
            mLeave.Click += (_, _) => AssignTabToGroup(tab, "", "");
            mGrp.Items.Add(mLeave);
        }
        mGrp.Items.Add(new Separator());
        var mCustomGrp = new MenuItem { Header = "Özel Grup Adı ve Renk..." };
        mCustomGrp.Click += (_, _) => OpenCustomGroupDialog(tab.GroupName, tab.GroupColor, singleTab: tab);
        mGrp.Items.Add(mCustomGrp);
        var mAutoGrp = new MenuItem { Header = "Aynı Sitedeki Sekmeleri Grupla" };
        mAutoGrp.Click += (_, _) => AutoGroupTabsByDomain();
        mGrp.Items.Add(mAutoGrp);
        m.Items.Add(mGrp);

        var mMoveWs = new MenuItem { Header = LocalizationService.T("menu.move_workspace") };
        foreach (var ws in App.Settings.Data.Workspaces)
        {
            var w = ws;
            bool isCurrentWs = tab.WorkspaceId == w.Id;
            int cnt = _tabs.Count(t => t.WorkspaceId == w.Id);
            var wi = new MenuItem
            {
                Header = $"{(isCurrentWs ? "✓ " : "")}{w.Icon} {w.Name} ({cnt})",
                IsEnabled = !isCurrentWs
            };
            wi.Click += (_, _) => MoveTabToWorkspace(tab, w.Id);
            mMoveWs.Items.Add(wi);
        }
        m.Items.Add(mMoveWs);

        var mMoveContainer = new MenuItem { Header = LocalizationService.T("menu.move_container") };
        foreach (var cDef in App.Settings.Data.Containers)
        {
            var cn = cDef.Name;
            bool isSame = tab.ContainerName.Equals(cn, StringComparison.OrdinalIgnoreCase);
            var ci = new MenuItem { Header = $"{(isSame ? "✓ " : "")}{cDef.Icon} {cn}", IsEnabled = !isSame };
            ci.Click += (_, _) => MoveTabToContainer(tab, cn);
            mMoveContainer.Items.Add(ci);
        }
        if (!string.IsNullOrWhiteSpace(tab.ContainerName))
        {
            mMoveContainer.Items.Add(new Separator());
            var cDefault = new MenuItem { Header = LocalizationService.T("menu.move_default_profile") };
            cDefault.Click += (_, _) => MoveTabToContainer(tab, "");
            mMoveContainer.Items.Add(cDefault);
        }
        mMoveContainer.Items.Add(new Separator());
        var cManage = new MenuItem { Header = LocalizationService.T("menu.manage_containers") };
        cManage.Click += (_, _) => OpenContainersManagerDialog();
        mMoveContainer.Items.Add(cManage);
        m.Items.Add(mMoveContainer);

        var mReload = new MenuItem { Header = tab.AutoReloadSeconds > 0 ? $"{LocalizationService.T("menu.auto_reload")} ({tab.AutoReloadRemaining}s)" : LocalizationService.T("menu.auto_reload") };
        foreach (var (rLbl, rSec) in new[] { ("Kapalı", 0), ("Her 15 saniye", 15), ("Her 30 saniye", 30), ("Her 1 dakika", 60), ("Her 5 dakika", 300), ("Her 10 dakika", 600) })
        {
            var ri = new MenuItem { Header = tab.AutoReloadSeconds == rSec && rSec > 0 ? $"✓ {rLbl}" : rLbl };
            int sec = rSec;
            ri.Click += (_, _) => { tab.SetAutoReload(sec); RebuildTabStrips(); };
            mReload.Items.Add(ri);
        }
        m.Items.Add(mReload);

        var mSnooze = new MenuItem { Header = LocalizationService.T("menu.snooze_tab") };
        foreach (var (lbl, mins) in new[] { ("1 Saat Sonra", 60), ("2 Saat Sonra", 120), ("Yarın 09:00", -1) })
        {
            var sm = new MenuItem { Header = lbl };
            int mVal = mins;
            sm.Click += (_, _) => SnoozeTab(idx, mVal);
            mSnooze.Items.Add(sm);
        }
        m.Items.Add(mSnooze);

        var mSleep = new MenuItem { Header = tab.IsSleeping ? LocalizationService.T("menu.wake_tab") : LocalizationService.T("menu.sleep_tab"), IsEnabled = idx != _activeIndex };
        mSleep.Click += (_, _) => { if (tab.IsSleeping) tab.WakeTab(); else tab.SleepTab(); RebuildTabStrips(); };
        m.Items.Add(mSleep);

        if (Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var tabUri) && tabUri.Scheme.StartsWith("http"))
        {
            var host = tabUri.Host;
            bool isProtected = App.Settings.Data.NeverSleepDomains.Any(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
            var mNoSleep = new MenuItem { Header = isProtected ? $"Uyku Korumasını Kaldır ({host})" : $"Bu Siteyi Uyutma ({host})" };
            mNoSleep.Click += (_, _) =>
            {
                var list = App.Settings.Data.NeverSleepDomains;
                if (isProtected) list.RemoveAll(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
                else list.Add(host);
                App.Settings.Save();
                App.ActivityLog.Log("PERF", "INFO", isProtected ? $"Uyku korumasından çıkarıldı: {host}" : $"Asla uyutulmayacaklara eklendi: {host}");
            };
            m.Items.Add(mNoSleep);
        }

        m.Items.Add(new Separator());

        var mTools = new MenuItem { Header = LocalizationService.T("menu.site_tools"), Icon = TabGlyph("⌘") };
        var mBoost = new MenuItem { Header = LocalizationService.T("menu.site_boost") };
        mBoost.Click += (_, _) => OpenSiteBoostCss(tab);
        mTools.Items.Add(mBoost);

        var mPwa = new MenuItem { Header = LocalizationService.T("menu.install_pwa") };
        mPwa.Click += (_, _) => InstallActiveSiteAsApp(tab);
        mTools.Items.Add(mPwa);

        mTools.Items.Add(new Separator());

        var mSiteProf = new MenuItem { Header = "Site Profili (Zoom, Ses, İzinler)" };
        mSiteProf.Click += (_, _) => { SwitchToTab(idx); OpenSiteProfileForActiveTab(); };
        mTools.Items.Add(mSiteProf);

        var mDark = new MenuItem { Header = "Karanlık Modu Zorla" };
        mDark.Click += (_, _) => { SwitchToTab(idx); ToggleForceDarkForActiveSite(); };
        mTools.Items.Add(mDark);

        var mCleanCopy = new MenuItem { Header = "Temiz Bağlantıyı Kopyala" };
        mCleanCopy.Click += (_, _) => Clipboard.SetText(PrivacyAndPowerService.StripTrackingParameters(tab.CurrentUrl));
        mTools.Items.Add(mCleanCopy);

        var mFrame = new MenuItem { Header = "Videodan Kare Yakala (PNG)" };
        mFrame.Click += async (_, _) => { SwitchToTab(idx); await CaptureActiveVideoFrameAsync(); };
        mTools.Items.Add(mFrame);

        var mOffline = new MenuItem { Header = "Çevrimdışı Kaydet (.mhtml)" };
        mOffline.Click += async (_, _) => { SwitchToTab(idx); await SaveActivePageOfflineAsync(); };
        mTools.Items.Add(mOffline);

        mTools.Items.Add(new Separator());

        var mQr = new MenuItem { Header = "QR Kod ile Paylaş" };
        mQr.Click += (_, _) => { if (tab.CurrentUrl.StartsWith("http")) new QrShareWindow(tab.CurrentUrl) { Owner = this }.ShowDialog(); };
        mTools.Items.Add(mQr);

        var mLan = new MenuItem { Header = "Yerel Ağ (LAN) Paylaşımı" };
        mLan.Click += (_, _) => OpenLanShareWindow();
        mTools.Items.Add(mLan);

        var mPdf = new MenuItem { Header = "PDF Not Alma Stüdyosu" };
        mPdf.Click += (_, _) => OpenPdfAnnotator(tab.CurrentUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? tab.CurrentUrl : null);
        mTools.Items.Add(mPdf);

        var mTaskMgr = new MenuItem { Header = "Görev Yöneticisi (Shift+Esc)" };
        mTaskMgr.Click += (_, _) => OpenTaskManager();
        mTools.Items.Add(mTaskMgr);

        var mDiagLogs = new MenuItem { Header = "Sistem & Tanı Günlüğü Merkezi (Ctrl+Alt+L)" };
        mDiagLogs.Click += (_, _) => OpenDiagnosticsLogWindow();
        mTools.Items.Add(mDiagLogs);

        mTools.Items.Add(new Separator());
        var mBurn = new MenuItem { Header = "Bu Sitenin Verilerini Temizle" };
        mBurn.Click += async (_, _) => await tab.BurnCurrentSiteDataAsync();
        mTools.Items.Add(mBurn);
        m.Items.Add(mTools);

        m.Items.Add(new Separator());
        bool hasRightInWs = false;
        for (int k = idx + 1; k < _tabs.Count; k++)
            if (_tabs[k].WorkspaceId == tab.WorkspaceId && !_tabs[k].IsPinned) { hasRightInWs = true; break; }
        var mCloseRight = new MenuItem { Header = LocalizationService.T("menu.close_right"), IsEnabled = hasRightInWs };
        mCloseRight.Click += (_, _) =>
        {
            var wsId = tab.WorkspaceId;
            for (int k = _tabs.Count - 1; k > idx; k--)
                if (_tabs[k].WorkspaceId == wsId && !_tabs[k].IsPinned) CloseTab(k);
        };
        m.Items.Add(mCloseRight);

        bool hasOthersInWs = _tabs.Any(x => x != tab && x.WorkspaceId == tab.WorkspaceId && !x.IsPinned);
        var mCloseOthers = new MenuItem { Header = LocalizationService.T("menu.close_others"), IsEnabled = hasOthersInWs };
        mCloseOthers.Click += (_, _) =>
        {
            var keep = tab;
            var wsId = tab.WorkspaceId;
            for (int k = _tabs.Count - 1; k >= 0; k--)
                if (_tabs[k] != keep && _tabs[k].WorkspaceId == wsId && !_tabs[k].IsPinned) CloseTab(k);
        };
        m.Items.Add(mCloseOthers);

        var mClose = new MenuItem { Header = LocalizationService.T("menu.close_tab"), Icon = TabGlyph("×"), InputGestureText = "Ctrl+W", IsEnabled = !tab.IsPinned };
        mClose.Click += (_, _) => CloseTab(idx);
        m.Items.Add(mClose);

        var mReopen = new MenuItem { Header = "Kapatılan sekmeyi yeniden aç", Icon = TabGlyph("↺"), InputGestureText = "Ctrl+Shift+T", IsEnabled = _closedTabs.Count > 0 };
        mReopen.Click += (_, _) => ReopenLastClosedTab();
        m.Items.Add(mReopen);

        return m;
    }

    private bool IsTabProtectedFromSleep(BrowserTab tab, bool respectWorkspaceRule)
    {
        var d = App.Settings.Data;
        if (tab == ActiveTab) return true;
        if (d.SleepProtectPinnedTabs && tab.IsPinned) return true;
        if (d.SleepProtectAudioTabs && tab.IsAudible) return true;
        if (respectWorkspaceRule && d.SleepProtectActiveWorkspace && tab.WorkspaceId == _activeWorkspaceId) return true;
        if (Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http"))
        {
            var host = u.Host;
            if (d.NeverSleepDomains.Any(dom => host.Equals(dom, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + dom, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    private void SleepIdleTabs()
    {
        var d = App.Settings.Data;
        var now = DateTime.UtcNow;
        int slept = 0;

        // 1. Time-based idle sleep (respects AutoSleepMinutes)
        if (d.AutoSleepMinutes > 0)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                var t = _tabs[i];
                if (t.IsSleeping || IsTabProtectedFromSleep(t, respectWorkspaceRule: true)) continue;
                var last = t.LastActiveUtc == DateTime.MinValue ? now.AddMinutes(-d.AutoSleepMinutes - 1) : t.LastActiveUtc;
                if ((now - last).TotalMinutes >= d.AutoSleepMinutes)
                {
                    t.SleepTab();
                    slept++;
                }
            }
        }

        // 2. Max-awake-tabs cap (sleeps oldest idle tabs when live count exceeds SleepMaxAwakeTabs)
        if (d.SleepMaxAwakeTabs > 0)
        {
            var awake = _tabs.Where(t => !t.IsSleeping).ToList();
            if (awake.Count > d.SleepMaxAwakeTabs)
            {
                int excess = awake.Count - d.SleepMaxAwakeTabs;
                var candidates = awake
                    .Where(t => !IsTabProtectedFromSleep(t, respectWorkspaceRule: true))
                    .OrderBy(t => t.LastActiveUtc)
                    .Take(excess)
                    .ToList();
                foreach (var c in candidates)
                {
                    c.SleepTab();
                    slept++;
                }
            }
        }

        if (slept > 0)
        {
            App.ActivityLog.Log("PERF", "INFO", $"◌ Akıllı RAM Uykusu: {slept} boşta sekme uyutuldu.");
            RebuildTabStrips();
        }
    }

    // ------------------------------------------------------------------
    // Tab Events & Omnibox
    // ------------------------------------------------------------------
    private void OnTabTitleChanged(BrowserTab tab, string title)
    {
        if (!IsPrivate)
        {
            var curUrl = tab.CurrentUrl;
            _ = Task.Run(() => { try { App.History.UpdateTitle(curUrl, title); } catch { } });
        }
        RebuildTabStrips();
    }

    private void OnTabUrlChanged(BrowserTab tab, string url)
    {
        if (!IsPrivate)
        {
            var curTitle = tab.CurrentTitle;
            _ = Task.Run(() => { try { App.History.RecordVisit(url, curTitle); } catch { } });
        }
        var ico = App.Favicons.GetIcon(url);
        if (ico != null) tab.Favicon = ico;

        if (tab == ActiveTab)
        {
            UpdateOmniboxForTab(tab);
            UpdateStoreInstallButton(url);
            UpdateStarButton();
        ApplyInstalledComponentVisibility();
            UpdateShieldsButton();
            CheckFocusBlockerForTab(tab);
            UpdateIdmVideoBadge();
            if (GetInternalPageKind(url) != "newtab") UnfocusUrlBar();
        }
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void UpdateReloadButtonGlyph(bool loading)
    {
        var style = App.Settings.Data.IconStyle;
        if (style == "fluent")
        {
            ReloadBtn.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
            ReloadBtn.Content = loading ? "\uE711" : "\uE72C";
        }
        else if (style == "minimal")
        {
            ReloadBtn.Content = loading ? "✕" : "↻";
        }
        else
        {
            ReloadBtn.Content = loading ? "✕" : "⟳";
        }
        ReloadBtn.ToolTip = loading ? "Yüklemeyi Durdur (Esc)" : "Yenile (F5 • Orta tık: Sekmeyi çoğalt)";
    }

    private void OnTabLoadingChanged(BrowserTab tab, bool loading)
    {
        if (tab != ActiveTab) return;
        _isLoading = loading;
        UpdateReloadButtonGlyph(loading);
    }

    private void OnTabLinkHovered(BrowserTab tab, string url)
    {
        if (tab != ActiveTab) return;
        if (string.IsNullOrEmpty(url) || _isBrowserLocked || !IsActive || !App.Settings.Data.ShowStatusPill)
        {
            HoverUrlPopup.IsOpen = false;
        }
        else
        {
            HoverUrlText.Text = url;
            HoverUrlPopup.HorizontalOffset = 0;
            HoverUrlPopup.VerticalOffset = Math.Max(0, ViewportHost.ActualHeight - 25);
            HoverUrlPopup.IsOpen = true;
        }
    }

    private void OnTabGesture(BrowserTab tab, string action)
    {
        if (tab != ActiveTab) return;
        var d = App.Settings.Data;
        string mapped = action switch
        {
            "nav_back" => d.GestureLeft,
            "nav_forward" => d.GestureRight,
            "new_tab" => d.GestureDown,
            "scroll_top" => d.GestureUp,
            _ => action
        };
        if (mapped == "nav_back") tab.GoBack();
        else if (mapped == "nav_forward") tab.GoForward();
        else if (mapped == "new_tab") AddNewTab(App.Settings.WriteSpeedDialHtml(), true);
        else if (mapped == "close_tab") CloseTab(_activeIndex);
        else if (mapped == "reload") tab.Reload();
        else if (mapped == "split_view") ToggleSplitView_Click(this, new RoutedEventArgs());
        else if (mapped == "scroll_top") _ = tab.SafeCore?.ExecuteScriptAsync("window.scrollTo({top:0,behavior:'smooth'})");
    }

    private void OnTabMediaDetected(BrowserTab tab, CapturedMediaItem item)
    {
        if (tab == ActiveTab)
        {
            RefreshCapturedMediaList();
            UpdateIdmVideoBadge();
        }
    }

    private void OnFaviconLoaded(string domain, BitmapImage img)
    {
        bool changed = false;
        foreach (var t in _tabs)
        {
            if (FaviconService.DomainForUrl(t.CurrentUrl) == domain) { t.Favicon = img; changed = true; }
        }
        if (changed) RebuildTabStrips();
        RebuildBookmarksBar();
        if (WebPanelPane.Visibility == Visibility.Visible) RebuildWebPanelSwitcher();
    }

    private BrowserTab? _lastOmniboxTab;

    private static string GetInternalPageKind(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "newtab";
        var clean = url;
        int q = clean.IndexOf('?');
        if (q >= 0) clean = clean[..q];
        int h = clean.IndexOf('#');
        if (h >= 0) clean = clean[..h];
        int slash = clean.LastIndexOfAny(['/', '\\']);
        var file = slash >= 0 ? clean[(slash + 1)..] : clean;
        if (file.Equals("newtab.html", StringComparison.OrdinalIgnoreCase)) return "newtab";
        if (file.Equals("settings.html", StringComparison.OrdinalIgnoreCase)) return "settings";
        if (file.Equals("whatsnew.html", StringComparison.OrdinalIgnoreCase) ||
            (file.StartsWith("whatsnew_", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
            return "whatsnew";
        return "";
    }

    private static string? ExtractWhatsNewVersionFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var clean = url;
        int q = clean.IndexOf('?');
        if (q >= 0) clean = clean[..q];
        int h = clean.IndexOf('#');
        if (h >= 0) clean = clean[..h];
        int slash = clean.LastIndexOfAny(['/', '\\']);
        var file = slash >= 0 ? clean[(slash + 1)..] : clean;
        if (file.StartsWith("whatsnew_", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            var raw = file["whatsnew_".Length..^".html".Length];
            return raw.Replace('_', '.');
        }
        return null;
    }

    private string FormatDisplayUrlForTab(BrowserTab tab)
    {
        var url = tab.CurrentUrl ?? "";
        var kind = GetInternalPageKind(url);
        if (kind == "newtab") return "";
        if (kind == "settings") return "aether://settings";
        if (kind == "whatsnew") return "aether://whatsnew";
        return url;
    }

    private void UpdateOmniboxForTab(BrowserTab tab)
    {
        bool switchedTab = !ReferenceEquals(_lastOmniboxTab, tab);
        _lastOmniboxTab = tab;

        var kind = GetInternalPageKind(tab.CurrentUrl);
        bool isNewTab = kind == "newtab";
        bool isSettings = kind == "settings";
        bool isWhatsNew = kind == "whatsnew";

        // Brave/Chrome standard: never overwrite what the user is actively typing on the SAME tab!
        if (switchedTab || !UrlBox.IsKeyboardFocusWithin)
        {
            _suppressUrlTextChanged = true;
            UrlBox.Text = FormatDisplayUrlForTab(tab);
            _suppressUrlTextChanged = false;
        }

        if (App.Settings.Data.IconStyle == "fluent")
        {
            SecurityIcon.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
            SecurityIcon.Text = isNewTab ? "\uE721" : (isSettings ? "\uE713" : (isWhatsNew ? "\uE734" : (tab.CurrentUrl.StartsWith("https://") ? "\uE72E" : "\uE7BA")));
        }
        else
        {
            SecurityIcon.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(App.Settings.Data.FontFamily) ? "Segoe UI" : App.Settings.Data.FontFamily);
            SecurityIcon.Text = isNewTab ? "⌕" : (isSettings ? "⌘" : (isWhatsNew ? "★" : (tab.CurrentUrl.StartsWith("https://") ? "●" : "!")));
        }

        if (!string.IsNullOrWhiteSpace(tab.ContainerName))
        {
            var cDef = App.Settings.GetContainerDef(tab.ContainerName);
            Color cc;
            try { cc = (Color)ColorConverter.ConvertFromString(cDef.Color); }
            catch { cc = Color.FromRgb(56, 189, 248); }
            ContainerPillBtn.Content = $"{cDef.Icon} {cDef.Name}";
            ContainerPillBtn.Foreground = new SolidColorBrush(cc);
            ContainerPillBtn.BorderBrush = new SolidColorBrush(cc);
            ContainerPillBtn.Background = new SolidColorBrush(Color.FromArgb(44, cc.R, cc.G, cc.B));
            ContainerPillBtn.Visibility = Visibility.Visible;
        }
        else
        {
            ContainerPillBtn.Visibility = Visibility.Collapsed;
        }

        if (switchedTab)
        {
            if (isNewTab)
            {
                _newTabFocusGuardUntilTick = Environment.TickCount64 + 650;
                Dispatcher.BeginInvoke(() =>
                {
                    if (ActiveTab == tab && GetInternalPageKind(tab.CurrentUrl) == "newtab")
                        FocusAddressBar();
                }, DispatcherPriority.Input);
                _ = Task.Delay(140).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (IsActive && ActiveTab == tab && GetInternalPageKind(tab.CurrentUrl) == "newtab" && !UrlBox.IsKeyboardFocusWithin)
                        FocusAddressBar();
                }, DispatcherPriority.Input));
            }
            else
            {
                _newTabFocusGuardUntilTick = 0;
                UnfocusUrlBar();
            }
        }
    }

    private void ContainerPillBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null || string.IsNullOrWhiteSpace(tab.ContainerName)) return;
        var cDef = App.Settings.GetContainerDef(tab.ContainerName);
        var menu = new ContextMenu();

        var mNewIn = new MenuItem { Header = $"'{cDef.Name}' Konteynerinde Yeni Sekme Aç" };
        mNewIn.Click += (_, _) => AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true, containerName: cDef.Name);
        menu.Items.Add(mNewIn);

        var mClear = new MenuItem { Header = $"'{cDef.Name}' Çerez ve Oturumunu Temizle" };
        mClear.Click += async (_, _) =>
        {
            bool ok = await tab.ClearContainerBrowsingDataAsync();
            if (ok)
            {
                tab.Reload();
                ShowQuickToast($"'{cDef.Name}' konteyner verileri temizlendi.");
            }
        };
        menu.Items.Add(mClear);

        var mTheme = new MenuItem { Header = string.IsNullOrWhiteSpace(cDef.Theme) ? "Konteyner Teması (Varsayılan)" : $"Konteyner Teması ({cDef.Theme})" };
        var mDefaultTheme = new MenuItem { Header = string.IsNullOrWhiteSpace(cDef.Theme) ? "✓ Tarayıcı Varsayılanı" : "Tarayıcı Varsayılanı" };
        mDefaultTheme.Click += (_, _) =>
        {
            var def = App.Settings.Data.Containers.FirstOrDefault(x => x.Name.Equals(cDef.Name, StringComparison.OrdinalIgnoreCase));
            if (def != null) { def.Theme = ""; App.Settings.Save(); }
            foreach (var w in App.OpenWindows) { w.ApplyEffectiveThemeForActiveTab(force: true); w.RebuildTabStrips(); }
        };
        mTheme.Items.Add(mDefaultTheme);
        mTheme.Items.Add(new Separator());
        var allThemeNames = SettingsService.Themes.Keys
            .Concat(App.Settings.Data.CustomThemes.Select(ct => ct.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var themeKey in allThemeNames)
        {
            var tk = themeKey;
            bool sel = cDef.Theme.Equals(tk, StringComparison.OrdinalIgnoreCase);
            var ti = new MenuItem { Header = sel ? $"✓ {tk}" : tk };
            ti.Click += (_, _) =>
            {
                var def = App.Settings.Data.Containers.FirstOrDefault(x => x.Name.Equals(cDef.Name, StringComparison.OrdinalIgnoreCase));
                if (def != null) { def.Theme = tk; App.Settings.Save(); }
                foreach (var w in App.OpenWindows) { w.ApplyEffectiveThemeForActiveTab(force: true); w.RebuildTabStrips(); }
                ShowQuickToast($"◈ '{cDef.Name}' konteyner teması: {tk}");
            };
            mTheme.Items.Add(ti);
        }
        menu.Items.Add(mTheme);

        menu.Items.Add(new Separator());
        var mManage = new MenuItem { Header = "Konteynerleri Yönet..." };
        mManage.Click += (_, _) => OpenContainersManagerDialog();
        menu.Items.Add(mManage);

        menu.PlacementTarget = ContainerPillBtn;
        menu.IsOpen = true;
    }

    private void UnfocusUrlBar(bool restorePageFocus = false)
    {
        _suggestCts?.Cancel();
        OmniboxPopup.IsOpen = false;
        _inlineAutocompletedUrl = null;
        UrlBox.Select(0, 0);
        if (UrlBox.IsKeyboardFocusWithin || UrlBox.IsFocused)
        {
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, ViewportHost);
        }
        OmniboxBorder.Opacity = 0.84;
        OmniboxBorder.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
        OmniboxBorder.BorderThickness = new Thickness(1);
        OmniboxBorder.Effect = null;
        UrlBox.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
        if (restorePageFocus && ActiveTab != null && !ActiveTab.IsSleeping)
            Dispatcher.BeginInvoke(() => { try { ActiveTab?.WebView?.Focus(); } catch { } }, DispatcherPriority.Input);
    }

    private void RevertUrlBoxToActiveTab()
    {
        if (ActiveTab == null) return;
        _suppressUrlTextChanged = true;
        UrlBox.Text = FormatDisplayUrlForTab(ActiveTab);
        _suppressUrlTextChanged = false;
        _inlineAutocompletedUrl = null;
    }

    private void UrlBox_GotFocus(object sender, RoutedEventArgs e)
    {
        OmniboxBorder.Opacity = 1.0;
        OmniboxBorder.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
        OmniboxBorder.BorderThickness = new Thickness(1.3);
        var glowCol = (Application.Current.TryFindResource("Accent1Brush") as SolidColorBrush)?.Color ?? Color.FromRgb(139, 92, 246);
        OmniboxBorder.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = glowCol,
            BlurRadius = 14,
            ShadowDepth = 0,
            Opacity = 0.45
        };
        UrlBox.Foreground = Brushes.White;
    }

    private void SleepTabsBtn_Click(object sender, RoutedEventArgs e)
    {
        SleepAllBackgroundTabs();
        ShowQuickToast("☾ Arka plan sekmeleri uyutuldu (RAM tasarrufu)");
    }

    private void UrlBox_LostFocus(object sender, RoutedEventArgs e)
    {
        // Keep popup open briefly only if the user is clicking an item inside OmniboxSuggestList
        if (OmniboxPopup.IsMouseOver || OmniboxSuggestList.IsMouseOver || OmniboxSuggestList.IsKeyboardFocusWithin)
        {
            _ = Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(180);
                if (!UrlBox.IsKeyboardFocusWithin && !OmniboxSuggestList.IsMouseOver)
                {
                    OmniboxBorder.Opacity = 0.84;
                    OmniboxBorder.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
                    OmniboxBorder.BorderThickness = new Thickness(1);
                    OmniboxBorder.Effect = null;
                    UrlBox.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
                    _inlineAutocompletedUrl = null;
                    if (OmniboxPopup.IsOpen)
                    {
                        OmniboxPopup.IsOpen = false;
                        RevertUrlBoxToActiveTab();
                    }
                }
            });
            return;
        }
        _suggestCts?.Cancel();
        OmniboxBorder.Opacity = 0.84;
        OmniboxBorder.BorderBrush = (Brush)Application.Current.Resources["LineBrush"];
        OmniboxBorder.BorderThickness = new Thickness(1);
        OmniboxBorder.Effect = null;
        UrlBox.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
        OmniboxPopup.IsOpen = false;
        _inlineAutocompletedUrl = null;
        // Brave/Chrome standard: if user clicked away without navigating, revert text back to the current tab's URL
        RevertUrlBoxToActiveTab();
    }

    private void UrlBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!UrlBox.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            UrlBox.Focus();
            UrlBox.SelectAll();
            _selectAllOnMouseUp = true;
            if (string.IsNullOrWhiteSpace(UrlBox.Text))
                PopulateEmptyOmniboxSuggestions();
        }
        else if (_selectAllOnMouseUp)
        {
            _selectAllOnMouseUp = false;
        }
    }

    private CancellationTokenSource? _suggestCts;
    private bool _suppressUrlTextChanged;
    private bool _suppressNextInlineAutocomplete;
    private bool _userNavigatedOmniboxList;
    private string _lastTypedOmniboxQuery = "";
    private string? _inlineAutocompletedUrl;

    private static bool IsLikelyUrl(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains(' ')) return false;
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("aether://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            return true;
        var hostPart = raw.Split(['/', '?', '#'], 2)[0];
        if (hostPart.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            hostPart.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
            return true;
        // IPv4 (with optional :port)
        var ipOnly = hostPart.Split(':')[0];
        if (System.Net.IPAddress.TryParse(ipOnly, out _)) return true;
        int lastDot = ipOnly.LastIndexOf('.');
        if (lastDot <= 0 || lastDot >= ipOnly.Length - 2) return false;
        var tld = ipOnly[(lastDot + 1)..];
        // Reject purely numeric decimals or version numbers like "1.5" or "v2.18.4"
        if (!tld.All(char.IsLetter) || tld.Length < 2 || tld.Length > 14) return false;
        return true;
    }

    private string? TryFindInlineAutocomplete(string typed)
    {
        if (typed.Length < 2 || typed.Contains(' ') || typed.Contains("://")) return null;
        bool includePath = typed.Contains('/');
        string? CleanHost(string u)
        {
            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri)) return null;
            var h = uri.Host;
            if (h.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) h = h[4..];
            if (!includePath) return h;
            return h + (uri.AbsolutePath is "/" or "" ? "" : uri.AbsolutePath);
        }

        // 1. Check Bookmarks first (highest trust)
        foreach (var bm in App.Settings.Data.Bookmarks)
        {
            var h = CleanHost(bm.Url);
            if (h != null && h.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && h.Length > typed.Length)
                return h;
        }
        // 2. Check History (most frequent/recent)
        foreach (var hist in App.History.Search(typed, "all", 8))
        {
            var h = CleanHost(hist.Url);
            if (h != null && h.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && h.Length > typed.Length)
                return h;
            var d = (hist.Domain ?? "").TrimStart('.');
            if (d.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) d = d[4..];
            if (d.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && d.Length > typed.Length)
                return d;
        }
        return null;
    }

    private static ListBoxItem BuildOmniboxRow(string icon, string primary, string secondary, string tag, string accentHex = "#E2E8F0", string? badge = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ic = new TextBlock
        {
            Text = icon, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex))
        };
        Grid.SetColumn(ic, 0);
        grid.Children.Add(ic);

        var mid = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        mid.Children.Add(new TextBlock
        {
            Text = primary, FontSize = 12.5, FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex)),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340
        });
        if (!string.IsNullOrWhiteSpace(secondary))
        {
            mid.Children.Add(new TextBlock
            {
                Text = "  —  " + secondary, FontSize = 11.5,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7A869A")),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260
            });
        }
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        if (!string.IsNullOrWhiteSpace(badge))
        {
            var pill = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(42, 56, 189, 248)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 56, 189, 248)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = badge, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7DD3FC")) }
            };
            Grid.SetColumn(pill, 2);
            grid.Children.Add(pill);
        }

        return new ListBoxItem { Content = grid, Tag = tag };
    }

    private void PopulateEmptyOmniboxSuggestions()
    {
        OmniboxSuggestList.Items.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bm in App.Settings.Data.Bookmarks.Take(4))
        {
            if (seen.Add(bm.Url))
                OmniboxSuggestList.Items.Add(BuildOmniboxRow("★", bm.Title, bm.Url, bm.Url, "#FDE68A"));
        }
        foreach (var h in App.History.Search("", "all", 5))
        {
            if (seen.Add(h.Url))
                OmniboxSuggestList.Items.Add(BuildOmniboxRow("○", h.Title, h.Domain, h.Url, "#CBD5E1"));
        }
        OmniboxSuggestList.SelectedIndex = -1;
        OmniboxPopup.IsOpen = OmniboxSuggestList.Items.Count > 0;
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUrlTextChanged || !UrlBox.IsKeyboardFocusWithin) return;
        var raw = UrlBox.Text;
        var q = raw.Trim();
        _lastTypedOmniboxQuery = q;
        _userNavigatedOmniboxList = false;
        _inlineAutocompletedUrl = null;
        _suggestCts?.Cancel();

        if (string.IsNullOrEmpty(q))
        {
            _suppressNextInlineAutocomplete = false;
            PopulateEmptyOmniboxSuggestions();
            return;
        }

        // Brave/Chrome-style inline URL autocomplete ONLY when typing forward without trailing space
        if (!_suppressNextInlineAutocomplete && !raw.EndsWith(' ') && !raw.Contains(' ') &&
            UrlBox.CaretIndex == raw.Length && UrlBox.SelectionLength == 0)
        {
            var auto = TryFindInlineAutocomplete(raw);
            if (!string.IsNullOrEmpty(auto))
            {
                _inlineAutocompletedUrl = auto;
                _suppressUrlTextChanged = true;
                UrlBox.Text = auto;
                UrlBox.Select(raw.Length, auto.Length - raw.Length);
                _suppressUrlTextChanged = false;
            }
        }
        _suppressNextInlineAutocomplete = false;

        PopulateOmniboxSuggestions(q, liveSuggestions: null);

        // Fetch Chrome/Brave/Edge-style live search suggestions (debounced 110ms)
        var cts = new CancellationTokenSource();
        _suggestCts = cts;
        var engine = App.Settings.Data.SearchEngine;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(110, cts.Token);
                var live = await SearchSuggestService.GetSuggestionsAsync(q, engine, cts.Token);
                if (cts.IsCancellationRequested || live.Count == 0) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!cts.IsCancellationRequested && UrlBox.IsKeyboardFocusWithin && !_userNavigatedOmniboxList && _lastTypedOmniboxQuery == q)
                        PopulateOmniboxSuggestions(q, live);
                });
            }
            catch { }
        }, cts.Token);
    }

    private void PopulateOmniboxSuggestions(string q, List<string>? liveSuggestions)
    {
        int prevSel = OmniboxSuggestList.SelectedIndex;
        OmniboxSuggestList.Items.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 0. If inline URL autocomplete matched (e.g. typed "you" -> "youtube.com"), put it at index 0 as default Enter target!
        if (!string.IsNullOrEmpty(_inlineAutocompletedUrl))
        {
            var fullAuto = "https://" + _inlineAutocompletedUrl;
            seen.Add(fullAuto);
            seen.Add(_inlineAutocompletedUrl);
            OmniboxSuggestList.Items.Add(BuildOmniboxRow("◎", _inlineAutocompletedUrl, "Siteye git", fullAuto, "#93C5FD", "Enter"));
        }

        // 1. Exact typed query / URL (or keyword search engine like "@yt cats")
        bool looksLikeUrl = IsLikelyUrl(q);
        var kwMatch = q.Contains(' ')
            ? App.Settings.Data.KeywordSearchEngines.FirstOrDefault(k => q.StartsWith(k.Keyword + " ", StringComparison.OrdinalIgnoreCase))
            : null;
        if (kwMatch != null)
        {
            var kwRest = q[(kwMatch.Keyword.Length + 1)..].Trim();
            OmniboxSuggestList.Items.Add(BuildOmniboxRow("⌕", $"{kwMatch.Name} araması: {kwRest}", kwMatch.Keyword, q, "#C084FC", kwMatch.Name));
        }
        else if (string.IsNullOrEmpty(_inlineAutocompletedUrl) || !looksLikeUrl)
        {
            OmniboxSuggestList.Items.Add(BuildOmniboxRow(
                looksLikeUrl ? "◎" : "⌕",
                q,
                looksLikeUrl ? "Adrese git" : $"{App.Settings.Data.SearchEngine} ile ara",
                q,
                looksLikeUrl ? "#93C5FD" : "#E2E8F0"));
        }

        // 1b. Instant Offline Math & Unit Calculator (Chrome/Brave Omnibox style)
        var calcResult = AssistantPowerTools.TryEvaluateMathOrUnit(q);
        if (!string.IsNullOrWhiteSpace(calcResult))
            OmniboxSuggestList.Items.Add(BuildOmniboxRow("=", calcResult, "Kopyalamak için Enter / tıkla", "calc:" + calcResult, "#34D399", "Hesapla"));

        // 1c. Switch-to-Open-Tab suggestion (prevents duplicate tabs!)
        int matchedTabs = 0;
        for (int ti = 0; ti < _tabs.Count && matchedTabs < 2; ti++)
        {
            if (ti == _activeIndex) continue;
            var t = _tabs[ti];
            if (t.CurrentTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.CurrentUrl.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                OmniboxSuggestList.Items.Add(BuildOmniboxRow("⇄", t.CurrentTitle, t.CurrentUrl, "tab:" + ti, "#38BDF8", "Sekmeye geç"));
                seen.Add(t.CurrentUrl);
                matchedTabs++;
            }
        }

        // 2. Live search engine autocomplete suggestions (Google / DuckDuckGo / Bing)
        if (liveSuggestions != null)
        {
            foreach (var sug in liveSuggestions.Take(5))
            {
                if (!sug.Equals(q, StringComparison.OrdinalIgnoreCase) && seen.Add("q:" + sug))
                    OmniboxSuggestList.Items.Add(BuildOmniboxRow("⌕", sug, "", sug, "#E2E8F0"));
            }
        }

        // 3. Matching Bookmarks
        foreach (var bm in App.Settings.Data.Bookmarks.Where(b =>
                     b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                     b.Url.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(3))
        {
            if (seen.Add(bm.Url))
                OmniboxSuggestList.Items.Add(BuildOmniboxRow("★", bm.Title, bm.Url, bm.Url, "#FDE68A"));
        }

        // 4. Matching History (top 5)
        foreach (var h in App.History.Search(q, "all", 5))
        {
            if (seen.Add(h.Url))
                OmniboxSuggestList.Items.Add(BuildOmniboxRow("○", h.Title, h.Domain, h.Url, "#94A3B8"));
        }

        // Brave/Chrome standard: highlight item 0 by default so Enter always matches the highlighted row!
        OmniboxSuggestList.SelectedIndex = prevSel > 0 && prevSel < OmniboxSuggestList.Items.Count ? prevSel : (OmniboxSuggestList.Items.Count > 0 ? 0 : -1);
        OmniboxPopup.IsOpen = OmniboxSuggestList.Items.Count > 0;
    }

    private void NavigateOmniboxTarget(string target, bool openInNewTab = false, bool openInBackground = false)
    {
        _suggestCts?.Cancel();
        OmniboxPopup.IsOpen = false;
        _inlineAutocompletedUrl = null;
        if (string.IsNullOrWhiteSpace(target)) { UnfocusUrlBar(restorePageFocus: true); return; }

        if (target.StartsWith("calc:", StringComparison.Ordinal))
        {
            var val = target[5..].Trim();
            try { Clipboard.SetText(val); } catch { }
            ShowQuickToast($"Kopyalandı: {val}");
            UnfocusUrlBar(restorePageFocus: true);
            return;
        }
        if (target.StartsWith("tab:", StringComparison.Ordinal) && int.TryParse(target[4..], out int tabIdx) && tabIdx >= 0 && tabIdx < _tabs.Count)
        {
            var t = _tabs[tabIdx];
            if (t.WorkspaceId != _activeWorkspaceId) SwitchWorkspace(t.WorkspaceId);
            SwitchToTab(tabIdx);
            UnfocusUrlBar(restorePageFocus: true);
            return;
        }
        if (target.Equals("aether://settings", StringComparison.OrdinalIgnoreCase))
            OpenSettingsTab();
        else if (target.Equals("aether://whatsnew", StringComparison.OrdinalIgnoreCase))
            ActiveTab?.Navigate(WhatsNewPageGenerator.WriteWhatsNewHtml(App.Settings));
        else if (target.Equals("aether://newtab", StringComparison.OrdinalIgnoreCase))
            ActiveTab?.Navigate(App.Settings.WriteSpeedDialHtml());
        else if (target.Equals("aether://history", StringComparison.OrdinalIgnoreCase))
            OpenHistoryWindow();
        else if (target.Equals("aether://extensions", StringComparison.OrdinalIgnoreCase))
            OpenExtensions_Click(this, new RoutedEventArgs());
        else if (target.Equals("aether://vault", StringComparison.OrdinalIgnoreCase))
            OpenVault_Click(this, new RoutedEventArgs());
        else if (target.Equals("aether://gx", StringComparison.OrdinalIgnoreCase))
            OpenGxControl_Click(this, new RoutedEventArgs());
        else if (target.Equals("aether://ai", StringComparison.OrdinalIgnoreCase))
            OpenAi_Click(this, new RoutedEventArgs());
        else if (target.Equals("aether://logs", StringComparison.OrdinalIgnoreCase))
            OpenDiagnosticsLogWindow();
        else if (target.Equals("aether://downloads", StringComparison.OrdinalIgnoreCase))
        {
            MediaCenterPane.Visibility = Visibility.Visible;
            MediaTabs.SelectedIndex = 4;
        }
        else
        {
            var resolvedUrl = IsLikelyUrl(target)
                ? (target.Contains("://") || target.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                    ? target
                    : ((target.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || System.Net.IPAddress.TryParse(target.Split(['/', ':', '?', '#'])[0], out _))
                        ? "http://" + target
                        : "https://" + target))
                : App.Settings.BuildSearchUrl(target);

            if (openInNewTab)
                AddNewTab(resolvedUrl, switchTo: !openInBackground);
            else
                ActiveTab?.Navigate(resolvedUrl);
        }
        UnfocusUrlBar(restorePageFocus: true);
    }

    private void ShowQuickToast(string message, int durationMs = 2000)
    {
        try
        {
            QuickToastText.Text = message;
            double hostW = Math.Max(320, ViewportHost.ActualWidth);
            QuickToastPopup.HorizontalOffset = Math.Max(16, (hostW - 260) / 2.0);
            QuickToastPopup.VerticalOffset = 14;
            QuickToastPopup.IsOpen = true;
            _quickToastTimer?.Stop();
            _quickToastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
            _quickToastTimer.Tick += (_, _) =>
            {
                _quickToastTimer?.Stop();
                QuickToastPopup.IsOpen = false;
            };
            _quickToastTimer.Start();
        }
        catch { }
    }

    private void PreviewSelectedOmniboxItem()
    {
        if (OmniboxSuggestList.SelectedItem is ListBoxItem li && li.Tag is string target)
        {
            if (target.StartsWith("calc:", StringComparison.Ordinal) || target.StartsWith("tab:", StringComparison.Ordinal))
                return;
            _suppressUrlTextChanged = true;
            UrlBox.Text = target;
            UrlBox.CaretIndex = target.Length;
            _suppressUrlTextChanged = false;
        }
    }

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Back or Key.Delete)
        {
            _suppressNextInlineAutocomplete = true;
            _inlineAutocompletedUrl = null;
            return;
        }

        if (key == Key.Down && !OmniboxPopup.IsOpen && string.IsNullOrWhiteSpace(UrlBox.Text))
        {
            PopulateEmptyOmniboxSuggestions();
            e.Handled = true;
            return;
        }

        if (key == Key.Down && OmniboxPopup.IsOpen && OmniboxSuggestList.Items.Count > 0)
        {
            _userNavigatedOmniboxList = true;
            int c = OmniboxSuggestList.Items.Count;
            OmniboxSuggestList.SelectedIndex = OmniboxSuggestList.SelectedIndex < 0 ? 0 : (OmniboxSuggestList.SelectedIndex + 1) % c;
            OmniboxSuggestList.ScrollIntoView(OmniboxSuggestList.SelectedItem);
            PreviewSelectedOmniboxItem();
            e.Handled = true;
        }
        else if (key == Key.Up && OmniboxPopup.IsOpen && OmniboxSuggestList.Items.Count > 0)
        {
            _userNavigatedOmniboxList = true;
            int c = OmniboxSuggestList.Items.Count;
            OmniboxSuggestList.SelectedIndex = OmniboxSuggestList.SelectedIndex <= 0 ? c - 1 : OmniboxSuggestList.SelectedIndex - 1;
            OmniboxSuggestList.ScrollIntoView(OmniboxSuggestList.SelectedItem);
            PreviewSelectedOmniboxItem();
            e.Handled = true;
        }
        else if (key == Key.Tab && OmniboxPopup.IsOpen && OmniboxSuggestList.Items.Count > 1)
        {
            _userNavigatedOmniboxList = true;
            int nextIdx = OmniboxSuggestList.SelectedIndex < 0 ? 1 : (OmniboxSuggestList.SelectedIndex + 1) % OmniboxSuggestList.Items.Count;
            OmniboxSuggestList.SelectedIndex = nextIdx;
            OmniboxSuggestList.ScrollIntoView(OmniboxSuggestList.SelectedItem);
            PreviewSelectedOmniboxItem();
            e.Handled = true;
        }
        else if (key == Key.Escape)
        {
            _suggestCts?.Cancel();
            if (OmniboxPopup.IsOpen)
            {
                // 1st Escape (Brave/Chrome standard): close dropdown and revert text to active tab URL (keep selected)
                OmniboxPopup.IsOpen = false;
                RevertUrlBoxToActiveTab();
                UrlBox.SelectAll();
            }
            else
            {
                // 2nd Escape: revert & return focus to the web page
                RevertUrlBoxToActiveTab();
                UnfocusUrlBar(restorePageFocus: true);
            }
            e.Handled = true;
        }
        else if (key == Key.Enter)
        {
            var mods = Keyboard.Modifiers;
            bool altEnter = mods.HasFlag(ModifierKeys.Alt);
            bool ctrlEnter = mods.HasFlag(ModifierKeys.Control);
            bool shiftEnter = mods.HasFlag(ModifierKeys.Shift);

            string target = UrlBox.Text.Trim();
            if (ctrlEnter && !string.IsNullOrEmpty(target) && !target.Contains(' ') && !target.Contains('.') && !target.Contains("://"))
            {
                // Ctrl+Enter standard: "github" -> "https://www.github.com"
                target = $"https://www.{target}.com";
            }
            else if (OmniboxPopup.IsOpen && OmniboxSuggestList.SelectedIndex >= 0 && OmniboxSuggestList.SelectedItem is ListBoxItem li && li.Tag is string s)
            {
                target = s;
            }
            NavigateOmniboxTarget(target, openInNewTab: altEnter || shiftEnter, openInBackground: shiftEnter && !altEnter);
            e.Handled = true;
        }
    }

    private void OmniboxSuggestList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListBoxItem) dep = VisualTreeHelper.GetParent(dep);
        if (dep is not ListBoxItem li || li.Tag is not string target) return;

        if (e.ChangedButton == MouseButton.Left)
        {
            e.Handled = true;
            NavigateOmniboxTarget(target, openInNewTab: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        }
        else if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            NavigateOmniboxTarget(target, openInNewTab: true, openInBackground: !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
    }

    // ------------------------------------------------------------------
    // Bookmarks, Navigation & Right-Click Tab History
    // ------------------------------------------------------------------
    private void RebuildBookmarksBar()
    {
        BookmarksPanel.Children.Clear();
        foreach (var bm in App.Settings.Data.Bookmarks)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ico = App.Favicons.GetIcon(bm.Url);
            if (ico != null) sp.Children.Add(new Image { Source = ico, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) });
            else sp.Children.Add(new TextBlock { Text = "★ ", Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBBF24")) });
            sp.Children.Add(new TextBlock { Text = bm.Title.Length > 20 ? bm.Title[..20] + "…" : bm.Title, FontSize = 12, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1")) });

            var btn = new Button
            {
                Content = sp,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                ToolTip = bm.Url
            };
            var url = bm.Url;
            btn.Click += (_, _) => ActiveTab?.Navigate(url);
            btn.PreviewMouseDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    AddNewTab(url, switchTo: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                    e.Handled = true;
                }
            };
            var bCtx = new ContextMenu();
            var bmNew = new MenuItem { Header = "◎ Yeni Sekmede Aç" };
            bmNew.Click += (_, _) => AddNewTab(url, switchTo: true);
            var bmCopy = new MenuItem { Header = "▤ Adresi Kopyala" };
            bmCopy.Click += (_, _) => Clipboard.SetText(url);
            var bmDel = new MenuItem { Header = "× Yer İmini Kaldır" };
            bmDel.Click += (_, _) => { App.Settings.ToggleBookmark(bm.Title, url); RebuildBookmarksBar(); UpdateStarButton(); };
            bCtx.Items.Add(bmNew); bCtx.Items.Add(bmCopy); bCtx.Items.Add(new Separator()); bCtx.Items.Add(bmDel);
            btn.ContextMenu = bCtx;
            BookmarksPanel.Children.Add(btn);
        }
    }

    private void UpdateStarButton()
    {
        UpdateForceDarkButtonVisual();
        var u = ActiveTab?.CurrentUrl ?? "";
        bool saved = u.StartsWith("http") && App.Settings.IsBookmarked(u);
        if (App.Settings.Data.IconStyle == "fluent")
        {
            StarBtn.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
            StarBtn.Content = saved ? "\uE735" : "\uE734";
        }
        else
        {
            StarBtn.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(App.Settings.Data.FontFamily) ? "Segoe UI" : App.Settings.Data.FontFamily);
            StarBtn.Content = saved ? "★" : "☆";
        }
        StarBtn.Foreground = saved ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBBF24")) : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
    }

    private void StarBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null || !tab.CurrentUrl.StartsWith("http")) return;
        App.Settings.ToggleBookmark(tab.CurrentTitle, tab.CurrentUrl);
        UpdateStarButton();
        ApplyInstalledComponentVisibility();
        RebuildBookmarksBar();
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e) => ActiveTab?.GoBack();
    private void ForwardBtn_Click(object sender, RoutedEventArgs e) => ActiveTab?.GoForward();
    private void ReloadBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab == null) return;
        if (ActiveTab.IsLoading)
        {
            ActiveTab.Stop();
            _isLoading = false;
            UpdateReloadButtonGlyph(false);
            return;
        }
        _isLoading = false;
        UpdateReloadButtonGlyph(false);
        if (ActiveTab.CurrentUrl.EndsWith("newtab.html", StringComparison.OrdinalIgnoreCase))
        {
            ActiveTab.Navigate(App.Settings.WriteSpeedDialHtml());
            return;
        }
        if (ActiveTab.CurrentUrl.EndsWith("settings.html", StringComparison.OrdinalIgnoreCase))
        {
            ActiveTab.Navigate(SettingsPageGenerator.WriteSettingsHtml(App.Settings));
            return;
        }
        ActiveTab.Reload();
    }
    private void HomeBtn_Click(object sender, RoutedEventArgs e) => ActiveTab?.Navigate(App.Settings.WriteSpeedDialHtml());

    private void BackBtn_RightClick(object sender, MouseButtonEventArgs e) => ShowNavHistoryMenu(BackBtn, true);
    private void ForwardBtn_RightClick(object sender, MouseButtonEventArgs e) => ShowNavHistoryMenu(ForwardBtn, false);

    private void ShowNavHistoryMenu(UIElement anchor, bool back)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        var entries = back ? tab.GetBackHistory() : tab.GetForwardHistory();
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        if (entries.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = back ? "Bu sekmede önceki sayfa yok" : "Bu sekmede ileri sayfa yok", IsEnabled = false });
        }
        else
        {
            foreach (var (idx, item) in entries.Take(15))
            {
                var mi = new MenuItem { Header = item.Title.Length > 52 ? item.Title[..49] + "…" : item.Title, ToolTip = item.Url };
                int targetIdx = idx;
                mi.Click += (_, _) => tab.JumpToHistoryIndex(targetIdx);
                menu.Items.Add(mi);
            }
        }
        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = "○ Tüm Geçmişi Göster (Ctrl+H)" };
        all.Click += (_, _) => OpenHistoryWindow();
        menu.Items.Add(all);
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------
    // Volume Mixer (0-300%), Universal Media/PiP, Find, Zoom, Translate, Command Palette
    // ------------------------------------------------------------------
    private void UpdateVolumeButton()
    {
        var tab = ActiveTab;
        if (tab == null) return;
        VolumeBtn.Content = tab.IsMuted ? "\uE74F %0" : $"\uE767 %{tab.VolumePercent}";
    }

    private void VolumeBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        var pop = new Popup { PlacementTarget = VolumeBtn, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        var box = new StackPanel { Width = 275 };
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var lbl = new TextBlock { Text = tab.IsMuted ? "× Sekme Sessiz (%0)" : $"♫ Sekme Sesi: %{tab.VolumePercent}", FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        var muteBtn = new Button { Content = tab.IsMuted ? "♫ Sesi Aç" : "× Sustur", Style = (Style)Application.Current.Resources["PillButton"], Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
        DockPanel.SetDock(muteBtn, Dock.Right);
        hdr.Children.Add(muteBtn);
        hdr.Children.Add(lbl);

        var sl = new Slider { Minimum = 0, Maximum = 300, Value = tab.IsMuted ? 0 : tab.VolumePercent, TickFrequency = 10, IsSnapToTickEnabled = false };
        sl.ValueChanged += (_, args) =>
        {
            int v = (int)Math.Round(args.NewValue);
            tab.SetVolume(v, v == 0);
            lbl.Text = v == 0 ? "× Sekme Sessiz (%0)" : $"♫ Sekme Sesi: %{v}";
            muteBtn.Content = v == 0 ? "♫ Sesi Aç" : "× Sustur";
            UpdateVolumeButton();
        };
        muteBtn.Click += (_, _) =>
        {
            if (tab.IsMuted || sl.Value == 0)
            {
                int restore = tab.VolumePercent > 0 ? tab.VolumePercent : 100;
                sl.Value = restore;
            }
            else
            {
                sl.Value = 0;
            }
        };
        pop.Closed += (_, _) => RebuildTabStrips();

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var preset in new[] { 0, 25, 50, 100, 200, 300 })
        {
            var b = new Button { Content = preset == 0 ? "×" : $"%{preset}", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2), FontSize = 11 };
            int pv = preset;
            b.Click += (_, _) => sl.Value = pv;
            row.Children.Add(b);
        }
        box.Children.Add(hdr); box.Children.Add(sl); box.Children.Add(row);

        // #18 Video Playback Speed (0.5x - 3.0x) & Audio EQ Presets
        box.Children.Add(new TextBlock { Text = $"» Oynatma Hızı: {tab.PlaybackSpeed:0.##}x", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 10, 0, 4) });
        var spdRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var sp in new[] { 0.5, 1.0, 1.25, 1.5, 2.0, 3.0 })
        {
            var sv = sp;
            var sb = new Button { Content = $"{sv:0.##}x", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2), FontSize = 10.5 };
            sb.Click += (_, _) => tab.SetPlaybackSpeed(sv);
            spdRow.Children.Add(sb);
        }
        box.Children.Add(spdRow);

        box.Children.Add(new TextBlock { Text = "≡ Ses Ekolayzeri (EQ)", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 8, 0, 4) });
        var eqRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (en, b, m, t) in new[] { ("Düz", 0.0, 0.0, 0.0), ("Bass+", 8.0, 0.0, 1.0), ("Vokal", -2.0, 6.0, 3.0), ("Sinema", 6.0, 2.0, 5.0) })
        {
            double bv = b, mv = m, tv = t;
            var eb = new Button { Content = en, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2), FontSize = 10.5 };
            eb.Click += (_, _) => tab.SetAudioEq(bv, mv, tv);
            eqRow.Children.Add(eb);
        }
        box.Children.Add(eqRow);

        pop.Child = new Border { Background = (Brush)Application.Current.Resources["SurfaceBrush"], BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Child = box };
        pop.IsOpen = true;
    }

    private void MediaCtrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var pop = new Popup { PlacementTarget = MediaCtrlBtn, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        var stack = new StackPanel { Width = 330 };
        stack.Children.Add(new TextBlock { Text = "▸‖ Evrensel Medya & Yüzen Video (PiP)", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        for (int i = 0; i < _tabs.Count; i++)
        {
            var t = _tabs[i];
            if (t.IsSleeping || !t.CurrentUrl.StartsWith("http")) continue;
            var card = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            card.Children.Add(new TextBlock { Text = t.CurrentTitle, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4) });
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (lbl, act) in new[] { ("« -10s", "back"), ("▸‖ Oynat", "toggle"), ("» +10s", "fwd"), ("▭ PiP", "pip") })
            {
                var b = new Button { Content = lbl, Style = (Style)Application.Current.Resources["PillButton"], Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0), FontSize = 11 };
                var a = act;
                b.Click += async (_, _) =>
                {
                    if (a == "pip")
                    {
                        bool ok = await t.TogglePictureInPictureAsync();
                        if (!ok)
                        {
                            b.Content = "! Video Yok";
                            _ = Task.Delay(1800).ContinueWith(_ => Dispatcher.BeginInvoke(() => b.Content = "▭ PiP"));
                        }
                    }
                    else await t.ControlMediaAsync(a);
                };
                btns.Children.Add(b);
            }
            card.Children.Add(btns);
            stack.Children.Add(card);
        }

        // Cinema Video Filters + Frame Capture for Active Tab
        if (ActiveTab != null && !ActiveTab.IsSleeping && ActiveTab.CurrentUrl.StartsWith("http"))
        {
            var active = ActiveTab;
            var capFrameBtn = new Button
            {
                Content = "◎ Videodan Anlık Kare Yakala (PNG + Pano • Ctrl+Shift+F)",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 2, 0, 8),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            capFrameBtn.Click += async (_, _) =>
            {
                capFrameBtn.Content = "⏳ Kare yakalanıyor...";
                var (ok, msg) = await CaptureActiveVideoFrameAsync();
                capFrameBtn.Content = ok ? $"✓ {msg} (Panoya kopyalandı)" : $"! {msg}";
            };
            stack.Children.Add(capFrameBtn);

            stack.Children.Add(new Border { Height = 1, Background = (Brush)Application.Current.Resources["LineBrush"], Margin = new Thickness(0, 4, 0, 8) });
            stack.Children.Add(new TextBlock { Text = "▸ Sinema Video Filtreleri (Aktif Sekme)", FontWeight = FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });

            var brightSlider = new Slider { Minimum = 50, Maximum = 180, Value = 100, Width = 175, VerticalAlignment = VerticalAlignment.Center };
            var contSlider = new Slider { Minimum = 50, Maximum = 180, Value = 100, Width = 175, VerticalAlignment = VerticalAlignment.Center };
            var satSlider = new Slider { Minimum = 0, Maximum = 200, Value = 100, Width = 175, VerticalAlignment = VerticalAlignment.Center };
            var cropChk = new CheckBox { Content = "21:9 UltraWide Kırpma (Siyah Barları Kaldır)", Foreground = (Brush)Application.Current.Resources["TextPrimaryBrush"], FontSize = 11, Margin = new Thickness(0, 6, 0, 6) };

            void ApplyCinema() => active.ApplyCinemaVideoFilter(brightSlider.Value / 100.0, contSlider.Value / 100.0, satSlider.Value / 100.0, cropChk.IsChecked == true);
            brightSlider.ValueChanged += (_, _) => ApplyCinema();
            contSlider.ValueChanged += (_, _) => ApplyCinema();
            satSlider.ValueChanged += (_, _) => ApplyCinema();
            cropChk.Checked += (_, _) => ApplyCinema();
            cropChk.Unchecked += (_, _) => ApplyCinema();

            void AddRow(string label, Slider sl)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var lbl = new TextBlock { Text = label, Width = 110, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.Resources["TextMutedBrush"] };
                DockPanel.SetDock(lbl, Dock.Left);
                row.Children.Add(lbl);
                row.Children.Add(sl);
                stack.Children.Add(row);
            }

            AddRow("○ Parlaklık", brightSlider);
            AddRow("◐ Kontrast", contSlider);
            AddRow("◈ Doygunluk", satSlider);
            stack.Children.Add(cropChk);

            var resetBtn = new Button { Content = "↺ Filtreleri Sıfırla", Style = (Style)Application.Current.Resources["PillButton"], Padding = new Thickness(10, 3, 10, 3), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
            resetBtn.Click += (_, _) =>
            {
                brightSlider.Value = 100; contSlider.Value = 100; satSlider.Value = 100; cropChk.IsChecked = false;
                ApplyCinema();
            };
            stack.Children.Add(resetBtn);
        }

        var popBorder = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Child = stack
        };
        // Prevent inheriting Segoe Fluent Icons from MediaCtrlBtn (fixes □□□□ tofu boxes!)
        System.Windows.Documents.TextElement.SetFontFamily(popBorder, new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets"));
        System.Windows.Documents.TextElement.SetForeground(popBorder, (Brush)Application.Current.Resources["TextPrimaryBrush"]);
        pop.Child = popBorder;
        pop.IsOpen = true;
    }

    private void UpdateShieldsButton()
    {
        var curHost = Uri.TryCreate(ActiveTab?.CurrentUrl ?? "", UriKind.Absolute, out var u) ? u.Host : "";
        bool enabled = App.Settings.IsShieldsEnabledForHost(curHost);
        if (enabled)
        {
            ShieldsBtn.Content = $"\uEA18 {App.Settings.Data.TotalAdsBlocked}";
            ShieldsBtn.Foreground = (Brush)Application.Current.Resources["HighlightBrush"];
            ShieldsBtn.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
        }
        else
        {
            ShieldsBtn.Content = "\uEA18 KAPALI";
            ShieldsBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDA4AF"));
            ShieldsBtn.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9F1239"));
        }
    }

    private void ShieldsBtn_Click(object sender, RoutedEventArgs e)
    {
        RefreshShieldsPopup();
        ShieldsPopup.IsOpen = !ShieldsPopup.IsOpen;
    }

    private void RefreshShieldsPopup()
    {
        var tab = ActiveTab;
        var curHost = Uri.TryCreate(tab?.CurrentUrl ?? "", UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")
            ? u.Host.ToLowerInvariant()
            : "";
        if (curHost.StartsWith("www.")) curHost = curHost[4..];
        bool siteOn = App.Settings.IsShieldsEnabledForHost(curHost);

        ShieldsHostLbl.Text = string.IsNullOrEmpty(curHost) ? "Genel Koruma" : curHost;
        ShieldsSiteToggleBtn.IsEnabled = !string.IsNullOrEmpty(curHost);
        if (siteOn)
        {
            ShieldsSiteToggleBtn.Content = "Kalkan AÇIK";
            ShieldsSiteToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981"));
            ShieldsSiteToggleBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#052E16"));
        }
        else
        {
            ShieldsSiteToggleBtn.Content = "KAPALI (Aç)";
            ShieldsSiteToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EF4444"));
            ShieldsSiteToggleBtn.Foreground = Brushes.White;
        }

        ShieldsPageAdsLbl.Text = (tab?.BlockedAdsOnPage ?? 0).ToString();
        ShieldsPagePopupsLbl.Text = (tab?.BlockedPopupsOnPage ?? 0).ToString();
        ShieldsRulesTotalLbl.Text = ShieldsService.TotalRulesCount.ToString("N0");
        if (ShieldsUpdateListsBtn.IsEnabled)
            ShieldsSyncStatusLbl.Text = ShieldsService.GetSyncStatusSummary();

        var d = App.Settings.Data;
        var (pScore, pGrade, pColor) = ShieldsService.ComputePrivacyScore(d);
        ShieldsScoreLbl.Text = $"{pScore} • {pGrade}";
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(pColor);
            ShieldsScoreLbl.Foreground = new SolidColorBrush(c);
            ShieldsScoreBadge.BorderBrush = new SolidColorBrush(c);
        }
        catch { }

        ShAdBlockChk.IsChecked = d.ShieldsAdBlock;
        ShPopupChk.IsChecked = d.ShieldsPopups;
        ShAggPopupChk.IsChecked = d.ShieldsAggressivePopups;
        ShCookieChk.IsChecked = d.CookieBannerBlocker;
        ShSponsorBlockChk.IsChecked = d.SponsorBlockEnabled;
        ShAutoGameModeChk.IsChecked = d.AutoGameModeEnabled;
        ShPhishingChk.IsChecked = d.ShieldsPhishingGuard;
        ShWebRtcChk.IsChecked = d.BlockWebRtcLeak;
        ShAntiFpChk.IsChecked = d.AntiFingerprint || d.AntiFingerprintingEnabled;
        ShGpcRefChk.IsChecked = d.SendGpcAndDnt && d.StrictRefererPrivacy;
        ShHttpsChk.IsChecked = d.ShieldsHttpsOnly;

        ShieldsBlockedList.Items.Clear();
        if (tab != null && tab.BlockedItemsLog.Count > 0)
        {
            foreach (var item in tab.BlockedItemsLog.Take(20))
                ShieldsBlockedList.Items.Add(item);
        }
        else
        {
            ShieldsBlockedList.Items.Add("Bu sayfada henüz engellenen öğe yok.");
        }
    }

    private void ShieldsSiteToggle_Click(object sender, RoutedEventArgs e)
    {
        var curHost = Uri.TryCreate(ActiveTab?.CurrentUrl ?? "", UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")
            ? u.Host.ToLowerInvariant()
            : "";
        if (curHost.StartsWith("www.")) curHost = curHost[4..];
        if (string.IsNullOrEmpty(curHost)) return;
        App.Settings.ToggleShieldsForHost(curHost);
        UpdateShieldsButton();
        RefreshShieldsPopup();
        ActiveTab?.Reload();
    }

    private void ShieldsQuickCheck_Click(object sender, RoutedEventArgs e)
    {
        var d = App.Settings.Data;
        d.ShieldsAdBlock = ShAdBlockChk.IsChecked == true;
        d.ShieldsPopups = ShPopupChk.IsChecked == true;
        d.ShieldsAggressivePopups = ShAggPopupChk.IsChecked == true;
        d.CookieBannerBlocker = ShCookieChk.IsChecked == true;
        d.SponsorBlockEnabled = ShSponsorBlockChk.IsChecked == true;
        d.AutoGameModeEnabled = ShAutoGameModeChk.IsChecked == true;
        d.ShieldsPhishingGuard = ShPhishingChk.IsChecked == true;
        d.BlockWebRtcLeak = ShWebRtcChk.IsChecked == true;
        bool fpOn = ShAntiFpChk.IsChecked == true;
        d.AntiFingerprint = fpOn;
        d.AntiFingerprintingEnabled = fpOn;
        bool gpcRef = ShGpcRefChk.IsChecked == true;
        d.SendGpcAndDnt = gpcRef;
        d.StrictRefererPrivacy = gpcRef;
        d.BlockBeaconAndPings = gpcRef;
        d.ShieldsHttpsOnly = ShHttpsChk.IsChecked == true;
        App.Settings.Save();
        UpdateShieldsButton();
        RefreshShieldsPopup();
    }

    private async void ShieldsCleanSweep_Click(object sender, RoutedEventArgs e)
    {
        ShieldsPopup.IsOpen = false;
        try
        {
            var t = ActiveTab ?? _tabs.FirstOrDefault(x => x.SafeCore != null);
            if (t != null) await t.ClearAllBrowsingDataAsync();
            App.History.ClearRange("all");
            App.ActivityLog.Log("PRIVACY", "SUCCESS", "Tek tıkla çerezler, önbellek ve tarama izleri temizlendi.");
            ShowQuickToast("◌ Çerezler, önbellek ve tarama geçmişi temizlendi!");
        }
        catch (Exception ex)
        {
            ShowQuickToast($"! Temizleme hatası: {ex.Message}");
        }
    }

    private async void ShieldsUpdateLists_Click(object sender, RoutedEventArgs e)
    {
        ShieldsUpdateListsBtn.IsEnabled = false;
        ShieldsSyncStatusLbl.Text = "⏳ Resmi uBlock & Türkçe listeler indiriliyor...";
        try
        {
            var report = await ShieldsService.SyncOfficialListsAsync(forceRefresh: true, msg =>
                Dispatcher.BeginInvoke(() => ShieldsSyncStatusLbl.Text = msg));
            ShieldsSyncStatusLbl.Text = report.Summary;
            ShieldsRulesTotalLbl.Text = report.TotalRules.ToString("N0");
            UpdateShieldsButton();
        }
        catch (Exception ex)
        {
            ShieldsSyncStatusLbl.Text = $"! Güncelleme hatası: {ex.Message}";
        }
        finally
        {
            ShieldsUpdateListsBtn.IsEnabled = true;
        }
    }

    private void ShieldsOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        ShieldsPopup.IsOpen = false;
        SettingsBtn_Click(sender, e);
    }

    private void UpdateStoreInstallButton(string? url)
    {
        bool show = ExtensionService.IsStoreExtensionPage(url, out _);
        InstallStoreExtBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void InstallStoreExtBtn_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null || !ExtensionService.IsStoreExtensionPage(tab.CurrentUrl, out var extId) || string.IsNullOrEmpty(extId))
            return;

        InstallStoreExtBtn.IsEnabled = false;
        var prevContent = InstallStoreExtBtn.Content;
        InstallStoreExtBtn.Content = "⏳ Kuruluyor...";
        try
        {
            var (ok, msg) = await tab.LoadExtensionFromStoreAsync(tab.CurrentUrl);
            ShowQuickToast(ok ? $"✓ {msg}" : $"! {msg}", 3200);
            if (ok) await RefreshExtensionsToolbarAsync();
        }
        catch (Exception ex)
        {
            ShowQuickToast($"! Kurulum hatası: {ex.Message}", 3200);
        }
        finally
        {
            InstallStoreExtBtn.Content = prevContent;
            InstallStoreExtBtn.IsEnabled = true;
        }
    }

    public bool OpenExtensionUiById(string extId, string extName, bool preferPopup = true, UIElement? anchorEl = null)
    {
        ExtensionManifestInfo? matched = null;
        foreach (var p in App.Settings.Data.InstalledExtensionPaths)
        {
            if (!Directory.Exists(p)) continue;
            var info = ExtensionService.ReadManifestInfo(p);
            if (info.Name.Equals(extName, StringComparison.OrdinalIgnoreCase))
            {
                matched = info;
                break;
            }
        }
        var page = preferPopup
            ? (matched?.PopupPath ?? matched?.OptionsPath)
            : (matched?.OptionsPath ?? matched?.PopupPath);
        if (string.IsNullOrWhiteSpace(page)) return false;

        var url = $"chrome-extension://{extId}/{page.TrimStart('/')}";
        if (preferPopup && !string.IsNullOrWhiteSpace(matched?.PopupPath) && page == matched.PopupPath)
        {
            Point anchorDip = new(Left + ActualWidth - 180, Top + 86);
            try
            {
                if (anchorEl != null)
                {
                    var ptPx = anchorEl.PointToScreen(new Point(0, 26));
                    var dpi = VisualTreeHelper.GetDpi(this);
                    anchorDip = new Point(ptPx.X / Math.Max(0.5, dpi.DpiScaleX), ptPx.Y / Math.Max(0.5, dpi.DpiScaleY));
                }
            }
            catch { }
            new ExtensionPopupWindow(_profileDir, extName, url, anchorDip, OnTabAetherDmDownloadRequested, OnTabNativeDownloadStarted) { Owner = this }.Show();
        }
        else
        {
            AddNewTab(url, switchTo: true);
        }
        return true;
    }

    public async Task RefreshExtensionsToolbarAsync()
    {
        try
        {
            ExtensionsToolbarHost.Children.Clear();
            var tab = ActiveTab;
            if (tab == null) return;
            var exts = await tab.GetExtensionsAsync();
            if (exts.Count == 0) return;

            var manifestMap = new Dictionary<string, ExtensionManifestInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in App.Settings.Data.InstalledExtensionPaths)
            {
                if (!Directory.Exists(p)) continue;
                var mi = ExtensionService.ReadManifestInfo(p);
                if (!string.IsNullOrWhiteSpace(mi.Name)) manifestMap[mi.Name] = mi;
            }

            foreach (var ext in exts.Where(x => x.IsEnabled).Take(8))
            {
                var captured = ext;
                manifestMap.TryGetValue(ext.Name, out var info);
                object btnContent = string.IsNullOrWhiteSpace(ext.Name) ? "⬡" : ext.Name[..1].ToUpperInvariant();
                if (!string.IsNullOrEmpty(info?.IconPath) && File.Exists(info.IconPath))
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 20;
                        bmp.UriSource = new Uri(info.IconPath);
                        bmp.EndInit();
                        bmp.Freeze();
                        btnContent = new Image { Source = bmp, Width = 15, Height = 15 };
                    }
                    catch { }
                }

                var btn = new Button
                {
                    Content = btnContent,
                    Style = (Style)Application.Current.Resources["NavIconButton"],
                    Width = 26,
                    Height = 26,
                    Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    ToolTip = $"{captured.Name} (Sol tık: Popup • Sağ tık: Seçenekler)"
                };
                btn.Click += (_, _) =>
                {
                    if (!OpenExtensionUiById(captured.Id, captured.Name, preferPopup: true, anchorEl: btn))
                        ShowQuickToast($"{captured.Name} arka planda aktif çalışıyor");
                };

                var cm = new ContextMenu();
                var mPop = new MenuItem { Header = "Popup Arayüzünü Aç" };
                mPop.Click += (_, _) => OpenExtensionUiById(captured.Id, captured.Name, preferPopup: true, anchorEl: btn);
                cm.Items.Add(mPop);

                var mOpt = new MenuItem { Header = "Ayarlar Sayfasını Aç" };
                mOpt.Click += (_, _) => OpenExtensionUiById(captured.Id, captured.Name, preferPopup: false);
                cm.Items.Add(mOpt);

                cm.Items.Add(new Separator());
                var mMgr = new MenuItem { Header = "Eklenti Merkezini Aç" };
                mMgr.Click += (_, _) => OpenExtensions_Click(this, new RoutedEventArgs());
                cm.Items.Add(mMgr);

                var mRem = new MenuItem { Header = "Eklentiyi Kaldır" };
                mRem.Click += async (_, _) =>
                {
                    var (_, msg) = await tab.RemoveExtensionAsync(captured);
                    ShowQuickToast(msg);
                    await RefreshExtensionsToolbarAsync();
                };
                cm.Items.Add(mRem);
                btn.ContextMenu = cm;

                ExtensionsToolbarHost.Children.Add(btn);
            }
        }
        catch { }
    }

    private void UpdateZoomPill()
    {
        var tab = ActiveTab;
        if (tab == null) return;
        int pct = (int)Math.Round(tab.ZoomFactor * 100);
        ZoomPillBtn.Visibility = pct == 100 ? Visibility.Collapsed : Visibility.Visible;
        ZoomPillBtn.Content = $"%{pct}";
    }

    private void TabStripScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _tabs.Count > 1)
        {
            int next = e.Delta < 0
                ? (_activeIndex + 1) % _tabs.Count
                : (_activeIndex - 1 + _tabs.Count) % _tabs.Count;
            SwitchToTab(next);
            e.Handled = true;
            return;
        }
        if (TabStripScroll.ScrollableWidth > 0)
        {
            TabStripScroll.ScrollToHorizontalOffset(TabStripScroll.HorizontalOffset - e.Delta * 0.65);
            e.Handled = true;
        }
    }

    private void SetActiveTabZoom(double factor)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        tab.SetZoom(factor);
        UpdateZoomPill();
        if (!IsPrivate && Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http"))
        {
            var host = u.Host.ToLowerInvariant();
            int pct = (int)Math.Round(tab.ZoomFactor * 100);
            if (pct == 100)
            {
                if (App.Settings.Data.SiteProfiles.TryGetValue(host, out var sp))
                {
                    sp.ZoomPercent = null;
                    if (sp.IsDefault()) App.Settings.Data.SiteProfiles.Remove(host);
                    App.Settings.Save();
                }
            }
            else
            {
                if (!App.Settings.Data.SiteProfiles.TryGetValue(host, out var sp))
                {
                    sp = new SiteProfileRule();
                    App.Settings.Data.SiteProfiles[host] = sp;
                }
                sp.ZoomPercent = Math.Clamp(pct, 50, 200);
                App.Settings.Save();
            }
        }
    }

    private void ZoomPillBtn_Click(object sender, RoutedEventArgs e) => SetActiveTabZoom(1.0);

    private bool _findCaseSensitive;

    private void OpenFindBar()
    {
        FindBarBorder.Visibility = Visibility.Visible;
        FindBox.Focus();
        FindBox.SelectAll();
        if (!string.IsNullOrWhiteSpace(FindBox.Text) && ActiveTab != null)
            _ = RunFindInPageAsync(backwards: false, stepOnly: false);
    }

    private void UpdateFindStatusLabel(string query, (bool Found, int Current, int Total) res)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            FindStatusLbl.Text = "";
            FindStatusLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
        }
        else if (res.Found)
        {
            FindStatusLbl.Text = $"{res.Current} / {res.Total}";
            FindStatusLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E2E8F0"));
        }
        else
        {
            FindStatusLbl.Text = "0 / 0";
            FindStatusLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F87171"));
        }
    }

    private async Task RunFindInPageAsync(bool backwards, bool stepOnly)
    {
        if (ActiveTab == null) return;
        var q = FindBox.Text;
        if (string.IsNullOrEmpty(q))
        {
            await ActiveTab.ClearFindInPageAsync();
            FindStatusLbl.Text = "";
            return;
        }
        var res = await ActiveTab.FindInPageAsync(q, backwards, _findCaseSensitive, stepOnly);
        UpdateFindStatusLabel(q, res);
    }

    private DispatcherTimer? _findDebounceTimer;

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ActiveTab == null) return;
        if (_findDebounceTimer == null)
        {
            _findDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _findDebounceTimer.Tick += async (_, _) =>
            {
                _findDebounceTimer.Stop();
                try { await RunFindInPageAsync(backwards: false, stepOnly: false); }
                catch { }
            };
        }
        _findDebounceTimer.Stop();
        _findDebounceTimer.Start();
    }
    private async void FindCase_Click(object sender, RoutedEventArgs e)
    {
        _findCaseSensitive = !_findCaseSensitive;
        FindCaseBtn.Background = _findCaseSensitive
            ? (Brush)FindResource("Accent1Brush")
            : Brushes.Transparent;
        FindCaseBtn.Foreground = _findCaseSensitive ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
        try { await RunFindInPageAsync(backwards: false, stepOnly: false); } catch { }
    }
    private async void FindNext_Click(object sender, RoutedEventArgs e)
    {
        try { await RunFindInPageAsync(backwards: false, stepOnly: true); } catch { }
    }
    private async void FindPrev_Click(object sender, RoutedEventArgs e)
    {
        try { await RunFindInPageAsync(backwards: true, stepOnly: true); } catch { }
    }
    private void FindClose_Click(object sender, RoutedEventArgs e)
    {
        _findDebounceTimer?.Stop();
        FindBarBorder.Visibility = Visibility.Collapsed;
        FindStatusLbl.Text = "";
        if (ActiveTab != null) _ = ActiveTab.ClearFindInPageAsync();
    }
    private async void FindBox_KeyDown(object sender, KeyEventArgs e)
    {
        try
        {
            if (e.Key == Key.Escape) { e.Handled = true; FindClose_Click(sender, e); }
            else if (e.Key == Key.Enter && ActiveTab != null)
            {
                e.Handled = true;
                await RunFindInPageAsync(backwards: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), stepOnly: true);
            }
            else if (e.Key == Key.F3 && ActiveTab != null)
            {
                e.Handled = true;
                await RunFindInPageAsync(backwards: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), stepOnly: true);
            }
        }
        catch { }
    }

    private bool _translateLangInit;

    private void OnTabTranslationStateChanged(BrowserTab tab)
    {
        if (tab == ActiveTab) UpdateTranslateButton();
    }

    private void OnTabAudioStateChanged(BrowserTab tab)
    {
        RebuildTabStrips();
        PushMediaStateToNewTabs();
    }

    private void OnTabAutoReloadChanged(BrowserTab tab) => RebuildTabStrips();

    private void SecurityIcon_Click(object sender, MouseButtonEventArgs e) => OpenSiteProfileForActiveTab();

    private void OpenSiteProfileForActiveTab()
    {
        if (ActiveTab == null || !Uri.TryCreate(ActiveTab.CurrentUrl, UriKind.Absolute, out var u) ||
            !u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;
        var win = new SiteProfileWindow(u.Host, u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase), ActiveTab, () =>
        {
            UpdateZoomPill();
            UpdateVolumeButton();
        }) { Owner = this };
        win.ShowDialog();
    }

    private void DetachTabToNewWindow(int idx)
    {
        if (idx < 0 || idx >= _tabs.Count || _tabs.Count <= 1) return;
        var liveTab = ReleaseLiveTab(idx);
        if (liveTab == null) return;
        var win = new MainWindow(isPrivate: IsPrivate, adoptedTab: liveTab);
        win.Show();
    }

    private async void OnTabContextActionRequested(BrowserTab tab, string action, string payload)
    {
        try
        {
            if (action.StartsWith("open_in_container|", StringComparison.Ordinal))
            {
                var cName = action["open_in_container|".Length..];
                if (!string.IsNullOrWhiteSpace(payload))
                {
                    AddNewTab(payload, switchTo: true, containerName: cName);
                    ScheduleSessionSave();
                }
                return;
            }
            switch (action)
            {
                case "split": OpenInSplitView(payload); break;
                case "qr":
                    if (!string.IsNullOrWhiteSpace(payload) && payload.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        new QrShareWindow(payload) { Owner = this }.ShowDialog();
                    break;
                case "translate_page": Translate_Click(this, new RoutedEventArgs()); break;
                case "save_note":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        App.Vault.SaveNote($"Web Notu ({tab.CurrentTitle})", payload, tab.CurrentUrl);
                        App.ActivityLog.Log("UI", "SUCCESS", "Seçili metin Notlar kasasına kaydedildi.");
                    }
                    break;
                case "pin_clip":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        App.ClipboardHistory.AddEntry(payload);
                        var entry = App.ClipboardHistory.Items.FirstOrDefault(x => x.Text == payload);
                        if (entry != null && !entry.Pinned) App.ClipboardHistory.TogglePin(entry.Id);
                        try { Clipboard.SetText(payload); } catch { }
                    }
                    break;
                case "frame_capture": await CaptureActiveVideoFrameAsync(); break;
                case "viewport_screenshot": await OpenScreenshotStudioAsync(fullPage: false); break;
                case "full_screenshot": FullPageScreenshot_Click(this, new RoutedEventArgs()); break;
                case "snip": await OpenSnipAnnotateAsync(); break;
                case "open_private":
                    if (!string.IsNullOrWhiteSpace(payload))
                        new MainWindow(isPrivate: true, initialUrl: payload).Show();
                    break;
                case "open_in_pulse":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        var pExe = FindAetherPlayerExe();
                        if (!string.IsNullOrEmpty(pExe))
                        {
                            try { Process.Start(new ProcessStartInfo(pExe, $"\"{payload}\"") { WorkingDirectory = Path.GetDirectoryName(pExe) ?? "", UseShellExecute = true }); } catch { }
                            ShowQuickToast("▸ Aether Pulse ile açılıyor...");
                        }
                        else ShowQuickToast("Aether Pulse kurulu değil (Setup ile kurabilirsin).");
                    }
                    break;
                case "download_in_mc":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        MediaCenterPane.Visibility = Visibility.Visible;
                        ManualVideoUrlBox.Text = payload;
                        MediaTabs.SelectedIndex = 0;
                        ShowQuickToast("↓ Bağlantı Medya Merkezi'ne aktarıldı.");
                    }
                    break;
                case "copy_image_data":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        try
                        {
                            using var hc = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                            var bytes = await hc.GetByteArrayAsync(payload);
                            using var ms = new MemoryStream(bytes);
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            Clipboard.SetImage(bmp);
                            ShowQuickToast("▤ Görsel panoya kopyalandı.");
                        }
                        catch
                        {
                            try { Clipboard.SetText(payload); } catch { }
                            ShowQuickToast("↗ Görsel bağlantısı panoya kopyalandı.");
                        }
                    }
                    break;
                case "site_profile": OpenSiteProfileForActiveTab(); break;
                case "force_dark": ToggleForceDarkForActiveSite(); break;
                case "clipboard_history": OpenClipboardHistory(); break;
                case "task_manager": OpenTaskManager(); break;
                case "save_offline": await SaveActivePageOfflineAsync(); break;
                case "download_image":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        var ext = payload.Contains(".png", StringComparison.OrdinalIgnoreCase) ? ".png"
                                : payload.Contains(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp"
                                : payload.Contains(".gif", StringComparison.OrdinalIgnoreCase) ? ".gif" : ".jpg";
                        _downloads.StartDirectFileDownload(payload, $"Gorsel_{DateTime.Now:HHmmss}", "Görsel", tab.CurrentUrl, App.Settings.Data.DownloadsDir);
                    }
                    break;
                case "maps_clean_snap":
                case "maps_clean_edit":
                {
                    var pngBytes = await tab.CaptureCleanGoogleMapsPngAsync();
                    if (pngBytes == null || pngBytes.Length < 100)
                    {
                        ShowQuickToast("Harita görüntüsü yakalanamadı.");
                        break;
                    }
                    var place = string.IsNullOrWhiteSpace(payload) ? "GoogleMaps" : payload.Replace(" - Google Maps", "").Replace(" - Google Haritalar", "").Trim();
                    BitmapImage? snapBmp = null;
                    try
                    {
                        using var ms = new MemoryStream(pngBytes);
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        snapBmp = bmp;
                    }
                    catch { }

                    if (action == "maps_clean_edit" && snapBmp != null)
                    {
                        new ScreenshotStudioWindow(snapBmp, place) { Owner = this }.Show();
                        break;
                    }
                    foreach (var ch in Path.GetInvalidFileNameChars()) place = place.Replace(ch, '_');
                    if (place.Length > 48) place = place[..48].Trim();
                    var fileName = $"{place}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
                    var outDir = App.Settings.ResolveDownloadDirForFile(fileName);
                    Directory.CreateDirectory(outDir);
                    var fullPath = Path.Combine(outDir, fileName);
                    await File.WriteAllBytesAsync(fullPath, pngBytes);
                    if (snapBmp != null)
                        try { Clipboard.SetImage(snapBmp); } catch { }
                    ShowQuickToast($"◎ Harita kaydedildi + panoya kopyalandı: {fileName}", 3200);
                    break;
                }
                case "maps_download_hd":
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        try
                        {
                            using var jdoc = JsonDocument.Parse(payload);
                            var jroot = jdoc.RootElement;
                            var place = jroot.TryGetProperty("place", out var pp) ? (pp.GetString() ?? "GoogleMaps") : "GoogleMaps";
                            foreach (var ch in Path.GetInvalidFileNameChars()) place = place.Replace(ch, '_');
                            if (place.Length > 42) place = place[..42].Trim();
                            var outDir = App.Settings.ResolveDownloadDirForFile("maps.jpg");
                            Directory.CreateDirectory(outDir);
                            int count = 0;
                            if (jroot.TryGetProperty("urls", out var arr) && arr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in arr.EnumerateArray())
                                {
                                    var u = item.GetString();
                                    if (string.IsNullOrWhiteSpace(u) || !u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                                    count++;
                                    _downloads.StartDirectFileDownload(u, $"{place}_HD_{DateTime.Now:HHmmss}_{count}.jpg", "Görsel", tab.CurrentUrl, outDir);
                                }
                            }
                            if (count > 0)
                                ShowQuickToast($"▭ {count} orijinal HD görsel indiriliyor → {Path.GetFileName(outDir)}", 3000);
                        }
                        catch { }
                    }
                    break;
            }
        }
        catch (Exception ex) { App.LogError("ContextAction", ex); }
    }

    private void ExecuteAgentCommand(BrowserAgentCommand cmd)
    {
        try
        {
            var dummy = new RoutedEventArgs();
            switch (cmd.Action)
            {
                case "open_url":
                    if (!string.IsNullOrWhiteSpace(cmd.Target))
                        AddNewTab(cmd.Target, switchTo: true);
                    break;
                case "search":
                    if (!string.IsNullOrWhiteSpace(cmd.Target))
                        AddNewTab(App.Settings.BuildSearchUrl(cmd.Target), switchTo: true);
                    break;
                case "open_extension":
                    OpenExtensionByVoice(cmd.Target);
                    break;
                case "summarize_page":
                    OpenAiSidePanelWithSummary();
                    break;
                case "set_timer":
                    {
                        var parts = cmd.Target.Split('|', 2);
                        if (parts.Length >= 1 && int.TryParse(parts[0], out int secs) && secs > 0)
                        {
                            string lbl = parts.Length > 1 ? parts[1] : "Zamanlayıcı";
                            AssistantPowerTools.ScheduleReminder(TimeSpan.FromSeconds(secs), lbl, msg =>
                            {
                                Dispatcher.BeginInvoke(() =>
                                    MessageBox.Show(this, $"Süre doldu: {msg}", "Aether Hatırlatıcı", MessageBoxButton.OK, MessageBoxImage.Information));
                            });
                        }
                    }
                    break;
                case "tab_list":
                    {
                        var lines = _tabs.Select((t, i) => $"{i + 1}. {(string.IsNullOrWhiteSpace(t.CurrentTitle) ? t.CurrentUrl : t.CurrentTitle)}");
                        MessageBox.Show(this, string.Join("\n", lines), $"Açık Sekmeler ({_tabs.Count})");
                    }
                    break;
                case "tab_focus":
                    {
                        int idx = _tabs.FindIndex(t =>
                            (t.CurrentTitle?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true) ||
                            (t.CurrentUrl?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true));
                        if (idx >= 0) SwitchToTab(idx);
                    }
                    break;
                case "tab_close":
                    {
                        int idx = _tabs.FindIndex(t =>
                            !t.IsPinned &&
                            ((t.CurrentTitle?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true) ||
                             (t.CurrentUrl?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true)));
                        if (idx >= 0) CloseTab(idx);
                    }
                    break;
                case "tab_mute":
                    {
                        var mt = _tabs.FirstOrDefault(t =>
                            (t.CurrentTitle?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true) ||
                            (t.CurrentUrl?.Contains(cmd.Target, StringComparison.OrdinalIgnoreCase) == true));
                        if (mt != null) { mt.SetVolume(mt.VolumePercent, !mt.IsMuted); RebuildTabStrips(); UpdateVolumeButton(); }
                    }
                    break;
                case "set_volume":
                    if (ActiveTab != null && int.TryParse(cmd.Target, out int vPct))
                    {
                        ActiveTab.SetVolume(Math.Clamp(vPct, 0, 300), vPct == 0);
                        UpdateVolumeButton();
                    }
                    break;
                case "media_toggle":
                    if ((FindBestMediaTab() ?? ActiveTab) is { } mediaTab) _ = mediaTab.ControlMediaAsync("toggle");
                    break;
                case "media_seek":
                    if (int.TryParse(cmd.Target, out int deltaSec))
                    {
                        var mt = FindBestMediaTab() ?? ActiveTab;
                        var mCore = mt?.SafeCore;
                        if (mCore != null)
                        {
                            _ = mCore.ExecuteScriptAsync(
                                $"(() => {{ const v = document.querySelector('video,audio'); if (v) v.currentTime = Math.max(0, (v.currentTime || 0) + ({deltaSec})); }})()");
                        }
                    }
                    break;
                case "media_speed":
                    if (double.TryParse(cmd.Target, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double spd))
                    {
                        var clamped = Math.Clamp(spd, 0.25, 4.0);
                        var mt = FindBestMediaTab() ?? ActiveTab;
                        var mCore = mt?.SafeCore;
                        if (mCore != null)
                        {
                            _ = mCore.ExecuteScriptAsync(
                                $"(() => {{ document.querySelectorAll('video,audio').forEach(v => v.playbackRate = {clamped.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}); }})()");
                        }
                    }
                    break;
                case "launch_app":
                    try
                    {
                        string tgt = cmd.Target;
                        if (tgt == "folder:downloads") Process.Start(new ProcessStartInfo(App.Settings.Data.DownloadsDir) { UseShellExecute = true });
                        else if (tgt == "folder:frames")
                        {
                            var fd = Path.Combine(App.Settings.Data.DownloadsDir, "Kareler");
                            Directory.CreateDirectory(fd);
                            Process.Start(new ProcessStartInfo(fd) { UseShellExecute = true });
                        }
                        else if (tgt == "folder:desktop") Process.Start(new ProcessStartInfo(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) { UseShellExecute = true });
                        else if (tgt.StartsWith("app:")) Process.Start(new ProcessStartInfo(tgt[4..]) { UseShellExecute = true });
                        else if (tgt.StartsWith("uri:")) Process.Start(new ProcessStartInfo(tgt[4..]) { UseShellExecute = true });
                    }
                    catch { }
                    break;
                case "browser_cmd":
                    switch (cmd.Target)
                    {
                        case "bookmark_add": StarBtn_Click(this, dummy); break;
                        case "new_tab": AddNewTab(App.Settings.WriteSpeedDialHtml(advancePlaylist: true), true); break;
                        case "new_private": new MainWindow(isPrivate: true).Show(); break;
                        case "close_tab": CloseTab(_activeIndex); break;
                        case "reopen_tab": ReopenLastClosedTab(); break;
                        case "go_back": ActiveTab?.GoBack(); break;
                        case "go_forward": ActiveTab?.GoForward(); break;
                        case "reload": ActiveTab?.Reload(); break;
                        case "translate": Translate_Click(this, dummy); break;
                        case "pip": if (ActiveTab != null) _ = ActiveTab.TogglePictureInPictureAsync(); break;
                        case "frame_capture": _ = CaptureActiveVideoFrameAsync(); break;
                        case "full_screenshot": FullPageScreenshot_Click(this, dummy); break;
                        case "split_view": if (ActiveTab != null) OpenInSplitView(ActiveTab.CurrentUrl); break;
                        case "force_dark": ToggleForceDarkForActiveSite(); break;
                        case "mute_toggle":
                            if (ActiveTab != null) { ActiveTab.SetVolume(ActiveTab.VolumePercent, !ActiveTab.IsMuted); RebuildTabStrips(); UpdateVolumeButton(); }
                            break;
                        case "lock": LockBrowser(); break;
                        case "task_manager": OpenTaskManager(); break;
                        case "clipboard_history": OpenClipboardHistory(); break;
                        case "settings": OpenSettingsTab(); break;
                        case "history": OpenHistoryWindow(); break;
                        case "book_reader": OpenOrFocusWindow(() => new BookReaderV2Window()); break;
                        case "pdf_studio": OpenPdfAnnotator(null); break;
                        case "extensions": OpenExtensionsManagerWindow(); break;
                        case "sleep_bg": SleepAllBackgroundTabs(); break;
                        case "fullscreen": if (ActiveTab != null) OnTabFullscreenRequested(ActiveTab, !_isWebFullscreen); break;
                    }
                    break;
            }
            App.ActivityLog.Log("AI", "SUCCESS", $"Sesli komut çalıştırıldı: {cmd.Summary} ({cmd.EngineUsed})");
        }
        catch (Exception ex) { App.LogError("VoiceCommand", ex); }
    }

    private void OpenExtensionByVoice(string extDir)
    {
        try
        {
            // Open extension's options_page / popup html if available, otherwise open Extensions Manager
            var manifestPath = Path.Combine(extDir, "manifest.json");
            if (File.Exists(manifestPath))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
                var r = doc.RootElement;
                string? relPage = null;
                if (r.TryGetProperty("options_page", out var op)) relPage = op.GetString();
                else if (r.TryGetProperty("action", out var act) && act.TryGetProperty("default_popup", out var dp)) relPage = dp.GetString();
                else if (r.TryGetProperty("browser_action", out var ba) && ba.TryGetProperty("default_popup", out var bdp)) relPage = bdp.GetString();
                if (!string.IsNullOrWhiteSpace(relPage))
                {
                    var full = Path.Combine(extDir, relPage.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(full))
                    {
                        AddNewTab(new Uri(full).AbsoluteUri, switchTo: true);
                        return;
                    }
                }
            }
        }
        catch { }
        OpenExtensionsManagerWindow();
    }

    private void OpenExtensionsManagerWindow() => OpenExtensions_Click(this, new RoutedEventArgs());

    private void OpenAiSidePanelWithSummary() => OpenAi_Click(this, new RoutedEventArgs());

    private void OpenTaskManager()
    {
        OpenOrFocusWindow(() => new TaskManagerWindow(
            getTabs: () => _tabs,
            getActiveTab: () => ActiveTab,
            focusTab: t => { int i = _tabs.IndexOf(t); if (i >= 0) SwitchToTab(i); },
            sleepTab: t => { if (t != ActiveTab) { t.SleepTab(); RebuildTabStrips(); } },
            closeTab: t => { int i = _tabs.IndexOf(t); if (i >= 0) CloseTab(i); },
            sleepAllBg: SleepAllBackgroundTabs));
    }

    private void OpenClipboardHistory()
    {
        App.ClipboardHistory.PollClipboard(_isBrowserLocked);
        OpenOrFocusWindow(() => new ClipboardHistoryWindow(App.ClipboardHistory, text =>
        {
            if (ActiveTab != null && !ActiveTab.IsSleeping)
                _ = ActiveTab.InsertTextAsync(text);
        }));
    }

    private async Task<(bool Ok, string Message)> CaptureActiveVideoFrameAsync()
    {
        if (ActiveTab == null || ActiveTab.IsSleeping) return (false, "Aktif sekme yok.");
        var dir = Path.Combine(App.Settings.Data.DownloadsDir, "Kareler");
        var file = Path.Combine(dir, $"{DownloadService.SanitizeName(ActiveTab.CurrentTitle, "Video")}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        var (ok, msg) = await ActiveTab.CaptureVideoFrameAsync(file);
        if (ok)
        {
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(file);
                bmp.EndInit();
                bmp.Freeze();
                Clipboard.SetImage(bmp);
            }
            catch { }
            App.ActivityLog.Log("MEDIA", "SUCCESS", $"Video karesi yakalandı: {file}");
        }
        return (ok, msg);
    }

    private BrowserTab? FindBestMediaTab()
    {
        var allTabs = App.OpenWindows.SelectMany(w => w._tabs).ToList();
        var audible = allTabs.FirstOrDefault(t => !t.IsSleeping && t.IsAudible);
        if (audible != null) return audible;
        return allTabs.FirstOrDefault(t => !t.IsSleeping &&
            (t.CurrentUrl.Contains("youtube.com/watch", StringComparison.OrdinalIgnoreCase) ||
             t.CurrentUrl.Contains("youtube.com/shorts", StringComparison.OrdinalIgnoreCase) ||
             t.CurrentUrl.Contains("music.youtube.com", StringComparison.OrdinalIgnoreCase) ||
             t.CurrentUrl.Contains("twitch.tv/", StringComparison.OrdinalIgnoreCase) ||
             t.CurrentUrl.Contains("spotify.com", StringComparison.OrdinalIgnoreCase)));
    }

    private void PushMediaStateToNewTabs()
    {
        var mediaTab = FindBestMediaTab();
        string title = mediaTab?.CurrentTitle ?? "";
        string host = mediaTab != null && Uri.TryCreate(mediaTab.CurrentUrl, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "";
        bool playing = mediaTab?.IsAudible == true;
        bool muted = mediaTab?.IsMuted == true;
        var js = $"window.__aetherUpdateMediaWidget && window.__aetherUpdateMediaWidget({System.Text.Json.JsonSerializer.Serialize(title)},{System.Text.Json.JsonSerializer.Serialize(host)},{(playing ? "true" : "false")},{(muted ? "true" : "false")});";
        foreach (var w in App.OpenWindows)
        {
            foreach (var t in w._tabs)
            {
                var core = t.SafeCore;
                if (!t.IsSleeping && core != null && t.CurrentUrl.EndsWith("newtab.html", StringComparison.OrdinalIgnoreCase))
                    _ = core.ExecuteScriptAsync(js);
            }
        }
    }

    private UIElement BuildLiveAudioWave(BrowserTab tab)
    {
        var wave = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            ToolTip = "Ses çalıyor — sessize almak için tıkla"
        };
        var accent = (Brush)Application.Current.Resources["AccentBrightBrush"];
        double[] mins = [3, 4, 3];
        double[] maxs = [12, 13, 10];
        int[] durs = [380, 290, 440];
        for (int b = 0; b < 3; b++)
        {
            var bar = new Border
            {
                Width = 2.2,
                Height = mins[b],
                Background = accent,
                CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 1.5, 0)
            };
            var anim = new System.Windows.Media.Animation.DoubleAnimation(mins[b], maxs[b], TimeSpan.FromMilliseconds(durs[b]))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            bar.BeginAnimation(FrameworkElement.HeightProperty, anim);
            wave.Children.Add(bar);
        }
        wave.MouseLeftButtonDown += (_, e) =>
        {
            tab.SetVolume(tab.VolumePercent, !tab.IsMuted);
            RebuildTabStrips();
            UpdateVolumeButton();
            e.Handled = true;
        };
        return wave;
    }

    private void OnTabAetherDmDownloadRequested(BrowserTab tab, string rawJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            string url = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
            string audioUrl = root.TryGetProperty("audioUrl", out var ap) ? (ap.GetString() ?? "") : "";
            string rawPlaylist = root.TryGetProperty("rawPlaylistText", out var rp) ? (rp.GetString() ?? "") : "";
            string filename = root.TryGetProperty("filename", out var fp) ? (fp.GetString() ?? "Video") : "Video";
            string category = root.TryGetProperty("category", out var cp) ? (cp.GetString() ?? "Video") : "Video";
            string referer = root.TryGetProperty("referer", out var refp) ? (refp.GetString() ?? "") : "";
            string pageUrl = root.TryGetProperty("pageUrl", out var pgp) ? (pgp.GetString() ?? "") : "";
            bool isHls = root.TryGetProperty("isHls", out var hp) && hp.GetBoolean();

            var effectiveReferer = !string.IsNullOrWhiteSpace(referer) ? referer : pageUrl;
            var cleanTitle = Path.GetFileNameWithoutExtension(filename);
            if (string.IsNullOrWhiteSpace(cleanTitle)) cleanTitle = "AetherVideo";

            if (!string.IsNullOrWhiteSpace(rawPlaylist) && rawPlaylist.TrimStart().StartsWith("#EXTM3U"))
            {
                var tmpDir = Path.Combine(Path.GetTempPath(), "AetherDM_Playlists");
                Directory.CreateDirectory(tmpDir);
                var tmpFile = Path.Combine(tmpDir, $"pl_{DateTime.Now:HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.m3u8");
                File.WriteAllText(tmpFile, rawPlaylist);
                _downloads.StartVideoDownload(tmpFile, cleanTitle, effectiveReferer);
                ShowQuickToast($"↓ AetherDM -> FFmpeg/yt-dlp ile tek dosya indiriliyor: {cleanTitle}", 3200);
                return;
            }

            if (string.IsNullOrWhiteSpace(url)) return;

            if (!string.IsNullOrWhiteSpace(audioUrl) && !audioUrl.Equals(url, StringComparison.OrdinalIgnoreCase))
            {
                _downloads.StartMuxedAvDownload(url, audioUrl, cleanTitle, effectiveReferer);
                ShowQuickToast($"↓ AetherDM -> Video + Ses tek MP4 birleştiriliyor: {cleanTitle}", 3200);
            }
            else if (isHls || category.Equals("HLS", StringComparison.OrdinalIgnoreCase) || category.Equals("DASH", StringComparison.OrdinalIgnoreCase))
            {
                _downloads.StartVideoDownload(url, cleanTitle, effectiveReferer);
                ShowQuickToast($"↓ AetherDM -> Tek dosya video indiriliyor: {cleanTitle}", 3200);
            }
            else
            {
                _downloads.StartDirectFileDownload(url, cleanTitle, category, effectiveReferer);
                ShowQuickToast($"↓ AetherDM -> İndirme başlatıldı: {cleanTitle}", 2800);
            }
        }
        catch (Exception ex)
        {
            ShowQuickToast($"! AetherDM aktarım hatası: {ex.Message}", 3200);
        }
    }

    private string _pendingSaveHost = "";
    private string _pendingSavePassword = "";
    private long _pendingSaveExistingId = -1;
    private bool _pendingSaveRevealed;

    private void OnTabLoginSubmitted(BrowserTab tab, string host, string username, string password)
    {
        if (IsPrivate || tab != ActiveTab) return;
        var d = App.Settings.Data;
        if (!d.OfferSavePasswords) return;
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(password)) return;
        if (d.NeverSavePasswordDomains.Any(x => x.Equals(host, StringComparison.OrdinalIgnoreCase))) return;

        // Check existing vault entries for this site
        var existing = App.Vault.GetVaultEntries(host)
            .FirstOrDefault(e => e.Site.Equals(host, StringComparison.OrdinalIgnoreCase) &&
                                 (string.IsNullOrWhiteSpace(username) || e.Username.Equals(username, StringComparison.OrdinalIgnoreCase)));
        if (existing != null && existing.Password == password)
            return; // Already saved with exact same password — don't bother user!

        _pendingSaveHost = host;
        _pendingSavePassword = password;
        _pendingSaveExistingId = existing?.Id ?? -1;
        _pendingSaveRevealed = false;

        SavePwdTitleLbl.Text = existing != null ? "Kasadaki Şifreyi Güncelle?" : "Şifre Kasasına Kaydet?";
        SavePwdConfirmBtn.Content = existing != null ? "Güncelle" : "Kasaya Kaydet";
        SavePwdSiteLbl.Text = host;
        SavePwdUserBox.Text = !string.IsNullOrWhiteSpace(username) ? username : (existing?.Username ?? "");
        SavePwdMaskLbl.Text = new string('•', Math.Min(16, Math.Max(6, password.Length)));
        SavePwdRevealBtn.Content = "Göster";
        SavePasswordPopup.IsOpen = true;
    }

    private void SavePasswordReveal_Click(object sender, RoutedEventArgs e)
    {
        _pendingSaveRevealed = !_pendingSaveRevealed;
        SavePwdMaskLbl.Text = _pendingSaveRevealed
            ? _pendingSavePassword
            : new string('•', Math.Min(16, Math.Max(6, _pendingSavePassword.Length)));
        SavePwdRevealBtn.Content = _pendingSaveRevealed ? "Gizle" : "Göster";
    }

    private void SavePasswordConfirm_Click(object sender, RoutedEventArgs e)
    {
        SavePasswordPopup.IsOpen = false;
        if (string.IsNullOrWhiteSpace(_pendingSaveHost) || string.IsNullOrWhiteSpace(_pendingSavePassword)) return;
        if (_pendingSaveExistingId > 0)
            App.Vault.DeleteVaultEntry(_pendingSaveExistingId);
        App.Vault.AddVaultEntry(_pendingSaveHost, SavePwdUserBox.Text.Trim(), _pendingSavePassword);
        ShowQuickToast(_pendingSaveExistingId > 0 ? $"'{_pendingSaveHost}' şifresi güncellendi." : $"'{_pendingSaveHost}' Şifre Kasasına kaydedildi.");
        _pendingSaveHost = "";
        _pendingSavePassword = "";
        _pendingSaveExistingId = -1;
    }

    private void SavePasswordDismiss_Click(object sender, RoutedEventArgs e)
    {
        SavePasswordPopup.IsOpen = false;
        _pendingSavePassword = "";
    }

    private void SavePasswordNever_Click(object sender, RoutedEventArgs e)
    {
        SavePasswordPopup.IsOpen = false;
        if (!string.IsNullOrWhiteSpace(_pendingSaveHost) &&
            !App.Settings.Data.NeverSavePasswordDomains.Any(x => x.Equals(_pendingSaveHost, StringComparison.OrdinalIgnoreCase)))
        {
            App.Settings.Data.NeverSavePasswordDomains.Add(_pendingSaveHost);
            App.Settings.Save();
            ShowQuickToast($"'{_pendingSaveHost}' için bir daha sorulmayacak.");
        }
        _pendingSavePassword = "";
    }

    private async void OnTabSelectionActionRequested(BrowserTab tab, string action, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (action == "open_link")
        {
            var url = text.Trim();
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;
            AddNewTab(url, switchTo: true);
        }
        else if (action == "search")
        {
            AddNewTab(App.Settings.BuildSearchUrl(text), switchTo: true);
        }
        else if (action == "note")
        {
            var title = text.Length > 42 ? text[..42] + "…" : text;
            App.Vault.SaveNote($"Alıntı: {title}", $"{text}\n\nKaynak: {tab.CurrentUrl}", tab.CurrentUrl);
            App.ActivityLog.Log("SYS", "SUCCESS", $"Seçili metin notlara kaydedildi: {title}");
            ShowQuickToast("✓ Notlara kaydedildi");
        }
        else if (action == "translate")
        {
            EnsureTranslateComboInitialized();
            TranslatePopup.IsOpen = true;
            QuickTranslateInput.Text = text.Trim();
            await RunQuickTranslateAsync();
        }
    }

    private void UpdateTranslateButton()
    {
        var tab = ActiveTab;
        var style = App.Settings.Data.IconStyle;
        var uiFont = new FontFamily((string.IsNullOrWhiteSpace(App.Settings.Data.FontFamily) ? "Segoe UI" : App.Settings.Data.FontFamily) + ", Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");
        var fluentFont = new FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");

        if (tab == null || !tab.IsTranslated)
        {
            if (style == "fluent")
            {
                TranslateBtn.FontFamily = fluentFont;
                TranslateBtn.Content = "\uE8C1";
            }
            else
            {
                TranslateBtn.FontFamily = uiFont;
                TranslateBtn.Content = style == "minimal" ? "文" : "◎";
            }
            TranslateBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            TranslateBtn.ToolTip = "Yerleşik Sayfa & Metin Çevirmeni (Ctrl+Shift+Y)";
            if (TranslatePopup.IsOpen)
            {
                TranslateStatusLbl.Text = "Hazır";
                RevertTranslateBtn.IsEnabled = false;
            }
            return;
        }

        var code = tab.TranslatedTargetLang.ToUpperInvariant();
        TranslateBtn.FontFamily = uiFont;
        TranslateBtn.Content = code;
        TranslateBtn.Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"];
        var srcName = TranslatorService.GetLanguageDisplay(tab.DetectedSourceLang);
        var dstName = TranslatorService.GetLanguageDisplay(tab.TranslatedTargetLang);
        TranslateBtn.ToolTip = $"Çevrildi: {srcName} → {dstName} ({tab.TranslatedNodeCount} blok)";

        if (TranslatePopup.IsOpen)
        {
            TranslateStatusLbl.Text = tab.TranslatedNodeCount > 0
                ? $"✓ {srcName} → {dstName}"
                : $"Çevriliyor (→ {dstName})...";
            RevertTranslateBtn.IsEnabled = true;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern IntPtr NativeSetFocus(IntPtr hWnd);

    private void FocusTranslatePopupInput()
    {
        try
        {
            var mainHwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (mainHwnd != IntPtr.Zero) NativeSetFocus(mainHwnd);
            if (TranslatePopup.Child != null &&
                PresentationSource.FromVisual(TranslatePopup.Child) is System.Windows.Interop.HwndSource hs &&
                hs.Handle != IntPtr.Zero)
            {
                NativeSetFocus(hs.Handle);
            }
        }
        catch { }

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            if (!TranslatePopup.IsOpen) return;
            QuickTranslateInput.Focus();
            Keyboard.Focus(QuickTranslateInput);
            QuickTranslateInput.CaretIndex = QuickTranslateInput.Text.Length;
        });
    }

    private void TranslatePopup_Opened(object sender, EventArgs e) => FocusTranslatePopupInput();

    private void CloseTranslatePopup_Click(object sender, RoutedEventArgs e) => TranslatePopup.IsOpen = false;

    private void QuickTranslateInput_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Pull Win32 keyboard focus out of WebView2 Chromium child HWND into the Popup TextBox
        if (!QuickTranslateInput.IsKeyboardFocusWithin)
            FocusTranslatePopupInput();
    }

    private bool SelectTranslateLanguageByCode(string code)
    {
        EnsureTranslateComboInitialized();
        for (int i = 0; i < TranslateLangCombo.Items.Count; i++)
        {
            if (TranslateLangCombo.Items[i] is TranslateLanguage tl &&
                string.Equals(tl.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                TranslateLangCombo.SelectedIndex = i;
                return true;
            }
        }
        return false;
    }

    private void EnsureTranslateComboInitialized()
    {
        if (_translateLangInit) return;
        _translateLangInit = true;
        TranslateLangCombo.ItemsSource = TranslatorService.Languages;
        var saved = string.IsNullOrWhiteSpace(App.Settings.Data.TranslateTargetLang) ? "tr" : App.Settings.Data.TranslateTargetLang;
        var idx = TranslatorService.Languages.FindIndex(l => l.Code.Equals(saved, StringComparison.OrdinalIgnoreCase));
        TranslateLangCombo.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private string GetSelectedTranslateLangCode() =>
        TranslateLangCombo.SelectedItem is TranslateLanguage lang ? lang.Code : "tr";

    private async void ReaderModeBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ActiveTab == null) return;
            await ActiveTab.ToggleReaderModeAsync();
            ShowQuickToast("Okuyucu Modu değiştirildi (F9).");
        }
        catch (Exception ex) { App.LogError("ReaderModeBtn_Click", ex); }
    }

    private async void Translate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ActiveTab == null) return;
            EnsureTranslateComboInitialized();

            // Sync host auto-translate checkbox
            string host = Uri.TryCreate(ActiveTab.CurrentUrl, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") ? u.Host : "";
            AlwaysTranslateCheck.IsEnabled = !string.IsNullOrEmpty(host);
            AlwaysTranslateCheck.Content = string.IsNullOrEmpty(host)
                ? "Bu siteyi her zaman otomatik çevir"
                : $"Her zaman otomatik çevir ({host})";
            AlwaysTranslateCheck.IsChecked = !string.IsNullOrEmpty(host) &&
                App.Settings.Data.AlwaysTranslateDomains.Any(d => d.Equals(host, StringComparison.OrdinalIgnoreCase));

            RevertTranslateBtn.IsEnabled = ActiveTab.IsTranslated;
            TranslateStatusLbl.Text = ActiveTab.IsTranslated
                ? $"✓ {TranslatorService.GetLanguageDisplay(ActiveTab.DetectedSourceLang)} → {TranslatorService.GetLanguageDisplay(ActiveTab.TranslatedTargetLang)}"
                : "Hazır";

            TranslatePopup.PlacementTarget = TranslateBtn.IsVisible ? (UIElement)TranslateBtn : OmniboxBorder;
            TranslatePopup.IsOpen = !TranslatePopup.IsOpen;
            if (!TranslatePopup.IsOpen) return;
            FocusTranslatePopupInput();

            // If user highlighted text on the page, auto-fill and translate it immediately!
            var sel = await ActiveTab.GetSelectedTextAsync();
            if (!string.IsNullOrWhiteSpace(sel))
            {
                QuickTranslateInput.Text = sel.Trim();
                await RunQuickTranslateAsync();
            }
        }
        catch (Exception ex) { App.LogError("Translate_Click", ex); }
    }

    private void TranslateLangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_translateLangInit) return;
        var code = GetSelectedTranslateLangCode();
        App.Settings.Data.TranslateTargetLang = code;
        App.Settings.Save();
    }

    private void TranslatePageNow_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab == null) return;
        if (string.IsNullOrWhiteSpace(ActiveTab.CurrentUrl) ||
            ActiveTab.CurrentUrl.StartsWith("aether://", StringComparison.OrdinalIgnoreCase) ||
            ActiveTab.CurrentUrl.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            TranslateStatusLbl.Text = "Dahili sayfalar çevrilemez";
            return;
        }
        var code = GetSelectedTranslateLangCode();
        App.Settings.Data.TranslateTargetLang = code;
        App.Settings.Save();
        ActiveTab.TranslateFullPage(code);
        TranslateStatusLbl.Text = $"Çevriliyor (→ {TranslatorService.GetLanguageDisplay(code)})...";
        RevertTranslateBtn.IsEnabled = true;
        UpdateTranslateButton();
    }

    private void RevertTranslate_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab == null) return;
        ActiveTab.RevertTranslation();
        TranslateStatusLbl.Text = "↩ Orijinal dile dönüldü";
        RevertTranslateBtn.IsEnabled = false;
        UpdateTranslateButton();
    }

    private void AlwaysTranslateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab == null) return;
        if (!Uri.TryCreate(ActiveTab.CurrentUrl, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http")) return;
        var host = u.Host;
        var list = App.Settings.Data.AlwaysTranslateDomains;
        if (AlwaysTranslateCheck.IsChecked == true)
        {
            if (!list.Any(d => d.Equals(host, StringComparison.OrdinalIgnoreCase)))
                list.Add(host);
            if (!ActiveTab.IsTranslated) ActiveTab.TranslateFullPage(GetSelectedTranslateLangCode());
        }
        else
        {
            list.RemoveAll(d => d.Equals(host, StringComparison.OrdinalIgnoreCase));
        }
        App.Settings.Save();
    }

    private async void QuickTranslateNow_Click(object sender, RoutedEventArgs e) => await RunQuickTranslateAsync();

    private void TranslateQuickLang_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string code) return;
        SelectTranslateLanguageByCode(code);
        App.Settings.Data.TranslateTargetLang = code;
        App.Settings.Save();
        if (!string.IsNullOrWhiteSpace(QuickTranslateInput.Text))
            _ = RunQuickTranslateAsync();
        else if (ActiveTab != null && ActiveTab.IsTranslated)
            TranslatePageNow_Click(sender, e);
    }

    private void QuickTranslateInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            TranslatePopup.IsOpen = false;
            return;
        }
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = RunQuickTranslateAsync();
        }
    }

    private void SwapQuickTranslate_Click(object sender, RoutedEventArgs e)
    {
        var outTxt = QuickTranslateOutput.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(outTxt) || outTxt.StartsWith("Çevriliyor")) return;
        QuickTranslateInput.Text = outTxt;
        QuickTranslateOutput.Clear();
        var cur = GetSelectedTranslateLangCode();
        var next = cur == "tr" ? "en" : "tr";
        SelectTranslateLanguageByCode(next);
        App.Settings.Data.TranslateTargetLang = next;
        App.Settings.Save();
        _ = RunQuickTranslateAsync();
    }

    private async Task RunQuickTranslateAsync()
    {
        var input = QuickTranslateInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(input)) return;
        var target = GetSelectedTranslateLangCode();
        QuickTranslateOutput.Text = "Çevriliyor...";
        TranslateStatusLbl.Text = "Çevriliyor...";
        try
        {
            var res = await TranslatorService.TranslateTextAsync(input[..Math.Min(2500, input.Length)], target);
            QuickTranslateOutput.Text = res.TranslatedText;
            var srcLabel = !string.IsNullOrWhiteSpace(res.DetectedLang)
                ? TranslatorService.GetLanguageDisplay(res.DetectedLang)
                : "Otomatik";
            TranslateStatusLbl.Text = $"✓ {srcLabel} → {TranslatorService.GetLanguageDisplay(target)}";
        }
        catch (Exception ex)
        {
            QuickTranslateOutput.Text = $"Çeviri başarısız: {ex.Message}";
            TranslateStatusLbl.Text = "Çeviri hatası";
        }
    }

    private void CopyQuickTranslate_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(QuickTranslateOutput.Text))
        {
            try { Clipboard.SetText(QuickTranslateOutput.Text); TranslateStatusLbl.Text = "▤ Kopyalandı"; }
            catch { }
        }
    }

    private void ClearQuickTranslate_Click(object sender, RoutedEventArgs e)
    {
        QuickTranslateInput.Text = "";
        QuickTranslateOutput.Text = "";
    }

    // ------------------------------------------------------------------
    // v1-Exact 5-Category Media Center + Dedicated Diagnostics Log Window
    // ------------------------------------------------------------------
    private void OpenDiagnosticsLogWindow() => OpenOrFocusWindow(() => new DiagnosticsLogWindow());
    private void OpenDiagnosticsLog_Click(object sender, RoutedEventArgs e) => OpenDiagnosticsLogWindow();

    private void AppendMediaLog(string level, string message, string category = "UI") =>
        App.ActivityLog.Log(category, level, message);

    private bool _suppressMediaSettingsSync;

    private void InitMediaCenterPreferences()
    {
        _suppressMediaSettingsSync = true;
        try
        {
            var d = App.Settings.Data;
            MediaCenterPane.Width = Math.Clamp(d.MediaCenterWidth, 360, 680);
            MediaAutoOpenChk.IsChecked = d.MediaCenterAutoOpenOnDownload;
            MediaCompactCardsChk.IsChecked = d.MediaCenterCompactCards;

            // Sync Video Quality & Subtitle defaults
            for (int i = 0; i < VideoQualityCombo.Items.Count; i++)
            {
                if (VideoQualityCombo.Items[i] is ComboBoxItem ci &&
                    string.Equals(ci.Tag?.ToString(), d.DefaultVideoQuality, StringComparison.OrdinalIgnoreCase))
                {
                    VideoQualityCombo.SelectedIndex = i;
                    break;
                }
            }
            VideoSubsCheck.IsChecked = d.AutoDownloadSubtitles;
            ManhwaCbzCheck.IsChecked = d.ManhwaPackCbz;
            ManhwaDelRawCheck.IsChecked = d.ManhwaDeleteRaw;
            RefreshMediaToolsStatusUi();

            for (int i = 0; i < MediaFragmentsCombo.Items.Count; i++)
            {
                if (MediaFragmentsCombo.Items[i] is ComboBoxItem ci &&
                    int.TryParse(ci.Tag?.ToString(), out int fv) && fv == d.ParallelFragments)
                {
                    MediaFragmentsCombo.SelectedIndex = i;
                    break;
                }
            }
            if (MediaFragmentsCombo.SelectedIndex < 0) MediaFragmentsCombo.SelectedIndex = 2;

            HighlightFilterButtons(StreamFilterRow, _activeStreamFilter);
            HighlightFilterButtons(DownloadCategoryRow, _activeDownloadCategory);
        }
        finally
        {
            _suppressMediaSettingsSync = false;
        }
    }

    private static void HighlightFilterButtons(Panel? container, string activeTag)
    {
        if (container == null) return;
        var accent = (Brush)Application.Current.Resources["AccentBrightBrush"];
        var line = (Brush)Application.Current.Resources["LineBrush"];
        foreach (var child in container.Children)
        {
            if (child is Button b && b.Tag is string tag)
            {
                bool on = tag.Equals(activeTag, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = on ? accent : line;
                b.BorderThickness = new Thickness(on ? 1.3 : 1);
                b.Foreground = on ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            }
        }
    }

    private void MediaQuickSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        MediaQuickSettingsPanel.Visibility = MediaQuickSettingsPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void MediaFragmentsCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressMediaSettingsSync) return;
        if (MediaFragmentsCombo.SelectedItem is ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out int v))
        {
            App.Settings.Data.ParallelFragments = Math.Clamp(v, 4, 16);
            App.Settings.Save();
            ShowQuickToast($"Paralel indirme hızı: {v}×");
        }
    }

    private void MediaQuickSettingChk_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressMediaSettingsSync) return;
        var d = App.Settings.Data;
        d.MediaCenterAutoOpenOnDownload = MediaAutoOpenChk.IsChecked == true;
        d.MediaCenterCompactCards = MediaCompactCardsChk.IsChecked == true;
        App.Settings.Save();
        RefreshCapturedMediaList();
    }

    private void UpdateDownloadsTabBadge()
    {
        int cnt = _downloads.Items.Count;
        TabDownloadsItem.Header = cnt > 0 ? $"↓ İndir ({cnt})" : "↓ İndir";
    }

    private void ClearFinishedDownloads_Click(object sender, RoutedEventArgs e)
    {
        for (int i = _downloads.Items.Count - 1; i >= 0; i--)
        {
            if (_downloads.Items[i].IsDone || _downloads.Items[i].IsError)
                _downloads.Items.RemoveAt(i);
        }
        AppendMediaLog("INFO", "Tamamlanan indirmeler listeden temizlendi.");
    }

    private static void PlayStreamExternally(string url)
    {
        string[] players =
        [
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            @"C:\Program Files (x86)\VideoLAN\VLC\vlc.exe",
            DownloadService.FindTool("mpv.exe") ?? "",
            DownloadService.FindTool("ffplay.exe") ?? ""
        ];
        var exe = players.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
        try
        {
            if (exe != null) Process.Start(new ProcessStartInfo(exe, $"\"{url}\"") { UseShellExecute = false });
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private static (string BadgeText, string BadgeBg, bool IsMaster, int SortRank, string ShortPath) ClassifyCapturedStream(
        CapturedMediaItem m, Dictionary<string, string>? cachedHls, int subCount)
    {
        string shortPath = "";
        try
        {
            if (Uri.TryCreate(m.Url, UriKind.Absolute, out var u))
            {
                var segs = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                shortPath = segs.Length >= 2 ? $".../{segs[^2]}/{segs[^1]}" : (segs.Length == 1 ? $"/{segs[0]}" : u.Host);
            }
        }
        catch { }

        if (m.StreamType == "HLS")
        {
            var low = (m.Url ?? "").ToLowerInvariant();
            bool cachedIsMaster = cachedHls != null && !string.IsNullOrEmpty(m.Url) &&
                                  cachedHls.TryGetValue(m.Url, out var body) &&
                                  body.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase);
            bool looksAudio = low.Contains("audio") || low.Contains("/aud/") || low.Contains("_a_") || low.Contains("sound");
            bool looksSub = low.Contains("subtitle") || low.Contains("/sub/") || low.Contains("caption");
            bool looksMaster = cachedIsMaster ||
                               (!looksAudio && !looksSub && (low.Contains("master") || low.Contains("playlist") || low.Contains("manifest")));

            if (looksMaster)
            {
                var subTag = subCount > 0 ? $"Video+Ses+{subCount} Altyazı" : "Video+Ses";
                return ($"★ ANA ({subTag})", "#7C3AED", true, 0, shortPath);
            }
            if (looksAudio)
                return ("HLS SES", "#9D174D", false, 3, shortPath);
            if (looksSub)
                return ("HLS ALTYAZI", "#6B21A8", false, 4, shortPath);

            var resMatch = System.Text.RegularExpressions.Regex.Match(low, @"(2160|1440|1080|720|480|360)p?");
            var resTag = resMatch.Success ? $"HLS {resMatch.Groups[1].Value}p" : "HLS VİDEO";
            return (resTag, "#166534", false, 1, shortPath);
        }

        var defaultBg = m.StreamType switch
        {
            "DASH" => "#1E40AF",
            "SUB" => "#6B21A8",
            "AUDIO" => "#9D174D",
            "EBOOK" => "#92400E",
            _ => "#334155"
        };
        return (m.StreamType, defaultBg, false, 2, shortPath);
    }

    private Border BuildStreamCard(CapturedMediaItem m, bool isAudio = false)
    {
        var curTab = ActiveTab;
        var cachedHls = curTab?.GetCachedHlsPlaylistsSnapshot();
        int subCount = curTab?.CapturedVideos.Count(v => v.StreamType == "SUB") ?? 0;
        var (badgeText, badgeBg, isMaster, _, shortPath) = ClassifyCapturedStream(m, cachedHls, subCount);

        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBrush"],
            BorderBrush = isMaster
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A78BFA"))
                : (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(isMaster ? 1.5 : 1),
            CornerRadius = new CornerRadius(9),
            Padding = App.Settings.Data.MediaCenterCompactCards ? new Thickness(8, 5, 8, 5) : new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, App.Settings.Data.MediaCenterCompactCards ? 4 : 6)
        };
        var sp = new StackPanel();
        var row1 = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var badge = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(badgeBg)),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 0, 6, 0),
            Child = new TextBlock { Text = badgeText, Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold }
        };
        DockPanel.SetDock(badge, Dock.Left);
        row1.Children.Add(badge);
        row1.Children.Add(new TextBlock
        {
            Text = (string.IsNullOrWhiteSpace(m.Title) ? m.Url : m.Title) + (m.SizeBytes > 0 ? $"  •  {DownloadService.FormatBytes(m.SizeBytes)}" : ""),
            FontWeight = FontWeights.SemiBold, FontSize = 11.5, Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = m.Url
        });
        sp.Children.Add(row1);

        if (!string.IsNullOrWhiteSpace(shortPath))
        {
            sp.Children.Add(new TextBlock
            {
                Text = shortPath,
                FontSize = 10,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 5),
                ToolTip = m.Url
            });
        }

        var row2 = new StackPanel { Orientation = Orientation.Horizontal };
        ComboBox? hlsQualCombo = null;
        if (!isAudio && m.StreamType is "HLS" or "DASH")
        {
            hlsQualCombo = new ComboBox
            {
                Width = 72,
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 5, 0),
                SelectedIndex = 0,
                ToolTip = "İndirme çözünürlüğü"
            };
            hlsQualCombo.Items.Add(new ComboBoxItem { Content = "En İyi", Tag = "0" });
            hlsQualCombo.Items.Add(new ComboBoxItem { Content = "1080p", Tag = "1080" });
            hlsQualCombo.Items.Add(new ComboBoxItem { Content = "720p", Tag = "720" });
            hlsQualCombo.Items.Add(new ComboBoxItem { Content = "480p", Tag = "480" });
            row2.Children.Add(hlsQualCombo);
        }
        var dlBtn = new Button
        {
            Content = isAudio ? "Ses İndir" : (m.StreamType is "SUB" or "EBOOK" ? "Dosya İndir" : (isMaster ? (subCount > 0 ? "★ Tam İndir" : "★ Videoyu İndir") : "MP4 İndir")),
            ToolTip = isMaster ? "Video, tüm ses kanalları ve tüm altyazıları tek dosyada indir" : null,
            Style = (Style)Application.Current.Resources["PillButton"],
            Padding = new Thickness(9, 3, 9, 3), FontSize = 11, Margin = new Thickness(0, 0, 5, 0)
        };
        dlBtn.Click += async (_, _) =>
        {
            var tab = ActiveTab;
            var cookies = tab != null ? await tab.GetCookieHeaderAsync(m.Url) : "";
            var ua = tab?.GetEffectiveUserAgent() ?? AetherV2.Core.Idm.IdmHttp.DefaultUserAgent;
            int targetH = int.TryParse((hlsQualCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var th) ? th : 0;
            var ctx = new AetherV2.Core.Idm.IdmRequestContext
            {
                Url = m.Url,
                Referer = string.IsNullOrWhiteSpace(m.Referer) ? (tab?.CurrentUrl ?? m.Url) : m.Referer,
                UserAgent = ua,
                Cookie = cookies,
                CookieHost = AetherV2.Core.Idm.IdmRequestContext.HostOf(m.Url),
                BrowserFetchAsync = tab != null ? (u, ct) => tab.FetchBytesViaBrowserAsync(u, ct) : null,
                PreferredSubLangs = string.IsNullOrWhiteSpace(App.Settings.Data.SubtitleLangs) ? "tr,en" : App.Settings.Data.SubtitleLangs,
                IncludeSubtitles = true
            };
            if (!string.IsNullOrWhiteSpace(m.Origin))
                ctx.ExtraHeaders["Origin"] = m.Origin;
            if (tab != null)
            {
                foreach (var kv in tab.GetCachedHlsPlaylistsSnapshot())
                    ctx.CachedPlaylists[kv.Key] = kv.Value;
                var cachedSubs = tab.GetCachedSubtitlesSnapshot();
                foreach (var kv in cachedSubs)
                    ctx.CachedSubtitles[kv.Key] = kv.Value;
                foreach (var sub in tab.CapturedVideos.Where(v => v.StreamType == "SUB"))
                {
                    if (!string.IsNullOrWhiteSpace(sub.Url) && !ctx.SubtitleCandidates.Any(x => x.Url.Equals(sub.Url, StringComparison.OrdinalIgnoreCase)))
                    {
                        var subCookie = await tab.GetCookieHeaderAsync(sub.Url);
                        cachedSubs.TryGetValue(sub.Url, out var rawSubBytes);
                        ctx.SubtitleCandidates.Add(new AetherV2.Core.Idm.IdmSubtitleCandidate(
                            Url: sub.Url,
                            Label: sub.Title,
                            Language: "",
                            Referer: string.IsNullOrWhiteSpace(sub.Referer) ? ctx.Referer : sub.Referer,
                            Origin: sub.Origin ?? "",
                            Cookie: subCookie,
                            CachedBytes: rawSubBytes));
                    }
                }
            }
            if (m.StreamType is "EBOOK" or "SUB" or "MP4" or "WEBM" or "MEDIA" && !isAudio)
                _downloads.StartIdmDirectDownload(ctx, m.Title, m.StreamType);
            else if (m.StreamType == "HLS" && !isAudio)
                _downloads.StartIdmHlsDownload(ctx, m.Title, targetHeight: targetH);
            else if (isAudio && m.StreamType == "AUDIO")
                _downloads.StartIdmDirectDownload(ctx, m.Title, "AUDIO");
            else
                _downloads.StartVideoDownload(m.Url, m.Title, ctx.Referer, audioOnly: isAudio || m.StreamType == "AUDIO",
                    quality: targetH > 0 ? targetH.ToString() : "best", extraCookie: cookies, extraUserAgent: ua, capturedSubCtx: ctx);
            MediaTabs.SelectedIndex = 4;
        };
        row2.Children.Add(dlBtn);

        if (!isAudio && m.StreamType is not ("SUB" or "EBOOK" or "AUDIO"))
        {
            var mp3Btn = new Button
            {
                Content = "♪ MP3",
                ToolTip = "Bu video akışından yalnızca sesi (MP3) indir",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(0, 0, 5, 0)
            };
            mp3Btn.Click += async (_, _) =>
            {
                var tab = ActiveTab;
                if (m.StreamType == "HLS")
                {
                    var cookies = tab != null ? await tab.GetCookieHeaderAsync(m.Url) : "";
                    var ctx = new AetherV2.Core.Idm.IdmRequestContext
                    {
                        Url = m.Url,
                        Referer = string.IsNullOrWhiteSpace(m.Referer) ? (tab?.CurrentUrl ?? m.Url) : m.Referer,
                        UserAgent = tab?.GetEffectiveUserAgent() ?? AetherV2.Core.Idm.IdmHttp.DefaultUserAgent,
                        Cookie = cookies,
                        CookieHost = AetherV2.Core.Idm.IdmRequestContext.HostOf(m.Url),
                        BrowserFetchAsync = tab != null ? (u, ct) => tab.FetchBytesViaBrowserAsync(u, ct) : null,
                        IncludeSubtitles = false
                    };
                    if (!string.IsNullOrWhiteSpace(m.Origin))
                        ctx.ExtraHeaders["Origin"] = m.Origin;
                    if (tab != null)
                        foreach (var kv in tab.GetCachedHlsPlaylistsSnapshot())
                            ctx.CachedPlaylists[kv.Key] = kv.Value;
                    _downloads.StartIdmHlsDownload(ctx, m.Title, targetHeight: 0, audioOnly: true);
                }
                else
                {
                    _downloads.StartVideoDownload(m.Url, m.Title, m.Referer, audioOnly: true);
                }
                MediaTabs.SelectedIndex = 4;
                AppendMediaLog("INFO", "Sadece ses (MP3) indirmesi başlatıldı.");
            };
            row2.Children.Add(mp3Btn);
        }

        if (m.StreamType is not ("SUB" or "EBOOK"))
        {
            var playBtn = new Button
            {
                Content = "▸ İzle", ToolTip = "Harici oynatıcıda (VLC / mpv / ffplay) aç",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(0, 0, 5, 0)
            };
            playBtn.Click += (_, _) => { PlayStreamExternally(m.Url); AppendMediaLog("INFO", "Harici oynatıcı başlatıldı."); };
            row2.Children.Add(playBtn);
        }

        var copyBtn = new Button
        {
            Content = "Kopyala",
            Style = (Style)Application.Current.Resources["PillButton"],
            Padding = new Thickness(8, 3, 8, 3), FontSize = 11
        };
        copyBtn.Click += (_, _) =>
        {
            try { Clipboard.SetText(m.Url); } catch { }
            AppendMediaLog("INFO", "Akış URL panoya kopyalandı.");
            ShowQuickToast("Akış bağlantısı kopyalandı");
        };
        row2.Children.Add(copyBtn);

        sp.Children.Add(row2);
        card.Child = sp;
        return card;
    }

    private string _activeStreamFilter = "ALL";
    private string _activeDownloadCategory = "ALL";

    private void SyncDownloadsBadgeAndFilter()
    {
        UpdateDownloadsTabBadge();
        ApplyDownloadsFilter();
    }

    private void StreamFilterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            _activeStreamFilter = tag;
            HighlightFilterButtons(StreamFilterRow, _activeStreamFilter);
            RefreshCapturedMediaList();
        }
    }

    private void StreamSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshCapturedMediaList();

    private void DownloadCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            _activeDownloadCategory = tag;
            HighlightFilterButtons(DownloadCategoryRow, _activeDownloadCategory);
            ApplyDownloadsFilter();
        }
    }

    private void DownloadsSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyDownloadsFilter();

    private void ApplyDownloadsFilter()
    {
        try
        {
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(_downloads.Items);
            if (view == null) return;
            var q = (DownloadsSearchBox?.Text ?? "").Trim();
            view.Filter = obj =>
            {
                if (obj is not DownloadItem di) return false;
                if (_activeDownloadCategory != "ALL" &&
                    !di.DisplayCategory.Equals(_activeDownloadCategory, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!string.IsNullOrEmpty(q) &&
                    !di.Title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !di.DisplayCategory.Contains(q, StringComparison.OrdinalIgnoreCase))
                    return false;
                return true;
            };
            view.Refresh();
        }
        catch { }
    }

    private static readonly HashSet<string> AetherPlayerExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".webm", ".avi", ".mov", ".ts", ".m2ts", ".flv", ".wmv", ".m4v",
        ".mp3", ".flac", ".wav", ".ogg", ".opus", ".m4a", ".aac"
    };

    private static string? FindAetherPlayerExe()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        [
            Path.Combine(local, "AetherPlayer", "AetherPlayer.exe"),
            Path.Combine(AppContext.BaseDirectory, "AetherPlayer", "AetherPlayer.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity", "scratch", "aether_player", "bin", "Release", "net9.0-windows", "win-x64", "AetherPlayer.exe")
        ];
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }

    private void ApplyInstalledComponentVisibility()
    {
        try
        {
            var cfgPath = Path.Combine(AppContext.BaseDirectory, "components.json");
            if (!File.Exists(cfgPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
            var r = doc.RootElement;
            if (SidebarBookReaderBtn != null && r.TryGetProperty("bookReader", out var br) && br.ValueKind == JsonValueKind.False)
                SidebarBookReaderBtn.Visibility = Visibility.Collapsed;
            if (SidebarMediaPlayerBtn != null && r.TryGetProperty("mediaPlayer", out var mp) && mp.ValueKind == JsonValueKind.False)
                SidebarMediaPlayerBtn.Visibility = Visibility.Collapsed;
        }
        catch { }
    }

    private void OpenAetherPlayer_Click(object sender, RoutedEventArgs e)
    {
        var exe = FindAetherPlayerExe();
        if (!string.IsNullOrEmpty(exe))
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe)
                {
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                    UseShellExecute = true
                });
                return;
            }
            catch { }
        }
        ShowQuickToast("Aether Media Player kurulu değil (Setup sihirbazından seçerek kurabilirsin).");
    }

    private void DownloadItemOpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not DownloadItem di) return;
        if (App.Settings.Data.OpenDownloadsInAetherPlayer &&
            !string.IsNullOrWhiteSpace(di.OutputPath) &&
            File.Exists(di.OutputPath) &&
            AetherPlayerExts.Contains(Path.GetExtension(di.OutputPath)))
        {
            var playerExe = FindAetherPlayerExe();
            if (!string.IsNullOrEmpty(playerExe))
            {
                try
                {
                    var safeTitle = (di.Title ?? "").Replace("\"", "");
                    Process.Start(new ProcessStartInfo(playerExe, $"\"{di.OutputPath}\" --title=\"{safeTitle}\"")
                    {
                        WorkingDirectory = Path.GetDirectoryName(playerExe) ?? "",
                        UseShellExecute = true
                    });
                    return;
                }
                catch { }
            }
        }
        di.OpenFile();
    }

    private void MediaCenterResizeThumb_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        MediaCenterPane.Width = Math.Clamp(MediaCenterPane.Width - e.HorizontalChange, 360, 680);
    }

    private void MediaCenterResizeThumb_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        App.Settings.Data.MediaCenterWidth = (int)Math.Round(MediaCenterPane.Width);
        App.Settings.Save();
        ActiveTab?.SyncViewportBounds();
    }

    private static TextBlock MakeCategorySubHeader(string title) => new()
    {
        Text = title,
        Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(2, 6, 0, 3)
    };

    private static bool IsKnownVideoPlatformUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
        var u = url.ToLowerInvariant();
        return u.Contains("youtube.com/watch") || u.Contains("youtube.com/shorts/") || u.Contains("youtu.be/") ||
               u.Contains("tiktok.com/") || u.Contains("instagram.com/reel") || u.Contains("instagram.com/p/") ||
               u.Contains("twitter.com/") && u.Contains("/status/") || u.Contains("x.com/") && u.Contains("/status/") ||
               u.Contains("twitch.tv/") || u.Contains("kick.com/") || u.Contains("vimeo.com/") ||
               u.Contains("dailymotion.com/video") || u.Contains("reddit.com/") && u.Contains("/comments/") ||
               u.Contains("facebook.com/watch") || u.Contains("facebook.com/reel") || u.Contains("bilibili.com/video") ||
               u.Contains("rumble.com/");
    }

    private Border BuildActivePageVideoCard(BrowserTab tab)
    {
        var url = tab.CurrentUrl;
        var title = string.IsNullOrWhiteSpace(tab.CurrentTitle) ? url : tab.CurrentTitle;
        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBrush"],
            BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A78BFA")),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var sp = new StackPanel();
        var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var badge = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7C3AED")),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 0, 6, 0),
            Child = new TextBlock { Text = "★ SAYFA VİDEOSU", Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeights.Bold }
        };
        DockPanel.SetDock(badge, Dock.Left);
        topRow.Children.Add(badge);
        topRow.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 11.5,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = url
        });
        sp.Children.Add(topRow);

        async void QuickDownload(string q, bool audio)
        {
            var cookies = await tab.GetCookieHeaderAsync(url);
            var ua = tab.GetEffectiveUserAgent();
            _downloads.StartVideoDownload(url, title, url, audioOnly: audio, quality: q,
                downloadSubs: !audio && App.Settings.Data.AutoDownloadSubtitles,
                containerFormat: audio ? "mp3" : "mp4",
                extraCookie: cookies, extraUserAgent: ua);
            MediaTabs.SelectedIndex = 4;
            AppendMediaLog("INFO", audio ? $"Hızlı MP3 indirmesi başladı: {title}" : $"Hızlı video indirmesi başladı ({q}): {title}");
        }

        var btnRow = new WrapPanel();
        Button MakeQuick(string lbl, Action act)
        {
            var b = new Button
            {
                Content = lbl,
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 4, 3)
            };
            b.Click += (_, _) => act();
            return b;
        }
        btnRow.Children.Add(MakeQuick("↓ En İyi MP4", () => QuickDownload("best", false)));
        btnRow.Children.Add(MakeQuick("1080p", () => QuickDownload("1080", false)));
        btnRow.Children.Add(MakeQuick("720p", () => QuickDownload("720", false)));
        btnRow.Children.Add(MakeQuick("♪ MP3", () => QuickDownload("best", true)));
        btnRow.Children.Add(MakeQuick("⌕ İncele", () => { MediaTabs.SelectedIndex = 1; ProbePageVideo_Click(this, new RoutedEventArgs()); }));
        sp.Children.Add(btnRow);
        card.Child = sp;
        return card;
    }

    private async void DeepScanCapturedMedia_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        StreamsInfoLbl.Text = "⌕ Sayfa ve önbellek akışları derin taranıyor...";
        int newlyFound = await tab.DeepScanPageMediaAsync();
        RefreshCapturedMediaList();
        ShowQuickToast(newlyFound > 0 ? $"✓ {newlyFound} yeni medya akışı yakalandı" : "Derin tarama tamamlandı");
    }

    private void RefreshCapturedMediaList()
    {
        CapturedStreamsPanel.Children.Clear();
        CapturedAudioPanel.Children.Clear();
        var tab = ActiveTab;
        if (tab == null) return;

        var searchQ = (StreamSearchBox?.Text ?? "").Trim();
        bool MatchesQuery(CapturedMediaItem m) =>
            string.IsNullOrEmpty(searchQ) ||
            (m.Title ?? "").Contains(searchQ, StringComparison.OrdinalIgnoreCase) ||
            (m.Url ?? "").Contains(searchQ, StringComparison.OrdinalIgnoreCase) ||
            (m.StreamType ?? "").Contains(searchQ, StringComparison.OrdinalIgnoreCase);

        var cachedHls = tab.GetCachedHlsPlaylistsSnapshot();
        var subs = tab.CapturedVideos.Where(v => v.StreamType == "SUB").ToList();
        var directVideos = tab.CapturedVideos.Where(v => v.StreamType is "MP4" or "WEBM" or "MEDIA").OrderByDescending(v => v.SizeBytes).ToList();
        var hlsStreams = tab.CapturedVideos
            .Where(v => v.StreamType is "HLS" or "DASH")
            .OrderBy(v => ClassifyCapturedStream(v, cachedHls, subs.Count).SortRank)
            .ToList();
        var ebooks = tab.CapturedVideos.Where(v => v.StreamType == "EBOOK").ToList();
        var audios = tab.CapturedVideos.Where(v => v.StreamType == "AUDIO").ToList();

        bool hasPlatformVideo = IsKnownVideoPlatformUrl(tab.CurrentUrl);
        int totalNonAudio = directVideos.Count + hlsStreams.Count + subs.Count + ebooks.Count + (hasPlatformVideo ? 1 : 0);
        MediaPanelBtn.Content = $"{LocalizationService.T("btn.media")} ({tab.CapturedVideos.Count + (hasPlatformVideo ? 1 : 0)})";
        TabStreamsItem.Header = totalNonAudio > 0 ? $"\uE95A Akış ({totalNonAudio})" : "\uE95A Akış";
        TabMusicItem.Header = audios.Count > 0 ? $"\uEC4F Müzik ({audios.Count})" : "\uEC4F Müzik";

        if (hasPlatformVideo && _activeStreamFilter is "ALL" or "VIDEO")
            CapturedStreamsPanel.Children.Add(BuildActivePageVideoCard(tab));

        if (totalNonAudio == 0)
            StreamsInfoLbl.Text = "Henüz medya akışı yakalanmadı. Videoyu oynatın veya 'Derin Tara'ya basın.";
        else
            StreamsInfoLbl.Text = $"{directVideos.Count + hlsStreams.Count + (hasPlatformVideo ? 1 : 0)} video/akış • {subs.Count} altyazı" + (ebooks.Count > 0 ? $" • {ebooks.Count} kitap" : "");

        void AddGroup(string label, List<CapturedMediaItem> list)
        {
            var filtered = list.Where(MatchesQuery).ToList();
            if (filtered.Count == 0) return;
            CapturedStreamsPanel.Children.Add(MakeCategorySubHeader($"{label} ({filtered.Count})"));
            foreach (var item in filtered) CapturedStreamsPanel.Children.Add(BuildStreamCard(item, isAudio: false));
        }

        if (_activeStreamFilter is "ALL" or "VIDEO") AddGroup("Video / MP4", directVideos);
        if (_activeStreamFilter is "ALL" or "STREAM") AddGroup("HLS / DASH Akışlar", hlsStreams);
        if (_activeStreamFilter is "ALL" or "SUB") AddGroup("Altyazılar (.vtt / .srt)", subs);
        if (_activeStreamFilter is "ALL" or "EBOOK") AddGroup("E-Kitap / PDF", ebooks);

        AudioStreamLbl.Text = audios.Count == 0 ? "Yakalanan doğrudan ses akışı yok." : $"{audios.Count} doğrudan ses dosyası yakalandı:";
        foreach (var a in audios) CapturedAudioPanel.Children.Add(BuildStreamCard(a, isAudio: true));
    }

    private void MediaPanelBtn_Click(object sender, RoutedEventArgs e)
    {
        MediaCenterPane.Visibility = MediaCenterPane.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (MediaCenterPane.Visibility == Visibility.Visible) RefreshMediaToolsStatusUi();
        ActiveTab?.SyncViewportBounds();
    }

    private async void ProbePageVideo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var manualLines = (ManualVideoUrlBox?.Text ?? "")
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var tab = ActiveTab;
            var targetUrl = manualLines.FirstOrDefault() ?? (tab?.CurrentUrl ?? "");
            if (!targetUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                AppendMediaLog("WARN", "Geçerli bir video sayfası veya linki yok.");
                return;
            }
            VideoProbeBox.Visibility = Visibility.Visible;
            VideoProbeTitleLbl.Text = "⌕ Video bilgisi, çözünürlükler ve boyut hesaplanıyor...";
            VideoProbeInfoLbl.Text = "Lütfen bekleyin...";
            var cookies = tab != null ? await tab.GetCookieHeaderAsync(targetUrl) : "";
            var ua = tab?.GetEffectiveUserAgent();
            var res = await _downloads.ProbeVideoAsync(targetUrl, referer: tab?.CurrentUrl, cookie: cookies, userAgent: ua);
            VideoProbeTitleLbl.Text = res.Title;
            VideoProbeInfoLbl.Text = res.Summary;
            AppendMediaLog(res.Ok ? "SUCCESS" : "WARN", res.Ok ? $"İncelendi: {res.Title}" : res.Error);
        }
        catch (Exception ex)
        {
            App.LogError("ProbePageVideo_Click", ex);
            AppendMediaLog("WARN", $"Video incelenemedi: {ex.Message}");
        }
    }

    private void VideoQualityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VideoSubsCheck == null) return;
        var tag = (VideoQualityCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        bool isAudioOnly = tag == "audio_mp3";
        VideoSubsCheck.IsEnabled = !isAudioOnly;
        if (isAudioOnly) VideoSubsCheck.IsChecked = false;
    }

    private void RefreshMediaToolsStatusUi()
    {
        if (MediaToolsStatusLbl == null || MediaToolsInstallBtn == null) return;
        var st = MediaToolsManager.GetStatus();
        if (MediaToolsBanner != null)
            MediaToolsBanner.Visibility = st.AllReady ? Visibility.Collapsed : Visibility.Visible;
        MediaToolsStatusLbl.Text = st.Summary;
        MediaToolsStatusLbl.Foreground = new SolidColorBrush(st.AllReady ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
        MediaToolsInstallBtn.Content = st.AllReady ? "↻ Güncelle" : "↓ Araçları Kur";
    }

    private async void InstallMediaTools_Click(object sender, RoutedEventArgs e)
    {
        if (MediaToolsInstallBtn == null || MediaToolsStatusLbl == null) return;
        bool force = MediaToolsManager.GetStatus().AllReady;
        MediaToolsInstallBtn.IsEnabled = false;
        try
        {
            var st = await MediaToolsManager.EnsureAllToolsAsync(
                msg => Dispatcher.BeginInvoke(() => MediaToolsStatusLbl.Text = msg),
                forceUpdate: force);
            RefreshMediaToolsStatusUi();
            ShowQuickToast(st.AllReady ? "✓ Medya Merkezi araçları (yt-dlp & FFmpeg) hazır!" : "! Bazı araçlar indirilemedi.");
        }
        finally
        {
            MediaToolsInstallBtn.IsEnabled = true;
        }
    }

    private void ConvertLocalMedia_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Dönüştürülecek Medya Dosyasını Seç",
            Filter = "Medya Dosyaları|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.ts;*.mp3;*.m4a;*.wav;*.flac;*.ogg;*.opus|Tüm Dosyalar|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        var fmt = (MediaFormatCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mp3";
        _downloads.StartLocalMediaConvert(dlg.FileName, fmt);
        MediaTabs.SelectedIndex = 4;
        ShowQuickToast($"↻ FFmpeg dönüştürme başlatıldı → {fmt.ToUpperInvariant()}");
    }

    private async void DownloadPageVideoAudio_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        var manualUrls = (ManualVideoUrlBox?.Text ?? "")
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var targets = manualUrls.Count > 0 ? manualUrls : (tab?.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true ? [tab.CurrentUrl] : new List<string>());
        if (targets.Count == 0) return;

        var selectedFmt = (MediaFormatCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mp3";
        var audioFmt = selectedFmt is "mp3" or "m4a" or "flac" or "opus" or "wav" ? selectedFmt : "mp3";
        var clip = (VideoClipRangeBox?.Text ?? "").Trim();
        bool allowPl = VideoPlaylistCheck?.IsChecked == true;
        var ua = tab?.GetEffectiveUserAgent();

        foreach (var targetUrl in targets)
        {
            var title = manualUrls.Count == 0 ? (tab?.CurrentTitle ?? targetUrl) : targetUrl;
            var cookies = tab != null ? await tab.GetCookieHeaderAsync(targetUrl) : "";
            _downloads.StartVideoDownload(targetUrl, title, targetUrl, audioOnly: true, quality: "best", downloadSubs: false,
                containerFormat: audioFmt, clipRange: clip, allowPlaylist: allowPl, extraCookie: cookies, extraUserAgent: ua);
        }
        if (manualUrls.Count > 0) ManualVideoUrlBox!.Text = "";
        MediaTabs.SelectedIndex = 4;
        AppendMediaLog("INFO", targets.Count > 1
            ? $"{targets.Count} bağlantı için ses ({audioFmt.ToUpperInvariant()}) indirmesi başlatıldı."
            : $"Sadece ses ({audioFmt.ToUpperInvariant()}) indirmesi başlatıldı.");
    }

    private async void DownloadPageVideo_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        var manualUrls = (ManualVideoUrlBox?.Text ?? "")
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var targets = manualUrls.Count > 0 ? manualUrls : (tab?.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true ? [tab.CurrentUrl] : new List<string>());
        if (targets.Count == 0) return;

        var quality = (VideoQualityCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? App.Settings.Data.DefaultVideoQuality;
        var selectedFmt = (MediaFormatCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mp4";
        bool isAudioOnly = quality == "audio_mp3" || selectedFmt is "mp3" or "m4a" or "flac" or "opus" or "wav";
        bool subs = !isAudioOnly && VideoSubsCheck.IsChecked == true;
        var clip = (VideoClipRangeBox?.Text ?? "").Trim();
        bool allowPl = VideoPlaylistCheck?.IsChecked == true;
        var effFmt = isAudioOnly ? (selectedFmt is "mp3" or "m4a" or "flac" or "opus" or "wav" ? selectedFmt : "mp3") : selectedFmt;
        var ua = tab?.GetEffectiveUserAgent();

        foreach (var targetUrl in targets)
        {
            var title = manualUrls.Count == 0 ? (tab?.CurrentTitle ?? targetUrl) : targetUrl;
            var cookies = tab != null ? await tab.GetCookieHeaderAsync(targetUrl) : "";
            _downloads.StartVideoDownload(targetUrl, title, targetUrl, audioOnly: isAudioOnly,
                quality: isAudioOnly ? "best" : quality, downloadSubs: subs,
                containerFormat: effFmt, clipRange: clip, allowPlaylist: allowPl,
                extraCookie: cookies, extraUserAgent: ua);
        }
        if (manualUrls.Count > 0) ManualVideoUrlBox!.Text = "";
        MediaTabs.SelectedIndex = 4;
        AppendMediaLog("INFO", targets.Count > 1
            ? $"{targets.Count} medya indirmesi sıraya alındı ({quality} • {effFmt.ToUpperInvariant()})."
            : (isAudioOnly ? $"Sadece ses ({effFmt.ToUpperInvariant()}) indirmesi başlatıldı." : $"Medya indirmesi başlatıldı ({quality} • {effFmt.ToUpperInvariant()})."));
    }

    private async void DownloadPageMp3_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tab = ActiveTab;
            var manual = (ManualAudioUrlBox?.Text ?? "").Trim();
            var url = manual.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? manual : (tab?.CurrentUrl ?? "");
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;

            if (url.Contains("spotify.com", StringComparison.OrdinalIgnoreCase))
            {
                AppendMediaLog("INFO", "Spotify şarkı bilgisi okunuyor...");
                string? query = null;

                // 1. If pasted manually (or a direct /track/ URL), resolve via Spotify oEmbed + metadata first
                if (!string.IsNullOrEmpty(manual) || url.Contains("/track/", StringComparison.OrdinalIgnoreCase))
                    query = await DownloadService.ResolveSpotifyTrackQueryAsync(url);

                // 2. Fallback / active-tab DOM extraction (now-playing bar or viewed track page)
                if (string.IsNullOrWhiteSpace(query) && string.IsNullOrEmpty(manual) && tab != null)
                    query = await tab.ExtractSpotifyTrackAsync();

                if (string.IsNullOrWhiteSpace(query))
                {
                    AppendMediaLog("WARN", "Spotify'da açık veya çalan bir şarkı algılanamadı.");
                    MessageBox.Show("Spotify şarkı adı okunamadı. Lütfen bir şarkı sayfası açın, şarkıyı çalın veya doğrudan şarkı bağlantısını (open.spotify.com/track/...) yapıştırın.", "MP3 İndirici");
                    return;
                }

                _downloads.StartVideoDownload(query, query, url, audioOnly: true, isSearchQuery: true, containerFormat: "mp3");
                if (!string.IsNullOrEmpty(manual)) ManualAudioUrlBox!.Text = "";
                MediaTabs.SelectedIndex = 4;
                AppendMediaLog("INFO", $"MP3 indiriliyor: {query}");
                return;
            }

            var title = string.IsNullOrEmpty(manual) ? (tab?.CurrentTitle ?? url) : url;
            _downloads.StartVideoDownload(url, title, url, audioOnly: true, containerFormat: "mp3");
            if (!string.IsNullOrEmpty(manual)) ManualAudioUrlBox!.Text = "";
            MediaTabs.SelectedIndex = 4;
            AppendMediaLog("INFO", "MP3 indirmesi başlatıldı.");
        }
        catch (Exception ex)
        {
            App.LogError("DownloadPageMp3_Click", ex);
            AppendMediaLog("WARN", $"MP3 indirme hatası: {ex.Message}");
        }
    }

    private async void ScanSpotifyPlaylist_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tab = ActiveTab;
            if (tab == null || !tab.CurrentUrl.StartsWith("http"))
            {
                MessageBox.Show("Lütfen önce bir çalma listesi veya albüm sayfası açın (YouTube, YouTube Music, Spotify, SoundCloud, Bandcamp...).", "MP3 Liste İndirici");
                return;
            }

            var url = tab.CurrentUrl;
            string plTitle;
            List<(string Title, string Input, bool IsSearch)> tracks;

            if (url.Contains("spotify.com", StringComparison.OrdinalIgnoreCase))
            {
                AppendMediaLog("INFO", "Açık Spotify listesi taranıyor (sadece mevcut liste)...");
                var scan = await tab.ScanSpotifyPlaylistAsync(cnt => AppendMediaLog("INFO", $"Liste taranıyor: {cnt} parça bulundu..."));
                plTitle = scan.PlaylistTitle;
                tracks = scan.Tracks.Select(t => (t, t, true)).ToList();
            }
            else
            {
                AppendMediaLog("INFO", "Çalma listesi yt-dlp ile taranıyor (YouTube / SoundCloud / Bandcamp)...");
                var probe = await _downloads.ProbePlaylistAsync(url);
                plTitle = probe.PlaylistTitle;
                tracks = probe.Entries.Select(x => (x.Title, x.Url, false)).ToList();
            }

            if (tracks.Count == 0)
            {
                AppendMediaLog("WARN", "Bu sayfada çalma listesi bulunamadı.");
                MessageBox.Show("Bu sayfada çalma listesi / parça bulunamadı.\nTek şarkı için 'Aktif Sayfayı MP3 İndir' butonunu kullanabilirsin.", "MP3 Liste İndirici");
                return;
            }

            var res = MessageBox.Show(
                $"'{plTitle}' listesinde {tracks.Count} parça bulundu!\n\nİlk 5 parça:\n• " +
                string.Join("\n• ", tracks.Take(5).Select(x => x.Title)) +
                "\n\nTümünü MP3 olarak indirmek istiyor musunuz?",
                "Toplu MP3 İndir", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            _downloads.StartUniversalPlaylistMp3Download(plTitle, tracks);
            MediaTabs.SelectedIndex = 4;
            AppendMediaLog("SUCCESS", $"Toplu MP3 indirmesi başladı ({tracks.Count} parça).");
        }
        catch (Exception ex)
        {
            App.LogError("ScanSpotifyPlaylist_Click", ex);
            AppendMediaLog("WARN", $"Liste tarama hatası: {ex.Message}");
        }
    }

    private void ClearCapturedMedia_Click(object sender, RoutedEventArgs e)
    {
        ActiveTab?.CapturedVideos.Clear();
        RefreshCapturedMediaList();
        AppendMediaLog("INFO", "Yakalanan akış listesi temizlendi.");
    }

    private string GetSelectedBookFormat() =>
        (ManhwaFormatCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "cbz";

    private async void ScanManhwaCbz_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tab = ActiveTab;
            if (tab == null) return;
            var tabTitle = tab.CurrentTitle;
            var tabUrl = tab.CurrentUrl;
            int minW = int.TryParse(ManhwaMinWBox.Text, out var w) ? Math.Clamp(w, 50, 2000) : 280;
            int minH = int.TryParse(ManhwaMinHBox.Text, out var h) ? Math.Clamp(h, 50, 2000) : 280;
            bool autoScroll = ManhwaAutoScrollCheck.IsChecked == true;
            var fmt = GetSelectedBookFormat();
            AppendMediaLog("INFO", $"Sayfa taranıyor (min {minW}×{minH}, derin kaydırma: {(autoScroll ? "açık" : "kapalı")})...");
            var imgs = await tab.ScanManhwaImagesAsync(minW, minH, autoScroll);
            if (imgs.Count == 0) { AppendMediaLog("WARN", "Uygun görsel bulunamadı."); MessageBox.Show("Sayfada uygun Manhwa/Manga görseli bulunamadı.\n\nİpucu: 'Derin Kaydır' açıkken tekrar deneyebilir veya Min değerini düşürebilirsiniz.", "Tarama"); return; }
            var cookie = await tab.GetCookieHeaderAsync(tabUrl);
            var ua = tab.SafeCore?.Settings?.UserAgent;
            _downloads.StartManhwaCbzDownload(tabTitle, imgs, tabUrl,
                packCbz: fmt == "cbz", deleteRaw: ManhwaDelRawCheck.IsChecked == true,
                cookieHeader: cookie, userAgent: ua,
                browserFetchFallback: (u, ct) => tab.FetchBytesInPageAsync(u, ct),
                outputFormat: fmt);
            MediaTabs.SelectedIndex = 4;
            AppendMediaLog("SUCCESS", $"{imgs.Count} görsel bulundu — {fmt.ToUpperInvariant()} olarak indiriliyor.");
        }
        catch (Exception ex)
        {
            App.LogError("ScanManhwaCbz_Click", ex);
            AppendMediaLog("WARN", $"Görsel tarama hatası: {ex.Message}");
        }
    }

    private string _lastScannedSeriesTitle = "Seri";
    private List<(string Title, string Url, bool IsEbook)> _scannedBookItems = [];

    private void RenderScannedBookList()
    {
        SeriesChaptersList.Items.Clear();
        var q = (SeriesFilterBox.Text ?? "").Trim();
        var isRange = System.Text.RegularExpressions.Regex.IsMatch(q, @"^\d+\s*-\s*\d+$");
        foreach (var it in _scannedBookItems)
        {
            if (!string.IsNullOrEmpty(q) && !isRange &&
                !it.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            SeriesChaptersList.Items.Add(new ListBoxItem { Content = it.Title, Tag = it });
        }
        SeriesStatusLbl.Text = $"Liste ({SeriesChaptersList.Items.Count}/{_scannedBookItems.Count})";
    }

    private void SeriesFilterBox_TextChanged(object sender, TextChangedEventArgs e) => RenderScannedBookList();

    private void SeriesFilterBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var q = (SeriesFilterBox.Text ?? "").Trim();
        var m = System.Text.RegularExpressions.Regex.Match(q, @"^(\d+)\s*-\s*(\d+)$");
        if (!m.Success) return;
        int a = Math.Max(1, int.Parse(m.Groups[1].Value));
        int b = Math.Max(a, int.Parse(m.Groups[2].Value));
        SeriesChaptersList.SelectedItems.Clear();
        for (int i = a - 1; i < Math.Min(b, SeriesChaptersList.Items.Count); i++)
            SeriesChaptersList.SelectedItems.Add(SeriesChaptersList.Items[i]);
        SeriesStatusLbl.Text = $"Seçildi: {a}–{Math.Min(b, SeriesChaptersList.Items.Count)} ({SeriesChaptersList.SelectedItems.Count} öğe)";
        e.Handled = true;
    }

    private void SelectAllChapters_Click(object sender, RoutedEventArgs e) => SeriesChaptersList.SelectAll();

    private void ReverseChapters_Click(object sender, RoutedEventArgs e)
    {
        _scannedBookItems.Reverse();
        RenderScannedBookList();
    }

    private async void ScanPageEbooks_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tab = ActiveTab;
            if (tab == null || !tab.CurrentUrl.StartsWith("http")) return;
            _scannedBookItems.Clear();
            SeriesFilterBox.Text = "";
            AppendMediaLog("INFO", "Sayfadaki E-Kitap (PDF/EPUB/MOBI/CBZ) bağlantıları taranıyor...");
            var links = await tab.ScanPageEbooksAsync();
            foreach (var lk in links)
                _scannedBookItems.Add(($"[{lk.Ext}] {lk.Title}", lk.Url, true));
            // Also include any sniffed EBOOK responses from WebResourceResponseReceived
            foreach (var cap in tab.CapturedVideos.Where(v => v.StreamType == "EBOOK"))
            {
                if (!_scannedBookItems.Any(x => x.Url.Equals(cap.Url, StringComparison.OrdinalIgnoreCase)))
                    _scannedBookItems.Add(($"[EBOOK] {cap.Title}", cap.Url, true));
            }
            RenderScannedBookList();
            SeriesStatusLbl.Text = $"E-Kitaplar ({_scannedBookItems.Count})";
            AppendMediaLog(_scannedBookItems.Count > 0 ? "SUCCESS" : "WARN",
                _scannedBookItems.Count > 0 ? $"{_scannedBookItems.Count} e-kitap bağlantısı bulundu." : "Sayfada doğrudan e-kitap bağlantısı bulunamadı.");
        }
        catch (Exception ex)
        {
            App.LogError("ScanPageEbooks_Click", ex);
            AppendMediaLog("WARN", $"E-Kitap tarama hatası: {ex.Message}");
        }
    }

    private async void ScanSeriesChapters_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tab = ActiveTab;
            if (tab == null || !tab.CurrentUrl.StartsWith("http")) return;
            var tabUrl = tab.CurrentUrl;
            _scannedBookItems.Clear();
            SeriesFilterBox.Text = "";
            _lastScannedSeriesTitle = tab.CurrentTitle;
            AppendMediaLog("INFO", "Seri bölümleri taranıyor...");

            List<(string Title, string Url)> chapters;
            if (tabUrl.Contains("mangadex.org/title/", StringComparison.OrdinalIgnoreCase))
            {
                chapters = await _downloads.FetchMangaDexChaptersAsync(tabUrl);
            }
            else if (tabUrl.Contains("webtoons.com", StringComparison.OrdinalIgnoreCase) && tabUrl.Contains("/list", StringComparison.OrdinalIgnoreCase))
            {
                chapters = await _downloads.FetchWebtoonsEpisodesAsync(tabUrl);
            }
            else
            {
                var found = await tab.ScanSeriesChaptersAsync();
                chapters = found.Select(c => (c.Title, c.Url)).ToList();
            }

            foreach (var ch in chapters)
                _scannedBookItems.Add((ch.Title, ch.Url, false));
            RenderScannedBookList();
            SeriesStatusLbl.Text = $"Bölümler ({chapters.Count}) — '1-20' yazıp Enter ile aralık seç";
            AppendMediaLog(chapters.Count > 0 ? "SUCCESS" : "WARN", chapters.Count > 0 ? $"{chapters.Count} bölüm bulundu." : "Bölüm linki bulunamadı.");
        }
        catch (Exception ex)
        {
            App.LogError("ScanSeriesChapters_Click", ex);
            AppendMediaLog("WARN", $"Bölüm tarama hatası: {ex.Message}");
        }
    }

    private BrowserTab? _headlessBookTab;
    private readonly SemaphoreSlim _headlessBookLock = new(1, 1);

    private void DisposeHeadlessBookTab()
    {
        try
        {
            if (_headlessBookTab != null)
            {
                HeadlessScannerHost.Children.Remove(_headlessBookTab);
                _headlessBookTab.CloseEngine();
                _headlessBookTab = null;
            }
        }
        catch { }
    }

    private async Task<List<string>> RenderChapterImagesHeadlessAsync(string chapterUrl, CancellationToken ct)
    {
        await _headlessBookLock.WaitAsync(ct);
        try
        {
            BrowserTab? hTab = null;
            await Dispatcher.InvokeAsync(() =>
            {
                if (_headlessBookTab == null)
                {
                    var container = ActiveTab?.ContainerName ?? "";
                    // Pass chapterUrl directly as initial URL so InitWebViewAsync NEVER overwrites it with about:blank!
                    _headlessBookTab = new BrowserTab(_profileDir, chapterUrl, _activeWorkspaceId, container, startSleeping: false, suppressAutoplayOnce: true);
                    HeadlessScannerHost.Children.Add(_headlessBookTab);
                }
                hTab = _headlessBookTab;
            });

            if (hTab == null) return [];
            await hTab.NavigateAndWaitForChapterAsync(chapterUrl, TimeSpan.FromSeconds(16), ct);
            if (ct.IsCancellationRequested) return [];
            await Task.Delay(220, ct);

            // Poll until initial DOM/JSON hydration stabilizes (never exit prematurely on just the first 3 visible strips!)
            List<string> bestFast = [];
            int stableHits = 0;
            for (int attempt = 0; attempt < 8 && !ct.IsCancellationRequested; attempt++)
            {
                var fastImgs = await hTab.ScanManhwaImagesAsync(200, 200, autoScroll: false);
                if (fastImgs.Count > bestFast.Count)
                {
                    bestFast = fastImgs;
                    stableHits = 0;
                }
                else if (bestFast.Count >= 3)
                {
                    stableHits++;
                    if (stableHits >= 2) break;
                }
                await Task.Delay(250, ct);
            }

            // Always run a fast full-height Turbo Scroll pass too so lazy/virtualized pages below the fold are 100% captured!
            var scrolledImgs = await hTab.ScanManhwaImagesAsync(200, 200, autoScroll: true, scrollDelayMs: 45);
            return scrolledImgs.Count >= bestFast.Count ? scrolledImgs : bestFast;
        }
        catch { return []; }
        finally { _headlessBookLock.Release(); }
    }

    private async void DownloadSelectedChapters_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var selected = SeriesChaptersList.SelectedItems.OfType<ListBoxItem>()
                .Select(li => li.Tag is ValueTuple<string, string, bool> tri ? tri : default)
                .Where(p => !string.IsNullOrWhiteSpace(p.Item2))
                .ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("İndirmek için listeden en az bir öğe seçin (tümü için 'Tümü' butonuna veya aralık için '1-20' yazıp Enter'a basın).", "Kitap İndirici");
                return;
            }
            var tab = ActiveTab;
            string? cookie = null;
            string? ua = null;
            if (tab != null)
            {
                cookie = await tab.GetCookieHeaderAsync(selected[0].Item2);
                ua = tab.SafeCore?.Settings?.UserAgent;
            }

            // Direct E-Book downloads (PDF / EPUB / MOBI / CBZ / CBR)
            var ebooks = selected.Where(x => x.Item3).ToList();
            if (ebooks.Count > 0)
            {
                foreach (var eb in ebooks)
                {
                    var ebCookie = tab != null ? await tab.GetCookieHeaderAsync(eb.Item2) : cookie;
                    var ctx = new AetherV2.Core.Idm.IdmRequestContext
                    {
                        Url = eb.Item2,
                        Referer = tab?.CurrentUrl ?? eb.Item2,
                        Cookie = ebCookie ?? "",
                        CookieHost = AetherV2.Core.Idm.IdmRequestContext.HostOf(eb.Item2),
                        UserAgent = ua ?? "",
                        BrowserFetchAsync = tab != null ? (u, ct) => tab.FetchBytesInPageAsync(u, ct) : null
                    };
                    var cleanName = System.Text.RegularExpressions.Regex.Replace(eb.Item1, @"^\[[A-Z0-9]+\]\s*", "");
                    _downloads.StartIdmDirectDownload(ctx, cleanName, "EBOOK");
                }
                MediaTabs.SelectedIndex = 4;
                AppendMediaLog("SUCCESS", $"{ebooks.Count} e-kitap indirmeye alındı.");
            }

            // Chapter batch downloads
            var chapters = selected.Where(x => !x.Item3).Select(x => (x.Item1, x.Item2)).ToList();
            if (chapters.Count > 0)
            {
                var fmt = GetSelectedBookFormat();
                bool mergeVol = ManhwaMergeVolCheck.IsChecked == true;
                async Task<string?> FetchHtmlAnyTabAsync(string u, CancellationToken tok)
                {
                    if (tab != null)
                    {
                        var h1 = await tab.FetchTextInPageAsync(u, tok);
                        if (!string.IsNullOrWhiteSpace(h1)) return h1;
                    }
                    var ht = _headlessBookTab;
                    return ht != null ? await ht.FetchTextInPageAsync(u, tok) : null;
                }
                async Task<byte[]?> FetchBytesAnyTabAsync(string u, CancellationToken tok)
                {
                    var ht = _headlessBookTab;
                    if (ht != null)
                    {
                        var b1 = await ht.FetchBytesInPageAsync(u, tok);
                        if (b1 is { Length: > 200 }) return b1;
                    }
                    return tab != null ? await tab.FetchBytesInPageAsync(u, tok) : null;
                }
                _downloads.StartSeriesBatchDownload(_lastScannedSeriesTitle, chapters,
                    packCbz: fmt == "cbz", deleteRaw: ManhwaDelRawCheck.IsChecked == true,
                    cookieHeader: cookie, userAgent: ua,
                    browserHtmlFallback: FetchHtmlAnyTabAsync,
                    browserFetchFallback: FetchBytesAnyTabAsync,
                    outputFormat: fmt, mergeSingleVolume: mergeVol,
                    browserRenderChapterFallback: (u, ct) => RenderChapterImagesHeadlessAsync(u, ct),
                    onBatchFinished: () => Dispatcher.BeginInvoke(DisposeHeadlessBookTab));
                MediaTabs.SelectedIndex = 4;
                AppendMediaLog("SUCCESS", $"{chapters.Count} bölüm ({fmt.ToUpperInvariant()}{(mergeVol ? " • Tek Cilt" : "")}) indirmeye alındı.");
            }
        }
        catch (Exception ex)
        {
            App.LogError("DownloadSelectedChapters_Click", ex);
            AppendMediaLog("WARN", $"Kitap indirme hatası: {ex.Message}");
        }
    }

    private sealed class ScheduledDownloadJob
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N")[..6];
        public string Url { get; init; } = "";
        public string Title { get; init; } = "";
        public DateTime RunAtUtc { get; init; }
    }

    private readonly List<ScheduledDownloadJob> _scheduledDownloads = [];
    private DispatcherTimer? _dlSchedulerTimer;
    private string _dlPostPowerAction = "none"; // none | sleep | shutdown
    private bool _dlHadActiveDownloadsForPower;
    private int _dlPowerCountdownSec = -1;

    [System.Runtime.InteropServices.DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    private void InitDownloadSchedulerTimer()
    {
        if (_dlSchedulerTimer != null) return;
        _dlSchedulerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _dlSchedulerTimer.Tick += (_, _) => OnDownloadSchedulerTick();
        _dlSchedulerTimer.Start();
    }

    private void DlSchedulerToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        DlSchedulerCard.Visibility = DlSchedulerCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (DlSchedulerCard.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(DlScheduleUrlBox.Text))
        {
            var cur = ActiveTab?.CurrentUrl ?? "";
            if (cur.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                DlScheduleUrlBox.Text = cur;
        }
    }

    private void DlScheduleDelayCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || DlScheduleCustomTimeBox == null) return;
        var tag = (DlScheduleDelayCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "15";
        DlScheduleCustomTimeBox.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DlScheduleAddBtn_Click(object sender, RoutedEventArgs e)
    {
        var url = (DlScheduleUrlBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url))
            url = ActiveTab?.CurrentUrl ?? "";
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            ShowQuickToast("Lütfen geçerli bir http/https bağlantısı girin.");
            return;
        }

        DateTime runAtUtc;
        var tag = (DlScheduleDelayCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "15";
        if (tag == "custom")
        {
            var raw = (DlScheduleCustomTimeBox.Text ?? "").Trim();
            if (!TimeSpan.TryParseExact(raw, @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out var tod) &&
                !TimeSpan.TryParse(raw, out tod))
            {
                ShowQuickToast("Geçersiz saat biçimi. Örnek: 23:30");
                return;
            }
            var nowLocal = DateTime.Now;
            var targetLocal = nowLocal.Date.Add(tod);
            if (targetLocal <= nowLocal.AddSeconds(15)) targetLocal = targetLocal.AddDays(1);
            runAtUtc = targetLocal.ToUniversalTime();
        }
        else
        {
            int mins = int.TryParse(tag, out var m) ? Math.Clamp(m, 1, 1440) : 15;
            runAtUtc = DateTime.UtcNow.AddMinutes(mins);
        }

        string title;
        try
        {
            var uri = new Uri(url);
            var seg = Path.GetFileName(uri.AbsolutePath);
            title = !string.IsNullOrWhiteSpace(seg) && seg.Length > 2 ? seg : uri.Host;
        }
        catch { title = url; }

        _scheduledDownloads.Add(new ScheduledDownloadJob { Url = url, Title = title, RunAtUtc = runAtUtc });
        DlScheduleUrlBox.Text = "";
        RebuildScheduledDownloadsUi();
        ShowQuickToast($"⏱ İndirme planlandı ({runAtUtc.ToLocalTime():HH:mm}): {title}");
        App.ActivityLog.Log("DL", "INFO", $"Zamanlı indirme planlandı ({runAtUtc.ToLocalTime():HH:mm}): {url}");
    }

    private void DlPostActionCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _dlPostPowerAction = (DlPostActionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none";
        if (_dlPostPowerAction == "none")
        {
            CancelPostDownloadPowerCountdown(silent: true);
        }
        else
        {
            _dlHadActiveDownloadsForPower = _downloads.Items.Any(d => !d.IsDone && !d.IsError) || _scheduledDownloads.Count > 0;
            var lbl = _dlPostPowerAction == "shutdown" ? "PC'yi Kapat" : "PC'yi Uyut";
            ShowQuickToast($"◈ İndirme sonrası güç eylemi ayarlandı: {lbl}");
        }
    }

    private void DlCancelPowerCountdown_Click(object sender, RoutedEventArgs e) => CancelPostDownloadPowerCountdown(silent: false);

    private void CancelPostDownloadPowerCountdown(bool silent)
    {
        _dlPowerCountdownSec = -1;
        _dlHadActiveDownloadsForPower = false;
        DlPowerCountdownBanner.Visibility = Visibility.Collapsed;
        if (!silent)
        {
            _dlPostPowerAction = "none";
            DlPostActionCombo.SelectedIndex = 0;
            ShowQuickToast("Güç eylemi (Uyut/Kapat) iptal edildi.");
        }
    }

    private void RebuildScheduledDownloadsUi()
    {
        DlScheduledQueuePanel.Children.Clear();
        if (_scheduledDownloads.Count == 0) return;

        var now = DateTime.UtcNow;
        foreach (var job in _scheduledDownloads.ToList())
        {
            var j = job;
            var rem = j.RunAtUtc - now;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            var row = new Border
            {
                Background = (Brush)FindResource("BgBrush"),
                BorderBrush = (Brush)FindResource("LineBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 3, 0, 0)
            };
            var dp = new DockPanel();
            var cancelBtn = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("NavIconButton"),
                Width = 20,
                Height = 20,
                FontSize = 10,
                ToolTip = "Planlı indirmeyi iptal et"
            };
            cancelBtn.Click += (_, _) => { _scheduledDownloads.Remove(j); RebuildScheduledDownloadsUi(); };
            DockPanel.SetDock(cancelBtn, Dock.Right);
            dp.Children.Add(cancelBtn);

            var remStr = rem.TotalHours >= 1 ? $"{(int)rem.TotalHours:D2}:{rem.Minutes:D2}:{rem.Seconds:D2}" : $"{rem.Minutes:D2}:{rem.Seconds:D2}";
            dp.Children.Add(new TextBlock
            {
                Text = $"⏱ {remStr} ({j.RunAtUtc.ToLocalTime():HH:mm}) — {j.Title}",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Child = dp;
            DlScheduledQueuePanel.Children.Add(row);
        }
    }

    private void OnDownloadSchedulerTick()
    {
        // 1. Trigger any due scheduled downloads
        if (_scheduledDownloads.Count > 0)
        {
            var now = DateTime.UtcNow;
            var due = _scheduledDownloads.Where(j => j.RunAtUtc <= now).ToList();
            foreach (var job in due)
            {
                _scheduledDownloads.Remove(job);
                StartScheduledDownloadJob(job);
            }
            RebuildScheduledDownloadsUi();
        }

        // 2. Monitor active downloads for post-completion Sleep / Shutdown
        bool hasActive = _downloads.Items.Any(d => !d.IsDone && !d.IsError) || _scheduledDownloads.Count > 0;
        if (hasActive)
        {
            _dlHadActiveDownloadsForPower = true;
            if (_dlPowerCountdownSec >= 0)
            {
                _dlPowerCountdownSec = -1;
                DlPowerCountdownBanner.Visibility = Visibility.Collapsed;
            }
            return;
        }

        if (_dlPostPowerAction != "none" && _dlHadActiveDownloadsForPower)
        {
            if (_dlPowerCountdownSec < 0)
            {
                _dlPowerCountdownSec = 15;
                MediaCenterPane.Visibility = Visibility.Visible;
                MediaTabs.SelectedIndex = 4;
                DlPowerCountdownBanner.Visibility = Visibility.Visible;
                var verb = _dlPostPowerAction == "shutdown" ? "kapatılacak" : "uyutulacak";
                ShowQuickToast($"◈ Tüm indirmeler bitti! PC 15 sn içinde {verb} (İndirme Merkezi'nden iptal edilebilir).");
            }
            else
            {
                _dlPowerCountdownSec--;
            }

            var actionLbl = _dlPostPowerAction == "shutdown" ? "kapatılacak" : "uyutulacak";
            DlPowerCountdownText.Text = $"◈ Tüm indirmeler tamamlandı! PC {_dlPowerCountdownSec} sn içinde {actionLbl}...";

            if (_dlPowerCountdownSec <= 0)
            {
                var actionToRun = _dlPostPowerAction;
                CancelPostDownloadPowerCountdown(silent: true);
                _dlPostPowerAction = "none";
                DlPostActionCombo.SelectedIndex = 0;
                ExecutePostDownloadPowerAction(actionToRun);
            }
        }
    }

    private void StartScheduledDownloadJob(ScheduledDownloadJob job)
    {
        try
        {
            var lower = job.Url.ToLowerInvariant();
            bool looksLikeVideoSite = lower.Contains("youtube.com") || lower.Contains("youtu.be") ||
                                      lower.Contains("vimeo.com") || lower.Contains("twitch.tv") ||
                                      lower.Contains("tiktok.com") || lower.Contains("dailymotion.com") ||
                                      lower.Contains("twitter.com") || lower.Contains("x.com") ||
                                      lower.Contains("instagram.com") || lower.Contains("reddit.com");
            if (looksLikeVideoSite)
                _downloads.StartVideoDownload(job.Url, job.Title, job.Url, audioOnly: false, quality: App.Settings.Data.DefaultVideoQuality);
            else
                _downloads.StartDirectFileDownload(job.Url, job.Title, "Belge", job.Url, targetDir: App.Settings.Data.DownloadsDir);

            _dlHadActiveDownloadsForPower = true;
            ShowQuickToast($"▸ Zamanlı indirme başlatıldı: {job.Title}");
            App.ActivityLog.Log("DL", "SUCCESS", $"Zamanlı indirme başlatıldı: {job.Url}");
        }
        catch (Exception ex)
        {
            App.ActivityLog.Log("DL", "ERROR", $"Zamanlı indirme hatası: {ex.Message}");
        }
    }

    private void ExecutePostDownloadPowerAction(string action)
    {
        try
        {
            App.ActivityLog.Log("DL", "INFO", $"İndirme sonrası güç eylemi yürütülüyor: {action}");
            if (action == "shutdown")
            {
                Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 10 /c \"Aether Browser: Tüm indirmeler tamamlandı.\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            else if (action == "sleep")
            {
                SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
            }
        }
        catch (Exception ex)
        {
            App.ActivityLog.Log("DL", "ERROR", $"Güç eylemi hatası: {ex.Message}");
        }
    }

    private void IdmSpeedLimitCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (IdmSpeedLimitCombo.SelectedItem is ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out int kbps))
        {
            App.Settings.Data.IdmSpeedLimitKBps = Math.Max(0, kbps);
            App.Settings.Save();
            ShowQuickToast(kbps == 0 ? "IDM hız limiti kaldırıldı (Sınırsız)." : $"IDM hız limiti: {kbps / 1024} MB/s");
        }
    }

    private void DownloadItemPause_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is DownloadItem di)
        {
            if (!string.IsNullOrEmpty(di.ResumeUrl) && di.IsPaused)
            {
                var u = di.ResumeUrl;
                var dir = Path.GetDirectoryName(di.OutputPath);
                var title = Path.GetFileNameWithoutExtension(di.Title);
                _downloads.Items.Remove(di);
                _downloads.StartDirectFileDownload(u, title, di.Kind, u, targetDir: dir);
                return;
            }
            di.TogglePause();
        }
    }

    private void DownloadItemOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is DownloadItem di) di.OpenLocation();
    }

    private void DownloadItemCancel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is DownloadItem di)
        {
            if (di.IsDone || di.IsError || di.Cts.IsCancellationRequested)
            {
                _downloads.Items.Remove(di);
            }
            else
            {
                di.Cancel();
                di.IsError = true;
                di.Status = "İptal edildi";
            }
        }
    }

    private static void OpenDirSafe(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    private void OpenDownloadsFolder_Click(object sender, RoutedEventArgs e) => OpenDirSafe(App.Settings.Data.DownloadsDir);
    private void OpenVideosFolder_Click(object sender, RoutedEventArgs e) => OpenDirSafe(App.Settings.Data.DirVideos);
    private void OpenMusicFolder_Click(object sender, RoutedEventArgs e) => OpenDirSafe(App.Settings.Data.DirMusic);
    private void OpenManhwaFolder_Click(object sender, RoutedEventArgs e) => OpenDirSafe(App.Settings.Data.DirManhwa);

    private bool PickDownloadFolder(string which)
    {
        var d = App.Settings.Data;
        App.Settings.EnsureDownloadDirs();
        var (title, current) = which switch
        {
            "videos" => ("Video İndirme Klasörünü Seç", d.DirVideos),
            "music" => ("Müzik İndirme Klasörünü Seç", d.DirMusic),
            "manhwa" => ("Manhwa / Manga Klasörünü Seç", d.DirManhwa),
            "ebooks" => ("E-Kitap Klasörünü Seç", d.DirEbooks),
            _ => ("Genel İndirme Klasörünü Seç", d.DownloadsDir)
        };

        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = title,
            InitialDirectory = Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FolderName))
            return false;

        var chosen = dlg.FolderName.Trim();
        Directory.CreateDirectory(chosen);

        if (which == "all")
        {
            var oldBase = d.DownloadsDir;
            d.DownloadsDir = chosen;
            // If sub-folders were still inside old base, follow the new base automatically
            if (!string.IsNullOrWhiteSpace(oldBase))
            {
                if (string.Equals(d.DirVideos, Path.Combine(oldBase, "Videolar"), StringComparison.OrdinalIgnoreCase))
                    d.DirVideos = Path.Combine(chosen, "Videolar");
                if (string.Equals(d.DirMusic, Path.Combine(oldBase, "Muzik"), StringComparison.OrdinalIgnoreCase))
                    d.DirMusic = Path.Combine(chosen, "Muzik");
                if (string.Equals(d.DirManhwa, Path.Combine(oldBase, "Manhwa"), StringComparison.OrdinalIgnoreCase))
                    d.DirManhwa = Path.Combine(chosen, "Manhwa");
                if (string.Equals(d.DirEbooks, Path.Combine(oldBase, "E-Kitap"), StringComparison.OrdinalIgnoreCase))
                    d.DirEbooks = Path.Combine(chosen, "E-Kitap");
            }
        }
        else if (which == "videos") d.DirVideos = chosen;
        else if (which == "music") d.DirMusic = chosen;
        else if (which == "manhwa") d.DirManhwa = chosen;
        else if (which == "ebooks") d.DirEbooks = chosen;

        App.Settings.Save();
        PushDownloadDirsToOpenSettingsTabs();
        return true;
    }

    private void PushDownloadDirsToOpenSettingsTabs()
    {
        var d = App.Settings.Data;
        var json = JsonSerializer.Serialize(new
        {
            downloadsDir = d.DownloadsDir,
            dirVideos = d.DirVideos,
            dirMusic = d.DirMusic,
            dirManhwa = d.DirManhwa,
            dirEbooks = d.DirEbooks
        });
        foreach (var t in _tabs)
        {
            if (t.CurrentUrl.EndsWith("settings.html", StringComparison.OrdinalIgnoreCase) && t.SafeCore != null)
                _ = t.SafeCore.ExecuteScriptAsync($"if (window.updateDownloadDirs) window.updateDownloadDirs({json});");
        }
    }

    private void ConfigureDownloadDirs_Click(object sender, RoutedEventArgs e)
    {
        var d = App.Settings.Data;
        var cm = new ContextMenu();
        void AddPickItem(string label, string key, string curPath)
        {
            var mi = new MenuItem { Header = label, ToolTip = curPath };
            mi.Click += (_, _) => PickDownloadFolder(key);
            cm.Items.Add(mi);
        }
        AddPickItem("Genel İndirme Klasörünü Değiştir...", "all", d.DownloadsDir);
        AddPickItem("Video Klasörünü Değiştir...", "videos", d.DirVideos);
        AddPickItem("Müzik Klasörünü Değiştir...", "music", d.DirMusic);
        AddPickItem("Manhwa / Manga Klasörünü Değiştir...", "manhwa", d.DirManhwa);
        AddPickItem("E-Kitap Klasörünü Değiştir...", "ebooks", d.DirEbooks);
        cm.Items.Add(new Separator());

        var askMi = new MenuItem { Header = "Her İndirmeden Önce Konum Sor", IsCheckable = true, IsChecked = d.AskDownloadLocation };
        askMi.Click += (_, _) =>
        {
            d.AskDownloadLocation = askMi.IsChecked;
            App.Settings.Save();
        };
        cm.Items.Add(askMi);

        var resetMi = new MenuItem { Header = "Varsayılan Klasörlere Sıfırla" };
        resetMi.Click += (_, _) =>
        {
            App.Settings.ResetDownloadDirsToDefault();
            PushDownloadDirsToOpenSettingsTabs();
        };
        cm.Items.Add(resetMi);

        cm.Items.Add(new Separator());
        var openSetMi = new MenuItem { Header = "Tüm İndirme Ayarlarını Aç..." };
        openSetMi.Click += (_, _) => OpenSettingsTab();
        cm.Items.Add(openSetMi);

        if (sender is FrameworkElement fe)
        {
            cm.PlacementTarget = fe;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        }
        cm.IsOpen = true;
    }

    private void OpenCbzReader_Click(object sender, RoutedEventArgs e) => OpenOrFocusWindow(() => new BookReaderV2Window());

    private void OpenHistoryWindow()
    {
        OpenOrFocusWindow(() =>
        {
            var hw = new HistoryWindow();
            hw.OpenUrlRequested += (u, newTab) => { if (newTab) AddNewTab(u, true); else ActiveTab?.Navigate(u); };
            hw.RestoreSessionRequested += snap => RestoreSessionSnapshot(snap);
            return hw;
        });
    }

    private SessionSnapshot? _pendingRecoverySnapshot;

    private void CheckAndOfferSessionRecovery()
    {
        try
        {
            var curVer = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "2.38.0";
            var prevVer = App.Settings.Data.LastKnownVersion ?? "";
            bool wasUpdated = !string.IsNullOrEmpty(prevVer) && !string.Equals(prevVer, curVer, StringComparison.OrdinalIgnoreCase);
            bool wasCrash = !App.Settings.Data.LastShutdownWasClean;

            App.Settings.Data.LastKnownVersion = curVer;
            App.Settings.Data.LastShutdownWasClean = false;
            App.Settings.Save();

            if (!wasUpdated && !wasCrash) return;

            var snaps = App.Settings.LoadSessionSnapshots();
            var candidate = snaps.FirstOrDefault(s => s.Tabs.Count > 0);
            if (candidate == null) return;

            // Check if those tabs are NOT already restored in this window
            var openUrls = new HashSet<string>(_tabs.Select(t => t.CurrentUrl), StringComparer.OrdinalIgnoreCase);
            int missingCount = candidate.Tabs.Count(t => !openUrls.Contains(t.Url));
            if (missingCount == 0) return;

            _pendingRecoverySnapshot = candidate;
            SessionRecoveryText.Text = wasUpdated
                ? $"Aether v{curVer} sürümüne güncellendi — önceki oturumdaki {missingCount} sekme kurtarılsın mı?"
                : $"Aether beklenmedik şekilde kapandı — önceki oturumdaki {missingCount} sekme geri yüklensin mi?";
            SessionRecoveryBar.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void SessionRecoveryRestore_Click(object sender, RoutedEventArgs e)
    {
        SessionRecoveryBar.Visibility = Visibility.Collapsed;
        if (_pendingRecoverySnapshot != null)
        {
            RestoreSessionSnapshot(_pendingRecoverySnapshot);
            _pendingRecoverySnapshot = null;
        }
    }

    private void SessionRecoveryDismiss_Click(object sender, RoutedEventArgs e)
    {
        SessionRecoveryBar.Visibility = Visibility.Collapsed;
        _pendingRecoverySnapshot = null;
    }

    private void RestoreSessionSnapshot(SessionSnapshot snap)
    {
        if (snap == null || snap.Tabs.Count == 0) return;
        var openUrls = new HashSet<string>(_tabs.Select(t => t.CurrentUrl), StringComparer.OrdinalIgnoreCase);
        int restored = 0;
        BrowserTab? firstRestored = null;
        foreach (var st in snap.Tabs)
        {
            if (string.IsNullOrWhiteSpace(st.Url) || openUrls.Contains(st.Url)) continue;
            var t = AddNewTab(
                st.Url,
                switchTo: false,
                containerName: st.ContainerName,
                startSleeping: restored > 0 && App.Settings.Data.SleepOnStartup,
                initialTitle: st.Title,
                suppressAutoplayOnce: true);
            t.IsPinned = st.IsPinned;
            t.GroupName = st.GroupName;
            t.GroupColor = st.GroupColor;
            t.WorkspaceId = string.IsNullOrWhiteSpace(st.WorkspaceId) ? "default" : st.WorkspaceId;
            t.RestoreNavHistory(st.NavHistory, st.NavHistoryIndex);
            firstRestored ??= t;
            restored++;
        }
        if (restored > 0)
        {
            NormalizeContiguousTabGroups();
            if (firstRestored != null) SwitchToTab(_tabs.IndexOf(firstRestored));
            PersistCurrentSession();
            ShowQuickToast($"↻ {restored} sekme önceki oturumdan kurtarıldı!");
        }
        else
        {
            ShowQuickToast("Bu oturumdaki tüm sekmeler zaten açık.");
        }
    }

    private void OpenHistory_Click(object sender, RoutedEventArgs e) => OpenHistoryWindow();
    private void Speedreader_Click(object sender, RoutedEventArgs e) => ActiveTab?.ToggleSpeedreader();
    private void OpenPrivateWindow_Click(object sender, RoutedEventArgs e) => new MainWindow(isPrivate: true).Show();
    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => OpenSettingsTab("startup");

    public void OpenSettingsTab() => OpenSettingsTab("startup");

    public void OpenSettingsTab(string? section)
    {
        var targetSec = string.IsNullOrWhiteSpace(section) ? "startup" : section.Trim();
        var hash = $"#sec={Uri.EscapeDataString(targetSec)}&y=0";
        // Reuse existing aether://settings tab if already open
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
            {
                SwitchToTab(i);
                _tabs[i].Navigate(SettingsPageGenerator.WriteSettingsHtml(App.Settings) + hash);
                if (_tabs[i].SafeCore != null)
                {
                    var jsSec = JsonSerializer.Serialize(targetSec);
                    _ = _tabs[i].SafeCore!.ExecuteScriptAsync($"try{{const b=document.querySelector('[data-sec='+JSON.stringify({jsSec})+']');if(b&&window.showTab)window.showTab({jsSec},b);window.scrollTo(0,0);}}catch(e){{}}");
                }
                return;
            }
        }
        var settingsUri = SettingsPageGenerator.WriteSettingsHtml(App.Settings) + hash;
        AddNewTab(settingsUri, switchTo: true);
    }

    private void RefreshOpenSettingsTabs()
    {
        foreach (var t in _tabs.ToList())
        {
            if (t.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                _ = RefreshSettingsTabPreservingStateAsync(t);
        }
    }

    private async Task RefreshSettingsTabPreservingStateAsync(BrowserTab? targetTab, string? extraQuery = null)
    {
        var t = targetTab ?? ActiveTab;
        if (t == null) return;
        string sec = "";
        int scrollY = 0;
        try
        {
            if (t.SafeCore != null)
            {
                var raw = await t.SafeCore.ExecuteScriptAsync("window.__getSettingsViewState ? window.__getSettingsViewState() : ''");
                var unescaped = JsonSerializer.Deserialize<string>(raw ?? "\"\"") ?? "";
                if (!string.IsNullOrWhiteSpace(unescaped))
                {
                    using var doc = JsonDocument.Parse(unescaped);
                    if (doc.RootElement.TryGetProperty("sec", out var sp)) sec = sp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("y", out var yp)) scrollY = yp.GetInt32();
                }
            }
        }
        catch { }

        var baseUri = SettingsPageGenerator.WriteSettingsHtml(App.Settings);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var q = string.IsNullOrWhiteSpace(extraQuery) ? $"t={ts}" : $"{extraQuery}&t={ts}";
        var hash = string.IsNullOrWhiteSpace(sec) ? "" : $"#sec={Uri.EscapeDataString(sec)}&y={scrollY}";
        t.Navigate($"{baseUri}?{q}{hash}");
    }

    private async void OnTabSettingsAction(BrowserTab tab, string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var ap) ? (ap.GetString() ?? "") : "";
            var d = App.Settings.Data;

            if (action == "set_field")
            {
                var key = root.GetProperty("key").GetString() ?? "";
                var val = root.GetProperty("value");
                switch (key)
                {
                    case "theme": d.Theme = val.GetString() ?? d.Theme; break;
                    case "customAccent": d.CustomAccent = val.GetString() ?? ""; break;
                    case "tabStyle": d.TabStyle = val.GetString() ?? "brave"; break;
                    case "iconStyle": d.IconStyle = val.GetString() ?? "fluent"; break;
                    case "omniboxAlign": d.OmniboxAlign = val.GetString() ?? "left"; break;
                    case "tabMaxWidth": d.TabMaxWidth = Math.Clamp(val.GetInt32(), 130, 320); break;
                    case "tabCloseMode": d.TabCloseMode = val.GetString() ?? "always"; break;
                    case "tabCloseBehavior": d.TabCloseBehavior = val.GetString() ?? "mru"; break;
                    case "tabAccentLine": d.TabAccentLine = val.GetString() ?? "top"; break;
                    case "showTabHoverPreview": d.ShowTabHoverPreview = val.GetBoolean(); break;
                    case "verticalTabsWidth": d.VerticalTabsWidth = Math.Clamp(val.GetInt32(), 160, 320); break;
                    case "autoHideTopChrome": d.AutoHideTopChrome = val.GetBoolean(); break;
                    case "defaultPageZoom": d.DefaultPageZoom = Math.Clamp(val.GetInt32(), 80, 150); break;
                    case "customSlimScrollbar": d.CustomSlimScrollbar = val.GetBoolean(); break;
                    case "selectionMiniToolbar": d.SelectionMiniToolbar = val.GetBoolean(); break;
                    case "autoPipOnTabSwitch": d.AutoPipOnTabSwitch = val.GetBoolean(); break;
                    case "hoverZoomEnabled": d.HoverZoomEnabled = val.GetBoolean(); break;
                    case "newTabBgOpacity": d.NewTabBgOpacity = Math.Clamp(val.GetInt32(), 20, 100); break;
                    case "newTabBgBlur": d.NewTabBgBlur = Math.Clamp(val.GetInt32(), 0, 20); break;
                    case "newTabBgSaturation": d.NewTabBgSaturation = Math.Clamp(val.GetInt32(), 0, 200); break;
                    case "newTabBgHue": d.NewTabBgHue = Math.Clamp(val.GetInt32(), 0, 360); break;
                    case "newTabVideoSpeed": d.NewTabVideoSpeed = Math.Clamp(val.GetDouble(), 0.25, 2.0); break;
                    case "newTabCanvasFps":
                        int fpsVal = val.GetInt32();
                        d.NewTabCanvasFps = fpsVal is 30 or 60 or 120 or 0 ? fpsVal : 60;
                        break;
                    case "newTabVideoVolume": d.NewTabVideoVolume = Math.Clamp(val.GetInt32(), 0, 100); break;
                    case "newTabParallax": d.NewTabParallax = val.GetBoolean(); break;
                    case "wallpaperPlaylistMode": d.WallpaperPlaylistMode = val.GetString() ?? "off"; break;
                    case "newTabClockFormat": d.NewTabClockFormat = val.GetString() ?? "24h"; break;
                    case "newTabClockSeconds": d.NewTabClockSeconds = val.GetBoolean(); break;
                    case "newTabShowDate": d.NewTabShowDate = val.GetBoolean(); break;
                    case "newTabClockStyle": d.NewTabClockStyle = val.GetString() ?? "minimal"; break;
                    case "newTabGreeting": d.NewTabGreeting = val.GetString() ?? ""; break;
                    case "newTabTileCols": d.NewTabTileCols = Math.Clamp(val.GetInt32(), 4, 8); break;
                    case "newTabTileStyle": d.NewTabTileStyle = val.GetString() ?? "card"; break;
                    case "newTabUseFavicons": d.NewTabUseFavicons = val.GetBoolean(); break;
                    case "uiFontSize": d.UiFontSize = Math.Clamp(val.GetDouble(), 11.0, 15.0); break;
                    case "customNewTabCss": d.CustomNewTabCss = val.GetString() ?? ""; break;
                    case "showBackForwardBtns": d.ShowBackForwardBtns = val.GetBoolean(); break;
                    case "showReloadBtn": d.ShowReloadBtn = val.GetBoolean(); break;
                    case "showTranslateBtn": d.ShowTranslateBtn = val.GetBoolean(); break;
                    case "showStarBtn": d.ShowStarBtn = val.GetBoolean(); break;
                    case "showWorkspaceBtn": d.ShowWorkspaceBtn = val.GetBoolean(); break;
                    case "showStatusPill": d.ShowStatusPill = val.GetBoolean(); break;
                    case "uiDensity": d.UiDensity = val.GetString() ?? "normal"; break;
                    case "omniboxRadius": d.OmniboxRadius = val.GetInt32(); break;
                    case "fontFamily": d.FontFamily = val.GetString() ?? "Segoe UI"; break;
                    case "backdropMode": d.BackdropMode = val.GetString() ?? "none"; break;
                    case "accentWindowBorder": d.AccentWindowBorder = val.GetBoolean(); break;
                    case "animationStyle": d.AnimationStyle = val.GetString() ?? "smooth"; break;
                    case "soundPack":
                        d.SoundPack = val.GetString() ?? "off";
                        UiSoundService.Play("tab_open");
                        break;
                    case "customBrandTitle": d.CustomBrandTitle = val.GetString() ?? "AETHER"; break;
                    case "autoCollapseVerticalTabs": d.AutoCollapseVerticalTabs = val.GetBoolean(); break;
                    case "autoThemeSchedule": d.AutoThemeSchedule = val.GetBoolean(); ApplyScheduledThemeIfEnabled(); break;
                    case "showHomeBtn": d.ShowHomeBtn = val.GetBoolean(); break;
                    case "showShieldsBtn": d.ShowShieldsBtn = val.GetBoolean(); break;
                    case "showMediaCtrlBtn": d.ShowMediaCtrlBtn = val.GetBoolean(); break;
                    case "showVolumeBtn": d.ShowVolumeBtn = val.GetBoolean(); break;
                    case "showMediaPanelBtn": d.ShowMediaPanelBtn = val.GetBoolean(); break;
                    case "gestureLeft": d.GestureLeft = val.GetString() ?? "nav_back"; break;
                    case "gestureRight": d.GestureRight = val.GetString() ?? "nav_forward"; break;
                    case "gestureDown": d.GestureDown = val.GetString() ?? "new_tab"; break;
                    case "gestureUp": d.GestureUp = val.GetString() ?? "scroll_top"; break;
                    case "newTabStyle": d.NewTabStyle = val.GetString() ?? "aurora"; break;
                    case "newTabWallpaperUrl":
                        d.NewTabWallpaperUrl = (val.GetString() ?? "").Trim().Trim('"');
                        if (!string.IsNullOrWhiteSpace(d.NewTabWallpaperUrl)) d.NewTabStyle = "wallpaper";
                        break;
                    case "newTabVideoUrl":
                        d.NewTabVideoUrl = (val.GetString() ?? "").Trim().Trim('"');
                        if (!string.IsNullOrWhiteSpace(d.NewTabVideoUrl)) d.NewTabStyle = "video";
                        break;
                    case "newTabShowClock": d.NewTabShowClock = val.GetBoolean(); break;
                    case "newTabShowStats": d.NewTabShowStats = val.GetBoolean(); break;
                    case "newTabShowPomodoro": d.NewTabShowPomodoro = val.GetBoolean(); break;
                    case "newTabShowMediaControl": d.NewTabShowMediaControl = val.GetBoolean(); break;
                    case "newTabShowTodo": d.NewTabShowTodo = val.GetBoolean(); break;
                    case "newTabShowQuote": d.NewTabShowQuote = val.GetBoolean(); break;
                    case "newTabShowFreeGames":
                        d.NewTabShowFreeGames = val.GetBoolean();
                        if (d.NewTabShowFreeGames && FreeGamesService.GetCached().Count == 0)
                            _ = Task.Run(async () => { if ((await FreeGamesService.RefreshAsync()).Count > 0) _ = Dispatcher.BeginInvoke(RefreshOpenNewTabs); });
                        break;
                    case "newTabShowGitHubRepos":
                        d.NewTabShowGitHubRepos = val.GetBoolean();
                        break;
                    case "gitHubReposUsername":
                        d.GitHubReposUsername = (val.GetString() ?? "").Trim().TrimStart('@');
                        break;
                    case "newTabTileSize": d.NewTabTileSize = val.GetInt32(); break;
                    case "newTabCardOpacity": d.NewTabCardOpacity = val.GetInt32(); break;
                    case "nativePageBgMode": d.NativePageBgMode = val.GetString() ?? "theme"; break;
                    case "nativePageBgColor1": d.NativePageBgColor1 = val.GetString() ?? "#0E1014"; break;
                    case "nativePageBgColor2": d.NativePageBgColor2 = val.GetString() ?? "#1B1530"; break;
                    case "nativePageBgColor3": d.NativePageBgColor3 = val.GetString() ?? "#0D2233"; break;
                    case "nativePageGradientAngle": d.NativePageGradientAngle = Math.Clamp(val.GetInt32(), 0, 360); break;
                    case "nativePageSurfaceColor": d.NativePageSurfaceColor = val.GetString() ?? ""; break;
                    case "nativePageCardOpacity": d.NativePageCardOpacity = Math.Clamp(val.GetInt32(), 40, 100); break;
                    case "startupMode": d.StartupMode = val.GetString() ?? "restore"; break;
                    case "homeUrl": d.HomeUrl = val.GetString() ?? "https://www.google.com"; break;
                    case "searchEngine": d.SearchEngine = val.GetString() ?? "Google"; break;
                    case "showBookmarksBar": d.ShowBookmarksBar = val.GetBoolean(); break;
                    case "showSidebarRail": d.ShowSidebarRail = val.GetBoolean(); break;
            case "sidebarPosition": d.SidebarPosition = val.GetString() ?? "right"; ApplySidebarPosition(); break;
                    case "verticalTabs":
                        d.VerticalTabs = val.GetBoolean();
                        ApplyVerticalTabsMode(d.VerticalTabs);
                        break;
                    case "shieldsAdBlock": d.ShieldsAdBlock = val.GetBoolean(); UpdateShieldsButton(); break;
                    case "shieldsPopups": d.ShieldsPopups = val.GetBoolean(); break;
                    case "shieldsAggressivePopups": d.ShieldsAggressivePopups = val.GetBoolean(); break;
                    case "shieldsHttpsOnly": d.ShieldsHttpsOnly = val.GetBoolean(); break;
                    case "customShieldRules":
                        d.CustomShieldRules = val.GetString() ?? "";
                        ShieldsService.LoadCachedLists();
                        foreach (var tabItem in _tabs)
                            _ = tabItem.RefreshContentFilterScriptAsync();
                        break;
                    case "cookieBannerBlocker": d.CookieBannerBlocker = val.GetBoolean(); break;
                    case "sponsorBlockEnabled": d.SponsorBlockEnabled = val.GetBoolean(); break;
                    case "autoGameModeEnabled": d.AutoGameModeEnabled = val.GetBoolean(); break;
                    case "stripTrackingParams": d.StripTrackingParams = val.GetBoolean(); d.CleanTrackingUrlsEnabled = d.StripTrackingParams; break;
                    case "antiFingerprint": d.AntiFingerprint = val.GetBoolean(); d.AntiFingerprintingEnabled = d.AntiFingerprint; break;
                    case "blockWebRtcLeak": d.BlockWebRtcLeak = val.GetBoolean(); break;
                    case "sendGpcAndDnt": d.SendGpcAndDnt = val.GetBoolean(); break;
                    case "strictRefererPrivacy": d.StrictRefererPrivacy = val.GetBoolean(); break;
                    case "shieldsPhishingGuard": d.ShieldsPhishingGuard = val.GetBoolean(); break;
                    case "blockBeaconAndPings": d.BlockBeaconAndPings = val.GetBoolean(); break;
                    case "clearDataOnExit": d.ClearDataOnExit = val.GetBoolean(); break;
                    case "trackingPreventionLevel":
                        d.TrackingPreventionLevel = val.GetString() ?? "balanced";
                        foreach (var w in App.OpenWindows)
                            foreach (var t in w._tabs)
                                t.ApplyTrackingPreventionLevel();
                        break;
                    case "dnsOverHttpsProvider":
                        d.DnsOverHttpsProvider = val.GetString() ?? "system";
                        ShowQuickToast("● Şifreli DNS (DoH) güncellendi — tam etkinleşmesi için tarayıcıyı yeniden başlatın.");
                        break;
                    case "mouseGesturesEnabled":
                        d.MouseGesturesEnabled = val.GetBoolean();
                        foreach (var w in App.OpenWindows)
                            foreach (var t in w._tabs)
                                if (!t.IsSleeping && t.SafeCore != null)
                                    _ = t.SafeCore.ExecuteScriptAsync(d.MouseGesturesEnabled
                                        ? PowerSuiteService.BuildMouseGesturesJs()
                                        : "window.__aetherGesturesEnabled = false;");
                        break;
                    case "tabHoverPreviewEnabled": d.TabHoverPreviewEnabled = val.GetBoolean(); d.ShowTabHoverPreview = d.TabHoverPreviewEnabled; break;
                    case "offerSavePasswords": d.OfferSavePasswords = val.GetBoolean(); break;
                    case "blockAutoplay": d.BlockAutoplay = val.GetBoolean(); break;
                    case "forceDarkModeGlobal":
                        d.ForceDarkModeGlobal = val.GetBoolean();
                        ApplyForceDarkToAllWindows();
                        break;
                    case "defaultVideoQuality": d.DefaultVideoQuality = val.GetString() ?? "best"; break;
                    case "autoDownloadSubtitles": d.AutoDownloadSubtitles = val.GetBoolean(); break;
                    case "showIdmVideoBadge":
                        d.ShowIdmVideoBadge = val.GetBoolean();
                        foreach (var w in App.OpenWindows) w.UpdateIdmVideoBadge();
                        break;
                    case "subtitleLangs": d.SubtitleLangs = val.GetString() ?? "tr,en"; break;
                    case "parallelFragments": d.ParallelFragments = val.GetInt32(); break;
                    case "manhwaPackCbz": d.ManhwaPackCbz = val.GetBoolean(); break;
                    case "manhwaDeleteRaw": d.ManhwaDeleteRaw = val.GetBoolean(); break;
                    case "askDownloadLocation": d.AskDownloadLocation = val.GetBoolean(); break;
                    case "openDownloadsInAetherPlayer": d.OpenDownloadsInAetherPlayer = val.GetBoolean(); break;
                    case "autoSyncOnStartStop": d.AutoSyncOnStartStop = val.GetBoolean(); break;
                    case "autoSleepMinutes":
                        d.AutoSleepMinutes = Math.Clamp(val.GetInt32(), 0, 240);
                        d.SleepMemoryPreset = "custom";
                        break;
                    case "sleepMaxAwakeTabs":
                        d.SleepMaxAwakeTabs = Math.Clamp(val.GetInt32(), 0, 50);
                        d.SleepMemoryPreset = "custom";
                        break;
                    case "sleepOnStartup": d.SleepOnStartup = val.GetBoolean(); break;
                    case "sleepProtectAudioTabs": d.SleepProtectAudioTabs = val.GetBoolean(); break;
                    case "sleepProtectPinnedTabs": d.SleepProtectPinnedTabs = val.GetBoolean(); break;
                    case "sleepProtectActiveWorkspace": d.SleepProtectActiveWorkspace = val.GetBoolean(); break;
                    case "sleepFadeVisual":
                        d.SleepFadeVisual = val.GetBoolean();
                        RebuildTabStrips();
                        break;
                    case "ecoMode":
                        d.EcoMode = val.GetBoolean();
                        foreach (var w in App.OpenWindows)
                            foreach (var t in w._tabs)
                                t.ApplyMemoryTargetLevel(d.EcoMode);
                        ShowQuickToast(d.EcoMode ? "Eko Modu açıldı (Düşük RAM & GPU)" : "Eko Modu kapatıldı");
                        break;
                    case "autoSuspendBackgroundTabs":
                        d.AutoSuspendBackgroundTabs = val.GetBoolean();
                        break;
                    case "suspendOnMinimize":
                        d.SuspendOnMinimize = val.GetBoolean();
                        break;
                    case "gpuPreference":
                        d.GpuPreference = val.GetString() ?? "auto";
                        Win11Dwm.ApplyWindowsGpuPreference(d.GpuPreference);
                        ShowQuickToast(d.GpuPreference == "low_power"
                            ? "Dahili GPU (Güç Tasarrufu) atandı — yeniden başlatınca tam devreye girer"
                            : (d.GpuPreference == "no_gpu"
                                ? "Sıfır GPU modu seçildi — yeniden başlatınca devreye girer"
                                : "Ekran kartı tercihi Otomatik (Windows) yapıldı"));
                        break;
                }
                App.Settings.Save();
                if (key.StartsWith("newTab", StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("nativePage", StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("wallpaper", StringComparison.OrdinalIgnoreCase) ||
                    key is "theme" or "customAccent" or "customBrandTitle" or "gitHubReposUsername")
                {
                    App.Settings.WriteSpeedDialHtml();
                    RefreshOpenNewTabs();
                }
                if (key == "theme")
                {
                    var curMode = App.Settings.GetActiveBrowserMode();
                    if (curMode != null && !string.IsNullOrWhiteSpace(curMode.Theme))
                        curMode.Theme = d.Theme;
                    if (!string.IsNullOrWhiteSpace(_activeWorkspaceId))
                        d.WorkspaceThemes.Remove(_activeWorkspaceId);
                    App.Settings.Save();
                }
                if (key is "theme" or "customAccent" or "backdropMode" or "accentWindowBorder" or "iconStyle" or "tabStyle" or
                    "tabCloseMode" or "uiDensity" or "uiFontSize" or "cornerStyle" or "omniboxRadius" or "fontFamily" or
                    "toolbarPosition" or "showHomeBtn" or "showShieldsBtn" or "showMediaCtrlBtn" or "showVolumeBtn" or
                    "showMediaPanelBtn" or "showBackForwardBtns" or "showReloadBtn" or "showTranslateBtn" or "showStarBtn" or
                    "showWorkspaceBtn" or "autoHideTopChrome" or "verticalTabs" or "verticalTabsWidth" or "autoCollapseVerticalTabs" or
                    "autoThemeSchedule" or "dayTheme" or "nightTheme" or
                    "showBookmarksBar" or "showSidebarRail" or "omniboxAlign" or "tabMaxWidth" or "tabAccentLine")
                {
                    App.ApplyTheme(d.Theme);
                    foreach (var w in App.OpenWindows.ToList())
                        w.ApplyAestheticPreferences();
                }
            }
            else if (action == "apply_sleep_preset")
            {
                var preset = root.GetProperty("value").GetString() ?? "balanced";
                var cfg = App.Settings.Data;
                cfg.SleepMemoryPreset = preset;
                switch (preset)
                {
                    case "off":
                        cfg.AutoSleepMinutes = 0; cfg.SleepMaxAwakeTabs = 0; cfg.SleepOnStartup = false;
                        break;
                    case "balanced":
                        cfg.AutoSleepMinutes = 15; cfg.SleepMaxAwakeTabs = 8; cfg.SleepOnStartup = true;
                        cfg.SleepProtectAudioTabs = true; cfg.SleepProtectPinnedTabs = true;
                        break;
                    case "aggressive":
                        cfg.AutoSleepMinutes = 5; cfg.SleepMaxAwakeTabs = 4; cfg.SleepOnStartup = true;
                        cfg.SleepProtectAudioTabs = true; cfg.SleepProtectPinnedTabs = true;
                        break;
                    case "ultra":
                        cfg.AutoSleepMinutes = 2; cfg.SleepMaxAwakeTabs = 2; cfg.SleepOnStartup = true;
                        cfg.SleepProtectAudioTabs = true; cfg.SleepProtectPinnedTabs = true;
                        break;
                }
                App.Settings.Save();
                SleepIdleTabs();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "add_never_sleep_domain")
            {
                var rawDom = (root.GetProperty("value").GetString() ?? "").Trim().ToLowerInvariant();
                if (Uri.TryCreate(rawDom.Contains("://") ? rawDom : "https://" + rawDom, UriKind.Absolute, out var du))
                    rawDom = du.Host;
                if (!string.IsNullOrWhiteSpace(rawDom) && !App.Settings.Data.NeverSleepDomains.Any(x => x.Equals(rawDom, StringComparison.OrdinalIgnoreCase)))
                {
                    App.Settings.Data.NeverSleepDomains.Add(rawDom);
                    App.Settings.Save();
                }
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "remove_never_sleep_domain")
            {
                var dom = root.GetProperty("value").GetString() ?? "";
                App.Settings.Data.NeverSleepDomains.RemoveAll(x => x.Equals(dom, StringComparison.OrdinalIgnoreCase));
                App.Settings.Save();
            }
            else if (action == "wake_all_tabs")
            {
                int woke = 0;
                foreach (var t in _tabs)
                {
                    if (t.IsSleeping) { t.WakeTab(); woke++; }
                }
                RebuildTabStrips();
                App.ActivityLog.Log("PERF", "INFO", $"○ {woke} uyuyan sekme uyandırıldı.");
            }
            else if (action == "remove_shield_whitelist")
            {
                var host = root.GetProperty("value").GetString() ?? "";
                App.Settings.ToggleShieldsForHost(host);
                UpdateShieldsButton();
            }
            else if (action == "toggle_filter_list")
            {
                var id = root.GetProperty("value").GetString() ?? "";
                var list = App.Settings.Data.DisabledFilterLists;
                if (list.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)))
                    list.RemoveAll(x => x.Equals(id, StringComparison.OrdinalIgnoreCase));
                else
                    list.Add(id);
                App.Settings.Save();
                ShieldsService.LoadCachedLists();
                UpdateShieldsButton();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "sync_ublock")
            {
                var report = await ShieldsService.SyncOfficialListsAsync(forceRefresh: true);
                await ContentFilterEngine.SyncBraveScriptletsAsync(App.Settings.ProfileDir, force: true);
                foreach (var tabItem in _tabs) _ = tabItem.RefreshContentFilterScriptAsync();
                UpdateShieldsButton();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
                MessageBox.Show(report.Summary, "◈ Aether Kalkan Listeleri");
            }
            else if (action == "clear_browsing_data")
            {
                await ClearAllBrowsingDataAsync();
            }
            else if (action == "set_lock_pin")
            {
                var pin = (root.GetProperty("value").GetString() ?? "").Trim();
                if (pin.Length >= 4)
                {
                    App.Settings.Data.BrowserLockPin = LockSecurityCrypto.HashPin(pin);
                    App.Settings.Save();
                    MessageBox.Show("Tarayıcı kilidi PIN şifresi SHA-256 ile güvenle kaydedildi!\nCtrl+Shift+L ile tarayıcıyı tam ekran kilitleyebilirsin.", "● Tarayıcı Kilidi");
                }
            }
            else if (action == "clear_lock_pin")
            {
                App.Settings.Data.BrowserLockPin = "";
                App.Settings.Save();
                MessageBox.Show("Tarayıcı kilidi PIN şifresi kaldırıldı.", "● Tarayıcı Kilidi");
            }
            else if (action == "lock_browser")
            {
                LockBrowser();
            }
            else if (action == "save_lock_alert")
            {
                var cfg = App.Settings.Data;
                if (root.TryGetProperty("email", out var em)) cfg.LockAlertEmail = (em.GetString() ?? "").Trim();
                if (root.TryGetProperty("webhookUrl", out var wh)) cfg.LockAlertWebhookUrl = (wh.GetString() ?? "").Trim();
                if (root.TryGetProperty("smtpHost", out var sh)) cfg.LockAlertSmtpHost = (sh.GetString() ?? "smtp.gmail.com").Trim();
                if (root.TryGetProperty("smtpPort", out var sp)) cfg.LockAlertSmtpPort = Math.Clamp(sp.GetInt32(), 1, 65535);
                if (root.TryGetProperty("smtpUser", out var su)) cfg.LockAlertSmtpUser = (su.GetString() ?? "").Trim();
                if (root.TryGetProperty("smtpPass", out var pw))
                {
                    var pStr = (pw.GetString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(pStr)) cfg.LockAlertSmtpPass = LockSecurityCrypto.ProtectSecret(pStr);
                }
                App.Settings.Save();
                MessageBox.Show("Tarayıcı Kilidi güvenlik uyarısı ayarları kaydedildi!", "! Güvenlik Uyarısı");
            }
            else if (action == "test_lock_alert")
            {
                var (ok, summary) = await LockAlertService.SendFailedAttemptAlertAsync(App.Settings, 3, isTest: true);
                MessageBox.Show(summary, ok ? "✓ Test Uyarısı Gönderildi" : "! Test Uyarısı Durumu");
            }
            else if (action == "factory_reset_settings")
            {
                App.Settings.ResetToFactoryDefaults();
                App.ApplyTheme(App.Settings.Data.Theme);
                App.Settings.WriteSpeedDialHtml();
                foreach (var w in App.OpenWindows)
                {
                    w.ApplyEffectiveThemeForActiveTab(force: true);
                    w.RebuildBookmarksBar();
                    w.RebuildWebPanelSwitcher();
                    w.RefreshOpenNewTabs();
                }
                ShowQuickToast("↺ Tüm tarayıcı ayarları fabrika varsayılanlarına sıfırlandı.");
            }
            else if (action == "install_update_pulse")
            {
                ShowQuickToast("↓ Aether Pulse indiriliyor / güncelleniyor...");
                var (ok, msg) = await GitHubUpdateService.InstallOrUpdatePulseAsync(App.Settings.Data.GitHubUpdateRepo, s => Dispatcher.BeginInvoke(() => ShowQuickToast(s)));
                ApplyInstalledComponentVisibility();
                ShowQuickToast(ok ? $"✓ {msg}" : $"! {msg}", 3800);
                RefreshOpenSettingsTabs();
            }
            else if (action == "install_update_ytdlp")
            {
                ShowQuickToast("↓ yt-dlp indiriliyor / güncelleniyor...");
                var path = await MediaToolsManager.EnsureYtDlpAsync(s => Dispatcher.BeginInvoke(() => ShowQuickToast(s)), forceUpdate: true);
                RefreshMediaToolsStatusUi();
                ShowQuickToast(path != null ? "✓ yt-dlp kuruldu / güncellendi." : "! yt-dlp indirilemedi.", 3200);
                RefreshOpenSettingsTabs();
            }
            else if (action == "install_update_ffmpeg")
            {
                ShowQuickToast("↓ FFmpeg & FFprobe indiriliyor (~80 MB)...");
                var path = await MediaToolsManager.EnsureFfmpegAsync(s => Dispatcher.BeginInvoke(() => ShowQuickToast(s)), forceUpdate: true);
                RefreshMediaToolsStatusUi();
                ShowQuickToast(path != null ? "✓ FFmpeg & FFprobe kuruldu / güncellendi." : "! FFmpeg indirilemedi.", 3200);
                RefreshOpenSettingsTabs();
            }
            else if (action == "toggle_folio_component")
            {
                try
                {
                    var cfgPath = Path.Combine(AppContext.BaseDirectory, "components.json");
                    bool folioOn = true;
                    bool pulseOn = true;
                    if (File.Exists(cfgPath))
                    {
                        using var cdoc = JsonDocument.Parse(File.ReadAllText(cfgPath));
                        if (cdoc.RootElement.TryGetProperty("bookReader", out var br) && br.ValueKind == JsonValueKind.False) folioOn = false;
                        if (cdoc.RootElement.TryGetProperty("mediaPlayer", out var mp) && mp.ValueKind == JsonValueKind.False) pulseOn = false;
                    }
                    folioOn = !folioOn;
                    File.WriteAllText(cfgPath, $"{{\n  \"bookReader\": {(folioOn ? "true" : "false")},\n  \"mediaPlayer\": {(pulseOn ? "true" : "false")}\n}}");
                    if (SidebarBookReaderBtn != null) SidebarBookReaderBtn.Visibility = folioOn ? Visibility.Visible : Visibility.Collapsed;
                    ShowQuickToast(folioOn ? "✓ Aether Folio aktifleştirildi." : "Aether Folio devre dışı bırakıldı.");
                    RefreshOpenSettingsTabs();
                }
                catch (Exception ex) { ShowQuickToast("! Bileşen ayarı güncellenemedi: " + ex.Message); }
            }
            else if (action == "install_dotnet9")
            {
                try { Process.Start(new ProcessStartInfo("https://aka.ms/dotnet/9.0/windowsdesktop-runtime-win-x64.exe") { UseShellExecute = true }); } catch { }
                ShowQuickToast("↓ .NET 9 Desktop Runtime indirici açıldı.");
            }
            else if (action == "sd_add")
            {
                App.Settings.EnsureSpeedDialInitialized();
                var rawUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "").Trim() : "";
                var rawTitle = root.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "").Trim() : "";
                if (!string.IsNullOrWhiteSpace(rawUrl))
                {
                    if (!rawUrl.Contains("://")) rawUrl = "https://" + rawUrl;
                    if (string.IsNullOrWhiteSpace(rawTitle))
                        rawTitle = Uri.TryCreate(rawUrl, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : rawUrl;
                    App.Settings.Data.SpeedDialItems.Add(new BookmarkItem { Title = rawTitle, Url = rawUrl });
                    App.Settings.Save();
                    RefreshOpenNewTabs();
                    if (root.TryGetProperty("fromSettings", out var fs) && fs.GetBoolean())
                        _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "sd_remove")
            {
                App.Settings.EnsureSpeedDialInitialized();
                if (root.TryGetProperty("index", out var ip) && ip.TryGetInt32(out int idx) &&
                    idx >= 0 && idx < App.Settings.Data.SpeedDialItems.Count)
                {
                    App.Settings.Data.SpeedDialItems.RemoveAt(idx);
                    App.Settings.Save();
                    RefreshOpenNewTabs();
                    if (root.TryGetProperty("fromSettings", out var fs) && fs.GetBoolean())
                        _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "sd_move")
            {
                App.Settings.EnsureSpeedDialInitialized();
                int idx = root.TryGetProperty("index", out var ip) && ip.TryGetInt32(out var iv) ? iv : -1;
                int delta = root.TryGetProperty("delta", out var dp) && dp.TryGetInt32(out var dv) ? dv : 0;
                int target = idx + delta;
                var list = App.Settings.Data.SpeedDialItems;
                if (idx >= 0 && idx < list.Count && target >= 0 && target < list.Count && target != idx)
                {
                    var item = list[idx];
                    list.RemoveAt(idx);
                    list.Insert(target, item);
                    App.Settings.Save();
                    RefreshOpenNewTabs();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "wp_add")
            {
                var rawUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "").Trim() : "";
                var rawName = root.TryGetProperty("name", out var np) ? (np.GetString() ?? "").Trim() : "";
                var rawIcon = root.TryGetProperty("icon", out var icp) ? (icp.GetString() ?? "").Trim() : "◎";
                bool mob = root.TryGetProperty("mobile", out var mp) && mp.GetBoolean();
                if (!string.IsNullOrWhiteSpace(rawUrl))
                {
                    if (!rawUrl.Contains("://")) rawUrl = "https://" + rawUrl;
                    if (string.IsNullOrWhiteSpace(rawName))
                        rawName = Uri.TryCreate(rawUrl, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : rawUrl;
                    App.Settings.Data.WebPanels.Add(new WebPanelItem { Name = rawName, Icon = string.IsNullOrWhiteSpace(rawIcon) ? "◎" : rawIcon, Url = rawUrl, MobileMode = mob, ZoomPercent = 100 });
                    App.Settings.Save();
                    foreach (var w in App.OpenWindows) w.RebuildWebPanelSwitcher();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "wp_remove")
            {
                if (root.TryGetProperty("index", out var ip) && ip.TryGetInt32(out int idx) &&
                    idx >= 0 && idx < App.Settings.Data.WebPanels.Count)
                {
                    DeleteWebPanel(idx);
                    foreach (var w in App.OpenWindows) if (w != this) w.RebuildWebPanelSwitcher();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "wp_move")
            {
                int idx = root.TryGetProperty("index", out var ip) && ip.TryGetInt32(out var iv) ? iv : -1;
                int delta = root.TryGetProperty("delta", out var dp) && dp.TryGetInt32(out var dv) ? dv : 0;
                MoveWebPanel(idx, delta);
                foreach (var w in App.OpenWindows) if (w != this) w.RebuildWebPanelSwitcher();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "wp_toggle_mobile")
            {
                if (root.TryGetProperty("index", out var ip) && ip.TryGetInt32(out int idx) &&
                    idx >= 0 && idx < App.Settings.Data.WebPanels.Count)
                {
                    var item = App.Settings.Data.WebPanels[idx];
                    item.MobileMode = !item.MobileMode;
                    App.Settings.Save();
                    if (_webPanelTabs.TryGetValue(item.Url, out var wpTab))
                        wpTab.SetMobileUserAgent(item.MobileMode, reloadIfReady: true);
                    UpdateWebPanelToolbarState();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "add_wallpaper_item")
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Aether Wallpaper Studio — Canlı Sahne Ekle",
                    Filter = "Canlı Sahneler (*.mp4;*.webm;*.mkv;*.html;*.gif;*.png;*.jpg;*.webp)|*.mp4;*.webm;*.mkv;*.html;*.htm;*.gif;*.png;*.jpg;*.jpeg;*.webp|Tüm Dosyalar|*.*"
                };
                if (dlg.ShowDialog() == true)
                {
                    var kind = WallpaperStudioService.InferKindFromPath(dlg.FileName);
                    var item = new WallpaperLibraryItem
                    {
                        Title = Path.GetFileNameWithoutExtension(dlg.FileName),
                        Kind = kind,
                        FilePath = dlg.FileName,
                        PreviewPath = kind == "image" ? dlg.FileName : "",
                        Source = "local"
                    };
                    App.Settings.Data.WallpaperLibrary.Insert(0, item);
                    App.Settings.Data.ActiveWallpaperId = item.Id;
                    App.Settings.Save();
                    RefreshOpenNewTabs();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "scan_wallpaper_engine")
            {
                var found = WallpaperStudioService.ScanSteamWallpaperEngine();
                int added = 0;
                foreach (var w in found)
                {
                    if (!App.Settings.Data.WallpaperLibrary.Any(x => x.FilePath.Equals(w.FilePath, StringComparison.OrdinalIgnoreCase)))
                    {
                        App.Settings.Data.WallpaperLibrary.Add(w);
                        added++;
                    }
                }
                App.Settings.Save();
                if (added > 0)
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                MessageBox.Show(
                    found.Count == 0
                        ? "Bilgisayarda Steam Wallpaper Engine atölye klasörü (431960) veya uyumlu Video/Web duvar kağıdı bulunamadı.\nİstersen 'Video / HTML / Resim Ekle' ile herhangi bir yerel sahne ekleyebilirsin."
                        : $"Steam Wallpaper Engine taraması tamamlandı!\nBulunan Video/Web sahne: {found.Count}\nKütüphaneye yeni eklenen: {added}",
                    "✦ Aether Wallpaper Studio");
            }
            else if (action == "select_wallpaper_item")
            {
                var id = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "") : "";
                App.Settings.Data.ActiveWallpaperId = id;
                App.Settings.Save();
                RefreshOpenNewTabs();
            }
            else if (action == "delete_wallpaper_item")
            {
                var id = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "") : "";
                App.Settings.Data.WallpaperLibrary.RemoveAll(w => w.Id == id);
                if (App.Settings.Data.ActiveWallpaperId == id) App.Settings.Data.ActiveWallpaperId = "";
                App.Settings.Save();
                RefreshOpenNewTabs();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "cycle_wallpaper_next")
            {
                var lib = App.Settings.Data.WallpaperLibrary.Where(w => File.Exists(w.FilePath)).ToList();
                if (lib.Count > 1)
                {
                    int cur = lib.FindIndex(w => w.Id == App.Settings.Data.ActiveWallpaperId);
                    App.Settings.Data.ActiveWallpaperId = lib[(cur + 1) % lib.Count].Id;
                    App.Settings.Save();
                    RefreshOpenNewTabs();
                }
            }
            else if (action == "sleep_bg_tabs")
            {
                SleepAllBackgroundTabs();
                MessageBox.Show("Arka plan sekmeleri uyutuldu — RAM temizlendi!", "Performans");
            }
            else if (action == "register_default_browser")
            {
                var exe = Environment.ProcessPath ?? "";
                var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
                var (ok, msg) = Win11Dwm.RegisterAsDefaultBrowser(exe, File.Exists(ico) ? ico : exe);
                if (ok) try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
                else MessageBox.Show(msg, "Varsayılan Tarayıcı");
            }
            else if (action == "nt_media_sync")
            {
                PushMediaStateToNewTabs();
            }
            else if (action == "nt_media_cmd")
            {
                var cmd = root.TryGetProperty("cmd", out var cEl) ? (cEl.GetString() ?? "") : "";
                var mt = FindBestMediaTab();
                if (mt != null)
                {
                    if (cmd == "focus")
                    {
                        var ownerWin = App.OpenWindows.FirstOrDefault(w => w._tabs.Contains(mt));
                        if (ownerWin != null)
                        {
                            int mi = ownerWin._tabs.IndexOf(mt);
                            if (mi >= 0) ownerWin.SwitchToTab(mi);
                            ownerWin.Activate();
                        }
                    }
                    else if (cmd == "mute") { mt.SetVolume(mt.VolumePercent, !mt.IsMuted); RebuildTabStrips(); UpdateVolumeButton(); }
                    else if (cmd == "prev") _ = mt.ControlMediaAsync("back");
                    else if (cmd == "next") _ = mt.ControlMediaAsync("fwd");
                    else _ = mt.ControlMediaAsync("toggle");
                    _ = Task.Delay(350).ContinueWith(_ => Dispatcher.BeginInvoke(PushMediaStateToNewTabs));
                }
            }
            else if (action == "set_custom_shortcut")
            {
                var cmd = root.GetProperty("cmd").GetString() ?? "";
                var combo = root.GetProperty("combo").GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    App.Settings.Data.CustomShortcuts[cmd] = combo;
                    App.Settings.Save();
                }
            }
            else if (action == "reset_custom_shortcuts")
            {
                App.Settings.Data.CustomShortcuts.Clear();
                App.Settings.Save();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "open_search_keywords")
            {
                new SearchKeywordsWindow { Owner = this }.ShowDialog();
            }
            else if (action == "open_site_permissions")
            {
                OpenSitePermissionsManager();
            }
            else if (action == "clear_browsing_data")
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var t = ActiveTab ?? _tabs.FirstOrDefault(x => x.SafeCore != null);
                    if (t != null) await t.ClearAllBrowsingDataAsync();
                    App.History.ClearRange("all");
                    App.ActivityLog.Log("PRIVACY", "SUCCESS", "Ayarlar üzerinden tüm tarama izleri temizlendi.");
                    ShowQuickToast("◌ Tüm çerezler, önbellek ve tarama geçmişi temizlendi!");
                });
            }
            else if (action == "open_keybindings_editor")
            {
                new KeybindingsEditorWindow { Owner = this }.ShowDialog();
            }
            else if (action == "open_profile_switcher")
            {
                new ProfileSwitcherWindow { Owner = this }.ShowDialog();
            }
            else if (action == "open_whatsnew")
            {
                var uri = $"{WhatsNewPageGenerator.WriteWhatsNewHtml(App.Settings)}?t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
                var existing = _tabs.FirstOrDefault(t => GetInternalPageKind(t.CurrentUrl) == "whatsnew");
                if (existing != null)
                {
                    SwitchToTab(_tabs.IndexOf(existing));
                    existing.Navigate(uri);
                }
                else
                {
                    AddNewTab(uri, switchTo: true);
                }
            }
            else if (action == "open_whatsnew_version")
            {
                var ver = root.TryGetProperty("value", out var vp) ? vp.GetString() : null;
                var uri = WhatsNewPageGenerator.WriteWhatsNewHtml(App.Settings, ver);
                if (GetInternalPageKind(tab.CurrentUrl) == "whatsnew")
                {
                    tab.Navigate($"{uri}?t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
                }
                else
                {
                    var existing = _tabs.FirstOrDefault(t => GetInternalPageKind(t.CurrentUrl) == "whatsnew");
                    if (existing != null)
                    {
                        SwitchToTab(_tabs.IndexOf(existing));
                        existing.Navigate($"{uri}?t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
                    }
                    else
                    {
                        AddNewTab(uri, switchTo: true);
                    }
                }
            }
            else if (action == "save_and_check_github_update")
            {
                var raw = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "") : "";
                var norm = GitHubUpdateService.NormalizeRepoSlug(raw);
                App.Settings.Data.GitHubUpdateRepo = string.IsNullOrWhiteSpace(norm) ? raw.Trim() : norm;
                App.Settings.Save();
                _ = CheckGitHubUpdatesAsync(manual: true);
            }
            else if (action == "export_profile_backup")
            {
                ExportAetherProfileBackup();
            }
            else if (action == "import_profile_backup")
            {
                ImportAetherProfileBackup();
            }
            else if (action == "import_chromium_bookmarks")
            {
                ImportChromiumBookmarks();
            }
            else if (action == "pick_sync_folder")
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "Aether Sync — Şifreli Senkronizasyon Klasörünü Seç (OneDrive / Google Drive / Yerel)",
                    InitialDirectory = Directory.Exists(App.Settings.Data.SyncFolderPath)
                        ? App.Settings.Data.SyncFolderPath
                        : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                };
                if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
                {
                    App.Settings.Data.SyncFolderPath = dlg.FolderName.Trim();
                    App.Settings.Save();
                    ShowQuickToast($"▤ Senkron klasörü ayarlandı: {App.Settings.Data.SyncFolderPath}");
                    if (ActiveTab != null && ActiveTab.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                        _ = RefreshSettingsTabPreservingStateAsync(ActiveTab);
                }
            }
            else if (action == "save_sync_passphrase")
            {
                var pass = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "") : "";
                ProfileSyncService.SetStoredPassphrase(App.Settings.Data, pass);
                App.Settings.Save();
                ShowQuickToast(string.IsNullOrWhiteSpace(pass)
                    ? "Senkron parolası kaldırıldı (varsayılan AES-256 anahtarı aktif)."
                    : "● Senkron parolası DPAPI korumasıyla kaydedildi.");
            }
            else if (action == "run_folder_sync")
            {
                var res = ProfileSyncService.SyncBidirectional(App.Settings, isShutdown: false);
                ShowQuickToast(res.Ok ? $"✓ {res.Message}" : $"! {res.Message}");
                if (res.Ok)
                {
                    if (res.NeedsUiRefresh)
                    {
                        RebuildBookmarksBar();
                        UpdateWorkspaceButton();
                        ApplyEffectiveThemeForActiveTab(force: true);
                    }
                    if (ActiveTab != null && ActiveTab.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                        _ = RefreshSettingsTabPreservingStateAsync(ActiveTab);
                }
            }
            else if (action == "export_folder_sync")
            {
                var res = ProfileSyncService.ExportToFolder(App.Settings);
                ShowQuickToast(res.Ok ? $"↑ {res.Message}" : $"! {res.Message}");
                if (res.Ok && ActiveTab != null && ActiveTab.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                    _ = RefreshSettingsTabPreservingStateAsync(ActiveTab);
            }
            else if (action == "import_folder_sync")
            {
                var res = ProfileSyncService.ImportFromFolder(App.Settings, applyPrefs: true);
                ShowQuickToast(res.Ok ? $"↓ {res.Message}" : $"! {res.Message}");
                if (res.Ok)
                {
                    RebuildBookmarksBar();
                    UpdateWorkspaceButton();
                    ApplyEffectiveThemeForActiveTab(force: true);
                    if (ActiveTab != null && ActiveTab.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                        _ = RefreshSettingsTabPreservingStateAsync(ActiveTab);
                }
            }
            else if (action == "set_ui_language")
            {
                var lang = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "auto") : "auto";
                App.Settings.Data.UiLanguage = lang;
                App.Settings.Save();
                App.Settings.WriteSpeedDialHtml();
                var settingsUri = SettingsPageGenerator.WriteSettingsHtml(App.Settings);
                foreach (var w in App.OpenWindows.ToList())
                {
                    w.ApplyUiLanguage();
                    w.RefreshOpenNewTabs();
                    foreach (var t in w._tabs.ToList())
                    {
                        if (t.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                            _ = w.RefreshSettingsTabPreservingStateAsync(t, $"lang={LocalizationService.CurrentCode}");
                        else if (GetInternalPageKind(t.CurrentUrl) == "whatsnew")
                        {
                            var openVer = ExtractWhatsNewVersionFromUrl(t.CurrentUrl);
                            t.Navigate($"{WhatsNewPageGenerator.WriteWhatsNewHtml(App.Settings, openVer)}?lang={LocalizationService.CurrentCode}&t={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
                        }
                    }
                }
                ShowQuickToast(LocalizationService.T("toast.lang_changed"));
            }
            else if (action == "open_settings_page")
            {
                var reqSec = root.TryGetProperty("section", out var sp) ? (sp.GetString() ?? "startup") : "startup";
                OpenSettingsTab(reqSec);
            }
            else if (action == "add_keyword_engine")
            {
                var kw = (root.GetProperty("keyword").GetString() ?? "").Trim();
                var name = (root.GetProperty("name").GetString() ?? "").Trim();
                var tpl = (root.GetProperty("url").GetString() ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(kw) && !string.IsNullOrWhiteSpace(tpl))
                {
                    if (!tpl.Contains("{q}")) tpl += "{q}";
                    App.Settings.Data.KeywordSearchEngines.RemoveAll(k => k.Keyword.Equals(kw, StringComparison.OrdinalIgnoreCase));
                    App.Settings.Data.KeywordSearchEngines.Add(new KeywordEngineItem { Keyword = kw, Name = string.IsNullOrWhiteSpace(name) ? kw : name, UrlTemplate = tpl });
                    App.Settings.Save();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "remove_keyword_engine")
            {
                var kw = root.GetProperty("value").GetString() ?? "";
                App.Settings.Data.KeywordSearchEngines.RemoveAll(k => k.Keyword.Equals(kw, StringComparison.OrdinalIgnoreCase));
                App.Settings.Save();
            }
            else if (action == "pick_video_bg_file")
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Canlı Arka Plan Videosu Seç (.mp4 / .webm)",
                    Filter = "Video Dosyaları (*.mp4;*.webm;*.mov)|*.mp4;*.webm;*.mov|Tümü|*.*"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    App.Settings.Data.NewTabVideoUrl = dlg.FileName;
                    App.Settings.Data.NewTabStyle = "video";
                    App.Settings.Save();
                    App.Settings.WriteSpeedDialHtml();
                    RefreshOpenNewTabs();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "pick_wallpaper_file")
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Duvar Kağıdı Görseli Seç",
                    Filter = "Görseller (*.jpg;*.jpeg;*.png;*.webp;*.gif)|*.jpg;*.jpeg;*.png;*.webp;*.gif|Tümü|*.*"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    App.Settings.Data.NewTabWallpaperUrl = dlg.FileName;
                    App.Settings.Data.NewTabStyle = "wallpaper";
                    App.Settings.Save();
                    App.Settings.WriteSpeedDialHtml();
                    RefreshOpenNewTabs();
                    _ = RefreshSettingsTabPreservingStateAsync(tab);
                }
            }
            else if (action == "export_style_profile")
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Aether Stil Profilini Dışa Aktar",
                    Filter = "Aether Stil Profili (*.aetherstyle.json)|*.aetherstyle.json",
                    FileName = $"aether-style-{DateTime.Now:yyyyMMdd}.aetherstyle.json"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    var cfg = App.Settings.Data;
                    var profile = new
                    {
                        cfg.Theme, cfg.CustomAccent, cfg.TabStyle, cfg.IconStyle, cfg.OmniboxAlign, cfg.TabMaxWidth,
                        cfg.TabCloseMode, cfg.UiFontSize, cfg.UiDensity, cfg.OmniboxRadius, cfg.FontFamily,
                        cfg.BackdropMode, cfg.AccentWindowBorder, cfg.AnimationStyle, cfg.SoundPack, cfg.TabBarPosition,
                        cfg.NewTabStyle, cfg.NewTabTileSize, cfg.NewTabCardOpacity, cfg.CustomNewTabCss,
                        cfg.ShowBookmarksBar, cfg.ShowSidebarRail, cfg.ShowBackForwardBtns, cfg.ShowReloadBtn,
                        cfg.ShowHomeBtn, cfg.ShowTranslateBtn, cfg.ShowStarBtn, cfg.ShowWorkspaceBtn,
                        cfg.ShowShieldsBtn, cfg.ShowMediaCtrlBtn, cfg.ShowVolumeBtn, cfg.ShowMediaPanelBtn, cfg.ShowStatusPill
                    };
                    File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
                    App.ActivityLog.Log("SYS", "SUCCESS", $"Stil profili dışa aktarıldı: {dlg.FileName}");
                }
            }
            else if (action == "import_style_profile")
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Aether Stil Profilini İçe Aktar",
                    Filter = "Aether Stil Profili (*.aetherstyle.json;*.json)|*.aetherstyle.json;*.json"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    try
                    {
                        using var pdoc = JsonDocument.Parse(File.ReadAllText(dlg.FileName));
                        var pr = pdoc.RootElement;
                        var cfg = App.Settings.Data;
                        if (pr.TryGetProperty("Theme", out var v)) cfg.Theme = v.GetString() ?? cfg.Theme;
                        if (pr.TryGetProperty("CustomAccent", out v)) cfg.CustomAccent = v.GetString() ?? "";
                        if (pr.TryGetProperty("TabStyle", out v)) cfg.TabStyle = v.GetString() ?? cfg.TabStyle;
                        if (pr.TryGetProperty("IconStyle", out v)) cfg.IconStyle = v.GetString() ?? cfg.IconStyle;
                        if (pr.TryGetProperty("OmniboxAlign", out v)) cfg.OmniboxAlign = v.GetString() ?? cfg.OmniboxAlign;
                        if (pr.TryGetProperty("TabMaxWidth", out v)) cfg.TabMaxWidth = v.GetInt32();
                        if (pr.TryGetProperty("TabCloseMode", out v)) cfg.TabCloseMode = v.GetString() ?? cfg.TabCloseMode;
                        if (pr.TryGetProperty("UiFontSize", out v)) cfg.UiFontSize = v.GetDouble();
                        if (pr.TryGetProperty("UiDensity", out v)) cfg.UiDensity = v.GetString() ?? cfg.UiDensity;
                        if (pr.TryGetProperty("OmniboxRadius", out v)) cfg.OmniboxRadius = v.GetInt32();
                        if (pr.TryGetProperty("FontFamily", out v)) cfg.FontFamily = v.GetString() ?? cfg.FontFamily;
                        if (pr.TryGetProperty("BackdropMode", out v)) cfg.BackdropMode = v.GetString() ?? cfg.BackdropMode;
                        if (pr.TryGetProperty("AccentWindowBorder", out v)) cfg.AccentWindowBorder = v.GetBoolean();
                        if (pr.TryGetProperty("AnimationStyle", out v)) cfg.AnimationStyle = v.GetString() ?? cfg.AnimationStyle;
                        if (pr.TryGetProperty("SoundPack", out v)) cfg.SoundPack = v.GetString() ?? cfg.SoundPack;
                        if (pr.TryGetProperty("TabBarPosition", out v)) cfg.TabBarPosition = v.GetString() ?? cfg.TabBarPosition;
                        if (pr.TryGetProperty("NewTabStyle", out v)) cfg.NewTabStyle = v.GetString() ?? cfg.NewTabStyle;
                        if (pr.TryGetProperty("NewTabTileSize", out v)) cfg.NewTabTileSize = v.GetInt32();
                        if (pr.TryGetProperty("NewTabCardOpacity", out v)) cfg.NewTabCardOpacity = v.GetInt32();
                        if (pr.TryGetProperty("CustomNewTabCss", out v)) cfg.CustomNewTabCss = v.GetString() ?? "";
                        if (pr.TryGetProperty("ShowBookmarksBar", out v)) cfg.ShowBookmarksBar = v.GetBoolean();
                        if (pr.TryGetProperty("ShowSidebarRail", out v)) cfg.ShowSidebarRail = v.GetBoolean();
                        if (pr.TryGetProperty("ShowBackForwardBtns", out v)) cfg.ShowBackForwardBtns = v.GetBoolean();
                        if (pr.TryGetProperty("ShowReloadBtn", out v)) cfg.ShowReloadBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowHomeBtn", out v)) cfg.ShowHomeBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowTranslateBtn", out v)) cfg.ShowTranslateBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowStarBtn", out v)) cfg.ShowStarBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowWorkspaceBtn", out v)) cfg.ShowWorkspaceBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowShieldsBtn", out v)) cfg.ShowShieldsBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowMediaCtrlBtn", out v)) cfg.ShowMediaCtrlBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowVolumeBtn", out v)) cfg.ShowVolumeBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowMediaPanelBtn", out v)) cfg.ShowMediaPanelBtn = v.GetBoolean();
                        if (pr.TryGetProperty("ShowStatusPill", out v)) cfg.ShowStatusPill = v.GetBoolean();
                        App.Settings.Save();
                        App.ApplyTheme(cfg.Theme);
                        foreach (var w in App.OpenWindows.ToList()) w.ApplyAestheticPreferences();
                        App.Settings.WriteSpeedDialHtml();
                        RefreshOpenNewTabs();
                        _ = RefreshSettingsTabPreservingStateAsync(tab);
                        App.ActivityLog.Log("SYS", "SUCCESS", $"Stil profili içe aktarıldı: {dlg.FileName}");
                    }
                    catch (Exception ex) { MessageBox.Show($"Profil okunamadı: {ex.Message}", "Stil Profili"); }
                }
            }
            else if (action == "apply_color_scheme")
            {
                var name = root.GetProperty("name").GetString() ?? "Özel Şema";
                var bg = root.GetProperty("bg").GetString() ?? "#0E1014";
                var surf = root.GetProperty("surf").GetString() ?? "#15181E";
                var acc1 = root.GetProperty("acc1").GetString() ?? "#5B76A8";
                var acc2 = root.GetProperty("acc2").GetString() ?? acc1;
                var ntStyle = root.TryGetProperty("ntStyle", out var nts) ? (nts.GetString() ?? "aurora") : "aurora";

                var preset = new ThemePreset(name, bg, surf, surf, "#282D38", acc1, acc2, acc1, acc2);
                App.Settings.Data.CustomThemes.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                App.Settings.Data.CustomThemes.Add(preset);
                App.Settings.Data.Theme = name;
                App.Settings.Data.CustomAccent = "";
                App.Settings.Data.NewTabStyle = ntStyle;
                var activeModeCs = App.Settings.GetActiveBrowserMode();
                if (activeModeCs != null && !string.IsNullOrWhiteSpace(activeModeCs.Theme))
                    activeModeCs.Theme = name;
                if (!string.IsNullOrWhiteSpace(_activeWorkspaceId))
                    App.Settings.Data.WorkspaceThemes.Remove(_activeWorkspaceId);
                App.Settings.Save();
                App.Settings.WriteSpeedDialHtml();
                RefreshOpenNewTabs();
                App.ApplyTheme(name);
                ApplyAestheticPreferences();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "create_custom_theme")
            {
                var name = root.GetProperty("name").GetString() ?? "Özel Tema";
                var bg = root.GetProperty("bg").GetString() ?? "#0E0F18";
                var surf = root.GetProperty("surf").GetString() ?? "#191B2A";
                var acc = root.GetProperty("acc").GetString() ?? "#8F95F7";
                var preset = new ThemePreset(name, bg, surf, surf, "#323648", acc, acc, acc, acc);
                d.CustomThemes.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                d.CustomThemes.Add(preset);
                d.Theme = name;
                var activeModeCt = App.Settings.GetActiveBrowserMode();
                if (activeModeCt != null && !string.IsNullOrWhiteSpace(activeModeCt.Theme))
                    activeModeCt.Theme = name;
                if (!string.IsNullOrWhiteSpace(_activeWorkspaceId))
                    d.WorkspaceThemes.Remove(_activeWorkspaceId);
                App.Settings.Save();
                App.ApplyTheme(name);
                ApplyAestheticPreferences();
                _ = RefreshSettingsTabPreservingStateAsync(tab);
            }
            else if (action == "export_theme")
            {
                var sd = new Microsoft.Win32.SaveFileDialog { FileName = $"{d.Theme}.aethertheme", Filter = "Aether Theme|*.aethertheme" };
                if (sd.ShowDialog(this) == true)
                {
                    File.WriteAllText(sd.FileName, JsonSerializer.Serialize(SettingsService.GetTheme(d.Theme), new JsonSerializerOptions { WriteIndented = true }));
                    MessageBox.Show($"Tema dışa aktarıldı:\n{sd.FileName}", "Tema Stüdyosu");
                }
            }
            else if (action == "apply_default_ws_themes")
            {
                d.WorkspaceThemes["default"] = "Brave Nightly";
                d.WorkspaceThemes["work"] = "Nordic Frost";
                d.WorkspaceThemes["media"] = "Sakura Velvet";
                d.WorkspaceThemes["gaming"] = "Opera GX Red";
                App.Settings.Save();
                MessageBox.Show("Çalışma alanı temaları bağlandı!\nGenel→Brave Nightly, İş→Nordic Frost, Medya→Sakura Velvet, Oyun→Opera GX Red.", "Workspace Temaları");
            }
            else if (action == "pick_custom_logo")
            {
                var od = new Microsoft.Win32.OpenFileDialog { Filter = "Görsel|*.png;*.jpg;*.ico" };
                if (od.ShowDialog(this) == true)
                {
                    d.CustomLogoPath = od.FileName;
                    App.Settings.Save();
                    ApplyAestheticPreferences();
                }
            }
            else if (action == "open_extensions") OpenExtensions_Click(this, new RoutedEventArgs());
            else if (action == "open_custom_widgets") OpenCustomWidgetsManagerDialog();
            else if (action == "cw_quick_add")
            {
                var kind = root.TryGetProperty("kind", out var kp) ? (kp.GetString() ?? "note") : "note";
                var title = root.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "Yeni Widget") : "Yeni Widget";
                var icon = root.TryGetProperty("icon", out var ip) ? (ip.GetString() ?? "✦") : "✦";
                var content = root.TryGetProperty("content", out var cp) ? (cp.GetString() ?? "") : "";
                var sub = root.TryGetProperty("subtitle", out var sp) ? (sp.GetString() ?? "") : "";
                var accent = root.TryGetProperty("accent", out var accProp) ? (accProp.GetString() ?? "") : "";
                var size = root.TryGetProperty("size", out var szp) ? (szp.GetString() ?? "md") : "md";
                App.Settings.Data.CustomWidgets ??= [];
                App.Settings.Data.CustomWidgets.Add(new CustomWidgetItem
                {
                    Id = "cw_" + Guid.NewGuid().ToString("N")[..8],
                    Kind = kind,
                    Title = title,
                    Icon = icon,
                    Subtitle = sub,
                    Content = content,
                    AccentColor = accent,
                    Size = size,
                    Enabled = true
                });
                App.Settings.Save();
                App.Settings.WriteSpeedDialHtml();
                RefreshOpenNewTabs();
                ShowQuickToast($"✓ Widget eklendi: {title}");
            }
            else if (action == "cw_update_content")
            {
                var id = root.TryGetProperty("id", out var idp) ? (idp.GetString() ?? "") : "";
                var content = root.TryGetProperty("content", out var cp) ? (cp.GetString() ?? "") : "";
                var cw = App.Settings.Data.CustomWidgets?.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));
                if (cw != null)
                {
                    cw.Content = content;
                    if (root.TryGetProperty("title", out var tp) && !string.IsNullOrWhiteSpace(tp.GetString()))
                        cw.Title = tp.GetString()!.Trim();
                    App.Settings.Save();
                    App.Settings.WriteSpeedDialHtml();
                }
            }
            else if (action == "cw_cycle_size")
            {
                var id = root.TryGetProperty("id", out var idp) ? (idp.GetString() ?? "") : "";
                var cw = App.Settings.Data.CustomWidgets?.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));
                if (cw != null)
                {
                    cw.Size = (cw.Size ?? "md").ToLowerInvariant() switch { "sm" => "md", "md" => "lg", _ => "sm" };
                    App.Settings.Save();
                    App.Settings.WriteSpeedDialHtml();
                    RefreshOpenNewTabs();
                }
            }
            else if (action == "cw_delete")
            {
                var id = root.TryGetProperty("id", out var idp) ? (idp.GetString() ?? "") : "";
                if (App.Settings.Data.CustomWidgets != null && App.Settings.Data.CustomWidgets.RemoveAll(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase)) > 0)
                {
                    App.Settings.Save();
                    App.Settings.WriteSpeedDialHtml();
                    RefreshOpenNewTabs();
                    ShowQuickToast("Widget kaldırıldı");
                }
            }
            else if (action == "cw_reorder")
            {
                var fromId = root.TryGetProperty("fromId", out var fp) ? (fp.GetString() ?? "") : "";
                var toId = root.TryGetProperty("toId", out var tp) ? (tp.GetString() ?? "") : "";
                var list = App.Settings.Data.CustomWidgets;
                if (list != null && !string.IsNullOrEmpty(fromId) && !string.IsNullOrEmpty(toId) && fromId != toId)
                {
                    int fi = list.FindIndex(w => string.Equals(w.Id, fromId, StringComparison.OrdinalIgnoreCase));
                    int ti = list.FindIndex(w => string.Equals(w.Id, toId, StringComparison.OrdinalIgnoreCase));
                    if (fi >= 0 && ti >= 0)
                    {
                        var item = list[fi];
                        list.RemoveAt(fi);
                        list.Insert(ti, item);
                        App.Settings.Save();
                        App.Settings.WriteSpeedDialHtml();
                        RefreshOpenNewTabs();
                    }
                }
            }
            else if (action == "open_vault") OpenVault_Click(this, new RoutedEventArgs());
            else if (action == "open_userscripts") OpenUserScripts();
            else if (action == "open_import_backup") OpenImportAndBackup();
            else if (action == "open_cloud_sync") OpenCloudSyncWindow();
            else if (action == "open_folder")
            {
                var which = root.GetProperty("value").GetString() ?? "all";
                OpenDirSafe(which switch
                {
                    "videos" => d.DirVideos,
                    "music" => d.DirMusic,
                    "manhwa" => d.DirManhwa,
                    "ebooks" => d.DirEbooks,
                    _ => d.DownloadsDir
                });
            }
            else if (action == "pick_download_folder")
            {
                var which = root.TryGetProperty("value", out var vp) ? (vp.GetString() ?? "all") : "all";
                PickDownloadFolder(which);
            }
            else if (action == "reset_download_dirs")
            {
                App.Settings.ResetDownloadDirsToDefault();
                PushDownloadDirsToOpenSettingsTabs();
            }
        }
        catch { }
    }

    private void ApplySidebarPosition()
    {
        if (SidebarRail == null || SidebarTopIcons == null || SidebarBottomIcons == null || SidebarInnerDock == null) return;
        var pos = (App.Settings.Data.SidebarPosition ?? "right").ToLowerInvariant();
        bool horizontal = pos is "top" or "bottom";

        var dock = pos switch
        {
            "left" => Dock.Left,
            "top" => Dock.Top,
            "bottom" => Dock.Bottom,
            _ => Dock.Right
        };
        DockPanel.SetDock(SidebarRail, dock);

        if (horizontal)
        {
            SidebarRail.Width = double.NaN;
            SidebarRail.Height = 38;
            SidebarRail.BorderThickness = pos == "top" ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0);
            SidebarInnerDock.Margin = new Thickness(8, 3, 8, 3);
            SidebarTopIcons.Orientation = Orientation.Horizontal;
            SidebarTopIcons.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarTopIcons.VerticalAlignment = VerticalAlignment.Center;
            SidebarBottomIcons.Orientation = Orientation.Horizontal;
            SidebarBottomIcons.HorizontalAlignment = HorizontalAlignment.Right;
            SidebarBottomIcons.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(SidebarTopIcons, Dock.Left);
            DockPanel.SetDock(SidebarBottomIcons, Dock.Right);
            foreach (UIElement ch in SidebarTopIcons.Children)
                if (ch is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 2, 0);
            foreach (UIElement ch in SidebarBottomIcons.Children)
                if (ch is FrameworkElement fe) fe.Margin = new Thickness(2, 0, 0, 0);
        }
        else
        {
            SidebarRail.Width = 40;
            SidebarRail.Height = double.NaN;
            SidebarRail.BorderThickness = pos == "left" ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            SidebarInnerDock.Margin = new Thickness(4, 6, 4, 6);
            SidebarTopIcons.Orientation = Orientation.Vertical;
            SidebarTopIcons.HorizontalAlignment = HorizontalAlignment.Center;
            SidebarTopIcons.VerticalAlignment = VerticalAlignment.Top;
            SidebarBottomIcons.Orientation = Orientation.Vertical;
            SidebarBottomIcons.HorizontalAlignment = HorizontalAlignment.Center;
            SidebarBottomIcons.VerticalAlignment = VerticalAlignment.Bottom;
            DockPanel.SetDock(SidebarTopIcons, Dock.Top);
            DockPanel.SetDock(SidebarBottomIcons, Dock.Bottom);
            foreach (UIElement ch in SidebarTopIcons.Children)
                if (ch is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, 2);
            foreach (UIElement ch in SidebarBottomIcons.Children)
                if (ch is FrameworkElement fe) fe.Margin = new Thickness(0, 2, 0, 0);
        }
    }

    private void SidebarRail_RightClick(object sender, MouseButtonEventArgs e)
    {
        var cur = (App.Settings.Data.SidebarPosition ?? "right").ToLowerInvariant();
        var cm = new ContextMenu();
        void AddPos(string label, string key)
        {
            var mi = new MenuItem { Header = label, IsCheckable = true, IsChecked = cur == key };
            mi.Click += (_, _) =>
            {
                App.Settings.Data.SidebarPosition = key;
                App.Settings.Save();
                ApplySidebarPosition();
            };
            cm.Items.Add(mi);
        }
        AddPos("Sağ Kenar", "right");
        AddPos("Sol Kenar", "left");
        AddPos("Üst Çubuk", "top");
        AddPos("Alt Çubuk", "bottom");
        cm.Items.Add(new Separator());
        var hideMi = new MenuItem { Header = "Kenar Çubuğunu Gizle" };
        hideMi.Click += (_, _) => SidebarToggleBtn_Click(this, new RoutedEventArgs());
        cm.Items.Add(hideMi);
        cm.IsOpen = true;
        e.Handled = true;
    }

    private void SidebarToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        bool show = SidebarRail.Visibility != Visibility.Visible;
        SidebarRail.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        App.Settings.Data.ShowSidebarRail = show;
        App.Settings.Save();
    }

    private void ToggleVerticalTabs_Click(object sender, RoutedEventArgs e)
    {
        bool useVt = VerticalTabsPane.Visibility != Visibility.Visible;
        ApplyVerticalTabsMode(useVt);
        App.Settings.Data.VerticalTabs = useVt;
        App.Settings.Save();
    }

    private void ApplyVerticalTabsMode(bool useVertical)
    {
        VerticalTabsPane.Visibility = useVertical ? Visibility.Visible : Visibility.Collapsed;
        HorizontalTabsHost.Visibility = useVertical ? Visibility.Collapsed : Visibility.Visible;
        AddTabBtn.Visibility = useVertical ? Visibility.Collapsed : Visibility.Visible;
    }

    private void VerticalTabsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VerticalTabsList.SelectedItem is ListBoxItem li && li.Tag is int realIdx && realIdx >= 0 && realIdx < _tabs.Count && realIdx != _activeIndex)
            SwitchToTab(realIdx);
    }

    private void OpenNotesAndRssWindow(bool startOnRss = false)
    {
        OpenOrFocusWindow(() => new NotesAndRssWindow(
            this,
            () => ActiveTab?.CurrentUrl ?? "",
            () => ActiveTab?.CurrentTitle ?? "",
            url => AddNewTab(url, switchTo: true),
            startOnRss: startOnRss));
    }

    private void OpenArchivedTabsWindow()
    {
        OpenOrFocusWindow(() => new ArchivedTabsWindow(
            this,
            url => AddNewTab(url, switchTo: true),
            ArchiveInactiveTabsNow));
    }

    private int ArchiveInactiveTabsNow()
    {
        var active = ActiveTab;
        var toArchive = _tabs
            .Where(t => !ReferenceEquals(t, active) && !t.IsPinned && t.WorkspaceId == _activeWorkspaceId &&
                        !string.IsNullOrWhiteSpace(t.CurrentUrl) && t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (toArchive.Count == 0) return 0;

        BrowserProArchiveStore.AddRange(toArchive.Select(t => new ArchivedTabRecord
        {
            Title = t.CurrentTitle,
            Url = t.CurrentUrl,
            ArchivedUtc = DateTime.UtcNow
        }));

        foreach (var t in toArchive)
        {
            int idx = _tabs.IndexOf(t);
            if (idx >= 0) CloseTab(idx);
        }
        ShowQuickToast($"⬡ {toArchive.Count} pasif sekme arşivlendi");
        return toArchive.Count;
    }

    private void OpenCommandChainsWindow()
    {
        OpenOrFocusWindow(() => new CommandChainsWindow(this, ExecuteProCommandChain));
    }

    private void ExecuteProCommandChain(CommandChainDef chain)
    {
        foreach (var step in chain.Steps)
        {
            switch (step)
            {
                case "sleep_others": SleepAllBackgroundTabs(); break;
                case "archive_inactive": ArchiveInactiveTabsNow(); break;
                case "compact_on": if (!App.Settings.Data.AutoHideTopChrome) ToggleCompactMode(); break;
                case "compact_off": if (App.Settings.Data.AutoHideTopChrome) ToggleCompactMode(); break;
                case "zoom_110": SetActiveTabZoom(1.1); break;
                case "zoom_100": SetActiveTabZoom(1.0); break;
                case "reader_mode": if (ActiveTab != null) _ = ActiveTab.ToggleReaderModeAsync(); break;
                case "open_notes": OpenNotesAndRssWindow(startOnRss: false); break;
            }
        }
        ShowQuickToast($"◈ {chain.Name} çalıştırıldı");
    }

    private void TabSearchBtn_Click(object sender, RoutedEventArgs e) => OpenCommandPalette();

    private void OpenCommandPalette()
    {
        var items = new List<PaletteItem>();
        for (int i = 0; i < _tabs.Count; i++)
        {
            int idx = i;
            var t = _tabs[i];
            items.Add(new PaletteItem("▤", t.CurrentTitle, t.CurrentUrl.Replace("https://", ""), "tab", () => SwitchToTab(idx)));
        }

        items.Add(new PaletteItem("◈", "uBlock Origin Kalkanını Aç / Kapat", App.Settings.Data.ShieldsAdBlock ? "Şu an AÇIK" : "Şu an KAPALI", "action", () =>
        {
            App.Settings.Data.ShieldsAdBlock = !App.Settings.Data.ShieldsAdBlock;
            App.Settings.Save();
            UpdateShieldsButton();
            ActiveTab?.Reload();
        }));
        items.Add(new PaletteItem("◌", "RAM Temizleyici: Arka Plan Sekmelerini Uyut", "Opera GX / Brave bellek tasarrufu", "action", SleepAllBackgroundTabs));
        items.Add(new PaletteItem("▤", "Speedreader Temiz Makale Okuma Modu", "Alt+R", "action", () => ActiveTab?.ToggleSpeedreader()));
        items.Add(new PaletteItem("◧", "Dikey Sekmeleri Aç / Kapat", "Brave Nightly dikey sekme çubuğu", "action", () => ToggleVerticalTabs_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("◌", "Yeni Gizli Pencere", "Ctrl+Shift+N", "action", () => new MainWindow(isPrivate: true).Show()));
        items.Add(new PaletteItem("○", "Tarama Geçmişi", "Ctrl+H", "action", OpenHistoryWindow));
        items.Add(new PaletteItem("↓", "İndirmeler & Medya Merkezi", "Ctrl+J", "action", () => MediaCenterPane.Visibility = Visibility.Visible));
        items.Add(new PaletteItem("▤", "Sistem & Tanı Günlüğü Merkezi", "Browser, Folio, Pulse & Çökme Logları (Ctrl+Alt+L)", "action", OpenDiagnosticsLogWindow));
        items.Add(new PaletteItem("▤", "Book Reader V2 (CBZ / PDF / EPUB / Novel)", "Ctrl+Shift+R", "action", () => OpenOrFocusWindow(() => new BookReaderV2Window())));
        items.Add(new PaletteItem("▤", "PDF Not Alma & Vurgulama Stüdyosu", "Fosforlu vurgulama, kalem, sayfa notları & PNG/MD", "action", () => OpenPdfAnnotator(ActiveTab?.CurrentUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true ? ActiveTab.CurrentUrl : null)));
        items.Add(new PaletteItem("◎", "Yerel Ağ (QR / LAN) Sekme Paylaşımı (Bulutsuz)", "Aynı Wi-Fi'daki telefonla çift yönlü sekme paylaş", "action", OpenLanShareWindow));
        items.Add(new PaletteItem("●", "Tarayıcıyı Kilitle (PIN Ekranı)", "Ctrl+Shift+L", "action", LockBrowser));
        items.Add(new PaletteItem("✂", "Çizimli Ekran Görüntüsü (Snip & Annotate)", "Vurgula, sansürle & kopyala", "action", () => _ = OpenSnipAnnotateAsync()));
        items.Add(new PaletteItem("◆", "Bu Siteyi Yak (Çerez + Depolamayı Sıfırla)", "Sadece aktif siteyi temizle", "action", () => { if (ActiveTab != null) _ = ActiveTab.BurnCurrentSiteDataAsync(); }));
        items.Add(new PaletteItem("▯", "QR Kod ile Telefonda Aç", "Aktif sayfa için QR kod oluştur", "action", () => { if (ActiveTab?.CurrentUrl.StartsWith("http") == true) new QrShareWindow(ActiveTab.CurrentUrl) { Owner = this }.ShowDialog(); }));
        items.Add(new PaletteItem("▭", "Yüzen Video (Picture-in-Picture)", "Aktif videoyu PiP penceresine al", "action", () => { if (ActiveTab != null) _ = ActiveTab.TogglePictureInPictureAsync(); }));
        items.Add(new PaletteItem("◌", "Tarama Verilerini Temizle (Geçmiş + Çerez + Önbellek)", "Ctrl+Shift+Delete", "action", () => _ = ClearAllBrowsingDataAsync()));
        items.Add(new PaletteItem("⌘", "Geliştirici Araçları (DevTools)", "F12", "action", () => ActiveTab?.OpenDevTools()));
        items.Add(new PaletteItem("▤", "Sayfayı Yazdır / PDF Kaydet", "Ctrl+P", "action", () => ActiveTab?.PrintPage()));
        items.Add(new PaletteItem("◫", "Bölünmüş Ekranı Aç / Kapat (Split View)", "Yan yana 2 sayfa", "action", () => ToggleSplitView_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("◇", "Kenar Çubuğu Web Panelleri", "WhatsApp, Discord, Spotify, ChatGPT", "action", () => ToggleWebPanel_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("⬡", "Chrome / Edge Eklenti Yöneticisi", ".CRX / Açık eklenti klasörü yükle", "action", () => OpenExtensions_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("●", "Şifreli Şifre Kasası (AES-256)", "Yerel şifre yöneticisi & CSV dışa aktar", "action", () => OpenVault_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("→", "GX Control — RAM & Ağ Limitörü", "Sekme bellek ölçümü, V8 GC, 3G/4G limit", "action", () => OpenGxControl_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("◎", "Tam Sayfa Ekran Görüntüsü Al (PNG)", "Kaydırmalı tüm web sayfası", "action", () => FullPageScreenshot_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("▫", "Sayfayı Çevrimdışı Arşivle (.mhtml)", "Okuma listesine internetsiz kaydet", "action", () => _ = SaveActivePageOfflineAsync()));
        items.Add(new PaletteItem("☾", "Bu Siteyi Karanlık Moda Zorla", "Akıllı medya-korumalı Dark Reader", "action", ToggleForceDarkForActiveSite));
        items.Add(new PaletteItem("▤", "UserScript & Özel CSS Stüdyosu", "Site bazlı özel CSS/JS enjekte et", "action", OpenUserScripts));
        items.Add(new PaletteItem("✎", "Notlar & Çevrimdışı Okuma Listesi", "Markdown notlar + arşivlenmiş sayfalar", "action", () => OpenNotes_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("⬡", "Chrome/Brave İçe Aktar & E2EE Yedekle", "Yer imi aktar + şifreli .aetherbackup", "action", OpenImportAndBackup));
        items.Add(new PaletteItem("◎", "RSS / Atom Haber & Manga Takipçisi", "Canlı akış okuyucu", "action", () => OpenRss_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("✦", "Aether AI Stüdyosu (ChatGPT / Gemini / Claude / DeepSeek)", "Online AI servisleri ve sayfa özeti", "action", () => OpenAi_Click(this, new RoutedEventArgs())));
        items.Add(new PaletteItem("◎", LocalizationService.T("ss.title") + " (Görünür Alan)", "Ekran görüntüsü al, kırp ve çiz (Ctrl+Shift+S)", "action", () => _ = OpenScreenshotStudioAsync(fullPage: false)));
        items.Add(new PaletteItem("✦", LocalizationService.T("boost.title"), "Aktif site için kalıcı özel CSS (Ctrl+Shift+B)", "action", () => { if (ActiveTab != null) OpenSiteBoostCss(ActiveTab); }));
        items.Add(new PaletteItem("◈", LocalizationService.T("perm.title"), "Kamera, mikrofon, konum ve parmak izi koruması", "action", OpenSitePermissionsManager));
        items.Add(new PaletteItem("◈", LocalizationService.T("kw.title"), "yt / gh / w / tr adres çubuğu arama kısayolları", "action", () => new SearchKeywordsWindow { Owner = this }.ShowDialog()));
        items.Add(new PaletteItem("⌨", LocalizationService.T("kb.title"), "Tarayıcı klavye kısayollarını özelleştir", "action", () => new KeybindingsEditorWindow { Owner = this }.ShowDialog()));
        items.Add(new PaletteItem("○", LocalizationService.T("prof.title"), "İş / Kişisel / Misafir profil değiştir", "action", () => new ProfileSwitcherWindow { Owner = this }.ShowDialog()));
        items.Add(new PaletteItem("▸", LocalizationService.T("kb.video_controls"), "0.5x–3x hız, A-B döngü ve PiP çubuğu", "action", () => ActiveTab?.ToggleVideoControlOverlay()));
        items.Add(new PaletteItem("▯", LocalizationService.T("menu.install_pwa"), "Aktif siteyi masaüstü uygulaması olarak kur", "action", () => { if (ActiveTab != null) InstallActiveSiteAsApp(ActiveTab); }));
        items.Add(new PaletteItem("◌", LocalizationService.T("menu.clean_copy"), "UTM/fbclid olmadan temiz link kopyala (Ctrl+Shift+C)", "action", CopyCleanActiveUrl));
        items.Add(new PaletteItem("◎", LocalizationService.T("snap.save"), "Aktif çalışma alanındaki sekmeleri isimle kaydet", "action", SaveNamedSessionSnapshot));
        items.Add(new PaletteItem("▤", LocalizationService.T("snap.manage"), $"{App.Settings.Data.SavedSessions.Count} kayıtlı anlık görüntü", "action", OpenWorkspaceSnapshotsManagerDialog));
        foreach (var snapItem in App.Settings.Data.SavedSessions.Take(10))
        {
            var sc = snapItem;
            items.Add(new PaletteItem("▸", $"{LocalizationService.T("snap.restore")}: {sc.Name}", $"{sc.Tabs.Count} sekme • {sc.CreatedAt}", "action", () => RestoreNamedSession(sc)));
        }
        items.Add(new PaletteItem("◈", "Okuyucu Modu (F9)", "Sayfayı reklamsız, temiz makale düzenine çevir", "action", () => { if (ActiveTab != null) _ = ActiveTab.ToggleReaderModeAsync(); }));
        items.Add(new PaletteItem("◈", "Sekme & Kapatılan Sekme Ara (Ctrl+Shift+A)", "Açık ve son kapatılan 25 sekmede anında ara", "action", OpenTabAndClosedSearchDialog));
        items.Add(new PaletteItem("◈", "Profil Yedeği Dışa Aktar (.aetherbackup)", "Tüm ayar, yer imi, konteyner ve modları yedekle", "action", ExportAetherProfileBackup));
        items.Add(new PaletteItem("◈", "Profil Yedeği Geri Yükle (.aetherbackup)", "Yedek dosyasından tüm profili geri yükle", "action", ImportAetherProfileBackup));
        items.Add(new PaletteItem("◈", "Chrome / Edge / Brave Yer İmlerini İçe Aktar", "Mevcut tarayıcılardan tek tıkla yer imi aktar", "action", ImportChromiumBookmarks));
        items.Add(new PaletteItem("◈", "GitHub Güncellemelerini Kontrol Et", "GitHub Releases üzerinden yeni sürüm kontrolü", "action", () => _ = CheckGitHubUpdatesAsync(manual: true)));
        items.Add(new PaletteItem("☁", "Şifreli Bulut Senkronizasyonu (E2EE Gist)", "Yer imleri, temalar ve çalışma alanlarını cihazlar arası eşitle", "action", OpenCloudSyncWindow));
        items.Add(new PaletteItem("▤", "Aynı Sitedeki Sekmeleri Grupla", "Domain bazlı otomatik sekme yığınlama", "action", AutoGroupTabsByDomain));
        items.Add(new PaletteItem("◌", "Zen Compact Modu Aç / Kapat", "Ctrl+Alt+C — Dikkat dağıtmayan tam alan", "action", ToggleCompactMode));
        items.Add(new PaletteItem("◎", "Tüm Sayfayı Türkçeye Çevir", "Yerinde tam sayfa çeviri", "action", () => ActiveTab?.TranslateFullPage()));
        foreach (var ch in App.Settings.Data.CommandChains)
        {
            var chain = ch;
            items.Add(new PaletteItem("⛓", $"Komut Zinciri: {chain.Name}", "Çoklu makro aksiyon", "action", () => RunCommandChain(chain)));
        }
        items.Add(new PaletteItem("✎", "Hızlı Notlar (Sayfa Bağlantılı Markdown)", "Not al, kaynak bağlantısı ekle ve .md dışa aktar", "action", () => OpenNotesAndRssWindow(startOnRss: false)));
        items.Add(new PaletteItem("▤", "RSS & Haber Akışı Okuyucu", "Reklamsız RSS / Atom / YouTube besleme takibi", "action", () => OpenNotesAndRssWindow(startOnRss: true)));
        items.Add(new PaletteItem("⬡", "Arşivlenen Sekmeler (Otomatik Sekme Arşivi)", "Pasif sekmeleri arşive taşı ve tek tıkla geri getir", "action", OpenArchivedTabsWindow));
        items.Add(new PaletteItem("◈", "Hazır Komut Zincirleri (Makrolar)", "Derin Odak, Temiz Çalışma Alanı, Hızlı Okuma & Not", "action", OpenCommandChainsWindow));
        items.Add(new PaletteItem("⌘", "Estetik Özelleştirme & Ayarlar", "Ctrl+,", "action", OpenSettingsTab));

        foreach (var bm in App.Settings.Data.Bookmarks)
        {
            var u = bm.Url;
            items.Add(new PaletteItem("★", bm.Title, u.Replace("https://", ""), "bookmark", () => AddNewTab(u, true)));
        }
        foreach (var h in App.History.Search("", "all", 20))
        {
            var u = h.Url;
            items.Add(new PaletteItem("○", h.Title, h.Domain, "history", () => AddNewTab(u, true)));
        }

        OpenOrFocusWindow(() => new CommandPaletteWindow(items));
    }

    private void SleepAllBackgroundTabs()
    {
        int count = 0;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].IsSleeping || IsTabProtectedFromSleep(_tabs[i], respectWorkspaceRule: false)) continue;
            _tabs[i].SleepTab();
            count++;
        }
        RebuildTabStrips();
        App.ActivityLog.Log("PERF", "INFO", $"◌ Manuel RAM temizliği: {count} sekme uyutuldu.");
    }

    private void OpenCloudSyncWindow()
    {
        var win = new CloudSyncWindow(() =>
        {
            App.ApplyTheme(App.Settings.Data.Theme);
            RebuildBookmarksBar();
            RebuildTabStrips();
            RebuildWebPanelSwitcher();
            RefreshOpenNewTabs();
            ShowQuickToast("☁ Bulut verileri uygulandı");
        }) { Owner = this };
        win.ShowDialog();
    }

    private async Task ClearAllBrowsingDataAsync()
    {
        var dlg = new Window
        {
            Title = "Tarama Verilerini Temizle",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(15, 20, 32)),
            Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = "◌ Tarama Verilerini Temizle", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        sp.Children.Add(new TextBlock { Text = "Temizlenecek zaman aralığını ve veri türlerini seçin:", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 3, 0, 12) });

        var rangeCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
        rangeCombo.Items.Add("Son 1 Saat");
        rangeCombo.Items.Add("Son 24 Saat");
        rangeCombo.Items.Add("Son 7 Gün");
        rangeCombo.Items.Add("Son 30 Gün");
        rangeCombo.Items.Add("Tüm Zamanlar");
        rangeCombo.SelectedIndex = 4;
        sp.Children.Add(rangeCombo);

        var cbHistory = new CheckBox { Content = "Tarama Geçmişi", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 7) };
        var cbCookies = new CheckBox { Content = "Çerezler ve Açık Oturumlar", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 7) };
        var cbCache = new CheckBox { Content = "Önbelleğe Alınmış Dosyalar ve Görseller", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 7) };
        var cbStorage = new CheckBox { Content = "Site Depolama (LocalStorage / IndexedDB)", IsChecked = false, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 14) };
        sp.Children.Add(cbHistory);
        sp.Children.Add(cbCookies);
        sp.Children.Add(cbCache);
        sp.Children.Add(cbStorage);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "İptal", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)), Foreground = Brushes.White, BorderThickness = new Thickness(0), IsCancel = true, Cursor = Cursors.Hand };
        var clearBtn = new Button { Content = "Verileri Temizle", Padding = new Thickness(16, 6, 16, 6), Background = new SolidColorBrush(Color.FromRgb(239, 68, 68)), Foreground = Brushes.White, FontWeight = FontWeights.Bold, BorderThickness = new Thickness(0), IsDefault = true, Cursor = Cursors.Hand };
        clearBtn.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        row.Children.Add(cancelBtn);
        row.Children.Add(clearBtn);
        sp.Children.Add(row);
        dlg.Content = sp;

        if (dlg.ShowDialog() != true) return;

        DateTime? startUtc = rangeCombo.SelectedIndex switch
        {
            0 => DateTime.UtcNow.AddHours(-1),
            1 => DateTime.UtcNow.AddHours(-24),
            2 => DateTime.UtcNow.AddDays(-7),
            3 => DateTime.UtcNow.AddDays(-30),
            _ => null
        };
        string histRange = rangeCombo.SelectedIndex switch
        {
            0 => "1h",
            1 => "24h",
            2 => "7d",
            3 => "30d",
            _ => "all"
        };

        if (cbHistory.IsChecked == true)
            App.History.ClearRange(histRange);

        Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds kinds = 0;
        if (cbCookies.IsChecked == true) kinds |= Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.Cookies;
        if (cbCache.IsChecked == true) kinds |= Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.DiskCache | Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.CacheStorage;
        if (cbStorage.IsChecked == true) kinds |= Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.LocalStorage | Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.IndexedDb | Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.WebSql;

        if (kinds != 0 && ActiveTab != null)
            await ActiveTab.ClearBrowsingDataAsync(kinds, startUtc);

        ShowQuickToast("Seçili tarama verileri temizlendi");
    }

    private void AddTabBtn_Click(object sender, RoutedEventArgs e) => AddNewTab(App.Settings.WriteSpeedDialHtml(advancePlaylist: true), switchTo: true);

    private void AddTabBtn_MiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (_closedTabs.Count > 0) ReopenLastClosedTab();
        else AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
        e.Handled = true;
    }

    private void SnoozeTab(int index, int minutes)
    {
        if (index < 0 || index >= _tabs.Count) return;
        var tab = _tabs[index];
        if (!tab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        DateTimeOffset wake = minutes > 0
            ? DateTimeOffset.UtcNow.AddMinutes(minutes)
            : new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(9)).ToUniversalTime();
        App.Settings.Data.SnoozedTabs.Add(new SnoozedTabItem
        {
            Title = tab.CurrentTitle,
            Url = tab.CurrentUrl,
            WakeAtUnix = wake.ToUnixTimeSeconds()
        });
        App.Settings.Save();
        App.ActivityLog.Log("TAB", "INFO", $"⏰ Sekme ertelendi ({wake.ToLocalTime():HH:mm}): {tab.CurrentTitle}");
        CloseTab(index);
    }

    private void WakeDueSnoozedTabs()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var due = App.Settings.Data.SnoozedTabs.Where(s => s.WakeAtUnix <= now).ToList();
        if (due.Count == 0) return;
        foreach (var item in due)
        {
            App.Settings.Data.SnoozedTabs.Remove(item);
            AddNewTab(item.Url, switchTo: false);
            App.ActivityLog.Log("TAB", "SUCCESS", $"⏰ Ertelenen sekme uyandırıldı: {item.Title}");
        }
        App.Settings.Save();
    }

    private bool _isBrowserLocked;
    private int _lockFailedAttempts;
    private DateTime _lockCooldownUntilUtc = DateTime.MinValue;
    private DispatcherTimer? _lockCooldownTimer;
    private WindowState _preLockWindowState;
    private ResizeMode _preLockResizeMode;
    private bool _preLockTopmost;
    private bool _preLockShowInTaskbar;
    private Rect _preLockBounds;
    private bool _preLockWebPanelVisible;
    private bool _preLockSplitVisible;

    private void LockBrowser()
    {
        if (_isBrowserLocked) return;
        _isBrowserLocked = true;
        _lockFailedAttempts = 0;

        bool settingNew = string.IsNullOrWhiteSpace(App.Settings.Data.BrowserLockPin);
        LockTitleText.Text = settingNew ? "Tarayıcı Kilidi PIN Belirle" : "Aether Tarayıcı Kilitli";
        LockSubtitleText.Text = settingNew
            ? "Tarayıcıyı kilitlemek için en az 4 karakterli bir PIN / şifre belirleyin:"
            : "Tarayıcı tam ekran korumada. Devam etmek için PIN / şifrenizi girin:";
        LockSubmitBtn.Content = settingNew ? "PIN Kaydet ve Devam Et" : "Kilidi Aç";
        LockErrorText.Text = "";
        LockAlertStatusText.Text = "";
        LockPinBox.Clear();
        LockSubmitBtn.IsEnabled = true;

        // Save window state & hide WebView2 HWNDs (prevents airspace bleed & peeking)
        _preLockWindowState = WindowState;
        _preLockResizeMode = ResizeMode;
        _preLockTopmost = Topmost;
        _preLockShowInTaskbar = ShowInTaskbar;
        _preLockBounds = new Rect(Left, Top, Width, Height);
        _preLockWebPanelVisible = WebPanelPane.Visibility == Visibility.Visible;
        _preLockSplitVisible = SplitTabContainer.Visibility == Visibility.Visible;

        TabContentHost.Visibility = Visibility.Collapsed;
        SplitTabContainer.Visibility = Visibility.Collapsed;
        WebPanelPane.Visibility = Visibility.Collapsed;
        TopTabStripGrid.Visibility = Visibility.Collapsed;

        // Fullscreen cover over the entire monitor + Windows taskbar
        WindowState = WindowState.Normal;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        BrowserLockOverlay.Visibility = Visibility.Visible;
        Activate();
        Dispatcher.BeginInvoke(() => { Activate(); LockPinBox.Focus(); });
    }

    private void UnlockBrowser()
    {
        _isBrowserLocked = false;
        _lockFailedAttempts = 0;
        _lockCooldownTimer?.Stop();
        BrowserLockOverlay.Visibility = Visibility.Collapsed;

        // Restore window chrome & WebView2 hosts
        Topmost = _preLockTopmost;
        ShowInTaskbar = _preLockShowInTaskbar;
        ResizeMode = _preLockResizeMode;
        if (_preLockBounds.Width > 300 && _preLockBounds.Height > 200)
        {
            Left = _preLockBounds.Left;
            Top = _preLockBounds.Top;
            Width = _preLockBounds.Width;
            Height = _preLockBounds.Height;
        }
        WindowState = _preLockWindowState;

        TopTabStripGrid.Visibility = Visibility.Visible;
        TabContentHost.Visibility = Visibility.Visible;
        if (_preLockSplitVisible) SplitTabContainer.Visibility = Visibility.Visible;
        if (_preLockWebPanelVisible) WebPanelPane.Visibility = Visibility.Visible;
        Activate();
    }

    private bool _focusWasInUrlBox;

    private void OnWindowActivatedRestoreFocus()
    {
        CheckFocusBlockerForTab(ActiveTab);
        UpdateIdmVideoBadge();
        RestoreActiveTabFocusIfAppropriate();
    }

    private void RestoreActiveTabFocusIfAppropriate()
    {
        if (_isBrowserLocked || WindowState == WindowState.Minimized) return;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (!IsActive || _isBrowserLocked || WindowState == WindowState.Minimized) return;
                if (FocusBlockPopup.IsOpen || OmniboxPopup.IsOpen) return;
                if (FindBox != null && FindBox.IsKeyboardFocusWithin) return;
                if (_focusWasInUrlBox || UrlBox.IsKeyboardFocusWithin)
                {
                    _focusWasInUrlBox = false;
                    return;
                }
                var tab = ActiveTab;
                if (tab != null && !tab.IsSleeping && tab.Visibility == Visibility.Visible)
                {
                    tab.ResumeTab();
                    tab.SyncViewportBounds();
                    if (GetInternalPageKind(tab.CurrentUrl) == "newtab")
                    {
                        FocusAddressBar();
                    }
                    else
                    {
                        tab.WebView?.Focus();
                        if (tab.SafeCore != null)
                            _ = tab.SafeCore.ExecuteScriptAsync("try{window.dispatchEvent(new Event('focus'));}catch(e){}");
                    }
                }
            }
            catch { }
        }, DispatcherPriority.Input);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        BrowserTab.NotifyHostWindowDeactivated();
        _focusWasInUrlBox = UrlBox != null && UrlBox.IsKeyboardFocusWithin;
        OmniboxPopup.IsOpen = false;
        HoverUrlPopup.IsOpen = false;
        TabPreviewPopup.IsOpen = false;
        FocusBlockPopup.IsOpen = false;
        QuickToastPopup.IsOpen = false;
        IdmVideoBadgePopup.IsOpen = false;
        HideFullscreenUpdateToast();
        if (_tabSwitcher != null && _tabSwitcher.IsVisible)
        {
            var sw = _tabSwitcher;
            Dispatcher.BeginInvoke(() =>
            {
                if (sw.IsVisible && !sw.IsActive && !IsActive)
                    sw.Cancel();
            }, DispatcherPriority.Background);
        }
        if (!_isBrowserLocked) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_isBrowserLocked) return;
            Topmost = true;
            Activate();
            Focus();
            LockPinBox.Focus();
        }, DispatcherPriority.ApplicationIdle);
    }

    private void LockPinBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitLockPin();
        }
    }

    private void LockSubmitBtn_Click(object sender, RoutedEventArgs e) => SubmitLockPin();

    private void SubmitLockPin()
    {
        if (DateTime.UtcNow < _lockCooldownUntilUtc) return;

        var val = LockPinBox.Password.Trim();
        bool settingNew = string.IsNullOrWhiteSpace(App.Settings.Data.BrowserLockPin);

        if (settingNew)
        {
            if (val.Length < 4)
            {
                LockErrorText.Text = "En az 4 karakterli bir PIN / şifre girin.";
                return;
            }
            App.Settings.Data.BrowserLockPin = LockSecurityCrypto.HashPin(val);
            App.Settings.Save();
            UnlockBrowser();
            return;
        }

        if (LockSecurityCrypto.VerifyPin(val, App.Settings.Data.BrowserLockPin))
        {
            // Auto-migrate legacy plaintext PIN to SHA-256 hash on successful unlock
            if (!App.Settings.Data.BrowserLockPin.StartsWith("sha256:", StringComparison.Ordinal))
            {
                App.Settings.Data.BrowserLockPin = LockSecurityCrypto.HashPin(val);
                App.Settings.Save();
            }
            UnlockBrowser();
            return;
        }

        _lockFailedAttempts++;
        LockPinBox.Clear();
        LockPinBox.Focus();

        if (_lockFailedAttempts >= 3)
        {
            LockErrorText.Text = $"! {_lockFailedAttempts} kez hatalı PIN girildi! 30 saniye kilitlendi.";
            LockAlertStatusText.Text = "↗ Güvenlik uyarısı gönderiliyor...";
            StartLockCooldown(30);

            int count = _lockFailedAttempts;
            _ = Task.Run(async () =>
            {
                var (_, summary) = await LockAlertService.SendFailedAttemptAlertAsync(App.Settings, count, isTest: false);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (_isBrowserLocked)
                        LockAlertStatusText.Text = $"◉ Uyarı durumu: {summary}";
                });
            });
        }
        else
        {
            LockErrorText.Text = $"× Hatalı PIN! ({_lockFailedAttempts} / 3 deneme)";
        }
    }

    private void StartLockCooldown(int seconds)
    {
        _lockCooldownUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
        LockSubmitBtn.IsEnabled = false;
        _lockCooldownTimer?.Stop();
        _lockCooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockCooldownTimer.Tick += (_, _) =>
        {
            int rem = (int)Math.Ceiling((_lockCooldownUntilUtc - DateTime.UtcNow).TotalSeconds);
            if (rem <= 0)
            {
                _lockCooldownTimer.Stop();
                LockSubmitBtn.IsEnabled = true;
                LockSubmitBtn.Content = "Kilidi Aç";
                LockPinBox.Focus();
            }
            else
            {
                LockSubmitBtn.Content = $"Bekleyin ({rem} sn)";
            }
        };
        _lockCooldownTimer.Start();
        LockSubmitBtn.Content = $"Bekleyin ({seconds} sn)";
    }

    private async Task OpenSnipAnnotateAsync()
    {
        if (ActiveTab == null) return;
        var shot = await ActiveTab.CaptureThumbnailAsync();
        if (shot != null)
            new SnipAnnotateWindow(shot) { Owner = this }.Show();
    }

    private void OpenPdfAnnotator(string? urlOrPath = null)
    {
        OpenOrFocusWindow(() => new PdfAnnotatorWindow(urlOrPath));
    }

    private void OpenLanShareWindow()
    {
        OpenOrFocusWindow(() => new LanShareWindow(
            tabsProvider: () => Dispatcher.Invoke(() =>
                _tabs.Where(t => t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                     .Select((t, i) => new LanSharedTab(t.CurrentTitle ?? t.CurrentUrl, t.CurrentUrl, t == ActiveTab))
                     .ToList()),
            openUrlOnPc: url =>
            {
                var target = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    ? url
                    : "https://www.google.com/search?q=" + Uri.EscapeDataString(url);
                AddNewTab(target, switchTo: true);
                Activate();
            }));
    }

    private void AssignTabToGroup(BrowserTab tab, string groupName, string groupColor)
    {
        var activeTab = ActiveTab;
        tab.GroupName = string.IsNullOrWhiteSpace(groupName) ? "" : groupName.Trim();
        tab.GroupColor = string.IsNullOrWhiteSpace(tab.GroupName) ? "" : (string.IsNullOrWhiteSpace(groupColor) ? "#8F95F7" : groupColor);

        if (!string.IsNullOrEmpty(tab.GroupName))
        {
            // Keep all tabs of the same group contiguous: move this tab immediately after the last sibling in the group!
            int curIdx = _tabs.IndexOf(tab);
            int lastSiblingIdx = -1;
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (_tabs[i] != tab &&
                    _tabs[i].WorkspaceId == tab.WorkspaceId &&
                    _tabs[i].GroupName.Equals(tab.GroupName, StringComparison.OrdinalIgnoreCase))
                {
                    lastSiblingIdx = i;
                }
            }
            if (curIdx >= 0 && lastSiblingIdx >= 0 && curIdx != lastSiblingIdx + 1)
            {
                _tabs.RemoveAt(curIdx);
                int insertAt = curIdx < lastSiblingIdx ? lastSiblingIdx : lastSiblingIdx + 1;
                insertAt = Math.Clamp(insertAt, 0, _tabs.Count);
                _tabs.Insert(insertAt, tab);
            }
        }

        if (activeTab != null) _activeIndex = Math.Max(0, _tabs.IndexOf(activeTab));
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void NormalizeContiguousTabGroups()
    {
        var activeTab = ActiveTab;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int i = 0;
        while (i < _tabs.Count)
        {
            var t = _tabs[i];
            if (t.WorkspaceId == _activeWorkspaceId && !string.IsNullOrWhiteSpace(t.GroupName) && seen.Add(t.GroupName))
            {
                var grp = t.GroupName;
                var siblings = _tabs.Where(x => x != t && x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(grp, StringComparison.OrdinalIgnoreCase)).ToList();
                int insertPos = i + 1;
                foreach (var sib in siblings)
                {
                    int oldIdx = _tabs.IndexOf(sib);
                    if (oldIdx >= 0 && oldIdx != insertPos)
                    {
                        _tabs.RemoveAt(oldIdx);
                        if (oldIdx < insertPos) insertPos--;
                        _tabs.Insert(Math.Clamp(insertPos, 0, _tabs.Count), sib);
                    }
                    insertPos++;
                }
                i = insertPos;
                continue;
            }
            i++;
        }
        if (activeTab != null) _activeIndex = Math.Max(0, _tabs.IndexOf(activeTab));
    }

    private void MoveTabGroupBeforeTabIndex(string sourceGroup, int targetTabIndex)
    {
        if (string.IsNullOrWhiteSpace(sourceGroup) || targetTabIndex < 0 || targetTabIndex >= _tabs.Count) return;
        var targetTab = _tabs[targetTabIndex];
        if (targetTab.GroupName.Equals(sourceGroup, StringComparison.OrdinalIgnoreCase)) return;

        var activeTab = ActiveTab;
        var groupTabs = _tabs.Where(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(sourceGroup, StringComparison.OrdinalIgnoreCase)).ToList();
        if (groupTabs.Count == 0) return;

        foreach (var gt in groupTabs) _tabs.Remove(gt);
        int newTargetIdx = _tabs.IndexOf(targetTab);
        if (newTargetIdx < 0) newTargetIdx = _tabs.Count;
        // If target tab is inside another group, jump to the start of that target group so we never split it!
        if (!string.IsNullOrEmpty(targetTab.GroupName))
        {
            int firstOfTargetGrp = _tabs.FindIndex(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(targetTab.GroupName, StringComparison.OrdinalIgnoreCase));
            if (firstOfTargetGrp >= 0) newTargetIdx = firstOfTargetGrp;
        }
        _tabs.InsertRange(newTargetIdx, groupTabs);

        if (activeTab != null) _activeIndex = Math.Max(0, _tabs.IndexOf(activeTab));
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void MoveTabGroupBefore(string sourceGroup, string targetGroup)
    {
        if (string.IsNullOrWhiteSpace(sourceGroup) || string.IsNullOrWhiteSpace(targetGroup)) return;
        if (sourceGroup.Equals(targetGroup, StringComparison.OrdinalIgnoreCase)) return;

        var activeTab = ActiveTab;
        var groupTabs = _tabs.Where(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(sourceGroup, StringComparison.OrdinalIgnoreCase)).ToList();
        if (groupTabs.Count == 0) return;

        foreach (var gt in groupTabs) _tabs.Remove(gt);
        int targetIdx = _tabs.FindIndex(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(targetGroup, StringComparison.OrdinalIgnoreCase));
        if (targetIdx < 0) targetIdx = _tabs.Count;
        _tabs.InsertRange(targetIdx, groupTabs);

        if (activeTab != null) _activeIndex = Math.Max(0, _tabs.IndexOf(activeTab));
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void MoveTabGroupByOffset(string groupName, int direction)
    {
        var activeTab = ActiveTab;
        var groupTabs = _tabs.Where(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (groupTabs.Count == 0) return;

        int firstIdx = _tabs.IndexOf(groupTabs[0]);
        foreach (var gt in groupTabs) _tabs.Remove(gt);

        int insertAt;
        if (direction < 0)
        {
            insertAt = Math.Max(0, firstIdx - 1);
            // If the tab we are jumping left over belongs to another group, jump before that entire group!
            if (insertAt < _tabs.Count && !string.IsNullOrEmpty(_tabs[insertAt].GroupName))
            {
                var otherGrp = _tabs[insertAt].GroupName;
                int otherStart = _tabs.FindIndex(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(otherGrp, StringComparison.OrdinalIgnoreCase));
                if (otherStart >= 0) insertAt = otherStart;
            }
        }
        else
        {
            insertAt = Math.Min(_tabs.Count, firstIdx + 1);
            // If the tab we are jumping right over belongs to another group, jump past that entire group!
            if (firstIdx < _tabs.Count && !string.IsNullOrEmpty(_tabs[firstIdx].GroupName))
            {
                var otherGrp = _tabs[firstIdx].GroupName;
                int otherEnd = _tabs.FindLastIndex(t => t.WorkspaceId == _activeWorkspaceId && t.GroupName.Equals(otherGrp, StringComparison.OrdinalIgnoreCase));
                if (otherEnd >= 0) insertAt = Math.Min(_tabs.Count, otherEnd + 1);
            }
        }
        _tabs.InsertRange(insertAt, groupTabs);

        if (activeTab != null) _activeIndex = Math.Max(0, _tabs.IndexOf(activeTab));
        RebuildTabStrips();
        ScheduleSessionSave();
    }

    private void OpenCustomGroupDialog(string? existingGroupName, string? existingColor, BrowserTab? singleTab)
    {
        var dlg = new Window
        {
            Owner = this,
            Title = "◈ Özel Sekme Grubu & Renk Seçici",
            Width = 410,
            Height = 320,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White
        };

        string selectedHex = !string.IsNullOrWhiteSpace(existingColor) ? existingColor : "#A855F7";
        var sp = new StackPanel { Margin = new Thickness(20) };

        sp.Children.Add(new TextBlock { Text = "Grup Adı", FontSize = 12, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")), Margin = new Thickness(0, 0, 0, 4) });
        var nameBox = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(existingGroupName) ? "Özel Grup" : existingGroupName,
            Height = 34, Padding = new Thickness(8, 6, 8, 6), FontSize = 13,
            Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Margin = new Thickness(0, 0, 0, 12)
        };
        sp.Children.Add(nameBox);

        sp.Children.Add(new TextBlock { Text = "Grup Rengi Seç (veya Özel HEX Gir)", FontSize = 12, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")), Margin = new Thickness(0, 0, 0, 6) });
        var hexBox = new TextBox
        {
            Text = selectedHex, Height = 30, Padding = new Thickness(8, 4, 8, 4), FontSize = 12,
            Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Margin = new Thickness(0, 0, 0, 10)
        };

        var swatches = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        string[] palette = ["#A855F7", "#7C3AED", "#38BDF8", "#06B6D4", "#34D399", "#22C55E", "#FACC15", "#FB923C", "#F87171", "#EC4899", "#F43F5E", "#E2E8F0", "#818CF8", "#14B8A6"];
        foreach (var hex in palette)
        {
            var h = hex;
            var sw = new Button
            {
                Width = 24, Height = 24, Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)),
                BorderBrush = Brushes.White, BorderThickness = new Thickness(h.Equals(selectedHex, StringComparison.OrdinalIgnoreCase) ? 2 : 0),
                Cursor = Cursors.Hand, ToolTip = h
            };
            sw.Click += (_, _) =>
            {
                selectedHex = h;
                hexBox.Text = h;
                foreach (Button b in swatches.Children) b.BorderThickness = new Thickness(b == sw ? 2 : 0);
            };
            swatches.Children.Add(sw);
        }
        sp.Children.Add(swatches);
        sp.Children.Add(hexBox);

        var okBtn = new Button
        {
            Content = "✓ Grubu Kaydet", Height = 36, FontWeight = FontWeights.Bold,
            Background = (Brush)Application.Current.Resources["Accent1Brush"], Foreground = Brushes.White,
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand
        };
        okBtn.Click += (_, _) =>
        {
            var newName = nameBox.Text.Trim();
            var newHex = hexBox.Text.Trim();
            if (string.IsNullOrEmpty(newName)) newName = "Grup";
            try { _ = (Color)ColorConverter.ConvertFromString(newHex); } catch { newHex = "#A855F7"; }

            if (singleTab != null)
            {
                AssignTabToGroup(singleTab, newName, newHex);
                dlg.Close();
                return;
            }
            else if (!string.IsNullOrWhiteSpace(existingGroupName))
            {
                foreach (var t in _tabs.Where(x => x.WorkspaceId == _activeWorkspaceId && x.GroupName.Equals(existingGroupName, StringComparison.OrdinalIgnoreCase)))
                {
                    t.GroupName = newName;
                    t.GroupColor = newHex;
                }
                if (_collapsedTabGroups.Remove(existingGroupName)) _collapsedTabGroups.Add(newName);
            }
            NormalizeContiguousTabGroups();
            RebuildTabStrips();
            ScheduleSessionSave();
            dlg.Close();
        };
        sp.Children.Add(okBtn);

        dlg.Content = sp;
        dlg.ShowDialog();
    }

    private void RefreshOpenNewTabs()
    {
        var htmlUri = App.Settings.WriteSpeedDialHtml(advancePlaylist: false);
        foreach (var t in _tabs)
        {
            if (!t.IsSleeping && t.CurrentUrl.EndsWith("newtab.html", StringComparison.OrdinalIgnoreCase))
                t.Navigate(htmlUri);
        }
    }

    private void TopTabStrip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && e.OriginalSource == TopTabStripGrid)
        {
            AddNewTab(App.Settings.WriteSpeedDialHtml(), switchTo: true);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------
    // Drag & Drop Links, Text, and Files onto Tab Bar, Tabs, or Omnibox
    // ------------------------------------------------------------------
    private static bool HasSupportedDropPayload(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) ||
        data.GetDataPresent("UniformResourceLocatorW") ||
        data.GetDataPresent("UniformResourceLocator") ||
        data.GetDataPresent(DataFormats.UnicodeText) ||
        data.GetDataPresent(DataFormats.Text);

    private static (string? Url, string? BookFilePath) ResolveDropPayload(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) &&
                data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                var f = files[0];
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".cbz" or ".zip" or ".txt")
                    return (null, f);
                if (File.Exists(f))
                    return (new Uri(Path.GetFullPath(f)).AbsoluteUri, null);
            }

            string? raw = null;
            if (data.GetDataPresent(DataFormats.UnicodeText))
                raw = data.GetData(DataFormats.UnicodeText) as string;
            else if (data.GetDataPresent(DataFormats.Text))
                raw = data.GetData(DataFormats.Text) as string;

            raw = (raw ?? "").Trim();
            if (string.IsNullOrWhiteSpace(raw)) return (null, null);

            // Multi-line text -> collapse newlines for search
            var singleLine = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (singleLine.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                singleLine.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                singleLine.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                return (singleLine, null);
            }
            if (!singleLine.Contains(' ') && singleLine.Contains('.') && singleLine.Length < 240 &&
                Uri.TryCreate("https://" + singleLine, UriKind.Absolute, out _))
            {
                return ("https://" + singleLine, null);
            }
            return (App.Settings.BuildSearchUrl(singleLine), null);
        }
        catch { return (null, null); }
    }

    private bool HandleDropPayload(IDataObject data, int? targetTabIndex)
    {
        var (url, bookPath) = ResolveDropPayload(data);
        if (!string.IsNullOrEmpty(bookPath))
        {
            var existingFolio = Application.Current.Windows.OfType<BookReaderV2Window>().FirstOrDefault(w => w.IsLoaded);
            if (existingFolio != null)
            {
                if (existingFolio.WindowState == WindowState.Minimized) existingFolio.WindowState = WindowState.Normal;
                existingFolio.Activate();
                _ = existingFolio.OpenSourceAsync(bookPath);
            }
            else
            {
                new BookReaderV2Window(bookPath).Show();
            }
            return true;
        }
        if (string.IsNullOrWhiteSpace(url)) return false;

        if (targetTabIndex.HasValue && targetTabIndex.Value >= 0 && targetTabIndex.Value < _tabs.Count)
        {
            int idx = targetTabIndex.Value;
            SwitchToTab(idx);
            _tabs[idx].Navigate(url);
        }
        else
        {
            AddNewTab(url, switchTo: true);
        }
        return true;
    }

    private void TabStrip_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasSupportedDropPayload(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void TabStrip_Drop(object sender, DragEventArgs e)
    {
        if (HandleDropPayload(e.Data, targetTabIndex: null))
            e.Handled = true;
    }

    private void Omnibox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasSupportedDropPayload(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Omnibox_Drop(object sender, DragEventArgs e)
    {
        if (HandleDropPayload(e.Data, targetTabIndex: _activeIndex >= 0 ? _activeIndex : null))
            e.Handled = true;
    }

    private void BackBtn_MiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || ActiveTab == null) return;
        var back = ActiveTab.GetBackHistory();
        if (back.Count > 0) AddNewTab(back[0].Item.Url, switchTo: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void ForwardBtn_MiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || ActiveTab == null) return;
        var fwd = ActiveTab.GetForwardHistory();
        if (fwd.Count > 0) AddNewTab(fwd[0].Item.Url, switchTo: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void ReloadBtn_MiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || ActiveTab == null) return;
        AddNewTab(ActiveTab.CurrentUrl, switchTo: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void HomeBtn_MiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        var target = App.Settings.Data.StartupMode == "home_url" ? App.Settings.Data.HomeUrl : App.Settings.WriteSpeedDialHtml();
        AddNewTab(target, switchTo: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }
    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaxBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------------
    // Keyboard Shortcuts
    // ------------------------------------------------------------------
    // Unified Keyboard Shortcut Engine (Win32 ThreadPreprocess + WebView2 Accelerator + WPF)
    // Guarantees Ctrl+W, Ctrl+T, Ctrl+Tab, Ctrl+L, Shift+Esc, etc. work even when WebView2 owns HWND focus!
    // ------------------------------------------------------------------
    private bool _inPreprocessKey;

    private void OnThreadPreprocessMessage(ref System.Windows.Interop.MSG msg, ref bool handled)
    {
        if (handled || _inPreprocessKey) return;
        const int WM_KEYDOWN = 0x0100;
        const int WM_SYSKEYDOWN = 0x0104;
        if (msg.message != WM_KEYDOWN && msg.message != WM_SYSKEYDOWN) return;

        bool switcherOpen = _tabSwitcher != null && _tabSwitcher.IsVisible;
        bool isOurForeground = Win11Dwm.IsWindowForeground(this) || (switcherOpen && Win11Dwm.IsWindowForeground(_tabSwitcher!));
        if (!IsVisible || !isOurForeground) return;

        _inPreprocessKey = true;
        try
        {
            var key = KeyInterop.KeyFromVirtualKey((int)msg.wParam);
            var mod = Keyboard.Modifiers;
            if (switcherOpen && _tabSwitcher != null && _tabSwitcher.HandleExternalKey(key, mod))
            {
                handled = true;
                return;
            }
            if (TryHandleBrowserShortcut(mod, key))
                handled = true;
        }
        catch (Exception ex) { App.LogError("OnThreadPreprocessMessage", ex); }
        finally { _inPreprocessKey = false; }
    }

    private bool OnTabShortcutIntercepted(ModifierKeys mod, Key key) => TryHandleBrowserShortcut(mod, key);

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (TryHandleBrowserShortcut(Keyboard.Modifiers, key))
            e.Handled = true;
    }

    private bool TryHandleBrowserShortcut(ModifierKeys mod, Key key)
    {
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return false;

        if (_isBrowserLocked)
        {
            if (mod.HasFlag(ModifierKeys.Alt) || mod.HasFlag(ModifierKeys.Control) || key == Key.Escape || (key >= Key.F1 && key <= Key.F12))
                return true;
            return false;
        }

        // Deduplicate if both Win32 ThreadPreprocessMessage and WebView2 PreviewKeyDown fire within 25ms for the same combo
        long nowTick = Environment.TickCount64;
        string sig = $"{(int)mod}:{(int)key}";
        if (sig == _lastShortcutKey && (nowTick - _lastShortcutTick) < 25)
            return true;

        bool matched = ExecuteBrowserShortcut(mod, key);
        if (matched)
        {
            _lastShortcutTick = nowTick;
            _lastShortcutKey = sig;
        }
        return matched;
    }

    private bool ExecuteBrowserShortcut(ModifierKeys mod, Key key)
    {
        var dummyArgs = new RoutedEventArgs();
        if (TryDispatchCustomShortcut(mod, key, this, dummyArgs))
            return true;

        if (mod == ModifierKeys.Control)
        {
            if (key == Key.T) { AddNewTab(App.Settings.WriteSpeedDialHtml(advancePlaylist: true), true); return true; }
            if (key is Key.W or Key.F4) { CloseTab(_activeIndex); return true; }
            if (key == Key.N) { new MainWindow().Show(); return true; }
            if (key == Key.L) { FocusAddressBar(); return true; }
            if (key == Key.K) { OpenCommandPalette(); return true; }
            if (key == Key.H) { OpenHistoryWindow(); return true; }
            if (key == Key.J) { MediaPanelBtn_Click(this, dummyArgs); return true; }
            if (key == Key.F) { OpenFindBar(); return true; }
            if (key == Key.D) { StarBtn_Click(this, dummyArgs); return true; }
            if (key == Key.R) { ActiveTab?.Reload(); return true; }
            if (key == Key.F5) { ActiveTab?.HardReload(); return true; }
            if (key == Key.P) { ActiveTab?.PrintPage(); return true; }
            if (key == Key.S) { if (ActiveTab != null) _ = ActiveTab.SavePageAsync(); return true; }
            if (key == Key.U && ActiveTab?.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true) { AddNewTab("view-source:" + ActiveTab.CurrentUrl, true); return true; }
            if (key == Key.Tab) { OpenOrStepTabSwitcher(+1); return true; }
            if (key == Key.PageDown) { CycleWorkspaceTab(+1); return true; }
            if (key == Key.PageUp) { CycleWorkspaceTab(-1); return true; }
            if (key >= Key.D1 && key <= Key.D8) { SwitchWorkspaceTabSlot((int)(key - Key.D1)); return true; }
            if (key >= Key.NumPad1 && key <= Key.NumPad8) { SwitchWorkspaceTabSlot((int)(key - Key.NumPad1)); return true; }
            if (key is Key.D9 or Key.NumPad9) { SwitchWorkspaceTabSlot(0, lastSlot: true); return true; }
            if (key is Key.OemPlus or Key.Add) { SetActiveTabZoom((ActiveTab?.ZoomFactor ?? 1.0) + 0.1); return true; }
            if (key is Key.OemMinus or Key.Subtract) { SetActiveTabZoom((ActiveTab?.ZoomFactor ?? 1.0) - 0.1); return true; }
            if (key is Key.D0 or Key.NumPad0) { SetActiveTabZoom(1.0); return true; }
            if (key == Key.OemComma) { OpenSettingsTab(); return true; }
            return false;
        }

        if (mod == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (key == Key.T) { ReopenLastClosedTab(); return true; }
            if (key == Key.Tab) { OpenOrStepTabSwitcher(-1); return true; }
            if (key == Key.D) { DuplicateTab(ActiveTab); return true; }
            if (key == Key.N) { new MainWindow(isPrivate: true).Show(); return true; }
            if (key == Key.A) { OpenTabAndClosedSearchDialog(); return true; }
            if (key == Key.C) { CopyCleanActiveUrl(); return true; }
            if (key == Key.B) { App.Settings.Data.ShowBookmarksBar = !App.Settings.Data.ShowBookmarksBar; App.Settings.Save(); ApplyAestheticPreferences(); return true; }
            if (key == Key.E) { SidebarToggleBtn_Click(this, dummyArgs); return true; }
            if (key == Key.M) { MediaPanelBtn_Click(this, dummyArgs); return true; }
            if (key == Key.Y) { Translate_Click(this, dummyArgs); return true; }
            if (key == Key.L) { LockBrowser(); return true; }
            if (key == Key.O) { OpenAi_Click(this, dummyArgs); return true; }
            if (key == Key.S) { _ = OpenScreenshotStudioAsync(fullPage: false); return true; }
            if (key == Key.G) { ActiveTab?.ToggleVideoControlOverlay(); return true; }
            if (key == Key.V) { OpenClipboardHistory(); return true; }
            if (key == Key.F) { _ = CaptureActiveVideoFrameAsync(); return true; }
            if (key == Key.R) { ActiveTab?.HardReload(); return true; }
            if (key == Key.I) { ActiveTab?.OpenDevTools(); return true; }
            if (key == Key.Delete) { _ = ClearAllBrowsingDataAsync(); return true; }
            return false;
        }

        if (mod == ModifierKeys.Shift && key == Key.Escape)
        {
            OpenTaskManager();
            return true;
        }

        if (mod == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            if (key == Key.C) { ToggleCompactMode(); return true; }
            if (key == Key.B) { if (ActiveTab != null) OpenSiteBoostCss(ActiveTab); return true; }
            if (key == Key.L) { OpenDiagnosticsLogWindow(); return true; }
            return false;
        }

        if (mod == ModifierKeys.Alt)
        {
            if (key == Key.D) { FocusAddressBar(); return true; }
            if (key == Key.R) { ActiveTab?.ToggleSpeedreader(); return true; }
            if (key == Key.Left) { ActiveTab?.GoBack(); return true; }
            if (key == Key.Right) { ActiveTab?.GoForward(); return true; }
            if (key == Key.Home) { HomeBtn_Click(this, dummyArgs); return true; }
            if (key == Key.M && ActiveTab != null)
            {
                bool nextMute = !ActiveTab.IsMuted;
                ActiveTab.SetVolume(ActiveTab.VolumePercent, nextMute);
                UpdateVolumeButton();
                RebuildTabStrips();
                ShowQuickToast(nextMute ? "Sekme sesi kapatıldı" : "Sekme sesi açıldı");
                return true;
            }
            return false;
        }

        if (mod == ModifierKeys.None)
        {
            if (key == Key.F5) { ActiveTab?.Reload(); return true; }
            if (key == Key.F6) { FocusAddressBar(); return true; }
            if (key == Key.F9)
            {
                if (ActiveTab != null) _ = ActiveTab.ToggleReaderModeAsync();
                return true;
            }
            if (key == Key.F11)
            {
                if (ActiveTab != null) OnTabFullscreenRequested(ActiveTab, !_isWebFullscreen);
                return true;
            }
            if (key == Key.F12) { ActiveTab?.OpenDevTools(); return true; }
        }

        return false;
    }

    private void FocusAddressBar()
    {
        Activate();
        Keyboard.Focus(UrlBox);
        UrlBox.Focus();
        UrlBox.SelectAll();
    }

    // ------------------------------------------------------------------
    // User-Controlled Live Update Watcher & One-Click Rebuild/Relaunch
    // ------------------------------------------------------------------
    private static string GetProjectSourceDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AetherV2.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return "";
    }

    private static string ComputeSourceSignature()
    {
        var src = GetProjectSourceDir();
        if (string.IsNullOrEmpty(src)) return "";
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ext in new[] { "*.cs", "*.xaml", "*.csproj" })
            {
                foreach (var fp in Directory.GetFiles(src, ext, SearchOption.AllDirectories))
                {
                    if (fp.Contains(@"\obj\") || fp.Contains(@"\bin\")) continue;
                    var fi = new FileInfo(fp);
                    sb.Append(fp).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('|').Append(fi.Length).Append(';');
                }
            }
            return sb.ToString();
        }
        catch { return ""; }
    }

    private void CheckForAvailableUpdate()
    {
        if (Interlocked.Exchange(ref _updateCheckRunning, 1) != 0) return;

        var bootSig = _bootCodeSignature;
        var dismissedSig = _dismissedSignature;
        _ = Task.Run(() =>
        {
            try
            {
                // Live source-code watcher ONLY when running directly inside scratch dev folder (not installed %LOCALAPPDATA%)
                if (string.IsNullOrEmpty(bootSig)) return;
                var cur = ComputeSourceSignature();
                if (string.IsNullOrEmpty(cur) || cur == bootSig || cur == dismissedSig) return;

                Dispatcher.BeginInvoke(() =>
                {
                    if (cur == _dismissedSignature) return;
                    _lastDetectedSignature = cur;
                    _hasPendingUpdate = true;
                    UpdatePillBtn.Visibility = Visibility.Visible;

                    if (_isWebFullscreen)
                    {
                        UpdateBanner.Visibility = Visibility.Collapsed;
                        if (cur != _fsNotifiedSignature)
                        {
                            _fsNotifiedSignature = cur;
                            ShowFullscreenUpdateToast();
                        }
                        return;
                    }

                    UpdateBanner.Visibility = Visibility.Visible;
                });
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _updateCheckRunning, 0);
            }
        });
    }

    private void ShowFullscreenUpdateToast()
    {
        if (BrowserLockOverlay.Visibility == Visibility.Visible) return;
        FullscreenUpdateToastPopup.HorizontalOffset = Math.Max(16, ViewportHost.ActualWidth - 350);
        FullscreenUpdateToastPopup.VerticalOffset = 18;
        FullscreenUpdateToastPopup.IsOpen = true;

        _fsUpdateToastTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
        _fsUpdateToastTimer.Stop();
        _fsUpdateToastTimer.Tick -= FsUpdateToastTimer_Tick;
        _fsUpdateToastTimer.Tick += FsUpdateToastTimer_Tick;
        _fsUpdateToastTimer.Start();
    }

    private void FsUpdateToastTimer_Tick(object? sender, EventArgs e) => HideFullscreenUpdateToast();

    private void HideFullscreenUpdateToast()
    {
        _fsUpdateToastTimer?.Stop();
        _quickToastTimer?.Stop();
        FullscreenUpdateToastPopup.IsOpen = false;
    }

    private void DismissUpdateBanner_Click(object sender, RoutedEventArgs e)
    {
        _dismissedSignature = !string.IsNullOrEmpty(_lastDetectedSignature)
            ? _lastDetectedSignature
            : ComputeSourceSignature();
        _hasPendingUpdate = false;
        HideFullscreenUpdateToast();
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    private async void ApplyUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdating) return;

        // Instant Chrome/Brave-style atomic in-place update from already-staged GitHub Release!
        if (_stagedUpdate != null)
        {
            await ApplyStagedUpdateAndRestartAsync(_stagedUpdate);
            return;
        }
        if (_pendingRelease != null)
        {
            await StageAndPrepareReleaseAsync(_pendingRelease, autoApplyAfterStage: true);
            return;
        }

        var src = GetProjectSourceDir();
        var exePath = Environment.ProcessPath ?? "";
        if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(exePath)) return;

        var dotnetExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "dotnet", "dotnet.exe");
        if (!File.Exists(dotnetExe)) dotnetExe = "dotnet";

        var csproj = Path.Combine(src, "AetherV2.csproj");
        var workDir = Path.GetDirectoryName(exePath) ?? src;
        var stageDir = Path.Combine(src, "bin", "UpdateStage");

        _isUpdating = true;
        UpdateBannerText.Text = LocalizationService.T("upd.preparing");
        UpdatePillBtn.Content = LocalizationService.T("upd.btn_preparing");
        UpdatePillBtn.IsEnabled = false;

        try
        {
            // 1. Pre-build into UpdateStage while Aether stays open (zero blank-screen wait!)
            var (ok, errText) = await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo(
                        dotnetExe,
                        $"build \"{csproj}\" -c Release -o \"{stageDir}\" --no-restore -p:DebugType=none -p:ProduceReferenceAssembly=false --nologo -v:q")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc == null) return (false, "dotnet başlatılamadı.");
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    proc.WaitForExit();
                    string stdout = stdoutTask.GetAwaiter().GetResult();
                    string stderr = stderrTask.GetAwaiter().GetResult();
                    return proc.ExitCode == 0
                        ? (true, "")
                        : (false, string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
                }
                catch (Exception ex)
                {
                    return (false, ex.Message);
                }
            });

            if (!ok)
            {
                _isUpdating = false;
                UpdateBannerText.Text = LocalizationService.T("upd.banner_ready");
                UpdatePillBtn.Content = LocalizationService.T("btn.update");
                UpdatePillBtn.IsEnabled = true;
                MessageBox.Show($"Güncelleme derlenemedi:\n{errText}", "Güncelleme Hatası");
                return;
            }

            // 2. Instant sub-second cmd.exe + robocopy swapper (replaces slow PowerShell cold-start + post-exit compile!)
            int pid = Environment.ProcessId;
            string batPath = Path.Combine(Path.GetTempPath(), $"aether_swap_{pid}.cmd");
            string bat =
                "@echo off\r\n" +
                ":wait\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>NUL | find \"{pid}\" >NUL\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  ping -n 1 -w 120 127.0.0.1 >NUL\r\n" +
                "  goto wait\r\n" +
                ")\r\n" +
                $"robocopy \"{stageDir}\" \"{workDir}\" /E /IS /IT /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP >NUL\r\n" +
                $"start \"\" /D \"{workDir}\" \"{exePath}\"\r\n" +
                $"rmdir /S /Q \"{stageDir}\" >NUL 2>&1\r\n" +
                "del \"%~f0\" >NUL 2>&1\r\n";

            File.WriteAllText(batPath, bat, System.Text.Encoding.Default);
            Process.Start(new ProcessStartInfo("cmd.exe", $"/C \"{batPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _isUpdating = false;
            UpdateBannerText.Text = LocalizationService.T("upd.banner_ready");
            UpdatePillBtn.Content = LocalizationService.T("btn.update");
            UpdatePillBtn.IsEnabled = true;
            MessageBox.Show($"Güncelleme başlatılamadı: {ex.Message}", "Güncelleme Hatası");
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isBrowserLocked)
        {
            e.Cancel = true;
            Activate();
            LockPinBox.Focus();
            return;
        }
        System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage -= OnThreadPreprocessMessage;
        _sleepTimer.Stop();
        _sessionSaveTimer.Stop();
        _updateWatchTimer.Stop();
        _ghPeriodicTimer?.Stop();
        _clipboardPollTimer.Stop();
        _dlSchedulerTimer?.Stop();
        _taskbarDlTimer?.Stop();
        _findDebounceTimer?.Stop();
        _fsUpdateToastTimer?.Stop();
        _quickToastTimer?.Stop();
        _lockCooldownTimer?.Stop();
        StopModeAutomationEngine();
        if (_gameDetector != null)
        {
            _gameDetector.GameStateChanged -= OnDetectedGameChanged;
            _gameDetector.Dispose();
            _gameDetector = null;
        }
        App.Favicons.FaviconLoaded -= OnFaviconLoaded;
        // DiagnosticsLogWindow unsubscribes from App.ActivityLog on its own Closed event
        App.OpenWindows.Remove(this);

        if (!IsPrivate)
        {
            CaptureWindowBoundsToSettings();
            PersistCurrentSession();
            var closingStates = _tabs
                .Where(t => !string.IsNullOrWhiteSpace(t.CurrentUrl) && t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .Select(t => new SavedTabState
                {
                    Url = t.CurrentUrl,
                    Title = t.CurrentTitle,
                    IsPinned = t.IsPinned,
                    GroupName = t.GroupName,
                    GroupColor = t.GroupColor,
                    WorkspaceId = t.WorkspaceId,
                    ContainerName = t.ContainerName
                }).ToList();
            if (closingStates.Count > 0)
                App.Settings.SaveSessionSnapshot("Önceki Oturum", closingStates, Math.Max(0, _activeIndex));
            if (App.OpenWindows.Count == 0)
                App.Settings.Data.LastShutdownWasClean = true;
            App.Settings.Save();
            if (App.Settings.Data.AutoSyncOnStartStop && !string.IsNullOrWhiteSpace(App.Settings.Data.SyncFolderPath))
            {
                try { ProfileSyncService.SyncBidirectional(App.Settings, isShutdown: true); } catch { }
            }
            if (App.Settings.Data.ClearDataOnExit && App.OpenWindows.Count == 0)
            {
                try
                {
                    App.History.ClearRange("all");
                    var liveTab = _tabs.FirstOrDefault(x => x.SafeCore != null);
                    liveTab?.ClearAllBrowsingDataAsync().Wait(TimeSpan.FromSeconds(2));
                }
                catch { }
            }
        }

        foreach (var t in _tabs) t.CloseEngine();
        _splitTab?.CloseEngine();
        CloseAllWebPanels();

        if (IsPrivate && Directory.Exists(_profileDir))
        {
            try { Directory.Delete(_profileDir, true); } catch { }
        }

        App.ShutdownIfNoVisibleWindows(this);
    }

    private bool TryDispatchCustomShortcut(ModifierKeys mod, Key key, object sender, RoutedEventArgs e)
    {
        var map = App.Settings.Data.CustomShortcuts;
        if (map == null || map.Count == 0) return false;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.System)
            return false;

        var parts = new List<string>();
        if (mod.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mod.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mod.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        var keyStr = key.ToString();
        if (keyStr.Length == 2 && keyStr[0] == 'D' && char.IsDigit(keyStr[1])) keyStr = keyStr[1].ToString();
        parts.Add(keyStr);
        var combo = string.Join("+", parts);

        foreach (var kv in map)
        {
            if (string.IsNullOrWhiteSpace(kv.Value)) continue;
            if (!kv.Value.Equals(combo, StringComparison.OrdinalIgnoreCase)) continue;
            switch (kv.Key)
            {
                case "new_tab": AddNewTab(App.Settings.WriteSpeedDialHtml(), true); return true;
                case "close_tab": CloseTab(_activeIndex); return true;
                case "reopen_tab": ReopenLastClosedTab(); return true;
                case "new_private": new MainWindow(initialUrl: null, isPrivate: true).Show(); return true;
                case "tab_search": OpenCommandPalette(); return true;
                case "translate": Translate_Click(sender, e); return true;
                case "book_reader": OpenOrFocusWindow(() => new BookReaderV2Window()); return true;
                case "command_palette": OpenCommandPalette(); return true;
                case "settings": OpenSettingsTab(); return true;
                case "toggle_sidebar": SidebarToggleBtn_Click(sender, e); return true;
                case "sleep_bg_tabs": SleepAllBackgroundTabs(); return true;
                case "screenshot": _ = OpenScreenshotStudioAsync(fullPage: false); return true;
                case "ai_studio": OpenAi_Click(this, new RoutedEventArgs()); return true;
                case "video_controls": ActiveTab?.ToggleVideoControlOverlay(); return true;
                case "site_boost": if (ActiveTab != null) OpenSiteBoostCss(ActiveTab); return true;
                case "toggle_bookmarks_bar": App.Settings.Data.ShowBookmarksBar = !App.Settings.Data.ShowBookmarksBar; App.Settings.Save(); ApplyAestheticPreferences(); return true;
                case "tab_switcher": OpenOrStepTabSwitcher(+1); return true;
                case "clean_copy": CopyCleanActiveUrl(); return true;
                case "media_center": MediaPanelBtn_Click(this, new RoutedEventArgs()); return true;
                case "clipboard_history": OpenClipboardHistory(); return true;
                case "reader_mode": ReaderModeBtn_Click(this, new RoutedEventArgs()); return true;
                case "lock_browser": LockBrowser(); return true;
                case "clear_data": _ = ClearAllBrowsingDataAsync(); return true;
                case "find_in_page": OpenFindBar(); return true;
                case "history": OpenHistoryWindow(); return true;
                case "devtools": ActiveTab?.OpenDevTools(); return true;
            }
        }
        return false;
    }

    private long _lastGestureTick;

    // ── Unified Mouse Gesture Handler (Single source of truth, zero duplicate firing) ──
    private void OnTabMouseGesture(BrowserTab tab, string gesture)
    {
        if (tab != ActiveTab || !App.Settings.Data.MouseGesturesEnabled) return;
        long now = Environment.TickCount64;
        if (now - _lastGestureTick < 220) return;
        _lastGestureTick = now;

        var d = App.Settings.Data;
        string mapped = gesture switch
        {
            "L" => d.GestureLeft,
            "R" => d.GestureRight,
            "U" => d.GestureUp,
            "D" => d.GestureDown,
            "DR" => "close_tab",
            "UD" => "reload",
            _ => ""
        };
        ExecuteMappedGestureAction(tab, mapped);
    }

    private void ExecuteMappedGestureAction(BrowserTab tab, string mapped)
    {
        switch (mapped)
        {
            case "nav_back": tab.GoBack(); break;
            case "nav_forward": tab.GoForward(); break;
            case "new_tab": AddNewTab(App.Settings.WriteSpeedDialHtml(), true); break;
            case "close_tab":
                int idx = _tabs.IndexOf(tab);
                if (idx >= 0) CloseTab(idx);
                break;
            case "reload": tab.Reload(); break;
            case "split_view": ToggleSplitView_Click(this, new RoutedEventArgs()); break;
            case "scroll_top": _ = tab.SafeCore?.ExecuteScriptAsync("window.scrollTo({top:0,behavior:'smooth'})"); break;
            case "scroll_bottom": _ = tab.SafeCore?.ExecuteScriptAsync("window.scrollTo({top:document.documentElement.scrollHeight,behavior:'smooth'})"); break;
        }
    }

    private void CopyCleanActiveUrl()
    {
        var raw = ActiveTab?.CurrentUrl;
        if (string.IsNullOrWhiteSpace(raw)) raw = UrlBox.Text;
        if (string.IsNullOrWhiteSpace(raw)) return;
        var clean = PowerSuiteService.CleanTrackingParams(raw);
        try
        {
            Clipboard.SetText(clean);
            ShowQuickToast(LocalizationService.T("toast.clean_copied"));
        }
        catch { }
    }

    private async Task OpenScreenshotStudioAsync(bool fullPage)
    {
        var tab = ActiveTab;
        if (tab == null) return;
        var bmp = await tab.CaptureScreenshotAsync(fullPage);
        if (bmp == null) return;
        new ScreenshotStudioWindow(bmp, tab.CurrentTitle) { Owner = this }.Show();
    }

    private void OpenSiteBoostCss(BrowserTab tab)
    {
        if (!Uri.TryCreate(tab.CurrentUrl, UriKind.Absolute, out var u) || string.IsNullOrWhiteSpace(u.Host)) return;
        new SiteBoostCssWindow(u.Host, css => tab.ApplyCustomCssLive(css)) { Owner = this }.ShowDialog();
    }

    private void OpenSitePermissionsManager()
    {
        string? host = null;
        if (ActiveTab != null && Uri.TryCreate(ActiveTab.CurrentUrl, UriKind.Absolute, out var u))
            host = u.Host;
        new SitePermissionsManagerWindow(host) { Owner = this }.ShowDialog();
    }

    private void InstallActiveSiteAsApp(BrowserTab tab)
    {
        if (string.IsNullOrWhiteSpace(tab.CurrentUrl) || !tab.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        var (ok, msg) = PowerSuiteService.InstallSiteAsDesktopApp(tab.CurrentUrl, tab.CurrentTitle);
        ShowQuickToast(ok ? LocalizationService.T("toast.pwa_installed") : $"! {msg}");
    }
}
