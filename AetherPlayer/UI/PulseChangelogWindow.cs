using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// Obsidian Glass Release Notes, Patch Log &amp; Live GitHub Update Center for Aether Pulse.
/// </summary>
public sealed class PulseChangelogWindow : Window
{
    private readonly TextBlock _updateStatusText;
    private readonly Button _checkBtn;
    private readonly Button _applyBtn;
    private readonly Func<Task<(bool Available, string Message, bool ReadyToApply)>> _onCheckUpdate;
    private readonly Action _onApplyUpdate;

    public PulseChangelogWindow(
        Window owner,
        bool hasStagedUpdate,
        string? stagedVersion,
        Func<Task<(bool Available, string Message, bool ReadyToApply)>> onCheckUpdate,
        Action onApplyUpdate)
    {
        Owner = owner;
        _onCheckUpdate = onCheckUpdate;
        _onApplyUpdate = onApplyUpdate;

        var curVer = PlayerUpdateService.GetInstalledVersion();
        Title = $"Aether Pulse v{curVer} — Sürüm & Yama Notları";
        Width = 650;
        Height = 600;
        MinWidth = 520;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { Close(); ke.Handled = true; }
        };

        var root = new DockPanel { Margin = new Thickness(18) };

        // Header + Live Update Card
        var topCard = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(220, 20, 20, 32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(80, 192, 132, 252)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 14)
        };
        DockPanel.SetDock(topCard, Dock.Top);

        var topDock = new DockPanel();
        var btnStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(btnStack, Dock.Right);

        _checkBtn = new Button
        {
            Content = "🔄 Güncelleme Kontrol Et",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 6, 0)
        };
        _checkBtn.Click += async (_, _) => await RunCheckAsync();

        _applyBtn = new Button
        {
            Content = hasStagedUpdate ? $"⬆ Şimdi Güncelle ({stagedVersion})" : "⬆ Şimdi Güncelle",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Background = new SolidColorBrush(Color.FromArgb(72, 16, 185, 129)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(160, 52, 211, 153)),
            Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208)),
            Padding = new Thickness(12, 6, 12, 6),
            Visibility = hasStagedUpdate ? Visibility.Visible : Visibility.Collapsed
        };
        _applyBtn.Click += (_, _) => { Close(); _onApplyUpdate(); };

        btnStack.Children.Add(_checkBtn);
        btnStack.Children.Add(_applyBtn);
        topDock.Children.Add(btnStack);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        infoStack.Children.Add(new TextBlock
        {
            Text = $"Aether Pulse  v{curVer}",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252))
        });
        _updateStatusText = new TextBlock
        {
            Text = hasStagedUpdate
                ? $"✓ Yeni sürüm ({stagedVersion}) arka planda indirildi — tek tıkla güncelleyebilirsin."
                : "GitHub Releases (player-latest) ile Setup'sız otomatik güncelleme aktif.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(hasStagedUpdate ? Color.FromRgb(110, 231, 183) : Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 3, 10, 0),
            TextWrapping = TextWrapping.Wrap
        };
        infoStack.Children.Add(_updateStatusText);
        topDock.Children.Add(infoStack);
        topCard.Child = topDock;
        root.Children.Add(topCard);

        // Footer bar (Diagnostic log shortcut + Close)
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var logBtn = new Button
        {
            Content = "📋 Tanı Günlüğünü Aç (pulse.log)",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(11, 5, 11, 5)
        };
        logBtn.Click += (_, _) => PulseLogger.OpenLogFile();
        DockPanel.SetDock(logBtn, Dock.Left);
        footer.Children.Add(logBtn);

        var closeBtn = new Button
        {
            Content = "Kapat",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(18, 5, 18, 5),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        closeBtn.Click += (_, _) => Close();
        footer.Children.Add(closeBtn);
        root.Children.Add(footer);

        // Scrollable Patch Log Archive
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var list = new StackPanel();
        for (int i = 0; i < PulseChangelog.Entries.Count; i++)
        {
            var rel = PulseChangelog.Entries[i];
            bool isCurrent = string.Equals(rel.Version, curVer, StringComparison.OrdinalIgnoreCase);

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(180, 18, 18, 28)),
                BorderBrush = new SolidColorBrush(isCurrent ? Color.FromArgb(120, 139, 92, 246) : Color.FromArgb(42, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var cardStack = new StackPanel();

            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var dateTb = new TextBlock
            {
                Text = rel.Date,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dateTb, Dock.Right);
            hdr.Children.Add(dateTb);

            var verRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            verRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(isCurrent ? Color.FromArgb(70, 139, 92, 246) : Color.FromArgb(32, 255, 255, 255)),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = isCurrent ? $"v{rel.Version} • Kurulu" : $"v{rel.Version}",
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(isCurrent ? Color.FromRgb(233, 213, 255) : Color.FromRgb(203, 213, 225))
                }
            });
            verRow.Children.Add(new TextBlock
            {
                Text = rel.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            hdr.Children.Add(verRow);
            cardStack.Children.Add(hdr);

            foreach (var item in rel.Items)
            {
                var (bgHex, fgHex) = item.Tag switch
                {
                    "YENİ" => ("#2B8B5CF6", "#D8B4FE"),
                    "HIZ" => ("#2B10B981", "#6EE7B7"),
                    "DÜZELTME" => ("#2BF97316", "#FDBA74"),
                    "TASARIM" => ("#2B38BDF8", "#7DD3FC"),
                    _ => ("#26FFFFFF", "#CBD5E1")
                };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex)),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(0, 1, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    MinWidth = 62,
                    Child = new TextBlock
                    {
                        Text = item.Tag,
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex))
                    }
                };
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(new TextBlock
                {
                    Text = item.Text,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    TextWrapping = TextWrapping.Wrap
                });
                cardStack.Children.Add(row);
            }

            card.Child = cardStack;
            list.Children.Add(card);
        }
        scroll.Content = list;
        root.Children.Add(scroll);
        Content = root;
    }

    private async Task RunCheckAsync()
    {
        _checkBtn.IsEnabled = false;
        _updateStatusText.Text = "🔄 GitHub (player-latest) kontrol ediliyor...";
        _updateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        try
        {
            var (avail, msg, ready) = await _onCheckUpdate();
            _updateStatusText.Text = msg;
            _updateStatusText.Foreground = new SolidColorBrush(ready
                ? Color.FromRgb(110, 231, 183)
                : (avail ? Color.FromRgb(253, 186, 116) : Color.FromRgb(148, 163, 184)));
            if (ready) _applyBtn.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _updateStatusText.Text = $"⚠ Güncelleme kontrol hatası: {ex.Message}";
            _updateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
        }
        finally
        {
            _checkBtn.IsEnabled = true;
        }
    }
}
