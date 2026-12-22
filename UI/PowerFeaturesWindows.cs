using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AetherV2.Core;
using AetherV2.Engine;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AetherV2.UI;

// ════════════════════════════════════════════════════════════════════════════
// 1. ADVANCED SCREENSHOT & ANNOTATION STUDIO (Full-Page / Region / Draw / Copy)
// ════════════════════════════════════════════════════════════════════════════
public class ScreenshotStudioWindow : Window
{
    private readonly Image _img;
    private readonly Canvas _drawCanvas;
    private readonly Grid _surfaceGrid;
    private BitmapSource _sourceBmp;
    private string _tool = "pen"; // pen | highlight | rect | crop
    private bool _drawing;
    private Point _startPt;
    private Polyline? _activeLine;
    private Rectangle? _activeRect;
    private readonly Stack<UIElement> _undoStack = new();

    public ScreenshotStudioWindow(BitmapSource bitmap, string pageTitle)
    {
        _sourceBmp = bitmap;
        Title = LocalizationService.T("ss.title");
        Width = 980;
        Height = 680;
        MinWidth = 680;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(13, 16, 22));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(12) };

        // Top toolbar
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        Button MkBtn(string txt, Action click, bool accent = false)
        {
            var b = new Button
            {
                Content = txt,
                Height = 30,
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(0, 0, 6, 4),
                Background = new SolidColorBrush(accent ? Color.FromRgb(56, 109, 189) : Color.FromRgb(25, 30, 42)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                FontSize = 11.5,
                Cursor = Cursors.Hand
            };
            b.Click += (_, _) => click();
            return b;
        }

        bar.Children.Add(MkBtn("✏ " + LocalizationService.T("ss.pen"), () => _tool = "pen"));
        bar.Children.Add(MkBtn("✦ " + LocalizationService.T("ss.highlight"), () => _tool = "highlight"));
        bar.Children.Add(MkBtn("▢ " + LocalizationService.T("ss.rect"), () => _tool = "rect"));
        bar.Children.Add(MkBtn("✂ " + LocalizationService.T("ss.crop"), () => _tool = "crop"));
        bar.Children.Add(MkBtn("↶ " + LocalizationService.T("ss.undo"), UndoLast));
        bar.Children.Add(MkBtn("📋 " + LocalizationService.T("ss.copy"), CopyComposite, accent: true));
        bar.Children.Add(MkBtn("💾 " + LocalizationService.T("ss.save"), () => SaveComposite(pageTitle), accent: true));

        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        _img = new Image { Source = _sourceBmp, Stretch = Stretch.Uniform };
        _drawCanvas = new Canvas { Background = Brushes.Transparent, Cursor = Cursors.Cross };
        _surfaceGrid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true
        };
        _surfaceGrid.Children.Add(_img);
        _surfaceGrid.Children.Add(_drawCanvas);

        _drawCanvas.MouseLeftButtonDown += OnCanvasDown;
        _drawCanvas.MouseMove += OnCanvasMove;
        _drawCanvas.MouseLeftButtonUp += OnCanvasUp;

        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(9, 11, 16)),
            Content = _surfaceGrid
        };
        root.Children.Add(scroll);
        Content = root;
    }

    private void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        _drawing = true;
        _startPt = e.GetPosition(_drawCanvas);
        _drawCanvas.CaptureMouse();

        if (_tool is "pen" or "highlight")
        {
            _activeLine = new Polyline
            {
                Stroke = _tool == "highlight"
                    ? new SolidColorBrush(Color.FromArgb(115, 250, 204, 21))
                    : new SolidColorBrush(Color.FromRgb(244, 63, 94)),
                StrokeThickness = _tool == "highlight" ? 18 : 3,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            _activeLine.Points.Add(_startPt);
            _drawCanvas.Children.Add(_activeLine);
            _undoStack.Push(_activeLine);
        }
        else
        {
            _activeRect = new Rectangle
            {
                Stroke = new SolidColorBrush(_tool == "crop" ? Color.FromRgb(56, 189, 248) : Color.FromRgb(244, 63, 94)),
                StrokeThickness = 2,
                StrokeDashArray = _tool == "crop" ? new DoubleCollection([4, 3]) : null,
                Fill = _tool == "crop" ? new SolidColorBrush(Color.FromArgb(35, 56, 189, 248)) : Brushes.Transparent
            };
            Canvas.SetLeft(_activeRect, _startPt.X);
            Canvas.SetTop(_activeRect, _startPt.Y);
            _drawCanvas.Children.Add(_activeRect);
            if (_tool != "crop") _undoStack.Push(_activeRect);
        }
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (!_drawing) return;
        var pt = e.GetPosition(_drawCanvas);
        if (_activeLine != null)
        {
            _activeLine.Points.Add(pt);
        }
        else if (_activeRect != null)
        {
            Canvas.SetLeft(_activeRect, Math.Min(_startPt.X, pt.X));
            Canvas.SetTop(_activeRect, Math.Min(_startPt.Y, pt.Y));
            _activeRect.Width = Math.Abs(pt.X - _startPt.X);
            _activeRect.Height = Math.Abs(pt.Y - _startPt.Y);
        }
    }

    private void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        _drawCanvas.ReleaseMouseCapture();

        if (_tool == "crop" && _activeRect != null)
        {
            double rx = Canvas.GetLeft(_activeRect);
            double ry = Canvas.GetTop(_activeRect);
            double rw = _activeRect.Width;
            double rh = _activeRect.Height;
            _drawCanvas.Children.Remove(_activeRect);
            _activeRect = null;

            if (rw >= 16 && rh >= 16 && _img.ActualWidth > 0 && _img.ActualHeight > 0)
            {
                var flat = RenderFlatBitmap();
                double sx = flat.PixelWidth / _img.ActualWidth;
                double sy = flat.PixelHeight / _img.ActualHeight;
                int x = Math.Clamp((int)(rx * sx), 0, flat.PixelWidth - 2);
                int y = Math.Clamp((int)(ry * sy), 0, flat.PixelHeight - 2);
                int w = Math.Clamp((int)(rw * sx), 2, flat.PixelWidth - x);
                int h = Math.Clamp((int)(rh * sy), 2, flat.PixelHeight - y);
                _sourceBmp = new CroppedBitmap(flat, new Int32Rect(x, y, w, h));
                _img.Source = _sourceBmp;
                _drawCanvas.Children.Clear();
                _undoStack.Clear();
            }
        }
        _activeLine = null;
        _activeRect = null;
    }

    private void UndoLast()
    {
        if (_undoStack.Count == 0) return;
        _drawCanvas.Children.Remove(_undoStack.Pop());
    }

    private BitmapSource RenderFlatBitmap()
    {
        int w = Math.Max(1, (int)Math.Round(_surfaceGrid.ActualWidth));
        int h = Math.Max(1, (int)Math.Round(_surfaceGrid.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_surfaceGrid);
        return rtb;
    }

    private void CopyComposite()
    {
        try
        {
            Clipboard.SetImage(RenderFlatBitmap());
            MessageBox.Show(this, LocalizationService.T("ss.copied"), Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch { }
    }

    private void SaveComposite(string pageTitle)
    {
        var safe = DownloadService.SanitizeName(pageTitle, "Aether_Screenshot");
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationService.T("ss.save"),
            FileName = $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            Filter = "PNG (*.png)|*.png"
        };
        if (sfd.ShowDialog(this) != true) return;
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(RenderFlatBitmap()));
            using var fs = File.Create(sfd.FileName);
            enc.Save(fs);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title); }
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 2. SITE-SPECIFIC CUSTOM CSS ("ARC BOOSTS") EDITOR
// ════════════════════════════════════════════════════════════════════════════
public class SiteBoostCssWindow : Window
{
    public SiteBoostCssWindow(string host, Action<string> onApplyLive)
    {
        Title = $"{LocalizationService.T("boost.title")} — {host}";
        Width = 560;
        Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 18, 26));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };
        var hdr = new TextBlock
        {
            Text = $"{LocalizationService.T("boost.desc")} ({host})",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(hdr, Dock.Top);
        root.Children.Add(hdr);

        App.Settings.Data.SiteCustomCss.TryGetValue(host, out var existing);
        var editor = new TextBox
        {
            Text = existing ?? "",
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)),
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
            FontSize = 12.5,
            Padding = new Thickness(10)
        };

        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void AddPreset(string lbl, string css)
        {
            var b = new Button
            {
                Content = lbl, Height = 25, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 4),
                Background = new SolidColorBrush(Color.FromRgb(25, 30, 42)), Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), FontSize = 11, Cursor = Cursors.Hand
            };
            b.Click += (_, _) => editor.Text = (editor.Text + "\n" + css).Trim();
            presets.Children.Add(b);
        }
        AddPreset("A+ " + LocalizationService.T("boost.preset_font"), "body, p, article { font-size: 18px !important; line-height: 1.7 !important; }");
        AddPreset("✦ " + LocalizationService.T("boost.preset_clean"), "aside, [class*='sidebar'], [class*='banner'] { display: none !important; }");
        AddPreset("◐ " + LocalizationService.T("boost.preset_dark"), "html { filter: invert(0.92) hue-rotate(180deg) !important; } img, video { filter: invert(1) hue-rotate(180deg) !important; }");
        DockPanel.SetDock(presets, Dock.Top);
        root.Children.Add(presets);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var clearBtn = new Button { Content = LocalizationService.T("btn.clear"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(42, 26, 30)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
        clearBtn.Click += (_, _) =>
        {
            editor.Text = "";
            App.Settings.Data.SiteCustomCss.Remove(host);
            App.Settings.Save();
            onApplyLive("");
        };
        var saveBtn = new Button { Content = LocalizationService.T("btn.save_apply"), Height = 30, Padding = new Thickness(14, 0, 14, 0), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand };
        saveBtn.Click += (_, _) =>
        {
            var css = (editor.Text ?? "").Trim();
            if (string.IsNullOrEmpty(css)) App.Settings.Data.SiteCustomCss.Remove(host);
            else App.Settings.Data.SiteCustomCss[host] = css;
            App.Settings.Save();
            onApplyLive(css);
            Close();
        };
        footer.Children.Add(clearBtn);
        footer.Children.Add(saveBtn);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(editor);
        Content = root;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 3. CENTRAL SITE PERMISSIONS & ANTI-FINGERPRINTING MANAGER
// ════════════════════════════════════════════════════════════════════════════
public class SitePermissionsManagerWindow : Window
{
    private readonly StackPanel _listPanel = new();

    public SitePermissionsManagerWindow(string? currentHost = null)
    {
        Title = LocalizationService.T("perm.title");
        Width = 620;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 18, 26));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };

        var addRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var hostBox = new TextBox
        {
            Text = currentHost ?? "",
            Height = 32,
            Padding = new Thickness(10, 6, 10, 6),
            Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255))
        };
        var addBtn = new Button
        {
            Content = "+ " + LocalizationService.T("perm.add_site"),
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        addBtn.Click += (_, _) =>
        {
            var h = (hostBox.Text ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(h)) return;
            App.Settings.Data.SitePermissions.TryAdd(h, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            App.Settings.Save();
            Rebuild();
        };
        DockPanel.SetDock(addBtn, Dock.Right);
        addRow.Children.Add(addBtn);
        addRow.Children.Add(hostBox);
        DockPanel.SetDock(addRow, Dock.Top);
        root.Children.Add(addRow);

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _listPanel });
        Content = root;
        Rebuild();
    }

    private void Rebuild()
    {
        _listPanel.Children.Clear();
        var perms = App.Settings.Data.SitePermissions;
        if (perms.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = LocalizationService.T("perm.empty"),
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(4, 12, 4, 0)
            });
            return;
        }

        string[] kinds = ["Camera", "Microphone", "Geolocation", "Notifications"];
        foreach (var kv in perms.ToList())
        {
            var host = kv.Key;
            var map = kv.Value;
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 25, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var del = new Button { Content = "×", Width = 22, Height = 22, Background = Brushes.Transparent, Foreground = Brushes.LightCoral, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            del.Click += (_, _) => { App.Settings.Data.SitePermissions.Remove(host); App.Settings.Save(); Rebuild(); };
            DockPanel.SetDock(del, Dock.Right);
            top.Children.Add(del);
            top.Children.Add(new TextBlock { Text = host, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = Brushes.White });
            sp.Children.Add(top);

            var grid = new WrapPanel();
            foreach (var k in kinds)
            {
                var state = map.TryGetValue(k, out var st) ? st : "Ask";
                var pill = new Button
                {
                    Content = $"{k}: {state}",
                    Height = 25,
                    Padding = new Thickness(8, 0, 8, 0),
                    Margin = new Thickness(0, 0, 6, 4),
                    Background = new SolidColorBrush(state == "Allow" ? Color.FromRgb(22, 78, 56) : (state == "Deny" ? Color.FromRgb(92, 28, 34) : Color.FromRgb(30, 36, 48))),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    FontSize = 11,
                    Cursor = Cursors.Hand
                };
                var ck = k;
                pill.Click += (_, _) =>
                {
                    var cur = map.TryGetValue(ck, out var s) ? s : "Ask";
                    var next = cur == "Ask" ? "Allow" : (cur == "Allow" ? "Deny" : "Ask");
                    map[ck] = next;
                    App.Settings.Save();
                    Rebuild();
                };
                grid.Children.Add(pill);
            }

            bool fpAllowed = App.Settings.Data.FingerprintAllowlist.Contains(host, StringComparer.OrdinalIgnoreCase);
            var fpBtn = new Button
            {
                Content = fpAllowed ? "Fingerprint: Off" : "Fingerprint: Shielded",
                Height = 25, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 4),
                Background = new SolidColorBrush(fpAllowed ? Color.FromRgb(82, 58, 22) : Color.FromRgb(28, 52, 86)),
                Foreground = Brushes.White, BorderThickness = new Thickness(0), FontSize = 11, Cursor = Cursors.Hand
            };
            fpBtn.Click += (_, _) =>
            {
                if (fpAllowed) App.Settings.Data.FingerprintAllowlist.RemoveAll(x => x.Equals(host, StringComparison.OrdinalIgnoreCase));
                else App.Settings.Data.FingerprintAllowlist.Add(host);
                App.Settings.Save();
                Rebuild();
            };
            grid.Children.Add(fpBtn);

            sp.Children.Add(grid);
            card.Child = sp;
            _listPanel.Children.Add(card);
        }
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 4. OMNIBOX SEARCH KEYWORDS / BANGS MANAGER
// ════════════════════════════════════════════════════════════════════════════
public class SearchKeywordsWindow : Window
{
    private readonly StackPanel _listPanel = new();

    public SearchKeywordsWindow()
    {
        Title = LocalizationService.T("kw.title");
        Width = 600;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 18, 26));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };
        var hdr = new TextBlock { Text = LocalizationService.T("kw.desc"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(hdr, Dock.Top);
        root.Children.Add(hdr);

        var addRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(85) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var kwBox = new TextBox { Text = "so", Height = 30, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)), Foreground = Brushes.White, CaretBrush = Brushes.White };
        var urlBox = new TextBox { Text = "https://stackoverflow.com/search?q=%s", Height = 30, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)), Foreground = Brushes.White, CaretBrush = Brushes.White };
        var addBtn = new Button { Content = "+ " + LocalizationService.T("btn.add"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
        addBtn.Click += (_, _) =>
        {
            var k = (kwBox.Text ?? "").Trim().ToLowerInvariant();
            var u = (urlBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(u)) return;
            App.Settings.Data.SearchKeywords[k] = u;
            App.Settings.Save();
            Rebuild();
        };
        Grid.SetColumn(kwBox, 0); Grid.SetColumn(urlBox, 1); Grid.SetColumn(addBtn, 2);
        addRow.Children.Add(kwBox); addRow.Children.Add(urlBox); addRow.Children.Add(addBtn);
        DockPanel.SetDock(addRow, Dock.Top);
        root.Children.Add(addRow);

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _listPanel });
        Content = root;
        Rebuild();
    }

    private void Rebuild()
    {
        _listPanel.Children.Clear();
        foreach (var kv in App.Settings.Data.SearchKeywords.OrderBy(x => x.Key))
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var del = new Button { Content = "×", Width = 24, Height = 24, Background = Brushes.Transparent, Foreground = Brushes.LightCoral, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            var k = kv.Key;
            del.Click += (_, _) => { App.Settings.Data.SearchKeywords.Remove(k); App.Settings.Save(); Rebuild(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            var badge = new Border { Background = new SolidColorBrush(Color.FromRgb(32, 48, 76)), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 10, 0), Child = new TextBlock { Text = kv.Key, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)) } };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock { Text = kv.Value, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), TextTrimming = TextTrimming.CharacterEllipsis });
            _listPanel.Children.Add(row);
        }
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 5. CUSTOM KEYBINDINGS EDITOR
// ════════════════════════════════════════════════════════════════════════════
public class KeybindingsEditorWindow : Window
{
    public static readonly (string ActionId, string LabelKey, string DefaultShortcut)[] Actions =
    [
        ("screenshot",      "kb.screenshot",      "Ctrl+Shift+S"),
        ("ai_studio",       "kb.ai_studio",       "Ctrl+Shift+O"),
        ("video_controls",  "kb.video_controls",  "Ctrl+Shift+V"),
        ("site_boost",      "kb.site_boost",      "Ctrl+Shift+B"),
        ("command_palette", "kb.command_palette", "Ctrl+K"),
        ("clean_copy",      "kb.clean_copy",      "Ctrl+Shift+C"),
    ];

    public KeybindingsEditorWindow()
    {
        Title = LocalizationService.T("kb.title");
        Width = 520;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 18, 26));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };
        var sp = new StackPanel();
        var boxes = new Dictionary<string, TextBox>();

        foreach (var (id, lblKey, def) in Actions)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var tb = new TextBox
            {
                Text = App.Settings.Data.CustomKeybindings.TryGetValue(id, out var saved) && !string.IsNullOrWhiteSpace(saved) ? saved : def,
                Width = 170, Height = 30, Padding = new Thickness(8, 5, 8, 5),
                Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)), Foreground = Brushes.White, CaretBrush = Brushes.White,
                IsReadOnly = true, Cursor = Cursors.Hand
            };
            tb.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
                var parts = new List<string>();
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
                parts.Add(key.ToString());
                tb.Text = string.Join("+", parts);
            };
            DockPanel.SetDock(tb, Dock.Right);
            row.Children.Add(tb);
            row.Children.Add(new TextBlock { Text = LocalizationService.T(lblKey), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            sp.Children.Add(row);
            boxes[id] = tb;
        }

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var reset = new Button { Content = LocalizationService.T("btn.reset"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(32, 37, 48)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
        reset.Click += (_, _) =>
        {
            App.Settings.Data.CustomKeybindings.Clear();
            App.Settings.Save();
            foreach (var (id, _, def) in Actions) boxes[id].Text = def;
        };
        var save = new Button { Content = LocalizationService.T("btn.save"), Height = 30, Padding = new Thickness(16, 0, 16, 0), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand };
        save.Click += (_, _) =>
        {
            foreach (var kv in boxes) App.Settings.Data.CustomKeybindings[kv.Key] = kv.Value.Text.Trim();
            App.Settings.Save();
            Close();
        };
        footer.Children.Add(reset); footer.Children.Add(save);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp });
        Content = root;
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 6. MULTI-PROFILE SWITCHER
// ════════════════════════════════════════════════════════════════════════════
public class ProfileSwitcherWindow : Window
{
    public ProfileSwitcherWindow()
    {
        Title = LocalizationService.T("prof.title");
        Width = 420;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 18, 26));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };
        var list = new StackPanel();

        void Rebuild()
        {
            list.Children.Clear();
            foreach (var p in PowerSuiteService.ListProfiles())
            {
                bool active = p.Equals(PowerSuiteService.ActiveProfileName, StringComparison.OrdinalIgnoreCase);
                var btn = new Button
                {
                    Content = active ? $"● {p} ({LocalizationService.T("prof.active")})" : $"○ {p}",
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Height = 38, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 6),
                    Background = new SolidColorBrush(active ? Color.FromRgb(30, 48, 76) : Color.FromRgb(22, 26, 36)),
                    Foreground = Brushes.White, BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(active ? Color.FromRgb(56, 189, 248) : Color.FromArgb(20, 255, 255, 255)),
                    Cursor = Cursors.Hand
                };
                var name = p;
                btn.Click += (_, _) => { if (!active) { PowerSuiteService.LaunchProfile(name); Close(); } };
                list.Children.Add(btn);
            }
        }

        var addRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var nameBox = new TextBox { Height = 32, Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromRgb(10, 12, 18)), Foreground = Brushes.White, CaretBrush = Brushes.White };
        var addBtn = new Button { Content = "+ " + LocalizationService.T("prof.create"), Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
        addBtn.Click += (_, _) =>
        {
            var n = (nameBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(n)) return;
            PowerSuiteService.LaunchProfile(n);
            Close();
        };
        DockPanel.SetDock(addBtn, Dock.Right);
        addRow.Children.Add(addBtn); addRow.Children.Add(nameBox);
        DockPanel.SetDock(addRow, Dock.Bottom);
        root.Children.Add(addRow);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        Content = root;
        Rebuild();
    }
}

// ════════════════════════════════════════════════════════════════════════════
// 7. STANDALONE PWA / DESKTOP WEB APP WINDOW (--app=<url>)
// ════════════════════════════════════════════════════════════════════════════
public class WebAppWindow : Window
{
    private readonly WebView2 _wv;

    public WebAppWindow(string url, string appTitle)
    {
        Title = string.IsNullOrWhiteSpace(appTitle) ? "Aether Web App" : appTitle;
        Width = 1120;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(14, 16, 22));
        SourceInitialized += (_, _) =>
        {
            Win11Dwm.ApplyDarkTitleBar(this);
            Win11Dwm.ApplyTaskbarPinProperties(this, $"Aether.WebApp.{Math.Abs(url.GetHashCode())}", Environment.ProcessPath, Title);
        };

        try
        {
            var ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            if (File.Exists(ico)) Icon = BitmapFrame.Create(new Uri(ico));
        }
        catch { }

        _wv = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 14, 16, 22)
        };
        Content = _wv;

        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.R) { _wv.CoreWebView2?.Reload(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Left && _wv.CoreWebView2?.CanGoBack == true) { _wv.CoreWebView2.GoBack(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Right && _wv.CoreWebView2?.CanGoForward == true) { _wv.CoreWebView2.GoForward(); e.Handled = true; }
        };

        Loaded += async (_, _) =>
        {
            try
            {
                var env = await BrowserTab.GetEnvironmentAsync(App.Settings.ProfileDir);
                await _wv.EnsureCoreWebView2Async(env);
                if (_wv.CoreWebView2 != null)
                {
                    _wv.CoreWebView2.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
                    _wv.CoreWebView2.DocumentTitleChanged += (_, _) =>
                    {
                        var dt = _wv.CoreWebView2?.DocumentTitle;
                        if (!string.IsNullOrWhiteSpace(dt)) Dispatcher.BeginInvoke(() => Title = dt);
                    };
                    _wv.CoreWebView2.Navigate(url);
                }
            }
            catch { }
        };
        Closing += (_, _) => { try { _wv.Dispose(); } catch { } };
    }
}
