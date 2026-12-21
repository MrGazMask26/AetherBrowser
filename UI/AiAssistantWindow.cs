using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Aether v2.23.0 Complete AI Studio (Ctrl+Shift+O):
/// - 5 Providers: Embedded Offline Qwen 2.5 (LLamaSharp), Google Gemini, Groq 70B, OpenAI/OpenRouter/LM Studio, Ollama
/// - Encrypted Persistent Chat Sessions Sidebar (AES-256-GCM + DPAPI via LocalDataCrypto)
/// - Personas (General, Coder, Researcher, Translator, Concise) + Temperature &amp; Custom System Prompt
/// - Rich Code Block Cards with 1-click Copy, Save to Notes, Regenerate, Markdown Export &amp; File Attachment
/// - Race-free 40ms batched streaming, live tok/s badge, and full Browser Agent tool execution
/// </summary>
public class AiAssistantWindow : Window
{
    private readonly Func<Task<(string Title, string Url, string Text)>> _getPageContext;
    private readonly Action<BrowserAgentCommand>? _onExecuteBrowserAction;

    private List<AiChatSession> _sessions = [];
    private AiChatSession _activeSession = new();
    private CancellationTokenSource? _streamCts;
    private bool _isStreaming;
    private bool _suppressModelSave;
    private string _attachedFileName = "";
    private string _attachedFileContent = "";

    private readonly Border _sidebarBorder;
    private readonly StackPanel _sessionsListPanel;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusLabel;
    private readonly TextBlock _speedBadge;
    private readonly ComboBox _providerCombo;
    private readonly ComboBox _modelCombo;
    private readonly ComboBox _personaCombo;
    private readonly Button _setupBtn;
    private readonly ProgressBar _dlProgress;
    private readonly CheckBox _includePageChk;
    private readonly Border _attachPill;
    private readonly TextBlock _attachPillText;
    private readonly StackPanel _chatPanel;
    private readonly ScrollViewer _chatScroll;
    private readonly TextBox _inputBox;
    private readonly Button _sendBtn;

    public AiAssistantWindow(
        Func<Task<(string Title, string Url, string Text)>> getPageContext,
        Action<BrowserAgentCommand>? onExecuteBrowserAction = null)
    {
        _getPageContext = getPageContext;
        _onExecuteBrowserAction = onExecuteBrowserAction;

        Title = "Aether AI Stüdyo (Ctrl+Shift+O)";
        Width = 980;
        Height = 680;
        MinWidth = 700;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(13, 16, 22));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var outerGrid = new Grid();
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ── LEFT SIDEBAR: Encrypted Chat Sessions ──
        _sidebarBorder = new Border
        {
            Width = 220,
            Background = new SolidColorBrush(Color.FromRgb(17, 20, 28)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 12, 10, 10)
        };
        var sideDock = new DockPanel();

        var newChatMainBtn = new Button
        {
            Content = "+ Yeni Sohbet",
            Height = 34,
            Margin = new Thickness(0, 0, 0, 10),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        newChatMainBtn.Click += (_, _) => StartNewSession();
        DockPanel.SetDock(newChatMainBtn, Dock.Top);
        sideDock.Children.Add(newChatMainBtn);

        var exportBtn = MakeSubtleBtn("📤 Markdown Dışa Aktar");
        exportBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        exportBtn.Margin = new Thickness(0, 8, 0, 0);
        exportBtn.Click += (_, _) => ExportActiveSessionMarkdown();
        DockPanel.SetDock(exportBtn, Dock.Bottom);
        sideDock.Children.Add(exportBtn);

        _sessionsListPanel = new StackPanel();
        var sideScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _sessionsListPanel
        };
        sideDock.Children.Add(sideScroll);
        _sidebarBorder.Child = sideDock;
        Grid.SetColumn(_sidebarBorder, 0);
        outerGrid.Children.Add(_sidebarBorder);

        // ── RIGHT MAIN STUDIO AREA ──
        var root = new DockPanel { Margin = new Thickness(14) };

        // 1. Top Header Bar
        var headerStack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var topBar = new DockPanel();

        var leftTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var toggleSideBtn = MakeSubtleBtn("☰");
        toggleSideBtn.Width = 28;
        toggleSideBtn.Padding = new Thickness(0);
        toggleSideBtn.Margin = new Thickness(0, 0, 8, 0);
        toggleSideBtn.ToolTip = "Sohbet Geçmişi Panelini Göster / Gizle";
        toggleSideBtn.Click += (_, _) =>
            _sidebarBorder.Visibility = _sidebarBorder.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        leftTop.Children.Add(toggleSideBtn);

        _statusDot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _statusLabel = new TextBlock { Text = "Hazır", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 175, TextTrimming = TextTrimming.CharacterEllipsis };
        _speedBadge = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        leftTop.Children.Add(_statusDot);
        leftTop.Children.Add(_statusLabel);
        leftTop.Children.Add(_speedBadge);
        topBar.Children.Add(leftTop);

        var rightTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _providerCombo = new ComboBox { Width = 152, Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        _providerCombo.Items.Add("Gömülü AI (Offline)");
        _providerCombo.Items.Add("Gemini (API)");
        _providerCombo.Items.Add("Groq 70B (API)");
        _providerCombo.Items.Add("OpenAI / OpenRouter");
        _providerCombo.Items.Add("Ollama (Yerel)");
        _providerCombo.SelectedIndex = App.Settings.Data.AiProvider switch
        {
            "gemini" => 1,
            "groq" => 2,
            "openai_compat" => 3,
            "ollama" => 4,
            _ => 0
        };
        _providerCombo.SelectionChanged += async (_, _) =>
        {
            App.Settings.Data.AiProvider = GetSelectedProvider();
            App.Settings.Save();
            await RefreshProviderUiAsync();
        };

        _modelCombo = new ComboBox { Width = 160, Height = 28, IsEditable = true, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        _modelCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressModelSave) return;
            var prov = GetSelectedProvider();
            if (prov == "embedded" && _modelCombo.SelectedIndex >= 0)
            {
                App.Settings.Data.AiEmbeddedModel = _modelCombo.SelectedIndex == 0 ? "qwen2.5-3b" : "qwen2.5-1.5b";
                App.Settings.Save();
                UpdateEmbeddedSetupButton();
            }
            else if (_modelCombo.SelectedItem is string s && !string.IsNullOrWhiteSpace(s))
            {
                App.Settings.Data.AiModel = s.Trim();
                App.Settings.Save();
            }
        };

        _personaCombo = new ComboBox { Width = 104, Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0), ToolTip = "Asistan Modu / Persona" };
        _personaCombo.Items.Add("✦ Genel");
        _personaCombo.Items.Add("💻 Kodlama");
        _personaCombo.Items.Add("🔎 Araştırma");
        _personaCombo.Items.Add("🌐 Çevirmen");
        _personaCombo.Items.Add("⚡ Kısa & Net");
        _personaCombo.SelectedIndex = (App.Settings.Data.AiPersona ?? "default").ToLowerInvariant() switch
        {
            "coder" => 1,
            "researcher" => 2,
            "translator" => 3,
            "concise" => 4,
            _ => 0
        };
        _personaCombo.SelectionChanged += (_, _) =>
        {
            App.Settings.Data.AiPersona = _personaCombo.SelectedIndex switch
            {
                1 => "coder",
                2 => "researcher",
                3 => "translator",
                4 => "concise",
                _ => "default"
            };
            App.Settings.Save();
        };

        _setupBtn = MakeSubtleBtn("Modeli İndir");
        _setupBtn.Margin = new Thickness(0, 0, 5, 0);
        _setupBtn.Click += async (_, _) => await HandleSetupButtonClickAsync();

        var tuningBtn = MakeSubtleBtn("⚙");
        tuningBtn.Width = 28;
        tuningBtn.Padding = new Thickness(0);
        tuningBtn.ToolTip = "AI Parametreleri (Sıcaklık, Özel Sistem İstemi, Özel Endpoint)";
        tuningBtn.Click += (_, _) => OpenTuningDialog();

        rightTop.Children.Add(_providerCombo);
        rightTop.Children.Add(_modelCombo);
        rightTop.Children.Add(_personaCombo);
        rightTop.Children.Add(_setupBtn);
        rightTop.Children.Add(tuningBtn);
        DockPanel.SetDock(rightTop, Dock.Right);
        topBar.Children.Add(rightTop);
        headerStack.Children.Add(topBar);

        _dlProgress = new ProgressBar
        {
            Height = 3,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 7, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(29, 33, 42)),
            Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(0)
        };
        headerStack.Children.Add(_dlProgress);

        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        // 2. Bottom Composer + Quick Page Actions Strip
        var composerWrap = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(20, 24, 33)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(0, 8, 0, 0)
        };
        var compStack = new StackPanel();

        // Quick Page Action Chips
        var quickRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
        void AddQuickAction(string label, string prompt)
        {
            var b = MakeSubtleBtn(label);
            b.Height = 24;
            b.FontSize = 11;
            b.Padding = new Thickness(8, 0, 8, 0);
            b.Margin = new Thickness(0, 0, 5, 3);
            b.Click += async (_, _) =>
            {
                if (_isStreaming) return;
                if (_includePageChk != null) _includePageChk.IsChecked = true;
                if (_inputBox != null) _inputBox.Text = prompt;
                await SendCurrentInputAsync();
            };
            quickRow.Children.Add(b);
        }
        AddQuickAction("📄 Sayfayı Özetle", "Bu sayfayı net ve anlaşılır maddeler halinde özetle.");
        AddQuickAction("✦ Ana Noktalar", "Bu sayfadaki en önemli 5 çıkarımı ve kritik bilgiyi çıkar.");
        AddQuickAction("🌐 Türkçeye Çevir", "Bu sayfadaki ana içeriği doğal ve akıcı bir Türkçeye çevir.");
        AddQuickAction("💻 Açıkla / Analiz Et", "Bu sayfadaki teknik veya karmaşık konuları sade bir dille açıkla.");

        var attachBtn = MakeSubtleBtn("📎 Dosya Ekle");
        attachBtn.Height = 24;
        attachBtn.FontSize = 11;
        attachBtn.Padding = new Thickness(8, 0, 8, 0);
        attachBtn.Margin = new Thickness(0, 0, 5, 3);
        attachBtn.Click += (_, _) => AttachLocalFile();
        quickRow.Children.Add(attachBtn);
        compStack.Children.Add(quickRow);

        // Attached file pill
        _attachPillText = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var clearAttachBtn = new Button
        {
            Content = "×",
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = Cursors.Hand,
            FontWeight = FontWeights.Bold
        };
        clearAttachBtn.Click += (_, _) => ClearAttachedFile();
        var attachStack = new StackPanel { Orientation = Orientation.Horizontal };
        attachStack.Children.Add(_attachPillText);
        attachStack.Children.Add(clearAttachBtn);
        _attachPill = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 56, 189, 248)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 3, 6, 3),
            Margin = new Thickness(0, 0, 0, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = attachStack
        };
        compStack.Children.Add(_attachPill);

        var optRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        _includePageChk = new CheckBox
        {
            Content = "Aktif sayfa içeriğini sohbete dahil et",
            IsChecked = true,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        optRow.Children.Add(_includePageChk);
        var hintTxt = new TextBlock
        {
            Text = "Enter: Gönder • Shift+Enter: Yeni satır • Esc: Durdur",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(hintTxt, Dock.Right);
        optRow.Children.Add(hintTxt);
        compStack.Children.Add(optRow);

        var inputRow = new DockPanel();
        _sendBtn = new Button
        {
            Content = "Gönder",
            Width = 84,
            Height = 38,
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _sendBtn.Click += async (_, _) =>
        {
            if (_isStreaming) { _streamCts?.Cancel(); return; }
            await SendCurrentInputAsync();
        };
        DockPanel.SetDock(_sendBtn, Dock.Right);
        inputRow.Children.Add(_sendBtn);

        _inputBox = new TextBox
        {
            MinHeight = 38,
            MaxHeight = 120,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Color.FromRgb(12, 15, 21)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            FontSize = 13
        };
        _inputBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                if (!_isStreaming) await SendCurrentInputAsync();
            }
            else if (e.Key == Key.Escape && _isStreaming)
            {
                e.Handled = true;
                _streamCts?.Cancel();
            }
        };
        inputRow.Children.Add(_inputBox);
        compStack.Children.Add(inputRow);
        composerWrap.Child = compStack;
        DockPanel.SetDock(composerWrap, Dock.Bottom);
        root.Children.Add(composerWrap);

        // 3. Scrollable Chat Area
        _chatPanel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        _chatScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _chatPanel
        };
        root.Children.Add(_chatScroll);

        Grid.SetColumn(root, 1);
        outerGrid.Children.Add(root);
        Content = outerGrid;

        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { StartNewSession(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L) { _inputBox.Focus(); e.Handled = true; }
        };

        Loaded += async (_, _) =>
        {
            _sessions = LocalAiChatService.LoadSessions();
            StartNewSession(saveExisting: false);
            await RefreshProviderUiAsync();
            _inputBox.Focus();
        };
        Closing += (_, _) =>
        {
            _streamCts?.Cancel();
            PersistActiveSession();
            LocalAiChatService.UnloadEmbeddedModel();
        };
    }

    private string GetSelectedProvider() => _providerCombo.SelectedIndex switch
    {
        1 => "gemini",
        2 => "groq",
        3 => "openai_compat",
        4 => "ollama",
        _ => "embedded"
    };

    private static Button MakeSubtleBtn(string text) => new()
    {
        Content = text,
        Height = 28,
        Padding = new Thickness(10, 0, 10, 0),
        Background = new SolidColorBrush(Color.FromRgb(27, 32, 43)),
        Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        FontSize = 11.5,
        Cursor = Cursors.Hand
    };

    private void AttachLocalFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "AI Bağlamına Dosya Ekle",
            Filter = "Metin & Kod Dosyaları (*.txt;*.md;*.cs;*.py;*.js;*.ts;*.json;*.xml;*.html;*.css;*.log;*.csv)|*.txt;*.md;*.cs;*.py;*.js;*.ts;*.json;*.xml;*.html;*.css;*.log;*.csv|Tüm Dosyalar|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var txt = File.ReadAllText(dlg.FileName, Encoding.UTF8);
            if (txt.Length > 12000) txt = txt[..12000] + "\n... (kısaltıldı)";
            _attachedFileName = System.IO.Path.GetFileName(dlg.FileName);
            _attachedFileContent = $"[Dosya: {_attachedFileName}]\n{txt}";
            _attachPillText.Text = $"📎 {_attachedFileName} ({txt.Length:N0} karakter)";
            _attachPill.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { MessageBox.Show(this, $"Dosya okunamadı: {ex.Message}", "Hata"); }
    }

    private void ClearAttachedFile()
    {
        _attachedFileName = "";
        _attachedFileContent = "";
        _attachPill.Visibility = Visibility.Collapsed;
    }

    private void PersistActiveSession()
    {
        if (_activeSession.Messages.Count == 0) return;
        _activeSession.UpdatedAt = DateTime.Now.ToString("dd.MM HH:mm");
        _activeSession.Provider = GetSelectedProvider();
        _activeSession.Model = _activeSession.Provider == "embedded" ? App.Settings.Data.AiEmbeddedModel : (_modelCombo.Text ?? "").Trim();

        int idx = _sessions.FindIndex(s => s.Id == _activeSession.Id);
        if (idx >= 0) _sessions.RemoveAt(idx);
        _sessions.Insert(0, _activeSession);
        LocalAiChatService.SaveSessions(_sessions);
        RebuildSessionsSidebar();
    }

    private void StartNewSession(bool saveExisting = true)
    {
        _streamCts?.Cancel();
        if (saveExisting) PersistActiveSession();
        _activeSession = new AiChatSession();
        _chatPanel.Children.Clear();
        _speedBadge.Text = "";
        RenderWelcomeState();
        RebuildSessionsSidebar();
        _inputBox.Focus();
    }

    private void LoadSession(AiChatSession session)
    {
        if (_isStreaming) _streamCts?.Cancel();
        PersistActiveSession();
        _activeSession = session;
        _chatPanel.Children.Clear();
        _speedBadge.Text = "";
        if (_activeSession.Messages.Count == 0)
        {
            RenderWelcomeState();
        }
        else
        {
            for (int i = 0; i < _activeSession.Messages.Count; i++)
            {
                var m = _activeSession.Messages[i];
                var (host, _, footer) = AddChatBubble(isUser: m.Role == "user", initialText: m.Content);
                if (m.Role != "user")
                {
                    RenderRichMarkdownContent(host, m.Content);
                    AttachAssistantFooterActions(footer, m.Content, isLast: i == _activeSession.Messages.Count - 1);
                }
            }
            _chatScroll.ScrollToEnd();
        }
        RebuildSessionsSidebar();
    }

    private void RebuildSessionsSidebar()
    {
        _sessionsListPanel.Children.Clear();
        if (_sessions.Count == 0)
        {
            _sessionsListPanel.Children.Add(new TextBlock
            {
                Text = "Henüz kayıtlı sohbet yok.\nTüm sohbetler AES-256-GCM ile şifreli saklanır.",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 0)
            });
            return;
        }

        foreach (var sess in _sessions.ToList())
        {
            bool active = sess.Id == _activeSession.Id;
            var card = new Border
            {
                Background = new SolidColorBrush(active ? Color.FromRgb(32, 44, 68) : Color.FromRgb(22, 26, 36)),
                BorderBrush = new SolidColorBrush(active ? Color.FromRgb(56, 189, 248) : Color.FromArgb(18, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 6, 6),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand
            };
            var dp = new DockPanel();
            var delBtn = new Button
            {
                Content = "×",
                Width = 20,
                Height = 20,
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                BorderThickness = new Thickness(0),
                FontSize = 13,
                Cursor = Cursors.Hand,
                ToolTip = "Sohbeti Sil"
            };
            var captured = sess;
            delBtn.Click += (_, e) =>
            {
                e.Handled = true;
                _sessions.RemoveAll(x => x.Id == captured.Id);
                LocalAiChatService.SaveSessions(_sessions);
                if (_activeSession.Id == captured.Id) StartNewSession(saveExisting: false);
                else RebuildSessionsSidebar();
            };
            DockPanel.SetDock(delBtn, Dock.Right);
            dp.Children.Add(delBtn);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(sess.Title) ? "Sohbet" : sess.Title,
                FontSize = 11.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{sess.UpdatedAt} • {sess.Messages.Count} mesaj",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(120, 134, 155))
            });
            dp.Children.Add(info);
            card.Child = dp;
            card.MouseLeftButtonUp += (_, _) => LoadSession(captured);
            _sessionsListPanel.Children.Add(card);
        }
    }

    private void ExportActiveSessionMarkdown()
    {
        if (_activeSession.Messages.Count == 0) return;
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Sohbeti Markdown Olarak Dışa Aktar",
            FileName = "aether_sohbet.md",
            Filter = "Markdown (*.md)|*.md|Metin (*.txt)|*.txt"
        };
        if (sfd.ShowDialog(this) != true) return;
        var sb = new StringBuilder();
        sb.AppendLine($"# {_activeSession.Title}");
        sb.AppendLine($"*Tarih: {_activeSession.UpdatedAt} • Sağlayıcı: {_activeSession.Provider} ({_activeSession.Model})*\n");
        foreach (var m in _activeSession.Messages)
        {
            sb.AppendLine(m.Role == "user" ? "## Sen" : "## Aether AI");
            sb.AppendLine(m.Content);
            sb.AppendLine();
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
    }

    private async Task RefreshProviderUiAsync()
    {
        var prov = GetSelectedProvider();
        _suppressModelSave = true;
        _modelCombo.Items.Clear();

        if (prov == "embedded")
        {
            _modelCombo.IsEditable = false;
            _modelCombo.Items.Add("Qwen 2.5 3B (1.96 GB)");
            _modelCombo.Items.Add("Qwen 2.5 1.5B (1.04 GB)");
            _modelCombo.SelectedIndex = App.Settings.Data.AiEmbeddedModel == "qwen2.5-1.5b" ? 1 : 0;
            _suppressModelSave = false;
            UpdateEmbeddedSetupButton();
        }
        else if (prov == "gemini")
        {
            _modelCombo.IsEditable = true;
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGeminiKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Canlı Gemini modelleri alınıyor..." : "Gemini API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API ✓" : "API Gir";
            _setupBtn.IsEnabled = true;

            var live = hasKey ? await LocalAiChatService.ProbeGeminiModelsAsync() : [];
            if (live.Count > 0)
            {
                foreach (var m in live) _modelCombo.Items.Add(m);
                _statusLabel.Text = $"Gemini hazır ({live.Count} model)";
            }
            else
            {
                _modelCombo.Items.Add("gemini-2.5-flash");
                _modelCombo.Items.Add("gemini-2.5-flash-lite");
                _modelCombo.Items.Add("gemini-2.5-pro");
                if (hasKey) _statusLabel.Text = "Gemini hazır";
            }
            SelectSavedOrFirstModel();
            _suppressModelSave = false;
        }
        else if (prov == "groq")
        {
            _modelCombo.IsEditable = true;
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGroqKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Canlı Groq modelleri alınıyor..." : "Groq API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API ✓" : "API Gir";
            _setupBtn.IsEnabled = true;

            var live = hasKey ? await LocalAiChatService.ProbeGroqModelsAsync() : [];
            if (live.Count > 0)
            {
                foreach (var m in live) _modelCombo.Items.Add(m);
                _statusLabel.Text = $"Groq hazır ({live.Count} model)";
            }
            else
            {
                _modelCombo.Items.Add("llama-3.3-70b-versatile");
                _modelCombo.Items.Add("llama-3.1-8b-instant");
            }
            SelectSavedOrFirstModel();
            _suppressModelSave = false;
        }
        else if (prov == "openai_compat")
        {
            _modelCombo.IsEditable = true;
            var baseUrl = App.Settings.Data.AiCustomBaseUrl ?? "https://openrouter.ai/api/v1";
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiCustomKey) || baseUrl.Contains("localhost");
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Modeller sorgulanıyor..." : "API / Endpoint ayarla";
            _setupBtn.Content = hasKey ? "API / URL ✓" : "API / URL Gir";
            _setupBtn.IsEnabled = true;

            var live = hasKey ? await LocalAiChatService.ProbeOpenAiCompatModelsAsync() : [];
            if (live.Count > 0)
            {
                foreach (var m in live) _modelCombo.Items.Add(m);
                _statusLabel.Text = $"Bağlı ({live.Count} model)";
            }
            else
            {
                _modelCombo.Items.Add("openai/gpt-4o-mini");
                _modelCombo.Items.Add("deepseek/deepseek-chat-v3-0324:free");
                _modelCombo.Items.Add("meta-llama/llama-3.3-70b-instruct:free");
                if (hasKey) _statusLabel.Text = "OpenAI-uyumlu hazır";
            }
            SelectSavedOrFirstModel();
            _suppressModelSave = false;
        }
        else
        {
            _modelCombo.IsEditable = true;
            var (online, models) = await LocalAiChatService.ProbeOllamaModelsAsync();
            foreach (var m in models) _modelCombo.Items.Add(m);
            if (models.Count > 0) SelectSavedOrFirstModel();
            else _modelCombo.Text = string.IsNullOrWhiteSpace(App.Settings.Data.AiModel) ? "llama3.2" : App.Settings.Data.AiModel;
            _statusDot.Fill = new SolidColorBrush(online ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = online ? $"Ollama bağlı ({models.Count} model)" : "Ollama çevrimdışı";
            _setupBtn.Content = "Yenile";
            _setupBtn.IsEnabled = true;
            _suppressModelSave = false;
        }
    }

    private void SelectSavedOrFirstModel()
    {
        var saved = (App.Settings.Data.AiModel ?? "").Trim();
        for (int i = 0; i < _modelCombo.Items.Count; i++)
        {
            if (string.Equals(_modelCombo.Items[i]?.ToString(), saved, StringComparison.OrdinalIgnoreCase))
            {
                _modelCombo.SelectedIndex = i;
                return;
            }
        }
        if (_modelCombo.Items.Count > 0) _modelCombo.SelectedIndex = 0;
    }

    private void UpdateEmbeddedSetupButton()
    {
        var key = App.Settings.Data.AiEmbeddedModel;
        bool ready = LocalAiChatService.IsEmbeddedModelReady(key);
        _statusDot.Fill = new SolidColorBrush(ready ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
        _statusLabel.Text = ready ? $"Gömülü {key} hazır (Offline)" : "Gömülü Qwen 2.5 indirilmedi";
        _setupBtn.Content = ready ? "Hazır ✓" : "Modeli İndir";
        _setupBtn.IsEnabled = !ready;
    }

    private async Task HandleSetupButtonClickAsync()
    {
        var prov = GetSelectedProvider();
        if (prov == "embedded")
        {
            _setupBtn.IsEnabled = false;
            _dlProgress.Visibility = Visibility.Visible;
            _streamCts?.Cancel();
            _streamCts = new CancellationTokenSource();
            var key = App.Settings.Data.AiEmbeddedModel;
            var (ok, msg) = await LocalAiChatService.DownloadEmbeddedModelAsync(key, (pct, st) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _dlProgress.Value = pct;
                    _statusLabel.Text = st;
                    _setupBtn.Content = $"%{pct}";
                });
            }, _streamCts.Token);
            _dlProgress.Visibility = Visibility.Collapsed;
            if (!ok) MessageBox.Show(this, $"Model indirilemedi:\n{msg}", "İndirme Hatası");
            UpdateEmbeddedSetupButton();
        }
        else if (prov is "gemini" or "groq" or "openai_compat")
        {
            PromptApiKey(prov);
            await RefreshProviderUiAsync();
        }
        else
        {
            await RefreshProviderUiAsync();
        }
    }

    private void PromptApiKey(string provider)
    {
        var dlg = new Window
        {
            Title = provider == "gemini" ? "Google Gemini API Anahtarı"
                  : (provider == "groq" ? "Groq API Anahtarı" : "OpenAI / OpenRouter / LM Studio Ayarı"),
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(18, 21, 28)),
            Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock
        {
            Text = provider == "gemini"
                ? "Ücretsiz anahtarını aistudio.google.com/apikey adresinden alıp yapıştır (DPAPI şifreli saklanır):"
                : (provider == "groq"
                    ? "Ücretsiz anahtarını console.groq.com/keys adresinden alıp yapıştır (DPAPI şifreli saklanır):"
                    : "OpenRouter (https://openrouter.ai/api/v1), OpenAI (https://api.openai.com/v1) veya yerel LM Studio (http://localhost:1234/v1) adresini ve API anahtarını gir:"),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });

        TextBox? urlBox = null;
        if (provider == "openai_compat")
        {
            sp.Children.Add(new TextBlock { Text = "Base URL", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
            urlBox = new TextBox
            {
                Text = App.Settings.Data.AiCustomBaseUrl ?? "https://openrouter.ai/api/v1",
                Height = 34,
                Padding = new Thickness(10, 6, 10, 6),
                Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(urlBox);
            sp.Children.Add(new TextBlock { Text = "API Anahtarı (LM Studio için boş bırakılabilir)", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
        }

        var pb = new PasswordBox
        {
            Height = 36,
            Padding = new Thickness(10, 7, 10, 7),
            Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1)
        };
        sp.Children.Add(pb);

        var save = new Button
        {
            Content = "Kaydet",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(16, 6, 16, 6),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
        save.Click += (_, _) =>
        {
            var raw = (pb.Password ?? "").Trim();
            if (provider == "gemini") App.Settings.Data.AiGeminiKey = string.IsNullOrEmpty(raw) ? "" : LockSecurityCrypto.ProtectSecret(raw);
            else if (provider == "groq") App.Settings.Data.AiGroqKey = string.IsNullOrEmpty(raw) ? "" : LockSecurityCrypto.ProtectSecret(raw);
            else
            {
                if (urlBox != null && !string.IsNullOrWhiteSpace(urlBox.Text))
                    App.Settings.Data.AiCustomBaseUrl = urlBox.Text.Trim().TrimEnd('/');
                if (!string.IsNullOrEmpty(raw))
                    App.Settings.Data.AiCustomKey = LockSecurityCrypto.ProtectSecret(raw);
            }
            App.Settings.Save();
            dlg.Close();
        };
        sp.Children.Add(save);
        dlg.Content = sp;
        dlg.ShowDialog();
    }

    private void OpenTuningDialog()
    {
        var dlg = new Window
        {
            Title = "AI Stüdyo Parametreleri",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(18, 21, 28)),
            Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(18) };

        var tempLbl = new TextBlock
        {
            Text = $"Yaratıcılık (Temperature): {App.Settings.Data.AiTemperature:0.0}  (0.0 = Kesin • 1.2 = Yaratıcı)",
            FontSize = 12,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var tempSlider = new Slider
        {
            Minimum = 0.0,
            Maximum = 1.2,
            TickFrequency = 0.1,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(App.Settings.Data.AiTemperature, 0.0, 1.2),
            Margin = new Thickness(0, 0, 0, 14)
        };
        tempSlider.ValueChanged += (_, _) =>
            tempLbl.Text = $"Yaratıcılık (Temperature): {tempSlider.Value:0.0}  (0.0 = Kesin • 1.2 = Yaratıcı)";
        sp.Children.Add(tempLbl);
        sp.Children.Add(tempSlider);

        sp.Children.Add(new TextBlock
        {
            Text = "Özel Sistem Talimatı (İsteğe bağlı — her sohbette AI'ya eklenir):",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            Margin = new Thickness(0, 0, 0, 6)
        });
        var sysBox = new TextBox
        {
            Text = App.Settings.Data.AiSystemPrompt ?? "",
            Height = 96,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(8),
            Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Margin = new Thickness(0, 0, 0, 14)
        };
        sp.Children.Add(sysBox);

        var save = new Button
        {
            Content = "Kaydet",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(18, 6, 18, 6),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
        save.Click += (_, _) =>
        {
            App.Settings.Data.AiTemperature = Math.Round(tempSlider.Value, 1);
            App.Settings.Data.AiSystemPrompt = (sysBox.Text ?? "").Trim();
            App.Settings.Save();
            dlg.Close();
        };
        sp.Children.Add(save);
        dlg.Content = sp;
        dlg.ShowDialog();
    }

    private void RenderWelcomeState()
    {
        var box = new StackPanel { Margin = new Thickness(16, 30, 16, 16), HorizontalAlignment = HorizontalAlignment.Center };
        box.Children.Add(new TextBlock
        {
            Text = "✦ Aether AI Stüdyo",
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        box.Children.Add(new TextBlock
        {
            Text = "Offline Qwen 2.5, Gemini, Groq 70B, OpenRouter/OpenAI/LM Studio veya Ollama ile sohbet et, kod yaz, dosya analiz et ve tarayıcıyı yönet.",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 560,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 16)
        });

        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 600 };
        foreach (var starter in new[]
        {
            "Bu sayfayı maddeler halinde özetle",
            "War Thunder'da hangi indirimler var?",
            "Gaijin marketi aç ve karanlık modu aç",
            "C# ile hızlı bir AES-GCM örneği yaz",
            "150 dolar kaç TL?"
        })
        {
            var btn = MakeSubtleBtn(starter);
            btn.Margin = new Thickness(4);
            var prompt = starter;
            btn.Click += async (_, _) =>
            {
                _inputBox.Text = prompt;
                await SendCurrentInputAsync();
            };
            chips.Children.Add(btn);
        }
        box.Children.Add(chips);
        _chatPanel.Children.Add(box);
    }

    private (StackPanel ContentHost, TextBox LiveTextBox, StackPanel FooterPanel) AddChatBubble(bool isUser, string initialText)
    {
        if (_activeSession.Messages.Count == 0 && _chatPanel.Children.Count == 1 && _chatPanel.Children[0] is StackPanel)
            _chatPanel.Children.Clear();

        var card = new Border
        {
            Background = new SolidColorBrush(isUser ? Color.FromRgb(28, 41, 64) : Color.FromRgb(20, 24, 33)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(isUser ? (byte)46 : (byte)22, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = isUser ? new Thickness(70, 0, 0, 10) : new Thickness(0, 0, 36, 10),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Stretch
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = isUser ? "Sen" : "Aether AI",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(isUser ? Color.FromRgb(125, 211, 252) : Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 4)
        });

        var contentHost = new StackPanel();
        var body = MakeReadOnlyTextBox(initialText);
        contentHost.Children.Add(body);
        stack.Children.Add(contentHost);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        if (!isUser) stack.Children.Add(footer);

        card.Child = stack;
        _chatPanel.Children.Add(card);
        _chatScroll.ScrollToEnd();
        return (contentHost, body, footer);
    }

    private static TextBox MakeReadOnlyTextBox(string text) => new()
    {
        Text = text,
        IsReadOnly = true,
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Foreground = new SolidColorBrush(Color.FromRgb(236, 239, 244)),
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        Padding = new Thickness(0)
    };

    /// <summary>
    /// Renders fenced Markdown code blocks (```lang ... ```) as sleek dark code cards with a 1-click Copy Code button.
    /// </summary>
    private static void RenderRichMarkdownContent(StackPanel host, string fullText)
    {
        host.Children.Clear();
        if (string.IsNullOrEmpty(fullText))
        {
            host.Children.Add(MakeReadOnlyTextBox(""));
            return;
        }

        var re = new Regex(@"```([a-zA-Z0-9_+#.-]*)\r?\n([\s\S]*?)```", RegexOptions.Compiled);
        int lastIdx = 0;
        foreach (Match m in re.Matches(fullText))
        {
            if (m.Index > lastIdx)
            {
                var prose = fullText[lastIdx..m.Index].Trim();
                if (!string.IsNullOrEmpty(prose))
                    host.Children.Add(MakeReadOnlyTextBox(prose));
            }

            var lang = string.IsNullOrWhiteSpace(m.Groups[1].Value) ? "kod" : m.Groups[1].Value.Trim();
            var code = m.Groups[2].Value.TrimEnd('\r', '\n');

            var codeCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(11, 14, 20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(42, 52, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 7, 0, 7)
            };
            var codeStack = new StackPanel();
            var header = new DockPanel
            {
                Background = new SolidColorBrush(Color.FromRgb(22, 27, 38)),
                Margin = new Thickness(0)
            };
            var headerPad = new Border { Padding = new Thickness(10, 4, 8, 4), Child = header };
            var langLbl = new TextBlock { Text = lang.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), VerticalAlignment = VerticalAlignment.Center };
            var copyCodeBtn = new Button
            {
                Content = "📋 Kodu Kopyala",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(0),
                FontSize = 10.5,
                Cursor = Cursors.Hand,
                Padding = new Thickness(6, 2, 6, 2)
            };
            var capturedCode = code;
            copyCodeBtn.Click += (_, _) =>
            {
                try { Clipboard.SetText(capturedCode); copyCodeBtn.Content = "✓ Kopyalandı"; } catch { }
            };
            DockPanel.SetDock(copyCodeBtn, Dock.Right);
            header.Children.Add(copyCodeBtn);
            header.Children.Add(langLbl);
            codeStack.Children.Add(headerPad);

            codeStack.Children.Add(new TextBox
            {
                Text = code,
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
                FontSize = 12,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10, 8, 10, 8)
            });

            codeCard.Child = codeStack;
            host.Children.Add(codeCard);
            lastIdx = m.Index + m.Length;
        }

        if (lastIdx < fullText.Length)
        {
            var tail = fullText[lastIdx..].Trim();
            if (!string.IsNullOrEmpty(tail))
                host.Children.Add(MakeReadOnlyTextBox(tail));
        }
    }

    private void AttachAssistantFooterActions(StackPanel footer, string fullReply, bool isLast)
    {
        footer.Children.Clear();
        Button MakeFooterBtn(string text) => new()
        {
            Content = text,
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            BorderThickness = new Thickness(0),
            FontSize = 11,
            Cursor = Cursors.Hand,
            Padding = new Thickness(0, 2, 10, 2)
        };

        var copyBtn = MakeFooterBtn("⎘ Kopyala");
        copyBtn.Click += (_, _) => { try { Clipboard.SetText(fullReply); copyBtn.Content = "✓ Kopyalandı"; } catch { } };
        footer.Children.Add(copyBtn);

        var noteBtn = MakeFooterBtn("✎ Nota Kaydet");
        noteBtn.Click += (_, _) =>
        {
            try
            {
                var title = string.IsNullOrWhiteSpace(_activeSession.Title) ? "Aether AI Notu" : $"AI: {_activeSession.Title}";
                App.Vault.SaveNote(title, fullReply, "aether://ai");
                noteBtn.Content = "✓ Kaydedildi";
            }
            catch { }
        };
        footer.Children.Add(noteBtn);

        if (isLast)
        {
            var regenBtn = MakeFooterBtn("↻ Yeniden Üret");
            regenBtn.Click += async (_, _) => await RegenerateLastResponseAsync();
            footer.Children.Add(regenBtn);
        }
    }

    private async Task RegenerateLastResponseAsync()
    {
        if (_isStreaming || _activeSession.Messages.Count < 2) return;
        if (_activeSession.Messages[^1].Role == "assistant")
            _activeSession.Messages.RemoveAt(_activeSession.Messages.Count - 1);
        var lastUser = _activeSession.Messages[^1].Content;
        _activeSession.Messages.RemoveAt(_activeSession.Messages.Count - 1);
        if (_chatPanel.Children.Count >= 2)
        {
            _chatPanel.Children.RemoveAt(_chatPanel.Children.Count - 1);
            _chatPanel.Children.RemoveAt(_chatPanel.Children.Count - 1);
        }
        _inputBox.Text = lastUser;
        await SendCurrentInputAsync();
    }

    private async Task SendCurrentInputAsync()
    {
        var userText = (_inputBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(userText)) return;
        _inputBox.Text = "";

        if (_activeSession.Messages.Count == 0)
            _activeSession.Title = userText.Length > 34 ? userText[..34] + "…" : userText;

        AddChatBubble(isUser: true, userText);
        var (aiHost, aiBody, aiFooter) = AddChatBubble(isUser: false, "Düşünüyor...");

        // 1. Instant 0ms Browser Agent & Chained Commands
        var directCmds = await BrowserAgentRouter.InterpretChainedCommandsAsync(userText);
        bool allDirect = directCmds.Count > 0 && directCmds.All(c =>
            c.Action is "open_url" or "open_extension" or "browser_cmd" or "answer"
                     or "set_timer" or "tab_list" or "tab_focus" or "tab_close" or "tab_mute"
                     or "set_volume" or "media_toggle" or "media_seek" or "media_speed" or "launch_app");
        if (allDirect)
        {
            var replyLines = new List<string>();
            var pills = new List<string>();
            foreach (var c in directCmds)
            {
                if (c.Action == "answer")
                {
                    replyLines.Add(c.Target);
                }
                else
                {
                    replyLines.Add(c.Summary + ".");
                    _onExecuteBrowserAction?.Invoke(c);
                    pills.Add(c.Summary);
                }
            }
            var finalDirect = string.Join("\n\n", replyLines);
            RenderRichMarkdownContent(aiHost, finalDirect);
            AttachAssistantFooterActions(aiFooter, finalDirect, isLast: true);
            foreach (var p in pills) AddActionPill(aiFooter, p);
            _activeSession.Messages.Add(new("user", userText));
            _activeSession.Messages.Add(new("assistant", finalDirect));
            PersistActiveSession();
            _chatScroll.ScrollToEnd();
            return;
        }

        // 2. Unified Streaming AI Chat (race-free 40ms batched UI flush + live tok/s)
        var prov = GetSelectedProvider();
        var model = prov == "embedded" ? App.Settings.Data.AiEmbeddedModel : (_modelCombo.Text ?? "").Trim();
        if (prov != "embedded" && !string.IsNullOrWhiteSpace(model))
        {
            App.Settings.Data.AiModel = model;
            App.Settings.Save();
        }

        _isStreaming = true;
        _sendBtn.Content = "Durdur";
        _sendBtn.Background = new SolidColorBrush(Color.FromRgb(185, 28, 28));
        _speedBadge.Text = "";
        _streamCts?.Cancel();
        _streamCts = new CancellationTokenSource();

        try
        {
            string? pageTitle = null, pageUrl = null, pageText = null;
            if (_includePageChk.IsChecked == true)
            {
                var ctx = await _getPageContext();
                pageTitle = ctx.Title;
                pageUrl = ctx.Url;
                pageText = ctx.Text;
            }

            var reqMessages = new List<AiChatMessage>
            {
                new("system", LocalAiChatService.BuildAgentSystemPrompt(
                    pageTitle, pageUrl, pageText,
                    App.Settings.Data.AiPersona,
                    App.Settings.Data.AiSystemPrompt,
                    _attachedFileContent))
            };
            reqMessages.AddRange(_activeSession.Messages.TakeLast(16));
            reqMessages.Add(new("user", userText));

            aiBody.Text = prov == "embedded" ? "Gömülü Qwen 2.5 yükleniyor..." : "";
            var sw = Stopwatch.StartNew();
            var pendingBuf = new StringBuilder();
            var bufLock = new object();
            int tokenCount = 0;
            bool firstTok = true;
            long lastFlushMs = 0;

            var (ok, fullText, err) = await LocalAiChatService.StreamUnifiedChatAsync(
                prov,
                model,
                reqMessages,
                tok =>
                {
                    tokenCount++;
                    bool shouldFlush = false;
                    lock (bufLock)
                    {
                        pendingBuf.Append(tok);
                        long nowMs = sw.ElapsedMilliseconds;
                        if (firstTok || nowMs - lastFlushMs >= 40)
                        {
                            lastFlushMs = nowMs;
                            shouldFlush = true;
                        }
                    }
                    if (shouldFlush)
                    {
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            string chunk;
                            lock (bufLock)
                            {
                                chunk = pendingBuf.ToString();
                                pendingBuf.Clear();
                            }
                            if (string.IsNullOrEmpty(chunk)) return;
                            if (firstTok) { aiBody.Text = ""; firstTok = false; }
                            aiBody.Text += chunk;
                            double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                            _speedBadge.Text = $"{tokenCount / sec:0.0} tok/s";
                            _chatScroll.ScrollToEnd();
                        });
                    }
                },
                _streamCts.Token);

            sw.Stop();
            if (!ok)
            {
                aiBody.Text = err;
                return;
            }

            bool wasCancelled = _streamCts.IsCancellationRequested;
            var (cleanReply, actions) = LocalAiChatService.ExtractToolActions(fullText);
            if (string.IsNullOrWhiteSpace(cleanReply))
                cleanReply = wasCancelled ? "(Durduruldu)" : (actions.Count > 0 ? "İşlem uygulandı." : "");
            else if (wasCancelled)
                cleanReply += "\n\n*(Durduruldu)*";

            RenderRichMarkdownContent(aiHost, cleanReply);
            AttachAssistantFooterActions(aiFooter, cleanReply, isLast: true);
            if (tokenCount > 0)
                _speedBadge.Text = $"{tokenCount / Math.Max(0.1, sw.Elapsed.TotalSeconds):0.0} tok/s";

            _activeSession.Messages.Add(new("user", userText));
            _activeSession.Messages.Add(new("assistant", cleanReply));
            PersistActiveSession();

            foreach (var act in actions)
                await ExecuteAgentToolAsync(act, aiFooter);
        }
        finally
        {
            _isStreaming = false;
            _sendBtn.Content = "Gönder";
            _sendBtn.Background = new SolidColorBrush(Color.FromRgb(56, 109, 189));
            _chatScroll.ScrollToEnd();
        }
    }

    private async Task ExecuteAgentToolAsync(AiToolAction act, StackPanel footer)
    {
        switch (act.Action)
        {
            case "open_url":
                _onExecuteBrowserAction?.Invoke(new("open_url", act.Target, $"Açıldı: {act.Target}", "Aether AI"));
                AddActionPill(footer, $"Açıldı: {act.Target}");
                break;
            case "search":
                _onExecuteBrowserAction?.Invoke(new("search", act.Target, $"Arandı: {act.Target}", "Aether AI"));
                AddActionPill(footer, $"Arandı: {act.Target}");
                break;
            case "youtube_play":
            case "youtube_random":
                var url = await BrowserAgentRouter.FindYouTubeVideoUrlAsync(act.Target, pickRandom: act.Action == "youtube_random");
                if (!string.IsNullOrEmpty(url))
                {
                    _onExecuteBrowserAction?.Invoke(new("open_url", url, $"Video açıldı: {act.Target}", "Aether AI"));
                    AddActionPill(footer, $"Video açıldı: {act.Target}");
                }
                break;
            case "wt_sales":
                var sRes = await BrowserAgentRouter.InterpretCommandAsync("war thunder indirimleri");
                AddChatBubble(isUser: false, sRes.Target);
                break;
            case "wt_events":
                var eRes = await BrowserAgentRouter.InterpretCommandAsync("war thunder etkinlikleri");
                AddChatBubble(isUser: false, eRes.Target);
                break;
            case "browser_cmd":
                _onExecuteBrowserAction?.Invoke(new("browser_cmd", act.Target, $"Komut: {act.Target}", "Aether AI"));
                AddActionPill(footer, $"Uygulandı: {act.Target}");
                break;
        }
    }

    private static void AddActionPill(StackPanel footer, string text)
    {
        footer.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(27, 46, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(42, 90, 70)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Child = new TextBlock { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208)), FontSize = 10.5 }
        });
    }
}
