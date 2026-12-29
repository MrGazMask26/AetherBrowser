using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AetherV2.Engine;

namespace AetherV2.UI;

public class TaskManagerRow
{
    public string Icon { get; set; } = "◎";
    public string Name { get; set; } = "";
    public string Detail { get; set; } = "";
    public string StateText { get; set; } = "";
    public string RamText { get; set; } = "—";
    public string CpuText { get; set; } = "—";
    public double RamMb { get; set; }
    public BrowserTab? Tab { get; set; }
}

/// <summary>
/// Built-in Browser Task Manager (Shift+Esc):
/// Shows live RAM & CPU usage of Aether + WebView2 processes and every open tab,
/// with one-click Sleep, Focus, and Close actions.
/// </summary>
public class TaskManagerWindow : Window
{
    private readonly Func<IReadOnlyList<BrowserTab>> _getTabs;
    private readonly Func<BrowserTab?> _getActiveTab;
    private readonly Action<BrowserTab> _focusTab;
    private readonly Action<BrowserTab> _sleepTab;
    private readonly Action<BrowserTab> _closeTab;
    private readonly Action _sleepAllBg;

    private readonly ObservableCollection<TaskManagerRow> _rows = [];
    private readonly ListView _listView;
    private readonly TextBlock _summaryText;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<int, (TimeSpan Cpu, DateTime Stamp)> _prevCpu = [];

    public TaskManagerWindow(
        Func<IReadOnlyList<BrowserTab>> getTabs,
        Func<BrowserTab?> getActiveTab,
        Action<BrowserTab> focusTab,
        Action<BrowserTab> sleepTab,
        Action<BrowserTab> closeTab,
        Action sleepAllBg)
    {
        _getTabs = getTabs;
        _getActiveTab = getActiveTab;
        _focusTab = focusTab;
        _sleepTab = sleepTab;
        _closeTab = closeTab;
        _sleepAllBg = sleepAllBg;

        Title = "Aether Görev Yöneticisi (Shift+Esc)";
        Width = 760;
        Height = 500;
        MinWidth = 600;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(11, 15, 25));
        Foreground = Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };

        // Header
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "◈ Aether Görev Yöneticisi",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        });
        _summaryText = new TextBlock
        {
            Text = "Hesaplanıyor...",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 2, 0, 0)
        };
        titleStack.Children.Add(_summaryText);
        DockPanel.SetDock(titleStack, Dock.Left);
        header.Children.Add(titleStack);

        var sleepAllBtn = MakeActionBtn("◌ Tüm Arka Planları Uyut", "#1E293B", "#E2E8F0");
        sleepAllBtn.Click += (_, _) => { _sleepAllBg(); RefreshSnapshot(); };
        DockPanel.SetDock(sleepAllBtn, Dock.Right);
        header.Children.Add(sleepAllBtn);

        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Footer action bar
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var focusBtn = MakeActionBtn("◎ Sekmeye Git", "#1E293B", "#E2E8F0");
        focusBtn.Click += (_, _) =>
        {
            if (_listView?.SelectedItem is TaskManagerRow r && r.Tab != null)
            {
                _focusTab(r.Tab);
                RefreshSnapshot();
            }
        };
        var sleepBtn = MakeActionBtn("◌ Sekmeyi Uyut", "#312E81", "#E0E7FF");
        sleepBtn.Margin = new Thickness(8, 0, 0, 0);
        sleepBtn.Click += (_, _) =>
        {
            if (_listView?.SelectedItem is TaskManagerRow r && r.Tab != null)
            {
                _sleepTab(r.Tab);
                RefreshSnapshot();
            }
        };
        var closeBtn = MakeActionBtn("✕ Sekmeyi Kapat", "#7F1D1D", "#FEE2E2");
        closeBtn.Margin = new Thickness(8, 0, 0, 0);
        closeBtn.Click += (_, _) =>
        {
            if (_listView?.SelectedItem is TaskManagerRow r && r.Tab != null)
            {
                _closeTab(r.Tab);
                RefreshSnapshot();
            }
        };
        footer.Children.Add(focusBtn);
        footer.Children.Add(sleepBtn);
        footer.Children.Add(closeBtn);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // ListView with dark GridViewColumnHeader & ListViewItem styles (no bright white Aero2 headers or washed-out selection!)
        _listView = new ListView
        {
            ItemsSource = _rows,
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            BorderThickness = new Thickness(1)
        };
        var colHdrStyle = new Style(typeof(GridViewColumnHeader));
        colHdrStyle.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 30, 48))));
        colHdrStyle.Setters.Add(new Setter(ForegroundProperty, new SolidColorBrush(Color.FromRgb(148, 163, 184))));
        colHdrStyle.Setters.Add(new Setter(BorderBrushProperty, new SolidColorBrush(Color.FromRgb(36, 48, 70))));
        colHdrStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        colHdrStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)));
        colHdrStyle.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        colHdrStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Left));

        var itemStyle = new Style(typeof(ListViewItem));
        itemStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(ForegroundProperty, new SolidColorBrush(Color.FromRgb(226, 232, 240))));
        itemStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(4, 5, 4, 5)));
        itemStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        var hoverTrg = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrg.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromArgb(40, 139, 92, 246))));
        var selTrg = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selTrg.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromArgb(72, 139, 92, 246))));
        selTrg.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        itemStyle.Triggers.Add(hoverTrg);
        itemStyle.Triggers.Add(selTrg);
        _listView.ItemContainerStyle = itemStyle;

        var gv = new GridView { ColumnHeaderContainerStyle = colHdrStyle };
        gv.Columns.Add(new GridViewColumn { Header = "", Width = 34, DisplayMemberBinding = new System.Windows.Data.Binding("Icon") });
        gv.Columns.Add(new GridViewColumn { Header = "Görev / Sekme", Width = 285, DisplayMemberBinding = new System.Windows.Data.Binding("Name") });
        gv.Columns.Add(new GridViewColumn { Header = "Alan Adı / Bilgi", Width = 155, DisplayMemberBinding = new System.Windows.Data.Binding("Detail") });
        gv.Columns.Add(new GridViewColumn { Header = "Durum", Width = 95, DisplayMemberBinding = new System.Windows.Data.Binding("StateText") });
        gv.Columns.Add(new GridViewColumn { Header = "RAM", Width = 78, DisplayMemberBinding = new System.Windows.Data.Binding("RamText") });
        gv.Columns.Add(new GridViewColumn { Header = "CPU", Width = 62, DisplayMemberBinding = new System.Windows.Data.Binding("CpuText") });
        _listView.View = gv;
        _listView.MouseDoubleClick += (_, _) =>
        {
            if (_listView.SelectedItem is TaskManagerRow r && r.Tab != null) _focusTab(r.Tab);
        };
        root.Children.Add(_listView);

        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => RefreshSnapshot();
        Loaded += (_, _) => { RefreshSnapshot(); _timer.Start(); };
        Closing += (_, _) => _timer.Stop();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    private static Button MakeActionBtn(string text, string bgHex, string fgHex) => new()
    {
        Content = text,
        Padding = new Thickness(12, 6, 12, 6),
        Background = (Brush)new BrushConverter().ConvertFromString(bgHex)!,
        Foreground = (Brush)new BrushConverter().ConvertFromString(fgHex)!,
        BorderThickness = new Thickness(0),
        FontWeight = FontWeights.SemiBold,
        FontSize = 12,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private double SampleCpuPercent(Process proc)
    {
        try
        {
            var now = DateTime.UtcNow;
            var cpu = proc.TotalProcessorTime;
            if (_prevCpu.TryGetValue(proc.Id, out var prev))
            {
                var dt = (now - prev.Stamp).TotalMilliseconds;
                if (dt > 100)
                {
                    var dc = (cpu - prev.Cpu).TotalMilliseconds;
                    _prevCpu[proc.Id] = (cpu, now);
                    return Math.Clamp((dc / (dt * Environment.ProcessorCount)) * 100.0, 0, 100);
                }
            }
            _prevCpu[proc.Id] = (cpu, now);
        }
        catch { }
        return 0;
    }

    private void RefreshSnapshot()
    {
        try
        {
            var selectedTab = (_listView.SelectedItem as TaskManagerRow)?.Tab;
            var tabs = _getTabs();
            var active = _getActiveTab();
            var newRows = new List<TaskManagerRow>();

            double totalRamMb = 0;

            // 1. Aether Main WPF Process
            using (var me = Process.GetCurrentProcess())
            {
                double mb = me.WorkingSet64 / (1024.0 * 1024.0);
                double cpu = SampleCpuPercent(me);
                totalRamMb += mb;
                newRows.Add(new TaskManagerRow
                {
                    Icon = "→",
                    Name = "Aether v2 Tarayıcı Çekirdeği (WPF)",
                    Detail = $"PID {me.Id}",
                    StateText = "Ana Süreç",
                    RamMb = mb,
                    RamText = $"{mb:0.0} MB",
                    CpuText = $"{cpu:0.0}%"
                });
            }

            // 2. WebView2 Engine Processes (msedgewebview2)
            double wvTotalMb = 0;
            double wvTotalCpu = 0;
            int wvCount = 0;
            try
            {
                foreach (var p in Process.GetProcessesByName("msedgewebview2"))
                {
                    try
                    {
                        wvTotalMb += p.WorkingSet64 / (1024.0 * 1024.0);
                        wvTotalCpu += SampleCpuPercent(p);
                        wvCount++;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            totalRamMb += wvTotalMb;
            newRows.Add(new TaskManagerRow
            {
                Icon = "⌘",
                Name = $"WebView2 Chromium Motoru ({wvCount} süreç)",
                Detail = "GPU + Ağ + Renderer",
                StateText = "Aktif",
                RamMb = wvTotalMb,
                RamText = $"{wvTotalMb:0.0} MB",
                CpuText = $"{wvTotalCpu:0.0}%"
            });

            // 3. Individual Tabs
            int liveCount = tabs.Count(t => !t.IsSleeping);
            int sleepCount = tabs.Count - liveCount;
            double estPerLiveTab = liveCount > 0 ? Math.Max(18, (wvTotalMb * 0.65) / liveCount) : 0;

            foreach (var t in tabs)
            {
                string host = "Yeni Sekme";
                if (t.CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(t.CurrentUrl, UriKind.Absolute, out var u))
                    host = u.Host;
                else if (t.CurrentUrl.Contains("settings.html", StringComparison.OrdinalIgnoreCase))
                    host = "aether://settings";
                else if (t.CurrentUrl.Contains("whatsnew", StringComparison.OrdinalIgnoreCase))
                    host = "aether://whatsnew";

                string state = t.IsSleeping ? "◌ Uyuyor"
                    : t.IsAudible ? "♫ Sesli"
                    : t == active ? "● Aktif"
                    : "Canlı";

                if (t.AutoReloadSeconds > 0) state += $" ↻{t.AutoReloadRemaining}s";

                double estRam = t.IsSleeping ? 0.5 : (t == active ? estPerLiveTab * 1.15 : estPerLiveTab * 0.9);
                newRows.Add(new TaskManagerRow
                {
                    Icon = t.IsSleeping ? "◌" : (t.IsAudible ? "♫" : "◎"),
                    Name = string.IsNullOrWhiteSpace(t.CurrentTitle) ? host : t.CurrentTitle,
                    Detail = host,
                    StateText = state,
                    RamMb = estRam,
                    RamText = t.IsSleeping ? "~0.5 MB" : $"~{estRam:0} MB",
                    CpuText = t.IsSleeping ? "0%" : (t == active || t.IsAudible ? "Aktif" : "Düşük"),
                    Tab = t
                });
            }

            _rows.Clear();
            foreach (var r in newRows) _rows.Add(r);

            if (selectedTab != null)
            {
                var match = _rows.FirstOrDefault(r => r.Tab == selectedTab);
                if (match != null) _listView.SelectedItem = match;
            }

            _summaryText.Text = $"Toplam Bellek: {totalRamMb:0.0} MB  •  {tabs.Count} Sekme ({liveCount} Canlı, {sleepCount} Uykuda)";
        }
        catch { }
    }
}
