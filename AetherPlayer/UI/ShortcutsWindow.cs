using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// Visual Keybindings &amp; Mouse Controls Studio:
/// Live key recorder ("Tuşa Basın..."), conflict detection, seek-step &amp; mouse action selectors, and 1-click Reset.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    private readonly PlayerSettingsService _settings;
    private readonly Dictionary<string, Button> _keyButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _conflictText;
    private string? _recordingActionId;

    public ShortcutsWindow(Window owner, PlayerSettingsService settings)
    {
        Owner = owner;
        _settings = settings;

        Title = "⌨ Kısayollar & Fare Ayarları — Aether Player";
        Width = 600;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        PreviewKeyDown += OnRecorderKeyDown;

        var outer = new DockPanel { Margin = new Thickness(18) };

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
            Text = "Değiştirmek istediğin kısayolun tuş rozetine tıkla ve yeni tuş kombinasyonuna bas (Esc: İptal).",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 3, 0, 0)
        });
        DockPanel.SetDock(titleStack, Dock.Left);
        hdr.Children.Add(titleStack);

        var resetBtn = new Button
        {
            Content = "↺ Varsayılanlara Sıfırla",
            Style = (Style)Application.Current.Resources["PillBtn"],
            VerticalAlignment = VerticalAlignment.Center
        };
        resetBtn.Click += (_, _) =>
        {
            _recordingActionId = null;
            _settings.ResetDefaults();
            RefreshAllButtons();
            _conflictText!.Text = "✓ Tüm kısayollar ve fare ayarları varsayılana sıfırlandı.";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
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

        var dblBox = MakeLabeledCombo("Çift Tık Eylemi",
            [("fullscreen", "Tam Ekran"), ("play_pause", "Oynat / Duraklat")],
            _settings.Data.DoubleClickAction,
            v => { _settings.Data.DoubleClickAction = v; _settings.Save(); }, out var dblCb);
        var wheelBox = MakeLabeledCombo("Fare Tekerleği",
            [("volume", "Ses Seviyesi"), ("seek", "Zaman Çizelgesi Sar")],
            _settings.Data.WheelAction,
            v => { _settings.Data.WheelAction = v; _settings.Save(); }, out var wheelCb);
        var seekBox = MakeLabeledCombo("Kısa Sarma Süresi",
            [("3", "±3 saniye"), ("5", "±5 saniye"), ("10", "±10 saniye")],
            _settings.Data.ShortSeekSeconds.ToString(),
            v => { if (int.TryParse(v, out var s)) { _settings.Data.ShortSeekSeconds = s; _settings.Save(); } }, out var seekCb);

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
            Margin = new Thickness(0, 10, 0, 0),
            Cursor = Cursors.Hand
        };
        autoSkipChk.Checked += (_, _) => { _settings.Data.AutoSkipIntro = true; _settings.Save(); };
        autoSkipChk.Unchecked += (_, _) => { _settings.Data.AutoSkipIntro = false; _settings.Save(); };

        resetBtn.Click += (_, _) =>
        {
            dblCb.SelectedIndex = 0;
            wheelCb.SelectedIndex = 0;
            seekCb.SelectedIndex = 1;
            autoSkipChk.IsChecked = false;
        };

        var mouseStack = new StackPanel();
        mouseStack.Children.Add(mouseGrid);
        mouseStack.Children.Add(autoSkipChk);
        mouseCard.Child = mouseStack;
        DockPanel.SetDock(mouseCard, Dock.Top);
        outer.Children.Add(mouseCard);

        // Status / Conflict Banner
        _conflictText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(2, 0, 2, 8),
            Text = "Değişiklikler anında kaydedilir ve uygulanır."
        };
        DockPanel.SetDock(_conflictText, Dock.Top);
        outer.Children.Add(_conflictText);

        // Scrollable Keybindings List
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listPanel = new StackPanel();
        foreach (var def in PlayerSettingsService.Definitions)
        {
            var actionId = def.ActionId;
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
            var lbl = new TextBlock
            {
                Text = def.Label,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(lbl, Dock.Left);

            var keyBtn = new Button
            {
                Style = (Style)Application.Current.Resources["PillBtn"],
                MinWidth = 128,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Content = PlayerSettingsService.PrettyCombo(_settings.GetCombo(actionId)),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            keyBtn.Click += (_, _) => BeginRecording(actionId);
            _keyButtons[actionId] = keyBtn;
            DockPanel.SetDock(keyBtn, Dock.Right);

            row.Children.Add(keyBtn);
            row.Children.Add(lbl);
            rowBorder.Child = row;
            listPanel.Children.Add(rowBorder);
        }
        scroll.Content = listPanel;
        outer.Children.Add(scroll);
        Content = outer;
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
    }

    private void OnRecorderKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_recordingActionId == null)
        {
            if (key == Key.Escape) { e.Handled = true; Close(); }
            return;
        }
        e.Handled = true;
        if (key == Key.Escape)
        {
            var id = _recordingActionId;
            _recordingActionId = null;
            RefreshAllButtons();
            _conflictText.Text = "Kayıt iptal edildi.";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            return;
        }

        var combo = PlayerSettingsService.FormatKeyCombo(Keyboard.Modifiers, key);
        if (string.IsNullOrEmpty(combo)) return;

        // Check conflict with another action
        var conflict = _settings.Data.Shortcuts
            .FirstOrDefault(kv => !kv.Key.Equals(_recordingActionId, StringComparison.OrdinalIgnoreCase)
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
            _conflictText.Text = $"✓ Kaydedildi: {PlayerSettingsService.PrettyCombo(combo)}";
            _conflictText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
        }
    }

    private void RefreshAllButtons()
    {
        foreach (var kv in _keyButtons)
        {
            kv.Value.Content = PlayerSettingsService.PrettyCombo(_settings.GetCombo(kv.Key));
            kv.Value.BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        }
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
        var cb = new ComboBox
        {
            FontSize = 12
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
        combo = cb;
        sp.Children.Add(cb);
        return sp;
    }
}
