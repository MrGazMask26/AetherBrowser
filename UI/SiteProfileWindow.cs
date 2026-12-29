using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;
using AetherV2.Engine;

namespace AetherV2.UI;

/// <summary>
/// Per-Site Persistent Profile Manager opened by clicking the Omnibox Lock icon:
/// Controls per-domain Zoom, Volume (%0-%300), Auto Dark Mode, Camera, Mic, and Notifications.
/// </summary>
public class SiteProfileWindow : Window
{
    private readonly string _host;
    private readonly BrowserTab _tab;
    private readonly Action _onApplied;
    private readonly SiteProfileRule _rule;

    public SiteProfileWindow(string host, bool isHttps, BrowserTab tab, Action onApplied)
    {
        _host = host;
        _tab = tab;
        _onApplied = onApplied;

        if (App.Settings.Data.SiteProfiles.TryGetValue(host, out var existing))
        {
            _rule = new SiteProfileRule
            {
                ZoomPercent = existing.ZoomPercent,
                VolumePercent = existing.VolumePercent,
                DarkModeOverride = existing.DarkModeOverride,
                Camera = existing.Camera,
                Microphone = existing.Microphone,
                Notifications = existing.Notifications
            };
        }
        else
        {
            _rule = new SiteProfileRule();
        }

        Title = $"Site Profili — {host}";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(11, 15, 25));
        Foreground = Brushes.White;

        var stack = new StackPanel { Margin = new Thickness(18) };

        stack.Children.Add(new TextBlock
        {
            Text = (isHttps ? "◈ " : "△ ") + host,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        stack.Children.Add(new TextBlock
        {
            Text = isHttps ? "Güvenli HTTPS bağlantısı • Bu siteye özel kalıcı profil" : "HTTP bağlantısı • Bu siteye özel kalıcı profil",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(isHttps ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36)),
            Margin = new Thickness(0, 2, 0, 14)
        });

        // 1. Zoom
        int curZoom = _rule.ZoomPercent ?? (int)Math.Round(tab.ZoomFactor * 100);
        var zoomLbl = new TextBlock { Text = _rule.ZoomPercent.HasValue ? $"%{curZoom} (Özel)" : "Varsayılan", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
        var zoomSlider = new Slider { Minimum = 50, Maximum = 200, Value = Math.Clamp(curZoom, 50, 200), TickFrequency = 10, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 10) };
        zoomSlider.ValueChanged += (_, _) =>
        {
            int v = (int)zoomSlider.Value;
            _rule.ZoomPercent = v;
            zoomLbl.Text = $"%{v} (Özel)";
            _tab.SetZoom(v / 100.0);
        };
        stack.Children.Add(MakeRowHeader("◎ Site Zoom Oranı", zoomLbl));
        stack.Children.Add(zoomSlider);

        // 2. Volume (%0 - %300)
        int curVol = _rule.VolumePercent ?? tab.VolumePercent;
        var volLbl = new TextBlock { Text = _rule.VolumePercent.HasValue ? $"%{curVol} (Özel)" : "Varsayılan", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold };
        var volSlider = new Slider { Minimum = 0, Maximum = 300, Value = Math.Clamp(curVol, 0, 300), TickFrequency = 10, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 10) };
        volSlider.ValueChanged += (_, _) =>
        {
            int v = (int)volSlider.Value;
            _rule.VolumePercent = v;
            volLbl.Text = $"%{v} (Özel)";
            _tab.SetVolume(v, v == 0);
        };
        stack.Children.Add(MakeRowHeader("◉ Site Ses Seviyesi", volLbl));
        stack.Children.Add(volSlider);

        // 3. Dark Mode Override
        var darkCombo = MakeCombo(["Varsayılan (Genel Ayar)", "Zorla Açık (Karanlık)", "Zorla Kapalı (Orijinal)"],
            _rule.DarkModeOverride switch { "on" => 1, "off" => 2, _ => 0 });
        darkCombo.SelectionChanged += (_, _) =>
        {
            _rule.DarkModeOverride = darkCombo.SelectedIndex switch { 1 => "on", 2 => "off", _ => "default" };
            bool forceDark = _rule.DarkModeOverride == "on" ||
                (_rule.DarkModeOverride == "default" && (App.Settings.Data.ForceDarkModeGlobal || App.Settings.Data.ForceDarkDomains.Any(d => _host.EndsWith(d, StringComparison.OrdinalIgnoreCase))));
            _tab.SetForceDarkMode(forceDark);
        };
        stack.Children.Add(MakeLabelRow("☾ Karanlık Mod", darkCombo));

        // 4. Permissions
        var camCombo = MakeCombo(["Sor (Varsayılan)", "İzin Ver", "Engelle"], PermToIdx(_rule.Camera));
        camCombo.SelectionChanged += (_, _) => _rule.Camera = IdxToPerm(camCombo.SelectedIndex);
        stack.Children.Add(MakeLabelRow("◇ Kamera İzni", camCombo));

        var micCombo = MakeCombo(["Sor (Varsayılan)", "İzin Ver", "Engelle"], PermToIdx(_rule.Microphone));
        micCombo.SelectionChanged += (_, _) => _rule.Microphone = IdxToPerm(micCombo.SelectedIndex);
        stack.Children.Add(MakeLabelRow("◇ Mikrofon İzni", micCombo));

        var notifCombo = MakeCombo(["Sor (Varsayılan)", "İzin Ver", "Engelle"], PermToIdx(_rule.Notifications));
        notifCombo.SelectionChanged += (_, _) => _rule.Notifications = IdxToPerm(notifCombo.SelectedIndex);
        stack.Children.Add(MakeLabelRow("◇ Bildirim İzni", notifCombo));

        // 5. Per-Site Cookies & Storage Inspector (Standard Browser Site Data Control)
        var cookieInfoLbl = new TextBlock
        {
            Text = "🍪 Çerezler kontrol ediliyor...",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var clearSiteBtn = new Button
        {
            Content = "Temizle",
            Padding = new Thickness(10, 4, 10, 4),
            Background = new SolidColorBrush(Color.FromRgb(51, 29, 36)),
            Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(127, 29, 29)),
            BorderThickness = new Thickness(1),
            FontSize = 11.5,
            Cursor = Cursors.Hand
        };
        clearSiteBtn.Click += async (_, _) =>
        {
            clearSiteBtn.IsEnabled = false;
            try
            {
                int removed = await _tab.ClearSiteDataForUrlAsync(_tab.CurrentUrl);
                cookieInfoLbl.Text = $"✓ {removed} çerez ve site deposu temizlendi";
                cookieInfoLbl.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }
            catch (Exception ex)
            {
                cookieInfoLbl.Text = $"⚠ Temizlenemedi: {ex.Message}";
                cookieInfoLbl.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            }
            finally
            {
                clearSiteBtn.IsEnabled = true;
            }
        };
        var cookieCard = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 6, 0, 2)
        };
        var cookieRow = new DockPanel();
        DockPanel.SetDock(clearSiteBtn, Dock.Right);
        cookieRow.Children.Add(clearSiteBtn);
        cookieRow.Children.Add(cookieInfoLbl);
        cookieCard.Child = cookieRow;
        stack.Children.Add(cookieCard);

        Loaded += async (_, _) =>
        {
            int count = await _tab.GetCookieCountForUrlAsync(_tab.CurrentUrl);
            cookieInfoLbl.Text = $"🍪 Bu sitede {count} aktif çerez bulunuyor";
        };

        // Buttons
        var btnRow = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var resetBtn = new Button
        {
            Content = "↺ Profili Sıfırla",
            Padding = new Thickness(12, 6, 12, 6),
            Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        resetBtn.Click += (_, _) =>
        {
            App.Settings.Data.SiteProfiles.Remove(_host);
            App.Settings.Save();
            _tab.SetZoom(Math.Clamp(App.Settings.Data.DefaultPageZoom, 80, 150) / 100.0);
            _tab.SetVolume(100, false);
            _tab.SetForceDarkMode(App.Settings.Data.ForceDarkModeGlobal);
            _onApplied();
            Close();
        };
        DockPanel.SetDock(resetBtn, Dock.Left);
        btnRow.Children.Add(resetBtn);

        var saveBtn = new Button
        {
            Content = "✓ Kaydet & Uygula",
            Padding = new Thickness(16, 6, 16, 6),
            Background = new SolidColorBrush(Color.FromRgb(16, 185, 129)),
            Foreground = new SolidColorBrush(Color.FromRgb(5, 46, 22)),
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        saveBtn.Click += (_, _) =>
        {
            if (_rule.IsDefault())
                App.Settings.Data.SiteProfiles.Remove(_host);
            else
                App.Settings.Data.SiteProfiles[_host] = _rule;
            App.Settings.Save();
            _onApplied();
            Close();
        };
        DockPanel.SetDock(saveBtn, Dock.Right);
        btnRow.Children.Add(saveBtn);

        stack.Children.Add(btnRow);
        Content = stack;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static int PermToIdx(string p) => p switch { "allow" => 1, "deny" => 2, _ => 0 };
    private static string IdxToPerm(int i) => i switch { 1 => "allow", 2 => "deny", _ => "ask" };

    private static DockPanel MakeRowHeader(string label, UIElement right)
    {
        var dp = new DockPanel();
        dp.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), FontSize = 12 });
        DockPanel.SetDock(right, Dock.Right);
        dp.Children.Add(right);
        return dp;
    }

    private static DockPanel MakeLabelRow(string label, ComboBox combo)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        dp.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(combo, Dock.Right);
        dp.Children.Add(combo);
        return dp;
    }

    private static ComboBox MakeCombo(string[] items, int selectedIdx)
    {
        var cb = new ComboBox { Width = 195, SelectedIndex = selectedIdx };
        foreach (var it in items) cb.Items.Add(it);
        cb.SelectedIndex = selectedIdx;
        return cb;
    }
}
