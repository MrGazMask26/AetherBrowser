using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

public sealed record PulseThemePalette(
    string Key,
    string Name,
    string SurfaceHex,
    string BarHex,
    string AccentHex,
    string AccentBrightHex,
    string AccentDeepHex);

/// <summary>
/// Comprehensive 4-Tab Appearance &amp; Customization Studio for Aether Pulse:
/// - Tab 1: Tema &amp; Renk (8 Cinema Themes, 8 Circular Accent Dots, 3 Seek Bar Styles)
/// - Tab 2: Kontrol Çubuğu &amp; HUD (Floating/Docked/Compact, Opacity, Corners, Auto-Hide, 7 Visibility Toggles)
/// - Tab 3: Müzik &amp; Modlar (Music Stage Background, Album Art Shape, Visualizer, Default Dock Edges)
/// - Tab 4: Oynatma &amp; Davranış (Auto-Resume, Auto-Next, Short/Long Seek Steps, Volume Boost Limit)
/// All changes apply live with zero restart and persist in %LOCALAPPDATA%\AetherPulseData\settings.json.
/// </summary>
public sealed class AppearanceWindow : Window
{
    public static readonly IReadOnlyList<PulseThemePalette> Themes =
    [
        new("obsidian", "Obsidian", "#09090D", "#0C0D14", "#8B5CF6", "#C084FC", "#7C3AED"),
        new("midnight", "Midnight", "#070B16", "#0B1224", "#3B82F6", "#60A5FA", "#2563EB"),
        new("crimson",  "Crimson",  "#12070B", "#1A0B11", "#E11D48", "#FB7185", "#BE123C"),
        new("emerald",  "Emerald",  "#06120E", "#0A1B15", "#10B981", "#34D399", "#059669"),
        new("amber",    "Amber",    "#120E07", "#1B150B", "#D97706", "#FBBF24", "#B45309"),
        new("cyber",    "Cyber",    "#061116", "#0A1A22", "#06B6D4", "#67E8F9", "#0891B2"),
        new("sakura",   "Sakura",   "#130A14", "#1C0F1E", "#EC4899", "#F472B6", "#DB2777"),
        new("mono",     "OLED Mono","#050506", "#0D0D10", "#CBD5E1", "#F8FAFC", "#94A3B8")
    ];

    public static readonly (string Hex, string Name)[] AccentSwatches =
    [
        ("#8B5CF6", "Mor"),
        ("#3B82F6", "Safir"),
        ("#06B6D4", "Camgöbeği"),
        ("#10B981", "Zümrüt"),
        ("#F59E0B", "Altın"),
        ("#F97316", "Turuncu"),
        ("#E11D48", "Kızıl"),
        ("#EC4899", "Pembe")
    ];

    public static PulseThemePalette GetTheme(string? key) =>
        Themes.FirstOrDefault(t => t.Key.Equals(key ?? "", StringComparison.OrdinalIgnoreCase)) ?? Themes[0];

    private readonly Action _onChanged;
    private readonly Action _onResetAppearance;
    private readonly Dictionary<string, Button> _tabBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StackPanel> _tabPanels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _themeBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _accentBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _seekStyleBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _barStyleBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Button> _cornerBtns = [];
    private readonly Dictionary<double, Button> _autoHideBtns = [];
    private readonly Dictionary<string, Button> _musicBgBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _albumShapeBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _shadeEdgeBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _sidebarSideBtns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Button> _shortSeekBtns = [];
    private readonly Dictionary<int, Button> _longSeekBtns = [];
    private readonly Dictionary<int, Button> _maxBoostBtns = [];
    private readonly TextBlock _accentHdr;
    private readonly TextBlock _opacityLbl;
    private readonly Slider _opacitySlider;
    private readonly List<(CheckBox Chk, Func<bool> Getter)> _boundChecks = [];
    private bool _suppressUi;
    private string _activeTab = "theme";

    public AppearanceWindow(Window owner, Action onChanged, Action onResetAppearance)
    {
        _onChanged = onChanged;
        _onResetAppearance = onResetAppearance;

        Title = "◈ Görünüm & Özelleştirme Stüdyosu — Aether Pulse";
        Owner = owner;
        Width = 540;
        Height = 610;
        MinWidth = 480;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = MakeBrush("#0D0D13");
        Foreground = MakeBrush("#F1F5F9");

        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { Close(); ke.Handled = true; }
        };

        var outer = new DockPanel { Margin = new Thickness(18, 16, 18, 14) };

        // ── Header ──
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titleCol = new StackPanel();
        titleCol.Children.Add(new TextBlock
        {
            Text = "Görünüm & Özelleştirme Stüdyosu",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        });
        titleCol.Children.Add(new TextBlock
        {
            Text = "Tüm değişiklikler anında uygulanır ve otomatik kaydedilir",
            FontSize = 11.5,
            Foreground = MakeBrush("#94A3B8"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        hdr.Children.Add(titleCol);
        DockPanel.SetDock(hdr, Dock.Top);
        outer.Children.Add(hdr);

        // ── 4 Segmented Category Tabs ──
        var tabCapsule = new Border
        {
            Background = MakeBrush("#14141E"),
            BorderBrush = MakeBrush("#26FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var tabGrid = new UniformGrid { Columns = 4 };
        foreach (var (k, lbl) in new (string, string)[]
        {
            ("theme", "Tema & Renk"),
            ("hud", "Kontrol Çubuğu"),
            ("music", "Müzik & Modlar"),
            ("playback", "Oynatma")
        })
        {
            var key = k;
            var btn = MakePill(lbl, () => SelectTab(key));
            btn.Margin = new Thickness(2, 0, 2, 0);
            btn.Padding = new Thickness(6, 6, 6, 6);
            btn.FontSize = 11.5;
            _tabBtns[key] = btn;
            tabGrid.Children.Add(btn);
        }
        tabCapsule.Child = tabGrid;
        DockPanel.SetDock(tabCapsule, Dock.Top);
        outer.Children.Add(tabCapsule);

        // ── Footer ──
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var resetBtn = MakePill("↺ Varsayılan Görünüme Sıfırla", () =>
        {
            _onResetAppearance();
            SyncVisualStates();
        });
        resetBtn.Padding = new Thickness(12, 6, 12, 6);
        DockPanel.SetDock(resetBtn, Dock.Left);
        footer.Children.Add(resetBtn);

        var closeBtn = MakePill("Kapat", Close);
        closeBtn.Padding = new Thickness(18, 6, 18, 6);
        closeBtn.HorizontalAlignment = HorizontalAlignment.Right;
        footer.Children.Add(closeBtn);
        DockPanel.SetDock(footer, Dock.Bottom);
        outer.Children.Add(footer);

        // ── Scrollable Body ──
        var bodyHost = new Grid();
        var d = App.Settings.Data;

        // ══════════════════════════════════════════════════
        // TAB 1: TEMA & RENK
        // ══════════════════════════════════════════════════
        var pTheme = new StackPanel();
        pTheme.Children.Add(MakeSectionHdr("SİNEMA TEMALARI (8 TEMA)"));
        var themeGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var th in Themes)
        {
            var t = th;
            var card = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var bar = new Border
            {
                Width = 42,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 0, 6),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString(t.AccentDeepHex),
                    (Color)ColorConverter.ConvertFromString(t.AccentBrightHex), 0)
            };
            card.Children.Add(bar);
            card.Children.Add(new TextBlock
            {
                Text = t.Name,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush("#F1F5F9"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var btn = new Button
            {
                Content = card,
                Background = MakeBrush(t.BarHex),
                BorderBrush = MakeBrush("#2EFFFFFF"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 10, 6, 9),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                Focusable = false,
                Template = CreateRoundedBtnTemplate(10)
            };
            btn.Click += (_, _) =>
            {
                App.Settings.Data.ThemeKey = t.Key;
                App.Settings.Data.AccentHex = t.AccentHex;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            };
            _themeBtns[t.Key] = btn;
            themeGrid.Children.Add(btn);
        }
        pTheme.Children.Add(themeGrid);

        _accentHdr = MakeSectionHdr("VURGU RENGİ");
        pTheme.Children.Add(_accentHdr);
        var accentRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 12) };
        var dotTpl = CreateCircleDotTemplate();
        foreach (var (hex, name) in AccentSwatches)
        {
            var h = hex;
            var dot = new Button
            {
                Background = MakeBrush(h),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 10, 6),
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = $"Vurgu Rengi: {name}",
                Template = dotTpl
            };
            dot.Click += (_, _) =>
            {
                App.Settings.Data.AccentHex = h;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            };
            _accentBtns[h] = dot;
            accentRow.Children.Add(dot);
        }
        pTheme.Children.Add(accentRow);

        pTheme.Children.Add(MakeSectionHdr("ZAMAN ÇİZELGESİ STİLİ"));
        var seekGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (k, lbl) in new (string, string)[]
        {
            ("gradient", "Çift Ton Gradyan"),
            ("solid", "Düz Vurgu"),
            ("neon", "Neon Gökkuşağı")
        })
        {
            var key = k;
            var b = MakePill(lbl, () =>
            {
                App.Settings.Data.SeekBarStyle = key;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            });
            b.Margin = new Thickness(0, 0, 6, 0);
            _seekStyleBtns[key] = b;
            seekGrid.Children.Add(b);
        }
        pTheme.Children.Add(seekGrid);

        // ══════════════════════════════════════════════════
        // TAB 2: KONTROL ÇUBUĞU & HUD
        // ══════════════════════════════════════════════════
        var pHud = new StackPanel { Visibility = Visibility.Collapsed };
        pHud.Children.Add(MakeSectionHdr("ALT KONTROL ÇUBUĞU DÜZENİ"));
        var barGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (k, lbl) in new (string, string)[]
        {
            ("floating", "Yüzen Kapsül"),
            ("docked", "Tam Genişlik"),
            ("compact", "Kompakt")
        })
        {
            var key = k;
            var b = MakePill(lbl, () =>
            {
                App.Settings.Data.ControlBarStyle = key;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            });
            b.Margin = new Thickness(0, 0, 6, 0);
            _barStyleBtns[key] = b;
            barGrid.Children.Add(b);
        }
        pHud.Children.Add(barGrid);

        pHud.Children.Add(MakeSectionHdr("CAM OPAKLIĞI & KÖŞE YUVARLAKLIĞI"));
        var opRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        opRow.Children.Add(new TextBlock { Text = "Cam Opaklığı", FontSize = 12, Foreground = MakeBrush("#CBD5E1"), VerticalAlignment = VerticalAlignment.Center, Width = 104 });
        _opacityLbl = new TextBlock { Text = $"%{(int)Math.Round(d.HudOpacity * 100)}", FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = MakeBrush("#E2E8F0"), VerticalAlignment = VerticalAlignment.Center, Width = 44, TextAlignment = TextAlignment.Right };
        DockPanel.SetDock(_opacityLbl, Dock.Right);
        opRow.Children.Add(_opacityLbl);
        _opacitySlider = new Slider
        {
            Minimum = 0.55,
            Maximum = 1.0,
            Value = Math.Clamp(d.HudOpacity, 0.55, 1.0),
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["CinemaVolumeSlider"]
        };
        _opacitySlider.ValueChanged += (_, e) =>
        {
            if (_suppressUi) return;
            App.Settings.Data.HudOpacity = Math.Round(e.NewValue, 2);
            _opacityLbl.Text = $"%{(int)Math.Round(e.NewValue * 100)}";
            App.Settings.Save();
            _onChanged();
        };
        opRow.Children.Add(_opacitySlider);
        pHud.Children.Add(opRow);

        var cornerGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (rad, lbl) in new (int, string)[] { (6, "Keskin (6px)"), (18, "Normal (18px)"), (24, "Yumuşak (24px)") })
        {
            var r = rad;
            var b = MakePill(lbl, () =>
            {
                App.Settings.Data.CornerStyleRadius = r;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            });
            b.Margin = new Thickness(0, 0, 6, 0);
            _cornerBtns[r] = b;
            cornerGrid.Children.Add(b);
        }
        pHud.Children.Add(cornerGrid);

        pHud.Children.Add(MakeSectionHdr("OTOMATİK GİZLEME SÜRESİ"));
        var hideGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (sec, lbl) in new (double, string)[] { (1.5, "1.5 sn"), (3.0, "3 sn"), (5.0, "5 sn"), (0.0, "Asla") })
        {
            var s = sec;
            var b = MakePill(lbl, () =>
            {
                App.Settings.Data.AutoHideSeconds = s;
                App.Settings.Save();
                _onChanged();
                SyncVisualStates();
            });
            b.Margin = new Thickness(0, 0, 5, 0);
            _autoHideBtns[s] = b;
            hideGrid.Children.Add(b);
        }
        pHud.Children.Add(hideGrid);

        pHud.Children.Add(MakeSectionHdr("ARAÇ ÇUBUĞU & HUD GÖRÜNÜRLÜĞÜ"));
        pHud.Children.Add(MakeBoundToggle("Üst çubuk hızlı araçları (URL, Oda, Uyku, Yer İmi)", () => App.Settings.Data.ShowTopQuickTools, v => App.Settings.Data.ShowTopQuickTools = v));
        pHud.Children.Add(MakeBoundToggle("Alt çubuk ekstra araçları (Hız, A-B, Kare, Kısayollar)", () => App.Settings.Data.ShowBottomExtraTools, v => App.Settings.Data.ShowBottomExtraTools = v));
        pHud.Children.Add(MakeBoundToggle("Ses yüzdesini (%100) göster", () => App.Settings.Data.ShowVolumePercent, v => App.Settings.Data.ShowVolumePercent = v));
        pHud.Children.Add(MakeBoundToggle("Sürüm & medya biçim rozetlerini göster", () => App.Settings.Data.ShowMediaBadges, v => App.Settings.Data.ShowMediaBadges = v));
        pHud.Children.Add(MakeBoundToggle("Orta ekran oynatma/duraklatma simgesini (OSD) göster", () => App.Settings.Data.ShowCenterOsd, v => App.Settings.Data.ShowCenterOsd = v));
        pHud.Children.Add(MakeBoundToggle("Zaman çizelgesinde önizleme balonunu göster", () => App.Settings.Data.ShowHoverPreview, v => App.Settings.Data.ShowHoverPreview = v));
        pHud.Children.Add(MakeBoundToggle("Kalan süre görünümünü (-01:23) kullan", () => App.Settings.Data.ShowRemainingTime, v => App.Settings.Data.ShowRemainingTime = v));

        // ══════════════════════════════════════════════════
        // TAB 3: MÜZİK & MODLAR
        // ══════════════════════════════════════════════════
        var pMusic = new StackPanel { Visibility = Visibility.Collapsed };
        pMusic.Children.Add(MakeSectionHdr("MÜZİK SAHNESİ ARKA PLANI"));
        var bgGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (k, lbl) in new (string, string)[] { ("glow", "Ortam Parıltısı"), ("gradient", "Derin Gradyan"), ("oled", "Saf OLED Siyah") })
        {
            var key = k;
            var b = MakePill(lbl, () => { App.Settings.Data.MusicBgStyle = key; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _musicBgBtns[key] = b;
            bgGrid.Children.Add(b);
        }
        pMusic.Children.Add(bgGrid);

        pMusic.Children.Add(MakeSectionHdr("ALBÜM KAPAĞI ŞEKLİ"));
        var shapeGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (k, lbl) in new (string, string)[] { ("rounded", "Yuvarlatılmış"), ("sharp", "Keskin"), ("circle", "Plak / Daire") })
        {
            var key = k;
            var b = MakePill(lbl, () => { App.Settings.Data.AlbumArtShape = key; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _albumShapeBtns[key] = b;
            shapeGrid.Children.Add(b);
        }
        pMusic.Children.Add(shapeGrid);

        pMusic.Children.Add(MakeSectionHdr("MÜZİK & WINDOWSHADE SEÇENEKLERİ"));
        pMusic.Children.Add(MakeBoundToggle("Müzik modunda hızlı çubuğu (Karıştır / Tekrar / EQ) göster", () => App.Settings.Data.ShowMusicQuickBar, v => App.Settings.Data.ShowMusicQuickBar = v));
        pMusic.Children.Add(MakeBoundToggle("WindowShade modunda canlı spektrum çubuklarını göster", () => App.Settings.Data.ShowShadeVisualizer, v => App.Settings.Data.ShowShadeVisualizer = v));

        pMusic.Children.Add(MakeSectionHdr("VARSAYILAN WINDOWSHADE KENARI"));
        var edgeGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (k, lbl) in new (string, string)[] { ("top", "Üst"), ("bottom", "Alt"), ("left", "Sol"), ("right", "Sağ") })
        {
            var key = k;
            var b = MakePill(lbl, () => { App.Settings.Data.WindowShadeEdge = key; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 5, 0);
            _shadeEdgeBtns[key] = b;
            edgeGrid.Children.Add(b);
        }
        pMusic.Children.Add(edgeGrid);

        pMusic.Children.Add(MakeSectionHdr("VARSAYILAN KENAR ÇUBUĞU (SIDEBAR) TARAFI"));
        var sideGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (k, lbl) in new (string, string)[] { ("left", "◀ Sol Kenar"), ("right", "Sağ Kenar ▸") })
        {
            var key = k;
            var b = MakePill(lbl, () => { App.Settings.Data.SidebarDockSide = key; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _sidebarSideBtns[key] = b;
            sideGrid.Children.Add(b);
        }
        pMusic.Children.Add(sideGrid);

        // ══════════════════════════════════════════════════
        // TAB 4: OYNATMA & DAVRANIŞ
        // ══════════════════════════════════════════════════
        var pPlay = new StackPanel { Visibility = Visibility.Collapsed };
        pPlay.Children.Add(MakeSectionHdr("OYNATMA DAVRANIŞI"));
        pPlay.Children.Add(MakeBoundToggle("Videoları kaldığı saniyeden otomatik devam ettir", () => App.Settings.Data.AutoResumePlayback, v => App.Settings.Data.AutoResumePlayback = v));
        pPlay.Children.Add(MakeBoundToggle("Bölüm bitince sonraki bölüme otomatik geç (geri sayım)", () => App.Settings.Data.AutoPlayNextEpisode, v => App.Settings.Data.AutoPlayNextEpisode = v));
        pPlay.Children.Add(MakeBoundToggle("Intro / Opening bölümlerini otomatik atla", () => App.Settings.Data.AutoSkipIntro, v => App.Settings.Data.AutoSkipIntro = v));
        pPlay.Children.Add(MakeBoundToggle("Ses normalizasyonu (ReplayGain / ani ses farklarını dengele)", () => App.Settings.Data.NormalizeAudio, v => App.Settings.Data.NormalizeAudio = v));
        pPlay.Children.Add(MakeBoundToggle("Otomatik Deinterlace (Yadif — eski/TV videolarını netleştir)", () => App.Settings.Data.VideoDeinterlace, v => App.Settings.Data.VideoDeinterlace = v));

        pPlay.Children.Add(MakeSectionHdr("KISA SARMA SÜRESİ (← / →)"));
        var sGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var sec in new[] { 3, 5, 10 })
        {
            var s = sec;
            var b = MakePill($"±{s} sn", () => { App.Settings.Data.ShortSeekSeconds = s; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _shortSeekBtns[s] = b;
            sGrid.Children.Add(b);
        }
        pPlay.Children.Add(sGrid);

        pPlay.Children.Add(MakeSectionHdr("UZUN SARMA SÜRESİ (Shift + ← / →)"));
        var lGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var sec in new[] { 15, 30, 60 })
        {
            var s = sec;
            var b = MakePill($"±{s} sn", () => { App.Settings.Data.LongSeekSeconds = s; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _longSeekBtns[s] = b;
            lGrid.Children.Add(b);
        }
        pPlay.Children.Add(lGrid);

        pPlay.Children.Add(MakeSectionHdr("MAKSİMUM SES BOOST LİMİTİ"));
        var vGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (mv, lbl) in new (int, string)[] { (100, "%100 (Standart)"), (150, "%150 Boost"), (200, "%200 (Maks)") })
        {
            var m = mv;
            var b = MakePill(lbl, () => { App.Settings.Data.MaxVolumeBoost = m; App.Settings.Save(); _onChanged(); SyncVisualStates(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            _maxBoostBtns[m] = b;
            vGrid.Children.Add(b);
        }
        pPlay.Children.Add(vGrid);

        _tabPanels["theme"] = pTheme;
        _tabPanels["hud"] = pHud;
        _tabPanels["music"] = pMusic;
        _tabPanels["playback"] = pPlay;
        bodyHost.Children.Add(pTheme);
        bodyHost.Children.Add(pHud);
        bodyHost.Children.Add(pMusic);
        bodyHost.Children.Add(pPlay);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = bodyHost
        };
        outer.Children.Add(scroll);
        Content = outer;

        SelectTab("theme");
    }

    private void SelectTab(string key)
    {
        _activeTab = key;
        foreach (var kv in _tabPanels)
            kv.Value.Visibility = kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        SyncVisualStates();
    }

    private void SyncVisualStates()
    {
        var d = App.Settings.Data;
        var accHex = string.IsNullOrWhiteSpace(d.AccentHex) ? "#8B5CF6" : d.AccentHex;
        Color acc;
        try { acc = (Color)ColorConverter.ConvertFromString(accHex); }
        catch { acc = Color.FromRgb(139, 92, 246); }

        void SetActive(Button b, bool on)
        {
            b.Background = on ? new SolidColorBrush(Color.FromArgb(62, acc.R, acc.G, acc.B)) : MakeBrush("#191926");
            b.BorderBrush = on ? new SolidColorBrush(acc) : MakeBrush("#24FFFFFF");
            b.Foreground = on ? Brushes.White : MakeBrush("#CBD5E1");
        }

        foreach (var kv in _tabBtns) SetActive(kv.Value, kv.Key.Equals(_activeTab, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _themeBtns)
        {
            bool on = kv.Key.Equals(d.ThemeKey, StringComparison.OrdinalIgnoreCase);
            kv.Value.BorderBrush = on ? new SolidColorBrush(acc) : MakeBrush("#2AFFFFFF");
            kv.Value.BorderThickness = new Thickness(on ? 2 : 1);
        }
        foreach (var kv in _accentBtns)
        {
            bool on = kv.Key.Equals(accHex, StringComparison.OrdinalIgnoreCase);
            kv.Value.BorderBrush = on ? Brushes.White : Brushes.Transparent;
            kv.Value.BorderThickness = new Thickness(on ? 2 : 0);
        }
        var accName = AccentSwatches.FirstOrDefault(x => x.Hex.Equals(accHex, StringComparison.OrdinalIgnoreCase)).Name ?? accHex;
        _accentHdr.Text = $"VURGU RENGİ  •  {accName.ToUpperInvariant()}";

        foreach (var kv in _seekStyleBtns) SetActive(kv.Value, kv.Key.Equals(d.SeekBarStyle, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _barStyleBtns) SetActive(kv.Value, kv.Key.Equals(d.ControlBarStyle, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _cornerBtns) SetActive(kv.Value, kv.Key == d.CornerStyleRadius);
        foreach (var kv in _autoHideBtns) SetActive(kv.Value, Math.Abs(kv.Key - d.AutoHideSeconds) < 0.05);
        foreach (var kv in _musicBgBtns) SetActive(kv.Value, kv.Key.Equals(d.MusicBgStyle, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _albumShapeBtns) SetActive(kv.Value, kv.Key.Equals(d.AlbumArtShape, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _shadeEdgeBtns) SetActive(kv.Value, kv.Key.Equals(d.WindowShadeEdge, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _sidebarSideBtns) SetActive(kv.Value, kv.Key.Equals(d.SidebarDockSide, StringComparison.OrdinalIgnoreCase));
        foreach (var kv in _shortSeekBtns) SetActive(kv.Value, kv.Key == d.ShortSeekSeconds);
        foreach (var kv in _longSeekBtns) SetActive(kv.Value, kv.Key == d.LongSeekSeconds);
        foreach (var kv in _maxBoostBtns) SetActive(kv.Value, kv.Key == d.MaxVolumeBoost);

        _suppressUi = true;
        try
        {
            _opacitySlider.Value = Math.Clamp(d.HudOpacity, 0.55, 1.0);
            _opacityLbl.Text = $"%{(int)Math.Round(_opacitySlider.Value * 100)}";
            foreach (var (chk, getter) in _boundChecks) chk.IsChecked = getter();
        }
        finally { _suppressUi = false; }
    }

    private CheckBox MakeBoundToggle(string label, Func<bool> getter, Action<bool> setter)
    {
        var chk = new CheckBox
        {
            Content = label,
            IsChecked = getter(),
            Foreground = MakeBrush("#E2E8F0"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = Cursors.Hand,
            Focusable = false
        };
        chk.Checked += (_, _) => { if (_suppressUi) return; setter(true); App.Settings.Save(); _onChanged(); };
        chk.Unchecked += (_, _) => { if (_suppressUi) return; setter(false); App.Settings.Save(); _onChanged(); };
        _boundChecks.Add((chk, getter));
        return chk;
    }

    private static TextBlock MakeSectionHdr(string text) => new()
    {
        Text = text,
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = MakeBrush("#94A3B8"),
        Margin = new Thickness(0, 4, 0, 7)
    };

    private static Button MakePill(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Background = MakeBrush("#191926"),
            BorderBrush = MakeBrush("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush("#CBD5E1"),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            Focusable = false,
            Template = CreateRoundedBtnTemplate(8)
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static ControlTemplate CreateRoundedBtnTemplate(int radius)
    {
        string xaml = $$"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="{{radius}}" Padding="{TemplateBinding Padding}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="bd" Property="Opacity" Value="0.88"/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    private static ControlTemplate CreateCircleDotTemplate()
    {
        const string xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="ring" Width="30" Height="30" CornerRadius="15" Padding="3"
                        BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"
                        Background="Transparent">
                    <Ellipse Fill="{TemplateBinding Background}"/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="ring" Property="Opacity" Value="0.84"/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    private static SolidColorBrush MakeBrush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
