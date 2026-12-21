using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Cloud-free Local-Network QR / LAN Tab Sharing Window.
/// Displays a scannable QR code pointing to the local Wi-Fi HTTP bridge so phones/tablets
/// can open PC tabs or push links back to Aether PC without any cloud account.
/// </summary>
public class LanShareWindow : Window
{
    private readonly LanShareService _svc = new();

    public LanShareWindow(Func<List<LanSharedTab>> tabsProvider, Action<string> openUrlOnPc)
    {
        Title = "📡 Bulutsuz Yerel Ağ (QR / LAN) Sekme Paylaşımı";
        Width = 460;
        Height = 590;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;

        var shareUrl = _svc.Start(tabsProvider);

        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock
        {
            Text = "📡 Yerel Ağ (QR / LAN) Paylaşımı",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4)
        });
        sp.Children.Add(new TextBlock
        {
            Text = "Aynı Wi-Fi ağındaki telefonundan QR kodu okut: PC sekmelerini tek dokunuşla aç veya telefondan PC'ye link gönder. Bulut yok, hesap yok!",
            FontSize = 11.5,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        });

        var qrBorder = new Border
        {
            Width = 228,
            Height = 228,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14)
        };
        var qrImg = new Image
        {
            Width = 208,
            Height = 208,
            Stretch = Stretch.Uniform,
            Source = LocalQrGenerator.RenderQrBitmap(shareUrl, 220)
        };
        RenderOptions.SetBitmapScalingMode(qrImg, BitmapScalingMode.NearestNeighbor);
        qrBorder.Child = qrImg;
        sp.Children.Add(qrBorder);

        var urlBox = new TextBox
        {
            Text = shareUrl,
            IsReadOnly = true,
            TextAlignment = TextAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Padding = new Thickness(8, 6, 8, 6),
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A78BFA")),
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            Margin = new Thickness(0, 0, 0, 10)
        };
        sp.Children.Add(urlBox);

        var copyBtn = new Button
        {
            Content = "📋 Yerel Ağ Adresini Kopyala",
            Height = 34,
            Style = (Style)Application.Current.Resources["PillButton"],
            Margin = new Thickness(0, 0, 0, 12)
        };
        copyBtn.Click += (_, _) => { Clipboard.SetText(shareUrl); copyBtn.Content = "✅ Kopyalandı!"; };
        sp.Children.Add(copyBtn);

        sp.Children.Add(new TextBlock
        {
            Text = "📥 Cihazlardan Gelen Linkler (Canlı)",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")),
            Margin = new Thickness(0, 0, 0, 5)
        });

        var logList = new ListBox
        {
            Height = 96,
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399")),
            FontSize = 11.5
        };
        logList.Items.Add("🟢 LAN köprüsü dinleniyor... (Pencere kapanınca durur)");
        sp.Children.Add(logList);

        _svc.LinkReceivedFromDevice += (url, remoteIp) =>
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                logList.Items.Insert(0, $"🚀 [{remoteIp}] {url}");
                openUrlOnPc(url);
            });
        };

        Closing += (_, _) => _svc.Dispose();
        Content = sp;
    }
}
