using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AetherV2.UI;

public record PaletteItem(string Icon, string Title, string Subtitle, string Category, Action Execute);

/// <summary>
/// Brave/Arc/Opera-style Quick Command, Tab, Bookmark &amp; History Search Palette (Ctrl+K).
/// </summary>
public class CommandPaletteWindow : Window
{
    private readonly List<PaletteItem> _allItems;
    private readonly TextBox _searchBox;
    private readonly ListBox _list;
    private bool _isClosing;
    public bool ClosedByDeactivate { get; private set; }

    public CommandPaletteWindow(List<PaletteItem> items)
    {
        _allItems = items;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 600;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["SurfaceBrush"];
        Foreground = Brushes.White;

        var outer = new Border
        {
            BorderBrush = (Brush)Application.Current.Resources["AccentBrightBrush"],
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(12)
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _searchBox = new TextBox
        {
            Background = (Brush)Application.Current.Resources["BgBrush"],
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = (Brush)Application.Current.Resources["LineBrush"],
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _searchBox.TextChanged += (_, _) => Filter(_searchBox.Text);
        _searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _list is { Items.Count: > 0 })
            {
                _list.SelectedIndex = (_list.SelectedIndex + 1) % _list.Items.Count;
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _list is { Items.Count: > 0 })
            {
                _list.SelectedIndex = (_list.SelectedIndex - 1 + _list.Items.Count) % _list.Items.Count;
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                RunSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseSafely(restoreOwner: true);
                e.Handled = true;
            }
        };
        Grid.SetRow(_searchBox, 0);
        grid.Children.Add(_searchBox);

        _list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            FontSize = 12.5
        };
        _list.MouseLeftButtonUp += (_, _) => RunSelected();
        Grid.SetRow(_list, 1);
        grid.Children.Add(_list);

        var hint = new TextBlock
        {
            Text = "◈ Açık sekmeler, komutlar, yer imleri ve geçmişte ara • Enter: Çalıştır • ESC: Kapat",
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7C8599")),
            FontSize = 11,
            Margin = new Thickness(4, 6, 0, 0)
        };
        Grid.SetRow(hint, 2);
        grid.Children.Add(hint);

        outer.Child = grid;
        Content = outer;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseSafely(restoreOwner: true);
                e.Handled = true;
            }
        };
        Deactivated += (_, _) =>
        {
            if (_isClosing) return;
            ClosedByDeactivate = true;
            CloseSafely(restoreOwner: false);
        };
        Loaded += (_, _) => { Filter(""); _searchBox.Focus(); };
    }

    private void CloseSafely(bool restoreOwner)
    {
        if (_isClosing) return;
        _isClosing = true;
        try
        {
            if (restoreOwner && Owner != null && Owner.IsVisible && Owner.WindowState != WindowState.Minimized)
                Owner.Activate();
        }
        catch { }
        try { Close(); } catch { }
    }

    private void Filter(string query)
    {
        var tokens = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _list.Items.Clear();
        foreach (var it in _allItems)
        {
            var hay = $"{it.Title} {it.Subtitle} {it.Category}";
            if (tokens.All(t => hay.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                var txt = $"{it.Icon}  {it.Title}" + (string.IsNullOrEmpty(it.Subtitle) ? "" : $"   —   {it.Subtitle}");
                if (txt.Length > 92) txt = txt[..89] + "…";
                var fg = it.Category switch
                {
                    "action" => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C084FC")),
                    "tab" => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#38BDF8")),
                    "bookmark" => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDE68A")),
                    _ => Brushes.White
                };
                _list.Items.Add(new ListBoxItem { Content = txt, Tag = it, Foreground = fg });
                if (_list.Items.Count >= 18) break;
            }
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void RunSelected()
    {
        if (_list.SelectedItem is ListBoxItem li && li.Tag is PaletteItem pi)
        {
            CloseSafely(restoreOwner: true);
            pi.Execute();
        }
    }
}
