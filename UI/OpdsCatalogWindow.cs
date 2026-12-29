using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;

namespace AetherV2.UI;

/// <summary>
/// Built-in OPDS (Atom/XML) Catalog &amp; Local Server Browser for Aether Folio.
/// Browse open catalogs (Standard Ebooks, Project Gutenberg) or connect to a personal
/// Calibre / Kavita / Komga OPDS server and download EPUBs directly into Folio.
/// </summary>
public sealed class OpdsCatalogWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly Action<string> _onBookDownloaded;
    private readonly TextBox _urlBox;
    private readonly ListBox _entriesList;
    private readonly TextBlock _statusTb;
    private readonly Stack<string> _navHistory = new();
    private string _currentFeedUrl = "";

    private sealed record OpdsItem(string Title, string Author, string Summary, string? AcquisitionUrl, string? SubFeedUrl);

    public OpdsCatalogWindow(Window owner, Action<string> onBookDownloaded)
    {
        _onBookDownloaded = onBookDownloaded;
        Title = "◎ OPDS Katalog & Sunucu Tarayıcı — Aether Folio";
        Owner = owner;
        Width = 680;
        Height = 560;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = MakeBrush("#141210");
        Foreground = MakeBrush("#EFE9E0");

        PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { Close(); ke.Handled = true; } };

        var outer = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };

        // Preset Catalog Chips
        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        presets.Children.Add(MakeChip("▤ Standard Ebooks", "https://standardebooks.org/feeds/opds"));
        presets.Children.Add(MakeChip("⟐ Project Gutenberg", "https://m.gutenberg.org/ebooks.opds/"));
        presets.Children.Add(MakeChip("⌂ Yerel Calibre (8080)", "http://127.0.0.1:8080/opds"));
        DockPanel.SetDock(presets, Dock.Top);
        outer.Children.Add(presets);

        // URL Bar
        var urlRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var backBtn = MakeBtn("◀", () =>
        {
            if (_navHistory.Count > 0) _ = LoadFeedAsync(_navHistory.Pop(), pushHistory: false);
        });
        backBtn.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(backBtn, Dock.Left);
        urlRow.Children.Add(backBtn);

        var goBtn = MakeBtn("Yükle", () => _ = LoadFeedAsync(_urlBox!.Text.Trim(), pushHistory: true));
        goBtn.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(goBtn, Dock.Right);
        urlRow.Children.Add(goBtn);

        _urlBox = new TextBox
        {
            Text = "https://standardebooks.org/feeds/opds",
            Background = MakeBrush("#1E1B18"),
            Foreground = MakeBrush("#EFE9E0"),
            CaretBrush = MakeBrush("#C86D44"),
            BorderBrush = MakeBrush("#36312C"),
            Padding = new Thickness(9, 6, 9, 6),
            FontSize = 12
        };
        _urlBox.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ke.Handled = true; _ = LoadFeedAsync(_urlBox.Text.Trim(), pushHistory: true); }
        };
        urlRow.Children.Add(_urlBox);
        DockPanel.SetDock(urlRow, Dock.Top);
        outer.Children.Add(urlRow);

        // Status bar
        _statusTb = new TextBlock
        {
            Text = "Bir katalog seçin veya Calibre / Kavita / Komga OPDS adresinizi girin.",
            FontSize = 11.5,
            Foreground = MakeBrush("#9A9086"),
            Margin = new Thickness(0, 8, 0, 0)
        };
        DockPanel.SetDock(_statusTb, Dock.Bottom);
        outer.Children.Add(_statusTb);

        // Entries List
        _entriesList = new ListBox
        {
            Background = MakeBrush("#191715"),
            BorderBrush = MakeBrush("#2E2A27"),
            BorderThickness = new Thickness(1),
            Foreground = MakeBrush("#EFE9E0"),
            Padding = new Thickness(4)
        };
        _entriesList.MouseDoubleClick += (_, _) =>
        {
            if (_entriesList.SelectedItem is ListBoxItem li && li.Tag is OpdsItem item)
                HandleItemAction(item);
        };
        outer.Children.Add(_entriesList);
        Content = outer;

        Loaded += (_, _) => _ = LoadFeedAsync(_urlBox.Text.Trim(), pushHistory: false);
    }

    private Button MakeChip(string label, string url)
    {
        var b = MakeBtn(label, () =>
        {
            _urlBox.Text = url;
            _ = LoadFeedAsync(url, pushHistory: true);
        });
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    private async Task LoadFeedAsync(string url, bool pushHistory)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var baseUri))
        {
            _statusTb.Text = "! Geçerli bir HTTP/HTTPS OPDS adresi girin.";
            return;
        }
        if (pushHistory && !string.IsNullOrEmpty(_currentFeedUrl) && !_currentFeedUrl.Equals(url, StringComparison.OrdinalIgnoreCase))
            _navHistory.Push(_currentFeedUrl);

        _currentFeedUrl = url;
        _urlBox.Text = url;
        _statusTb.Text = "⏳ OPDS kataloğu yükleniyor...";
        _entriesList.Items.Clear();

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUri);
            req.Headers.UserAgent.ParseAdd("AetherFolio/2.37");
            using var resp = await Http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var xml = await resp.Content.ReadAsStringAsync();
            var doc = XDocument.Parse(xml);

            var items = new List<OpdsItem>();
            foreach (var entry in doc.Descendants().Where(e => e.Name.LocalName == "entry"))
            {
                var title = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim() ?? "(Başlıksız)";
                var author = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "author")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value?.Trim() ?? "";
                var summary = entry.Elements().FirstOrDefault(e => e.Name.LocalName is "summary" or "content")?.Value?.Trim() ?? "";

                string? epubUrl = null;
                string? subUrl = null;
                foreach (var link in entry.Elements().Where(e => e.Name.LocalName == "link"))
                {
                    var href = (string?)link.Attribute("href") ?? "";
                    var type = ((string?)link.Attribute("type") ?? "").ToLowerInvariant();
                    var rel = ((string?)link.Attribute("rel") ?? "").ToLowerInvariant();
                    if (string.IsNullOrWhiteSpace(href)) continue;
                    var resolved = Uri.TryCreate(baseUri, href, out var abs) ? abs.AbsoluteUri : href;

                    if (type.Contains("epub") || rel.Contains("acquisition"))
                        epubUrl ??= resolved;
                    else if (type.Contains("atom+xml") || rel == "subsection" || rel == "http://opds-spec.org/sort/popular")
                        subUrl ??= resolved;
                }

                if (epubUrl != null || subUrl != null)
                    items.Add(new OpdsItem(title, author, summary, epubUrl, subUrl));
            }

            foreach (var it in items)
            {
                var row = new DockPanel { Margin = new Thickness(4, 4, 4, 4) };
                var actBtn = MakeBtn(it.AcquisitionUrl != null ? "↓ İndir & Oku" : "▤ Aç", () => HandleItemAction(it));
                actBtn.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(actBtn, Dock.Right);
                row.Children.Add(actBtn);

                var meta = new StackPanel();
                meta.Children.Add(new TextBlock
                {
                    Text = (it.AcquisitionUrl != null ? "▤ " : "▤ ") + it.Title,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = MakeBrush("#EFE9E0"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!string.IsNullOrWhiteSpace(it.Author))
                {
                    meta.Children.Add(new TextBlock
                    {
                        Text = it.Author,
                        FontSize = 11,
                        Foreground = MakeBrush("#9A9086")
                    });
                }
                row.Children.Add(meta);
                _entriesList.Items.Add(new ListBoxItem { Content = row, Tag = it, HorizontalContentAlignment = HorizontalAlignment.Stretch });
            }

            _statusTb.Text = $"✓ {items.Count} öğe yüklendi — açmak veya indirmek için çift tıklayın.";
        }
        catch (Exception ex)
        {
            _statusTb.Text = $"! OPDS yüklenemedi: {ex.Message}";
        }
    }

    private void HandleItemAction(OpdsItem item)
    {
        if (!string.IsNullOrEmpty(item.AcquisitionUrl))
            _ = DownloadAndOpenBookAsync(item);
        else if (!string.IsNullOrEmpty(item.SubFeedUrl))
            _ = LoadFeedAsync(item.SubFeedUrl, pushHistory: true);
    }

    private async Task DownloadAndOpenBookAsync(OpdsItem item)
    {
        if (string.IsNullOrEmpty(item.AcquisitionUrl)) return;
        _statusTb.Text = $"↓ İndiriliyor: {item.Title}...";
        try
        {
            var docsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AetherFolio", "OPDS");
            Directory.CreateDirectory(docsDir);
            var safe = string.Concat(item.Title.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
            if (string.IsNullOrWhiteSpace(safe)) safe = "kitap";
            if (safe.Length > 60) safe = safe[..60];
            var outPath = Path.Combine(docsDir, safe + ".epub");

            using var req = new HttpRequestMessage(HttpMethod.Get, item.AcquisitionUrl);
            req.Headers.UserAgent.ParseAdd("AetherFolio/2.37");
            using var resp = await Http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            await using (var ns = await resp.Content.ReadAsStreamAsync())
            await using (var fs = File.Create(outPath))
                await ns.CopyToAsync(fs);

            _statusTb.Text = $"✓ İndirildi: {Path.GetFileName(outPath)}";
            _onBookDownloaded(outPath);
            Close();
        }
        catch (Exception ex)
        {
            _statusTb.Text = $"! İndirme hatası: {ex.Message}";
        }
    }

    private static Button MakeBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            Background = MakeBrush("#24201D"),
            Foreground = MakeBrush("#EFE9E0"),
            BorderBrush = MakeBrush("#36312C"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 11.5,
            Cursor = Cursors.Hand
        };
        const string tpl = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
                <Border x:Name="bd" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5" Padding="{TemplateBinding Padding}">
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
