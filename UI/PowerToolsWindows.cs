using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;
using AetherV2.Engine;
using Microsoft.Win32;

namespace AetherV2.UI;

// #9 Arc Peek / Zen Glance Floating Link Preview
public class PeekPreviewWindow : Window
{
    private readonly BrowserTab _tab;
    public event Action<string>? OpenInFullTabRequested;

    public PeekPreviewWindow(string profileDir, string url)
    {
        Title = "Aether — Peek Önizleme";
        Width = 960; Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel();
        var top = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 12, 6)
        };
        var bar = new DockPanel();
        var urlLbl = new TextBlock { Text = $"👁 Peek: {url}", Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1")), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var openBtn = new Button { Content = "↗ Sekmede Aç", Style = (Style)Application.Current.Resources["PillButton"], Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        openBtn.Click += (_, _) => { OpenInFullTabRequested?.Invoke(_tab?.CurrentUrl ?? url); Close(); };
        DockPanel.SetDock(openBtn, Dock.Right);
        bar.Children.Add(openBtn);
        bar.Children.Add(urlLbl);
        top.Child = bar;
        DockPanel.SetDock(top, Dock.Top);

        _tab = new BrowserTab(profileDir, url);
        _tab.UrlChanged += (_, u) => urlLbl.Text = $"👁 Peek: {u}";
        root.Children.Add(top);
        root.Children.Add(_tab);
        Content = root;
        Closed += (_, _) => _tab.CloseEngine();
    }
}

// #1 Real Chrome/Edge Extensions Studio (Cards, Live Search, Store URL, Browser Import, CRX3/ZIP, Popup/Options Runner)
public class ExtensionsWindow : Window
{
    private readonly BrowserTab _tab;
    private readonly StackPanel _installedCardsHost;
    private readonly StackPanel _curatedCardsHost;
    private readonly StackPanel _browserImportHost;
    private readonly TextBlock _statsLbl;
    private readonly TextBlock _statusLbl;
    private readonly TextBox _searchBox;
    private readonly TextBox _storeUrlBox;
    private readonly ProgressBar _busyBar;
    private string _installedFilter = "ALL"; // ALL | ON | OFF
    private List<Microsoft.Web.WebView2.Core.CoreWebView2BrowserExtension> _cachedInstalled = [];
    private Dictionary<string, (ExtensionManifestInfo Info, string FolderPath)> _manifestMap = new(StringComparer.OrdinalIgnoreCase);
    private List<DiscoveredBrowserExtension> _cachedDiscovered = [];

    public ExtensionsWindow(BrowserTab activeTab)
    {
        _tab = activeTab;
        Title = "Aether — Eklenti Merkezi";
        Width = 880; Height = 630;
        MinWidth = 740; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        AllowDrop = true;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(18) };

        // Header Bar: Title + Live Stats + Store Shortcuts
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "◈ Eklenti Merkezi",
            FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White
        });
        _statsLbl = new TextBlock
        {
            Text = "Yükleniyor...",
            FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 2, 0, 0)
        };
        titleStack.Children.Add(_statsLbl);
        DockPanel.SetDock(titleStack, Dock.Left);
        header.Children.Add(titleStack);

        var topBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var btnFolder = new Button { Content = "+ Klasör", Style = (Style)Application.Current.Resources["PillButton"], Height = 29, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0), ToolTip = "manifest.json içeren açılmış eklenti klasörü yükle" };
        btnFolder.Click += async (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "manifest.json içeren eklenti klasörünü seçin" };
            if (dlg.ShowDialog(this) == true) await InstallLocalAsync(dlg.FolderName);
        };
        var btnCrx = new Button { Content = "+ .CRX / .ZIP", Style = (Style)Application.Current.Resources["PillButton"], Height = 29, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Yerel .crx, .zip veya .nex eklenti arşivi kur" };
        btnCrx.Click += async (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "Eklenti Arşivleri (*.crx;*.zip;*.nex)|*.crx;*.zip;*.nex|Tümü|*.*" };
            if (dlg.ShowDialog(this) == true) await InstallLocalAsync(dlg.FileName);
        };
        var btnEdgeStore = new Button { Content = "Edge Add-ons", Style = (Style)Application.Current.Resources["PillButton"], Height = 29, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0) };
        btnEdgeStore.Click += (_, _) =>
        {
            if (Owner is MainWindow mw) { mw.AddNewTab("https://microsoftedge.microsoft.com/addons/", switchTo: true); Close(); }
        };
        var btnCws = new Button
        {
            Content = "Chrome Web Store",
            Style = (Style)Application.Current.Resources["PillButton"],
            Height = 29, Padding = new Thickness(12, 0, 12, 0),
            Background = (Brush)Application.Current.Resources["Accent1Brush"],
            Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0),
            ToolTip = "Chrome Web Store'da herhangi bir eklenti sayfası açtığında araç çubuğunda '+ Aether'a Kur' butonu otomatik belirir"
        };
        btnCws.Click += (_, _) =>
        {
            if (Owner is MainWindow mw) { mw.AddNewTab("https://chromewebstore.google.com/", switchTo: true); Close(); }
        };
        topBtns.Children.Add(btnFolder);
        topBtns.Children.Add(btnCrx);
        topBtns.Children.Add(btnEdgeStore);
        topBtns.Children.Add(btnCws);
        DockPanel.SetDock(topBtns, Dock.Right);
        header.Children.Add(topBtns);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Global Live Search Box
        var searchBorder = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var searchRow = new DockPanel();
        var sGlyph = new TextBlock { Text = "⌕", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(sGlyph, Dock.Left);
        searchRow.Children.Add(sGlyph);
        _searchBox = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Yüklü, popüler veya diğer tarayıcılardaki eklentilerde anında ara"
        };
        _searchBox.TextChanged += (_, _) => { RenderInstalledCards(); RenderCuratedCards(); RenderDiscoveredCards(); };
        searchRow.Children.Add(_searchBox);
        searchBorder.Child = searchRow;
        DockPanel.SetDock(searchBorder, Dock.Top);
        root.Children.Add(searchBorder);

        // Bottom Status + Progress Bar
        var bottomPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        _busyBar = new ProgressBar
        {
            Height = 3, IsIndeterminate = true, Visibility = Visibility.Collapsed,
            Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"],
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 6)
        };
        bottomPanel.Children.Add(_busyBar);
        _statusLbl = new TextBlock
        {
            Text = "İpucu: Herhangi bir .crx, .zip dosyasını veya eklenti klasörünü doğrudan bu pencereye sürükleyip bırakabilirsin.",
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11.5, TextWrapping = TextWrapping.Wrap
        };
        bottomPanel.Children.Add(_statusLbl);
        DockPanel.SetDock(bottomPanel, Dock.Bottom);
        root.Children.Add(bottomPanel);

        // Tabs: 1. Installed Cards  2. Store URL / Curated Shelf  3. Import from Other Browsers
        var tabs = new TabControl
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"]
        };

        // TAB 1: Installed Extensions Cards + Status Filter Pills
        var installedDock = new DockPanel { Margin = new Thickness(10) };
        var filterRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        Button MakeFilterPill(string label, string key)
        {
            var b = new Button { Content = label, Tag = key, Style = (Style)Application.Current.Resources["PillButton"], Height = 25, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0), FontSize = 11 };
            b.Click += (_, _) =>
            {
                _installedFilter = key;
                foreach (Button fb in filterRow.Children)
                    fb.BorderBrush = (fb.Tag as string) == _installedFilter
                        ? (Brush)Application.Current.Resources["AccentBrightBrush"]
                        : (Brush)Application.Current.Resources["LineBrush"];
                RenderInstalledCards();
            };
            return b;
        }
        var fAll = MakeFilterPill("Tümü", "ALL");
        fAll.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
        filterRow.Children.Add(fAll);
        filterRow.Children.Add(MakeFilterPill("Aktif", "ON"));
        filterRow.Children.Add(MakeFilterPill("Pasif", "OFF"));
        DockPanel.SetDock(filterRow, Dock.Top);
        installedDock.Children.Add(filterRow);

        _installedCardsHost = new StackPanel();
        installedDock.Children.Add(new ScrollViewer { Content = _installedCardsHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        tabs.Items.Add(new TabItem { Header = "Yüklü Eklentiler", Content = installedDock });

        // TAB 2: Store URL + Curated Gamer & Power-User Shelf
        var storePanel = new StackPanel { Margin = new Thickness(12) };
        storePanel.Children.Add(new TextBlock
        {
            Text = "Chrome Web Store veya Edge Add-ons bağlantısını ya da 32 karakterlik Eklenti ID'sini yapıştır:",
            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            FontSize = 12, Margin = new Thickness(0, 0, 0, 6)
        });
        var urlRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var btnInstallStore = new Button
        {
            Content = "İndir ve Kur",
            Style = (Style)Application.Current.Resources["PillButton"],
            Background = (Brush)Application.Current.Resources["Accent1Brush"],
            Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0)
        };
        DockPanel.SetDock(btnInstallStore, Dock.Right);
        _storeUrlBox = new TextBox
        {
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            Padding = new Thickness(8, 6, 8, 6), FontSize = 12.5
        };
        btnInstallStore.Click += async (_, _) => await InstallFromStoreAsync(_storeUrlBox.Text);
        urlRow.Children.Add(btnInstallStore);
        urlRow.Children.Add(_storeUrlBox);
        storePanel.Children.Add(urlRow);

        storePanel.Children.Add(new TextBlock
        {
            Text = "Önerilen Oyuncu & Üretkenlik Eklentileri (Tek Tık Kurulum)",
            Foreground = (Brush)Application.Current.Resources["AccentBrightBrush"],
            FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8)
        });
        _curatedCardsHost = new StackPanel();
        storePanel.Children.Add(_curatedCardsHost);
        tabs.Items.Add(new TabItem { Header = "Mağaza & Önerilenler", Content = new ScrollViewer { Content = storePanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });

        // TAB 3: Import from Chrome / Brave / Edge / Opera / Vivaldi
        var impDock = new DockPanel { Margin = new Thickness(10) };
        var impBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var btnScan = new Button { Content = "↻ Tarayıcıları Yeniden Tara", Style = (Style)Application.Current.Resources["PillButton"], Height = 27, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0) };
        btnScan.Click += (_, _) => ScanLocalBrowsers();
        impBar.Children.Add(btnScan);
        DockPanel.SetDock(impBar, Dock.Top);
        impDock.Children.Add(impBar);
        _browserImportHost = new StackPanel();
        impDock.Children.Add(new ScrollViewer { Content = _browserImportHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        tabs.Items.Add(new TabItem { Header = "Diğer Tarayıcılardan Aktar", Content = impDock });

        root.Children.Add(tabs);
        Content = root;

        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                await InstallLocalAsync(files[0]);
        };
        Loaded += async (_, _) => { await RefreshAsync(); ScanLocalBrowsers(); };
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (message != null) _statusLbl.Text = message;
    }

    private async Task InstallLocalAsync(string path)
    {
        SetBusy(true, "Eklenti hazırlanıyor ve yükleniyor...");
        var (ok, msg) = await _tab.LoadExtensionAsync(path);
        SetBusy(false, ok ? $"✓ {msg}" : $"! {msg}");
        await RefreshAsync();
        if (ok && Owner is MainWindow mw) _ = mw.RefreshExtensionsToolbarAsync();
    }

    private async Task InstallFromStoreAsync(string urlOrId)
    {
        if (string.IsNullOrWhiteSpace(urlOrId)) return;
        SetBusy(true, "Mağazadan .CRX indiriliyor ve WebView2 için hazırlanıyor...");
        var (ok, msg) = await _tab.LoadExtensionFromStoreAsync(urlOrId);
        SetBusy(false, ok ? $"✓ {msg}" : $"! {msg}");
        await RefreshAsync();
        if (ok && Owner is MainWindow mw) _ = mw.RefreshExtensionsToolbarAsync();
    }

    private void ScanLocalBrowsers()
    {
        _cachedDiscovered = ExtensionService.DiscoverInstalledBrowserExtensions();
        RenderDiscoveredCards();
    }

    private async Task RefreshAsync()
    {
        _cachedInstalled = (await _tab.GetExtensionsAsync()).ToList();
        _manifestMap = new Dictionary<string, (ExtensionManifestInfo, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in App.Settings.Data.InstalledExtensionPaths)
        {
            if (!Directory.Exists(p)) continue;
            var mi = ExtensionService.ReadManifestInfo(p);
            if (!string.IsNullOrWhiteSpace(mi.Name)) _manifestMap[mi.Name] = (mi, p);
        }

        int onCnt = _cachedInstalled.Count(e => e.IsEnabled);
        int offCnt = _cachedInstalled.Count - onCnt;
        _statsLbl.Text = $"{_cachedInstalled.Count} Yüklü  •  {onCnt} Aktif  •  {offCnt} Pasif";
        RenderInstalledCards();
        RenderCuratedCards();
    }

    private void RenderInstalledCards()
    {
        _installedCardsHost.Children.Clear();
        var q = (_searchBox?.Text ?? "").Trim();
        var items = _cachedInstalled.Where(e =>
        {
            if (_installedFilter == "ON" && !e.IsEnabled) return false;
            if (_installedFilter == "OFF" && e.IsEnabled) return false;
            if (string.IsNullOrEmpty(q)) return true;
            _manifestMap.TryGetValue(e.Name, out var entry);
            return e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (entry.Info?.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) == true)
                || e.Id.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        if (items.Count == 0)
        {
            _installedCardsHost.Children.Add(new TextBlock
            {
                Text = _cachedInstalled.Count == 0
                    ? "Henüz eklenti yüklenmedi. Chrome Web Store'u açıp tek tıkla kurabilir, önerilenlerden seçebilir veya .crx/.zip sürükleyebilirsin."
                    : "Bu filtre veya arama için eşleşen eklenti bulunamadı.",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 14, 4, 4)
            });
            return;
        }

        foreach (var ex in items)
        {
            var captured = ex;
            _manifestMap.TryGetValue(ex.Name, out var entry);
            var info = entry.Info;
            var folderPath = entry.FolderPath;

            var card = new Border
            {
                Background = (Brush)Application.Current.Resources["BgBrush"],
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Opacity = ex.IsEnabled ? 1.0 : 0.68
            };

            var topRow = new DockPanel();
            if (!string.IsNullOrEmpty(info?.IconPath) && File.Exists(info.IconPath))
            {
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 32;
                    bmp.UriSource = new Uri(info.IconPath);
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new Image { Source = bmp, Width = 28, Height = 28, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(img, Dock.Left);
                    topRow.Children.Add(img);
                }
                catch { }
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var toggleBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = ex.IsEnabled ? "Aktif" : "Pasif",
                Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 5, 0),
                Background = ex.IsEnabled ? new SolidColorBrush(Color.FromRgb(22, 78, 59)) : (Brush)Application.Current.Resources["CardBrush"],
                Foreground = ex.IsEnabled ? new SolidColorBrush(Color.FromRgb(167, 243, 208)) : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                BorderThickness = new Thickness(1)
            };
            toggleBtn.Click += async (_, _) =>
            {
                try
                {
                    await captured.EnableAsync(!captured.IsEnabled);
                    _statusLbl.Text = $"{captured.Name}: {(captured.IsEnabled ? "Aktif" : "Pasif")}";
                    await RefreshAsync();
                    if (Owner is MainWindow mw) _ = mw.RefreshExtensionsToolbarAsync();
                }
                catch (Exception e2) { _statusLbl.Text = $"Hata: {e2.Message}"; }
            };
            actions.Children.Add(toggleBtn);

            var uiBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "Popup", Height = 26, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 5, 0), ToolTip = "Eklenti popup veya ayar sayfasını aç" };
            uiBtn.Click += (_, _) =>
            {
                if (Owner is MainWindow mw && !mw.OpenExtensionUiById(captured.Id, captured.Name, preferPopup: true))
                    _statusLbl.Text = $"{captured.Name} için popup/ayar sayfası tanımlı değil.";
            };
            actions.Children.Add(uiBtn);

            if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
            {
                var dirBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "Klasör", Height = 26, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 5, 0), ToolTip = "Eklenti klasörünü Windows Gezgini'nde aç" };
                dirBtn.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("explorer.exe", folderPath) { UseShellExecute = true }); } catch { } };
                actions.Children.Add(dirBtn);
            }

            var delBtn = new Button { Style = (Style)Application.Current.Resources["PillButton"], Content = "Kaldır", Height = 26, Padding = new Thickness(9, 0, 9, 0), Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)) };
            delBtn.Click += async (_, _) =>
            {
                var (_, msg) = await _tab.RemoveExtensionAsync(captured);
                _statusLbl.Text = msg;
                await RefreshAsync();
                if (Owner is MainWindow mw) _ = mw.RefreshExtensionsToolbarAsync();
            };
            actions.Children.Add(delBtn);

            DockPanel.SetDock(actions, Dock.Right);
            topRow.Children.Add(actions);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var verStr = !string.IsNullOrWhiteSpace(info?.Version) ? $"  v{info.Version}" : "";
            var mvStr = $"  •  MV{info?.ManifestVersion ?? 3}";
            infoStack.Children.Add(new TextBlock { Text = $"{ex.Name}{verStr}{mvStr}", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            if (!string.IsNullOrWhiteSpace(info?.Description))
                infoStack.Children.Add(new TextBlock { Text = info.Description, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 430, Margin = new Thickness(0, 2, 0, 0) });
            var idLbl = new TextBlock { Text = $"ID: {ex.Id} (kopyalamak için tıkla)", Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)), FontSize = 10, Cursor = Cursors.Hand, Margin = new Thickness(0, 3, 0, 0) };
            idLbl.MouseLeftButtonUp += (_, _) => { try { Clipboard.SetText(captured.Id); _statusLbl.Text = $"Eklenti ID kopyalandı: {captured.Id}"; } catch { } };
            infoStack.Children.Add(idLbl);
            topRow.Children.Add(infoStack);

            card.Child = topRow;
            _installedCardsHost.Children.Add(card);
        }
    }

    private void RenderCuratedCards()
    {
        _curatedCardsHost.Children.Clear();
        var q = (_searchBox?.Text ?? "").Trim();
        var installedNames = new HashSet<string>(_cachedInstalled.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);

        foreach (var (name, desc, id, _) in ExtensionService.CuratedExtensions)
        {
            if (!string.IsNullOrEmpty(q) &&
                !name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !desc.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            bool isInstalled = installedNames.Any(n => n.Contains(name.Split(' ')[0], StringComparison.OrdinalIgnoreCase));
            var card = new Border
            {
                Background = (Brush)Application.Current.Resources["BgBrush"],
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var row = new DockPanel();
            var btn = new Button
            {
                Content = isInstalled ? "Kurulu ✓" : "Kur",
                IsEnabled = !isInstalled,
                Style = (Style)Application.Current.Resources["PillButton"],
                Height = 27, Padding = new Thickness(14, 0, 14, 0)
            };
            var capturedId = id;
            var capturedName = name;
            btn.Click += async (_, _) => { SetBusy(true, $"İndiriliyor: {capturedName}..."); await InstallFromStoreAsync(capturedId); };
            DockPanel.SetDock(btn, Dock.Right);
            row.Children.Add(btn);

            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
            txt.Children.Add(new TextBlock { Text = desc, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11 });
            row.Children.Add(txt);
            card.Child = row;
            _curatedCardsHost.Children.Add(card);
        }
    }

    private void RenderDiscoveredCards()
    {
        _browserImportHost.Children.Clear();
        var q = (_searchBox?.Text ?? "").Trim();
        var list = _cachedDiscovered.Where(d =>
            string.IsNullOrEmpty(q) ||
            d.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            d.BrowserName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        if (list.Count == 0)
        {
            _browserImportHost.Children.Add(new TextBlock
            {
                Text = _cachedDiscovered.Count == 0
                    ? "Bu bilgisayarda Chrome / Brave / Edge / Opera eklentisi bulunamadı."
                    : "Arama kriterine uyan tarayıcı eklentisi yok.",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12, Margin = new Thickness(4, 12, 4, 4)
            });
            return;
        }

        foreach (var d in list)
        {
            var captured = d;
            var card = new Border
            {
                Background = (Brush)Application.Current.Resources["BgBrush"],
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var row = new DockPanel();
            var impBtn = new Button
            {
                Content = "Aether'a Aktar",
                Style = (Style)Application.Current.Resources["PillButton"],
                Height = 27, Padding = new Thickness(12, 0, 12, 0)
            };
            impBtn.Click += async (_, _) =>
            {
                SetBusy(true, $"Aktarılıyor: {captured.Name} ({captured.BrowserName})...");
                var (ok, folderOrErr) = await Task.Run(() => ExtensionService.CopyAndPrepareFromBrowser(captured.FolderPath, captured.ExtensionId));
                if (!ok) { SetBusy(false, $"! {folderOrErr}"); return; }
                await InstallLocalAsync(folderOrErr);
            };
            DockPanel.SetDock(impBtn, Dock.Right);
            row.Children.Add(impBtn);

            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = $"{d.Name}  v{d.Version}", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
            txt.Children.Add(new TextBlock { Text = $"Kaynak: {d.BrowserName}  •  ID: {d.ExtensionId}", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11 });
            row.Children.Add(txt);
            card.Child = row;
            _browserImportHost.Children.Add(card);
        }
    }
}

/// <summary>
/// Compact Chrome-style floating Extension Popup runner (hosts chrome-extension://{id}/{popup}).
/// </summary>
public class ExtensionPopupWindow : Window
{
    private readonly BrowserTab _tab;

    public ExtensionPopupWindow(
        string profileDir,
        string title,
        string url,
        Point anchorScreenDip,
        Action<BrowserTab, string>? onAetherDmDownload = null,
        Action<BrowserTab, Microsoft.Web.WebView2.Core.CoreWebView2DownloadOperation>? onNativeDownload = null)
    {
        Title = title;
        Width = 400;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(16, Math.Min(SystemParameters.WorkArea.Right - Width - 16, anchorScreenDip.X - Width + 28));
        Top = Math.Max(16, Math.Min(SystemParameters.WorkArea.Bottom - Height - 16, anchorScreenDip.Y + 6));
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        _tab = new BrowserTab(profileDir, url, "default");
        if (onAetherDmDownload != null) _tab.AetherDmDownloadRequested += onAetherDmDownload;
        if (onNativeDownload != null) _tab.NativeDownloadStarted += onNativeDownload;
        Content = _tab;
        Closed += (_, _) => _tab.CloseEngine();
    }
}

// #5 Encrypted Local Password Vault (AES-256-GCM / DPAPI) — Modern Card UI + Password Generator + Strength Meter + CSV Import/Export
public class PasswordVaultWindow : Window
{
    private readonly StackPanel _cardsPanel;
    private readonly TextBox _search;
    private readonly TextBlock _statsLbl;
    private readonly TextBlock _statusLbl;
    private readonly TextBox _tbSite;
    private readonly TextBox _tbUser;
    private readonly TextBox _tbPass;
    private readonly Border _strengthBar;
    private readonly TextBlock _strengthLbl;
    private readonly Button _saveBtn;
    private long _editingId = -1;
    private bool _maskInput = true;
    private string _rawInputPass = "";

    public PasswordVaultWindow()
    {
        Title = "Aether — Şifreli Şifre Kasası (AES-256-GCM)";
        Width = 820; Height = 580;
        MinWidth = 680; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;

        var surface = (Brush)Application.Current.Resources["SurfaceBrush"];
        var cardBg = (Brush)Application.Current.Resources["CardBrush"];
        var line = (Brush)Application.Current.Resources["LineBrush"];
        var accent = (Brush)Application.Current.Resources["Accent1Brush"];
        var pillStyle = (Style)Application.Current.Resources["PillButton"];
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // Header
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titleSp = new StackPanel();
        titleSp.Children.Add(new TextBlock { Text = "Şifreli Şifre Kasası", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        _statsLbl = new TextBlock { Text = "AES-256-GCM Yerel Şifreleme • 0 kayıt", FontSize = 11.5, Foreground = muted, Margin = new Thickness(0, 2, 0, 0) };
        titleSp.Children.Add(_statsLbl);
        hdr.Children.Add(titleSp);

        var hdrBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var bImp = new Button { Content = "CSV İçe Aktar", Style = pillStyle, Margin = new Thickness(0, 0, 6, 0) };
        bImp.Click += (_, _) => ImportCsv();
        var bExp = new Button { Content = "CSV Dışa Aktar", Style = pillStyle };
        bExp.Click += (_, _) =>
        {
            var sd = new SaveFileDialog { FileName = "aether_passwords.csv", Filter = "CSV|*.csv" };
            if (sd.ShowDialog(this) == true)
            {
                App.Vault.ExportVaultCsv(sd.FileName);
                SetStatus($"CSV olarak dışa aktarıldı: {Path.GetFileName(sd.FileName)}", "#34D399");
            }
        };
        hdrBtns.Children.Add(bImp); hdrBtns.Children.Add(bExp);
        DockPanel.SetDock(hdrBtns, Dock.Right);
        hdr.Children.Insert(0, hdrBtns);
        DockPanel.SetDock(hdr, Dock.Top);

        // Add / Edit Form Card
        var formCard = new Border { Background = surface, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12) };
        var formSp = new StackPanel();
        var formGrid = new Grid();
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _tbSite = MakeField("Site (ör. github.com)");
        _tbUser = MakeField("Kullanıcı adı / E-posta");
        _tbPass = MakeField("Şifre");
        _tbPass.TextChanged += (_, _) =>
        {
            if (!_maskInput) _rawInputPass = _tbPass.Text;
            else _rawInputPass = _tbPass.Text;
            UpdateStrength(_rawInputPass);
        };

        var passDock = new DockPanel { Margin = new Thickness(0, 0, 8, 0) };
        var bGen = new Button { Content = "Üret", Style = pillStyle, ToolTip = "18 karakterli güçlü rastgele şifre üret", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(4, 0, 0, 0) };
        bGen.Click += (_, _) =>
        {
            var generated = GenerateStrongPassword(18);
            _maskInput = false;
            _tbPass.Text = generated;
            SetStatus("Güçlü 18 karakterli şifre üretildi.", "#A78BFA");
        };
        DockPanel.SetDock(bGen, Dock.Right);
        passDock.Children.Add(bGen);
        passDock.Children.Add(_tbPass);

        _saveBtn = new Button
        {
            Content = "+ Kaydet",
            Background = accent,
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 6, 14, 6),
            Cursor = Cursors.Hand
        };
        _saveBtn.Click += (_, _) => SaveForm();

        Grid.SetColumn(_tbSite, 0); Grid.SetColumn(_tbUser, 1); Grid.SetColumn(passDock, 2); Grid.SetColumn(_saveBtn, 3);
        formGrid.Children.Add(_tbSite); formGrid.Children.Add(_tbUser); formGrid.Children.Add(passDock); formGrid.Children.Add(_saveBtn);
        formSp.Children.Add(formGrid);

        // Strength Meter Row
        var strRow = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
        _strengthLbl = new TextBlock { Text = "Şifre Gücü: —", FontSize = 10.5, Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(_strengthLbl, Dock.Left);
        var track = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = (Brush)Application.Current.Resources["BgBrush"], VerticalAlignment = VerticalAlignment.Center };
        _strengthBar = new Border { Height = 5, Width = 0, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent };
        track.Child = _strengthBar;
        strRow.Children.Add(_strengthLbl);
        strRow.Children.Add(track);
        formSp.Children.Add(strRow);

        formCard.Child = formSp;
        DockPanel.SetDock(formCard, Dock.Top);

        // Search Row
        var searchBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _search = MakeField("Site veya kullanıcı adıyla anında ara...");
        _search.Margin = new Thickness(0);
        _search.TextChanged += (_, _) => Refresh();
        searchBar.Children.Add(_search);
        DockPanel.SetDock(searchBar, Dock.Top);

        // Footer Status Bar
        _statusLbl = new TextBlock { Text = "Kasa yerel DPAPI + AES-256-GCM ile korunuyor.", FontSize = 11, Foreground = muted, Margin = new Thickness(2, 8, 0, 0) };
        DockPanel.SetDock(_statusLbl, Dock.Bottom);

        // Cards Scroll List
        _cardsPanel = new StackPanel();
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _cardsPanel
        };

        root.Children.Add(hdr);
        root.Children.Add(formCard);
        root.Children.Add(searchBar);
        root.Children.Add(_statusLbl);
        root.Children.Add(scroll);
        Content = root;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Refresh();
    }

    private TextBox MakeField(string tooltip) => new()
    {
        Margin = new Thickness(0, 0, 8, 0),
        Padding = new Thickness(9, 6, 9, 6),
        Background = (Brush)Application.Current.Resources["BgBrush"],
        Foreground = Brushes.White,
        CaretBrush = Brushes.White,
        BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
        BorderThickness = new Thickness(1),
        FontSize = 12,
        ToolTip = tooltip
    };

    private void SaveForm()
    {
        var site = _tbSite.Text.Trim();
        var user = _tbUser.Text.Trim();
        var pass = _tbPass.Text;
        if (string.IsNullOrWhiteSpace(site) || string.IsNullOrWhiteSpace(pass))
        {
            SetStatus("Site ve şifre alanları zorunludur.", "#F87171");
            return;
        }
        if (_editingId > 0)
        {
            App.Vault.DeleteVaultEntry(_editingId);
            _editingId = -1;
            _saveBtn.Content = "+ Kaydet";
        }
        App.Vault.AddVaultEntry(site, user, pass);
        _tbSite.Clear(); _tbUser.Clear(); _tbPass.Clear();
        SetStatus($"'{site}' şifreli kasaya kaydedildi.", "#34D399");
        Refresh();
    }

    private void ImportCsv()
    {
        var od = new OpenFileDialog { Title = "CSV Şifre Dosyası Seç (Chrome / Edge / Aether)", Filter = "CSV|*.csv" };
        if (od.ShowDialog(this) != true) return;
        int imported = 0;
        try
        {
            foreach (var raw in File.ReadLines(od.FileName).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var cols = raw.Split(',');
                if (cols.Length < 3) continue;
                string site = cols[0].Trim().Trim('"');
                string user = cols[1].Trim().Trim('"');
                string pass = cols[2].Trim().Trim('"');
                // Chrome CSV format: name,url,username,password
                if (cols.Length >= 4 && cols[1].Contains("http", StringComparison.OrdinalIgnoreCase))
                {
                    site = cols[1].Trim().Trim('"');
                    user = cols[2].Trim().Trim('"');
                    pass = cols[3].Trim().Trim('"');
                }
                if (!string.IsNullOrWhiteSpace(site) && !string.IsNullOrWhiteSpace(pass))
                {
                    App.Vault.AddVaultEntry(site, user, pass);
                    imported++;
                }
            }
            SetStatus($"{imported} şifre kaydı içe aktarıldı.", "#34D399");
            Refresh();
        }
        catch (Exception ex) { SetStatus($"İçe aktarma hatası: {ex.Message}", "#F87171"); }
    }

    private void UpdateStrength(string pass)
    {
        var (score, label, hex) = EvaluateStrength(pass);
        _strengthLbl.Text = $"Şifre Gücü: {label}";
        _strengthLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        _strengthBar.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        _strengthBar.Width = score * 55;
    }

    private static (int Score, string Label, string Hex) EvaluateStrength(string p)
    {
        if (string.IsNullOrEmpty(p)) return (0, "—", "#64748B");
        int s = 0;
        if (p.Length >= 8) s++;
        if (p.Length >= 13) s++;
        if (p.Any(char.IsUpper) && p.Any(char.IsLower)) s++;
        if (p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c))) s++;
        return s switch
        {
            <= 1 => (1, "Zayıf", "#EF4444"),
            2 => (2, "Orta", "#F59E0B"),
            3 => (3, "İyi", "#38BDF8"),
            _ => (4, "Güçlü", "#10B981")
        };
    }

    private static string GenerateStrongPassword(int len)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*_-+";
        var bytes = new byte[len];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        var sb = new System.Text.StringBuilder(len);
        for (int i = 0; i < len; i++) sb.Append(chars[bytes[i] % chars.Length]);
        return sb.ToString();
    }

    private void SetStatus(string msg, string hex)
    {
        _statusLbl.Text = msg;
        _statusLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private void Refresh()
    {
        _cardsPanel.Children.Clear();
        var entries = App.Vault.GetVaultEntries(_search.Text);
        int weakCount = entries.Count(e => EvaluateStrength(e.Password).Score <= 1);
        _statsLbl.Text = $"AES-256-GCM Yerel Şifreleme • {entries.Count} kayıt" + (weakCount > 0 ? $" • {weakCount} zayıf şifre" : " • Tüm şifreler güvenli");

        var cardBg = (Brush)Application.Current.Resources["CardBrush"];
        var line = (Brush)Application.Current.Resources["LineBrush"];
        var pillStyle = (Style)Application.Current.Resources["PillButton"];
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

        if (entries.Count == 0)
        {
            _cardsPanel.Children.Add(new TextBlock
            {
                Text = "Kayıtlı şifre bulunamadı. Yukarıdaki formdan yeni bir şifre ekleyebilir veya CSV içe aktarabilirsin.",
                Foreground = muted, FontSize = 12, Margin = new Thickness(6, 20, 6, 0), HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        foreach (var entry in entries)
        {
            var e = entry;
            var (_, sLabel, sHex) = EvaluateStrength(e.Password);
            var card = new Border
            {
                Background = cardBg, BorderBrush = line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 7)
            };
            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool revealed = false;
            var passLbl = new TextBlock { Text = "••••••••••••", Foreground = muted, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

            var bEye = new Button { Content = "Göster", Style = pillStyle, Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 4, 0) };
            bEye.Click += (_, _) =>
            {
                revealed = !revealed;
                passLbl.Text = revealed ? e.Password : "••••••••••••";
                passLbl.Foreground = revealed ? Brushes.White : muted;
                bEye.Content = revealed ? "Gizle" : "Göster";
            };
            var bCopyUser = new Button { Content = "Kullanıcı", Style = pillStyle, Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Kullanıcı adını kopyala" };
            bCopyUser.Click += (_, _) => { Clipboard.SetText(e.Username ?? ""); SetStatus($"'{e.Site}' kullanıcı adı kopyalandı.", "#38BDF8"); };

            var bCopyPass = new Button { Content = "Şifre Kopyala", Style = pillStyle, Padding = new Thickness(8, 3, 8, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 4, 0) };
            bCopyPass.Click += (_, _) => { Clipboard.SetText(e.Password); SetStatus($"'{e.Site}' şifresi panoya kopyalandı.", "#34D399"); };

            var bEdit = new Button { Content = "Düzenle", Style = pillStyle, Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Margin = new Thickness(0, 0, 4, 0) };
            bEdit.Click += (_, _) =>
            {
                _editingId = e.Id;
                _tbSite.Text = e.Site;
                _tbUser.Text = e.Username;
                _tbPass.Text = e.Password;
                _saveBtn.Content = "Güncelle";
                SetStatus($"'{e.Site}' düzenleniyor...", "#A78BFA");
            };

            var bDel = new Button { Content = "Sil", Style = pillStyle, Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F87171")) };
            bDel.Click += (_, _) =>
            {
                App.Vault.DeleteVaultEntry(e.Id);
                SetStatus($"'{e.Site}' kasadan silindi.", "#F87171");
                Refresh();
            };

            actions.Children.Add(passLbl);
            actions.Children.Add(bEye);
            actions.Children.Add(bCopyUser);
            actions.Children.Add(bCopyPass);
            actions.Children.Add(bEdit);
            actions.Children.Add(bDel);
            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            // Left info
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var initial = string.IsNullOrWhiteSpace(e.Site) ? "?" : e.Site.Trim().ToUpperInvariant()[0].ToString();
            var avatar = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(8),
                Background = (Brush)Application.Current.Resources["Accent1Brush"],
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = initial, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            left.Children.Add(avatar);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var topLine = new StackPanel { Orientation = Orientation.Horizontal };
            topLine.Children.Add(new TextBlock { Text = e.Site, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Brushes.White, Margin = new Thickness(0, 0, 8, 0) });
            topLine.Children.Add(new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(sHex)),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = sLabel, Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeights.Bold }
            });
            info.Children.Add(topLine);
            info.Children.Add(new TextBlock { Text = $"{e.Username}  •  {e.UpdatedAt}", FontSize = 11, Foreground = muted, Margin = new Thickness(0, 2, 0, 0) });
            left.Children.Add(info);
            dock.Children.Add(left);

            card.Child = dock;
            _cardsPanel.Children.Add(card);
        }
    }
}

// #12 Aether GX Control — Modern RAM, Workspace Sleep, Eco Mode, Auto Game Mode & Network/IDM Limiter
public class GxControlWindow : Window
{
    private readonly List<BrowserTab> _tabs;
    private readonly Func<BrowserTab?> _getActiveTab;
    private readonly Action _sleepBg;
    private readonly Action _sleepOtherWorkspaces;
    private readonly Action _wakeAll;
    private readonly Action<BrowserTab> _closeTab;
    private readonly Action<BrowserTab> _toggleTabSleep;
    private readonly StackPanel _tabsPanel;
    private readonly TextBlock _kpiRam;
    private readonly TextBlock _kpiTabs;
    private readonly TextBlock _kpiMode;
    private readonly TextBlock _kpiSpeed;
    private readonly TextBlock _statusLbl;

    public GxControlWindow(
        List<BrowserTab> tabs,
        Func<BrowserTab?> getActiveTab,
        Action sleepBg,
        Action sleepOtherWorkspaces,
        Action wakeAll,
        Action<BrowserTab> closeTab,
        Action<BrowserTab> onToggleTabSleep)
    {
        _tabs = tabs;
        _getActiveTab = getActiveTab;
        _sleepBg = sleepBg;
        _sleepOtherWorkspaces = sleepOtherWorkspaces;
        _wakeAll = wakeAll;
        _closeTab = closeTab;
        _toggleTabSleep = onToggleTabSleep;

        Title = "Aether — GX Control (RAM, Uyku & Ağ Merkezi)";
        Width = 780; Height = 580;
        MinWidth = 660; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;

        var surface = (Brush)Application.Current.Resources["SurfaceBrush"];
        var cardBg = (Brush)Application.Current.Resources["CardBrush"];
        var line = (Brush)Application.Current.Resources["LineBrush"];
        var pillStyle = (Style)Application.Current.Resources["PillButton"];
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // KPI Row (4 Live Cards)
        var kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (int i = 0; i < 4; i++) kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Border MakeKpi(string label, out TextBlock valLbl, string accentHex, int col)
        {
            valLbl = new TextBlock { Text = "—", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex)), Margin = new Thickness(0, 2, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = muted });
            sp.Children.Add(valLbl);
            var b = new Border { Background = surface, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(col == 0 ? 0 : 6, 0, 0, 0), Child = sp };
            Grid.SetColumn(b, col);
            return b;
        }
        kpiGrid.Children.Add(MakeKpi("Süreç + JS Belleği", out _kpiRam, "#38BDF8", 0));
        kpiGrid.Children.Add(MakeKpi("Canlı / Uyuyan Sekme", out _kpiTabs, "#A78BFA", 1));
        kpiGrid.Children.Add(MakeKpi("Aktif Mod & Eko", out _kpiMode, "#34D399", 2));
        kpiGrid.Children.Add(MakeKpi("IDM Hız Limiti", out _kpiSpeed, "#F59E0B", 3));
        DockPanel.SetDock(kpiGrid, Dock.Top);

        // Quick Actions + Live Switches Card
        var ctrlCard = new Border { Background = surface, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12) };
        var ctrlSp = new StackPanel();

        var actionRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void AddAct(string txt, Func<Task> fn)
        {
            var b = new Button { Content = txt, Style = pillStyle, Margin = new Thickness(0, 0, 6, 4) };
            b.Click += async (_, _) => { await fn(); };
            actionRow.Children.Add(b);
        }
        AddAct("↻ Yenile", RefreshAsync);
        AddAct("V8 Bellek Temizle (GC)", async () => { foreach (var t in _tabs.Where(x => !x.IsSleeping)) await t.CollectGarbageAsync(); SetStatus("Tüm aktif sekmelerde V8 bellek temizlendi.", "#34D399"); await RefreshAsync(); });
        AddAct("Diğer Alanları Uyut", async () => { _sleepOtherWorkspaces(); SetStatus("Diğer çalışma alanlarındaki sekmeler uykuya alındı.", "#A78BFA"); await RefreshAsync(); });
        AddAct("Tüm Arka Planı Uyut", async () => { _sleepBg(); SetStatus("Tüm arka plan sekmeleri uykuya alındı.", "#A78BFA"); await RefreshAsync(); });
        AddAct("Tümünü Uyandır", async () => { _wakeAll(); SetStatus("Uyuyan sekmeler uyandırıldı.", "#38BDF8"); await RefreshAsync(); });
        ctrlSp.Children.Add(actionRow);

        // Live Toggles synced with App.Settings
        var d = App.Settings.Data;
        var toggleRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var chkEco = new CheckBox { Content = "Eko Modu (Düşük RAM & GPU)", IsChecked = d.EcoMode, Margin = new Thickness(0, 0, 16, 4), FontSize = 11.5 };
        chkEco.Click += (_, _) => { d.EcoMode = chkEco.IsChecked == true; App.Settings.Save(); SetStatus("Eko Modu güncellendi.", "#34D399"); _ = RefreshAsync(); };
        var chkGame = new CheckBox { Content = "Otomatik Oyun Algılama", IsChecked = d.AutoGameModeEnabled, Margin = new Thickness(0, 0, 16, 4), FontSize = 11.5 };
        chkGame.Click += (_, _) => { d.AutoGameModeEnabled = chkGame.IsChecked == true; App.Settings.Save(); SetStatus("Otomatik Oyun Algılama güncellendi.", "#34D399"); };
        var chkAutoWs = new CheckBox { Content = "Alan Değiştirince Diğerlerini Uyut", IsChecked = d.AutoSleepInactiveWorkspaces, Margin = new Thickness(0, 0, 0, 4), FontSize = 11.5 };
        chkAutoWs.Click += (_, _) => { d.AutoSleepInactiveWorkspaces = chkAutoWs.IsChecked == true; App.Settings.Save(); SetStatus("Çalışma alanı otomatik uyutma güncellendi.", "#34D399"); };
        toggleRow.Children.Add(chkEco); toggleRow.Children.Add(chkGame); toggleRow.Children.Add(chkAutoWs);
        ctrlSp.Children.Add(toggleRow);

        // IDM Speed Limiter + Tab Network Throttle
        var limRow = new WrapPanel();
        limRow.Children.Add(new TextBlock { Text = "IDM Hız Limiti: ", VerticalAlignment = VerticalAlignment.Center, Foreground = muted, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 4) });
        foreach (var (lbl, kbps) in new[] { ("Sınırsız", 0), ("2 MB/s", 2048), ("5 MB/s", 5120), ("10 MB/s", 10240) })
        {
            var b = new Button { Content = lbl, Style = pillStyle, Margin = new Thickness(0, 0, 5, 4), Padding = new Thickness(8, 3, 8, 3), FontSize = 11 };
            int k = kbps;
            b.Click += (_, _) => { d.IdmSpeedLimitKBps = k; App.Settings.Save(); SetStatus($"IDM indirme hız limiti: {lbl}", "#F59E0B"); _ = RefreshAsync(); };
            limRow.Children.Add(b);
        }
        limRow.Children.Add(new TextBlock { Text = "   |   Sekme Ağ Profili: ", VerticalAlignment = VerticalAlignment.Center, Foreground = muted, FontSize = 11.5, Margin = new Thickness(4, 0, 6, 4) });
        foreach (var (lbl, mode) in new[] { ("Sınırsız", "none"), ("4G", "4g"), ("3G", "3g"), ("50 KB/s", "slow") })
        {
            var b = new Button { Content = lbl, Style = pillStyle, Margin = new Thickness(0, 0, 5, 4), Padding = new Thickness(8, 3, 8, 3), FontSize = 11 };
            string m = mode;
            b.Click += async (_, _) =>
            {
                foreach (var t in _tabs.Where(x => !x.IsSleeping)) await t.SetNetworkThrottleAsync(m);
                SetStatus($"Sekme ağ profili uygulandı: {lbl}", "#38BDF8");
            };
            limRow.Children.Add(b);
        }
        ctrlSp.Children.Add(limRow);
        ctrlCard.Child = ctrlSp;
        DockPanel.SetDock(ctrlCard, Dock.Top);

        _statusLbl = new TextBlock { Text = "Hazır — tüm canlı değerler Aether ayarlarıyla senkronizedir.", FontSize = 11, Foreground = muted, Margin = new Thickness(2, 8, 0, 0) };
        DockPanel.SetDock(_statusLbl, Dock.Bottom);

        _tabsPanel = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _tabsPanel };

        root.Children.Add(kpiGrid);
        root.Children.Add(ctrlCard);
        root.Children.Add(_statusLbl);
        root.Children.Add(scroll);
        Content = root;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += async (_, _) => await RefreshAsync();
    }

    private void SetStatus(string msg, string hex)
    {
        _statusLbl.Text = msg;
        _statusLbl.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private async Task RefreshAsync()
    {
        _tabsPanel.Children.Clear();
        var active = _getActiveTab();
        double totalJs = 0;
        int sleeping = 0;

        var cardBg = (Brush)Application.Current.Resources["CardBrush"];
        var line = (Brush)Application.Current.Resources["LineBrush"];
        var pillStyle = (Style)Application.Current.Resources["PillButton"];
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

        foreach (var tab in _tabs.ToList())
        {
            var t = tab;
            if (t.IsSleeping) sleeping++;
            double mb = t.IsSleeping ? 0 : await t.GetJsMemoryMbAsync();
            totalJs += mb;

            var card = new Border
            {
                Background = cardBg, BorderBrush = t == active ? (Brush)Application.Current.Resources["AccentBrightBrush"] : line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6)
            };
            var dock = new DockPanel();

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(new TextBlock
            {
                Text = t.IsSleeping ? "Uyuyor (0 MB)" : $"{mb:F1} MB JS",
                Foreground = t.IsSleeping ? muted : new SolidColorBrush((Color)ColorConverter.ConvertFromString(mb > 120 ? "#F87171" : "#38BDF8")),
                FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0)
            });

            if (t != active)
            {
                var bSleep = new Button { Content = t.IsSleeping ? "Uyandır" : "Uyut", Style = pillStyle, Padding = new Thickness(7, 2, 7, 2), FontSize = 10.5, Margin = new Thickness(0, 0, 4, 0) };
                bSleep.Click += async (_, _) => { _toggleTabSleep(t); await RefreshAsync(); };
                right.Children.Add(bSleep);
            }
            var bClose = new Button { Content = "Kapat", Style = pillStyle, Padding = new Thickness(7, 2, 7, 2), FontSize = 10.5, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F87171")) };
            bClose.Click += async (_, _) => { _closeTab(t); await RefreshAsync(); };
            right.Children.Add(bClose);

            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var wsTag = string.IsNullOrWhiteSpace(t.ContainerName) ? t.WorkspaceId : $"{t.WorkspaceId} • {t.ContainerName}";
            info.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(t.CurrentTitle) ? t.CurrentUrl : t.CurrentTitle, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = $"{wsTag}" + (t == active ? " • Aktif Sekme" : "") + (t.IsAudible ? " • Ses Çalıyor" : ""), Foreground = muted, FontSize = 10.5, Margin = new Thickness(0, 1, 0, 0) });
            dock.Children.Add(info);

            card.Child = dock;
            _tabsPanel.Children.Add(card);
        }

        double procMb = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        _kpiRam.Text = $"{procMb:F0} MB + {totalJs:F0} JS";
        _kpiTabs.Text = $"{_tabs.Count - sleeping} / {sleeping} ({_tabs.Count})";
        var d = App.Settings.Data;
        var modeName = d.BrowserModes.FirstOrDefault(m => m.Id.Equals(d.ActiveBrowserModeId, StringComparison.OrdinalIgnoreCase))?.Name ?? "Serbest (Özel)";
        _kpiMode.Text = modeName + (d.EcoMode ? " • Eko" : "");
        _kpiSpeed.Text = d.IdmSpeedLimitKBps <= 0 ? "Sınırsız" : $"{d.IdmSpeedLimitKBps / 1024.0:0.#} MB/s";
    }
}

// #17 Markdown Notes & #19 Offline Reading List
public class NotesAndReadingWindow : Window
{
    private readonly ListBox _notesList;
    private readonly ListBox _readList;

    public NotesAndReadingWindow(string currentUrl, string currentTitle, Action<string> openUrl)
    {
        Title = "Aether — Notlar & Çevrimdışı Okuma Listesi";
        Width = 740; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var tabs = new TabControl { Margin = new Thickness(12), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };

        // Tab 1: Markdown Notes
        var noteDock = new DockPanel { Margin = new Thickness(4) };
        var tbTitle = new TextBox { Text = currentTitle, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 6), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var tbBody = new TextBox { AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var nBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var bSave = new Button { Content = "💾 Notu Kaydet", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 0) };
        bSave.Click += (_, _) => { App.Vault.SaveNote(tbTitle.Text, tbBody.Text, currentUrl); tbBody.Clear(); RefreshNotes(); };
        var bDel = new Button { Content = "🗑 Seçili Notu Sil", Style = (Style)Application.Current.Resources["PillButton"] };
        bDel.Click += (_, _) => { if (_notesList?.SelectedItem is ListBoxItem li && li.Tag is NoteEntry n) { App.Vault.DeleteNote(n.Id); RefreshNotes(); } };
        nBtns.Children.Add(bSave); nBtns.Children.Add(bDel);
        var topN = new StackPanel(); topN.Children.Add(tbTitle); topN.Children.Add(tbBody); topN.Children.Add(nBtns);
        DockPanel.SetDock(topN, Dock.Top);
        _notesList = new ListBox { Background = (Brush)Application.Current.Resources["SurfaceBrush"], BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Foreground = Brushes.White };
        ScrollViewer.SetHorizontalScrollBarVisibility(_notesList, ScrollBarVisibility.Disabled);
        _notesList.MouseLeftButtonUp += (_, _) =>
        {
            if (_notesList.SelectedItem is ListBoxItem li && li.Tag is NoteEntry n && !string.IsNullOrWhiteSpace(n.SourceUrl) &&
                (n.SourceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || n.SourceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || n.SourceUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase)))
            {
                openUrl(n.SourceUrl);
            }
        };
        noteDock.Children.Add(topN); noteDock.Children.Add(_notesList);
        tabs.Items.Add(new TabItem { Header = "📝 Notlar", Content = noteDock });

        // Tab 2: Offline Reading List
        var readDock = new DockPanel { Margin = new Thickness(4) };
        _readList = new ListBox { Background = (Brush)Application.Current.Resources["SurfaceBrush"], BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Foreground = Brushes.White };
        ScrollViewer.SetHorizontalScrollBarVisibility(_readList, ScrollBarVisibility.Disabled);
        _readList.MouseLeftButtonUp += (_, _) =>
        {
            if (_readList.SelectedItem is ListBoxItem li && li.Tag is ReadingListItem r)
            {
                if (!string.IsNullOrWhiteSpace(r.Url) && (r.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || r.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                    openUrl(r.Url);
                else if (File.Exists(r.LocalPath))
                    openUrl(new Uri(r.LocalPath).AbsoluteUri);
            }
        };
        readDock.Children.Add(_readList);
        tabs.Items.Add(new TabItem { Header = "📚 Çevrimdışı Okuma Listesi", Content = readDock });

        Content = tabs;
        RefreshNotes();
        RefreshReading();
    }

    private void RefreshNotes()
    {
        _notesList.Items.Clear();
        foreach (var n in App.Vault.GetNotes())
        {
            var entry = n;
            var grid = new Grid { Margin = new Thickness(2, 3, 2, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = $"📝 {entry.Title}  •  {entry.UpdatedAt}",
                FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(entry.Body))
                left.Children.Add(new TextBlock
                {
                    Text = entry.Body, FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 48, Margin = new Thickness(0, 2, 0, 0)
                });
            if (!string.IsNullOrWhiteSpace(entry.SourceUrl))
                left.Children.Add(new TextBlock
                {
                    Text = $"↗ {entry.SourceUrl}", FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(126, 154, 208)),
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0),
                    ToolTip = "Tıklayınca bu siteye gider (açıksa açık sekmeye geçer)"
                });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var del = new Button
            {
                Content = "🗑", ToolTip = "Notu sil",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(7, 2, 7, 2), FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            del.Click += (_, e) => { e.Handled = true; App.Vault.DeleteNote(entry.Id); RefreshNotes(); };
            Grid.SetColumn(del, 1);
            grid.Children.Add(del);

            _notesList.Items.Add(new ListBoxItem { Content = grid, Tag = entry, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = System.Windows.Input.Cursors.Hand });
        }
    }

    private void RefreshReading()
    {
        _readList.Items.Clear();
        foreach (var r in App.Settings.Data.ReadingList.ToList())
        {
            var item = r;
            var grid = new Grid { Margin = new Thickness(2, 3, 2, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = $"📄 {item.Title}  •  {item.SavedAt}",
                FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(item.Url))
                left.Children.Add(new TextBlock
                {
                    Text = $"↗ {item.Url}", FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(126, 154, 208)),
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0),
                    ToolTip = "Tıklayınca siteye gider (açıksa açık sekmeye geçer)"
                });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var del = new Button
            {
                Content = "🗑", ToolTip = "Listeden kaldır",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(7, 2, 7, 2), FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            del.Click += (_, e) => { e.Handled = true; App.Settings.Data.ReadingList.Remove(item); App.Settings.Save(); RefreshReading(); };
            Grid.SetColumn(del, 1);
            grid.Children.Add(del);

            _readList.Items.Add(new ListBoxItem { Content = grid, Tag = item, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = System.Windows.Input.Cursors.Hand });
        }
    }
}

// #16 UserScript & Custom CSS Studio
public class UserScriptsWindow : Window
{
    private readonly ListBox _list;

    public UserScriptsWindow()
    {
        Title = "Aether — UserScript & Özel CSS Stüdyosu";
        Width = 720; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var tbName = new TextBox { Text = "Özel Stil / Script", Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(6, 4, 6, 4), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var tbDomain = new TextBox { Text = "*youtube.com*", Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(6, 4, 6, 4), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var tbCss = new TextBox { Text = "/* Özel CSS */", AcceptsReturn = true, Height = 65, Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(6), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var tbJs = new TextBox { Text = "// Özel JS", AcceptsReturn = true, Height = 65, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(6), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var bAdd = new Button { Content = "+ Script Ekle", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 0) };
        bAdd.Click += (_, _) =>
        {
            App.Settings.Data.UserScripts.Add(new UserScriptItem { Name = tbName.Text, DomainPattern = tbDomain.Text, Css = tbCss.Text, Js = tbJs.Text, Enabled = true });
            App.Settings.Save();
            Refresh();
        };
        var bDel = new Button { Content = "🗑 Seçiliyi Sil", Style = (Style)Application.Current.Resources["PillButton"] };
        bDel.Click += (_, _) =>
        {
            if (_list?.SelectedItem is ListBoxItem li && li.Tag is UserScriptItem u)
            {
                App.Settings.Data.UserScripts.Remove(u);
                App.Settings.Save();
                Refresh();
            }
        };
        row.Children.Add(bAdd); row.Children.Add(bDel);
        top.Children.Add(tbName); top.Children.Add(tbDomain); top.Children.Add(tbCss); top.Children.Add(tbJs); top.Children.Add(row);
        DockPanel.SetDock(top, Dock.Top);

        _list = new ListBox { Background = (Brush)Application.Current.Resources["SurfaceBrush"], BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Foreground = Brushes.White };
        root.Children.Add(top); root.Children.Add(_list);
        Content = root;
        Refresh();
    }

    private void Refresh()
    {
        _list.Items.Clear();
        foreach (var s in App.Settings.Data.UserScripts)
            _list.Items.Add(new ListBoxItem { Content = $"📜 {s.Name}  [{s.DomainPattern}]  ({(s.Enabled ? "Aktif" : "Pasif")})", Tag = s });
    }
}

// #24 Browser Importer + #27 E2EE Backup & Restore
public class ImportAndBackupWindow : Window
{
    public ImportAndBackupWindow(Action onBookmarksUpdated)
    {
        Title = "Aether — İçe Aktarma & Şifreli (E2EE) Yedekleme";
        Width = 600; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = "📥 Diğer Tarayıcılardan Yer İmlerini İçe Aktar", FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) });
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 20) };
        foreach (var bName in new[] { "Chrome", "Brave", "Brave Nightly", "Edge", "Opera", "Opera GX" })
        {
            var bn = bName;
            var btn = new Button { Content = $"⬇ {bn}", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 8, 8) };
            btn.Click += (_, _) =>
            {
                var (_, msg) = VaultAndDataService.ImportBookmarksFromChromiumBrowser(bn, App.Settings);
                onBookmarksUpdated();
                MessageBox.Show(msg, "İçe Aktarma");
            };
            row.Children.Add(btn);
        }
        sp.Children.Add(row);

        sp.Children.Add(new TextBlock { Text = "🔐 Uçtan Uca Şifreli (AES-256-GCM) Profil Yedeği", FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 8) });
        var pb = new PasswordBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 10), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White, ToolTip = "Yedekleme parolası" };
        sp.Children.Add(pb);

        var bkRow = new StackPanel { Orientation = Orientation.Horizontal };
        var bExport = new Button { Content = "💾 Şifreli Yedek Al (.aetherbackup)", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 8, 0) };
        bExport.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(pb.Password)) { MessageBox.Show("Önce bir şifreleme parolası girin.", "Yedekleme"); return; }
            var sd = new SaveFileDialog { FileName = $"AetherBackup_{DateTime.Now:yyyyMMdd}.aetherbackup", Filter = "Aether E2EE Backup|*.aetherbackup" };
            if (sd.ShowDialog() == true)
            {
                VaultAndDataService.CreateEncryptedBackup(App.Settings.ProfileDir, sd.FileName, pb.Password);
                MessageBox.Show("Şifreli yedek başarıyla oluşturuldu!", "E2EE Yedek");
            }
        };
        var bImport = new Button { Content = "📂 Şifreli Yedekten Geri Yükle", Style = (Style)Application.Current.Resources["PillButton"] };
        bImport.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(pb.Password)) { MessageBox.Show("Yedeğin parolasını girin.", "Geri Yükle"); return; }
            var od = new OpenFileDialog { Filter = "Aether E2EE Backup|*.aetherbackup" };
            if (od.ShowDialog() == true)
            {
                bool ok = VaultAndDataService.RestoreEncryptedBackup(od.FileName, App.Settings.ProfileDir, pb.Password);
                if (ok) { App.Settings.Load(); onBookmarksUpdated(); MessageBox.Show("Yedek geri yüklendi!", "Başarılı"); }
                else MessageBox.Show("Parola hatalı veya dosya bozuk.", "Hata");
            }
        };
        bkRow.Children.Add(bExport); bkRow.Children.Add(bImport);
        sp.Children.Add(bkRow);
        Content = sp;
    }
}

// #26 RSS / Atom Feed Reader
public class RssReaderWindow : Window
{
    private readonly ListBox _list;

    public RssReaderWindow(Action<string> openUrl)
    {
        Title = "Aether — RSS / Atom Haber & Manga Takipçisi";
        Width = 740; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(14) };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tbUrl = new TextBox { Text = "https://", Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 6, 0), Background = (Brush)Application.Current.Resources["SurfaceBrush"], Foreground = Brushes.White };
        var bAdd = new Button { Content = "+ RSS Ekle", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 0) };
        bAdd.Click += async (_, _) =>
        {
            if (!tbUrl.Text.StartsWith("http")) return;
            App.Settings.Data.RssFeeds.Add(new RssFeedItem { Title = new Uri(tbUrl.Text).Host, Url = tbUrl.Text.Trim() });
            App.Settings.Save();
            await RefreshAsync();
        };
        var bRef = new Button { Content = "↻ Yenile", Style = (Style)Application.Current.Resources["PillButton"] };
        bRef.Click += async (_, _) => await RefreshAsync();
        DockPanel.SetDock(bRef, Dock.Right); DockPanel.SetDock(bAdd, Dock.Right);
        bar.Children.Add(bRef); bar.Children.Add(bAdd); bar.Children.Add(tbUrl);
        DockPanel.SetDock(bar, Dock.Top);

        _list = new ListBox { Background = (Brush)Application.Current.Resources["SurfaceBrush"], BorderBrush = (Brush)Application.Current.Resources["LineBrush"], Foreground = Brushes.White };
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is ListBoxItem li && li.Tag is RssArticle a) openUrl(a.Link); };
        root.Children.Add(bar); root.Children.Add(_list);
        Content = root;
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _list.Items.Clear();
        _list.Items.Add(new ListBoxItem { Content = "📡 Akışlar güncelleniyor..." });
        var items = await VaultAndDataService.FetchRssFeedsAsync(App.Settings.Data.RssFeeds);
        _list.Items.Clear();
        foreach (var a in items)
            _list.Items.Add(new ListBoxItem { Content = $"[{a.FeedTitle}]  {a.Title}", Tag = a, ToolTip = a.Link });
    }
}

// AiAssistantWindow moved to dedicated UI/AiAssistantWindow.cs (v2.13.0 Streaming Chat & Browser Agent)
