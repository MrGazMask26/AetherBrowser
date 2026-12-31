using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AetherPlayer.Core;
using AetherPlayer.UI;
using LibVLCSharp.Shared;

namespace AetherPlayer;

public partial class MainWindow : Window
{
    private LibVLC? _libVlc;
    private LibVLCSharp.Shared.MediaPlayer? _mp;
    private Equalizer? _equalizer;
    private Media? _currentMedia;

    private readonly SubtitleOverlayService _dualSub = new();
    private readonly ThumbnailScrubService _thumbService = new();
    private readonly LyricsService _lyrics = new();
    private readonly WatchTogetherService _watchTogether = new();
    private readonly List<PlaylistEntry> _playlist = [];
    private readonly Border[] _vizBars = new Border[14];
    private readonly double[] _vizHeights = new double[14];
    private readonly Border[] _shadeHVizBars = new Border[8];
    private readonly Border[] _shadeVVizBars = new Border[6];
    private readonly Random _rng = new();

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _hideControlsTimer;
    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _centerOsdTimer;
    private readonly DispatcherTimer _nextEpTimer;
    private readonly DispatcherTimer _singleClickTimer;
    private readonly DispatcherTimer _volumeSaveTimer;

    private string _currentFilePath = "";
    private string _currentMediaSource = "";
    private string _currentDisplayTitle = "";
    private long _streamResolveRequestId;
    private long _playbackOpId;
    private bool _isCurrentStream;
    private bool _hasLoadedMedia;
    private bool _isAudioMode;
    private string _activePlaylistName = "";
    private string _viewedPlaylistName = "";
    private List<PlaylistEntry> _viewedPlaylistItems = [];
    private bool _suppressSavedPlaylistSelect;
    private bool IsTopmostMode => _isFullscreen || _isMiniPiP || _isSidebarMode || _isWindowShade;
    private string _lastResolvedMediaUrl = "";
    private string? _lastResolvedAudioSlaveUrl;
    private double _colorBrightness = 1.0;
    private double _colorContrast = 1.0;
    private double _colorSaturation = 1.0;
    private double _colorGamma = 1.0;
    private bool _colorFilterPipelineActive;
    private bool _isSeeking;
    private bool _isFullscreen;
    private WindowState _preFsState = WindowState.Normal;
    private Rect _preFsBounds;
    private bool _isMiniPiP;
    private Rect _preMiniBounds;
    private bool _isSidebarMode;
    private Rect _preSidebarBounds;
    private WindowState _preSidebarState = WindowState.Normal;
    private bool _isWindowShade;
    private Rect _preShadeBounds;
    private WindowState _preShadeState = WindowState.Normal;
    private bool _syncingShadeControls;
    private bool _isShadeSeeking;
    private ImageSource? _currentCoverArt;
    private double _playbackSpeed = 1.0;
    private long _abStartMs = -1;
    private long _abEndMs = -1;
    private int _nextEpCountdown;
    private string? _pendingNextEpPath;
    private long _pendingStartMs;
    private string? _pendingSubtitlePath;
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private StudioWindow? _studioWin;
    private AppearanceWindow? _appearanceWin;
    private StoryboardWindow? _storyboardWin;
    private ShortcutsWindow? _shortcutsWin;
    private SubtitleSearchWindow? _subSearchWin;
    private WatchTogetherWindow? _watchWin;
    private PulseChangelogWindow? _changelogWin;
    private long _hoverReqSeq;
    private bool _barsVisible = true;
    private bool _dualSubEnabled = true;
    private bool _isMenuOpen;
    private bool _appliedFolderPrefs;
    private bool _suppressSyncBroadcast;
    private SkippableChapter? _activeSkipChapter;
    private LibVLCSharp.Shared.Structures.ChapterDescription[]? _cachedChapters;
    private bool _chaptersFetchedForCurrentMedia;
    private bool _introDismissedForCurrentMedia;
    private long _lastAutoSkippedChapterStartMs = -1;
    private bool _isMuted;
    private long _lastMouseMoveTick;
    private long _lastDragSeekTick;
    private DateTime? _sleepAtUtc;
    private bool _sleepAfterEpisode;
    private bool _sleepPcMode;
    private int _videoRotationDeg;
    private double _videoZoom = 1.0;
    private bool _shuffleEnabled;
    private int _repeatMode; // 0 = Off, 1 = Repeat One, 2 = Repeat All
    private bool _showRemainingTime;
    private bool _initializingVolume;
    private MonitorDescriptor? _fullscreenTargetMonitor;
    private PlayerStagedUpdate? _stagedPlayerUpdate;
    private bool _checkingPlayerUpdate;

    private readonly PlayerLaunchRequest _initialRequest;
    private PlayerLaunchRequest? _pendingExternalRequest;
    private bool _libVlcReady;

    public MainWindow(PlayerLaunchRequest initialRequest)
    {
        _initialRequest = initialRequest;
        InitializeComponent();

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _uiTimer.Tick += OnUiTick;

        _hideControlsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        _hideControlsTimer.Tick += (_, _) =>
        {
            _hideControlsTimer.Stop();
            if (_mp?.IsPlaying == true
                && !_isWindowShade
                && !_isMenuOpen
                && !_isSeeking
                && !_isShadeSeeking
                && !PlaylistDrawer.IsVisible
                && !MusicModeOverlay.IsVisible
                && !WelcomeOverlay.IsVisible
                && !BottomBar.IsMouseOver
                && !TopBar.IsMouseOver
                && !IsAnyToolWindowOpen())
            {
                AnimateBars(false);
                Cursor = Cursors.None;
            }
        };

        _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); OsdBorder.Visibility = Visibility.Collapsed; };

        _centerOsdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _centerOsdTimer.Tick += (_, _) =>
        {
            _centerOsdTimer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fade.Completed += (_, _) =>
            {
                if (!_centerOsdTimer.IsEnabled)
                    CenterOsdBorder.Visibility = Visibility.Collapsed;
            };
            CenterOsdBorder.BeginAnimation(OpacityProperty, fade);
        };

        _nextEpTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _nextEpTimer.Tick += OnNextEpTick;

        _singleClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(190) };
        _singleClickTimer.Tick += (_, _) =>
        {
            _singleClickTimer.Stop();
            if (_hasLoadedMedia)
                TogglePlayPause(allowOpenDialogIfEmpty: false);
        };

        _volumeSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _volumeSaveTimer.Tick += (_, _) =>
        {
            _volumeSaveTimer.Stop();
            App.Settings.Save();
        };

        _shuffleEnabled = App.Settings.Data.ShuffleEnabled;
        _repeatMode = Math.Clamp(App.Settings.Data.RepeatMode, 0, 2);

        ApplyLocalizedLabels();
        InitVisualizerBars();
        WireWatchTogetherEvents();
        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    private Point _resizeStartScreenPt;
    private Rect _resizeStartBounds;

    private void ResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_isFullscreen || WindowState != WindowState.Normal) return;
        _resizeStartScreenPt = Win11Dwm.GetCursorScreenPos();
        _resizeStartBounds = new Rect(Left, Top, Width, Height);
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_isFullscreen || WindowState != WindowState.Normal) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string dir) return;

        var cur = Win11Dwm.GetCursorScreenPos();
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        double dx = (cur.X - _resizeStartScreenPt.X) / sx;
        double dy = (cur.Y - _resizeStartScreenPt.Y) / sy;

        double newLeft = _resizeStartBounds.Left;
        double newTop = _resizeStartBounds.Top;
        double newWidth = _resizeStartBounds.Width;
        double newHeight = _resizeStartBounds.Height;

        if (dir.Contains('R'))
        {
            newWidth = Math.Max(MinWidth, _resizeStartBounds.Width + dx);
        }
        if (dir.Contains('L'))
        {
            newWidth = Math.Max(MinWidth, _resizeStartBounds.Width - dx);
            newLeft = _resizeStartBounds.Right - newWidth;
        }
        if (dir.Contains('B'))
        {
            newHeight = Math.Max(MinHeight, _resizeStartBounds.Height + dy);
        }
        if (dir.Contains('T'))
        {
            newHeight = Math.Max(MinHeight, _resizeStartBounds.Height - dy);
            newTop = _resizeStartBounds.Bottom - newHeight;
        }

        Left = newLeft;
        Top = newTop;
        Width = newWidth;
        Height = newHeight;
        EnsureOverlayAboveVideo();
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_isSidebarMode)
        {
            App.Settings.Data.SidebarWidth = Math.Clamp(Width, 330, 560);
            App.Settings.Save();
        }
        UpdateResponsiveLayout();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        DrawChapterMarkers();
    }

    private void UpdateResizeGripsVisibility()
    {
        if (ResizeGripsLayer == null) return;
        ResizeGripsLayer.Visibility = (!_isFullscreen && !_isWindowShade && WindowState == WindowState.Normal)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void InitVisualizerBars()
    {
        VisualizerPanel.Children.Clear();
        for (int i = 0; i < _vizBars.Length; i++)
        {
            var bar = new Border
            {
                Width = 5,
                Height = 6,
                Margin = new Thickness(2.5, 0, 2.5, 0),
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush(
                    Color.FromRgb(139, 92, 246),
                    Color.FromRgb(249, 115, 22),
                    90)
            };
            _vizBars[i] = bar;
            VisualizerPanel.Children.Add(bar);
        }

        ShadeHVizPanel.Children.Clear();
        for (int i = 0; i < _shadeHVizBars.Length; i++)
        {
            var bar = new Border
            {
                Width = 3,
                Height = 4,
                Margin = new Thickness(1.2, 0, 1.2, 0),
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush(
                    Color.FromRgb(192, 132, 252),
                    Color.FromRgb(249, 115, 22),
                    90)
            };
            _shadeHVizBars[i] = bar;
            ShadeHVizPanel.Children.Add(bar);
        }

        ShadeVVizPanel.Children.Clear();
        for (int i = 0; i < _shadeVVizBars.Length; i++)
        {
            var bar = new Border
            {
                Width = 3.5,
                Height = 3,
                Margin = new Thickness(1.2, 0, 1.2, 0),
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush(
                    Color.FromRgb(192, 132, 252),
                    Color.FromRgb(249, 115, 22),
                    90)
            };
            _shadeVVizBars[i] = bar;
            ShadeVVizPanel.Children.Add(bar);
        }
    }

    private long _suppressSyncUntilTick;
    private long _lastHeartbeatTick;

    private void SuppressSyncForMs(int ms)
    {
        long target = Environment.TickCount64 + ms;
        if (target > _suppressSyncUntilTick) _suppressSyncUntilTick = target;
    }

    private void WireWatchTogetherEvents()
    {
        _watchTogether.OnStatusChanged += status => Dispatcher.BeginInvoke(() =>
        {
            var rolePrefix = _watchTogether.IsHost ? "◈ HOST • " : (_watchTogether.IsActive ? "◎ İZLEYİCİ • " : "◎ ");
            SyncBadgeText.Text = rolePrefix + status;
            SyncBadge.Visibility = _watchTogether.IsActive ? Visibility.Visible : Visibility.Collapsed;
        });
        _watchTogether.OnPeerConnected += () => Dispatcher.BeginInvoke(() =>
        {
            if (_watchTogether.IsHost && _mp != null && _hasLoadedMedia)
                BroadcastSyncIfActive("welcome", explicitPlaying: _mp.IsPlaying, forceTimeMs: Math.Max(0, _mp.Time));
        });
        _watchTogether.OnSyncRequested += () => Dispatcher.BeginInvoke(() =>
        {
            if (_watchTogether.IsHost && _mp != null && _hasLoadedMedia)
                BroadcastSyncIfActive("sync", explicitPlaying: _mp.IsPlaying, forceTimeMs: Math.Max(0, _mp.Time));
        });
        _watchTogether.OnRemoteSync += pkt => Dispatcher.BeginInvoke(() =>
        {
            // Strict Host-only authority: Host NEVER applies remote playback controls from Clients
            if (_mp == null || _watchTogether.IsHost) return;
            bool isSilentHeartbeat = string.Equals(pkt.Type, "heartbeat", StringComparison.OrdinalIgnoreCase);
            SuppressSyncForMs(1200);
            _suppressSyncBroadcast = true;
            try
            {
                if (!string.IsNullOrWhiteSpace(pkt.StreamUrl) &&
                    (pkt.StreamUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     pkt.StreamUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
                    !string.Equals(_currentMediaSource, pkt.StreamUrl, StringComparison.OrdinalIgnoreCase))
                {
                    SuppressSyncForMs(3000);
                    _pendingStartMs = Math.Max(0, pkt.TimeMs);
                    _ = OpenStreamUrlAsync(pkt.StreamUrl, overrideTitle: pkt.MediaTitle, addToPlaylistIfMissing: false);
                    ShowOsd($"◎ Host medyası açılıyor: {pkt.MediaTitle ?? "WatchTogether"}");
                    return;
                }
                bool changed = false;
                long targetMs = pkt.IsPlaying ? pkt.TimeMs + 160 : pkt.TimeMs;
                long driftMs = targetMs - _mp.Time;
                long absDrift = Math.Abs(driftMs);
                double baseRate = pkt.Rate > 0.2 ? pkt.Rate : 1.0;

                if (_hasLoadedMedia && pkt.TimeMs >= 0)
                {
                    if (absDrift > 1400 || (!isSilentHeartbeat && absDrift > 650))
                    {
                        _mp.Time = Math.Max(0, targetMs);
                        _playbackSpeed = baseRate;
                        _mp.SetRate((float)_playbackSpeed);
                        SpeedBtn.Content = $"{_playbackSpeed:0.##}x";
                        changed = true;
                    }
                    else if (pkt.IsPlaying && _mp.IsPlaying && absDrift >= 220)
                    {
                        // Smooth micro-speed catch-up without jarring rebuffer!
                        float nudge = driftMs > 0 ? 0.06f : -0.06f;
                        _mp.SetRate(Math.Clamp((float)baseRate + nudge, 0.5f, 2.5f));
                    }
                    else if (Math.Abs(_mp.Rate - (float)baseRate) > 0.01f)
                    {
                        _playbackSpeed = baseRate;
                        _mp.SetRate((float)_playbackSpeed);
                        SpeedBtn.Content = $"{_playbackSpeed:0.##}x";
                    }
                }
                if (pkt.IsPlaying && !_mp.IsPlaying)
                {
                    _mp.Play();
                    _mp.Mute = _isMuted;
                    changed = true;
                }
                else if (!pkt.IsPlaying && _mp.IsPlaying)
                {
                    _mp.Pause();
                    _mp.SetRate((float)baseRate);
                    changed = true;
                }
                if (!isSilentHeartbeat && changed)
                    ShowOsd($"◎ Host ile senkronize ({FormatTime(pkt.TimeMs)})");
            }
            finally { _suppressSyncBroadcast = false; }
        });
    }

    private bool IsWatchTogetherClientLocked(bool notify = true)
    {
        if (_watchTogether.IsActive && !_watchTogether.IsHost)
        {
            if (notify) ShowOsd("● Medya kontrolü Host cihazında (İzleyici Modu)");
            return true;
        }
        return false;
    }

    private void BroadcastSyncIfActive(string type, bool? explicitPlaying = null, long? forceTimeMs = null)
    {
        // Strict Host-only authority: ONLY Host broadcasts playback state!
        if (!_watchTogether.IsActive || !_watchTogether.IsHost || _mp == null) return;
        bool isMediaChange = type is "media" or "welcome" or "sync" or "heartbeat";
        if (!isMediaChange && (_suppressSyncBroadcast || Environment.TickCount64 < _suppressSyncUntilTick)) return;

        bool isPlaying = explicitPlaying ?? _mp.IsPlaying;
        long timeMs = forceTimeMs ?? Math.Max(0, _mp.Time);
        string? streamUrl = null;
        string? mediaTitle = _currentDisplayTitle;

        if (_isCurrentStream)
        {
            if (!string.IsNullOrWhiteSpace(_lastResolvedMediaUrl) &&
                (_lastResolvedMediaUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 _lastResolvedMediaUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                streamUrl = _lastResolvedMediaUrl;
            else if (!string.IsNullOrWhiteSpace(_currentMediaSource) &&
                (_currentMediaSource.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 _currentMediaSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                streamUrl = _currentMediaSource;
        }
        else if (!string.IsNullOrWhiteSpace(_currentFilePath) && File.Exists(_currentFilePath))
        {
            streamUrl = _watchTogether.SetHostedLocalMedia(_currentFilePath);
        }

        if (type != "heartbeat")
            PulseLogger.Info("WatchTogether", $"Host Broadcast type={type} playing={isPlaying} timeMs={timeMs} url={(streamUrl != null ? "YES" : "NO")}");
        _watchTogether.Broadcast(new SyncPacket(type, timeMs, isPlaying, _playbackSpeed, streamUrl, mediaTitle, _watchTogether.LocalSenderId));
    }

    private void LoadPulseBrandIcons()
    {
        try
        {
            var ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            if (File.Exists(ico))
                Icon = BitmapFrame.Create(new Uri(ico));
            var png = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.png");
            if (File.Exists(png))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 48;
                bmp.UriSource = new Uri(png);
                bmp.EndInit();
                bmp.Freeze();
                BrandLogoImg.Source = bmp;
                ShadeHLogoImg.Source = bmp;
            }
        }
        catch { }
    }

    private void ApplyLocalizedLabels()
    {
        WelcomeTitleText.Text = PlayerLocalization.T("drop.title");
        WelcomeSubText.Text = PlayerLocalization.T("drop.sub");
        WelcomeOpenBtn.Content = "▤ " + PlayerLocalization.T("btn.open");
        RecentHeaderText.Text = PlayerLocalization.T("lbl.recent");
        MusicSubText.Text = PlayerLocalization.T("lbl.music_mode");
        NextEpCancelBtn.Content = PlayerLocalization.T("btn.cancel");
        NextEpPlayBtn.Content = "▸ " + PlayerLocalization.T("btn.play_now");
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        PulseLogger.Info("Startup", "OnWindowLoaded entered (first frame ready)");
        Win11Dwm.ApplyDarkRounded(this);
        Win11Dwm.ForceBlackHwndTree(this);
        LoadPulseBrandIcons();
        ApplySubtitleStyle();
        ApplyAppearancePreferences();
        if (PresentationSource.FromVisual(this) is HwndSource src)
            src.AddHook(WndProc);
        PulseVersionBtn.Content = "v" + PlayerUpdateService.GetInstalledVersion();
        SyncShuffleRepeatUi();
        UpdateResizeGripsVisibility();
        UpdateResponsiveLayout();

        // Notify user once after an in-place upgrade (never pops on brand-new fresh empty install)
        var curPulseVer = PlayerUpdateService.GetInstalledVersion();
        var prevSeen = App.Settings.Data.LastSeenVersion ?? "";
        if (!string.IsNullOrEmpty(prevSeen) && !string.Equals(prevSeen, curPulseVer, StringComparison.OrdinalIgnoreCase))
        {
            App.Settings.Data.LastSeenVersion = curPulseVer;
            App.Settings.Save();
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                ShowOsd($"✦ Aether Pulse v{curPulseVer} yüklendi — Yenilikler için sürüm rozetine tıkla");
            });
        }
        else if (string.IsNullOrEmpty(prevSeen))
        {
            App.Settings.Data.LastSeenVersion = curPulseVer;
            App.Settings.Save();
        }

        // Populate recent history & saved playlists after first frame paint (never blocks startup!)
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            RefreshRecentList();
            RefreshSavedPlaylistsShelf();
        });

        await InitLibVlcAsync();

        if (!string.IsNullOrWhiteSpace(_initialRequest.FilePath))
        {
            PulseLogger.Info("MediaOpen", $"Opening initial arg: {_initialRequest.FilePath}");
            HandleExternalRequest(_initialRequest);
        }

        if (_pendingExternalRequest != null)
        {
            var queued = _pendingExternalRequest;
            _pendingExternalRequest = null;
            HandleExternalRequest(queued);
        }

        PulseLogger.Info("Startup", "Aether Pulse fully ready");
        // Background Setup-less GitHub update check (5s after launch, ETag 304)
        _ = Task.Delay(5000).ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = CheckPlayerUpdatesAsync(manual: false)));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_ERASEBKGND = 0x0014;
        const int WM_CTLCOLORSTATIC = 0x0138;
        const int WM_CTLCOLORDLG = 0x0136;
        const int WM_APPCOMMAND = 0x0319;
        if (msg == WM_ERASEBKGND)
        {
            if (Win11Dwm.HandleBlackEraseBkgnd(hwnd, wParam))
            {
                handled = true;
                return new IntPtr(1);
            }
        }
        if (msg == WM_CTLCOLORSTATIC || msg == WM_CTLCOLORDLG)
        {
            handled = true;
            return Win11Dwm.HandleCtlColorBlack(wParam);
        }
        if (msg == WM_APPCOMMAND)
        {
            int cmd = ((int)lParam >> 16) & 0xFFFF;
            switch (cmd)
            {
                case 14: // APPCOMMAND_MEDIA_PLAY_PAUSE
                    TogglePlayPause();
                    handled = true;
                    break;
                case 11: // APPCOMMAND_MEDIA_NEXTTRACK
                    NextBtn_Click(this, new RoutedEventArgs());
                    handled = true;
                    break;
                case 12: // APPCOMMAND_MEDIA_PREVIOUSTRACK
                    PrevBtn_Click(this, new RoutedEventArgs());
                    handled = true;
                    break;
                case 13: // APPCOMMAND_MEDIA_STOP
                    try { _mp?.Pause(); } catch { }
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private async Task InitLibVlcAsync()
    {
        try
        {
            var sw = Stopwatch.StartNew();
            if (App.LibVlcWarmupTask != null)
            {
                _libVlc = await App.LibVlcWarmupTask;
            }
            if (_libVlc == null)
            {
                _libVlc = await Task.Run(() =>
                {
                    LibVLCSharp.Shared.Core.Initialize();
                    return new LibVLC(
                        "--vout=direct3d11",
                        "--avcodec-hw=d3d11va",
                        "--avcodec-fast",
                        "--avcodec-threads=0",
                        "--drop-late-frames",
                        "--skip-frames",
                        "--no-video-title-show",
                        "--no-osd",
                        "--no-snapshot-preview",
                        "--no-lua",
                        "--no-stats",
                        "--no-media-library",
                        "--plugins-cache",
                        "--sub-autodetect-file",
                        "--file-caching=250",
                        "--network-caching=800");
                });
            }
            PulseLogger.Info("LibVLC", $"LibVLC awaited on UI in {sw.ElapsedMilliseconds}ms");
            int savedVol = Math.Clamp(App.Settings.Data.LastVolume, 0, 200);
            bool savedMute = App.Settings.Data.IsMuted;
            _mp = new LibVLCSharp.Shared.MediaPlayer(_libVlc)
            {
                Volume = savedVol,
                Mute = savedMute,
                EnableMouseInput = false,
                EnableKeyInput = false
            };
            _initializingVolume = true;
            VolumeSlider.Value = savedVol;
            SyncShadeVolumeSliders(savedVol, savedVol > 100);
            VolPctText.Text = $"%{savedVol}";
            SetMuteIcons((savedMute || savedVol == 0) ? "×" : "♫");
            _initializingVolume = false;

            _equalizer = new Equalizer();
            SyncEqualizerObjectFromSettings();
            VideoView.MediaPlayer = _mp;

            _mp.Vout += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                Win11Dwm.ForceBlackHwndTree(this);
                EnsureOverlayAboveVideo();
            });
            _mp.Playing += (_, _) => Dispatcher.BeginInvoke(OnMediaPlaying);
            _mp.Paused += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                SetPlayIcons("▸");
                Win11Dwm.PreventSystemSleep(false, false);
            });
            _mp.Stopped += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                SetPlayIcons("▸");
                Win11Dwm.PreventSystemSleep(false, false);
            });
            _mp.EndReached += (_, _) => _ = Task.Delay(70).ContinueWith(_ => Dispatcher.BeginInvoke(OnMediaEnded));
            _mp.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                SetPlayIcons("▸");
                PulseLogger.Error("Playback", $"EncounteredError on source={_currentMediaSource}");
                ShowOsd("! Medya veya yayın akışı oynatılamadı — bağlantıyı kontrol edin.");
                ShowControlsTemporarily();
            });
            _mp.LengthChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                RefreshChapterCache();
                DrawChapterMarkers();
            });

            _libVlcReady = true;
            _uiTimer.Start();
            Win11Dwm.ForceBlackHwndTree(this);
            PulseLogger.Info("LibVLC", $"MediaPlayer attached (vol={savedVol}, mute={savedMute})");
        }
        catch (Exception ex)
        {
            App.LogCrash("InitLibVlcAsync", ex);
            MessageBox.Show($"Medya motoru başlatılamadı:\n{ex.Message}", "Aether Pulse", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void HandleExternalRequest(PlayerLaunchRequest req)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (string.IsNullOrWhiteSpace(req.FilePath)) return;
        if (!_libVlcReady)
        {
            _pendingExternalRequest = req;
            return;
        }

        if (Uri.TryCreate(req.FilePath.Trim(), UriKind.Absolute, out var streamUri) &&
            streamUri.Scheme is "http" or "https" or "rtsp" or "rtmp" or "mms")
        {
            string streamUrl = req.FilePath.Trim();
            if (req.Enqueue && _hasLoadedMedia)
            {
                if (!_playlist.Any(p => string.Equals(p.Source, streamUrl, StringComparison.OrdinalIgnoreCase)))
                {
                    _playlist.Add(new PlaylistEntry { Source = streamUrl, Title = req.Title ?? streamUri.Host, IsStream = true });
                    RefreshPlaylistUi();
                    ShowOsd($"☰ Listeye eklendi: {req.Title ?? streamUri.Host}");
                }
                return;
            }
            _ = OpenStreamUrlAsync(streamUrl, req.Title);
            return;
        }

        if (PlaylistManagerService.IsPlaylistFile(req.FilePath) && File.Exists(req.FilePath))
        {
            ImportAndPlayPlaylistFile(req.FilePath);
            return;
        }
        if (Directory.Exists(req.FilePath))
        {
            ImportAndPlayFolder(req.FilePath);
            return;
        }
        if (!File.Exists(req.FilePath)) return;

        if (req.Enqueue && _hasLoadedMedia)
        {
            if (!_playlist.Any(p => string.Equals(p.Source, req.FilePath, StringComparison.OrdinalIgnoreCase)))
            {
                _playlist.Add(new PlaylistEntry
                {
                    Source = req.FilePath,
                    Title = System.IO.Path.GetFileNameWithoutExtension(req.FilePath),
                    IsStream = false
                });
                RefreshPlaylistUi();
                ShowOsd($"☰ Listeye eklendi: {System.IO.Path.GetFileName(req.FilePath)}");
            }
            return;
        }
        OpenMediaFile(req.FilePath, req.StartSeconds, req.SubtitlePath, req.Title);
    }

    private void OpenMediaFile(string filePath, double explicitStartSec = 0, string? subtitlePath = null, string? customTitle = null, bool preservePlaylist = false)
    {
        if (_libVlc == null || _mp == null || !File.Exists(filePath)) return;

        Interlocked.Increment(ref _streamResolveRequestId);
        Interlocked.Increment(ref _playbackOpId);
        SaveCurrentPosition();
        CancelNextEpCountdown();
        _abStartMs = -1;
        _abEndMs = -1;
        AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        _dualSub.Clear();
        _dualSubEnabled = true;
        DualSubtitleBorder.Visibility = Visibility.Collapsed;
        _thumbService.ClearCache();
        _hoverReqSeq++;
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        HoverPreviewImg.Source = null;
        HoverPreviewImg.Visibility = Visibility.Collapsed;
        _lyrics.Clear();
        _appliedFolderPrefs = false;
        _activeSkipChapter = null;
        _cachedChapters = null;
        _introDismissedForCurrentMedia = false;
        SkipChapterPanel.Visibility = Visibility.Collapsed;
        MusicLyricCurrent.Visibility = Visibility.Collapsed;
        MusicLyricNext.Visibility = Visibility.Collapsed;

        _currentFilePath = System.IO.Path.GetFullPath(filePath);
        _currentMediaSource = _currentFilePath;
        _isCurrentStream = false;
        App.ResumeDb.IncrementPlayCount(_currentFilePath, customTitle ?? System.IO.Path.GetFileNameWithoutExtension(_currentFilePath));
        _hasLoadedMedia = true;
        _lastResolvedMediaUrl = "";
        _lastResolvedAudioSlaveUrl = null;
        _currentDisplayTitle = !string.IsNullOrWhiteSpace(customTitle)
            ? customTitle
            : System.IO.Path.GetFileNameWithoutExtension(_currentFilePath);

        Title = $"{_currentDisplayTitle} — Aether Pulse";
        TitleText.Text = _currentDisplayTitle;
        WelcomeOverlay.Visibility = Visibility.Collapsed;

        bool isAudio = EpisodeDetector.IsAudioFile(_currentFilePath);
        _isAudioMode = isAudio;
        MusicModeOverlay.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        SetMusicTitleAndArtist(_currentDisplayTitle, null);
        SetAlbumCoverBrush(null);
        if (isAudio)
        {
            SetMusicFormatText(System.IO.Path.GetExtension(_currentFilePath).TrimStart('.').ToUpperInvariant() + " AUDIO");
            var embeddedBmp = PlaylistManagerService.TryExtractEmbeddedCoverArt(_currentFilePath);
            if (embeddedBmp != null)
                SetAlbumCoverBrush(embeddedBmp);
            else
                TryLoadFolderAlbumArt(_currentFilePath);
            _lyrics.TryLoadForAudio(_currentFilePath);
        }
        if (_isSidebarMode && isAudio && PlaylistDrawer.Visibility != Visibility.Visible)
            PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();

        // Preserve user's active/saved playlist when playing a track already in the queue; otherwise auto-scan folder
        bool alreadyInList = _playlist.Any(p => string.Equals(p.Source, _currentFilePath, StringComparison.OrdinalIgnoreCase));
        if (!preservePlaylist && !alreadyInList && string.IsNullOrEmpty(_activePlaylistName))
        {
            var targetForList = _currentFilePath;
            _playlist.Clear();
            _playlist.Add(new PlaylistEntry { Source = targetForList, Title = _currentDisplayTitle, IsStream = false });
            _ = Task.Run(() => EpisodeDetector.GetFolderPlaylist(targetForList)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!string.Equals(_currentFilePath, targetForList, StringComparison.OrdinalIgnoreCase)) return;
                        _playlist.Clear();
                        foreach (var f in t.Result)
                            _playlist.Add(new PlaylistEntry { Source = f, Title = System.IO.Path.GetFileNameWithoutExtension(f), IsStream = false });
                        RefreshSavedPlaylistsShelf();
                        RefreshPlaylistUi();
                        UpdateMusicQueueBadge();
                    });
                }
            });
        }
        else if (!alreadyInList)
        {
            _playlist.Add(new PlaylistEntry { Source = _currentFilePath, Title = _currentDisplayTitle, IsStream = false });
        }
        RefreshSavedPlaylistsShelf();
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();
        RefreshBookmarksUi();

        // Resume from explicit start or SQLite saved timestamp (audio tracks start from 0 unless explicit)
        _pendingStartMs = explicitStartSec > 0
            ? (long)(explicitStartSec * 1000)
            : (App.Settings.Data.AutoResumePlayback && !isAudio ? App.ResumeDb.GetSavedPositionMs(_currentFilePath) : 0);
        _pendingSubtitlePath = subtitlePath;

        bool needColorFilter = HasActiveColorAdjustments();
        _colorFilterPipelineActive = needColorFilter;

        _currentMedia?.Dispose();
        _currentMedia = new Media(_libVlc, new Uri(_currentFilePath));
        if (App.Settings.Data.NormalizeAudio)
        {
            _currentMedia.AddOption(":audio-filter=normvol");
            _currentMedia.AddOption(":norm-max-level=2.0");
        }
        if (!_isAudioMode && App.Settings.Data.VideoDeinterlace)
        {
            _currentMedia.AddOption(":deinterlace=1");
            _currentMedia.AddOption(":deinterlace-mode=yadif");
        }
        if (needColorFilter)
        {
            _currentMedia.AddOption(":avcodec-hw=none");
            _currentMedia.AddOption(":video-filter=adjust");
        }
        _videoRotationDeg = 0;
        _videoZoom = 1.0;
        _videoRotationDeg = 0;
        _videoZoom = 1.0;
        SeekSlider.Value = 0;
        _syncingShadeControls = true;
        try { ShadeHSeekSlider.Value = 0; ShadeVSeekSlider.Value = 0; }
        finally { _syncingShadeControls = false; }
        SetDisplayTime(0, 0);
        _mp.Scale = 0f;
        _mp.AspectRatio = null;
        _mp.CropGeometry = null;
        Interlocked.Increment(ref _playbackOpId);
        _mp.Play(_currentMedia);
        _mp.SetRate((float)_playbackSpeed);
        if (_watchTogether.IsActive && _watchTogether.IsHost)
        {
            SuppressSyncForMs(1800);
            BroadcastSyncIfActive("media", explicitPlaying: true, forceTimeMs: 0);
        }
        if (WindowState != WindowState.Minimized)
        {
            Win11Dwm.ForceBlackHwndTree(this);
            EnsureOverlayAboveVideo();
            ShowControlsTemporarily();
        }
    }

    private async Task OpenStreamUrlAsync(string rawUrl, string? overrideTitle = null, bool addToPlaylistIfMissing = true)
    {
        if (_libVlc == null || _mp == null || string.IsNullOrWhiteSpace(rawUrl)) return;
        var requestId = Interlocked.Increment(ref _streamResolveRequestId);
        ShowOsd("◎ Yayın çözümleniyor...");
        var res = await StreamResolverService.ResolveAsync(rawUrl, status => Dispatcher.BeginInvoke(() =>
        {
            if (requestId == Volatile.Read(ref _streamResolveRequestId)) ShowOsd(status);
        }));
        if (requestId != Volatile.Read(ref _streamResolveRequestId)) return;
        if (!res.Ok)
        {
            ShowOsd("! " + res.Error);
            ShowControlsTemporarily();
            if (!string.IsNullOrWhiteSpace(res.FallbackWebUrl))
            {
                var openWeb = MessageBox.Show(
                    res.Error + "\n\nResmi Spotify Web Oynatıcısında açmak ister misiniz?",
                    "Aether Pulse — DRM Korumalı Podcast",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (openWeb == MessageBoxResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo(res.FallbackWebUrl) { UseShellExecute = true }); } catch { }
                }
            }
            return;
        }

        SaveCurrentPosition();
        CancelNextEpCountdown();
        _abStartMs = -1;
        _abEndMs = -1;
        AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        _dualSub.Clear();
        DualSubtitleBorder.Visibility = Visibility.Collapsed;
        _thumbService.ClearCache();
        _hoverReqSeq++;
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        HoverPreviewImg.Source = null;
        HoverPreviewImg.Visibility = Visibility.Collapsed;
        _lyrics.Clear();
        _cachedChapters = null;
        _chaptersFetchedForCurrentMedia = false;
        _introDismissedForCurrentMedia = false;
        _lastAutoSkippedChapterStartMs = -1;
        _activeSkipChapter = null;
        SkipChapterPanel.Visibility = Visibility.Collapsed;

        _currentFilePath = "";
        _currentMediaSource = rawUrl.Trim();
        _isCurrentStream = true;
        _hasLoadedMedia = true;
        _lastResolvedMediaUrl = res.MediaUrl;
        _lastResolvedAudioSlaveUrl = res.AudioSlaveUrl;
        _currentDisplayTitle = !string.IsNullOrWhiteSpace(overrideTitle)
            ? overrideTitle
            : (string.IsNullOrWhiteSpace(res.Title) ? "Canlı Yayın" : res.Title);

        Title = $"{_currentDisplayTitle} — Aether Pulse";
        TitleText.Text = _currentDisplayTitle;
        WelcomeOverlay.Visibility = Visibility.Collapsed;

        _isAudioMode = res.IsAudioOnly;
        MusicModeOverlay.Visibility = res.IsAudioOnly ? Visibility.Visible : Visibility.Collapsed;
        SetMusicTitleAndArtist(_currentDisplayTitle, null);
        SetAlbumCoverBrush(null);
        if (res.IsAudioOnly)
            SetMusicFormatText("ONLINE AUDIO");
        if (_isSidebarMode && res.IsAudioOnly && PlaylistDrawer.Visibility != Visibility.Visible)
            PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();

        if (addToPlaylistIfMissing && !_playlist.Any(p => string.Equals(p.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase)))
        {
            _playlist.Add(new PlaylistEntry { Source = _currentMediaSource, Title = _currentDisplayTitle, IsStream = true });
        }
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();

        bool needColorFilter = HasActiveColorAdjustments() && !res.IsAudioOnly;
        _colorFilterPipelineActive = needColorFilter;

        _currentMedia?.Dispose();
        // CRITICAL: Use FromType.FromLocation so %-encoded YouTube/HLS signatures are NEVER mangled by Uri!
        _currentMedia = new Media(_libVlc, res.MediaUrl, FromType.FromLocation);
        bool isLanSync = res.MediaUrl.Contains(":47821/media", StringComparison.OrdinalIgnoreCase);
        _currentMedia.AddOption(isLanSync ? ":network-caching=180" : ":network-caching=900");
        _currentMedia.AddOption(":http-reconnect=true");
        if (!string.IsNullOrWhiteSpace(res.AudioSlaveUrl))
            _currentMedia.AddOption($":input-slave={res.AudioSlaveUrl}");
        if (needColorFilter)
        {
            _currentMedia.AddOption(":avcodec-hw=none");
            _currentMedia.AddOption(":video-filter=adjust");
        }

        _videoRotationDeg = 0;
        _videoZoom = 1.0;
        SeekSlider.Value = 0;
        _syncingShadeControls = true;
        try { ShadeHSeekSlider.Value = 0; ShadeVSeekSlider.Value = 0; }
        finally { _syncingShadeControls = false; }
        SetDisplayTime(0, 0);
        _mp.Scale = 0f;
        _mp.AspectRatio = null;
        _mp.CropGeometry = null;
        Interlocked.Increment(ref _playbackOpId);
        _mp.Play(_currentMedia);
        _mp.SetRate((float)_playbackSpeed);
        if (_watchTogether.IsActive && _watchTogether.IsHost)
        {
            SuppressSyncForMs(1800);
            BroadcastSyncIfActive("media", explicitPlaying: true, forceTimeMs: 0);
        }
        if (WindowState != WindowState.Minimized)
        {
            Win11Dwm.ForceBlackHwndTree(this);
            EnsureOverlayAboveVideo();
            ShowControlsTemporarily();
        }
        ShowOsd($"▸ Yayın açıldı: {_currentDisplayTitle}");
    }

    private void PlayPlaylistEntry(PlaylistEntry entry)
    {
        if (entry.IsStream || entry.Source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || entry.Source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            _ = OpenStreamUrlAsync(entry.Source, entry.DisplayTitle, addToPlaylistIfMissing: false);
        else if (File.Exists(entry.Source))
            OpenMediaFile(entry.Source, customTitle: entry.Title, preservePlaylist: true);
        else
            ShowOsd($"! Dosya bulunamadı: {entry.DisplayTitle}");
    }

    private void OnMediaPlaying()
    {
        SetPlayIcons("‖");
        if (_mp == null) return;
        // Prevent Windows screen-off / sleep during video playback (keep system awake for music)
        Win11Dwm.PreventSystemSleep(keepDisplayOn: !_isAudioMode, keepSystemAwake: true);

        // Re-apply persisted volume, mute, equalizer, and color studio now that LibVLC's aout/vout exist!
        _isMuted = App.Settings.Data.IsMuted;
        void ApplySavedAudioAndColor()
        {
            if (_mp == null) return;
            try
            {
                int vol = Math.Clamp(App.Settings.Data.LastVolume, 0, 200);
                _mp.Volume = vol;
                _mp.Mute = _isMuted;
                SetMuteIcons((_isMuted || vol == 0) ? "×" : "♫");
                if (_equalizer != null)
                {
                    if (App.Settings.Data.EqEnabled) _mp.SetEqualizer(_equalizer);
                    else _mp.UnsetEqualizer();
                }
                if (_colorFilterPipelineActive && HasActiveColorAdjustments())
                {
                    _mp.SetAdjustInt(VideoAdjustOption.Enable, 1);
                    _mp.SetAdjustFloat(VideoAdjustOption.Brightness, (float)_colorBrightness);
                    _mp.SetAdjustFloat(VideoAdjustOption.Contrast, (float)_colorContrast);
                    _mp.SetAdjustFloat(VideoAdjustOption.Saturation, (float)_colorSaturation);
                    _mp.SetAdjustFloat(VideoAdjustOption.Gamma, (float)_colorGamma);
                }
            }
            catch { }
        }
        ApplySavedAudioAndColor();
        _ = Task.Delay(200).ContinueWith(_ => Dispatcher.BeginInvoke(ApplySavedAudioAndColor));
        _ = Task.Delay(600).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (_mp != null) _mp.Mute = _isMuted; }));

        if (_pendingStartMs > 0)
        {
            long target = _pendingStartMs;
            _pendingStartMs = 0;
            _mp.Time = target;
            if (target >= 5000)
                ShowOsd($"↻ Kaldığı yerden devam: {FormatTime(target)}");
        }

        if (!string.IsNullOrWhiteSpace(_pendingSubtitlePath) && File.Exists(_pendingSubtitlePath))
        {
            try
            {
                var safeSub = SubtitleOverlayService.EnsureUtf8SubtitleCopy(_pendingSubtitlePath);
                _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(safeSub).AbsoluteUri, true);
            }
            catch { }
            _pendingSubtitlePath = null;
        }

        // Update badge with resolution/codec info & audio metadata
        try
        {
            uint w = 0, h = 0;
            _mp.Size(0, ref w, ref h);
            if (w > 0 && h > 0)
            {
                MediaInfoText.Text = $"{w}×{h}";
                MediaInfoBadge.Visibility = Visibility.Visible;
            }
            else if (_isAudioMode || (!string.IsNullOrEmpty(_currentFilePath) && EpisodeDetector.IsAudioFile(_currentFilePath)))
            {
                var ext = !string.IsNullOrEmpty(_currentFilePath)
                    ? System.IO.Path.GetExtension(_currentFilePath).TrimStart('.').ToUpperInvariant()
                    : "STREAM";
                string extra = "";
                try
                {
                    var aTrack = _currentMedia?.Tracks?.FirstOrDefault(t => t.TrackType == TrackType.Audio);
                    if (aTrack != null)
                    {
                        var parts = new List<string>();
                        if (aTrack.Value.Data.Audio.Rate > 0) parts.Add($"{aTrack.Value.Data.Audio.Rate / 1000.0:0.#} kHz");
                        if (aTrack.Value.Bitrate > 0) parts.Add($"{aTrack.Value.Bitrate / 1000} kbps");
                        if (parts.Count > 0) extra = " • " + string.Join(" • ", parts);
                    }
                }
                catch { }
                SetMusicFormatText($"{ext}{extra}");
                MediaInfoText.Text = ext;
                MediaInfoBadge.Visibility = ActualWidth >= 480 ? Visibility.Visible : Visibility.Collapsed;
                LoadEmbeddedMusicMetadata();
            }
        }
        catch { }

        // Apply per-folder remembered audio/subtitle language preference once per file
        if (!_appliedFolderPrefs && !string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
        {
            _appliedFolderPrefs = true;
            ApplyRememberedFolderTracks();
        }

        RefreshChapterCache();
        DrawChapterMarkers();
        if (WindowState != WindowState.Minimized)
        {
            Win11Dwm.ForceBlackHwndTree(this);
            EnsureOverlayAboveVideo();
            _ = Task.Delay(140).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (WindowState != WindowState.Minimized)
                {
                    Win11Dwm.ForceBlackHwndTree(this);
                    EnsureOverlayAboveVideo();
                }
            }));
            ShowControlsTemporarily();
        }
    }

    private void RefreshChapterCache()
    {
        if (_mp == null) { _cachedChapters = null; return; }
        try { _cachedChapters = _mp.FullChapterDescriptions(-1); }
        catch { _cachedChapters = null; }
    }

    private void ApplyRememberedFolderTracks()
    {
        if (_mp == null) return;
        var pref = App.ResumeDb.GetFolderTrackPref(_currentFilePath);
        if (pref == null) return;
        try
        {
            if (!string.IsNullOrWhiteSpace(pref.AudioTrackName))
            {
                var aTracks = _mp.AudioTrackDescription;
                var match = aTracks?.FirstOrDefault(t => string.Equals(t.Name, pref.AudioTrackName, StringComparison.OrdinalIgnoreCase));
                if (match != null && match.Value.Id != _mp.AudioTrack)
                    _mp.SetAudioTrack(match.Value.Id);
            }
            if (!string.IsNullOrWhiteSpace(pref.SubTrackName))
            {
                var sTracks = _mp.SpuDescription;
                var match = sTracks?.FirstOrDefault(t => string.Equals(t.Name, pref.SubTrackName, StringComparison.OrdinalIgnoreCase));
                if (match != null && match.Value.Id != _mp.Spu)
                    _mp.SetSpu(match.Value.Id);
            }
        }
        catch { }
    }

    private void LoadEmbeddedMusicMetadata()
    {
        if (_currentMedia == null) return;
        try
        {
            var artist = _currentMedia.Meta(MetadataType.Artist);
            var album = _currentMedia.Meta(MetadataType.Album);
            if (!string.IsNullOrWhiteSpace(artist))
            {
                var line = !string.IsNullOrWhiteSpace(album) ? $"{artist}  •  {album}" : artist;
                SetMusicTitleAndArtist(_currentDisplayTitle, line);
            }

            if (_currentCoverArt == null)
            {
                var artUrl = _currentMedia.Meta(MetadataType.ArtworkURL);
                if (!string.IsNullOrWhiteSpace(artUrl) && Uri.TryCreate(artUrl, UriKind.Absolute, out var uri) && uri.IsFile && File.Exists(uri.LocalPath))
                    SetAlbumCoverImage(uri.LocalPath);
            }
        }
        catch { }
    }

    private void SetPlayIcons(string glyph)
    {
        var vec = glyph == "‖" ? "\uE769" : (glyph == "▸" ? "\uE768" : glyph);
        PlayPauseBtn.Content = vec;
        if (ShadeHPlayBtn != null) ShadeHPlayBtn.Content = vec;
        if (ShadeVPlayBtn != null) ShadeVPlayBtn.Content = vec;
        RefreshIntroSkipToggleUi();
    }

    private void SetMuteIcons(string glyph)
    {
        var vec = glyph == "×" ? "\uE74F" : (glyph == "♫" ? "\uE767" : glyph);
        MuteBtn.Content = vec;
        if (ShadeHMuteBtn != null) ShadeHMuteBtn.Content = vec;
        if (ShadeVMuteBtn != null) ShadeVMuteBtn.Content = vec;
    }

    private void SyncShadeVolumeSliders(double val, bool isBoost)
    {
        _syncingShadeControls = true;
        try
        {
            var fg = isBoost
                ? new SolidColorBrush(Color.FromRgb(249, 115, 22))
                : new SolidColorBrush(Color.FromRgb(192, 132, 252));
            if (ShadeHVolSlider != null)
            {
                ShadeHVolSlider.Value = val;
                ShadeHVolSlider.Foreground = fg;
            }
            if (ShadeVVolSlider != null)
            {
                ShadeVVolSlider.Value = val;
                ShadeVVolSlider.Foreground = fg;
            }
        }
        finally { _syncingShadeControls = false; }
    }

    private CancellationTokenSource? _recommendCts;
    private string _lastRecommendKey = "";
    private SongRecommendation? _activePreviewRec;
    private string _prePreviewSource = "";
    private long _prePreviewTimeMs;
    private bool _prePreviewWasStream;

    private void SetMusicTitleAndArtist(string title, string? artistLine)
    {
        MusicTitleText.Text = title;
        MusicMiniTitleText.Text = title;
        bool hasArtist = !string.IsNullOrWhiteSpace(artistLine);
        MusicArtistText.Text = artistLine ?? "";
        MusicArtistText.Visibility = hasArtist ? Visibility.Visible : Visibility.Collapsed;
        MusicMiniArtistText.Text = artistLine ?? "";
        MusicMiniArtistText.Visibility = hasArtist ? Visibility.Visible : Visibility.Collapsed;

        string shadeTitle = string.IsNullOrWhiteSpace(title)
            ? "Aether Pulse"
            : (hasArtist ? $"{title}  —  {artistLine}" : title);
        if (ShadeHTitleText != null) ShadeHTitleText.Text = shadeTitle;
        if (ShadeVCoverFrame != null) ShadeVCoverFrame.ToolTip = shadeTitle;

        if (string.IsNullOrWhiteSpace(title))
        {
            _recommendCts?.Cancel();
            _lastRecommendKey = "";
            if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
            return;
        }

        if (_isAudioMode)
            _ = RefreshLiveSongRecommendationsAsync(title, artistLine);
    }

    private async Task RefreshLiveSongRecommendationsAsync(string title, string? artistLine, bool force = false, bool shuffle = false)
    {
        var key = $"{title}|{artistLine}";
        if (!force && !shuffle && string.Equals(key, _lastRecommendKey, StringComparison.OrdinalIgnoreCase))
            return;
        _lastRecommendKey = key;

        _recommendCts?.Cancel();
        _recommendCts = new CancellationTokenSource();
        var ct = _recommendCts.Token;

        try
        {
            if (!shuffle) await Task.Delay(300, ct);
            var recs = await SongRecommendationService.GetRecommendationsAsync(title, artistLine, shuffle, ct);
            if (ct.IsCancellationRequested) return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || MusicRecommendWrap == null || MusicRecommendBorder == null) return;
                MusicRecommendWrap.Children.Clear();
                if (recs.Count == 0 || !_isAudioMode || _isSidebarMode || _isWindowShade || ActualHeight < 420)
                {
                    MusicRecommendBorder.Visibility = Visibility.Collapsed;
                    return;
                }

                foreach (var rec in recs.Take(6))
                {
                    var card = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(220, 22, 23, 35)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(52, 192, 132, 252)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(11),
                        Padding = new Thickness(8, 7, 8, 7),
                        Margin = new Thickness(4),
                        Cursor = Cursors.Hand
                    };
                    card.MouseEnter += (_, _) =>
                    {
                        card.Background = new SolidColorBrush(Color.FromArgb(235, 34, 30, 56));
                        card.BorderBrush = new SolidColorBrush(Color.FromArgb(135, 192, 132, 252));
                    };
                    card.MouseLeave += (_, _) =>
                    {
                        card.Background = new SolidColorBrush(Color.FromArgb(220, 22, 23, 35));
                        card.BorderBrush = new SolidColorBrush(Color.FromArgb(52, 192, 132, 252));
                    };

                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    // Album art thumbnail (36x36 rounded)
                    var artFrame = new Border
                    {
                        Width = 36,
                        Height = 36,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromArgb(65, 139, 92, 246)),
                        Margin = new Thickness(0, 0, 9, 0),
                        ClipToBounds = true,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (!string.IsNullOrWhiteSpace(rec.CoverUrl) && Uri.TryCreate(rec.CoverUrl, UriKind.Absolute, out var coverUri))
                    {
                        try
                        {
                            var img = new Image { Stretch = Stretch.UniformToFill };
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.UriSource = coverUri;
                            bi.DecodePixelWidth = 72;
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.EndInit();
                            img.Source = bi;
                            artFrame.Child = img;
                        }
                        catch { artFrame.Child = new TextBlock { Text = "♫", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
                    }
                    else
                    {
                        artFrame.Child = new TextBlock { Text = "♫", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    }
                    Grid.SetColumn(artFrame, 0);

                    // 2-line Title + Artist clickable block
                    var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                    infoStack.Children.Add(new TextBlock
                    {
                        Text = rec.Title,
                        Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    if (!string.IsNullOrWhiteSpace(rec.Artist))
                    {
                        infoStack.Children.Add(new TextBlock
                        {
                            Text = rec.Artist,
                            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                            FontSize = 10,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Margin = new Thickness(0, 1, 0, 0)
                        });
                    }
                    infoStack.ToolTip = $"{rec.DisplayLabel}\nTıkla: YouTube'da aç";
                    infoStack.MouseLeftButtonUp += (_, me) => { me.Handled = true; OpenExternalUrl(rec.YouTubeUrl); };
                    artFrame.MouseLeftButtonUp += (_, me) => { me.Handled = true; OpenExternalUrl(rec.YouTubeUrl); };
                    Grid.SetColumn(infoStack, 1);

                    // Rounded Pill Mini-Buttons: Preview, YT, SP
                    Button MakeMiniPill(string text, string tip, Color bg, Color fg)
                    {
                        var b = new Button
                        {
                            Content = text,
                            ToolTip = tip,
                            Style = (Style)FindResource("PillBtn"),
                            Background = new SolidColorBrush(bg),
                            Foreground = new SolidColorBrush(fg),
                            BorderThickness = new Thickness(0),
                            FontSize = 9.5,
                            FontWeight = FontWeights.Bold,
                            Padding = new Thickness(6, 3, 6, 3),
                            Margin = new Thickness(3, 0, 0, 0),
                            MinWidth = 24,
                            Cursor = Cursors.Hand
                        };
                        return b;
                    }

                    var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var capturedRec = rec;

                    if (!string.IsNullOrWhiteSpace(rec.PreviewUrl))
                    {
                        var pvBtn = MakeMiniPill("▸", $"Pulse içinde 30 sn önizleme dinle: {rec.DisplayLabel}", Color.FromArgb(110, 139, 92, 246), Colors.White);
                        pvBtn.Click += (_, _) => StartRecommendationPreview(capturedRec);
                        btns.Children.Add(pvBtn);
                    }

                    var ytBtn = MakeMiniPill("YT", $"YouTube'da aç: {rec.DisplayLabel}", Color.FromArgb(110, 220, 38, 38), Color.FromRgb(254, 226, 226));
                    ytBtn.Click += (_, _) => OpenExternalUrl(capturedRec.YouTubeUrl);
                    btns.Children.Add(ytBtn);

                    var spBtn = MakeMiniPill("SP", $"Spotify'da aç: {rec.DisplayLabel}", Color.FromArgb(110, 16, 185, 129), Color.FromRgb(209, 250, 229));
                    spBtn.Click += (_, _) => OpenExternalUrl(capturedRec.SpotifyUrl);
                    btns.Children.Add(spBtn);

                    Grid.SetColumn(btns, 2);

                    grid.Children.Add(artFrame);
                    grid.Children.Add(infoStack);
                    grid.Children.Add(btns);
                    card.Child = grid;
                    MusicRecommendWrap.Children.Add(card);
                }
                if (_activePreviewRec == null)
                    MusicRecommendBorder.Visibility = Visibility.Visible;
            });
        }
        catch { }
    }

    private void StartRecommendationPreview(SongRecommendation rec)
    {
        if (string.IsNullOrWhiteSpace(rec.PreviewUrl)) return;
        // Save the user's current track so they can return with 1 click!
        if (_activePreviewRec == null && !string.IsNullOrWhiteSpace(_currentMediaSource))
        {
            _prePreviewSource = _currentMediaSource;
            _prePreviewWasStream = _isCurrentStream;
            _prePreviewTimeMs = _mp != null ? Math.Max(0, _mp.Time) : 0;
        }
        _activePreviewRec = rec;
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionLabel != null) PreviewActionLabel.Text = $"♫ Önizleme: {rec.DisplayLabel}";
        if (PreviewReturnBtn != null) PreviewReturnBtn.Visibility = string.IsNullOrWhiteSpace(_prePreviewSource) ? Visibility.Collapsed : Visibility.Visible;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Visible;
        _ = OpenStreamUrlAsync(rec.PreviewUrl, $"{rec.DisplayLabel} (Önizleme)", addToPlaylistIfMissing: false);
    }

    private void PreviewOpenYtBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activePreviewRec != null) OpenExternalUrl(_activePreviewRec.YouTubeUrl);
    }

    private void PreviewOpenSpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activePreviewRec != null) OpenExternalUrl(_activePreviewRec.SpotifyUrl);
    }

    private void PreviewReturnBtn_Click(object sender, RoutedEventArgs e)
    {
        var backSrc = _prePreviewSource;
        var wasStream = _prePreviewWasStream;
        var backMs = _prePreviewTimeMs;
        _activePreviewRec = null;
        _prePreviewSource = "";
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(backSrc)) return;
        _pendingStartMs = backMs;
        if (wasStream) _ = OpenStreamUrlAsync(backSrc, addToPlaylistIfMissing: false);
        else if (File.Exists(backSrc)) OpenMediaFile(backSrc, preservePlaylist: true);
    }

    private void MusicRecommendToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (MusicRecommendBorder == null) return;
        if (MusicRecommendBorder.Visibility == Visibility.Visible)
        {
            MusicRecommendBorder.Visibility = Visibility.Collapsed;
            return;
        }
        if (!string.IsNullOrWhiteSpace(MusicTitleText.Text))
        {
            ShowOsd("✦ Benzer şarkılar aranıyor...");
            _ = RefreshLiveSongRecommendationsAsync(MusicTitleText.Text, MusicArtistText.Text, force: true, shuffle: false);
        }
    }

    private void MusicRecommendRefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(MusicTitleText.Text))
        {
            ShowOsd("↻ Farklı benzer şarkılar getiriliyor...");
            _ = RefreshLiveSongRecommendationsAsync(MusicTitleText.Text, MusicArtistText.Text, force: true, shuffle: true);
        }
    }

    private void MusicRecommendCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
    }

    private static void OpenExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            var aetherExe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherBrowser", "Aether.exe");
            if (File.Exists(aetherExe))
            {
                Process.Start(new ProcessStartInfo(aetherExe, $"\"{url}\"") { UseShellExecute = false });
                return;
            }
        }
        catch { }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private void SetMusicFormatText(string fmt)
    {
        MusicFormatText.Text = fmt;
        MusicMiniFormatText.Text = fmt;
    }

    private void SetAlbumCoverBrush(ImageSource? bmp)
    {
        _currentCoverArt = bmp;
        if (bmp != null)
        {
            ImageBrush MakeBrush()
            {
                var b = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
                RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
                return b;
            }

            MusicCoverArtLayer.Background = MakeBrush();
            MusicCoverArtLayer.Visibility = Visibility.Visible;
            MusicNoteFallback.Visibility = Visibility.Collapsed;

            MusicMiniCoverArtLayer.Background = MakeBrush();
            MusicMiniCoverArtLayer.Visibility = Visibility.Visible;
            MusicMiniNoteFallback.Visibility = Visibility.Collapsed;

            if (ShadeHCoverLayer != null)
            {
                ShadeHCoverLayer.Background = MakeBrush();
                ShadeHCoverLayer.Visibility = Visibility.Visible;
                ShadeHCoverFallback.Visibility = Visibility.Collapsed;
            }
            if (ShadeVCoverLayer != null)
            {
                ShadeVCoverLayer.Background = MakeBrush();
                ShadeVCoverLayer.Visibility = Visibility.Visible;
                ShadeVCoverFallback.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            MusicCoverArtLayer.Background = null;
            MusicCoverArtLayer.Visibility = Visibility.Collapsed;
            MusicNoteFallback.Visibility = Visibility.Visible;

            MusicMiniCoverArtLayer.Background = null;
            MusicMiniCoverArtLayer.Visibility = Visibility.Collapsed;
            MusicMiniNoteFallback.Visibility = Visibility.Visible;

            if (ShadeHCoverLayer != null)
            {
                ShadeHCoverLayer.Background = null;
                ShadeHCoverLayer.Visibility = Visibility.Collapsed;
                ShadeHCoverFallback.Visibility = Visibility.Visible;
            }
            if (ShadeVCoverLayer != null)
            {
                ShadeVCoverLayer.Background = null;
                ShadeVCoverLayer.Visibility = Visibility.Collapsed;
                ShadeVCoverFallback.Visibility = Visibility.Visible;
            }
        }
    }

    private void SetDisplayTime(long curMs, long lenMs)
    {
        string left = _showRemainingTime && lenMs > 0
            ? $"-{FormatTime(Math.Max(0, lenMs - curMs))}"
            : FormatTime(curMs);
        string right = FormatTime(lenMs);
        string combined = $"{left} / {right}";
        TimeText.Text = combined;
        if (CompactCurTimeText != null) CompactCurTimeText.Text = left;
        if (CompactTotalTimeText != null) CompactTotalTimeText.Text = right;
        if (ShadeHTimeText != null) ShadeHTimeText.Text = combined;
        if (ShadeVCurTimeText != null) ShadeVCurTimeText.Text = left;
        if (ShadeVTotalTimeText != null) ShadeVTotalTimeText.Text = right;
    }

    private void TryLoadFolderAlbumArt(string audioPath)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(audioPath);
            if (string.IsNullOrEmpty(dir)) return;
            string[] candidates = ["cover.jpg", "cover.png", "folder.jpg", "folder.png", "album.jpg", "front.jpg"];
            foreach (var name in candidates)
            {
                var p = System.IO.Path.Combine(dir, name);
                if (File.Exists(p)) { SetAlbumCoverImage(p); return; }
            }
        }
        catch { }
    }

    private void SetAlbumCoverImage(string imgPath)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 420;
            bmp.UriSource = new Uri(imgPath);
            bmp.EndInit();
            bmp.Freeze();
            SetAlbumCoverBrush(bmp);
        }
        catch { }
    }

    private PlaylistEntry? _pendingNextEntry;

    private void OnMediaEnded()
    {
        SetPlayIcons("▸");
        Win11Dwm.PreventSystemSleep(false, false);
        SaveCurrentPosition(forceFinished: true);
        ShowControlsTemporarily();

        if (_sleepAfterEpisode)
        {
            _sleepAfterEpisode = false;
            TriggerSleepAction();
            return;
        }

        // Repeat One mode: replay current media immediately
        if (_repeatMode == 1 && _hasLoadedMedia)
        {
            if (_isCurrentStream && !string.IsNullOrEmpty(_currentMediaSource))
                _ = OpenStreamUrlAsync(_currentMediaSource, _currentDisplayTitle, addToPlaylistIfMissing: false);
            else if (!string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
                OpenMediaFile(_currentFilePath, explicitStartSec: 0.01, preservePlaylist: true);
            return;
        }

        var next = GetNextPlaylistEntry(allowWrap: _repeatMode == 2);
        if (next == null) return;

        // Seamless instant auto-next for Music Mode (no 5-second video countdown delay!)
        if (_isAudioMode)
        {
            PlayPlaylistEntry(next);
            return;
        }

        _pendingNextEntry = next;
        _pendingNextEpPath = next.Source;
        _nextEpCountdown = 5;
        NextEpTitle.Text = next.DisplayTitle;
        NextEpHeader.Text = $"{PlayerLocalization.T("lbl.next_ep")} — {_nextEpCountdown}s";
        NextEpCard.Visibility = Visibility.Visible;
        _nextEpTimer.Start();
    }

    private PlaylistEntry? GetNextPlaylistEntry(bool allowWrap)
    {
        if (_playlist.Count == 0) return null;
        if (_shuffleEnabled && _playlist.Count > 1)
        {
            var candidates = _playlist.Where(e => !string.Equals(e.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase)).ToList();
            return candidates.Count > 0 ? candidates[_rng.Next(candidates.Count)] : _playlist[0];
        }
        int idx = _playlist.FindIndex(e => string.Equals(e.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < _playlist.Count) return _playlist[idx + 1];
        if (allowWrap && _playlist.Count > 0) return _playlist[0];
        return null;
    }

    private void OnNextEpTick(object? sender, EventArgs e)
    {
        _nextEpCountdown--;
        if (_nextEpCountdown <= 0)
        {
            var next = _pendingNextEntry;
            CancelNextEpCountdown();
            if (next != null) PlayPlaylistEntry(next);
            return;
        }
        NextEpHeader.Text = $"{PlayerLocalization.T("lbl.next_ep")} — {_nextEpCountdown}s";
    }

    private void CancelNextEpCountdown()
    {
        _nextEpTimer.Stop();
        _pendingNextEpPath = null;
        _pendingNextEntry = null;
        NextEpCard.Visibility = Visibility.Collapsed;
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        if (_mp == null || !_hasLoadedMedia) return;
        long len = _mp.Length;
        long cur = _mp.Time;

        if (!_isSeeking && !_isShadeSeeking && len > 0)
        {
            double sliderVal = Math.Clamp((double)cur / len * 1000.0, 0, 1000);
            SeekSlider.Value = sliderVal;
            if (_isWindowShade)
            {
                _syncingShadeControls = true;
                try
                {
                    if (WindowShadeHorizBar.IsVisible) ShadeHSeekSlider.Value = sliderVal;
                    if (WindowShadeVertBar.IsVisible) ShadeVSeekSlider.Value = sliderVal;
                }
                finally { _syncingShadeControls = false; }
            }
        }

        SetDisplayTime(cur, len);

        // A-B Loop check
        if (_abStartMs >= 0 && _abEndMs > _abStartMs && cur >= _abEndMs)
            _mp.Time = _abStartMs;

        // Dual Subtitle overlay sync
        if (_dualSub.HasSubtitles && _dualSubEnabled)
        {
            var line = _dualSub.GetTextAt(cur);
            if (!string.IsNullOrEmpty(line))
            {
                DualSubtitleText.Text = line;
                DualSubtitleBorder.Visibility = Visibility.Visible;
            }
            else
            {
                DualSubtitleBorder.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            DualSubtitleBorder.Visibility = Visibility.Collapsed;
        }

        // WindowShade Mini Spectrum Visualizer animation
        if (_isWindowShade && WindowShadeOverlay.IsVisible)
        {
            bool playing = _mp.IsPlaying;
            if (WindowShadeHorizBar.IsVisible)
            {
                for (int i = 0; i < _shadeHVizBars.Length; i++)
                    _shadeHVizBars[i].Height = playing ? _rng.Next(4, 18) : 3;
            }
            if (WindowShadeVertBar.IsVisible)
            {
                for (int i = 0; i < _shadeVVizBars.Length; i++)
                    _shadeVVizBars[i].Height = playing ? _rng.Next(3, 15) : 3;
            }
        }

        // Music Mode: Synced .lrc Lyrics & Smooth Interpolated Rhythm Visualizer
        if (MusicModeOverlay.IsVisible)
        {
            for (int i = 0; i < _vizBars.Length; i++)
            {
                double target = _mp.IsPlaying ? _rng.Next(7, 35) : 6.0;
                _vizHeights[i] = _vizHeights[i] <= 0 ? target : (_vizHeights[i] * 0.45 + target * 0.55);
                _vizBars[i].Height = _vizHeights[i];
            }
            if (_lyrics.HasLyrics)
            {
                var (currL, nextL) = _lyrics.GetAt(cur);
                MusicLyricCurrent.Text = currL;
                MusicLyricCurrent.Visibility = string.IsNullOrEmpty(currL) ? Visibility.Collapsed : Visibility.Visible;
                MusicLyricNext.Text = nextL;
                MusicLyricNext.Visibility = string.IsNullOrEmpty(nextL) ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        // Smart Skip Intro / Outro chapter detection (lazily refreshes chapters once media length is known)
        if (len > 0 && !MusicModeOverlay.IsVisible)
        {
            if (!_chaptersFetchedForCurrentMedia && (_cachedChapters == null || _cachedChapters.Length == 0))
            {
                _chaptersFetchedForCurrentMedia = true;
                try
                {
                    var chs = _mp.FullChapterDescriptions(-1);
                    if (chs is { Length: > 0 })
                    {
                        _cachedChapters = chs;
                        DrawChapterMarkers();
                    }
                }
                catch { }
            }

            var skip = App.Settings.Data.ShowSkipIntroButton
                ? ChapterSkipService.FindActiveSkippable(_cachedChapters, cur, len)
                : null;
            if (skip != null && skip.IsHeuristic && _introDismissedForCurrentMedia)
                skip = null;
            // Heuristic +85s pill auto-hides with HUD controls after the first 10s so it NEVER stays stuck on top of the video!
            if (skip != null && skip.IsHeuristic && cur > 10_000 &&
                (BottomBar.Visibility != Visibility.Visible || BottomBar.Opacity < 0.25))
            {
                skip = null;
            }
            _activeSkipChapter = skip;
            if (skip != null)
            {
                if (App.Settings.Data.AutoSkipIntro && skip.IsIntro && !skip.IsHeuristic && _lastAutoSkippedChapterStartMs != skip.StartMs)
                {
                    _lastAutoSkippedChapterStartMs = skip.StartMs;
                    _mp.Time = skip.EndMs;
                    ShowOsd($"Atlandı: {skip.Label}");
                    SkipChapterPanel.Visibility = Visibility.Collapsed;
                }
                else
                {
                    var label = skip.IsIntro ? $"\uE893  Intro'yu Atla ({skip.Label})" : $"\uE893  Outro'yu Atla ({skip.Label})";
                    if (!Equals(SkipChapterBtn.Content, label)) SkipChapterBtn.Content = label;
                    if (SkipChapterPanel.Visibility != Visibility.Visible) SkipChapterPanel.Visibility = Visibility.Visible;
                }
            }
            else if (SkipChapterPanel.Visibility != Visibility.Collapsed)
            {
                SkipChapterPanel.Visibility = Visibility.Collapsed;
            }
        }

        // Stats for Nerds live HUD
        if (StatsHudBorder.IsVisible)
            UpdateStatsHud(cur, len);

        // Sleep Timer countdown check
        if (_sleepAtUtc.HasValue)
        {
            var rem = _sleepAtUtc.Value - DateTime.UtcNow;
            if (rem <= TimeSpan.Zero)
            {
                _sleepAtUtc = null;
                SleepBadge.Visibility = Visibility.Collapsed;
                TriggerSleepAction();
                return;
            }
            SleepBadgeText.Text = $"⏰ {(int)rem.TotalMinutes:00}:{rem.Seconds:00}";
            SleepBadge.Visibility = Visibility.Visible;
        }

        // Periodic WatchTogether Host low-latency drift-correction heartbeat (every 1.5s while peers connected)
        if (_watchTogether.IsActive && _watchTogether.IsHost && _watchTogether.ConnectedPeersCount > 0 && _hasLoadedMedia)
        {
            long nowHb = Environment.TickCount64;
            if (nowHb - _lastHeartbeatTick >= 1500)
            {
                _lastHeartbeatTick = nowHb;
                BroadcastSyncIfActive("heartbeat", explicitPlaying: _mp.IsPlaying, forceTimeMs: Math.Max(0, cur));
            }
        }

        // Periodic SQLite resume save off the UI thread every 8 seconds
        if (_mp.IsPlaying && (DateTime.UtcNow - _lastSaveUtc).TotalSeconds >= 8)
            SaveCurrentPosition(forceFinished: false, asyncWrite: true);
    }

    private void SaveCurrentPosition(bool forceFinished = false, bool asyncWrite = false)
    {
        if (_mp == null || string.IsNullOrEmpty(_currentFilePath)) return;
        _lastSaveUtc = DateTime.UtcNow;
        var path = _currentFilePath;
        var title = _currentDisplayTitle;
        long len = _mp.Length;
        long pos = forceFinished ? len : _mp.Time;
        if (asyncWrite)
            _ = Task.Run(() => App.ResumeDb.SavePosition(path, title, pos, len));
        else
            App.ResumeDb.SavePosition(path, title, pos, len);
    }

    private const double SeekThumbHalfDip = 5.0;

    private static double ComputeTrackRatio(Slider sl, Point pos)
    {
        // Use the rendered Track geometry so hover time stays aligned with the
        // actual thumb endpoints at every DPI/layout size.
        if (sl.Orientation == Orientation.Horizontal &&
            sl.Template?.FindName("PART_Track", sl) is Track track && track.ActualWidth > 0)
        {
            Point trackPos = sl.TranslatePoint(pos, track);
            double halfThumb = track.Thumb?.ActualWidth > 0
                ? track.Thumb.ActualWidth / 2.0
                : SeekThumbHalfDip;
            double usable = Math.Max(1.0, track.ActualWidth - (halfThumb * 2.0));
            return Math.Clamp((trackPos.X - halfThumb) / usable, 0.0, 1.0);
        }

        if (sl.Orientation == Orientation.Vertical)
        {
            double usableV = Math.Max(1.0, sl.ActualHeight - (SeekThumbHalfDip * 2.0));
            double rawTopDown = Math.Clamp((pos.Y - SeekThumbHalfDip) / usableV, 0.0, 1.0);
            return sl.IsDirectionReversed ? rawTopDown : (1.0 - rawTopDown);
        }
        double usableH = Math.Max(1.0, sl.ActualWidth - (SeekThumbHalfDip * 2.0));
        return Math.Clamp((pos.X - SeekThumbHalfDip) / usableH, 0.0, 1.0);
    }

    private static double TrackRatioToX(double ratio, double totalWidth) =>
        SeekThumbHalfDip + Math.Clamp(ratio, 0.0, 1.0) * Math.Max(0.0, totalWidth - (SeekThumbHalfDip * 2.0));

    private void TimelineHostGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            DrawChapterMarkers();
    }

    private void DrawChapterMarkers()
    {
        ChapterMarkersCanvas.Children.Clear();
        DrawAbRangeOverlay();
        if (_mp == null) return;
        try
        {
            var chapters = _cachedChapters;
            long len = _mp.Length;
            if (len <= 0) return;

            double w = ChapterMarkersCanvas.ActualWidth;
            if (w < 50) return;

            if (chapters != null && chapters.Length > 1)
            {
                foreach (var ch in chapters)
                {
                    if (ch.TimeOffset <= 0 || ch.TimeOffset >= len) continue;
                    double x = TrackRatioToX((double)ch.TimeOffset / len, w);
                    var tick = new Rectangle
                    {
                        Width = 2.5,
                        Height = 10,
                        Fill = new SolidColorBrush(Color.FromRgb(249, 115, 22)),
                        RadiusX = 1.2,
                        RadiusY = 1.2
                    };
                    Canvas.SetLeft(tick, Math.Max(0, x - 1.25));
                    ChapterMarkersCanvas.Children.Add(tick);
                }
            }

            // Also render golden Scene Bookmark markers on timeline (aligned strictly with thumb center!)
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                foreach (var bm in App.ResumeDb.GetBookmarks(_currentFilePath))
                {
                    if (bm.TimeMs <= 0 || bm.TimeMs >= len) continue;
                    double x = TrackRatioToX((double)bm.TimeMs / len, w);
                    var dot = new Ellipse
                    {
                        Width = 7,
                        Height = 7,
                        Fill = new SolidColorBrush(Color.FromRgb(250, 204, 21))
                    };
                    Canvas.SetLeft(dot, Math.Max(0, x - 3.5));
                    Canvas.SetTop(dot, 1.5);
                    ChapterMarkersCanvas.Children.Add(dot);
                }
            }
        }
        catch { }
    }

    private void RefreshRecentList()
    {
        RecentListPanel.Children.Clear();
        var items = App.ResumeDb.GetRecent(6);
        RecentCard.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var rec in items)
        {
            var path = rec.FilePath;
            double pct = rec.DurationMs > 0 ? Math.Clamp((double)rec.PositionMs / rec.DurationMs, 0, 1) : 0;

            var card = new StackPanel();
            var top = new DockPanel();
            var titleTb = new TextBlock
            {
                Text = "▸  " + rec.Title,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var timeTb = new TextBlock
            {
                Text = rec.DurationMs > 0 ? $"{FormatTime(rec.PositionMs)} / {FormatTime(rec.DurationMs)}" : "",
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(timeTb, Dock.Right);
            top.Children.Add(timeTb);
            top.Children.Add(titleTb);
            card.Children.Add(top);

            if (rec.DurationMs > 0)
            {
                var track = new Grid { Height = 3, Margin = new Thickness(0, 6, 0, 0) };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) });
                var pctGrid = new Grid();
                pctGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.015, pct), GridUnitType.Star) });
                pctGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 1.0 - pct), GridUnitType.Star) });
                var fill = new Border
                {
                    CornerRadius = new CornerRadius(2),
                    Background = new LinearGradientBrush(Color.FromRgb(139, 92, 246), Color.FromRgb(249, 115, 22), 0)
                };
                Grid.SetColumn(fill, 0);
                pctGrid.Children.Add(fill);
                track.Children.Add(pctGrid);
                card.Children.Add(track);
            }

            var row = new Button
            {
                Style = (Style)Application.Current.Resources["PillBtn"],
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(12, 8, 12, 8),
                Content = card
            };
            row.Click += (_, _) => OpenMediaFile(path);
            RecentListPanel.Children.Add(row);
        }
    }

    private void UpdateMusicQueueBadge()
    {
        if (MusicQueueBadge == null) return;
        if (!_isAudioMode || _playlist.Count == 0)
        {
            MusicQueueBadge.Visibility = Visibility.Collapsed;
            if (MusicMiniQueueText != null) MusicMiniQueueText.Text = "";
            return;
        }
        int idx = _playlist.FindIndex(e => string.Equals(e.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase));
        var plSuffix = string.IsNullOrWhiteSpace(_activePlaylistName) ? "" : $"  •  {_activePlaylistName}";
        MusicQueueBadgeText.Text = idx >= 0
            ? $"♫ Parça {idx + 1} / {_playlist.Count}{plSuffix}"
            : $"♫ {_playlist.Count} Parça{plSuffix}";
        MusicQueueBadge.Visibility = Visibility.Visible;
        if (MusicMiniQueueText != null)
        {
            MusicMiniQueueText.Text = idx >= 0
                ? $"♫ {idx + 1}/{_playlist.Count}{plSuffix}"
                : $"♫ {_playlist.Count}{plSuffix}";
        }
    }

    private void SyncShuffleRepeatUi()
    {
        var violetFg = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        var mutedFg = new SolidColorBrush(Color.FromRgb(203, 213, 225));
        var orangeFg = new SolidColorBrush(Color.FromRgb(251, 146, 60));
        var violetBg = new SolidColorBrush(Color.FromArgb(48, 139, 92, 246));
        var orangeBg = new SolidColorBrush(Color.FromArgb(40, 249, 115, 22));

        if (PlShuffleBtn != null)
        {
            PlShuffleBtn.Foreground = _shuffleEnabled ? violetFg : mutedFg;
            PlShuffleBtn.Background = _shuffleEnabled ? violetBg : Brushes.Transparent;
        }
        if (MiniShuffleBtn != null)
        {
            MiniShuffleBtn.Foreground = _shuffleEnabled ? violetFg : mutedFg;
            MiniShuffleBtn.Background = _shuffleEnabled ? violetBg : Brushes.Transparent;
        }
        if (ShadeHShuffleBtn != null)
        {
            ShadeHShuffleBtn.Foreground = _shuffleEnabled ? violetFg : mutedFg;
            ShadeHShuffleBtn.Background = _shuffleEnabled ? violetBg : Brushes.Transparent;
        }
        if (ShadeVShuffleBtn != null)
        {
            ShadeVShuffleBtn.Foreground = _shuffleEnabled ? violetFg : mutedFg;
            ShadeVShuffleBtn.Background = _shuffleEnabled ? violetBg : Brushes.Transparent;
        }
        if (MusicShufflePill != null)
        {
            MusicShufflePill.Content = _shuffleEnabled ? "⇄ Karıştır: Açık" : "⇄ Karıştır";
            MusicShufflePill.Foreground = _shuffleEnabled
                ? violetFg
                : new SolidColorBrush(Color.FromRgb(226, 232, 240));
        }
        if (PlRepeatBtn != null)
        {
            PlRepeatBtn.Content = _repeatMode switch { 1 => "↻¹", 2 => "↻∞", _ => "↻" };
            PlRepeatBtn.Foreground = _repeatMode > 0 ? orangeFg : mutedFg;
            PlRepeatBtn.Background = _repeatMode > 0 ? orangeBg : Brushes.Transparent;
        }
        if (MiniRepeatBtn != null)
        {
            MiniRepeatBtn.Content = _repeatMode switch { 1 => "↻¹", 2 => "↻∞", _ => "↻" };
            MiniRepeatBtn.Foreground = _repeatMode > 0 ? orangeFg : mutedFg;
            MiniRepeatBtn.Background = _repeatMode > 0 ? orangeBg : Brushes.Transparent;
        }
        if (ShadeHRepeatBtn != null)
        {
            ShadeHRepeatBtn.Content = _repeatMode switch { 1 => "↻¹", 2 => "↻∞", _ => "↻" };
            ShadeHRepeatBtn.Foreground = _repeatMode > 0 ? orangeFg : mutedFg;
            ShadeHRepeatBtn.Background = _repeatMode > 0 ? orangeBg : Brushes.Transparent;
        }
        if (ShadeVRepeatBtn != null)
        {
            ShadeVRepeatBtn.Content = _repeatMode switch { 1 => "↻¹", 2 => "↻∞", _ => "↻" };
            ShadeVRepeatBtn.Foreground = _repeatMode > 0 ? orangeFg : mutedFg;
            ShadeVRepeatBtn.Background = _repeatMode > 0 ? orangeBg : Brushes.Transparent;
        }
        if (MusicRepeatPill != null)
        {
            MusicRepeatPill.Content = _repeatMode switch
            {
                1 => "↻¹ Tekrar: Tek",
                2 => "↻ Tekrar: Liste",
                _ => "↻ Tekrar: Kapalı"
            };
            MusicRepeatPill.Foreground = _repeatMode > 0
                ? orangeFg
                : new SolidColorBrush(Color.FromRgb(226, 232, 240));
        }
    }

    private List<PlaylistEntry> GetViewedTrackList() =>
        string.IsNullOrWhiteSpace(_viewedPlaylistName) ? _playlist : _viewedPlaylistItems;

    private void PersistViewedPlaylistIfSaved()
    {
        if (string.IsNullOrWhiteSpace(_viewedPlaylistName)) return;
        PlaylistManagerService.SavePlaylist(_viewedPlaylistName, _viewedPlaylistItems);
        // Keep active playback queue synced if user is editing the currently playing saved playlist
        if (string.Equals(_activePlaylistName, _viewedPlaylistName, StringComparison.OrdinalIgnoreCase))
        {
            _playlist.Clear();
            _playlist.AddRange(_viewedPlaylistItems);
            UpdateMusicQueueBadge();
        }
        RefreshSavedPlaylistsShelf();
    }

    private void RefreshSavedPlaylistsShelf()
    {
        if (SavedPlaylistsBox == null) return;
        _suppressSavedPlaylistSelect = true;
        try
        {
            SavedPlaylistsBox.Items.Clear();
            var saved = PlaylistManagerService.ListSavedPlaylistsSummary();
            if (SavedPlaylistsCountText != null)
                SavedPlaylistsCountText.Text = saved.Count > 0 ? $"({saved.Count})" : "";

            int selIdx = 0;

            ListBoxItem MakeShelfItem(string tagKey, string icon, string label, int count, bool isPlayingQueue, bool isSaved)
            {
                var row = new DockPanel { LastChildFill = true };

                var playBtn = new Button
                {
                    Content = "▸",
                    Style = (Style)Application.Current.Resources["IconBtn"],
                    Width = 22,
                    Height = 22,
                    FontSize = 10,
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "Bu listeyi baştan çal"
                };
                playBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    SelectAndViewPlaylist(tagKey);
                    PlayViewedPlaylistFrom(0);
                };
                DockPanel.SetDock(playBtn, Dock.Right);
                row.Children.Add(playBtn);

                var countBadge = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(isPlayingQueue ? Color.FromArgb(48, 139, 92, 246) : Color.FromArgb(26, 255, 255, 255)),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = count.ToString(),
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(isPlayingQueue ? Color.FromRgb(233, 213, 255) : Color.FromRgb(148, 163, 184))
                    }
                };
                DockPanel.SetDock(countBadge, Dock.Right);
                row.Children.Add(countBadge);

                var titleTb = new TextBlock
                {
                    Text = $"{icon} {label}",
                    FontSize = 12,
                    FontWeight = isPlayingQueue ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(isPlayingQueue ? Color.FromRgb(192, 132, 252) : Color.FromRgb(241, 245, 249)),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(titleTb);

                var item = new ListBoxItem
                {
                    Tag = tagKey,
                    Padding = new Thickness(8, 5, 6, 5),
                    Content = row
                };

                // Rich right-click menu on every playlist row
                var cm = new ContextMenu();
                void AddCm(string h, Action a, bool bold = false)
                {
                    var mi = new MenuItem { Header = h, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
                    mi.Click += (_, _) => a();
                    cm.Items.Add(mi);
                }
                AddCm("▸  Bu Listeyi Baştan Çal", () => { SelectAndViewPlaylist(tagKey); PlayViewedPlaylistFrom(0); }, bold: true);
                if (isSaved)
                {
                    if (_hasLoadedMedia && !string.IsNullOrEmpty(_currentMediaSource))
                    {
                        AddCm("+  Şu An Çalan Parçayı Bu Listeye Ekle", () =>
                        {
                            var curEntry = new PlaylistEntry { Source = _currentMediaSource, Title = _currentDisplayTitle, IsStream = _isCurrentStream };
                            if (PlaylistManagerService.AddEntryToSavedPlaylist(tagKey, curEntry))
                            {
                                if (string.Equals(_viewedPlaylistName, tagKey, StringComparison.OrdinalIgnoreCase))
                                    SelectAndViewPlaylist(tagKey);
                                RefreshSavedPlaylistsShelf();
                                ShowOsd($"+ '{_currentDisplayTitle}' → '{tagKey}' eklendi");
                            }
                        });
                    }
                    cm.Items.Add(new Separator());
                    AddCm("✎  Yeniden Adlandır...", () => RenameSavedPlaylistInteractive(tagKey));
                    AddCm("↑  .m3u8 Olarak Dışa Aktar...", () => ExportPlaylistByName(tagKey));
                    AddCm("×  Listeyi Sil", () => DeleteSavedPlaylistByName(tagKey));
                }
                else
                {
                    AddCm("↓  Anlık Kuyruğu Kalıcı Liste Olarak Kaydet...", () => PlaylistSaveAsBtn_Click(this, new RoutedEventArgs()));
                }
                item.ContextMenu = cm;
                return item;
            }

            bool livePlaying = string.IsNullOrWhiteSpace(_activePlaylistName);
            SavedPlaylistsBox.Items.Add(MakeShelfItem("", "◈", "Anlık Kuyruk", _playlist.Count, livePlaying, isSaved: false));

            for (int i = 0; i < saved.Count; i++)
            {
                var (name, cnt) = saved[i];
                bool isPlayingThis = string.Equals(name, _activePlaylistName, StringComparison.OrdinalIgnoreCase);
                SavedPlaylistsBox.Items.Add(MakeShelfItem(name, "♪", name, cnt, isPlayingThis, isSaved: true));
                if (string.Equals(name, _viewedPlaylistName, StringComparison.OrdinalIgnoreCase))
                    selIdx = i + 1;
            }

            if (selIdx == 0 && !string.IsNullOrWhiteSpace(_viewedPlaylistName))
                _viewedPlaylistName = "";

            SavedPlaylistsBox.SelectedIndex = selIdx;
            UpdateSelectedPlaylistHeaderUi();
        }
        finally { _suppressSavedPlaylistSelect = false; }
    }

    private void UpdateSelectedPlaylistHeaderUi()
    {
        bool isSaved = !string.IsNullOrWhiteSpace(_viewedPlaylistName);
        if (SelectedPlaylistTitleText != null)
            SelectedPlaylistTitleText.Text = isSaved ? $"♪ {_viewedPlaylistName}" : "◈ Anlık Kuyruk";
        if (PlRenameSelectedBtn != null)
            PlRenameSelectedBtn.Visibility = isSaved ? Visibility.Visible : Visibility.Collapsed;
        if (PlDeleteSelectedBtn != null)
            PlDeleteSelectedBtn.Visibility = isSaved ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectAndViewPlaylist(string playlistName)
    {
        if (string.IsNullOrWhiteSpace(playlistName))
        {
            _viewedPlaylistName = "";
            _viewedPlaylistItems = [];
        }
        else
        {
            var loaded = PlaylistManagerService.LoadSavedPlaylist(playlistName);
            if (loaded == null) return;
            _viewedPlaylistName = loaded.Name;
            _viewedPlaylistItems = [.. loaded.Items];
        }
        RefreshSavedPlaylistsShelf();
        RefreshPlaylistUi();
    }

    private void PlayViewedPlaylistFrom(int index)
    {
        var list = GetViewedTrackList();
        if (list.Count == 0)
        {
            ShowOsd("Bu oynatma listesi boş — '+ Şarkı' veya '▤ Klasör' ile parça ekleyebilirsin.");
            return;
        }
        int safeIdx = Math.Clamp(index, 0, list.Count - 1);
        var chosen = list[safeIdx];

        if (!string.IsNullOrWhiteSpace(_viewedPlaylistName))
        {
            _activePlaylistName = _viewedPlaylistName;
            _playlist.Clear();
            _playlist.AddRange(_viewedPlaylistItems);
        }
        else
        {
            _activePlaylistName = "";
        }

        RefreshSavedPlaylistsShelf();
        UpdateMusicQueueBadge();
        PlayPlaylistEntry(chosen);
    }

    private void SavedPlaylistsBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSavedPlaylistSelect || !IsLoaded) return;
        if (SavedPlaylistsBox.SelectedItem is not ListBoxItem li) return;
        var name = li.Tag?.ToString() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            _viewedPlaylistName = "";
            _viewedPlaylistItems = [];
            UpdateSelectedPlaylistHeaderUi();
            RefreshPlaylistUi();
            return;
        }
        var loaded = PlaylistManagerService.LoadSavedPlaylist(name);
        if (loaded == null) return;
        _viewedPlaylistName = loaded.Name;
        _viewedPlaylistItems = [.. loaded.Items];
        UpdateSelectedPlaylistHeaderUi();
        RefreshPlaylistUi();
    }

    private void SavedPlaylistsBox_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SavedPlaylistsBox.SelectedItem is not ListBoxItem li) return;
        var name = li.Tag?.ToString() ?? "";
        SelectAndViewPlaylist(name);
        PlayViewedPlaylistFrom(0);
    }

    private void PlaylistPlaySelectedBtn_Click(object sender, RoutedEventArgs e) => PlayViewedPlaylistFrom(0);

    private void PlaylistNewBtn_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptTextDialog("✦ Yeni Oynatma Listesi Oluştur", "Yeni oynatma listesi adını girin:", $"Listem {DateTime.Now:dd.MM}");
        if (string.IsNullOrWhiteSpace(name)) return;
        var safeName = PlaylistManagerService.SafeFileName(name);
        if (PlaylistManagerService.SavePlaylist(safeName, []))
        {
            SelectAndViewPlaylist(safeName);
            ShowOsd($"✦ '{safeName}' oluşturuldu — artık şarkı veya klasör ekleyebilirsin!");
        }
    }

    private void PlaylistSaveAsBtn_Click(object sender, RoutedEventArgs e)
    {
        var tracks = GetViewedTrackList();
        var defaultName = string.IsNullOrWhiteSpace(_viewedPlaylistName)
            ? (string.IsNullOrWhiteSpace(_activePlaylistName) ? $"Listem {DateTime.Now:dd.MM}" : _activePlaylistName)
            : _viewedPlaylistName;
        var name = PromptTextDialog("↓ Oynatma Listesini Kaydet", "Liste adını girin:", defaultName);
        if (string.IsNullOrWhiteSpace(name)) return;
        var safeName = PlaylistManagerService.SafeFileName(name);
        if (PlaylistManagerService.SavePlaylist(safeName, tracks))
        {
            _activePlaylistName = safeName;
            SelectAndViewPlaylist(safeName);
            UpdateMusicQueueBadge();
            ShowOsd($"↓ '{safeName}' kaydedildi ({tracks.Count} parça)");
        }
        else ShowOsd("! Liste kaydedilemedi.");
    }

    private void PlaylistRenameSavedBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_viewedPlaylistName))
        {
            ShowOsd("Yeniden adlandırmak için kayıtlı bir liste seçin.");
            return;
        }
        RenameSavedPlaylistInteractive(_viewedPlaylistName);
    }

    private void RenameSavedPlaylistInteractive(string oldName)
    {
        var newName = PromptTextDialog("✎ Oynatma Listesini Yeniden Adlandır", $"'{oldName}' için yeni ad girin:", oldName);
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName.Trim(), oldName, StringComparison.OrdinalIgnoreCase)) return;
        var clean = PlaylistManagerService.SafeFileName(newName);
        if (PlaylistManagerService.RenameSavedPlaylist(oldName, clean))
        {
            if (string.Equals(_activePlaylistName, oldName, StringComparison.OrdinalIgnoreCase))
                _activePlaylistName = clean;
            if (string.Equals(_viewedPlaylistName, oldName, StringComparison.OrdinalIgnoreCase))
                _viewedPlaylistName = clean;
            RefreshSavedPlaylistsShelf();
            UpdateMusicQueueBadge();
            ShowOsd($"✎ Liste adı güncellendi: '{clean}'");
        }
        else
        {
            ShowOsd($"! '{clean}' adlı başka bir liste zaten mevcut.");
        }
    }

    private void PlaylistDeleteSavedBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_viewedPlaylistName))
        {
            ShowOsd("Silmek için üstten kayıtlı bir liste seçin.");
            return;
        }
        DeleteSavedPlaylistByName(_viewedPlaylistName);
    }

    private void DeleteSavedPlaylistByName(string target)
    {
        if (PlaylistManagerService.DeleteSavedPlaylist(target))
        {
            if (string.Equals(_activePlaylistName, target, StringComparison.OrdinalIgnoreCase))
                _activePlaylistName = "";
            if (string.Equals(_viewedPlaylistName, target, StringComparison.OrdinalIgnoreCase))
            {
                _viewedPlaylistName = "";
                _viewedPlaylistItems = [];
            }
            RefreshSavedPlaylistsShelf();
            RefreshPlaylistUi();
            UpdateMusicQueueBadge();
            ShowOsd($"× '{target}' oynatma listesi silindi.");
        }
    }

    private void ExportPlaylistByName(string playlistName)
    {
        var items = string.IsNullOrWhiteSpace(playlistName)
            ? _playlist
            : (PlaylistManagerService.LoadSavedPlaylist(playlistName)?.Items ?? []);
        if (items.Count == 0) { ShowOsd("Dışa aktarılacak şarkı yok."); return; }
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Oynatma Listesini Dışa Aktar (.m3u8)",
            Filter = "M3U8 Oynatma Listesi|*.m3u8",
            FileName = string.IsNullOrWhiteSpace(playlistName) ? "AetherPlaylist.m3u8" : $"{playlistName}.m3u8"
        };
        if (sfd.ShowDialog(this) == true)
        {
            bool ok = PlaylistManagerService.ExportM3u8(sfd.FileName, items);
            ShowOsd(ok ? $"↑ Dışa aktarıldı: {System.IO.Path.GetFileName(sfd.FileName)}" : "! Dışa aktarılamadı.");
        }
    }

    private void PlaylistImportFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Oynatma Listesi Olarak Eklenecek Klasörü Seç" };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            ImportAndPlayFolder(dlg.FolderName);
    }

    private void ImportAndPlayFolder(string folderPath)
    {
        var items = PlaylistManagerService.ImportFolder(folderPath, includeSubfolders: true);
        if (items.Count == 0) { ShowOsd("! Klasörde medya dosyası bulunamadı."); return; }

        // Auto-register folder as a selectable saved playlist so it appears right in Oynatma Listelerim!
        var folderName = PlaylistManagerService.SafeFileName(new DirectoryInfo(folderPath).Name);
        if (string.IsNullOrWhiteSpace(folderName)) folderName = $"Klasör {DateTime.Now:dd.MM}";
        PlaylistManagerService.SavePlaylist(folderName, items);
        SelectAndViewPlaylist(folderName);
        PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();
        ShowOsd($"▤ '{folderName}' eklendi ({items.Count} parça)");
        if (!_hasLoadedMedia && items.Count > 0) PlayViewedPlaylistFrom(0);
    }

    private void ImportAndPlayPlaylistFile(string playlistPath)
    {
        var items = PlaylistManagerService.ImportPlaylistFile(playlistPath);
        if (items.Count == 0) { ShowOsd("! Oynatma listesi dosyasında geçerli öğe bulunamadı."); return; }
        var plName = PlaylistManagerService.SafeFileName(System.IO.Path.GetFileNameWithoutExtension(playlistPath));
        if (string.IsNullOrWhiteSpace(plName)) plName = $"Liste {DateTime.Now:dd.MM}";
        PlaylistManagerService.SavePlaylist(plName, items);
        SelectAndViewPlaylist(plName);
        PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();
        ShowOsd($"↓ '{plName}' eklendi ({items.Count} parça)");
        PlayViewedPlaylistFrom(0);
    }

    private void PlaylistPullMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = PlPullBtn, Placement = PlacementMode.Bottom };
        void Add(string text, Action act)
        {
            var mi = new MenuItem { Header = text };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        Add("▤ Liste Dosyası Çek (.m3u / .m3u8 / .pls / .xspf)...", () =>
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Oynatma Listesi Dosyası Seç",
                Filter = "Oynatma Listeleri|*.m3u;*.m3u8;*.pls;*.xspf|Tüm Dosyalar|*.*"
            };
            if (ofd.ShowDialog(this) == true)
                ImportAndPlayPlaylistFile(ofd.FileName);
        });
        Add("◎ Online Liste Çek (YouTube / SoundCloud / URL)...", PullOnlinePlaylistDialog);
        menu.Items.Add(new Separator());
        Add("★ Akıllı Liste: En Çok Dinlenenler", () => LoadSmartPlaylist("most_played", "★ En Çok Dinlenenler"));
        Add("○ Akıllı Liste: Son İzlenen / Dinlenenler", () => LoadSmartPlaylist("recent", "○ Son Çalınanlar"));
        Add("◇ Akıllı Liste: Hi-Res / FLAC Arşivi", () => LoadSmartPlaylist("hires", "◇ Hi-Res / FLAC"));
        Add("◈ Akıllı Liste: Kısa Parçalar (<10 dk)", () => LoadSmartPlaylist("short", "◈ Kısa Parçalar"));
        menu.Items.Add(new Separator());
        Add("✦ Yeni Boş Liste Oluştur...", () => PlaylistNewBtn_Click(this, new RoutedEventArgs()));
        Add("↑ Seçili Listeyi .m3u8 Olarak Dışa Aktar...", () => ExportPlaylistByName(_viewedPlaylistName));
        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private async void PullOnlinePlaylistDialog()
    {
        try
        {
            string defaultUrl = "";
            try
            {
                if (Clipboard.ContainsText())
                {
                    var clip = Clipboard.GetText()?.Trim() ?? "";
                    if (clip.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        defaultUrl = clip;
                }
            }
            catch { }
            var url = PromptTextDialog("◎ Online Oynatma Listesi Çek", "YouTube / YouTube Music / SoundCloud oynatma listesi URL'si:", defaultUrl);
            if (string.IsNullOrWhiteSpace(url)) return;
            await PullOnlinePlaylistFromUrlAsync(url);
        }
        catch (Exception ex)
        {
            PulseLogger.Error("Playlist", "PullOnlinePlaylistDialog failed", ex);
            ShowOsd($"! Liste çekilemedi: {ex.Message}");
        }
    }

    private string? PromptTextDialog(string title, string prompt, string defaultValue = "")
    {
        var dlg = new Window
        {
            Title = title,
            Owner = this,
            Topmost = IsTopmostMode,
            Width = 440,
            Height = 172,
            WindowStartupLocation = (_isWindowShade || _isSidebarMode || _isMiniPiP) ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(14, 14, 20)),
            Foreground = Brushes.White
        };
        dlg.Loaded += (_, _) => { Win11Dwm.ApplyDarkRounded(dlg); ClampDialogToMonitor(dlg); };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = prompt, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new TextBox
        {
            Text = defaultValue,
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 12.5
        };
        sp.Children.Add(tb);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "İptal", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 5, 14, 5) };
        var ok = new Button { Content = "Tamam", Style = (Style)Application.Current.Resources["PillBtn"], Background = new SolidColorBrush(Color.FromArgb(80, 139, 92, 246)), Padding = new Thickness(16, 5, 16, 5) };
        cancel.Click += (_, _) => dlg.DialogResult = false;
        ok.Click += (_, _) => dlg.DialogResult = true;
        tb.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ke.Handled = true; dlg.DialogResult = true; }
            else if (ke.Key == Key.Escape) { ke.Handled = true; dlg.DialogResult = false; }
        };
        dlg.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        row.Children.Add(cancel);
        row.Children.Add(ok);
        sp.Children.Add(row);
        dlg.Content = sp;
        return dlg.ShowDialog() == true ? tb.Text.Trim() : null;
    }

    private void RefreshPlaylistUi()
    {
        if (PlaylistBox == null) return;
        PlaylistBox.Items.Clear();
        var list = GetViewedTrackList();
        var filter = (PlaylistSearchBox?.Text ?? "").Trim();
        if (PlaylistSearchHint != null)
            PlaylistSearchHint.Visibility = string.IsNullOrEmpty(filter) ? Visibility.Visible : Visibility.Collapsed;
        if (PlaylistCountText != null)
            PlaylistCountText.Text = $"({list.Count} parça)";

        var savedNames = PlaylistManagerService.ListSavedPlaylistNames();

        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            int trackIdx = i;
            var name = entry.DisplayTitle;
            if (!string.IsNullOrEmpty(filter) && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            bool cur = string.Equals(entry.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase);

            var row = new DockPanel();
            var badge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(entry.IsStream ? Color.FromArgb(34, 56, 189, 248) : Color.FromArgb(30, 192, 132, 252)),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = !string.IsNullOrEmpty(entry.DurationText) ? entry.DurationText : entry.FormatBadge,
                    FontSize = 9.5,
                    Foreground = new SolidColorBrush(entry.IsStream ? Color.FromRgb(125, 211, 252) : Color.FromRgb(192, 132, 252))
                }
            };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);

            var title = new TextBlock
            {
                Text = (cur ? "▸ " : $"{i + 1:00}. ") + name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = cur
                    ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
                    : new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontWeight = cur ? FontWeights.SemiBold : FontWeights.Normal
            };
            row.Children.Add(title);

            // Right-click menu on every song: Play, Add to any Playlist, Reorder, Remove
            var cm = new ContextMenu();
            var miPlay = new MenuItem { Header = "▸  Şimdi Oynat", FontWeight = FontWeights.SemiBold };
            miPlay.Click += (_, _) => PlayViewedPlaylistFrom(trackIdx);
            cm.Items.Add(miPlay);

            var miAddTo = new MenuItem { Header = "+  Oynatma Listesine Ekle" };
            foreach (var plName in savedNames)
            {
                var targetPl = plName;
                var sub = new MenuItem { Header = "♪  " + targetPl };
                sub.Click += (_, _) =>
                {
                    if (PlaylistManagerService.AddEntryToSavedPlaylist(targetPl, entry))
                    {
                        if (string.Equals(_viewedPlaylistName, targetPl, StringComparison.OrdinalIgnoreCase))
                            SelectAndViewPlaylist(targetPl);
                        RefreshSavedPlaylistsShelf();
                        ShowOsd($"+ '{entry.DisplayTitle}' → '{targetPl}' eklendi");
                    }
                };
                miAddTo.Items.Add(sub);
            }
            if (savedNames.Count > 0) miAddTo.Items.Add(new Separator());
            var miNewAndAdd = new MenuItem { Header = "✦  Yeni Liste Oluştur & Ekle..." };
            miNewAndAdd.Click += (_, _) =>
            {
                var n = PromptTextDialog("✦ Yeni Oynatma Listesi", "Liste adını girin:", "Favoriler");
                if (string.IsNullOrWhiteSpace(n)) return;
                if (PlaylistManagerService.AddEntryToSavedPlaylist(n.Trim(), entry))
                {
                    RefreshSavedPlaylistsShelf();
                    ShowOsd($"✦ '{n.Trim()}' oluşturuldu ve şarkı eklendi");
                }
            };
            miAddTo.Items.Add(miNewAndAdd);
            cm.Items.Add(miAddTo);

            cm.Items.Add(new Separator());
            var miRem = new MenuItem { Header = "✕  Bu Listeden Çıkar" };
            miRem.Click += (_, _) =>
            {
                list.Remove(entry);
                PersistViewedPlaylistIfSaved();
                RefreshPlaylistUi();
                UpdateMusicQueueBadge();
            };
            cm.Items.Add(miRem);

            var item = new ListBoxItem { Tag = entry, Content = row, ContextMenu = cm };
            PlaylistBox.Items.Add(item);
        }
    }

    private void PlaylistSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshPlaylistUi();

    private void PlaylistAddBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Seçili Oynatma Listesine Şarkı / Medya Ekle",
            Multiselect = true,
            Filter = "Medya Dosyaları|*.mkv;*.mp4;*.webm;*.avi;*.mov;*.ts;*.m2ts;*.flv;*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a;*.aac|Oynatma Listeleri|*.m3u;*.m3u8;*.pls;*.xspf|Tüm Dosyalar|*.*"
        };
        if (ofd.ShowDialog(this) != true || ofd.FileNames.Length == 0) return;

        var targetList = GetViewedTrackList();
        int added = 0;
        foreach (var f in ofd.FileNames)
        {
            if (PlaylistManagerService.IsPlaylistFile(f))
            {
                foreach (var it in PlaylistManagerService.ImportPlaylistFile(f))
                {
                    if (!targetList.Any(p => string.Equals(p.Source, it.Source, StringComparison.OrdinalIgnoreCase)))
                    {
                        targetList.Add(it);
                        added++;
                    }
                }
            }
            else if (!targetList.Any(p => string.Equals(p.Source, f, StringComparison.OrdinalIgnoreCase)))
            {
                targetList.Add(new PlaylistEntry { Source = f, Title = System.IO.Path.GetFileNameWithoutExtension(f), IsStream = false });
                added++;
            }
        }
        PersistViewedPlaylistIfSaved();
        RefreshSavedPlaylistsShelf();
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();
        if (!_hasLoadedMedia && targetList.Count > 0)
            PlayViewedPlaylistFrom(0);
        else if (added > 0)
            ShowOsd($"☰ {(string.IsNullOrWhiteSpace(_viewedPlaylistName) ? "Listeye" : $"'{_viewedPlaylistName}' listesine")} {added} şarkı eklendi");
    }

    private void PlaylistShuffleBtn_Click(object sender, RoutedEventArgs e)
    {
        _shuffleEnabled = !_shuffleEnabled;
        App.Settings.Data.ShuffleEnabled = _shuffleEnabled;
        App.Settings.Save();
        SyncShuffleRepeatUi();
        ShowOsd(_shuffleEnabled ? "⇄ Karıştır (Shuffle): AÇIK" : "⇄ Karıştır (Shuffle): KAPALI");
    }

    private void PlaylistRepeatBtn_Click(object sender, RoutedEventArgs e)
    {
        _repeatMode = (_repeatMode + 1) % 3;
        App.Settings.Data.RepeatMode = _repeatMode;
        App.Settings.Save();
        SyncShuffleRepeatUi();
        ShowOsd(_repeatMode switch
        {
            1 => "↻¹ Tekrar Modu: Tek Parça",
            2 => "↻ Tekrar Modu: Tüm Liste",
            _ => "↻ Tekrar Modu: Kapalı"
        });
    }

    private void SelectPlaylistEntryInBox(PlaylistEntry target)
    {
        foreach (var item in PlaylistBox.Items)
        {
            if (item is ListBoxItem lbi && ReferenceEquals(lbi.Tag, target))
            {
                PlaylistBox.SelectedItem = lbi;
                PlaylistBox.ScrollIntoView(lbi);
                break;
            }
        }
    }

    private void PlaylistMoveUpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not PlaylistEntry entry) return;
        var list = GetViewedTrackList();
        int idx = list.IndexOf(entry);
        if (idx <= 0) return;
        (list[idx - 1], list[idx]) = (list[idx], list[idx - 1]);
        PersistViewedPlaylistIfSaved();
        RefreshPlaylistUi();
        SelectPlaylistEntryInBox(entry);
    }

    private void PlaylistMoveDownBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not PlaylistEntry entry) return;
        var list = GetViewedTrackList();
        int idx = list.IndexOf(entry);
        if (idx < 0 || idx >= list.Count - 1) return;
        (list[idx + 1], list[idx]) = (list[idx], list[idx + 1]);
        PersistViewedPlaylistIfSaved();
        RefreshPlaylistUi();
        SelectPlaylistEntryInBox(entry);
    }

    private void PlaylistRemoveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not PlaylistEntry entry) return;
        var list = GetViewedTrackList();
        list.Remove(entry);
        PersistViewedPlaylistIfSaved();
        RefreshSavedPlaylistsShelf();
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();
    }

    private void PlaylistClearBtn_Click(object sender, RoutedEventArgs e)
    {
        var list = GetViewedTrackList();
        list.Clear();
        if (string.IsNullOrWhiteSpace(_viewedPlaylistName))
            _activePlaylistName = "";
        PersistViewedPlaylistIfSaved();
        RefreshSavedPlaylistsShelf();
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();
        ShowOsd("◌ Seçili liste temizlendi");
    }

    private Window GetOverlayHostWindow() => Window.GetWindow(OverlayRoot) ?? this;

    private bool IsAnyToolWindowOpen() =>
        (_studioWin?.IsVisible == true) ||
        (_appearanceWin?.IsVisible == true) ||
        (_shortcutsWin?.IsVisible == true) ||
        (_subSearchWin?.IsVisible == true) ||
        (_watchWin?.IsVisible == true) ||
        (_changelogWin?.IsVisible == true);

    private bool IsAnyToolWindowActive() =>
        (_studioWin?.IsActive == true) ||
        (_appearanceWin?.IsActive == true) ||
        (_shortcutsWin?.IsActive == true) ||
        (_subSearchWin?.IsActive == true) ||
        (_watchWin?.IsActive == true) ||
        (_changelogWin?.IsActive == true);

    private bool IsCursorOverAnyToolWindow() =>
        Win11Dwm.IsCursorInsideWindow(_studioWin) ||
        Win11Dwm.IsCursorInsideWindow(_appearanceWin) ||
        Win11Dwm.IsCursorInsideWindow(_shortcutsWin) ||
        Win11Dwm.IsCursorInsideWindow(_subSearchWin) ||
        Win11Dwm.IsCursorInsideWindow(_watchWin) ||
        Win11Dwm.IsCursorInsideWindow(_changelogWin);

    private void SyncToolWindowsTopmost()
    {
        bool top = IsTopmostMode;
        try { if (_studioWin != null) _studioWin.Topmost = top; } catch { }
        try { if (_appearanceWin != null) _appearanceWin.Topmost = top; } catch { }
        try { if (_shortcutsWin != null) _shortcutsWin.Topmost = top; } catch { }
        try { if (_subSearchWin != null) _subSearchWin.Topmost = top; } catch { }
        try { if (_watchWin != null) _watchWin.Topmost = top; } catch { }
        try { if (_changelogWin != null) _changelogWin.Topmost = top; } catch { }
    }

    private void EnsureOverlayAboveVideo()
    {
        Win11Dwm.EnsureOverlayZOrder(this, GetOverlayHostWindow(), _studioWin, _appearanceWin, _shortcutsWin, _subSearchWin, _watchWin, _changelogWin);
    }

    private void AnimateBars(bool show)
    {
        if (_isWindowShade) return;
        if (_barsVisible == show)
        {
            if (show)
            {
                if (TopBar.Visibility != Visibility.Visible) TopBar.Visibility = Visibility.Visible;
                if (BottomBar.Visibility != Visibility.Visible) BottomBar.Visibility = Visibility.Visible;
                TopBar.IsHitTestVisible = true;
                BottomBar.IsHitTestVisible = true;
                EnsureOverlayAboveVideo();
            }
            return;
        }
        _barsVisible = show;

        var dur = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };

        if (show)
        {
            TopBar.BeginAnimation(OpacityProperty, null);
            BottomBar.BeginAnimation(OpacityProperty, null);
            TopBar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
            EnsureOverlayAboveVideo();
        }
        TopBar.IsHitTestVisible = show;
        BottomBar.IsHitTestVisible = show;

        var topFade = new DoubleAnimation(show ? 1.0 : 0.0, dur) { EasingFunction = ease };
        var botFade = new DoubleAnimation(show ? 1.0 : 0.0, dur) { EasingFunction = ease };
        if (!show)
        {
            botFade.Completed += (_, _) =>
            {
                if (!_barsVisible)
                {
                    TopBar.Visibility = Visibility.Collapsed;
                    BottomBar.Visibility = Visibility.Collapsed;
                }
            };
        }

        TopBar.BeginAnimation(OpacityProperty, topFade);
        BottomBar.BeginAnimation(OpacityProperty, botFade);
        TopBarSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : -14, dur) { EasingFunction = ease });
        BottomBarSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : 18, dur) { EasingFunction = ease });
    }

    private void ShowOsd(string message)
    {
        OsdText.Text = message;
        OsdBorder.Visibility = Visibility.Visible;
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    private void ShowCenterOsd(string icon, string label = "")
    {
        if (!App.Settings.Data.ShowCenterOsd) return;
        CenterOsdIcon.Text = icon;
        CenterOsdLabel.Text = label;
        CenterOsdLabel.Visibility = string.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;
        CenterOsdBorder.Visibility = Visibility.Visible;
        CenterOsdBorder.BeginAnimation(OpacityProperty, null);
        CenterOsdBorder.Opacity = 0.96;

        var scaleAnim = new DoubleAnimation(0.84, 1.0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        CenterOsdScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        CenterOsdScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

        _centerOsdTimer.Stop();
        _centerOsdTimer.Start();
    }

    private void ShowControlsTemporarily()
    {
        if (_isWindowShade) return;
        if (!_barsVisible) AnimateBars(true);
        else if (_isFullscreen) EnsureOverlayAboveVideo();
        if (Cursor != Cursors.Arrow) Cursor = Cursors.Arrow;
        _hideControlsTimer.Stop();
        if (App.Settings.Data.AutoHideSeconds > 0.1 && _mp?.IsPlaying == true && !MusicModeOverlay.IsVisible && !WelcomeOverlay.IsVisible)
            _hideControlsTimer.Start();
    }

    private void TogglePlayPause(bool allowOpenDialogIfEmpty = false)
    {
        if (_mp == null) return;
        if (IsWatchTogetherClientLocked()) return;
        if (!_hasLoadedMedia)
        {
            if (allowOpenDialogIfEmpty)
                OpenFileBtn_Click(this, new RoutedEventArgs());
            return;
        }
        if (_mp.IsPlaying)
        {
            _mp.Pause();
            ShowCenterOsd("‖");
            ShowControlsTemporarily();
            BroadcastSyncIfActive("pause", explicitPlaying: false);
        }
        else
        {
            _mp.Play();
            _mp.Mute = _isMuted;
            _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (_mp != null) _mp.Mute = _isMuted; }));
            ShowCenterOsd("▸");
            ShowControlsTemporarily();
            BroadcastSyncIfActive("play", explicitPlaying: true);
        }
    }

    private void SeekRelativeMs(long deltaMs)
    {
        if (_mp == null || _mp.Length <= 0) return;
        if (IsWatchTogetherClientLocked()) return;
        long maxSafe = Math.Max(0, _mp.Length - 500);
        long next = Math.Clamp(_mp.Time + deltaMs, 0, maxSafe);
        _mp.Time = next;
        double sv = Math.Clamp((double)next / _mp.Length * 1000.0, 0, 1000);
        SeekSlider.Value = sv;
        if (_isWindowShade)
        {
            _syncingShadeControls = true;
            try
            {
                ShadeHSeekSlider.Value = sv;
                ShadeVSeekSlider.Value = sv;
            }
            finally { _syncingShadeControls = false; }
        }
        SetDisplayTime(next, _mp.Length);
        int sec = (int)Math.Round(deltaMs / 1000.0);
        ShowCenterOsd(deltaMs >= 0 ? "»" : "«", $"{(sec >= 0 ? "+" : "")}{sec}s");
        ShowOsd($"{(deltaMs >= 0 ? "»" : "«")} {FormatTime(next)}");
        BroadcastSyncIfActive("seek");
    }

    private void AdjustVolume(int delta)
    {
        if (_mp == null) return;
        int v = Math.Clamp((int)VolumeSlider.Value + delta, 0, 200);
        VolumeSlider.Value = v;
        ShowOsd(v == 0 ? "× Sessiz" : (v > 100 ? $"♫ Ses Boost: %{v}" : $"♫ Ses: %{v}"));
    }

    private void SetSpeed(double newSpeed)
    {
        if (_mp == null) return;
        _playbackSpeed = Math.Round(Math.Clamp(newSpeed, 0.25, 4.0), 2);
        _mp.SetRate((float)_playbackSpeed);
        SpeedBtn.Content = $"{_playbackSpeed:0.##}x";
        ShowOsd($"◈ Hız: {_playbackSpeed:0.##}x");
        BroadcastSyncIfActive("rate");
    }

    private void ToggleFullscreen(MonitorDescriptor? explicitMonitor = null)
    {
        if (!_isFullscreen || (explicitMonitor != null && explicitMonitor != _fullscreenTargetMonitor))
        {
            if (!_isFullscreen)
            {
                if (_isWindowShade) ExitWindowShade(restoreWindow: true, silent: true);
                if (_isSidebarMode) ExitSidebarMode(restoreWindow: true, silent: true);
                if (_isMiniPiP) PinBtn_Click(this, new RoutedEventArgs());
                _preFsState = WindowState;
                _preFsBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            }

            _isFullscreen = true;
            _fullscreenTargetMonitor = explicitMonitor;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, null);
            RootGrid.Margin = new Thickness(0);
            Win11Dwm.SetRoundedCorners(this, false);

            if (explicitMonitor == null)
            {
                var mon = Win11Dwm.GetMonitorBoundsDip(this);
                Left = mon.Left;
                Top = mon.Top;
                Width = mon.Width;
                Height = mon.Height;
            }

            // Lock to exact physical pixel bounds WITHOUT burying ForegroundWindow HUD!
            Win11Dwm.ApplyExactMonitorFullscreen(this, explicitMonitor);
            UpdateResizeGripsVisibility();
            SyncToolWindowsTopmost();
            EnsureOverlayAboveVideo();
            _ = Task.Delay(70).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_isFullscreen) Win11Dwm.ApplyExactMonitorFullscreen(this, _fullscreenTargetMonitor);
                EnsureOverlayAboveVideo();
                DrawChapterMarkers();
            }));
            _ = Task.Delay(200).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                EnsureOverlayAboveVideo();
                ShowControlsTemporarily();
            }));
        }
        else
        {
            _isFullscreen = false;
            _fullscreenTargetMonitor = null;
            ResizeMode = ResizeMode.CanResize;
            Chrome.CaptionHeight = 38;
            Chrome.ResizeBorderThickness = new Thickness(6);
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, Chrome);

            if (_preFsBounds.Width >= MinWidth && _preFsBounds.Height >= MinHeight)
            {
                var safeRect = Win11Dwm.ClampBoundsToVirtualScreen(_preFsBounds);
                Left = safeRect.Left;
                Top = safeRect.Top;
                Width = safeRect.Width;
                Height = safeRect.Height;
            }
            WindowState = _preFsState;
            ApplyWindowStateChrome();
            UpdateResizeGripsVisibility();
            Win11Dwm.RefreshWindowFrame(this);
            SyncToolWindowsTopmost();
            EnsureOverlayAboveVideo();
            _ = Task.Delay(80).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                Win11Dwm.ForceBlackHwndTree(this);
                EnsureOverlayAboveVideo();
                DrawChapterMarkers();
            }));
            _ = Task.Delay(200).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                EnsureOverlayAboveVideo();
                ShowControlsTemporarily();
            }));
        }
        ShowControlsTemporarily();
    }

    private void ApplyWindowStateChrome()
    {
        if (_isFullscreen) return;
        bool maximized = WindowState == WindowState.Maximized;
        // Compensate Windows' 7px invisible maximize border so video & TopBar never clip off-screen or bleed to other monitors
        RootGrid.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaxBtn.Content = maximized ? "\uE923" : "\uE922";
        Win11Dwm.SetRoundedCorners(this, !maximized);
        Win11Dwm.ForceBlackHwndTree(this);
        UpdateResizeGripsVisibility();
        EnsureOverlayAboveVideo();
    }

    private void Window_StateChanged(object? sender, EventArgs e) => ApplyWindowStateChrome();

    private bool _fgWindowHooked;

    private void OverlayRoot_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_fgWindowHooked)
        {
            var fgWin = Window.GetWindow(OverlayRoot);
            if (fgWin != null && !ReferenceEquals(fgWin, this))
            {
                _fgWindowHooked = true;
                fgWin.PreviewKeyDown += Window_PreviewKeyDown;
                fgWin.PreviewMouseWheel += Window_PreviewMouseWheel;
            }
        }
        Win11Dwm.ForceBlackHwndTree(this);
        OverlayRoot.Focus();
    }

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks on buttons inside TopBar
        if (e.OriginalSource is DependencyObject dep)
        {
            var cur = dep;
            while (cur != null && !ReferenceEquals(cur, TopBar))
            {
                if (cur is Button) return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        if (e.ClickCount == 2)
        {
            if (_isFullscreen) ToggleFullscreen();
            else MaxBtn_Click(this, new RoutedEventArgs());
            return;
        }
        if (!_isFullscreen)
        {
            try
            {
                if (WindowState == WindowState.Maximized)
                {
                    var screenPosPx = PointToScreen(e.GetPosition(this));
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double sx = screenPosPx.X / (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0);
                    double sy = screenPosPx.Y / (dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);
                    WindowState = WindowState.Normal;
                    Left = sx - Width / 2;
                    Top = Math.Max(SystemParameters.VirtualScreenTop, sy - 18);
                }
                DragMove();
            }
            catch { }
        }
    }

    private void VideoSurface_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (TopBar.IsMouseOver || BottomBar.IsMouseOver || PlaylistDrawer.IsMouseOver || MusicQuickBar.IsMouseOver) return;
        e.Handled = true;
        OpenFullControlMenu(placementTarget: null, placement: PlacementMode.MousePoint);
    }

    private void MoreMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenFullControlMenu(placementTarget: MoreMenuBtn, placement: PlacementMode.Top);
    }

    private void OpenFullControlMenu(UIElement? placementTarget, PlacementMode placement)
    {
        var menu = new ContextMenu();
        if (placementTarget != null)
        {
            menu.PlacementTarget = placementTarget;
            menu.Placement = placement;
        }
        MenuItem AddTo(ItemsControl parent, string header, Action act, bool bold = false, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = header,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                IsEnabled = enabled
            };
            mi.Click += (_, _) => act();
            parent.Items.Add(mi);
            return mi;
        }

        // Top quick playback actions
        if (_hasLoadedMedia)
        {
            AddTo(menu, _mp?.IsPlaying == true ? "‖  Duraklat (Space)" : "▸  Oynat (Space)", () => TogglePlayPause(allowOpenDialogIfEmpty: false), bold: true);
            AddTo(menu, "■  Durdur & Ana Ekrana Dön", StopAndReturnHome);
            if (_playlist.Count > 1)
            {
                AddTo(menu, "⇤  Önceki Parça / Bölüm", () => PrevBtn_Click(this, new RoutedEventArgs()));
                AddTo(menu, "⇥  Sonraki Parça / Bölüm", () => NextBtn_Click(this, new RoutedEventArgs()));
            }
            menu.Items.Add(new Separator());
        }

        // 1. Oynatma (Playback)
        var mPlayback = new MenuItem { Header = "▸  Oynatma" };
        var mSpeed = new MenuItem { Header = $"◈  Oynatma Hızı ({_playbackSpeed:0.##}x)" };
        foreach (double sp in new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0 })
        {
            double sVal = sp;
            bool curSp = Math.Abs(_playbackSpeed - sVal) < 0.03;
            AddTo(mSpeed, (curSp ? "✓  " : "     ") + (sVal == 1.0 ? "1.0x (Normal)" : $"{sVal:0.##}x"), () => SetSpeed(sVal), bold: curSp);
        }
        mPlayback.Items.Add(mSpeed);
        AddTo(mPlayback, "\uE8EE  A-B Döngü İşaretle (L)", () => AbLoopBtn_Click(this, new RoutedEventArgs()), enabled: _hasLoadedMedia);
        AddTo(mPlayback,
            App.Settings.Data.ShowSkipIntroButton ? "✓  İntro Atlama Butonu (+85 sn): Açık" : "     İntro Atlama Butonu (+85 sn): Kapalı",
            () => IntroSkipToggleBtn_Click(this, new RoutedEventArgs()),
            bold: App.Settings.Data.ShowSkipIntroButton);
        AddTo(mPlayback, "\uE893  Şimdi +85 sn İntro Atla", () =>
        {
            if (_mp != null && _mp.Length > 0)
            {
                _mp.Time = Math.Min(_mp.Length - 2000, _mp.Time + 85_000);
                ShowOsd("İntro atlandı (+85 sn)");
                BroadcastSyncIfActive("seek");
            }
        }, enabled: _hasLoadedMedia && !_isAudioMode);
        AddTo(mPlayback, "\uE893  Kare Kare İleri (.)", () => { try { _mp?.NextFrame(); ShowCenterOsd("\uE893", "+1 Kare"); } catch { } }, enabled: _hasLoadedMedia && !_isAudioMode);
        if (_cachedChapters is { Length: > 1 })
        {
            mPlayback.Items.Add(new Separator());
            AddTo(mPlayback, "⇤  Önceki Sahne / Bölüm (Alt+←)", () => JumpChapter(-1));
            AddTo(mPlayback, "⇥  Sonraki Sahne / Bölüm (Alt+→)", () => JumpChapter(+1));
        }
        menu.Items.Add(mPlayback);

        // 2. Ses (Audio)
        var mAudio = new MenuItem { Header = "♫  Ses" };
        var aTracks = _mp?.AudioTrackDescription;
        if (aTracks != null && aTracks.Length > 0)
        {
            var mAudTracks = new MenuItem { Header = "Ses Kanalları" };
            foreach (var t in aTracks)
            {
                int id = t.Id;
                string name = t.Name;
                bool active = id == _mp!.AudioTrack;
                AddTo(mAudTracks, (active ? "✓  " : "     ") + name, () =>
                {
                    _mp.SetAudioTrack(id);
                    if (!string.IsNullOrEmpty(_currentFilePath)) App.ResumeDb.SaveFolderTrackPref(_currentFilePath, name, null);
                    ShowOsd($"♫ Ses Kanalı: {name}");
                }, bold: active);
            }
            mAudio.Items.Add(mAudTracks);
            mAudio.Items.Add(new Separator());
        }
        AddTo(mAudio, _isMuted ? "♫  Sesi Aç (M)" : "×  Sesi Sustur (M)", () => MuteBtn_Click(this, new RoutedEventArgs()));
        AddTo(mAudio, "♫  Ses Artır +%5 (↑)", () => AdjustVolume(+5));
        AddTo(mAudio, "♪  Ses Azalt -%5 (↓)", () => AdjustVolume(-5));
        mAudio.Items.Add(new Separator());
        AddTo(mAudio, "⏱  Ses Gecikmesi -50ms", () => AdjustAudioDelay(-50), enabled: _hasLoadedMedia);
        AddTo(mAudio, "⏱  Ses Gecikmesi +50ms", () => AdjustAudioDelay(+50), enabled: _hasLoadedMedia);
        menu.Items.Add(mAudio);

        // 3. Görüntü & Pencere Modları (Video & Modes)
        var mVideo = new MenuItem { Header = "▭  Görüntü & Modlar" };
        AddTo(mVideo, _isFullscreen ? "⛶  Tam Ekrandan Çık (F)" : "⛶  Tam Ekran (F)", () => ToggleFullscreen());
        var monitors = Win11Dwm.EnumerateMonitors();
        if (monitors.Count > 0)
        {
            var monMenu = new MenuItem { Header = "▭  Tam Ekran Monitörü" };
            foreach (var mon in monitors)
            {
                var m = mon;
                AddTo(monMenu, m.Label, () => { ToggleFullscreen(m); ShowOsd($"▭ Tam Ekran: {m.Label}"); });
            }
            mVideo.Items.Add(monMenu);
        }
        AddTo(mVideo, _isMiniPiP ? "•  Mini Oynatıcıyı Kapat (P)" : "•  Mini Oynatıcı / Üstte Tut (P)", () => PinBtn_Click(this, new RoutedEventArgs()), bold: _isMiniPiP);
        var mSidebar = new MenuItem { Header = _isSidebarMode ? "◧  Kenar Çubuğu Modu (Aktif)" : "◧  Kenar Çubuğu Modu (Alt+S)" };
        AddTo(mSidebar, _isSidebarMode ? "✕  Kenar Çubuğu Modundan Çık" : "◧  Kenar Çubuğunu Aç (Alt+S)", () => ToggleSidebarMode(), bold: _isSidebarMode);
        AddTo(mSidebar, (App.Settings.Data.SidebarDockSide == "right" ? "✓  " : "     ") + "▸  Sağ Kenara Yasla", () => ToggleSidebarMode(forceSide: "right"));
        AddTo(mSidebar, (App.Settings.Data.SidebarDockSide == "left" ? "✓  " : "     ") + "◀  Sol Kenara Yasla", () => ToggleSidebarMode(forceSide: "left"));
        mVideo.Items.Add(mSidebar);
        var mShade = new MenuItem { Header = _isWindowShade ? "▬  WindowShade Şerit Modu (Aktif)" : "▬  WindowShade Şerit Modu (Alt+W)" };
        AddTo(mShade, _isWindowShade ? "◫  WindowShade'den Çık" : "▬  WindowShade'i Aç (Alt+W)", () => ToggleWindowShade(), bold: _isWindowShade);
        AddTo(mShade, (App.Settings.Data.WindowShadeEdge == "top" ? "✓  " : "     ") + "↑  Üst Kenar (Yatay Şerit)", () => ToggleWindowShade(forceEdge: "top"));
        AddTo(mShade, (App.Settings.Data.WindowShadeEdge == "bottom" ? "✓  " : "     ") + "↓  Alt Kenar (Yatay Şerit)", () => ToggleWindowShade(forceEdge: "bottom"));
        AddTo(mShade, (App.Settings.Data.WindowShadeEdge == "left" ? "✓  " : "     ") + "←  Sol Kenar (Dikey Şerit)", () => ToggleWindowShade(forceEdge: "left"));
        AddTo(mShade, (App.Settings.Data.WindowShadeEdge == "right" ? "✓  " : "     ") + "→  Sağ Kenar (Dikey Şerit)", () => ToggleWindowShade(forceEdge: "right"));
        mVideo.Items.Add(mShade);
        mVideo.Items.Add(new Separator());
        var mAspect = new MenuItem { Header = "◫  En-Boy Oranı" };
        foreach (var (lbl, asp) in new (string, string?)[] { ("Otomatik", null), ("16:9", "16:9"), ("21:9", "21:9"), ("4:3", "4:3") })
        {
            var a = asp;
            AddTo(mAspect, lbl, () => { try { if (_mp != null) _mp.AspectRatio = a; ShowOsd($"◫ En-Boy: {lbl}"); } catch { } });
        }
        mVideo.Items.Add(mAspect);
        var mCrop = new MenuItem { Header = "✂  Kenar Kırpma" };
        foreach (var (lbl, crp) in new (string, string?)[] { ("Kapalı", null), ("16:9", "16:9"), ("21:9", "21:9") })
        {
            var c = crp;
            AddTo(mCrop, lbl, () => { try { if (_mp != null) _mp.CropGeometry = c; ShowOsd($"✂ Kırpma: {lbl}"); } catch { } });
        }
        mVideo.Items.Add(mCrop);
        AddTo(mVideo, "↻  90° Döndür (R)", RotateVideo90, enabled: _hasLoadedMedia && !_isAudioMode);
        AddTo(mVideo, "◎  Kayıpsız PNG Kare Yakala (Shift+S)", TakeLosslessSnapshot, enabled: _hasLoadedMedia && !_isAudioMode);
        menu.Items.Add(mVideo);

        // 4. Altyazı (Subtitles)
        var mSub = new MenuItem { Header = "◇  Altyazı" };
        var sTracks = _mp?.SpuDescription;
        if (sTracks != null && sTracks.Length > 0)
        {
            var mSubTracks = new MenuItem { Header = "Altyazı Kanalları" };
            foreach (var t in sTracks)
            {
                int id = t.Id;
                string name = t.Name;
                bool active = id == _mp!.Spu;
                AddTo(mSubTracks, (active ? "✓  " : "     ") + name, () =>
                {
                    _mp.SetSpu(id);
                    if (!string.IsNullOrEmpty(_currentFilePath)) App.ResumeDb.SaveFolderTrackPref(_currentFilePath, null, name);
                    ShowOsd($"◇ Altyazı: {name}");
                }, bold: active);
            }
            mSub.Items.Add(mSubTracks);
            mSub.Items.Add(new Separator());
        }
        AddTo(mSub, "▤  Harici Altyazı Ekle (.srt / .ass / .vtt)...", LoadExternalSubtitleDialog, enabled: _hasLoadedMedia);
        AddTo(mSub, "+  İkincil Altyazı (Çift Altyazı Aç/Kapa)", ToggleDualSubtitle, enabled: _hasLoadedMedia);
        AddTo(mSub, "◎  Online Altyazı Ara (Ctrl+D)...", OpenSubtitleSearch);
        mSub.Items.Add(new Separator());
        AddTo(mSub, "⏱  Altyazı Gecikmesi -50ms (G)", () => AdjustSubtitleDelay(-50), enabled: _hasLoadedMedia);
        AddTo(mSub, "⏱  Altyazı Gecikmesi +50ms (H)", () => AdjustSubtitleDelay(+50), enabled: _hasLoadedMedia);
        menu.Items.Add(mSub);

        // 5. Araçlar (Tools) — Classic Pro Tools Menu!
        var mTools = new MenuItem { Header = "⌘  Araçlar (Tools)" };
        AddTo(mTools, "◈  Görünüm & Özelleştirme Stüdyosu", () => AppearanceBtn_Click(this, new RoutedEventArgs()));
        AddTo(mTools, "≡  Ses & Görüntü Stüdyosu (E)", () => StudioBtn_Click(this, new RoutedEventArgs()));
        AddTo(mTools, "⌨  Kısayollar & Fare Ayarları (Ctrl+K)", () => ShortcutsBtn_Click(this, new RoutedEventArgs()));
        mTools.Items.Add(new Separator());
        AddTo(mTools, "✂  A-B Aralığını Klip (MP4) Kaydet (Ctrl+E)", () => _ = ExportAbClipAsync(false), enabled: _hasLoadedMedia && !_isAudioMode);
        AddTo(mTools, "▤  A-B Aralığını GIF Olarak Kaydet", () => _ = ExportAbClipAsync(true), enabled: _hasLoadedMedia && !_isAudioMode);
        AddTo(mTools, "▤  Sahne Önizleme Izgarası (4×4 Storyboard)", OpenStoryboardWindow, enabled: _hasLoadedMedia && !_isAudioMode && !string.IsNullOrEmpty(_currentFilePath));
        AddTo(mTools, "◇  Sahne Yer İmi Ekle (Ctrl+B)", () => AddBookmarkBtn_Click(this, new RoutedEventArgs()), enabled: _hasLoadedMedia);
        mTools.Items.Add(new Separator());
        var mSleep = new MenuItem { Header = "⏰  Uyku Zamanlayıcısı" };
        AddTo(mSleep, "✕  Zamanlayıcıyı Kapat", () => { _sleepAtUtc = null; _sleepAfterEpisode = false; SleepBadge.Visibility = Visibility.Collapsed; ShowOsd("⏰ Uyku zamanlayıcısı kapatıldı"); });
        AddTo(mSleep, "▸  Bölüm Bitince Kapat", () => { _sleepAtUtc = null; _sleepAfterEpisode = true; _sleepPcMode = false; SleepBadgeText.Text = "⏰ Bölüm sonu"; SleepBadge.Visibility = Visibility.Visible; ShowOsd("⏰ Bölüm bitince kapatılacak"); });
        AddTo(mSleep, "⏱  15 Dakika Sonra Kapat", () => SetSleepTimer(15, false));
        AddTo(mSleep, "⏱  30 Dakika Sonra Kapat", () => SetSleepTimer(30, false));
        AddTo(mSleep, "⏱  60 Dakika Sonra Kapat", () => SetSleepTimer(60, false));
        AddTo(mSleep, "☾  30 Dakika Sonra PC'yi Uyut", () => SetSleepTimer(30, true));
        mTools.Items.Add(mSleep);
        AddTo(mTools, "◎  Birlikte İzle / Oda Senkron (Ctrl+W)", () => WatchTogetherBtn_Click(this, new RoutedEventArgs()));
        AddTo(mTools, "▤  Medya İstatistikleri — Stats for Nerds (Tab)", ToggleStatsHud);
        AddTo(mTools, "▤  Tanı Günlüğünü Aç (pulse.log)", PulseLogger.OpenLogFile);
        AddTo(mTools, "▤  Sürüm & Yama Notları / Güncelleme Merkezi", OpenPulseChangelogWindow);
        mTools.Items.Add(new Separator());
        AddTo(mTools, "↻  Güncellemeleri Kontrol Et (GitHub)", () => _ = CheckPlayerUpdatesAsync(manual: true));
        menu.Items.Add(mTools);

        // 6. Oynatma Listesi (Playlist)
        var mList = new MenuItem { Header = $"☰  Oynatma Listesi ({_playlist.Count})" };
        AddTo(mList, PlaylistDrawer.IsVisible ? "Listeyi Gizle (Q)" : "Listeyi Göster (Q)", () => PlaylistToggleBtn_Click(this, new RoutedEventArgs()));
        AddTo(mList, _shuffleEnabled ? "✓  Karıştır (Shuffle) — Açık" : "⇄  Karıştır (Shuffle)", () => PlaylistShuffleBtn_Click(this, new RoutedEventArgs()));
        AddTo(mList, "↻  Tekrar Modunu Değiştir", () => PlaylistRepeatBtn_Click(this, new RoutedEventArgs()));
        mList.Items.Add(new Separator());
        AddTo(mList, "▤  Klasörden Çek...", () => PlaylistImportFolderBtn_Click(this, new RoutedEventArgs()));
        AddTo(mList, "◎  Online Liste Çek (YouTube / URL)...", PullOnlinePlaylistDialog);
        AddTo(mList, "↓  Listeyi Kaydet / Yeni Liste Oluştur...", () => PlaylistSaveAsBtn_Click(this, new RoutedEventArgs()));
        menu.Items.Add(mList);

        menu.Items.Add(new Separator());
        AddTo(menu, "▤  Dosya Aç (Ctrl+O)", () => OpenFileBtn_Click(this, new RoutedEventArgs()));
        AddTo(menu, "◎  URL / Yayın Aç (Ctrl+U)", () => OpenUrlBtn_Click(this, new RoutedEventArgs()));

        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void PlaylistSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            PlaylistSearchBox.Text = "";
            OverlayRoot.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && PlaylistBox.Items.Count > 0)
        {
            if (PlaylistBox.Items[0] is ListBoxItem li && li.Tag is PlaylistEntry entry)
            {
                var list = GetViewedTrackList();
                int idx = list.IndexOf(entry);
                if (!string.IsNullOrWhiteSpace(_viewedPlaylistName) && idx >= 0)
                    PlayViewedPlaylistFrom(idx);
                else
                    PlayPlaylistEntry(entry);
                OverlayRoot.Focus();
            }
            e.Handled = true;
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawChapterMarkers();
        UpdateResponsiveLayout();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        if (_videoZoom > 1.01) ApplyVideoZoom(_videoZoom);
    }

    private void UpdateResponsiveLayout()
    {
        if (BottomBar == null || TopBar == null) return;
        if (_isWindowShade) return;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;

        bool isFull = w >= 880;
        bool isMedium = w >= 640 && w < 880;
        bool isMiniWidth = w >= 450 && w < 640;
        bool isNarrow = w < 450;

        // 1. BottomBar margins, padding, compact time row & zero-clip button budget
        var cfg = App.Settings.Data;
        bool isDocked = string.Equals(cfg.ControlBarStyle, "docked", StringComparison.OrdinalIgnoreCase);
        bool isCompactBar = string.Equals(cfg.ControlBarStyle, "compact", StringComparison.OrdinalIgnoreCase);
        int rad = Math.Clamp(cfg.CornerStyleRadius, 4, 26);

        if (isFull)
        {
            BottomBar.Margin = isDocked ? new Thickness(0) : (isCompactBar ? new Thickness(64, 0, 64, 12) : new Thickness(26, 0, 26, 18));
            BottomBar.Padding = isCompactBar ? new Thickness(14, 7, 14, 7) : new Thickness(18, 12, 18, 11);
            BottomBar.CornerRadius = isDocked ? new CornerRadius(0) : new CornerRadius(rad);
            CompactTimeRow.Visibility = Visibility.Collapsed;
            TimeText.Visibility = Visibility.Visible;
            VolPctText.Visibility = cfg.ShowVolumePercent ? Visibility.Visible : Visibility.Collapsed;
            VolumeSlider.Width = 92;
        }
        else if (isMedium)
        {
            BottomBar.Margin = isDocked ? new Thickness(0) : new Thickness(14, 0, 14, 12);
            BottomBar.Padding = isCompactBar ? new Thickness(11, 7, 11, 7) : new Thickness(14, 10, 14, 9);
            BottomBar.CornerRadius = isDocked ? new CornerRadius(0) : new CornerRadius(Math.Min(rad, 16));
            CompactTimeRow.Visibility = Visibility.Collapsed;
            TimeText.Visibility = Visibility.Visible;
            VolPctText.Visibility = Visibility.Collapsed;
            VolumeSlider.Width = 68;
        }
        else if (isMiniWidth)
        {
            BottomBar.Margin = isDocked ? new Thickness(0) : new Thickness(10, 0, 10, 8);
            BottomBar.Padding = new Thickness(10, 7, 10, 7);
            BottomBar.CornerRadius = isDocked ? new CornerRadius(0) : new CornerRadius(Math.Min(rad, 14));
            CompactTimeRow.Visibility = Visibility.Visible;
            TimeText.Visibility = Visibility.Collapsed;
            VolPctText.Visibility = Visibility.Collapsed;
            VolumeSlider.Width = 60;
        }
        else // Sidebar / Narrow (330..449px) — mathematically guaranteed < 280px inner width!
        {
            BottomBar.Margin = isDocked ? new Thickness(0) : new Thickness(8, 0, 8, 8);
            BottomBar.Padding = new Thickness(9, 7, 9, 7);
            BottomBar.CornerRadius = isDocked ? new CornerRadius(0) : new CornerRadius(Math.Min(rad, 12));
            CompactTimeRow.Visibility = Visibility.Visible;
            TimeText.Visibility = Visibility.Collapsed;
            VolPctText.Visibility = Visibility.Collapsed;
            VolumeSlider.Width = 50;
        }

        // Tighten icon widths smoothly when narrow so ZERO buttons ever clip off the right edge
        double iconW = isNarrow ? 26 : (isMiniWidth ? 28 : 32);
        PrevBtn.Width = iconW;
        NextBtn.Width = iconW;
        MuteBtn.Width = isNarrow ? 26 : 30;
        PlayPauseBtn.Width = isNarrow ? 32 : (isMiniWidth ? 34 : 38);
        PlayPauseBtn.Height = isNarrow || isMiniWidth ? 30 : 34;
        StudioBtn.Width = iconW;
        PlaylistBtn.Width = iconW;
        MoreMenuBtn.Width = isNarrow ? 28 : 30;
        FullscreenBtn.Width = iconW;
        AudioTrackBtn.Width = iconW;
        SubtitleBtn.Width = iconW;
        OpenBtn.Width = iconW;

        // Secondary buttons collapse cleanly into MoreMenuBtn (⋯) at smaller widths or when hidden in Appearance Studio
        var botExtraVis = (isFull && cfg.ShowBottomExtraTools) ? Visibility.Visible : Visibility.Collapsed;
        var topQuickVis = (isFull && cfg.ShowTopQuickTools) ? Visibility.Visible : Visibility.Collapsed;
        SpeedBtn.Visibility = botExtraVis;
        AbLoopBtn.Visibility = botExtraVis;
        SnapBtn.Visibility = botExtraVis;
        ShortcutsBtn.Visibility = botExtraVis;
        UrlBtn.Visibility = topQuickVis;
        WatchTogetherBtn.Visibility = topQuickVis;
        SleepBtn.Visibility = topQuickVis;
        BookmarkBtn.Visibility = topQuickVis;

        // Keep Open / AudioTrack / Subtitle visible when there is room, and always reachable via (⋯)
        OpenBtn.Visibility = (isFull || isMedium) ? Visibility.Visible : Visibility.Collapsed;
        AudioTrackBtn.Visibility = (isFull || isMedium || (isMiniWidth && !_isAudioMode)) ? Visibility.Visible : Visibility.Collapsed;
        SubtitleBtn.Visibility = (isFull || isMedium || (isMiniWidth && !_isAudioMode)) ? Visibility.Visible : Visibility.Collapsed;

        // Hide MediaInfoBadge & VersionBadge on narrow top bars or when hidden in Appearance Studio
        if (MediaInfoBadge != null && _hasLoadedMedia)
            MediaInfoBadge.Visibility = (cfg.ShowMediaBadges && w >= 480 && !string.IsNullOrEmpty(MediaInfoText.Text)) ? Visibility.Visible : Visibility.Collapsed;
        if (PulseVersionBtn != null)
            PulseVersionBtn.Visibility = (cfg.ShowMediaBadges && w >= 580) ? Visibility.Visible : Visibility.Collapsed;

        // 2. Highlight active Mini / Sidebar mode buttons in TopBar
        var activeFg = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        var activeBg = new SolidColorBrush(Color.FromArgb(52, 139, 92, 246));
        var normalFg = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        if (PinBtn != null)
        {
            PinBtn.Foreground = _isMiniPiP ? activeFg : normalFg;
            PinBtn.Background = _isMiniPiP ? activeBg : Brushes.Transparent;
        }
        if (SidebarModeBtn != null)
        {
            SidebarModeBtn.Foreground = _isSidebarMode ? activeFg : normalFg;
            SidebarModeBtn.Background = _isSidebarMode ? activeBg : Brushes.Transparent;
        }

        // 3. Music Stage + MusicMiniCard + MusicQuickBar (Mathematically ZERO overlap at EVERY size!)
        if (_isAudioMode && _hasLoadedMedia)
        {
            bool useSidebarDockedCard = _isSidebarMode && PlaylistDrawer.IsVisible;
            bool useCompactMiniCard = useSidebarDockedCard || h < 470 || w < 520;

            if (useCompactMiniCard)
            {
                MusicFullStage.Visibility = Visibility.Collapsed;
                MusicQuickBar.Visibility = Visibility.Collapsed;
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
                MusicMiniCard.Visibility = Visibility.Visible;

                if (_isSidebarMode)
                {
                    MusicMiniCard.VerticalAlignment = VerticalAlignment.Top;
                    MusicMiniCard.Margin = new Thickness(10, 46, 10, 0);
                    MusicMiniCoverFrame.Width = 76;
                    MusicMiniCoverFrame.Height = 76;
                    MiniDockSideBtn.Visibility = Visibility.Visible;
                }
                else
                {
                    MusicMiniCard.VerticalAlignment = VerticalAlignment.Center;
                    MusicMiniCard.Margin = new Thickness(12, 44, 12, 92);
                    double coverSz = h < 235 ? 68 : 82;
                    MusicMiniCoverFrame.Width = coverSz;
                    MusicMiniCoverFrame.Height = coverSz;
                    MiniDockSideBtn.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                MusicMiniCard.Visibility = Visibility.Collapsed;
                MusicFullStage.Visibility = Visibility.Visible;
                bool showQuickBar = cfg.ShowMusicQuickBar && w >= 680 && h >= 540;
                MusicQuickBar.Visibility = showQuickBar ? Visibility.Visible : Visibility.Collapsed;
                MusicFullStage.Margin = showQuickBar
                    ? new Thickness(20, 46, 20, 148)
                    : new Thickness(16, 46, 16, 108);
                double bigCover = Math.Clamp((h - 330) * 0.65, 110, 210);
                MusicCoverFrame.Width = bigCover;
                MusicCoverFrame.Height = bigCover;
                MusicTitleText.FontSize = w < 640 ? 18 : 22;
                MusicTitleText.MaxWidth = Math.Max(240, w - 72);
            }
        }
        else
        {
            MusicMiniCard.Visibility = Visibility.Collapsed;
            MusicQuickBar.Visibility = Visibility.Collapsed;
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
        }

        // 4. PlaylistDrawer layout: Docked full-width below Now Playing Card in Sidebar Mode, or clean floating overlay
        if (PlaylistDrawer != null)
        {
            if (_isSidebarMode)
            {
                PlaylistDrawer.HorizontalAlignment = HorizontalAlignment.Stretch;
                PlaylistDrawer.Width = double.NaN;
                double topOffset = (_isAudioMode && _hasLoadedMedia) ? 168 : 46;
                PlaylistDrawer.Margin = new Thickness(10, topOffset, 10, 102);
            }
            else if (w < 460)
            {
                PlaylistDrawer.HorizontalAlignment = HorizontalAlignment.Stretch;
                PlaylistDrawer.Width = double.NaN;
                PlaylistDrawer.Margin = new Thickness(10, 44, 10, 96);
            }
            else
            {
                PlaylistDrawer.HorizontalAlignment = HorizontalAlignment.Right;
                PlaylistDrawer.Width = Math.Min(366, Math.Max(290, w - 40));
                PlaylistDrawer.Margin = new Thickness(0, 46, 14, isFull ? 116 : 98);
            }
        }
    }

    private void TakeLosslessSnapshot()
    {
        if (_mp == null || !_hasLoadedMedia || _isAudioMode)
        {
            ShowOsd("◎ Kare yakalamak için bir video açık olmalı");
            return;
        }
        try
        {
            var pics = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "AetherPlayer");
            Directory.CreateDirectory(pics);
            var safe = string.Concat(_currentDisplayTitle.Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)));
            if (string.IsNullOrWhiteSpace(safe)) safe = "AetherPulse";
            if (safe.Length > 40) safe = safe[..40];
            var outFile = System.IO.Path.Combine(pics, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            bool ok = _mp.TakeSnapshot(0, outFile, 0, 0);
            ShowOsd(ok ? $"◎ Kare kaydedildi: {System.IO.Path.GetFileName(outFile)}" : "Kare yakalanamadı");
        }
        catch { }
    }

    private void AdjustSubtitleDelay(int deltaMs)
    {
        if (_mp == null) return;
        try
        {
            long newDelayUs = _mp.SpuDelay + (deltaMs * 1000L);
            _mp.SetSpuDelay(newDelayUs);
            ShowOsd($"◇ Altyazı Gecikmesi: {newDelayUs / 1000} ms");
        }
        catch { }
    }

    private void CycleAudioTrack()
    {
        if (_mp == null) return;
        var tracks = _mp.AudioTrackDescription;
        if (tracks == null || tracks.Length <= 1) { ShowOsd("♫ Tek ses kanalı"); return; }
        int curIdx = Array.FindIndex(tracks, t => t.Id == _mp.AudioTrack);
        var next = tracks[(curIdx + 1) % tracks.Length];
        _mp.SetAudioTrack(next.Id);
        App.ResumeDb.SaveFolderTrackPref(_currentFilePath, next.Name, null);
        ShowOsd($"♫ Ses Kanalı: {next.Name}");
    }

    private void CycleSubtitleTrack()
    {
        if (_mp == null) return;
        var tracks = _mp.SpuDescription;
        if (tracks == null || tracks.Length == 0)
        {
            LoadExternalSubtitleDialog();
            return;
        }
        int curIdx = Array.FindIndex(tracks, t => t.Id == _mp.Spu);
        var next = tracks[(curIdx + 1) % tracks.Length];
        _mp.SetSpu(next.Id);
        App.ResumeDb.SaveFolderTrackPref(_currentFilePath, null, next.Name);
        ShowOsd($"◇ Altyazı: {next.Name}");
    }

    private void LoadExternalSubtitleDialog()
    {
        if (_mp == null) return;
        var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Altyazı (*.ass;*.ssa;*.srt;*.vtt)|*.ass;*.ssa;*.srt;*.vtt" };
        if (ofd.ShowDialog(this) == true)
        {
            var safeSub = SubtitleOverlayService.EnsureUtf8SubtitleCopy(ofd.FileName);
            _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(safeSub).AbsoluteUri, true);
            ShowOsd($"◇ Altyazı yüklendi: {System.IO.Path.GetFileName(ofd.FileName)}");
        }
    }

    private void ToggleDualSubtitle()
    {
        if (!_dualSub.HasSubtitles)
        {
            var ofd = new Microsoft.Win32.OpenFileDialog { Title = "İkincil Altyazı Seç", Filter = "Altyazı (*.srt;*.vtt;*.ass;*.ssa)|*.srt;*.vtt;*.ass;*.ssa" };
            if (ofd.ShowDialog(this) == true && _dualSub.LoadFile(ofd.FileName))
            {
                _dualSubEnabled = true;
                ShowOsd($"◇ İkincil altyazı aktif: {_dualSub.LoadedFileName}");
            }
            return;
        }
        _dualSubEnabled = !_dualSubEnabled;
        if (!_dualSubEnabled) DualSubtitleBorder.Visibility = Visibility.Collapsed;
        ShowOsd(_dualSubEnabled ? "◇ İkincil Altyazı: AÇIK" : "◇ İkincil Altyazı: KAPALI");
    }

    // ── Event Handlers ────────────────────────────────────────────────────────
    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        long now = Environment.TickCount64;
        if (_barsVisible && now - _lastMouseMoveTick < 120) return;
        _lastMouseMoveTick = now;
        ShowControlsTemporarily();
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        _hideControlsTimer.Stop();
        Cursor = Cursors.Arrow;
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        Cursor = Cursors.Arrow;
    }

    private static bool IsInsideScrollableControl(DependencyObject? dep)
    {
        var cur = dep;
        while (cur != null)
        {
            if (cur is ScrollViewer or ListBox or ComboBox or TextBoxBase)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        // NEVER hijack scroll wheel when over any settings/tool window, playlist drawer, welcome screen, bars, menus, or scrollable controls!
        if (WelcomeOverlay.IsVisible || PlaylistDrawer.IsMouseOver || TopBar.IsMouseOver || BottomBar.IsMouseOver || _isMenuOpen)
            return;
        if (IsAnyToolWindowActive() || IsCursorOverAnyToolWindow())
            return;
        if (e.OriginalSource is DependencyObject dep && IsInsideScrollableControl(dep))
            return;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            _videoZoom = Math.Round(Math.Clamp(_videoZoom + (e.Delta > 0 ? 0.1 : -0.1), 1.0, 2.5), 2);
            ApplyVideoTransform();
            ShowOsd($"⌕ Yakınlaştırma: {_videoZoom:0.0}x");
            e.Handled = true;
            return;
        }
        if (!App.Settings.Data.WheelEnabled) return;
        e.Handled = true;
        if (string.Equals(App.Settings.Data.WheelAction, "seek", StringComparison.OrdinalIgnoreCase))
        {
            int step = Math.Max(1, App.Settings.Data.ShortSeekSeconds) * 1000;
            SeekRelativeMs(e.Delta > 0 ? +step : -step);
        }
        else
        {
            AdjustVolume(e.Delta > 0 ? +5 : -5);
        }
    }

    private void VideoSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (WelcomeOverlay.IsVisible || !_hasLoadedMedia || _isWindowShade || WindowShadeOverlay.IsMouseOver) return;
        if (TopBar.IsMouseOver || BottomBar.IsMouseOver || PlaylistDrawer.IsMouseOver || NextEpCard.IsMouseOver || MusicQuickBar.IsMouseOver || MusicMiniCard.IsMouseOver) return;
        if (IsCursorOverAnyToolWindow()) return;

        // Only focus OverlayRoot if no Settings/Studio tool window is currently active.
        // Single left-click NEVER pauses or toggles playback (prevents accidental pauses when focusing the window).
        if (!IsAnyToolWindowActive())
            OverlayRoot.Focus();

        if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left && App.Settings.Data.DoubleClickEnabled)
        {
            if (string.Equals(App.Settings.Data.DoubleClickAction, "play_pause", StringComparison.OrdinalIgnoreCase))
                TogglePlayPause(allowOpenDialogIfEmpty: false);
            else
                ToggleFullscreen();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (Keyboard.FocusedElement is TextBoxBase) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Always-available safety keys
        if (key == Key.Escape)
        {
            if (_isFullscreen) ToggleFullscreen();
            else if (PlaylistDrawer.IsVisible)
            {
                PlaylistDrawer.Visibility = Visibility.Collapsed;
                UpdateResponsiveLayout();
            }
            e.Handled = true;
            return;
        }
        if (key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Alt && (key == Key.Left || key == Key.Right))
        {
            JumpChapter(key == Key.Right ? +1 : -1);
            e.Handled = true;
            return;
        }

        if (TryExecuteShortcut(Keyboard.Modifiers, key, out _))
            e.Handled = true;
    }

    private bool TryExecuteShortcut(ModifierKeys mods, Key key, out string? executedLabel)
    {
        executedLabel = null;
        if (!App.Settings.TryMatchAction(mods, key, out var actionId)) return false;

        int shortMs = Math.Max(1, App.Settings.Data.ShortSeekSeconds) * 1000;
        int longMs = Math.Max(5, App.Settings.Data.LongSeekSeconds) * 1000;

        switch (actionId)
        {
            case "play_pause": TogglePlayPause(allowOpenDialogIfEmpty: false); break;
            case "fullscreen": ToggleFullscreen(); break;
            case "pip_mini": PinBtn_Click(this, new RoutedEventArgs()); break;
            case "sidebar_mode": ToggleSidebarMode(); break;
            case "window_shade": ToggleWindowShade(); break;
            case "mute": MuteBtn_Click(this, new RoutedEventArgs()); break;
            case "seek_back_short": SeekRelativeMs(-shortMs); break;
            case "seek_fwd_short": SeekRelativeMs(+shortMs); break;
            case "seek_back_long": SeekRelativeMs(-longMs); break;
            case "seek_fwd_long": SeekRelativeMs(+longMs); break;
            case "vol_up": AdjustVolume(+5); break;
            case "vol_down": AdjustVolume(-5); break;
            case "speed_up": SetSpeed(_playbackSpeed + 0.25); break;
            case "speed_down": SetSpeed(_playbackSpeed - 0.25); break;
            case "speed_reset": SetSpeed(1.0); break;
            case "cycle_sub": CycleSubtitleTrack(); break;
            case "toggle_dual_sub": ToggleDualSubtitle(); break;
            case "sub_delay_minus": AdjustSubtitleDelay(-50); break;
            case "sub_delay_plus": AdjustSubtitleDelay(+50); break;
            case "cycle_audio": CycleAudioTrack(); break;
            case "next_ep": NextBtn_Click(this, new RoutedEventArgs()); break;
            case "prev_ep": PrevBtn_Click(this, new RoutedEventArgs()); break;
            case "next_frame":
                try { _mp?.NextFrame(); ShowCenterOsd("⇥", "+1 Kare"); } catch { }
                break;
            case "ab_loop": AbLoopBtn_Click(this, new RoutedEventArgs()); break;
            case "snapshot": TakeLosslessSnapshot(); break;
            case "toggle_playlist": PlaylistToggleBtn_Click(this, new RoutedEventArgs()); break;
            case "open_studio": StudioBtn_Click(this, new RoutedEventArgs()); break;
            case "open_file": OpenFileBtn_Click(this, new RoutedEventArgs()); break;
            case "open_url": OpenUrlBtn_Click(this, new RoutedEventArgs()); break;
            case "open_shortcuts": ShortcutsBtn_Click(this, new RoutedEventArgs()); break;
            case "add_bookmark": AddBookmarkBtn_Click(this, new RoutedEventArgs()); break;
            case "toggle_stats": ToggleStatsHud(); break;
            case "rotate_video": RotateVideo90(); break;
            case "export_clip": _ = ExportAbClipAsync(asGif: false); break;
            case "open_sub_search": OpenSubtitleSearch(); break;
            case "open_watch_together": WatchTogetherBtn_Click(this, new RoutedEventArgs()); break;
            default: return false;
        }
        executedLabel = PlayerSettingsService.Definitions.FirstOrDefault(d => d.ActionId == actionId)?.Label ?? actionId;
        return true;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        var droppedEntries = new List<PlaylistEntry>();
        foreach (var f in files)
        {
            if (Directory.Exists(f))
            {
                droppedEntries.AddRange(PlaylistManagerService.ImportFolder(f, includeSubfolders: true));
            }
            else if (PlaylistManagerService.IsPlaylistFile(f))
            {
                droppedEntries.AddRange(PlaylistManagerService.ImportPlaylistFile(f));
            }
            else if (EpisodeDetector.IsSubtitleFile(f) && _mp != null && _hasLoadedMedia)
            {
                try
                {
                    var safeSub = SubtitleOverlayService.EnsureUtf8SubtitleCopy(f);
                    _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(safeSub).AbsoluteUri, true);
                    ShowOsd($"◇ Altyazı yüklendi: {System.IO.Path.GetFileName(f)}");
                }
                catch { }
            }
            else if (EpisodeDetector.IsMediaFile(f))
            {
                droppedEntries.Add(new PlaylistEntry { Source = f, Title = System.IO.Path.GetFileNameWithoutExtension(f), IsStream = false });
            }
        }
        if (droppedEntries.Count > 0)
        {
            if (droppedEntries.Count > 1)
            {
                foreach (var it in droppedEntries)
                {
                    if (!_playlist.Any(p => string.Equals(p.Source, it.Source, StringComparison.OrdinalIgnoreCase)))
                        _playlist.Add(it);
                }
                RefreshPlaylistUi();
                UpdateMusicQueueBadge();
                PlayPlaylistEntry(droppedEntries[0]);
                ShowOsd($"☰ {droppedEntries.Count} öğe listeye eklendi");
            }
            else
            {
                PlayPlaylistEntry(droppedEntries[0]);
            }
        }
    }

    private void SeekSlider_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _isSeeking = true;
        SeekSlider.CaptureMouse();
        if (_mp != null && _mp.Length > 0 && SeekSlider.ActualWidth > 1)
        {
            double ratio = ComputeTrackRatio(SeekSlider, e.GetPosition(SeekSlider));
            SeekSlider.Value = ratio * 1000.0;
            long target = (long)(ratio * _mp.Length);
            _mp.Time = target;
            SetDisplayTime(target, _mp.Length);
            _lastDragSeekTick = Environment.TickCount64;
        }
    }

    private void SeekSlider_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        bool wasSeeking = _isSeeking;
        _isSeeking = false;
        if (SeekSlider.IsMouseCaptured) SeekSlider.ReleaseMouseCapture();
        if (!SeekSlider.IsMouseOver)
        {
            HoverPreviewBorder.Visibility = Visibility.Collapsed;
            _thumbService.CancelPending();
        }
        if (!wasSeeking || _mp == null || _mp.Length <= 0) return;
        long target = (long)(SeekSlider.Value / 1000.0 * _mp.Length);
        _mp.Time = target;
        SetDisplayTime(target, _mp.Length);
        BroadcastSyncIfActive("seek");
    }

    private void SeekSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isSeeking = false;
        if (!SeekSlider.IsMouseOver)
        {
            HoverPreviewBorder.Visibility = Visibility.Collapsed;
            _thumbService.CancelPending();
        }
    }

    private double _lastHoverOverlayX;

    private void PositionHoverPreview(double overlayX, double bottomOffset, bool hasThumbVisible)
    {
        // Keep Margin.Left = 0 ALWAYS so Measure().DesiredSize.Width is never polluted by previous horizontal offset!
        HoverPreviewBorder.Margin = new Thickness(0, 0, 0, bottomOffset);
        HoverPreviewBorder.Visibility = Visibility.Visible;
        HoverPreviewBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double previewWidth = HoverPreviewBorder.DesiredSize.Width > 0
            ? HoverPreviewBorder.DesiredSize.Width
            : (hasThumbVisible ? 216 : 56);
        double maxLeft = Math.Max(10, OverlayRoot.ActualWidth - previewWidth - 10);
        double leftX = Math.Clamp(overlayX - (previewWidth / 2.0), 10, maxLeft);
        HoverPreviewTranslate.X = leftX;
    }

    private async void SeekSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (_mp == null || _mp.Length <= 0 || !_hasLoadedMedia) return;
        double ratio = ComputeTrackRatio(SeekSlider, e.GetPosition(SeekSlider));
        double sec = (_mp.Length / 1000.0) * ratio;

        if (_isSeeking && e.LeftButton == MouseButtonState.Pressed)
        {
            SeekSlider.Value = ratio * 1000.0;
            SetDisplayTime((long)(sec * 1000), _mp.Length);
            long nowTick = Environment.TickCount64;
            if (nowTick - _lastDragSeekTick >= 75)
            {
                _lastDragSeekTick = nowTick;
                _mp.Time = (long)(ratio * _mp.Length);
            }
        }
        else if (_isSeeking && e.LeftButton != MouseButtonState.Pressed)
        {
            _isSeeking = false;
            if (SeekSlider.IsMouseCaptured) SeekSlider.ReleaseMouseCapture();
        }

        if (!App.Settings.Data.ShowHoverPreview)
        {
            HoverPreviewBorder.Visibility = Visibility.Collapsed;
            return;
        }

        HoverPreviewTime.Text = FormatTime((long)(sec * 1000));
        bool showThumb = _thumbService.IsAvailable && !string.IsNullOrEmpty(_currentFilePath) && !_isAudioMode;
        if (!showThumb)
            HoverPreviewImg.Visibility = Visibility.Collapsed;

        bool hasThumbVisible = HoverPreviewImg.Visibility == Visibility.Visible;
        HoverPreviewBorder.Padding = hasThumbVisible ? new Thickness(5) : new Thickness(9, 4, 9, 4);
        HoverPreviewBorder.CornerRadius = new CornerRadius(hasThumbVisible ? 10 : 8);
        HoverPreviewTime.Margin = hasThumbVisible ? new Thickness(0, 4, 0, 1) : new Thickness(0);

        double overlayX = e.GetPosition(OverlayRoot).X;
        _lastHoverOverlayX = overlayX;
        double bottomOffset = (BottomBar.ActualHeight > 0 ? BottomBar.ActualHeight : 76) + BottomBar.Margin.Bottom + 8;
        PositionHoverPreview(overlayX, bottomOffset, hasThumbVisible);

        if (showThumb)
        {
            long reqId = ++_hoverReqSeq;
            var bmp = await _thumbService.GetFrameAsync(_currentFilePath, sec);
            if (reqId == _hoverReqSeq && bmp != null && HoverPreviewBorder.IsVisible)
            {
                HoverPreviewImg.Source = bmp;
                HoverPreviewImg.Visibility = Visibility.Visible;
                HoverPreviewBorder.Padding = new Thickness(5);
                HoverPreviewBorder.CornerRadius = new CornerRadius(10);
                HoverPreviewTime.Margin = new Thickness(0, 4, 0, 1);
                double curBottomOffset = (BottomBar.ActualHeight > 0 ? BottomBar.ActualHeight : 76) + BottomBar.Margin.Bottom + 8;
                PositionHoverPreview(_lastHoverOverlayX, curBottomOffset, hasThumbVisible: true);
            }
        }
    }

    private void SeekSlider_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isSeeking) return;
        _hoverReqSeq++;
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        _thumbService.CancelPending();
    }

    private void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => TogglePlayPause(allowOpenDialogIfEmpty: true);

    private void PrevBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = _playlist.FindIndex(p => string.Equals(p.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase));
        if (idx > 0) PlayPlaylistEntry(_playlist[idx - 1]);
        else if (_repeatMode == 2 && _playlist.Count > 0) PlayPlaylistEntry(_playlist[^1]);
    }

    private void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        var next = GetNextPlaylistEntry(allowWrap: _repeatMode == 2);
        if (next != null) PlayPlaylistEntry(next);
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        _isMuted = !_isMuted;
        _mp.Mute = _isMuted;
        App.Settings.Data.IsMuted = _isMuted;
        _volumeSaveTimer.Stop();
        _volumeSaveTimer.Start();
        SetMuteIcons(_isMuted ? "×" : "♫");
        int vol = (int)Math.Round(VolumeSlider.Value);
        ShowOsd(_isMuted ? "× Sessiz" : $"♫ Ses: %{vol}");
    }

    private void TimeText_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _showRemainingTime = !_showRemainingTime;
        ShowOsd(_showRemainingTime ? "⏱ Kalan süre gösterimi" : "⏱ Geçen süre gösterimi");
    }

    private void JumpChapter(int delta)
    {
        if (_mp == null || _cachedChapters == null || _cachedChapters.Length <= 1) return;
        long cur = _mp.Time;
        int curIdx = 0;
        for (int i = 0; i < _cachedChapters.Length; i++)
        {
            if (_cachedChapters[i].TimeOffset <= cur + 1200) curIdx = i;
        }
        int target = Math.Clamp(curIdx + delta, 0, _cachedChapters.Length - 1);
        var ch = _cachedChapters[target];
        _mp.Time = ch.TimeOffset;
        ShowOsd($"▤ {ch.Name ?? $"Bölüm {target + 1}"} ({FormatTime(ch.TimeOffset)})");
        BroadcastSyncIfActive("seek");
    }

    private void StopAndReturnHome()
    {
        Interlocked.Increment(ref _streamResolveRequestId);
        long stopOp = Interlocked.Increment(ref _playbackOpId);
        SaveCurrentPosition();
        CancelNextEpCountdown();
        var mpStop = _mp;
        if (mpStop != null)
            _ = Task.Run(() => { try { if (Volatile.Read(ref _playbackOpId) == stopOp) mpStop.Stop(); } catch { } });
        _currentFilePath = "";
        _currentMediaSource = "";
        _currentDisplayTitle = "";
        _isCurrentStream = false;
        _hasLoadedMedia = false;
        _isAudioMode = false;
        _abStartMs = -1;
        _abEndMs = -1;
        AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        _dualSub.Clear();
        _lyrics.Clear();
        _videoRotationDeg = 0;
        _videoZoom = 1.0;
        _thumbService.ClearCache();
        _cachedChapters = null;
        _chaptersFetchedForCurrentMedia = false;
        _introDismissedForCurrentMedia = false;
        _lastAutoSkippedChapterStartMs = -1;
        _activeSkipChapter = null;
        SkipChapterPanel.Visibility = Visibility.Collapsed;
        DualSubtitleBorder.Visibility = Visibility.Collapsed;
        MusicModeOverlay.Visibility = Visibility.Collapsed;
        MusicMiniCard.Visibility = Visibility.Collapsed;
        MusicQuickBar.Visibility = Visibility.Collapsed;
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
        MusicQueueBadge.Visibility = Visibility.Collapsed;
        MediaInfoBadge.Visibility = Visibility.Collapsed;
        SetAlbumCoverBrush(null);
        ChapterMarkersCanvas.Children.Clear();
        AbRangeCanvas.Children.Clear();
        _hoverReqSeq++;
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        HoverPreviewImg.Source = null;
        HoverPreviewImg.Visibility = Visibility.Collapsed;
        SeekSlider.Value = 0;
        _syncingShadeControls = true;
        try { ShadeHSeekSlider.Value = 0; ShadeVSeekSlider.Value = 0; }
        finally { _syncingShadeControls = false; }
        SetDisplayTime(0, 0);
        Title = "Aether Pulse";
        TitleText.Text = "Aether Pulse";
        SetMusicTitleAndArtist("", null);
        WelcomeOverlay.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();
        RefreshRecentList();
        ShowControlsTemporarily();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mp == null || VolPctText == null) return;
        int v = (int)Math.Round(e.NewValue);
        _mp.Volume = v;
        if (!_initializingVolume && v > 0 && _isMuted)
        {
            _isMuted = false;
            _mp.Mute = false;
            App.Settings.Data.IsMuted = false;
        }
        VolPctText.Text = $"%{v}";
        VolPctText.Foreground = v > 100
            ? new SolidColorBrush(Color.FromRgb(251, 146, 60))
            : new SolidColorBrush(Color.FromRgb(148, 163, 184));
        VolumeSlider.Foreground = v > 100
            ? new SolidColorBrush(Color.FromRgb(249, 115, 22))
            : new SolidColorBrush(Color.FromRgb(192, 132, 252));
        SetMuteIcons((v == 0 || _isMuted) ? "×" : "♫");
        SyncShadeVolumeSliders(v, v > 100);
        if (!_initializingVolume)
        {
            App.Settings.Data.LastVolume = v;
            _volumeSaveTimer.Stop();
            _volumeSaveTimer.Start();
        }
    }

    private void SpeedBtn_Click(object sender, RoutedEventArgs e)
    {
        double[] speeds = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0];
        int idx = Array.FindIndex(speeds, s => Math.Abs(s - _playbackSpeed) < 0.05);
        SetSpeed(speeds[(idx + 1) % speeds.Length]);
    }

    private void AbLoopBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null || _mp.Length <= 0) return;
        if (_abStartMs < 0)
        {
            _abStartMs = _mp.Time;
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
            DrawAbRangeOverlay();
            ShowOsd($"↻ A noktası: {FormatTime(_abStartMs)}");
        }
        else if (_abEndMs < 0)
        {
            _abEndMs = _mp.Time;
            if (_abEndMs <= _abStartMs) { _abStartMs = -1; _abEndMs = -1; DrawAbRangeOverlay(); return; }
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252));
            DrawAbRangeOverlay();
            ShowOsd($"↻ A-B Döngü Aktif ({FormatTime(_abStartMs)} → {FormatTime(_abEndMs)})");
        }
        else
        {
            _abStartMs = -1;
            _abEndMs = -1;
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            DrawAbRangeOverlay();
            ShowOsd("↻ A-B Döngü Kapatıldı");
        }
    }

    private void AudioTrackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        var tracks = _mp.AudioTrackDescription;
        if (tracks == null || tracks.Length == 0) { ShowOsd("♫ Ses kanalı bulunamadı"); return; }

        var menu = new ContextMenu { PlacementTarget = AudioTrackBtn, Placement = PlacementMode.Top };
        foreach (var t in tracks)
        {
            int id = t.Id;
            string name = t.Name;
            bool active = id == _mp.AudioTrack;
            var mi = new MenuItem { Header = (active ? "✓  " : "     ") + name, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal };
            mi.Click += (_, _) =>
            {
                _mp.SetAudioTrack(id);
                App.ResumeDb.SaveFolderTrackPref(_currentFilePath, name, null);
                ShowOsd($"♫ Ses Kanalı: {name}");
            };
            menu.Items.Add(mi);
        }
        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void SubtitleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        var tracks = _mp.SpuDescription;
        var menu = new ContextMenu { PlacementTarget = SubtitleBtn, Placement = PlacementMode.Top };

        if (tracks != null && tracks.Length > 0)
        {
            foreach (var t in tracks)
            {
                int id = t.Id;
                string name = t.Name;
                bool active = id == _mp.Spu;
                var mi = new MenuItem { Header = (active ? "✓  " : "     ") + name, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal };
                mi.Click += (_, _) =>
                {
                    _mp.SetSpu(id);
                    App.ResumeDb.SaveFolderTrackPref(_currentFilePath, null, name);
                    ShowOsd($"◇ Altyazı: {name}");
                };
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
        }

        var onlineSearch = new MenuItem { Header = "◎ Online Altyazı Ara (OpenSubtitles)..." };
        onlineSearch.Click += (_, _) => OpenSubtitleSearch();
        menu.Items.Add(onlineSearch);

        var loadExt = new MenuItem { Header = "▤ Harici Altyazı Yükle (.srt / .ass / .vtt)..." };
        loadExt.Click += (_, _) => LoadExternalSubtitleDialog();
        menu.Items.Add(loadExt);

        var dualItem = new MenuItem
        {
            Header = _dualSub.HasSubtitles
                ? (_dualSubEnabled ? "✓  İkincil Altyazı (Üst) — Açık" : "     İkincil Altyazı (Üst) — Kapalı")
                : "+ İkincil Altyazı Yükle (Çift Altyazı)..."
        };
        dualItem.Click += (_, _) => ToggleDualSubtitle();
        menu.Items.Add(dualItem);

        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void SnapBtn_Click(object sender, RoutedEventArgs e) => TakeLosslessSnapshot();

    private bool HasActiveColorAdjustments() =>
        Math.Abs(_colorBrightness - 1.0) > 0.015 ||
        Math.Abs(_colorContrast - 1.0) > 0.015 ||
        Math.Abs(_colorSaturation - 1.0) > 0.015 ||
        Math.Abs(_colorGamma - 1.0) > 0.015;

    private void SyncEqualizerObjectFromSettings()
    {
        if (_equalizer == null) return;
        try
        {
            var d = App.Settings.Data;
            _equalizer.SetPreamp(Math.Clamp(d.EqPreamp, -12f, 12f));
            for (int i = 0; i < 10; i++)
            {
                float v = d.EqBands != null && i < d.EqBands.Length ? Math.Clamp(d.EqBands[i], -16f, 16f) : 0f;
                _equalizer.SetAmp(v, (uint)i);
            }
        }
        catch { }
    }

    private void ApplyEqualizerState(bool enabled, float preamp, float[] bands, string presetName)
    {
        var d = App.Settings.Data;
        d.EqEnabled = enabled;
        d.EqPreamp = Math.Clamp(preamp, -12f, 12f);
        d.EqBands = bands.Length == 10 ? bands : new float[10];
        d.EqPresetName = presetName;
        App.Settings.Save();

        if (_equalizer == null || _mp == null) return;
        try
        {
            SyncEqualizerObjectFromSettings();
            if (enabled) _mp.SetEqualizer(_equalizer);
            else _mp.UnsetEqualizer();
            ShowOsd(enabled ? $"≡ Ekolayzır: {presetName}" : "≡ Ekolayzır: Kapalı");
        }
        catch { }
    }

    private void ApplyColorStudio(double brightness, double contrast, double saturation, double gamma)
    {
        _colorBrightness = Math.Clamp(brightness, 0.3, 1.9);
        _colorContrast = Math.Clamp(contrast, 0.3, 1.9);
        _colorSaturation = Math.Clamp(saturation, 0.0, 2.5);
        _colorGamma = Math.Clamp(gamma, 0.4, 2.2);

        if (_mp == null || _libVlc == null || !_hasLoadedMedia || _isAudioMode) return;

        // On Intel Iris Xe & D3D11VA hardware decode, LibVLC's adjust filter cannot run on opaque DXGI surfaces.
        // Seamlessly switch ONCE to software decode + D3D11 render (:avcodec-hw=none :video-filter=adjust) at exact current timestamp!
        if (!_colorFilterPipelineActive && HasActiveColorAdjustments())
        {
            _colorFilterPipelineActive = true;
            long resumeAt = Math.Max(0, _mp.Time);
            bool wasPlaying = _mp.IsPlaying;
            _pendingStartMs = resumeAt;

            _currentMedia?.Dispose();
            if (_isCurrentStream && !string.IsNullOrEmpty(_lastResolvedMediaUrl))
            {
                _currentMedia = new Media(_libVlc, _lastResolvedMediaUrl, FromType.FromLocation);
                _currentMedia.AddOption(":network-caching=1200");
                if (!string.IsNullOrWhiteSpace(_lastResolvedAudioSlaveUrl))
                    _currentMedia.AddOption($":input-slave={_lastResolvedAudioSlaveUrl}");
            }
            else if (!string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
            {
                _currentMedia = new Media(_libVlc, new Uri(_currentFilePath));
        if (App.Settings.Data.NormalizeAudio)
        {
            _currentMedia.AddOption(":audio-filter=normvol");
            _currentMedia.AddOption(":norm-max-level=2.0");
        }
        if (!_isAudioMode && App.Settings.Data.VideoDeinterlace)
        {
            _currentMedia.AddOption(":deinterlace=1");
            _currentMedia.AddOption(":deinterlace-mode=yadif");
        }
            }
            else return;

            _currentMedia.AddOption(":avcodec-hw=none");
            if (_videoRotationDeg != 0)
            {
                _currentMedia.AddOption(":video-filter=transform:adjust");
                _currentMedia.AddOption($":transform-type={_videoRotationDeg}");
            }
            else
            {
                _currentMedia.AddOption(":video-filter=adjust");
            }
            _mp.Play(_currentMedia);
            _mp.SetRate((float)_playbackSpeed);
            if (!wasPlaying)
                _ = Task.Delay(300).ContinueWith(_ => Dispatcher.BeginInvoke(() => { try { _mp?.Pause(); } catch { } }));
            ShowOsd("◈ Renk Stüdyosu etkinleştirildi");
            return;
        }

        try
        {
            _mp.SetAdjustInt(VideoAdjustOption.Enable, 1);
            _mp.SetAdjustFloat(VideoAdjustOption.Brightness, (float)_colorBrightness);
            _mp.SetAdjustFloat(VideoAdjustOption.Contrast, (float)_colorContrast);
            _mp.SetAdjustFloat(VideoAdjustOption.Saturation, (float)_colorSaturation);
            _mp.SetAdjustFloat(VideoAdjustOption.Gamma, (float)_colorGamma);
        }
        catch { }
    }

    private void ResetColorStudio()
    {
        _colorBrightness = 1.0;
        _colorContrast = 1.0;
        _colorSaturation = 1.0;
        _colorGamma = 1.0;
        if (_mp == null) return;
        try
        {
            _mp.SetAdjustFloat(VideoAdjustOption.Brightness, 1.0f);
            _mp.SetAdjustFloat(VideoAdjustOption.Contrast, 1.0f);
            _mp.SetAdjustFloat(VideoAdjustOption.Saturation, 1.0f);
            _mp.SetAdjustFloat(VideoAdjustOption.Gamma, 1.0f);
            _mp.SetAdjustInt(VideoAdjustOption.Enable, 0);
            ShowOsd("↺ Görüntü & çerçeve ayarları sıfırlandı");
        }
        catch { }
    }

    private void ClampDialogToMonitor(Window w)
    {
        try
        {
            var work = Win11Dwm.GetMonitorWorkAreaDip(this);
            double ww = w.ActualWidth > 0 ? w.ActualWidth : w.Width;
            double wh = w.ActualHeight > 0 ? w.ActualHeight : w.Height;
            if (double.IsNaN(ww) || ww <= 0) ww = 480;
            if (double.IsNaN(wh) || wh <= 0) wh = 300;
            double left = Math.Clamp(w.Left, work.Left + 8, Math.Max(work.Left + 8, work.Right - ww - 8));
            double top = Math.Clamp(w.Top, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - wh - 8));
            w.Left = left;
            w.Top = top;
        }
        catch { }
    }

    private void AttachToolWindowLifecycle(Window toolWin, Action onClearField)
    {
        var savedState = WindowState;
        toolWin.Topmost = IsTopmostMode;
        if (_isWindowShade || _isSidebarMode || _isMiniPiP)
            toolWin.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        toolWin.Loaded += (_, _) => { ClampDialogToMonitor(toolWin); EnsureOverlayAboveVideo(); };
        toolWin.Closed += (_, _) =>
        {
            onClearField();
            Dispatcher.BeginInvoke(() =>
            {
                if (_isFullscreen)
                {
                    Win11Dwm.ApplyExactMonitorFullscreen(this, _fullscreenTargetMonitor);
                }
                else if (WindowState == WindowState.Minimized && savedState != WindowState.Minimized)
                {
                    WindowState = savedState;
                }
                Win11Dwm.ForceBlackHwndTree(this);
                EnsureOverlayAboveVideo();
            });
        };
    }

    private void OpenStoryboardWindow()
    {
        if (_mp == null || string.IsNullOrEmpty(_currentFilePath) || !File.Exists(_currentFilePath))
        {
            ShowOsd("▤ Sahne ızgarası için yerel video açık olmalı");
            return;
        }
        if (string.IsNullOrEmpty(_thumbService.FfmpegPath))
        {
            ShowOsd("! Sahne ızgarası için ffmpeg bulunamadı");
            return;
        }
        if (_storyboardWin != null && _storyboardWin.IsVisible)
        {
            _storyboardWin.Topmost = IsTopmostMode;
            _storyboardWin.Activate();
            return;
        }
        _storyboardWin = new StoryboardWindow(this, _thumbService.FfmpegPath, _currentFilePath, _currentDisplayTitle, _mp.Length, ms =>
        {
            if (_mp == null) return;
            _mp.Time = ms;
            ShowOsd($"▤ Sahneye atlandı: {FormatTime(ms)}");
            BroadcastSyncIfActive("seek");
        });
        AttachToolWindowLifecycle(_storyboardWin, () => _storyboardWin = null);
        _storyboardWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void LoadSmartPlaylist(string kind, string label)
    {
        var items = App.ResumeDb.GetSmartPlaylist(kind);
        if (items.Count == 0)
        {
            ShowOsd($"ℹ '{label}' için henüz yeterli geçmiş yok.");
            return;
        }
        _playlist.Clear();
        _playlist.AddRange(items);
        _activePlaylistName = label;
        _viewedPlaylistName = "";
        RefreshPlaylistUi();
        UpdateMusicQueueBadge();
        PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();
        ShowOsd($"{label} yüklendi ({items.Count} parça)");
    }

    private void AppearanceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_appearanceWin != null && _appearanceWin.IsVisible)
        {
            _appearanceWin.Topmost = IsTopmostMode;
            _appearanceWin.Activate();
            EnsureOverlayAboveVideo();
            return;
        }
        _appearanceWin = new AppearanceWindow(this, ApplyAppearancePreferences, ResetAppearanceDefaults);
        AttachToolWindowLifecycle(_appearanceWin, () => _appearanceWin = null);
        _appearanceWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void ResetAppearanceDefaults()
    {
        var d = App.Settings.Data;
        d.ThemeKey = "obsidian";
        d.AccentHex = "#8B5CF6";
        d.SeekBarStyle = "gradient";
        d.ControlBarStyle = "floating";
        d.HudOpacity = 0.89;
        d.CornerStyleRadius = 18;
        d.AutoHideSeconds = 3.0;
        d.ShowTopQuickTools = true;
        d.ShowBottomExtraTools = true;
        d.ShowVolumePercent = true;
        d.ShowMediaBadges = true;
        d.ShowCenterOsd = true;
        d.ShowHoverPreview = true;
        d.ShowRemainingTime = false;
        d.MusicBgStyle = "glow";
        d.AlbumArtShape = "rounded";
        d.ShowMusicQuickBar = true;
        d.ShowShadeVisualizer = true;
        d.AutoResumePlayback = true;
        d.AutoPlayNextEpisode = true;
        d.MaxVolumeBoost = 200;
        App.Settings.Save();
        ApplyAppearancePreferences();
        ShowOsd("◈ Görünüm ayarları varsayılanlara sıfırlandı");
    }

    private void ApplyAppearancePreferences()
    {
        var d = App.Settings.Data;
        var theme = AppearanceWindow.GetTheme(d.ThemeKey);
        Color ParseCol(string hex, Color fb) { try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fb; } }

        var surfCol = ParseCol(theme.SurfaceHex, Color.FromRgb(9, 9, 13));
        var barCol = ParseCol(theme.BarHex, Color.FromRgb(12, 13, 20));
        var accCol = ParseCol(string.IsNullOrWhiteSpace(d.AccentHex) ? theme.AccentHex : d.AccentHex, Color.FromRgb(139, 92, 246));
        var accBright = Color.FromRgb(
            (byte)Math.Min(255, accCol.R + 48),
            (byte)Math.Min(255, accCol.G + 44),
            (byte)Math.Min(255, accCol.B + 48));
        var accDeep = Color.FromRgb(
            (byte)Math.Max(0, accCol.R - 26),
            (byte)Math.Max(0, accCol.G - 26),
            (byte)Math.Max(0, accCol.B - 26));

        // 1. Live Seek Bar Track Gradients (Horizontal + Vertical + WindowShade)
        LinearGradientBrush MakeTrackGrad(Point p0, Point p1)
        {
            var g = new LinearGradientBrush { StartPoint = p0, EndPoint = p1 };
            if (string.Equals(d.SeekBarStyle, "solid", StringComparison.OrdinalIgnoreCase))
            {
                g.GradientStops.Add(new GradientStop(accCol, 0));
                g.GradientStops.Add(new GradientStop(accCol, 1));
            }
            else if (string.Equals(d.SeekBarStyle, "neon", StringComparison.OrdinalIgnoreCase))
            {
                g.GradientStops.Add(new GradientStop(Color.FromRgb(6, 182, 212), 0));
                g.GradientStops.Add(new GradientStop(accCol, 0.5));
                g.GradientStops.Add(new GradientStop(Color.FromRgb(236, 72, 153), 1));
            }
            else
            {
                g.GradientStops.Add(new GradientStop(accDeep, 0));
                g.GradientStops.Add(new GradientStop(accCol, 0.55));
                g.GradientStops.Add(new GradientStop(accBright, 1));
            }
            g.Freeze();
            return g;
        }
        Application.Current.Resources["CinemaTrackGradient"] = MakeTrackGrad(new Point(0, 0), new Point(1, 0));
        Application.Current.Resources["CinemaTrackGradientVert"] = MakeTrackGrad(new Point(0, 1), new Point(0, 0));
        Application.Current.Resources["CinemaTrackGradientVertTopDown"] = MakeTrackGrad(new Point(0, 0), new Point(0, 1));

        // 2. HUD Glass Opacity & Theme Surface Colors
        byte hudAlpha = (byte)Math.Clamp(Math.Round(Math.Clamp(d.HudOpacity, 0.55, 1.0) * 255), 140, 255);
        BottomBar.Background = new SolidColorBrush(Color.FromArgb(hudAlpha, barCol.R, barCol.G, barCol.B));
        PlaylistDrawer.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Min(250, hudAlpha + 10), barCol.R, barCol.G, barCol.B));
        WindowShadeOverlay.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Min(252, hudAlpha + 14), barCol.R, barCol.G, barCol.B));
        WindowShadeOverlay.BorderBrush = new SolidColorBrush(Color.FromArgb(80, accBright.R, accBright.G, accBright.B));
        HoverPreviewBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(85, accBright.R, accBright.G, accBright.B));

        // 3. Accent-Tinted Controls & Welcome Screen
        var accSoftBg = new SolidColorBrush(Color.FromArgb(62, accCol.R, accCol.G, accCol.B));
        var accBrightBrush = new SolidColorBrush(accBright);
        PlayPauseBtn.Background = accSoftBg;
        ShadeHPlayBtn.Background = accSoftBg;
        ShadeVPlayBtn.Background = accSoftBg;
        ShadeHTimeText.Foreground = accBrightBrush;
        ShadeVCurTimeText.Foreground = accBrightBrush;
        ShadeHEdgeBtn.Foreground = accBrightBrush;
        ShadeHEdgeBtn.Background = new SolidColorBrush(Color.FromArgb(40, accCol.R, accCol.G, accCol.B));
        ShadeVEdgeBtn.Foreground = accBrightBrush;
        ShadeVEdgeBtn.Background = new SolidColorBrush(Color.FromArgb(40, accCol.R, accCol.G, accCol.B));
        if (VolumeSlider.Value <= 100) VolumeSlider.Foreground = accBrightBrush;
        if (ShadeHVolSlider.Value <= 100) ShadeHVolSlider.Foreground = accBrightBrush;
        if (ShadeVVolSlider.Value <= 100) ShadeVVolSlider.Foreground = accBrightBrush;

        WelcomeOverlay.Background = new SolidColorBrush(Color.FromArgb(250, surfCol.R, surfCol.G, surfCol.B));
        WelcomeGlow1.Fill = new RadialGradientBrush(accCol, Color.FromArgb(0, accCol.R, accCol.G, accCol.B));
        WelcomeDropRect.Stroke = new SolidColorBrush(Color.FromArgb(70, accBright.R, accBright.G, accBright.B));
        WelcomeIconBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(120, accBright.R, accBright.G, accBright.B));
        WelcomeOpenBtn.Background = accSoftBg;
        WelcomeOpenBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(150, accBright.R, accBright.G, accBright.B));
        RecentHeaderText.Foreground = accBrightBrush;

        // 4. Music Stage Background & Album Art Shape
        if (string.Equals(d.MusicBgStyle, "oled", StringComparison.OrdinalIgnoreCase))
        {
            MusicModeOverlay.Background = Brushes.Black;
            MusicGlowOrb.Visibility = Visibility.Collapsed;
        }
        else if (string.Equals(d.MusicBgStyle, "gradient", StringComparison.OrdinalIgnoreCase))
        {
            MusicModeOverlay.Background = new LinearGradientBrush(
                Color.FromArgb(250, accDeep.R, accDeep.G, accDeep.B),
                Color.FromArgb(252, surfCol.R, surfCol.G, surfCol.B), 90);
            MusicGlowOrb.Visibility = Visibility.Collapsed;
        }
        else
        {
            MusicModeOverlay.Background = new SolidColorBrush(Color.FromArgb(250, surfCol.R, surfCol.G, surfCol.B));
            MusicGlowOrb.Visibility = Visibility.Visible;
            MusicGlowOrb.Fill = new RadialGradientBrush(accCol, Color.FromArgb(0, accCol.R, accCol.G, accCol.B));
        }

        double artRad = d.AlbumArtShape switch
        {
            "sharp" => 6,
            "circle" => 110,
            _ => 20
        };
        MusicCoverFrame.CornerRadius = new CornerRadius(artRad);
        MusicCoverArtLayer.CornerRadius = new CornerRadius(Math.Max(4, artRad - 2));
        MusicCoverFrame.BorderBrush = new SolidColorBrush(Color.FromArgb(95, accBright.R, accBright.G, accBright.B));

        // 5. WindowShade Visualizer visibility, Auto-Hide Interval, Remaining Time, Volume Boost Limit
        var vizVis = d.ShowShadeVisualizer ? Visibility.Visible : Visibility.Collapsed;
        if (ShadeHVizPanel.Parent is FrameworkElement hVizWrap) hVizWrap.Visibility = vizVis;
        if (ShadeVVizPanel.Parent is FrameworkElement vVizWrap) vVizWrap.Visibility = vizVis;

        if (d.AutoHideSeconds > 0.1)
            _hideControlsTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(d.AutoHideSeconds, 1.0, 10.0));
        else
            _hideControlsTimer.Stop();

        _showRemainingTime = d.ShowRemainingTime;
        double maxVol = Math.Clamp(d.MaxVolumeBoost, 100, 200);
        VolumeSlider.Maximum = maxVol;
        ShadeHVolSlider.Maximum = maxVol;
        ShadeVVolSlider.Maximum = maxVol;
        if (VolumeSlider.Value > maxVol) VolumeSlider.Value = maxVol;

        UpdateResponsiveLayout();
    }

    private void StudioBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null || _equalizer == null) return;
        if (_studioWin != null && _studioWin.IsVisible) { _studioWin.Topmost = IsTopmostMode; _studioWin.Activate(); EnsureOverlayAboveVideo(); return; }
        _studioWin = new StudioWindow(
            this, _mp,
            onApplyEqualizer: ApplyEqualizerState,
            getColorState: () => (_colorBrightness, _colorContrast, _colorSaturation, _colorGamma),
            onApplyColorStudio: ApplyColorStudio,
            onResetColorStudio: ResetColorStudio,
            onLoadDualSub: path =>
            {
                if (_dualSub.LoadFile(path))
                {
                    _dualSubEnabled = true;
                    ShowOsd($"◇ İkincil altyazı aktif: {_dualSub.LoadedFileName}");
                }
            },
            onClearDualSub: () =>
            {
                _dualSub.Clear();
                DualSubtitleBorder.Visibility = Visibility.Collapsed;
                ShowOsd("◇ İkincil altyazı kapatıldı");
            },
            onSubDelayDelta: AdjustSubtitleDelay,
            onRotateVideo: RotateVideo90,
            onExportClip: asGif => _ = ExportAbClipAsync(asGif),
            onOpenSubSearch: OpenSubtitleSearch,
            onZoomChange: z => { _videoZoom = z; ApplyVideoZoom(z); },
            currentZoom: _videoZoom,
            onAudioDelayDelta: AdjustAudioDelay,
            onSubtitleStyleChanged: ApplySubtitleStyle,
            onTestShortcut: (mods, key) => TryExecuteShortcut(mods, key, out var lbl) ? lbl : null);
        AttachToolWindowLifecycle(_studioWin, () => _studioWin = null);
        _studioWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void ShortcutsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_shortcutsWin != null && _shortcutsWin.IsVisible) { _shortcutsWin.Topmost = IsTopmostMode; _shortcutsWin.Activate(); EnsureOverlayAboveVideo(); return; }
        _shortcutsWin = new ShortcutsWindow(
            this,
            App.Settings,
            onTestShortcut: (mods, key) => TryExecuteShortcut(mods, key, out var lbl) ? lbl : null);
        AttachToolWindowLifecycle(_shortcutsWin, () => _shortcutsWin = null);
        _shortcutsWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void PlaylistToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        PlaylistDrawer.Visibility = PlaylistDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdateResponsiveLayout();
        ShowControlsTemporarily();
    }

    private void PlaylistBox_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistBox.SelectedItem is ListBoxItem li && li.Tag is PlaylistEntry entry)
        {
            var list = GetViewedTrackList();
            int idx = list.IndexOf(entry);
            if (idx >= 0) PlayViewedPlaylistFrom(idx);
            else PlayPlaylistEntry(entry);
        }
    }

    private void OpenFileBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Medya veya Oynatma Listesi Aç",
            Filter = "Medya Dosyaları|*.mkv;*.mp4;*.webm;*.avi;*.mov;*.ts;*.m2ts;*.flv;*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a;*.aac|Oynatma Listeleri|*.m3u;*.m3u8;*.pls;*.xspf|Tüm Dosyalar|*.*"
        };
        if (ofd.ShowDialog(this) == true)
        {
            if (PlaylistManagerService.IsPlaylistFile(ofd.FileName))
                ImportAndPlayPlaylistFile(ofd.FileName);
            else
                OpenMediaFile(ofd.FileName);
        }
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullscreen) ToggleFullscreen();

        if (!_isMiniPiP)
        {
            if (_isWindowShade)
            {
                _preMiniBounds = _preShadeBounds.Width >= 330 ? _preShadeBounds : new Rect(120, 80, 1240, 750);
                ExitWindowShade(restoreWindow: false, silent: true);
            }
            else if (_isSidebarMode)
            {
                _preMiniBounds = _preSidebarBounds.Width >= MinWidth ? _preSidebarBounds : new Rect(Left, Top, 1180, 720);
                ExitSidebarMode(restoreWindow: false, silent: true);
            }
            else
            {
                _preMiniBounds = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : (RestoreBounds.Width >= MinWidth ? RestoreBounds : new Rect(120, 80, 1180, 720));
            }

            var work = Win11Dwm.GetMonitorWorkAreaDip(this);
            WindowState = WindowState.Normal;
            Topmost = true;
            // Smart compact dimensions: sleek horizontal music card vs crisp 16:9 video PiP
            Width = _isAudioMode ? 480 : 520;
            Height = _isAudioMode ? 250 : 304;
            Left = work.Right - Width - 16;
            Top = work.Bottom - Height - 16;
            _isMiniPiP = true;
            if (PlaylistDrawer.IsVisible) PlaylistDrawer.Visibility = Visibility.Collapsed;
            UpdateResponsiveLayout();
            SyncToolWindowsTopmost();
            Win11Dwm.ForceBlackHwndTree(this);
            EnsureOverlayAboveVideo();
            ShowOsd("• Mini Oynatıcı (Üstte Tut): AÇIK");
        }
        else
        {
            Topmost = false;
            var safeMini = Win11Dwm.ClampBoundsToVirtualScreen(_preMiniBounds);
            Left = safeMini.Left;
            Top = safeMini.Top;
            Width = Math.Max(MinWidth, safeMini.Width);
            Height = Math.Max(MinHeight, safeMini.Height);
            _isMiniPiP = false;
            UpdateResponsiveLayout();
            SyncToolWindowsTopmost();
            Win11Dwm.ForceBlackHwndTree(this);
            EnsureOverlayAboveVideo();
            ShowOsd("• Mini Oynatıcı: KAPALI");
        }
    }

    private void SidebarModeBtn_Click(object sender, RoutedEventArgs e) => ToggleSidebarMode();

    private void SwitchSidebarSideBtn_Click(object sender, RoutedEventArgs e)
    {
        string nextSide = App.Settings.Data.SidebarDockSide == "left" ? "right" : "left";
        ToggleSidebarMode(forceSide: nextSide);
    }

    private void ToggleSidebarMode(string? forceSide = null)
    {
        if (_isFullscreen) ToggleFullscreen();

        // If already in Sidebar Mode and user clicked toggle without specifying a target side -> exit cleanly
        if (_isSidebarMode && string.IsNullOrEmpty(forceSide))
        {
            ExitSidebarMode(restoreWindow: true, silent: false);
            return;
        }

        string side = !string.IsNullOrEmpty(forceSide)
            ? forceSide.ToLowerInvariant()
            : App.Settings.Data.SidebarDockSide;
        if (side != "left" && side != "right") side = "right";
        App.Settings.Data.SidebarDockSide = side;
        App.Settings.Save();

        if (!_isSidebarMode)
        {
            if (_isWindowShade)
            {
                _preSidebarBounds = _preShadeBounds.Width >= 330 ? _preShadeBounds : new Rect(120, 80, 1240, 750);
                _preSidebarState = _preShadeState;
                ExitWindowShade(restoreWindow: false, silent: true);
            }
            else if (_isMiniPiP)
            {
                _preSidebarBounds = _preMiniBounds.Width >= MinWidth ? _preMiniBounds : new Rect(120, 80, 1180, 720);
                _preSidebarState = WindowState.Normal;
                _isMiniPiP = false;
            }
            else
            {
                _preSidebarState = WindowState;
                _preSidebarBounds = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : (RestoreBounds.Width >= MinWidth ? RestoreBounds : new Rect(120, 80, 1180, 720));
            }
        }

        var work = Win11Dwm.GetMonitorWorkAreaDip(this);
        double sbWidth = Math.Clamp(App.Settings.Data.SidebarWidth, 330, Math.Min(560, Math.Max(340, work.Width * 0.45)));

        WindowState = WindowState.Normal;
        Topmost = true;
        _isSidebarMode = true;
        Width = sbWidth;
        Height = Math.Max(MinHeight, work.Height);
        Top = work.Top;
        Left = side == "left" ? work.Left : work.Right - sbWidth;

        // In Music Mode, auto-dock the full Playlist Library right underneath the Now Playing Card!
        if (_isAudioMode && _hasLoadedMedia)
            PlaylistDrawer.Visibility = Visibility.Visible;

        UpdateResponsiveLayout();
        SyncToolWindowsTopmost();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        ShowControlsTemporarily();
        ShowOsd(side == "left" ? "◧ Kenar Çubuğu Modu: SOL KENAR" : "◧ Kenar Çubuğu Modu: SAĞ KENAR");
    }

    private void ExitSidebarMode(bool restoreWindow, bool silent)
    {
        if (!_isSidebarMode) return;
        _isSidebarMode = false;
        Topmost = false;

        if (restoreWindow)
        {
            var target = _preSidebarBounds.Width >= MinWidth && _preSidebarBounds.Height >= MinHeight
                ? _preSidebarBounds
                : new Rect(120, 80, 1240, 750);
            var safeRect = Win11Dwm.ClampBoundsToVirtualScreen(target);
            Left = safeRect.Left;
            Top = safeRect.Top;
            Width = safeRect.Width;
            Height = safeRect.Height;
            WindowState = _preSidebarState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        UpdateResponsiveLayout();
        SyncToolWindowsTopmost();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        if (!silent) ShowOsd("◧ Kenar Çubuğu Modu: KAPALI");
    }

    // =========================================================================
    // UNIVERSAL 4-EDGE WINAMP-STYLE WINDOWSHADE STRIP MODE (Top / Bottom / Left / Right)
    // =========================================================================

    private void ShadeModeBtn_Click(object sender, RoutedEventArgs e) => ToggleWindowShade();

    private void ShadeStopBtn_Click(object sender, RoutedEventArgs e)
    {
        long stopOp = Interlocked.Increment(ref _playbackOpId);
        var mpStop = _mp;
        if (mpStop != null)
            _ = Task.Run(() => { try { if (Volatile.Read(ref _playbackOpId) == stopOp) mpStop.Stop(); } catch { } });
        SetPlayIcons("▸");
        SeekSlider.Value = 0;
        _syncingShadeControls = true;
        try { ShadeHSeekSlider.Value = 0; ShadeVSeekSlider.Value = 0; }
        finally { _syncingShadeControls = false; }
        SetDisplayTime(0, _mp?.Length ?? 0);
    }

    private void ToggleWindowShade(string? forceEdge = null)
    {
        if (_isFullscreen) ToggleFullscreen();

        // If already in WindowShade and toggled without specifying a target edge -> exit cleanly
        if (_isWindowShade && string.IsNullOrEmpty(forceEdge))
        {
            ExitWindowShade(restoreWindow: true, silent: false);
            return;
        }

        string edge = !string.IsNullOrEmpty(forceEdge)
            ? forceEdge.ToLowerInvariant()
            : App.Settings.Data.WindowShadeEdge;
        if (edge is not ("top" or "bottom" or "left" or "right")) edge = "top";
        App.Settings.Data.WindowShadeEdge = edge;
        App.Settings.Save();

        if (!_isWindowShade)
        {
            if (_isSidebarMode)
            {
                _preShadeBounds = _preSidebarBounds.Width >= 330 ? _preSidebarBounds : new Rect(120, 80, 1240, 750);
                _preShadeState = _preSidebarState;
                ExitSidebarMode(restoreWindow: false, silent: true);
            }
            else if (_isMiniPiP)
            {
                _preShadeBounds = _preMiniBounds.Width >= 330 ? _preMiniBounds : new Rect(120, 80, 1240, 750);
                _preShadeState = WindowState.Normal;
                _isMiniPiP = false;
            }
            else
            {
                _preShadeState = WindowState;
                _preShadeBounds = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : (RestoreBounds.Width >= 330 ? RestoreBounds : new Rect(120, 80, 1240, 750));
            }
        }

        _isWindowShade = true;
        var work = Win11Dwm.GetMonitorWorkAreaDip(this);

        // Relax MinSize & disable WindowChrome caption/resize border so all 46px/58px controls respond immediately
        WindowState = WindowState.Normal;
        Chrome.CaptionHeight = 0;
        Chrome.ResizeBorderThickness = new Thickness(0);
        MinWidth = 52;
        MinHeight = 42;
        Topmost = true;

        TopBar.Visibility = Visibility.Collapsed;
        BottomBar.Visibility = Visibility.Collapsed;
        MusicMiniCard.Visibility = Visibility.Collapsed;
        MusicQuickBar.Visibility = Visibility.Collapsed;
        if (MusicRecommendBorder != null) MusicRecommendBorder.Visibility = Visibility.Collapsed;
        if (PreviewActionBar != null) PreviewActionBar.Visibility = Visibility.Collapsed;
        PlaylistDrawer.Visibility = Visibility.Collapsed;
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        OsdBorder.Visibility = Visibility.Collapsed;

        bool isHorizontal = edge is "top" or "bottom";
        WindowShadeHorizBar.Visibility = isHorizontal ? Visibility.Visible : Visibility.Collapsed;
        WindowShadeVertBar.Visibility = isHorizontal ? Visibility.Collapsed : Visibility.Visible;
        WindowShadeOverlay.Visibility = Visibility.Visible;
        if (!isHorizontal)
        {
            ShadeVVolSlider.Height = work.Height < 680 ? 44 : 68;
            var shortVis = work.Height < 640 ? Visibility.Collapsed : Visibility.Visible;
            ShadeVShuffleBtn.Visibility = shortVis;
            ShadeVRepeatBtn.Visibility = shortVis;
        }

        // Register native Windows AppBar so maximized & normal windows NEVER get their title bars trapped under WindowShade!
        double stripThickness = isHorizontal ? 46 : 58;
        var reserved = AppBarService.RegisterOrUpdate(this, edge, stripThickness);
        if (reserved.HasValue)
        {
            Left = reserved.Value.Left;
            Top = reserved.Value.Top;
            Width = reserved.Value.Width;
            Height = reserved.Value.Height;
        }
        else if (edge == "top")
        {
            Left = work.Left;
            Top = work.Top;
            Width = work.Width;
            Height = 46;
        }
        else if (edge == "bottom")
        {
            Left = work.Left;
            Top = work.Bottom - 46;
            Width = work.Width;
            Height = 46;
        }
        else if (edge == "left")
        {
            Left = work.Left;
            Top = work.Top;
            Width = 58;
            Height = work.Height;
        }
        else // right
        {
            Left = work.Right - 58;
            Top = work.Top;
            Width = 58;
            Height = work.Height;
        }

        // Sync live state into strip immediately
        SetPlayIcons(_mp?.IsPlaying == true ? "‖" : "▸");
        SetMuteIcons((_isMuted || VolumeSlider.Value == 0) ? "×" : "♫");
        SyncShadeVolumeSliders(VolumeSlider.Value, VolumeSlider.Value > 100);
        SyncShuffleRepeatUi();
        if (_hasLoadedMedia && !string.IsNullOrWhiteSpace(_currentDisplayTitle))
        {
            var artistLine = MusicArtistText.Visibility == Visibility.Visible ? MusicArtistText.Text : null;
            SetMusicTitleAndArtist(_currentDisplayTitle, artistLine);
        }
        else
        {
            ShadeHTitleText.Text = "Aether Pulse — Hazır (Dosya veya URL açın)";
            ShadeVCoverFrame.ToolTip = "Aether Pulse";
        }
        if (_mp != null && _mp.Length > 0)
        {
            _syncingShadeControls = true;
            try
            {
                double sv = Math.Clamp((double)_mp.Time / _mp.Length * 1000.0, 0, 1000);
                ShadeHSeekSlider.Value = sv;
                ShadeVSeekSlider.Value = sv;
            }
            finally { _syncingShadeControls = false; }
            SetDisplayTime(_mp.Time, _mp.Length);
        }

        UpdateResizeGripsVisibility();
        SyncToolWindowsTopmost();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        _hideControlsTimer.Stop();
        Cursor = Cursors.Arrow;
    }

    private void ExitWindowShade(bool restoreWindow, bool silent)
    {
        if (!_isWindowShade) return;
        _isWindowShade = false;
        AppBarService.Unregister();

        WindowShadeOverlay.Visibility = Visibility.Collapsed;
        _barsVisible = false;
        AnimateBars(true);
        MinWidth = 330;
        MinHeight = 212;
        Chrome.CaptionHeight = 38;
        Chrome.ResizeBorderThickness = new Thickness(6);
        Topmost = false;

        if (restoreWindow)
        {
            var target = _preShadeBounds.Width >= 330 && _preShadeBounds.Height >= 212
                ? _preShadeBounds
                : new Rect(120, 80, 1240, 750);
            var safeRect = Win11Dwm.ClampBoundsToVirtualScreen(target);
            Left = safeRect.Left;
            Top = safeRect.Top;
            Width = safeRect.Width;
            Height = safeRect.Height;
            WindowState = _preShadeState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        UpdateResizeGripsVisibility();
        UpdateResponsiveLayout();
        SyncToolWindowsTopmost();
        Win11Dwm.ForceBlackHwndTree(this);
        EnsureOverlayAboveVideo();
        ShowControlsTemporarily();
        if (!silent) ShowOsd("▬ WindowShade Modu: KAPALI");
    }

    private void ShadeBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks on buttons, sliders, or clickable time labels inside the WindowShade strip
        if (e.OriginalSource is DependencyObject dep)
        {
            var cur = dep;
            while (cur != null && !ReferenceEquals(cur, WindowShadeOverlay))
            {
                if (cur is ButtonBase or Slider or Thumb ||
                    ReferenceEquals(cur, ShadeHTimeText) ||
                    ReferenceEquals(cur, ShadeVCurTimeText) ||
                    ReferenceEquals(cur, ShadeVTotalTimeText))
                    return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            ExitWindowShade(restoreWindow: true, silent: false);
            return;
        }
        try
        {
            DragMove();
            // After dragging, snap automatically to whichever of the 4 screen edges the cursor is closest to!
            if (_isWindowShade)
            {
                var work = Win11Dwm.GetMonitorWorkAreaDip(this);
                var ptPx = Win11Dwm.GetCursorScreenPos();
                var dpi = VisualTreeHelper.GetDpi(this);
                double cx = ptPx.X / (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0);
                double cy = ptPx.Y / (dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);

                double dTop = Math.Abs(cy - work.Top);
                double dBot = Math.Abs(work.Bottom - cy);
                double dLeft = Math.Abs(cx - work.Left);
                double dRight = Math.Abs(work.Right - cx);

                string nearest = "top";
                double minD = dTop;
                if (dBot < minD) { minD = dBot; nearest = "bottom"; }
                if (dLeft < minD) { minD = dLeft; nearest = "left"; }
                if (dRight < minD) { nearest = "right"; }

                ToggleWindowShade(forceEdge: nearest);
            }
        }
        catch { }
    }

    private void ShadeBar_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenFullControlMenu(placementTarget: null, placement: PlacementMode.MousePoint);
    }

    private void ShadeMoreMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        var anchor = sender as UIElement ?? WindowShadeOverlay;
        var edge = App.Settings.Data.WindowShadeEdge;
        var mode = edge switch
        {
            "top" => PlacementMode.Bottom,
            "bottom" => PlacementMode.Top,
            "left" => PlacementMode.Right,
            _ => PlacementMode.Left
        };
        OpenFullControlMenu(placementTarget: anchor, placement: mode);
    }

    private void ShadeEdgePickerBtn_Click(object sender, RoutedEventArgs e)
    {
        var anchor = sender as UIElement ?? WindowShadeOverlay;
        var edge = App.Settings.Data.WindowShadeEdge;
        var mode = edge switch
        {
            "top" => PlacementMode.Bottom,
            "bottom" => PlacementMode.Top,
            "left" => PlacementMode.Right,
            _ => PlacementMode.Left
        };
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = mode };
        void AddOpt(string text, Action act, bool bold = false)
        {
            var mi = new MenuItem { Header = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        AddOpt((edge == "top" ? "✓  " : "     ") + "↑  Üst Kenar (Yatay Şerit)", () => ToggleWindowShade(forceEdge: "top"), edge == "top");
        AddOpt((edge == "bottom" ? "✓  " : "     ") + "↓  Alt Kenar (Yatay Şerit)", () => ToggleWindowShade(forceEdge: "bottom"), edge == "bottom");
        AddOpt((edge == "left" ? "✓  " : "     ") + "←  Sol Kenar (Dikey Şerit)", () => ToggleWindowShade(forceEdge: "left"), edge == "left");
        AddOpt((edge == "right" ? "✓  " : "     ") + "→  Sağ Kenar (Dikey Şerit)", () => ToggleWindowShade(forceEdge: "right"), edge == "right");
        menu.Items.Add(new Separator());
        AddOpt("◧  Kenar Çubuğu Moduna Geç (Tam Liste)", () => ToggleSidebarMode());
        AddOpt("•  Mini Oynatıcıya Geç (PiP)", () => PinBtn_Click(this, new RoutedEventArgs()));
        AddOpt("◫  Normal Pencereye Dön", () => ExitWindowShade(restoreWindow: true, silent: false));

        _isMenuOpen = true;
        menu.Closed += (_, _) => _isMenuOpen = false;
        menu.IsOpen = true;
    }

    private void ShadePlaylistMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        var anchor = sender as UIElement ?? WindowShadeOverlay;
        var edge = App.Settings.Data.WindowShadeEdge;
        var mode = edge switch
        {
            "top" => PlacementMode.Bottom,
            "bottom" => PlacementMode.Top,
            "left" => PlacementMode.Right,
            _ => PlacementMode.Left
        };
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = mode };
        void AddOpt(string text, Action act, bool bold = false)
        {
            var mi = new MenuItem { Header = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }

        var savedPlaylists = PlaylistManagerService.ListSavedPlaylistsSummary();
        if (savedPlaylists.Count > 0)
        {
            var mSaved = new MenuItem { Header = $"▤  Oynatma Listelerim ({savedPlaylists.Count})" };
            foreach (var (plName, cnt) in savedPlaylists)
            {
                var pName = plName;
                bool activePl = string.Equals(pName, _activePlaylistName, StringComparison.OrdinalIgnoreCase);
                var subPl = new MenuItem
                {
                    Header = (activePl ? "▸  " : "♪  ") + $"{pName} ({cnt})",
                    FontWeight = activePl ? FontWeights.SemiBold : FontWeights.Normal
                };
                var miPlayAll = new MenuItem { Header = "▸  Baştan Çal", FontWeight = FontWeights.SemiBold };
                miPlayAll.Click += (_, _) => { SelectAndViewPlaylist(pName); PlayViewedPlaylistFrom(0); };
                subPl.Items.Add(miPlayAll);
                var loaded = PlaylistManagerService.LoadSavedPlaylist(pName);
                if (loaded != null && loaded.Items.Count > 0)
                {
                    subPl.Items.Add(new Separator());
                    int maxShow = Math.Min(loaded.Items.Count, 22);
                    for (int k = 0; k < maxShow; k++)
                    {
                        int kIdx = k;
                        var tr = loaded.Items[k];
                        string tLbl = tr.DisplayTitle.Length > 42 ? tr.DisplayTitle[..41] + "…" : tr.DisplayTitle;
                        var miTr = new MenuItem { Header = $"{k + 1:00}. {tLbl}" };
                        miTr.Click += (_, _) => { SelectAndViewPlaylist(pName); PlayViewedPlaylistFrom(kIdx); };
                        subPl.Items.Add(miTr);
                    }
                }
                mSaved.Items.Add(subPl);
            }
            menu.Items.Add(mSaved);
            menu.Items.Add(new Separator());
        }

        if (_playlist.Count > 0)
        {
            int curIdx = _playlist.FindIndex(p => string.Equals(p.Source, _currentMediaSource, StringComparison.OrdinalIgnoreCase));
            int start = Math.Max(0, curIdx - 8);
            int end = Math.Min(_playlist.Count, start + 26);
            for (int i = start; i < end; i++)
            {
                var entry = _playlist[i];
                bool isCur = i == curIdx;
                string disp = entry.DisplayTitle;
                string lbl = disp.Length > 46 ? disp[..45] + "…" : disp;
                AddOpt((isCur ? "▸  " : $"{i + 1}. ") + lbl, () => PlayPlaylistEntry(entry), bold: isCur);
            }
            if (_playlist.Count > end)
                menu.Items.Add(new MenuItem { Header = $"… ve {_playlist.Count - end} parça daha (Kenar Çubuğunda gör)", IsEnabled = false });
            menu.Items.Add(new Separator());
        }
        else
        {
            menu.Items.Add(new MenuItem { Header = "Oynatma listesi boş", IsEnabled = false });
            menu.Items.Add(new Separator());
        }

        AddOpt("◧  Tam Liste Panelini Aç (Kenar Çubuğu)", () => { ToggleSidebarMode(); PlaylistDrawer.Visibility = Visibility.Visible; UpdateResponsiveLayout(); });
        AddOpt("▤  Dosya Ekle...", () => PlaylistAddBtn_Click(this, new RoutedEventArgs()));
        AddOpt("▤  Klasörden Çek...", () => PlaylistImportFolderBtn_Click(this, new RoutedEventArgs()));
        AddOpt("◎  Online Liste Çek (YouTube / URL)...", PullOnlinePlaylistDialog);
        AddOpt("↓  Listeyi Kaydet...", () => PlaylistSaveAsBtn_Click(this, new RoutedEventArgs()));

        _isMenuOpen = true;
        menu.Closed += (_, _) => _isMenuOpen = false;
        menu.IsOpen = true;
    }

    private void ShadeVolSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingShadeControls || VolumeSlider == null) return;
        if (Math.Abs(VolumeSlider.Value - e.NewValue) >= 0.5)
            VolumeSlider.Value = e.NewValue;
    }

    private void ShadeSeekSlider_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider sl) return;
        e.Handled = true;
        if (_mp == null || _mp.Length <= 0) return;
        _isShadeSeeking = true;
        sl.CaptureMouse();
        double ratio = ComputeTrackRatio(sl, e.GetPosition(sl));
        sl.Value = ratio * 1000.0;
        SeekSlider.Value = sl.Value;
        long target = (long)(ratio * _mp.Length);
        _mp.Time = target;
        SetDisplayTime(target, _mp.Length);
        _lastDragSeekTick = Environment.TickCount64;
    }

    private void ShadeSeekSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isShadeSeeking || sender is not Slider sl) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _isShadeSeeking = false;
            if (sl.IsMouseCaptured) sl.ReleaseMouseCapture();
            return;
        }
        if (_mp == null || _mp.Length <= 0) return;
        double ratio = ComputeTrackRatio(sl, e.GetPosition(sl));
        sl.Value = ratio * 1000.0;
        SeekSlider.Value = sl.Value;
        long target = (long)(ratio * _mp.Length);
        SetDisplayTime(target, _mp.Length);
        long nowTick = Environment.TickCount64;
        if (nowTick - _lastDragSeekTick >= 75)
        {
            _lastDragSeekTick = nowTick;
            _mp.Time = target;
        }
    }

    private void ShadeSeekSlider_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider cap && cap.IsMouseCaptured) cap.ReleaseMouseCapture();
        if (!_isShadeSeeking) return;
        e.Handled = true;
        _isShadeSeeking = false;
        if (_mp == null || _mp.Length <= 0 || sender is not Slider sl) return;
        long target = (long)(sl.Value / 1000.0 * _mp.Length);
        _mp.Time = target;
        SeekSlider.Value = sl.Value;
        SetDisplayTime(target, _mp.Length);
        BroadcastSyncIfActive("seek");
    }

    private void ShadeSeekSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isShadeSeeking = false;
    }

    private void FullscreenBtn_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void DrawAbRangeOverlay()
    {
        if (AbRangeCanvas == null) return;
        AbRangeCanvas.Children.Clear();
        if (_mp == null || _mp.Length <= 0 || _abStartMs < 0) return;

        double w = AbRangeCanvas.ActualWidth;
        if (w < 50) return;
        long len = _mp.Length;

        double xA = TrackRatioToX((double)_abStartMs / len, w);
        if (_abEndMs > _abStartMs)
        {
            double xB = TrackRatioToX((double)_abEndMs / len, w);
            var band = new Rectangle
            {
                Width = Math.Max(4, xB - xA),
                Height = 8,
                RadiusX = 3,
                RadiusY = 3,
                Fill = new LinearGradientBrush(Color.FromArgb(140, 139, 92, 246), Color.FromArgb(165, 249, 115, 22), 0)
            };
            Canvas.SetLeft(band, xA);
            Canvas.SetTop(band, 2);
            AbRangeCanvas.Children.Add(band);

            var tickB = new Rectangle { Width = 3, Height = 12, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromRgb(249, 115, 22)) };
            Canvas.SetLeft(tickB, Math.Max(0, xB - 1.5));
            AbRangeCanvas.Children.Add(tickB);
        }

        var tickA = new Rectangle { Width = 3, Height = 12, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromRgb(192, 132, 252)) };
        Canvas.SetLeft(tickA, Math.Max(0, xA - 1.5));
        AbRangeCanvas.Children.Add(tickA);
    }

    private void ApplySubtitleStyle()
    {
        try
        {
            var d = App.Settings.Data;
            DualSubtitleText.FontSize = Math.Clamp(d.SubFontSize <= 0 ? 19.0 : d.SubFontSize, 14, 36);
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(string.IsNullOrWhiteSpace(d.SubTextColor) ? "#FDE68A" : d.SubTextColor);
                DualSubtitleText.Foreground = new SolidColorBrush(c);
            }
            catch { DualSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(253, 230, 138)); }
            byte alpha = (byte)Math.Clamp(Math.Round(Math.Clamp(d.SubBgOpacity, 0, 1) * 255), 0, 255);
            DualSubtitleBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, 9, 9, 13));
        }
        catch { }
    }

    private async Task CheckPlayerUpdatesAsync(bool manual)
    {
        if (_checkingPlayerUpdate) return;
        _checkingPlayerUpdate = true;
        try
        {
            if (manual) ShowOsd("↻ GitHub güncellemeleri kontrol ediliyor...");
            var (avail, rel, _, msg) = await PlayerUpdateService.CheckForUpdateAsync(bypassETag: manual);
            if (!avail || rel == null)
            {
                if (manual) ShowOsd("✓ " + msg);
                return;
            }
            if (manual) ShowOsd($"↓ {rel.VersionTag} arka planda indiriliyor...");
            var (ok, staged, err) = await PlayerUpdateService.StageUpdateAsync(rel, pct =>
            {
                if (pct % 25 == 0)
                    Dispatcher.BeginInvoke(() => { PlayerUpdateBtn.Content = $"↓ %{pct}"; PlayerUpdateBtn.Visibility = Visibility.Visible; });
            });
            if (ok && staged != null)
            {
                _stagedPlayerUpdate = staged;
                PlayerUpdateBtn.Content = $"↑ Güncelle ({staged.VersionTag})";
                PlayerUpdateBtn.Visibility = Visibility.Visible;
                ShowOsd($"✓ Aether Pulse {staged.VersionTag} hazır — üst çubuktan tek tıkla güncelleyin");
            }
            else if (manual)
            {
                ShowOsd($"! Güncelleme hazırlanamadı: {err}");
            }
        }
        finally { _checkingPlayerUpdate = false; }
    }

    private void PulseVersionBtn_Click(object sender, RoutedEventArgs e) => OpenPulseChangelogWindow();

    private void OpenPulseChangelogWindow()
    {
        if (_changelogWin != null && _changelogWin.IsVisible)
        {
            _changelogWin.Topmost = IsTopmostMode;
            _changelogWin.Activate();
            EnsureOverlayAboveVideo();
            return;
        }
        _changelogWin = new PulseChangelogWindow(
            this,
            hasStagedUpdate: _stagedPlayerUpdate != null,
            stagedVersion: _stagedPlayerUpdate?.VersionTag,
            onCheckUpdate: async () =>
            {
                var (avail, rel, _, msg) = await PlayerUpdateService.CheckForUpdateAsync(bypassETag: true);
                if (!avail || rel == null) return (false, "✓ " + msg, _stagedPlayerUpdate != null);
                var (ok, staged, err) = await PlayerUpdateService.StageUpdateAsync(rel, pct =>
                {
                    if (pct % 25 == 0)
                        Dispatcher.BeginInvoke(() => { PlayerUpdateBtn.Content = $"↓ %{pct}"; PlayerUpdateBtn.Visibility = Visibility.Visible; });
                });
                if (ok && staged != null)
                {
                    _stagedPlayerUpdate = staged;
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        PlayerUpdateBtn.Content = $"↑ Güncelle ({staged.VersionTag})";
                        PlayerUpdateBtn.Visibility = Visibility.Visible;
                    });
                    return (true, $"✓ Aether Pulse {staged.VersionTag} indirildi ve kuruluma hazır!", true);
                }
                return (true, $"! İndirme hatası: {err}", false);
            },
            onApplyUpdate: () => PlayerUpdateBtn_Click(this, new RoutedEventArgs()));
        AttachToolWindowLifecycle(_changelogWin, () => _changelogWin = null);
        _changelogWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void PlayerUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_stagedPlayerUpdate == null)
        {
            _ = CheckPlayerUpdatesAsync(manual: true);
            return;
        }
        SaveCurrentPosition();
        App.Settings.Save();
        double resumeSec = _mp != null && _mp.Time > 0 ? _mp.Time / 1000.0 : 0;
        if (PlayerUpdateService.LaunchAtomicSwap(_stagedPlayerUpdate, _currentFilePath, resumeSec))
            Close();
        else
            ShowOsd("! Güncelleme başlatılamadı");
    }
    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaxBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isWindowShade)
        {
            ExitWindowShade(restoreWindow: false, silent: true);
            WindowState = WindowState.Maximized;
            return;
        }
        if (_isSidebarMode)
        {
            ExitSidebarMode(restoreWindow: false, silent: true);
            WindowState = WindowState.Maximized;
            return;
        }
        if (_isMiniPiP)
        {
            _isMiniPiP = false;
            Topmost = false;
            SyncToolWindowsTopmost();
            WindowState = WindowState.Maximized;
            UpdateResponsiveLayout();
            return;
        }
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    private void NextEpCancel_Click(object sender, RoutedEventArgs e) => CancelNextEpCountdown();
    private void NextEpPlayNow_Click(object sender, RoutedEventArgs e)
    {
        var next = _pendingNextEntry;
        CancelNextEpCountdown();
        if (next != null) PlayPlaylistEntry(next);
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _uiTimer.Stop();
        _hideControlsTimer.Stop();
        _osdTimer.Stop();
        _centerOsdTimer.Stop();
        _nextEpTimer.Stop();
        _singleClickTimer.Stop();
        _volumeSaveTimer.Stop();
        Win11Dwm.PreventSystemSleep(false, false);
        SaveCurrentPosition();
        App.Settings.Save();
        _thumbService.ClearCache();
        AppBarService.Unregister();
        try { _studioWin?.Close(); } catch { }
        try { _appearanceWin?.Close(); } catch { }
        try { _storyboardWin?.Close(); } catch { }
        try { _shortcutsWin?.Close(); } catch { }
        try { _subSearchWin?.Close(); } catch { }
        try { _watchWin?.Close(); } catch { }
        try { _changelogWin?.Close(); } catch { }
        try { _watchTogether.Dispose(); } catch { }

        // Detach VideoView HWND first to prevent LibVLC Stop() UI-thread deadlock
        try { VideoView.MediaPlayer = null; } catch { }
        var mp = _mp;
        var media = _currentMedia;
        var eq = _equalizer;
        var vlc = _libVlc;
        _mp = null;
        _currentMedia = null;
        _equalizer = null;
        _libVlc = null;

        try
        {
            Task.Run(() =>
            {
                try { mp?.Stop(); } catch { }
                try { media?.Dispose(); } catch { }
                try { eq?.Dispose(); } catch { }
                try { mp?.Dispose(); } catch { }
                try { vlc?.Dispose(); } catch { }
            }).Wait(1200);
        }
        catch { }
    }

    // ── v1.2.0 Community Power Features ──────────────────────────────────────
    private void SkipChapterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null || _activeSkipChapter == null) return;
        bool wasHeuristic = _activeSkipChapter.IsHeuristic;
        _mp.Time = _activeSkipChapter.EndMs;
        if (wasHeuristic) _introDismissedForCurrentMedia = true;
        ShowOsd($"Atlandı: {_activeSkipChapter.Label}");
        SkipChapterPanel.Visibility = Visibility.Collapsed;
        BroadcastSyncIfActive("seek");
    }

    private void DismissSkipIntroBtn_Click(object sender, RoutedEventArgs e)
    {
        _introDismissedForCurrentMedia = true;
        SkipChapterPanel.Visibility = Visibility.Collapsed;
    }

    private void IntroSkipToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Data.ShowSkipIntroButton = !App.Settings.Data.ShowSkipIntroButton;
        App.Settings.Save();
        if (!App.Settings.Data.ShowSkipIntroButton)
            SkipChapterPanel.Visibility = Visibility.Collapsed;
        else
            _introDismissedForCurrentMedia = false;
        RefreshIntroSkipToggleUi();
        ShowOsd(App.Settings.Data.ShowSkipIntroButton
            ? "İntro Atlama Butonu (+85 sn): Açık"
            : "İntro Atlama Butonu (+85 sn): Kapalı");
    }

    private void RefreshIntroSkipToggleUi()
    {
        if (IntroSkipToggleBtn == null) return;
        bool on = App.Settings.Data.ShowSkipIntroButton;
        IntroSkipToggleBtn.Foreground = new SolidColorBrush(on ? Color.FromRgb(216, 180, 254) : Color.FromRgb(100, 116, 139));
        IntroSkipToggleBtn.BorderBrush = new SolidColorBrush(on ? Color.FromArgb(140, 192, 132, 252) : Color.FromArgb(36, 255, 255, 255));
        IntroSkipToggleBtn.Background = new SolidColorBrush(on ? Color.FromArgb(44, 139, 92, 246) : Color.FromArgb(18, 255, 255, 255));
    }

    private void AdjustAudioDelay(int deltaMs)
    {
        if (_mp == null) return;
        try
        {
            long newDelayUs = _mp.AudioDelay + (deltaMs * 1000L);
            _mp.SetAudioDelay(newDelayUs);
            ShowOsd($"♫ Ses Gecikmesi: {newDelayUs / 1000} ms");
        }
        catch { }
    }

    private void RotateVideo90()
    {
        if (_libVlc == null || _mp == null || string.IsNullOrEmpty(_currentFilePath) || !File.Exists(_currentFilePath))
        {
            ShowOsd("↻ Döndürme için yerel video açık olmalı");
            return;
        }
        _videoRotationDeg = (_videoRotationDeg + 90) % 360;
        long resumeAt = Math.Max(0, _mp.Time);
        bool wasPlaying = _mp.IsPlaying;

        _currentMedia?.Dispose();
        _currentMedia = new Media(_libVlc, new Uri(_currentFilePath));
        if (App.Settings.Data.NormalizeAudio)
        {
            _currentMedia.AddOption(":audio-filter=normvol");
            _currentMedia.AddOption(":norm-max-level=2.0");
        }
        if (!_isAudioMode && App.Settings.Data.VideoDeinterlace)
        {
            _currentMedia.AddOption(":deinterlace=1");
            _currentMedia.AddOption(":deinterlace-mode=yadif");
        }
        if (_videoRotationDeg != 0 && _colorFilterPipelineActive)
        {
            _currentMedia.AddOption(":avcodec-hw=none");
            _currentMedia.AddOption(":video-filter=transform:adjust");
            _currentMedia.AddOption($":transform-type={_videoRotationDeg}");
        }
        else if (_videoRotationDeg != 0)
        {
            _currentMedia.AddOption(":avcodec-hw=none");
            _currentMedia.AddOption(":video-filter=transform");
            _currentMedia.AddOption($":transform-type={_videoRotationDeg}");
        }
        else if (_colorFilterPipelineActive)
        {
            _currentMedia.AddOption(":avcodec-hw=none");
            _currentMedia.AddOption(":video-filter=adjust");
        }
        _pendingStartMs = resumeAt;
        _mp.Play(_currentMedia);
        _mp.SetRate((float)_playbackSpeed);
        if (!wasPlaying) _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() => { try { _mp?.Pause(); } catch { } }));
        ShowOsd($"↻ Döndürme: {_videoRotationDeg}°");
    }

    private void ApplyVideoTransform() => ApplyVideoZoom(_videoZoom);

    private void ApplyVideoZoom(double zoom)
    {
        if (_mp == null) return;
        _videoZoom = Math.Round(Math.Clamp(zoom, 1.0, 2.5), 2);
        try
        {
            if (_videoZoom <= 1.01)
            {
                _mp.Scale = 0f; // Auto-fit video cleanly to window
            }
            else
            {
                uint vw = 0, vh = 0;
                _mp.Size(0, ref vw, ref vh);
                if (vw > 0 && vh > 0)
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double winW = ActualWidth * dpi.DpiScaleX;
                    double winH = ActualHeight * dpi.DpiScaleY;
                    double fitScale = Math.Min(winW / vw, winH / vh);
                    _mp.Scale = (float)(fitScale * _videoZoom);
                }
                else
                {
                    _mp.Scale = (float)_videoZoom;
                }
            }
        }
        catch { }
    }

    private void ToggleStatsHud()
    {
        StatsHudBorder.Visibility = StatsHudBorder.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (StatsHudBorder.IsVisible && _mp != null)
            UpdateStatsHud(_mp.Time, _mp.Length);
    }

    private void UpdateStatsHud(long cur, long len)
    {
        if (_mp == null) return;
        uint w = 0, h = 0;
        try { _mp.Size(0, ref w, ref h); } catch { }
        float fps = 0;
        try { fps = _mp.Fps; } catch { }
        var ext = string.IsNullOrEmpty(_currentFilePath) ? "-" : System.IO.Path.GetExtension(_currentFilePath).TrimStart('.').ToUpperInvariant();
        StatsHudText.Text =
            $"▤ STATS FOR NERDS (Tab)\n" +
            $"Dosya    : {_currentDisplayTitle}\n" +
            $"Biçim    : {ext}   |   Çözünürlük: {(w > 0 ? $"{w}×{h}" : "Ses")}\n" +
            $"FPS      : {(fps > 0 ? fps.ToString("0.##") : "-")}   |   Hız: {_playbackSpeed:0.##}x\n" +
            $"Motor    : Direct3D11 + D3D11VA (Donanım)\n" +
            $"Zoom/Açı : {_videoZoom:0.0}x  /  {_videoRotationDeg}°\n" +
            $"Zaman    : {FormatTime(cur)} / {FormatTime(len)}";
    }

    private void AddBookmarkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            ShowOsd("◇ Sahne yer imleri yalnızca yerel dosyalar için desteklenir");
            return;
        }
        long ms = Math.Max(0, _mp.Time);
        string label = $"Sahne {FormatTime(ms)}";
        App.ResumeDb.AddBookmark(_currentFilePath, ms, label);
        RefreshBookmarksUi();
        DrawChapterMarkers();
        ShowOsd($"◇ Yer imi eklendi: {FormatTime(ms)}");
    }

    private void BookmarksToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        BookmarksBox.Visibility = BookmarksBox.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdateBookmarksToggleHeader();
    }

    private void UpdateBookmarksToggleHeader()
    {
        if (BookmarksToggleBtn == null) return;
        int c = BookmarksBox.Items.Count;
        string arrow = BookmarksBox.Visibility == Visibility.Visible ? "▾" : "▸";
        BookmarksToggleBtn.Content = c > 0 ? $"◇ Sahne Yer İmleri ({c}) {arrow}" : $"◇ Sahne Yer İmleri {arrow}";
    }

    private void RefreshBookmarksUi()
    {
        BookmarksBox.Items.Clear();
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            UpdateBookmarksToggleHeader();
            return;
        }
        foreach (var bm in App.ResumeDb.GetBookmarks(_currentFilePath))
        {
            var item = new ListBoxItem
            {
                Tag = bm,
                Content = $"◇ {FormatTime(bm.TimeMs)}  —  {bm.Label}",
                Padding = new Thickness(6, 4, 6, 4),
                ToolTip = "Gitmek için çift tıkla, silmek için sağ tıkla"
            };
            var cm = new ContextMenu();
            var del = new MenuItem { Header = "× Yer İmini Sil" };
            var bmId = bm.Id;
            del.Click += (_, _) => { App.ResumeDb.DeleteBookmark(bmId); RefreshBookmarksUi(); DrawChapterMarkers(); };
            cm.Items.Add(del);
            item.ContextMenu = cm;
            BookmarksBox.Items.Add(item);
        }
        UpdateBookmarksToggleHeader();
    }

    private void BookmarksBox_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_mp == null) return;
        if (BookmarksBox.SelectedItem is ListBoxItem li && li.Tag is SceneBookmark bm)
        {
            _mp.Time = bm.TimeMs;
            ShowOsd($"◇ Sahneye atlandı: {FormatTime(bm.TimeMs)}");
            BroadcastSyncIfActive("seek");
        }
    }

    private async Task ExportAbClipAsync(bool asGif)
    {
        if (string.IsNullOrEmpty(_currentFilePath) || _abStartMs < 0 || _abEndMs <= _abStartMs)
        {
            ShowOsd("✂ Önce A-B butonuna basarak başlangıç (A) ve bitiş (B) aralığı seç!");
            return;
        }
        ShowOsd(asGif ? "▤ GIF oluşturuluyor..." : "✂ Kayıpsız MP4 klip kesiliyor...");
        var (ok, outPath, err) = await ClipExportService.ExportClipAsync(_thumbService.FfmpegPath, _currentFilePath, _abStartMs, _abEndMs, asGif);
        ShowOsd(ok ? $"✓ Kaydedildi: {System.IO.Path.GetFileName(outPath)}" : $"! {err}");
    }

    private void OpenSubtitleSearch()
    {
        if (_subSearchWin != null && _subSearchWin.IsVisible) { _subSearchWin.Topmost = IsTopmostMode; _subSearchWin.Activate(); EnsureOverlayAboveVideo(); return; }
        _subSearchWin = new SubtitleSearchWindow(this, _currentDisplayTitle, path =>
        {
            if (_mp == null) return;
            try
            {
                var safeSub = SubtitleOverlayService.EnsureUtf8SubtitleCopy(path);
                _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(safeSub).AbsoluteUri, true);
                ShowOsd($"◇ Altyazı eklendi: {System.IO.Path.GetFileName(path)}");
            }
            catch { }
        });
        AttachToolWindowLifecycle(_subSearchWin, () => _subSearchWin = null);
        _subSearchWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void WatchTogetherBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_watchWin != null && _watchWin.IsVisible)
        {
            _watchWin.Close();
            return;
        }
        _watchWin = new WatchTogetherWindow(this, _watchTogether, onForceSync: () =>
        {
            if (_watchTogether.IsHost && !string.IsNullOrWhiteSpace(_currentFilePath))
                _watchTogether.SetHostedLocalMedia(_currentFilePath);
            BroadcastSyncIfActive("sync", explicitPlaying: _mp?.IsPlaying);
        });
        AttachToolWindowLifecycle(_watchWin, () => _watchWin = null);
        _watchWin.Show();
        EnsureOverlayAboveVideo();
    }

    private void OpenUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Title = "◎ Yayın, Radyo & Podcast Merkezi — Aether Pulse",
            Owner = this,
            Topmost = IsTopmostMode,
            Width = 580,
            Height = 420,
            WindowStartupLocation = (_isWindowShade || _isSidebarMode || _isMiniPiP) ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(14, 14, 20)),
            Foreground = Brushes.White
        };
        dlg.Loaded += (_, _) => { Win11Dwm.ApplyDarkRounded(dlg); ClampDialogToMonitor(dlg); };

        string? chosenUrl = null;
        string? chosenTitle = null;
        bool asPlaylist = false;

        var tabs = new TabControl
        {
            Margin = new Thickness(14),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White
        };

        // ── TAB 1: URL / STREAM ──
        var urlPanel = new StackPanel { Margin = new Thickness(6, 12, 6, 6) };
        urlPanel.Children.Add(new TextBlock
        {
            Text = "YouTube, Twitch/Kick, HLS (.m3u8), radyo sitesi (kafaradyo.com, canliradyodinle.fm...), Spotify/Apple Podcast veya doğrudan medya bağlantısını gir:",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });
        var tb = new TextBox
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 12.5
        };
        try
        {
            var copied = Clipboard.GetText()?.Trim() ?? "";
            if (Uri.TryCreate(copied, UriKind.Absolute, out var copiedUri) && copiedUri.Scheme is "http" or "https")
                tb.Text = copied;
        }
        catch { }
        urlPanel.Children.Add(tb);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var pasteBtn = new Button
        {
            Content = "▤ Panodan Yapıştır",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(11, 6, 11, 6)
        };
        pasteBtn.Click += (_, _) =>
        {
            try
            {
                var copied = Clipboard.GetText()?.Trim() ?? "";
                if (Uri.TryCreate(copied, UriKind.Absolute, out var copiedUri) && copiedUri.Scheme is "http" or "https")
                {
                    tb.Text = copied;
                    tb.Focus();
                    tb.CaretIndex = tb.Text.Length;
                }
                else ShowOsd("Panoda HTTP/HTTPS bağlantısı bulunamadı.");
            }
            catch (Exception ex) { ShowOsd("Pano okunamadı: " + ex.Message); }
        };
        var pullListBtn = new Button
        {
            Content = "☰ Liste / Bölümleri Çek",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(13, 6, 13, 6)
        };
        var playBtn = new Button
        {
            Content = "▸ Oynat",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(80, 139, 92, 246)),
            Padding = new Thickness(16, 6, 16, 6)
        };
        playBtn.Click += (_, _) => { chosenUrl = tb.Text.Trim(); asPlaylist = false; dlg.Close(); };
        pullListBtn.Click += (_, _) => { chosenUrl = tb.Text.Trim(); asPlaylist = true; dlg.Close(); };
        tb.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ke.Handled = true; chosenUrl = tb.Text.Trim(); asPlaylist = false; dlg.Close(); }
            else if (ke.Key == Key.Escape) { ke.Handled = true; dlg.Close(); }
        };
        btnRow.Children.Add(pasteBtn);
        btnRow.Children.Add(pullListBtn);
        btnRow.Children.Add(playBtn);
        urlPanel.Children.Add(btnRow);

        urlPanel.Children.Add(new TextBlock
        {
            Text = "✧ İpucu: Radyo sitelerinden otomatik akış çekilir; URL bilmiyorsan 'Canlı Radyo Ara' veya 'Podcast Ara' sekmesini kullan.",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(120, 134, 156)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 18, 0, 0)
        });
        tabs.Items.Add(new TabItem { Header = "◎ URL / Yayın", Content = urlPanel });

        // ── TAB 2: LIVE RADIO DIRECTORY SEARCH ──
        var radioDock = new DockPanel { Margin = new Thickness(6, 10, 6, 6) };
        var radioTop = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var radioSearchBtn = new Button
        {
            Content = "⌕ Ara",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(80, 139, 92, 246)),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(8, 0, 0, 0)
        };
        DockPanel.SetDock(radioSearchBtn, Dock.Right);
        var radioBox = new TextBox
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 12.5,
            Text = "Kafa Radyo"
        };
        radioTop.Children.Add(radioSearchBtn);
        radioTop.Children.Add(radioBox);
        DockPanel.SetDock(radioTop, Dock.Top);

        var radioStatus = new TextBlock { Text = "İstasyon adı yazıp Ara'ya bas (örn: Kafa Radyo, PowerTürk, TRT FM, Alem FM)", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(radioStatus, Dock.Top);

        var radioList = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 30)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            FontSize = 12
        };
        var radioResults = new List<RadioStationSearchItem>();
        async Task DoRadioSearchAsync()
        {
            var q = radioBox.Text.Trim();
            if (q.Length < 2) return;
            radioStatus.Text = $"◎ '{q}' aranıyor...";
            radioList.Items.Clear();
            radioResults = await StreamResolverService.SearchRadioStationsAsync(q, 20);
            if (radioResults.Count == 0) { radioStatus.Text = "İstasyon bulunamadı."; return; }
            radioStatus.Text = $"{radioResults.Count} canlı radyo bulundu — çalmak için çift tıkla:";
            foreach (var st in radioResults)
                radioList.Items.Add($"◎ {st.Name}  {(string.IsNullOrEmpty(st.Country) ? "" : $"[{st.Country}]")}  {(st.Bitrate > 0 ? $"• {st.Bitrate} kbps" : "")}");
        }
        radioSearchBtn.Click += async (_, _) => await DoRadioSearchAsync();
        radioBox.KeyDown += async (_, ke) => { if (ke.Key == Key.Enter) { ke.Handled = true; await DoRadioSearchAsync(); } };
        radioList.MouseDoubleClick += (_, _) =>
        {
            if (radioList.SelectedIndex >= 0 && radioList.SelectedIndex < radioResults.Count)
            {
                var st = radioResults[radioList.SelectedIndex];
                chosenUrl = st.StreamUrl;
                chosenTitle = st.Name;
                asPlaylist = false;
                dlg.Close();
            }
        };
        radioDock.Children.Add(radioTop);
        radioDock.Children.Add(radioStatus);
        radioDock.Children.Add(radioList);
        tabs.Items.Add(new TabItem { Header = "◎ Canlı Radyo Ara", Content = radioDock });

        // ── TAB 3: OPEN PODCAST SEARCH ──
        var podDock = new DockPanel { Margin = new Thickness(6, 10, 6, 6) };
        var podTop = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var podSearchBtn = new Button
        {
            Content = "⌕ Ara",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(80, 139, 92, 246)),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(8, 0, 0, 0)
        };
        DockPanel.SetDock(podSearchBtn, Dock.Right);
        var podBox = new TextBox
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 12.5
        };
        podTop.Children.Add(podSearchBtn);
        podTop.Children.Add(podBox);
        DockPanel.SetDock(podTop, Dock.Top);

        var podStatus = new TextBlock { Text = "Podcast adı yazıp Ara'ya bas — çift tıklayınca tüm bölümler listeye çekilir:", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(podStatus, Dock.Top);

        var podList = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 30)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            FontSize = 12
        };
        var podResults = new List<PodcastSearchItem>();
        async Task DoPodSearchAsync()
        {
            var q = podBox.Text.Trim();
            if (q.Length < 2) return;
            podStatus.Text = $"◉ '{q}' aranıyor...";
            podList.Items.Clear();
            podResults = await StreamResolverService.SearchPodcastsAsync(q, 15);
            if (podResults.Count == 0) { podStatus.Text = "Açık RSS podcast bulunamadı."; return; }
            podStatus.Text = $"{podResults.Count} podcast bulundu — bölümleri çekmek için çift tıkla:";
            foreach (var p in podResults)
                podList.Items.Add($"◉ {p.Name}  {(string.IsNullOrEmpty(p.Artist) ? "" : $"— {p.Artist}")}");
        }
        podSearchBtn.Click += async (_, _) => await DoPodSearchAsync();
        podBox.KeyDown += async (_, ke) => { if (ke.Key == Key.Enter) { ke.Handled = true; await DoPodSearchAsync(); } };
        podList.MouseDoubleClick += (_, _) =>
        {
            if (podList.SelectedIndex >= 0 && podList.SelectedIndex < podResults.Count)
            {
                var p = podResults[podList.SelectedIndex];
                chosenUrl = p.FeedUrl;
                chosenTitle = p.Name;
                asPlaylist = true;
                dlg.Close();
            }
        };
        podDock.Children.Add(podTop);
        podDock.Children.Add(podStatus);
        podDock.Children.Add(podList);
        tabs.Items.Add(new TabItem { Header = "◉ Podcast Ara", Content = podDock });

        dlg.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        dlg.Content = tabs;
        dlg.ShowDialog();

        if (string.IsNullOrWhiteSpace(chosenUrl)) return;
        if (asPlaylist || chosenUrl.Contains("playlist?list=", StringComparison.OrdinalIgnoreCase))
        {
            _ = PullOnlinePlaylistFromUrlAsync(chosenUrl);
        }
        else
        {
            _ = OpenStreamUrlAsync(chosenUrl, overrideTitle: chosenTitle);
        }
    }

    private async Task PullOnlinePlaylistFromUrlAsync(string url)
    {
        var (ok, items, err) = await StreamResolverService.ResolvePlaylistAsync(url, s => Dispatcher.BeginInvoke(() => ShowOsd(s)));
        if (!ok || items.Count == 0)
        {
            ShowOsd("! Liste çekilemedi: " + err);
            return;
        }
        var plName = $"Online Liste {DateTime.Now:dd.MM HH.mm}";
        PlaylistManagerService.SavePlaylist(plName, items);
        SelectAndViewPlaylist(plName);
        PlaylistDrawer.Visibility = Visibility.Visible;
        UpdateResponsiveLayout();
        ShowOsd($"◎ '{plName}' oluşturuldu ({items.Count} parça)!");
        if (!_hasLoadedMedia && items.Count > 0) PlayViewedPlaylistFrom(0);
    }

    private void SleepBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SleepBtn, Placement = PlacementMode.Bottom };
        void AddOpt(string text, Action onClick)
        {
            var mi = new MenuItem { Header = text };
            mi.Click += (_, _) => onClick();
            menu.Items.Add(mi);
        }
        AddOpt("✕ Zamanlayıcıyı Kapat", () => { _sleepAtUtc = null; _sleepAfterEpisode = false; SleepBadge.Visibility = Visibility.Collapsed; ShowOsd("⏰ Uyku zamanlayıcısı kapatıldı"); });
        AddOpt("▸ Bu Bölüm Bitince Oynatıcıyı Kapat", () => { _sleepAtUtc = null; _sleepAfterEpisode = true; _sleepPcMode = false; SleepBadgeText.Text = "⏰ Bölüm sonu"; SleepBadge.Visibility = Visibility.Visible; ShowOsd("⏰ Bölüm bitince kapatılacak"); });
        AddOpt("⏱ 15 Dakika Sonra Kapat", () => SetSleepTimer(15, false));
        AddOpt("⏱ 30 Dakika Sonra Kapat", () => SetSleepTimer(30, false));
        AddOpt("⏱ 60 Dakika Sonra Kapat", () => SetSleepTimer(60, false));
        menu.Items.Add(new Separator());
        AddOpt("☾ 30 Dakika Sonra Bilgisayarı Uykuya Al", () => SetSleepTimer(30, true));
        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void SetSleepTimer(int minutes, bool sleepPc)
    {
        _sleepAfterEpisode = false;
        _sleepPcMode = sleepPc;
        _sleepAtUtc = DateTime.UtcNow.AddMinutes(minutes);
        ShowOsd(sleepPc ? $"☾ {minutes} dk sonra PC uykuya alınacak" : $"⏰ {minutes} dk sonra oynatıcı kapanacak");
    }

    private void TriggerSleepAction()
    {
        try { _mp?.Pause(); } catch { }
        SaveCurrentPosition();
        if (_sleepPcMode)
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
        }
        else
        {
            Close();
        }
    }

    private static string FormatTime(long ms)
    {
        if (ms <= 0) return "00:00";
        var ts = TimeSpan.FromMilliseconds(ms);
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");
    }
}
