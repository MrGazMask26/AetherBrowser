using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Dedicated Ecosystem System &amp; Diagnostics Log Center (completely separated from Media Center).
/// Unifies:
/// 1. Live Aether Browser Activity &amp; Debug Stream (App.ActivityLog) with category + text filters
/// 2. Aether Folio diagnostic log (%LOCALAPPDATA%\AetherV2\profile_data\folio.log)
/// 3. Aether Pulse diagnostic &amp; startup-timing log (%LOCALAPPDATA%\AetherPulseData\pulse.log)
/// 4. Crash logs (Browser + Pulse crash.log)
/// </summary>
public sealed class DiagnosticsLogWindow : Window
{
    private readonly ListBox _browserLogList;
    private readonly TextBox _searchBox;
    private readonly WrapPanel _filterRow;
    private readonly TextBlock _liveCountText;
    private readonly TextBox _folioLogBox;
    private readonly TextBox _pulseLogBox;
    private readonly TextBox _crashLogBox;
    private string _activeFilter = "ALL";

    private static string BrowserProfileDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherV2", "profile_data");

    private static string PulseDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherPulseData");

    public DiagnosticsLogWindow()
    {
        Title = "Aether — Sistem & Tanı Günlüğü Merkezi";
        Width = 860;
        Height = 580;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResBrush("BgBrush", "#09090D");
        Foreground = ResBrush("TextPrimaryBrush", "#F1F5F9");

        PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { Close(); ke.Handled = true; }
        };

        var root = new DockPanel { Margin = new Thickness(14) };

        // Top Header Bar
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(header, Dock.Top);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "Sistem & Tanı Günlüğü Merkezi",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResBrush("TextPrimaryBrush", "#F8FAFC")
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = "Aether Browser • Aether Folio • Aether Pulse • Çökme Kayıtları",
            FontSize = 11.5,
            Foreground = ResBrush("TextMutedBrush", "#94A3B8"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        header.Children.Add(titleStack);

        _liveCountText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = ResBrush("AccentBrightBrush", "#C084FC"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        DockPanel.SetDock(_liveCountText, Dock.Right);
        header.Children.Add(_liveCountText);
        root.Children.Add(header);

        // Main Ecosystem TabControl
        var tabs = new TabControl
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ResBrush("TextPrimaryBrush", "#E2E8F0")
        };

        // ── TAB 1: Live Aether Browser Activity Log ──
        var browserDock = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };

        var controlsRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(controlsRow, Dock.Top);

        var actionsPanel = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actionsPanel, Dock.Right);

        var copyBtn = MakePillBtn("▤ Kopyala", () =>
        {
            try
            {
                var txt = App.ActivityLog.ExportToText();
                if (!string.IsNullOrEmpty(txt)) Clipboard.SetText(txt);
            }
            catch { }
        });
        var exportBtn = MakePillBtn("↓ Kaydet (.log)", () =>
        {
            var sd = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"Aether_Browser_{DateTime.Now:yyyyMMdd_HHmm}.log",
                Filter = "Log Dosyası|*.log|Metin|*.txt"
            };
            if (sd.ShowDialog(this) == true)
            {
                File.WriteAllText(sd.FileName, App.ActivityLog.ExportToText(), Encoding.UTF8);
                App.ActivityLog.Log("UI", "SUCCESS", $"Tanı günlüğü dışa aktarıldı: {sd.FileName}");
            }
        });
        var clearBtn = MakePillBtn("◌ Temizle", () =>
        {
            App.ActivityLog.Clear();
            _browserLogList!.Items.Clear();
            UpdateCountBadge();
        });
        actionsPanel.Children.Add(copyBtn);
        actionsPanel.Children.Add(exportBtn);
        actionsPanel.Children.Add(clearBtn);
        controlsRow.Children.Add(actionsPanel);

        _filterRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (lbl, tag) in new (string, string)[]
        {
            ("Tümü", "ALL"), ("Medya", "MEDIA"), ("Nav", "NAV"),
            ("Sekme", "TAB"), ("Kalkan", "SHIELD"), ("Hata", "ERR")
        })
        {
            var t = tag;
            var fb = MakePillBtn(lbl, () =>
            {
                _activeFilter = t;
                HighlightFilters();
                ReloadBrowserLog();
            });
            fb.Tag = t;
            fb.Padding = new Thickness(9, 3, 9, 3);
            _filterRow.Children.Add(fb);
        }
        controlsRow.Children.Add(_filterRow);
        browserDock.Children.Add(controlsRow);

        // Search input
        var searchWrap = new Border
        {
            Background = ResBrush("SurfaceBrush", "#12121A"),
            BorderBrush = ResBrush("LineBrush", "#28FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(searchWrap, Dock.Top);
        _searchBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ResBrush("TextPrimaryBrush", "#F1F5F9"),
            CaretBrush = ResBrush("AccentBrightBrush", "#C084FC"),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 12,
            ToolTip = "Günlük satırlarında anlık ara..."
        };
        var searchGrid = new Grid();
        var searchHint = new TextBlock
        {
            Text = "⌕ Günlük kayıtlarında ara...",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11.5,
            Margin = new Thickness(11, 7, 0, 0),
            IsHitTestVisible = false
        };
        _searchBox.TextChanged += (_, _) =>
        {
            searchHint.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ReloadBrowserLog();
        };
        searchGrid.Children.Add(_searchBox);
        searchGrid.Children.Add(searchHint);
        searchWrap.Child = searchGrid;
        browserDock.Children.Add(searchWrap);

        _browserLogList = new ListBox
        {
            Background = ResBrush("SurfaceBrush", "#0D0D14"),
            BorderBrush = ResBrush("LineBrush", "#26FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_browserLogList, ScrollBarVisibility.Disabled);
        browserDock.Children.Add(_browserLogList);

        tabs.Items.Add(MakeTabItem("◎ Tarayıcı Canlı Logu", browserDock));

        // ── TAB 2: Aether Folio (folio.log) ──
        var folioPath = FolioLogger.LogPath;
        tabs.Items.Add(MakeTabItem("▤ Aether Folio", BuildFileLogTab(folioPath, out _folioLogBox)));

        // ── TAB 3: Aether Pulse (pulse.log) ──
        var pulsePath = Path.Combine(PulseDataDir, "pulse.log");
        tabs.Items.Add(MakeTabItem("▸ Aether Pulse", BuildFileLogTab(pulsePath, out _pulseLogBox)));

        // ── TAB 4: Crash Logs (Browser + Pulse) ──
        tabs.Items.Add(MakeTabItem("! Çökme Kayıtları", BuildCrashLogTab(out _crashLogBox)));

        root.Children.Add(tabs);
        Content = root;

        HighlightFilters();
        ReloadBrowserLog();
        LoadFileTail(folioPath, _folioLogBox);
        LoadFileTail(pulsePath, _pulseLogBox);
        ReloadCrashLogs();

        App.ActivityLog.EntryAdded += OnEntryAdded;
        Closed += (_, _) => App.ActivityLog.EntryAdded -= OnEntryAdded;
    }

    private UIElement BuildFileLogTab(string filePath, out TextBox viewer)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(bar, Dock.Top);

        var pathLbl = new TextBlock
        {
            Text = filePath,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Foreground = ResBrush("TextMutedBrush", "#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var tb = MakeLogViewerTextBox();
        viewer = tb;

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);
        btns.Children.Add(MakePillBtn("↻ Yenile", () => LoadFileTail(filePath, tb)));
        btns.Children.Add(MakePillBtn("▤ Klasörde Aç", () => OpenInExplorer(filePath)));
        btns.Children.Add(MakePillBtn("▤ Kopyala", () => { try { if (!string.IsNullOrEmpty(tb.Text)) Clipboard.SetText(tb.Text); } catch { } }));
        btns.Children.Add(MakePillBtn("◌ Temizle", () =>
        {
            try { if (File.Exists(filePath)) File.WriteAllText(filePath, "", Encoding.UTF8); } catch { }
            LoadFileTail(filePath, tb);
        }));

        bar.Children.Add(btns);
        bar.Children.Add(pathLbl);
        dock.Children.Add(bar);
        dock.Children.Add(tb);
        return dock;
    }

    private UIElement BuildCrashLogTab(out TextBox viewer)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(bar, Dock.Top);

        var tb = MakeLogViewerTextBox();
        viewer = tb;

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);
        btns.Children.Add(MakePillBtn("↻ Yenile", ReloadCrashLogs));
        btns.Children.Add(MakePillBtn("▤ Browser Klasörü", () => OpenInExplorer(Path.Combine(BrowserProfileDir, "crash.log"))));
        btns.Children.Add(MakePillBtn("▤ Pulse Klasörü", () => OpenInExplorer(Path.Combine(PulseDataDir, "crash.log"))));
        btns.Children.Add(MakePillBtn("◌ Temizle", () =>
        {
            foreach (var p in new[] { Path.Combine(BrowserProfileDir, "crash.log"), Path.Combine(PulseDataDir, "crash.log") })
            {
                try { if (File.Exists(p)) File.WriteAllText(p, "", Encoding.UTF8); } catch { }
            }
            ReloadCrashLogs();
        }));

        bar.Children.Add(btns);
        bar.Children.Add(new TextBlock
        {
            Text = "Aether Browser & Aether Pulse çökme kayıtları (boşsa her şey sorunsuz demektir)",
            FontSize = 11.5,
            Foreground = ResBrush("TextMutedBrush", "#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center
        });
        dock.Children.Add(bar);
        dock.Children.Add(tb);
        return dock;
    }

    private void ReloadCrashLogs()
    {
        var sb = new StringBuilder();
        var browserCrash = Path.Combine(BrowserProfileDir, "crash.log");
        var pulseCrash = Path.Combine(PulseDataDir, "crash.log");

        void AppendCrash(string title, string path)
        {
            sb.AppendLine($"=== {title} ({path}) ===");
            try
            {
                if (File.Exists(path))
                {
                    var txt = File.ReadAllText(path, Encoding.UTF8).Trim();
                    sb.AppendLine(string.IsNullOrEmpty(txt) ? "✓ Çökme kaydı yok." : TailText(txt, 16000));
                }
                else sb.AppendLine("✓ Çökme kaydı yok.");
            }
            catch (Exception ex) { sb.AppendLine($"Okunamadı: {ex.Message}"); }
            sb.AppendLine();
        }

        AppendCrash("Aether Browser", browserCrash);
        AppendCrash("Aether Pulse", pulseCrash);
        _crashLogBox.Text = sb.ToString();
        _crashLogBox.ScrollToEnd();
    }

    private static void LoadFileTail(string path, TextBox target)
    {
        try
        {
            if (!File.Exists(path))
            {
                target.Text = $"Henüz günlük dosyası oluşturulmamış:\n{path}";
                return;
            }
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var raw = sr.ReadToEnd();
            target.Text = string.IsNullOrWhiteSpace(raw) ? "(Günlük boş)" : TailText(raw, 28000);
            target.ScrollToEnd();
        }
        catch (Exception ex)
        {
            target.Text = $"Günlük okunamadı: {ex.Message}";
        }
    }

    private static string TailText(string raw, int maxChars) =>
        raw.Length <= maxChars ? raw : "... (önceki kayıtlar kısaltıldı)\n" + raw[^maxChars..];

    private static void OpenInExplorer(string filePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (File.Exists(filePath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
            else if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void OnEntryAdded(ActivityLogEntry entry) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (MatchesCurrentFilter(entry))
                AppendBrowserLogItem(entry);
            UpdateCountBadge();
        });

    private bool MatchesCurrentFilter(ActivityLogEntry entry)
    {
        if (_activeFilter != "ALL")
        {
            bool match = _activeFilter == "ERR"
                ? (entry.Level is "ERROR" or "WARN" || entry.Category == "ERR")
                : string.Equals(entry.Category, _activeFilter, StringComparison.OrdinalIgnoreCase);
            if (!match) return false;
        }
        var q = (_searchBox?.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(q))
        {
            return entry.Message.Contains(q, StringComparison.OrdinalIgnoreCase)
                || entry.Category.Contains(q, StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private void ReloadBrowserLog()
    {
        _browserLogList.Items.Clear();
        foreach (var entry in App.ActivityLog.Snapshot(_activeFilter))
        {
            if (MatchesCurrentFilter(entry))
                AppendBrowserLogItem(entry);
        }
        UpdateCountBadge();
    }

    private void AppendBrowserLogItem(ActivityLogEntry entry)
    {
        var colorHex = entry.Level switch
        {
            "SUCCESS" => "#4ADE80",
            "WARN" => "#FBBF24",
            "ERROR" => "#F87171",
            _ => "#93C5FD"
        };
        var catColor = entry.Category switch
        {
            "MEDIA" or "DL" => "#C084FC",
            "SHIELD" or "PRIVACY" => "#34D399",
            "ERR" => "#F87171",
            "TAB" or "NAV" => "#38BDF8",
            _ => "#FBBF24"
        };
        var tb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            FontFamily = new FontFamily("Cascadia Code, Consolas, Segoe UI")
        };
        tb.Inlines.Add(new Run($"[{entry.Time}] ") { Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B")) });
        tb.Inlines.Add(new Run($"[{entry.Category}] ") { Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(catColor)), FontWeight = FontWeights.Bold });
        tb.Inlines.Add(new Run(entry.Message) { Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex == "#F87171" ? "#FCA5A5" : "#E2E8F0")) });
        _browserLogList.Items.Add(tb);
        while (_browserLogList.Items.Count > 500) _browserLogList.Items.RemoveAt(0);
        _browserLogList.ScrollIntoView(tb);
    }

    private void UpdateCountBadge()
    {
        _liveCountText.Text = $"● {_browserLogList.Items.Count} canlı kayıt";
    }

    private void HighlightFilters()
    {
        var accent = ResBrush("AccentBrightBrush", "#C084FC");
        var line = ResBrush("LineBrush", "#28FFFFFF");
        foreach (var child in _filterRow.Children)
        {
            if (child is Button b && b.Tag is string tag)
            {
                bool on = string.Equals(tag, _activeFilter, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = on ? accent : line;
                b.BorderThickness = new Thickness(on ? 1.3 : 1);
                b.Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }
        }
    }

    private static TextBox MakeLogViewerTextBox() => new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
        FontSize = 11.5,
        Background = ResBrush("SurfaceBrush", "#0D0D14"),
        Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
        BorderBrush = ResBrush("LineBrush", "#26FFFFFF"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10)
    };

    private static TabItem MakeTabItem(string header, UIElement content) => new()
    {
        Header = header,
        Content = content,
        Padding = new Thickness(12, 6, 12, 6),
        FontSize = 12,
        FontWeight = FontWeights.SemiBold
    };

    private static Button MakePillBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 5, 0),
            FontSize = 11.5,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        if (Application.Current.TryFindResource("PillButton") is Style st)
            b.Style = st;
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Brush ResBrush(string key, string fallbackHex)
    {
        if (Application.Current.TryFindResource(key) is Brush b) return b;
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
    }
}
