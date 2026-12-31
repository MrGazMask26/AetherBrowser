using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AetherV2.Core;
using Microsoft.Win32;

namespace AetherV2.UI;

/// <summary>
/// Book Reader V2 — Next-gen Native .NET 9 / WPF GPU-Virtualized CBZ, ZIP, Image-Folder &amp; Novel Reader.
/// 1:1 feature parity with legacy cbz_reader.py plus:
/// - Instant index-only chapter open (&lt;10ms) &amp; VirtualizingStackPanel memory recycling
/// - On-demand async page decoding with bounded LRU cache
/// - Background Next-Chapter preloading (near-0ms chapter switching)
/// - 60/120Hz VSync inertial smooth wheel scrolling &amp; Auto-Scroll
/// - Webtoon (0px vertical strip), Single-Page, and Double-Page (Manga Spread) modes
/// - Focus/Zen Mode (Z / F11 / ESC) with floating HUD toast &amp; guaranteed top-of-chapter scroll reset
/// </summary>
public class BookReaderV2Window : Window
{
    private readonly BookReaderStoreData _store;

    // Top Toolbar
    private readonly Border _toolbarHost;
    private readonly ToggleButtonLike _libToggleBtn;
    private readonly Button _homeBtn;
    private readonly Button _resumeBtn;
    private readonly Button _prevChBtn;
    private readonly ComboBox _chapterCombo;
    private readonly Button _nextChBtn;
    private readonly Button _modeWebtoonBtn;
    private readonly Button _modeSingleBtn;
    private readonly Button _modeDoubleBtn;
    private readonly Button _rtlBtn;
    private readonly Button _coverOffsetBtn;
    private readonly Button _fitModeBtn;
    private readonly Button _gapBtn;
    private readonly Button _bookmarkBtn;
    private readonly Button _favBookBtn;
    private readonly Button _searchBookBtn;
    private readonly Button _tocTopBtn;
    private readonly Button _folioVerBtn;
    private readonly Button _folioUpdateBtn;
    private StagedUpdateInfo? _stagedFolioUpdate;
    private bool _checkingFolioUpdate;
    private readonly Button _autoScrollBtn;
    private readonly Slider _autoSpeedSlider;
    private readonly TextBlock _autoSpeedLbl;
    private readonly Slider _zoomSlider;
    private readonly TextBlock _zoomLbl;
    private readonly TextBlock _fontSizeLbl;
    private readonly Button _justifyBtn;
    private readonly Dictionary<string, Button> _themeSwatchBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _eyeCareBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _fontBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<double, Button> _lineHeightBtns = new();
    private readonly Dictionary<double, Button> _widthBtns = new();
    private readonly Button _highlightsBtn;

    // Left Library Panel
    private readonly ColumnDefinition _libCol;
    private readonly ColumnDefinition _splitterCol;
    private readonly Border _libraryPanel;
    private TextBlock? _libraryHeaderTb;
    private TextBlock? _librarySearchHintTb;
    private readonly GridSplitter _splitter;
    private readonly Border _searchWrap;
    private readonly TextBox _librarySearchBox;
    private readonly TreeView _libraryTree;
    private TextBlock? _welcomeTitleTb;
    private TextBlock? _welcomeSubTb;
    private TextBlock? _welcomeStatsTb;
    private TextBlock? _welcomeSectionTb;
    private Border? _welcomeDivider;
    private readonly List<Button> _chromeIconBtns = [];

    // Thumbnail Scrubber + 2.2x Panel Lens Zoom + Reading Stats Timer
    private readonly Border _thumbScrubPopup;
    private readonly Image _thumbScrubImg;
    private readonly TextBlock _thumbScrubLbl;
    private CancellationTokenSource? _thumbScrubCts;
    private int _lastScrubPage = -1;

    private readonly Border _lensBorder;
    private readonly VisualBrush _lensBrush;
    private bool _lensActive;
    private bool _lensPinned;

    private readonly DispatcherTimer _readingStatsTimer;
    private string _lastStatsSessionPath = "";
    private int _lastStatsPage = -1;

    // Main Reader Viewport
    private readonly Grid _viewportHost;
    private readonly ItemsControl _webtoonList;
    private readonly ScrollViewer _singleAndNovelScroll;
    private readonly StackPanel _singleAndNovelPanel;
    private readonly Grid _welcomeDropZone;
    private readonly Border _eyeCareOverlay;
    private readonly Border _brightnessOverlay;
    private readonly Border _inlineSearchBar;
    private readonly TextBox _inlineSearchBox;
    private readonly TextBlock _inlineSearchCountTb;
    private readonly Slider _brightnessSlider;
    private readonly TextBlock _brightnessLbl;
    private readonly Dictionary<string, Button> _shelfFilterBtns = new(StringComparer.OrdinalIgnoreCase);
    private TextBox? _shelfSearchBox;
    private DispatcherTimer? _shelfSearchDebounceTimer;
    private CancellationTokenSource? _shelfCoverCts;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, BitmapImage> _shelfCoverCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _countedStatsPages = [];
    private double _savedLibWidth = 264;
    private string _activeShelfFilter = "all"; // all | fav | reading | done
    private readonly Border _zenToast;
    private readonly TextBlock _zenToastText;
    private readonly DispatcherTimer _zenToastTimer;
    private readonly Grid _aaBackdrop;
    private readonly Border _aaPopover;
    private readonly WrapPanel _coverShelfPanel;
    private readonly Button _autoCropBtn;
    private readonly Button _tocBtn;
    private readonly Button _ttsBtn;
    private Process? _ttsProcess;
    private string? _ttsTempFile;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    // Bottom Status Bar
    private readonly Border _bottomBar;
    private readonly TextBlock _statusLbl;
    private readonly TextBlock _preloadLbl;
    private readonly ProgressBar _progressBar;
    private readonly Button _prevPageBtn;
    private readonly Button _nextPageBtn;

    // Engine State
    private readonly ObservableCollection<BookPageViewModel> _webtoonPages = [];
    private BookChapterSession? _session;
    private BookChapterSession? _preloadedNext;
    private string? _preloadedNextPath;
    private List<string> _siblings = [];
    private int _siblingIndex = -1;
    private BookReadingMode _mode = BookReadingMode.Webtoon;
    private readonly Dictionary<string, Button> _accentSwatchBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<double, Button> _paraSpacingBtns = [];
    private readonly Dictionary<double, Button> _pagePadBtns = [];
    private readonly Dictionary<string, Button> _aaTabBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StackPanel> _aaTabPanels = new(StringComparer.OrdinalIgnoreCase);
    private string _activeAaTab = "appearance";
    private Button? _indentBtn;
    private Button? _fontWeightBtn;
    private Button? _readingRulerBtn;
    private Button? _bionicBtn;
    private Button? _imageBorderBtn;
    private Button? _showStatsBtn;
    private Border? _readingRulerBar;
    private Border? _typoPreviewCard;
    private TextBlock? _typoPreviewText;
    private TextBlock? _typoPreviewNote;
    private WrapPanel? _shelfFilterPillsPanel;
    private TextBlock? _accentHeaderTb;
    private Button? _welcomeOpenFileBtn;
    private string _accentHex = "#C86D44";
    private bool _mangaRtl;
    private bool _coverOffset;
    private string _eyeCareFilter = "none";
    private string _novelTheme = "espresso";
    private string _imageFitMode = "width";
    private int _webtoonPageGap;
    private readonly List<TextBlock> _novelParagraphBlocks = [];
    private string _lastNovelSearch = "";
    private int _lastNovelSearchIndex = -1;
    private int _bottomPullCount;
    private DateTime _lastBottomPullUtc = DateTime.MinValue;
    private int _currentPageIndex;
    private double _zoomScale = 1.0;
    private bool _focusMode;
    private WindowState _preFocusWindowState = WindowState.Normal;
    private bool _preFocusLibVisible = true;
    private bool _suppressChapterCombo;
    private bool _suppressProgressSave;
    private bool _suppressZoomEvent;
    private double _pagedAutoScrollAccumSec;

    // Async & Timers
    private CancellationTokenSource? _chapterCts;
    private CancellationTokenSource? _preloadCts;
    private readonly DispatcherTimer _progressSaveTimer;
    private readonly DispatcherTimer _decodeDebounceTimer;
    private readonly DispatcherTimer _resizeReflowTimer;
    private readonly DispatcherTimer _zoomApplyTimer;

    // 60/120Hz Smooth Inertial Scroll & Auto-Scroll
    private ScrollViewer? _webtoonScrollViewer;
    private double _smoothScrollVelocity;
    private bool _autoScrolling;
    private double _autoScrollSpeed = 3.0; // 1..10
    private long _lastRenderTick;
    private bool _renderHooked;

    // Reusable helper button wrapper for toggle visual state
    private sealed class ToggleButtonLike
    {
        public Button Button { get; }
        public bool IsChecked { get; set; }
        public ToggleButtonLike(Button btn, bool initial) { Button = btn; IsChecked = initial; }
    }

    public BookReaderV2Window(string? initialPath = null)
    {
        var ctorSw = Stopwatch.StartNew();
        FolioLogger.StartSession(initialPath);
        try
        {
            _store = BookReaderEngine.LoadStore();
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Aether Folio", MessageBoxButton.OK, MessageBoxImage.Error);
            if (App.OpenWindows.Count == 0) Application.Current?.Shutdown();
            throw;
        }
        if (Enum.TryParse<BookReadingMode>(_store.PreferredMode, out var savedMode)) _mode = savedMode;
        _mangaRtl = _store.MangaRtl;
        _coverOffset = _store.CoverPageOffset;
        _eyeCareFilter = string.IsNullOrWhiteSpace(_store.EyeCareFilter) ? "none" : _store.EyeCareFilter;
        _novelTheme = NormalizeThemeKey(_store.NovelTheme);
        _imageFitMode = string.IsNullOrWhiteSpace(_store.ImageFitMode) ? "width" : _store.ImageFitMode;
        _webtoonPageGap = _store.WebtoonPageGap > 0 ? 10 : 0;
        if (_store.NovelFontSize < 12 || _store.NovelFontSize > 30) _store.NovelFontSize = 17.5;
        if (_store.NovelLineHeight < 1.3 || _store.NovelLineHeight > 2.2) _store.NovelLineHeight = 1.72;
        if (_store.NovelMaxWidth < 480 || _store.NovelMaxWidth > 1080) _store.NovelMaxWidth = 740;
        _zoomScale = Math.Clamp(_store.PreferredZoom <= 0 ? 1.0 : _store.PreferredZoom, 0.4, 2.0);
        _autoScrollSpeed = Math.Clamp(_store.AutoScrollSpeed <= 0 ? 3.0 : _store.AutoScrollSpeed, 0.5, 10.0);

        Title = "Aether Folio";
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "folio_icon.ico");
            if (File.Exists(icoPath))
                Icon = BitmapFrame.Create(new Uri(icoPath));
            else
            {
                var pngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "folio_icon.png");
                if (File.Exists(pngPath))
                    Icon = BitmapFrame.Create(new Uri(pngPath));
            }
        }
        catch { }
        Width = 1280;
        Height = 860;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = MakeBrush("#171514");
        Foreground = MakeBrush("#E3DDD3");
        AllowDrop = true;
        ApplyEditorialWindowResources();
        Loaded += (_, _) =>
        {
            ApplyDwmDarkTitlebar();
            var folioIco = Path.Combine(AppContext.BaseDirectory, "Assets", "folio_icon.ico");
            Win11Dwm.ApplyWindowIconFromIco(this, folioIco);
            Win11Dwm.ApplyTaskbarPinProperties(this, Win11Dwm.FolioAppId, Environment.ProcessPath, "Aether Folio", "--reader", File.Exists(folioIco) ? folioIco : null);
            FolioLogger.Info("Startup", $"BookReaderV2Window Loaded ({ctorSw.ElapsedMilliseconds}ms since ctor)");
        };

        _progressSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _progressSaveTimer.Tick += (_, _) => { _progressSaveTimer.Stop(); SaveCurrentProgress(); };

        _decodeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        _decodeDebounceTimer.Tick += (_, _) => { _decodeDebounceTimer.Stop(); _ = PumpVisiblePagesAsync(); };

        _resizeReflowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _resizeReflowTimer.Tick += (_, _) => { _resizeReflowTimer.Stop(); ReflowCurrentViewport(); };

        _zoomApplyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
        _zoomApplyTimer.Tick += (_, _) =>
        {
            _zoomApplyTimer.Stop();
            ApplyZoomCommit();
        };

        _zenToastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2100) };
        _zenToastTimer.Tick += (_, _) => { _zenToastTimer.Stop(); HideZenToast(); };

        _readingStatsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _readingStatsTimer.Tick += (_, _) =>
        {
            if (_session == null || !IsActive) return;
            EnsureStatsDateFresh();
            _store.ReadingSecondsToday += 30;
            _store.TotalReadingSeconds += 30;
            BookReaderEngine.SaveStore(_store);
        };
        _readingStatsTimer.Start();

        var root = new DockPanel();

        // ═══════════════════════════════════════════════════════════
        // EDITORIAL MINIMALIST TOP BAR (Zero Emoji Clutter • Never Overflows)
        // ═══════════════════════════════════════════════════════════
        var bar = new DockPanel { LastChildFill = false };
        _toolbarHost = new Border
        {
            Background = MakeBrush("#1E1B19"),
            BorderBrush = MakeBrush("#2E2A27"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 7, 12, 7),
            Child = bar
        };
        DockPanel.SetDock(_toolbarHost, Dock.Top);

        var libBtn = MakeIconBtn("\uE700", "Kütüphane kenar çubuğunu göster/gizle (B)");
        libBtn.Margin = new Thickness(0, 0, 4, 0);
        _libToggleBtn = new ToggleButtonLike(libBtn, true);
        libBtn.Click += (_, _) => ToggleLibrarySidebar();
        bar.Children.Add(libBtn);

        _homeBtn = MakeIconBtn("\uE80F", "Kütüphane vitrinine (Ana Ekran) dön");
        _homeBtn.Margin = new Thickness(0, 0, 6, 0);
        _homeBtn.Click += (_, _) => ReturnToLibraryHome();
        bar.Children.Add(_homeBtn);

        var openFileBtn = MakeEditorialBtn("Dosya", "EPUB, PDF, CBZ, ZIP veya TXT dosyası aç (Ctrl+O)");
        openFileBtn.Margin = new Thickness(0, 0, 5, 0);
        openFileBtn.Click += (_, _) => PickAndOpenFile();
        bar.Children.Add(openFileBtn);

        var openFolderBtn = MakeEditorialBtn("Klasör", "Seri veya kütüphane klasörü aç (Ctrl+Shift+O)");
        openFolderBtn.Margin = new Thickness(0, 0, 8, 0);
        openFolderBtn.Click += (_, _) => PickAndOpenFolder();
        bar.Children.Add(openFolderBtn);

        _resumeBtn = MakeEditorialBtn("Devam Et", "Kaldığın yerden devam et");
        _resumeBtn.Background = MakeBrush("#2D211B");
        _resumeBtn.SetResourceReference(Control.BorderBrushProperty, "FolioAccent");
        _resumeBtn.Foreground = MakeBrush("#F3D5C5");
        _resumeBtn.Margin = new Thickness(0, 0, 10, 0);
        _resumeBtn.Visibility = Visibility.Collapsed;
        _resumeBtn.Click += (_, _) => ResumeLastReading();
        bar.Children.Add(_resumeBtn);

        _prevChBtn = MakeIconBtn("\uE76B", "Önceki bölüm (Ctrl+← / [ / P)");
        _prevChBtn.Margin = new Thickness(0, 0, 4, 0);
        _prevChBtn.IsEnabled = false;
        _prevChBtn.Visibility = Visibility.Collapsed;
        _prevChBtn.Click += (_, _) => OpenSibling(-1);
        bar.Children.Add(_prevChBtn);

        _chapterCombo = new ComboBox
        {
            Width = 230,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Visibility = Visibility.Collapsed,
            ToolTip = "Bölüm seç (tıklandığında her zaman sayfa başından açılır)"
        };
        _chapterCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressChapterCombo) return;
            int idx = _chapterCombo.SelectedIndex;
            if (idx >= 0 && idx < _siblings.Count && idx != _siblingIndex)
                _ = OpenResolvedChapterAsync(_siblings[idx], explicitSiblings: _siblings, startFromTop: true);
        };
        bar.Children.Add(_chapterCombo);

        _nextChBtn = MakeIconBtn("\uE76C", "Sonraki bölüm (Ctrl+→ / ] / N)");
        _nextChBtn.Margin = new Thickness(0, 0, 8, 0);
        _nextChBtn.IsEnabled = false;
        _nextChBtn.Visibility = Visibility.Collapsed;
        _nextChBtn.Click += (_, _) => OpenSibling(+1);
        bar.Children.Add(_nextChBtn);

        // Right-aligned minimal editorial controls (Aa Reading Studio, Version/Patch Log, Update, Bookmarks, Focus, Help)
        var helpBtn = MakeIconBtn("\uE897", "Kontrol tuşları ve kısayollar rehberi (F1 / H / ?)");
        helpBtn.Margin = new Thickness(4, 0, 0, 0);
        helpBtn.Click += (_, _) => ShowShortcutsDialog();
        DockPanel.SetDock(helpBtn, Dock.Right);
        bar.Children.Add(helpBtn);

        _folioVerBtn = MakeEditorialBtn("v" + GitHubUpdateService.GetInstalledAppVersion(), "Aether Folio Sürüm & Yama Notları / Güncelleme Merkezi");
        _folioVerBtn.FontFamily = new FontFamily("Consolas, Segoe UI");
        _folioVerBtn.FontSize = 11;
        _folioVerBtn.Padding = new Thickness(8, 3, 8, 3);
        _folioVerBtn.Margin = new Thickness(4, 0, 0, 0);
        _folioVerBtn.Foreground = MakeBrush("#B4ABA0");
        _folioVerBtn.Click += (_, _) => OpenFolioChangelogWindow();
        DockPanel.SetDock(_folioVerBtn, Dock.Right);
        bar.Children.Add(_folioVerBtn);

        _folioUpdateBtn = MakeEditorialBtn("↑ Güncelle", "Yeni Aether Folio sürümü hazır — tıklayıp Setup açmadan güncelleyin");
        _folioUpdateBtn.Background = MakeBrush("#1D332B");
        _folioUpdateBtn.BorderBrush = MakeBrush("#34D399");
        _folioUpdateBtn.Foreground = MakeBrush("#D1FAE5");
        _folioUpdateBtn.FontSize = 11;
        _folioUpdateBtn.Padding = new Thickness(9, 3, 9, 3);
        _folioUpdateBtn.Margin = new Thickness(4, 0, 0, 0);
        _folioUpdateBtn.Visibility = Visibility.Collapsed;
        _folioUpdateBtn.Click += (_, _) => ApplyFolioUpdateNow();
        DockPanel.SetDock(_folioUpdateBtn, Dock.Right);
        bar.Children.Add(_folioUpdateBtn);

        var focusBtn = MakeIconBtn("\uE740", "Çerçevesiz odak okuma modu (Z / F11 / ESC)");
        focusBtn.Margin = new Thickness(4, 0, 0, 0);
        focusBtn.Click += (_, _) => ToggleFocusMode();
        DockPanel.SetDock(focusBtn, Dock.Right);
        bar.Children.Add(focusBtn);

        _bookmarkBtn = MakeIconBtn("\uE728", "Yer İmleri (Sol tık: listeyi aç • Ctrl+D: ekle/kaldır)");
        _bookmarkBtn.Margin = new Thickness(4, 0, 0, 0);
        _bookmarkBtn.Click += (_, _) => OpenBookmarksMenu();
        DockPanel.SetDock(_bookmarkBtn, Dock.Right);
        bar.Children.Add(_bookmarkBtn);

        _favBookBtn = MakeIconBtn("\uE734", "Bu kitabı Favorilere ekle / çıkar");
        _favBookBtn.Margin = new Thickness(4, 0, 0, 0);
        _favBookBtn.Visibility = Visibility.Collapsed;
        _favBookBtn.Click += (_, _) => ToggleCurrentBookFavorite();
        DockPanel.SetDock(_favBookBtn, Dock.Right);
        bar.Children.Add(_favBookBtn);

        _searchBookBtn = MakeIconBtn("\uE721", "Kitap içinde anlık ara (Ctrl+F)");
        _searchBookBtn.Margin = new Thickness(4, 0, 0, 0);
        _searchBookBtn.Visibility = Visibility.Collapsed;
        _searchBookBtn.Click += (_, _) => ToggleInlineSearchBar(open: true);
        DockPanel.SetDock(_searchBookBtn, Dock.Right);
        bar.Children.Add(_searchBookBtn);

        _tocTopBtn = MakeIconBtn("\uE8FD", "İçindekiler / EPUB Bölümleri (TOC)");
        _tocTopBtn.Margin = new Thickness(4, 0, 0, 0);
        _tocTopBtn.Visibility = Visibility.Collapsed;
        _tocTopBtn.Click += (_, _) => OpenEpubTocMenu(_tocTopBtn);
        DockPanel.SetDock(_tocTopBtn, Dock.Right);
        bar.Children.Add(_tocTopBtn);

        var aaBtn = MakeEditorialBtn("Aa", "Okuma & Tipografi Stüdyosu (Tema, Yazı Tipi, Mod, Kırpma, Parlaklık, Oto-Kaydır, Sesli Oku)");
        aaBtn.FontFamily = new FontFamily("Georgia, Cambria");
        aaBtn.FontWeight = FontWeights.SemiBold;
        aaBtn.FontSize = 13.5;
        aaBtn.Padding = new Thickness(12, 4, 12, 4);
        aaBtn.Margin = new Thickness(4, 0, 0, 0);
        aaBtn.Click += (_, _) => ToggleAaPopover();
        DockPanel.SetDock(aaBtn, Dock.Right);
        bar.Children.Add(aaBtn);

        // Controls hosted inside the Aa Reading Studio Popover (all cleanly synced & styled)
        _modeWebtoonBtn = MakeEditorialBtn("Webtoon", "Dikey kesintisiz akış (M)");
        _modeWebtoonBtn.Click += (_, _) => SwitchReadingMode(BookReadingMode.Webtoon);

        _modeSingleBtn = MakeEditorialBtn("Tek Sayfa", "Sayfa sayfa görünüm (M)");
        _modeSingleBtn.Click += (_, _) => SwitchReadingMode(BookReadingMode.SinglePage);

        _modeDoubleBtn = MakeEditorialBtn("Çift Sayfa", "Manga iki sayfa yan yana (M)");
        _modeDoubleBtn.Click += (_, _) => SwitchReadingMode(BookReadingMode.DoublePage);

        _rtlBtn = MakeEditorialBtn("Yön: RTL", "Çift Sayfada Manga Sağdan-Sola (RTL) okuma yönü (R)");
        _rtlBtn.Click += (_, _) => ToggleMangaRtl();

        _coverOffsetBtn = MakeEditorialBtn("Kapak: Tek", "1. sayfayı (kapak) tek göster");
        _coverOffsetBtn.Click += (_, _) => ToggleCoverOffset();

        _autoCropBtn = MakeEditorialBtn("Kenar Kırpma", "Manga ve PDF sayfalarındaki boş beyaz kenarları otomatik kırp");
        _autoCropBtn.Click += (_, _) => ToggleAutoCropMargins();

        _fitModeBtn = MakeEditorialBtn("Sığdır: Genişlik", "Görsel sığdırma modu: Genişliğe Sığdır / Ekrana Sığdır / Orijinal");
        _fitModeBtn.Click += (_, _) => CycleImageFitMode();

        _gapBtn = MakeEditorialBtn("Boşluk: 0px", "Webtoon modunda sayfalar arası boşluk (0px kesintisiz / 10px ayrık)");
        _gapBtn.Click += (_, _) => ToggleWebtoonPageGap();

        _autoScrollBtn = MakeEditorialBtn("Oto-Kaydır (A)", "Otomatik akıcı kaydırmayı başlat/durdur (A)");
        _autoScrollBtn.Click += (_, _) => ToggleAutoScroll();

        _autoSpeedSlider = new Slider
        {
            Minimum = 0.5,
            Maximum = 10.0,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            Value = Math.Clamp(_autoScrollSpeed, 0.5, 10.0),
            Width = 140,
            VerticalAlignment = VerticalAlignment.Center
        };
        _autoSpeedLbl = new TextBlock
        {
            Text = $"{_autoScrollSpeed:0.0}x",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#B4ABA0"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Width = 38,
            TextAlignment = TextAlignment.Right
        };
        _autoSpeedSlider.ValueChanged += (_, args) => SetAutoScrollSpeed(args.NewValue, showToast: _focusMode);

        _fontSizeLbl = new TextBlock
        {
            Text = $"{(int)Math.Round(_store.NovelFontSize)}px",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#E3DDD3"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Width = 40,
            TextAlignment = TextAlignment.Center
        };

        _justifyBtn = MakeEditorialBtn("İki Yana Hizala", "Paragraf hizalaması (Sola / İki Yana)");
        _justifyBtn.Click += (_, _) =>
        {
            _store.NovelJustify = !_store.NovelJustify;
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ReRenderNovelPreservingScroll();
        };

        _tocBtn = MakeEditorialBtn("İçindekiler", "EPUB bölüm listesi (TOC)");
        _tocBtn.Click += (_, _) => OpenEpubTocMenu(_tocBtn);

        _highlightsBtn = MakeEditorialBtn("Vurgular & Notlar", "Kaydedilen metin vurguları, notlar ve Markdown dışa aktarma");
        _highlightsBtn.Click += (_, _) => OpenHighlightsMenu();

        _brightnessLbl = new TextBlock
        {
            Text = $"%{(int)Math.Round(_store.PageBrightness * 100)}",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#D6CFC6"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Width = 44,
            TextAlignment = TextAlignment.Right
        };
        _brightnessSlider = new Slider
        {
            Minimum = 0.45,
            Maximum = 1.0,
            IsMoveToPointEnabled = true,
            Value = Math.Clamp(_store.PageBrightness, 0.45, 1.0),
            Width = 140,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Gece okuma parlaklık karartıcısı (%45 – %100)"
        };
        _brightnessSlider.ValueChanged += (_, args) =>
        {
            _store.PageBrightness = Math.Clamp(args.NewValue, 0.45, 1.0);
            _brightnessLbl.Text = $"%{(int)Math.Round(_store.PageBrightness * 100)}";
            ApplyBrightnessOverlay();
            _progressSaveTimer.Stop();
            _progressSaveTimer.Start();
        };

        _ttsBtn = MakeEditorialBtn("Sesli Oku", "Metni Windows ses motoruyla sesli oku / durdur");
        _ttsBtn.Click += (_, _) => ToggleReadAloudTts();

        _zoomLbl = new TextBlock
        {
            Text = $"%{(int)Math.Round(_zoomScale * 100)}",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#D6CFC6"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Width = 44,
            TextAlignment = TextAlignment.Right,
            Cursor = Cursors.Hand,
            ToolTip = "%100'e sıfırlamak için tıklayın"
        };
        _zoomLbl.MouseLeftButtonUp += (_, _) => SetZoomImmediate(1.0);

        _zoomSlider = new Slider
        {
            Minimum = 0.4,
            Maximum = 2.0,
            IsMoveToPointEnabled = true,
            Value = _zoomScale,
            Width = 140,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Yakınlaştırma (%40 – %200, Ctrl+Tekerlek)"
        };
        _zoomSlider.ValueChanged += (_, args) =>
        {
            if (_suppressZoomEvent) return;
            OnZoomSliderChanged(args.NewValue);
        };

        root.Children.Add(_toolbarHost);

        // ═══════════════════════════════════════════════════════════
        // EDITORIAL BOTTOM STATUS BAR (Minimal 1px Hairline + Monospace Tracker)
        // ═══════════════════════════════════════════════════════════
        var bottomDock = new DockPanel { LastChildFill = false };
        _bottomBar = new Border
        {
            Background = MakeBrush("#1C1917"),
            BorderBrush = MakeBrush("#2E2A27"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 6, 14, 6),
            Child = bottomDock
        };
        DockPanel.SetDock(_bottomBar, Dock.Bottom);

        _statusLbl = new TextBlock
        {
            Text = "Aether Folio hazır — Bir kitap veya seri seçin.",
            Foreground = MakeBrush("#B4ABA0"),
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Sayfaya atlamak için tıkla (Kısayol: G)"
        };
        _statusLbl.MouseLeftButtonUp += (_, _) => ShowGoToPageDialog();
        bottomDock.Children.Add(_statusLbl);

        _nextPageBtn = MakeEditorialBtn("Sonraki ›", "Sonraki sayfa (→ / Space)");
        _nextPageBtn.Margin = new Thickness(4, 0, 0, 0);
        _nextPageBtn.Visibility = Visibility.Collapsed;
        _nextPageBtn.Click += (_, _) => StepPage(+1);
        DockPanel.SetDock(_nextPageBtn, Dock.Right);
        bottomDock.Children.Add(_nextPageBtn);

        _prevPageBtn = MakeEditorialBtn("‹ Önceki", "Önceki sayfa (← / PageUp)");
        _prevPageBtn.Margin = new Thickness(8, 0, 0, 0);
        _prevPageBtn.Visibility = Visibility.Collapsed;
        _prevPageBtn.Click += (_, _) => StepPage(-1);
        DockPanel.SetDock(_prevPageBtn, Dock.Right);
        bottomDock.Children.Add(_prevPageBtn);

        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Width = 156,
            Height = 6,
            Margin = new Thickness(10, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = MakeBrush("#2E2A27"),
            Foreground = MakeBrush("#C86D44"),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "İlerleme çubuğuna tıklayarak konuma atlayın"
        };
        _progressBar.MouseLeftButtonUp += (_, me) =>
        {
            if (_session == null || _progressBar.ActualWidth <= 1) return;
            double ratio = Math.Clamp(me.GetPosition(_progressBar).X / _progressBar.ActualWidth, 0, 1);
            if (_session.IsNovel)
                JumpToPageOrRatio(0, ratio);
            else if (_session.PageEntries.Count > 0)
            {
                int page = (int)Math.Round(ratio * (_session.PageEntries.Count - 1));
                JumpToPageOrRatio(page, _mode == BookReadingMode.Webtoon ? ratio : null);
            }
        };
        _progressBar.MouseMove += OnProgressBarScrubMove;
        _progressBar.MouseLeave += (_, _) => HideThumbScrubPopup();
        DockPanel.SetDock(_progressBar, Dock.Right);
        bottomDock.Children.Add(_progressBar);

        _preloadLbl = new TextBlock
        {
            Text = "",
            Foreground = MakeBrush("#9AA88A"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 4, 0)
        };
        DockPanel.SetDock(_preloadLbl, Dock.Right);
        bottomDock.Children.Add(_preloadLbl);

        root.Children.Add(_bottomBar);

        // ═══════════════════════════════════════════════════════════
        // CENTER SPLIT: LIBRARY SIDEBAR + GPU VIRTUALIZED VIEWPORT
        // ═══════════════════════════════════════════════════════════
        var mainGrid = new Grid();
        _libCol = new ColumnDefinition { Width = new GridLength(264), MinWidth = 0 };
        _splitterCol = new ColumnDefinition { Width = new GridLength(1) };
        mainGrid.ColumnDefinitions.Add(_libCol);
        mainGrid.ColumnDefinitions.Add(_splitterCol);
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Library Sidebar (Theme-Aware, Zero Emoji)
        var libDock = new DockPanel();
        var libHdr = new DockPanel { Margin = new Thickness(12, 12, 10, 8), LastChildFill = false };
        _libraryHeaderTb = new TextBlock
        {
            Text = "KÜTÜPHANE",
            FontWeight = FontWeights.SemiBold,
            FontSize = 11,
            Foreground = MakeBrush("#9C9388"),
            VerticalAlignment = VerticalAlignment.Center
        };
        libHdr.Children.Add(_libraryHeaderTb);
        var refreshBtn = MakeIconBtn("\uE72C", "Kütüphaneyi yenile (F5)");
        refreshBtn.Width = 26; refreshBtn.Height = 26;
        refreshBtn.Click += (_, _) => RefreshLibrary();
        DockPanel.SetDock(refreshBtn, Dock.Right);
        libHdr.Children.Add(refreshBtn);

        var addRootBtn = MakeIconBtn("\uE710", "Kütüphaneye klasör ekle");
        addRootBtn.Width = 26; addRootBtn.Height = 26;
        addRootBtn.Margin = new Thickness(0, 0, 2, 0);
        addRootBtn.Click += (_, _) => PickAndAddLibraryRoot();
        DockPanel.SetDock(addRootBtn, Dock.Right);
        libHdr.Children.Add(addRootBtn);
        DockPanel.SetDock(libHdr, Dock.Top);
        libDock.Children.Add(libHdr);

        _searchWrap = new Border
        {
            Margin = new Thickness(10, 0, 10, 10),
            Background = MakeBrush("#161412"),
            BorderBrush = MakeBrush("#312C28"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5)
        };
        var searchGrid = new Grid();
        _librarySearchHintTb = new TextBlock
        {
            Text = "Seri veya bölüm ara...",
            Foreground = MakeBrush("#6F675E"),
            FontSize = 11.5,
            Margin = new Thickness(10, 6, 0, 0),
            IsHitTestVisible = false
        };
        var searchHint = _librarySearchHintTb;
        _librarySearchBox = new TextBox
        {
            Padding = new Thickness(9, 6, 9, 6),
            Background = Brushes.Transparent,
            Foreground = MakeBrush("#E3DDD3"),
            CaretBrush = MakeBrush("#C86D44"),
            BorderThickness = new Thickness(0),
            FontSize = 12,
            ToolTip = "Kütüphanede seri veya bölüm ara..."
        };
        _librarySearchBox.TextChanged += (_, _) =>
        {
            searchHint.Visibility = string.IsNullOrEmpty(_librarySearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            RefreshLibrary();
        };
        searchGrid.Children.Add(_librarySearchBox);
        searchGrid.Children.Add(searchHint);
        _searchWrap.Child = searchGrid;
        DockPanel.SetDock(_searchWrap, Dock.Top);
        libDock.Children.Add(_searchWrap);

        _libraryTree = new TreeView
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = MakeBrush("#D6CFC6"),
            Padding = new Thickness(6, 0, 6, 12)
        };
        _libraryTree.SelectedItemChanged += (_, e) =>
        {
            if (e.NewValue is TreeViewItem tvi && tvi.Tag is string path && !string.IsNullOrWhiteSpace(path))
                _ = OpenSourceAsync(path);
        };
        libDock.Children.Add(_libraryTree);

        _libraryPanel = new Border
        {
            Background = MakeBrush("#1B1917"),
            BorderBrush = MakeBrush("#2E2A27"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = libDock
        };
        Grid.SetColumn(_libraryPanel, 0);
        mainGrid.Children.Add(_libraryPanel);

        _splitter = new GridSplitter
        {
            Width = 3,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = MakeBrush("#252220"),
            ShowsPreview = false
        };
        Grid.SetColumn(_splitter, 1);
        mainGrid.Children.Add(_splitter);

        // Main Viewport Host
        _viewportHost = new Grid { Background = MakeBrush("#171514") };
        _viewportHost.SizeChanged += (_, _) =>
        {
            if (_session == null) return;
            _resizeReflowTimer.Stop();
            _resizeReflowTimer.Start();
        };
        Grid.SetColumn(_viewportHost, 2);

        // 1. Virtualized Webtoon Strip ItemsControl
        _webtoonList = BuildVirtualizedWebtoonControl();
        _webtoonList.ItemsSource = _webtoonPages;
        _viewportHost.Children.Add(_webtoonList);

        // 2. Single-Page / Double-Page / Novel ScrollViewer
        _singleAndNovelPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        _singleAndNovelScroll = new ScrollViewer
        {
            Content = _singleAndNovelPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            CanContentScroll = false,
            Visibility = Visibility.Collapsed
        };
        _singleAndNovelScroll.ScrollChanged += OnSingleOrNovelScrollChanged;
        _singleAndNovelScroll.PreviewMouseWheel += OnSmoothWheelScroll;
        _singleAndNovelScroll.MouseLeftButtonUp += OnPagedViewportClick;
        _viewportHost.Children.Add(_singleAndNovelScroll);

        // 3. Editorial Cover-Shelf Welcome View
        _coverShelfPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        _welcomeDropZone = BuildWelcomeDropZone();
        _viewportHost.Children.Add(_welcomeDropZone);

        // 3.5 Eye-Care / Sepia / Night Dimming Non-Hit-Test Tint Overlay + Smooth Brightness Dimmer
        _eyeCareOverlay = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _viewportHost.Children.Add(_eyeCareOverlay);
        ApplyEyeCareOverlay();

        _brightnessOverlay = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _viewportHost.Children.Add(_brightnessOverlay);
        ApplyBrightnessOverlay();

        // 3.55 Floating Non-Blocking In-Page Editorial Search Bar (Ctrl+F)
        _inlineSearchBox = new TextBox
        {
            Width = 210,
            Background = MakeBrush("#141210"),
            Foreground = MakeBrush("#EFE9E0"),
            CaretBrush = MakeBrush("#C86D44"),
            BorderBrush = MakeBrush("#3D3631"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _inlineSearchCountTb = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Foreground = MakeBrush("#B4ABA0"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 6, 0),
            MinWidth = 44,
            TextAlignment = TextAlignment.Center
        };
        var searchPrevBtn = MakeEditorialBtn("‹", "Önceki eşleşme (Shift+Enter)");
        searchPrevBtn.Padding = new Thickness(8, 3, 8, 3);
        searchPrevBtn.Margin = new Thickness(0, 0, 3, 0);
        searchPrevBtn.Click += (_, _) => StepInlineSearch(-1);

        var searchNextBtn = MakeEditorialBtn("›", "Sonraki eşleşme (Enter)");
        searchNextBtn.Padding = new Thickness(8, 3, 8, 3);
        searchNextBtn.Margin = new Thickness(0, 0, 4, 0);
        searchNextBtn.Click += (_, _) => StepInlineSearch(+1);

        var searchCloseBtn = MakeEditorialBtn("✕", "Aramayı kapat (Esc)");
        searchCloseBtn.Padding = new Thickness(7, 3, 7, 3);
        searchCloseBtn.Click += (_, _) => ToggleInlineSearchBar(open: false);

        _inlineSearchBox.TextChanged += (_, _) => { _lastNovelSearchIndex = -1; StepInlineSearch(+1, silentEmpty: true); };
        _inlineSearchBox.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { StepInlineSearch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : +1); ke.Handled = true; }
            else if (ke.Key == Key.Escape) { ToggleInlineSearchBar(open: false); ke.Handled = true; }
        };

        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        searchRow.Children.Add(_inlineSearchBox);
        searchRow.Children.Add(_inlineSearchCountTb);
        searchRow.Children.Add(searchPrevBtn);
        searchRow.Children.Add(searchNextBtn);
        searchRow.Children.Add(searchCloseBtn);
        _inlineSearchBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 12, 16, 0),
            Background = MakeBrush("#F51E1B19"),
            BorderBrush = MakeBrush("#C86D44"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 8, 6),
            Visibility = Visibility.Collapsed,
            Child = searchRow
        };
        _viewportHost.Children.Add(_inlineSearchBar);

        // 3.6 Circular 2.2x Manga/Comic Panel Lens Magnifier (GPU VisualBrush — 120 FPS zero copy)
        _lensBrush = new VisualBrush
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill
        };
        _lensBorder = new Border
        {
            Width = 232,
            Height = 232,
            CornerRadius = new CornerRadius(116),
            BorderBrush = MakeBrush("#C86D44"),
            BorderThickness = new Thickness(2),
            Background = MakeBrush("#141210"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = new System.Windows.Shapes.Ellipse
            {
                Fill = _lensBrush,
                SnapsToDevicePixels = true
            }
        };
        _viewportHost.Children.Add(_lensBorder);

        // 3.7 Bottom Progress Bar Floating Thumbnail Scrubber Card
        _thumbScrubImg = new Image
        {
            MaxWidth = 156,
            MaxHeight = 206,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 0, 6),
            Visibility = Visibility.Collapsed
        };
        _thumbScrubLbl = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 11,
            Foreground = MakeBrush("#EFE9E0"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var scrubStack = new StackPanel();
        scrubStack.Children.Add(_thumbScrubImg);
        scrubStack.Children.Add(_thumbScrubLbl);
        _thumbScrubPopup = new Border
        {
            Background = MakeBrush("#F21A1715"),
            BorderBrush = MakeBrush("#C86D44"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 8, 8, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 14, 10),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = scrubStack
        };
        _viewportHost.Children.Add(_thumbScrubPopup);

        // Wire 2.2x Panel Lens Zoom gestures on image viewport (Right-Click Hold OR Double-Click toggle)
        _viewportHost.PreviewMouseRightButtonDown += OnViewportLensRightDown;
        _viewportHost.PreviewMouseRightButtonUp += OnViewportLensRightUp;
        _viewportHost.PreviewMouseMove += OnViewportLensMove;
        _viewportHost.PreviewMouseLeftButtonDown += OnViewportLensLeftDown;
        _viewportHost.MouseLeave += (_, _) =>
        {
            if (!_lensPinned) HideLensZoom();
            if (_readingRulerBar != null) _readingRulerBar.Visibility = Visibility.Collapsed;
        };
        Deactivated += (_, _) => HideLensZoom();

        // Translucent Reading Ruler (Okuma Cetveli) — works on ALL open books (EPUB/TXT/MD/FB2/PDF/Manga)!
        _readingRulerBar = new Border
        {
            Height = 38,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(0, 1.5, 0, 1.5)
        };
        _readingRulerBar.SetResourceReference(Border.BackgroundProperty, "FolioAccentSoft");
        _readingRulerBar.SetResourceReference(Border.BorderBrushProperty, "FolioAccent");
        _readingRulerBar.Opacity = 0.92;
        Panel.SetZIndex(_readingRulerBar, 60);
        _viewportHost.Children.Add(_readingRulerBar);
        _viewportHost.PreviewMouseMove += (_, me) =>
        {
            if (_readingRulerBar == null) return;
            if (!_store.ReadingRulerEnabled || _session == null || _welcomeDropZone.Visibility == Visibility.Visible)
            {
                if (_readingRulerBar.Visibility != Visibility.Collapsed) _readingRulerBar.Visibility = Visibility.Collapsed;
                return;
            }
            var pt = me.GetPosition(_viewportHost);
            _readingRulerBar.Margin = new Thickness(0, Math.Max(0, pt.Y - 19), 0, 0);
            if (_readingRulerBar.Visibility != Visibility.Visible) _readingRulerBar.Visibility = Visibility.Visible;
        };

        // 3.8 Editorial Aa Reading & Typography Studio Popover + Click-Outside Backdrop
        _aaPopover = BuildAaStudioPopover();
        _aaBackdrop = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Visibility = Visibility.Collapsed
        };
        _aaBackdrop.MouseDown += (_, me) =>
        {
            if (ReferenceEquals(me.OriginalSource, _aaBackdrop))
            {
                CloseAaPopover();
                me.Handled = true;
            }
        };
        _aaBackdrop.Children.Add(_aaPopover);
        _viewportHost.Children.Add(_aaBackdrop);

        // 4. Floating Zen/Focus HUD Toast
        _zenToastText = new TextBlock
        {
            Text = "",
            Foreground = MakeBrush("#F5F0E8"),
            FontWeight = FontWeights.Medium,
            FontSize = 12.5
        };
        _zenToast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(228, 15, 23, 42)),
            BorderBrush = MakeBrush("#475569"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 8, 18, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 20, 0, 0),
            IsHitTestVisible = false,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            Child = _zenToastText
        };
        _viewportHost.Children.Add(_zenToast);

        mainGrid.Children.Add(_viewportHost);
        root.Children.Add(mainGrid);
        Content = root;

        // Window Events
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, WindowState == WindowState.Maximized, App.Settings.Data.BackdropMode);
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                _ = OpenSourceAsync(files[0]);
        };
        PreviewKeyDown += OnReaderKeyDown;
        PreviewMouseDown += OnReaderMouseDown;
        Closing += (_, _) => CleanupOnClose();
        Closed += (_, _) => App.ShutdownIfNoVisibleWindows(this);

        Loaded += (_, _) =>
        {
            AttachWebtoonScrollViewer();
            ApplyReaderTheme(_novelTheme, showToast: false);
            SyncAaStudioVisualStates();
            RefreshLibrary();
            UpdateResumeButton();
            if (!string.IsNullOrWhiteSpace(initialPath))
                _ = OpenSourceAsync(initialPath);

            // Show subtle post-upgrade toast once (never pops on brand-new fresh empty install)
            var curVer = GitHubUpdateService.GetInstalledAppVersion();
            if (!string.IsNullOrEmpty(_store.LastSeenFolioVersion) &&
                !string.Equals(_store.LastSeenFolioVersion, curVer, StringComparison.OrdinalIgnoreCase))
            {
                _store.LastSeenFolioVersion = curVer;
                BookReaderEngine.SaveStore(_store);
                ShowZenToast($"✦ Aether Folio v{curVer} yüklendi — Yenilikler için sürüm rozetine tıkla");
            }
            else if (string.IsNullOrEmpty(_store.LastSeenFolioVersion))
            {
                _store.LastSeenFolioVersion = curVer;
                BookReaderEngine.SaveStore(_store);
            }

            // Silent Setup-less GitHub update check (5s after launch, ETag 304) so standalone Folio stays up-to-date!
            _ = Task.Delay(5000).ContinueWith(_ => Dispatcher.BeginInvoke(() => _ = CheckFolioUpdatesAsync(manual: false)));
        };
    }

    // ═══════════════════════════════════════════════════════════
    // VIRTUALIZED WEBTOON VIEWPORT CONSTRUCTION
    // ═══════════════════════════════════════════════════════════

    private ItemsControl BuildVirtualizedWebtoonControl()
    {
        var ic = new ItemsControl
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(0),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        VirtualizingPanel.SetIsVirtualizing(ic, true);
        VirtualizingPanel.SetVirtualizationMode(ic, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(ic, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLengthUnit(ic, VirtualizationCacheLengthUnit.Pixel);
        VirtualizingPanel.SetCacheLength(ic, new VirtualizationCacheLength(2400, 3200));

        // Panel template: VirtualizingStackPanel with 0px gap
        var panelFactory = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        panelFactory.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Vertical);
        panelFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        panelFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        panelFactory.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        ic.ItemsPanel = new ItemsPanelTemplate(panelFactory);

        // Control template: ScrollViewer hosting ItemsPresenter
        var svFactory = new FrameworkElementFactory(typeof(ScrollViewer));
        svFactory.Name = "PART_WebtoonScroll";
        svFactory.SetValue(ScrollViewer.CanContentScrollProperty, true);
        svFactory.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        svFactory.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        svFactory.SetValue(ScrollViewer.FocusableProperty, false);
        svFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        svFactory.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        var presenterFactory = new FrameworkElementFactory(typeof(ItemsPresenter));
        svFactory.AppendChild(presenterFactory);
        ic.Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = svFactory };

        // Item DataTemplate: seamless 0px vertical Image with integer-locked height + 1px anti-fringe overlap
        var itemGrid = new FrameworkElementFactory(typeof(Grid));
        itemGrid.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        itemGrid.SetBinding(FrameworkElement.MinHeightProperty, new Binding(nameof(BookPageViewModel.PlaceholderHeight)));
        itemGrid.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(BookPageViewModel.DisplayWidth)));
        itemGrid.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        itemGrid.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        itemGrid.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        itemGrid.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, -1));
        itemGrid.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnPageContainerRealized));

        var imgFactory = new FrameworkElementFactory(typeof(Image));
        imgFactory.SetBinding(Image.SourceProperty, new Binding(nameof(BookPageViewModel.Image)));
        imgFactory.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(BookPageViewModel.DisplayWidth)));
        imgFactory.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(BookPageViewModel.ExactRenderHeight)));
        imgFactory.SetValue(Image.StretchProperty, Stretch.Fill);
        imgFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        imgFactory.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        imgFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        imgFactory.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        imgFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        itemGrid.AppendChild(imgFactory);

        ic.ItemTemplate = new DataTemplate(typeof(BookPageViewModel)) { VisualTree = itemGrid };
        return ic;
    }

    private void AttachWebtoonScrollViewer()
    {
        if (_webtoonScrollViewer != null) return;
        _webtoonList.ApplyTemplate();
        _webtoonScrollViewer = FindDescendant<ScrollViewer>(_webtoonList);
        if (_webtoonScrollViewer != null)
        {
            _webtoonScrollViewer.ScrollChanged += OnWebtoonScrollChanged;
            _webtoonScrollViewer.PreviewMouseWheel += OnSmoothWheelScroll;
        }
    }

    private Grid BuildWelcomeDropZone()
    {
        var grid = new Grid { Background = MakeBrush("#171514") };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(48, 40, 48, 48)
        };
        var content = new StackPanel { MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Stretch };

        // Editorial Header
        var hdrRow = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var titleStack = new StackPanel();
        _welcomeTitleTb = new TextBlock
        {
            Text = "Kütüphane",
            FontFamily = new FontFamily("Georgia, Cambria, Segoe UI"),
            FontSize = 30,
            FontWeight = FontWeights.Normal,
            Foreground = MakeBrush("#EFE9E0")
        };
        titleStack.Children.Add(_welcomeTitleTb);
        _welcomeSubTb = new TextBlock
        {
            Text = "EPUB • PDF • CBZ • ZIP • TXT • Manga Klasörleri — Dosyayı doğrudan sürükleyip bırakabilirsiniz.",
            Foreground = MakeBrush("#9A9086"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 16, 0)
        };
        titleStack.Children.Add(_welcomeSubTb);
        _welcomeStatsTb = new TextBlock
        {
            Text = FormatReadingStatsLine(),
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _welcomeStatsTb.SetResourceReference(TextBlock.ForegroundProperty, "FolioAccent");
        titleStack.Children.Add(_welcomeStatsTb);
        DockPanel.SetDock(titleStack, Dock.Left);
        hdrRow.Children.Add(titleStack);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var openF = MakeEditorialBtn("Dosya Aç", "EPUB, PDF, CBZ, ZIP veya TXT dosyası seç");
        openF.Padding = new Thickness(16, 8, 16, 8);
        openF.SetResourceReference(Control.BackgroundProperty, "FolioAccentSoft");
        openF.SetResourceReference(Control.BorderBrushProperty, "FolioAccent");
        openF.Foreground = MakeBrush("#FFFFFF");
        openF.Margin = new Thickness(0, 0, 8, 0);
        openF.Click += (_, _) => PickAndOpenFile();
        _welcomeOpenFileBtn = openF;
        actions.Children.Add(openF);

        var openD = MakeEditorialBtn("Klasör Ekle", "Seri veya kütüphane klasörü seç");
        openD.Padding = new Thickness(16, 8, 16, 8);
        openD.Margin = new Thickness(0, 0, 8, 0);
        openD.Click += (_, _) => PickAndOpenFolder();
        actions.Children.Add(openD);

        var opdsBtn = MakeEditorialBtn("OPDS Katalog", "Standard Ebooks, Gutenberg veya yerel Calibre/Kavita sunucusundan kitap indir");
        opdsBtn.Padding = new Thickness(14, 8, 14, 8);
        opdsBtn.Click += (_, _) =>
        {
            var win = new OpdsCatalogWindow(this, downloadedPath => _ = OpenSourceAsync(downloadedPath));
            win.ShowDialog();
        };
        actions.Children.Add(opdsBtn);
        DockPanel.SetDock(actions, Dock.Right);
        hdrRow.Children.Add(actions);

        content.Children.Add(hdrRow);

        // 1px Hairline Divider
        _welcomeDivider = new Border
        {
            Height = 1,
            Background = MakeBrush("#2C2825"),
            Margin = new Thickness(0, 0, 0, 18)
        };
        content.Children.Add(_welcomeDivider);

        // Editorial Filter Bar (All / Favorites / Reading / Finished) + Inline Shelf Search
        var filterRow = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var shelfSearchWrap = new Grid { Width = 210 };
        _shelfSearchBox = new TextBox
        {
            Background = MakeBrush("#1D1A18"),
            Foreground = MakeBrush("#EFE9E0"),
            CaretBrush = MakeBrush("#C86D44"),
            BorderBrush = MakeBrush("#332E2A"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 5, 9, 5),
            FontSize = 12,
            ToolTip = "Kitaplık vitrininde ara..."
        };
        var shelfSearchHint = new TextBlock
        {
            Text = "Kitaplarda ara...",
            Foreground = MakeBrush("#787068"),
            FontSize = 11.5,
            Margin = new Thickness(10, 6, 0, 0),
            IsHitTestVisible = false
        };
        _shelfSearchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _shelfSearchDebounceTimer.Tick += (_, _) => { _shelfSearchDebounceTimer.Stop(); PopulateCoverShelf(); };
        _shelfSearchBox.TextChanged += (_, _) =>
        {
            shelfSearchHint.Visibility = string.IsNullOrEmpty(_shelfSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            _shelfSearchDebounceTimer.Stop();
            _shelfSearchDebounceTimer.Start();
        };
        shelfSearchWrap.Children.Add(_shelfSearchBox);
        shelfSearchWrap.Children.Add(shelfSearchHint);
        DockPanel.SetDock(shelfSearchWrap, Dock.Right);
        filterRow.Children.Add(shelfSearchWrap);

        var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        _shelfFilterPillsPanel = pills;
        RebuildShelfFilterPills();
        filterRow.Children.Add(pills);
        content.Children.Add(filterRow);

        _welcomeSectionTb = new TextBlock
        {
            Text = "KÜTÜPHANE VİTRİNİ",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = MakeBrush("#8E857B"),
            Margin = new Thickness(0, 0, 0, 14)
        };
        content.Children.Add(_welcomeSectionTb);

        content.Children.Add(_coverShelfPanel);
        scroll.Content = content;
        grid.Children.Add(scroll);
        PopulateCoverShelf();
        return grid;
    }

    private void RebuildShelfFilterPills()
    {
        if (_shelfFilterPillsPanel == null) return;
        _shelfFilterPillsPanel.Children.Clear();
        _shelfFilterBtns.Clear();
        var items = new List<(string Key, string Label)>
        {
            ("all", "Tümü"), ("fav", "★ Favoriler"), ("reading", "Okunuyor"), ("done", "Tamamlanan")
        };
        foreach (var shelfName in _store.CustomShelves.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase))
            items.Add(($"shelf:{shelfName}", $"\uE82D  {shelfName}"));

        foreach (var (key, lbl) in items)
        {
            var k = key;
            var pb = MakeEditorialBtn(lbl, $"Vitrin filtresi: {lbl}");
            pb.Margin = new Thickness(0, 0, 6, 4);
            pb.Padding = new Thickness(11, 4, 11, 4);
            pb.Click += (_, _) =>
            {
                _activeShelfFilter = k;
                SyncShelfFilterButtons();
                PopulateCoverShelf();
            };
            _shelfFilterBtns[k] = pb;
            _shelfFilterPillsPanel.Children.Add(pb);
        }

        var addShelfBtn = MakeEditorialBtn("+ Raf", "Yeni özel kitaplık rafı oluştur");
        addShelfBtn.Margin = new Thickness(0, 0, 6, 4);
        addShelfBtn.Padding = new Thickness(9, 4, 9, 4);
        addShelfBtn.Click += (_, _) =>
        {
            var name = PromptReadingNote("Yeni Özel Raf Oluştur (ör. Okunacaklar, Roman, Manga)");
            if (string.IsNullOrWhiteSpace(name)) return;
            var clean = name.Trim();
            if (!_store.CustomShelves.ContainsKey(clean))
            {
                _store.CustomShelves[clean] = [];
                BookReaderEngine.SaveStore(_store);
                RebuildShelfFilterPills();
                ShowZenToast($"▤ '{clean}' rafı oluşturuldu");
            }
        };
        _shelfFilterPillsPanel.Children.Add(addShelfBtn);
        SyncShelfFilterButtons();
    }

    private void SyncShelfFilterButtons()
    {
        foreach (var kv in _shelfFilterBtns)
            SetPillActive(kv.Value, kv.Key.Equals(_activeShelfFilter, StringComparison.OrdinalIgnoreCase));
    }

    private void PopulateCoverShelf()
    {
        if (_welcomeStatsTb != null)
        {
            _welcomeStatsTb.Text = FormatReadingStatsLine();
            _welcomeStatsTb.Visibility = _store.ShowReadingStats ? Visibility.Visible : Visibility.Collapsed;
        }
        _shelfCoverCts?.Cancel();
        _shelfCoverCts = new CancellationTokenSource();
        var shelfCt = _shelfCoverCts.Token;
        _coverShelfPanel.Children.Clear();
        var shelfQuery = (_shelfSearchBox?.Text ?? "").Trim();

        // Only group multi-chapter manga/comic archives by series folder; keep standalone EPUB/PDF/TXT books and root-folder files distinct!
        var recentBySeries = _store.Books
            .Where(kv => File.Exists(kv.Key) || Directory.Exists(kv.Key))
            .OrderByDescending(kv => _store.FavoriteBooks.Contains(kv.Key))
            .ThenByDescending(kv => kv.Value.UpdatedAtUnix)
            .GroupBy(kv =>
            {
                var p = kv.Key;
                var ext = Path.GetExtension(p).ToLowerInvariant();
                bool isStandaloneBook = ext is ".epub" or ".pdf" or ".txt";
                if (isStandaloneBook) return p;
                var dir = Path.GetDirectoryName(p);
                if (string.IsNullOrWhiteSpace(dir)) return p;
                var dirName = Path.GetFileName(dir).ToLowerInvariant();
                if (dirName is "downloads" or "desktop" or "documents" or "manhwa" or "manga" or "e-kitap" or "novel" or "kitap" or "books")
                    return p;
                if (_store.CustomRoots.Any(r => string.Equals(r.TrimEnd('\\', '/'), dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                    return p;
                return dir;
            }, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Where(kv =>
            {
                bool isFav = _store.FavoriteBooks.Contains(kv.Key);
                int pct = Math.Clamp(kv.Value.Percent, 0, 100);
                if (_activeShelfFilter == "fav" && !isFav) return false;
                if (_activeShelfFilter == "reading" && (pct <= 0 || pct >= 98)) return false;
                if (_activeShelfFilter == "done" && pct < 98) return false;
                if (_activeShelfFilter.StartsWith("shelf:", StringComparison.OrdinalIgnoreCase))
                {
                    var sName = _activeShelfFilter["shelf:".Length..];
                    if (!_store.CustomShelves.TryGetValue(sName, out var sList) ||
                        !sList.Any(sp => sp.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)))
                        return false;
                }
                if (!string.IsNullOrEmpty(shelfQuery))
                {
                    var fn = Path.GetFileNameWithoutExtension(kv.Key) + " " + Path.GetFileName(Path.GetDirectoryName(kv.Key) ?? "");
                    if (!fn.Contains(shelfQuery, StringComparison.OrdinalIgnoreCase)) return false;
                }
                return true;
            })
            .Take(24)
            .ToList();

        if (recentBySeries.Count == 0)
        {
            _coverShelfPanel.Children.Add(new TextBlock
            {
                Text = _activeShelfFilter == "fav"
                    ? "Henüz favori kitap yok — herhangi bir kitabın üzerindeki ★ simgesine tıklayarak ekleyebilirsin."
                    : "Bu filtrede kitap bulunamadı. Yukarıdan dosya seçebilir veya pencereye sürükleyip bırakabilirsin.",
                Foreground = MakeBrush("#8C837A"),
                FontSize = 13,
                Margin = new Thickness(0, 12, 0, 0)
            });
            return;
        }

        bool isLight = IsLightReaderTheme();
        var cardBg = isLight ? "#FBF8F2" : "#1F1C1A";
        var cardBd = isLight ? "#D5CCB9" : "#2E2A27";
        var coverBg = isLight ? "#EAE3D6" : "#141210";
        var titleFg = isLight ? "#24211E" : "#ECE6DC";
        var subFg = isLight ? "#6B635B" : "#9A9086";

        foreach (var kv in recentBySeries)
        {
            var path = kv.Key;
            var rec = kv.Value;
            bool isFav = _store.FavoriteBooks.Contains(path);
            var chapterName = CleanDisplayName(Path.GetFileNameWithoutExtension(path));
            if (string.IsNullOrWhiteSpace(chapterName)) chapterName = CleanDisplayName(Path.GetFileName(path));
            var parentDirName = CleanDisplayName(Path.GetFileName(Path.GetDirectoryName(path) ?? ""));
            bool hasSeriesParent = !string.IsNullOrWhiteSpace(parentDirName)
                && !parentDirName.Equals("Manhwa", StringComparison.OrdinalIgnoreCase)
                && !parentDirName.Equals("Manga", StringComparison.OrdinalIgnoreCase)
                && !parentDirName.Equals("Downloads", StringComparison.OrdinalIgnoreCase);

            var displayTitle = hasSeriesParent ? parentDirName : chapterName;
            var ext = Directory.Exists(path) ? "MANGA" : Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            var subtitle = hasSeriesParent
                ? $"{chapterName}  •  %{Math.Clamp(rec.Percent, 0, 100)}"
                : $"{ext}  •  %{Math.Clamp(rec.Percent, 0, 100)}";

            var card = new Border
            {
                Width = 154,
                Margin = new Thickness(0, 0, 18, 22),
                Background = MakeBrush(cardBg),
                BorderBrush = MakeBrush(isFav ? "#9A593C" : cardBd),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand
            };
            var normalBorder = MakeBrush(isFav ? "#9A593C" : cardBd);
            card.MouseEnter += (_, _) => card.BorderBrush = MakeBrush(_accentHex);
            card.MouseLeave += (_, _) => card.BorderBrush = normalBorder;
            card.MouseLeftButtonUp += (_, _) => _ = OpenSourceAsync(path);

            // Rich Editorial ContextMenu on every Cover Card
            var cm = new ContextMenu();
            void AddCm(string h, Action a)
            {
                var mi = new MenuItem { Header = h };
                mi.Click += (_, _) => a();
                cm.Items.Add(mi);
            }
            AddCm("▸  Kaldığın Yerden Aç", () => _ = OpenSourceAsync(path));
            AddCm(isFav ? "☆  Favorilerden Çıkar" : "★  Favorilere Ekle", () =>
            {
                if (_store.FavoriteBooks.Contains(path)) _store.FavoriteBooks.Remove(path);
                else _store.FavoriteBooks.Add(path);
                BookReaderEngine.SaveStore(_store);
                PopulateCoverShelf();
            });
            AddCm("✓  Okundu Olarak İşaretle (%100)", () =>
            {
                rec.Percent = 100;
                rec.ScrollRatio = 1.0;
                BookReaderEngine.SaveStore(_store);
                PopulateCoverShelf();
            });
            if (_store.CustomShelves.Count > 0)
            {
                var shelfSub = new MenuItem { Header = "\uE82D  Rafa Ekle / Çıkar" };
                foreach (var sName in _store.CustomShelves.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase))
                {
                    var sn = sName;
                    var list = _store.CustomShelves[sn];
                    bool inShelf = list.Any(x => x.Equals(path, StringComparison.OrdinalIgnoreCase));
                    var smi = new MenuItem { Header = (inShelf ? "✓  " : "     ") + sn };
                    smi.Click += (_, _) =>
                    {
                        if (inShelf) list.RemoveAll(x => x.Equals(path, StringComparison.OrdinalIgnoreCase));
                        else list.Add(path);
                        BookReaderEngine.SaveStore(_store);
                        PopulateCoverShelf();
                        ShowZenToast(inShelf ? $"'{sn}' rafından çıkarıldı" : $"▤ '{sn}' rafına eklendi");
                    };
                    shelfSub.Items.Add(smi);
                }
                cm.Items.Add(shelfSub);
            }
            cm.Items.Add(new Separator());
            AddCm("\uE838  Klasörde Göster", () =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
            });
            AddCm("✕  Vitrinden Kaldır", () =>
            {
                _store.Books.Remove(path);
                _store.FavoriteBooks.Remove(path);
                BookReaderEngine.SaveStore(_store);
                PopulateCoverShelf();
            });
            card.ContextMenu = cm;

            var stack = new StackPanel();
            var coverHost = new Grid { Height = 204, Background = MakeBrush(coverBg) };
            var fallback = new TextBlock
            {
                Text = ext,
                FontFamily = new FontFamily("Georgia, Cambria"),
                FontSize = 16,
                Foreground = MakeBrush("#6F675E"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var img = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
            coverHost.Children.Add(fallback);
            coverHost.Children.Add(img);

            // Subtle Corner Favorite Star Toggle (custom template avoids white-on-blue Aero hover)
            var starBtn = new Button
            {
                Content = isFav ? "★" : "☆",
                Width = 26,
                Height = 26,
                FontSize = 13,
                Foreground = MakeBrush(isFav ? "#F59E0B" : "#D6CFC6"),
                Background = new SolidColorBrush(Color.FromArgb(175, 18, 16, 14)),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 6, 0),
                Cursor = Cursors.Hand,
                ToolTip = isFav ? "Favorilerden çıkar" : "Favorilere ekle",
                Style = (Style)Resources["EditorialIconButtonStyle"]
            };
            starBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                if (_store.FavoriteBooks.Contains(path)) _store.FavoriteBooks.Remove(path);
                else _store.FavoriteBooks.Add(path);
                BookReaderEngine.SaveStore(_store);
                PopulateCoverShelf();
            };
            coverHost.Children.Add(starBtn);

            stack.Children.Add(coverHost);

            // Thin 2px terracotta reading progress bar
            var pTrack = new Grid { Height = 2, Background = MakeBrush(cardBd) };
            var pFill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Clamp(rec.Percent, 0, 100) / 100.0 * 152.0
            };
            pFill.SetResourceReference(Border.BackgroundProperty, "FolioAccent");
            pTrack.Children.Add(pFill);
            stack.Children.Add(pTrack);

            var meta = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };
            meta.Children.Add(new TextBlock
            {
                Text = displayTitle,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush(titleFg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = displayTitle
            });
            meta.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 10.5,
                Foreground = MakeBrush(subFg),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            });
            stack.Children.Add(meta);
            card.Child = stack;
            _coverShelfPanel.Children.Add(card);

            if (_shelfCoverCache.TryGetValue(path, out var cachedCover))
            {
                img.Source = cachedCover;
                img.Visibility = Visibility.Visible;
                fallback.Visibility = Visibility.Collapsed;
            }
            else
            {
                _ = Task.Run(() => shelfCt.IsCancellationRequested ? null : BookReaderEngine.ExtractCoverThumbnailAsync(path), shelfCt).ContinueWith(t =>
                {
                    if (!shelfCt.IsCancellationRequested && t.IsCompletedSuccessfully && t.Result != null)
                    {
                        if (_shelfCoverCache.Count > 64) _shelfCoverCache.Clear();
                        _shelfCoverCache[path] = t.Result;
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (shelfCt.IsCancellationRequested) return;
                            img.Source = t.Result;
                            img.Visibility = Visibility.Visible;
                            fallback.Visibility = Visibility.Collapsed;
                        });
                    }
                }, TaskScheduler.Default);
            }
        }
    }

    private static string CleanDisplayName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return raw.Replace('_', ' ').Replace("  ", " ").Trim();
    }

    // ═══════════════════════════════════════════════════════════
    // FILE / FOLDER / CHAPTER OPENING & PRELOADING
    // ═══════════════════════════════════════════════════════════

    private void PickAndOpenFile()
    {
        var initDir = Directory.Exists(App.Settings.Data.DirManhwa)
            ? App.Settings.Data.DirManhwa
            : App.Settings.Data.DownloadsDir;
        var dlg = new OpenFileDialog
        {
            Title = "Aether Folio — Kitap / Bölüm Seç",
            Filter = "Okunabilir Dosyalar (*.epub;*.pdf;*.cbz;*.zip;*.txt;*.md;*.fb2)|*.epub;*.pdf;*.cbz;*.zip;*.txt;*.md;*.fb2|EPUB Kitaplar (*.epub)|*.epub|PDF Kitaplar (*.pdf)|*.pdf|CBZ Arşivleri (*.cbz;*.zip)|*.cbz;*.zip|Novel & Markdown (*.txt;*.md;*.fb2)|*.txt;*.md;*.fb2|Tüm Dosyalar|*.*",
            InitialDirectory = Directory.Exists(initDir) ? initDir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dlg.ShowDialog() == true)
            _ = OpenSourceAsync(dlg.FileName);
    }

    private void PickAndOpenFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Aether Folio — Seri veya Kütüphane Klasörü Seç"
        };
        if (dlg.ShowDialog() == true)
            _ = OpenSourceAsync(dlg.FolderName);
    }

    private void PickAndAddLibraryRoot()
    {
        var dlg = new OpenFolderDialog { Title = "Kütüphaneye Eklenecek Klasörü Seç" };
        if (dlg.ShowDialog() == true)
            AddLibraryRoot(dlg.FolderName);
    }

    public void AddLibraryRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        var full = Path.GetFullPath(folder).TrimEnd('\\', '/');
        if (!_store.CustomRoots.Any(r => r.Equals(full, StringComparison.OrdinalIgnoreCase)))
        {
            _store.CustomRoots.Add(full);
            BookReaderEngine.SaveStore(_store);
        }
        RefreshLibrary();
    }

    public async Task OpenSourceAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        FolioLogger.Info("Open", $"OpenSourceAsync: {Path.GetFileName(path)}");
        if (Directory.Exists(path))
        {
            bool hasDirectImages = false;
            try { hasDirectImages = Directory.EnumerateFiles(path).Any(f => BookReaderEngine.ImageExts.Contains(Path.GetExtension(f))); }
            catch { }

            if (!hasDirectImages)
            {
                AddLibraryRoot(path);
                var discovered = BookReaderEngine.FindReadableItemsRecursive(path);
                if (discovered.Count > 0)
                {
                    _statusLbl.Text = $"'{Path.GetFileName(path)}' tarandı: {discovered.Count} bölüm bulundu.";
                    await OpenResolvedChapterAsync(discovered[0], explicitSiblings: discovered, startFromTop: false);
                }
                else
                {
                    _statusLbl.Text = $"'{Path.GetFileName(path)}' klasöründe okunabilir içerik bulunamadı.";
                }
                return;
            }
        }

        await OpenResolvedChapterAsync(path, explicitSiblings: null, startFromTop: false);
    }

    private async Task OpenResolvedChapterAsync(string sourcePath, List<string>? explicitSiblings, bool startFromTop)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return;
        FolioLogger.Info("Chapter", $"OpenResolvedChapter: {Path.GetFileName(sourcePath)} (fromTop={startFromTop})");

        // 1. Save PREVIOUS chapter's progress BEFORE changing anything
        if (_session != null && !_session.SourcePath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
            SaveCurrentProgress();

        _progressSaveTimer.Stop();
        _decodeDebounceTimer.Stop();
        _smoothScrollVelocity = 0;
        _suppressProgressSave = true;
        HideLensZoom();
        ToggleInlineSearchBar(open: false);
        _countedStatsPages.Clear();

        _chapterCts?.Cancel();
        _chapterCts = new CancellationTokenSource();
        var ct = _chapterCts.Token;

        _preloadLbl.Text = "";
        _statusLbl.Text = $"Açılıyor: {Path.GetFileNameWithoutExtension(sourcePath)}...";

        // 2. Check if this chapter was already preloaded in background (0ms hit!)
        BookChapterSession? nextSession = null;
        if (_preloadedNext != null && _preloadedNextPath != null &&
            _preloadedNextPath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
        {
            nextSession = _preloadedNext;
            _preloadedNext = null;
            _preloadedNextPath = null;
        }
        else
        {
            try
            {
                nextSession = await BookReaderEngine.OpenSessionAsync(sourcePath, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _suppressProgressSave = false;
                _statusLbl.Text = $"Açılamadı: {ex.Message}";
                return;
            }
        }

        if (ct.IsCancellationRequested || nextSession == null)
        {
            nextSession?.Dispose();
            if (!ct.IsCancellationRequested)
            {
                _suppressProgressSave = false;
                _statusLbl.Text = "Dosya açılamadı veya desteklenmiyor.";
            }
            return;
        }

        // Dispose old session
        StopTts();
        var oldSession = _session;
        _session = nextSession;
        _session.AutoCropMargins = _store.AutoCropMargins;
        oldSession?.Dispose();

        _welcomeDropZone.Visibility = Visibility.Collapsed;
        Title = $"{_session.DisplayName} — Aether Folio";

        // Sibling discovery & dropdown sync (show chapter nav only when a book is open)
        _siblings = BookReaderEngine.DiscoverSiblings(_session.SourcePath, explicitSiblings);
        _siblingIndex = _siblings.FindIndex(s => s.Equals(_session.SourcePath, StringComparison.OrdinalIgnoreCase));
        var navVis = _siblings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _prevChBtn.Visibility = navVis;
        _chapterCombo.Visibility = navVis;
        _nextChBtn.Visibility = navVis;
        SyncChapterCombo();

        _store.LastOpened = _session.SourcePath;
        _store.Books.TryGetValue(_session.SourcePath, out var saved);

        // 3. Render based on Novel vs Images
        if (_session.IsNovel)
        {
            _webtoonPages.Clear();
            _webtoonList.Visibility = Visibility.Collapsed;
            _singleAndNovelScroll.Visibility = Visibility.Visible;
            RenderNovel(_session.NovelText ?? "");
            UpdatePageNavVisibility();

            bool shouldRestore = !startFromTop && saved != null && saved.ScrollRatio > 0.01 && saved.ScrollRatio < 0.95;
            double restoreRatio = shouldRestore ? saved!.ScrollRatio : 0.0;
            ApplyScrollPositionAndFinishLoad(_singleAndNovelScroll, restoreRatio, startFromTop);
        }
        else if (_session.PageEntries.Count == 0)
        {
            _webtoonPages.Clear();
            _singleAndNovelPanel.Children.Clear();
            _statusLbl.Text = "Bu arşivde okunabilir görsel bulunamadı.";
            _suppressProgressSave = false;
            return;
        }
        else
        {
            _currentPageIndex = 0;
            if (!startFromTop && saved != null && _mode != BookReadingMode.Webtoon &&
                saved.Page > 0 && saved.Page < _session.PageEntries.Count - 1)
            {
                _currentPageIndex = saved.Page;
            }

            await RenderCurrentImageModeAsync(startFromTop, saved, ct);
        }

        UpdateResumeButton();
        UpdateTopReadingButtons();
        if (_focusMode && startFromTop)
            ShowZenToast(_session.DisplayName);

        SyncAaStudioVisualStates();

        // 4. Kick off background Next-Chapter Preloader!
        StartNextChapterPreload();
    }

    private async Task RenderCurrentImageModeAsync(bool startFromTop, BookProgressRecord? saved, CancellationToken ct, bool preserveEndPosition = false)
    {
        if (_session == null || _session.IsNovel) return;

        double targetW = ComputeTargetPageWidth();
        UpdatePageNavVisibility();

        if (_mode == BookReadingMode.Webtoon)
        {
            _singleAndNovelScroll.Visibility = Visibility.Collapsed;
            _webtoonList.Visibility = Visibility.Visible;
            AttachWebtoonScrollViewer();

            _webtoonPages.Clear();
            for (int i = 0; i < _session.PageEntries.Count; i++)
            {
                var vm = new BookPageViewModel(i, _session.SourcePath, _session.PageEntries[i], targetW);
                if (_session.TryGetCached(i, out var cached) && cached != null)
                {
                    vm.Image = cached;
                    if (cached.PixelWidth > 0) vm.AspectRatio = (double)cached.PixelHeight / cached.PixelWidth;
                }
                _webtoonPages.Add(vm);
            }

            bool shouldRestore = !startFromTop && saved != null && saved.ScrollRatio > 0.01 && (preserveEndPosition || saved.ScrollRatio < 0.95);
            double restoreRatio = shouldRestore ? saved!.ScrollRatio : 0.0;

            // Pre-decode first 5 pages immediately so frame 1 is crisp
            int startIdx = shouldRestore
                ? Math.Clamp((int)Math.Round(restoreRatio * Math.Max(0, _webtoonPages.Count - 1)), 0, Math.Max(0, _webtoonPages.Count - 1))
                : 0;
            await DecodeRangeAsync(startIdx, Math.Min(_webtoonPages.Count - 1, startIdx + 5), ct);
            if (ct.IsCancellationRequested) return;

            if (_webtoonScrollViewer != null)
                ApplyScrollPositionAndFinishLoad(_webtoonScrollViewer, restoreRatio, startFromTop);
            else
                _suppressProgressSave = false;

            UpdateWebtoonStatus();
        }
        else
        {
            _webtoonList.Visibility = Visibility.Collapsed;
            _singleAndNovelScroll.Visibility = Visibility.Visible;
            await RenderSingleOrDoublePageAsync(ct);
            _singleAndNovelScroll.ScrollToVerticalOffset(0);
            _suppressProgressSave = false;
            SaveCurrentProgress();
        }
    }

    private void ApplyScrollPositionAndFinishLoad(ScrollViewer sv, double restoreRatio, bool forceTop)
    {
        var sessionRef = _session;
        if (forceTop || restoreRatio <= 0.01)
        {
            sv.ScrollToVerticalOffset(0);
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (!ReferenceEquals(_session, sessionRef)) return;
                sv.ScrollToVerticalOffset(0);
            });
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (!ReferenceEquals(_session, sessionRef)) return;
                sv.ScrollToVerticalOffset(0);
                _suppressProgressSave = false;
                SaveCurrentProgress();
                _ = PumpVisiblePagesAsync();
            });
        }
        else
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (!ReferenceEquals(_session, sessionRef)) return;
                if (sv.ScrollableHeight > 0)
                    sv.ScrollToVerticalOffset(restoreRatio * sv.ScrollableHeight);
                _suppressProgressSave = false;
                SaveCurrentProgress();
                _ = PumpVisiblePagesAsync();
            });
        }
    }

    private long _pageRenderSeq;
    private bool _suppressNextPagedClick;

    private async Task RenderSingleOrDoublePageAsync(CancellationToken ct)
    {
        var session = _session;
        if (session == null || session.PageEntries.Count == 0) return;

        long renderSeq = ++_pageRenderSeq;
        int total = session.PageEntries.Count;
        _currentPageIndex = Math.Clamp(_currentPageIndex, 0, total - 1);

        double targetW = ComputeTargetPageWidth();
        bool soloCover = _mode == BookReadingMode.DoublePage && _coverOffset && _currentPageIndex == 0;
        try
        {
            if (_mode == BookReadingMode.DoublePage && !soloCover && _currentPageIndex + 1 < total)
            {
                var bmp1 = await session.GetOrDecodePageAsync(_currentPageIndex, ct);
                var bmp2 = await session.GetOrDecodePageAsync(_currentPageIndex + 1, ct);
                if (ct.IsCancellationRequested || renderSeq != _pageRenderSeq || !ReferenceEquals(_session, session)) return;

                _singleAndNovelPanel.Children.Clear();
                var spread = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
                double vpW = _viewportHost.ActualWidth > 120 ? _viewportHost.ActualWidth - 48 : 960;
                double vpH = _viewportHost.ActualHeight > 120 ? _viewportHost.ActualHeight - 28 : 740;
                double halfW = Math.Max(260, vpW * 0.48 * _zoomScale);
                double? maxH = _imageFitMode == "contain" ? Math.Max(240, vpH * _zoomScale) : null;
                if (_mangaRtl)
                {
                    if (bmp2 != null) spread.Children.Add(MakeSingleImageControl(bmp2, halfW, maxH, new Thickness(0, 0, 4, 0)));
                    if (bmp1 != null) spread.Children.Add(MakeSingleImageControl(bmp1, halfW, maxH, new Thickness(4, 0, 0, 0)));
                }
                else
                {
                    if (bmp1 != null) spread.Children.Add(MakeSingleImageControl(bmp1, halfW, maxH, new Thickness(0, 0, 4, 0)));
                    if (bmp2 != null) spread.Children.Add(MakeSingleImageControl(bmp2, halfW, maxH, new Thickness(4, 0, 0, 0)));
                }
                _singleAndNovelPanel.Children.Add(spread);

                int pct = (int)Math.Round(((_currentPageIndex + 2.0) / total) * 100);
                _progressBar.Value = Math.Clamp(pct, 0, 100);
                _statusLbl.Text = $"{session.DisplayName}  •  Sayfa {_currentPageIndex + 1}-{_currentPageIndex + 2} / {total} (Çift Sayfa {(_mangaRtl ? "RTL" : "LTR")})";
            }
            else
            {
                var bmp = await session.GetOrDecodePageAsync(_currentPageIndex, ct);
                if (ct.IsCancellationRequested || renderSeq != _pageRenderSeq || !ReferenceEquals(_session, session)) return;
                _singleAndNovelPanel.Children.Clear();
                if (bmp != null)
                {
                    double vpH = _viewportHost.ActualHeight > 120 ? _viewportHost.ActualHeight - 28 : 740;
                    double imgW = _imageFitMode == "original" ? Math.Max(260, bmp.PixelWidth * _zoomScale) : targetW;
                    double? maxH = _imageFitMode == "contain" ? Math.Max(240, vpH * _zoomScale) : null;
                    _singleAndNovelPanel.Children.Add(MakeSingleImageControl(bmp, imgW, maxH, new Thickness(0, 10, 0, 10)));
                }

                int pct = (int)Math.Round(((_currentPageIndex + 1.0) / total) * 100);
                _progressBar.Value = Math.Clamp(pct, 0, 100);
                _statusLbl.Text = $"{session.DisplayName}  •  Sayfa {_currentPageIndex + 1} / {total} (Tek Sayfa)";
            }
        }
        catch (OperationCanceledException) { return; }

        _singleAndNovelScroll.ScrollToVerticalOffset(0);
        UpdatePageNavVisibility();

        // Pre-decode next 2 pages silently
        _ = Task.Run(async () =>
        {
            try
            {
                if (_currentPageIndex + 1 < total) await session.GetOrDecodePageAsync(_currentPageIndex + 1, ct);
                if (_currentPageIndex + 2 < total) await session.GetOrDecodePageAsync(_currentPageIndex + 2, ct);
            }
            catch { }
        }, ct);
    }

    private static Image MakeSingleImageControl(System.Windows.Media.Imaging.BitmapImage bmp, double maxW, double? maxH, Thickness margin)
    {
        var img = new Image
        {
            Source = bmp,
            MaxWidth = maxW,
            Stretch = Stretch.Uniform,
            Margin = margin
        };
        if (maxH.HasValue) img.MaxHeight = maxH.Value;
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    private static string NormalizeThemeKey(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "paper" => "paper",
        "sepia" => "sepia",
        "parchment" => "parchment",
        "cinema" or "amoled" => "cinema",
        "midnight" => "midnight",
        "forest" => "forest",
        "nord" => "nord",
        _ => "espresso"
    };

    private bool IsLightReaderTheme() => NormalizeThemeKey(_novelTheme) is "paper" or "sepia" or "parchment";

    private (string Bg, string Chrome, string Sidebar, string Border, string Fg, string Muted, string Label) GetReaderThemePalette() => NormalizeThemeKey(_novelTheme) switch
    {
        "paper" => ("#F6F3EC", "#EBE5DA", "#EFEAE0", "#D5CCB9", "#24211E", "#6B635B", "Pamuk Kağıt"),
        "sepia" => ("#ECE2CE", "#E1D4BB", "#E5D9C3", "#CBB99B", "#2E251B", "#6D5E4C", "Sepya"),
        "parchment" => ("#F8F1E1", "#EFE4CE", "#F3E9D4", "#D8C8AA", "#34281E", "#7A6855", "Parşömen"),
        "cinema" => ("#0E0E0F", "#151517", "#121214", "#28282C", "#DFDCD6", "#8F8C86", "Sinema"),
        "midnight" => ("#0F172A", "#162033", "#131C2E", "#26344E", "#E2E8F0", "#94A3B8", "Gece Yarısı"),
        "forest" => ("#131D18", "#1A2721", "#16221C", "#2B3E34", "#DCE7DF", "#8FA696", "Orman"),
        "nord" => ("#1E2430", "#262E3D", "#222937", "#364154", "#E5E9F0", "#9AA5B8", "Nord"),
        _ => ("#171514", "#1E1B19", "#1B1917", "#2E2A27", "#E3DDD3", "#9A9086", "Espresso")
    };

    private static string AccentDisplayName(string hex) => (hex ?? "").Trim().ToUpperInvariant() switch
    {
        "#D97706" => "Kehribar",
        "#10B981" => "Zümrüt",
        "#3B82F6" => "Safir",
        "#8B5CF6" => "Ametist",
        "#EC4899" => "Gül",
        _ => "Terakota"
    };

    private void UpdateAccentResources()
    {
        Color acc;
        try { acc = (Color)ColorConverter.ConvertFromString(_accentHex); }
        catch { acc = Color.FromRgb(200, 109, 68); }
        var solid = new SolidColorBrush(acc);
        solid.Freeze();
        var soft = new SolidColorBrush(Color.FromArgb(56, acc.R, acc.G, acc.B));
        soft.Freeze();
        var hover = new SolidColorBrush(Color.FromArgb(170, acc.R, acc.G, acc.B));
        hover.Freeze();

        Resources["FolioAccent"] = solid;
        Resources["FolioAccentSoft"] = soft;
        Resources["FolioAccentHover"] = hover;
        try { _progressBar.Foreground = solid; } catch { }
        try { _zenToast.BorderBrush = solid; } catch { }
        try { _lensBorder.BorderBrush = solid; } catch { }
        try { _thumbScrubPopup.BorderBrush = solid; } catch { }
        try { if (_librarySearchBox != null) _librarySearchBox.CaretBrush = solid; } catch { }
        if (_accentHeaderTb != null)
            _accentHeaderTb.Text = $"VURGU RENGİ  •  {AccentDisplayName(_accentHex).ToUpperInvariant()}";
    }

    private void ApplyAccentColor(string hex, bool showToast = false)
    {
        if (string.IsNullOrWhiteSpace(hex) || !hex.StartsWith('#')) hex = "#C86D44";
        _accentHex = hex;
        _store.AccentColor = hex;
        BookReaderEngine.SaveStore(_store);
        UpdateAccentResources();
        UpdateBookmarkButton();
        SyncAaStudioVisualStates();
        RefreshLibrary();
        if (_welcomeDropZone.Visibility == Visibility.Visible)
            PopulateCoverShelf();
        if (_session?.IsNovel == true && _session.NovelText != null)
            ReRenderNovelPreservingScroll();
        if (showToast) ShowZenToast($"Vurgu rengi: {AccentDisplayName(_accentHex)}");
    }

    private void ApplyReaderTheme(string theme, bool showToast = true)
    {
        _novelTheme = NormalizeThemeKey(theme);
        _store.NovelTheme = _novelTheme;
        if (!string.IsNullOrWhiteSpace(_store.AccentColor)) _accentHex = _store.AccentColor;
        UpdateAccentResources();
        BookReaderEngine.SaveStore(_store);

        var (bg, chrome, sidebar, border, fg, muted, label) = GetReaderThemePalette();
        Background = MakeBrush(bg);
        Foreground = MakeBrush(fg);
        _viewportHost.Background = MakeBrush(bg);
        _welcomeDropZone.Background = MakeBrush(bg);
        _toolbarHost.Background = MakeBrush(chrome);
        _toolbarHost.BorderBrush = MakeBrush(border);
        _bottomBar.Background = MakeBrush(chrome);
        _bottomBar.BorderBrush = MakeBrush(border);
        _libraryPanel.Background = MakeBrush(sidebar);
        _libraryPanel.BorderBrush = MakeBrush(border);
        _splitter.Background = MakeBrush(border);
        _statusLbl.Foreground = MakeBrush(muted);

        bool isLight = IsLightReaderTheme();
        _librarySearchBox.Foreground = MakeBrush(fg);
        _libraryTree.Foreground = MakeBrush(fg);
        if (_libraryHeaderTb != null) _libraryHeaderTb.Foreground = MakeBrush(muted);
        if (_librarySearchHintTb != null) _librarySearchHintTb.Foreground = MakeBrush(muted);
        _searchWrap.Background = MakeBrush(isLight ? "#FFFFFF" : bg);
        _searchWrap.BorderBrush = MakeBrush(border);

        if (_welcomeTitleTb != null) _welcomeTitleTb.Foreground = MakeBrush(fg);
        if (_welcomeSubTb != null) _welcomeSubTb.Foreground = MakeBrush(muted);
        if (_welcomeSectionTb != null) _welcomeSectionTb.Foreground = MakeBrush(muted);
        if (_welcomeDivider != null) _welcomeDivider.Background = MakeBrush(border);

        // Update theme-aware dynamic resources so Light (Paper/Sepia) themes stay crisp on hover, selection, and scrollbars!
        Resources["FolioIconFg"] = MakeBrush(isLight ? "#3B342E" : "#D6CFC6");
        Resources["FolioIconHoverBg"] = MakeBrush(isLight ? "#1F24211E" : "#2A2522");
        Resources["FolioIconHoverFg"] = MakeBrush(isLight ? "#141210" : "#FFFFFF");
        Resources["FolioTreeFg"] = MakeBrush(isLight ? "#2C2824" : "#D6CFC6");
        Resources["FolioTreeSelFg"] = MakeBrush(isLight ? "#1F1B18" : "#FFFFFF");
        Resources["FolioScrollThumb"] = MakeBrush(isLight ? "#55443C34" : "#36E3DDD3");
        _preloadLbl.Foreground = MakeBrush(isLight ? "#4D6B3C" : "#9AA88A");
        if (_shelfSearchBox != null)
        {
            _shelfSearchBox.Background = MakeBrush(isLight ? "#FFFFFF" : "#1D1A18");
            _shelfSearchBox.Foreground = MakeBrush(isLight ? "#1F1B18" : "#EFE9E0");
            _shelfSearchBox.BorderBrush = MakeBrush(isLight ? "#CFC7BA" : "#332E2A");
        }

        foreach (var ib in _chromeIconBtns)
            if (!ReferenceEquals(ib, _bookmarkBtn) && !ReferenceEquals(ib, _favBookBtn))
                ib.ClearValue(Control.ForegroundProperty);
        UpdateBookmarkButton();
        UpdateTopReadingButtons();

        if (_webtoonPageGap > 0) ApplyWebtoonItemGap();
        if (_welcomeDropZone.Visibility == Visibility.Visible) PopulateCoverShelf();
        RefreshLibrary();

        SyncAaStudioVisualStates();
        if (_session?.IsNovel == true && _session.NovelText != null)
            ReRenderNovelPreservingScroll();

        if (showToast) ShowZenToast("Tema: " + label);
    }

    private void ReRenderNovelPreservingScroll()
    {
        if (_session == null) return;
        if (!_session.IsNovel || _session.NovelText == null)
        {
            ShowZenToast("Tipografi ayarları kaydedildi (EPUB/TXT/MD/FB2 kitaplarında uygulanır)");
            return;
        }
        double prevRatio = _singleAndNovelScroll.ScrollableHeight > 0
            ? _singleAndNovelScroll.VerticalOffset / _singleAndNovelScroll.ScrollableHeight
            : 0;
        RenderNovel(_session.NovelText);
        var sessionRef = _session;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!ReferenceEquals(_session, sessionRef)) return;
            if (_singleAndNovelScroll.ScrollableHeight > 0)
                _singleAndNovelScroll.ScrollToVerticalOffset(_singleAndNovelScroll.ScrollableHeight * prevRatio);
        });
    }

    private void RenderNovel(string rawText)
    {
        _singleAndNovelPanel.Children.Clear();
        _novelParagraphBlocks.Clear();
        _lastNovelSearchIndex = -1;

        var (bg, _, _, _, fg, _, _) = GetReaderThemePalette();
        _viewportHost.Background = MakeBrush(bg);

        double baseFont = Math.Clamp(_store.NovelFontSize <= 0 ? 17.5 : _store.NovelFontSize, 12, 30);
        double fontPt = Math.Clamp(baseFont * _zoomScale, 11, 38);
        double cfgW = Math.Clamp(_store.NovelMaxWidth <= 0 ? 740 : _store.NovelMaxWidth, 480, 1080);
        double availW = _viewportHost.ActualWidth > 180 ? _viewportHost.ActualWidth - 48 : cfgW;
        double maxW = Math.Max(320, Math.Min(cfgW, availW));
        double lineMul = Math.Clamp(_store.NovelLineHeight <= 0 ? 1.72 : _store.NovelLineHeight, 1.3, 2.2);
        double paraMul = Math.Clamp(_store.NovelParagraphSpacing <= 0 ? 0.78 : _store.NovelParagraphSpacing, 0.35, 1.6);
        double pagePad = Math.Clamp(_store.NovelPagePadding <= 0 ? 28 : _store.NovelPagePadding, 12, 72);
        var fontWt = string.Equals(_store.NovelFontWeight, "medium", StringComparison.OrdinalIgnoreCase)
            ? FontWeights.Medium : FontWeights.Normal;
        var fgBrush = MakeBrush(fg);
        var ff = new FontFamily(string.IsNullOrWhiteSpace(_store.NovelFontFamily) ? "Georgia, Cambria" : _store.NovelFontFamily);

        var savedHighlights = (_session != null && _store.Highlights.TryGetValue(_session.SourcePath, out var hlList))
            ? hlList
            : null;
        var hlBgBrush = new SolidColorBrush(Color.FromArgb(68, 200, 109, 68));
        hlBgBrush.Freeze();

        var doc = new FlowDocument
        {
            FontFamily = ff,
            FontSize = fontPt,
            FontWeight = fontWt,
            Foreground = fgBrush,
            Background = Brushes.Transparent,
            PageWidth = Math.Max(260, maxW - 8),
            LineHeight = fontPt * lineMul,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            PagePadding = new Thickness(pagePad, 40, pagePad, 84),
            TextAlignment = _store.NovelJustify ? TextAlignment.Justify : TextAlignment.Left
        };

        var paragraphs = rawText.Replace("\r\n", "\n").Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawPara in paragraphs)
        {
            var trimmed = rawPara.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            // Embedded EPUB illustration marker: [[AETHER_IMG:zip/path/to/image.jpg]]
            if (trimmed.StartsWith("[[AETHER_IMG:", StringComparison.Ordinal) && trimmed.EndsWith("]]", StringComparison.Ordinal))
            {
                var imgKey = trimmed["[[AETHER_IMG:".Length..^2];
                if (_session != null && _session.EpubImageBytes.TryGetValue(imgKey, out var imgBytes))
                {
                    var bmp = BookReaderEngine.DecodeFrozenBitmap(imgBytes, decodePixelWidth: 960, autoCrop: false);
                    if (bmp != null)
                    {
                        var imgCtrl = new Image
                        {
                            Source = bmp,
                            MaxWidth = Math.Max(260, maxW - 64),
                            MaxHeight = 680,
                            Stretch = Stretch.Uniform,
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        RenderOptions.SetBitmapScalingMode(imgCtrl, BitmapScalingMode.HighQuality);
                        var frame = new Border
                        {
                            CornerRadius = new CornerRadius(6),
                            ClipToBounds = true,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, 12, 0, 18),
                            Child = imgCtrl
                        };
                        var container = new BlockUIContainer(frame);
                        doc.Blocks.Add(container);
                        _novelParagraphBlocks.Add(new TextBlock { Text = "", Tag = container });
                        continue;
                    }
                }
                _novelParagraphBlocks.Add(new TextBlock { Text = "" });
                continue;
            }

            bool isDivider = trimmed.StartsWith("────");
            var p = new Paragraph
            {
                FontFamily = ff,
                FontSize = fontPt,
                FontWeight = fontWt,
                Foreground = fgBrush,
                LineHeight = fontPt * lineMul,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, 0, 0, Math.Round(fontPt * paraMul)),
                TextIndent = (!isDivider && _store.NovelFirstLineIndent) ? 24 : 0,
                TextAlignment = isDivider ? TextAlignment.Center : (_store.NovelJustify ? TextAlignment.Justify : TextAlignment.Left)
            };

            if (isDivider)
            {
                p.Inlines.Add(new Run(trimmed) { Foreground = MakeBrush("#8E857B") });
            }
            else if (savedHighlights is { Count: > 0 } && savedHighlights.Any(h => !string.IsNullOrEmpty(h.Text) && trimmed.Contains(h.Text, StringComparison.OrdinalIgnoreCase)))
            {
                AppendParagraphWithHighlights(p, trimmed, savedHighlights, hlBgBrush);
            }
            else if (_store.BionicReadingEnabled)
            {
                AppendBionicRuns(p, trimmed, fgBrush);
            }
            else
            {
                p.Inlines.Add(new Run(trimmed));
            }
            doc.Blocks.Add(p);

            // Keep lightweight mirror for Ctrl+F search & TOC jump
            _novelParagraphBlocks.Add(new TextBlock { Text = trimmed, Tag = p });
        }

        var rtb = new RichTextBox
        {
            Document = doc,
            FontFamily = ff,
            FontSize = fontPt,
            FontWeight = fontWt,
            Foreground = fgBrush,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Width = maxW,
            HorizontalAlignment = HorizontalAlignment.Center,
            SelectionBrush = MakeBrush(_accentHex),
            SelectionOpacity = 0.35
        };
        // Forward wheel events so smooth scrolling & Ctrl+Wheel zoom work cleanly over the novel!
        rtb.PreviewMouseWheel += OnSmoothWheelScroll;

        // Editorial Selection Context Menu: Copy, 4-Color Highlight, Highlight + Note, Dictionary/Translate, Read Aloud
        var cm = new ContextMenu();
        var miCopy = new MenuItem { Header = "Kopyala" };
        miCopy.Click += (_, _) => { if (!rtb.Selection.IsEmpty) Clipboard.SetText(rtb.Selection.Text); };

        void SaveHighlightWithColor(string hex, string note)
        {
            if (rtb.Selection.IsEmpty || _session == null) return;
            var rawSel = rtb.Selection.Text.Trim();
            if (string.IsNullOrEmpty(rawSel)) return;
            rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, MakeHighlightFill(hex));
            if (!_store.Highlights.TryGetValue(_session.SourcePath, out var list))
            {
                list = [];
                _store.Highlights[_session.SourcePath] = list;
            }
            // Split multi-paragraph selections into individual lines so every highlighted paragraph persists across reloads!
            var segments = rawSel.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length >= 2)
                .ToList();
            if (segments.Count == 0) segments.Add(rawSel);
            for (int si = 0; si < segments.Count; si++)
            {
                var seg = segments[si];
                var segNote = si == 0 ? note : "";
                var existing = list.FirstOrDefault(x => x.Text.Equals(seg, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.Color = hex;
                    if (!string.IsNullOrWhiteSpace(segNote)) existing.Note = segNote;
                }
                else
                {
                    list.Add(new BookHighlightRecord { Text = seg, Color = hex, Note = segNote, CreatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
                }
            }
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ShowZenToast(string.IsNullOrWhiteSpace(note) ? "Vurgu kaydedildi" : "Vurgu & not kaydedildi");
        }

        var miHlMenu = new MenuItem { Header = "Vurgula (4 Renk)" };
        foreach (var (lbl, hex) in new (string, string)[]
        {
            ("Kehribar (Sıcak)", "#C86D44"),
            ("Nane Yeşili", "#2E9E72"),
            ("Gül Kurusu", "#C94A6A"),
            ("Gök Mavisi", "#3B82C4")
        })
        {
            var hHex = hex;
            var sub = new MenuItem { Header = lbl };
            sub.Click += (_, _) => SaveHighlightWithColor(hHex, "");
            miHlMenu.Items.Add(sub);
        }

        var miHlNote = new MenuItem { Header = "Vurgula & Not Ekle..." };
        miHlNote.Click += (_, _) =>
        {
            if (rtb.Selection.IsEmpty || _session == null) return;
            var note = PromptReadingNote(rtb.Selection.Text.Trim());
            if (note != null) SaveHighlightWithColor("#C86D44", note);
        };

        var miDict = new MenuItem { Header = "Sözlük / Çevir" };
        miDict.Click += (_, _) =>
        {
            var sel = rtb.Selection.Text.Trim();
            if (string.IsNullOrEmpty(sel)) return;
            var url = $"https://translate.google.com/?sl=auto&tl=tr&text={Uri.EscapeDataString(sel)}&op=translate";
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        };
        var miTts = new MenuItem { Header = "Seçili Metni Sesli Oku (TTS)" };
        miTts.Click += (_, _) =>
        {
            var sel = rtb.Selection.Text.Trim();
            if (!string.IsNullOrEmpty(sel)) StartTts(sel);
        };
        cm.Items.Add(miCopy);
        cm.Items.Add(miHlMenu);
        cm.Items.Add(miHlNote);
        cm.Items.Add(miDict);
        cm.Items.Add(new Separator());
        cm.Items.Add(miTts);
        rtb.ContextMenu = cm;

        _singleAndNovelPanel.Children.Add(rtb);

        // Effortless Chapter-End "Next Chapter" Editorial Banner when a next sibling chapter exists
        if (_siblingIndex >= 0 && _siblingIndex + 1 < _siblings.Count)
        {
            var nextName = CleanDisplayName(Path.GetFileNameWithoutExtension(_siblings[_siblingIndex + 1]));
            var nextChBtn = MakeEditorialBtn($"Sonraki Bölüm  →  {nextName}", "Sıradaki bölüme geç (N)");
            nextChBtn.Padding = new Thickness(22, 10, 22, 10);
            nextChBtn.Margin = new Thickness(0, 24, 0, 56);
            nextChBtn.HorizontalAlignment = HorizontalAlignment.Center;
            nextChBtn.Background = MakeBrush("#2B201A");
            nextChBtn.BorderBrush = MakeBrush("#C86D44");
            nextChBtn.Foreground = MakeBrush("#F4DDD0");
            nextChBtn.Click += (_, _) => OpenSibling(+1);
            _singleAndNovelPanel.Children.Add(nextChBtn);
        }

        int wordCount = rawText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        int estMin = Math.Max(1, (int)Math.Ceiling(wordCount / 220.0));
        _statusLbl.Text = $"{_session?.DisplayName}  •  {wordCount:N0} kelime (~{estMin} dk)";
        UpdateBookmarkButton();
    }

    private static Brush MakeHighlightFill(string? hex)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(string.IsNullOrWhiteSpace(hex) ? "#C86D44" : hex);
            return new SolidColorBrush(Color.FromArgb(95, c.R, c.G, c.B));
        }
        catch { return new SolidColorBrush(Color.FromArgb(95, 200, 109, 68)); }
    }

    private string? PromptReadingNote(string quote)
    {
        var dlg = new Window
        {
            Title = "Aether Folio — Okuma Notu Ekle",
            Owner = this,
            Width = 430,
            Height = 230,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = MakeBrush("#171514"),
            Foreground = MakeBrush("#EFE9E0"),
            ResizeMode = ResizeMode.NoResize
        };
        var sp = new StackPanel { Margin = new Thickness(16) };
        var shortQ = quote.Length > 90 ? quote[..89] + "…" : quote;
        sp.Children.Add(new TextBlock
        {
            Text = $"“{shortQ}”",
            FontStyle = FontStyles.Italic,
            Foreground = MakeBrush("#B4ABA0"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });
        var tb = new TextBox
        {
            Height = 76,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Background = MakeBrush("#211E1C"),
            Foreground = MakeBrush("#EFE9E0"),
            CaretBrush = MakeBrush("#C86D44"),
            BorderBrush = MakeBrush("#3D3631"),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12.5
        };
        sp.Children.Add(tb);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = MakeEditorialBtn("İptal", "");
        cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.Click += (_, _) => dlg.DialogResult = false;
        var save = MakeEditorialBtn("Kaydet", "");
        save.Background = MakeBrush("#2D211B");
        save.BorderBrush = MakeBrush("#C86D44");
        save.Click += (_, _) => dlg.DialogResult = true;
        row.Children.Add(cancel);
        row.Children.Add(save);
        sp.Children.Add(row);
        dlg.Content = sp;
        dlg.PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { dlg.DialogResult = false; ke.Handled = true; } };
        dlg.Loaded += (_, _) => tb.Focus();
        return dlg.ShowDialog() == true ? tb.Text.Trim() : null;
    }

    private static void AppendBionicRuns(Paragraph p, string text, Brush? baseFg = null)
    {
        Brush? tailBrush = null;
        if (baseFg is SolidColorBrush scb)
        {
            var c = scb.Color;
            var faded = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * 0.72), c.R, c.G, c.B));
            faded.Freeze();
            tailBrush = faded;
        }
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                int s = i;
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                p.Inlines.Add(new Run(text[s..i]));
            }
            else
            {
                int s = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
                var word = text[s..i];
                int boldLen = word.Length <= 2 ? 1 : Math.Max(2, (int)Math.Ceiling(word.Length * 0.45));
                p.Inlines.Add(new Run(word[..boldLen]) { FontWeight = FontWeights.Bold });
                if (boldLen < word.Length)
                {
                    var tailRun = new Run(word[boldLen..]) { FontWeight = FontWeights.Normal };
                    if (tailBrush != null) tailRun.Foreground = tailBrush;
                    p.Inlines.Add(tailRun);
                }
            }
        }
    }

    private static void AppendParagraphWithHighlights(Paragraph p, string text, List<BookHighlightRecord> highlights, Brush fallbackBg)
    {
        int pos = 0;
        while (pos < text.Length)
        {
            int bestIdx = -1;
            int bestLen = 0;
            BookHighlightRecord? bestRec = null;
            foreach (var h in highlights)
            {
                if (string.IsNullOrWhiteSpace(h.Text) || h.Text.Length < 2) continue;
                int idx = text.IndexOf(h.Text, pos, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0 && (bestIdx < 0 || idx < bestIdx))
                {
                    bestIdx = idx;
                    bestLen = h.Text.Length;
                    bestRec = h;
                }
            }
            if (bestIdx < 0)
            {
                p.Inlines.Add(new Run(text[pos..]));
                break;
            }
            if (bestIdx > pos)
                p.Inlines.Add(new Run(text[pos..bestIdx]));
            var run = new Run(text.Substring(bestIdx, bestLen))
            {
                Background = bestRec != null && !string.IsNullOrWhiteSpace(bestRec.Color)
                    ? MakeHighlightFill(bestRec.Color)
                    : fallbackBg
            };
            if (!string.IsNullOrWhiteSpace(bestRec?.Note))
                run.ToolTip = $"Not: {bestRec.Note}";
            p.Inlines.Add(run);
            pos = bestIdx + bestLen;
        }
    }

    // ═══════════════════════════════════════════════════════════
    // ON-DEMAND ASYNC VIRTUALIZED PAGE PUMP & PRELOADER
    // ═══════════════════════════════════════════════════════════

    private void OnPageContainerRealized(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is BookPageViewModel vm && vm.Image == null)
        {
            var ct = _chapterCts?.Token ?? CancellationToken.None;
            _ = DecodeRangeAsync(vm.Index, Math.Min(_webtoonPages.Count - 1, vm.Index + 4), ct);
        }
    }

    private (int First, int Last) GetRealizedPageRange()
    {
        int first = int.MaxValue;
        int last = -1;
        var gen = _webtoonList.ItemContainerGenerator;
        var sv = _webtoonScrollViewer;
        double vpH = sv != null && sv.ViewportHeight > 0 ? sv.ViewportHeight : 900;

        for (int i = 0; i < _webtoonPages.Count; i++)
        {
            if (gen.ContainerFromIndex(i) is not FrameworkElement container) continue;
            if (sv != null && container.IsVisible)
            {
                try
                {
                    var top = container.TranslatePoint(new Point(0, 0), sv).Y;
                    var bottom = top + container.ActualHeight;
                    if (bottom < -vpH * 1.5 || top > vpH * 2.5) continue;
                }
                catch { }
            }
            if (i < first) first = i;
            if (i > last) last = i;
        }

        if (last < 0)
        {
            int approx = 0;
            if (sv != null && sv.ScrollableHeight > 0)
            {
                double ratio = Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1);
                approx = Math.Clamp((int)Math.Round(ratio * (_webtoonPages.Count - 1)), 0, _webtoonPages.Count - 1);
            }
            return (approx, approx);
        }
        return (first, last);
    }

    private async Task PumpVisiblePagesAsync()
    {
        var session = _session;
        if (session == null || session.IsNovel || _mode != BookReadingMode.Webtoon || _webtoonPages.Count == 0) return;

        var (firstVis, lastVis) = GetRealizedPageRange();
        int from = Math.Max(0, firstVis - 4);
        int to = Math.Min(_webtoonPages.Count - 1, lastVis + 8);
        var ct = _chapterCts?.Token ?? CancellationToken.None;

        await DecodeRangeAsync(from, to, ct);

        // Only release BitmapImage references far outside the actual visible range (never blank visible pages!)
        for (int i = 0; i < _webtoonPages.Count; i++)
        {
            if ((i < firstVis - 30 || i > lastVis + 35) && _webtoonPages[i].Image != null)
                _webtoonPages[i].Image = null;
        }
    }

    private async Task DecodeRangeAsync(int from, int to, CancellationToken ct)
    {
        var session = _session;
        if (session == null || _webtoonPages.Count == 0) return;

        for (int i = from; i <= to; i++)
        {
            if (ct.IsCancellationRequested || !ReferenceEquals(_session, session)) return;
            if (i < 0 || i >= _webtoonPages.Count) continue;
            var vm = _webtoonPages[i];
            if (vm.Image != null) continue;

            BitmapImage? bmp;
            try
            {
                bmp = await session.GetOrDecodePageAsync(i, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                continue;
            }
            if (ct.IsCancellationRequested || !ReferenceEquals(_session, session) || bmp == null) continue;

            if (bmp.PixelWidth > 0)
                vm.AspectRatio = (double)bmp.PixelHeight / bmp.PixelWidth;
            vm.Image = bmp;
        }
    }

    private void StartNextChapterPreload()
    {
        _preloadCts?.Cancel();
        _preloadCts = new CancellationTokenSource();
        var ct = _preloadCts.Token;

        int nextIdx = _siblingIndex + 1;
        if (nextIdx < 0 || nextIdx >= _siblings.Count) return;

        var nextPath = _siblings[nextIdx];
        if (_preloadedNextPath != null && _preloadedNextPath.Equals(nextPath, StringComparison.OrdinalIgnoreCase))
        {
            _preloadLbl.Text = "✓ Sonraki bölüm hazır";
            return;
        }

        _preloadedNext?.Dispose();
        _preloadedNext = null;
        _preloadedNextPath = null;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, ct);
                var pre = await BookReaderEngine.OpenSessionAsync(nextPath, ct);
                if (pre == null || ct.IsCancellationRequested) { pre?.Dispose(); return; }

                int warm = Math.Min(6, pre.PageEntries.Count);
                for (int i = 0; i < warm; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    await pre.GetOrDecodePageAsync(i, ct);
                }

                if (ct.IsCancellationRequested) { pre.Dispose(); return; }
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (ct.IsCancellationRequested) { pre.Dispose(); return; }
                    _preloadedNext?.Dispose();
                    _preloadedNext = pre;
                    _preloadedNextPath = nextPath;
                    _preloadLbl.Text = "✓ Sonraki bölüm hazır";
                });
            }
            catch { }
        }, ct);
    }

    // ═══════════════════════════════════════════════════════════
    // 60/120HZ SMOOTH INERTIAL SCROLL & AUTO-SCROLL
    // ═══════════════════════════════════════════════════════════

    private ScrollViewer? ActiveScrollViewer =>
        (_session?.IsNovel == true || _mode != BookReadingMode.Webtoon)
            ? _singleAndNovelScroll
            : _webtoonScrollViewer;

    private void OnSmoothWheelScroll(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            double step = e.Delta > 0 ? 0.1 : -0.1;
            _zoomSlider.Value = Math.Clamp(_zoomSlider.Value + step, _zoomSlider.Minimum, _zoomSlider.Maximum);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            AdjustAutoScrollSpeed(e.Delta > 0 ? 0.5 : -0.5);
            e.Handled = true;
            return;
        }

        if (_mode != BookReadingMode.Webtoon && _session?.IsNovel != true)
        {
            // Single/Double page mode: allow normal vertical pan if zoomed, otherwise step pages
            var sv = ActiveScrollViewer;
            if (sv != null && sv.ScrollableHeight <= 4)
            {
                StepPage(e.Delta < 0 ? +1 : -1);
                e.Handled = true;
                return;
            }
        }

        // Webtoon Auto-Next Chapter when scrolling past bottom edge
        if (_mode == BookReadingMode.Webtoon && _session?.IsNovel != true && e.Delta < 0 && _webtoonScrollViewer != null && _webtoonScrollViewer.ScrollableHeight > 20)
        {
            if (_webtoonScrollViewer.VerticalOffset >= _webtoonScrollViewer.ScrollableHeight - 6)
            {
                if ((DateTime.UtcNow - _lastBottomPullUtc).TotalSeconds > 1.8) _bottomPullCount = 0;
                _lastBottomPullUtc = DateTime.UtcNow;
                _bottomPullCount++;
                if (_bottomPullCount == 1 && _siblingIndex + 1 < _siblings.Count)
                {
                    ShowZenToast("⏬ Sonraki bölüm için tekrar aşağı kaydırın...");
                }
                else if (_bottomPullCount >= 2 && _siblingIndex + 1 < _siblings.Count)
                {
                    _bottomPullCount = 0;
                    _smoothScrollVelocity = 0;
                    OpenSibling(+1);
                    ShowZenToast("⇥ Sonraki bölüme geçildi");
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                _bottomPullCount = 0;
            }
        }

        // Add inertial velocity (negative delta = scroll down)
        _smoothScrollVelocity += -e.Delta * 1.15;
        EnsureRenderLoopHooked();
        e.Handled = true;
    }

    private void ToggleAutoScroll()
    {
        if (!_autoScrolling && _session == null)
        {
            ShowZenToast("Önce bir kitap veya bölüm açın");
            return;
        }
        _autoScrolling = !_autoScrolling;
        _pagedAutoScrollAccumSec = 0;
        SyncAaStudioVisualStates();
        if (_autoScrolling)
        {
            EnsureRenderLoopHooked();
            ShowZenToast($"Otomatik Kaydırma Açık ({_autoScrollSpeed:0.0}x)");
        }
        else
        {
            ShowZenToast("Otomatik Kaydırma Durduruldu");
        }
    }

    private void AdjustAutoScrollSpeed(double delta)
    {
        SetAutoScrollSpeed(_autoScrollSpeed + delta, showToast: true);
    }

    private void SetAutoScrollSpeed(double newSpeed, bool showToast)
    {
        double clamped = Math.Round(Math.Clamp(newSpeed, 0.5, 10.0) * 2.0) / 2.0;
        if (Math.Abs(_autoScrollSpeed - clamped) < 0.01) return;
        _autoScrollSpeed = clamped;
        _store.AutoScrollSpeed = clamped;
        BookReaderEngine.SaveStore(_store);

        if (Math.Abs(_autoSpeedSlider.Value - clamped) > 0.01)
            _autoSpeedSlider.Value = clamped;
        _autoSpeedLbl.Text = $"{clamped:0.0}x";
        if (_autoScrolling)
            _autoScrollBtn.Content = $"Durdur ({clamped:0.0}x)";
        if (showToast)
            ShowZenToast($"Oto-Kaydırma Hızı: {clamped:0.0}x");
    }

    private void EnsureRenderLoopHooked()
    {
        if (_renderHooked) return;
        _renderHooked = true;
        _lastRenderTick = Environment.TickCount64;
        CompositionTarget.Rendering += OnCompositionRendering;
    }

    private void UnhookRenderLoop()
    {
        if (!_renderHooked) return;
        _renderHooked = false;
        CompositionTarget.Rendering -= OnCompositionRendering;
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp((now - _lastRenderTick) / 1000.0, 0.001, 0.05);
        _lastRenderTick = now;

        var sv = ActiveScrollViewer;
        if (sv == null)
        {
            _smoothScrollVelocity = 0;
            if (!_autoScrolling) UnhookRenderLoop();
            return;
        }

        // In Single/Double Page mode with no vertical overflow, auto-advance pages smoothly on timer!
        if (_autoScrolling && _session is { IsNovel: false } && _mode != BookReadingMode.Webtoon && sv.ScrollableHeight <= 4)
        {
            double pageIntervalSec = Math.Clamp(12.0 - (_autoScrollSpeed * 0.95), 1.5, 11.5);
            _pagedAutoScrollAccumSec += dt;
            if (_pagedAutoScrollAccumSec >= pageIntervalSec)
            {
                _pagedAutoScrollAccumSec = 0;
                int before = _currentPageIndex;
                StepPage(+1);
                if (_currentPageIndex == before)
                    ToggleAutoScroll();
            }
            return;
        }

        double deltaPx = 0;
        if (Math.Abs(_smoothScrollVelocity) > 0.8)
        {
            double step = _smoothScrollVelocity * Math.Min(1.0, dt * 13.5);
            deltaPx += step;
            _smoothScrollVelocity -= step;
            if (Math.Abs(_smoothScrollVelocity) < 0.8) _smoothScrollVelocity = 0;
        }

        if (_autoScrolling)
        {
            double pxPerSec = 22.0 + (_autoScrollSpeed * 44.0);
            deltaPx += pxPerSec * dt;
        }

        if (Math.Abs(deltaPx) > 0.05)
        {
            double target = Math.Clamp(sv.VerticalOffset + deltaPx, 0, sv.ScrollableHeight);
            sv.ScrollToVerticalOffset(target);
            if (_autoScrolling && sv.ScrollableHeight > 0 && target >= sv.ScrollableHeight - 1)
                ToggleAutoScroll();
        }
        else if (!_autoScrolling && Math.Abs(_smoothScrollVelocity) <= 0.8)
        {
            UnhookRenderLoop();
        }
    }

    // ═══════════════════════════════════════════════════════════
    // SCROLL / ZOOM / MODE / FOCUS / KEYBOARD HANDLERS
    // ═══════════════════════════════════════════════════════════

    private void OnWebtoonScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_session == null || _session.IsNovel || _mode != BookReadingMode.Webtoon) return;
        UpdateWebtoonStatus();
        _decodeDebounceTimer.Stop();
        _decodeDebounceTimer.Start();
        if (!_suppressProgressSave)
        {
            _progressSaveTimer.Stop();
            _progressSaveTimer.Start();
        }
    }

    private void OnSingleOrNovelScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_session == null || !_session.IsNovel) return;
        if (_singleAndNovelScroll.ScrollableHeight > 0)
        {
            int pct = (int)Math.Round(Math.Clamp(_singleAndNovelScroll.VerticalOffset / _singleAndNovelScroll.ScrollableHeight, 0, 1) * 100);
            _progressBar.Value = pct;
        }
        if (!_suppressProgressSave)
        {
            _progressSaveTimer.Stop();
            _progressSaveTimer.Start();
        }
    }

    private void UpdateWebtoonStatus()
    {
        if (_session == null || _webtoonPages.Count == 0) return;
        var sv = _webtoonScrollViewer;
        double ratio = (sv != null && sv.ScrollableHeight > 0)
            ? Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1)
            : 0;
        int approx = Math.Clamp((int)Math.Round(ratio * (_webtoonPages.Count - 1)) + 1, 1, _webtoonPages.Count);
        _currentPageIndex = approx - 1;
        RecordPageRead(_currentPageIndex);
        int pct = (int)Math.Round(ratio * 100);
        _progressBar.Value = pct;
        _statusLbl.Text = $"{_session.DisplayName}  •  Sayfa {approx} / {_webtoonPages.Count} (Webtoon • %{pct})";
    }

    private double ComputeTargetPageWidth()
    {
        double vpW = _viewportHost.ActualWidth > 120 ? _viewportHost.ActualWidth - 40 : 920;
        double baseW = _imageFitMode == "width"
            ? Math.Max(360, vpW * 0.94)
            : Math.Min(920, Math.Max(360, vpW));
        return Math.Max(260, baseW * _zoomScale);
    }

    private void SetZoomImmediate(double newScale)
    {
        _zoomScale = Math.Clamp(newScale, 0.4, 2.0);
        _suppressZoomEvent = true;
        _zoomSlider.Value = _zoomScale;
        _suppressZoomEvent = false;
        _zoomLbl.Text = $"%{(int)Math.Round(_zoomScale * 100)}";
        ApplyZoomCommit();
    }

    private void OnZoomSliderChanged(double newScale)
    {
        _zoomScale = Math.Clamp(newScale, 0.4, 2.0);
        _zoomLbl.Text = $"%{(int)Math.Round(_zoomScale * 100)}";
        _zoomApplyTimer.Stop();
        _zoomApplyTimer.Start();
    }

    private void ApplyZoomCommit()
    {
        _store.PreferredZoom = Math.Round(_zoomScale, 3);
        BookReaderEngine.SaveStore(_store);
        ReflowCurrentViewport();
    }

    private void ReflowCurrentViewport()
    {
        if (_session == null) return;
        if (_session.IsNovel)
        {
            ReRenderNovelPreservingScroll();
            return;
        }

        double targetW = ComputeTargetPageWidth();
        if (_mode == BookReadingMode.Webtoon)
        {
            var sv = _webtoonScrollViewer;
            double prevRatio = (sv != null && sv.ScrollableHeight > 0)
                ? Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1)
                : 0;
            foreach (var vm in _webtoonPages) vm.DisplayWidth = targetW;
            if (sv != null && prevRatio > 0.001)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    if (_webtoonScrollViewer != null && _webtoonScrollViewer.ScrollableHeight > 0)
                        _webtoonScrollViewer.ScrollToVerticalOffset(_webtoonScrollViewer.ScrollableHeight * prevRatio);
                });
            }
        }
        else
        {
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        }
    }

    private void CycleReadingMode()
    {
        var next = _mode switch
        {
            BookReadingMode.Webtoon => BookReadingMode.SinglePage,
            BookReadingMode.SinglePage => BookReadingMode.DoublePage,
            _ => BookReadingMode.Webtoon
        };
        SwitchReadingMode(next);
    }

    private void SwitchReadingMode(BookReadingMode newMode)
    {
        HideLensZoom();
        if (_mode == newMode)
        {
            SyncAaStudioVisualStates();
            return;
        }
        // Snapshot current page before switching
        int keepPage = _currentPageIndex;
        if (_session != null && !_session.IsNovel && _mode == BookReadingMode.Webtoon && _webtoonPages.Count > 0 && _webtoonScrollViewer is { ScrollableHeight: > 0 } wsv)
        {
            double r = Math.Clamp(wsv.VerticalOffset / wsv.ScrollableHeight, 0, 1);
            keepPage = Math.Clamp((int)Math.Round(r * (_webtoonPages.Count - 1)), 0, _webtoonPages.Count - 1);
        }

        _mode = newMode;
        _store.PreferredMode = _mode.ToString();
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();

        if (_session != null && !_session.IsNovel)
        {
            _currentPageIndex = Math.Clamp(keepPage, 0, Math.Max(0, _session.PageEntries.Count - 1));
            double ratio = _session.PageEntries.Count > 1
                ? (double)_currentPageIndex / (_session.PageEntries.Count - 1)
                : 0;
            var syntheticSaved = new BookProgressRecord { Page = _currentPageIndex, ScrollRatio = ratio };
            _ = RenderCurrentImageModeAsync(startFromTop: false, saved: syntheticSaved, ct: _chapterCts?.Token ?? CancellationToken.None, preserveEndPosition: true);
        }
        ShowZenToast($"Okuma Modu: {ModeButtonText(_mode)}");
    }

    private void ToggleMangaRtl()
    {
        _mangaRtl = !_mangaRtl;
        _store.MangaRtl = _mangaRtl;
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        if (_session != null && !_session.IsNovel && _mode == BookReadingMode.DoublePage)
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        ShowZenToast(_mangaRtl ? "Manga Okuma Yönü: Sağdan Sola (RTL)" : "Okuma Yönü: Soldan Sağa (LTR)");
    }

    private void ToggleCoverOffset()
    {
        _coverOffset = !_coverOffset;
        _store.CoverPageOffset = _coverOffset;
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        if (_session != null && !_session.IsNovel && _mode == BookReadingMode.DoublePage)
        {
            if (_coverOffset && _currentPageIndex > 0 && _currentPageIndex % 2 == 0) _currentPageIndex--;
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        }
        ShowZenToast(_coverOffset ? "Kapak: 1. Sayfa Tek (2-3, 4-5)" : "Kapak: Standart Çift (1-2, 3-4)");
    }

    private void CycleImageFitMode()
    {
        _imageFitMode = _imageFitMode switch
        {
            "width" => "contain",
            "contain" => "original",
            _ => "width"
        };
        _store.ImageFitMode = _imageFitMode;
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        ReflowCurrentViewport();
        ShowZenToast($"Sığdırma: {FitModeLabel(_imageFitMode)}");
    }

    private static string FitModeLabel(string f) => f switch
    {
        "contain" => "Ekrana Sığdır",
        "original" => "Orijinal (1:1)",
        _ => "Genişliğe Sığdır"
    };

    private void ToggleWebtoonPageGap()
    {
        _webtoonPageGap = _webtoonPageGap switch
        {
            0 => 6,
            6 => 12,
            12 => 20,
            _ => 0
        };
        _store.WebtoonPageGap = _webtoonPageGap;
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        ApplyWebtoonItemGap();
        ShowZenToast(_webtoonPageGap == 0 ? "Sayfa Boşluğu: 0px (Kesintisiz)" : $"Sayfa Boşluğu: {_webtoonPageGap}px");
    }

    private void ApplyWebtoonItemGap()
    {
        var itemBorder = new FrameworkElementFactory(typeof(Border));
        itemBorder.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        itemBorder.SetBinding(FrameworkElement.MinHeightProperty, new Binding(nameof(BookPageViewModel.PlaceholderHeight)));
        itemBorder.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(BookPageViewModel.DisplayWidth)));
        itemBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        itemBorder.SetValue(Border.BorderThicknessProperty, _store.ImagePageBorder ? new Thickness(1) : new Thickness(0));
        itemBorder.SetValue(Border.BorderBrushProperty, MakeBrush(IsLightReaderTheme() ? "#C8BFA8" : "#3A342F"));
        itemBorder.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        itemBorder.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        itemBorder.SetValue(FrameworkElement.MarginProperty, _webtoonPageGap == 0 ? new Thickness(0, 0, 0, -1) : new Thickness(0, 0, 0, _webtoonPageGap));
        itemBorder.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnPageContainerRealized));

        var imgFactory = new FrameworkElementFactory(typeof(Image));
        imgFactory.SetBinding(Image.SourceProperty, new Binding(nameof(BookPageViewModel.Image)));
        imgFactory.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(BookPageViewModel.DisplayWidth)));
        imgFactory.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(BookPageViewModel.ExactRenderHeight)));
        imgFactory.SetValue(Image.StretchProperty, Stretch.Fill);
        imgFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        imgFactory.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        imgFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        imgFactory.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
        imgFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        itemBorder.AppendChild(imgFactory);

        _webtoonList.ItemTemplate = new DataTemplate(typeof(BookPageViewModel)) { VisualTree = itemBorder };
    }

    private void CycleEyeCareFilter()
    {
        var next = _eyeCareFilter switch
        {
            "none" => "sepia",
            "sepia" => "dim",
            "dim" => "amber",
            "amber" => "nightwarm",
            _ => "none"
        };
        SetEyeCareFilter(next);
    }

    private void SetEyeCareFilter(string filter)
    {
        _eyeCareFilter = filter;
        _store.EyeCareFilter = _eyeCareFilter;
        BookReaderEngine.SaveStore(_store);
        ApplyEyeCareOverlay();
        SyncAaStudioVisualStates();
        ShowZenToast($"Göz Koruma: {EyeCareButtonText(_eyeCareFilter)}");
    }

    private static string EyeCareButtonText(string f) => f switch
    {
        "sepia" => "Sepya",
        "dim" => "Kısık",
        "amber" => "Kehribar",
        "nightwarm" => "Gece Sıcak",
        _ => "Normal"
    };

    private void ApplyEyeCareOverlay()
    {
        switch (_eyeCareFilter)
        {
            case "sepia":
                _eyeCareOverlay.Background = new SolidColorBrush(Color.FromArgb(46, 217, 160, 91));
                _eyeCareOverlay.Visibility = Visibility.Visible;
                break;
            case "dim":
                _eyeCareOverlay.Background = new SolidColorBrush(Color.FromArgb(88, 5, 8, 16));
                _eyeCareOverlay.Visibility = Visibility.Visible;
                break;
            case "amber":
                _eyeCareOverlay.Background = new SolidColorBrush(Color.FromArgb(52, 245, 130, 32));
                _eyeCareOverlay.Visibility = Visibility.Visible;
                break;
            case "nightwarm":
                _eyeCareOverlay.Background = new SolidColorBrush(Color.FromArgb(72, 234, 88, 12));
                _eyeCareOverlay.Visibility = Visibility.Visible;
                break;
            default:
                _eyeCareOverlay.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private static string ModeButtonText(BookReadingMode mode) => mode switch
    {
        BookReadingMode.Webtoon => "Webtoon",
        BookReadingMode.SinglePage => "Tek Sayfa",
        BookReadingMode.DoublePage => "Çift Sayfa",
        _ => "Webtoon"
    };

    private void ReturnToLibraryHome()
    {
        CloseAaPopover();
        HideLensZoom();
        HideThumbScrubPopup();
        StopTts();
        if (_autoScrolling) ToggleAutoScroll();
        SaveCurrentProgress();
        _chapterCts?.Cancel();
        _preloadCts?.Cancel();
        _session?.Dispose();
        _session = null;
        _preloadedNext?.Dispose();
        _preloadedNext = null;
        _preloadedNextPath = null;
        _siblings.Clear();
        _siblingIndex = -1;
        _webtoonPages.Clear();
        _singleAndNovelPanel.Children.Clear();
        _webtoonList.Visibility = Visibility.Collapsed;
        _singleAndNovelScroll.Visibility = Visibility.Collapsed;
        _prevChBtn.Visibility = Visibility.Collapsed;
        _chapterCombo.Visibility = Visibility.Collapsed;
        _nextChBtn.Visibility = Visibility.Collapsed;
        _prevPageBtn.Visibility = Visibility.Collapsed;
        _nextPageBtn.Visibility = Visibility.Collapsed;
        UpdateTopReadingButtons();
        _preloadLbl.Text = "";
        _progressBar.Value = 0;
        _statusLbl.Text = "Aether Folio hazır — Bir kitap veya seri seçin.";
        Title = "Aether Folio";
        _welcomeDropZone.Visibility = Visibility.Visible;
        PopulateCoverShelf();
        RefreshLibrary();
        UpdateBookmarkButton();
        SyncAaStudioVisualStates();
    }

    private void OnPagedViewportClick(object sender, MouseButtonEventArgs e)
    {
        if (_suppressNextPagedClick)
        {
            _suppressNextPagedClick = false;
            return;
        }
        if (_lensActive) return;
        if (_session == null || _session.IsNovel || _mode == BookReadingMode.Webtoon) return;
        if (_aaBackdrop.Visibility == Visibility.Visible) return;
        double x = e.GetPosition(_viewportHost).X;
        double w = _viewportHost.ActualWidth;
        if (w <= 100) return;
        if (x < w * 0.22)
        {
            StepPage(_mode == BookReadingMode.DoublePage && _mangaRtl ? +1 : -1);
            e.Handled = true;
        }
        else if (x > w * 0.78)
        {
            StepPage(_mode == BookReadingMode.DoublePage && _mangaRtl ? -1 : +1);
            e.Handled = true;
        }
    }

    private void OnReaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            if (_session is { IsNovel: false } && _mode != BookReadingMode.Webtoon) StepPage(-1);
            else OpenSibling(-1);
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.XButton2)
        {
            if (_session is { IsNovel: false } && _mode != BookReadingMode.Webtoon) StepPage(+1);
            else OpenSibling(+1);
            e.Handled = true;
        }
    }

    private void UpdatePageNavVisibility()
    {
        bool paged = _session != null && !_session.IsNovel && _mode != BookReadingMode.Webtoon;
        _prevPageBtn.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        _nextPageBtn.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        UpdateBookmarkButton();
        if (paged && _session != null)
        {
            int step = (_mode == BookReadingMode.DoublePage && !(_coverOffset && _currentPageIndex == 0)) ? 2 : 1;
            _prevPageBtn.IsEnabled = _currentPageIndex > 0;
            _nextPageBtn.IsEnabled = _currentPageIndex + step < _session.PageEntries.Count;
        }
    }

    private void StepPage(int delta)
    {
        if (_session == null || _session.IsNovel || _mode == BookReadingMode.Webtoon) return;
        int total = _session.PageEntries.Count;
        int next;
        if (_mode == BookReadingMode.DoublePage)
        {
            if (delta > 0)
            {
                int step = (_coverOffset && _currentPageIndex == 0) ? 1 : 2;
                if (_currentPageIndex + step >= total) return;
                next = _currentPageIndex + step;
            }
            else
            {
                next = (_coverOffset && _currentPageIndex <= 1) ? 0 : _currentPageIndex - 2;
            }
        }
        else
        {
            next = _currentPageIndex + delta;
        }
        next = Math.Clamp(next, 0, Math.Max(0, total - 1));
        if (next == _currentPageIndex) return;
        _currentPageIndex = next;
        RecordPageRead(_currentPageIndex);
        _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        SaveCurrentProgress();
    }

    private void OpenSibling(int delta)
    {
        int next = _siblingIndex + delta;
        if (next >= 0 && next < _siblings.Count)
            _ = OpenResolvedChapterAsync(_siblings[next], explicitSiblings: _siblings, startFromTop: true);
    }

    private void SyncChapterCombo()
    {
        _suppressChapterCombo = true;
        _chapterCombo.Items.Clear();
        foreach (var ch in _siblings)
            _chapterCombo.Items.Add(Path.GetFileNameWithoutExtension(ch));
        if (_siblingIndex >= 0 && _siblingIndex < _chapterCombo.Items.Count)
            _chapterCombo.SelectedIndex = _siblingIndex;
        _suppressChapterCombo = false;

        _prevChBtn.IsEnabled = _siblingIndex > 0;
        _nextChBtn.IsEnabled = _siblingIndex >= 0 && _siblingIndex + 1 < _siblings.Count;
    }

    private void ToggleLibrarySidebar()
    {
        SetLibraryVisible(!_libToggleBtn.IsChecked);
    }

    private void SetLibraryVisible(bool visible)
    {
        if (!visible && _libCol.Width.IsAbsolute && _libCol.Width.Value >= 140)
            _savedLibWidth = _libCol.Width.Value;
        _libToggleBtn.IsChecked = visible;
        _libraryPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _libCol.Width = visible ? new GridLength(_savedLibWidth) : new GridLength(0);
        _splitterCol.Width = visible ? new GridLength(1) : new GridLength(0);
    }

    private void ToggleFocusMode()
    {
        _focusMode = !_focusMode;
        if (_focusMode)
        {
            _preFocusWindowState = WindowState;
            _preFocusLibVisible = _libToggleBtn.IsChecked;
            _toolbarHost.Visibility = Visibility.Collapsed;
            _bottomBar.Visibility = Visibility.Collapsed;
            SetLibraryVisible(false);
            if (_webtoonScrollViewer != null) _webtoonScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _singleAndNovelScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            ShowZenToast("Odak Okuma Modu  •  Çıkmak için ESC  •  Bölüm: [ / ] veya Ctrl+←/→");
        }
        else
        {
            HideZenToast();
            _toolbarHost.Visibility = Visibility.Visible;
            _bottomBar.Visibility = Visibility.Visible;
            SetLibraryVisible(_preFocusLibVisible);
            if (_webtoonScrollViewer != null) _webtoonScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _singleAndNovelScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _preFocusWindowState;
        }
    }

    private void ShowZenToast(string message)
    {
        _zenToastText.Text = message;
        _zenToast.Visibility = Visibility.Visible;
        _zenToast.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)));
        _zenToastTimer.Stop();
        _zenToastTimer.Start();
    }

    private void HideZenToast()
    {
        var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220));
        anim.Completed += (_, _) => { if (_zenToast.Opacity <= 0.05) _zenToast.Visibility = Visibility.Collapsed; };
        _zenToast.BeginAnimation(OpacityProperty, anim);
    }

    private void OnReaderKeyDown(object sender, KeyEventArgs e)
    {
        // Allow Escape to close Ctrl+F inline search bar even when _inlineSearchBox is focused!
        if (e.Key == Key.Escape && _inlineSearchBar.Visibility == Visibility.Visible)
        {
            ToggleInlineSearchBar(open: false);
            Keyboard.ClearFocus();
            e.Handled = true;
            return;
        }
        // Don't hijack typing inside library search box
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape) { Keyboard.ClearFocus(); e.Handled = true; }
            return;
        }

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (ctrl)
        {
            if (e.Key == Key.O && shift) { PickAndOpenFolder(); e.Handled = true; }
            else if (e.Key == Key.O) { PickAndOpenFile(); e.Handled = true; }
            else if (e.Key == Key.D) { ToggleCurrentBookmark(); e.Handled = true; }
            else if (e.Key == Key.G) { ShowGoToPageDialog(); e.Handled = true; }
            else if (e.Key == Key.F) { ShowNovelSearchDialog(); e.Handled = true; }
            else if (e.Key == Key.Right) { OpenSibling(+1); e.Handled = true; }
            else if (e.Key == Key.Left) { OpenSibling(-1); e.Handled = true; }
            else if (e.Key == Key.OemPlus || e.Key == Key.Add) { _zoomSlider.Value = Math.Min(2.0, _zoomSlider.Value + 0.1); e.Handled = true; }
            else if (e.Key == Key.OemMinus || e.Key == Key.Subtract) { _zoomSlider.Value = Math.Max(0.4, _zoomSlider.Value - 0.1); e.Handled = true; }
            else if (e.Key == Key.D0 || e.Key == Key.NumPad0) { _zoomSlider.Value = 1.0; e.Handled = true; }
            else if (e.Key == Key.R) { RefreshLibrary(); e.Handled = true; }
            return;
        }

        if (shift && e.Key == Key.Up) { AdjustAutoScrollSpeed(+0.5); e.Handled = true; return; }
        if (shift && e.Key == Key.Down) { AdjustAutoScrollSpeed(-0.5); e.Handled = true; return; }

        switch (e.Key)
        {
            case Key.Z:
            case Key.F11:
            case Key.F:
                ToggleFocusMode();
                e.Handled = true;
                break;
            case Key.Escape when _lensActive:
                HideLensZoom();
                e.Handled = true;
                break;
            case Key.Escape when _aaBackdrop.Visibility == Visibility.Visible:
                CloseAaPopover();
                e.Handled = true;
                break;
            case Key.Escape when _focusMode:
                ToggleFocusMode();
                e.Handled = true;
                break;
            case Key.M:
                CycleReadingMode();
                e.Handled = true;
                break;
            case Key.E:
                CycleEyeCareFilter();
                e.Handled = true;
                break;
            case Key.G:
                ShowGoToPageDialog();
                e.Handled = true;
                break;
            case Key.R:
                if (_mode == BookReadingMode.DoublePage) { ToggleMangaRtl(); e.Handled = true; }
                break;
            case Key.B:
                if (!_focusMode) ToggleLibrarySidebar();
                e.Handled = true;
                break;
            case Key.A:
                ToggleAutoScroll();
                e.Handled = true;
                break;
            case Key.OemCloseBrackets:
            case Key.N:
                OpenSibling(+1);
                e.Handled = true;
                break;
            case Key.OemOpenBrackets:
            case Key.P:
                OpenSibling(-1);
                e.Handled = true;
                break;
            case Key.F5:
                RefreshLibrary();
                e.Handled = true;
                break;
            case Key.F1:
            case Key.H:
                ShowShortcutsDialog();
                e.Handled = true;
                break;
            case Key.OemQuestion when shift:
                ShowShortcutsDialog();
                e.Handled = true;
                break;
            case Key.Home:
                if (_mode != BookReadingMode.Webtoon && _session is { IsNovel: false, PageEntries.Count: > 0 })
                    JumpToPageOrRatio(0, null);
                else
                    ActiveScrollViewer?.ScrollToVerticalOffset(0);
                e.Handled = true;
                break;
            case Key.End:
                if (_mode != BookReadingMode.Webtoon && _session is { IsNovel: false, PageEntries.Count: > 0 })
                    JumpToPageOrRatio(_session.PageEntries.Count - 1, null);
                else if (ActiveScrollViewer is { } endSv)
                    endSv.ScrollToVerticalOffset(endSv.ScrollableHeight);
                e.Handled = true;
                break;
            case Key.Down:
            case Key.S:
            case Key.J:
                _smoothScrollVelocity += 320;
                EnsureRenderLoopHooked();
                e.Handled = true;
                break;
            case Key.Up:
            case Key.W:
            case Key.K:
                _smoothScrollVelocity -= 320;
                EnsureRenderLoopHooked();
                e.Handled = true;
                break;
            case Key.Space:
            case Key.PageDown:
                if (_mode != BookReadingMode.Webtoon && _session?.IsNovel != true)
                    StepPage(shift ? -1 : +1);
                else
                {
                    _smoothScrollVelocity += (shift ? -1 : 1) * Math.Max(420, _viewportHost.ActualHeight * 0.78);
                    EnsureRenderLoopHooked();
                }
                e.Handled = true;
                break;
            case Key.PageUp:
                if (_mode != BookReadingMode.Webtoon && _session?.IsNovel != true)
                    StepPage(-1);
                else
                {
                    _smoothScrollVelocity -= Math.Max(420, _viewportHost.ActualHeight * 0.78);
                    EnsureRenderLoopHooked();
                }
                e.Handled = true;
                break;
            case Key.Right:
            case Key.D:
                if (_mode != BookReadingMode.Webtoon && _session?.IsNovel != true)
                {
                    StepPage(_mode == BookReadingMode.DoublePage && _mangaRtl ? -1 : +1);
                    e.Handled = true;
                }
                break;
            case Key.Left:
                if (_mode != BookReadingMode.Webtoon && _session?.IsNovel != true)
                {
                    StepPage(_mode == BookReadingMode.DoublePage && _mangaRtl ? +1 : -1);
                    e.Handled = true;
                }
                break;
        }
    }

    // ═══════════════════════════════════════════════════════════
    // LIBRARY TREE, PROGRESS & SHORTCUTS DIALOG
    // ═══════════════════════════════════════════════════════════

    private void RefreshLibrary()
    {
        _libraryTree.Items.Clear();
        UpdateResumeButton();
        string? filter = _librarySearchBox.Text?.Trim();

        // 1. Recently Read (Son Okunanlar)
        if (string.IsNullOrWhiteSpace(filter))
        {
            var recent = _store.Books
                .Where(kv => File.Exists(kv.Key) || Directory.Exists(kv.Key))
                .OrderByDescending(kv => kv.Value.UpdatedAtUnix)
                .Take(8)
                .ToList();

            if (recent.Count > 0)
            {
                var (_, _, _, _, themeFg, _, _) = GetReaderThemePalette();
                var recentRoot = new TreeViewItem
                {
                    Header = $"Son Okunanlar ({recent.Count})",
                    FontWeight = FontWeights.SemiBold,
                    IsExpanded = true
                };
                recentRoot.SetResourceReference(Control.ForegroundProperty, "FolioAccent");
                var recItemFg = MakeBrush(themeFg);
                foreach (var kv in recent)
                {
                    var itemPath = kv.Key;
                    string badge = BookReaderEngine.FormatProgressBadge(_store, itemPath);
                    string name = CleanDisplayName(Path.GetFileNameWithoutExtension(itemPath));
                    if (string.IsNullOrWhiteSpace(name)) name = CleanDisplayName(Path.GetFileName(itemPath));
                    var rItem = new TreeViewItem
                    {
                        Header = $"{name}{badge}",
                        Tag = itemPath,
                        ToolTip = itemPath,
                        Foreground = recItemFg,
                        FontWeight = FontWeights.Normal
                    };
                    rItem.MouseLeftButtonUp += (_, me) =>
                    {
                        if (rItem.IsSelected && (_session == null || !_session.SourcePath.Equals(itemPath, StringComparison.OrdinalIgnoreCase)))
                        {
                            _ = OpenSourceAsync(itemPath);
                            me.Handled = true;
                        }
                    };
                    recentRoot.Items.Add(rItem);
                }
                _libraryTree.Items.Add(recentRoot);
            }
        }

        // 2. Category & Custom Roots
        int totalItems = 0;
        foreach (var (label, dir) in BookReaderEngine.CollectLibraryRoots(_store))
        {
            var model = new LibraryNodeItem { Label = label, FullPath = dir };
            int count = BookReaderEngine.PopulateFolderTree(dir, model, _store, filter);
            if (count > 0)
            {
                model.Label = $"{label} ({count})";
                _libraryTree.Items.Add(BuildTreeViewItem(model, expand: true));
                totalItems += count;
            }
        }

        if (totalItems == 0)
        {
            _libraryTree.Items.Add(new TreeViewItem
            {
                Header = string.IsNullOrWhiteSpace(filter)
                    ? "Henüz CBZ / Novel bulunamadı"
                    : "Aramayla eşleşen kitap yok",
                Foreground = MakeBrush("#64748B")
            });
        }
    }

    private TreeViewItem BuildTreeViewItem(LibraryNodeItem node, bool expand)
    {
        var (_, _, _, _, themeFg, themeMuted, _) = GetReaderThemePalette();
        var tvi = new TreeViewItem
        {
            Header = node.Label,
            Tag = node.IsReadable ? node.FullPath : null,
            ToolTip = node.FullPath,
            Foreground = node.IsReadable ? MakeBrush(themeFg) : MakeBrush(themeMuted),
            FontWeight = node.IsReadable ? FontWeights.Normal : FontWeights.SemiBold,
            IsExpanded = expand
        };
        if (node.IsReadable && !string.IsNullOrWhiteSpace(node.FullPath))
        {
            var openPath = node.FullPath;
            tvi.MouseLeftButtonUp += (_, me) =>
            {
                if (tvi.IsSelected && (_session == null || !_session.SourcePath.Equals(openPath, StringComparison.OrdinalIgnoreCase)))
                {
                    _ = OpenSourceAsync(openPath);
                    me.Handled = true;
                }
            };
        }
        if (!string.IsNullOrWhiteSpace(node.FullPath))
        {
            var path = node.FullPath;
            var cm = new ContextMenu();
            if (node.IsReadable)
            {
                var mOpen = new MenuItem { Header = "Aç" };
                mOpen.Click += (_, _) => _ = OpenSourceAsync(path);
                cm.Items.Add(mOpen);

                var mDone = new MenuItem { Header = "Okundu İşaretle (%100)" };
                mDone.Click += (_, _) =>
                {
                    _store.Books[path] = new BookProgressRecord { Percent = 100, ScrollRatio = 1.0, UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                    BookReaderEngine.SaveStore(_store);
                    RefreshLibrary();
                };
                cm.Items.Add(mDone);

                var mReset = new MenuItem { Header = "İlerlemeyi Sıfırla (%0)" };
                mReset.Click += (_, _) =>
                {
                    _store.Books.Remove(path);
                    BookReaderEngine.SaveStore(_store);
                    RefreshLibrary();
                };
                cm.Items.Add(mReset);
                cm.Items.Add(new Separator());
            }
            var mExplorer = new MenuItem { Header = "Klasörde Göster (Explorer)" };
            mExplorer.Click += (_, _) =>
            {
                try
                {
                    if (File.Exists(path))
                        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
                    else if (Directory.Exists(path))
                        System.Diagnostics.Process.Start("explorer.exe", $"\"{path}\"");
                }
                catch { }
            };
            cm.Items.Add(mExplorer);
            tvi.ContextMenu = cm;
        }
        foreach (var child in node.Children)
            tvi.Items.Add(BuildTreeViewItem(child, expand: !string.IsNullOrWhiteSpace(_librarySearchBox.Text)));
        return tvi;
    }

    private void UpdateResumeButton()
    {
        var last = _store.LastOpened;
        if (!string.IsNullOrWhiteSpace(last) && (File.Exists(last) || Directory.Exists(last)))
        {
            string stem = Path.GetFileNameWithoutExtension(last);
            if (string.IsNullOrWhiteSpace(stem)) stem = Path.GetFileName(last);
            if (stem.Length > 20) stem = stem[..20] + "…";
            int pct = _store.Books.TryGetValue(last, out var rec) ? rec.Percent : 0;
            _resumeBtn.Content = pct > 0 ? $"Devam: {stem} (%{pct})" : $"Devam: {stem}";
            _resumeBtn.ToolTip = $"Kaldığın yerden devam et: {last}";
            _resumeBtn.Visibility = Visibility.Visible;
        }
        else
        {
            _resumeBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void ResumeLastReading()
    {
        var last = _store.LastOpened;
        if (!string.IsNullOrWhiteSpace(last) && (File.Exists(last) || Directory.Exists(last)))
            _ = OpenSourceAsync(last);
    }

    private void SaveCurrentProgress()
    {
        if (_session == null || _suppressProgressSave) return;

        double ratio = 0;
        int pct = 0;
        int total = _session.PageEntries.Count;

        if (_session.IsNovel || _mode == BookReadingMode.Webtoon)
        {
            var sv = ActiveScrollViewer;
            if (sv != null && sv.ScrollableHeight > 0)
            {
                ratio = Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1);
                pct = (int)Math.Round(ratio * 100);
            }
            else
            {
                // Single-screen chapter / short novel that fits without scrolling is 100% visible
                ratio = 1.0;
                pct = 100;
            }
        }
        else if (total > 0)
        {
            bool hasSecondPage = _mode == BookReadingMode.DoublePage && !(_coverOffset && _currentPageIndex == 0) && (_currentPageIndex + 1 < total);
            double furthestVisible = hasSecondPage ? (_currentPageIndex + 2.0) : (_currentPageIndex + 1.0);
            ratio = total > 1 ? Math.Clamp((furthestVisible - 1.0) / (total - 1), 0, 1) : 1.0;
            pct = (int)Math.Round((furthestVisible / total) * 100);
        }

        _store.Books[_session.SourcePath] = new BookProgressRecord
        {
            Page = _currentPageIndex,
            TotalPages = total,
            ScrollRatio = Math.Round(ratio, 4),
            Percent = Math.Clamp(pct, 0, 100),
            UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        _store.LastOpened = _session.SourcePath;
        BookReaderEngine.SaveStore(_store);
        UpdateResumeButton();
    }

    private void ShowShortcutsDialog()
    {
        var dlg = new Window
        {
            Title = "Aether Folio — Kontrol Tuşları & Kısayollar",
            Owner = this,
            Width = 560,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = MakeBrush("#141210"),
            Foreground = MakeBrush("#EAE4DC"),
            ResizeMode = ResizeMode.NoResize
        };
        dlg.PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; } };

        var sections = new (string Title, (string Key, string Desc)[] Rows)[]
        {
            ("Kaydırma & Sayfa Gezintisi", [
                ("↓ / S / J", "Akıcı aşağı kaydır"),
                ("↑ / W / K", "Akıcı yukarı kaydır"),
                ("Space / PageDown", "Bir ekran aşağı (Tek/Çift Sayfada Sonraki)"),
                ("Shift+Space / PageUp", "Bir ekran yukarı (Tek/Çift Sayfada Önceki)"),
                ("← / → / D", "Önceki / Sonraki Sayfa (Tek & Çift Sayfa)"),
                ("Home / End", "Bölümün en başına / en sonuna git"),
                ("A  •  Shift+↑/↓", "Otomatik Kaydırma Aç/Kapat  •  Hız (1–10)"),
                ("G / Ctrl+G", "Sayfaya veya Yüzdeye Atla (örn: 24 veya %50)"),
                ("Ctrl+D", "Mevcut Sayfayı Yer İmlerine Ekle / Kaldır"),
                ("Ctrl+F", "Novel / EPUB İçinde Metin Ara"),
            ]),
            ("Bölüm Geçişi (0 ms Ön-Yüklemeli)", [
                ("Ctrl+→ / ] / N", "Sonraki Bölüm (her zaman sayfa başından)"),
                ("Ctrl+← / [ / P", "Önceki Bölüm (her zaman sayfa başından)"),
            ]),
            ("Görünüm, Mod & Yakınlaştırma", [
                ("Ctrl++ / Ctrl+- / Ctrl+0", "Yakınlaştır / Uzaklaştır / %100 Sıfırla"),
                ("Ctrl + Fare Tekerleği", "Akıcı yakınlaştırma"),
                ("M", "Mod Değiştir (Webtoon ↔ Tek Sayfa ↔ Çift Sayfa)"),
                ("R", "Manga Sağdan Sola (RTL) — Çift Sayfada"),
                ("E", "Göz Koruma Filtresi (Yok / Sepya / Kısık / Amber)"),
                ("B", "Kütüphane Kenar Çubuğunu Gizle / Göster"),
                ("Z / F11 / F", "Odak Okuma Modu (çerçevesiz tam ekran)"),
                ("Esc", "Odak Modundan Çık"),
            ]),
            ("Dosya & Kütüphane", [
                ("Ctrl+O / Ctrl+Shift+O", "Dosya Aç / Seri Klasörü Tara & Aç"),
                ("F5 / Ctrl+R", "Kütüphaneyi Yenile"),
                ("F1 / H / ?", "Bu Kısayollar Rehberini Aç"),
            ])
        };

        var body = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        body.Children.Add(new TextBlock { Text = "Aether Folio — Kontrol Tuşları", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = MakeBrush("#EAE4DC"), Margin = new Thickness(0, 0, 0, 12) });

        foreach (var (secTitle, rows) in sections)
        {
            var card = new Border
            {
                Background = MakeBrush("#1A1715"),
                BorderBrush = MakeBrush("#2E2925"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = secTitle, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = MakeBrush("#C86D44"), Margin = new Thickness(0, 0, 0, 6) });
            foreach (var (key, desc) in rows)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var pill = new Border
                {
                    Background = MakeBrush("#24201D"),
                    BorderBrush = MakeBrush("#3A332E"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = key, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = MakeBrush("#E2A88B") }
                };
                row.Children.Add(pill);

                var d = new TextBlock { Text = desc, FontSize = 12, Foreground = MakeBrush("#C7BFB5"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(d, 1);
                row.Children.Add(d);
                sp.Children.Add(row);
            }
            card.Child = sp;
            body.Children.Add(card);
        }

        dlg.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dlg.ShowDialog();
    }

    // ═══════════════════════════════════════════════════════════
    // BOOKMARKS, GO-TO-PAGE & IN-BOOK NOVEL SEARCH
    // ═══════════════════════════════════════════════════════════

    private void UpdateBookmarkButton()
    {
        bool isLightBm = IsLightReaderTheme();
        var normalBmFg = MakeBrush(isLightBm ? "#3B342E" : "#D6CFC6");
        if (_session == null)
        {
            _bookmarkBtn.Content = "\uE728";
            _bookmarkBtn.Foreground = normalBmFg;
            _bookmarkBtn.ToolTip = "Yer İmleri (Ctrl+D)";
            return;
        }
        int cnt = _store.Bookmarks.TryGetValue(_session.SourcePath, out var list) ? list.Count : 0;
        _bookmarkBtn.Content = cnt > 0 ? "\uE735" : "\uE728";
        _bookmarkBtn.Foreground = cnt > 0 ? MakeBrush(_accentHex) : normalBmFg;
        _bookmarkBtn.ToolTip = cnt > 0
            ? $"Yer İmleri ({cnt} kayıtlı) — Sol tık: liste • Ctrl+D: ekle/kaldır"
            : "Yer İmleri — Sol tık: liste • Ctrl+D: ekle/kaldır";
    }

    private void ToggleCurrentBookmark()
    {
        if (_session == null) return;
        var key = _session.SourcePath;
        if (!_store.Bookmarks.TryGetValue(key, out var list))
        {
            list = [];
            _store.Bookmarks[key] = list;
        }

        double ratio = 0;
        if (ActiveScrollViewer is { ScrollableHeight: > 0 } sv)
            ratio = Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1);

        int existingIdx = _session.IsNovel
            ? list.FindIndex(b => Math.Abs(b.ScrollRatio - ratio) < 0.02)
            : list.FindIndex(b => b.Page == _currentPageIndex);

        if (existingIdx >= 0)
        {
            list.RemoveAt(existingIdx);
            BookReaderEngine.SaveStore(_store);
            UpdateBookmarkButton();
            ShowZenToast("Yer imi kaldırıldı");
            return;
        }

        string label = _session.IsNovel
            ? $"Konum %{(int)Math.Round(ratio * 100)}"
            : $"Sayfa {_currentPageIndex + 1} / {_session.PageEntries.Count}";
        list.Add(new BookBookmarkRecord
        {
            Page = _currentPageIndex,
            ScrollRatio = Math.Round(ratio, 4),
            Label = label,
            CreatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        list.Sort((a, b) => a.Page != b.Page ? a.Page.CompareTo(b.Page) : a.ScrollRatio.CompareTo(b.ScrollRatio));
        BookReaderEngine.SaveStore(_store);
        UpdateBookmarkButton();
        ShowZenToast($"★ Yer imi eklendi: {label}");
    }

    private void OpenBookmarksMenu()
    {
        if (_session == null) { ShowZenToast("Önce bir kitap açın"); return; }
        var cm = new ContextMenu();

        var addItem = new MenuItem { Header = "★ Mevcut Konumu Yer İmlerine Ekle / Kaldır (Ctrl+D)" };
        addItem.Click += (_, _) => ToggleCurrentBookmark();
        cm.Items.Add(addItem);

        if (_store.Bookmarks.TryGetValue(_session.SourcePath, out var list) && list.Count > 0)
        {
            cm.Items.Add(new Separator());
            foreach (var bm in list.ToList())
            {
                var item = bm;
                var mi = new MenuItem { Header = $"↳ {item.Label}" };
                mi.Click += (_, _) => JumpToPageOrRatio(item.Page, _session.IsNovel ? item.ScrollRatio : null);
                cm.Items.Add(mi);
            }
            cm.Items.Add(new Separator());
            var clearAll = new MenuItem { Header = "Bu Bölümün Tüm Yer İmlerini Temizle" };
            clearAll.Click += (_, _) =>
            {
                _store.Bookmarks.Remove(_session.SourcePath);
                BookReaderEngine.SaveStore(_store);
                UpdateBookmarkButton();
                ShowZenToast("Yer imleri temizlendi");
            };
            cm.Items.Add(clearAll);
        }

        cm.PlacementTarget = _bookmarkBtn;
        cm.IsOpen = true;
    }

    private void JumpToPageOrRatio(int pageIndex, double? scrollRatio)
    {
        if (_session == null) return;
        int total = _session.PageEntries.Count;
        if (!_session.IsNovel && _mode != BookReadingMode.Webtoon && scrollRatio.HasValue && total > 0)
        {
            pageIndex = (int)Math.Round(Math.Clamp(scrollRatio.Value, 0, 1) * (total - 1));
            scrollRatio = null;
        }
        if (_session.IsNovel || scrollRatio.HasValue)
        {
            if (ActiveScrollViewer is { } sv && sv.ScrollableHeight > 0)
            {
                double r = Math.Clamp(scrollRatio ?? 0, 0, 1);
                sv.ScrollToVerticalOffset(sv.ScrollableHeight * r);
            }
            return;
        }

        if (total <= 0) return;
        int target = Math.Clamp(pageIndex, 0, total - 1);
        _currentPageIndex = target;

        if (_mode == BookReadingMode.Webtoon)
        {
            if (_webtoonScrollViewer is { } wsv && wsv.ScrollableHeight > 0)
            {
                double r = total > 1 ? (double)target / (total - 1) : 0;
                wsv.ScrollToVerticalOffset(wsv.ScrollableHeight * r);
                _ = PumpVisiblePagesAsync();
            }
        }
        else
        {
            var ct = _chapterCts?.Token ?? CancellationToken.None;
            _ = RenderSingleOrDoublePageAsync(ct);
            SaveCurrentProgress();
        }
        ShowZenToast($"Sayfa {target + 1} / {total}");
    }

    private void ShowGoToPageDialog()
    {
        if (_session == null) return;
        int total = _session.PageEntries.Count;
        var dlg = new Window
        {
            Title = "Sayfaya Git",
            Owner = this,
            Width = 340,
            Height = 148,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = MakeBrush("#141210"),
            Foreground = MakeBrush("#EAE4DC"),
            ResizeMode = ResizeMode.NoResize
        };
        var sp = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        sp.Children.Add(new TextBlock
        {
            Text = _session.IsNovel
                ? "Gitmek istediğin yüzdeyi yaz (örn: %50):"
                : $"Sayfa numarası (1 – {total}) veya yüzde (örn: %50):",
            Foreground = MakeBrush("#B8AFA6"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var box = new TextBox
        {
            Text = _session.IsNovel ? "" : (_currentPageIndex + 1).ToString(),
            Background = MakeBrush("#1E1B18"),
            Foreground = MakeBrush("#EAE4DC"),
            CaretBrush = MakeBrush("#EAE4DC"),
            BorderBrush = MakeBrush("#36312C"),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 13
        };
        box.SelectAll();
        void Submit()
        {
            var txt = (box.Text ?? "").Trim();
            if (txt.StartsWith('%') || txt.EndsWith('%'))
            {
                if (double.TryParse(txt.Trim('%', ' '), out double pct))
                    JumpToPageOrRatio(0, Math.Clamp(pct / 100.0, 0, 1));
            }
            else if (int.TryParse(txt, out int p) && !_session.IsNovel && total > 0)
            {
                JumpToPageOrRatio(p - 1, null);
            }
            dlg.Close();
        }
        box.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { Submit(); ke.Handled = true; }
            else if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; }
        };
        sp.Children.Add(box);
        var goBtn = MakePill("Git", "");
        goBtn.HorizontalAlignment = HorizontalAlignment.Right;
        goBtn.Margin = new Thickness(0, 10, 0, 0);
        goBtn.Click += (_, _) => Submit();
        sp.Children.Add(goBtn);
        dlg.Content = sp;
        dlg.Loaded += (_, _) => box.Focus();
        dlg.ShowDialog();
    }

    private void ApplyBrightnessOverlay()
    {
        double b = Math.Clamp(_store.PageBrightness <= 0 ? 1.0 : _store.PageBrightness, 0.45, 1.0);
        if (b >= 0.99)
        {
            _brightnessOverlay.Visibility = Visibility.Collapsed;
            return;
        }
        byte alpha = (byte)Math.Clamp(Math.Round((1.0 - b) * 185.0), 0, 150);
        _brightnessOverlay.Background = new SolidColorBrush(Color.FromArgb(alpha, 8, 7, 6));
        _brightnessOverlay.Visibility = Visibility.Visible;
    }

    private void UpdateTopReadingButtons()
    {
        bool hasBook = _session != null;
        _favBookBtn.Visibility = hasBook ? Visibility.Visible : Visibility.Collapsed;
        _searchBookBtn.Visibility = (_session?.IsNovel == true) ? Visibility.Visible : Visibility.Collapsed;
        _tocTopBtn.Visibility = (_session?.IsNovel == true && _session.TocEntries.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        if (hasBook && _session != null)
        {
            bool fav = _store.FavoriteBooks.Contains(_session.SourcePath);
            bool isLight = _novelTheme is "paper" or "sepia";
            _favBookBtn.Content = fav ? "\uE735" : "\uE734";
            _favBookBtn.Foreground = MakeBrush(fav ? "#F59E0B" : (isLight ? "#3B342E" : "#C8C0B6"));
        }
        if (!hasBook) ToggleInlineSearchBar(open: false);
    }

    private void ToggleCurrentBookFavorite()
    {
        if (_session == null) return;
        bool nowFav;
        if (_store.FavoriteBooks.Contains(_session.SourcePath))
        {
            _store.FavoriteBooks.Remove(_session.SourcePath);
            nowFav = false;
        }
        else
        {
            _store.FavoriteBooks.Add(_session.SourcePath);
            nowFav = true;
        }
        BookReaderEngine.SaveStore(_store);
        UpdateTopReadingButtons();
        PopulateCoverShelf();
        ShowZenToast(nowFav ? "★ Favorilere eklendi" : "☆ Favorilerden çıkarıldı");
    }

    private void ToggleInlineSearchBar(bool open)
    {
        if (open)
        {
            if (_session?.IsNovel != true || _novelParagraphBlocks.Count == 0)
            {
                ShowZenToast("Metin arama yalnızca Novel / EPUB dosyalarında çalışır");
                return;
            }
            _inlineSearchBar.Visibility = Visibility.Visible;
            _inlineSearchBox.Focus();
            _inlineSearchBox.SelectAll();
        }
        else
        {
            _inlineSearchBar.Visibility = Visibility.Collapsed;
            foreach (var b in _novelParagraphBlocks)
            {
                if (b.Tag is Paragraph bp) bp.Background = Brushes.Transparent;
                else b.Background = Brushes.Transparent;
            }
        }
    }

    private void StepInlineSearch(int delta, bool silentEmpty = false)
    {
        foreach (var b in _novelParagraphBlocks)
        {
            if (b.Tag is Paragraph bp) bp.Background = Brushes.Transparent;
            else b.Background = Brushes.Transparent;
        }
        var q = (_inlineSearchBox.Text ?? "").Trim();
        if (string.IsNullOrEmpty(q))
        {
            _inlineSearchCountTb.Text = "";
            return;
        }
        var matches = new List<int>();
        for (int i = 0; i < _novelParagraphBlocks.Count; i++)
        {
            if (_novelParagraphBlocks[i].Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                matches.Add(i);
        }
        if (matches.Count == 0)
        {
            _inlineSearchCountTb.Text = "0 / 0";
            return;
        }

        int posIdx;
        if (delta >= 0)
        {
            posIdx = matches.FindIndex(m => m > _lastNovelSearchIndex);
            if (posIdx < 0) posIdx = 0;
        }
        else
        {
            posIdx = matches.FindLastIndex(m => m < _lastNovelSearchIndex);
            if (posIdx < 0) posIdx = matches.Count - 1;
        }

        int targetIdx = matches[posIdx];
        _lastNovelSearchIndex = targetIdx;
        _lastNovelSearch = q;

        foreach (var b in _novelParagraphBlocks)
        {
            if (b.Tag is Paragraph bp) bp.Background = Brushes.Transparent;
            else b.Background = Brushes.Transparent;
        }
        var targetTb = _novelParagraphBlocks[targetIdx];
        if (targetTb.Tag is Paragraph p)
        {
            p.Background = new SolidColorBrush(Color.FromArgb(72, 200, 109, 68));
            p.BringIntoView();
        }
        else
        {
            targetTb.Background = new SolidColorBrush(Color.FromArgb(72, 200, 109, 68));
            targetTb.BringIntoView();
        }
        _inlineSearchCountTb.Text = $"{posIdx + 1} / {matches.Count}";
        if (!silentEmpty) _inlineSearchBox.Focus();
    }

    private void ShowNovelSearchDialog() => ToggleInlineSearchBar(open: true);

    private void CleanupOnClose()
    {
        StopTts();
        HideLensZoom();
        HideThumbScrubPopup();
        UnhookRenderLoop();
        _progressSaveTimer.Stop();
        _decodeDebounceTimer.Stop();
        _resizeReflowTimer.Stop();
        _zoomApplyTimer.Stop();
        _zenToastTimer.Stop();
        _readingStatsTimer.Stop();
        SaveCurrentProgress();
        _chapterCts?.Cancel();
        _preloadCts?.Cancel();
        _session?.Dispose();
        _preloadedNext?.Dispose();
    }

    // ═══════════════════════════════════════════════════════════
    // THUMBNAIL SCRUBBER, 2.2x PANEL LENS & READING STATS
    // ═══════════════════════════════════════════════════════════

    private void EnsureStatsDateFresh()
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        if (!string.Equals(_store.StatsDate, today, StringComparison.Ordinal))
        {
            _store.StatsDate = today;
            _store.PagesReadToday = 0;
            _store.ReadingSecondsToday = 0;
        }
    }

    private void RecordPageRead(int pageIdx)
    {
        if (_session == null) return;
        if (!_lastStatsSessionPath.Equals(_session.SourcePath, StringComparison.OrdinalIgnoreCase))
        {
            _lastStatsSessionPath = _session.SourcePath;
            _lastStatsPage = pageIdx;
            _countedStatsPages.Clear();
            _countedStatsPages.Add(pageIdx);
            return;
        }
        if (_lastStatsPage == pageIdx) return;
        _lastStatsPage = pageIdx;
        if (!_countedStatsPages.Add(pageIdx)) return;
        EnsureStatsDateFresh();
        _store.PagesReadToday++;
        _store.TotalPagesRead++;
    }

    private string FormatReadingStatsLine()
    {
        EnsureStatsDateFresh();
        static string FmtDur(long sec)
        {
            if (sec < 60) return "<1 dk";
            long min = sec / 60;
            return min >= 60 ? $"{min / 60} sa {min % 60} dk" : $"{min} dk";
        }
        return $"Bugün: {_store.PagesReadToday} sayfa • {FmtDur(_store.ReadingSecondsToday)}   |   Toplam: {_store.TotalPagesRead} sayfa • {FmtDur(_store.TotalReadingSeconds)}";
    }

    private async void OnProgressBarScrubMove(object sender, MouseEventArgs e)
    {
        var session = _session;
        if (session == null || _progressBar.ActualWidth <= 4) return;
        double ratio = Math.Clamp(e.GetPosition(_progressBar).X / _progressBar.ActualWidth, 0, 1);
        int pct = (int)Math.Round(ratio * 100);

        if (session.IsNovel || session.PageEntries.Count == 0)
        {
            _thumbScrubImg.Visibility = Visibility.Collapsed;
            _thumbScrubLbl.Text = $"Konum %{pct}";
            _thumbScrubPopup.Visibility = Visibility.Visible;
            return;
        }

        int total = session.PageEntries.Count;
        int pageIdx = Math.Clamp((int)Math.Round(ratio * (total - 1)), 0, total - 1);
        _thumbScrubLbl.Text = $"Sayfa {pageIdx + 1} / {total} • %{pct}";
        _thumbScrubPopup.Visibility = Visibility.Visible;

        if (pageIdx == _lastScrubPage && _thumbScrubImg.Source != null) return;
        _lastScrubPage = pageIdx;

        if (session.TryGetCached(pageIdx, out var fastBmp) && fastBmp != null)
        {
            _thumbScrubImg.Source = fastBmp;
            _thumbScrubImg.Opacity = 1.0;
            _thumbScrubImg.Visibility = Visibility.Visible;
            return;
        }
        _thumbScrubImg.Opacity = 0.35;

        _thumbScrubCts?.Cancel();
        _thumbScrubCts = new CancellationTokenSource();
        var ct = _thumbScrubCts.Token;

        var bmp = await session.GetOrDecodeThumbnailAsync(pageIdx, ct);
        if (ct.IsCancellationRequested || !ReferenceEquals(_session, session) || _thumbScrubPopup.Visibility != Visibility.Visible)
            return;
        if (bmp != null)
        {
            _thumbScrubImg.Source = bmp;
            _thumbScrubImg.Opacity = 1.0;
            _thumbScrubImg.Visibility = Visibility.Visible;
        }
        else
        {
            _thumbScrubImg.Source = null;
            _thumbScrubImg.Visibility = Visibility.Collapsed;
        }
    }

    private void HideThumbScrubPopup()
    {
        _thumbScrubCts?.Cancel();
        _lastScrubPage = -1;
        _thumbScrubPopup.Visibility = Visibility.Collapsed;
        _thumbScrubImg.Source = null;
        _thumbScrubImg.Visibility = Visibility.Collapsed;
    }

    private void OnViewportLensRightDown(object sender, MouseButtonEventArgs e)
    {
        if (_session == null || _session.IsNovel || _aaBackdrop.Visibility == Visibility.Visible) return;
        _lensPinned = false;
        ShowLensAt(e.GetPosition(_viewportHost));
        e.Handled = true;
    }

    private void OnViewportLensRightUp(object sender, MouseButtonEventArgs e)
    {
        if (_lensActive && !_lensPinned)
        {
            HideLensZoom();
            e.Handled = true;
        }
    }

    private void OnViewportLensLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (_session == null || _session.IsNovel || _aaBackdrop.Visibility == Visibility.Visible) return;
        if (e.ClickCount == 2)
        {
            _suppressNextPagedClick = true;
            if (_lensActive && _lensPinned)
            {
                HideLensZoom();
            }
            else
            {
                _lensPinned = true;
                ShowLensAt(e.GetPosition(_viewportHost));
                ShowZenToast("Panel Büyüteç (2.2x) — Kapatmak için tıkla veya Esc");
            }
            e.Handled = true;
        }
        else if (_lensActive && _lensPinned)
        {
            _suppressNextPagedClick = true;
            HideLensZoom();
            e.Handled = true;
        }
    }

    private void OnViewportLensMove(object sender, MouseEventArgs e)
    {
        if (!_lensActive) return;
        if (!_lensPinned && e.RightButton != MouseButtonState.Pressed)
        {
            HideLensZoom();
            return;
        }
        UpdateLensPosition(e.GetPosition(_viewportHost));
    }

    private void ShowLensAt(Point vpPos)
    {
        Visual target = _mode == BookReadingMode.Webtoon ? _webtoonList : _singleAndNovelScroll;
        _lensBrush.Visual = target;
        _lensActive = true;
        _lensBorder.Visibility = Visibility.Visible;
        UpdateLensPosition(vpPos);
    }

    private void UpdateLensPosition(Point vpPos)
    {
        const double lensSize = 232.0;
        const double zoom = 2.2;
        double sampleSize = lensSize / zoom;
        _lensBrush.Viewbox = new Rect(
            vpPos.X - sampleSize / 2.0,
            vpPos.Y - sampleSize / 2.0,
            sampleSize,
            sampleSize);

        double left = Math.Clamp(vpPos.X - lensSize / 2.0, 4, Math.Max(4, _viewportHost.ActualWidth - lensSize - 4));
        double top = Math.Clamp(vpPos.Y - lensSize / 2.0, 4, Math.Max(4, _viewportHost.ActualHeight - lensSize - 4));
        _lensBorder.Margin = new Thickness(left, top, 0, 0);
    }

    private void HideLensZoom()
    {
        _lensActive = false;
        _lensPinned = false;
        _lensBorder.Visibility = Visibility.Collapsed;
        _lensBrush.Visual = null;
    }

    // ═══════════════════════════════════════════════════════════
    // EDITORIAL Aa STUDIO POPOVER, DWM & TTS HELPERS
    // ═══════════════════════════════════════════════════════════

    private void ApplyDwmDarkTitlebar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch { }
    }

    private void ToggleAaPopover()
    {
        if (_aaBackdrop.Visibility == Visibility.Visible)
            CloseAaPopover();
        else
        {
            SyncAaStudioVisualStates();
            _aaBackdrop.Visibility = Visibility.Visible;
        }
    }

    private void CloseAaPopover()
    {
        _aaBackdrop.Visibility = Visibility.Collapsed;
    }

    private void SetPillActive(Button btn, bool active)
    {
        if (active)
        {
            Color acc;
            try { acc = (Color)ColorConverter.ConvertFromString(_accentHex); }
            catch { acc = Color.FromRgb(200, 109, 68); }
            btn.Background = new SolidColorBrush(Color.FromArgb(52, acc.R, acc.G, acc.B));
            btn.BorderBrush = new SolidColorBrush(acc);
            btn.Foreground = MakeBrush("#FFFFFF");
        }
        else
        {
            btn.Background = MakeBrush("#24201D");
            btn.BorderBrush = MakeBrush("#36312C");
            btn.Foreground = MakeBrush("#E3DDD3");
        }
    }

    private void SelectAaTab(string tabKey)
    {
        _activeAaTab = tabKey;
        foreach (var kv in _aaTabPanels)
            kv.Value.Visibility = kv.Key.Equals(tabKey, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var kv in _aaTabBtns)
            SetPillActive(kv.Value, kv.Key.Equals(tabKey, StringComparison.OrdinalIgnoreCase));
    }

    private void SyncAaStudioVisualStates()
    {
        // 0. Studio Category Tabs
        foreach (var kv in _aaTabBtns)
            SetPillActive(kv.Value, kv.Key.Equals(_activeAaTab, StringComparison.OrdinalIgnoreCase));

        // 1. Themes & Accent Swatches
        var activeTheme = NormalizeThemeKey(_novelTheme);
        foreach (var kv in _themeSwatchBtns)
        {
            bool on = kv.Key.Equals(activeTheme, StringComparison.OrdinalIgnoreCase);
            kv.Value.BorderBrush = MakeBrush(on ? _accentHex : "#4A433D");
            kv.Value.BorderThickness = new Thickness(on ? 2 : 1);
        }
        foreach (var kv in _accentSwatchBtns)
        {
            bool on = kv.Key.Equals(_accentHex, StringComparison.OrdinalIgnoreCase);
            kv.Value.BorderBrush = MakeBrush(on ? "#FFFFFF" : "Transparent");
            kv.Value.BorderThickness = new Thickness(on ? 2 : 0);
        }

        // 2. Reading Mode & Image Controls
        SetPillActive(_modeWebtoonBtn, _mode == BookReadingMode.Webtoon);
        SetPillActive(_modeSingleBtn, _mode == BookReadingMode.SinglePage);
        SetPillActive(_modeDoubleBtn, _mode == BookReadingMode.DoublePage);

        bool isDouble = _mode == BookReadingMode.DoublePage;
        _rtlBtn.Visibility = isDouble ? Visibility.Visible : Visibility.Collapsed;
        _coverOffsetBtn.Visibility = isDouble ? Visibility.Visible : Visibility.Collapsed;
        _rtlBtn.Content = _mangaRtl ? "Yön: RTL" : "Yön: LTR";
        SetPillActive(_rtlBtn, _mangaRtl);
        _coverOffsetBtn.Content = _coverOffset ? "Kapak: Tek" : "Kapak: Çift";
        SetPillActive(_coverOffsetBtn, _coverOffset);

        _autoCropBtn.Content = _store.AutoCropMargins ? "Kenar Kırpma: Açık" : "Kenar Kırpma: Kapalı";
        SetPillActive(_autoCropBtn, _store.AutoCropMargins);

        _fitModeBtn.Content = "Sığdır: " + FitModeLabel(_imageFitMode);
        SetPillActive(_fitModeBtn, _imageFitMode != "width");

        _gapBtn.Visibility = _mode == BookReadingMode.Webtoon ? Visibility.Visible : Visibility.Collapsed;
        _gapBtn.Content = $"Boşluk: {_webtoonPageGap}px";
        SetPillActive(_gapBtn, _webtoonPageGap > 0);

        if (_imageBorderBtn != null)
        {
            _imageBorderBtn.Content = _store.ImagePageBorder ? "Sayfa Çerçevesi: Açık" : "Sayfa Çerçevesi: Kapalı";
            SetPillActive(_imageBorderBtn, _store.ImagePageBorder);
        }
        if (_showStatsBtn != null)
        {
            _showStatsBtn.Content = _store.ShowReadingStats ? "Vitrin İstatistikleri: Açık" : "Vitrin İstatistikleri: Kapalı";
            SetPillActive(_showStatsBtn, _store.ShowReadingStats);
        }

        // 3. Eye Care
        foreach (var kv in _eyeCareBtns)
            SetPillActive(kv.Value, kv.Key.Equals(_eyeCareFilter, StringComparison.OrdinalIgnoreCase));

        // 4. Typography
        var curFont = string.IsNullOrWhiteSpace(_store.NovelFontFamily) ? "Georgia" : _store.NovelFontFamily;
        foreach (var kv in _fontBtns)
            SetPillActive(kv.Value, curFont.StartsWith(kv.Key.Split(' ')[0], StringComparison.OrdinalIgnoreCase));

        _fontSizeLbl.Text = $"{(int)Math.Round(_store.NovelFontSize)}px";

        foreach (var kv in _lineHeightBtns)
            SetPillActive(kv.Value, Math.Abs(_store.NovelLineHeight - kv.Key) < 0.08);

        foreach (var kv in _paraSpacingBtns)
            SetPillActive(kv.Value, Math.Abs(_store.NovelParagraphSpacing - kv.Key) < 0.12);

        foreach (var kv in _widthBtns)
            SetPillActive(kv.Value, Math.Abs(_store.NovelMaxWidth - kv.Key) < 35);

        foreach (var kv in _pagePadBtns)
            SetPillActive(kv.Value, Math.Abs(_store.NovelPagePadding - kv.Key) < 8);

        _justifyBtn.Content = _store.NovelJustify ? "Hiza: İki Yana" : "Hiza: Sola";
        SetPillActive(_justifyBtn, _store.NovelJustify);

        if (_indentBtn != null)
        {
            _indentBtn.Content = _store.NovelFirstLineIndent ? "Girinti: Açık" : "Girinti: Kapalı";
            SetPillActive(_indentBtn, _store.NovelFirstLineIndent);
        }
        if (_fontWeightBtn != null)
        {
            bool isMed = string.Equals(_store.NovelFontWeight, "medium", StringComparison.OrdinalIgnoreCase);
            _fontWeightBtn.Content = isMed ? "Kalınlık: Orta" : "Kalınlık: Normal";
            SetPillActive(_fontWeightBtn, isMed);
        }
        if (_readingRulerBtn != null)
        {
            _readingRulerBtn.Content = _store.ReadingRulerEnabled ? "Okuma Cetveli: Açık" : "Okuma Cetveli: Kapalı";
            SetPillActive(_readingRulerBtn, _store.ReadingRulerEnabled);
        }
        if (_bionicBtn != null)
        {
            _bionicBtn.Content = _store.BionicReadingEnabled ? "Bionic Okuma: Açık" : "Bionic Okuma: Kapalı";
            SetPillActive(_bionicBtn, _store.BionicReadingEnabled);
        }

        int hlCount = (_session != null && _store.Highlights.TryGetValue(_session.SourcePath, out var hls)) ? hls.Count : 0;
        _highlightsBtn.Content = hlCount > 0 ? $"Vurgular ({hlCount})" : "Vurgular";

        // 5. Auto-Scroll
        _autoScrollBtn.Content = _autoScrolling ? $"Durdur ({_autoScrollSpeed:0.0}x)" : "Oto-Kaydır (A)";
        SetPillActive(_autoScrollBtn, _autoScrolling);

        UpdateTypographyPreview();
    }

    private void UpdateTypographyPreview()
    {
        if (_typoPreviewCard == null || _typoPreviewText == null || _typoPreviewNote == null) return;
        var (bg, _, _, border, fg, muted, _) = GetReaderThemePalette();
        _typoPreviewCard.Background = MakeBrush(bg);
        _typoPreviewCard.BorderBrush = MakeBrush(border);

        var ff = new FontFamily(string.IsNullOrWhiteSpace(_store.NovelFontFamily) ? "Georgia" : _store.NovelFontFamily);
        double pt = Math.Clamp(_store.NovelFontSize <= 0 ? 17.5 : _store.NovelFontSize, 12, 22);
        double previewSize = Math.Clamp(pt * 0.76, 10.5, 16.5);
        double lh = Math.Clamp(_store.NovelLineHeight <= 0 ? 1.72 : _store.NovelLineHeight, 1.3, 2.2);
        var wt = string.Equals(_store.NovelFontWeight, "medium", StringComparison.OrdinalIgnoreCase) ? FontWeights.Medium : FontWeights.Normal;
        var fgBrush = MakeBrush(fg);

        _typoPreviewText.FontFamily = ff;
        _typoPreviewText.FontSize = previewSize;
        _typoPreviewText.FontWeight = wt;
        _typoPreviewText.Foreground = fgBrush;
        _typoPreviewText.LineHeight = previewSize * lh;
        _typoPreviewText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _typoPreviewText.TextAlignment = _store.NovelJustify ? TextAlignment.Justify : TextAlignment.Left;

        const string sample = "Aether Folio, okuma deneyimini gözlerini yormadan kişiselleştirmeni sağlar.";
        var prefix = _store.NovelFirstLineIndent ? "      " : "";
        _typoPreviewText.Inlines.Clear();
        if (_store.BionicReadingEnabled)
        {
            if (!string.IsNullOrEmpty(prefix)) _typoPreviewText.Inlines.Add(new Run(prefix));
            var c = ((SolidColorBrush)fgBrush).Color;
            var faded = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * 0.70), c.R, c.G, c.B));
            faded.Freeze();
            foreach (var part in sample.Split(' '))
            {
                int bLen = part.Length <= 2 ? 1 : Math.Max(2, (int)Math.Ceiling(part.Length * 0.45));
                _typoPreviewText.Inlines.Add(new Run(part[..bLen]) { FontWeight = FontWeights.Bold });
                if (bLen < part.Length)
                    _typoPreviewText.Inlines.Add(new Run(part[bLen..] + " ") { FontWeight = FontWeights.Normal, Foreground = faded });
                else
                    _typoPreviewText.Inlines.Add(new Run(" "));
            }
        }
        else
        {
            _typoPreviewText.Inlines.Add(new Run(prefix + sample));
        }

        if (_session == null)
        {
            _typoPreviewNote.Text = "Canlı önizleme — EPUB / TXT / MD / FB2 kitap açtığında otomatik uygulanır";
            _typoPreviewNote.Foreground = MakeBrush(muted);
        }
        else if (_session.IsNovel)
        {
            _typoPreviewNote.Text = "✓ Açık metin kitabına anlık uygulanıyor";
            _typoPreviewNote.Foreground = MakeBrush("#34D399");
        }
        else
        {
            _typoPreviewNote.Text = "ℹ PDF / Manga sabit sayfa görüntüsüdür — tipografi EPUB/TXT/MD/FB2 kitaplarda uygulanır (Okuma Cetveli tüm kitaplarda çalışır)";
            _typoPreviewNote.Foreground = MakeBrush("#FBBF24");
        }
    }

    private void AdjustNovelFontSize(double delta)
    {
        _store.NovelFontSize = Math.Clamp(Math.Round(_store.NovelFontSize + delta, 1), 12, 30);
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        ReRenderNovelPreservingScroll();
    }

    private void ResetReaderPreferences()
    {
        _store.NovelTheme = "espresso";
        _store.AccentColor = "#C86D44";
        _accentHex = "#C86D44";
        _store.PreferredMode = nameof(BookReadingMode.Webtoon);
        _store.MangaRtl = false;
        _store.CoverPageOffset = false;
        _store.AutoCropMargins = false;
        _store.ImageFitMode = "width";
        _store.WebtoonPageGap = 0;
        _store.ImagePageBorder = false;
        _store.ShowReadingStats = true;
        _store.EyeCareFilter = "none";
        _store.NovelFontFamily = "Georgia";
        _store.NovelFontSize = 17.5;
        _store.NovelLineHeight = 1.72;
        _store.NovelParagraphSpacing = 0.78;
        _store.NovelMaxWidth = 740;
        _store.NovelPagePadding = 28;
        _store.NovelJustify = true;
        _store.NovelFirstLineIndent = false;
        _store.NovelFontWeight = "normal";
        _store.ReadingRulerEnabled = false;
        _store.BionicReadingEnabled = false;
        _store.PreferredZoom = 1.0;
        _store.AutoScrollSpeed = 3.0;
        _store.PageBrightness = 1.0;
        _brightnessSlider.Value = 1.0;
        _brightnessLbl.Text = "%100";
        ApplyBrightnessOverlay();
        BookReaderEngine.SaveStore(_store);

        _mangaRtl = false;
        _coverOffset = false;
        _imageFitMode = "width";
        _webtoonPageGap = 0;
        _eyeCareFilter = "none";
        ApplyEyeCareOverlay();
        ApplyWebtoonItemGap();
        SetAutoScrollSpeed(3.0, showToast: false);
        ApplyReaderTheme("espresso", showToast: false);
        SetZoomImmediate(1.0);
        if (_welcomeStatsTb != null) _welcomeStatsTb.Visibility = Visibility.Visible;
        if (_session != null) _session.AutoCropMargins = false;
        if (_mode != BookReadingMode.Webtoon) SwitchReadingMode(BookReadingMode.Webtoon);
        SyncAaStudioVisualStates();
        ShowZenToast("Okuma ayarları varsayılanlara sıfırlandı");
    }

    private Border BuildAaStudioPopover()
    {
        var panel = new StackPanel();

        // Popover Header with Close button
        var hdr = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
        hdr.Children.Add(new TextBlock
        {
            Text = "Okuma & Tipografi Stüdyosu",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MakeBrush("#EFE9E0"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var closeBtn = new Button
        {
            Content = "\uE711",
            ToolTip = "Kapat (Esc)",
            Style = (Style)Resources["EditorialIconButtonStyle"],
            Foreground = MakeBrush("#D6CFC6"),
            Width = 24,
            Height = 24,
            FontSize = 10.5
        };
        closeBtn.Click += (_, _) => CloseAaPopover();
        DockPanel.SetDock(closeBtn, Dock.Right);
        hdr.Children.Add(closeBtn);
        panel.Children.Add(hdr);

        // 3 Clean Segmented Category Tabs (Görünüm | Tipografi | Görüntü)
        var tabBarOuter = new Border
        {
            Background = MakeBrush("#151311"),
            BorderBrush = MakeBrush("#2E2A27"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var tabBar = new UniformGrid { Columns = 3 };
        _aaTabBtns.Clear();
        _aaTabPanels.Clear();
        foreach (var (tKey, tLbl) in new (string, string)[]
        {
            ("appearance", "Görünüm"),
            ("typography", "Tipografi"),
            ("image", "Görüntü")
        })
        {
            var k = tKey;
            var tb = MakeEditorialBtn(tLbl, tLbl);
            tb.Margin = new Thickness(2, 0, 2, 0);
            tb.Padding = new Thickness(6, 5, 6, 5);
            tb.FontSize = 11.5;
            tb.FontWeight = FontWeights.Medium;
            tb.Click += (_, _) => SelectAaTab(k);
            _aaTabBtns[k] = tb;
            tabBar.Children.Add(tb);
        }
        tabBarOuter.Child = tabBar;
        panel.Children.Add(tabBarOuter);

        TextBlock SecHdr(string t) => new()
        {
            Text = t,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = MakeBrush("#8E857B"),
            Margin = new Thickness(0, 8, 0, 6)
        };

        // ══════════════════════════════════════════════════
        // TAB 1: GÖRÜNÜM (4x2 Mini-Paper Theme Cards, 6 Circular Accent Dots, 5 EyeCare, Brightness, Stats)
        // ══════════════════════════════════════════════════
        var tabAppearance = new StackPanel();
        tabAppearance.Children.Add(SecHdr("KAĞIT & TEMA"));
        var themeGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 4) };
        (string Key, string Name, string Bg, string Fg)[] themes =
        [
            ("espresso", "Espresso", "#171514", "#E3DDD3"),
            ("paper", "Kağıt", "#F6F3EC", "#24211E"),
            ("sepia", "Sepya", "#ECE2CE", "#2E251B"),
            ("parchment", "Parşömen", "#F8F1E1", "#34281E"),
            ("cinema", "Sinema", "#0E0E0F", "#E5E5E5"),
            ("midnight", "Gece", "#0F172A", "#E2E8F0"),
            ("forest", "Orman", "#131D18", "#DCE7DF"),
            ("nord", "Nord", "#1E2430", "#E5E9F0")
        ];
        _themeSwatchBtns.Clear();
        foreach (var th in themes)
        {
            var t = th;
            var cardContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            cardContent.Children.Add(new TextBlock
            {
                Text = "Aa",
                FontFamily = new FontFamily("Georgia"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush(t.Fg),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            cardContent.Children.Add(new TextBlock
            {
                Text = t.Name,
                FontSize = 10,
                Foreground = MakeBrush(t.Fg),
                Opacity = 0.82,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            });
            var sw = new Button
            {
                Content = cardContent,
                Background = MakeBrush(t.Bg),
                Foreground = MakeBrush(t.Fg),
                BorderBrush = MakeBrush("#4A433D"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 6, 4, 6),
                Margin = new Thickness(0, 0, 5, 5),
                ToolTip = $"Tema: {t.Name}",
                Style = (Style)Resources["ThemeSwatchStyle"]
            };
            sw.Click += (_, _) => ApplyReaderTheme(t.Key);
            _themeSwatchBtns[t.Key] = sw;
            themeGrid.Children.Add(sw);
        }
        tabAppearance.Children.Add(themeGrid);

        _accentHeaderTb = SecHdr($"VURGU RENGİ  •  {AccentDisplayName(_accentHex).ToUpperInvariant()}");
        tabAppearance.Children.Add(_accentHeaderTb);
        var accentRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        _accentSwatchBtns.Clear();
        const string dotTplXaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="ring" Width="28" Height="28" CornerRadius="14" Padding="3"
                        BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"
                        Background="Transparent">
                    <Ellipse Fill="{TemplateBinding Background}"/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="ring" Property="Opacity" Value="0.85"/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        var dotTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(dotTplXaml);
        foreach (var (hex, name) in new (string, string)[]
        {
            ("#C86D44", "Terakota"),
            ("#D97706", "Kehribar"),
            ("#10B981", "Zümrüt"),
            ("#3B82F6", "Safir"),
            ("#8B5CF6", "Ametist"),
            ("#EC4899", "Gül")
        })
        {
            var h = hex;
            var ab = new Button
            {
                Background = MakeBrush(h),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = $"Vurgu Rengi: {name}",
                Template = dotTemplate
            };
            ab.Click += (_, _) => ApplyAccentColor(h, showToast: true);
            _accentSwatchBtns[h] = ab;
            accentRow.Children.Add(ab);
        }
        tabAppearance.Children.Add(accentRow);

        tabAppearance.Children.Add(SecHdr("GÖZ KORUMA FİLTRESİ"));
        var eyeRow = new WrapPanel();
        _eyeCareBtns.Clear();
        (string Key, string Label)[] eyeModes =
        [
            ("none", "Normal"),
            ("sepia", "Sepya"),
            ("dim", "Kısık"),
            ("amber", "Kehribar"),
            ("nightwarm", "Gece Sıcak")
        ];
        foreach (var em in eyeModes)
        {
            var m = em;
            var eb = MakeEditorialBtn(m.Label, $"Göz koruma filtresi: {m.Label}");
            eb.Margin = new Thickness(0, 0, 5, 5);
            eb.Click += (_, _) => SetEyeCareFilter(m.Key);
            _eyeCareBtns[m.Key] = eb;
            eyeRow.Children.Add(eb);
        }
        tabAppearance.Children.Add(eyeRow);

        tabAppearance.Children.Add(SecHdr("GECE PARLAKLIK & VİTRİN"));
        var brightRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        brightRow.Children.Add(new TextBlock { Text = "Parlaklık", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 86 });
        DockPanel.SetDock(_brightnessLbl, Dock.Right);
        brightRow.Children.Add(_brightnessLbl);
        brightRow.Children.Add(_brightnessSlider);
        tabAppearance.Children.Add(brightRow);

        _showStatsBtn = MakeEditorialBtn("Vitrin İstatistikleri: Açık", "Ana ekrandaki okuma istatistik satırını göster/gizle");
        _showStatsBtn.Margin = new Thickness(0, 0, 0, 6);
        _showStatsBtn.Click += (_, _) =>
        {
            _store.ShowReadingStats = !_store.ShowReadingStats;
            BookReaderEngine.SaveStore(_store);
            if (_welcomeStatsTb != null) _welcomeStatsTb.Visibility = _store.ShowReadingStats ? Visibility.Visible : Visibility.Collapsed;
            SyncAaStudioVisualStates();
        };
        tabAppearance.Children.Add(_showStatsBtn);

        // ══════════════════════════════════════════════════
        // TAB 2: TİPOGRAFİ (Canlı Önizleme + 8 Fonts, Size, LineHeight, ParaSpacing, Width, Padding, Weight/Justify/Indent)
        // ══════════════════════════════════════════════════
        var tabTypography = new StackPanel { Visibility = Visibility.Collapsed };

        _typoPreviewText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _typoPreviewNote = new TextBlock { FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var previewInner = new StackPanel();
        previewInner.Children.Add(_typoPreviewText);
        previewInner.Children.Add(_typoPreviewNote);
        _typoPreviewCard = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = previewInner
        };
        tabTypography.Children.Add(_typoPreviewCard);

        tabTypography.Children.Add(SecHdr("YAZI TİPİ (8 FONT)"));
        var fontRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        string[] fonts = ["Georgia", "Cambria", "Palatino Linotype", "Book Antiqua", "Garamond", "Segoe UI", "Calibri", "Consolas"];
        _fontBtns.Clear();
        foreach (var fName in fonts)
        {
            var fn = fName;
            var fb = MakeEditorialBtn(fn.Split(' ')[0], fn);
            fb.FontFamily = new FontFamily(fn);
            fb.Margin = new Thickness(0, 0, 5, 5);
            fb.Click += (_, _) =>
            {
                _store.NovelFontFamily = fn;
                BookReaderEngine.SaveStore(_store);
                SyncAaStudioVisualStates();
                ReRenderNovelPreservingScroll();
            };
            _fontBtns[fn] = fb;
            fontRow.Children.Add(fb);
        }
        tabTypography.Children.Add(fontRow);

        var sizeRow = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
        sizeRow.Children.Add(new TextBlock { Text = "Yazı Boyutu", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var sizeBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var decFont = MakeEditorialBtn("A-", "Yazı boyutunu küçült");
        decFont.Padding = new Thickness(9, 3, 9, 3);
        decFont.Click += (_, _) => AdjustNovelFontSize(-1.5);
        var incFont = MakeEditorialBtn("A+", "Yazı boyutunu büyüt");
        incFont.Padding = new Thickness(9, 3, 9, 3);
        incFont.Click += (_, _) => AdjustNovelFontSize(+1.5);
        sizeBtns.Children.Add(decFont);
        sizeBtns.Children.Add(_fontSizeLbl);
        sizeBtns.Children.Add(incFont);
        sizeRow.Children.Add(sizeBtns);
        tabTypography.Children.Add(sizeRow);

        var lhRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        lhRow.Children.Add(new TextBlock { Text = "Satır Aralığı", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var lhWrap = new UniformGrid { Columns = 3 };
        _lineHeightBtns.Clear();
        foreach (var (lhVal, lhLbl) in new (double, string)[] { (1.42, "Sıkı"), (1.72, "Rahat"), (2.05, "Geniş") })
        {
            var v = lhVal;
            var lb = MakeEditorialBtn(lhLbl, $"Satır aralığı: {v:0.0}x");
            lb.Padding = new Thickness(6, 3.5, 6, 3.5);
            lb.Margin = new Thickness(0, 0, 4, 0);
            lb.Click += (_, _) =>
            {
                _store.NovelLineHeight = v;
                BookReaderEngine.SaveStore(_store);
                SyncAaStudioVisualStates();
                ReRenderNovelPreservingScroll();
            };
            _lineHeightBtns[v] = lb;
            lhWrap.Children.Add(lb);
        }
        lhRow.Children.Add(lhWrap);
        tabTypography.Children.Add(lhRow);

        var paraRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        paraRow.Children.Add(new TextBlock { Text = "Paragraf Arası", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var paraWrap = new UniformGrid { Columns = 3 };
        _paraSpacingBtns.Clear();
        foreach (var (pVal, pLbl) in new (double, string)[] { (0.45, "Sıkı"), (0.78, "Normal"), (1.25, "Geniş") })
        {
            var v = pVal;
            var pb = MakeEditorialBtn(pLbl, $"Paragraf boşluğu: {pLbl}");
            pb.Padding = new Thickness(6, 3.5, 6, 3.5);
            pb.Margin = new Thickness(0, 0, 4, 0);
            pb.Click += (_, _) =>
            {
                _store.NovelParagraphSpacing = v;
                BookReaderEngine.SaveStore(_store);
                SyncAaStudioVisualStates();
                ReRenderNovelPreservingScroll();
            };
            _paraSpacingBtns[v] = pb;
            paraWrap.Children.Add(pb);
        }
        paraRow.Children.Add(paraWrap);
        tabTypography.Children.Add(paraRow);

        var wRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        wRow.Children.Add(new TextBlock { Text = "Sütun Genişliği", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var wWrap = new UniformGrid { Columns = 3 };
        _widthBtns.Clear();
        foreach (var (wVal, wLbl) in new (double, string)[] { (620, "Dar"), (740, "Normal"), (920, "Geniş") })
        {
            var v = wVal;
            var wb = MakeEditorialBtn(wLbl, $"Metin sütunu genişliği: {v:0}px");
            wb.Padding = new Thickness(6, 3.5, 6, 3.5);
            wb.Margin = new Thickness(0, 0, 4, 0);
            wb.Click += (_, _) =>
            {
                _store.NovelMaxWidth = v;
                BookReaderEngine.SaveStore(_store);
                SyncAaStudioVisualStates();
                ReRenderNovelPreservingScroll();
            };
            _widthBtns[v] = wb;
            wWrap.Children.Add(wb);
        }
        wRow.Children.Add(wWrap);
        tabTypography.Children.Add(wRow);

        var padRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        padRow.Children.Add(new TextBlock { Text = "Kenar Boşluğu", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var padWrap = new UniformGrid { Columns = 3 };
        _pagePadBtns.Clear();
        foreach (var (padVal, padLbl) in new (double, string)[] { (16, "Dar"), (28, "Normal"), (56, "Geniş") })
        {
            var v = padVal;
            var pb = MakeEditorialBtn(padLbl, $"Sayfa kenar boşluğu: {v:0}px");
            pb.Padding = new Thickness(6, 3.5, 6, 3.5);
            pb.Margin = new Thickness(0, 0, 4, 0);
            pb.Click += (_, _) =>
            {
                _store.NovelPagePadding = v;
                BookReaderEngine.SaveStore(_store);
                SyncAaStudioVisualStates();
                ReRenderNovelPreservingScroll();
            };
            _pagePadBtns[v] = pb;
            padWrap.Children.Add(pb);
        }
        padRow.Children.Add(padWrap);
        tabTypography.Children.Add(padRow);

        tabTypography.Children.Add(SecHdr("BİÇİM & OKUMA ARAÇLARI"));
        var novelTools = new WrapPanel();
        _justifyBtn.Margin = new Thickness(0, 0, 5, 5);
        _indentBtn = MakeEditorialBtn("Girinti: Kapalı", "Klasik basılı kitap gibi ilk satır girintisi");
        _indentBtn.Margin = new Thickness(0, 0, 5, 5);
        _indentBtn.Click += (_, _) =>
        {
            _store.NovelFirstLineIndent = !_store.NovelFirstLineIndent;
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ReRenderNovelPreservingScroll();
        };
        _fontWeightBtn = MakeEditorialBtn("Kalınlık: Normal", "Yazı kalınlığını Normal / Orta arasında değiştir");
        _fontWeightBtn.Margin = new Thickness(0, 0, 5, 5);
        _fontWeightBtn.Click += (_, _) =>
        {
            _store.NovelFontWeight = string.Equals(_store.NovelFontWeight, "medium", StringComparison.OrdinalIgnoreCase) ? "normal" : "medium";
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ReRenderNovelPreservingScroll();
        };
        _readingRulerBtn = MakeEditorialBtn("Okuma Cetveli: Kapalı", "İmleci takip eden odak okuma şeridi (Tüm kitaplarda çalışır)");
        _readingRulerBtn.Margin = new Thickness(0, 0, 5, 5);
        _readingRulerBtn.Click += (_, _) =>
        {
            _store.ReadingRulerEnabled = !_store.ReadingRulerEnabled;
            if (_readingRulerBar != null)
            {
                if (_store.ReadingRulerEnabled && _session != null && _welcomeDropZone.Visibility != Visibility.Visible)
                {
                    double midY = Math.Max(40, (_viewportHost.ActualHeight / 2.0) - 19);
                    _readingRulerBar.Margin = new Thickness(0, midY, 0, 0);
                    _readingRulerBar.Visibility = Visibility.Visible;
                }
                else
                {
                    _readingRulerBar.Visibility = Visibility.Collapsed;
                }
            }
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ShowZenToast(_store.ReadingRulerEnabled ? "Okuma Cetveli: Açık (imleci takip eder)" : "Okuma Cetveli: Kapalı");
        };
        _bionicBtn = MakeEditorialBtn("Bionic Okuma: Kapalı", "Hızlı okuma için kelimelerin ilk harflerini kalınlaştır");
        _bionicBtn.Margin = new Thickness(0, 0, 5, 5);
        _bionicBtn.Click += (_, _) =>
        {
            _store.BionicReadingEnabled = !_store.BionicReadingEnabled;
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ReRenderNovelPreservingScroll();
        };
        _tocBtn.Margin = new Thickness(0, 0, 5, 5);
        _highlightsBtn.Margin = new Thickness(0, 0, 5, 5);
        _ttsBtn.Margin = new Thickness(0, 0, 5, 5);
        novelTools.Children.Add(_justifyBtn);
        novelTools.Children.Add(_indentBtn);
        novelTools.Children.Add(_fontWeightBtn);
        novelTools.Children.Add(_readingRulerBtn);
        novelTools.Children.Add(_bionicBtn);
        novelTools.Children.Add(_tocBtn);
        novelTools.Children.Add(_highlightsBtn);
        novelTools.Children.Add(_ttsBtn);
        tabTypography.Children.Add(novelTools);

        // ══════════════════════════════════════════════════
        // TAB 3: GÖRÜNTÜ & ARAÇLAR (Mode, RTL, Crop, Fit, Gap 0/6/12/20, Border, Zoom, Auto-Scroll)
        // ══════════════════════════════════════════════════
        var tabImage = new StackPanel { Visibility = Visibility.Collapsed };
        tabImage.Children.Add(SecHdr("OKUMA MODU & SAYFA DÜZENİ"));
        var modeRow = new WrapPanel();
        _modeWebtoonBtn.Margin = new Thickness(0, 0, 5, 5);
        _modeSingleBtn.Margin = new Thickness(0, 0, 5, 5);
        _modeDoubleBtn.Margin = new Thickness(0, 0, 5, 5);
        _rtlBtn.Margin = new Thickness(0, 0, 5, 5);
        _coverOffsetBtn.Margin = new Thickness(0, 0, 5, 5);
        _autoCropBtn.Margin = new Thickness(0, 0, 5, 5);
        _fitModeBtn.Margin = new Thickness(0, 0, 5, 5);
        _gapBtn.Margin = new Thickness(0, 0, 5, 5);
        _imageBorderBtn = MakeEditorialBtn("Sayfa Çerçevesi: Kapalı", "Açık temalarda beyaz manga sayfalarını ince çerçeveyle ayır");
        _imageBorderBtn.Margin = new Thickness(0, 0, 5, 5);
        _imageBorderBtn.Click += (_, _) =>
        {
            _store.ImagePageBorder = !_store.ImagePageBorder;
            BookReaderEngine.SaveStore(_store);
            ApplyWebtoonItemGap();
            SyncAaStudioVisualStates();
            ShowZenToast(_store.ImagePageBorder ? "Sayfa çerçevesi: Açık" : "Sayfa çerçevesi: Kapalı");
        };
        modeRow.Children.Add(_modeWebtoonBtn);
        modeRow.Children.Add(_modeSingleBtn);
        modeRow.Children.Add(_modeDoubleBtn);
        modeRow.Children.Add(_rtlBtn);
        modeRow.Children.Add(_coverOffsetBtn);
        modeRow.Children.Add(_autoCropBtn);
        modeRow.Children.Add(_fitModeBtn);
        modeRow.Children.Add(_gapBtn);
        modeRow.Children.Add(_imageBorderBtn);
        tabImage.Children.Add(modeRow);

        tabImage.Children.Add(SecHdr("YAKINLAŞTIRMA & OTO-KAYDIRMA"));
        var zoomRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        zoomRow.Children.Add(new TextBlock { Text = "Yakınlaştırma", Foreground = MakeBrush("#B4ABA0"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Width = 86 });
        DockPanel.SetDock(_zoomLbl, Dock.Right);
        zoomRow.Children.Add(_zoomLbl);
        zoomRow.Children.Add(_zoomSlider);
        tabImage.Children.Add(zoomRow);

        var autoRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _autoScrollBtn.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(_autoScrollBtn, Dock.Left);
        DockPanel.SetDock(_autoSpeedLbl, Dock.Right);
        autoRow.Children.Add(_autoScrollBtn);
        autoRow.Children.Add(_autoSpeedLbl);
        autoRow.Children.Add(_autoSpeedSlider);
        tabImage.Children.Add(autoRow);

        _aaTabPanels["appearance"] = tabAppearance;
        _aaTabPanels["typography"] = tabTypography;
        _aaTabPanels["image"] = tabImage;
        panel.Children.Add(tabAppearance);
        panel.Children.Add(tabTypography);
        panel.Children.Add(tabImage);

        // Footer Reset + Log
        panel.Children.Add(new Border { Height = 1, Background = MakeBrush("#2E2A27"), Margin = new Thickness(0, 6, 0, 8) });
        var footerRow = new DockPanel();
        var logBtn = MakeEditorialBtn("Günlük (folio.log)", "Aether Folio tanı günlüğünü aç");
        logBtn.FontSize = 11;
        logBtn.Foreground = MakeBrush("#9A9086");
        logBtn.Click += (_, _) => FolioLogger.OpenLogFile();
        DockPanel.SetDock(logBtn, Dock.Left);
        footerRow.Children.Add(logBtn);

        var resetBtn = MakeEditorialBtn("Varsayılanlara Sıfırla", "Tüm okuma, tema, tipografi ve yakınlaştırma ayarlarını sıfırla");
        resetBtn.HorizontalAlignment = HorizontalAlignment.Right;
        resetBtn.FontSize = 11;
        resetBtn.Foreground = MakeBrush("#B4ABA0");
        resetBtn.Click += (_, _) => ResetReaderPreferences();
        footerRow.Children.Add(resetBtn);
        panel.Children.Add(footerRow);

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 620,
            Content = panel
        };

        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 12, 0),
            Width = 376,
            Background = MakeBrush("#F71E1B19"),
            BorderBrush = MakeBrush("#3D3631"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 12, 16, 12),
            Child = scroller
        };
    }

    private void ToggleAutoCropMargins()
    {
        _store.AutoCropMargins = !_store.AutoCropMargins;
        BookReaderEngine.SaveStore(_store);
        SyncAaStudioVisualStates();
        if (_session != null && !_session.IsNovel)
        {
            _session.AutoCropMargins = _store.AutoCropMargins;
            _session.ClearDecodedCache();
            if (_mode == BookReadingMode.Webtoon)
            {
                var sv = _webtoonScrollViewer;
                double prevRatio = (sv != null && sv.ScrollableHeight > 0)
                    ? Math.Clamp(sv.VerticalOffset / sv.ScrollableHeight, 0, 1)
                    : 0;
                foreach (var vm in _webtoonPages) vm.Image = null;
                _ = PumpVisiblePagesAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (_webtoonScrollViewer != null && _webtoonScrollViewer.ScrollableHeight > 0 && prevRatio > 0.001)
                        _webtoonScrollViewer.ScrollToVerticalOffset(_webtoonScrollViewer.ScrollableHeight * prevRatio);
                }));
            }
            else
            {
                _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
            }
        }
        ShowZenToast(_store.AutoCropMargins ? "Akıllı beyaz kenar kırpma: Açık" : "Akıllı beyaz kenar kırpma: Kapalı");
    }

    private void OpenFolioChangelogWindow()
    {
        var win = new FolioChangelogWindow(
            this,
            hasStaged: _stagedFolioUpdate != null,
            stagedTag: _stagedFolioUpdate?.TagVersion,
            onCheck: () => CheckFolioUpdatesAsync(manual: true),
            onApply: ApplyFolioUpdateNow);
        win.Show();
    }

    private async Task<(bool Available, string Message, bool ReadyToApply)> CheckFolioUpdatesAsync(bool manual)
    {
        if (_checkingFolioUpdate)
            return (false, "Güncelleme kontrolü sürüyor...", _stagedFolioUpdate != null);
        _checkingFolioUpdate = true;
        try
        {
            var repo = string.IsNullOrWhiteSpace(App.Settings.Data.GitHubUpdateRepo)
                ? "MrGazMask26/AetherBrowser"
                : App.Settings.Data.GitHubUpdateRepo;
            var res = await GitHubUpdateService.CheckLatestReleaseDetailedAsync(repo, bypassETag: manual);
            if (!string.Equals(res.Status, "update_available", StringComparison.OrdinalIgnoreCase) || res.Release == null)
            {
                FolioLogger.Info("Updater", $"Check result: {res.Status} ({res.Message})");
                return (false, $"✓ Aether Folio güncel (v{GitHubUpdateService.GetInstalledAppVersion()})", _stagedFolioUpdate != null);
            }

            var existing = GitHubUpdateService.TryGetValidStagedUpdate(res.Release.TagVersion);
            if (existing != null)
            {
                _stagedFolioUpdate = existing;
                _folioUpdateBtn.Content = $"↑ Güncelle ({existing.TagVersion})";
                _folioUpdateBtn.Visibility = Visibility.Visible;
                return (true, $"✓ Aether Folio {existing.TagVersion} kuruluma hazır!", true);
            }

            FolioLogger.Info("Updater", $"Staging update {res.Release.TagVersion} in background...");
            var stageResult = await GitHubUpdateService.StageInPlaceUpdateAsync(res.Release, pct =>
            {
                if (pct % 25 == 0)
                    _ = Dispatcher.BeginInvoke(() => { _folioUpdateBtn.Content = $"↓ %{pct}"; _folioUpdateBtn.Visibility = Visibility.Visible; });
            });
            if (stageResult.Ok && stageResult.Staged != null)
            {
                _stagedFolioUpdate = stageResult.Staged;
                _folioUpdateBtn.Content = $"↑ Güncelle ({stageResult.Staged.TagVersion})";
                _folioUpdateBtn.Visibility = Visibility.Visible;
                FolioLogger.Info("Updater", $"Update staged cleanly: {stageResult.Staged.TagVersion}");
                return (true, $"✓ Aether Folio {stageResult.Staged.TagVersion} indirildi ve kuruluma hazır!", true);
            }
            FolioLogger.Warn("Updater", $"Stage failed: {stageResult.Error}");
            return (true, $"! Güncelleme hazırlanamadı: {stageResult.Error}", false);
        }
        catch (Exception ex)
        {
            FolioLogger.Error("Updater", "CheckFolioUpdatesAsync failed", ex);
            return (false, $"! Kontrol hatası: {ex.Message}", false);
        }
        finally { _checkingFolioUpdate = false; }
    }

    private void ApplyFolioUpdateNow()
    {
        if (_stagedFolioUpdate == null)
        {
            _ = CheckFolioUpdatesAsync(manual: true);
            return;
        }
        SaveCurrentProgress();
        BookReaderEngine.SaveStore(_store);
        string? relaunchArgs = App.OpenWindows.Count == 0 ? "--reader" : null;
        if (GitHubUpdateService.LaunchAtomicInPlaceSwap(_stagedFolioUpdate, relaunch: true, relaunchArgs: relaunchArgs))
            Application.Current.Shutdown();
        else
            ShowZenToast("Güncelleme başlatılamadı");
    }

    private void OpenEpubTocMenu(UIElement? anchor = null)
    {
        if (_session?.IsNovel != true || _session.TocEntries.Count == 0)
        {
            ShowZenToast("Bu dosyada içindekiler tablosu (TOC) bulunmuyor");
            return;
        }
        var menu = new ContextMenu { PlacementTarget = anchor ?? _tocBtn, Placement = PlacementMode.Bottom };
        foreach (var entry in _session.TocEntries)
        {
            var e = entry;
            var mi = new MenuItem { Header = e.Title };
            mi.Click += (_, _) =>
            {
                int idx = Math.Clamp(e.ParagraphIndex, 0, Math.Max(0, _novelParagraphBlocks.Count - 1));
                if (idx >= 0 && idx < _novelParagraphBlocks.Count)
                {
                    if (_novelParagraphBlocks[idx].Tag is FrameworkContentElement fce) fce.BringIntoView();
                    else _novelParagraphBlocks[idx].BringIntoView();
                }
                CloseAaPopover();
            };
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private void OpenHighlightsMenu()
    {
        if (_session == null || !_session.IsNovel)
        {
            ShowZenToast("Vurgular yalnızca EPUB / TXT kitaplarında kullanılır");
            return;
        }
        if (!_store.Highlights.TryGetValue(_session.SourcePath, out var list) || list.Count == 0)
        {
            ShowZenToast("Bu kitapta henüz vurgu yok — metin seçip sağ tıklayın");
            return;
        }
        var menu = new ContextMenu { PlacementTarget = _highlightsBtn, Placement = PlacementMode.Bottom };
        foreach (var h in list.ToList())
        {
            var rec = h;
            var snippet = rec.Text.Length > 44 ? rec.Text[..44] + "…" : rec.Text;
            var headerText = string.IsNullOrWhiteSpace(rec.Note)
                ? $"“{snippet}”"
                : $"“{snippet}”  —  ✎ {(rec.Note.Length > 26 ? rec.Note[..26] + "…" : rec.Note)}";
            var mi = new MenuItem { Header = headerText };
            mi.Click += (_, _) =>
            {
                var found = _novelParagraphBlocks.FirstOrDefault(b => b.Text.Contains(rec.Text, StringComparison.OrdinalIgnoreCase));
                if (found?.Tag is Paragraph p) p.BringIntoView();
                CloseAaPopover();
            };
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        var exportMd = new MenuItem { Header = "↑ Notları & Vurguları Dışa Aktar (.md)..." };
        exportMd.Click += (_, _) =>
        {
            var sfd = new SaveFileDialog
            {
                Title = "Vurgular ve Notları Dışa Aktar (Markdown)",
                Filter = "Markdown Dosyası|*.md|Metin Dosyası|*.txt",
                FileName = $"{CleanDisplayName(_session.DisplayName)}_Notlar.md"
            };
            if (sfd.ShowDialog(this) == true)
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"# {_session.DisplayName} — Aether Folio Notları");
                sb.AppendLine($"_Dışa aktarma: {DateTime.Now:yyyy-MM-dd HH:mm}_");
                sb.AppendLine();
                foreach (var h in list)
                {
                    sb.AppendLine($"> {h.Text}");
                    if (!string.IsNullOrWhiteSpace(h.Note))
                        sb.AppendLine($"\n**Not:** {h.Note}");
                    sb.AppendLine();
                }
                File.WriteAllText(sfd.FileName, sb.ToString(), System.Text.Encoding.UTF8);
                ShowZenToast($"Notlar dışa aktarıldı: {Path.GetFileName(sfd.FileName)}");
            }
        };
        menu.Items.Add(exportMd);
        var clear = new MenuItem { Header = "Bu Kitabın Tüm Vurgularını Temizle" };
        clear.Click += (_, _) =>
        {
            _store.Highlights.Remove(_session.SourcePath);
            BookReaderEngine.SaveStore(_store);
            SyncAaStudioVisualStates();
            ReRenderNovelPreservingScroll();
            ShowZenToast("Vurgular temizlendi");
        };
        menu.Items.Add(clear);
        menu.IsOpen = true;
    }

    private void ToggleReadAloudTts()
    {
        if (_ttsProcess != null && !_ttsProcess.HasExited)
        {
            StopTts();
            ShowZenToast("Sesli okuma durduruldu");
            return;
        }
        if (_session?.IsNovel != true || string.IsNullOrWhiteSpace(_session.NovelText))
        {
            ShowZenToast("Sesli okuma yalnızca EPUB / TXT metin kitaplarında çalışır");
            return;
        }
        // Start reading from roughly the current scroll position instead of always from page 1!
        var text = _session.NovelText;
        double ratio = _singleAndNovelScroll.ScrollableHeight > 0
            ? Math.Clamp(_singleAndNovelScroll.VerticalOffset / _singleAndNovelScroll.ScrollableHeight, 0, 0.95)
            : 0;
        int startPos = (int)(text.Length * ratio);
        if (startPos > 0)
        {
            int nextSpace = text.IndexOf(' ', startPos);
            if (nextSpace > 0 && nextSpace - startPos < 80) startPos = nextSpace + 1;
        }
        var slice = text.Substring(startPos, Math.Min(4000, text.Length - startPos));
        // Strip internal EPUB illustration markers so SpeechSynthesizer never reads file paths aloud
        slice = System.Text.RegularExpressions.Regex.Replace(slice, @"\[\[AETHER_IMG:[^\]]+\]\]", " ");
        StartTts(slice);
    }

    private void StartTts(string text)
    {
        StopTts();
        try
        {
            _ttsTempFile = Path.Combine(Path.GetTempPath(), $"aether_tts_{Guid.NewGuid():N}.txt");
            File.WriteAllText(_ttsTempFile, text, new System.Text.UTF8Encoding(true));
            var safePath = _ttsTempFile.Replace("'", "''");
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -Command \"Add-Type -AssemblyName System.Speech; $t = Get-Content -LiteralPath '{safePath}' -Raw -Encoding UTF8; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.Speak($t)\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            var started = Process.Start(psi);
            _ttsProcess = started;
            if (started != null)
            {
                started.EnableRaisingEvents = true;
                started.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(_ttsProcess, started)) StopTts();
                });
            }
            _ttsBtn.Content = "Sesli Okumayı Durdur";
            SetPillActive(_ttsBtn, true);
            ShowZenToast("Sesli okuma başladı");
        }
        catch { ShowZenToast("Sesli okuma başlatılamadı"); }
    }

    private void StopTts()
    {
        try { if (_ttsProcess != null && !_ttsProcess.HasExited) _ttsProcess.Kill(); } catch { }
        try { _ttsProcess?.Dispose(); } catch { }
        _ttsProcess = null;
        try { if (!string.IsNullOrEmpty(_ttsTempFile) && File.Exists(_ttsTempFile)) File.Delete(_ttsTempFile); } catch { }
        _ttsTempFile = null;
        if (_ttsBtn != null)
        {
            _ttsBtn.Content = "Sesli Oku";
            SetPillActive(_ttsBtn, false);
        }
    }

    private void ApplyEditorialWindowResources()
    {
        try
        {
            var xaml = """
                <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                    <SolidColorBrush x:Key="FolioAccent" Color="#C86D44"/>
                    <SolidColorBrush x:Key="FolioAccentSoft" Color="#38C86D44"/>
                    <SolidColorBrush x:Key="FolioAccentHover" Color="#AAC86D44"/>
                    <Style x:Key="EditorialButtonStyle" TargetType="Button">
                        <Setter Property="Background" Value="#24201D"/>
                        <Setter Property="Foreground" Value="#E3DDD3"/>
                        <Setter Property="BorderBrush" Value="#36312C"/>
                        <Setter Property="BorderThickness" Value="1"/>
                        <Setter Property="Padding" Value="11,5"/>
                        <Setter Property="FontSize" Value="12"/>
                        <Setter Property="Cursor" Value="Hand"/>
                        <Setter Property="Focusable" Value="False"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="Button">
                                    <Border x:Name="bd" Background="{TemplateBinding Background}"
                                            BorderBrush="{TemplateBinding BorderBrush}"
                                            BorderThickness="{TemplateBinding BorderThickness}"
                                            CornerRadius="5" Padding="{TemplateBinding Padding}">
                                        <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="IsMouseOver" Value="True">
                                            <Setter TargetName="bd" Property="Background" Value="#2F2A26"/>
                                            <Setter TargetName="bd" Property="BorderBrush" Value="{DynamicResource FolioAccent}"/>
                                            <Setter Property="Foreground" Value="#FFFFFF"/>
                                        </Trigger>
                                        <Trigger Property="IsEnabled" Value="False">
                                            <Setter Property="Opacity" Value="0.32"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style x:Key="EditorialIconButtonStyle" TargetType="Button">
                        <Setter Property="Background" Value="Transparent"/>
                        <Setter Property="Foreground" Value="{DynamicResource FolioIconFg}"/>
                        <Setter Property="BorderBrush" Value="Transparent"/>
                        <Setter Property="BorderThickness" Value="1"/>
                        <Setter Property="Width" Value="30"/>
                        <Setter Property="Height" Value="28"/>
                        <Setter Property="FontFamily" Value="Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets"/>
                        <Setter Property="FontSize" Value="13"/>
                        <Setter Property="Cursor" Value="Hand"/>
                        <Setter Property="Focusable" Value="False"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="Button">
                                    <Border x:Name="bd" Background="{TemplateBinding Background}"
                                            BorderBrush="{TemplateBinding BorderBrush}"
                                            BorderThickness="1" CornerRadius="5">
                                        <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="IsMouseOver" Value="True">
                                            <Setter TargetName="bd" Property="Background" Value="{DynamicResource FolioIconHoverBg}"/>
                                            <Setter Property="Foreground" Value="{DynamicResource FolioIconHoverFg}"/>
                                        </Trigger>
                                        <Trigger Property="IsEnabled" Value="False">
                                            <Setter Property="Opacity" Value="0.28"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style x:Key="ThemeSwatchStyle" TargetType="Button">
                        <Setter Property="Cursor" Value="Hand"/>
                        <Setter Property="Focusable" Value="False"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="Button">
                                    <Border x:Name="bd" Background="{TemplateBinding Background}"
                                            BorderBrush="{TemplateBinding BorderBrush}"
                                            BorderThickness="{TemplateBinding BorderThickness}"
                                            CornerRadius="5" Padding="{TemplateBinding Padding}">
                                        <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="IsMouseOver" Value="True">
                                            <Setter TargetName="bd" Property="BorderBrush" Value="{DynamicResource FolioAccent}"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style TargetType="TreeViewItem">
                        <Setter Property="Foreground" Value="{DynamicResource FolioTreeFg}"/>
                        <Setter Property="Padding" Value="4,3"/>
                        <Setter Property="Background" Value="Transparent"/>
                        <Setter Property="BorderThickness" Value="0"/>
                        <Style.Resources>
                            <SolidColorBrush x:Key="{x:Static SystemColors.HighlightBrushKey}" Color="#38C86D44"/>
                            <SolidColorBrush x:Key="{x:Static SystemColors.HighlightTextBrushKey}" Color="#C86D44"/>
                            <SolidColorBrush x:Key="{x:Static SystemColors.InactiveSelectionHighlightBrushKey}" Color="#26C86D44"/>
                            <SolidColorBrush x:Key="{x:Static SystemColors.InactiveSelectionHighlightTextBrushKey}" Color="#C86D44"/>
                        </Style.Resources>
                    </Style>
                    <Style TargetType="ScrollBar">
                        <Setter Property="Width" Value="7"/>
                        <Setter Property="MinWidth" Value="7"/>
                        <Setter Property="Background" Value="Transparent"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ScrollBar">
                                    <Grid Background="Transparent" Margin="1,2">
                                        <Track x:Name="PART_Track" IsDirectionReversed="True">
                                            <Track.Thumb>
                                                <Thumb>
                                                    <Thumb.Template>
                                                        <ControlTemplate TargetType="Thumb">
                                                            <Border x:Name="tb" Background="{DynamicResource FolioScrollThumb}" CornerRadius="3"/>
                                                            <ControlTemplate.Triggers>
                                                                <Trigger Property="IsMouseOver" Value="True">
                                                                    <Setter TargetName="tb" Property="Background" Value="{DynamicResource FolioAccentHover}"/>
                                                                </Trigger>
                                                            </ControlTemplate.Triggers>
                                                        </ControlTemplate>
                                                    </Thumb.Template>
                                                </Thumb>
                                            </Track.Thumb>
                                        </Track>
                                    </Grid>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                        <Style.Triggers>
                            <Trigger Property="Orientation" Value="Horizontal">
                                <Setter Property="Width" Value="Auto"/>
                                <Setter Property="MinWidth" Value="0"/>
                                <Setter Property="Height" Value="7"/>
                                <Setter Property="MinHeight" Value="7"/>
                                <Setter Property="Template">
                                    <Setter.Value>
                                        <ControlTemplate TargetType="ScrollBar">
                                            <Grid Background="Transparent" Margin="2,1">
                                                <Track x:Name="PART_Track" IsDirectionReversed="False">
                                                    <Track.Thumb>
                                                        <Thumb>
                                                            <Thumb.Template>
                                                                <ControlTemplate TargetType="Thumb">
                                                                    <Border x:Name="tb" Background="{DynamicResource FolioScrollThumb}" CornerRadius="3"/>
                                                                    <ControlTemplate.Triggers>
                                                                        <Trigger Property="IsMouseOver" Value="True">
                                                                            <Setter TargetName="tb" Property="Background" Value="{DynamicResource FolioAccentHover}"/>
                                                                        </Trigger>
                                                                    </ControlTemplate.Triggers>
                                                                </ControlTemplate>
                                                            </Thumb.Template>
                                                        </Thumb>
                                                    </Track.Thumb>
                                                </Track>
                                            </Grid>
                                        </ControlTemplate>
                                    </Setter.Value>
                                </Setter>
                            </Trigger>
                        </Style.Triggers>
                    </Style>
                    <Style TargetType="Slider">
                        <Setter Property="Focusable" Value="False"/>
                        <Setter Property="Cursor" Value="Hand"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="Slider">
                                    <Grid Height="18" Background="Transparent">
                                        <Border Height="3" CornerRadius="1.5" VerticalAlignment="Center" Background="#3A342F"/>
                                        <Track x:Name="PART_Track" VerticalAlignment="Center">
                                            <Track.DecreaseRepeatButton>
                                                <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
                                                    <RepeatButton.Template>
                                                        <ControlTemplate TargetType="RepeatButton">
                                                            <Border Height="3" CornerRadius="1.5,0,0,1.5" Background="{DynamicResource FolioAccent}" VerticalAlignment="Center"/>
                                                        </ControlTemplate>
                                                    </RepeatButton.Template>
                                                </RepeatButton>
                                            </Track.DecreaseRepeatButton>
                                            <Track.IncreaseRepeatButton>
                                                <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
                                                    <RepeatButton.Template>
                                                        <ControlTemplate TargetType="RepeatButton">
                                                            <Border Height="14" Background="Transparent"/>
                                                        </ControlTemplate>
                                                    </RepeatButton.Template>
                                                </RepeatButton>
                                            </Track.IncreaseRepeatButton>
                                            <Track.Thumb>
                                                <Thumb Width="12" Height="12" Focusable="False">
                                                    <Thumb.Template>
                                                        <ControlTemplate TargetType="Thumb">
                                                            <Ellipse Fill="#EFE9E0" Stroke="{DynamicResource FolioAccent}" StrokeThickness="1.8"/>
                                                        </ControlTemplate>
                                                    </Thumb.Template>
                                                </Thumb>
                                            </Track.Thumb>
                                        </Track>
                                    </Grid>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style TargetType="ComboBoxItem">
                        <Setter Property="Foreground" Value="#E3DDD3"/>
                        <Setter Property="Padding" Value="9,6"/>
                        <Setter Property="Cursor" Value="Hand"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ComboBoxItem">
                                    <Border x:Name="bd" Background="Transparent" CornerRadius="4" Padding="{TemplateBinding Padding}">
                                        <ContentPresenter/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="IsHighlighted" Value="True">
                                            <Setter TargetName="bd" Property="Background" Value="{DynamicResource FolioAccentSoft}"/>
                                            <Setter Property="Foreground" Value="#FFFFFF"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style TargetType="ComboBox">
                        <Setter Property="Foreground" Value="#E3DDD3"/>
                        <Setter Property="Background" Value="#161412"/>
                        <Setter Property="BorderBrush" Value="#342F2B"/>
                        <Setter Property="FontSize" Value="12"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ComboBox">
                                    <Grid>
                                        <ToggleButton Focusable="False" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}" ClickMode="Press">
                                            <ToggleButton.Template>
                                                <ControlTemplate TargetType="ToggleButton">
                                                    <Border Background="{Binding Background, RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                                            BorderBrush="{Binding BorderBrush, RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                                            BorderThickness="1" CornerRadius="4">
                                                        <Grid>
                                                            <Grid.ColumnDefinitions>
                                                                <ColumnDefinition Width="*"/>
                                                                <ColumnDefinition Width="22"/>
                                                            </Grid.ColumnDefinitions>
                                                            <TextBlock Grid.Column="1" Text="▾" Foreground="#9A9086" FontSize="11" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                                        </Grid>
                                                    </Border>
                                                </ControlTemplate>
                                            </ToggleButton.Template>
                                        </ToggleButton>
                                        <ContentPresenter IsHitTestVisible="False" Content="{TemplateBinding SelectionBoxItem}" Margin="9,4,24,4" VerticalAlignment="Center">
                                            <ContentPresenter.Resources>
                                                <Style TargetType="TextBlock">
                                                    <Setter Property="TextTrimming" Value="CharacterEllipsis"/>
                                                </Style>
                                            </ContentPresenter.Resources>
                                        </ContentPresenter>
                                        <Popup IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False">
                                            <Border MinWidth="{TemplateBinding ActualWidth}" MaxHeight="260" Margin="0,3,0,0"
                                                    Background="#F51C1917" BorderBrush="#3D3631" BorderThickness="1" CornerRadius="5" Padding="3">
                                                <ScrollViewer VerticalScrollBarVisibility="Auto">
                                                    <StackPanel IsItemsHost="True"/>
                                                </ScrollViewer>
                                            </Border>
                                        </Popup>
                                    </Grid>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style TargetType="ContextMenu">
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ContextMenu">
                                    <Border Background="#F51E1B19" BorderBrush="#3D3631" BorderThickness="1" CornerRadius="6" Padding="4">
                                        <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" MaxHeight="440">
                                            <StackPanel IsItemsHost="True"/>
                                        </ScrollViewer>
                                    </Border>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style TargetType="MenuItem">
                        <Setter Property="Foreground" Value="#E3DDD3"/>
                        <Setter Property="FontSize" Value="12"/>
                        <Setter Property="Padding" Value="10,6"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="MenuItem">
                                    <Grid>
                                        <Border x:Name="bd" Background="Transparent" CornerRadius="4" Padding="{TemplateBinding Padding}">
                                            <DockPanel>
                                                <TextBlock x:Name="SubArrow" Text="▸" DockPanel.Dock="Right" Foreground="#B4ABA0"
                                                           FontSize="11" Margin="14,0,0,0" VerticalAlignment="Center" Visibility="Collapsed"/>
                                                <ContentPresenter ContentSource="Header" VerticalAlignment="Center"/>
                                            </DockPanel>
                                        </Border>
                                        <Popup x:Name="PART_Popup" Placement="Right" HorizontalOffset="2" VerticalOffset="-4"
                                               IsOpen="{TemplateBinding IsSubmenuOpen}" AllowsTransparency="True" Focusable="False">
                                            <Border Background="#F51E1B19" BorderBrush="#3D3631" BorderThickness="1"
                                                    CornerRadius="6" Padding="4" MinWidth="160">
                                                <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/>
                                            </Border>
                                        </Popup>
                                    </Grid>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property="Role" Value="SubmenuHeader">
                                            <Setter TargetName="SubArrow" Property="Visibility" Value="Visible"/>
                                        </Trigger>
                                        <Trigger Property="IsHighlighted" Value="True">
                                            <Setter TargetName="bd" Property="Background" Value="{DynamicResource FolioAccentSoft}"/>
                                            <Setter Property="Foreground" Value="#FFFFFF"/>
                                            <Setter TargetName="SubArrow" Property="Foreground" Value="#FFFFFF"/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                </ResourceDictionary>
                """;
            var dict = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
            Resources.MergedDictionaries.Add(dict);
        }
        catch { }
    }

    private Button MakeEditorialBtn(string text, string tip) => new()
    {
        Content = text,
        ToolTip = tip,
        Style = (Style)Resources["EditorialButtonStyle"]
    };

    private Button MakeIconBtn(string glyph, string tip)
    {
        var b = new Button
        {
            Content = glyph,
            ToolTip = tip,
            Style = (Style)Resources["EditorialIconButtonStyle"]
        };
        _chromeIconBtns.Add(b);
        return b;
    }

    // ═══════════════════════════════════════════════════════════
    // HELPERS
    // ═══════════════════════════════════════════════════════════

    private Button MakePill(string text, string tip) => new()
    {
        Content = text,
        ToolTip = tip,
        Style = (TryFindResource("EditorialButtonStyle") as Style) ?? (Application.Current.TryFindResource("PillButton") as Style)
    };

    private static SolidColorBrush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var found = FindDescendant<T>(child);
            if (found != null) return found;
        }
        return null;
    }
}
