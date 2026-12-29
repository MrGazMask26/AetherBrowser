using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

public class HistoryWindow : Window
{
    private readonly TextBox _searchBox;
    private readonly ListBox _list;
    private readonly TextBlock _countLbl;
    private readonly DockPanel _pillsBar;
    private readonly Button _tabHistoryBtn;
    private readonly Button _tabSessionsBtn;
    private readonly ScrollViewer _sessionsScroll;
    private readonly StackPanel _sessionsPanel;
    private string _dateFilter = "all";
    private bool _showingSessions;

    public event Action<string, bool>? OpenUrlRequested;
    public event Action<SessionSnapshot>? RestoreSessionRequested;

    public HistoryWindow()
    {
        Title = "Aether — Tarama Geçmişi (Ctrl+H)";
        Width = 860;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["BgBrush"];
        Foreground = Brushes.White;

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Header with History / Saved Sessions tabs
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var clearBtn = new Button { Content = "🧹 Tümünü Temizle", Style = (Style)Application.Current.Resources["PillButton"] };
        DockPanel.SetDock(clearBtn, Dock.Right);
        clearBtn.Click += (_, _) =>
        {
            if (MessageBox.Show("Tüm tarama geçmişi silinsin mi?", "Geçmişi Temizle", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                App.History.ClearRange("all");
                RefreshList();
            }
        };
        hdr.Children.Add(clearBtn);

        var titleTabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _tabHistoryBtn = new Button
        {
            Content = "🕘 Tarama Geçmişi",
            Style = (Style)Application.Current.Resources["PillButton"],
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 6, 0)
        };
        _tabSessionsBtn = new Button
        {
            Content = "🗂 Önceki Oturumlar (Kurtarma)",
            Style = (Style)Application.Current.Resources["PillButton"],
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 6, 12, 6)
        };
        _tabHistoryBtn.Click += (_, _) => SwitchView(showSessions: false);
        _tabSessionsBtn.Click += (_, _) => SwitchView(showSessions: true);
        titleTabs.Children.Add(_tabHistoryBtn);
        titleTabs.Children.Add(_tabSessionsBtn);
        hdr.Children.Add(titleTabs);
        Grid.SetRow(hdr, 0);
        root.Children.Add(hdr);

        // Search box
        _searchBox = new TextBox
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 10)
        };
        _searchBox.TextChanged += (_, _) => RefreshList();
        Grid.SetRow(_searchBox, 1);
        root.Children.Add(_searchBox);

        // Date pills
        _pillsBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var pills = _pillsBar;
        var pillStack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, label) in new[] { ("all", "Tümü"), ("today", "Bugün"), ("yesterday", "Dün"), ("week", "Son 7 Gün"), ("month", "Son 30 Gün") })
        {
            var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 0) };
            var k = key;
            b.Click += (_, _) => { _dateFilter = k; RefreshList(); };
            pillStack.Children.Add(b);
        }
        pills.Children.Add(pillStack);
        _countLbl = new TextBlock { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(_countLbl, Dock.Right);
        pills.Children.Add(_countLbl);
        Grid.SetRow(pills, 2);
        root.Children.Add(pills);

        // Results list
        _list = new ListBox
        {
            Background = (Brush)Application.Current.Resources["SurfaceBrush"],
            Foreground = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            FontSize = 12.5
        };
        _list.MouseDoubleClick += (_, _) => OpenSelected(true);
        _list.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                var dep = e.OriginalSource as DependencyObject;
                while (dep != null && dep is not ListBoxItem) dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
                if (dep is ListBoxItem li && li.Tag is HistoryEntry he)
                {
                    OpenUrlRequested?.Invoke(he.Url, true);
                    e.Handled = true;
                }
            }
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) OpenSelected(true);
            else if (e.Key == Key.Delete && _list.SelectedItem is ListBoxItem li && li.Tag is HistoryEntry he)
            {
                App.History.DeleteEntry(he.Id);
                RefreshList();
            }
        };
        Grid.SetRow(_list, 3);
        root.Children.Add(_list);

        // Saved Session Snapshots Recovery View
        _sessionsPanel = new StackPanel();
        _sessionsScroll = new ScrollViewer
        {
            Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _sessionsPanel
        };
        Grid.SetRow(_sessionsScroll, 3);
        root.Children.Add(_sessionsScroll);

        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { SwitchView(false); _searchBox.Focus(); };
    }

    private void SwitchView(bool showSessions)
    {
        _showingSessions = showSessions;
        _searchBox.Visibility = showSessions ? Visibility.Collapsed : Visibility.Visible;
        _pillsBar.Visibility = showSessions ? Visibility.Collapsed : Visibility.Visible;
        _list.Visibility = showSessions ? Visibility.Collapsed : Visibility.Visible;
        _sessionsScroll.Visibility = showSessions ? Visibility.Visible : Visibility.Collapsed;

        var accent = (Brush)Application.Current.Resources["Accent1Brush"];
        var surface = (Brush)Application.Current.Resources["SurfaceBrush"];
        _tabHistoryBtn.Background = showSessions ? surface : accent;
        _tabSessionsBtn.Background = showSessions ? accent : surface;

        if (showSessions) RefreshSessionsList();
        else RefreshList();
    }

    private void RefreshSessionsList()
    {
        _sessionsPanel.Children.Clear();
        var snaps = App.Settings.LoadSessionSnapshots();
        if (snaps.Count == 0)
        {
            _sessionsPanel.Children.Add(new TextBlock
            {
                Text = "Henüz kaydedilmiş geçmiş oturum yedeği yok. Sekmeler açıkken tarayıcı otomatik olarak oturum yedeği alır.",
                Foreground = Brushes.Gray,
                FontSize = 13,
                Margin = new Thickness(8, 24, 8, 8),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var snap in snaps)
        {
            var s = snap;
            var dt = DateTimeOffset.FromUnixTimeSeconds(s.SavedAtUnix).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            var card = new Border
            {
                Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var stack = new StackPanel();

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var delBtn = new Button
            {
                Content = "🗑",
                ToolTip = "Bu oturum yedeğini sil",
                Style = (Style)Application.Current.Resources["PillButton"],
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(6, 0, 0, 0)
            };
            delBtn.Click += (_, _) => { App.Settings.DeleteSessionSnapshot(s.Id); RefreshSessionsList(); };
            DockPanel.SetDock(delBtn, Dock.Right);
            top.Children.Add(delBtn);

            var restoreBtn = new Button
            {
                Content = $"🔄 {s.Tabs.Count} Sekmeyi Geri Yükle",
                Style = (Style)Application.Current.Resources["PillButton"],
                Background = (Brush)Application.Current.Resources["Accent1Brush"],
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(12, 4, 12, 4)
            };
            restoreBtn.Click += (_, _) =>
            {
                RestoreSessionRequested?.Invoke(s);
                Close();
            };
            DockPanel.SetDock(restoreBtn, Dock.Right);
            top.Children.Add(restoreBtn);

            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            meta.Children.Add(new TextBlock
            {
                Text = $"{s.Reason}  •  v{s.AppVersion}  •  {s.Tabs.Count} sekme",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            });
            meta.Children.Add(new TextBlock
            {
                Text = dt,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 11
            });
            top.Children.Add(meta);
            stack.Children.Add(top);

            var previewList = new StackPanel { Margin = new Thickness(2, 2, 0, 0) };
            foreach (var tab in s.Tabs.Take(5))
            {
                var tUrl = tab.Url;
                var tBtn = new Button
                {
                    Content = $"• {(string.IsNullOrWhiteSpace(tab.Title) ? tUrl : tab.Title)}",
                    ToolTip = tUrl,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    FontSize = 11.5,
                    Padding = new Thickness(2, 1, 2, 1),
                    Cursor = Cursors.Hand
                };
                tBtn.Click += (_, _) => OpenUrlRequested?.Invoke(tUrl, true);
                previewList.Children.Add(tBtn);
            }
            if (s.Tabs.Count > 5)
            {
                previewList.Children.Add(new TextBlock
                {
                    Text = $"   +{s.Tabs.Count - 5} sekme daha...",
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            stack.Children.Add(previewList);
            card.Child = stack;
            _sessionsPanel.Children.Add(card);
        }
    }

    public void RefreshList()
    {
        var items = App.History.Search(_searchBox.Text, _dateFilter, 400);
        _list.Items.Clear();
        foreach (var h in items)
        {
            var shortUrl = h.Url.Replace("https://", "").Replace("http://", "");
            if (shortUrl.Length > 72) shortUrl = shortUrl[..69] + "...";
            var li = new ListBoxItem
            {
                Content = $"{h.VisitedAt:dd.MM HH:mm}   •   {h.Title}   —   {shortUrl}",
                Tag = h,
                Padding = new Thickness(8, 5, 8, 5)
            };
            var ctx = new ContextMenu();
            var mNew = new MenuItem { Header = "🌐 Yeni Sekmede Aç" };
            mNew.Click += (_, _) => { OpenUrlRequested?.Invoke(h.Url, true); Close(); };
            var mCur = new MenuItem { Header = "↗ Aktif Sekmede Aç" };
            mCur.Click += (_, _) => { OpenUrlRequested?.Invoke(h.Url, false); Close(); };
            var mCopy = new MenuItem { Header = "📋 Adresi Kopyala" };
            mCopy.Click += (_, _) => Clipboard.SetText(h.Url);
            var mDel = new MenuItem { Header = "🗑 Bu Kaydı Sil" };
            mDel.Click += (_, _) => { App.History.DeleteEntry(h.Id); RefreshList(); };
            var mDom = new MenuItem { Header = $"🧹 '{h.Domain}' Geçmişini Sil" };
            mDom.Click += (_, _) => { App.History.DeleteDomain(h.Domain); RefreshList(); };
            ctx.Items.Add(mNew); ctx.Items.Add(mCur); ctx.Items.Add(new Separator());
            ctx.Items.Add(mCopy); ctx.Items.Add(new Separator());
            ctx.Items.Add(mDel); ctx.Items.Add(mDom);
            li.ContextMenu = ctx;
            _list.Items.Add(li);
        }
        _countLbl.Text = $"{items.Count} kayıt";
    }

    private void OpenSelected(bool newTab)
    {
        if (_list.SelectedItem is ListBoxItem li && li.Tag is HistoryEntry he)
        {
            OpenUrlRequested?.Invoke(he.Url, newTab);
            Close();
        }
    }
}
