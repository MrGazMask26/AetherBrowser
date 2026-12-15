using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AetherV2.Core;

namespace AetherV2.UI;

/// <summary>
/// Aether v2.15.0 Unified Built-in AI Chat &amp; Browser Agent Studio (Ctrl+Shift+O):
/// - Embedded Local AI (LLamaSharp / llama.cpp + Qwen 2.5 GGUF — zero Ollama, unloads on close!)
/// - Google Gemini 2.5 Flash / Pro (native SSE streaming, encrypted API key)
/// - Groq Cloud Llama 3.3 70B Versatile (500+ tok/s SSE streaming, encrypted API key)
/// - Optional Ollama local server
/// - Full multi-turn chat + page context + integrated mic + Google Assistant Browser Agent tools
/// </summary>
public class AiAssistantWindow : Window
{
    private readonly Func<Task<(string Title, string Url, string Text)>> _getPageContext;
    private readonly Action<BrowserAgentCommand>? _onExecuteBrowserAction;
    private readonly List<AiChatMessage> _history = [];
    private CancellationTokenSource? _streamCts;
    private bool _isStreaming;

    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusLabel;
    private readonly ComboBox _providerCombo;
    private readonly ComboBox _modelCombo;
    private readonly Button _setupBtn;
    private readonly ProgressBar _dlProgress;
    private readonly CheckBox _includePageChk;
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
        Width = 800;
        Height = 640;
        MinWidth = 600;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(14, 16, 20));
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Win11Dwm.ApplyWin11Frame(this, false);

        var root = new DockPanel { Margin = new Thickness(16) };

        // 1. Top Header Bar (Provider switcher + Model picker + Setup/Download + New Chat)
        var headerStack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var topBar = new DockPanel();

        var leftTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _statusDot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(52, 211, 153)), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _statusLabel = new TextBlock { Text = "Hazır", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        leftTop.Children.Add(_statusDot);
        leftTop.Children.Add(_statusLabel);
        topBar.Children.Add(leftTop);

        var rightTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _providerCombo = new ComboBox { Width = 158, Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
        _providerCombo.Items.Add("Gömülü AI (Offline)");
        _providerCombo.Items.Add("Gemini 2.5 (API)");
        _providerCombo.Items.Add("Groq 70B (API)");
        _providerCombo.Items.Add("Ollama (Yerel)");
        _providerCombo.SelectedIndex = App.Settings.Data.AiProvider switch
        {
            "gemini" => 1,
            "groq" => 2,
            "ollama" => 3,
            _ => 0
        };
        _providerCombo.SelectionChanged += async (_, _) =>
        {
            App.Settings.Data.AiProvider = GetSelectedProvider();
            App.Settings.Save();
            await RefreshProviderUiAsync();
        };

        _modelCombo = new ComboBox { Width = 175, Height = 28, IsEditable = true, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
        _modelCombo.SelectionChanged += (_, _) =>
        {
            if (GetSelectedProvider() == "embedded" && _modelCombo.SelectedIndex >= 0)
            {
                App.Settings.Data.AiEmbeddedModel = _modelCombo.SelectedIndex == 0 ? "qwen2.5-3b" : "qwen2.5-1.5b";
                App.Settings.Save();
                UpdateEmbeddedSetupButton();
            }
        };

        _setupBtn = MakeSubtleBtn("Modeli İndir");
        _setupBtn.Margin = new Thickness(0, 0, 6, 0);
        _setupBtn.Click += async (_, _) => await HandleSetupButtonClickAsync();

        var newChatBtn = MakeSubtleBtn("Yeni Sohbet");
        newChatBtn.Click += (_, _) => ResetChat();

        rightTop.Children.Add(_providerCombo);
        rightTop.Children.Add(_modelCombo);
        rightTop.Children.Add(_setupBtn);
        rightTop.Children.Add(newChatBtn);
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
            Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(29, 33, 42)),
            Foreground = new SolidColorBrush(Color.FromRgb(126, 154, 208)),
            BorderThickness = new Thickness(0)
        };
        headerStack.Children.Add(_dlProgress);

        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        // 2. Bottom Composer
        var composerWrap = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(21, 24, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 10, 0, 0)
        };
        var compStack = new StackPanel();

        var optRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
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
            Text = "Enter: Gönder  •  Shift+Enter: Yeni satır",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(hintTxt, Dock.Right);
        optRow.Children.Add(hintTxt);
        compStack.Children.Add(optRow);

        var inputRow = new DockPanel();
        _sendBtn = new Button
        {
            Content = "Gönder",
            Width = 82,
            Height = 36,
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(91, 118, 168)),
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
            MinHeight = 36,
            MaxHeight = 110,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Color.FromRgb(14, 16, 20)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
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

        Content = root;

        Loaded += async (_, _) =>
        {
            RenderWelcomeState();
            await RefreshProviderUiAsync();
            _inputBox.Focus();
        };
        Closing += (_, _) =>
        {
            _streamCts?.Cancel();
            // Free embedded GGUF model RAM immediately when AI window closes (0 MB idle!)
            LocalAiChatService.UnloadEmbeddedModel();
        };
    }

    private string GetSelectedProvider() => _providerCombo.SelectedIndex switch
    {
        1 => "gemini",
        2 => "groq",
        3 => "ollama",
        _ => "embedded"
    };

    private static Button MakeSubtleBtn(string text) => new()
    {
        Content = text,
        Height = 28,
        Padding = new Thickness(10, 0, 10, 0),
        Background = new SolidColorBrush(Color.FromRgb(29, 33, 42)),
        Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        FontSize = 11.5,
        Cursor = Cursors.Hand
    };

    private async Task RefreshProviderUiAsync()
    {
        var prov = GetSelectedProvider();
        _modelCombo.Items.Clear();

        if (prov == "embedded")
        {
            _modelCombo.IsEditable = false;
            _modelCombo.Items.Add("Qwen 2.5 3B (1.96 GB)");
            _modelCombo.Items.Add("Qwen 2.5 1.5B (1.04 GB)");
            _modelCombo.SelectedIndex = App.Settings.Data.AiEmbeddedModel == "qwen2.5-1.5b" ? 1 : 0;
            UpdateEmbeddedSetupButton();
        }
        else if (prov == "gemini")
        {
            _modelCombo.IsEditable = true;
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGeminiKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Canlı Gemini modelleri alınıyor..." : "Gemini API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API Anahtarı ✓" : "API Anahtarı Gir";
            _setupBtn.IsEnabled = true;

            var live = hasKey ? await LocalAiChatService.ProbeGeminiModelsAsync() : [];
            if (live.Count > 0)
            {
                foreach (var m in live) _modelCombo.Items.Add(m);
                _modelCombo.SelectedIndex = 0;
                _statusLabel.Text = $"Gemini hazır ({live.Count} canlı model)";
            }
            else
            {
                _modelCombo.Items.Add("gemini-2.5-flash");
                _modelCombo.Items.Add("gemini-2.5-flash-lite");
                _modelCombo.Items.Add("gemini-2.5-pro");
                _modelCombo.SelectedIndex = 0;
                if (hasKey) _statusLabel.Text = "Gemini hazır (varsayılan liste)";
            }
        }
        else if (prov == "groq")
        {
            _modelCombo.IsEditable = true;
            bool hasKey = !string.IsNullOrWhiteSpace(App.Settings.Data.AiGroqKey);
            _statusDot.Fill = new SolidColorBrush(hasKey ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = hasKey ? "Canlı Groq modelleri alınıyor..." : "Groq API anahtarı gerekli";
            _setupBtn.Content = hasKey ? "API Anahtarı ✓" : "API Anahtarı Gir";
            _setupBtn.IsEnabled = true;

            var live = hasKey ? await LocalAiChatService.ProbeGroqModelsAsync() : [];
            if (live.Count > 0)
            {
                foreach (var m in live) _modelCombo.Items.Add(m);
                _modelCombo.SelectedIndex = 0;
                _statusLabel.Text = $"Groq hazır ({live.Count} canlı model)";
            }
            else
            {
                _modelCombo.Items.Add("llama-3.3-70b-versatile");
                _modelCombo.Items.Add("llama-3.1-8b-instant");
                _modelCombo.SelectedIndex = 0;
            }
        }
        else
        {
            _modelCombo.IsEditable = true;
            var (online, models) = await LocalAiChatService.ProbeOllamaModelsAsync();
            foreach (var m in models) _modelCombo.Items.Add(m);
            if (models.Count > 0) _modelCombo.SelectedIndex = 0;
            else _modelCombo.Text = string.IsNullOrWhiteSpace(App.Settings.Data.AiModel) ? "llama3.2" : App.Settings.Data.AiModel;
            _statusDot.Fill = new SolidColorBrush(online ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
            _statusLabel.Text = online ? $"Ollama bağlı ({models.Count} model)" : "Ollama çevrimdışı";
            _setupBtn.Content = "Yenile";
            _setupBtn.IsEnabled = true;
        }
    }

    private void UpdateEmbeddedSetupButton()
    {
        var key = App.Settings.Data.AiEmbeddedModel;
        bool ready = LocalAiChatService.IsEmbeddedModelReady(key);
        _statusDot.Fill = new SolidColorBrush(ready ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36));
        _statusLabel.Text = ready ? $"Gömülü {key} hazır (%100 Offline)" : "Gömülü Qwen 2.5 modeli indirilmedi";
        _setupBtn.Content = ready ? "Model Hazır ✓" : "Modeli İndir";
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
        else if (prov is "gemini" or "groq")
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
            Title = provider == "gemini" ? "Google Gemini API Anahtarı" : "Groq API Anahtarı",
            Width = 440,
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
                ? "Ücretsiz anahtarını aistudio.google.com/apikey adresinden alıp buraya yapıştır (AES/DPAPI şifreli saklanır):"
                : "Ücretsiz anahtarını console.groq.com/keys adresinden alıp buraya yapıştır (AES/DPAPI şifreli saklanır):",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });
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
            Background = new SolidColorBrush(Color.FromRgb(91, 118, 168)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
        save.Click += (_, _) =>
        {
            var raw = (pb.Password ?? "").Trim();
            if (provider == "gemini") App.Settings.Data.AiGeminiKey = string.IsNullOrEmpty(raw) ? "" : LockSecurityCrypto.ProtectSecret(raw);
            else App.Settings.Data.AiGroqKey = string.IsNullOrEmpty(raw) ? "" : LockSecurityCrypto.ProtectSecret(raw);
            App.Settings.Save();
            dlg.Close();
        };
        sp.Children.Add(save);
        dlg.Content = sp;
        dlg.ShowDialog();
    }

    private void ResetChat()
    {
        _streamCts?.Cancel();
        _history.Clear();
        _chatPanel.Children.Clear();
        RenderWelcomeState();
    }

    private void RenderWelcomeState()
    {
        var box = new StackPanel { Margin = new Thickness(16, 36, 16, 20), HorizontalAlignment = HorizontalAlignment.Center };
        box.Children.Add(new TextBlock
        {
            Text = "Aether AI Stüdyo",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        box.Children.Add(new TextBlock
        {
            Text = "Gömülü Offline Qwen 2.5 veya Gemini 2.5 / Groq 70B ile sohbet et, sayfayı analiz et veya tarayıcıyı yönet.",
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 18)
        });

        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 580 };
        foreach (var starter in new[]
        {
            "Bu sayfayı maddeler halinde özetle",
            "War Thunder'da hangi indirimler var?",
            "Gaijin marketi aç ve karanlık modu aç",
            "Rastgele bir ÇGHB 2 skeci aç",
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

    private (TextBox BodyBox, StackPanel FooterPanel) AddChatBubble(bool isUser, string initialText)
    {
        if (_history.Count == 0 && _chatPanel.Children.Count == 1 && _chatPanel.Children[0] is StackPanel)
            _chatPanel.Children.Clear();

        var card = new Border
        {
            Background = new SolidColorBrush(isUser ? Color.FromRgb(32, 42, 62) : Color.FromRgb(21, 24, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(isUser ? (byte)40 : (byte)22, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = isUser ? new Thickness(80, 0, 0, 10) : new Thickness(0, 0, 50, 10),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Stretch
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = isUser ? "Sen" : "Aether AI",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(isUser ? Color.FromRgb(147, 197, 253) : Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 4)
        });

        var body = new TextBox
        {
            Text = initialText,
            IsReadOnly = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Color.FromRgb(236, 239, 244)),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(0)
        };
        stack.Children.Add(body);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        if (!isUser)
        {
            var copyBtn = new Button
            {
                Content = "Kopyala",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                BorderThickness = new Thickness(0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Padding = new Thickness(0, 2, 8, 2)
            };
            copyBtn.Click += (_, _) => { try { Clipboard.SetText(body.Text); copyBtn.Content = "Kopyalandı"; } catch { } };
            footer.Children.Add(copyBtn);
            stack.Children.Add(footer);
        }

        card.Child = stack;
        _chatPanel.Children.Add(card);
        _chatScroll.ScrollToEnd();
        return (body, footer);
    }

    private async Task SendCurrentInputAsync()
    {
        var userText = (_inputBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(userText)) return;
        _inputBox.Text = "";

        AddChatBubble(isUser: true, userText);
        var (aiBody, aiFooter) = AddChatBubble(isUser: false, "Düşünüyor...");

        // 1. Instant browser agent & chained commands (works 0ms even without LLM!)
        var directCmds = await BrowserAgentRouter.InterpretChainedCommandsAsync(userText);
        bool allDirect = directCmds.Count > 0 && directCmds.All(c =>
            c.Action is "open_url" or "open_extension" or "browser_cmd" or "answer"
                     or "set_timer" or "tab_list" or "tab_focus" or "tab_close" or "tab_mute"
                     or "set_volume" or "media_toggle" or "media_seek" or "media_speed" or "launch_app");
        if (allDirect)
        {
            var replyLines = new List<string>();
            foreach (var c in directCmds)
            {
                if (c.Action == "answer")
                {
                    replyLines.Add(c.Target);
                    if (!string.IsNullOrWhiteSpace(c.ExtraUrl))
                    {
                        var url = c.ExtraUrl;
                        var openBtn = MakeSubtleBtn("İlgili Sayfayı Aç");
                        openBtn.Height = 24;
                        openBtn.Click += (_, _) => _onExecuteBrowserAction?.Invoke(new BrowserAgentCommand("open_url", url, "Açılıyor", "Aether"));
                        aiFooter.Children.Add(openBtn);
                    }
                }
                else
                {
                    replyLines.Add(c.Summary + ".");
                    _onExecuteBrowserAction?.Invoke(c);
                    AddActionPill(aiFooter, c.Summary);
                }
            }
            aiBody.Text = string.Join("\n\n", replyLines);
            _history.Add(new("user", userText));
            _history.Add(new("assistant", aiBody.Text));
            _chatScroll.ScrollToEnd();
            return;
        }

        // 2. Unified Streaming AI Chat (Embedded Qwen 2.5 / Gemini 2.5 / Groq 70B / Ollama)
        var prov = GetSelectedProvider();
        var model = prov == "embedded" ? App.Settings.Data.AiEmbeddedModel : (_modelCombo.Text ?? "").Trim();

        _isStreaming = true;
        _sendBtn.Content = "Durdur";
        _sendBtn.Background = new SolidColorBrush(Color.FromRgb(153, 27, 27));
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
                new("system", LocalAiChatService.BuildAgentSystemPrompt(pageTitle, pageUrl, pageText))
            };
            reqMessages.AddRange(_history.TakeLast(16));
            reqMessages.Add(new("user", userText));

            aiBody.Text = prov == "embedded" ? "Gömülü Qwen 2.5 yükleniyor..." : "";
            bool firstTok = true;
            var (ok, fullText, err) = await LocalAiChatService.StreamUnifiedChatAsync(
                prov,
                model,
                reqMessages,
                tok => Dispatcher.BeginInvoke(() =>
                {
                    if (firstTok) { aiBody.Text = ""; firstTok = false; }
                    aiBody.Text += tok;
                    _chatScroll.ScrollToEnd();
                }),
                _streamCts.Token);

            if (!ok)
            {
                aiBody.Text = err;
                return;
            }

            var (cleanReply, actions) = LocalAiChatService.ExtractToolActions(aiBody.Text);
            aiBody.Text = string.IsNullOrWhiteSpace(cleanReply) ? "İşlem uygulandı." : cleanReply;
            _history.Add(new("user", userText));
            _history.Add(new("assistant", aiBody.Text));

            foreach (var act in actions)
                await ExecuteAgentToolAsync(act, aiFooter);
        }
        finally
        {
            _isStreaming = false;
            _sendBtn.Content = "Gönder";
            _sendBtn.Background = new SolidColorBrush(Color.FromRgb(91, 118, 168));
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
