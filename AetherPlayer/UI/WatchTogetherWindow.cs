using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// WatchTogether (LAN / Direct IP Room Sync) control window.
/// </summary>
public sealed class WatchTogetherWindow : Window
{
    private readonly WatchTogetherService _service;
    private readonly TextBox _addrBox;
    private readonly TextBlock _statusText;

    public WatchTogetherWindow(Window owner, WatchTogetherService service)
    {
        Owner = owner;
        _service = service;

        Title = "👥 Birlikte İzle (WatchTogether) — Aether Pulse";
        Width = 460;
        Height = 290;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        PreviewKeyDown += (_, ke) => { if (ke.Key == System.Windows.Input.Key.Escape) { ke.Handled = true; Close(); } };
        PreviewMouseWheel += (_, me) => me.Handled = true;

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock
        {
            Text = "👥 Birlikte İzle (Oda Senkronizasyonu)",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new TextBlock
        {
            Text = "Aynı videoyu izleyen arkadaşınla Oynat, Duraklat, Sarma ve Hız ayarlarını anlık senkronize et.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var hostBtn = new Button
        {
            Content = "🎬 Oda Kur (Host — Port 47820)",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(64, 139, 92, 246)),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 0, 12)
        };
        hostBtn.Click += (_, _) =>
        {
            try
            {
                var addr = _service.StartHost(47820);
                _addrBox!.Text = addr;
                bool copied = false;
                try { Clipboard.SetText(addr); copied = true; } catch { }
                _statusText!.Text = copied
                    ? $"✓ Oda kuruldu ({addr}) — adres panoya kopyalandı!"
                    : $"✓ Oda kuruldu ({addr})";
                _statusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            catch (Exception ex)
            {
                _statusText!.Text = "Oda kurulamadı: " + ex.Message;
                _statusText.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
            }
        };
        root.Children.Add(hostBtn);

        var joinRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _addrBox = new TextBox
        {
            Text = "192.168.1.10:47820",
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(55, 192, 132, 252)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 12.5
        };
        var joinBtn = new Button
        {
            Content = "🔗 Odaya Katıl",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(14, 7, 14, 7)
        };
        joinBtn.Click += async (_, _) =>
        {
            _statusText!.Text = "Bağlanılıyor...";
            var (ok, msg) = await _service.ConnectAsync(_addrBox.Text);
            _statusText.Text = msg;
            _statusText.Foreground = ok
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(251, 146, 60));
        };
        DockPanel.SetDock(joinBtn, Dock.Right);
        joinRow.Children.Add(joinBtn);
        joinRow.Children.Add(_addrBox);
        root.Children.Add(joinRow);

        var stopRow = new DockPanel();
        _statusText = new TextBlock
        {
            Text = "Durum: " + _service.StatusText,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var stopBtn = new Button
        {
            Content = "⏹ Bağlantıyı Kes",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Margin = new Thickness(8, 0, 0, 0)
        };
        stopBtn.Click += (_, _) =>
        {
            _service.Stop();
            _statusText.Text = "Durum: Bağlı değil";
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        };
        DockPanel.SetDock(stopBtn, Dock.Right);
        stopRow.Children.Add(stopBtn);
        stopRow.Children.Add(_statusText);
        root.Children.Add(stopRow);

        Content = root;
    }
}
