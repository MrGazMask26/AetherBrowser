using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AetherPlayer.Core;

namespace AetherPlayer.UI;

/// <summary>
/// Online Subtitle Search &amp; 1-Click Attach dialog (searches OpenSubtitles public REST/web &amp; supports instant browser fallback).
/// </summary>
public sealed class SubtitleSearchWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly TextBox _queryBox;
    private readonly ComboBox _langBox;
    private readonly ListBox _resultsList;
    private readonly TextBlock _statusText;
    private readonly Action<string> _onAttachSubtitle;

    static SubtitleSearchWindow()
    {
        try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("AetherPlayer/1.3.2"); } catch { }
    }

    public SubtitleSearchWindow(Window owner, string defaultQuery, Action<string> onAttachSubtitle)
    {
        Owner = owner;
        _onAttachSubtitle = onAttachSubtitle;

        Title = "◎ Online Altyazı Ara — Aether Pulse";
        Width = 560;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(12, 12, 18));
        Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        ResizeMode = ResizeMode.NoResize;
        Loaded += (_, _) => Win11Dwm.ApplyDarkRounded(this);
        MouseWheel += (_, me) => me.Handled = true;

        var root = new DockPanel { Margin = new Thickness(18) };

        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _queryBox = new TextBox
        {
            Text = defaultQuery,
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 36)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 192, 132, 252)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 13
        };
        _langBox = new ComboBox
        {
            Width = 96,
            Margin = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _langBox.Items.Add(new ComboBoxItem { Content = "Türkçe", Tag = "tur", IsSelected = true });
        _langBox.Items.Add(new ComboBoxItem { Content = "English", Tag = "eng" });
        _langBox.Items.Add(new ComboBoxItem { Content = "Deutsch", Tag = "ger" });
        _langBox.Items.Add(new ComboBoxItem { Content = "Français", Tag = "fre" });

        var searchBtn = new Button
        {
            Content = "⌕ Ara",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Padding = new Thickness(14, 7, 14, 7)
        };
        searchBtn.Click += async (_, _) => await RunSearchAsync();
        _queryBox.KeyDown += async (_, ke) =>
        {
            if (ke.Key == System.Windows.Input.Key.Enter) { ke.Handled = true; await RunSearchAsync(); }
            else if (ke.Key == System.Windows.Input.Key.Escape) { ke.Handled = true; Close(); }
        };
        PreviewKeyDown += (_, ke) => { if (ke.Key == System.Windows.Input.Key.Escape) { ke.Handled = true; Close(); } };

        DockPanel.SetDock(searchBtn, Dock.Right);
        DockPanel.SetDock(_langBox, Dock.Right);
        topBar.Children.Add(searchBtn);
        topBar.Children.Add(_langBox);
        topBar.Children.Add(_queryBox);
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);

        var bottomBar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _statusText = new TextBlock
        {
            Text = "Film/dizi adını yazıp Ara'ya bas veya OpenSubtitles'da aç.",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var openWebBtn = new Button
        {
            Content = "◎ OpenSubtitles'da Aç",
            Style = (Style)Application.Current.Resources["PillBtn"],
            Margin = new Thickness(8, 0, 0, 0)
        };
        openWebBtn.Click += (_, _) =>
        {
            var q = Uri.EscapeDataString(_queryBox.Text.Trim());
            var lang = ((_langBox.SelectedItem as ComboBoxItem)?.Tag as string) ?? "tur";
            var url = $"https://www.opensubtitles.org/en/search2/sublanguageid-{lang}/moviename-{q}";
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        };
        DockPanel.SetDock(openWebBtn, Dock.Right);
        bottomBar.Children.Add(openWebBtn);
        bottomBar.Children.Add(_statusText);
        DockPanel.SetDock(bottomBar, Dock.Bottom);
        root.Children.Add(bottomBar);

        _resultsList = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(18, 18, 28)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Foreground = Brushes.White
        };
        _resultsList.MouseDoubleClick += async (_, _) => await DownloadSelectedAsync();
        root.Children.Add(_resultsList);

        Content = root;
    }

    private sealed record SubResult(string Name, string DownloadUrl, string Lang);

    private async Task RunSearchAsync()
    {
        var q = _queryBox.Text.Trim();
        if (string.IsNullOrEmpty(q)) return;
        var lang = ((_langBox.SelectedItem as ComboBoxItem)?.Tag as string) ?? "tur";
        _resultsList.Items.Clear();
        _statusText.Text = "Aranıyor...";

        try
        {
            var url = $"https://rest.opensubtitles.org/search/query-{Uri.EscapeDataString(q)}/sublanguageid-{lang}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("X-User-Agent", "TemporaryUserAgent");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                _statusText.Text = $"API yanıt vermedi ({(int)resp.StatusCode}). Sağ alttan OpenSubtitles'da açabilirsin.";
                return;
            }
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            int count = 0;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (count >= 25) break;
                var name = el.TryGetProperty("SubFileName", out var n) ? n.GetString() ?? "" : "";
                var dl = el.TryGetProperty("SubDownloadLink", out var d) ? d.GetString() ?? "" : "";
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dl)) continue;
                _resultsList.Items.Add(new ListBoxItem
                {
                    Content = $"◇  {name}",
                    Tag = new SubResult(name, dl, lang),
                    Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    Padding = new Thickness(8, 6, 8, 6)
                });
                count++;
            }
            _statusText.Text = count > 0
                ? $"{count} altyazı bulundu. İndirip eklemek için çift tıkla."
                : "Sonuç bulunamadı. Başka bir isim dene veya OpenSubtitles'da aç.";
        }
        catch (Exception ex)
        {
            _statusText.Text = "Bağlantı hatası: " + ex.Message;
        }
    }

    private async Task DownloadSelectedAsync()
    {
        if (_resultsList.SelectedItem is not ListBoxItem li || li.Tag is not SubResult sub) return;
        _statusText.Text = "Altyazı indiriliyor...";
        try
        {
            var bytes = await Http.GetByteArrayAsync(sub.DownloadUrl);
            var outDir = Path.Combine(PlayerPaths.UserDataDir, "subtitles");
            Directory.CreateDirectory(outDir);
            var safe = string.Concat(sub.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
            bool isGz = bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;
            if (isGz && safe.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                safe = safe[..^3];
            if (string.IsNullOrWhiteSpace(safe))
                safe = $"subtitle_{DateTime.Now:HHmmss}.srt";
            else if (!EpisodeDetector.IsSubtitleFile(safe))
                safe += ".srt";
            var outPath = Path.Combine(outDir, safe);

            // OpenSubtitles .gz decompression
            if (isGz)
            {
                using var ms = new MemoryStream(bytes);
                using var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress);
                using var fs = File.Create(outPath);
                await gz.CopyToAsync(fs);
            }
            else
            {
                await File.WriteAllBytesAsync(outPath, bytes);
            }

            _onAttachSubtitle(outPath);
            _statusText.Text = "✓ Altyazı indirildi ve videoya eklendi!";
            Close();
        }
        catch (Exception ex)
        {
            _statusText.Text = "İndirme hatası: " + ex.Message;
        }
    }
}
