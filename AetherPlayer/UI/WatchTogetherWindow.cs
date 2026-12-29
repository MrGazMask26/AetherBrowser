using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// WatchTogether (PC ↔ Mobile / LAN Room Sync + Wi-Fi Media Streaming) control window.
/// </summary>
public sealed class WatchTogetherWindow : Window
{
    private readonly WatchTogetherService _service;
    private readonly Action? _onForceSync;
    private readonly TextBox _addrBox;
    private readonly TextBlock _statusText;
    private readonly Action<string> _statusHandler;

    public WatchTogetherWindow(Window owner, WatchTogetherService service, Action? onForceSync = null)
    {
        Owner = owner;
        _service = service;
        _onForceSync = onForceSync;

        Title = "◎ Birlikte İzle (WatchTogether) — Aether Pulse";
        Width = 480;
        Height = 335;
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
            Text = "◎ Birlikte İzle (PC ↔ Poco X8 / LAN Senkron)",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new TextBlock
        {
            Text = "Oda kurduğunda PC'de çalan yerel video/müzik Wi-Fi üzerinden telefona otomatik aktarılır; Oynat, Duraklat, Sar ve Hız anlık senkronize olur.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var hostBtn = new Button
        {
            Content = "▸ Oda Kur (Host — Port 47820 + Wi-Fi Medya Yayını)",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(72, 139, 92, 246)),
            Padding = new Thickness(14, 9, 14, 9),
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
                    ? $"✓ Oda aktif ({addr}) — panoya kopyalandı!"
                    : $"✓ Oda aktif ({addr})";
                _statusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                _onForceSync?.Invoke();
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
            Text = _service.IsActive ? _service.StatusText.Replace("Oda Aktif: ", "").Replace("Odaya Bağlı: ", "").Split(' ')[0] : "192.168.1.10:47820",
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
            Content = "↗ Odaya Katıl",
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

        _statusText = new TextBlock
        {
            Text = "Durum: " + _service.StatusText,
            FontSize = 12,
            Foreground = _service.IsActive
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };
        root.Children.Add(_statusText);

        var bottomRow = new DockPanel();
        var closeBtn = new Button
        {
            Content = "✕ Kapat",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(6, 0, 0, 0)
        };
        closeBtn.Click += (_, _) => Close();
        DockPanel.SetDock(closeBtn, Dock.Right);
        bottomRow.Children.Add(closeBtn);

        var stopBtn = new Button
        {
            Content = "■ Bağlantıyı Kes",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(6, 0, 0, 0)
        };
        stopBtn.Click += (_, _) =>
        {
            _service.Stop();
            _statusText.Text = "Durum: Bağlı değil";
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        };
        DockPanel.SetDock(stopBtn, Dock.Right);
        bottomRow.Children.Add(stopBtn);

        var syncNowBtn = new Button
        {
            Content = "↻ Şimdi Senkronla",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(12, 7, 12, 7)
        };
        syncNowBtn.Click += (_, _) =>
        {
            if (!_service.IsActive)
            {
                _statusText.Text = "Önce bir oda kurun veya odaya katılın.";
                return;
            }
            _onForceSync?.Invoke();
            _statusText.Text = "✓ Senkron paketi tüm izleyicilere gönderildi.";
        };
        bottomRow.Children.Add(syncNowBtn);
        root.Children.Add(bottomRow);

        _statusHandler = st => Dispatcher.BeginInvoke(() =>
        {
            _statusText.Text = "Durum: " + st;
            _statusText.Foreground = _service.IsActive
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(148, 163, 184));
        });
        _service.OnStatusChanged += _statusHandler;
        Closed += (_, _) => _service.OnStatusChanged -= _statusHandler;

        Content = root;
    }
}
