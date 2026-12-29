using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AetherV2.UI;

public sealed class ArchivedTabRecord
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime ArchivedUtc { get; set; } = DateTime.UtcNow;
}

public sealed record CommandChainDef(string Name, string Description, string[] Steps);

/// <summary>
/// Arc-inspired Archived Tabs drawer &amp; Vivaldi-inspired Command Chains (Macros) manager for Aether Browser.
/// </summary>
public static class BrowserProArchiveStore
{
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static string FilePath => Path.Combine(App.Settings.ProfileDir, "archived_tabs.json");

    public static List<ArchivedTabRecord> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<List<ArchivedTabRecord>>(File.ReadAllText(FilePath, Encoding.UTF8), Opts) ?? [];
        }
        catch { }
        return [];
    }

    public static void Save(List<ArchivedTabRecord> list)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(list.Take(200).ToList(), Opts), Encoding.UTF8); } catch { }
    }

    public static void AddRange(IEnumerable<ArchivedTabRecord> items)
    {
        var cur = Load();
        foreach (var it in items)
        {
            if (string.IsNullOrWhiteSpace(it.Url)) continue;
            cur.RemoveAll(x => x.Url.Equals(it.Url, StringComparison.OrdinalIgnoreCase));
            cur.Insert(0, it);
        }
        Save(cur);
    }
}

public sealed class ArchivedTabsWindow : Window
{
    private readonly Action<string> _restoreUrl;
    private readonly Func<int> _archiveInactiveNow;
    private readonly ListBox _list;
    private readonly TextBlock _statusTb;

    public ArchivedTabsWindow(Window owner, Action<string> restoreUrl, Func<int> archiveInactiveNow)
    {
        _restoreUrl = restoreUrl;
        _archiveInactiveNow = archiveInactiveNow;

        Title = "⬡ Arşivlenen Sekmeler — Aether Browser";
        Owner = owner;
        Width = 620;
        Height = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 17, 23));
        Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { Close(); ke.Handled = true; } };

        var outer = new DockPanel { Margin = new Thickness(14) };
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

        var sweepBtn = MakeBtn("⬡ Pasif Sekmeleri Şimdi Arşivle", () =>
        {
            int count = _archiveInactiveNow();
            RefreshList();
            _statusTb!.Text = count > 0
                ? $"✓ {count} pasif sekme arşivlendi — tek tıkla geri getirebilirsin."
                : "Arşivlenecek pasif (sabitlenmemiş) sekme yok.";
        });
        sweepBtn.Margin = new Thickness(0, 0, 8, 0);
        top.Children.Add(sweepBtn);

        var clearBtn = MakeBtn("◌ Arşivi Temizle", () =>
        {
            BrowserProArchiveStore.Save([]);
            RefreshList();
            _statusTb!.Text = "Arşiv temizlendi.";
        });
        top.Children.Add(clearBtn);
        DockPanel.SetDock(top, Dock.Top);
        outer.Children.Add(top);

        _statusTb = new TextBlock
        {
            Text = "Geri açmak için herhangi bir sekmeye çift tıklayın.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 8, 0, 0)
        };
        DockPanel.SetDock(_statusTb, Dock.Bottom);
        outer.Children.Add(_statusTb);

        _list = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(21, 24, 34)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(40, 46, 62)),
            BorderThickness = new Thickness(1),
            Foreground = Brushes.White
        };
        _list.MouseDoubleClick += (_, _) =>
        {
            if (_list.SelectedItem is ListBoxItem li && li.Tag is ArchivedTabRecord rec)
            {
                _restoreUrl(rec.Url);
                var all = BrowserProArchiveStore.Load();
                all.RemoveAll(x => x.Url.Equals(rec.Url, StringComparison.OrdinalIgnoreCase));
                BrowserProArchiveStore.Save(all);
                RefreshList();
            }
        };
        outer.Children.Add(_list);
        Content = outer;
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        var items = BrowserProArchiveStore.Load();
        foreach (var it in items)
        {
            var sp = new StackPanel { Margin = new Thickness(4, 3, 4, 3) };
            sp.Children.Add(new TextBlock { Text = $"⬡ {(string.IsNullOrWhiteSpace(it.Title) ? it.Url : it.Title)}", FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = Brushes.White });
            sp.Children.Add(new TextBlock { Text = $"{it.Url}  •  {it.ArchivedUtc.ToLocalTime():dd.MM HH:mm}", FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), TextTrimming = TextTrimming.CharacterEllipsis });
            _list.Items.Add(new ListBoxItem { Content = sp, Tag = it });
        }
    }

    private static Button MakeBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Background = new SolidColorBrush(Color.FromRgb(28, 32, 45)),
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(45, 52, 71)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 6, 11, 6),
            FontSize = 11.5,
            Cursor = Cursors.Hand
        };
        b.Click += (_, _) => onClick();
        return b;
    }
}

public sealed class CommandChainsWindow : Window
{
    public static readonly IReadOnlyList<CommandChainDef> BuiltInChains =
    [
        new("◎ Derin Odak Modu", "Arka plan sekmelerini uyutur, Kompakt Modu açar ve sayfayı %110 yakınlaştırır.", ["sleep_others", "compact_on", "zoom_110"]),
        new("◌ Temiz Çalışma Alanı", "Arka plan sekmelerini uyutur ve pasif sekmeleri arşive taşır.", ["sleep_others", "archive_inactive"]),
        new("▤ Hızlı Okuma & Not", "Okuyucu Modunu açar ve yanına Hızlı Notlar penceresini getirir.", ["reader_mode", "open_notes"]),
        new("↻ Normal Görünüme Dön", "Kompakt Modu kapatır ve yakınlaştırmayı %100'e sıfırlar.", ["compact_off", "zoom_100"])
    ];

    public CommandChainsWindow(Window owner, Action<CommandChainDef> onRunChain)
    {
        Title = "◈ Komut Zincirleri (Makrolar) — Aether Browser";
        Owner = owner;
        Width = 540;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 17, 23));
        Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
        PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { Close(); ke.Handled = true; } };

        var sp = new StackPanel { Margin = new Thickness(16) };
        sp.Children.Add(new TextBlock
        {
            Text = "Tek tıkla birden fazla tarayıcı eylemini sırayla çalıştırın:",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 12)
        });

        foreach (var chain in BuiltInChains)
        {
            var c = chain;
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(22, 25, 36)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(42, 49, 68)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var row = new DockPanel();
            var runBtn = new Button
            {
                Content = "▸ Çalıştır",
                Background = new SolidColorBrush(Color.FromArgb(60, 139, 92, 246)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(139, 92, 246)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 5, 12, 5),
                Cursor = Cursors.Hand
            };
            runBtn.Click += (_, _) => { onRunChain(c); Close(); };
            DockPanel.SetDock(runBtn, Dock.Right);
            row.Children.Add(runBtn);

            var meta = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            meta.Children.Add(new TextBlock { Text = c.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            meta.Children.Add(new TextBlock { Text = c.Description, FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(meta);
            card.Child = row;
            sp.Children.Add(card);
        }

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }
}
