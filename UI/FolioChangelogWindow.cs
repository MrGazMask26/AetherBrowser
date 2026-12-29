using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Editorial Espresso Release Notes, Patch Log &amp; Live GitHub Auto-Update Center for Aether Folio.
/// </summary>
public sealed class FolioChangelogWindow : Window
{
    private readonly TextBlock _statusText;
    private readonly Button _checkBtn;
    private readonly Button _applyBtn;
    private readonly Func<Task<(bool Available, string Message, bool ReadyToApply)>> _onCheck;
    private readonly Action _onApply;

    public FolioChangelogWindow(
        Window owner,
        bool hasStaged,
        string? stagedTag,
        Func<Task<(bool Available, string Message, bool ReadyToApply)>> onCheck,
        Action onApply)
    {
        Owner = owner;
        _onCheck = onCheck;
        _onApply = onApply;

        var curVer = GitHubUpdateService.GetInstalledAppVersion();
        Title = $"Aether Folio v{curVer} — Sürüm & Yama Notları";
        Width = 650;
        Height = 590;
        MinWidth = 520;
        MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = MakeBrush("#171514");
        Foreground = MakeBrush("#EFE9E0");
        PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { Close(); ke.Handled = true; }
        };

        var root = new DockPanel { Margin = new Thickness(18) };

        // Top Update Status Card
        var topCard = new Border
        {
            Background = MakeBrush("#211D1B"),
            BorderBrush = MakeBrush("#88C86D44"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 14)
        };
        DockPanel.SetDock(topCard, Dock.Top);

        var topDock = new DockPanel();
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(btns, Dock.Right);

        _checkBtn = MakeBtn("🔄 Güncelleme Kontrol Et", "#2B2522", "#4A403A", "#EFE9E0");
        _checkBtn.Margin = new Thickness(0, 0, 6, 0);
        _checkBtn.Click += async (_, _) => await RunCheckAsync();

        _applyBtn = MakeBtn(hasStaged ? $"⬆ Şimdi Güncelle ({stagedTag})" : "⬆ Şimdi Güncelle", "#1D332B", "#34D399", "#D1FAE5");
        _applyBtn.Visibility = hasStaged ? Visibility.Visible : Visibility.Collapsed;
        _applyBtn.Click += (_, _) => { Close(); _onApply(); };

        btns.Children.Add(_checkBtn);
        btns.Children.Add(_applyBtn);
        topDock.Children.Add(btns);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = $"Aether Folio  v{curVer}",
            FontFamily = new FontFamily("Georgia, Cambria, Segoe UI"),
            FontSize = 18,
            Foreground = MakeBrush("#F4EFE8")
        });
        _statusText = new TextBlock
        {
            Text = hasStaged
                ? $"✓ Yeni sürüm ({stagedTag}) arka planda hazırlandı — tek tıkla güncelleyebilirsin."
                : "GitHub Releases ile Setup'sız otomatik güncelleme aktif (Aether Browser ile senkron).",
            FontSize = 11.5,
            Foreground = MakeBrush(hasStaged ? "#6EE7B7" : "#A69D93"),
            Margin = new Thickness(0, 3, 10, 0),
            TextWrapping = TextWrapping.Wrap
        };
        info.Children.Add(_statusText);
        topDock.Children.Add(info);
        topCard.Child = topDock;
        root.Children.Add(topCard);

        // Footer
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var logBtn = MakeBtn("📋 Tanı Günlüğü (folio.log)", "#231F1D", "#3D3631", "#D6CFC6");
        logBtn.Click += (_, _) => FolioLogger.OpenLogFile();
        DockPanel.SetDock(logBtn, Dock.Left);
        footer.Children.Add(logBtn);

        var closeBtn = MakeBtn("Kapat", "#2B2522", "#4A403A", "#EFE9E0");
        closeBtn.Padding = new Thickness(18, 5, 18, 5);
        closeBtn.HorizontalAlignment = HorizontalAlignment.Right;
        closeBtn.Click += (_, _) => Close();
        footer.Children.Add(closeBtn);
        root.Children.Add(footer);

        // Scrollable Editorial Patch Log
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var list = new StackPanel();
        foreach (var rel in FolioChangelog.Entries)
        {
            bool isCur = string.Equals(rel.Version, curVer, StringComparison.OrdinalIgnoreCase);
            var card = new Border
            {
                Background = MakeBrush("#1E1B19"),
                BorderBrush = MakeBrush(isCur ? "#C86D44" : "#2E2A27"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var cs = new StackPanel();

            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var dateTb = new TextBlock
            {
                Text = rel.Date,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Foreground = MakeBrush("#8E857B"),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dateTb, Dock.Right);
            hdr.Children.Add(dateTb);

            var vr = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            vr.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = MakeBrush(isCur ? "#3A241A" : "#2A2623"),
                BorderBrush = MakeBrush(isCur ? "#C86D44" : "#3E3834"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = isCur ? $"v{rel.Version} • Kurulu" : $"v{rel.Version}",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = MakeBrush(isCur ? "#F4DDD0" : "#C8C0B6")
                }
            });
            vr.Children.Add(new TextBlock
            {
                Text = rel.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush("#EFE9E0"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            hdr.Children.Add(vr);
            cs.Children.Add(hdr);

            foreach (var item in rel.Items)
            {
                var (bgHex, fgHex) = item.Tag switch
                {
                    "YENİ" => ("#362319", "#E89B75"),
                    "TASARIM" => ("#1E2E35", "#7DD3FC"),
                    "TEMİZ" => ("#1C3028", "#6EE7B7"),
                    _ => ("#2B2724", "#D6CFC6")
                };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Background = MakeBrush(bgHex),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(0, 1, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    MinWidth = 60,
                    Child = new TextBlock
                    {
                        Text = item.Tag,
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = MakeBrush(fgHex)
                    }
                };
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(new TextBlock
                {
                    Text = item.Text,
                    FontSize = 12,
                    Foreground = MakeBrush("#D6CFC6"),
                    TextWrapping = TextWrapping.Wrap
                });
                cs.Children.Add(row);
            }

            card.Child = cs;
            list.Children.Add(card);
        }
        scroll.Content = list;
        root.Children.Add(scroll);
        Content = root;
    }

    private async Task RunCheckAsync()
    {
        _checkBtn.IsEnabled = false;
        _statusText.Text = "🔄 GitHub Releases kontrol ediliyor...";
        _statusText.Foreground = MakeBrush("#E89B75");
        try
        {
            var (avail, msg, ready) = await _onCheck();
            _statusText.Text = msg;
            _statusText.Foreground = MakeBrush(ready ? "#6EE7B7" : (avail ? "#FDBA74" : "#A69D93"));
            if (ready) _applyBtn.Visibility = Visibility.Visible;
        }
        finally
        {
            _checkBtn.IsEnabled = true;
        }
    }

    private static Button MakeBtn(string text, string bg, string bd, string fg)
    {
        var btn = new Button
        {
            Content = text,
            Background = MakeBrush(bg),
            BorderBrush = MakeBrush(bd),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush(fg),
            Padding = new Thickness(12, 5, 12, 5),
            FontSize = 11.5,
            Cursor = Cursors.Hand
        };
        const string tplXaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5" Padding="{TemplateBinding Padding}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="bd" Property="Opacity" Value="0.86"/>
                    </Trigger>
                    <Trigger Property="IsPressed" Value="True">
                        <Setter TargetName="bd" Property="Opacity" Value="0.72"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                        <Setter TargetName="bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        try { btn.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(tplXaml); } catch { }
        return btn;
    }

    private static SolidColorBrush MakeBrush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
