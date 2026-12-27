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
    private readonly List<string> _playlist = [];
    private readonly Border[] _vizBars = new Border[14];
    private readonly Random _rng = new();

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _hideControlsTimer;
    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _centerOsdTimer;
    private readonly DispatcherTimer _nextEpTimer;
    private readonly DispatcherTimer _singleClickTimer;

    private string _currentFilePath = "";
    private string _currentDisplayTitle = "";
    private bool _isSeeking;
    private bool _isFullscreen;
    private WindowState _preFsState = WindowState.Normal;
    private Rect _preFsBounds;
    private bool _isMiniPiP;
    private Rect _preMiniBounds;
    private double _playbackSpeed = 1.0;
    private long _abStartMs = -1;
    private long _abEndMs = -1;
    private int _nextEpCountdown;
    private string? _pendingNextEpPath;
    private long _pendingStartMs;
    private string? _pendingSubtitlePath;
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private StudioWindow? _studioWin;
    private ShortcutsWindow? _shortcutsWin;
    private SubtitleSearchWindow? _subSearchWin;
    private WatchTogetherWindow? _watchWin;
    private bool _barsVisible = true;
    private bool _dualSubEnabled = true;
    private bool _isMenuOpen;
    private bool _appliedFolderPrefs;
    private bool _suppressSyncBroadcast;
    private SkippableChapter? _activeSkipChapter;
    private LibVLCSharp.Shared.Structures.ChapterDescription[]? _cachedChapters;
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
                && !_isMenuOpen
                && !_isSeeking
                && !PlaylistDrawer.IsVisible
                && !MusicModeOverlay.IsVisible
                && !WelcomeOverlay.IsVisible
                && !BottomBar.IsMouseOver
                && !TopBar.IsMouseOver
                && _studioWin == null
                && _shortcutsWin == null
                && _subSearchWin == null
                && _watchWin == null)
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
            TogglePlayPause();
        };

        ApplyLocalizedLabels();
        InitVisualizerBars();
        WireWatchTogetherEvents();
        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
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
    }

    private void WireWatchTogetherEvents()
    {
        _watchTogether.OnStatusChanged += status => Dispatcher.BeginInvoke(() =>
        {
            SyncBadgeText.Text = "👥 " + status;
            SyncBadge.Visibility = _watchTogether.IsActive ? Visibility.Visible : Visibility.Collapsed;
        });
        _watchTogether.OnRemoteSync += pkt => Dispatcher.BeginInvoke(() =>
        {
            if (_mp == null) return;
            _suppressSyncBroadcast = true;
            try
            {
                if (Math.Abs(_mp.Time - pkt.TimeMs) > 900)
                    _mp.Time = pkt.TimeMs;
                if (pkt.Rate > 0.2 && Math.Abs(_playbackSpeed - pkt.Rate) > 0.05)
                {
                    _playbackSpeed = pkt.Rate;
                    _mp.SetRate((float)_playbackSpeed);
                    SpeedBtn.Content = $"{_playbackSpeed:0.##}x";
                }
                if (pkt.IsPlaying && !_mp.IsPlaying) _mp.Play();
                else if (!pkt.IsPlaying && _mp.IsPlaying) _mp.Pause();
                ShowOsd($"👥 Senkronize edildi ({FormatTime(pkt.TimeMs)})");
            }
            finally { _suppressSyncBroadcast = false; }
        });
    }

    private void BroadcastSyncIfActive(string type)
    {
        if (_suppressSyncBroadcast || !_watchTogether.IsActive || _mp == null) return;
        _watchTogether.Broadcast(new SyncPacket(type, Math.Max(0, _mp.Time), _mp.IsPlaying, _playbackSpeed));
    }

    private void ApplyLocalizedLabels()
    {
        WelcomeTitleText.Text = PlayerLocalization.T("drop.title");
        WelcomeSubText.Text = PlayerLocalization.T("drop.sub");
        WelcomeOpenBtn.Content = "📂 " + PlayerLocalization.T("btn.open");
        RecentHeaderText.Text = PlayerLocalization.T("lbl.recent");
        MusicSubText.Text = PlayerLocalization.T("lbl.music_mode");
        NextEpCancelBtn.Content = PlayerLocalization.T("btn.cancel");
        NextEpPlayBtn.Content = "▶ " + PlayerLocalization.T("btn.play_now");
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        Win11Dwm.ApplyDarkRounded(this);
        Win11Dwm.ForceBlackHwndTree(this);
        ApplySubtitleStyle();
        if (PresentationSource.FromVisual(this) is HwndSource src)
            src.AddHook(WndProc);
        InitLibVlc();
        RefreshRecentList();

        if (!string.IsNullOrWhiteSpace(_initialRequest.FilePath) && File.Exists(_initialRequest.FilePath))
            OpenMediaFile(_initialRequest.FilePath, _initialRequest.StartSeconds, _initialRequest.SubtitlePath, _initialRequest.Title);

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

    private void InitLibVlc()
    {
        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC(
                "--vout=direct3d11",
                "--avcodec-hw=d3d11va",
                "--avcodec-fast",
                "--avcodec-threads=0",
                "--drop-late-frames",
                "--skip-frames",
                "--no-video-title-show",
                "--no-osd",
                "--no-snapshot-preview",
                "--sub-autodetect-file",
                "--file-caching=250",
                "--network-caching=800");
            int savedVol = Math.Clamp(App.Settings.Data.LastVolume, 0, 200);
            _mp = new LibVLCSharp.Shared.MediaPlayer(_libVlc)
            {
                Volume = savedVol,
                EnableMouseInput = false,
                EnableKeyInput = false
            };
            _initializingVolume = true;
            VolumeSlider.Value = savedVol;
            VolPctText.Text = $"%{savedVol}";
            MuteBtn.Content = savedVol == 0 ? "🔇" : "🔊";
            _initializingVolume = false;

            _equalizer = new Equalizer();
            VideoView.MediaPlayer = _mp;

            _mp.Vout += (_, _) => Dispatcher.BeginInvoke(() => Win11Dwm.ForceBlackHwndTree(this));
            _mp.Playing += (_, _) => Dispatcher.BeginInvoke(OnMediaPlaying);
            _mp.Paused += (_, _) => Dispatcher.BeginInvoke(() => PlayPauseBtn.Content = "▶");
            _mp.Stopped += (_, _) => Dispatcher.BeginInvoke(() => PlayPauseBtn.Content = "▶");
            _mp.EndReached += (_, _) => Dispatcher.BeginInvoke(OnMediaEnded);
            _mp.LengthChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                RefreshChapterCache();
                DrawChapterMarkers();
            });

            _uiTimer.Start();
            Win11Dwm.ForceBlackHwndTree(this);
        }
        catch (Exception ex)
        {
            App.LogCrash("InitLibVlc", ex);
            MessageBox.Show($"Medya motoru başlatılamadı:\n{ex.Message}", "Aether Player", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void HandleExternalRequest(PlayerLaunchRequest req)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (string.IsNullOrWhiteSpace(req.FilePath) || !File.Exists(req.FilePath)) return;

        if (req.Enqueue && !string.IsNullOrWhiteSpace(_currentFilePath))
        {
            if (!_playlist.Contains(req.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                _playlist.Add(req.FilePath);
                RefreshPlaylistUi();
                ShowOsd($"☰ Listeye eklendi: {System.IO.Path.GetFileName(req.FilePath)}");
            }
            return;
        }
        OpenMediaFile(req.FilePath, req.StartSeconds, req.SubtitlePath, req.Title);
    }

    private void OpenMediaFile(string filePath, double explicitStartSec = 0, string? subtitlePath = null, string? customTitle = null)
    {
        if (_libVlc == null || _mp == null || !File.Exists(filePath)) return;

        SaveCurrentPosition();
        CancelNextEpCountdown();
        _abStartMs = -1;
        _abEndMs = -1;
        AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        _dualSub.Clear();
        _dualSubEnabled = true;
        DualSubtitleBorder.Visibility = Visibility.Collapsed;
        _thumbService.ClearCache();
        _lyrics.Clear();
        _appliedFolderPrefs = false;
        _activeSkipChapter = null;
        _cachedChapters = null;
        SkipChapterBtn.Visibility = Visibility.Collapsed;
        MusicLyricCurrent.Visibility = Visibility.Collapsed;
        MusicLyricNext.Visibility = Visibility.Collapsed;

        _currentFilePath = System.IO.Path.GetFullPath(filePath);
        _currentDisplayTitle = !string.IsNullOrWhiteSpace(customTitle)
            ? customTitle
            : System.IO.Path.GetFileNameWithoutExtension(_currentFilePath);

        Title = $"{_currentDisplayTitle} — Aether Player";
        TitleText.Text = _currentDisplayTitle;
        WelcomeOverlay.Visibility = Visibility.Collapsed;

        bool isAudio = EpisodeDetector.IsAudioFile(_currentFilePath);
        MusicModeOverlay.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        MusicTitleText.Text = _currentDisplayTitle;
        MusicArtistText.Visibility = Visibility.Collapsed;
        MusicCoverImg.Source = null;
        MusicCoverImg.Visibility = Visibility.Collapsed;
        MusicNoteFallback.Visibility = Visibility.Visible;
        if (isAudio)
        {
            MusicFormatText.Text = System.IO.Path.GetExtension(_currentFilePath).TrimStart('.').ToUpperInvariant() + " AUDIO";
            TryLoadFolderAlbumArt(_currentFilePath);
            _lyrics.TryLoadForAudio(_currentFilePath);
        }

        // Build natural-sorted folder playlist asynchronously so playback starts instantly without disk-scan delay
        var targetForList = _currentFilePath;
        _playlist.Clear();
        _playlist.Add(targetForList);
        _ = Task.Run(() => EpisodeDetector.GetFolderPlaylist(targetForList)).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!string.Equals(_currentFilePath, targetForList, StringComparison.OrdinalIgnoreCase)) return;
                    _playlist.Clear();
                    _playlist.AddRange(t.Result);
                    RefreshPlaylistUi();
                });
            }
        });
        RefreshBookmarksUi();

        // Resume from explicit start or SQLite saved timestamp
        _pendingStartMs = explicitStartSec > 0
            ? (long)(explicitStartSec * 1000)
            : App.ResumeDb.GetSavedPositionMs(_currentFilePath);
        _pendingSubtitlePath = subtitlePath;

        _currentMedia?.Dispose();
        _currentMedia = new Media(_libVlc, new Uri(_currentFilePath));
        _videoRotationDeg = 0;
        _videoZoom = 1.0;
        SeekSlider.Value = 0;
        TimeText.Text = "00:00 / 00:00";
        _mp.Scale = 0f;
        _mp.AspectRatio = null;
        _mp.CropGeometry = null;
        _mp.Play(_currentMedia);
        _mp.SetRate((float)_playbackSpeed);
        Win11Dwm.ForceBlackHwndTree(this);
        ShowControlsTemporarily();
    }

    private void OnMediaPlaying()
    {
        PlayPauseBtn.Content = "⏸";
        if (_mp == null) return;

        if (_pendingStartMs > 0)
        {
            long target = _pendingStartMs;
            _pendingStartMs = 0;
            _mp.Time = target;
            ShowOsd($"↻ Kaldığı yerden devam: {FormatTime(target)}");
        }

        if (!string.IsNullOrWhiteSpace(_pendingSubtitlePath) && File.Exists(_pendingSubtitlePath))
        {
            try { _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(_pendingSubtitlePath).AbsoluteUri, true); } catch { }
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
            else if (EpisodeDetector.IsAudioFile(_currentFilePath))
            {
                var ext = System.IO.Path.GetExtension(_currentFilePath).TrimStart('.').ToUpperInvariant();
                MediaInfoText.Text = ext;
                MediaInfoBadge.Visibility = Visibility.Visible;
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
        Win11Dwm.ForceBlackHwndTree(this);
        _ = Task.Delay(140).ContinueWith(_ => Dispatcher.BeginInvoke(() => Win11Dwm.ForceBlackHwndTree(this)));
        ShowControlsTemporarily();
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
                MusicArtistText.Text = !string.IsNullOrWhiteSpace(album) ? $"{artist}  •  {album}" : artist;
                MusicArtistText.Visibility = Visibility.Visible;
            }

            if (MusicCoverImg.Source == null)
            {
                var artUrl = _currentMedia.Meta(MetadataType.ArtworkURL);
                if (!string.IsNullOrWhiteSpace(artUrl) && Uri.TryCreate(artUrl, UriKind.Absolute, out var uri) && uri.IsFile && File.Exists(uri.LocalPath))
                    SetAlbumCoverImage(uri.LocalPath);
            }
        }
        catch { }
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
            MusicCoverImg.Source = bmp;
            MusicCoverImg.Visibility = Visibility.Visible;
            MusicNoteFallback.Visibility = Visibility.Collapsed;
        }
        catch { }
    }

    private void OnMediaEnded()
    {
        PlayPauseBtn.Content = "▶";
        SaveCurrentPosition(forceFinished: true);
        ShowControlsTemporarily();

        if (_sleepAfterEpisode)
        {
            _sleepAfterEpisode = false;
            TriggerSleepAction();
            return;
        }

        // Repeat One mode: replay current media immediately
        if (_repeatMode == 1 && !string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
        {
            OpenMediaFile(_currentFilePath, explicitStartSec: 0.01);
            return;
        }

        var next = GetNextPlaylistTrack(allowWrap: _repeatMode == 2);
        if (!string.IsNullOrEmpty(next) && File.Exists(next))
        {
            _pendingNextEpPath = next;
            _nextEpCountdown = 5;
            NextEpTitle.Text = System.IO.Path.GetFileNameWithoutExtension(next);
            NextEpHeader.Text = $"{PlayerLocalization.T("lbl.next_ep")} — {_nextEpCountdown}s";
            NextEpCard.Visibility = Visibility.Visible;
            _nextEpTimer.Start();
        }
    }

    private string? GetNextPlaylistTrack(bool allowWrap)
    {
        if (_playlist.Count == 0) return null;
        if (_shuffleEnabled && _playlist.Count > 1)
        {
            var candidates = _playlist.Where(f => !string.Equals(f, _currentFilePath, StringComparison.OrdinalIgnoreCase)).ToList();
            return candidates.Count > 0 ? candidates[_rng.Next(candidates.Count)] : _playlist[0];
        }
        int idx = _playlist.FindIndex(f => string.Equals(f, _currentFilePath, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < _playlist.Count) return _playlist[idx + 1];
        if (allowWrap && _playlist.Count > 0) return _playlist[0];
        return null;
    }

    private void OnNextEpTick(object? sender, EventArgs e)
    {
        _nextEpCountdown--;
        if (_nextEpCountdown <= 0)
        {
            var next = _pendingNextEpPath;
            CancelNextEpCountdown();
            if (!string.IsNullOrEmpty(next)) OpenMediaFile(next);
            return;
        }
        NextEpHeader.Text = $"{PlayerLocalization.T("lbl.next_ep")} — {_nextEpCountdown}s";
    }

    private void CancelNextEpCountdown()
    {
        _nextEpTimer.Stop();
        _pendingNextEpPath = null;
        NextEpCard.Visibility = Visibility.Collapsed;
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        if (_mp == null || string.IsNullOrEmpty(_currentFilePath)) return;
        long len = _mp.Length;
        long cur = _mp.Time;

        if (!_isSeeking && len > 0)
            SeekSlider.Value = Math.Clamp((double)cur / len * 1000.0, 0, 1000);

        TimeText.Text = _showRemainingTime && len > 0
            ? $"-{FormatTime(Math.Max(0, len - cur))} / {FormatTime(len)}"
            : $"{FormatTime(cur)} / {FormatTime(len)}";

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

        // Music Mode: Synced .lrc Lyrics & Animated Rhythm Visualizer
        if (MusicModeOverlay.IsVisible)
        {
            if (_mp.IsPlaying)
            {
                for (int i = 0; i < _vizBars.Length; i++)
                    _vizBars[i].Height = _rng.Next(6, 33);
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

        // Smart Skip Intro / Outro chapter detection (uses cached chapters — zero P/Invoke overhead per tick)
        if (len > 0 && !MusicModeOverlay.IsVisible && _cachedChapters is { Length: > 0 })
        {
            var skip = ChapterSkipService.FindActiveSkippable(_cachedChapters, cur, len);
            _activeSkipChapter = skip;
            if (skip != null)
            {
                if (App.Settings.Data.AutoSkipIntro && skip.IsIntro)
                {
                    _mp.Time = skip.EndMs;
                    ShowOsd($"⏭ Otomatik atlandı: {skip.Label}");
                    SkipChapterBtn.Visibility = Visibility.Collapsed;
                }
                else
                {
                    var label = skip.IsIntro ? $"⏭ Intro'yu Atla ({skip.Label})" : $"⏭ Outro'yu Atla ({skip.Label})";
                    if (!Equals(SkipChapterBtn.Content, label)) SkipChapterBtn.Content = label;
                    if (SkipChapterBtn.Visibility != Visibility.Visible) SkipChapterBtn.Visibility = Visibility.Visible;
                }
            }
            else if (SkipChapterBtn.Visibility != Visibility.Collapsed)
            {
                SkipChapterBtn.Visibility = Visibility.Collapsed;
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
                    double x = ((double)ch.TimeOffset / len) * w;
                    var tick = new Rectangle
                    {
                        Width = 2.5,
                        Height = 6,
                        Fill = new SolidColorBrush(Color.FromRgb(249, 115, 22)),
                        RadiusX = 1,
                        RadiusY = 1
                    };
                    Canvas.SetLeft(tick, x);
                    ChapterMarkersCanvas.Children.Add(tick);
                }
            }

            // Also render golden Scene Bookmark markers on timeline
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                foreach (var bm in App.ResumeDb.GetBookmarks(_currentFilePath))
                {
                    if (bm.TimeMs <= 0 || bm.TimeMs >= len) continue;
                    double x = ((double)bm.TimeMs / len) * w;
                    var dot = new Ellipse
                    {
                        Width = 6,
                        Height = 6,
                        Fill = new SolidColorBrush(Color.FromRgb(250, 204, 21))
                    };
                    Canvas.SetLeft(dot, x - 3);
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
                Text = "▶  " + rec.Title,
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
                var fill = new Border
                {
                    CornerRadius = new CornerRadius(2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(4, 500 * pct),
                    Background = new LinearGradientBrush(Color.FromRgb(139, 92, 246), Color.FromRgb(249, 115, 22), 0)
                };
                track.Children.Add(fill);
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

    private void RefreshPlaylistUi()
    {
        PlaylistBox.Items.Clear();
        var filter = (PlaylistSearchBox?.Text ?? "").Trim();
        if (PlaylistSearchHint != null)
            PlaylistSearchHint.Visibility = string.IsNullOrEmpty(filter) ? Visibility.Visible : Visibility.Collapsed;
        if (PlaylistCountText != null)
            PlaylistCountText.Text = $"({_playlist.Count} öğe)";

        for (int i = 0; i < _playlist.Count; i++)
        {
            var f = _playlist[i];
            var name = System.IO.Path.GetFileNameWithoutExtension(f);
            if (!string.IsNullOrEmpty(filter) && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            bool cur = string.Equals(f, _currentFilePath, StringComparison.OrdinalIgnoreCase);
            var ext = System.IO.Path.GetExtension(f).TrimStart('.').ToUpperInvariant();

            var row = new DockPanel();
            var badge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(30, 192, 132, 252)),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = ext, FontSize = 9.5, Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)) }
            };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);

            var title = new TextBlock
            {
                Text = (cur ? "▶ " : $"{i + 1:00}. ") + name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = cur
                    ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
                    : new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontWeight = cur ? FontWeights.SemiBold : FontWeights.Normal
            };
            row.Children.Add(title);

            var item = new ListBoxItem { Tag = f, Content = row };
            PlaylistBox.Items.Add(item);
        }
    }

    private void PlaylistSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshPlaylistUi();

    private void PlaylistAddBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Oynatma Listesine Dosya Ekle",
            Multiselect = true,
            Filter = "Medya Dosyaları|*.mkv;*.mp4;*.webm;*.avi;*.mov;*.ts;*.m2ts;*.flv;*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a|Tüm Dosyalar|*.*"
        };
        if (ofd.ShowDialog(this) != true || ofd.FileNames.Length == 0) return;

        int added = 0;
        foreach (var f in ofd.FileNames)
        {
            if (!_playlist.Contains(f, StringComparer.OrdinalIgnoreCase))
            {
                _playlist.Add(f);
                added++;
            }
        }
        RefreshPlaylistUi();
        if (string.IsNullOrEmpty(_currentFilePath) && _playlist.Count > 0)
            OpenMediaFile(_playlist[0]);
        else if (added > 0)
            ShowOsd($"☰ Listeye {added} dosya eklendi");
    }

    private void PlaylistShuffleBtn_Click(object sender, RoutedEventArgs e)
    {
        _shuffleEnabled = !_shuffleEnabled;
        PlShuffleBtn.Foreground = _shuffleEnabled
            ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
            : new SolidColorBrush(Color.FromRgb(203, 213, 225));
        PlShuffleBtn.Background = _shuffleEnabled
            ? new SolidColorBrush(Color.FromArgb(48, 139, 92, 246))
            : Brushes.Transparent;
        ShowOsd(_shuffleEnabled ? "🔀 Karıştır (Shuffle): AÇIK" : "🔀 Karıştır (Shuffle): KAPALI");
    }

    private void PlaylistRepeatBtn_Click(object sender, RoutedEventArgs e)
    {
        _repeatMode = (_repeatMode + 1) % 3;
        PlRepeatBtn.Content = _repeatMode switch { 1 => "🔂", 2 => "🔁∞", _ => "🔁" };
        PlRepeatBtn.Foreground = _repeatMode > 0
            ? new SolidColorBrush(Color.FromRgb(251, 146, 60))
            : new SolidColorBrush(Color.FromRgb(203, 213, 225));
        PlRepeatBtn.Background = _repeatMode > 0
            ? new SolidColorBrush(Color.FromArgb(40, 249, 115, 22))
            : Brushes.Transparent;
        ShowOsd(_repeatMode switch
        {
            1 => "🔂 Tekrar Modu: Tek Parça",
            2 => "🔁 Tekrar Modu: Tüm Liste",
            _ => "🔁 Tekrar Modu: Kapalı"
        });
    }

    private void PlaylistMoveUpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not string path) return;
        int idx = _playlist.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        if (idx <= 0) return;
        (_playlist[idx - 1], _playlist[idx]) = (_playlist[idx], _playlist[idx - 1]);
        RefreshPlaylistUi();
        if (idx - 1 < PlaylistBox.Items.Count) PlaylistBox.SelectedIndex = idx - 1;
    }

    private void PlaylistMoveDownBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not string path) return;
        int idx = _playlist.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        if (idx < 0 || idx >= _playlist.Count - 1) return;
        (_playlist[idx + 1], _playlist[idx]) = (_playlist[idx], _playlist[idx + 1]);
        RefreshPlaylistUi();
        if (idx + 1 < PlaylistBox.Items.Count) PlaylistBox.SelectedIndex = idx + 1;
    }

    private void PlaylistRemoveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is not ListBoxItem li || li.Tag is not string path) return;
        _playlist.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        RefreshPlaylistUi();
    }

    private void PlaylistClearBtn_Click(object sender, RoutedEventArgs e)
    {
        _playlist.Clear();
        if (!string.IsNullOrEmpty(_currentFilePath)) _playlist.Add(_currentFilePath);
        RefreshPlaylistUi();
        ShowOsd("🧹 Oynatma listesi temizlendi");
    }

    private void AnimateBars(bool show)
    {
        if (_barsVisible == show) return;
        _barsVisible = show;

        var dur = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };

        if (show)
        {
            TopBar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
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
        if (!_barsVisible) AnimateBars(true);
        if (Cursor != Cursors.Arrow) Cursor = Cursors.Arrow;
        _hideControlsTimer.Stop();
        if (_mp?.IsPlaying == true && !MusicModeOverlay.IsVisible && !WelcomeOverlay.IsVisible)
            _hideControlsTimer.Start();
    }

    private void TogglePlayPause()
    {
        if (_mp == null) return;
        if (string.IsNullOrEmpty(_currentFilePath)) { OpenFileBtn_Click(this, new RoutedEventArgs()); return; }
        if (_mp.IsPlaying)
        {
            _mp.Pause();
            ShowCenterOsd("⏸");
            ShowControlsTemporarily();
            BroadcastSyncIfActive("pause");
        }
        else
        {
            _mp.Play();
            ShowCenterOsd("▶");
            ShowControlsTemporarily();
            BroadcastSyncIfActive("play");
        }
    }

    private void SeekRelativeMs(long deltaMs)
    {
        if (_mp == null || _mp.Length <= 0) return;
        long next = Math.Clamp(_mp.Time + deltaMs, 0, _mp.Length - 200);
        _mp.Time = next;
        int sec = (int)Math.Round(deltaMs / 1000.0);
        ShowCenterOsd(deltaMs >= 0 ? "⏩" : "⏪", $"{(sec >= 0 ? "+" : "")}{sec}s");
        ShowOsd($"{(deltaMs >= 0 ? "⏩" : "⏪")} {FormatTime(next)}");
        BroadcastSyncIfActive("seek");
    }

    private void AdjustVolume(int delta)
    {
        if (_mp == null) return;
        int v = Math.Clamp((int)VolumeSlider.Value + delta, 0, 200);
        VolumeSlider.Value = v;
        ShowOsd(v == 0 ? "🔇 Sessiz" : (v > 100 ? $"🔊 Ses Boost: %{v}" : $"🔊 Ses: %{v}"));
    }

    private void SetSpeed(double newSpeed)
    {
        if (_mp == null) return;
        _playbackSpeed = Math.Round(Math.Clamp(newSpeed, 0.25, 4.0), 2);
        _mp.SetRate((float)_playbackSpeed);
        SpeedBtn.Content = $"{_playbackSpeed:0.##}x";
        ShowOsd($"⚡ Hız: {_playbackSpeed:0.##}x");
        BroadcastSyncIfActive("rate");
    }

    private void ToggleFullscreen(MonitorDescriptor? explicitMonitor = null)
    {
        if (!_isFullscreen || (explicitMonitor != null && explicitMonitor != _fullscreenTargetMonitor))
        {
            if (!_isFullscreen)
            {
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

            // Lock to exact physical pixel bounds (eliminates 1919x1079 1px DPI gap & #F0F0F0 Win32 erase edges)
            Win11Dwm.ApplyExactMonitorFullscreen(this, explicitMonitor);
            _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_isFullscreen) Win11Dwm.ApplyExactMonitorFullscreen(this, _fullscreenTargetMonitor);
                DrawChapterMarkers();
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
                Left = _preFsBounds.Left;
                Top = _preFsBounds.Top;
                Width = _preFsBounds.Width;
                Height = _preFsBounds.Height;
            }
            WindowState = _preFsState;
            ApplyWindowStateChrome();
            Win11Dwm.RefreshWindowFrame(this);
            _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                Win11Dwm.ForceBlackHwndTree(this);
                DrawChapterMarkers();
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
                    var screenPos = PointToScreen(e.GetPosition(this));
                    WindowState = WindowState.Normal;
                    Left = screenPos.X - Width / 2;
                    Top = Math.Max(0, screenPos.Y - 18);
                }
                DragMove();
            }
            catch { }
        }
    }

    private void VideoSurface_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (WelcomeOverlay.IsVisible || TopBar.IsMouseOver || BottomBar.IsMouseOver || PlaylistDrawer.IsMouseOver) return;
        e.Handled = true;

        var menu = new ContextMenu();
        void Add(string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }

        Add(_mp?.IsPlaying == true ? "⏸  Duraklat (Space)" : "▶  Oynat (Space)", TogglePlayPause);
        Add(_isFullscreen ? "⛶  Tam Ekrandan Çık (F)" : "⛶  Tam Ekran (F)", () => ToggleFullscreen());
        var monitors = Win11Dwm.EnumerateMonitors();
        if (monitors.Count > 0)
        {
            var monMenu = new MenuItem { Header = "🖥  Tam Ekran Monitörü" };
            foreach (var mon in monitors)
            {
                var m = mon;
                var mi = new MenuItem { Header = m.Label };
                mi.Click += (_, _) =>
                {
                    ToggleFullscreen(m);
                    ShowOsd($"🖥 Tam Ekran: {m.Label}");
                };
                monMenu.Items.Add(mi);
            }
            menu.Items.Add(monMenu);
        }
        Add(_isMiniPiP ? "📌  Mini Oynatıcıyı Kapat (P)" : "📌  Mini Oynatıcı (P)", () => PinBtn_Click(this, new RoutedEventArgs()));
        menu.Items.Add(new Separator());
        Add("🎧  Ses Kanalı Değiştir (B)", CycleAudioTrack);
        Add("💬  Altyazı Değiştir (V)", CycleSubtitleTrack);
        Add("🌐  Online Altyazı Ara (Ctrl+D)", OpenSubtitleSearch);
        Add("🔖  Sahne Yer İmi Ekle (Ctrl+B)", () => AddBookmarkBtn_Click(this, new RoutedEventArgs()));
        menu.Items.Add(new Separator());
        Add("🎛  Ses & Görüntü Stüdyosu (E)", () => StudioBtn_Click(this, new RoutedEventArgs()));
        Add("⌨  Kısayollar & Fare Ayarları (Ctrl+K)", () => ShortcutsBtn_Click(this, new RoutedEventArgs()));
        Add("📊  Medya İstatistikleri (Tab)", ToggleStatsHud);
        menu.Items.Add(new Separator());
        Add("📂  Dosya Aç (Ctrl+O)", () => OpenFileBtn_Click(this, new RoutedEventArgs()));
        Add("🌐  URL / Yayın Aç (Ctrl+U)", () => OpenUrlBtn_Click(this, new RoutedEventArgs()));
        if (_cachedChapters is { Length: > 1 })
        {
            menu.Items.Add(new Separator());
            Add("⏮  Önceki Sahne / Bölüm (Alt+←)", () => JumpChapter(-1));
            Add("⏭  Sonraki Sahne / Bölüm (Alt+→)", () => JumpChapter(+1));
        }
        menu.Items.Add(new Separator());
        Add("🔄  Güncellemeleri Kontrol Et (GitHub)", () => _ = CheckPlayerUpdatesAsync(manual: true));
        Add("⏹  Durdur & Ana Ekrana Dön", StopAndReturnHome);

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
            if (PlaylistBox.Items[0] is ListBoxItem li && li.Tag is string path)
            {
                OpenMediaFile(path);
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
        if (_videoZoom > 1.01) ApplyVideoZoom(_videoZoom);
    }

    private void UpdateResponsiveLayout()
    {
        bool compact = ActualWidth < 760;
        BottomBar.Margin = compact ? new Thickness(10, 0, 10, 10) : new Thickness(26, 0, 26, 18);
        BottomBar.Padding = compact ? new Thickness(12, 8, 12, 8) : new Thickness(18, 12, 18, 11);

        var secVis = compact ? Visibility.Collapsed : Visibility.Visible;
        SpeedBtn.Visibility = secVis;
        AbLoopBtn.Visibility = secVis;
        SnapBtn.Visibility = secVis;
        ShortcutsBtn.Visibility = secVis;
        UrlBtn.Visibility = secVis;
        WatchTogetherBtn.Visibility = secVis;
        SleepBtn.Visibility = secVis;
        BookmarkBtn.Visibility = secVis;
        VolPctText.Visibility = secVis;
        VolumeSlider.Width = compact ? 64 : 92;
    }

    private void TakeLosslessSnapshot()
    {
        if (_mp == null || string.IsNullOrEmpty(_currentFilePath)) return;
        try
        {
            var pics = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "AetherPlayer");
            Directory.CreateDirectory(pics);
            var safe = string.Concat(_currentDisplayTitle.Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)));
            if (safe.Length > 40) safe = safe[..40];
            var outFile = System.IO.Path.Combine(pics, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            bool ok = _mp.TakeSnapshot(0, outFile, 0, 0);
            ShowOsd(ok ? $"📸 Kare kaydedildi: {System.IO.Path.GetFileName(outFile)}" : "Kare yakalanamadı");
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
            ShowOsd($"💬 Altyazı Gecikmesi: {newDelayUs / 1000} ms");
        }
        catch { }
    }

    private void CycleAudioTrack()
    {
        if (_mp == null) return;
        var tracks = _mp.AudioTrackDescription;
        if (tracks == null || tracks.Length <= 1) { ShowOsd("🎧 Tek ses kanalı"); return; }
        int curIdx = Array.FindIndex(tracks, t => t.Id == _mp.AudioTrack);
        var next = tracks[(curIdx + 1) % tracks.Length];
        _mp.SetAudioTrack(next.Id);
        App.ResumeDb.SaveFolderTrackPref(_currentFilePath, next.Name, null);
        ShowOsd($"🎧 Ses Kanalı: {next.Name}");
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
        ShowOsd($"💬 Altyazı: {next.Name}");
    }

    private void LoadExternalSubtitleDialog()
    {
        if (_mp == null) return;
        var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Altyazı (*.ass;*.ssa;*.srt;*.vtt)|*.ass;*.ssa;*.srt;*.vtt" };
        if (ofd.ShowDialog(this) == true)
        {
            _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(ofd.FileName).AbsoluteUri, true);
            ShowOsd($"💬 Altyazı yüklendi: {System.IO.Path.GetFileName(ofd.FileName)}");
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
                ShowOsd($"💬 İkincil altyazı aktif: {_dualSub.LoadedFileName}");
            }
            return;
        }
        _dualSubEnabled = !_dualSubEnabled;
        if (!_dualSubEnabled) DualSubtitleBorder.Visibility = Visibility.Collapsed;
        ShowOsd(_dualSubEnabled ? "💬 İkincil Altyazı: AÇIK" : "💬 İkincil Altyazı: KAPALI");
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

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || PlaylistDrawer.IsMouseOver) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            _videoZoom = Math.Round(Math.Clamp(_videoZoom + (e.Delta > 0 ? 0.1 : -0.1), 1.0, 2.5), 2);
            ApplyVideoTransform();
            ShowOsd($"🔍 Yakınlaştırma: {_videoZoom:0.0}x");
            return;
        }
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
        if (WelcomeOverlay.IsVisible) return;
        if (TopBar.IsMouseOver || BottomBar.IsMouseOver || PlaylistDrawer.IsMouseOver || NextEpCard.IsMouseOver) return;

        OverlayRoot.Focus();
        if (e.ClickCount == 2)
        {
            _singleClickTimer.Stop();
            if (string.Equals(App.Settings.Data.DoubleClickAction, "play_pause", StringComparison.OrdinalIgnoreCase))
                TogglePlayPause();
            else
                ToggleFullscreen();
        }
        else if (e.ChangedButton == MouseButton.Left && e.ClickCount == 1)
        {
            _singleClickTimer.Stop();
            _singleClickTimer.Start();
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
            else if (PlaylistDrawer.IsVisible) PlaylistDrawer.Visibility = Visibility.Collapsed;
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

        if (!App.Settings.TryMatchAction(Keyboard.Modifiers, key, out var actionId)) return;

        int shortMs = Math.Max(1, App.Settings.Data.ShortSeekSeconds) * 1000;
        int longMs = Math.Max(5, App.Settings.Data.LongSeekSeconds) * 1000;

        switch (actionId)
        {
            case "play_pause": TogglePlayPause(); break;
            case "fullscreen": ToggleFullscreen(); break;
            case "pip_mini": PinBtn_Click(this, new RoutedEventArgs()); break;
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
                try { _mp?.NextFrame(); ShowCenterOsd("⏭", "+1 Kare"); } catch { }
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
            default: return;
        }
        e.Handled = true;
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

        var droppedMedia = new List<string>();
        foreach (var f in files)
        {
            if (EpisodeDetector.IsSubtitleFile(f) && _mp != null && !string.IsNullOrEmpty(_currentFilePath))
            {
                try
                {
                    _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(f).AbsoluteUri, true);
                    ShowOsd($"💬 Altyazı yüklendi: {System.IO.Path.GetFileName(f)}");
                }
                catch { }
            }
            else if (EpisodeDetector.IsMediaFile(f))
            {
                droppedMedia.Add(f);
            }
        }
        if (droppedMedia.Count > 0)
        {
            OpenMediaFile(droppedMedia[0]);
            if (droppedMedia.Count > 1)
            {
                for (int i = 1; i < droppedMedia.Count; i++)
                {
                    if (!_playlist.Contains(droppedMedia[i], StringComparer.OrdinalIgnoreCase))
                        _playlist.Add(droppedMedia[i]);
                }
                RefreshPlaylistUi();
                ShowOsd($"☰ {droppedMedia.Count} dosya listeye eklendi");
            }
        }
    }

    private void SeekSlider_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = true;
        SeekSlider.CaptureMouse();
        if (_mp != null && _mp.Length > 0 && SeekSlider.ActualWidth > 1)
        {
            double ratio = Math.Clamp(e.GetPosition(SeekSlider).X / SeekSlider.ActualWidth, 0, 1);
            SeekSlider.Value = ratio * 1000.0;
            _mp.Time = (long)(ratio * _mp.Length);
        }
    }

    private void SeekSlider_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (SeekSlider.IsMouseCaptured) SeekSlider.ReleaseMouseCapture();
        _isSeeking = false;
        if (_mp == null || _mp.Length <= 0) return;
        long target = (long)(SeekSlider.Value / 1000.0 * _mp.Length);
        _mp.Time = target;
    }

    private void SeekSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isSeeking = false;
    }

    private async void SeekSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (_mp == null || _mp.Length <= 0 || string.IsNullOrEmpty(_currentFilePath)) return;
        var pos = e.GetPosition(SeekSlider);
        double ratio = Math.Clamp(pos.X / Math.Max(1, SeekSlider.ActualWidth), 0, 1);
        double sec = (_mp.Length / 1000.0) * ratio;

        if (_isSeeking && e.LeftButton == MouseButtonState.Pressed)
        {
            SeekSlider.Value = ratio * 1000.0;
            TimeText.Text = $"{FormatTime((long)(sec * 1000))} / {FormatTime(_mp.Length)}";
            long nowTick = Environment.TickCount64;
            if (nowTick - _lastDragSeekTick >= 90)
            {
                _lastDragSeekTick = nowTick;
                _mp.Time = (long)(ratio * _mp.Length);
            }
        }

        HoverPreviewTime.Text = FormatTime((long)(sec * 1000));
        double overlayX = e.GetPosition(OverlayRoot).X;
        double leftX = Math.Clamp(overlayX - 102, 16, Math.Max(16, OverlayRoot.ActualWidth - 232));
        HoverPreviewBorder.Margin = new Thickness(leftX, 0, 0, 114);
        HoverPreviewBorder.Visibility = Visibility.Visible;

        if (_thumbService.IsAvailable && !EpisodeDetector.IsAudioFile(_currentFilePath))
        {
            var bmp = await _thumbService.GetFrameAsync(_currentFilePath, sec);
            if (bmp != null && HoverPreviewBorder.IsVisible)
            {
                HoverPreviewImg.Source = bmp;
                HoverPreviewImg.Visibility = Visibility.Visible;
            }
        }
        else
        {
            HoverPreviewImg.Visibility = Visibility.Collapsed;
        }
    }

    private void SeekSlider_MouseLeave(object sender, MouseEventArgs e)
    {
        HoverPreviewBorder.Visibility = Visibility.Collapsed;
        _thumbService.CancelPending();
    }

    private void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => TogglePlayPause();

    private void PrevBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = _playlist.FindIndex(f => string.Equals(f, _currentFilePath, StringComparison.OrdinalIgnoreCase));
        if (idx > 0) OpenMediaFile(_playlist[idx - 1]);
        else if (_repeatMode == 2 && _playlist.Count > 0) OpenMediaFile(_playlist[^1]);
    }

    private void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        var next = GetNextPlaylistTrack(allowWrap: _repeatMode == 2);
        if (!string.IsNullOrEmpty(next)) OpenMediaFile(next);
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        _mp.Mute = !_mp.Mute;
        MuteBtn.Content = _mp.Mute ? "🔇" : "🔊";
        ShowOsd(_mp.Mute ? "🔇 Sessiz" : $"🔊 Ses: %{_mp.Volume}");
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
        ShowOsd($"📑 {ch.Name ?? $"Bölüm {target + 1}"} ({FormatTime(ch.TimeOffset)})");
        BroadcastSyncIfActive("seek");
    }

    private void StopAndReturnHome()
    {
        SaveCurrentPosition();
        CancelNextEpCountdown();
        try { _mp?.Stop(); } catch { }
        _currentFilePath = "";
        _currentDisplayTitle = "";
        _cachedChapters = null;
        _activeSkipChapter = null;
        SkipChapterBtn.Visibility = Visibility.Collapsed;
        DualSubtitleBorder.Visibility = Visibility.Collapsed;
        MusicModeOverlay.Visibility = Visibility.Collapsed;
        MediaInfoBadge.Visibility = Visibility.Collapsed;
        ChapterMarkersCanvas.Children.Clear();
        SeekSlider.Value = 0;
        TimeText.Text = "00:00 / 00:00";
        Title = "Aether Player";
        TitleText.Text = "Aether Player";
        WelcomeOverlay.Visibility = Visibility.Visible;
        RefreshRecentList();
        ShowControlsTemporarily();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mp == null || VolPctText == null) return;
        int v = (int)Math.Round(e.NewValue);
        _mp.Volume = v;
        if (v > 0 && _mp.Mute) _mp.Mute = false;
        VolPctText.Text = $"%{v}";
        VolPctText.Foreground = v > 100
            ? new SolidColorBrush(Color.FromRgb(251, 146, 60))
            : new SolidColorBrush(Color.FromRgb(148, 163, 184));
        VolumeSlider.Foreground = v > 100
            ? new SolidColorBrush(Color.FromRgb(249, 115, 22))
            : new SolidColorBrush(Color.FromRgb(192, 132, 252));
        MuteBtn.Content = v == 0 ? "🔇" : "🔊";
        if (!_initializingVolume)
        {
            App.Settings.Data.LastVolume = v;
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
            ShowOsd($"🔁 A noktası: {FormatTime(_abStartMs)}");
        }
        else if (_abEndMs < 0)
        {
            _abEndMs = _mp.Time;
            if (_abEndMs <= _abStartMs) { _abStartMs = -1; _abEndMs = -1; DrawAbRangeOverlay(); return; }
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252));
            DrawAbRangeOverlay();
            ShowOsd($"🔁 A-B Döngü Aktif ({FormatTime(_abStartMs)} → {FormatTime(_abEndMs)})");
        }
        else
        {
            _abStartMs = -1;
            _abEndMs = -1;
            AbLoopBtn.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            DrawAbRangeOverlay();
            ShowOsd("🔁 A-B Döngü Kapatıldı");
        }
    }

    private void AudioTrackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null) return;
        var tracks = _mp.AudioTrackDescription;
        if (tracks == null || tracks.Length == 0) { ShowOsd("🎧 Ses kanalı bulunamadı"); return; }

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
                ShowOsd($"🎧 Ses Kanalı: {name}");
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
                    ShowOsd($"💬 Altyazı: {name}");
                };
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
        }

        var onlineSearch = new MenuItem { Header = "🌐 Online Altyazı Ara (OpenSubtitles)..." };
        onlineSearch.Click += (_, _) => OpenSubtitleSearch();
        menu.Items.Add(onlineSearch);

        var loadExt = new MenuItem { Header = "📂 Harici Altyazı Yükle (.srt / .ass / .vtt)..." };
        loadExt.Click += (_, _) => LoadExternalSubtitleDialog();
        menu.Items.Add(loadExt);

        var dualItem = new MenuItem
        {
            Header = _dualSub.HasSubtitles
                ? (_dualSubEnabled ? "✓  İkincil Altyazı (Üst) — Açık" : "     İkincil Altyazı (Üst) — Kapalı")
                : "➕ İkincil Altyazı Yükle (Çift Altyazı)..."
        };
        dualItem.Click += (_, _) => ToggleDualSubtitle();
        menu.Items.Add(dualItem);

        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void SnapBtn_Click(object sender, RoutedEventArgs e) => TakeLosslessSnapshot();

    private void StudioBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null || _equalizer == null) return;
        if (_studioWin != null && _studioWin.IsVisible) { _studioWin.Activate(); return; }
        _studioWin = new StudioWindow(
            this, _mp, _equalizer,
            onLoadDualSub: path =>
            {
                if (_dualSub.LoadFile(path))
                {
                    _dualSubEnabled = true;
                    ShowOsd($"💬 İkincil altyazı aktif: {_dualSub.LoadedFileName}");
                }
            },
            onClearDualSub: () =>
            {
                _dualSub.Clear();
                DualSubtitleBorder.Visibility = Visibility.Collapsed;
                ShowOsd("💬 İkincil altyazı kapatıldı");
            },
            onSubDelayDelta: AdjustSubtitleDelay,
            onRotateVideo: RotateVideo90,
            onExportClip: asGif => _ = ExportAbClipAsync(asGif),
            onOpenSubSearch: OpenSubtitleSearch,
            onZoomChange: z => { _videoZoom = z; ApplyVideoZoom(z); },
            currentZoom: _videoZoom,
            onAudioDelayDelta: AdjustAudioDelay,
            onSubtitleStyleChanged: ApplySubtitleStyle);
        _studioWin.Closed += (_, _) => _studioWin = null;
        _studioWin.Show();
    }

    private void ShortcutsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_shortcutsWin != null && _shortcutsWin.IsVisible) { _shortcutsWin.Activate(); return; }
        _shortcutsWin = new ShortcutsWindow(this, App.Settings);
        _shortcutsWin.Closed += (_, _) => _shortcutsWin = null;
        _shortcutsWin.Show();
    }

    private void PlaylistToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        PlaylistDrawer.Visibility = PlaylistDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        ShowControlsTemporarily();
    }

    private void PlaylistBox_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistBox.SelectedItem is ListBoxItem li && li.Tag is string path)
            OpenMediaFile(path);
    }

    private void OpenFileBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Medya Dosyası Aç",
            Filter = "Medya Dosyaları|*.mkv;*.mp4;*.webm;*.avi;*.mov;*.ts;*.m2ts;*.flv;*.mp3;*.flac;*.wav;*.ogg;*.opus;*.m4a|Tüm Dosyalar|*.*"
        };
        if (ofd.ShowDialog(this) == true)
            OpenMediaFile(ofd.FileName);
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_isMiniPiP)
        {
            _preMiniBounds = new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            Topmost = true;
            Width = 540;
            Height = 320;
            Left = SystemParameters.WorkArea.Right - Width - 18;
            Top = SystemParameters.WorkArea.Bottom - Height - 18;
            _isMiniPiP = true;
            ShowOsd("📌 Mini Oynatıcı (Üstte Tut): AÇIK");
        }
        else
        {
            Topmost = false;
            Left = _preMiniBounds.Left;
            Top = _preMiniBounds.Top;
            Width = _preMiniBounds.Width;
            Height = _preMiniBounds.Height;
            _isMiniPiP = false;
            ShowOsd("📌 Mini Oynatıcı: KAPALI");
        }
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

        double xA = Math.Clamp((double)_abStartMs / len, 0, 1) * w;
        if (_abEndMs > _abStartMs)
        {
            double xB = Math.Clamp((double)_abEndMs / len, 0, 1) * w;
            var band = new Rectangle
            {
                Width = Math.Max(4, xB - xA),
                Height = 6,
                RadiusX = 3,
                RadiusY = 3,
                Fill = new LinearGradientBrush(Color.FromArgb(200, 139, 92, 246), Color.FromArgb(220, 249, 115, 22), 0)
            };
            Canvas.SetLeft(band, xA);
            Canvas.SetTop(band, 2);
            AbRangeCanvas.Children.Add(band);

            var tickB = new Rectangle { Width = 3, Height = 10, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromRgb(249, 115, 22)) };
            Canvas.SetLeft(tickB, Math.Max(0, xB - 1.5));
            AbRangeCanvas.Children.Add(tickB);
        }

        var tickA = new Rectangle { Width = 3, Height = 10, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromRgb(192, 132, 252)) };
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
            if (manual) ShowOsd("🔄 GitHub güncellemeleri kontrol ediliyor...");
            var (avail, rel, _, msg) = await PlayerUpdateService.CheckForUpdateAsync(bypassETag: manual);
            if (!avail || rel == null)
            {
                if (manual) ShowOsd("✓ " + msg);
                return;
            }
            if (manual) ShowOsd($"⬇ {rel.VersionTag} arka planda indiriliyor...");
            var (ok, staged, err) = await PlayerUpdateService.StageUpdateAsync(rel, pct =>
            {
                if (pct % 25 == 0)
                    Dispatcher.BeginInvoke(() => { PlayerUpdateBtn.Content = $"⬇ %{pct}"; PlayerUpdateBtn.Visibility = Visibility.Visible; });
            });
            if (ok && staged != null)
            {
                _stagedPlayerUpdate = staged;
                PlayerUpdateBtn.Content = $"⬆ Güncelle ({staged.VersionTag})";
                PlayerUpdateBtn.Visibility = Visibility.Visible;
                ShowOsd($"✓ Aether Player {staged.VersionTag} hazır — üst çubuktan tek tıkla güncelleyin");
            }
            else if (manual)
            {
                ShowOsd($"⚠ Güncelleme hazırlanamadı: {err}");
            }
        }
        finally { _checkingPlayerUpdate = false; }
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
            ShowOsd("⚠ Güncelleme başlatılamadı");
    }
    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaxBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    private void NextEpCancel_Click(object sender, RoutedEventArgs e) => CancelNextEpCountdown();
    private void NextEpPlayNow_Click(object sender, RoutedEventArgs e)
    {
        var next = _pendingNextEpPath;
        CancelNextEpCountdown();
        if (!string.IsNullOrEmpty(next)) OpenMediaFile(next);
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _uiTimer.Stop();
        _hideControlsTimer.Stop();
        _osdTimer.Stop();
        _centerOsdTimer.Stop();
        _nextEpTimer.Stop();
        _singleClickTimer.Stop();
        SaveCurrentPosition();
        App.Settings.Save();
        _thumbService.ClearCache();
        try { _studioWin?.Close(); } catch { }
        try { _shortcutsWin?.Close(); } catch { }
        try { _subSearchWin?.Close(); } catch { }
        try { _watchWin?.Close(); } catch { }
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
        _mp.Time = _activeSkipChapter.EndMs;
        ShowOsd($"⏭ Atlandı: {_activeSkipChapter.Label}");
        SkipChapterBtn.Visibility = Visibility.Collapsed;
        BroadcastSyncIfActive("seek");
    }

    private void AdjustAudioDelay(int deltaMs)
    {
        if (_mp == null) return;
        try
        {
            long newDelayUs = _mp.AudioDelay + (deltaMs * 1000L);
            _mp.SetAudioDelay(newDelayUs);
            ShowOsd($"🎧 Ses Gecikmesi: {newDelayUs / 1000} ms");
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
        if (_videoRotationDeg != 0)
        {
            _currentMedia.AddOption(":video-filter=transform");
            _currentMedia.AddOption($":transform-type={_videoRotationDeg}");
        }
        _pendingStartMs = resumeAt;
        _mp.Play(_currentMedia);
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
            $"📊 STATS FOR NERDS (Tab)\n" +
            $"Dosya    : {_currentDisplayTitle}\n" +
            $"Biçim    : {ext}   |   Çözünürlük: {(w > 0 ? $"{w}×{h}" : "Ses")}\n" +
            $"FPS      : {(fps > 0 ? fps.ToString("0.##") : "-")}   |   Hız: {_playbackSpeed:0.##}x\n" +
            $"Motor    : Direct3D11 + D3D11VA (Donanım)\n" +
            $"Zoom/Açı : {_videoZoom:0.0}x  /  {_videoRotationDeg}°\n" +
            $"Zaman    : {FormatTime(cur)} / {FormatTime(len)}";
    }

    private void AddBookmarkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mp == null || string.IsNullOrEmpty(_currentFilePath)) return;
        long ms = Math.Max(0, _mp.Time);
        string label = $"Sahne {FormatTime(ms)}";
        App.ResumeDb.AddBookmark(_currentFilePath, ms, label);
        RefreshBookmarksUi();
        DrawChapterMarkers();
        ShowOsd($"🔖 Yer imi eklendi: {FormatTime(ms)}");
    }

    private void RefreshBookmarksUi()
    {
        BookmarksBox.Items.Clear();
        if (string.IsNullOrEmpty(_currentFilePath)) return;
        foreach (var bm in App.ResumeDb.GetBookmarks(_currentFilePath))
        {
            var item = new ListBoxItem
            {
                Tag = bm,
                Content = $"🔖 {FormatTime(bm.TimeMs)}  —  {bm.Label}",
                Padding = new Thickness(6, 4, 6, 4),
                ToolTip = "Gitmek için çift tıkla, silmek için sağ tıkla"
            };
            var cm = new ContextMenu();
            var del = new MenuItem { Header = "🗑 Yer İmini Sil" };
            var bmId = bm.Id;
            del.Click += (_, _) => { App.ResumeDb.DeleteBookmark(bmId); RefreshBookmarksUi(); DrawChapterMarkers(); };
            cm.Items.Add(del);
            item.ContextMenu = cm;
            BookmarksBox.Items.Add(item);
        }
    }

    private void BookmarksBox_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_mp == null) return;
        if (BookmarksBox.SelectedItem is ListBoxItem li && li.Tag is SceneBookmark bm)
        {
            _mp.Time = bm.TimeMs;
            ShowOsd($"🔖 Sahneye atlandı: {FormatTime(bm.TimeMs)}");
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
        ShowOsd(asGif ? "🎞 GIF oluşturuluyor..." : "✂ Kayıpsız MP4 klip kesiliyor...");
        var (ok, outPath, err) = await ClipExportService.ExportClipAsync(_thumbService.FfmpegPath, _currentFilePath, _abStartMs, _abEndMs, asGif);
        ShowOsd(ok ? $"✓ Kaydedildi: {System.IO.Path.GetFileName(outPath)}" : $"⚠ {err}");
    }

    private void OpenSubtitleSearch()
    {
        if (_subSearchWin != null && _subSearchWin.IsVisible) { _subSearchWin.Activate(); return; }
        _subSearchWin = new SubtitleSearchWindow(this, _currentDisplayTitle, path =>
        {
            if (_mp == null) return;
            try
            {
                _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true);
                ShowOsd($"💬 Altyazı eklendi: {System.IO.Path.GetFileName(path)}");
            }
            catch { }
        });
        _subSearchWin.Closed += (_, _) => _subSearchWin = null;
        _subSearchWin.Show();
    }

    private void WatchTogetherBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_watchWin != null && _watchWin.IsVisible) { _watchWin.Activate(); return; }
        _watchWin = new WatchTogetherWindow(this, _watchTogether);
        _watchWin.Closed += (_, _) => _watchWin = null;
        _watchWin.Show();
    }

    private void OpenUrlBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Title = "🌐 URL / Akış Aç — Aether Player",
            Owner = this,
            Width = 480,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(14, 14, 20)),
            Foreground = Brushes.White
        };
        dlg.Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(dlg);
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = "YouTube, Twitch, M3U8 veya doğrudan video URL'si yapıştır:", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 8) });
        var tb = new TextBox
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 12.5
        };
        if (Clipboard.ContainsText() && Clipboard.GetText().StartsWith("http", StringComparison.OrdinalIgnoreCase))
            tb.Text = Clipboard.GetText().Trim();
        sp.Children.Add(tb);
        var btn = new Button
        {
            Content = "▶ Oynat",
            Style = (Style)Application.Current.Resources["PillBtn"],
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(16, 6, 16, 6)
        };
        async Task SubmitUrlAsync()
        {
            var raw = tb.Text.Trim();
            dlg.Close();
            if (string.IsNullOrEmpty(raw) || _libVlc == null || _mp == null) return;
            ShowOsd("🌐 Yayın çözümleniyor...");
            var (ok, mediaUrl, title, err) = await StreamResolverService.ResolveAsync(raw);
            if (!ok) { ShowOsd("⚠ " + err); return; }
            WelcomeOverlay.Visibility = Visibility.Collapsed;
            MusicModeOverlay.Visibility = Visibility.Collapsed;
            _currentFilePath = "";
            _currentDisplayTitle = string.IsNullOrWhiteSpace(title) ? "Canlı Yayın" : title;
            Title = $"{_currentDisplayTitle} — Aether Player";
            TitleText.Text = _currentDisplayTitle;
            _currentMedia?.Dispose();
            _currentMedia = new Media(_libVlc, new Uri(mediaUrl));
            _mp.Play(_currentMedia);
            ShowOsd($"▶ Yayın açıldı: {_currentDisplayTitle}");
        }
        btn.Click += async (_, _) => await SubmitUrlAsync();
        tb.KeyDown += async (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ke.Handled = true; await SubmitUrlAsync(); }
            else if (ke.Key == Key.Escape) { ke.Handled = true; dlg.Close(); }
        };
        dlg.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        sp.Children.Add(btn);
        dlg.Content = sp;
        dlg.ShowDialog();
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
        AddOpt("🎬 Bu Bölüm Bitince Oynatıcıyı Kapat", () => { _sleepAtUtc = null; _sleepAfterEpisode = true; _sleepPcMode = false; SleepBadgeText.Text = "⏰ Bölüm sonu"; SleepBadge.Visibility = Visibility.Visible; ShowOsd("⏰ Bölüm bitince kapatılacak"); });
        AddOpt("⏱ 15 Dakika Sonra Kapat", () => SetSleepTimer(15, false));
        AddOpt("⏱ 30 Dakika Sonra Kapat", () => SetSleepTimer(30, false));
        AddOpt("⏱ 60 Dakika Sonra Kapat", () => SetSleepTimer(60, false));
        menu.Items.Add(new Separator());
        AddOpt("🌙 30 Dakika Sonra Bilgisayarı Uykuya Al", () => SetSleepTimer(30, true));
        _isMenuOpen = true;
        menu.Closed += (_, _) => { _isMenuOpen = false; ShowControlsTemporarily(); };
        menu.IsOpen = true;
    }

    private void SetSleepTimer(int minutes, bool sleepPc)
    {
        _sleepAfterEpisode = false;
        _sleepPcMode = sleepPc;
        _sleepAtUtc = DateTime.UtcNow.AddMinutes(minutes);
        ShowOsd(sleepPc ? $"🌙 {minutes} dk sonra PC uykuya alınacak" : $"⏰ {minutes} dk sonra oynatıcı kapanacak");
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
