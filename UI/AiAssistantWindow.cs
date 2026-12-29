using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AetherV2.Core;
using AetherV2.Engine;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AetherV2.UI;

/// <summary>
/// Aether v2.24.0 Online AI Studio (Ctrl+Shift+O):
/// - Mode 1 (Default, API-Free): Sleek Online AI Hub (ChatGPT, Gemini, Claude, DeepSeek, Perplexity, Grok, Copilot)
///   sharing Aether's browser profile &amp; cookies, full OAuth popup support, and 1-click Active Page Context Bridge.
/// - Mode 2 (Optional API Chat): Encrypted multi-session streaming chat (Gemini, Groq, OpenAI/OpenRouter, Ollama)
///   with Personas, Rich Code Cards, File Attachment, Markdown Export, and Browser Agent actions.
/// </summary>
public class AiAssistantWindow : Window
{
    private sealed record OnlineAiServiceDef(string Key, string Name, string Subtitle, string Url, string AccentHex);

    private static readonly OnlineAiServiceDef[] OnlineServices =
    [
        new("chatgpt",    "ChatGPT",       "OpenAI • GPT-4o / o3",     "https://chatgpt.com/",           "#10A37F"),
        new("gemini",     "Google Gemini", "Google • Gemini 2.5",      "https://gemini.google.com/app",  "#4285F4"),
        new("claude",     "Claude",        "Anthropic • Sonnet / Opus","https://claude.ai/new",          "#D97757"),
        new("deepseek",   "DeepSeek",      "DeepSeek • V3 & R1",       "https://chat.deepseek.com/",     "#4D6BFE"),
        new("perplexity", "Perplexity",    "Canlı Web Araştırma",      "https://www.perplexity.ai/",     "#20B2AA"),
        new("grok",       "Grok",          "xAI • Grok",               "https://grok.com/",              "#E2E8F0"),
        new("copilot",    "Copilot",       "Microsoft • Copilot",      "https://copilot.microsoft.com/", "#38BDF8"),
    ];

    private readonly Func<Task<(string Title, string Url, string Text)>> _getPageContext;
    private readonly Action<BrowserAgentCommand>? _onExecuteBrowserAction;

    private bool _isWebMode;
    private string _activeWebKey;
    private bool _webInitStarted;
    private WebView2? _webView;

    private List<AiChatSession> _sessions = [];
    private AiChatSession _activeSession = new();
    private CancellationTokenSource? _streamCts;
    private bool _isStreaming;
    private bool _suppressModelSave;
    private string _attachedFileName = "";
    private string _attachedFileContent = "";

    // Shared Chrome
    private readonly Border _sidebarBorder;
    private readonly Grid _webSidebarHost;
    private readonly StackPanel _webServicesPanel;
    private readonly DockPanel _apiSidebarHost;
    private readonly StackPanel _sessionsListPanel;

    private readonly Button _modeWebBtn;
    private readonly Button _modeApiBtn;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusLabel;
    private readonly TextBlock _speedBadge;
    private readonly ProgressBar _topProgress;

    // Web AI Mode
    private readonly Grid _webCanvasHost;

    // API Chat Mode
    private readonly StackPanel _apiHeaderControls;
    private readonly ComboBox _providerCombo;
    private readonly ComboBox _modelCombo;
    private readonly ComboBox _personaCombo;
    private readonly Button _setupBtn;
    private readonly Grid _apiCanvasHost;
    private readonly StackPanel _chatPanel;
    private readonly ScrollViewer _chatScroll;
    private readonly CheckBox _includePageChk;
    private readonly Border _attachPill;
    private readonly TextBlock _attachPillText;
    private readonly TextBox _inputBox;
    private readonly Button _sendBtn;

    public AiAssistantWindow(
        Func<Task<(string Title, string Url, string Text)>> getPageContext,
        Action<BrowserAgentCommand>? onExecuteBrowserAction = null)
    {
        _getPageContext = getPageContext;
        _onExecuteBrowserAction = onExecuteBrowserAction;

        _activeWebKey = string.IsNullOrWhiteSpace(App.Settings.Data.AiWebService) ? "chatgpt" : App.Settings.Data.AiWebService;
        _isWebMode = string.Equals(App.Settings.Data.AiProvider, "web_ai", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(App.Settings.Data.AiProvider, "embedded", StringComparison.OrdinalIgnoreCase)
                  || string.IsNullOrWhiteSpace(App.Settings.Data.AiProvider);

        Title = "Aether AI Stüdyo (Ctrl+Shift+O)";
        Width = 1080;
        Height = 720;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(11, 14, 20));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var outerGrid = new Grid();
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ── LEFT SIDEBAR (switches cleanly between Online Services & Encrypted API Sessions) ──
        _sidebarBorder = new Border
        {
            Width = 216,
            Background = new SolidColorBrush(Color.FromRgb(15, 18, 26)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 12, 10, 10)
        };
        var sideSwitcher = new Grid();

        // 1) Online AI Services Sidebar
        _webSidebarHost = new Grid();
        _webSidebarHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _webSidebarHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _webSidebarHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brandHdr = new StackPanel { Margin = new Thickness(4, 0, 4, 12) };
        brandHdr.Children.Add(new TextBlock
        {
            Text = "✦ ONLINE AI HUB",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252))
        });
        brandHdr.Children.Add(new TextBlock
        {
            Text = "API anahtarsız • Oturum paylaşır",
            FontSize = 10.5,
            Foreground = new SolidColorBrush(Color.FromRgb(115, 130, 152)),
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetRow(brandHdr, 0);
        _webSidebarHost.Children.Add(brandHdr);

        _webServicesPanel = new StackPanel();
        var webSvcScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _webServicesPanel
        };
        Grid.SetRow(webSvcScroll, 1);
        _webSidebarHost.Children.Add(webSvcScroll);

        var openInTabBtn = MakeSubtleBtn(LocalizationService.T("ai.open_tab"));
        openInTabBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        openInTabBtn.Margin = new Thickness(0, 8, 0, 0);
        openInTabBtn.ToolTip = "Aktif AI sohbetini ana tarayıcı sekmesinde aç";
        openInTabBtn.Click += (_, _) =>
        {
            var url = _webView?.CoreWebView2?.Source;
            if (string.IsNullOrWhiteSpace(url)) url = GetServiceDef(_activeWebKey).Url;
            _onExecuteBrowserAction?.Invoke(new("open_url", url, "AI sekmede açıldı", "Aether AI"));
        };
        Grid.SetRow(openInTabBtn, 2);
        _webSidebarHost.Children.Add(openInTabBtn);
        sideSwitcher.Children.Add(_webSidebarHost);

        // 2) API Sessions Sidebar
        _apiSidebarHost = new DockPanel { Visibility = Visibility.Collapsed };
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
        _apiSidebarHost.Children.Add(newChatMainBtn);

        var exportBtn = MakeSubtleBtn("📤 Markdown Dışa Aktar");
        exportBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        exportBtn.Margin = new Thickness(0, 8, 0, 0);
        exportBtn.Click += (_, _) => ExportActiveSessionMarkdown();
        DockPanel.SetDock(exportBtn, Dock.Bottom);
        _apiSidebarHost.Children.Add(exportBtn);

        _sessionsListPanel = new StackPanel();
        _apiSidebarHost.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _sessionsListPanel
        });
        sideSwitcher.Children.Add(_apiSidebarHost);

        _sidebarBorder.Child = sideSwitcher;
        Grid.SetColumn(_sidebarBorder, 0);
        outerGrid.Children.Add(_sidebarBorder);

        // ── RIGHT MAIN STUDIO WORKSPACE ──
        var rightDock = new DockPanel { Margin = new Thickness(12, 10, 12, 12) };

        // Top Bar (Mode Switcher + Status + Mode-specific controls)
        var headerStack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var topBar = new DockPanel();

        var leftTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var toggleSideBtn = MakeSubtleBtn("☰");
        toggleSideBtn.Width = 28;
        toggleSideBtn.Padding = new Thickness(0);
        toggleSideBtn.Margin = new Thickness(0, 0, 8, 0);
        toggleSideBtn.ToolTip = "Kenar Çubuğunu Göster / Gizle";
        toggleSideBtn.Click += (_, _) =>
            _sidebarBorder.Visibility = _sidebarBorder.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        leftTop.Children.Add(toggleSideBtn);

        // Segmented Mode Pill: Online AI (API'siz) | API Sohbet
        var segBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(18, 22, 32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 10, 0)
        };
        var segStack = new StackPanel { Orientation = Orientation.Horizontal };
        _modeWebBtn = MakeSegmentBtn(LocalizationService.T("ai.mode_web"));
        _modeApiBtn = MakeSegmentBtn(LocalizationService.T("ai.mode_api"));
        _modeWebBtn.Click += async (_, _) => await SwitchModeAsync(webMode: true);
        _modeApiBtn.Click += async (_, _) => await SwitchModeAsync(webMode: false);
        segStack.Children.Add(_modeWebBtn);
        segStack.Children.Add(_modeApiBtn);
        segBorder.Child = segStack;
        leftTop.Children.Add(segBorder);

        _statusDot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _statusLabel = new TextBlock { Text = "Hazır", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 240, TextTrimming = TextTrimming.CharacterEllipsis };
        _speedBadge = new TextBlock { Text = "", Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        leftTop.Children.Add(_statusDot);
        leftTop.Children.Add(_statusLabel);
        leftTop.Children.Add(_speedBadge);
        topBar.Children.Add(leftTop);

        // Right controls for API Chat Mode
        _apiHeaderControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _providerCombo = new ComboBox { Width = 148, Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        _providerCombo.Items.Add("Gemini (API)");
        _providerCombo.Items.Add("Groq 70B (API)");
        _providerCombo.Items.Add("OpenAI / OpenRouter");
        _providerCombo.Items.Add("Ollama (Yerel)");
        _providerCombo.SelectedIndex = App.Settings.Data.AiProvider switch
        {
            "groq" => 1,
            "openai_compat" => 2,
            "ollama" => 3,
            _ => 0
        };
        _providerCombo.SelectionChanged += async (_, _) =>
        {
            if (_isWebMode) return;
            App.Settings.Data.AiProvider = GetSelectedApiProvider();
            App.Settings.Save();
            await RefreshApiProviderUiAsync();
        };

        _modelCombo = new ComboBox { Width = 165, Height = 28, IsEditable = true, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        _modelCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressModelSave) return;
            if (_modelCombo.SelectedItem is string s && !string.IsNullOrWhiteSpace(s))
            {
                App.Settings.Data.AiModel = s.Trim();
                App.Settings.Save();
            }
        };

        _personaCombo = new ComboBox { Width = 104, Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0), ToolTip = "Asistan Kişiliği" };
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

        _setupBtn = MakeSubtleBtn("API Gir");
        _setupBtn.Margin = new Thickness(0, 0, 5, 0);
        _setupBtn.Click += async (_, _) => await HandleSetupButtonClickAsync();

        var tuningBtn = MakeSubtleBtn("⚙");
        tuningBtn.Width = 28;
        tuningBtn.Padding = new Thickness(0);
        tuningBtn.ToolTip = "AI Parametreleri (Sıcaklık & Özel Sistem Komutu)";
        tuningBtn.Click += (_, _) => OpenTuningDialog();

        _apiHeaderControls.Children.Add(_providerCombo);
        _apiHeaderControls.Children.Add(_modelCombo);
        _apiHeaderControls.Children.Add(_personaCombo);
        _apiHeaderControls.Children.Add(_setupBtn);
        _apiHeaderControls.Children.Add(tuningBtn);
        DockPanel.SetDock(_apiHeaderControls, Dock.Right);
        topBar.Children.Add(_apiHeaderControls);

        headerStack.Children.Add(topBar);

        _topProgress = new ProgressBar
        {
            Height = 2.5,
            Minimum = 0,
            Maximum = 100,
            IsIndeterminate = true,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(22, 27, 38)),
            Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(0)
        };
        headerStack.Children.Add(_topProgress);

        DockPanel.SetDock(headerStack, Dock.Top);
        rightDock.Children.Add(headerStack);

        // Center Workspace Switcher (Online Web AI Canvas vs API Chat Canvas)
        var centerHost = new Grid();
        _webCanvasHost = BuildOnlineWebAiCanvas();
        centerHost.Children.Add(_webCanvasHost);

        (_apiCanvasHost, _chatPanel, _chatScroll, _includePageChk, _attachPill, _attachPillText, _inputBox, _sendBtn) = BuildApiChatCanvas();
        centerHost.Children.Add(_apiCanvasHost);

        rightDock.Children.Add(centerHost);
        Grid.SetColumn(rightDock, 1);
        outerGrid.Children.Add(rightDock);
        Content = outerGrid;

        PreviewKeyDown += (_, e) =>
        {
            if (!_isWebMode && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { StartNewSession(); e.Handled = true; }
            else if (!_isWebMode && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L) { _inputBox.Focus(); e.Handled = true; }
        };

        Loaded += async (_, _) =>
        {
            _sessions = LocalAiChatService.LoadSessions();
            StartNewSession(saveExisting: false);
            RebuildOnlineServicesSidebar();
            await SwitchModeAsync(_isWebMode);
        };

        Closing += (_, _) =>
        {
            _streamCts?.Cancel();
            PersistActiveSession();
            try { _webView?.Dispose(); _webView = null; } catch { }
        };
    }

    // ════════════════════════════════════════════════════════════════════════
    //  MODE 1: ONLINE AI HUB (API-FREE, SHARED PROFILE, OAUTH SAFE)
    // ════════════════════════════════════════════════════════════════════════

    private static OnlineAiServiceDef GetServiceDef(string? key) =>
        OnlineServices.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? OnlineServices[0];

    private Grid BuildOnlineWebAiCanvas()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Sleek Action & Active-Page Context Bridge Strip
        var bridgeBar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(17, 21, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var backBtn = MakeSubtleBtn("←");
        backBtn.Width = 28; backBtn.Height = 25; backBtn.Padding = new Thickness(0); backBtn.Margin = new Thickness(0, 0, 4, 0);
        backBtn.ToolTip = "Geri";
        backBtn.Click += (_, _) => { try { if (_webView?.CoreWebView2?.CanGoBack == true) _webView.CoreWebView2.GoBack(); } catch { } };
        row.Children.Add(backBtn);

        var reloadBtn = MakeSubtleBtn("↻");
        reloadBtn.Width = 28; reloadBtn.Height = 25; reloadBtn.Padding = new Thickness(0); reloadBtn.Margin = new Thickness(0, 0, 8, 0);
        reloadBtn.ToolTip = "Yenile";
        reloadBtn.Click += (_, _) => { try { _webView?.CoreWebView2?.Reload(); } catch { } };
        row.Children.Add(reloadBtn);

        row.Children.Add(new Border
        {
            Width = 1,
            Height = 16,
            Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        void AddBridgeChip(string label, string instruction)
        {
            var b = MakeSubtleBtn(label);
            b.Height = 25;
            b.FontSize = 11;
            b.Padding = new Thickness(9, 0, 9, 0);
            b.Margin = new Thickness(0, 0, 5, 0);
            b.Click += async (_, _) => await SendActivePageToOnlineAiAsync(instruction);
            row.Children.Add(b);
        }

        AddBridgeChip(LocalizationService.T("ai.summarize"), "Summarize this web page clearly in bullet points in the user's language:");
        AddBridgeChip(LocalizationService.T("ai.keypoints"), "List the 5 most important takeaways from this page:");
        AddBridgeChip(LocalizationService.T("ai.translate"), "Translate the main content of this page naturally:");
        AddBridgeChip(LocalizationService.T("ai.analyze"), "Analyze and explain the technical or complex parts of this page clearly:");

        var copyCtxBtn = MakeSubtleBtn(LocalizationService.T("ai.copy_ctx"));
        copyCtxBtn.Height = 25; copyCtxBtn.FontSize = 11; copyCtxBtn.Padding = new Thickness(9, 0, 9, 0);
        copyCtxBtn.Click += async (_, _) =>
        {
            try
            {
                var ctx = await _getPageContext();
                var snippet = (ctx.Text ?? "").Trim();
                if (snippet.Length > 8000) snippet = snippet[..8000] + "\n... (kısaltıldı)";
                Clipboard.SetText($"Sayfa: {ctx.Title} ({ctx.Url})\n\n{snippet}");
                _statusLabel.Text = "Aktif sayfa bağlamı panoya kopyalandı ✓";
            }
            catch { }
        };
        row.Children.Add(copyCtxBtn);

        bridgeBar.Child = row;
        Grid.SetRow(bridgeBar, 0);
        g.Children.Add(bridgeBar);

        // Rounded WebView2 Frame
        var frame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(15, 18, 25)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true
        };
        _webView = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 15, 18, 25)
        };
        frame.Child = _webView;
        Grid.SetRow(frame, 1);
        g.Children.Add(frame);
        return g;
    }

    private void RebuildOnlineServicesSidebar()
    {
        _webServicesPanel.Children.Clear();
        foreach (var svc in OnlineServices)
        {
            bool active = svc.Key.Equals(_activeWebKey, StringComparison.OrdinalIgnoreCase);
            Color accent;
            try { accent = (Color)ColorConverter.ConvertFromString(svc.AccentHex); }
            catch { accent = Color.FromRgb(56, 189, 248); }

            var card = new Border
            {
                Background = new SolidColorBrush(active ? Color.FromRgb(26, 34, 50) : Color.FromRgb(19, 23, 33)),
                BorderBrush = new SolidColorBrush(active ? accent : Color.FromArgb(18, 255, 255, 255)),
                BorderThickness = new Thickness(active ? 1.2 : 1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand
            };

            var dp = new DockPanel();
            var dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = new SolidColorBrush(accent),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dot, Dock.Left);
            dp.Children.Add(dot);

            var txtStack = new StackPanel();
            txtStack.Children.Add(new TextBlock
            {
                Text = svc.Name,
                FontSize = 12.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brushes.White
            });
            txtStack.Children.Add(new TextBlock
            {
                Text = svc.Subtitle,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(126, 140, 162)),
                Margin = new Thickness(0, 1, 0, 0)
            });
            dp.Children.Add(txtStack);
            card.Child = dp;

            var captured = svc;
            card.MouseEnter += (_, _) =>
            {
                if (!captured.Key.Equals(_activeWebKey, StringComparison.OrdinalIgnoreCase))
                    card.Background = new SolidColorBrush(Color.FromRgb(24, 30, 44));
            };
            card.MouseLeave += (_, _) =>
            {
                if (!captured.Key.Equals(_activeWebKey, StringComparison.OrdinalIgnoreCase))
                    card.Background = new SolidColorBrush(Color.FromRgb(19, 23, 33));
            };
            card.MouseLeftButtonUp += async (_, _) => await SelectOnlineServiceAsync(captured.Key);
            _webServicesPanel.Children.Add(card);
        }
    }

    private async Task EnsureWebViewReadyAsync()
    {
        if (_webView == null || _webInitStarted) return;
        _webInitStarted = true;
        try
        {
            var env = await BrowserTab.GetEnvironmentAsync(App.Settings.WebView2ProfileDir);
            await _webView.EnsureCoreWebView2Async(env);
            var core = _webView.CoreWebView2;
            if (core != null)
            {
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.IsGeneralAutofillEnabled = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;

                core.NavigationStarting += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    _topProgress.Visibility = Visibility.Visible;
                    _statusDot.Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    _statusLabel.Text = $"{GetServiceDef(_activeWebKey).Name} yükleniyor...";
                });

                core.NavigationCompleted += (_, args) => Dispatcher.BeginInvoke(() =>
                {
                    _topProgress.Visibility = Visibility.Collapsed;
                    _statusDot.Fill = new SolidColorBrush(args.IsSuccess ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
                    _statusLabel.Text = args.IsSuccess
                        ? $"{GetServiceDef(_activeWebKey).Name} hazır (API'siz)"
                        : $"{GetServiceDef(_activeWebKey).Name} yüklenirken uyarı oluştu";
                });

                // Allow Google / Microsoft / Apple OAuth login popups to work seamlessly!
                core.NewWindowRequested += (_, e) =>
                {
                    var uri = e.Uri ?? "";
                    bool isAuthPopup = uri.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("login.live.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("appleid.apple.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("auth0.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("auth.openai.com", StringComparison.OrdinalIgnoreCase)
                                    || uri.Contains("oauth", StringComparison.OrdinalIgnoreCase);
                    if (isAuthPopup)
                    {
                        // Let WebView2 open the native OAuth popup window so sign-in completes cleanly
                        e.Handled = false;
                    }
                    else if (!string.IsNullOrWhiteSpace(uri))
                    {
                        e.Handled = true;
                        _onExecuteBrowserAction?.Invoke(new("open_url", uri, "Bağlantı açıldı", "Aether AI"));
                    }
                };
            }
        }
        catch { _webInitStarted = false; }
    }

    private async Task SelectOnlineServiceAsync(string key)
    {
        var def = GetServiceDef(key);
        _activeWebKey = def.Key;
        App.Settings.Data.AiWebService = def.Key;
        App.Settings.Save();
        RebuildOnlineServicesSidebar();

        await EnsureWebViewReadyAsync();
        try
        {
            if (_webView?.CoreWebView2 != null)
                _webView.CoreWebView2.Navigate(def.Url);
        }
        catch { }
    }

    private async Task SendActivePageToOnlineAiAsync(string instruction)
    {
        try
        {
            var ctx = await _getPageContext();
            var snippet = (ctx.Text ?? "").Trim();
            if (snippet.Length > 6500) snippet = snippet[..6500] + "\n... (kısaltıldı)";
            var fullPrompt = $"{instruction}\n\nSayfa: {ctx.Title} ({ctx.Url})\n\n{snippet}";
            Clipboard.SetText(fullPrompt);

            if (_webView?.CoreWebView2 != null)
            {
                var jsPayload = JsonSerializer.Serialize(fullPrompt);
                await _webView.CoreWebView2.ExecuteScriptAsync($$"""
                    (() => {
                        const text = {{jsPayload}};
                        const selectors = [
                            '#prompt-textarea',
                            'div.ProseMirror[contenteditable="true"]',
                            'div.ql-editor[contenteditable="true"]',
                            'rich-textarea div[contenteditable="true"]',
                            'textarea[placeholder]',
                            'textarea',
                            'div[contenteditable="true"][role="textbox"]',
                            'div[contenteditable="true"]'
                        ];
                        let el = null;
                        for (const s of selectors) {
                            const found = document.querySelector(s);
                            if (found && found.offsetParent !== null) { el = found; break; }
                        }
                        if (!el) return 'copied';
                        el.focus();
                        if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
                            const setter = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value')?.set;
                            if (setter) setter.call(el, text); else el.value = text;
                            el.dispatchEvent(new Event('input', { bubbles: true }));
                        } else {
                            document.execCommand('selectAll', false, null);
                            document.execCommand('insertText', false, text);
                            if (!el.textContent || !el.textContent.trim()) el.textContent = text;
                            el.dispatchEvent(new InputEvent('input', { bubbles: true }));
                        }
                        return 'injected';
                    })();
                    """);
            }
            _statusLabel.Text = "Sayfa bağlamı sohbete aktarıldı & panoya kopyalandı ✓";
        }
        catch { }
    }

    private async Task SwitchModeAsync(bool webMode)
    {
        _isWebMode = webMode;
        App.Settings.Data.AiProvider = webMode ? "web_ai" : GetSelectedApiProvider();
        App.Settings.Save();

        StyleSegmentBtn(_modeWebBtn, webMode);
        StyleSegmentBtn(_modeApiBtn, !webMode);

        _webSidebarHost.Visibility = webMode ? Visibility.Visible : Visibility.Collapsed;
        _apiSidebarHost.Visibility = webMode ? Visibility.Collapsed : Visibility.Visible;
        _webCanvasHost.Visibility = webMode ? Visibility.Visible : Visibility.Collapsed;
        _apiCanvasHost.Visibility = webMode ? Visibility.Collapsed : Visibility.Visible;
        _apiHeaderControls.Visibility = webMode ? Visibility.Collapsed : Visibility.Visible;
        _speedBadge.Text = "";

        if (webMode)
        {
            await SelectOnlineServiceAsync(_activeWebKey);
        }
        else
        {
            _topProgress.Visibility = Visibility.Collapsed;
            await RefreshApiProviderUiAsync();
            _inputBox.Focus();
        }
    }

    // ════════════════════════════════════════════════════════════════════════
    //  MODE 2: OPTIONAL API CHAT STUDIO (GEMINI / GROQ / OPENAI / OLLAMA)
    // ════════════════════════════════════════════════════════════════════════

    private (Grid Host, StackPanel ChatPanel, ScrollViewer ChatScroll, CheckBox IncludePage, Border AttachPill, TextBlock AttachText, TextBox InputBox, Button SendBtn) BuildApiChatCanvas()
    {
        var g = new Grid { Visibility = Visibility.Collapsed };
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var chatPanel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        var chatScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = chatPanel
        };
        Grid.SetRow(chatScroll, 0);
        g.Children.Add(chatScroll);

        var composerWrap = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(18, 22, 31)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(0, 8, 0, 0)
        };
        var compStack = new StackPanel();

        var quickRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
        void AddQuickAction(string label, string prompt)
        {
            var b = MakeSubtleBtn(label);
            b.Height = 24; b.FontSize = 11; b.Padding = new Thickness(8, 0, 8, 0); b.Margin = new Thickness(0, 0, 5, 3);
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
        attachBtn.Height = 24; attachBtn.FontSize = 11; attachBtn.Padding = new Thickness(8, 0, 8, 0); attachBtn.Margin = new Thickness(0, 0, 5, 3);
        attachBtn.Click += (_, _) => AttachLocalFile();
        quickRow.Children.Add(attachBtn);
        compStack.Children.Add(quickRow);

        var attachPillText = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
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
        attachStack.Children.Add(attachPillText);
        attachStack.Children.Add(clearAttachBtn);
        var attachPill = new Border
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
        compStack.Children.Add(attachPill);

        var optRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var includePageChk = new CheckBox
        {
            Content = "Aktif sayfa içeriğini sohbete dahil et",
            IsChecked = false,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        optRow.Children.Add(includePageChk);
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
        var sendBtn = new Button
        {
            Content = "Gönder",
            Width = 86,
            Height = 36,
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        sendBtn.Click += async (_, _) =>
        {
            if (_isStreaming) { _streamCts?.Cancel(); return; }
            await SendCurrentInputAsync();
        };
        DockPanel.SetDock(sendBtn, Dock.Right);
        inputRow.Children.Add(sendBtn);

        var inputBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 36,
            MaxHeight = 130,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 13
        };
        inputBox.PreviewKeyDown += async (_, e) =>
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
        inputRow.Children.Add(inputBox);
        compStack.Children.Add(inputRow);
        composerWrap.Child = compStack;
        Grid.SetRow(composerWrap, 1);
        g.Children.Add(composerWrap);

        return (g, chatPanel, chatScroll, includePageChk, attachPill, attachPillText, inputBox, sendBtn);
    }

    private string GetSelectedApiProvider() => _providerCombo.SelectedIndex switch
    {
        1 => "groq",
        2 => "openai_compat",
        3 => "ollama",
        _ => "gemini"
    };

    private static Button MakeSubtleBtn(string text) => new()
    {
        Content = text,
        Height = 28,
        Padding = new Thickness(10, 0, 10, 0),
        Background = new SolidColorBrush(Color.FromRgb(25, 30, 42)),
        Foreground = new SolidColorBrush(Color.FromRgb(210, 220, 234)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        FontSize = 11.5,
        Cursor = Cursors.Hand
    };

    private static Button MakeSegmentBtn(string text) => new()
    {
        Content = text,
        Height = 24,
        Padding = new Thickness(10, 0, 10, 0),
        Background = Brushes.Transparent,
        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
        BorderThickness = new Thickness(0),
        FontSize = 11.5,
        FontWeight = FontWeights.SemiBold,
        Cursor = Cursors.Hand
    };

    private static void StyleSegmentBtn(Button b, bool active)
    {
        b.Background = active ? new SolidColorBrush(Color.FromRgb(42, 82, 152)) : Brushes.Transparent;
        b.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(148, 163, 184));
    }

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
        _activeSession.Provider = GetSelectedApiProvider();
        _activeSession.Model = (_modelCombo.Text ?? "").Trim();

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
    }

    private void LoadSession(AiChatSession session)
    {
        if (_isStreaming) _streamCts?.Cancel();
        PersistActiveSession();
        _activeSession = session;
        _chatPanel.Children.Clear();
        _speedBadge.Text = "";
        if (_activeSession.Messages.Count == 0) RenderWelcomeState();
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
                Text = "Henüz kayıtlı API sohbeti yok.\nTüm sohbetler AES-256-GCM ile şifreli saklanır.",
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
                Width = 20, Height = 20,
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

    private async Task RefreshApiProviderUiAsync()
    {
        var prov = GetSelectedApiProvider();
        _suppressModelSave = true;
        _modelCombo.Items.Clear();
        _modelCombo.IsEditable = true;

        if (prov == "gemini")
        {
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGeminiKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Gemini modelleri alınıyor..." : "Gemini API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API ✓" : "API Gir";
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
        }
        else if (prov == "groq")
        {
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGroqKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Groq modelleri alınıyor..." : "Groq API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API ✓" : "API Gir";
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
        }
        else if (prov == "openai_compat")
        {
            var baseUrl = App.Settings.Data.AiCustomBaseUrl ?? "https://openrouter.ai/api/v1";
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiCustomKey) || baseUrl.Contains("localhost");
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Modeller sorgulanıyor..." : "API / Endpoint ayarla";
            _setupBtn.Content = hasKey ? "API / URL ✓" : "API / URL Gir";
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
        }
        else
        {
            var (online, models) = await LocalAiChatService.ProbeOllamaModelsAsync();
            foreach (var m in models) _modelCombo.Items.Add(m);
            if (models.Count > 0) SelectSavedOrFirstModel();
            else _modelCombo.Text = string.IsNullOrWhiteSpace(App.Settings.Data.AiModel) ? "llama3.2" : App.Settings.Data.AiModel;
            _statusDot.Fill = new SolidColorBrush(online ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = online ? $"Ollama bağlı ({models.Count} model)" : "Ollama çevrimdışı";
            _setupBtn.Content = "Yenile";
        }
        _suppressModelSave = false;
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

    private async Task HandleSetupButtonClickAsync()
    {
        var prov = GetSelectedApiProvider();
        if (prov is "gemini" or "groq" or "openai_compat") PromptApiKey(prov);
        await RefreshApiProviderUiAsync();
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
                    : "OpenRouter (https://openrouter.ai/api/v1), OpenAI (https://api.openai.com/v1) veya LM Studio (http://localhost:1234/v1) adresini ve API anahtarını gir:"),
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
                Height = 34, Padding = new Thickness(10, 6, 10, 6),
                Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)), Foreground = Brushes.White, CaretBrush = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(urlBox);
            sp.Children.Add(new TextBlock { Text = "API Anahtarı", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 3) });
        }

        var pb = new PasswordBox
        {
            Height = 36, Padding = new Thickness(10, 7, 10, 7),
            Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), BorderThickness = new Thickness(1)
        };
        sp.Children.Add(pb);

        var save = new Button
        {
            Content = "Kaydet", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(16, 6, 16, 6), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand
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
            Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(18, 21, 28)), Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        var tempLbl = new TextBlock { Text = $"Yaratıcılık (Temperature): {App.Settings.Data.AiTemperature:0.0}", FontSize = 12, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 6) };
        var tempSlider = new Slider { Minimum = 0.0, Maximum = 1.2, TickFrequency = 0.1, IsSnapToTickEnabled = true, Value = Math.Clamp(App.Settings.Data.AiTemperature, 0.0, 1.2), Margin = new Thickness(0, 0, 0, 14) };
        tempSlider.ValueChanged += (_, _) => tempLbl.Text = $"Yaratıcılık (Temperature): {tempSlider.Value:0.0}";
        sp.Children.Add(tempLbl);
        sp.Children.Add(tempSlider);

        sp.Children.Add(new TextBlock { Text = "Özel Sistem Komutu (Opsiyonel)", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), Margin = new Thickness(0, 0, 0, 4) });
        var sysBox = new TextBox
        {
            Text = App.Settings.Data.AiSystemPrompt ?? "",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, Padding = new Thickness(8),
            Background = new SolidColorBrush(Color.FromRgb(12, 14, 20)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), FontSize = 12
        };
        sp.Children.Add(sysBox);

        var save = new Button
        {
            Content = "Kaydet", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(16, 6, 16, 6), Background = new SolidColorBrush(Color.FromRgb(56, 109, 189)),
            Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand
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
        box.Children.Add(new TextBlock { Text = "✦ Aether API Sohbet Stüdyosu", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        box.Children.Add(new TextBlock
        {
            Text = "Gemini, Groq 70B, OpenRouter/OpenAI veya Ollama ile şifreli sohbet geçmişi, kod kartları ve tarayıcı otomasyonu.",
            FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center, MaxWidth = 540, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16)
        });
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 580 };
        foreach (var starter in new[] { "Bu sayfayı maddeler halinde özetle", "War Thunder'da hangi indirimler var?", "C# ile hızlı bir AES-GCM örneği yaz", "150 dolar kaç TL?" })
        {
            var btn = MakeSubtleBtn(starter);
            btn.Margin = new Thickness(4);
            var prompt = starter;
            btn.Click += async (_, _) => { _inputBox.Text = prompt; await SendCurrentInputAsync(); };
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
            FontSize = 11, FontWeight = FontWeights.SemiBold,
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
        Text = text, IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        Foreground = new SolidColorBrush(Color.FromRgb(236, 239, 244)), FontSize = 13, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0)
    };

    private static void RenderRichMarkdownContent(StackPanel host, string fullText)
    {
        host.Children.Clear();
        if (string.IsNullOrEmpty(fullText)) { host.Children.Add(MakeReadOnlyTextBox("")); return; }
        var re = new Regex(@"```([a-zA-Z0-9_+#.-]*)\r?\n([\s\S]*?)```", RegexOptions.Compiled);
        int lastIdx = 0;
        foreach (Match m in re.Matches(fullText))
        {
            if (m.Index > lastIdx)
            {
                var prose = fullText[lastIdx..m.Index].Trim();
                if (!string.IsNullOrEmpty(prose)) host.Children.Add(MakeReadOnlyTextBox(prose));
            }
            var lang = string.IsNullOrWhiteSpace(m.Groups[1].Value) ? "kod" : m.Groups[1].Value.Trim();
            var code = m.Groups[2].Value.TrimEnd('\r', '\n');
            var codeCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(11, 14, 20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(42, 52, 70)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 7, 0, 7)
            };
            var codeStack = new StackPanel();
            var hdr = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(22, 27, 38)) };
            hdr.Children.Add(new TextBlock { Text = lang, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(125, 211, 252)), Margin = new Thickness(10, 5, 0, 5), VerticalAlignment = VerticalAlignment.Center });
            var copyCodeBtn = new Button
            {
                Content = "📋 Kodu Kopyala", Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(0), FontSize = 10.5, Padding = new Thickness(8, 4, 10, 4), Cursor = Cursors.Hand
            };
            var capturedCode = code;
            copyCodeBtn.Click += (_, _) => { try { Clipboard.SetText(capturedCode); copyCodeBtn.Content = "✓ Kopyalandı"; } catch { } };
            DockPanel.SetDock(copyCodeBtn, Dock.Right);
            hdr.Children.Add(copyCodeBtn);
            codeStack.Children.Add(hdr);
            codeStack.Children.Add(new TextBox
            {
                Text = code, IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)), FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
                FontSize = 12, Padding = new Thickness(10, 8, 10, 8), TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            codeCard.Child = codeStack;
            host.Children.Add(codeCard);
            lastIdx = m.Index + m.Length;
        }
        if (lastIdx < fullText.Length)
        {
            var tail = fullText[lastIdx..].Trim();
            if (!string.IsNullOrEmpty(tail)) host.Children.Add(MakeReadOnlyTextBox(tail));
        }
    }

    private void AttachAssistantFooterActions(StackPanel footer, string fullReply, bool isLast)
    {
        footer.Children.Clear();
        static Button MakeFooterBtn(string txt) => new()
        {
            Content = txt, Background = new SolidColorBrush(Color.FromRgb(26, 31, 43)), Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 200)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), BorderThickness = new Thickness(1),
            FontSize = 10.5, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 5, 0), Cursor = Cursors.Hand
        };
        var copyBtn = MakeFooterBtn("⎘ Kopyala");
        copyBtn.Click += (_, _) => { try { Clipboard.SetText(fullReply); copyBtn.Content = "✓ Kopyalandı"; } catch { } };
        footer.Children.Add(copyBtn);

        var noteBtn = MakeFooterBtn("✎ Nota Kaydet");
        noteBtn.Click += (_, _) =>
        {
            try
            {
                App.Vault.SaveNote(string.IsNullOrWhiteSpace(_activeSession.Title) ? "Aether AI Notu" : $"AI: {_activeSession.Title}", fullReply, "aether://ai");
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
        if (_activeSession.Messages[^1].Role == "assistant") _activeSession.Messages.RemoveAt(_activeSession.Messages.Count - 1);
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
                if (c.Action == "answer") replyLines.Add(c.Target);
                else { replyLines.Add(c.Summary + "."); _onExecuteBrowserAction?.Invoke(c); pills.Add(c.Summary); }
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

        var prov = GetSelectedApiProvider();
        var model = (_modelCombo.Text ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(model)) { App.Settings.Data.AiModel = model; App.Settings.Save(); }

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
                pageTitle = ctx.Title; pageUrl = ctx.Url; pageText = ctx.Text;
            }

            var reqMessages = new List<AiChatMessage>
            {
                new("system", LocalAiChatService.BuildAgentSystemPrompt(pageTitle, pageUrl, pageText, App.Settings.Data.AiPersona, App.Settings.Data.AiSystemPrompt, _attachedFileContent))
            };
            reqMessages.AddRange(_activeSession.Messages.TakeLast(16));
            reqMessages.Add(new("user", userText));

            aiBody.Text = "";
            var sw = Stopwatch.StartNew();
            var pendingBuf = new StringBuilder();
            var bufLock = new object();
            int tokenCount = 0;
            bool firstTok = true;
            long lastFlushMs = 0;

            var (ok, fullText, err) = await LocalAiChatService.StreamUnifiedChatAsync(
                prov, model, reqMessages,
                tok =>
                {
                    tokenCount++;
                    bool shouldFlush = false;
                    lock (bufLock)
                    {
                        pendingBuf.Append(tok);
                        long nowMs = sw.ElapsedMilliseconds;
                        if (firstTok || nowMs - lastFlushMs >= 40) { lastFlushMs = nowMs; shouldFlush = true; }
                    }
                    if (shouldFlush)
                    {
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            string chunk;
                            lock (bufLock) { chunk = pendingBuf.ToString(); pendingBuf.Clear(); }
                            if (string.IsNullOrEmpty(chunk)) return;
                            if (firstTok) { aiBody.Text = chunk; firstTok = false; }
                            else aiBody.AppendText(chunk);
                            double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                            _speedBadge.Text = $"⚡ {tokenCount / sec:0.0} tok/s";
                            _chatScroll.ScrollToEnd();
                        });
                    }
                },
                _streamCts.Token);

            sw.Stop();
            if (!ok)
            {
                aiBody.Text = $"⚠ {err}\n\nİpucu: API anahtarı olmadan devam etmek için üstten '🌐 Online AI (API'siz)' sekmesine geçebilirsiniz.";
                return;
            }

            var (cleanReply, actions) = LocalAiChatService.ExtractToolActions(fullText);
            bool wasCancelled = _streamCts.IsCancellationRequested;
            if (string.IsNullOrWhiteSpace(cleanReply)) cleanReply = actions.Count > 0 ? "İşlem uygulandı." : "(Yanıt durduruldu)";
            else if (wasCancelled) cleanReply += "\n\n*(Durduruldu)*";

            RenderRichMarkdownContent(aiHost, cleanReply);
            AttachAssistantFooterActions(aiFooter, cleanReply, isLast: true);
            foreach (var act in actions) await ExecuteToolActionAsync(act, aiFooter);

            _activeSession.Messages.Add(new("user", userText));
            _activeSession.Messages.Add(new("assistant", cleanReply));
            PersistActiveSession();
            if (!string.IsNullOrEmpty(_attachedFileContent)) ClearAttachedFile();
            _chatScroll.ScrollToEnd();
        }
        finally
        {
            _isStreaming = false;
            _sendBtn.Content = "Gönder";
            _sendBtn.Background = new SolidColorBrush(Color.FromRgb(56, 109, 189));
        }
    }

    private async Task ExecuteToolActionAsync(AiToolAction act, StackPanel footer)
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
