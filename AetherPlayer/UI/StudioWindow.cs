using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AetherPlayer.Core;
using LibVLCSharp.Shared;

namespace AetherPlayer.UI;

/// <summary>
/// Audio &amp; Video Studio:
/// - Real-time 10-Band Graphic Equalizer + Preamp + Enable toggle + Audible Presets (persisted &amp; re-applied across tracks)
/// - Real-time Video Color Studio (Brightness, Contrast, Saturation, Gamma) bridged cleanly through software/GPU adjust filter
/// - Aspect Ratio, Letterbox Crop, 90° Rotation, A-B Clip/GIF export, Audio/Subtitle Sync &amp; Live Subtitle Styling
/// - Smooth wheel scrolling that never leaks to volume, strict focus retention, and live background media shortcut pass-through
/// </summary>
public sealed class StudioWindow : Window
{
    private readonly LibVLCSharp.Shared.MediaPlayer _mp;
    private readonly Slider[] _eqSliders = new Slider[10];
    private readonly Slider _preampSlider;
    private readonly CheckBox _eqEnableChk;
    private readonly TextBlock _eqStatusText;
    private readonly Slider _brightnessSl;
    private readonly Slider _contrastSl;
    private readonly Slider _saturationSl;
    private readonly Slider _gammaSl;
    private readonly Slider? _zoomSl;
    private readonly ScrollViewer _scroll;
    private readonly Border _focusAnchor;
    private bool _suppressEqEvents;
    private bool _suppressColorEvents;

    private static readonly string[] BandLabels = ["60", "170", "310", "600", "1K", "3K", "6K", "12K", "14K", "16K"];

    private static readonly Dictionary<string, (float Preamp, float[] Bands)> Presets = new()
    {
        ["Düz (Flat)"] = (0f, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ["Bas Güçlendirme"] = (3f, [9.5f, 7.5f, 4.5f, 1.5f, 0, 0, 1f, 2f, 2.5f, 2f]),
        ["Sinema"] = (2f, [6f, 4.5f, 2f, 0, -1.5f, 2f, 4f, 4.5f, 3.5f, 3f]),
        ["Müzik"] = (2f, [6.5f, 4.5f, 1.5f, 0.5f, 0, 2f, 4f, 5.5f, 6f, 5.5f]),
        ["Konuşma / Vokal"] = (2f, [-4f, -2f, 2.5f, 6.5f, 8f, 6.5f, 3f, 0, -2f, -3f]),
        ["Gece / Dengele"] = (1f, [-7f, -5f, 1f, 5f, 6.5f, 5.5f, 2f, -2f, -4f, -5f])
    };

    public StudioWindow(
        Window owner,
        LibVLCSharp.Shared.MediaPlayer mp,
        Action<bool, float, float[], string> onApplyEqualizer,
        Func<(double Brightness, double Contrast, double Saturation, double Gamma)> getColorState,
        Action<double, double, double, double> onApplyColorStudio,
        Action onResetColorStudio,
        Action<string> onLoadDualSub,
        Action onClearDualSub,
        Action<int> onSubDelayDelta,
        Action? onRotateVideo = null,
        Action<bool>? onExportClip = null,
        Action? onOpenSubSearch = null,
        Action<double>? onZoomChange = null,
        double currentZoom = 1.0,
        Action<int>? onAudioDelayDelta = null,
        Action? onSubtitleStyleChanged = null,
        Func<ModifierKeys, Key, string?>? onTestShortcut = null)
    {
        Owner = owner;
        _mp = mp;

        Title = PlayerLocalization.T("btn.studio");
        Width = 576;
        Height = 670;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(14, 14, 20));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) =>
        {
            Win11Dwm.ApplyDarkRounded(this);
            KeepFocusInside();
        };
        PreviewMouseWheel += OnWindowPreviewMouseWheel;
        PreviewKeyDown += (_, ke) =>
        {
            var key = ke.Key == Key.System ? ke.SystemKey : ke.Key;
            if (key == Key.Escape) { Close(); ke.Handled = true; return; }
            if (onTestShortcut != null && Keyboard.FocusedElement is not TextBoxBase)
            {
                var ran = onTestShortcut(Keyboard.Modifiers, key);
                if (!string.IsNullOrEmpty(ran))
                {
                    ke.Handled = true;
                    KeepFocusInside();
                }
            }
        };

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(18)
        };
        var root = new StackPanel();
        _focusAnchor = new Border
        {
            Focusable = true,
            FocusVisualStyle = null,
            Background = Brushes.Transparent,
            Child = _scroll
        };

        var sData = App.Settings.Data;

        // ── Section 1: 10-Band Audio Equalizer ──
        var eqHeaderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _eqEnableChk = new CheckBox
        {
            Content = "Ekolayzır Aktif",
            IsChecked = sData.EqEnabled,
            Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Focusable = false
        };
        DockPanel.SetDock(_eqEnableChk, Dock.Right);
        eqHeaderRow.Children.Add(_eqEnableChk);
        eqHeaderRow.Children.Add(new TextBlock
        {
            Text = "≡ 10-Bant Ekolayzır (Audio EQ)",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(eqHeaderRow);

        _eqStatusText = new TextBlock
        {
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 8),
            Text = sData.EqEnabled ? $"✓ Aktif Profil: {sData.EqPresetName}" : "Ön ayar seçin veya kaydırıcıları hareket ettirin (otomatik etkinleşir)."
        };
        root.Children.Add(_eqStatusText);

        void PushEqNow(string presetName)
        {
            if (_suppressEqEvents) return;
            bool enabled = _eqEnableChk.IsChecked == true;
            float preamp = (float)_preampSlider!.Value;
            var bands = new float[10];
            for (int i = 0; i < 10; i++) bands[i] = (float)_eqSliders[i].Value;
            onApplyEqualizer(enabled, preamp, bands, presetName);
            _eqStatusText.Text = enabled
                ? $"✓ Ekolayzır Devrede: {presetName} (Preamp {preamp:+0.0;-0.0;0.0} dB)"
                : "Ekolayzır devre dışı (Ham ses)";
            _eqStatusText.Foreground = enabled
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }

        var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var kv in Presets)
        {
            var name = kv.Key;
            var (pPreamp, pBands) = kv.Value;
            var btn = new Button
            {
                Content = name,
                Style = (Style)Application.Current.Resources["PillBtn"],
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 4, 10, 4),
                Focusable = false
            };
            btn.Click += (_, _) =>
            {
                _suppressEqEvents = true;
                bool turnOn = name != "Düz (Flat)";
                _eqEnableChk.IsChecked = turnOn;
                _preampSlider!.Value = pPreamp;
                for (int i = 0; i < 10; i++) _eqSliders[i].Value = pBands[i];
                _suppressEqEvents = false;
                PushEqNow(name);
                KeepFocusInside();
            };
            presetRow.Children.Add(btn);
        }
        root.Children.Add(presetRow);

        // Preamp slider
        var preampGrid = MakeSliderRow("Preamp (dB)", -12, 12, Math.Clamp(sData.EqPreamp, -12, 12), "0.0", out _preampSlider, v =>
        {
            if (_suppressEqEvents) return;
            if (_eqEnableChk.IsChecked != true)
            {
                _suppressEqEvents = true;
                _eqEnableChk.IsChecked = true;
                _suppressEqEvents = false;
            }
            PushEqNow("Özel");
        });
        root.Children.Add(preampGrid);

        var eqGrid = new Grid { Height = 148, Margin = new Thickness(0, 4, 0, 14) };
        for (int i = 0; i < 10; i++)
        {
            eqGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int band = i;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var sl = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = -16,
                Maximum = 16,
                Height = 114,
                Value = sData.EqBands != null && band < sData.EqBands.Length ? Math.Clamp(sData.EqBands[band], -16, 16) : 0,
                TickFrequency = 1,
                Focusable = false,
                Style = (Style)Application.Current.Resources["StudioVerticalSlider"]
            };
            sl.ValueChanged += (_, _) =>
            {
                if (_suppressEqEvents) return;
                if (_eqEnableChk.IsChecked != true)
                {
                    _suppressEqEvents = true;
                    _eqEnableChk.IsChecked = true;
                    _suppressEqEvents = false;
                }
                PushEqNow("Özel");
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

        _eqEnableChk.Checked += (_, _) => { PushEqNow(string.IsNullOrWhiteSpace(sData.EqPresetName) ? "Özel" : sData.EqPresetName); KeepFocusInside(); };
        _eqEnableChk.Unchecked += (_, _) => { PushEqNow(string.IsNullOrWhiteSpace(sData.EqPresetName) ? "Düz (Flat)" : sData.EqPresetName); KeepFocusInside(); };

        // ── Section 2: Aspect Ratio, Letterbox Crop, Rotate & Clip Export ──
        root.Children.Add(MakeHeader("◫ Çerçeve, Döndürme & Klip Dışa Aktarma"));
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
                Padding = new Thickness(10, 4, 10, 4),
                Focusable = false
            };
            btn.Click += (_, _) =>
            {
                try { _mp.AspectRatio = m.Aspect; _mp.CropGeometry = m.Crop; } catch { }
                KeepFocusInside();
            };
            aspectRow.Children.Add(btn);
        }
        var rotBtn = new Button { Content = "↻ 90° Döndür (R)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4), Focusable = false };
        rotBtn.Click += (_, _) => { onRotateVideo?.Invoke(); KeepFocusInside(); };
        aspectRow.Children.Add(rotBtn);

        var clipMp4Btn = new Button { Content = "✂ A-B Klip (MP4)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4), Focusable = false };
        clipMp4Btn.Click += (_, _) => { onExportClip?.Invoke(false); KeepFocusInside(); };
        aspectRow.Children.Add(clipMp4Btn);

        var clipGifBtn = new Button { Content = "▤ A-B GIF Yap", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 4, 10, 4), Focusable = false };
        clipGifBtn.Click += (_, _) => { onExportClip?.Invoke(true); KeepFocusInside(); };
        aspectRow.Children.Add(clipGifBtn);
        root.Children.Add(aspectRow);

        // ── Section 3: Live Video Color Studio ──
        root.Children.Add(MakeHeader("◈ Canlı Görüntü & Renk Stüdyosu"));
        var curCol = getColorState();
        void PushColorNow()
        {
            if (_suppressColorEvents) return;
            onApplyColorStudio(_brightnessSl!.Value, _contrastSl!.Value, _saturationSl!.Value, _gammaSl!.Value);
        }

        root.Children.Add(MakeSliderRow("Parlaklık", 0.3, 1.9, Math.Clamp(curCol.Brightness, 0.3, 1.9), "0.00", out _brightnessSl, _ => PushColorNow()));
        root.Children.Add(MakeSliderRow("Kontrast", 0.3, 1.9, Math.Clamp(curCol.Contrast, 0.3, 1.9), "0.00", out _contrastSl, _ => PushColorNow()));
        root.Children.Add(MakeSliderRow("Doygunluk", 0.0, 2.5, Math.Clamp(curCol.Saturation, 0.0, 2.5), "0.00", out _saturationSl, _ => PushColorNow()));
        root.Children.Add(MakeSliderRow("Gama", 0.4, 2.2, Math.Clamp(curCol.Gamma, 0.4, 2.2), "0.00", out _gammaSl, _ => PushColorNow()));
        if (onZoomChange != null)
            root.Children.Add(MakeSliderRow("Yakınlaştır", 1.0, 2.5, Math.Clamp(currentZoom, 1.0, 2.5), "0.00", out _zoomSl, v => onZoomChange(v)));

        var resetVidBtn = new Button
        {
            Content = "↺ Görüntü & Çerçeve Ayarlarını Sıfırla",
            Style = (Style)Application.Current.Resources["PillBtn"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 16),
            Focusable = false
        };
        resetVidBtn.Click += (_, _) =>
        {
            _suppressColorEvents = true;
            _brightnessSl.Value = 1.0;
            _contrastSl.Value = 1.0;
            _saturationSl.Value = 1.0;
            _gammaSl.Value = 1.0;
            if (_zoomSl != null) _zoomSl.Value = 1.0;
            _suppressColorEvents = false;
            try { _mp.AspectRatio = null; _mp.CropGeometry = null; } catch { }
            onResetColorStudio();
            onZoomChange?.Invoke(1.0);
            KeepFocusInside();
        };
        root.Children.Add(resetVidBtn);

        // ── Section 4: Subtitle & Audio Sync + Dual Subtitle ──
        root.Children.Add(MakeHeader("◇ Çift Altyazı & Ses/Altyazı Senkron Ayarı"));
        var subRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        var loadDual = new Button { Content = "+ İkincil Altyazı Yükle (TR+EN)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6), Focusable = false };
        loadDual.Click += (_, _) =>
        {
            var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Altyazı (*.srt;*.vtt;*.ass;*.ssa)|*.srt;*.vtt;*.ass;*.ssa" };
            if (ofd.ShowDialog(this) == true) onLoadDualSub(ofd.FileName);
            KeepFocusInside();
        };
        var clearDual = new Button { Content = "✕ İkincil Altyazıyı Kapat", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6), Focusable = false };
        clearDual.Click += (_, _) => { onClearDualSub(); KeepFocusInside(); };

        var delayMinus = new Button { Content = "Altyazı -50ms (G)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Focusable = false };
        delayMinus.Click += (_, _) => { onSubDelayDelta(-50); KeepFocusInside(); };
        var delayPlus = new Button { Content = "Altyazı +50ms (H)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Focusable = false };
        delayPlus.Click += (_, _) => { onSubDelayDelta(+50); KeepFocusInside(); };

        var onlineSubBtn = new Button { Content = "◎ Online Altyazı Ara (Ctrl+D)", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 8, 6), Focusable = false };
        onlineSubBtn.Click += (_, _) => onOpenSubSearch?.Invoke();
        subRow.Children.Add(onlineSubBtn);
        subRow.Children.Add(loadDual);
        subRow.Children.Add(clearDual);
        subRow.Children.Add(delayMinus);
        subRow.Children.Add(delayPlus);
        if (onAudioDelayDelta != null)
        {
            var audMinus = new Button { Content = "Ses -50ms", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Focusable = false };
            audMinus.Click += (_, _) => { onAudioDelayDelta(-50); KeepFocusInside(); };
            var audPlus = new Button { Content = "Ses +50ms", Style = (Style)Application.Current.Resources["PillBtn"], Margin = new Thickness(0, 0, 6, 6), Focusable = false };
            audPlus.Click += (_, _) => { onAudioDelayDelta(+50); KeepFocusInside(); };
            subRow.Children.Add(audMinus);
            subRow.Children.Add(audPlus);
        }
        root.Children.Add(subRow);

        // ── Section 5: Live Dual Subtitle Style Studio (with live preview pill!) ──
        if (onSubtitleStyleChanged != null)
        {
            root.Children.Add(MakeHeader("✦ İkincil (Çift) Altyazı Stili (Boyut • Renk • Arka Plan)"));
            var previewText = new TextBlock
            {
                Text = "Örnek Altyazı Önizlemesi — Aether Pulse",
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            var previewPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = previewText
            };
            void UpdateSubPreview()
            {
                previewText.FontSize = Math.Clamp(App.Settings.Data.SubFontSize, 14, 24);
                try { previewText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(App.Settings.Data.SubTextColor)); }
                catch { previewText.Foreground = Brushes.White; }
                byte alpha = (byte)Math.Clamp(Math.Round(App.Settings.Data.SubBgOpacity * 255), 0, 255);
                previewPill.Background = new SolidColorBrush(Color.FromArgb(alpha, 10, 10, 16));
            }
            UpdateSubPreview();
            root.Children.Add(previewPill);

            root.Children.Add(MakeSliderRow("Yazı Boyutu", 14, 36, Math.Clamp(App.Settings.Data.SubFontSize, 14, 36), "0", out _, v =>
            {
                App.Settings.Data.SubFontSize = Math.Round(v, 0);
                App.Settings.Save();
                UpdateSubPreview();
                onSubtitleStyleChanged();
            }));
            root.Children.Add(MakeSliderRow("Kutu Opaklığı", 0.0, 1.0, Math.Clamp(App.Settings.Data.SubBgOpacity, 0.0, 1.0), "0.00", out _, v =>
            {
                App.Settings.Data.SubBgOpacity = Math.Round(v, 2);
                App.Settings.Save();
                UpdateSubPreview();
                onSubtitleStyleChanged();
            }));

            var colorRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 10) };
            (string Label, string Hex)[] subColors =
            [
                ("○ Beyaz", "#FFFFFF"),
                ("◐ Sarı (Sinema)", "#FDE68A"),
                ("● Buz Mavisi", "#7DD3FC"),
                ("● Nane Yeşili", "#86EFAC")
            ];
            foreach (var sc in subColors)
            {
                var colHex = sc.Hex;
                var cb = new Button
                {
                    Content = sc.Label,
                    Style = (Style)Application.Current.Resources["PillBtn"],
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(10, 4, 10, 4),
                    Focusable = false
                };
                cb.Click += (_, _) =>
                {
                    App.Settings.Data.SubTextColor = colHex;
                    App.Settings.Save();
                    UpdateSubPreview();
                    onSubtitleStyleChanged();
                    KeepFocusInside();
                };
                colorRow.Children.Add(cb);
            }
            root.Children.Add(colorRow);
        }

        _scroll.Content = root;
        Content = _focusAnchor;
    }

    private void KeepFocusInside()
    {
        try
        {
            if (!IsActive) Activate();
            Keyboard.Focus(_focusAnchor);
        }
        catch { }
    }

    private void OnWindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _scroll.ScrollToVerticalOffset(Math.Clamp(_scroll.VerticalOffset - e.Delta * 0.65, 0, _scroll.ScrollableHeight));
        e.Handled = true;
    }

    private static TextBlock MakeHeader(string text) => new()
    {
        Text = text,
        FontSize = 13.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252)),
        Margin = new Thickness(0, 0, 0, 8)
    };

    private static Grid MakeSliderRow(string label, double min, double max, double def, string fmt, out Slider slider, Action<double> onChange)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

        var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)) };
        var valTxt = new TextBlock { Text = def.ToString(fmt), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)) };
        var sl = new Slider { Minimum = min, Maximum = max, Value = def, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        sl.ValueChanged += (_, _) =>
        {
            valTxt.Text = sl.Value.ToString(fmt);
            onChange(sl.Value);
        };
        slider = sl;
        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(sl, 1);
        Grid.SetColumn(valTxt, 2);
        g.Children.Add(lbl);
        g.Children.Add(sl);
        g.Children.Add(valTxt);
        return g;
    }
}
