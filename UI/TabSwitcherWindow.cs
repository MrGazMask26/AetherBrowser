using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AetherV2.Core;
using AetherV2.Engine;

namespace AetherV2.UI;

/// <summary>
/// Innovative visual Ctrl+Tab / Ctrl+Shift+Tab MRU Tab Switcher HUD.
/// Floats cleanly over WebView2 HWND airspace with live thumbnail/video previews,
/// MRU or linear ordering, workspace scope toggle, inline mute/close, number-key jump,
/// mouse wheel support, and hardware-polled Ctrl-release commit.
/// </summary>
public sealed class TabSwitcherWindow : Window
{
    private readonly Func<bool, bool, IReadOnlyList<BrowserTab>> _getTabs;
    private readonly Func<string, string> _getWorkspaceName;
    private readonly Action<BrowserTab> _onCommitTab;
    private readonly Action<BrowserTab> _onCloseTab;
    private readonly Action<BrowserTab> _onToggleMute;
    private readonly Action _onClosedCallback;

    private readonly StackPanel _cardsPanel;
    private readonly ScrollViewer _cardsScroll;
    private readonly TextBlock _counterText;
    private readonly TextBlock _scopePillText;
    private readonly TextBlock _orderPillText;
    private readonly TextBlock _detailTitleText;
    private readonly TextBlock _detailUrlText;
    private readonly TextBlock _detailMetaText;

    private readonly DispatcherTimer _ctrlWatchTimer;
    private readonly List<BrowserTab> _items = [];
    private readonly List<Border> _cardBorders = [];
    private readonly Dictionary<BrowserTab, Image> _cardThumbImages = [];

    private int _selectedIndex;
    private bool _allWorkspaces;
    private bool _mruOrder = true;
    private bool _committedOrCancelled;
    private CancellationTokenSource? _liveFrameCts;

    private readonly Color _accentColor;
    private readonly SolidColorBrush _accentBrush;

    public TabSwitcherWindow(
        Window owner,
        Func<bool, bool, IReadOnlyList<BrowserTab>> getTabs,
        Func<string, string> getWorkspaceName,
        Action<BrowserTab> onCommitTab,
        Action<BrowserTab> onCloseTab,
        Action<BrowserTab> onToggleMute,
        Action onClosedCallback,
        int initialStep = +1)
    {
        Owner = owner;
        _getTabs = getTabs;
        _getWorkspaceName = getWorkspaceName;
        _onCommitTab = onCommitTab;
        _onCloseTab = onCloseTab;
        _onToggleMute = onToggleMute;
        _onClosedCallback = onClosedCallback;

        _accentColor = ParseAccentColor();
        _accentBrush = new SolidColorBrush(_accentColor);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = false;
        FlowDirection = LocalizationService.CurrentCode == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        double maxW = Math.Clamp((owner.ActualWidth > 200 ? owner.ActualWidth : 1200) - 96, 520, 1140);

        var rootBorder = new Border
        {
            MaxWidth = maxW,
            MinWidth = Math.Min(540, maxW),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(244, 18, 19, 25)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(24),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 36,
                ShadowDepth = 10,
                Opacity = 0.65
            }
        };

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── Row 0: Header Bar (Title, Scope Pill, Order Pill, Counter) ──
        var headerDock = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 0, 2, 12) };

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var accentDot = new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = _accentBrush,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var titleBlock = new TextBlock
        {
            Text = LocalizationService.T("ts.title"),
            Foreground = new SolidColorBrush(Color.FromRgb(242, 244, 250)),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleStack.Children.Add(accentDot);
        titleStack.Children.Add(titleBlock);
        DockPanel.SetDock(titleStack, Dock.Left);
        headerDock.Children.Add(titleStack);

        var rightPills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // Scope Toggle Pill (Current Workspace / All Workspaces)
        _scopePillText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(215, 222, 238)),
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        var scopePill = BuildHeaderPill(_scopePillText, () => ToggleScope());
        rightPills.Children.Add(scopePill);

        // Order Toggle Pill (MRU / Linear)
        _orderPillText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(215, 222, 238)),
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        var orderPill = BuildHeaderPill(_orderPillText, () => ToggleOrder());
        orderPill.Margin = new Thickness(8, 0, 0, 0);
        rightPills.Children.Add(orderPill);

        // Counter badge
        _counterText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(165, 175, 196)),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var counterBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(8, 0, 0, 0),
            Child = _counterText
        };
        rightPills.Children.Add(counterBorder);

        DockPanel.SetDock(rightPills, Dock.Right);
        headerDock.Children.Add(rightPills);
        Grid.SetRow(headerDock, 0);
        mainGrid.Children.Add(headerDock);

        // ── Row 1: Visual Card Carousel ──
        _cardsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        _cardsScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _cardsPanel,
            Padding = new Thickness(2, 4, 2, 6)
        };
        Grid.SetRow(_cardsScroll, 1);
        mainGrid.Children.Add(_cardsScroll);

        // ── Row 2: Focused Tab Detail & Shortcut Hint Bar ──
        var footerBorder = new Border
        {
            Margin = new Thickness(2, 10, 2, 0),
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            BorderThickness = new Thickness(1)
        };
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var detailStack = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var detailTop = new StackPanel { Orientation = Orientation.Horizontal };
        _detailTitleText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(240, 243, 250)),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Math.Max(220, maxW - 440)
        };
        _detailMetaText = new TextBlock
        {
            Foreground = _accentBrush,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(8, 1, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        detailTop.Children.Add(_detailTitleText);
        detailTop.Children.Add(_detailMetaText);

        _detailUrlText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(142, 152, 174)),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Math.Max(260, maxW - 380),
            Margin = new Thickness(0, 2, 0, 0)
        };
        detailStack.Children.Add(detailTop);
        detailStack.Children.Add(_detailUrlText);
        Grid.SetColumn(detailStack, 0);
        footerGrid.Children.Add(detailStack);

        var hintText = new TextBlock
        {
            Text = LocalizationService.T("ts.hints"),
            Foreground = new SolidColorBrush(Color.FromRgb(138, 148, 170)),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(hintText, 1);
        footerGrid.Children.Add(hintText);

        footerBorder.Child = footerGrid;
        Grid.SetRow(footerBorder, 2);
        mainGrid.Children.Add(footerBorder);

        rootBorder.Child = mainGrid;
        Content = rootBorder;

        PreviewKeyDown += OnSwitcherKeyDown;
        PreviewMouseWheel += OnSwitcherMouseWheel;
        Loaded += (_, _) =>
        {
            CenterOverOwner();
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, anim);
        };
        Closed += (_, _) =>
        {
            _ctrlWatchTimer?.Stop();
            CancelLiveFrame();
            _onClosedCallback();
        };

        _ctrlWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        _ctrlWatchTimer.Tick += (_, _) =>
        {
            if (_committedOrCancelled) return;
            if (!Win11Dwm.IsCtrlKeyDown())
                CommitSelection();
        };

        ReloadTabs(selectStep: initialStep);
        _ctrlWatchTimer.Start();
    }

    private Border BuildHeaderPill(TextBlock text, Action onClick)
    {
        var pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(10, 4, 10, 4),
            Cursor = Cursors.Hand,
            Child = text
        };
        pill.MouseEnter += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        pill.MouseLeave += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
        pill.MouseLeftButtonDown += (_, e) => { e.Handled = true; onClick(); };
        return pill;
    }

    private static Color ParseAccentColor()
    {
        try
        {
            if (Application.Current?.TryFindResource("AccentBrightBrush") is SolidColorBrush bright)
                return bright.Color;
            if (Application.Current?.TryFindResource("Accent1Brush") is SolidColorBrush acc1)
                return acc1.Color;
        }
        catch { }
        return Color.FromRgb(124, 92, 255);
    }

    private void CenterOverOwner()
    {
        if (Owner == null) return;
        UpdateLayout();
        double ownerLeft = Owner.Left;
        double ownerTop = Owner.Top;
        try
        {
            var topLeftPx = Owner.PointToScreen(new Point(0, 0));
            var src = PresentationSource.FromVisual(Owner);
            if (src?.CompositionTarget != null)
            {
                var topLeftDip = src.CompositionTarget.TransformFromDevice.Transform(topLeftPx);
                ownerLeft = topLeftDip.X;
                ownerTop = topLeftDip.Y;
            }
        }
        catch { }
        double ownerW = Owner.ActualWidth;
        double ownerH = Owner.ActualHeight;
        Left = ownerLeft + Math.Max(0, (ownerW - ActualWidth) / 2.0);
        Top = ownerTop + Math.Max(0, (ownerH - ActualHeight) / 2.0) - 18;
    }

    public void Step(int delta)
    {
        if (_items.Count == 0) return;
        _selectedIndex = (_selectedIndex + delta % _items.Count + _items.Count) % _items.Count;
        UpdateSelectionVisuals();
    }

    public void SelectByNumber(int oneBasedIndex)
    {
        int idx = oneBasedIndex - 1;
        if (idx >= 0 && idx < _items.Count)
        {
            _selectedIndex = idx;
            CommitSelection();
        }
    }

    public void ToggleScope()
    {
        _allWorkspaces = !_allWorkspaces;
        var currentSelected = _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;
        ReloadTabs(preserveTab: currentSelected);
    }

    public void ToggleOrder()
    {
        _mruOrder = !_mruOrder;
        var currentSelected = _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;
        ReloadTabs(preserveTab: currentSelected);
    }

    public void CloseHighlightedTab()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _items.Count) return;
        var target = _items[_selectedIndex];
        if (target.IsPinned) return;
        _onCloseTab(target);
        ReloadTabs(keepIndex: _selectedIndex);
    }

    public void ToggleMuteHighlightedTab()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _items.Count) return;
        var target = _items[_selectedIndex];
        _onToggleMute(target);
        ReloadTabs(preserveTab: target);
    }

    public void CommitSelection()
    {
        if (_committedOrCancelled) return;
        _committedOrCancelled = true;
        _ctrlWatchTimer.Stop();
        CancelLiveFrame();

        BrowserTab? chosen = (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : null;
        try { Close(); } catch { }
        if (chosen != null)
            _onCommitTab(chosen);
    }

    public void Cancel()
    {
        if (_committedOrCancelled) return;
        _committedOrCancelled = true;
        _ctrlWatchTimer.Stop();
        CancelLiveFrame();
        try { Close(); } catch { }
    }

    public bool HandleExternalKey(Key key, ModifierKeys mod)
    {
        if (key == Key.Tab)
        {
            Step(mod.HasFlag(ModifierKeys.Shift) ? -1 : +1);
            return true;
        }
        if (key is Key.Right or Key.Down) { Step(+1); return true; }
        if (key is Key.Left or Key.Up) { Step(-1); return true; }
        if (key == Key.Escape) { Cancel(); return true; }
        if (key == Key.Enter) { CommitSelection(); return true; }
        if (key is Key.W or Key.Delete) { CloseHighlightedTab(); return true; }
        if (key == Key.M) { ToggleMuteHighlightedTab(); return true; }
        if (key == Key.A) { ToggleScope(); return true; }
        if (key == Key.S) { ToggleOrder(); return true; }
        if (key >= Key.D1 && key <= Key.D9) { SelectByNumber((int)(key - Key.D1) + 1); return true; }
        if (key >= Key.NumPad1 && key <= Key.NumPad9) { SelectByNumber((int)(key - Key.NumPad1) + 1); return true; }
        return false;
    }

    private void OnSwitcherKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleExternalKey(key, Keyboard.Modifiers))
            e.Handled = true;
    }

    private void OnSwitcherMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Step(e.Delta < 0 ? +1 : -1);
    }

    private void ReloadTabs(int selectStep = 0, BrowserTab? preserveTab = null, int? keepIndex = null)
    {
        _items.Clear();
        _items.AddRange(_getTabs(_allWorkspaces, _mruOrder));

        _scopePillText.Text = _allWorkspaces
            ? $"◈ {LocalizationService.T("ts.scope_all")} (A)"
            : $"◈ {LocalizationService.T("ts.scope_ws")} (A)";
        _orderPillText.Text = _mruOrder
            ? $"↻ {LocalizationService.T("ts.order_mru")} (S)"
            : $"☰ {LocalizationService.T("ts.order_linear")} (S)";

        if (_items.Count == 0)
        {
            Cancel();
            return;
        }

        if (preserveTab != null)
        {
            int idx = _items.IndexOf(preserveTab);
            _selectedIndex = idx >= 0 ? idx : 0;
        }
        else if (keepIndex.HasValue)
        {
            _selectedIndex = Math.Clamp(keepIndex.Value, 0, _items.Count - 1);
        }
        else
        {
            _selectedIndex = (_items.Count > 1 && selectStep != 0)
                ? (selectStep > 0 ? 1 : _items.Count - 1)
                : 0;
        }

        RebuildCards();
        UpdateSelectionVisuals();
        if (IsLoaded) CenterOverOwner();
    }

    private void RebuildCards()
    {
        _cardsPanel.Children.Clear();
        _cardBorders.Clear();
        _cardThumbImages.Clear();

        for (int i = 0; i < _items.Count; i++)
        {
            int cardIdx = i;
            var tab = _items[i];

            var card = new Border
            {
                Width = 220,
                Height = 160,
                Margin = new Thickness(i == 0 ? 0 : 10, 2, 0, 2),
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromRgb(26, 28, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand,
                ClipToBounds = true
            };

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(108) });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ── Thumbnail / Preview Area ──
            var previewHost = new Grid
            {
                Background = BuildTabFallbackBrush(tab),
                ClipToBounds = true
            };

            var thumbImg = new Image
            {
                Source = tab.LastThumbnail,
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(thumbImg, BitmapScalingMode.HighQuality);
            _cardThumbImages[tab] = thumbImg;

            if (tab.LastThumbnail == null)
            {
                // Clean centered emblem placeholder when no thumbnail yet
                var placeholder = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.85
                };
                if (tab.Favicon != null)
                {
                    placeholder.Children.Add(new Image
                    {
                        Source = tab.Favicon,
                        Width = 30,
                        Height = 30,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }
                else
                {
                    placeholder.Children.Add(new TextBlock
                    {
                        Text = "◈",
                        FontSize = 26,
                        Foreground = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }
                previewHost.Children.Add(placeholder);
            }
            previewHost.Children.Add(thumbImg);

            // Subtle bottom gradient scrim over preview
            previewHost.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = 28,
                Background = new LinearGradientBrush(
                    Color.FromArgb(0, 18, 19, 25),
                    Color.FromArgb(175, 18, 19, 25),
                    90)
            });

            // Top-left index badge (1..9) + status badges
            var topLeftBadges = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(7, 7, 0, 0)
            };

            if (i < 9)
            {
                topLeftBadges.Children.Add(MakeMiniBadge(
                    (i + 1).ToString(),
                    Color.FromArgb(185, 16, 18, 24),
                    Color.FromRgb(210, 218, 236)));
            }
            if (tab.IsPinned)
            {
                topLeftBadges.Children.Add(MakeMiniBadge(
                    "📌",
                    Color.FromArgb(185, 16, 18, 24),
                    Color.FromRgb(250, 214, 120)));
            }
            if (tab.IsSleeping)
            {
                topLeftBadges.Children.Add(MakeMiniBadge(
                    "☾",
                    Color.FromArgb(185, 16, 18, 24),
                    Color.FromRgb(147, 197, 253)));
            }
            if (tab.IsAudible || tab.IsMuted)
            {
                var audioBadge = MakeMiniBadge(
                    tab.IsMuted ? "🔇" : "🔊",
                    tab.IsMuted ? Color.FromArgb(195, 120, 40, 48) : Color.FromArgb(200, _accentColor.R, _accentColor.G, _accentColor.B),
                    Colors.White);
                audioBadge.Cursor = Cursors.Hand;
                audioBadge.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    _onToggleMute(tab);
                    ReloadTabs(preserveTab: tab);
                };
                topLeftBadges.Children.Add(audioBadge);
            }
            previewHost.Children.Add(topLeftBadges);

            // Top-right close button (if not pinned)
            if (!tab.IsPinned)
            {
                var closeBtn = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(99),
                    Background = new SolidColorBrush(Color.FromArgb(175, 16, 18, 24)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 7, 7, 0),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = "✕",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Color.FromRgb(220, 226, 240)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                closeBtn.MouseEnter += (_, _) => closeBtn.Background = new SolidColorBrush(Color.FromRgb(215, 68, 78));
                closeBtn.MouseLeave += (_, _) => closeBtn.Background = new SolidColorBrush(Color.FromArgb(175, 16, 18, 24));
                closeBtn.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    _onCloseTab(tab);
                    ReloadTabs(keepIndex: Math.Min(_selectedIndex, Math.Max(0, _items.Count - 2)));
                };
                previewHost.Children.Add(closeBtn);
            }

            Grid.SetRow(previewHost, 0);
            cardGrid.Children.Add(previewHost);

            // ── Card Info Footer (Favicon + Title + Domain) ──
            var infoGrid = new Grid
            {
                Margin = new Thickness(10, 6, 10, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (tab.Favicon != null)
            {
                var fav = new Image
                {
                    Source = tab.Favicon,
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(fav, 0);
                infoGrid.Children.Add(fav);
            }
            else
            {
                var favDot = new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = _accentBrush,
                    Opacity = 0.75,
                    Margin = new Thickness(2, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(favDot, 0);
                infoGrid.Children.Add(favDot);
            }

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(tab.CurrentTitle) ? "Aether" : tab.CurrentTitle,
                Foreground = new SolidColorBrush(Color.FromRgb(236, 240, 248)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textStack.Children.Add(new TextBlock
            {
                Text = GetShortHost(tab.CurrentUrl),
                Foreground = new SolidColorBrush(Color.FromRgb(138, 148, 170)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(textStack, 1);
            infoGrid.Children.Add(textStack);

            Grid.SetRow(infoGrid, 1);
            cardGrid.Children.Add(infoGrid);

            card.Child = cardGrid;

            card.MouseEnter += (_, _) =>
            {
                if (_selectedIndex != cardIdx)
                {
                    _selectedIndex = cardIdx;
                    UpdateSelectionVisuals(scrollIntoView: false);
                }
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _selectedIndex = cardIdx;
                CommitSelection();
            };

            _cardBorders.Add(card);
            _cardsPanel.Children.Add(card);
        }
    }

    private void UpdateSelectionVisuals(bool scrollIntoView = true)
    {
        if (_items.Count == 0 || _selectedIndex < 0 || _selectedIndex >= _items.Count) return;

        for (int i = 0; i < _cardBorders.Count; i++)
        {
            bool sel = i == _selectedIndex;
            var card = _cardBorders[i];
            card.BorderBrush = sel
                ? _accentBrush
                : new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            card.BorderThickness = sel ? new Thickness(2.2) : new Thickness(1.2);
            card.Background = sel
                ? new SolidColorBrush(Color.FromRgb(34, 37, 49))
                : new SolidColorBrush(Color.FromRgb(25, 27, 35));
            card.Opacity = sel ? 1.0 : 0.80;
            card.Effect = sel
                ? new DropShadowEffect
                {
                    Color = _accentColor,
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.42
                }
                : null;
        }

        var active = _items[_selectedIndex];
        _counterText.Text = $"{_selectedIndex + 1} / {_items.Count}";
        _detailTitleText.Text = string.IsNullOrWhiteSpace(active.CurrentTitle) ? "Aether" : active.CurrentTitle;
        _detailUrlText.Text = FormatDisplayUrl(active.CurrentUrl);

        var wsName = _getWorkspaceName(active.WorkspaceId);
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(wsName)) metaParts.Add(wsName);
        if (!string.IsNullOrWhiteSpace(active.ContainerName)) metaParts.Add(active.ContainerName);
        if (active.IsAudible && !active.IsMuted) metaParts.Add("🔊");
        if (active.IsSleeping) metaParts.Add(LocalizationService.T("ts.sleeping"));
        _detailMetaText.Text = metaParts.Count > 0 ? "• " + string.Join(" • ", metaParts) : "";

        if (scrollIntoView && _selectedIndex < _cardBorders.Count)
        {
            var selCard = _cardBorders[_selectedIndex];
            selCard.BringIntoView();
        }

        RefreshLivePreviewForSelected(active);
    }

    private void RefreshLivePreviewForSelected(BrowserTab tab)
    {
        CancelLiveFrame();
        if (tab.IsSleeping) return;
        if (!_cardThumbImages.TryGetValue(tab, out var img)) return;

        var cts = new CancellationTokenSource();
        _liveFrameCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(75, cts.Token);
                if (cts.IsCancellationRequested) return;
                var frameTask = Dispatcher.InvokeAsync(() => tab.CaptureLiveHoverFrameAsync()).Task.Unwrap();
                var (frame, _) = await frameTask;
                if (cts.IsCancellationRequested || frame == null) return;
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!_committedOrCancelled && !cts.IsCancellationRequested)
                        img.Source = frame;
                });
            }
            catch { }
        });
    }

    private void CancelLiveFrame()
    {
        try { _liveFrameCts?.Cancel(); _liveFrameCts?.Dispose(); } catch { }
        _liveFrameCts = null;
    }

    private static Border MakeMiniBadge(string text, Color bg, Color fg) => new()
    {
        Background = new SolidColorBrush(bg),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(6, 2, 6, 2),
        Margin = new Thickness(0, 0, 4, 0),
        Child = new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(fg),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold
        }
    };

    private Brush BuildTabFallbackBrush(BrowserTab tab)
    {
        int hash = Math.Abs((GetShortHost(tab.CurrentUrl) + tab.CurrentTitle).GetHashCode());
        byte r = (byte)(24 + (hash % 24));
        byte g = (byte)(26 + ((hash / 7) % 24));
        byte b = (byte)(38 + ((hash / 13) % 30));
        return new LinearGradientBrush(
            Color.FromRgb(r, g, b),
            Color.FromRgb(18, 20, 28),
            45);
    }

    private static string GetShortHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "aether://newtab";
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (url.Contains("settings", StringComparison.OrdinalIgnoreCase)) return "aether://settings";
            if (url.Contains("whatsnew", StringComparison.OrdinalIgnoreCase)) return "aether://whatsnew";
            return "aether://newtab";
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return url;
    }

    private static string FormatDisplayUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return GetShortHost(url);
        return url;
    }
}
