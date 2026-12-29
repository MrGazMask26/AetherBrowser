using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// PotPlayer-inspired 4×4 Thumbnail Storyboard Grid:
/// Extracts 16 evenly spaced frames across the active video via ffmpeg, lets the user click
/// any frame to jump directly to that timestamp, and supports 1-click PNG Contact Sheet export.
/// </summary>
public sealed class StoryboardWindow : Window
{
    private readonly string _ffmpegPath;
    private readonly string _filePath;
    private readonly long _durationMs;
    private readonly Action<long> _onSeekMs;
    private readonly UniformGrid _grid;
    private readonly TextBlock _statusTb;
    private readonly CancellationTokenSource _cts = new();

    public StoryboardWindow(Window owner, string ffmpegPath, string filePath, string title, long durationMs, Action<long> onSeekMs)
    {
        _ffmpegPath = ffmpegPath;
        _filePath = filePath;
        _durationMs = durationMs;
        _onSeekMs = onSeekMs;

        Title = $"▤ Sahne Önizleme Izgarası — {title}";
        Owner = owner;
        Width = 860;
        Height = 610;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = Brushes.White;

        Loaded += (_, _) => { Win11Dwm.ApplyDarkRounded(this); _ = LoadStoryboardAsync(); };
        Closed += (_, _) => { try { _cts.Cancel(); _cts.Dispose(); } catch { } };
        PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { Close(); ke.Handled = true; } };

        var outer = new DockPanel { Margin = new Thickness(14) };

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _statusTb = new TextBlock
        {
            Text = "▤ 16 sahne karesi oluşturuluyor...",
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            VerticalAlignment = VerticalAlignment.Center
        };
        hdr.Children.Add(_statusTb);

        var exportBtn = new Button
        {
            Content = "↓ PNG Özet Kartı Kaydet",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(12, 5, 12, 5),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        exportBtn.Click += (_, _) => ExportContactSheetPng(title);
        DockPanel.SetDock(exportBtn, Dock.Right);
        hdr.Children.Add(exportBtn);

        DockPanel.SetDock(hdr, Dock.Top);
        outer.Children.Add(hdr);

        _grid = new UniformGrid { Columns = 4, Rows = 4 };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _grid
        };
        outer.Children.Add(scroll);
        Content = outer;
    }

    private async Task LoadStoryboardAsync()
    {
        if (string.IsNullOrEmpty(_ffmpegPath) || !File.Exists(_filePath) || _durationMs <= 1000)
        {
            _statusTb.Text = "! Sahne ızgarası için yerel video dosyası ve ffmpeg gerekir.";
            return;
        }

        const int count = 16;
        double totalSec = _durationMs / 1000.0;
        var ct = _cts.Token;

        for (int i = 0; i < count; i++)
        {
            if (ct.IsCancellationRequested) return;
            double sec = Math.Max(0.5, totalSec * (i + 0.5) / count);
            long ms = (long)(sec * 1000);
            var bmp = await ExtractFrameAsync(sec, ct);
            if (ct.IsCancellationRequested) return;
            if (bmp == null) continue;

            var card = new Border
            {
                Margin = new Thickness(4),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(20, 20, 30)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                ToolTip = $"Bu sahneye atla ({FormatTime(ms)})"
            };
            var cell = new Grid();
            cell.Children.Add(new Image { Source = bmp, Stretch = Stretch.UniformToFill });
            cell.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(190, 9, 9, 14)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock
                {
                    Text = FormatTime(ms),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                }
            });
            card.Child = cell;
            card.MouseEnter += (_, _) => card.BorderBrush = new SolidColorBrush(Color.FromRgb(192, 132, 252));
            card.MouseLeave += (_, _) => card.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            card.MouseLeftButtonUp += (_, _) =>
            {
                _onSeekMs(ms);
                Close();
            };
            _grid.Children.Add(card);
            _statusTb.Text = $"▤ Sahne ızgarası ({_grid.Children.Count} / {count}) — atlamak için kareye tıkla";
        }

        _statusTb.Text = $"✓ {_grid.Children.Count} sahne hazır — doğrudan atlamak için herhangi bir kareye tıkla";
    }

    private async Task<BitmapImage?> ExtractFrameAsync(double seconds, CancellationToken ct)
    {
        Process? proc = null;
        try
        {
            var secStr = seconds.ToString("0.0", CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = $"-nostdin -hide_banner -loglevel quiet -ss {secStr} -i \"{_filePath}\" -frames:v 1 -vf scale=320:-1 -q:v 5 -f image2pipe -vcodec mjpeg -",
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            proc = Process.Start(psi);
            if (proc == null) return null;
            using var reg = ct.Register(() => { try { if (proc != null && !proc.HasExited) proc.Kill(true); } catch { } });
            using var ms = new MemoryStream();
            await proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
            await proc.WaitForExitAsync(ct);
            if (ct.IsCancellationRequested || ms.Length < 100) return null;
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
        finally { try { proc?.Dispose(); } catch { } }
    }

    private void ExportContactSheetPng(string title)
    {
        try
        {
            if (_grid.Children.Count == 0) return;
            var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "AetherPlayer");
            Directory.CreateDirectory(pics);
            var safe = string.Concat((title ?? "Storyboard").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (safe.Length > 40) safe = safe[..40];
            var outFile = Path.Combine(pics, $"{safe}_storyboard_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            int w = Math.Max(1, (int)Math.Round(_grid.ActualWidth));
            int h = Math.Max(1, (int)Math.Round(_grid.ActualHeight));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(_grid);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(outFile);
            enc.Save(fs);
            _statusTb.Text = $"✓ Özet kartı kaydedildi: {Path.GetFileName(outFile)}";
        }
        catch (Exception ex) { _statusTb.Text = $"! Kaydedilemedi: {ex.Message}"; }
    }

    private static string FormatTime(long ms)
    {
        var ts = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");
    }
}
