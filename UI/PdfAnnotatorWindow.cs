using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace AetherV2.UI;

public sealed class PdfStickyNote
{
    public int PageIndex { get; set; }
    public string Text { get; set; } = "";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("HH:mm • dd.MM.yyyy");
}

/// <summary>
/// Native In-Browser PDF Note-Taking &amp; Highlighting Studio.
/// Uses Windows.Data.Pdf for crisp rendering + WPF InkCanvas for translucent highlighters,
/// pen annotations, stroke eraser, per-page sticky notes, persistent auto-save, and PNG/Markdown export.
/// </summary>
public class PdfAnnotatorWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private PdfDocument? _pdfDoc;
    private string _pdfPath = "";
    private string _notesDir = "";
    private int _pageIndex;
    private double _zoom = 1.0;
    private readonly List<PdfStickyNote> _notes = [];
    private readonly Dictionary<int, StrokeCollection> _pageStrokes = [];

    private readonly Image _pageImage;
    private readonly InkCanvas _ink;
    private readonly Grid _pageStage;
    private readonly TextBlock _pageStatusLbl;
    private readonly TextBlock _fileTitleLbl;
    private readonly StackPanel _notesListPanel;
    private readonly TextBox _noteInputBox;
    private readonly ScrollViewer _pageScroll;

    public PdfAnnotatorWindow(string? initialPathOrUrl = null)
    {
        Title = "▤ Aether — PDF Not Alma & Vurgulama Stüdyosu";
        Width = 1240;
        Height = 840;
        MinWidth = 860;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = MakeBrush("#0B0E17");
        Foreground = Brushes.White;

        var root = new DockPanel();
        _pageImage = new Image { Stretch = Stretch.Uniform };
        _ink = new InkCanvas { Background = Brushes.Transparent };
        SetHighlighter("#FACC15");

        // TOP TOOLBAR
        var topBar = new Border
        {
            Background = MakeBrush("#121624"),
            BorderBrush = MakeBrush("#243047"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 12, 8)
        };
        var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var openBtn = MakeBtn("▤ PDF Aç", true);
        openBtn.Click += async (_, _) => await PickAndOpenPdfAsync();
        bar.Children.Add(openBtn);

        var prevBtn = MakeBtn("◀ Önceki");
        prevBtn.Click += async (_, _) => await GoToPageAsync(_pageIndex - 1);
        bar.Children.Add(prevBtn);

        _pageStatusLbl = new TextBlock
        {
            Text = "0 / 0",
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.Bold,
            Foreground = MakeBrush("#E2E8F0"),
            Margin = new Thickness(6, 0, 6, 0)
        };
        bar.Children.Add(_pageStatusLbl);

        var nextBtn = MakeBtn("Sonraki ▸");
        nextBtn.Click += async (_, _) => await GoToPageAsync(_pageIndex + 1);
        bar.Children.Add(nextBtn);

        bar.Children.Add(MakeSep());

        // Highlighters
        foreach (var (lbl, hex) in new[] { ("✎ Sarı", "#FACC15"), ("✎ Yeşil", "#4ADE80"), ("✎ Pembe", "#F472B6"), ("✎ Mavi", "#38BDF8") })
        {
            var c = hex;
            var b = MakeBtn(lbl);
            b.Foreground = MakeBrush(c);
            b.Click += (_, _) => SetHighlighter(c);
            bar.Children.Add(b);
        }

        bar.Children.Add(MakeSep());

        // Pens
        foreach (var (lbl, hex) in new[] { ("✎ Kırmızı", "#EF4444"), ("✎ Mavi", "#60A5FA"), ("✎ Siyah", "#111827") })
        {
            var c = hex;
            var b = MakeBtn(lbl);
            b.Click += (_, _) => SetPen(c);
            bar.Children.Add(b);
        }

        var eraseBtn = MakeBtn("◌ Silgi");
        eraseBtn.Click += (_, _) => _ink.EditingMode = InkCanvasEditingMode.EraseByStroke;
        bar.Children.Add(eraseBtn);

        var undoBtn = MakeBtn("↩ Geri Al");
        undoBtn.Click += (_, _) => { if (_ink.Strokes.Count > 0) _ink.Strokes.RemoveAt(_ink.Strokes.Count - 1); };
        bar.Children.Add(undoBtn);

        var clearBtn = MakeBtn("× Temizle");
        clearBtn.Click += (_, _) => _ink.Strokes.Clear();
        bar.Children.Add(clearBtn);

        bar.Children.Add(MakeSep());

        var zoomOut = MakeBtn("−");
        zoomOut.Click += (_, _) => { _zoom = Math.Max(0.5, _zoom - 0.15); ApplyPageScale(); };
        bar.Children.Add(zoomOut);

        var zoomIn = MakeBtn("+");
        zoomIn.Click += (_, _) => { _zoom = Math.Min(2.5, _zoom + 0.15); ApplyPageScale(); };
        bar.Children.Add(zoomIn);

        var pngBtn = MakeBtn("▭ PNG Kaydet");
        pngBtn.Click += (_, _) => ExportCurrentPagePng();
        bar.Children.Add(pngBtn);

        var mdBtn = MakeBtn("▫ Notları .MD Kaydet");
        mdBtn.Click += (_, _) => ExportNotesMarkdown();
        bar.Children.Add(mdBtn);

        topBar.Child = bar;
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        // MAIN SPLIT: PDF VIEWPORT + RIGHT NOTES SIDEBAR
        var mainGrid = new Grid();
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });

        _pageStage = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(20),
            Background = Brushes.White
        };
        _pageStage.Children.Add(_pageImage);
        _pageStage.Children.Add(_ink);

        _pageScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = MakeBrush("#090B11"),
            Content = _pageStage
        };
        Grid.SetColumn(_pageScroll, 0);
        mainGrid.Children.Add(_pageScroll);

        // RIGHT SIDEBAR: STICKY NOTES
        var sideBorder = new Border
        {
            Background = MakeBrush("#111522"),
            BorderBrush = MakeBrush("#243047"),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(14)
        };
        var sideDock = new DockPanel();

        _fileTitleLbl = new TextBlock
        {
            Text = "PDF seçilmedi",
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Foreground = MakeBrush("#E2E8F0"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(_fileTitleLbl, Dock.Top);
        sideDock.Children.Add(_fileTitleLbl);

        var noteHdr = new TextBlock
        {
            Text = "✎ Sayfa Notları & Alıntılar",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = MakeBrush("#94A3B8"),
            Margin = new Thickness(0, 0, 0, 6)
        };
        DockPanel.SetDock(noteHdr, Dock.Top);
        sideDock.Children.Add(noteHdr);

        var addBox = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        _noteInputBox = new TextBox
        {
            Height = 72,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Background = MakeBrush("#0B0E17"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#2A3550"),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var addNoteBtn = MakeBtn("+ Bu Sayfaya Not Ekle", true);
        addNoteBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        addNoteBtn.Margin = new Thickness(0);
        addNoteBtn.Click += (_, _) => AddStickyNote();
        addBox.Children.Add(_noteInputBox);
        addBox.Children.Add(addNoteBtn);
        DockPanel.SetDock(addBox, Dock.Bottom);
        sideDock.Children.Add(addBox);

        _notesListPanel = new StackPanel();
        var notesScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _notesListPanel
        };
        sideDock.Children.Add(notesScroll);

        sideBorder.Child = sideDock;
        Grid.SetColumn(sideBorder, 1);
        mainGrid.Children.Add(sideBorder);

        root.Children.Add(mainGrid);
        Content = root;

        KeyDown += async (_, e) =>
        {
            if (e.OriginalSource is TextBox) return;
            if (e.Key == Key.Right || e.Key == Key.PageDown) { await GoToPageAsync(_pageIndex + 1); e.Handled = true; }
            else if (e.Key == Key.Left || e.Key == Key.PageUp) { await GoToPageAsync(_pageIndex - 1); e.Handled = true; }
        };

        Closing += (_, _) => SaveCurrentPdfAnnotations();

        Loaded += async (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(initialPathOrUrl))
                await OpenPathOrUrlAsync(initialPathOrUrl);
            else
                await PickAndOpenPdfAsync();
        };
    }

    private void SetHighlighter(string hex)
    {
        _ink.EditingMode = InkCanvasEditingMode.Ink;
        _ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = (Color)ColorConverter.ConvertFromString(hex),
            Width = 22,
            Height = 22,
            IsHighlighter = true,
            StylusTip = StylusTip.Rectangle
        };
    }

    private void SetPen(string hex)
    {
        _ink.EditingMode = InkCanvasEditingMode.Ink;
        _ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = (Color)ColorConverter.ConvertFromString(hex),
            Width = 3,
            Height = 3,
            IsHighlighter = false,
            FitToCurve = true
        };
    }

    private async Task PickAndOpenPdfAsync()
    {
        var dlg = new OpenFileDialog { Filter = "PDF Belgeleri (*.pdf)|*.pdf", Title = "Not Alınacak PDF Dosyasını Seç" };
        if (dlg.ShowDialog() == true)
            await OpenPathOrUrlAsync(dlg.FileName);
    }

    public async Task OpenPathOrUrlAsync(string pathOrUrl)
    {
        SaveCurrentPdfAnnotations();
        try
        {
            string localPath = pathOrUrl;
            if (pathOrUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var fu))
            {
                localPath = fu.LocalPath;
            }
            else if (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                _fileTitleLbl.Text = "⏳ PDF indiriliyor...";
                var bytes = await Http.GetByteArrayAsync(pathOrUrl);
                var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "pdf_cache");
                Directory.CreateDirectory(cacheDir);
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pathOrUrl)))[..12];
                localPath = Path.Combine(cacheDir, $"web_{hash}.pdf");
                await File.WriteAllBytesAsync(localPath, bytes);
            }

            if (!File.Exists(localPath))
            {
                await PickAndOpenPdfAsync();
                return;
            }

            _pdfPath = localPath;
            var file = await StorageFile.GetFileFromPathAsync(localPath);
            _pdfDoc = await PdfDocument.LoadFromFileAsync(file);

            var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(localPath.ToLowerInvariant())))[..16];
            _notesDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "pdf_notes", keyHash);
            Directory.CreateDirectory(_notesDir);

            LoadAnnotationsFromDisk();
            _fileTitleLbl.Text = $"▤ {Path.GetFileName(localPath)}";
            _pageIndex = 0;
            await GoToPageAsync(0);
            RebuildNotesList();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"PDF açılamadı: {ex.Message}", "PDF Stüdyosu");
        }
    }

    private async Task GoToPageAsync(int target)
    {
        if (_pdfDoc == null || _pdfDoc.PageCount == 0) return;
        SaveCurrentPageStrokes();

        _pageIndex = Math.Clamp(target, 0, (int)_pdfDoc.PageCount - 1);
        _pageStatusLbl.Text = $"{_pageIndex + 1} / {_pdfDoc.PageCount}";
        long reqId = ++_pageRenderSeq;

        try
        {
            using var page = _pdfDoc.GetPage((uint)_pageIndex);
            using var stream = new InMemoryRandomAccessStream();
            var opts = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(900, Math.Round(page.Size.Width * 1.8))
            };
            await page.RenderToStreamAsync(stream, opts);
            if (reqId != _pageRenderSeq) return;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream.AsStreamForRead();
            bmp.EndInit();
            bmp.Freeze();

            _pageImage.Source = bmp;
            ApplyPageScale();

            _ink.Strokes = _pageStrokes.TryGetValue(_pageIndex, out var sc) ? sc : new StrokeCollection();
            _pageScroll.ScrollToVerticalOffset(0);
        }
        catch { }
    }
    private long _pageRenderSeq;

    private void ApplyPageScale()
    {
        if (_pageImage.Source is BitmapSource bs)
        {
            double baseW = Math.Min(820, bs.PixelWidth);
            double ratio = bs.PixelHeight / (double)Math.Max(1, bs.PixelWidth);
            double baseH = Math.Round(baseW * ratio);
            _pageStage.Width = baseW;
            _pageStage.Height = baseH;
            _pageImage.Width = baseW;
            _pageImage.Height = baseH;
            _ink.Width = baseW;
            _ink.Height = baseH;
            // ScaleTransform keeps InkCanvas stroke coordinates 100% locked to PDF text at every zoom level!
            _pageStage.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        }
    }

    private void AddStickyNote()
    {
        var txt = _noteInputBox.Text.Trim();
        if (string.IsNullOrEmpty(txt) || _pdfDoc == null) return;
        _notes.Insert(0, new PdfStickyNote { PageIndex = _pageIndex, Text = txt });
        _noteInputBox.Clear();
        RebuildNotesList();
        SaveCurrentPdfAnnotations();
    }

    private void RebuildNotesList()
    {
        _notesListPanel.Children.Clear();
        if (_notes.Count == 0)
        {
            _notesListPanel.Children.Add(new TextBlock
            {
                Text = "Henüz not eklenmedi.\nAşağıdan aktif sayfaya not ekleyebilir veya kalemle vurgulayabilirsin.",
                Foreground = MakeBrush("#64748B"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });
            return;
        }

        foreach (var note in _notes.ToList())
        {
            var n = note;
            var card = new Border
            {
                Background = MakeBrush("#181E30"),
                BorderBrush = MakeBrush("#2B3754"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel();
            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            hdr.Children.Add(new TextBlock
            {
                Text = $"Sayfa {n.PageIndex + 1} • {n.CreatedAt}",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush("#A78BFA")
            });
            var del = new Button
            {
                Content = "✕",
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = MakeBrush("#94A3B8"),
                Cursor = Cursors.Hand,
                FontSize = 11
            };
            del.Click += (_, e) =>
            {
                e.Handled = true;
                _notes.Remove(n);
                RebuildNotesList();
                SaveCurrentPdfAnnotations();
            };
            DockPanel.SetDock(del, Dock.Right);
            hdr.Children.Add(del);
            sp.Children.Add(hdr);
            sp.Children.Add(new TextBlock { Text = n.Text, FontSize = 12, Foreground = MakeBrush("#E2E8F0"), TextWrapping = TextWrapping.Wrap });
            card.Child = sp;
            card.MouseLeftButtonUp += async (_, _) => await GoToPageAsync(n.PageIndex);
            _notesListPanel.Children.Add(card);
        }
    }

    private void SaveCurrentPageStrokes()
    {
        if (_pdfDoc == null) return;
        _pageStrokes[_pageIndex] = _ink.Strokes;
    }

    private void LoadAnnotationsFromDisk()
    {
        _notes.Clear();
        _pageStrokes.Clear();
        if (string.IsNullOrEmpty(_notesDir) || !Directory.Exists(_notesDir)) return;

        var jsonPath = Path.Combine(_notesDir, "notes.json");
        if (File.Exists(jsonPath))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<List<PdfStickyNote>>(File.ReadAllText(jsonPath));
                if (loaded != null) _notes.AddRange(loaded);
            }
            catch { }
        }

        foreach (var isf in Directory.GetFiles(_notesDir, "page_*.isf"))
        {
            var name = Path.GetFileNameWithoutExtension(isf);
            if (int.TryParse(name.Replace("page_", ""), out int idx))
            {
                try
                {
                    using var fs = File.OpenRead(isf);
                    _pageStrokes[idx] = new StrokeCollection(fs);
                }
                catch { }
            }
        }
    }

    private void SaveCurrentPdfAnnotations()
    {
        if (string.IsNullOrEmpty(_notesDir) || _pdfDoc == null) return;
        SaveCurrentPageStrokes();
        try
        {
            Directory.CreateDirectory(_notesDir);
            File.WriteAllText(Path.Combine(_notesDir, "notes.json"), JsonSerializer.Serialize(_notes, new JsonSerializerOptions { WriteIndented = true }));
            foreach (var kv in _pageStrokes)
            {
                var p = Path.Combine(_notesDir, $"page_{kv.Key}.isf");
                if (kv.Value.Count == 0) { if (File.Exists(p)) File.Delete(p); continue; }
                using var fs = File.Create(p);
                kv.Value.Save(fs);
            }
        }
        catch { }
    }

    private void ExportCurrentPagePng()
    {
        if (_pdfDoc == null) return;
        var dlg = new SaveFileDialog { Filter = "PNG Görsel (*.png)|*.png", FileName = $"{Path.GetFileNameWithoutExtension(_pdfPath)}_sayfa{_pageIndex + 1}.png" };
        if (dlg.ShowDialog() != true) return;

        // Render at unscaled 1.0x geometry so zoomed-in/out LayoutTransform never clips the exported PNG
        var prevTransform = _pageStage.LayoutTransform;
        _pageStage.LayoutTransform = Transform.Identity;
        _pageStage.UpdateLayout();
        try
        {
            int pxW = (int)Math.Max(1, Math.Round(_pageStage.ActualWidth > 0 ? _pageStage.ActualWidth : _pageStage.Width));
            int pxH = (int)Math.Max(1, Math.Round(_pageStage.ActualHeight > 0 ? _pageStage.ActualHeight : _pageStage.Height));
            var rtb = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(_pageStage);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(dlg.FileName);
            enc.Save(fs);
        }
        finally
        {
            _pageStage.LayoutTransform = prevTransform;
            _pageStage.UpdateLayout();
        }
        MessageBox.Show("Sayfa vurgularıyla birlikte PNG olarak kaydedildi!", "PDF Stüdyosu");
    }

    private void ExportNotesMarkdown()
    {
        if (_notes.Count == 0) { MessageBox.Show("Dışa aktarılacak not bulunamadı.", "PDF Stüdyosu"); return; }
        var dlg = new SaveFileDialog { Filter = "Markdown (*.md)|*.md", FileName = $"{Path.GetFileNameWithoutExtension(_pdfPath)}_notlar.md" };
        if (dlg.ShowDialog() != true) return;

        var sb = new StringBuilder();
        sb.AppendLine($"# {Path.GetFileName(_pdfPath)} — PDF Notları\n");
        foreach (var n in _notes.OrderBy(x => x.PageIndex))
            sb.AppendLine($"- **Sayfa {n.PageIndex + 1}** *({n.CreatedAt})*: {n.Text}");
        File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show("Tüm PDF notları Markdown (.md) olarak kaydedildi!", "PDF Stüdyosu");
    }

    private static Button MakeBtn(string text, bool primary = false) => new()
    {
        Content = text,
        Background = MakeBrush(primary ? "#6D28D9" : "#1B2135"),
        Foreground = Brushes.White,
        BorderBrush = MakeBrush(primary ? "#8B5CF6" : "#2D3856"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(9, 4, 9, 4),
        Margin = new Thickness(0, 0, 5, 0),
        FontSize = 11.5,
        Cursor = Cursors.Hand
    };

    private static Border MakeSep() => new() { Width = 1, Height = 20, Background = MakeBrush("#2B3754"), Margin = new Thickness(4, 0, 8, 0) };
    private static SolidColorBrush MakeBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
