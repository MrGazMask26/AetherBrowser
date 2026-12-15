using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AetherV2.Core;
using Microsoft.Win32;

namespace AetherV2.UI;

/// <summary>
/// 100% Offline Instant QR Code Share Dialog for the active URL.
/// </summary>
public class QrShareWindow : Window
{
    public QrShareWindow(string url)
    {
        Title = "QR Kod ile Paylaş";
        Width = 340; Height = 410;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var sp = new StackPanel { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = "Telefondan Anında Aç", FontSize = 15, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });

        var qrBorder = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        var qrImg = new Image { Width = 210, Height = 210, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(qrImg, BitmapScalingMode.NearestNeighbor);
        try
        {
            qrImg.Source = LocalQrGenerator.RenderQrBitmap(url, 240);
        }
        catch { }
        qrBorder.Child = qrImg;
        sp.Children.Add(qrBorder);

        sp.Children.Add(new TextBlock
        {
            Text = url.Length > 48 ? url[..48] + "…" : url,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
            FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12)
        });

        var copyBtn = new Button { Content = "Bağlantıyı Kopyala", Style = (Style)Application.Current.Resources["PillButton"], Padding = new Thickness(16, 6, 16, 6) };
        copyBtn.Click += (_, _) => { try { Clipboard.SetText(url); copyBtn.Content = "✓ Kopyalandı"; } catch { } };
        sp.Children.Add(copyBtn);
        Content = sp;
    }
}

/// <summary>
/// Interactive Snip &amp; Annotate Studio: draw highlights, red pen, censor bars, undo, copy to clipboard, or save PNG.
/// </summary>
public class SnipAnnotateWindow : Window
{
    private readonly Grid _canvasHost;
    private readonly InkCanvas _ink;

    public SnipAnnotateWindow(ImageSource screenshot)
    {
        Title = "Aether — Ekran Görüntüsü & Çizim Stüdyosu";
        Width = 980; Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(12) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };

        _ink = new InkCanvas
        {
            Background = Brushes.Transparent,
            DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Red, Width = 3.5, Height = 3.5, FitToCurve = true }
        };

        Button MkTool(string text, Action act)
        {
            var b = new Button { Content = text, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => act();
            return b;
        }

        bar.Children.Add(MkTool("Kırmızı Kalem", () => _ink.DefaultDrawingAttributes = new DrawingAttributes { Color = (Color)ColorConverter.ConvertFromString("#EF4444"), Width = 3.5, Height = 3.5, FitToCurve = true }));
        bar.Children.Add(MkTool("Sarı Vurgulayıcı", () => _ink.DefaultDrawingAttributes = new DrawingAttributes { Color = (Color)ColorConverter.ConvertFromString("#FACC15"), Width = 16, Height = 16, IsHighlighter = true }));
        bar.Children.Add(MkTool("Siyah Sansür", () => _ink.DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Black, Width = 22, Height = 22, StylusTip = StylusTip.Rectangle }));
        bar.Children.Add(MkTool("Geri Al", () => { if (_ink.Strokes.Count > 0) _ink.Strokes.RemoveAt(_ink.Strokes.Count - 1); }));
        bar.Children.Add(MkTool("Temizle", () => _ink.Strokes.Clear()));
        bar.Children.Add(MkTool("Panoya Kopyala", () =>
        {
            var bmp = RenderAnnotatedBitmap();
            Clipboard.SetImage(bmp);
            MessageBox.Show("Çizimli ekran görüntüsü panoya kopyalandı!", "Snip & Annotate");
        }));
        bar.Children.Add(MkTool("PNG Kaydet", () =>
        {
            var dlg = new SaveFileDialog { Filter = "PNG Görsel|*.png", FileName = $"aether-snip-{DateTime.Now:yyyyMMdd-HHmmss}.png" };
            if (dlg.ShowDialog() == true)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(RenderAnnotatedBitmap()));
                using var fs = File.Create(dlg.FileName);
                enc.Save(fs);
            }
        }));

        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        _canvasHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _canvasHost.Children.Add(new Image { Source = screenshot, Stretch = Stretch.Uniform });
        _canvasHost.Children.Add(_ink);

        root.Children.Add(new ScrollViewer
        {
            Content = _canvasHost,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        Content = root;
    }

    private RenderTargetBitmap RenderAnnotatedBitmap()
    {
        int w = Math.Max(1, (int)_canvasHost.ActualWidth);
        int h = Math.Max(1, (int)_canvasHost.ActualHeight);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_canvasHost);
        return rtb;
    }
}
