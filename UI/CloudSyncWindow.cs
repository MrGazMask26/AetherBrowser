using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// E2EE Cross-Device Cloud Sync dialog (AES-256-GCM + Private GitHub Gist).
/// </summary>
public class CloudSyncWindow : Window
{
    public CloudSyncWindow(Action onPulled)
    {
        Title = "Aether Bulut Senkronizasyonu (E2EE)";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(13, 18, 30));
        Foreground = Brushes.White;

        var d = App.Settings.Data;
        var sp = new StackPanel { Margin = new Thickness(20) };

        sp.Children.Add(new TextBlock
        {
            Text = "☁ Şifreli Bulut Senkronizasyonu (E2EE)",
            FontSize = 16.5,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        sp.Children.Add(new TextBlock
        {
            Text = "Yer imleri, okuma listesi, temalar, widget'lar ve çalışma alanları AES-256-GCM ile şifrelenip kendi gizli GitHub Gist'inizde saklanır.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 14)
        });

        sp.Children.Add(MakeLabel("GitHub Personal Access Token (sadece 'gist' izni yeterli)"));
        var tokenBox = new PasswordBox
        {
            Password = CloudSyncService.UnprotectToken(d.CloudSyncTokenProtected),
            Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(Color.FromRgb(25, 34, 52)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            Margin = new Thickness(0, 0, 0, 10)
        };
        sp.Children.Add(tokenBox);

        sp.Children.Add(MakeLabel("Private Gist ID (ilk gönderimde otomatik oluşturulur)"));
        var gistBox = new TextBox
        {
            Text = d.CloudSyncGistId ?? "",
            Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(Color.FromRgb(25, 34, 52)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            Margin = new Thickness(0, 0, 0, 10)
        };
        sp.Children.Add(gistBox);

        sp.Children.Add(MakeLabel("E2EE Şifreleme Parolası (tüm cihazlarda aynı parolayı kullanın)"));
        var passBox = new PasswordBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(Color.FromRgb(25, 34, 52)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            Margin = new Thickness(0, 0, 0, 12)
        };
        sp.Children.Add(passBox);

        var lastSyncText = string.IsNullOrWhiteSpace(d.CloudSyncLastUtc)
            ? "Henüz senkronize edilmedi"
            : (DateTime.TryParse(d.CloudSyncLastUtc, out var dt) ? $"Son eşitleme: {dt.ToLocalTime():dd.MM.yyyy HH:mm}" : d.CloudSyncLastUtc);
        var statusLbl = new TextBlock
        {
            Text = lastSyncText,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14)
        };
        sp.Children.Add(statusLbl);

        var btnRow = new DockPanel();
        var pullBtn = new Button
        {
            Content = "↓ Buluttan İndir (Pull)",
            Padding = new Thickness(14, 7, 14, 7),
            Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        var pushBtn = new Button
        {
            Content = "↑ Buluta Gönder (Push)",
            Padding = new Thickness(16, 7, 16, 7),
            Background = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            Foreground = new SolidColorBrush(Color.FromRgb(10, 16, 28)),
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };

        void SaveCredentials(string? newGistId)
        {
            d.CloudSyncTokenProtected = CloudSyncService.ProtectToken(tokenBox.Password);
            if (!string.IsNullOrWhiteSpace(newGistId)) d.CloudSyncGistId = newGistId.Trim();
            else d.CloudSyncGistId = gistBox.Text.Trim();
            App.Settings.Save();
        }

        pushBtn.Click += async (_, _) =>
        {
            pushBtn.IsEnabled = pullBtn.IsEnabled = false;
            statusLbl.Text = "⏳ Şifrelenip buluta gönderiliyor...";
            statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            try
            {
                var res = await CloudSyncService.PushAsync(tokenBox.Password, gistBox.Text, passBox.Password);
                if (res.Ok)
                {
                    if (!string.IsNullOrWhiteSpace(res.GistId)) gistBox.Text = res.GistId;
                    d.CloudSyncLastUtc = DateTime.UtcNow.ToString("O");
                    SaveCredentials(res.GistId);
                    statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                }
                else
                {
                    statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                }
                statusLbl.Text = res.Message;
            }
            catch (Exception ex)
            {
                statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                statusLbl.Text = $"Hata: {ex.Message}";
            }
            finally
            {
                pushBtn.IsEnabled = pullBtn.IsEnabled = true;
            }
        };

        pullBtn.Click += async (_, _) =>
        {
            pushBtn.IsEnabled = pullBtn.IsEnabled = false;
            statusLbl.Text = "⏳ Buluttan indiriliyor ve çözülüyor...";
            statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            try
            {
                var res = await CloudSyncService.PullAsync(tokenBox.Password, gistBox.Text, passBox.Password);
                if (res.Ok)
                {
                    SaveCredentials(res.GistId);
                    statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    onPulled();
                }
                else
                {
                    statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                }
                statusLbl.Text = res.Message;
            }
            catch (Exception ex)
            {
                statusLbl.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                statusLbl.Text = $"Hata: {ex.Message}";
            }
            finally
            {
                pushBtn.IsEnabled = pullBtn.IsEnabled = true;
            }
        };

        DockPanel.SetDock(pullBtn, Dock.Left);
        DockPanel.SetDock(pushBtn, Dock.Right);
        btnRow.Children.Add(pullBtn);
        btnRow.Children.Add(pushBtn);
        sp.Children.Add(btnRow);

        Content = sp;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static TextBlock MakeLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
        Margin = new Thickness(0, 0, 0, 4)
    };
}
