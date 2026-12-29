using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// Visual Keybindings &amp; Mouse Controls Studio:
/// - Live key recorder ("Tuşa Basın..."), conflict detection, seek-step &amp; mouse action selectors, and 1-click Reset
/// - Live background media shortcut test: when not recording, pressing any shortcut controls the playing media directly
/// - Smooth wheel scrolling that never leaks to volume, and strict focus retention after every interaction
/// </summary>
public sealed class ShortcutsWindow : Window
{
    private readonly PlayerSettingsService _settings;
    private readonly Func<ModifierKeys, Key, string?>? _onTestShortcut;
    private readonly Dictionary<string, Button> _keyButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CheckBox> _enableChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBlock> _rowLabels = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _conflictText;
    private readonly ScrollViewer _scroll;
    private readonly Border _focusAnchor;
    private string? _recordingActionId;
    private bool _suppressCheckEvents;

    public ShortcutsWindow(Window owner, PlayerSettingsService settings, Func<ModifierKeys, Key, string?>? onTestShortcut = null)
    {
        Owner = owner;
        _settings = settings;
        _onTestShortcut = onTestShortcut;

        Title = "⌨ Kısayollar & Fare Ayarları — Aether Pulse";
        Width = 610;
        Height = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) =>
        {
            Win11Dwm.ApplyDarkRounded(this);
            KeepFocusInside();
        };
        PreviewKeyDown += OnRecorderKeyDown;
        PreviewMouseWheel += OnWindowPreviewMouseWheel;

        var outer = new DockPanel { Margin = new Thickness(18) };
        _focusAnchor = new Border
        {
            Focusable = true,
            FocusVisualStyle = null,
            Background = Brushes.Transparent,
            Child = outer
        };

        // Top Header + Reset Button
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "⌨ Klavye Kısayolları & Fare Kontrolleri",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252))
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "Tuş rozetine tıkla ve yeni kısayola bas. Kayıt dışındayken tüm kısayolları arka plandaki medyada anında test edebilirsin.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 3, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 410
        });
        DockPanel.SetDock(titleStack, Dock.Left);
        hdr.Children.Add(titleStack);

        var resetBtn = new Button
        {
            Content = "↺ Varsayılanlara Sıfırla",
            Style = (Style)Application.Current.Resources["PillBtn"],
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false
        };
        DockPanel.SetDock(resetBtn, Dock.Right);
        hdr.Children.Add(resetBtn);
        DockPanel.SetDock(hdr, Dock.Top);
        outer.Children.Add(hdr);

        // Mouse & Seek Step Card
        var mouseCard = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var mouseGrid = new Grid();
        mouseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mouseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mouseGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dblBox = MakeToggleableCombo("Çift Tık Eylemi",
            [("fullscreen", "Tam Ekran"), ("play_pause", "Oynat / Duraklat")],
            _settings.Data.DoubleClickAction,
            _settings.Data.DoubleClickEnabled,
            v => { if (_suppressCheckEvents) return; _settings.Data.DoubleClickAction = v; _settings.Save(); KeepFocusInside(); },
            en =>
            {
                if (_suppressCheckEvents) return;
                _settings.Data.DoubleClickEnabled = en;
                _settings.Save();
                _conflictText!.Text = en ? "✓ Çift tık kontrolü etkinleştirildi." : "⏸ Çift tık kontrolü devre dışı bırakıldı.";
                _conflictText.Foreground = en ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(148, 163, 184));
                KeepFocusInside();
            }, out var dblCb, out var dblChk);

        var wheelBox = MakeToggleableCombo("Fare Tekerleği",
            [("volume", "Ses Seviyesi"), ("seek", "Zaman Çizelgesi Sar")],
            _settings.Data.WheelAction,
            _settings.Data.WheelEnabled,
            v => { if (_suppressCheckEvents) return; _settings.Data.WheelAction = v; _settings.Save(); KeepFocusInside(); },
            en =>
            {
                if (_suppressCheckEvents) return;
                _settings.Data.WheelEnabled = en;
                _settings.Save();
                _conflictText!.Text = en ? "✓ Fare tekerleği kontrolü etkinleştirildi." : "⏸ Fare tekerleği kontrolü devre dışı bırakıldı.";
                _conflictText.Foreground = en ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(148, 163, 184));
                KeepFocusInside();
            }, out var wheelCb, out var wheelChk);

        var seekBox = MakeLabeledCombo("Kısa Sarma Süresi",
            [("3", "±3 saniye"), ("5", "±5 saniye"), ("10", "±10 saniye")],
            _settings.Data.ShortSeekSeconds.ToString(),
            v => { if (_suppressCheckEvents) return; if (int.TryParse(v, out var s)) { _settings.Data.ShortSeekSeconds = s; _settings.Save(); KeepFocusInside(); } }, out var seekCb);

        Grid.SetColumn(dblBox, 0);
        Grid.SetColumn(wheelBox, 1);
        Grid.SetColumn(seekBox, 2);
        mouseGrid.Children.Add(dblBox);
        mouseGrid.Children.Add(wheelBox);
        mouseGrid.Children.Add(seekBox);

        var autoSkipChk = new CheckBox
        {
            Content = "Intro / Opening bölümlerini otomatik atla",
            IsChecked = _settings.Data.AutoSkipIntro,
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            FontSize = 12,
            Margin = new Thickness(0, 12, 0, 0),
            Cursor = Cursors.Hand,
            Focusable = false
        };
        autoSkipChk.Checked += (_, _) => { if (_suppressCheckEvents) return; _settings.Data.AutoSkipIntro = true; _settings.Save(); KeepFocusInside(); };
        autoSkipChk.Unchecked += (_, _) => { if (_suppressCheckEvents) return; _settings.Data.AutoSkipIntro = false; _settings.Save(); KeepFocusInside(); };

        resetBtn.Click += (_, _) =>
        {
            _recordingActionId = null;
            _settings.ResetDefaults();
            _suppressCheckEvents = true;
            try
            {
                dblChk.IsChecked = true;
                wheelChk.IsChecked = true;
                dblCb.SelectedIndex = 0;
                wheelCb.SelectedIndex = 0;
                seekCb.SelectedIndex = 1;
                autoSkipChk.IsChecked = false;
            }
            finally { _suppressCheckEvents = false; }
            RefreshAllButtons();
            _conflictText!.Text = "✓ Tüm kısayollar ve fare ayarları varsayılana sıfırlandı.";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            KeepFocusInside();
        };

        var mouseStack = new StackPanel();
        mouseStack.Children.Add(mouseGrid);
        mouseStack.Children.Add(autoSkipChk);
        mouseCard.Child = mouseStack;
        DockPanel.SetDock(mouseCard, Dock.Top);
        outer.Children.Add(mouseCard);

        // Status / Conflict / Live Test Banner
        _conflictText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(2, 0, 2, 8),
            Text = "✓ Değişiklikler anında kaydedilir. Kayıt dışındayken herhangi bir kısayola basarak arka planda test edebilirsin."
        };
        DockPanel.SetDock(_conflictText, Dock.Top);
        outer.Children.Add(_conflictText);

        // Scrollable Keybindings List
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly
        };
        var listPanel = new StackPanel();
        foreach (var def in PlayerSettingsService.Definitions)
        {
            var actionId = def.ActionId;
            var actionLabel = def.Label;
            bool isEnabled = _settings.IsShortcutEnabled(actionId);
            var rowBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(18, 18, 26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 10, 8),
                Margin = new Thickness(0, 0, 4, 6)
            };
            var row = new DockPanel();

            var chk = new CheckBox
            {
                IsChecked = isEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = "Kısayolu etkinleştir / devre dışı bırak"
            };
            DockPanel.SetDock(chk, Dock.Left);

            var lbl = new TextBlock
            {
                Text = actionLabel,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = isEnabled ? 1.0 : 0.42
            };
            DockPanel.SetDock(lbl, Dock.Left);

            var keyBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillBtn"],
                MinWidth = 128,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Content = isEnabled ? PlayerSettingsService.PrettyCombo(_settings.GetCombo(actionId)) : "Kapalı",
                HorizontalAlignment = HorizontalAlignment.Right,
                IsEnabled = isEnabled,
                Opacity = isEnabled ? 1.0 : 0.45,
                Focusable = false
            };
            keyBtn.Click += (_, _) => BeginRecording(actionId);

            void OnToggle(bool nowEnabled)
            {
                if (_suppressCheckEvents) return;
                if (!nowEnabled && _recordingActionId == actionId) _recordingActionId = null;
                _settings.SetShortcutEnabled(actionId, nowEnabled);
                lbl.Opacity = nowEnabled ? 1.0 : 0.42;
                keyBtn.IsEnabled = nowEnabled;
                keyBtn.Opacity = nowEnabled ? 1.0 : 0.45;
                keyBtn.Content = nowEnabled ? PlayerSettingsService.PrettyCombo(_settings.GetCombo(actionId)) : "Kapalı";
                keyBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
                _conflictText.Text = nowEnabled
                    ? $"✓ '{actionLabel}' kısayolu etkinleştirildi ({PlayerSettingsService.PrettyCombo(_settings.GetCombo(actionId))})."
                    : $"⏸ '{actionLabel}' kısayolu devre dışı bırakıldı.";
                _conflictText.Foreground = nowEnabled
                    ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                    : new SolidColorBrush(Color.FromRgb(148, 163, 184));
                KeepFocusInside();
            }
            chk.Checked += (_, _) => OnToggle(true);
            chk.Unchecked += (_, _) => OnToggle(false);

            _enableChecks[actionId] = chk;
            _rowLabels[actionId] = lbl;
            _keyButtons[actionId] = keyBtn;
            DockPanel.SetDock(keyBtn, Dock.Right);

            row.Children.Add(keyBtn);
            row.Children.Add(chk);
            row.Children.Add(lbl);
            rowBorder.Child = row;
            listPanel.Children.Add(rowBorder);
        }
        _scroll.Content = listPanel;
        outer.Children.Add(_scroll);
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
        // Always scroll the shortcuts list smoothly and stop the wheel event from ever reaching MainWindow volume
        if (e.OriginalSource is DependencyObject dep && IsInsideOpenComboBox(dep))
            return;

        _scroll.ScrollToVerticalOffset(Math.Clamp(_scroll.VerticalOffset - e.Delta * 0.65, 0, _scroll.ScrollableHeight));
        e.Handled = true;
    }

    private static bool IsInsideOpenComboBox(DependencyObject dep)
    {
        var cur = dep;
        while (cur != null)
        {
            if (cur is ComboBox cb && cb.IsDropDownOpen) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void BeginRecording(string actionId)
    {
        if (_recordingActionId != null && _keyButtons.TryGetValue(_recordingActionId, out var prev))
        {
            prev.Content = PlayerSettingsService.PrettyCombo(_settings.GetCombo(_recordingActionId));
            prev.BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        }

        _recordingActionId = actionId;
        if (_keyButtons.TryGetValue(actionId, out var btn))
        {
            btn.Content = "Tuşa basın...";
            btn.BorderBrush = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        }
        _conflictText.Text = "Yeni kısayol tuşuna basın (iptal için Esc)...";
        _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(192, 132, 252));
        KeepFocusInside();
    }

    private void OnRecorderKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_recordingActionId == null)
        {
            if (key == Key.Escape)
            {
                e.Handled = true;
                Close();
                return;
            }

            // Live background media shortcut testing while NOT recording!
            if (_onTestShortcut != null && Keyboard.FocusedElement is not TextBoxBase)
            {
                if (Keyboard.FocusedElement is ComboBox cb && cb.IsDropDownOpen) return;
                var executed = _onTestShortcut(Keyboard.Modifiers, key);
                if (!string.IsNullOrEmpty(executed))
                {
                    e.Handled = true;
                    var comboStr = PlayerSettingsService.PrettyCombo(PlayerSettingsService.FormatKeyCombo(Keyboard.Modifiers, key));
                    _conflictText.Text = $"▶ Canlı Test: {executed} ({comboStr})";
                    _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    KeepFocusInside();
                }
            }
            return;
        }

        e.Handled = true;
        if (key == Key.Escape)
        {
            _recordingActionId = null;
            RefreshAllButtons();
            _conflictText.Text = "Kayıt iptal edildi.";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            KeepFocusInside();
            return;
        }

        var combo = PlayerSettingsService.FormatKeyCombo(Keyboard.Modifiers, key);
        if (string.IsNullOrEmpty(combo)) return;

        var conflict = _settings.Data.Shortcuts
            .FirstOrDefault(kv => !kv.Key.Equals(_recordingActionId, StringComparison.OrdinalIgnoreCase)
                                  && _settings.IsShortcutEnabled(kv.Key)
                                  && kv.Value.Equals(combo, StringComparison.OrdinalIgnoreCase));

        _settings.Data.Shortcuts[_recordingActionId] = combo;
        _settings.Save();
        _recordingActionId = null;
        RefreshAllButtons();

        if (!string.IsNullOrEmpty(conflict.Key))
        {
            var otherLabel = PlayerSettingsService.Definitions.FirstOrDefault(d => d.ActionId == conflict.Key)?.Label ?? conflict.Key;
            _conflictText.Text = $"⚠ Uyarı: '{PlayerSettingsService.PrettyCombo(combo)}' aynı zamanda '{otherLabel}' ile çakışıyor!";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
        }
        else
        {
            _conflictText.Text = $"✓ Kaydedildi: {PlayerSettingsService.PrettyCombo(combo)} — şimdi basarak arka planda test edebilirsin!";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
        }
        KeepFocusInside();
    }

    private void RefreshAllButtons()
    {
        _suppressCheckEvents = true;
        try
        {
            foreach (var kv in _keyButtons)
            {
                bool enabled = _settings.IsShortcutEnabled(kv.Key);
                kv.Value.Content = enabled ? PlayerSettingsService.PrettyCombo(_settings.GetCombo(kv.Key)) : "Kapalı";
                kv.Value.IsEnabled = enabled;
                kv.Value.Opacity = enabled ? 1.0 : 0.45;
                kv.Value.BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
                if (_enableChecks.TryGetValue(kv.Key, out var chk)) chk.IsChecked = enabled;
                if (_rowLabels.TryGetValue(kv.Key, out var lbl)) lbl.Opacity = enabled ? 1.0 : 0.42;
            }
        }
        finally { _suppressCheckEvents = false; }
    }

    private static StackPanel MakeToggleableCombo(
        string title,
        (string Val, string Label)[] options,
        string current,
        bool isEnabled,
        Action<string> onChanged,
        Action<bool> onToggled,
        out ComboBox combo,
        out CheckBox checkBox)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var chk = new CheckBox
        {
            Content = title,
            IsChecked = isEnabled,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(186, 198, 218)),
            Margin = new Thickness(0, 0, 0, 6),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = $"{title} kontrolünü aç / kapat"
        };
        var cb = new ComboBox
        {
            FontSize = 12,
            IsEnabled = isEnabled,
            Opacity = isEnabled ? 1.0 : 0.42
        };
        int selIdx = 0;
        for (int i = 0; i < options.Length; i++)
        {
            cb.Items.Add(new ComboBoxItem { Tag = options[i].Val, Content = options[i].Label });
            if (options[i].Val.Equals(current, StringComparison.OrdinalIgnoreCase)) selIdx = i;
        }
        cb.SelectedIndex = selIdx;
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is ComboBoxItem ci && ci.Tag is string v)
                onChanged(v);
        };
        chk.Checked += (_, _) =>
        {
            cb.IsEnabled = true;
            cb.Opacity = 1.0;
            onToggled(true);
        };
        chk.Unchecked += (_, _) =>
        {
            cb.IsEnabled = false;
            cb.Opacity = 0.42;
            onToggled(false);
        };
        combo = cb;
        checkBox = chk;
        sp.Children.Add(chk);
        sp.Children.Add(cb);
        return sp;
    }

    private static StackPanel MakeLabeledCombo(string title, (string Val, string Label)[] options, string current, Action<string> onChanged, out ComboBox combo)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        sp.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 4)
        });
        var cb = new ComboBox { FontSize = 12 };
        int selIdx = 0;
        for (int i = 0; i < options.Length; i++)
        {
            cb.Items.Add(new ComboBoxItem { Tag = options[i].Val, Content = options[i].Label });
            if (options[i].Val.Equals(current, StringComparison.OrdinalIgnoreCase)) selIdx = i;
        }
        cb.SelectedIndex = selIdx;
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is ComboBoxItem ci && ci.Tag is string v)
                onChanged(v);
        };
        combo = cb;
        sp.Children.Add(cb);
        return sp;
    }
}
