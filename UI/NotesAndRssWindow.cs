using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.Win32;

namespace AetherV2.UI;

public sealed class QuickNoteRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RssFeedRecord
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>
/// Vivaldi-inspired 2-Tab Quick Notes (URL-linked Markdown) &amp; RSS / Atom Feed Reader for Aether Browser.
/// Persists cleanly in the active Aether profile directory with zero external dependencies.
/// </summary>
public sealed class NotesAndRssWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly string _notesPath;
    private readonly string _feedsPath;
    private readonly Func<string> _getActiveUrl;
    private readonly Func<string> _getActiveTitle;
    private readonly Action<string> _openUrl;

    private List<QuickNoteRecord> _notes = [];
    private List<RssFeedRecord> _feeds = [];
    private QuickNoteRecord? _selectedNote;

    private readonly Button _tabNotesBtn;
    private readonly Button _tabRssBtn;
    private readonly Grid _notesPanel;
    private readonly Grid _rssPanel;

    private readonly ListBox _notesList;
    private readonly TextBox _noteTitleBox;
    private readonly TextBox _noteBodyBox;
    private readonly TextBlock _noteUrlLbl;

    private readonly ListBox _feedsList;
    private readonly ListBox _articlesList;
    private readonly TextBox _feedUrlBox;
    private readonly TextBlock _rssStatusTb;
    private bool _suppressNoteEdit;

    public NotesAndRssWindow(Window owner, Func<string> getActiveUrl, Func<string> getActiveTitle, Action<string> openUrl, bool startOnRss = false)
    {
        _getActiveUrl = getActiveUrl;
        _getActiveTitle = getActiveTitle;
        _openUrl = openUrl;
        _notesPath = Path.Combine(App.Settings.ProfileDir, "quick_notes.json");
        _feedsPath = Path.Combine(App.Settings.ProfileDir, "rss_feeds.json");

        Title = "📝 Hızlı Notlar & 📰 RSS Okuyucu — Aether Browser";
        Owner = owner;
        Width = 860;
        Height = 590;
        MinWidth = 660;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = MakeBrush("#0F1117");
        Foreground = MakeBrush("#E2E8F0");

        PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { Close(); ke.Handled = true; } };

        LoadData();

        var outer = new DockPanel { Margin = new Thickness(14) };

        // Top Segmented Tab Bar
        var topBar = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 12), MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left };
        _tabNotesBtn = MakeBtn("📝 Hızlı Notlar", () => SwitchTab(false));
        _tabNotesBtn.Margin = new Thickness(0, 0, 6, 0);
        _tabRssBtn = MakeBtn("📰 RSS Akışı", () => SwitchTab(true));
        topBar.Children.Add(_tabNotesBtn);
        topBar.Children.Add(_tabRssBtn);
        DockPanel.SetDock(topBar, Dock.Top);
        outer.Children.Add(topBar);

        // ══════════════════════════════════════════════════
        // TAB 1: QUICK NOTES
        // ══════════════════════════════════════════════════
        _notesPanel = new Grid();
        _notesPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        _notesPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        _notesPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftNotes = new DockPanel();
        var noteActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var newNoteBtn = MakeBtn("+ Yeni Not", CreateNewNote);
        newNoteBtn.Margin = new Thickness(0, 0, 6, 4);
        var delNoteBtn = MakeBtn("🗑 Sil", DeleteSelectedNote);
        delNoteBtn.Margin = new Thickness(0, 0, 6, 4);
        var expNoteBtn = MakeBtn("📤 .md", ExportNotesMarkdown);
        noteActions.Children.Add(newNoteBtn);
        noteActions.Children.Add(delNoteBtn);
        noteActions.Children.Add(expNoteBtn);
        DockPanel.SetDock(noteActions, Dock.Top);
        leftNotes.Children.Add(noteActions);

        _notesList = new ListBox
        {
            Background = MakeBrush("#151822"),
            BorderBrush = MakeBrush("#282E3E"),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush("#E2E8F0")
        };
        _notesList.SelectionChanged += (_, _) =>
        {
            if (_notesList.SelectedItem is ListBoxItem li && li.Tag is QuickNoteRecord rec)
                LoadNoteIntoEditor(rec);
        };
        leftNotes.Children.Add(_notesList);
        Grid.SetColumn(leftNotes, 0);
        _notesPanel.Children.Add(leftNotes);

        var rightNotes = new DockPanel();
        _noteTitleBox = new TextBox
        {
            Background = MakeBrush("#151822"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#282E3E"),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _noteTitleBox.TextChanged += (_, _) => SaveCurrentNoteFromEditor();
        DockPanel.SetDock(_noteTitleBox, Dock.Top);
        rightNotes.Children.Add(_noteTitleBox);

        var urlRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _noteUrlLbl = new TextBlock
        {
            Text = "Kaynak bağlantısı yok",
            FontSize = 11,
            Foreground = MakeBrush("#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var openSrcBtn = MakeBtn("🔗 Kaynağa Git", () =>
        {
            if (!string.IsNullOrWhiteSpace(_selectedNote?.SourceUrl) && _selectedNote.SourceUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                _openUrl(_selectedNote.SourceUrl);
        });
        DockPanel.SetDock(openSrcBtn, Dock.Right);
        urlRow.Children.Add(openSrcBtn);
        urlRow.Children.Add(_noteUrlLbl);
        DockPanel.SetDock(urlRow, Dock.Top);
        rightNotes.Children.Add(urlRow);

        _noteBodyBox = new TextBox
        {
            Background = MakeBrush("#151822"),
            Foreground = MakeBrush("#E2E8F0"),
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#282E3E"),
            Padding = new Thickness(10),
            FontSize = 13,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _noteBodyBox.TextChanged += (_, _) => SaveCurrentNoteFromEditor();
        rightNotes.Children.Add(_noteBodyBox);
        Grid.SetColumn(rightNotes, 2);
        _notesPanel.Children.Add(rightNotes);

        // ══════════════════════════════════════════════════
        // TAB 2: RSS / ATOM READER
        // ══════════════════════════════════════════════════
        _rssPanel = new Grid { Visibility = Visibility.Collapsed };
        _rssPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        _rssPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        _rssPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftRss = new DockPanel();
        var addFeedRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var addFeedBtn = MakeBtn("+ Ekle", AddFeedFromBox);
        addFeedBtn.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(addFeedBtn, Dock.Right);
        addFeedRow.Children.Add(addFeedBtn);
        _feedUrlBox = new TextBox
        {
            Background = MakeBrush("#151822"),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = MakeBrush("#282E3E"),
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 11.5,
            ToolTip = "RSS veya Atom besleme URL'si girin"
        };
        _feedUrlBox.KeyDown += (_, ke) => { if (ke.Key == Key.Enter) { ke.Handled = true; AddFeedFromBox(); } };
        addFeedRow.Children.Add(_feedUrlBox);
        DockPanel.SetDock(addFeedRow, Dock.Top);
        leftRss.Children.Add(addFeedRow);

        var presetRss = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        presetRss.Children.Add(MakeBtn("HN", () => AddOrSelectFeed("Hacker News", "https://hnrss.org/frontpage")));
        presetRss.Children.Add(MakeBtn("Webtekno", () => AddOrSelectFeed("Webtekno", "https://www.webtekno.com/rss.xml")));
        presetRss.Children.Add(MakeBtn("Sil", DeleteSelectedFeed));
        foreach (FrameworkElement fe in presetRss.Children) fe.Margin = new Thickness(0, 0, 5, 0);
        DockPanel.SetDock(presetRss, Dock.Top);
        leftRss.Children.Add(presetRss);

        _feedsList = new ListBox
        {
            Background = MakeBrush("#151822"),
            BorderBrush = MakeBrush("#282E3E"),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush("#E2E8F0")
        };
        _feedsList.SelectionChanged += (_, _) =>
        {
            if (_feedsList.SelectedItem is ListBoxItem li && li.Tag is RssFeedRecord f)
                _ = LoadFeedArticlesAsync(f);
        };
        leftRss.Children.Add(_feedsList);
        Grid.SetColumn(leftRss, 0);
        _rssPanel.Children.Add(leftRss);

        var rightRss = new DockPanel();
        _rssStatusTb = new TextBlock
        {
            Text = "Soldan bir RSS kaynağı seçin veya yeni bir RSS/Atom adresi ekleyin.",
            FontSize = 11.5,
            Foreground = MakeBrush("#94A3B8"),
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(_rssStatusTb, Dock.Top);
        rightRss.Children.Add(_rssStatusTb);

        _articlesList = new ListBox
        {
            Background = MakeBrush("#151822"),
            BorderBrush = MakeBrush("#282E3E"),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush("#E2E8F0")
        };
        _articlesList.MouseDoubleClick += (_, _) =>
        {
            if (_articlesList.SelectedItem is ListBoxItem li && li.Tag is string link && link.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                _openUrl(link);
        };
        rightRss.Children.Add(_articlesList);
        Grid.SetColumn(rightRss, 2);
        _rssPanel.Children.Add(rightRss);

        var body = new Grid();
        body.Children.Add(_notesPanel);
        body.Children.Add(_rssPanel);
        outer.Children.Add(body);
        Content = outer;

        RefreshNotesList();
        RefreshFeedsList();
        SwitchTab(startOnRss);
    }

    private void SwitchTab(bool rss)
    {
        _notesPanel.Visibility = rss ? Visibility.Collapsed : Visibility.Visible;
        _rssPanel.Visibility = rss ? Visibility.Visible : Visibility.Collapsed;
        _tabNotesBtn.BorderBrush = MakeBrush(!rss ? "#8B5CF6" : "#282E3E");
        _tabRssBtn.BorderBrush = MakeBrush(rss ? "#8B5CF6" : "#282E3E");
    }

    private void LoadData()
    {
        try
        {
            if (File.Exists(_notesPath))
                _notes = JsonSerializer.Deserialize<List<QuickNoteRecord>>(File.ReadAllText(_notesPath, Encoding.UTF8), JsonOpts) ?? [];
        }
        catch { _notes = []; }
        try
        {
            if (File.Exists(_feedsPath))
                _feeds = JsonSerializer.Deserialize<List<RssFeedRecord>>(File.ReadAllText(_feedsPath, Encoding.UTF8), JsonOpts) ?? [];
        }
        catch { _feeds = []; }
    }

    private void SaveNotes()
    {
        try { File.WriteAllText(_notesPath, JsonSerializer.Serialize(_notes, JsonOpts), Encoding.UTF8); } catch { }
    }

    private void SaveFeeds()
    {
        try { File.WriteAllText(_feedsPath, JsonSerializer.Serialize(_feeds, JsonOpts), Encoding.UTF8); } catch { }
    }

    private void RefreshNotesList()
    {
        _notesList.Items.Clear();
        foreach (var n in _notes.OrderByDescending(x => x.UpdatedUtc))
        {
            var title = string.IsNullOrWhiteSpace(n.Title) ? "(Adsız Not)" : n.Title;
            _notesList.Items.Add(new ListBoxItem { Content = $"📝 {title}", Tag = n, Padding = new Thickness(6, 5, 6, 5) });
        }
        if (_selectedNote == null && _notes.Count > 0)
            LoadNoteIntoEditor(_notes.OrderByDescending(x => x.UpdatedUtc).First());
    }

    private void CreateNewNote()
    {
        var curUrl = _getActiveUrl();
        var curTitle = _getActiveTitle();
        var rec = new QuickNoteRecord
        {
            Title = string.IsNullOrWhiteSpace(curTitle) ? $"Not {DateTime.Now:dd.MM HH:mm}" : curTitle,
            SourceUrl = curUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? curUrl : "",
            Content = ""
        };
        _notes.Insert(0, rec);
        SaveNotes();
        LoadNoteIntoEditor(rec);
        RefreshNotesList();
        _noteBodyBox.Focus();
    }

    private void LoadNoteIntoEditor(QuickNoteRecord rec)
    {
        _selectedNote = rec;
        _suppressNoteEdit = true;
        try
        {
            _noteTitleBox.Text = rec.Title;
            _noteBodyBox.Text = rec.Content;
            _noteUrlLbl.Text = string.IsNullOrWhiteSpace(rec.SourceUrl) ? "Kaynak bağlantısı yok" : $"🔗 {rec.SourceUrl}";
        }
        finally { _suppressNoteEdit = false; }
    }

    private void SaveCurrentNoteFromEditor()
    {
        if (_suppressNoteEdit) return;
        if (_selectedNote == null) CreateNewNote();
        if (_selectedNote == null) return;
        _selectedNote.Title = _noteTitleBox.Text.Trim();
        _selectedNote.Content = _noteBodyBox.Text;
        _selectedNote.UpdatedUtc = DateTime.UtcNow;
        SaveNotes();
    }

    private void DeleteSelectedNote()
    {
        if (_selectedNote == null) return;
        _notes.Remove(_selectedNote);
        _selectedNote = null;
        SaveNotes();
        _suppressNoteEdit = true;
        _noteTitleBox.Text = "";
        _noteBodyBox.Text = "";
        _noteUrlLbl.Text = "Kaynak bağlantısı yok";
        _suppressNoteEdit = false;
        RefreshNotesList();
    }

    private void ExportNotesMarkdown()
    {
        if (_notes.Count == 0) return;
        var sfd = new SaveFileDialog { Filter = "Markdown (*.md)|*.md", FileName = $"aether-notes-{DateTime.Now:yyyyMMdd}.md" };
        if (sfd.ShowDialog(this) != true) return;
        var sb = new StringBuilder("# Aether Browser Hızlı Notlar\n\n");
        foreach (var n in _notes.OrderByDescending(x => x.UpdatedUtc))
        {
            sb.AppendLine($"## {n.Title}");
            if (!string.IsNullOrWhiteSpace(n.SourceUrl)) sb.AppendLine($"Kaynak: {n.SourceUrl}");
            sb.AppendLine().AppendLine(n.Content).AppendLine("\n---\n");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
    }

    private void AddFeedFromBox()
    {
        var url = (_feedUrlBox.Text ?? "").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
        {
            _rssStatusTb.Text = "⚠ Geçerli bir HTTP/HTTPS RSS veya Atom URL'si girin.";
            return;
        }
        _feedUrlBox.Text = "";
        AddOrSelectFeed(u.Host.Replace("www.", ""), url);
    }

    private void AddOrSelectFeed(string title, string url)
    {
        var existing = _feeds.FirstOrDefault(f => f.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = new RssFeedRecord { Title = title, Url = url };
            _feeds.Add(existing);
            SaveFeeds();
            RefreshFeedsList();
        }
        _ = LoadFeedArticlesAsync(existing);
    }

    private void DeleteSelectedFeed()
    {
        if (_feedsList.SelectedItem is not ListBoxItem li || li.Tag is not RssFeedRecord f) return;
        _feeds.Remove(f);
        SaveFeeds();
        RefreshFeedsList();
        _articlesList.Items.Clear();
    }

    private void RefreshFeedsList()
    {
        _feedsList.Items.Clear();
        foreach (var f in _feeds)
            _feedsList.Items.Add(new ListBoxItem { Content = $"📰 {f.Title}", Tag = f, Padding = new Thickness(6, 5, 6, 5) });
    }

    private async Task LoadFeedArticlesAsync(RssFeedRecord feed)
    {
        _rssStatusTb.Text = $"⏳ Yükleniyor: {feed.Title}...";
        _articlesList.Items.Clear();
        try
        {
            var xml = await Http.GetStringAsync(feed.Url);
            var doc = XDocument.Parse(xml);
            int count = 0;
            foreach (var item in doc.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Take(40))
            {
                var title = item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? "(Başlıksız)";
                var link = item.Elements().FirstOrDefault(e => e.Name.LocalName == "link")?.Attribute("href")?.Value
                    ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == "link")?.Value?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(link)) continue;
                var row = new StackPanel { Margin = new Thickness(4, 4, 4, 4) };
                row.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = MakeBrush("#F1F5F9"), TextWrapping = TextWrapping.Wrap });
                row.Children.Add(new TextBlock { Text = link, FontSize = 10.5, Foreground = MakeBrush("#64748B"), TextTrimming = TextTrimming.CharacterEllipsis });
                _articlesList.Items.Add(new ListBoxItem { Content = row, Tag = link, ToolTip = "Sekmede açmak için çift tıkla" });
                count++;
            }
            _rssStatusTb.Text = $"✓ {feed.Title} — {count} haber yüklendi (açmak için çift tıkla)";
        }
        catch (Exception ex)
        {
            _rssStatusTb.Text = $"⚠ RSS okunamadı: {ex.Message}";
        }
    }

    private static Button MakeBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Background = MakeBrush("#1C202D"),
            Foreground = MakeBrush("#E2E8F0"),
            BorderBrush = MakeBrush("#2D3447"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 11.5,
            Cursor = Cursors.Hand
        };
        const string tpl = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="6" Padding="{TemplateBinding Padding}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="bd" Property="Opacity" Value="0.86"/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        try { b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(tpl); } catch { }
        b.Click += (_, _) => onClick();
        return b;
    }

    private static SolidColorBrush MakeBrush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
