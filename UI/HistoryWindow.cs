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
    private string _dateFilter = "all";

    public event Action<string, bool>? OpenUrlRequested;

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

        // Header
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        hdr.Children.Add(new TextBlock { Text = "🕘 Tarama Geçmişi", FontSize = 17, FontWeight = FontWeights.Bold });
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
        var pills = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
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

        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { RefreshList(); _searchBox.Focus(); };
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
