using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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
    private readonly Button _resumeBtn;
    private readonly Button _prevChBtn;
    private readonly ComboBox _chapterCombo;
    private readonly Button _nextChBtn;
    private readonly Button _modeBtn;
    private readonly Button _rtlBtn;
    private readonly Button _coverOffsetBtn;
    private readonly Button _eyeCareBtn;
    private readonly Button _bookmarkBtn;
    private readonly Button _novelThemeBtn;
    private readonly Button _autoScrollBtn;
    private readonly Slider _autoSpeedSlider;
    private readonly TextBlock _autoSpeedLbl;
    private readonly Slider _zoomSlider;
    private readonly TextBlock _zoomLbl;

    // Left Library Panel
    private readonly ColumnDefinition _libCol;
    private readonly ColumnDefinition _splitterCol;
    private readonly Border _libraryPanel;
    private readonly GridSplitter _splitter;
    private readonly TextBox _librarySearchBox;
    private readonly TreeView _libraryTree;

    // Main Reader Viewport
    private readonly Grid _viewportHost;
    private readonly ItemsControl _webtoonList;
    private readonly ScrollViewer _singleAndNovelScroll;
    private readonly StackPanel _singleAndNovelPanel;
    private readonly Grid _welcomeDropZone;
    private readonly Border _eyeCareOverlay;
    private readonly Border _zenToast;
    private readonly TextBlock _zenToastText;
    private readonly DispatcherTimer _zenToastTimer;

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
    private bool _mangaRtl;
    private bool _coverOffset;
    private string _eyeCareFilter = "none";
    private string _novelTheme = "night";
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

    // Async & Timers
    private CancellationTokenSource? _chapterCts;
    private CancellationTokenSource? _preloadCts;
    private readonly DispatcherTimer _progressSaveTimer;
    private readonly DispatcherTimer _decodeDebounceTimer;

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
        _store = BookReaderEngine.LoadStore();
        if (Enum.TryParse<BookReadingMode>(_store.PreferredMode, out var savedMode)) _mode = savedMode;
        _mangaRtl = _store.MangaRtl;
        _coverOffset = _store.CoverPageOffset;
        _eyeCareFilter = string.IsNullOrWhiteSpace(_store.EyeCareFilter) ? "none" : _store.EyeCareFilter;
        _novelTheme = string.IsNullOrWhiteSpace(_store.NovelTheme) ? "night" : _store.NovelTheme;
        _zoomScale = Math.Clamp(_store.PreferredZoom <= 0 ? 1.0 : _store.PreferredZoom, 0.4, 2.0);
        _autoScrollSpeed = Math.Clamp(_store.AutoScrollSpeed <= 0 ? 3.0 : _store.AutoScrollSpeed, 1.0, 10.0);

        Title = "Book Reader V2";
        Width = 1260;
        Height = 860;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = MakeBrush("#0B0D14");
        Foreground = Brushes.White;
        AllowDrop = true;

        _progressSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _progressSaveTimer.Tick += (_, _) => { _progressSaveTimer.Stop(); SaveCurrentProgress(); };

        _decodeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        _decodeDebounceTimer.Tick += (_, _) => { _decodeDebounceTimer.Stop(); _ = PumpVisiblePagesAsync(); };

        _zenToastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2100) };
        _zenToastTimer.Tick += (_, _) => { _zenToastTimer.Stop(); HideZenToast(); };

        var root = new DockPanel();

        // ═══════════════════════════════════════════════════════════
        // TOP TOOLBAR
        // ═══════════════════════════════════════════════════════════
        var bar = new DockPanel { LastChildFill = false };
        _toolbarHost = new Border
        {
            Background = MakeBrush("#121520"),
            BorderBrush = MakeBrush("#1F2638"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(8, 6, 10, 6),
            Child = bar
        };
        DockPanel.SetDock(_toolbarHost, Dock.Top);

        var libBtn = MakePill("☰", "Kütüphane kenar çubuğunu göster/gizle (B)");
        libBtn.Padding = new Thickness(9, 4, 9, 4);
        libBtn.Margin = new Thickness(0, 0, 6, 0);
        _libToggleBtn = new ToggleButtonLike(libBtn, true);
        libBtn.Click += (_, _) => ToggleLibrarySidebar();
        bar.Children.Add(libBtn);

        var openFileBtn = MakePill("📂 Dosya", "CBZ, ZIP veya TXT dosyası aç (Ctrl+O)");
        openFileBtn.Margin = new Thickness(0, 0, 5, 0);
        openFileBtn.Click += (_, _) => PickAndOpenFile();
        bar.Children.Add(openFileBtn);

        var openFolderBtn = MakePill("📁 Klasör", "Seri veya kütüphane klasörü aç (Ctrl+Shift+O)");
        openFolderBtn.Margin = new Thickness(0, 0, 8, 0);
        openFolderBtn.Click += (_, _) => PickAndOpenFolder();
        bar.Children.Add(openFolderBtn);

        _resumeBtn = MakePill("▶ Devam", "Kaldığın yerden devam et");
        _resumeBtn.Background = MakeBrush("#312E81");
        _resumeBtn.BorderBrush = MakeBrush("#6366F1");
        _resumeBtn.Margin = new Thickness(0, 0, 8, 0);
        _resumeBtn.Visibility = Visibility.Collapsed;
        _resumeBtn.Click += (_, _) => ResumeLastReading();
        bar.Children.Add(_resumeBtn);

        _prevChBtn = MakePill("◀", "Önceki bölüm (Ctrl+← / [ / P)");
        _prevChBtn.Padding = new Thickness(8, 4, 8, 4);
        _prevChBtn.Margin = new Thickness(0, 0, 3, 0);
        _prevChBtn.IsEnabled = false;
        _prevChBtn.Click += (_, _) => OpenSibling(-1);
        bar.Children.Add(_prevChBtn);

        _chapterCombo = new ComboBox
        {
            Width = 210,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0),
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

        _nextChBtn = MakePill("▶", "Sonraki bölüm (Ctrl+→ / ] / N)");
        _nextChBtn.Padding = new Thickness(8, 4, 8, 4);
        _nextChBtn.Margin = new Thickness(0, 0, 8, 0);
        _nextChBtn.IsEnabled = false;
        _nextChBtn.Click += (_, _) => OpenSibling(+1);
        bar.Children.Add(_nextChBtn);

        _modeBtn = MakePill(ModeButtonText(_mode), "Okuma modunu değiştir: Webtoon / Tek Sayfa / Çift Sayfa (M)");
        _modeBtn.Margin = new Thickness(0, 0, 5, 0);
        _modeBtn.Click += (_, _) => CycleReadingMode();
        bar.Children.Add(_modeBtn);

        _rtlBtn = MakePill(_mangaRtl ? "⇄ RTL" : "⇄ LTR", "Çift Sayfada Manga Sağdan-Sola (RTL) okuma yönünü aç/kapat (R)");
        _rtlBtn.Margin = new Thickness(0, 0, 4, 0);
        _rtlBtn.Visibility = _mode == BookReadingMode.DoublePage ? Visibility.Visible : Visibility.Collapsed;
        _rtlBtn.Click += (_, _) => ToggleMangaRtl();
        bar.Children.Add(_rtlBtn);

        _coverOffsetBtn = MakePill(_coverOffset ? "📘 Kapak: Tek" : "📘 Kapak: Çift", "Çift Sayfada 1. sayfayı (kapak) tek göster, kalanları 2-3, 4-5 eşleştir");
        _coverOffsetBtn.Margin = new Thickness(0, 0, 6, 0);
        _coverOffsetBtn.Visibility = _mode == BookReadingMode.DoublePage ? Visibility.Visible : Visibility.Collapsed;
        _coverOffsetBtn.Click += (_, _) => ToggleCoverOffset();
        bar.Children.Add(_coverOffsetBtn);

        _eyeCareBtn = MakePill(EyeCareButtonText(_eyeCareFilter), "Göz Koruma Filtresi: Normal / Sepya / Gece / Kehribar");
        _eyeCareBtn.Margin = new Thickness(0, 0, 6, 0);
        _eyeCareBtn.Click += (_, _) => CycleEyeCareFilter();
        bar.Children.Add(_eyeCareBtn);

        _autoScrollBtn = MakePill("⏬ Oto-Kaydır", "Otomatik akıcı kaydırmayı başlat/durdur (A)");
        _autoScrollBtn.Margin = new Thickness(0, 0, 4, 0);
        _autoScrollBtn.Click += (_, _) => ToggleAutoScroll();
        bar.Children.Add(_autoScrollBtn);

        _autoSpeedSlider = new Slider
        {
            Minimum = 0.5,
            Maximum = 10.0,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(_autoScrollSpeed, 0.5, 10.0),
            Width = 72,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            ToolTip = "Oto-Kaydırma Hızı (0.5x – 10.0x • Kısayol: Shift+↑/↓ veya Shift+Tekerlek)"
        };
        _autoSpeedLbl = new TextBlock
        {
            Text = $"{_autoScrollSpeed:0.0}x",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#94A3B8"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 11.5,
            Width = 34,
            Margin = new Thickness(0, 0, 6, 0),
            TextAlignment = TextAlignment.Left
        };
        _autoSpeedSlider.ValueChanged += (_, args) => SetAutoScrollSpeed(args.NewValue, showToast: _focusMode);
        bar.Children.Add(_autoSpeedSlider);
        bar.Children.Add(_autoSpeedLbl);

        var focusBtn = MakePill("🌙 Odak (Z)", "Çerçevesiz tam ekran odak okuma modu (Z / F11 / ESC)");
        focusBtn.Margin = new Thickness(0, 0, 6, 0);
        focusBtn.Click += (_, _) => ToggleFocusMode();
        bar.Children.Add(focusBtn);

        _bookmarkBtn = MakePill("★", "Yer İmleri (Sol tık: listeyi aç • Ctrl+D: mevcut sayfayı ekle/kaldır)");
        _bookmarkBtn.Padding = new Thickness(8, 4, 8, 4);
        _bookmarkBtn.Margin = new Thickness(0, 0, 6, 0);
        _bookmarkBtn.Click += (_, _) => OpenBookmarksMenu();
        bar.Children.Add(_bookmarkBtn);

        _novelThemeBtn = MakePill("Tema", "Novel / EPUB okuma teması (Gece / Sepya / AMOLED / Kağıt)");
        _novelThemeBtn.Margin = new Thickness(0, 0, 6, 0);
        _novelThemeBtn.Visibility = Visibility.Collapsed;
        _novelThemeBtn.Click += (_, _) => CycleNovelTheme();
        bar.Children.Add(_novelThemeBtn);

        // Right-aligned controls
        var helpBtn = MakePill("⌨", "Kontrol tuşları ve kısayollar rehberi (F1 / H / ?)");
        helpBtn.Padding = new Thickness(8, 4, 8, 4);
        helpBtn.Margin = new Thickness(6, 0, 0, 0);
        helpBtn.Click += (_, _) => ShowShortcutsDialog();
        DockPanel.SetDock(helpBtn, Dock.Right);
        bar.Children.Add(helpBtn);

        _zoomLbl = new TextBlock
        {
            Text = $"%{(int)Math.Round(_zoomScale * 100)}",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MakeBrush("#CBD5E1"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Width = 42,
            TextAlignment = TextAlignment.Center
        };
        DockPanel.SetDock(_zoomLbl, Dock.Right);
        bar.Children.Add(_zoomLbl);

        _zoomSlider = new Slider
        {
            Minimum = 0.4,
            Maximum = 2.0,
            Value = _zoomScale,
            Width = 105,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
            ToolTip = "Yakınlaştırma (%40 – %200, Ctrl+Tekerlek)"
        };
        _zoomSlider.ValueChanged += (_, args) => ApplyZoom(args.NewValue);
        DockPanel.SetDock(_zoomSlider, Dock.Right);
        bar.Children.Add(_zoomSlider);

        var zoomIcon = new TextBlock { Text = "🔍", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };
        DockPanel.SetDock(zoomIcon, Dock.Right);
        bar.Children.Add(zoomIcon);

        root.Children.Add(_toolbarHost);

        // ═══════════════════════════════════════════════════════════
        // BOTTOM STATUS BAR
        // ═══════════════════════════════════════════════════════════
        var bottomDock = new DockPanel { LastChildFill = false };
        _bottomBar = new Border
        {
            Background = MakeBrush("#10131E"),
            BorderBrush = MakeBrush("#1F2638"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 5, 12, 5),
            Child = bottomDock
        };
        DockPanel.SetDock(_bottomBar, Dock.Bottom);

        _statusLbl = new TextBlock
        {
            Text = "Book Reader V2 hazır — Bir dosya veya klasör seçin.",
            Foreground = MakeBrush("#CBD5E1"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Sayfaya atlamak için tıkla (Kısayol: G)"
        };
        _statusLbl.MouseLeftButtonUp += (_, _) => ShowGoToPageDialog();
        bottomDock.Children.Add(_statusLbl);

        _nextPageBtn = MakePill("Sonraki Sayfa ▶", "Sonraki sayfa (→ / Space)");
        _nextPageBtn.Margin = new Thickness(4, 0, 0, 0);
        _nextPageBtn.Visibility = Visibility.Collapsed;
        _nextPageBtn.Click += (_, _) => StepPage(+1);
        DockPanel.SetDock(_nextPageBtn, Dock.Right);
        bottomDock.Children.Add(_nextPageBtn);

        _prevPageBtn = MakePill("◀ Önceki Sayfa", "Önceki sayfa (← / PageUp)");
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
            Width = 120,
            Height = 7,
            Margin = new Thickness(10, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = MakeBrush("#1E293B"),
            Foreground = MakeBrush("#818CF8"),
            BorderThickness = new Thickness(0)
        };
        DockPanel.SetDock(_progressBar, Dock.Right);
        bottomDock.Children.Add(_progressBar);

        _preloadLbl = new TextBlock
        {
            Text = "",
            Foreground = MakeBrush("#34D399"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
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
        _libCol = new ColumnDefinition { Width = new GridLength(270), MinWidth = 0 };
        _splitterCol = new ColumnDefinition { Width = new GridLength(4) };
        mainGrid.ColumnDefinitions.Add(_libCol);
        mainGrid.ColumnDefinitions.Add(_splitterCol);
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Library Sidebar
        var libDock = new DockPanel();
        var libHdr = new DockPanel { Margin = new Thickness(10, 10, 10, 6), LastChildFill = false };
        libHdr.Children.Add(new TextBlock
        {
            Text = "📚 Kütüphane",
            FontWeight = FontWeights.Bold,
            FontSize = 13.5,
            Foreground = MakeBrush("#E2E8F0"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var refreshBtn = MakePill("🔄", "Kütüphaneyi yenile (F5)");
        refreshBtn.Padding = new Thickness(6, 2, 6, 2);
        refreshBtn.Click += (_, _) => RefreshLibrary();
        DockPanel.SetDock(refreshBtn, Dock.Right);
        libHdr.Children.Add(refreshBtn);

        var addRootBtn = MakePill("➕", "Kütüphaneye klasör ekle");
        addRootBtn.Padding = new Thickness(6, 2, 6, 2);
        addRootBtn.Margin = new Thickness(0, 0, 4, 0);
        addRootBtn.Click += (_, _) => PickAndAddLibraryRoot();
        DockPanel.SetDock(addRootBtn, Dock.Right);
        libHdr.Children.Add(addRootBtn);
        DockPanel.SetDock(libHdr, Dock.Top);
        libDock.Children.Add(libHdr);

        _librarySearchBox = new TextBox
        {
            Margin = new Thickness(10, 0, 10, 8),
            Padding = new Thickness(8, 5, 8, 5),
            Background = MakeBrush("#0B0E17"),
            Foreground = MakeBrush("#E2E8F0"),
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#243047"),
            BorderThickness = new Thickness(1),
            FontSize = 12,
            ToolTip = "Kütüphanede seri veya bölüm ara..."
        };
        _librarySearchBox.TextChanged += (_, _) => RefreshLibrary();
        DockPanel.SetDock(_librarySearchBox, Dock.Top);
        libDock.Children.Add(_librarySearchBox);

        _libraryTree = new TreeView
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = MakeBrush("#CBD5E1"),
            Padding = new Thickness(4, 0, 4, 10)
        };
        _libraryTree.SelectedItemChanged += (_, e) =>
        {
            if (e.NewValue is TreeViewItem tvi && tvi.Tag is string path && !string.IsNullOrWhiteSpace(path))
                _ = OpenSourceAsync(path);
        };
        libDock.Children.Add(_libraryTree);

        _libraryPanel = new Border
        {
            Background = MakeBrush("#0F121D"),
            BorderBrush = MakeBrush("#1F2638"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = libDock
        };
        Grid.SetColumn(_libraryPanel, 0);
        mainGrid.Children.Add(_libraryPanel);

        _splitter = new GridSplitter
        {
            Width = 4,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = MakeBrush("#161C2C"),
            ShowsPreview = false
        };
        Grid.SetColumn(_splitter, 1);
        mainGrid.Children.Add(_splitter);

        // Main Viewport Host
        _viewportHost = new Grid { Background = MakeBrush("#090B11") };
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
        _viewportHost.Children.Add(_singleAndNovelScroll);

        // 3. Welcome Drop Zone
        _welcomeDropZone = BuildWelcomeDropZone();
        _viewportHost.Children.Add(_welcomeDropZone);

        // 3.5 Eye-Care / Sepia / Night Dimming Non-Hit-Test Tint Overlay
        _eyeCareOverlay = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _viewportHost.Children.Add(_eyeCareOverlay);
        ApplyEyeCareOverlay();

        // 4. Floating Zen/Focus HUD Toast
        _zenToastText = new TextBlock
        {
            Text = "",
            Foreground = MakeBrush("#F8FAFC"),
            FontWeight = FontWeights.SemiBold,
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
        Closing += (_, _) => CleanupOnClose();

        Loaded += (_, _) =>
        {
            AttachWebtoonScrollViewer();
            RefreshLibrary();
            UpdateResumeButton();
            if (!string.IsNullOrWhiteSpace(initialPath))
                _ = OpenSourceAsync(initialPath);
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
        var grid = new Grid { Background = MakeBrush("#090B11") };
        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = MakeBrush("#121520"),
            BorderBrush = MakeBrush("#243047"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(46, 36, 46, 36)
        };
        var ws = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        ws.Children.Add(new TextBlock { Text = "📖", FontSize = 46, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) });
        ws.Children.Add(new TextBlock { Text = "Book Reader V2", FontSize = 22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        ws.Children.Add(new TextBlock
        {
            Text = "GPU Sanallaştırmalı • Anında Bölüm Geçişli • .pdf / .cbz / .zip / .txt / Klasör Okuyucu\nBir kitabı veya klasörü sürükleyip bırakın ya da sol kütüphaneden seçin.",
            Foreground = MakeBrush("#94A3B8"),
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            LineHeight = 20,
            Margin = new Thickness(0, 0, 0, 22)
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var openF = MakePill("📂  Dosya Seç (.pdf / .cbz / .zip / .txt)", "Dosya seçiciyi aç");
        openF.Padding = new Thickness(18, 9, 18, 9);
        openF.Margin = new Thickness(0, 0, 8, 0);
        openF.Click += (_, _) => PickAndOpenFile();
        row.Children.Add(openF);

        var openD = MakePill("📁  Seri Klasörü Aç", "Klasör seç ve tara");
        openD.Padding = new Thickness(18, 9, 18, 9);
        openD.Click += (_, _) => PickAndOpenFolder();
        row.Children.Add(openD);
        ws.Children.Add(row);

        card.Child = ws;
        grid.Children.Add(card);
        return grid;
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
            Title = "Book Reader V2 — Kitap / Bölüm Seç",
            Filter = "Okunabilir Dosyalar (*.epub;*.pdf;*.cbz;*.zip;*.txt)|*.epub;*.pdf;*.cbz;*.zip;*.txt|EPUB Kitaplar (*.epub)|*.epub|PDF Kitaplar (*.pdf)|*.pdf|CBZ Arşivleri (*.cbz;*.zip)|*.cbz;*.zip|Novel (*.txt)|*.txt|Tüm Dosyalar|*.*",
            InitialDirectory = Directory.Exists(initDir) ? initDir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dlg.ShowDialog() == true)
            _ = OpenSourceAsync(dlg.FileName);
    }

    private void PickAndOpenFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Book Reader V2 — Seri veya Kütüphane Klasörü Seç"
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

        // 1. Save PREVIOUS chapter's progress BEFORE changing anything
        if (_session != null && !_session.SourcePath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
            SaveCurrentProgress();

        _progressSaveTimer.Stop();
        _decodeDebounceTimer.Stop();
        _smoothScrollVelocity = 0;
        _suppressProgressSave = true;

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
            return;
        }

        // Dispose old session
        var oldSession = _session;
        _session = nextSession;
        oldSession?.Dispose();

        _welcomeDropZone.Visibility = Visibility.Collapsed;
        Title = $"{_session.DisplayName} — Book Reader V2";

        // Sibling discovery & dropdown sync
        _siblings = BookReaderEngine.DiscoverSiblings(_session.SourcePath, explicitSiblings);
        _siblingIndex = _siblings.FindIndex(s => s.Equals(_session.SourcePath, StringComparison.OrdinalIgnoreCase));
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
        if (_focusMode && startFromTop)
            ShowZenToast($"📖 {_session.DisplayName}");

        // 4. Kick off background Next-Chapter Preloader!
        StartNextChapterPreload();
    }

    private async Task RenderCurrentImageModeAsync(bool startFromTop, BookProgressRecord? saved, CancellationToken ct)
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

            bool shouldRestore = !startFromTop && saved != null && saved.ScrollRatio > 0.01 && saved.ScrollRatio < 0.95;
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

    private async Task RenderSingleOrDoublePageAsync(CancellationToken ct)
    {
        if (_session == null || _session.PageEntries.Count == 0) return;

        int total = _session.PageEntries.Count;
        _currentPageIndex = Math.Clamp(_currentPageIndex, 0, total - 1);
        _singleAndNovelPanel.Children.Clear();

        double targetW = ComputeTargetPageWidth();
        bool soloCover = _mode == BookReadingMode.DoublePage && _coverOffset && _currentPageIndex == 0;
        if (_mode == BookReadingMode.DoublePage && !soloCover && _currentPageIndex + 1 < total)
        {
            var bmp1 = await _session.GetOrDecodePageAsync(_currentPageIndex, ct);
            var bmp2 = await _session.GetOrDecodePageAsync(_currentPageIndex + 1, ct);
            if (ct.IsCancellationRequested) return;

            var spread = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
            double halfW = Math.Max(260, (_viewportHost.ActualWidth > 100 ? _viewportHost.ActualWidth - 48 : 960) * 0.48 * _zoomScale);
            if (_mangaRtl)
            {
                // Japanese Manga RTL spread: next page (bmp2) on LEFT, current page (bmp1) on RIGHT!
                if (bmp2 != null) spread.Children.Add(MakeSingleImageControl(bmp2, halfW, new Thickness(0, 0, 4, 0)));
                if (bmp1 != null) spread.Children.Add(MakeSingleImageControl(bmp1, halfW, new Thickness(4, 0, 0, 0)));
            }
            else
            {
                if (bmp1 != null) spread.Children.Add(MakeSingleImageControl(bmp1, halfW, new Thickness(0, 0, 4, 0)));
                if (bmp2 != null) spread.Children.Add(MakeSingleImageControl(bmp2, halfW, new Thickness(4, 0, 0, 0)));
            }
            _singleAndNovelPanel.Children.Add(spread);

            int pct = (int)Math.Round(((_currentPageIndex + 2.0) / total) * 100);
            _progressBar.Value = Math.Clamp(pct, 0, 100);
            _statusLbl.Text = $"{_session.DisplayName}  •  Sayfa {_currentPageIndex + 1}-{_currentPageIndex + 2} / {total} (Çift Sayfa {(_mangaRtl ? "RTL" : "LTR")})";
        }
        else
        {
            var bmp = await _session.GetOrDecodePageAsync(_currentPageIndex, ct);
            if (ct.IsCancellationRequested) return;
            if (bmp != null)
                _singleAndNovelPanel.Children.Add(MakeSingleImageControl(bmp, targetW, new Thickness(0, 10, 0, 10)));

            int pct = (int)Math.Round(((_currentPageIndex + 1.0) / total) * 100);
            _progressBar.Value = Math.Clamp(pct, 0, 100);
            _statusLbl.Text = $"{_session.DisplayName}  •  Sayfa {_currentPageIndex + 1} / {total} (Tek Sayfa)";
        }

        _singleAndNovelScroll.ScrollToVerticalOffset(0);
        UpdatePageNavVisibility();

        // Pre-decode next 2 pages silently
        _ = Task.Run(async () =>
        {
            try
            {
                if (_currentPageIndex + 1 < total) await _session.GetOrDecodePageAsync(_currentPageIndex + 1, ct);
                if (_currentPageIndex + 2 < total) await _session.GetOrDecodePageAsync(_currentPageIndex + 2, ct);
            }
            catch { }
        }, ct);
    }

    private static Image MakeSingleImageControl(System.Windows.Media.Imaging.BitmapImage bmp, double maxW, Thickness margin)
    {
        var img = new Image
        {
            Source = bmp,
            MaxWidth = maxW,
            Stretch = Stretch.Uniform,
            Margin = margin
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    private (string Bg, string Border, string Fg, string Label) GetNovelThemePalette() => _novelTheme switch
    {
        "sepia" => ("#F4ECD8", "#D6C6A5", "#2E261B", "Tema: Sepya"),
        "amoled" => ("#000000", "#1E222D", "#D1D5DB", "Tema: AMOLED"),
        "paper" => ("#FAFAFA", "#D4D4D8", "#18181B", "Tema: Kağıt"),
        _ => ("#101420", "#1F293B", "#E2E8F0", "Tema: Gece")
    };

    private void CycleNovelTheme()
    {
        _novelTheme = _novelTheme switch
        {
            "night" => "sepia",
            "sepia" => "amoled",
            "amoled" => "paper",
            _ => "night"
        };
        _store.NovelTheme = _novelTheme;
        BookReaderEngine.SaveStore(_store);
        if (_session?.IsNovel == true && _session.NovelText != null)
        {
            double prevRatio = _singleAndNovelScroll.ScrollableHeight > 0
                ? _singleAndNovelScroll.VerticalOffset / _singleAndNovelScroll.ScrollableHeight
                : 0;
            RenderNovel(_session.NovelText);
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (_singleAndNovelScroll.ScrollableHeight > 0)
                    _singleAndNovelScroll.ScrollToVerticalOffset(_singleAndNovelScroll.ScrollableHeight * prevRatio);
            });
        }
        ShowZenToast(GetNovelThemePalette().Label);
    }

    private void RenderNovel(string rawText)
    {
        _singleAndNovelPanel.Children.Clear();
        _novelParagraphBlocks.Clear();
        _lastNovelSearchIndex = -1;

        var (bg, border, fg, label) = GetNovelThemePalette();
        _novelThemeBtn.Content = label;
        _novelThemeBtn.Visibility = Visibility.Visible;

        double fontPt = Math.Max(12, 16.5 * _zoomScale);
        double maxW = Math.Clamp(780 * _zoomScale, 440, 1180);

        var parasPanel = new StackPanel();
        var paragraphs = rawText.Replace("\r\n", "\n").Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries);
        var fgBrush = MakeBrush(fg);
        var ff = new FontFamily("Georgia, Cambria, Segoe UI");

        foreach (var rawPara in paragraphs)
        {
            var trimmed = rawPara.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            var tb = new TextBlock
            {
                Text = trimmed,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = ff,
                FontSize = fontPt,
                LineHeight = fontPt * 1.75,
                Foreground = fgBrush,
                Margin = new Thickness(0, 0, 0, Math.Round(fontPt * 0.72))
            };
            _novelParagraphBlocks.Add(tb);
            parasPanel.Children.Add(tb);
        }

        var card = new Border
        {
            Background = MakeBrush(bg),
            BorderBrush = MakeBrush(border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(38, 32, 38, 48),
            Margin = new Thickness(20, 24, 20, 64),
            MaxWidth = maxW,
            Child = parasPanel
        };
        _singleAndNovelPanel.Children.Add(card);

        int wordCount = rawText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        int estMin = Math.Max(1, (int)Math.Ceiling(wordCount / 220.0));
        _statusLbl.Text = $"{_session?.DisplayName}  •  {wordCount:N0} kelime (~{estMin} dk)";
        UpdateBookmarkButton();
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
            _preloadLbl.Text = "⚡ Sonraki bölüm hazır";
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
                    _preloadLbl.Text = "⚡ Sonraki bölüm hazır";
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
                    ShowZenToast("⏭ Sonraki bölüme geçildi");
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
        _autoScrolling = !_autoScrolling;
        _autoScrollBtn.Content = _autoScrolling ? $"⏸ Oto ({_autoScrollSpeed:0.0}x)" : "⏬ Oto-Kaydır";
        _autoScrollBtn.Background = _autoScrolling ? MakeBrush("#312E81") : (Brush)Application.Current.Resources["SurfaceBrush"];
        if (_autoScrolling)
        {
            EnsureRenderLoopHooked();
            if (_focusMode) ShowZenToast($"⏬ Otomatik Kaydırma Açık (Hız: {_autoScrollSpeed:0.0}x)");
        }
        else if (_focusMode)
        {
            ShowZenToast("⏸ Otomatik Kaydırma Durduruldu");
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
            _autoScrollBtn.Content = $"⏸ Oto ({clamped:0.0}x)";
        if (showToast)
            ShowZenToast($"⏬ Oto-Kaydırma Hızı: {clamped:0.0}x");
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
        int pct = (int)Math.Round(ratio * 100);
        _progressBar.Value = pct;
        _statusLbl.Text = $"{_session.DisplayName}  •  Sayfa {approx} / {_webtoonPages.Count} (Webtoon • %{pct})";
    }

    private double ComputeTargetPageWidth()
    {
        double vpW = _viewportHost.ActualWidth > 120 ? _viewportHost.ActualWidth - 40 : 920;
        double baseW = Math.Min(920, Math.Max(360, vpW));
        return Math.Max(260, baseW * _zoomScale);
    }

    private void ApplyZoom(double newScale)
    {
        _zoomScale = Math.Clamp(newScale, 0.4, 2.0);
        _zoomLbl.Text = $"%{(int)Math.Round(_zoomScale * 100)}";
        _store.PreferredZoom = _zoomScale;

        if (_session == null) return;
        if (_session.IsNovel)
        {
            RenderNovel(_session.NovelText ?? "");
            return;
        }

        double targetW = ComputeTargetPageWidth();
        if (_mode == BookReadingMode.Webtoon)
        {
            foreach (var vm in _webtoonPages) vm.DisplayWidth = targetW;
        }
        else
        {
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        }
    }

    private void CycleReadingMode()
    {
        _mode = _mode switch
        {
            BookReadingMode.Webtoon => BookReadingMode.SinglePage,
            BookReadingMode.SinglePage => BookReadingMode.DoublePage,
            _ => BookReadingMode.Webtoon
        };
        _modeBtn.Content = ModeButtonText(_mode);
        _rtlBtn.Visibility = _mode == BookReadingMode.DoublePage ? Visibility.Visible : Visibility.Collapsed;
        _coverOffsetBtn.Visibility = _mode == BookReadingMode.DoublePage ? Visibility.Visible : Visibility.Collapsed;
        _store.PreferredMode = _mode.ToString();
        BookReaderEngine.SaveStore(_store);

        if (_session != null && !_session.IsNovel)
            _ = RenderCurrentImageModeAsync(startFromTop: false, saved: null, ct: _chapterCts?.Token ?? CancellationToken.None);
        if (_focusMode) ShowZenToast($"Mod: {ModeButtonText(_mode)}");
    }

    private void ToggleMangaRtl()
    {
        _mangaRtl = !_mangaRtl;
        _store.MangaRtl = _mangaRtl;
        BookReaderEngine.SaveStore(_store);
        _rtlBtn.Content = _mangaRtl ? "⇄ RTL" : "⇄ LTR";
        if (_session != null && !_session.IsNovel && _mode == BookReadingMode.DoublePage)
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        ShowZenToast(_mangaRtl ? "⇄ Manga Okuma Yönü: Sağdan Sola (RTL)" : "⇄ Okuma Yönü: Soldan Sağa (LTR)");
    }

    private void ToggleCoverOffset()
    {
        _coverOffset = !_coverOffset;
        _store.CoverPageOffset = _coverOffset;
        BookReaderEngine.SaveStore(_store);
        _coverOffsetBtn.Content = _coverOffset ? "📘 Kapak: Tek" : "📘 Kapak: Çift";
        if (_session != null && !_session.IsNovel && _mode == BookReadingMode.DoublePage)
        {
            if (_coverOffset && _currentPageIndex > 0 && _currentPageIndex % 2 == 0) _currentPageIndex--;
            _ = RenderSingleOrDoublePageAsync(_chapterCts?.Token ?? CancellationToken.None);
        }
        ShowZenToast(_coverOffset ? "📘 Kapak Sayfası: 1. Sayfa Tek (2-3, 4-5)" : "📘 Kapak Sayfası: Standart Çift (1-2, 3-4)");
    }

    private void CycleEyeCareFilter()
    {
        _eyeCareFilter = _eyeCareFilter switch
        {
            "none" => "sepia",
            "sepia" => "dim",
            "dim" => "amber",
            _ => "none"
        };
        _store.EyeCareFilter = _eyeCareFilter;
        BookReaderEngine.SaveStore(_store);
        _eyeCareBtn.Content = EyeCareButtonText(_eyeCareFilter);
        ApplyEyeCareOverlay();
        ShowZenToast($"🎨 Göz Koruma Filtresi: {EyeCareButtonText(_eyeCareFilter)}");
    }

    private static string EyeCareButtonText(string f) => f switch
    {
        "sepia" => "🎨 Sepya",
        "dim" => "🎨 Gece",
        "amber" => "🎨 Kehribar",
        _ => "🎨 Normal"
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
            default:
                _eyeCareOverlay.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private static string ModeButtonText(BookReadingMode mode) => mode switch
    {
        BookReadingMode.Webtoon => "📜 Webtoon",
        BookReadingMode.SinglePage => "📄 Tek Sayfa",
        BookReadingMode.DoublePage => "📖 Çift Sayfa",
        _ => "📜 Webtoon"
    };

    private void UpdatePageNavVisibility()
    {
        bool paged = _session != null && !_session.IsNovel && _mode != BookReadingMode.Webtoon;
        _prevPageBtn.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        _nextPageBtn.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        _novelThemeBtn.Visibility = _session?.IsNovel == true ? Visibility.Visible : Visibility.Collapsed;
        UpdateBookmarkButton();
        if (paged && _session != null)
        {
            int step = _mode == BookReadingMode.DoublePage ? 2 : 1;
            _prevPageBtn.IsEnabled = _currentPageIndex > 0;
            _nextPageBtn.IsEnabled = _currentPageIndex + step < _session.PageEntries.Count;
        }
    }

    private void StepPage(int delta)
    {
        if (_session == null || _session.IsNovel || _mode == BookReadingMode.Webtoon) return;
        int next;
        if (_mode == BookReadingMode.DoublePage && _coverOffset)
        {
            if (delta > 0)
                next = _currentPageIndex == 0 ? 1 : _currentPageIndex + 2;
            else
                next = _currentPageIndex <= 1 ? 0 : _currentPageIndex - 2;
        }
        else
        {
            int step = _mode == BookReadingMode.DoublePage ? 2 : 1;
            next = _currentPageIndex + (delta * step);
        }
        next = Math.Clamp(next, 0, Math.Max(0, _session.PageEntries.Count - 1));
        if (next == _currentPageIndex) return;
        _currentPageIndex = next;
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
        _libToggleBtn.IsChecked = visible;
        _libraryPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _libCol.Width = visible ? new GridLength(270) : new GridLength(0);
        _splitterCol.Width = visible ? new GridLength(4) : new GridLength(0);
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
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            ShowZenToast("🌙 Odak Okuma Modu  •  Çıkmak için ESC  •  Bölüm: [ / ] veya Ctrl+←/→");
        }
        else
        {
            HideZenToast();
            _toolbarHost.Visibility = Visibility.Visible;
            _bottomBar.Visibility = Visibility.Visible;
            SetLibraryVisible(_preFocusLibVisible);
            if (_webtoonScrollViewer != null) _webtoonScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _singleAndNovelScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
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
                var recentRoot = new TreeViewItem
                {
                    Header = $"⏱ Son Okunanlar ({recent.Count})",
                    Foreground = MakeBrush("#A5B4FC"),
                    FontWeight = FontWeights.SemiBold,
                    IsExpanded = true
                };
                foreach (var kv in recent)
                {
                    var ext = Path.GetExtension(kv.Key);
                    string icon = BookReaderEngine.PdfExts.Contains(ext)
                        ? "📕"
                        : (BookReaderEngine.TextExts.Contains(ext) ? "📝" : (Directory.Exists(kv.Key) ? "🖼" : "📖"));
                    string badge = BookReaderEngine.FormatProgressBadge(_store, kv.Key);
                    string name = Path.GetFileNameWithoutExtension(kv.Key);
                    if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(kv.Key);
                    recentRoot.Items.Add(new TreeViewItem
                    {
                        Header = $"{icon} {name}{badge}",
                        Tag = kv.Key,
                        ToolTip = kv.Key,
                        Foreground = MakeBrush("#E2E8F0"),
                        FontWeight = FontWeights.Normal
                    });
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
        var tvi = new TreeViewItem
        {
            Header = node.Label,
            Tag = node.IsReadable ? node.FullPath : null,
            ToolTip = node.FullPath,
            Foreground = node.IsReadable ? MakeBrush("#E2E8F0") : MakeBrush("#94A3B8"),
            FontWeight = node.IsReadable ? FontWeights.Normal : FontWeights.SemiBold,
            IsExpanded = expand
        };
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
            _resumeBtn.Content = pct > 0 ? $"▶ Devam: {stem} (%{pct})" : $"▶ Devam: {stem}";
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
            ratio = total > 1 ? Math.Clamp((double)_currentPageIndex / (total - 1), 0, 1) : 1.0;
            pct = (int)Math.Round(((_currentPageIndex + 1.0) / total) * 100);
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
            Title = "Book Reader V2 — Kontrol Tuşları & Kısayollar",
            Owner = this,
            Width = 560,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = MakeBrush("#0B0E17"),
            Foreground = Brushes.White,
            ResizeMode = ResizeMode.NoResize
        };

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
        body.Children.Add(new TextBlock { Text = "⌨ Book Reader V2 — Kontrol Tuşları", FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) });

        foreach (var (secTitle, rows) in sections)
        {
            var card = new Border
            {
                Background = MakeBrush("#131826"),
                BorderBrush = MakeBrush("#242D44"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = secTitle, FontWeight = FontWeights.Bold, FontSize = 12.5, Foreground = MakeBrush("#A5B4FC"), Margin = new Thickness(0, 0, 0, 6) });
            foreach (var (key, desc) in rows)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var pill = new Border
                {
                    Background = MakeBrush("#1E293B"),
                    BorderBrush = MakeBrush("#334155"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = key, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = MakeBrush("#93C5FD") }
                };
                row.Children.Add(pill);

                var d = new TextBlock { Text = desc, FontSize = 12, Foreground = MakeBrush("#CBD5E1"), VerticalAlignment = VerticalAlignment.Center };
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
        if (_session == null)
        {
            _bookmarkBtn.Content = "★";
            return;
        }
        int cnt = _store.Bookmarks.TryGetValue(_session.SourcePath, out var list) ? list.Count : 0;
        _bookmarkBtn.Content = cnt > 0 ? $"★ {cnt}" : "★";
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
        if (_session.IsNovel || scrollRatio.HasValue)
        {
            if (ActiveScrollViewer is { } sv && sv.ScrollableHeight > 0)
            {
                double r = Math.Clamp(scrollRatio ?? 0, 0, 1);
                sv.ScrollToVerticalOffset(sv.ScrollableHeight * r);
            }
            return;
        }

        int total = _session.PageEntries.Count;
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
            Background = MakeBrush("#0F131E"),
            Foreground = Brushes.White,
            ResizeMode = ResizeMode.NoResize
        };
        var sp = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        sp.Children.Add(new TextBlock
        {
            Text = _session.IsNovel
                ? "Gitmek istediğin yüzdeyi yaz (örn: %50):"
                : $"Sayfa numarası (1 – {total}) veya yüzde (örn: %50):",
            Foreground = MakeBrush("#CBD5E1"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var box = new TextBox
        {
            Text = _session.IsNovel ? "" : (_currentPageIndex + 1).ToString(),
            Background = MakeBrush("#181E2E"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#334155"),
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

    private void ShowNovelSearchDialog()
    {
        if (_session?.IsNovel != true || _novelParagraphBlocks.Count == 0)
        {
            ShowZenToast("Metin arama yalnızca Novel / EPUB dosyalarında çalışır");
            return;
        }
        var dlg = new Window
        {
            Title = "Kitap İçinde Ara (Ctrl+F)",
            Owner = this,
            Width = 380,
            Height = 152,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = MakeBrush("#0F131E"),
            Foreground = Brushes.White,
            ResizeMode = ResizeMode.NoResize
        };
        var sp = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        var info = new TextBlock
        {
            Text = "Aranacak kelime veya cümle:",
            Foreground = MakeBrush("#CBD5E1"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var box = new TextBox
        {
            Text = _lastNovelSearch,
            Background = MakeBrush("#181E2E"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#334155"),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 13
        };
        box.SelectAll();

        void FindNext()
        {
            var q = (box.Text ?? "").Trim();
            if (string.IsNullOrEmpty(q)) return;
            if (!q.Equals(_lastNovelSearch, StringComparison.OrdinalIgnoreCase))
            {
                _lastNovelSearch = q;
                _lastNovelSearchIndex = -1;
            }
            var matches = new List<int>();
            for (int i = 0; i < _novelParagraphBlocks.Count; i++)
            {
                if (_novelParagraphBlocks[i].Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                    matches.Add(i);
            }
            if (matches.Count == 0)
            {
                info.Text = $"\"{q}\" bulunamadı.";
                return;
            }
            // Clear previous highlight
            foreach (var b in _novelParagraphBlocks) b.Background = Brushes.Transparent;
            int nextPos = matches.FindIndex(m => m > _lastNovelSearchIndex);
            if (nextPos < 0) nextPos = 0;
            int targetIdx = matches[nextPos];
            _lastNovelSearchIndex = targetIdx;

            var targetTb = _novelParagraphBlocks[targetIdx];
            targetTb.Background = new SolidColorBrush(Color.FromArgb(72, 129, 140, 248));
            targetTb.BringIntoView();
            info.Text = $"Eşleşme {nextPos + 1} / {matches.Count}";
        }

        box.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { FindNext(); ke.Handled = true; }
            else if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; }
        };
        sp.Children.Add(info);
        sp.Children.Add(box);
        var btn = MakePill("Sonrakini Bul (Enter)", "");
        btn.HorizontalAlignment = HorizontalAlignment.Right;
        btn.Margin = new Thickness(0, 10, 0, 0);
        btn.Click += (_, _) => FindNext();
        sp.Children.Add(btn);
        dlg.Content = sp;
        dlg.Loaded += (_, _) => box.Focus();
        dlg.ShowDialog();
    }

    private void CleanupOnClose()
    {
        UnhookRenderLoop();
        _progressSaveTimer.Stop();
        _decodeDebounceTimer.Stop();
        _zenToastTimer.Stop();
        SaveCurrentProgress();
        _chapterCts?.Cancel();
        _preloadCts?.Cancel();
        _session?.Dispose();
        _preloadedNext?.Dispose();
    }

    // ═══════════════════════════════════════════════════════════
    // HELPERS
    // ═══════════════════════════════════════════════════════════

    private static Button MakePill(string text, string tip) => new()
    {
        Content = text,
        ToolTip = tip,
        Style = (Style)Application.Current.Resources["PillButton"]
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
