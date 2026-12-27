using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AetherPlayer.Core;
using LibVLCSharp.Shared;

namespace AetherPlayer.UI;

/// <summary>
/// Audio &amp; Video Studio: 10-Band Graphic Equalizer + Presets (Cinema, Music, Dialogue, Night, Flat),
/// Live Video Adjustments (Brightness, Contrast, Saturation, Gamma), Aspect Ratio &amp; Letterbox Crop,
/// and Subtitle Sync / Dual Subtitle loader.
/// </summary>
public sealed class StudioWindow : Window
{
    private readonly LibVLCSharp.Shared.MediaPlayer _mp;
    private readonly Equalizer _eq;
    private readonly Slider[] _eqSliders = new Slider[10];
    private readonly List<Slider> _videoSliders = [];
    private readonly Action<string> _onLoadDualSub;
    private readonly Action _onClearDualSub;
    private readonly Action<int> _onSubDelayDelta;
    private readonly Action? _onRotateVideo;
    private readonly Action<bool>? _onExportClip;
    private readonly Action? _onOpenSubSearch;

    private static readonly string[] BandLabels = ["60", "170", "310", "600", "1K", "3K", "6K", "12K", "14K", "16K"];

    private static readonly Dictionary<string, float[]> Presets = new()
    {
        ["Düz (Flat)"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["Sinema"] = [4.5f, 3.5f, 1.5f, 0, -1f, 1.5f, 3f, 3.5f, 2.5f, 2f],
        ["Müzik"] = [5f, 3.5f, 1f, 0.5f, 0, 1.5f, 3f, 4f, 4.5f, 4f],
        ["Konuşma"] = [-2f, -1f, 1.5f, 4f, 5.5f, 4.5f, 2f, 0, -1f, -2f],
        ["Gece / Dengele"] = [-5f, -3.5f, 0.5f, 3.5f, 5f, 4.5f, 1.5f, -1.5f, -3f, -4f]
    };

    public StudioWindow(
        Window owner,
        LibVLCSharp.Shared.MediaPlayer mp,
        Equalizer eq,
        Action<string> onLoadDualSub,
        Action onClearDualSub,
        Action<int> onSubDelayDelta,
        Action? onRotateVideo = null,
        Action<bool>? onExportClip = null,
        Action? onOpenSubSearch = null,
        Action<double>? onZoomChange = null,
        double currentZoom = 1.0,
        Action<int>? onAudioDelayDelta = null,
        Action? onSubtitleStyleChanged = null)
    {
        Owner = owner;
        _mp = mp;
        _eq = eq;
        _onLoadDualSub = onLoadDualSub;
        _onClearDualSub = onClearDualSub;
        _onSubDelayDelta = onSubDelayDelta;
        _onRotateVideo = onRotateVideo;
        _onExportClip = onExportClip;
        _onOpenSubSearch = onOpenSubSearch;

        Title = PlayerLocalization.T("btn.studio");
        Width = 560;
        Height = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(14, 14, 20));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        PreviewKeyDown += (_, ke) => { if (ke.Key == System.Windows.Input.Key.Escape) { Close(); ke.Handled = true; } };

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(18) };
        var root = new StackPanel();

        // ── Section 1: 10-Band Equalizer ──
        root.Children.Add(MakeHeader("🎛 10-Bant Ekolayzır (Audio EQ)"));

        var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var kv in Presets)
        {
            var name = kv.Key;
            var vals = kv.Value;
            var btn = new Button
            {
                Content = name,
                Style = (Style)Application.Current.Resources["PillBtn"],
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 4, 10, 4)
            };
            btn.Click += (_, _) => ApplyEqPreset(vals);
            presetRow.Children.Add(btn);
        }
        root.Children.Add(presetRow);

        var eqGrid = new Grid { Height = 144, Margin = new Thickness(0, 0, 0, 14) };
        for (int i = 0; i < 10; i++)
        {
            eqGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int band = i;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var sl = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = -12,
                Maximum = 12,
                Height = 112,
                Value = _eq.Amp((uint)band),
                TickFrequency = 1
            };
            sl.ValueChanged += (_, _) =>
            {
                try
                {
                    _eq.SetAmp((float)sl.Value, (uint)band);
                    _mp.SetEqualizer(_eq);
                }
                catch { }
            };
            _eqSliders[band] = sl;
            col.Children.Add(sl);
            col.Children.Add(new TextBlock
            {
                Text = BandLabels[band],
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(col, i);
            eqGrid.Children.Add(col);
        }
        root.Children.Add(eqGrid);

        // ── Section 2: Aspect Ratio, Letterbox Crop, Rotate & Clip Export ──
        root.Children.Add(MakeHeader("📐 Çerçeve, Döndürme & Klip Dışa Aktarma"));
        var aspectRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        (string Label, string? Aspect, string? Crop)[] frameModes =
        [
            ("Otomatik", null, null),
            ("16:9", "16:9", null),
            ("21:9", "21:9", null),
            ("4:3", "4:3", null),
            ("Kırp 16:9", null, "16:9"),
            ("Kırp 21:9", null, "21:9")
        ];
        foreach (var mode in frameModes)
        {
            var m = mode;
            var btn = new Button
            {
                Content = m.Label,
                Style = (Style)Application.Current.Resources["PillBtn"],
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 4, 10, 4)
            };
            btn.Click += (_, _) =>
            {
                try
                {
                    _mp.AspectRatio = m.Aspect;
                    _mp.CropGeometry = m.Crop;
                }
                catch { }
            };
            aspectRow.Children.Add(btn);
        }
        var rotBtn = new Button { Content = "↻ 90° Döndür (R)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4) };
        rotBtn.Click += (_, _) => _onRotateVideo?.Invoke();
        aspectRow.Children.Add(rotBtn);

        var clipMp4Btn = new Button { Content = "✂ A-B Klip (MP4)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4) };
        clipMp4Btn.Click += (_, _) => _onExportClip?.Invoke(false);
        aspectRow.Children.Add(clipMp4Btn);

        var clipGifBtn = new Button { Content = "🎞 A-B GIF Yap", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4) };
        clipGifBtn.Click += (_, _) => _onExportClip?.Invoke(true);
        aspectRow.Children.Add(clipGifBtn);
        root.Children.Add(aspectRow);

        // ── Section 3: Live Video Color Studio ──
        root.Children.Add(MakeHeader("🎨 Canlı Görüntü & Renk Stüdyosu"));

        void EnableAdjust()
        {
            try { _mp.SetAdjustInt(VideoAdjustOption.Enable, 1); } catch { }
        }

        double SafeAdj(VideoAdjustOption opt, double min, double max)
        {
            try
            {
                if (_mp.AdjustInt(VideoAdjustOption.Enable) == 0) return 1.0;
                double v = _mp.AdjustFloat(opt);
                return double.IsNaN(v) || v < min || v > max ? 1.0 : v;
            }
            catch { return 1.0; }
        }

        root.Children.Add(MakeVideoSlider("Parlaklık", 0.5, 1.8, SafeAdj(VideoAdjustOption.Brightness, 0.5, 1.8), v => { EnableAdjust(); _mp.SetAdjustFloat(VideoAdjustOption.Brightness, (float)v); }));
        root.Children.Add(MakeVideoSlider("Kontrast", 0.5, 1.8, SafeAdj(VideoAdjustOption.Contrast, 0.5, 1.8), v => { EnableAdjust(); _mp.SetAdjustFloat(VideoAdjustOption.Contrast, (float)v); }));
        root.Children.Add(MakeVideoSlider("Doygunluk", 0.0, 2.2, SafeAdj(VideoAdjustOption.Saturation, 0.0, 2.2), v => { EnableAdjust(); _mp.SetAdjustFloat(VideoAdjustOption.Saturation, (float)v); }));
        root.Children.Add(MakeVideoSlider("Gama", 0.5, 2.0, SafeAdj(VideoAdjustOption.Gamma, 0.5, 2.0), v => { EnableAdjust(); _mp.SetAdjustFloat(VideoAdjustOption.Gamma, (float)v); }));
        if (onZoomChange != null)
            root.Children.Add(MakeVideoSlider("Yakınlaştır", 1.0, 2.5, Math.Clamp(currentZoom, 1.0, 2.5), v => onZoomChange(v)));

        var resetVidBtn = new Button
        {
            Content = "↺ Görüntü & Çerçeve Ayarlarını Sıfırla",
            Style = (Style)Application.Current.Resources["PillBtn"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 16)
        };
        resetVidBtn.Click += (_, _) =>
        {
            try
            {
                foreach (var sl in _videoSliders) sl.Value = 1.0;
                _mp.SetAdjustFloat(VideoAdjustOption.Brightness, 1.0f);
                _mp.SetAdjustFloat(VideoAdjustOption.Contrast, 1.0f);
                _mp.SetAdjustFloat(VideoAdjustOption.Saturation, 1.0f);
                _mp.SetAdjustFloat(VideoAdjustOption.Gamma, 1.0f);
                _mp.SetAdjustInt(VideoAdjustOption.Enable, 0);
                _mp.AspectRatio = null;
                _mp.CropGeometry = null;
                onZoomChange?.Invoke(1.0);
            }
            catch { }
        };
        root.Children.Add(resetVidBtn);

        // ── Section 4: Subtitle & Audio Sync + Dual Subtitle ──
        root.Children.Add(MakeHeader("💬 Çift Altyazı & Ses/Altyazı Senkron Ayarı"));
        var subRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        var loadDual = new Button { Content = "+ İkincil Altyazı Yükle (TR+EN)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6) };
        loadDual.Click += (_, _) =>
        {
            var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Altyazı (*.srt;*.vtt;*.ass;*.ssa)|*.srt;*.vtt;*.ass;*.ssa" };
            if (ofd.ShowDialog(this) == true) _onLoadDualSub(ofd.FileName);
        };
        var clearDual = new Button { Content = "✕ İkincil Altyazıyı Kapat", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6) };
        clearDual.Click += (_, _) => _onClearDualSub();

        var delayMinus = new Button { Content = "Altyazı -50ms (G)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6) };
        delayMinus.Click += (_, _) => _onSubDelayDelta(-50);
        var delayPlus = new Button { Content = "Altyazı +50ms (H)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6) };
        delayPlus.Click += (_, _) => _onSubDelayDelta(+50);

        var onlineSubBtn = new Button { Content = "🌐 Online Altyazı Ara (Ctrl+D)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6) };
        onlineSubBtn.Click += (_, _) => _onOpenSubSearch?.Invoke();
        subRow.Children.Add(onlineSubBtn);
        subRow.Children.Add(loadDual);
        subRow.Children.Add(clearDual);
        subRow.Children.Add(delayMinus);
        subRow.Children.Add(delayPlus);
        if (onAudioDelayDelta != null)
        {
            var audMinus = new Button { Content = "Ses -50ms", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6) };
            audMinus.Click += (_, _) => onAudioDelayDelta(-50);
            var audPlus = new Button { Content = "Ses +50ms", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6) };
            audPlus.Click += (_, _) => onAudioDelayDelta(+50);
            subRow.Children.Add(audMinus);
            subRow.Children.Add(audPlus);
        }
        root.Children.Add(subRow);

        // ── Section 5: Live Subtitle Style Studio ──
        if (onSubtitleStyleChanged != null)
        {
            root.Children.Add(MakeHeader("✨ Canlı Altyazı Stili (Boyut • Renk • Arka Plan)"));
            root.Children.Add(MakeVideoSlider("Yazı Boyutu", 14, 36, Math.Clamp(App.Settings.Data.SubFontSize, 14, 36), v =>
            {
                App.Settings.Data.SubFontSize = Math.Round(v, 0);
                App.Settings.Save();
                onSubtitleStyleChanged();
            }));
            root.Children.Add(MakeVideoSlider("Kutu Opaklığı", 0.0, 1.0, Math.Clamp(App.Settings.Data.SubBgOpacity, 0.0, 1.0), v =>
            {
                App.Settings.Data.SubBgOpacity = Math.Round(v, 2);
                App.Settings.Save();
                onSubtitleStyleChanged();
            }));

            var colorRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 10) };
            (string Label, string Hex)[] subColors =
            [
                ("⚪ Beyaz", "#FFFFFF"),
                ("🟡 Sarı (Sinema)", "#FDE68A"),
                ("🔵 Buz Mavisi", "#7DD3FC"),
                ("🟢 Nane Yeşili", "#86EFAC")
            ];
            foreach (var sc in subColors)
            {
                var colHex = sc.Hex;
                var cb = new Button
                {
                    Content = sc.Label,
                    Style = (Style)Application.Current.Resources["PillBtn"],
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(10, 4, 10, 4)
                };
                cb.Click += (_, _) =>
                {
                    App.Settings.Data.SubTextColor = colHex;
                    App.Settings.Save();
                    onSubtitleStyleChanged();
                };
                colorRow.Children.Add(cb);
            }
            root.Children.Add(colorRow);
        }

        scroll.Content = root;
        Content = scroll;
    }

    private void ApplyEqPreset(float[] vals)
    {
        try
        {
            for (int i = 0; i < Math.Min(10, vals.Length); i++)
            {
                _eqSliders[i].Value = vals[i];
                _eq.SetAmp(vals[i], (uint)i);
            }
            _mp.SetEqualizer(_eq);
        }
        catch { }
    }

    private static TextBlock MakeHeader(string text) => new()
    {
        Text = text,
        FontSize = 13.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
        Margin = new Thickness(0, 0, 0, 8)
    };

    private Grid MakeVideoSlider(string label, double min, double max, double def, Action<double> onChange)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)) };
        var valTxt = new TextBlock { Text = def.ToString("0.00"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)) };
        var sl = new Slider { Minimum = min, Maximum = max, Value = def, VerticalAlignment = VerticalAlignment.Center };
        _videoSliders.Add(sl);
        sl.ValueChanged += (_, _) =>
        {
            valTxt.Text = sl.Value.ToString("0.00");
            onChange(sl.Value);
        };
        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(sl, 1);
        Grid.SetColumn(valTxt, 2);
        g.Children.Add(lbl);
        g.Children.Add(sl);
        g.Children.Add(valTxt);
        return g;
    }
}
