using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Rich Aesthetic Customization Studio + Browser Settings & Shortcuts Guide for Aether v2.
/// </summary>
public class SettingsWindow : Window
{
    public event Action? ThemeChanged;

    public SettingsWindow()
    {
        Title = "Aether v2 — Estetik Özelleştirme & Ayarlar";
        Width = 760;
        Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel { Margin = new Thickness(22) };

        stack.Children.Add(new TextBlock
        {
            Text = "🎨 Estetik Özelleştirme & Ayarlar",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 14)
        });

        // 1. Visual Theme Swatch Grid (10 Themes)
        stack.Children.Add(SectionLabel("1. Renk Temaları (10 Özel Tema — Anlık Önizleme)"));
        var themeWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var kv in SettingsService.Themes)
        {
            var preset = kv.Value;
            var card = new Border
            {
                Width = 132,
                Height = 62,
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(preset.Surface)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                    App.Settings.Data.Theme == preset.Name ? preset.AccentBright : preset.Border)),
                BorderThickness = new Thickness(App.Settings.Data.Theme == preset.Name ? 2 : 1),
                Padding = new Thickness(8),
                Cursor = Cursors.Hand
            };
            var inner = new StackPanel();
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var hex in new[] { preset.Bg, preset.Accent1, preset.Accent2, preset.Highlight })
            {
                dots.Children.Add(new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(7),
                    Margin = new Thickness(0, 0, 4, 0),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex))
                });
            }
            inner.Children.Add(dots);
            inner.Children.Add(new TextBlock { Text = preset.Name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            card.Child = inner;

            card.MouseLeftButtonDown += (_, _) =>
            {
                App.Settings.Data.Theme = preset.Name;
                App.Settings.Data.CustomAccent = "";
                App.Settings.Save();
                App.ApplyTheme(preset.Name);
                Background = (Brush)Application.Current.Resources["BgBrush"];
                ThemeChanged?.Invoke();
            };
            themeWrap.Children.Add(card);
        }
        stack.Children.Add(themeWrap);

        // 2. Custom Accent Color Swatches
        stack.Children.Add(SectionLabel("2. Özel Vurgu Rengi (Aktif Sekme & Odak Parıltısı)"));
        var accentRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var (name, hex) in SettingsService.AccentSwatches)
        {
            var btn = new Button
            {
                Content = string.IsNullOrEmpty(hex) ? "↺ Tema Rengi" : $"● {name}",
                Style = (Style)Application.Current.Resources["PillButton"],
                Margin = new Thickness(0, 0, 6, 6),
                Foreground = string.IsNullOrEmpty(hex) ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex))
            };
            var h = hex;
            btn.Click += (_, _) =>
            {
                App.Settings.Data.CustomAccent = h;
                App.Settings.Save();
                App.ApplyTheme(App.Settings.Data.Theme);
            };
            accentRow.Children.Add(btn);
        }
        stack.Children.Add(accentRow);

        // 3. Tab Shape Style
        stack.Children.Add(SectionLabel("3. Sekme Tasarımı"));
        var tabStyleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        foreach (var (key, label) in new[] { ("brave", "Brave Klasik"), ("pill", "Yüzen Hap (Arc)"), ("minimal", "Minimalist Alt Çizgi") })
        {
            var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 8, 0) };
            var k = key;
            b.Click += (_, _) => { App.Settings.Data.TabStyle = k; App.Settings.Save(); App.ApplyTheme(App.Settings.Data.Theme); };
            tabStyleRow.Children.Add(b);
        }
        stack.Children.Add(tabStyleRow);

        // 4. Omnibox Corner Roundness + UI Density
        stack.Children.Add(SectionLabel("4. Adres Çubuğu Köşe Yumuşaklığı & Arayüz Yoğunluğu"));
        var geomRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var (rad, label) in new[] { (6, "Keskin (6px)"), (12, "Dengeli (12px)"), (16, "Tam Yuvarlak (16px)") })
        {
            var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 6) };
            int r = rad;
            b.Click += (_, _) => { App.Settings.Data.OmniboxRadius = r; App.Settings.Save(); App.ApplyTheme(App.Settings.Data.Theme); };
            geomRow.Children.Add(b);
        }
        foreach (var (den, label) in new[] { ("compact", "📐 Kompakt Bar"), ("normal", "📐 Standart"), ("comfy", "📐 Rahat Geniş") })
        {
            var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 6) };
            var d = den;
            b.Click += (_, _) => { App.Settings.Data.UiDensity = d; App.Settings.Save(); App.ApplyTheme(App.Settings.Data.Theme); };
            geomRow.Children.Add(b);
        }
        stack.Children.Add(geomRow);

        // 5. Layout & Shields Toggles
        stack.Children.Add(SectionLabel("5. Görünüm & Kalkanlar"));
        AddCheck(stack, "★ Yer İmleri Çubuğunu Göster", App.Settings.Data.ShowBookmarksBar, v => { App.Settings.Data.ShowBookmarksBar = v; App.Settings.Save(); App.ApplyTheme(App.Settings.Data.Theme); });
        AddCheck(stack, "◨ Sağ Brave Kenar Çubuğunu Göster", App.Settings.Data.ShowSidebarRail, v => { App.Settings.Data.ShowSidebarRail = v; App.Settings.Save(); App.ApplyTheme(App.Settings.Data.Theme); });
        AddCheck(stack, "🛡 Reklam & İzleyici Engelleyici (uBlock Kalkanı)", App.Settings.Data.ShieldsAdBlock, v => { App.Settings.Data.ShieldsAdBlock = v; App.Settings.Save(); });
        AddCheck(stack, "🚫 Pop-up Engelleyici", App.Settings.Data.ShieldsPopups, v => { App.Settings.Data.ShieldsPopups = v; App.Settings.Save(); });
        AddCheck(stack, "🔒 Sadece HTTPS Modu", App.Settings.Data.ShieldsHttpsOnly, v => { App.Settings.Data.ShieldsHttpsOnly = v; App.Settings.Save(); });

        // 6. Startup Mode ("Kaldığın Yerden Devam Et"), Search Engine & Privacy
        stack.Children.Add(SectionLabel("6. Başlangıç Davranışı (Kaldığın Yerden Devam Et) & Gizlilik"));
        var startupRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (mode, label) in new[]
        {
            ("restore", "▶ Kaldığım Yerden Devam Et (Önerilen)"),
            ("speed_dial", "✨ Hızlı Başlangıç Sayfası"),
            ("home_url", "⌂ Ana Sayfa (Google)")
        })
        {
            var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 6) };
            var m = mode;
            if (App.Settings.Data.StartupMode == m)
                b.BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"];
            b.Click += (_, _) =>
            {
                App.Settings.Data.StartupMode = m;
                App.Settings.Save();
                MessageBox.Show($"Başlangıç modu kaydedildi: {label}", "Aether v2");
            };
            startupRow.Children.Add(b);
        }
        stack.Children.Add(startupRow);

        // Search Engine & Windows Integration
        stack.Children.Add(SectionLabel("7. Arama Motoru & Windows 11 Entegrasyonu"));
        var engRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var k in SettingsService.SearchEngines.Keys)
        {
            var b = new Button { Content = k, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 6) };
            var eng = k;
            b.Click += (_, _) => { App.Settings.Data.SearchEngine = eng; App.Settings.Save(); MessageBox.Show($"Varsayılan arama motoru: {eng}", "Kaydedildi"); };
            engRow.Children.Add(b);
        }
        stack.Children.Add(engRow);

        var winBtn = new Button { Content = "🪟 Aether v2'yi Windows Varsayılan Tarayıcı Olarak Kaydet", Style = (Style)Application.Current.Resources["PillButton"], HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 14) };
        winBtn.Click += (_, _) =>
        {
            var exe = Environment.ProcessPath ?? "";
            var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            var (ok, msg) = Win11Dwm.RegisterAsDefaultBrowser(exe, ico);
            MessageBox.Show(msg, "Windows Entegrasyonu");
            if (ok) try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
        };
        stack.Children.Add(winBtn);

        // 7. Shortcuts Guide
        stack.Children.Add(SectionLabel("⌨ Klavye & Fare Kısayolları"));
        foreach (var line in new[]
        {
            "Sekme Sürükle: Yatayda sırala • Tek sekmede pencereyi taşı • Aşağı çekerek yeni pencereye ayır • Başka pencereye bırakarak birleştir",
            "Ctrl+T / Ctrl+W / Ctrl+Shift+T — Yeni Sekme / Kapat / Geri Aç",
            "Ctrl+L / Ctrl+K / Ctrl+H / Ctrl+F / Ctrl+D — Adres / Hızlı Ara / Geçmiş / Sayfada Ara / Yer İmi",
            "Ctrl++ / Ctrl+- / Ctrl+0 — Yakınlaştır / Uzaklaştır / %100",
            "Alt+R — Brave Speedreader • Ctrl+Shift+N — Gizli Pencere • Ctrl+Shift+E — Kenar Çubuğu • Ctrl+Shift+Y — Türkçe Çevir"
        })
        {
            stack.Children.Add(new TextBlock { Text = "• " + line, Foreground = Brushes.LightGray, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
        }

        scroll.Content = stack;
        Content = scroll;
    }

    private static TextBlock SectionLabel(string text) => new()
    {
        Text = text,
        FontSize = 13.5,
        FontWeight = FontWeights.Bold,
        Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C084FC")),
        Margin = new Thickness(0, 6, 0, 8)
    };

    private static void AddCheck(Panel parent, string label, bool initial, Action<bool> onChanged)
    {
        var chk = new CheckBox { Content = label, IsChecked = initial, Foreground = Brushes.White, Margin = new Thickness(0, 3, 0, 4) };
        chk.Click += (_, _) => onChanged(chk.IsChecked == true);
        parent.Children.Add(chk);
    }
}
