using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Built-in Clipboard History & Quick Paste Vault (Ctrl+Shift+V).
/// </summary>
public class ClipboardHistoryWindow : Window
{
    private readonly ClipboardHistoryService _service;
    private readonly Action<string> _onPasteText;
    private readonly TextBox _searchBox;
    private readonly StackPanel _listPanel;

    public ClipboardHistoryWindow(ClipboardHistoryService service, Action<string> onPasteText)
    {
        _service = service;
        _onPasteText = onPasteText;

        Title = "Aether Pano Geçmişi (Ctrl+Shift+V)";
        Width = 520;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(11, 15, 25));
        Foreground = Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };

        // Header
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock
        {
            Text = "📋 Pano Geçmişi & Hızlı Yapıştır",
            FontSize = 16.5,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        });
        var clearBtn = MakeBtn("🧹 Sabitsizleri Temizle", "#1E293B", "#CBD5E1");
        clearBtn.Click += (_, _) => { _service.ClearUnpinned(); RebuildList(); };
        DockPanel.SetDock(clearBtn, Dock.Right);
        header.Children.Add(clearBtn);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Search
        _searchBox = new TextBox
        {
            Height = 34,
            Padding = new Thickness(10, 6, 10, 6),
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
            BorderThickness = new Thickness(1),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 10)
        };
        _searchBox.TextChanged += (_, _) => RebuildList();
        DockPanel.SetDock(_searchBox, Dock.Top);
        root.Children.Add(_searchBox);

        // List
        _listPanel = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = _listPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        root.Children.Add(scroll);

        Content = root;

        Loaded += (_, _) => { RebuildList(); _searchBox.Focus(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static Button MakeBtn(string text, string bg, string fg) => new()
    {
        Content = text,
        Padding = new Thickness(9, 4, 9, 4),
        Background = (Brush)new BrushConverter().ConvertFromString(bg)!,
        Foreground = (Brush)new BrushConverter().ConvertFromString(fg)!,
        BorderThickness = new Thickness(0),
        FontSize = 11.5,
        Cursor = Cursors.Hand
    };

    private void RebuildList()
    {
        _listPanel.Children.Clear();
        var q = (_searchBox.Text ?? "").Trim();
        var items = _service.Items
            .Where(x => string.IsNullOrEmpty(q) || x.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (items.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(q)
                    ? "Henüz kopyalanmış metin yok. Herhangi bir metni kopyaladığında burada görünür."
                    : "Aramayla eşleşen pano kaydı bulunamadı.",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 16, 4, 0)
            });
            return;
        }

        foreach (var item in items)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(item.Pinned ? Color.FromRgb(23, 30, 54) : Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(item.Pinned ? Color.FromRgb(99, 102, 241) : Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 7)
            };

            var stack = new StackPanel();
            var preview = item.Text.Replace("\r", " ").Replace("\n", " ");
            if (preview.Length > 180) preview = preview[..180] + "…";

            stack.Children.Add(new TextBlock
            {
                Text = preview,
                Foreground = Brushes.White,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });

            var bar = new DockPanel();
            bar.Children.Add(new TextBlock
            {
                Text = (item.Pinned ? "📌 Sabitli • " : "") + item.CopiedAt,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var pasteBtn = MakeBtn("📋 Yapıştır", "#10B981", "#052E16");
            pasteBtn.FontWeight = FontWeights.Bold;
            pasteBtn.Click += (_, _) =>
            {
                try { Clipboard.SetText(item.Text); } catch { }
                _onPasteText(item.Text);
                Close();
            };
            var pinBtn = MakeBtn(item.Pinned ? "📌 Kaldır" : "📌 Sabitle", "#1E293B", "#E2E8F0");
            pinBtn.Margin = new Thickness(6, 0, 0, 0);
            pinBtn.Click += (_, _) => { _service.TogglePin(item.Id); RebuildList(); };

            var delBtn = MakeBtn("🗑", "#3F1D2B", "#FCA5A5");
            delBtn.Margin = new Thickness(6, 0, 0, 0);
            delBtn.Click += (_, _) => { _service.Remove(item.Id); RebuildList(); };

            actions.Children.Add(pasteBtn);
            actions.Children.Add(pinBtn);
            actions.Children.Add(delBtn);
            DockPanel.SetDock(actions, Dock.Right);
            bar.Children.Add(actions);

            stack.Children.Add(bar);
            card.Child = stack;
            _listPanel.Children.Add(card);
        }
    }
}
