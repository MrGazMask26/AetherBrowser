using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AetherV2.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AetherV2.Engine;

public record NavHistoryItem(string Url, string Title);
public record CapturedMediaItem(string Url, string StreamType, string Title, string Referer, long SizeBytes, string Origin = "");

/// <summary>
/// Native Microsoft Edge WebView2 Tab encapsulating GPU/QUIC/BFCache/SMTC Chromium flags,
/// multi-profile Private Mode isolation, zero white flash, dark mode, 0%-300% Volume Maximizer,
/// Mouse Gestures, Speedreader, Media Sniffer, Pinned/Group/Sleep state, and Back/Forward stack.
/// </summary>
public class BrowserTab : Grid
{
    private static readonly ConcurrentDictionary<string, Task<CoreWebView2Environment>> EnvTasks = new();

    private static string BuildChromiumEngineFlags()
    {
        var d = App.Settings?.Data;
        var gpuPref = d?.GpuPreference ?? "low_power";
        bool eco = d?.EcoMode == true;

        var flags = new List<string>
        {
            "--enable-quic",
            "--enable-smooth-scrolling",
            "--autoplay-policy=document-user-activation-required",
            "--enable-features=BackForwardCache,ParallelDownloading,HardwareMediaKeyHandling,MediaSessionService,UseEcoQoSForBackgroundProcess",
            "--disable-features=msWebOOUI,msPdfOOUI,Vulkan"
        };

        // Privacy & Network Hardening flags
        if (d == null || d.BlockWebRtcLeak)
            flags.Add("--force-webrtc-ip-handling-policy=disable_non_proxied_udp");
        if (d == null || d.BlockBeaconAndPings)
            flags.Add("--no-pings");

        var dohTemplate = (d?.DnsOverHttpsProvider ?? "system").ToLowerInvariant() switch
        {
            "cloudflare" => "https://cloudflare-dns.com/dns-query",
            "quad9" => "https://dns.quad9.net/dns-query",
            "adguard" => "https://dns.adguard-dns.com/dns-query",
            "google" => "https://dns.google/dns-query",
            _ => ""
        };
        if (!string.IsNullOrEmpty(dohTemplate))
        {
            flags.Add("--dns-over-https-mode=secure");
            flags.Add($"--dns-over-https-templates={dohTemplate}");
        }

        if (gpuPref == "no_gpu")
        {
            flags.Add("--disable-gpu");
            flags.Add("--disable-gpu-compositing");
            flags.Add("--disable-gpu-rasterization");
        }
        else if (gpuPref == "low_power" || eco)
        {
            // Prefer integrated power-saving GPU and avoid heavy 60fps VRAM rasterization
            flags.Add("--force_low_power_gpu");
            flags.Add("--disable-gpu-rasterization");
            flags.Add("--num-raster-threads=2");
        }
        else
        {
            flags.Add("--enable-gpu-rasterization");
            flags.Add("--enable-zero-copy");
            flags.Add("--ignore-gpu-blocklist");
        }

        if (eco)
        {
            flags.Add("--renderer-process-limit=4");
            flags.Add("--js-flags=--max-old-space-size=512");
        }
        else
        {
            flags.Add("--renderer-process-limit=8");
            flags.Add("--js-flags=--max-old-space-size=768");
        }

        return string.Join(' ', flags);
    }

    public WebView2 WebView { get; private set; }
    private readonly string _profileDir;
    private string _pendingUrl;
    private bool _initStarted;
    private bool _suppressAutoplayOnce;
    private bool _engineInvalidated;
    private volatile CoreWebView2? _readyCore;

    /// <summary>
    /// Thread-safe accessor for CoreWebView2. Never invalidates the engine if probed from a background
    /// thread (DependencyObject.VerifyAccess throws InvalidOperationException off the UI Dispatcher).
    /// </summary>
    public CoreWebView2? SafeCore
    {
        get
        {
            if (IsSleeping || _engineInvalidated) return null;
            if (!Dispatcher.CheckAccess()) return _readyCore;
            try
            {
                var c = WebView?.CoreWebView2;
                _readyCore = c;
                return c;
            }
            catch (InvalidOperationException)
            {
                _readyCore = null;
                _engineInvalidated = true;
                return null;
            }
            catch { return _readyCore; }
        }
    }

    public string CurrentUrl { get; private set; } = "";
    public string CurrentTitle { get; private set; } = "Yeni Sekme";
    public bool IsLoading { get; private set; }
    private ulong _activeNavId;
    private int _recentCrashCount;
    private long _recentCrashWindowStartTick;
    private readonly Queue<(long Tick, string Host, string Path)> _recentAutoNavs = new();
    private System.Windows.Threading.DispatcherTimer? _loadingWatchdog;

    private void SetLoadingState(bool loading, ulong navId = 0)
    {
        if (loading)
        {
            _activeNavId = navId;
            _loadingWatchdog ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
            _loadingWatchdog.Stop();
            _loadingWatchdog.Tick -= OnLoadingWatchdogTick;
            _loadingWatchdog.Tick += OnLoadingWatchdogTick;
            _loadingWatchdog.Start();
        }
        else
        {
            _loadingWatchdog?.Stop();
        }

        if (IsLoading == loading) return;
        IsLoading = loading;
        Dispatcher.BeginInvoke(() => LoadingChanged?.Invoke(this, loading));
    }

    private async void OnLoadingWatchdogTick(object? sender, EventArgs e)
    {
        _loadingWatchdog?.Stop();
        if (!IsLoading) return;
        try
        {
            var core = SafeCore;
            if (core == null) { SetLoadingState(false); return; }
            var rs = await core.ExecuteScriptAsync("document.readyState");
            if (rs != null && (rs.Contains("complete", StringComparison.OrdinalIgnoreCase) || rs.Contains("interactive", StringComparison.OrdinalIgnoreCase)))
                SetLoadingState(false);
        }
        catch { SetLoadingState(false); }
    }
    public BitmapImage? Favicon { get; set; }
    public bool IsPinned { get; set; }
    public string GroupName { get; set; } = "";
    public string GroupColor { get; set; } = "";
    public string WorkspaceId { get; set; } = "default";
    public string ContainerName { get; set; } = "";
    public System.Windows.Media.ImageSource? LastThumbnail { get; private set; }
    public double PlaybackSpeed { get; private set; } = 1.0;
    public bool IsTranslated { get; private set; }
    public string TranslatedTargetLang { get; private set; } = "";
    public string DetectedSourceLang { get; private set; } = "";
    public int TranslatedNodeCount { get; private set; }
    private CancellationTokenSource? _translateCts;
    public bool IsSleeping { get; private set; }
    public bool IsSuspended { get; private set; }
    public bool IsAudible
    {
        get
        {
            try { return SafeCore?.IsDocumentPlayingAudio == true; }
            catch { return false; }
        }
    }
    public int VolumePercent { get; private set; } = 100;
    public bool IsMuted { get; private set; }
    public double ZoomFactor { get; private set; } = 1.0;
    public int AutoReloadSeconds { get; private set; }
    public int AutoReloadRemaining { get; private set; }
    private System.Windows.Threading.DispatcherTimer? _autoReloadTimer;

    public void SetAutoReload(int seconds)
    {
        AutoReloadSeconds = Math.Max(0, seconds);
        AutoReloadRemaining = AutoReloadSeconds;
        if (AutoReloadSeconds <= 0)
        {
            _autoReloadTimer?.Stop();
            AutoReloadChanged?.Invoke(this);
            return;
        }
        _autoReloadTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _autoReloadTimer.Stop();
        _autoReloadTimer.Tick -= OnAutoReloadTick;
        _autoReloadTimer.Tick += OnAutoReloadTick;
        _autoReloadTimer.Start();
        AutoReloadChanged?.Invoke(this);
    }

    private void OnAutoReloadTick(object? sender, EventArgs e)
    {
        if (IsSleeping || AutoReloadSeconds <= 0) { _autoReloadTimer?.Stop(); return; }
        AutoReloadRemaining--;
        if (AutoReloadRemaining <= 0)
        {
            AutoReloadRemaining = AutoReloadSeconds;
            Reload();
        }
        AutoReloadChanged?.Invoke(this);
    }
    public DateTime LastActiveUtc { get; set; } = DateTime.MinValue;

    private static long _lastSaveAsContextMenuTick;
    private static long _saveAsModalDeactivatedTick;

    /// <summary>
    /// Called from MainWindow.OnWindowDeactivated to detect when Chromium's native
    /// "Save image/link/page as..." Win32 dialog takes focus right after a context menu.
    /// </summary>
    public static void NotifyHostWindowDeactivated()
    {
        long now = Environment.TickCount64;
        if (_lastSaveAsContextMenuTick > 0 && (now - _lastSaveAsContextMenuTick) < 15_000)
            _saveAsModalDeactivatedTick = now;
    }

    public int BlockedAdsOnPage { get; private set; }
    public int BlockedPopupsOnPage { get; private set; }
    public List<string> BlockedItemsLog { get; } = [];
    public List<CapturedMediaItem> CapturedVideos { get; } = [];
    private readonly HashSet<string> _capturedUrlSet = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _cachedHlsPlaylists = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte[]> _cachedSubtitles = new(StringComparer.OrdinalIgnoreCase);
    private double _pendingMediaSeekSec;
    private string _lastCapturedHlsUrl = "";
    private string _lastStrippedUrl = "";
    private long _lastStrippedTick;
    private string _lastHttpsUpgradeUrl = "";
    private long _lastHttpsUpgradeTick;

    private static bool IsLocalOrLanHost(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        var h = u.Host.ToLowerInvariant();
        return h == "localhost" || h == "127.0.0.1" || h == "::1" ||
               h.StartsWith("192.168.") || h.StartsWith("10.") || h.EndsWith(".local");
    }

    private static bool LooksLikeOAuthOrPaymentPopup(string url)
    {
        var low = (url ?? "").ToLowerInvariant();
        return low.Contains("accounts.google.com") || low.Contains("appleid.apple.com") ||
               low.Contains("login.microsoftonline.com") || low.Contains("login.live.com") ||
               low.Contains("discord.com/oauth2") || low.Contains("github.com/login/oauth") ||
               low.Contains("steamcommunity.com/openid") || low.Contains("/oauth") ||
               low.Contains("/auth/") || low.Contains("3dsecure") || low.Contains("checkout");
    }

    public Dictionary<string, string> GetCachedHlsPlaylistsSnapshot() =>
        new(_cachedHlsPlaylists, StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, byte[]> GetCachedSubtitlesSnapshot() =>
        new(_cachedSubtitles, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Fetches a URL directly inside WebView2's live Chromium network stack (real Chrome TLS, cookies, zstd/br)
    /// so Cloudflare-protected HLS playlists and segments download cleanly when .NET HttpClient gets 403.
    /// </summary>
    public async Task<byte[]?> FetchBytesViaBrowserAsync(string url, CancellationToken ct = default)
    {
        try
        {
            return await Dispatcher.InvokeAsync(async () =>
            {
                var c = SafeCore;
                if (c == null) return null;
                var urlJs = JsonSerializer.Serialize(url);
                var script = $$"""
                    (async () => {
                      try {
                        const r = await fetch({{urlJs}}, { credentials: 'include' });
                        if (!r.ok) return '';
                        const buf = await r.arrayBuffer();
                        const bytes = new Uint8Array(buf);
                        let bin = '';
                        const chunk = 0x8000;
                        for (let i = 0; i < bytes.length; i += chunk) {
                          bin += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
                        }
                        return btoa(bin);
                      } catch { return ''; }
                    })()
                    """;
                var raw = await c.ExecuteScriptAsync(script);
                if (string.IsNullOrWhiteSpace(raw) || raw == "null") return null;
                var b64 = JsonSerializer.Deserialize<string>(raw);
                if (string.IsNullOrWhiteSpace(b64)) return null;
                return Convert.FromBase64String(b64);
            }).Task.Unwrap();
        }
        catch { return null; }
    }

    // Per-tab Brave-style back/forward navigation stack
    private readonly List<NavHistoryItem> _navStack = [];
    private int _navIndex = -1;
    private int? _pendingJumpIndex;
    private string _activeTwitchChannel = "";
    private string? _contentFilterScriptId;

    private TaskCompletionSource<SpotifyPlaylistScanResult>? _spotifyScanTcs;
    private Action<int>? _spotifyScanProgress;

    public event Action<BrowserTab, string>? TitleChanged;
    public event Action<BrowserTab, string>? UrlChanged;
    public event Action<BrowserTab, bool>? LoadingChanged;
    public event Action<BrowserTab, string, bool>? NewTabRequested;
    public event Action<BrowserTab, string>? LinkHovered;
    public event Action<BrowserTab, string>? GestureTriggered;
    public event Action<BrowserTab>? WebViewFocused;
    public event Action<BrowserTab>? VideoRectChanged;
    public (double Left, double Top, double Right, double Bottom, bool Visible) LastVideoRect { get; private set; }
    public event Action<BrowserTab, string>? AdBlocked;
    public event Action<BrowserTab, CapturedMediaItem>? MediaDetected;
    public event Action<BrowserTab, bool>? FullscreenRequested;
    public event Action<BrowserTab, CoreWebView2DownloadOperation>? NativeDownloadStarted;
    public event Action<BrowserTab, string>? SettingsActionReceived;
    public event Action<BrowserTab, string>? PeekLinkRequested;
    public event Action<BrowserTab>? TranslationStateChanged;
    public event Action<BrowserTab, string, string>? SelectionActionRequested;
    public event Action<BrowserTab, string, string, string>? LoginSubmitted; // host, username, password
    public event Action<BrowserTab>? AudioStateChanged;
    public event Action<BrowserTab>? AutoReloadChanged;
    public event Action<BrowserTab, string, string>? ContextActionRequested;
    public event Action<BrowserTab, string>? AetherDmDownloadRequested;
    public event Func<System.Windows.Input.ModifierKeys, System.Windows.Input.Key, bool>? ShortcutIntercepted;
    public event Action<BrowserTab, CoreWebView2ProcessFailedKind>? EngineCrashed;

    public BrowserTab(
        string profileDir,
        string initialUrl,
        string workspaceId = "default",
        string containerName = "",
        bool startSleeping = false,
        string? initialTitle = null,
        bool suppressAutoplayOnce = false)
    {
        _profileDir = profileDir;
        _pendingUrl = initialUrl;
        CurrentUrl = initialUrl;
        _suppressAutoplayOnce = suppressAutoplayOnce;
        if (!string.IsNullOrWhiteSpace(initialTitle))
            CurrentTitle = initialTitle;
        else if (Uri.TryCreate(initialUrl, UriKind.Absolute, out var initUri) &&
                 (initUri.Scheme == "http" || initUri.Scheme == "https"))
            CurrentTitle = initUri.Host;
        WorkspaceId = string.IsNullOrWhiteSpace(workspaceId) ? "default" : workspaceId;
        ContainerName = containerName ?? "";
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        WebView = CreateWebViewControl();
        if (startSleeping)
        {
            IsSleeping = true;
        }
        else
        {
            Children.Add(WebView);
        }
        SizeChanged += (_, _) => SyncViewportBounds();
        Loaded += (_, _) =>
        {
            if (!IsSleeping && !_initStarted)
            {
                _initStarted = true;
                _ = InitWebViewAsync();
            }
            SyncViewportBounds();
        };
    }

    public void SyncViewportBounds()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            try
            {
                WebView.InvalidateMeasure();
                WebView.InvalidateArrange();
                WebView.UpdateLayout();
                var m = typeof(System.Windows.Interop.HwndHost).GetMethod(
                    "UpdateWindowPos",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                m?.Invoke(WebView, null);
            }
            catch { }
        });
    }

    private static WebView2 CreateWebViewControl() => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        DefaultBackgroundColor = Color.FromArgb(255, 18, 20, 26) // #12141A zero white flash!
    };

    public static void InvalidateEnvironmentCache(string? profileDir = null)
    {
        if (string.IsNullOrWhiteSpace(profileDir))
            EnvTasks.Clear();
        else
            EnvTasks.TryRemove(Path.GetFullPath(profileDir), out _);
    }

    public static Task<CoreWebView2Environment> GetEnvironmentAsync(string profileDir)
    {
        var key = Path.GetFullPath(profileDir);
        if (EnvTasks.TryGetValue(key, out var existing) && (existing.IsFaulted || existing.IsCanceled))
            EnvTasks.TryRemove(key, out _);

        return EnvTasks.GetOrAdd(key, async k =>
        {
            Directory.CreateDirectory(k);
            try
            {
                var opts = new CoreWebView2EnvironmentOptions(BuildChromiumEngineFlags())
                {
                    AreBrowserExtensionsEnabled = true,
                    Language = LocalizationService.GetWebViewLocale()
                };
                return await CoreWebView2Environment.CreateAsync(null, k, opts);
            }
            catch
            {
                return await CoreWebView2Environment.CreateAsync(null, k, null);
            }
        });
    }

    private static readonly HashSet<string> _bootstrappedProfiles = new(StringComparer.OrdinalIgnoreCase);

    public string GetEffectiveUserAgent()
    {
        try
        {
            var ua = SafeCore?.Settings.UserAgent;
            if (!string.IsNullOrWhiteSpace(ua)) return ua;
        }
        catch { }
        return !string.IsNullOrWhiteSpace(_defaultDesktopUserAgent) ? _defaultDesktopUserAgent : DesktopUaFallback;
    }

    public async Task<string> GetCookieHeaderAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (!Dispatcher.CheckAccess())
        {
            try { return await Dispatcher.InvokeAsync(() => GetCookieHeaderAsync(url)).Task.Unwrap(); }
            catch { return ""; }
        }
        var core = SafeCore;
        if (core == null) return "";
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(url);
            if (cookies == null || cookies.Count == 0) return "";
            return string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
        }
        catch { return ""; }
    }

    private static readonly ConcurrentDictionary<string, byte> SessionAllowedThreatHosts = new(StringComparer.OrdinalIgnoreCase);

    public void ApplyTrackingPreventionLevel(CoreWebView2? targetCore = null)
    {
        var c = targetCore ?? SafeCore;
        if (c == null) return;
        try
        {
            c.Profile.PreferredTrackingPreventionLevel = (App.Settings.Data.TrackingPreventionLevel ?? "balanced").ToLowerInvariant() switch
            {
                "off" => CoreWebView2TrackingPreventionLevel.None,
                "basic" => CoreWebView2TrackingPreventionLevel.Basic,
                "strict" => CoreWebView2TrackingPreventionLevel.Strict,
                _ => CoreWebView2TrackingPreventionLevel.Balanced
            };
        }
        catch { }
    }

    public async Task<bool> ClearAllBrowsingDataAsync()
    {
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            await core.Profile.ClearBrowsingDataAsync(
                CoreWebView2BrowsingDataKinds.Cookies |
                CoreWebView2BrowsingDataKinds.LocalStorage |
                CoreWebView2BrowsingDataKinds.IndexedDb |
                CoreWebView2BrowsingDataKinds.CacheStorage |
                CoreWebView2BrowsingDataKinds.DiskCache |
                CoreWebView2BrowsingDataKinds.BrowsingHistory |
                CoreWebView2BrowsingDataKinds.GeneralAutofill);
            return true;
        }
        catch { return false; }
    }

    public async Task<bool> ClearContainerBrowsingDataAsync()
    {
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            await core.Profile.ClearBrowsingDataAsync(
                CoreWebView2BrowsingDataKinds.Cookies |
                CoreWebView2BrowsingDataKinds.LocalStorage |
                CoreWebView2BrowsingDataKinds.IndexedDb |
                CoreWebView2BrowsingDataKinds.CacheStorage);
            return true;
        }
        catch { return false; }
    }

    private static string SanitizeProfileId(string raw)
    {
        var map = raw.Replace('İ', 'I').Replace('ı', 'i').Replace('Ş', 'S').Replace('ş', 's')
                     .Replace('Ğ', 'G').Replace('ğ', 'g').Replace('Ü', 'U').Replace('ü', 'u')
                     .Replace('Ö', 'O').Replace('ö', 'o').Replace('Ç', 'C').Replace('ç', 'c');
        var clean = new string(map.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        return string.IsNullOrEmpty(clean) ? "Default" : clean;
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var env = await GetEnvironmentAsync(_profileDir);
            bool isPrivateProfile = _profileDir.Contains("aether_v2_private_", StringComparison.OrdinalIgnoreCase);
            string profileKey = string.IsNullOrWhiteSpace(ContainerName)
                ? (isPrivateProfile ? _profileDir : "Default")
                : $"{(isPrivateProfile ? _profileDir : "Main")}|AetherContainer_{SanitizeProfileId(ContainerName)}";
            async Task EnsureCoreAsync(CoreWebView2Environment targetEnv)
            {
                if (!string.IsNullOrWhiteSpace(ContainerName) || isPrivateProfile)
                {
                    // #4 True Chromium Multi-Account Container Isolation + True In-Memory InPrivate Mode!
                    var ctrlOpts = targetEnv.CreateCoreWebView2ControllerOptions();
                    ctrlOpts.ProfileName = string.IsNullOrWhiteSpace(ContainerName)
                        ? "AetherPrivate"
                        : $"AetherContainer_{SanitizeProfileId(ContainerName)}";
                    ctrlOpts.IsInPrivateModeEnabled = isPrivateProfile;
                    await WebView.EnsureCoreWebView2Async(targetEnv, ctrlOpts);
                }
                else
                {
                    await WebView.EnsureCoreWebView2Async(targetEnv);
                }
            }

            try
            {
                await EnsureCoreAsync(env);
            }
            catch (System.Runtime.InteropServices.COMException comEx) when ((uint)comEx.HResult == 0x8007139F)
            {
                // Auto-recover from ERROR_INVALID_STATE (0x8007139F) caused by mismatched/stale WebView2 environment options
                InvalidateEnvironmentCache(_profileDir);
                App.ActivityLog.Log("SYS", "WARN", "WebView2 profil çakışması (0x8007139F) algılandı — varsayılan ortamla kurtarılıyor...");
                var fallbackEnv = await CoreWebView2Environment.CreateAsync(null, _profileDir, null);
                EnvTasks[Path.GetFullPath(_profileDir)] = Task.FromResult(fallbackEnv);
                await EnsureCoreAsync(fallbackEnv);
            }
            var core = WebView.CoreWebView2;
            _readyCore = core;
            _engineInvalidated = false;
            try { _defaultDesktopUserAgent = core.Settings.UserAgent ?? ""; } catch { }

            ApplyPreferredColorScheme(IsCurrentThemeLight());
            ApplyMemoryTargetLevel(App.Settings.Data.EcoMode);
            ApplyTrackingPreventionLevel(core);
            if (IsMobileUserAgent)
                SetMobileUserAgent(true, reloadIfReady: false);
            if (Math.Abs(ZoomFactor - 1.0) > 0.01)
                try { WebView.ZoomFactor = ZoomFactor; } catch { }

            // #1 Auto-load saved unpacked Chrome/Edge extensions once per profile (including Container profiles!)
            if (App.Settings.Data.InstalledExtensionPaths.Count > 0 && _bootstrappedProfiles.Add(profileKey))
            {
                foreach (var extDir in App.Settings.Data.InstalledExtensionPaths.ToList())
                {
                    if (Directory.Exists(extDir))
                        try { await core.Profile.AddBrowserExtensionAsync(extDir); } catch { }
                }
            }

            var s = core.Settings;
            s.IsScriptEnabled = true;
            s.AreDefaultScriptDialogsEnabled = true;
            s.IsWebMessageEnabled = true;
            s.AreDevToolsEnabled = true;
            s.IsStatusBarEnabled = false;
            try { s.AreBrowserAcceleratorKeysEnabled = false; } catch { }
            try { s.IsSwipeNavigationEnabled = true; } catch { }
            try { s.IsPinchZoomEnabled = true; } catch { }
            try { s.IsGeneralAutofillEnabled = false; } catch { }
            try { s.IsPasswordAutosaveEnabled = false; } catch { }

            // Use native Chromium/WebView2 SSL handling (silent for broken 3rd-party subresources, clean in-tab interstitial for main pages)

            // Standard Browser HTTP Basic Authentication dialog (router/intranet/protected endpoints)
            core.BasicAuthenticationRequested += (_, args) =>
            {
                try
                {
                    var deferral = args.GetDeferral();
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        try
                        {
                            var creds = ShowBasicAuthPrompt(args.Uri ?? "", args.Challenge ?? "");
                            if (creds.HasValue)
                            {
                                args.Response.UserName = creds.Value.User;
                                args.Response.Password = creds.Value.Password;
                            }
                            else
                            {
                                args.Cancel = true;
                            }
                        }
                        catch { try { args.Cancel = true; } catch { } }
                        finally { deferral.Complete(); }
                    });
                }
                catch { }
            };

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

            // #22 Site Permissions Manager + v2.10 Per-Site Profiles
            core.PermissionRequested += (_, args) =>
            {
                try
                {
                    var host = Uri.TryCreate(args.Uri, UriKind.Absolute, out var pu) ? pu.Host : "";
                    var kind = args.PermissionKind.ToString();
                    if (!string.IsNullOrEmpty(host) && App.Settings.Data.SiteProfiles.TryGetValue(host, out var prof))
                    {
                        string? rule = args.PermissionKind switch
                        {
                            CoreWebView2PermissionKind.Camera => prof.Camera,
                            CoreWebView2PermissionKind.Microphone => prof.Microphone,
                            CoreWebView2PermissionKind.Notifications => prof.Notifications,
                            _ => null
                        };
                        if (rule == "allow") { args.State = CoreWebView2PermissionState.Allow; args.Handled = true; return; }
                        if (rule == "deny") { args.State = CoreWebView2PermissionState.Deny; args.Handled = true; return; }
                    }
                    if (!string.IsNullOrEmpty(host) &&
                        App.Settings.Data.SitePermissions.TryGetValue(host, out var map) &&
                        map.TryGetValue(kind, out var saved))
                    {
                        args.State = saved == "allow" ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                        args.Handled = true;
                    }
                }
                catch { }
            };

            core.NavigationStarting += (_, args) =>
            {
                lock (_capturedPageImages) { _capturedPageImages.Clear(); _capturedPageImageSet.Clear(); }
                // Immediately clear Blink AutoDarkMode override when leaving HTTP(S) for internal pages (newtab/settings/about:blank)
                if (string.IsNullOrEmpty(args.Uri) || !args.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    _ = ApplyNativeAutoDarkModeAsync(core, false);

                // Runaway client-side reload / SSO auth-loop circuit breaker (e.g. live.warthunder.com GSEA /auth/login <-> /feed/all loop)
                if (!args.IsUserInitiated && Uri.TryCreate(args.Uri, UriKind.Absolute, out var navUri) &&
                    (navUri.Scheme == "http" || navUri.Scheme == "https"))
                {
                    long nowLoopTick = Environment.TickCount64;
                    while (_recentAutoNavs.Count > 0 && nowLoopTick - _recentAutoNavs.Peek().Tick > 10_000)
                        _recentAutoNavs.Dequeue();

                    var nHost = navUri.Host.ToLowerInvariant();
                    var nPath = navUri.AbsolutePath.ToLowerInvariant();
                    int sameHostCount = 0;
                    int samePathCount = 0;
                    int authBounceCount = 0;
                    foreach (var entry in _recentAutoNavs)
                    {
                        if (entry.Host == nHost)
                        {
                            sameHostCount++;
                            if (entry.Path == nPath) samePathCount++;
                            if (entry.Path.Contains("/auth/login") || entry.Path.Contains("/auth/logout") || entry.Path.Contains("/sso"))
                                authBounceCount++;
                        }
                    }

                    bool isAuthPath = nPath.Contains("/auth/login") || nPath.Contains("/auth/logout") || nPath.Contains("/sso");
                    if (samePathCount >= 2 || (isAuthPath && authBounceCount >= 1) || sameHostCount >= 5)
                    {
                        args.Cancel = true;
                        SetLoadingState(false);
                        App.ActivityLog.Log("NAV", "WARN", $"Sonsuz yenileme/oturum döngüsü durduruldu: {args.Uri}");
                        return;
                    }
                    _recentAutoNavs.Enqueue((nowLoopTick, nHost, nPath));
                }
                else if (args.IsUserInitiated)
                {
                    _recentAutoNavs.Clear();
                }

                // Top-level Phishing, Malware & IDN Homograph Navigation Shield
                if (App.Settings.Data.ShieldsPhishingGuard &&
                    args.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    ShieldsService.CheckNavigationThreat(args.Uri, out var threatCat, out var threatReason))
                {
                    var threatHost = Uri.TryCreate(args.Uri, UriKind.Absolute, out var tu) ? tu.Host : args.Uri;
                    if (!SessionAllowedThreatHosts.ContainsKey(threatHost))
                    {
                        args.Cancel = true;
                        SetLoadingState(false);
                        BlockedAdsOnPage++;
                        RecordBlockedLog($"! {threatCat}: {threatHost}");
                        App.ActivityLog.Log("SHIELD", "WARN", $"Tehlikeli site engellendi ({threatCat}): {args.Uri}");
                        var html = PrivacyAndPowerService.BuildPhishingInterstitialHtml(args.Uri, threatHost, threatCat, threatReason);
                        Dispatcher.BeginInvoke(() =>
                        {
                            try { core.NavigateToString(html); } catch { }
                            AdBlocked?.Invoke(this, args.Uri);
                        });
                        return;
                    }
                }

                // #7 Automatic URL Tracking Parameter Stripper (skip redirects & OAuth/login flows, 60s loop guard)
                if (App.Settings.Data.StripTrackingParams && !args.IsRedirected &&
                    args.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    !LooksLikeOAuthOrPaymentPopup(args.Uri))
                {
                    var cleaned = PrivacyAndPowerService.StripTrackingParameters(args.Uri);
                    long nowTick = Environment.TickCount64;
                    if (!string.Equals(cleaned, args.Uri, StringComparison.Ordinal) &&
                        !(string.Equals(cleaned, _lastStrippedUrl, StringComparison.OrdinalIgnoreCase) && nowTick - _lastStrippedTick < 60_000))
                    {
                        _lastStrippedUrl = cleaned;
                        _lastStrippedTick = nowTick;
                        args.Cancel = true;
                        App.ActivityLog.Log("PRIVACY", "INFO", $"Takip parametreleri temizlendi: {cleaned}");
                        Dispatcher.BeginInvoke(() => core.Navigate(cleaned));
                        return;
                    }
                }
                // Automatic HTTPS-Only upgrade on link/redirect navigations (skips localhost/LAN + 60s loop guard)
                if (App.Settings.Data.ShieldsHttpsOnly && !args.IsRedirected &&
                    args.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !IsLocalOrLanHost(args.Uri))
                {
                    var upgraded = "https://" + args.Uri[7..];
                    long nowTick = Environment.TickCount64;
                    if (!(string.Equals(upgraded, _lastHttpsUpgradeUrl, StringComparison.OrdinalIgnoreCase) && nowTick - _lastHttpsUpgradeTick < 60_000))
                    {
                        _lastHttpsUpgradeUrl = upgraded;
                        _lastHttpsUpgradeTick = nowTick;
                        args.Cancel = true;
                        App.ActivityLog.Log("PRIVACY", "INFO", $"HTTPS'e yükseltildi: {upgraded}");
                        Dispatcher.BeginInvoke(() => core.Navigate(upgraded));
                        return;
                    }
                }
                if (args.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    App.ActivityLog.Log("NAV", "INFO", $"Sayfa yükleniyor: {args.Uri}");
                BlockedAdsOnPage = 0;
                BlockedPopupsOnPage = 0;
                BlockedItemsLog.Clear();
                _translateCts?.Cancel();
                if (IsTranslated)
                {
                    IsTranslated = false;
                    TranslatedNodeCount = 0;
                    DetectedSourceLang = "";
                    Dispatcher.BeginInvoke(() => TranslationStateChanged?.Invoke(this));
                }
                SetLoadingState(true, args.NavigationId);
            };

            core.DOMContentLoaded += (_, _) =>
            {
                if (Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var du) && App.Settings.IsShieldsEnabledForHost(du.Host))
                {
                    var css = ShieldsService.GetCosmeticCssForHost(du.Host);
                    if (!string.IsNullOrEmpty(css))
                    {
                        var js = $"(function(){{let s=document.getElementById('__aether_ublock_css');if(!s){{s=document.createElement('style');s.id='__aether_ublock_css';(document.head||document.documentElement)?.appendChild(s);}}if(s)s.textContent={JsonSerializer.Serialize(css)};}})();";
                        _ = core.ExecuteScriptAsync(js);
                    }
                }
            };

            core.NavigationCompleted += (_, navArgs) =>
            {
                if (_activeNavId == 0 || navArgs.NavigationId == _activeNavId || !navArgs.IsSuccess)
                    SetLoadingState(false);
                if (Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var cu))
                {
                    var host = cu.Host;
                    if (App.Settings.IsShieldsEnabledForHost(host))
                    {
                        var css = ShieldsService.GetCosmeticCssForHost(host);
                        if (!string.IsNullOrEmpty(css))
                        {
                            var js = $"(function(){{let s=document.getElementById('__aether_ublock_css');if(!s){{s=document.createElement('style');s.id='__aether_ublock_css';(document.head||document.documentElement)?.appendChild(s);}}if(s)s.textContent={JsonSerializer.Serialize(css)};}})();";
                            _ = core.ExecuteScriptAsync(js);
                        }
                    }
                    // #6 Cookie Banner Auto-Rejecter
                    if (App.Settings.Data.CookieBannerBlocker)
                        _ = core.ExecuteScriptAsync(PrivacyAndPowerService.CookieBannerBlockerJs);

                    // v2.25.0 Anti-Fingerprinting (Farbling), Mouse Gestures, Site Custom CSS & Tab Volume
                    if (App.Settings.Data.AntiFingerprintingEnabled &&
                        !App.Settings.Data.FingerprintAllowlist.Contains(host, StringComparer.OrdinalIgnoreCase))
                        _ = core.ExecuteScriptAsync(PowerSuiteService.BuildFarblingJs());

                    if (App.Settings.Data.MouseGesturesEnabled)
                        _ = core.ExecuteScriptAsync(PowerSuiteService.BuildMouseGesturesJs());

                    if (App.Settings.Data.SiteCustomCss.TryGetValue(host, out var boostCss) && !string.IsNullOrWhiteSpace(boostCss))
                        _ = core.ExecuteScriptAsync(PowerSuiteService.BuildCustomCssInjectionJs(boostCss));

                    if (VolumePercent != 100 && !IsMuted)
                        _ = core.ExecuteScriptAsync(PowerSuiteService.BuildTabVolumeJs(VolumePercent));

                    // Google Maps Photo & Street View Capture Helper (only on google.*/maps)
                    if (host.Contains("google.", StringComparison.OrdinalIgnoreCase) &&
                        CurrentUrl.Contains("/maps", StringComparison.OrdinalIgnoreCase))
                        _ = core.ExecuteScriptAsync(PowerSuiteService.BuildGoogleMapsHelperJs());

                    // #13 Native Chromium Blink Auto Dark Mode (zero CSS invert / negative mode!) + v2.10 Per-Site Profile override
                    bool forceDark = App.Settings.Data.ForceDarkModeGlobal ||
                        App.Settings.Data.ForceDarkDomains.Any(d => IsDomainMatch(host, d));
                    bool explicitOn = false;
                    var siteProf = FindSiteProfile(host);
                    if (siteProf != null)
                    {
                        if (siteProf.DarkModeOverride == "on") { forceDark = true; explicitOn = true; }
                        else if (siteProf.DarkModeOverride == "off") forceDark = false;
                        if (siteProf.ZoomPercent.HasValue)
                            Dispatcher.BeginInvoke(() => SetZoom(Math.Clamp(siteProf.ZoomPercent.Value, 50, 200) / 100.0));
                        if (siteProf.VolumePercent.HasValue)
                            Dispatcher.BeginInvoke(() => SetVolume(Math.Clamp(siteProf.VolumePercent.Value, 0, 300), siteProf.VolumePercent.Value == 0));
                    }
                    SetForceDarkMode(forceDark, respectNativeDark: !explicitOn);

                    // #16 UserScripts & Custom CSS
                    var usJs = PrivacyAndPowerService.BuildUserScriptsJsForHost(host, App.Settings.Data.UserScripts);
                    if (!string.IsNullOrEmpty(usJs))
                        _ = core.ExecuteScriptAsync(usJs);

                    // Built-in Auto-Translate for remembered domains
                    if (App.Settings.Data.AlwaysTranslateDomains.Any(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)))
                    {
                        var tl = string.IsNullOrWhiteSpace(App.Settings.Data.TranslateTargetLang) ? "tr" : App.Settings.Data.TranslateTargetLang;
                        Dispatcher.BeginInvoke(() => TranslateFullPage(tl));
                    }

                    // Custom Slim Dark Scrollbar
                    if (App.Settings.Data.CustomSlimScrollbar)
                        _ = core.ExecuteScriptAsync("(function(){if(document.getElementById('__aether_slim_sb'))return;const s=document.createElement('style');s.id='__aether_slim_sb';s.textContent='::-webkit-scrollbar{width:7px;height:7px;}::-webkit-scrollbar-track{background:transparent;}::-webkit-scrollbar-thumb{background:rgba(148,163,184,.32);border-radius:6px;}::-webkit-scrollbar-thumb:hover{background:rgba(148,163,184,.58);}';(document.head||document.documentElement).appendChild(s);})();");

                    // Floating Selection Mini-Toolbar (Translate / Search / Copy / Note)
                    if (App.Settings.Data.SelectionMiniToolbar)
                        _ = core.ExecuteScriptAsync(BuildSelectionMiniToolbarJs());

                    // Hover Zoom (Full-size image preview on hover)
                    if (App.Settings.Data.HoverZoomEnabled)
                        _ = core.ExecuteScriptAsync(HoverZoomJs);

                    // Execute pending Web Panel media resume seek once page DOM is actually ready!
                    if (_pendingMediaSeekSec >= 3)
                    {
                        var seekTarget = _pendingMediaSeekSec;
                        _pendingMediaSeekSec = 0;
                        ApplyMediaSeekScript(core, seekTarget);
                    }

                    // Lightweight Cookie Consent Banner Auto-Dismiss (privacy-first Reject/Close)
                    if (App.Settings.Data.CookieBannerBlocker)
                        _ = core.ExecuteScriptAsync(CookieBannerAutoDismissJs);

                    // Privacy-preserving YouTube SponsorBlock
                    if (App.Settings.Data.SponsorBlockEnabled)
                        _ = TryAttachSponsorBlockAsync(core.Source ?? CurrentUrl);

                    // IDM-style lightweight DOM <video>/<source> sniffer (catches cached MP4/WebM embeds)
                    _ = core.ExecuteScriptAsync("""
                        (function(){
                          setTimeout(() => {
                            try {
                              const seen = new Set();
                              document.querySelectorAll('video, video source').forEach(el => {
                                const src = el.currentSrc || el.src || el.getAttribute('src') || '';
                                if (src && /^https?:\/\//i.test(src) && !seen.has(src)) {
                                  seen.add(src);
                                  window.chrome?.webview?.postMessage(JSON.stringify({ type: 'idm_dom_video', url: src }));
                                }
                              });
                            } catch {}
                          }, 1200);
                        })();
                        """);
                }
                int defZoom = Math.Clamp(App.Settings.Data.DefaultPageZoom, 80, 150);
                if (defZoom != 100 && Math.Abs(ZoomFactor - 1.0) < 0.01)
                    Dispatcher.BeginInvoke(() => SetZoom(defZoom / 100.0));
                if (VolumePercent != 100 || IsMuted)
                    ApplyVolumeScript(VolumePercent);
                if (Math.Abs(PlaybackSpeed - 1.0) > 0.01)
                    _ = core.ExecuteScriptAsync(PrivacyAndPowerService.BuildPlaybackSpeedJs(PlaybackSpeed));
                if (_suppressAutoplayOnce)
                {
                    _suppressAutoplayOnce = false;
                    _ = core.ExecuteScriptAsync(PrivacyAndPowerService.AutoplayBlockerJs);
                }
            };
            core.ContainsFullScreenElementChanged += (_, _) =>
            {
                bool fs = core.ContainsFullScreenElement;
                Dispatcher.BeginInvoke(() => FullscreenRequested?.Invoke(this, fs));
            };
            core.IsDocumentPlayingAudioChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() => AudioStateChanged?.Invoke(this));
            };
            core.DownloadStarting += (_, args) =>
            {
                // Download navigations never fire NavigationCompleted in Chromium — clear loading spinner immediately!
                SetLoadingState(false);
                try
                {
                    var origPath = args.ResultFilePath ?? "";
                    var rawName = Path.GetFileName(origPath);
                    foreach (var ch in Path.GetInvalidFileNameChars()) rawName = rawName.Replace(ch, '_');
                    var fileName = string.IsNullOrWhiteSpace(rawName) ? "dosya" : rawName;
                    var targetDir = App.Settings.ResolveDownloadDirForFile(fileName);
                    Directory.CreateDirectory(targetDir);

                    // Detect if Chromium ALREADY showed its native "Save image/link/video as..." dialog:
                    // 1) User selected a directory different from WebView2's default download folder, OR
                    // 2) Context menu with a built-in Save-As command was opened and a native modal dialog took focus.
                    string? origDir = Path.GetDirectoryName(origPath);
                    string defaultWvDir = "";
                    try { defaultWvDir = core.Profile?.DefaultDownloadFolderPath ?? ""; } catch { }
                    bool dirDiffersFromDefault = !string.IsNullOrWhiteSpace(origDir)
                        && !string.IsNullOrWhiteSpace(defaultWvDir)
                        && !string.Equals(
                            Path.TrimEndingDirectorySeparator(origDir),
                            Path.TrimEndingDirectorySeparator(defaultWvDir),
                            StringComparison.OrdinalIgnoreCase);

                    long nowTick = Environment.TickCount64;
                    bool returnedFromNativeSaveAs = _saveAsModalDeactivatedTick > 0
                        && (nowTick - _saveAsModalDeactivatedTick) < 120_000;

                    if (dirDiffersFromDefault || returnedFromNativeSaveAs)
                    {
                        _lastSaveAsContextMenuTick = 0;
                        _saveAsModalDeactivatedTick = 0;
                        args.Handled = true;
                        var chosenOp = args.DownloadOperation;
                        Dispatcher.BeginInvoke(() => NativeDownloadStarted?.Invoke(this, chosenOp));
                        return;
                    }

                    if (App.Settings.Data.AskDownloadLocation)
                    {
                        args.Handled = true;
                        var deferral = args.GetDeferral();
                        var op = args.DownloadOperation;
                        Dispatcher.BeginInvoke(() =>
                        {
                            try
                            {
                                var ext = Path.GetExtension(fileName);
                                var filter = !string.IsNullOrWhiteSpace(ext)
                                    ? $"{ext.TrimStart('.').ToUpperInvariant()} Dosyası (*{ext})|*{ext}|Tüm Dosyalar (*.*)|*.*"
                                    : "Tüm Dosyalar (*.*)|*.*";
                                var sfd = new Microsoft.Win32.SaveFileDialog
                                {
                                    Title = "İndirme Konumunu Seç",
                                    InitialDirectory = Directory.Exists(targetDir) ? targetDir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                    FileName = fileName,
                                    Filter = filter
                                };
                                var ownerWin = Window.GetWindow(this);
                                bool? ok = ownerWin != null ? sfd.ShowDialog(ownerWin) : sfd.ShowDialog();
                                if (ok == true && !string.IsNullOrWhiteSpace(sfd.FileName))
                                {
                                    var chosenDir = Path.GetDirectoryName(sfd.FileName);
                                    if (!string.IsNullOrWhiteSpace(chosenDir)) Directory.CreateDirectory(chosenDir);
                                    args.ResultFilePath = sfd.FileName;
                                    NativeDownloadStarted?.Invoke(this, op);
                                }
                                else
                                {
                                    args.Cancel = true;
                                }
                            }
                            catch (Exception ex)
                            {
                                App.LogError("DownloadStarting.SaveFileDialog", ex);
                                args.Cancel = true;
                            }
                            finally { deferral.Complete(); }
                        });
                        return;
                    }

                    args.ResultFilePath = Path.Combine(targetDir, fileName);
                    args.Handled = true;
                    var downloadOp = args.DownloadOperation;
                    Dispatcher.BeginInvoke(() => NativeDownloadStarted?.Invoke(this, downloadOp));
                }
                catch { }
            };

            core.SourceChanged += (_, _) =>
            {
                var u = core.Source ?? "";
                CurrentUrl = u;
                RecordNavStack(u);
                if (App.Settings.Data.SponsorBlockEnabled)
                    _ = TryAttachSponsorBlockAsync(u);
                if (u.Contains("google.", StringComparison.OrdinalIgnoreCase) && u.Contains("/maps", StringComparison.OrdinalIgnoreCase))
                    _ = core.ExecuteScriptAsync(PowerSuiteService.BuildGoogleMapsHelperJs());
                Dispatcher.BeginInvoke(() => UrlChanged?.Invoke(this, u));
            };
            core.DocumentTitleChanged += (_, _) =>
            {
                var t = core.DocumentTitle;
                if (!string.IsNullOrWhiteSpace(t))
                {
                    CurrentTitle = t;
                    if (_navIndex >= 0 && _navIndex < _navStack.Count && !_navStack[_navIndex].Url.EndsWith("newtab.html"))
                        _navStack[_navIndex] = _navStack[_navIndex] with { Title = t };
                    Dispatcher.BeginInvoke(() => TitleChanged?.Invoke(this, t));
                }
            };
            core.NewWindowRequested += (_, args) =>
            {
                var uri = args.Uri ?? "";
                var pageHost = Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var pu) ? pu.Host : "";
                bool isSearchEngine = IsSearchEngineHost(pageHost);
                if (isSearchEngine && (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                {
                    uri = UnwrapSearchRedirectUrl(uri);
                    args.Handled = true;
                    Dispatcher.BeginInvoke(() => NewTabRequested?.Invoke(this, uri, true));
                    return;
                }

                bool shieldsOn = App.Settings.IsShieldsEnabledForHost(pageHost);
                bool blockPopup = shieldsOn && App.Settings.Data.ShieldsPopups &&
                    ShieldsService.ShouldBlockPopup(uri, pageHost, args.IsUserInitiated, App.Settings.Data.ShieldsAggressivePopups);
                bool isAd = shieldsOn && ShieldsService.ShouldBlock(uri, pageHost);
                if (isAd || blockPopup)
                {
                    args.Handled = true;
                    BlockedPopupsOnPage++;
                    var h = Uri.TryCreate(uri, UriKind.Absolute, out var bu) ? bu.Host : (string.IsNullOrWhiteSpace(uri) ? "about:blank" : uri);
                    RecordBlockedLog($"◫ Pop-up: {h}");
                    App.ActivityLog.Log("SHIELD", "INFO", $"Pop-up engellendi: {h}");
                    Dispatcher.BeginInvoke(() => AdBlocked?.Invoke(this, uri));
                    return;
                }
                if (uri.StartsWith("http://") || uri.StartsWith("https://"))
                {
                    // Preserve real window.opener popup for user-initiated OAuth / Login / 3DS payment flows!
                    if (args.IsUserInitiated && LooksLikeOAuthOrPaymentPopup(uri))
                        return;
                    args.Handled = true;
                    Dispatcher.BeginInvoke(() => NewTabRequested?.Invoke(this, uri, true));
                }
            };
            core.WebResourceRequested += (_, args) =>
            {
                var ctx = args.ResourceContext;
                // Ultra-fast bypass for fonts & CSP reports (0 COM calls, 0 allocations!)
                if (ctx == CoreWebView2WebResourceContext.Font || ctx == CoreWebView2WebResourceContext.CspViolationReport)
                    return;

                var reqUrl = args.Request.Uri ?? "";
                if (reqUrl.Length < 10 || reqUrl[0] != 'h') return;

                var sd = App.Settings.Data;
                // Block hyperlink auditing (<a ping>) immediately when enabled
                if (sd.BlockBeaconAndPings && ctx == CoreWebView2WebResourceContext.Ping)
                {
                    args.Response = env.CreateWebResourceResponse(new MemoryStream(), 204, "No Content", "");
                    BlockedAdsOnPage++;
                    return;
                }

                // Inject Global Privacy Control (Sec-GPC: 1) & DNT: 1 headers + Cross-Origin Referer Trimming
                try
                {
                    if (sd.SendGpcAndDnt)
                    {
                        args.Request.Headers.SetHeader("Sec-GPC", "1");
                        args.Request.Headers.SetHeader("DNT", "1");
                    }
                    if (sd.StrictRefererPrivacy && args.Request.Headers.Contains("Referer"))
                    {
                        var refVal = args.Request.Headers.GetHeader("Referer");
                        if (!string.IsNullOrEmpty(refVal) &&
                            Uri.TryCreate(refVal, UriKind.Absolute, out var refUri) &&
                            Uri.TryCreate(reqUrl, UriKind.Absolute, out var reqUri) &&
                            !string.Equals(refUri.Host, reqUri.Host, StringComparison.OrdinalIgnoreCase))
                        {
                            args.Request.Headers.SetHeader("Referer", $"{refUri.Scheme}://{refUri.Authority}/");
                        }
                    }
                }
                catch { }

                var cur = CurrentUrl;
                string pageHost = "";
                if (!string.IsNullOrEmpty(cur))
                {
                    int si = cur.IndexOf("://", StringComparison.Ordinal);
                    if (si >= 0)
                    {
                        int hs = si + 3;
                        int he = cur.IndexOfAny(['/', '?', '#', ':'], hs);
                        pageHost = he < 0 ? cur[hs..] : cur[hs..he];
                    }
                }
                bool shieldsOn = App.Settings.IsShieldsEnabledForHost(pageHost);

                if (shieldsOn)
                {
                    // Track active stream channel when `##+js(vaft-ublock-origin)` is enabled for this host
                    if (ContentFilterEngine.IsVaftEnabledForHost(pageHost))
                    {
                        var ch = ContentFilterEngine.ExtractChannelFromUsherUrl(reqUrl);
                        if (!string.IsNullOrEmpty(ch)) _activeTwitchChannel = ch;
                    }

                    // Brave Content Filtering: `domain##+js(no-fetch-if, pattern)` -> clean empty 200 OK
                    if (ContentFilterEngine.ShouldNeutralizeWithNoFetchIf(reqUrl, pageHost, out var noFetchPat))
                    {
                        args.Response = env.CreateWebResourceResponse(
                            new MemoryStream(), 200, "OK",
                            "Content-Type: text/plain\r\nAccess-Control-Allow-Origin: *");
                        BlockedAdsOnPage++;
                        RecordBlockedLog($"no-fetch-if: {noFetchPat}");
                        _ = Dispatcher.BeginInvoke(() => AdBlocked?.Invoke(this, reqUrl));
                        return;
                    }

                    if (ctx != CoreWebView2WebResourceContext.Document && ShieldsService.ShouldBlock(reqUrl, pageHost))
                    {
                        bool isScript = ctx == CoreWebView2WebResourceContext.Script;
                        bool isXhr = ctx is CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch;
                        if (ShieldsService.TryGetStealthStub(reqUrl, pageHost, isScript, isXhr, out var stubMime, out var stubBody))
                        {
                            var ms = string.IsNullOrEmpty(stubBody)
                                ? new MemoryStream()
                                : new MemoryStream(System.Text.Encoding.UTF8.GetBytes(stubBody));
                            args.Response = env.CreateWebResourceResponse(
                                ms, 200, "OK",
                                $"Content-Type: {stubMime}\r\nAccess-Control-Allow-Origin: *");
                        }
                        else
                        {
                            args.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
                        }
                        BlockedAdsOnPage++;
                        RecordBlockedLog($"Engellendi: {pageHost}");
                        _ = Dispatcher.BeginInvoke(() => AdBlocked?.Invoke(this, reqUrl));
                        return;
                    }

                    // Fallback C# HLS playlist swapper ONLY when Brave's real vaft-ublock-origin.js is not yet loaded
                    if (!ContentFilterEngine.HasRealBraveVaftLoaded &&
                        ContentFilterEngine.IsVaftEnabledForHost(pageHost) &&
                        ContentFilterEngine.IsTwitchMediaPlaylistUrl(reqUrl))
                    {
                        _ = HandleVaftDeferralAsync(env, args, reqUrl);
                        return;
                    }
                }

                // Only pay COM header-read cost if this URL can actually be a media/download stream (skips 98% of requests!)
                if (ctx is CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.Fetch or CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Other
                    && LooksLikeMediaCandidateUrl(reqUrl))
                {
                    string reqReferer = cur;
                    try { if (args.Request.Headers.Contains("Referer")) reqReferer = args.Request.Headers.GetHeader("Referer"); } catch { }
                    DetectMediaUrl(reqUrl, ctx, reqReferer, null, 0);
                }
            };
            core.WebResourceResponseReceived += (_, args) =>
            {
                try
                {
                    var reqUrl = args.Request.Uri ?? "";
                    if (reqUrl.Length < 10 || reqUrl[0] != 'h') return;
                    // Skip static non-media web assets BEFORE making any cross-process COM header calls!
                    if (IsStaticNonMediaAsset(reqUrl)) return;

                    string? ct = null;
                    long sizeBytes = 0;
                    if (args.Response?.Headers != null)
                    {
                        if (args.Response.Headers.Contains("Content-Type"))
                            ct = args.Response.Headers.GetHeader("Content-Type");
                        if (ct != null && !IsInterestingMediaContentType(ct) && !LooksLikeMediaCandidateUrl(reqUrl))
                            return;
                        if (args.Response.Headers.Contains("Content-Length") &&
                            long.TryParse(args.Response.Headers.GetHeader("Content-Length"), out var cl))
                            sizeBytes = cl;
                    }
                    string reqReferer = CurrentUrl;
                    string reqOrigin = "";
                    try { if (args.Request.Headers.Contains("Referer")) reqReferer = args.Request.Headers.GetHeader("Referer"); } catch { }
                    try { if (args.Request.Headers.Contains("Origin")) reqOrigin = args.Request.Headers.GetHeader("Origin"); } catch { }
                    bool isHlsCandidate = (ct != null && ct.Contains("mpegurl", StringComparison.OrdinalIgnoreCase)) ||
                                          reqUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
                                          reqUrl.Contains("/master.txt", StringComparison.OrdinalIgnoreCase) ||
                                          (reqUrl.Contains("/hls/", StringComparison.OrdinalIgnoreCase) &&
                                           (reqUrl.Contains("master", StringComparison.OrdinalIgnoreCase) || reqUrl.Contains("playlist", StringComparison.OrdinalIgnoreCase) || reqUrl.Contains("index", StringComparison.OrdinalIgnoreCase)));
                    bool isSubCandidate = (ct != null && (ct.Contains("vtt", StringComparison.OrdinalIgnoreCase) || ct.Contains("subrip", StringComparison.OrdinalIgnoreCase))) ||
                                          reqUrl.Contains(".vtt", StringComparison.OrdinalIgnoreCase) ||
                                          reqUrl.Contains(".srt", StringComparison.OrdinalIgnoreCase) ||
                                          reqUrl.Contains(".ass", StringComparison.OrdinalIgnoreCase) ||
                                          reqUrl.Contains(".ssa", StringComparison.OrdinalIgnoreCase);

                    if (args.Response != null && (isHlsCandidate || isSubCandidate) && sizeBytes <= 4 * 1024 * 1024)
                    {
                        var respRef = args.Response;
                        var capUrl = reqUrl;
                        if (isHlsCandidate) _lastCapturedHlsUrl = capUrl;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var stream = await Dispatcher.InvokeAsync(async () => await respRef.GetContentAsync()).Task.Unwrap();
                                if (stream != null)
                                {
                                    using var ms = new MemoryStream();
                                    await stream.CopyToAsync(ms);
                                    var rawBytes = ms.ToArray();
                                    if (rawBytes.Length > 0)
                                    {
                                        if (isSubCandidate)
                                        {
                                            if (_cachedSubtitles.Count > 48) _cachedSubtitles.Clear();
                                            _cachedSubtitles[capUrl] = rawBytes;
                                        }
                                        var body = System.Text.Encoding.UTF8.GetString(rawBytes);
                                        if (!string.IsNullOrWhiteSpace(body) && body.Contains("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                                        {
                                            if (_cachedHlsPlaylists.Count > 32) _cachedHlsPlaylists.Clear();
                                            _cachedHlsPlaylists[capUrl] = body;
                                        }
                                    }
                                }
                            }
                            catch { }
                        });
                    }
                    DetectMediaUrl(reqUrl, CoreWebView2WebResourceContext.All, reqReferer, ct, sizeBytes, reqOrigin);
                }
                catch { }
            };
            core.WebMessageReceived += (_, args) => HandleWebMessage(args.TryGetWebMessageAsString());
            core.ProcessFailed += (_, args) =>
            {
                var kind = args.ProcessFailedKind;
                // Ignore non-fatal sub-process / iframe / GPU / transient unresponsive events so heavy sites
                // (e.g. live.warthunder.com) NEVER get stuck in a full-tab reload loop!
                if (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                    kind != CoreWebView2ProcessFailedKind.RenderProcessExited)
                {
                    App.ActivityLog.Log("ERR", "WARN", $"WebView2 alt süreç olayı yoksayıldı ({kind}) — sekme yenilenmedi.");
                    SetLoadingState(false);
                    return;
                }

                // Crash-loop circuit breaker: max 2 auto-recoveries per 25 seconds
                long nowTick = Environment.TickCount64;
                if (nowTick - _recentCrashWindowStartTick > 25_000)
                {
                    _recentCrashWindowStartTick = nowTick;
                    _recentCrashCount = 0;
                }
                _recentCrashCount++;
                SetLoadingState(false);
                if (_recentCrashCount > 2)
                {
                    App.ActivityLog.Log("ERR", "ERROR", $"WebView2 tekrarlayan çökme tespit edildi ({kind}) — sonsuz yenileme döngüsü durduruldu.");
                    return;
                }

                App.ActivityLog.Log("ERR", "ERROR", $"WebView2 süreç hatası ({kind}) — otomatik kurtarma başlatılıyor.");
                if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    _engineInvalidated = true;
                    InvalidateEnvironmentCache(_profileDir);
                }
                else if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                {
                    _engineInvalidated = true;
                }

                Dispatcher.BeginInvoke(() =>
                {
                    if (EngineCrashed != null)
                        EngineCrashed.Invoke(this, kind);
                    else
                        RecreateWebViewAfterCrash(clearEnvCache: kind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
                });
            };
            core.ContextMenuRequested += (_, args) => BuildWebContextMenu(env, args);
            WebView.GotFocus += (_, _) => WebViewFocused?.Invoke(this);
            WebView.PreviewKeyDown += (_, ke) =>
            {
                var k = ke.Key == System.Windows.Input.Key.System ? ke.SystemKey : ke.Key;
                if (ShortcutIntercepted?.Invoke(System.Windows.Input.Keyboard.Modifiers, k) == true)
                    ke.Handled = true;
            };

            await core.AddScriptToExecuteOnDocumentCreatedAsync(InjectedInteractionsJs);
            if (App.Settings.Data.ShieldsAdBlock)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(ShieldsService.YoutubeAdHelperJs);
                await core.AddScriptToExecuteOnDocumentCreatedAsync(ShieldsService.StreamingAntiAdblockJs);
                await RefreshContentFilterScriptAsync();
            }
            if (App.Settings.Data.AntiFingerprint || App.Settings.Data.AntiFingerprintingEnabled)
                await core.AddScriptToExecuteOnDocumentCreatedAsync(PrivacyAndPowerService.AntiFingerprintJs);
            if (App.Settings.Data.BlockWebRtcLeak || App.Settings.Data.BlockBeaconAndPings)
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    PrivacyAndPowerService.BuildWebRtcAndBeaconGuardJs(App.Settings.Data.BlockWebRtcLeak, App.Settings.Data.BlockBeaconAndPings));
            if (App.Settings.Data.BlockAutoplay)
                await core.AddScriptToExecuteOnDocumentCreatedAsync(PrivacyAndPowerService.AutoplayBlockerJs);

            if (!string.IsNullOrEmpty(_pendingUrl))
                core.Navigate(_pendingUrl);
        }
        catch (Exception ex)
        {
            App.LogError("BrowserTab.InitWebViewAsync", ex);
        }
    }

    public async Task RefreshContentFilterScriptAsync()
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return;
        try
        {
            if (!string.IsNullOrEmpty(_contentFilterScriptId))
            {
                core.RemoveScriptToExecuteOnDocumentCreated(_contentFilterScriptId);
                _contentFilterScriptId = null;
            }
            if (!App.Settings.Data.ShieldsAdBlock) return;
            var cfScriptlets = ContentFilterEngine.BuildUniversalDocumentCreatedJs();
            if (!string.IsNullOrEmpty(cfScriptlets))
                _contentFilterScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(cfScriptlets);
        }
        catch { }
    }

    private void RecordBlockedLog(string entry)
    {
        if (BlockedItemsLog.Count >= 30) BlockedItemsLog.RemoveAt(BlockedItemsLog.Count - 1);
        BlockedItemsLog.Insert(0, entry);
    }

    private async Task HandleVaftDeferralAsync(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs args, string reqUrl)
    {
        var deferral = args.GetDeferral();
        try
        {
            var ch = _activeTwitchChannel;
            if (string.IsNullOrEmpty(ch) && Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var curU))
            {
                var seg = curU.AbsolutePath.Trim('/').Split('/').FirstOrDefault() ?? "";
                if (!string.IsNullOrEmpty(seg) && !seg.Equals("directory", StringComparison.OrdinalIgnoreCase))
                    ch = seg.ToLowerInvariant();
            }
            var (body, swapped) = await ContentFilterEngine.ProcessVaftMediaPlaylistAsync(reqUrl, ch);
            if (!string.IsNullOrEmpty(body))
            {
                var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
                args.Response = env.CreateWebResourceResponse(
                    ms, 200, "OK",
                    "Content-Type: application/vnd.apple.mpegurl\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store");
                if (swapped)
                {
                    BlockedAdsOnPage++;
                    RecordBlockedLog($"vaft-ublock-origin ({ch})");
                    _ = Dispatcher.BeginInvoke(() => AdBlocked?.Invoke(this, reqUrl));
                }
            }
        }
        catch { }
        finally { deferral.Complete(); }
    }

    private static bool IsStaticNonMediaAsset(string url)
    {
        int q = url.IndexOf('?');
        ReadOnlySpan<char> path = q >= 0 ? url.AsSpan(0, q) : url.AsSpan();
        return path.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".woff", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".avif", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeMediaCandidateUrl(string url)
    {
        return url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".mpd", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".mp4", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".webm", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".mkv", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".mp3", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".m4a", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".flac", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".ogg", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".vtt", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".srt", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".ass", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".ssa", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".pdf", StringComparison.OrdinalIgnoreCase)
            || url.Contains(".epub", StringComparison.OrdinalIgnoreCase)
            || url.Contains("videoplayback", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInterestingMediaContentType(string ct)
    {
        return ct.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
            || ct.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            || ct.Contains("mpegurl", StringComparison.OrdinalIgnoreCase)
            || ct.Contains("dash+xml", StringComparison.OrdinalIgnoreCase)
            || ct.Contains("pdf", StringComparison.OrdinalIgnoreCase)
            || ct.Contains("epub", StringComparison.OrdinalIgnoreCase);
    }

    private readonly List<string> _capturedPageImages = [];
    private readonly HashSet<string> _capturedPageImageSet = new(StringComparer.OrdinalIgnoreCase);

    private void DetectMediaUrl(string url, CoreWebView2WebResourceContext ctx, string referer, string? contentType, long sizeBytes, string origin = "")
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        var low = url.ToLowerInvariant();
        var ct = (contentType ?? "").ToLowerInvariant();

        // Record large page images (>= 25 KB) for network-level fallback in Manhwa/Manga chapter scanning
        if (ct.StartsWith("image/") && !ct.Contains("svg") && !ct.Contains("icon") && sizeBytes >= 25_000 &&
            !low.Contains("avatar") && !low.Contains("logo") && !low.Contains("banner") && !low.Contains("favicon") &&
            !low.Contains("googlesyndication") && !low.Contains("doubleclick"))
        {
            lock (_capturedPageImages)
            {
                if (_capturedPageImages.Count < 300 && _capturedPageImageSet.Add(url))
                    _capturedPageImages.Add(url);
            }
        }

        if (low.Contains("googlevideo.com/videoplayback") || low.Contains("spotifycdn.com") ||
            low.Contains("youtube.com/s/search/audio/") ||
            low.Contains("/init.mp4") || low.Contains("/init.m4s") || low.Contains("/init.m4a") || low.Contains("_init.mp4") ||
            low.Contains(".ts?") || low.EndsWith(".ts") || low.Contains(".m4s") ||
            low.Contains("range=")) return;
        if (sizeBytes > 0 && sizeBytes < 4096 && !low.Contains(".m3u8") && !low.Contains(".mpd") && !low.Contains(".vtt") && !low.Contains(".srt"))
            return;

        string? kind = null;

        // 1. Check real HTTP Content-Type header first (catches token/clean URLs without file extensions!)
        if (ct.Contains("application/vnd.apple.mpegurl") || ct.Contains("application/x-mpegurl") || ct.Contains("audio/mpegurl"))
            kind = "HLS";
        else if (ct.Contains("application/dash+xml"))
            kind = "DASH";
        else if (ct.StartsWith("video/") && !ct.Contains("mp2t"))
            kind = ct.Contains("webm") ? "WEBM" : "MP4";
        else if (ct.StartsWith("audio/"))
            kind = "AUDIO";
        else if (ct.Contains("text/vtt") || ct.Contains("subrip") || ct.Contains("x-subrip"))
            kind = "SUB";
        else if (ct.Contains("application/pdf") || ct.Contains("application/epub") ||
                 ct.Contains("application/x-mobipocket-ebook") || ct.Contains("application/vnd.amazon.ebook") ||
                 ct.Contains("application/vnd.comicbook+zip") || ct.Contains("application/x-cbz") || ct.Contains("application/x-cbr"))
            kind = "EBOOK";

        // 2. Fallback to comprehensive v1 URL extension & stream path patterns
        if (kind == null)
        {
            if (low.Contains(".m3u8") || low.Contains("/master.txt") ||
                ((low.Contains("/hls/") || low.Contains("mpegurl")) && (low.Contains("master") || low.Contains("playlist") || low.Contains("index"))))
                kind = "HLS";
            else if (low.Contains(".mpd") || (low.Contains("/dash/") && low.Contains("manifest")))
                kind = "DASH";
            else if (low.Contains(".mp4") || low.Contains(".m4v") || low.Contains(".mov"))
                kind = "MP4";
            else if (low.Contains(".webm") || low.Contains(".mkv"))
                kind = "WEBM";
            else if (low.Contains(".mp3") || low.Contains(".m4a") || low.Contains(".flac") || low.Contains(".ogg") || low.Contains(".opus") || low.Contains(".aac") || low.Contains(".wav"))
                kind = "AUDIO";
            else if (low.Contains(".vtt") || low.Contains(".srt") || low.Contains(".ass") || low.Contains(".ssa"))
                kind = "SUB";
            else if (low.Contains(".pdf") || low.Contains(".epub") || low.Contains(".cbz") || low.Contains(".cbr") ||
                     low.Contains(".mobi") || low.Contains(".azw3") || low.Contains(".fb2") || low.Contains(".djvu"))
                kind = "EBOOK";
            else if (ctx == CoreWebView2WebResourceContext.Media)
                kind = "MEDIA";
        }

        if (kind != null)
        {
            // Deduplicate rotating-token HLS playlists (e.g. Twitch usher/playlist.ttvnw.net) by base path
            string dedupeKey = url;
            if (kind == "HLS" && (low.Contains("ttvnw.net/") || low.Contains(".m3u8?")))
            {
                int qIdx = url.IndexOf('?');
                dedupeKey = qIdx > 0 ? url[..qIdx] : url;
                if (low.Contains("playlist.ttvnw.net/v1/playlist/"))
                    dedupeKey = "twitch_playlist_" + CurrentUrl;
            }
            if (!_capturedUrlSet.Add(dedupeKey)) return;

            var item = new CapturedMediaItem(url, kind, CurrentTitle, string.IsNullOrWhiteSpace(referer) ? CurrentUrl : referer, sizeBytes, origin);
            var szNote = sizeBytes > 0 ? $" ({DownloadService.FormatBytes(sizeBytes)})" : "";
            var ctNote = !string.IsNullOrWhiteSpace(contentType) ? $" [{contentType.Split(';')[0]}]" : "";
            App.ActivityLog.Log("MEDIA", "SUCCESS", $"Akış yakalandı [{kind}]{szNote}{ctNote}: {url[..Math.Min(90, url.Length)]}");
            Dispatcher.BeginInvoke(() =>
            {
                if (CapturedVideos.Count >= 60) CapturedVideos.RemoveAt(0);
                CapturedVideos.Add(item);
                MediaDetected?.Invoke(this, item);
            });
        }
    }

    /// <summary>
    /// Deep-scans the active page DOM (&lt;video&gt;, &lt;source&gt;, &lt;audio&gt;, &lt;track&gt;) and
    /// PerformanceResourceTiming entries to catch cached or pre-loaded HLS/DASH/MP4/WebM/subtitle streams.
    /// </summary>
    public async Task<int> DeepScanPageMediaAsync()
    {
        var core = SafeCore;
        if (core == null) return 0;
        int before = CapturedVideos.Count;
        try
        {
            string js = """
                (() => {
                  const found = [];
                  const seen = new Set();
                  const add = (u, ct) => {
                    if (!u || typeof u !== 'string') return;
                    const tr = u.trim();
                    if (!tr.startsWith('http://') && !tr.startsWith('https://')) return;
                    if (seen.has(tr)) return;
                    seen.add(tr);
                    found.push({ u: tr, ct: ct || '' });
                  };
                  document.querySelectorAll('video, audio').forEach(el => {
                    add(el.currentSrc || el.src || el.getAttribute('src'), el.tagName === 'AUDIO' ? 'audio/mpeg' : 'video/mp4');
                    el.querySelectorAll('source[src]').forEach(s => add(s.src || s.getAttribute('src'), s.type || 'video/mp4'));
                  });
                  document.querySelectorAll('track[src]').forEach(tr => add(tr.src || tr.getAttribute('src'), 'text/vtt'));
                  try {
                    const re = /\.(m3u8|mpd|mp4|webm|mkv|m4v|mov|mp3|m4a|flac|ogg|opus|vtt|srt|ass|ssa)(\?|$)/i;
                    performance.getEntriesByType('resource').forEach(e => {
                      if (e && e.name && re.test(e.name)) add(e.name, '');
                    });
                  } catch {}
                  return JSON.stringify(found.slice(0, 80));
                })()
                """;
            var raw = await core.ExecuteScriptAsync(js);
            if (!string.IsNullOrWhiteSpace(raw) && raw != "null")
            {
                var json = JsonSerializer.Deserialize<string>(raw);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            var u = el.TryGetProperty("u", out var up) ? (up.GetString() ?? "") : "";
                            var ct = el.TryGetProperty("ct", out var ctp) ? (ctp.GetString() ?? "") : "";
                            if (!string.IsNullOrWhiteSpace(u))
                                DetectMediaUrl(u, CoreWebView2WebResourceContext.Media, CurrentUrl, ct, 0);
                        }
                    }
                }
            }
        }
        catch { }
        await Task.Delay(80);
        return Math.Max(0, CapturedVideos.Count - before);
    }

    private void HandleWebMessage(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            if (type == "link_hover")
            {
                var hoverUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                Dispatcher.BeginInvoke(() => LinkHovered?.Invoke(this, hoverUrl));
            }
            else if (type == "aether_threat_back")
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (CanGoBack) GoBack();
                    else Navigate("aether://newtab");
                });
            }
            else if (type == "aether_threat_proceed")
            {
                var host = root.TryGetProperty("host", out var hp) ? (hp.GetString() ?? "") : "";
                var url = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(host))
                    SessionAllowedThreatHosts[host] = 1;
                if (!string.IsNullOrWhiteSpace(url))
                    Dispatcher.BeginInvoke(() => Navigate(url));
            }
            else if (type == "mouse_gesture")
            {
                var g = root.TryGetProperty("gesture", out var gp) ? (gp.GetString() ?? "") : "";
                if (!string.IsNullOrEmpty(g))
                    Dispatcher.BeginInvoke(() => MouseGestureTriggered?.Invoke(this, g));
            }
            else if (type == "maps_clean_snap")
            {
                bool edit = root.TryGetProperty("edit", out var ep) && ep.ValueKind == JsonValueKind.True;
                var place = root.TryGetProperty("place", out var pp) ? (pp.GetString() ?? "GoogleMaps") : "GoogleMaps";
                Dispatcher.BeginInvoke(() => ContextActionRequested?.Invoke(this, edit ? "maps_clean_edit" : "maps_clean_snap", place));
            }
            else if (type == "maps_download_hd")
            {
                Dispatcher.BeginInvoke(() => ContextActionRequested?.Invoke(this, "maps_download_hd", raw));
            }
            else if (type == "idm_dom_video")
            {
                var vUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(vUrl) && vUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    DetectMediaUrl(vUrl, CoreWebView2WebResourceContext.Media, CurrentUrl, "video/mp4", 0);
            }
            else if (type == "login_captured")
            {
                var host = root.TryGetProperty("host", out var hp) ? (hp.GetString() ?? "") : "";
                var user = root.TryGetProperty("username", out var up) ? (up.GetString() ?? "") : "";
                var pass = root.TryGetProperty("password", out var pp) ? (pp.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(pass) && pass.Length >= 3)
                    Dispatcher.BeginInvoke(() => LoginSubmitted?.Invoke(this, host, user, pass));
            }
            else if (type == "media_detected")
            {
                var mediaUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                var pageUrl = root.TryGetProperty("pageUrl", out var pp) ? (pp.GetString() ?? "") : CurrentUrl;
                var ct = root.TryGetProperty("ct", out var ctp) ? (ctp.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(mediaUrl) && mediaUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    DetectMediaUrl(mediaUrl, CoreWebView2WebResourceContext.Media,
                        string.IsNullOrWhiteSpace(pageUrl) ? CurrentUrl : pageUrl, ct, 0);
                }
            }
            else if (type == "sub_detected")
            {
                var subUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                var pageUrl = root.TryGetProperty("pageUrl", out var pp) ? (pp.GetString() ?? "") : CurrentUrl;
                var label = root.TryGetProperty("label", out var lp) ? (lp.GetString() ?? "") : "";
                var lang = root.TryGetProperty("lang", out var lgp) ? (lgp.GetString() ?? "") : "";
                var body = root.TryGetProperty("body", out var bp) ? (bp.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(subUrl) && subUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(body) && body.Length >= 12)
                    {
                        if (_cachedSubtitles.Count > 48) _cachedSubtitles.Clear();
                        _cachedSubtitles[subUrl] = System.Text.Encoding.UTF8.GetBytes(body);
                    }
                    DetectMediaUrl(subUrl, CoreWebView2WebResourceContext.Fetch, string.IsNullOrWhiteSpace(pageUrl) ? CurrentUrl : pageUrl, "text/vtt", 0);
                    if (!string.IsNullOrWhiteSpace(label) || !string.IsNullOrWhiteSpace(lang))
                    {
                        var idx = CapturedVideos.FindIndex(v => v.Url.Equals(subUrl, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0)
                        {
                            var found = CapturedVideos[idx];
                            var tag = string.IsNullOrWhiteSpace(label) ? lang : (string.IsNullOrWhiteSpace(lang) ? label : $"{label} ({lang})");
                            if (!found.Title.StartsWith(tag + " - ", StringComparison.OrdinalIgnoreCase))
                                CapturedVideos[idx] = found with { Title = $"{tag} - {found.Title}" };
                        }
                    }
                }
            }
            else if (type == "hls_decrypted")
            {
                var body = root.TryGetProperty("body", out var bp) ? (bp.GetString() ?? "") : "";
                var hintUrl = root.TryGetProperty("hintUrl", out var hp) ? (hp.GetString() ?? "") : "";
                var pageUrl = root.TryGetProperty("pageUrl", out var pp) ? (pp.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(body) && body.Contains("#EXTM3U", StringComparison.OrdinalIgnoreCase))
                {
                    if (_cachedHlsPlaylists.Count > 32) _cachedHlsPlaylists.Clear();
                    bool isMaster = body.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase);
                    bool isMedia = body.Contains("#EXTINF", StringComparison.OrdinalIgnoreCase);
                    if (isMaster) _cachedHlsPlaylists["__decrypted_master__"] = body;
                    if (isMedia)
                    {
                        var hLow = (hintUrl ?? "").Split('?')[0].ToLowerInvariant();
                        bool looksAudio = hLow.EndsWith("/a") || hLow.Contains("/audio") || hLow.Contains("audio.") || hLow.Contains("_audio");
                        if (!looksAudio || !_cachedHlsPlaylists.ContainsKey("__decrypted_media__"))
                            _cachedHlsPlaylists["__decrypted_media__"] = body;
                    }
                    if (!string.IsNullOrWhiteSpace(hintUrl) && hintUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        _cachedHlsPlaylists[hintUrl] = body;
                        if (isMaster || !_cachedHlsPlaylists.ContainsKey("__decrypted_base__"))
                            _cachedHlsPlaylists["__decrypted_base__"] = hintUrl;
                    }
                    else if (!string.IsNullOrWhiteSpace(pageUrl) && pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        _cachedHlsPlaylists.TryAdd("__decrypted_base__", pageUrl);
                    }
                    if (string.IsNullOrWhiteSpace(hintUrl) && !string.IsNullOrWhiteSpace(_lastCapturedHlsUrl) && !_cachedHlsPlaylists.ContainsKey(_lastCapturedHlsUrl))
                        _cachedHlsPlaylists[_lastCapturedHlsUrl] = body;
                }
            }
            else if (type == "video_rect")
            {
                bool vis = root.TryGetProperty("v", out var vp) && vp.GetBoolean();
                double l = root.TryGetProperty("l", out var lp) ? lp.GetDouble() : 0;
                double t = root.TryGetProperty("t", out var tp) ? tp.GetDouble() : 0;
                double r = root.TryGetProperty("r", out var rp) ? rp.GetDouble() : 0;
                double b = root.TryGetProperty("b", out var bp) ? bp.GetDouble() : 0;
                LastVideoRect = (l, t, r, b, vis);
                Dispatcher.BeginInvoke(() => VideoRectChanged?.Invoke(this), System.Windows.Threading.DispatcherPriority.Background);
            }
            else if (type == "open_tab")
            {
                var u = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                bool sw = root.TryGetProperty("switchTo", out var sp) && sp.GetBoolean();
                Dispatcher.BeginInvoke(() => NewTabRequested?.Invoke(this, u, sw));
            }
            else if (type == "peek_link")
            {
                var peekUrl = root.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                Dispatcher.BeginInvoke(() => PeekLinkRequested?.Invoke(this, peekUrl));
            }
            else if (type == "gesture")
            {
                var act = root.TryGetProperty("action", out var ap) ? (ap.GetString() ?? "") : "";
                Dispatcher.BeginInvoke(() => GestureTriggered?.Invoke(this, act));
            }
            else if (type == "page_focus")
                Dispatcher.BeginInvoke(() => WebViewFocused?.Invoke(this));
            else if (type == "settings_action")
                Dispatcher.BeginInvoke(() => SettingsActionReceived?.Invoke(this, raw));
            else if (type == "selection_action")
            {
                var act = root.TryGetProperty("action", out var ap) ? (ap.GetString() ?? "") : "";
                var txt = root.TryGetProperty("text", out var tp) ? (tp.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(txt))
                    Dispatcher.BeginInvoke(() => SelectionActionRequested?.Invoke(this, act, txt));
            }
            else if (type == "aetherdm_native_download")
            {
                Dispatcher.BeginInvoke(() => AetherDmDownloadRequested?.Invoke(this, raw));
            }
            else if (type == "aether_translate_batch")
            {
                int reqId = root.TryGetProperty("reqId", out var rp) ? rp.GetInt32() : 0;
                string targetLang = root.TryGetProperty("targetLang", out var lp) ? (lp.GetString() ?? "tr") : "tr";
                var texts = new List<string>();
                if (root.TryGetProperty("texts", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var el in arr.EnumerateArray())
                        texts.Add(el.GetString() ?? "");
                if (texts.Count > 0)
                    _ = HandleTranslateBatchAsync(reqId, targetLang, texts);
            }
            else if (type == "spotify_scan_progress")
            {
                int cnt = root.TryGetProperty("count", out var cp) ? cp.GetInt32() : 0;
                var cb = _spotifyScanProgress;
                if (cb != null) Dispatcher.BeginInvoke(() => cb(cnt));
            }
            else if (type == "spotify_scan_done")
            {
                var pt = root.TryGetProperty("playlistTitle", out var p) ? (p.GetString() ?? "Spotify_Playlist") : "Spotify_Playlist";
                var tracks = new List<string>();
                if (root.TryGetProperty("tracks", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var el in arr.EnumerateArray())
                        if (el.GetString() is string s && !string.IsNullOrWhiteSpace(s)) tracks.Add(s);
                _spotifyScanTcs?.TrySetResult(new SpotifyPlaylistScanResult(pt, tracks));
            }
            else if (type == "aether_async_js_result")
            {
                var id = root.TryGetProperty("id", out var idp) ? (idp.GetString() ?? "") : "";
                if (!string.IsNullOrEmpty(id) && _asyncJsPending.TryRemove(id, out var tcs))
                {
                    bool ok = root.TryGetProperty("ok", out var okp) && okp.ValueKind == JsonValueKind.True;
                    string? dataRaw = ok && root.TryGetProperty("data", out var dp) ? dp.GetRawText() : null;
                    tcs.TrySetResult(dataRaw);
                }
            }
        }
        catch { }
    }

    private readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _asyncJsPending = new();

    /// <summary>
    /// Runs an async JavaScript body in WebView2 via native Chromium DevTools Protocol (Runtime.evaluate
    /// with awaitPromise=true, returnByValue=true). Immune to page CSP, postMessage tampering, and background threads.
    /// </summary>
    private async Task<string?> ExecuteAsyncJsAsync(string asyncBodyJs, TimeSpan timeout, CancellationToken ct = default)
    {
        if (IsSleeping || _engineInvalidated) return null;
        var expr = $"(async function(){{\n{asyncBodyJs}\n}})()";
        var cdpParams = JsonSerializer.Serialize(new
        {
            expression = expr,
            awaitPromise = true,
            returnByValue = true
        });

        try
        {
            Task<string>? cdpTask = null;
            if (Dispatcher.CheckAccess())
            {
                var core = SafeCore;
                if (core != null)
                    cdpTask = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", cdpParams);
            }
            else
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    var core = SafeCore;
                    if (core != null)
                        cdpTask = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", cdpParams);
                });
            }
            if (cdpTask == null) return null;

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delayTask = Task.Delay(timeout, linked.Token);
            var done = await Task.WhenAny(cdpTask, delayTask).ConfigureAwait(false);
            if (done != cdpTask) return null;
            linked.Cancel();

            var cdpJson = await cdpTask.ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cdpJson)) return null;

            using var doc = JsonDocument.Parse(cdpJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("exceptionDetails", out var exDet))
            {
                var desc = exDet.TryGetProperty("exception", out var exObj) && exObj.TryGetProperty("description", out var dp)
                    ? dp.GetString()
                    : (exDet.TryGetProperty("text", out var tp) ? tp.GetString() : "JS Exception");
                App.ActivityLog.Log("BOOK", "WARN", $"Sayfa betiği hatası: {desc}");
                return null;
            }
            if (root.TryGetProperty("result", out var resEl) && resEl.TryGetProperty("value", out var valEl))
            {
                if (valEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    return null;
                return valEl.GetRawText();
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    public System.Windows.Media.Imaging.BitmapSource? CachedThumbnail { get; set; }
    public event Action<BrowserTab, string>? MouseGestureTriggered;

    public async Task<System.Windows.Media.Imaging.BitmapSource?> CaptureScreenshotAsync(bool fullPage)
    {
        var c = SafeCore;
        if (c == null) return null;
        try
        {
            if (!fullPage)
            {
                // Clean visible viewport capture — prevents tall vertical screenshots on YouTube/infinite-scroll pages
                using var previewMs = new MemoryStream();
                await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, previewMs);
                previewMs.Position = 0;
                var vbmp = new System.Windows.Media.Imaging.BitmapImage();
                vbmp.BeginInit();
                vbmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                vbmp.StreamSource = previewMs;
                vbmp.EndInit();
                vbmp.Freeze();
                return vbmp;
            }

            // Full-page capture with safe max height guard (prevents giant 40,000px vertical strips on infinite pages)
            string payload = "{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":true}";
            try
            {
                var metricsJson = await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}");
                using var mDoc = JsonDocument.Parse(metricsJson);
                if (mDoc.RootElement.TryGetProperty("cssContentSize", out var sz))
                {
                    double w = sz.TryGetProperty("width", out var wp) ? wp.GetDouble() : 1280;
                    double h = sz.TryGetProperty("height", out var hp) ? hp.GetDouble() : 720;
                    double clampedH = Math.Min(h, 12000);
                    if (h > 12000 && w > 0)
                    {
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        payload = $"{{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":true,\"clip\":{{\"x\":0,\"y\":0,\"width\":{w.ToString("0.##", inv)},\"height\":{clampedH.ToString("0.##", inv)},\"scale\":1}}}}";
                    }
                }
            }
            catch { }

            var resJson = await c.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", payload);
            using var doc = JsonDocument.Parse(resJson);
            if (!doc.RootElement.TryGetProperty("data", out var dp)) return null;
            var bytes = Convert.FromBase64String(dp.GetString() ?? "");
            using var ms = new MemoryStream(bytes);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public async Task<(System.Windows.Media.ImageSource? Frame, bool IsLiveVideo)> CaptureLiveHoverFrameAsync()
    {
        var c = SafeCore;
        if (c == null || IsSleeping) return (LastThumbnail, false);

        // 1. Try real-time <video> -> offscreen <canvas> capture (works even on background Visibility.Collapsed tabs!)
        try
        {
            const string js = """
                (() => {
                    const vids = Array.from(document.querySelectorAll('video'))
                        .filter(v => v.readyState >= 2 && v.videoWidth > 0 && v.videoHeight > 0);
                    if (vids.length === 0) return '';
                    const v = vids.find(x => !x.paused) || vids.sort((a,b) => (b.videoWidth*b.videoHeight)-(a.videoWidth*a.videoHeight))[0];
                    const w = 260;
                    const h = Math.max(80, Math.min(160, Math.round(w * v.videoHeight / v.videoWidth)));
                    let cv = window.__aetherHoverCv;
                    if (!cv) { cv = document.createElement('canvas'); window.__aetherHoverCv = cv; }
                    if (cv.width !== w || cv.height !== h) { cv.width = w; cv.height = h; }
                    const ctx = cv.getContext('2d');
                    ctx.drawImage(v, 0, 0, w, h);
                    return cv.toDataURL('image/jpeg', 0.72);
                })();
                """;
            var raw = await c.ExecuteScriptAsync(js);
            var dataUrl = JsonSerializer.Deserialize<string>(raw ?? "\"\"") ?? "";
            if (dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int comma = dataUrl.IndexOf(',');
                if (comma > 0)
                {
                    var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
                    using var ms = new MemoryStream(bytes);
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    LastThumbnail = bmp;
                    return (bmp, true);
                }
            }
        }
        catch { }

        // 2. Fallback to standard WebView2 thumbnail capture (for non-video or DRM/cross-origin video tabs)
        var fallback = await CaptureThumbnailAsync();
        return (fallback ?? LastThumbnail, false);
    }

    public void ApplyCustomCssLive(string css)
    {
        var c = SafeCore;
        if (c != null) _ = c.ExecuteScriptAsync(PowerSuiteService.BuildCustomCssInjectionJs(css));
    }

    public void ToggleVideoControlOverlay()
    {
        var c = SafeCore;
        if (c != null) _ = c.ExecuteScriptAsync(PowerSuiteService.BuildVideoControlOverlayJs());
    }

    public void Navigate(string input)
    {
        _recentAutoNavs.Clear();
        var text = (input ?? "").Trim();
        if (string.IsNullOrEmpty(text)) return;

        if (!text.Contains("://") && PowerSuiteService.TryResolveSearchKeyword(text, out var kwUrl))
            text = kwUrl;

        if (App.Settings.Data.CleanTrackingUrlsEnabled &&
            (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            text = PowerSuiteService.CleanTrackingParams(text);

        if (!text.Contains("://"))
        {
            if (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) &&
                (text.Length == 9 || text[9] is ':' or '/'))
                text = "http://" + text;
            else if (text.Contains('.') && !text.Contains(' '))
                text = IsLocalOrLanHost("http://" + text) ? "http://" + text : "https://" + text;
            else
                text = App.Settings.BuildSearchUrl(text);
        }
        else if (App.Settings.Data.ShieldsHttpsOnly &&
                 text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                 !IsLocalOrLanHost(text))
        {
            text = "https://" + text[7..];
        }

        _pendingUrl = text;
        if (IsSleeping)
        {
            WakeTab();
            return;
        }
        var core = SafeCore;
        if (core != null)
        {
            try { core.Navigate(text); }
            catch (InvalidOperationException) { RecreateWebViewAfterCrash(clearEnvCache: true); }
        }
        else if (_engineInvalidated)
        {
            RecreateWebViewAfterCrash(clearEnvCache: true);
        }
    }

    public bool CanGoBack => (SafeCore?.CanGoBack == true) || _navIndex > 0;
    public bool CanGoForward => (SafeCore?.CanGoForward == true) || (_navIndex >= 0 && _navIndex + 1 < _navStack.Count);

    public async Task<double> GetActiveMediaTimeSecondsAsync()
    {
        try
        {
            var c = SafeCore;
            if (c == null) return 0;
            var raw = await c.ExecuteScriptAsync("""
                (() => {
                  const list = Array.from(document.querySelectorAll('video,audio'));
                  let best = 0;
                  for (const m of list) {
                    if (isFinite(m.currentTime) && m.currentTime > 1) {
                      if (!m.paused) return m.currentTime;
                      if (m.currentTime > best) best = m.currentTime;
                    }
                  }
                  return best;
                })()
                """);
            if (double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec) && sec > 1)
                return sec;
        }
        catch { }
        return 0;
    }

    public void ScheduleMediaSeek(double targetSec)
    {
        if (targetSec < 3) return;
        _pendingMediaSeekSec = targetSec;
        var c = SafeCore;
        if (c != null && !string.IsNullOrEmpty(CurrentUrl) && CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            _pendingMediaSeekSec = 0;
            ApplyMediaSeekScript(c, targetSec);
        }
    }

    private static void ApplyMediaSeekScript(CoreWebView2 core, double targetSec)
    {
        var secStr = targetSec.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        var js = $$"""
            (() => {
              const target = {{secStr}};
              let tries = 0;
              const timer = setInterval(() => {
                tries++;
                const list = Array.from(document.querySelectorAll('video,audio'));
                const m = list.find(x => x.readyState >= 1 && (!isFinite(x.duration) || x.duration > 5)) || list.find(x => x.readyState >= 1);
                if (m) {
                  clearInterval(timer);
                  try {
                    if (!isFinite(m.duration) || target < m.duration - 2) {
                      m.currentTime = target;
                      // Retry once after 600ms in case YouTube/Spotify player overrides initial currentTime on metadata load
                      setTimeout(() => {
                        try {
                          if (Math.abs(m.currentTime - target) > 3 && (!isFinite(m.duration) || target < m.duration - 2))
                            m.currentTime = target;
                        } catch {}
                      }, 600);
                    }
                  } catch {}
                } else if (tries > 35) {
                  clearInterval(timer);
                }
              }, 400);
            })()
            """;
        try { _ = core.ExecuteScriptAsync(js); } catch { }
    }

    public void GoBack()
    {
        try
        {
            var core = SafeCore;
            if (core?.CanGoBack == true) { core.GoBack(); return; }
            if (_navIndex > 0 && _navIndex - 1 < _navStack.Count)
            {
                _pendingJumpIndex = _navIndex - 1;
                Navigate(_navStack[_navIndex - 1].Url);
            }
        }
        catch { }
    }

    public void GoForward()
    {
        try
        {
            var core = SafeCore;
            if (core?.CanGoForward == true) { core.GoForward(); return; }
            if (_navIndex >= 0 && _navIndex + 1 < _navStack.Count)
            {
                _pendingJumpIndex = _navIndex + 1;
                Navigate(_navStack[_navIndex + 1].Url);
            }
        }
        catch { }
    }
    public void Reload()
    {
        _recentAutoNavs.Clear();
        if (IsSleeping) { WakeTab(); return; }
        var core = SafeCore;
        if (core != null)
        {
            try { core.Reload(); return; }
            catch (InvalidOperationException) { _engineInvalidated = true; }
            catch { return; }
        }
        if (_engineInvalidated || _initStarted)
            RecreateWebViewAfterCrash(clearEnvCache: _engineInvalidated);
    }
    public void Stop()
    {
        try { SafeCore?.Stop(); } catch { }
        SetLoadingState(false);
    }
    public void OpenDevTools() { try { SafeCore?.OpenDevToolsWindow(); } catch { } }
    public void PrintPage() { try { _ = SafeCore?.ExecuteScriptAsync("window.print();"); } catch { } }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _sessionAllowedCertHosts = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsCurrentThemeLight()
    {
        try
        {
            var theme = SettingsService.GetTheme(App.Settings?.Data.Theme ?? "midnight");
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(theme.Bg);
            double luma = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            return luma > 0.55;
        }
        catch { return false; }
    }

    public void ApplyPreferredColorScheme(bool isLight)
    {
        try
        {
            var core = SafeCore;
            if (core?.Profile != null)
                core.Profile.PreferredColorScheme = isLight
                    ? CoreWebView2PreferredColorScheme.Light
                    : CoreWebView2PreferredColorScheme.Dark;
        }
        catch { }
    }

    private static (string User, string Password)? ShowBasicAuthPrompt(string uri, string challenge)
    {
        var host = Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host : uri;
        var dlg = new Window
        {
            Title = $"Oturum Aç — {host}",
            Width = 390,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 20, 32)),
            Foreground = System.Windows.Media.Brushes.White,
            Topmost = true
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = $"● {host}", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White });
        sp.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(challenge) ? "Bu site kullanıcı adı ve şifre gerektiriyor." : $"Kimlik doğrulama gerekiyor ({challenge}).",
            FontSize = 11.5,
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 12)
        });
        sp.Children.Add(new TextBlock { Text = "Kullanıcı Adı", FontSize = 11.5, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)), Margin = new Thickness(0, 0, 0, 4) });
        var userBox = new TextBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59)),
            Foreground = System.Windows.Media.Brushes.White,
            CaretBrush = System.Windows.Media.Brushes.White,
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85)),
            Margin = new Thickness(0, 0, 0, 10)
        };
        sp.Children.Add(userBox);
        sp.Children.Add(new TextBlock { Text = "Şifre", FontSize = 11.5, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)), Margin = new Thickness(0, 0, 0, 4) });
        var passBox = new PasswordBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59)),
            Foreground = System.Windows.Media.Brushes.White,
            CaretBrush = System.Windows.Media.Brushes.White,
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85)),
            Margin = new Thickness(0, 0, 0, 14)
        };
        sp.Children.Add(passBox);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = new Button
        {
            Content = "İptal",
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59)),
            Foreground = System.Windows.Media.Brushes.White,
            BorderThickness = new Thickness(0),
            IsCancel = true
        };
        var okBtn = new Button
        {
            Content = "Giriş Yap",
            Padding = new Thickness(16, 6, 16, 6),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248)),
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(10, 16, 28)),
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            IsDefault = true
        };
        okBtn.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        row.Children.Add(cancelBtn);
        row.Children.Add(okBtn);
        sp.Children.Add(row);
        dlg.Content = sp;
        dlg.Loaded += (_, _) => userBox.Focus();
        return dlg.ShowDialog() == true ? (userBox.Text ?? "", passBox.Password ?? "") : null;
    }

    public async Task<bool> SavePageAsync()
    {
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            var safeTitle = string.IsNullOrWhiteSpace(CurrentTitle) ? "sayfa" : CurrentTitle;
            foreach (var ch in Path.GetInvalidFileNameChars()) safeTitle = safeTitle.Replace(ch, '_');
            if (safeTitle.Length > 80) safeTitle = safeTitle[..80].Trim();

            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Sayfayı Farklı Kaydet",
                FileName = safeTitle,
                Filter = "Web Sayfası, Tek Dosya (*.mhtml)|*.mhtml|Web Sayfası, Yalnızca HTML (*.html)|*.html",
                DefaultExt = ".mhtml",
                InitialDirectory = Directory.Exists(App.Settings.Data.DownloadsDir)
                    ? App.Settings.Data.DownloadsDir
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (sfd.ShowDialog() != true) return false;

            if (sfd.FileName.EndsWith(".mhtml", StringComparison.OrdinalIgnoreCase))
            {
                var cdpJson = await core.CallDevToolsProtocolMethodAsync("Page.captureSnapshot", "{\"format\":\"mhtml\"}");
                using var doc = JsonDocument.Parse(cdpJson);
                if (doc.RootElement.TryGetProperty("data", out var dataProp))
                {
                    await File.WriteAllTextAsync(sfd.FileName, dataProp.GetString() ?? "", System.Text.Encoding.UTF8);
                    return true;
                }
            }

            var htmlRaw = await core.ExecuteScriptAsync("document.documentElement ? document.documentElement.outerHTML : ''");
            var html = JsonSerializer.Deserialize<string>(htmlRaw) ?? "";
            await File.WriteAllTextAsync(sfd.FileName, html, System.Text.Encoding.UTF8);
            return true;
        }
        catch { return false; }
    }

    public async Task ClearFindInPageAsync()
    {
        _lastFindQuery = "";
        _lastFindIndex = 0;
        try
        {
            var core = SafeCore;
            if (core != null)
            {
                await core.ExecuteScriptAsync("""
                    try {
                      if (window.CSS && CSS.highlights) {
                        CSS.highlights.delete('aether-find');
                        CSS.highlights.delete('aether-find-active');
                      }
                      window.__aetherFindState = null;
                      window.getSelection && window.getSelection().removeAllRanges();
                    } catch(_) {}
                    """);
            }
        }
        catch { }
    }

    public async Task<int> GetCookieCountForUrlAsync(string url)
    {
        var core = SafeCore;
        if (core == null || string.IsNullOrWhiteSpace(url)) return 0;
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(url);
            return cookies?.Count ?? 0;
        }
        catch { return 0; }
    }

    public async Task<int> ClearSiteDataForUrlAsync(string url)
    {
        var core = SafeCore;
        if (core == null || string.IsNullOrWhiteSpace(url)) return 0;
        int removed = 0;
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(url);
            if (cookies != null)
            {
                foreach (var c in cookies)
                {
                    try { core.CookieManager.DeleteCookie(c); removed++; } catch { }
                }
            }
            await core.ExecuteScriptAsync("try{localStorage.clear();sessionStorage.clear();if(window.caches){caches.keys().then(ks=>ks.forEach(k=>caches.delete(k)));}}catch(_){}");
        }
        catch { }
        return removed;
    }

    public async Task ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds kinds, DateTime? startUtc = null)
    {
        try
        {
            var core = SafeCore;
            if (core?.Profile == null) return;
            if (startUtc.HasValue)
                await core.Profile.ClearBrowsingDataAsync(kinds, startUtc.Value, DateTime.UtcNow);
            else
                await core.Profile.ClearBrowsingDataAsync(kinds);
        }
        catch { }
    }

    public async Task ClearBrowsingDataAsync()
    {
        try
        {
            var core = SafeCore;
            if (core?.Profile != null)
                await core.Profile.ClearBrowsingDataAsync();
        }
        catch { }
    }

    // #1 Chrome/Edge Extension Management (CRX3/CRX2, Nested ZIP, Web Store, Browser Import)
    public async Task<(bool Ok, string Message)> LoadExtensionAsync(string folderOrArchive)
    {
        var core = SafeCore;
        if (core?.Profile == null) return (false, "WebView2 profili hazır değil.");
        try
        {
            var (prepOk, targetOrErr) = await Task.Run(() => ExtensionService.PrepareExtensionFolder(folderOrArchive));
            if (!prepOk) return (false, targetOrErr);

            var ext = await core.Profile.AddBrowserExtensionAsync(targetOrErr);
            if (!App.Settings.Data.InstalledExtensionPaths.Contains(targetOrErr, StringComparer.OrdinalIgnoreCase))
            {
                App.Settings.Data.InstalledExtensionPaths.Add(targetOrErr);
                App.Settings.Save();
            }
            App.ActivityLog.Log("SYS", "SUCCESS", $"Eklenti yüklendi: {ext.Name} ({ext.Id})");
            return (true, $"Eklenti yüklendi: {ext.Name}");
        }
        catch (Exception ex) { return (false, $"Eklenti hatası: {ex.Message}"); }
    }

    public async Task<(bool Ok, string Message)> LoadExtensionFromStoreAsync(string storeUrlOrId)
    {
        if (SafeCore?.Profile == null) return (false, "WebView2 profili hazır değil.");
        var (dlOk, folderOrErr) = await ExtensionService.DownloadFromStoreAsync(storeUrlOrId);
        if (!dlOk) return (false, folderOrErr);
        return await LoadExtensionAsync(folderOrErr);
    }

    public async Task<(bool Ok, string Message)> RemoveExtensionAsync(CoreWebView2BrowserExtension ext)
    {
        try
        {
            var name = ext.Name;
            await ext.RemoveAsync();
            // Also prune matching persisted path if its manifest matches this extension name
            App.Settings.Data.InstalledExtensionPaths.RemoveAll(p =>
            {
                if (!Directory.Exists(p)) return true;
                var info = ExtensionService.ReadManifestInfo(p);
                return info.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
            });
            App.Settings.Save();
            App.ActivityLog.Log("SYS", "INFO", $"Eklenti kaldırıldı: {name}");
            return (true, $"Kaldırıldı: {name}");
        }
        catch (Exception ex) { return (false, $"Kaldırma hatası: {ex.Message}"); }
    }

    private static bool IsBuiltInRuntimeComponent(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        var n = name.Trim();
        return n.StartsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("Microsoft Clipboard", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("Microsoft Web", StringComparison.OrdinalIgnoreCase)
            || n.Equals("Edge PDF Viewer", StringComparison.OrdinalIgnoreCase)
            || n.Equals("Chromium PDF Viewer", StringComparison.OrdinalIgnoreCase)
            || n.Equals("Chrome PDF Viewer", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<CoreWebView2BrowserExtension>> GetExtensionsAsync()
    {
        var core = SafeCore;
        if (core?.Profile == null) return [];
        try
        {
            var all = await core.Profile.GetBrowserExtensionsAsync();
            return all.Where(e => !IsBuiltInRuntimeComponent(e.Name)).ToList();
        }
        catch { return []; }
    }

    // #10 Live Tab Thumbnail Preview
    public async Task<System.Windows.Media.ImageSource?> CaptureThumbnailAsync()
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return LastThumbnail;
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 300;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            LastThumbnail = bmp;
            return bmp;
        }
        catch { return LastThumbnail; }
    }

    // #11 Full-Page Screenshot via CDP
    public async Task<bool> CaptureFullPageScreenshotAsync(string filePath)
    {
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            var json = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", "{\"format\":\"png\",\"captureBeyondViewport\":true}");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var dp) && dp.GetString() is string b64)
            {
                await File.WriteAllBytesAsync(filePath, Convert.FromBase64String(b64));
                return true;
            }
        }
        catch { }
        return false;
    }

    // #12 Opera GX Resource Monitor (JS Heap MB, Force GC, Network Limiter)
    public async Task<double> GetJsMemoryMbAsync()
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return 0;
        try
        {
            var json = await core.CallDevToolsProtocolMethodAsync("Performance.getMetrics", "{}");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("metrics", out var arr))
            {
                foreach (var m in arr.EnumerateArray())
                    if (m.GetProperty("name").GetString() == "JSHeapUsedSize")
                        return m.GetProperty("value").GetDouble() / (1024.0 * 1024.0);
            }
        }
        catch { }
        return 0;
    }

    public async Task CollectGarbageAsync()
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return;
        try { await core.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}"); } catch { }
    }

    public async Task SetNetworkThrottleAsync(string mode)
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return;
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            string p = mode switch
            {
                "slow" => "{\"offline\":false,\"latency\":400,\"downloadThroughput\":50000,\"uploadThroughput\":25000}",
                "3g" => "{\"offline\":false,\"latency\":150,\"downloadThroughput\":180000,\"uploadThroughput\":85000}",
                "4g" => "{\"offline\":false,\"latency\":40,\"downloadThroughput\":1500000,\"uploadThroughput\":750000}",
                _ => "{\"offline\":false,\"latency\":0,\"downloadThroughput\":-1,\"uploadThroughput\":-1}"
            };
            await core.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions", p);
        }
        catch { }
    }

    // #13 Smart Force Dark Mode
    public void SetForceDarkMode(bool enable, bool respectNativeDark = true)
    {
        var core = SafeCore;
        if (core == null) return;
        // Never apply force dark override to Aether's own internal themed pages (newtab/settings)
        bool isInternal = !CurrentUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        bool effective = enable && !isInternal;
        _ = core.ExecuteScriptAsync("document.getElementById('__aether_force_dark')?.remove();");
        _ = ApplyNativeAutoDarkModeAsync(core, effective, respectNativeDark);
    }

    private static bool IsDomainMatch(string host, string domain)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(domain)) return false;
        return host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }

    private static SiteProfileRule? FindSiteProfile(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        if (App.Settings.Data.SiteProfiles.TryGetValue(host, out var exact)) return exact;
        foreach (var kv in App.Settings.Data.SiteProfiles)
        {
            if (kv.Key.Equals(host, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }
        return null;
    }

    private static bool IsSearchEngineHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.ToLowerInvariant();
        return h == "google.com" || h.EndsWith(".google.com") || h.Contains(".google.") ||
               h == "bing.com" || h.EndsWith(".bing.com") ||
               h == "duckduckgo.com" || h.EndsWith(".duckduckgo.com") ||
               h == "search.brave.com" || h.EndsWith(".yandex.com") || h.EndsWith(".yandex.ru") ||
               h == "yandex.com" || h == "yandex.com.tr" || h.EndsWith(".startpage.com");
    }

    private static string UnwrapSearchRedirectUrl(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Host.Contains("google.", StringComparison.OrdinalIgnoreCase)) &&
                uri.AbsolutePath.Equals("/url", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(uri.Query))
            {
                foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq <= 0) continue;
                    var k = pair[..eq];
                    if (k.Equals("url", StringComparison.OrdinalIgnoreCase) || k.Equals("q", StringComparison.OrdinalIgnoreCase))
                    {
                        var decoded = Uri.UnescapeDataString(pair[(eq + 1)..]);
                        if (decoded.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            decoded.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            return decoded;
                    }
                }
            }
        }
        catch { }
        return url;
    }

    private static async Task ApplyNativeAutoDarkModeAsync(CoreWebView2 core, bool enable, bool respectNativeDark = true)
    {
        try
        {
            bool shouldEnable = enable;
            if (shouldEnable && respectNativeDark)
            {
                // Avoid double-darkening sites that already render a native dark theme (Reddit, YouTube, GitHub, Discord, X)
                try
                {
                    var probe = await core.ExecuteScriptAsync("""
                        (() => {
                          try {
                            const meta = document.querySelector('meta[name="color-scheme"]')?.content || '';
                            const cs = getComputedStyle(document.documentElement);
                            const bs = document.body ? getComputedStyle(document.body) : cs;
                            const parseRgb = s => {
                              const m = (s || '').match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\)/);
                              if (!m) return null;
                              const a = m[4] !== undefined ? parseFloat(m[4]) : 1;
                              if (a < 0.15) return null;
                              return (0.299 * +m[1] + 0.587 * +m[2] + 0.114 * +m[3]) / 255;
                            };
                            const bgLuma = parseRgb(bs.backgroundColor) ?? parseRgb(cs.backgroundColor);
                            if (bgLuma !== null && bgLuma < 0.28) return 'dark';
                            if (bgLuma === null && /\bdark\b/i.test(meta) && !/\blight\b/i.test(meta)) return 'dark';
                          } catch {}
                          return 'light';
                        })()
                        """);
                    if (probe != null && probe.Contains("dark", StringComparison.OrdinalIgnoreCase))
                        shouldEnable = false;
                }
                catch { }
            }

            // CDP spec: "{}" cleanly resets the override back to Chromium default (whereas {"enabled":false} can leave stale tiles)
            await core.CallDevToolsProtocolMethodAsync(
                "Emulation.setAutoDarkModeOverride",
                shouldEnable ? "{\"enabled\":true}" : "{}");

            // Force a clean non-destructive repaint so toggling dark mode takes effect immediately without F5
            _ = core.ExecuteScriptAsync("(() => { try { const r = document.documentElement; if (!r) return; const o = r.style.opacity; r.style.opacity = '0.9999'; void r.offsetHeight; r.style.opacity = o; } catch {} })();");
        }
        catch (Exception ex)
        {
            App.ActivityLog?.Log("SYS", "WARN", $"Native AutoDarkMode CDP hatası: {ex.Message}");
        }
    }

    // #18 Video Speed & Audio EQ
    public void SetPlaybackSpeed(double speed)
    {
        PlaybackSpeed = Math.Clamp(speed, 0.25, 4.0);
        try { _ = SafeCore?.ExecuteScriptAsync(PrivacyAndPowerService.BuildPlaybackSpeedJs(PlaybackSpeed)); } catch { }
    }

    public void SetAudioEq(double bassDb, double midDb, double trebleDb)
    {
        var b = bassDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        var m = midDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        var t = trebleDb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        try { _ = SafeCore?.ExecuteScriptAsync($"if(window.__aetherSetEq) window.__aetherSetEq({b},{m},{t});"); } catch { }
    }

    // #19 Offline Page Archiver (.mhtml & PDF)
    public async Task<byte[]?> CaptureCleanGoogleMapsPngAsync()
    {
        var core = SafeCore;
        if (core == null) return null;
        try
        {
            await core.ExecuteScriptAsync("document.documentElement.classList.add('__aether_maps_clean');");
            await Task.Delay(135);
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            return ms.ToArray();
        }
        catch { return null; }
        finally
        {
            try { await core.ExecuteScriptAsync("document.documentElement.classList.remove('__aether_maps_clean');"); } catch { }
        }
    }

    public async Task<bool> SaveOfflineMhtmlAsync(string filePath)
    {
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            var json = await core.CallDevToolsProtocolMethodAsync("Page.captureSnapshot", "{\"format\":\"mhtml\"}");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var dp) && dp.GetString() is string mhtml)
            {
                await File.WriteAllTextAsync(filePath, mhtml);
                return true;
            }
        }
        catch { }
        return false;
    }

    public async Task<bool> SaveAsPdfAsync(string filePath)
    {
        var core = SafeCore;
        if (core == null) return false;
        try { return await core.PrintToPdfAsync(filePath); }
        catch { return false; }
    }

    // Built-In Full-Page & Dynamic DOM Translator (Native C# Bridge — 0 CORS/CSP issues)
    public void TranslateFullPage(string? targetLang = null)
    {
        if (SafeCore == null) return;
        var tl = string.IsNullOrWhiteSpace(targetLang)
            ? (string.IsNullOrWhiteSpace(App.Settings.Data.TranslateTargetLang) ? "tr" : App.Settings.Data.TranslateTargetLang)
            : targetLang;
        _translateCts?.Cancel();
        _translateCts = new CancellationTokenSource();
        IsTranslated = true;
        TranslatedTargetLang = tl;
        TranslatedNodeCount = 0;
        App.ActivityLog.Log("NAV", "INFO", $"Sayfa çevriliyor (→ {tl.ToUpperInvariant()}): {CurrentUrl}");
        TranslationStateChanged?.Invoke(this);
        _ = RunPageTranslateScriptAsync(tl);
    }

    private async Task RunPageTranslateScriptAsync(string targetLang)
    {
        try
        {
            var core = SafeCore;
            if (core == null) return;
            var raw = await core.ExecuteScriptAsync(TranslatorService.BuildPageTranslateJs(targetLang));
            App.ActivityLog.Log("NAV", "INFO", $"Çeviri tarama sonucu: {raw}");
            if (!string.IsNullOrWhiteSpace(raw) && raw.Contains("\"nodes\":0"))
            {
                IsTranslated = false;
                TranslationStateChanged?.Invoke(this);
            }
        }
        catch (Exception ex)
        {
            App.ActivityLog.Log("NAV", "ERROR", $"Çeviri betiği hatası: {ex.Message}");
        }
    }

    public void RevertTranslation()
    {
        _translateCts?.Cancel();
        IsTranslated = false;
        TranslatedNodeCount = 0;
        DetectedSourceLang = "";
        try { _ = SafeCore?.ExecuteScriptAsync(TranslatorService.RevertPageTranslateJs); } catch { }
        TranslationStateChanged?.Invoke(this);
    }

    private async Task HandleTranslateBatchAsync(int reqId, string targetLang, List<string> texts)
    {
        var ct = _translateCts?.Token ?? CancellationToken.None;
        try
        {
            var res = await TranslatorService.TranslateBatchAsync(texts, targetLang, "auto", ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || !IsTranslated || TranslatedTargetLang != targetLang) return;

            if (!string.IsNullOrWhiteSpace(res.DetectedLang) && string.IsNullOrWhiteSpace(DetectedSourceLang))
                DetectedSourceLang = res.DetectedLang;
            TranslatedNodeCount += texts.Count;

            var arrJson = JsonSerializer.Serialize(res.TranslatedTexts);
            var detJson = JsonSerializer.Serialize(res.DetectedLang ?? "");
            _ = Dispatcher.BeginInvoke(() =>
            {
                var core = SafeCore;
                if (core != null && IsTranslated && TranslatedTargetLang == targetLang)
                {
                    try { _ = core.ExecuteScriptAsync($"window.__aetherApplyTranslate && window.__aetherApplyTranslate({reqId}, {arrJson}, {detJson});"); } catch { }
                    TranslationStateChanged?.Invoke(this);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.ActivityLog.Log("NAV", "WARN", $"Çeviri paketi hatası: {ex.Message}");
        }
    }

    // #29 Extract Page Text for Optional Local AI Assistant
    public async Task<string> GetPageTextForAiAsync()
    {
        var core = SafeCore;
        if (core == null) return "";
        try
        {
            var raw = await core.ExecuteScriptAsync("(document.body ? document.body.innerText : '').slice(0, 6000)");
            return JsonSerializer.Deserialize<string>(raw) ?? "";
        }
        catch { return ""; }
    }

    private string _lastSponsorBlockVideoId = "";

    private async Task TryAttachSponsorBlockAsync(string url)
    {
        var vid = SponsorBlockService.ExtractYouTubeVideoId(url);
        if (string.IsNullOrEmpty(vid))
        {
            _lastSponsorBlockVideoId = "";
            return;
        }
        if (vid == _lastSponsorBlockVideoId) return;
        _lastSponsorBlockVideoId = vid;

        var segments = await SponsorBlockService.GetSegmentsAsync(vid);
        if (segments.Count == 0) return;

        var segJson = System.Text.Json.JsonSerializer.Serialize(
            segments.Select(s => new { start = s.Start, end = s.End, cat = s.Category }));

        var js = $$"""
            (function(){
              const vid = '{{vid}}';
              const segs = {{segJson}};
              if (window.__aetherSbTimer) { clearInterval(window.__aetherSbTimer); window.__aetherSbTimer = null; }
              const skipped = new Set();
              const catNames = { sponsor:'Sponsor', selfpromo:'Kendi Tanıtımı', interaction:'Abone Hatırlatma', intro:'Giriş', outro:'Kapanış' };
              function showSbToast(label, durSec, prevTime, v) {
                let el = document.getElementById('__aether_sb_toast');
                if (!el) {
                  el = document.createElement('div');
                  el.id = '__aether_sb_toast';
                  el.style.cssText = 'position:fixed;left:18px;bottom:78px;z-index:2147483646;background:rgba(15,18,28,.92);color:#f8fafc;border:1px solid rgba(143,149,247,.55);border-radius:10px;padding:7px 12px;font:600 12px/1.3 "Segoe UI",sans-serif;display:flex;align-items:center;gap:10px;box-shadow:0 8px 24px rgba(0,0,0,.45);backdrop-filter:blur(8px);';
                  document.body.appendChild(el);
                }
                const txt = document.createElement('span');
                txt.textContent = label + ' atlandı (' + Math.round(durSec) + 'sn)';
                const btn = document.createElement('button');
                btn.id = '__aether_sb_undo';
                btn.type = 'button';
                btn.textContent = 'Geri Al';
                btn.style.cssText = 'background:rgba(143,149,247,.25);color:#e2e8f0;border:1px solid rgba(143,149,247,.5);border-radius:6px;padding:2px 8px;cursor:pointer;font:600 11px "Segoe UI",sans-serif;';
                btn.onclick = () => { try { v.currentTime = prevTime; el.remove(); } catch {} };
                el.replaceChildren(txt, btn);
                el.style.display = 'flex';
                clearTimeout(window.__aetherSbHide);
                window.__aetherSbHide = setTimeout(() => { try { el.remove(); } catch {} }, 4200);
              }
              window.__aetherSbTimer = setInterval(() => {
                if (!location.search.includes('v=' + vid)) {
                  clearInterval(window.__aetherSbTimer); window.__aetherSbTimer = null;
                  const stale = document.getElementById('__aether_sb_toast'); if (stale) stale.remove();
                  return;
                }
                const v = document.querySelector('video.html5-main-video');
                if (!v || v.paused || v.readyState < 2) return;
                const t = v.currentTime;
                for (let i = 0; i < segs.length; i++) {
                  if (skipped.has(i)) continue;
                  const s = segs[i];
                  if (t >= s.start && t < s.end - 0.4) {
                    skipped.add(i);
                    const prev = t;
                    v.currentTime = s.end;
                    showSbToast(catNames[s.cat] || 'Sponsor', s.end - s.start, prev, v);
                    break;
                  }
                }
              }, 450);
            })();
            """;

        await Dispatcher.InvokeAsync(() =>
        {
            var c = SafeCore;
            if (c != null && (c.Source ?? CurrentUrl).Contains(vid, StringComparison.Ordinal))
                _ = c.ExecuteScriptAsync(js);
        });
    }

    private const string CookieBannerAutoDismissJs = """
        (function(){
          if (window.__aetherCookieDismissed) return;
          window.__aetherCookieDismissed = true;
          const rejectSelectors = [
            '#onetrust-reject-all-handler',
            '#CybotCookiebotDialogBodyButtonDecline',
            'button[id*="reject" i]',
            'button[class*="reject" i]',
            'button[data-testid*="reject" i]',
            '.qc-cmp2-summary-buttons button[mode="secondary"]',
            '#didomi-notice-disagree-button',
            '.fc-cta-do-not-consent',
            'button[aria-label*="Reject all" i]',
            'button[aria-label*="Tümünü reddet" i]',
            'button[aria-label*="Reddet" i]',
            'button.cky-btn-reject',
            '.cmplz-deny',
            '.cc-deny'
          ];
          const hideSelectors = [
            '#onetrust-consent-sdk',
            '#CybotCookiebotDialog',
            '#CybotCookiebotDialogBodyUnderlay',
            '.qc-cmp2-container',
            '#didomi-host',
            '.fc-consent-root',
            '.cky-consent-container',
            '.cc-window',
            '#cookie-notice',
            '#cookie-law-info-bar',
            '[id*="cookie-banner" i]',
            '[class*="cookie-banner" i]'
          ];
          function dismiss() {
            for (const sel of rejectSelectors) {
              try {
                const btn = document.querySelector(sel);
                if (btn && btn.offsetParent !== null) { btn.click(); return; }
              } catch {}
            }
            let hid = false;
            for (const sel of hideSelectors) {
              try {
                document.querySelectorAll(sel).forEach(el => {
                  if (el && el.style && el.style.display !== 'none') {
                    el.style.setProperty('display', 'none', 'important');
                    hid = true;
                  }
                });
              } catch {}
            }
            if (hid) {
              try {
                if (getComputedStyle(document.body).overflow === 'hidden') document.body.style.overflow = 'auto';
                if (getComputedStyle(document.documentElement).overflow === 'hidden') document.documentElement.style.overflow = 'auto';
              } catch {}
            }
          }
          setTimeout(dismiss, 450);
          setTimeout(dismiss, 1800);
        })();
        """;

    public bool IsMobileUserAgent { get; private set; }
    private string _defaultDesktopUserAgent = "";
    private const string DesktopUaFallback =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36";
    private const string MobileUaString =
        "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Mobile Safari/537.36";

    public void SetMobileUserAgent(bool mobile, bool reloadIfReady = true)
    {
        IsMobileUserAgent = mobile;
        var core = SafeCore;
        if (core == null) return;
        try
        {
            var desktopUa = !string.IsNullOrWhiteSpace(_defaultDesktopUserAgent) ? _defaultDesktopUserAgent : DesktopUaFallback;
            var targetUa = mobile ? MobileUaString : desktopUa;
            core.Settings.UserAgent = targetUa;

            // Also override Chromium Client Hints (Sec-CH-UA-Mobile & platform) so sites like YouTube/X don't stay stuck on mobile!
            var cdpPayload = System.Text.Json.JsonSerializer.Serialize(new
            {
                userAgent = targetUa,
                platform = mobile ? "Android" : "Win32",
                userAgentMetadata = new
                {
                    platform = mobile ? "Android" : "Windows",
                    platformVersion = mobile ? "14.0.0" : "15.0.0",
                    architecture = mobile ? "" : "x86",
                    model = mobile ? "Pixel 8" : "",
                    mobile = mobile
                }
            });
            _ = core.CallDevToolsProtocolMethodAsync("Emulation.setUserAgentOverride", cdpPayload);

            if (reloadIfReady)
            {
                var cur = core.Source ?? CurrentUrl;
                if (!mobile && Uri.TryCreate(cur, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    var host = u.Host;
                    string? rewritten = null;
                    if (host.Equals("m.youtube.com", StringComparison.OrdinalIgnoreCase))
                    {
                        var ub = new UriBuilder(u) { Host = "www.youtube.com" };
                        var q = ub.Query.TrimStart('?');
                        if (!q.Contains("app=desktop", StringComparison.OrdinalIgnoreCase))
                            ub.Query = string.IsNullOrEmpty(q) ? "app=desktop" : q + "&app=desktop";
                        rewritten = ub.Uri.AbsoluteUri;
                    }
                    else if (host.StartsWith("m.", StringComparison.OrdinalIgnoreCase) && host.Length > 2)
                    {
                        var ub = new UriBuilder(u) { Host = "www." + host[2..] };
                        rewritten = ub.Uri.AbsoluteUri;
                    }
                    else if (host.StartsWith("mobile.", StringComparison.OrdinalIgnoreCase) && host.Length > 7)
                    {
                        var ub = new UriBuilder(u) { Host = host[7..] };
                        rewritten = ub.Uri.AbsoluteUri;
                    }

                    if (!string.IsNullOrEmpty(rewritten))
                    {
                        core.Navigate(rewritten);
                        return;
                    }
                }
                core.Reload();
            }
        }
        catch { }
    }

    public void SetZoom(double factor)
    {
        ZoomFactor = Math.Round(Math.Clamp(factor, 0.5, 2.5), 2);
        try { if (!_engineInvalidated && !IsSleeping) WebView.ZoomFactor = ZoomFactor; } catch { }
    }

    public void SetVolume(int percent, bool muted)
    {
        VolumePercent = Math.Clamp(percent, 0, 300);
        IsMuted = muted || VolumePercent == 0;
        var core = SafeCore;
        if (core != null)
        {
            try
            {
                core.IsMuted = IsMuted;
                ApplyVolumeScript(IsMuted ? 0 : VolumePercent);
            }
            catch { }
        }
    }

    private void ApplyVolumeScript(int pct)
    {
        var core = SafeCore;
        if (core == null) return;
        var js = $$"""
            (function(v){
                if (typeof window.__aetherSetVol === 'function') {
                    window.__aetherSetVol(v);
                } else {
                    const ratio = Math.max(0, Math.min(1, v / 100));
                    document.querySelectorAll('video,audio').forEach(el => { try { el.volume = ratio; } catch(e){} });
                    const mp = document.getElementById('movie_player');
                    if (mp && typeof mp.setVolume === 'function' && v <= 100) { try { mp.setVolume(v); } catch(e){} }
                }
            })({{pct}});
            """;
        try { _ = core.ExecuteScriptAsync(js); } catch { }
    }

    public void ToggleSpeedreader() { try { _ = SafeCore?.ExecuteScriptAsync(SpeedreaderJs); } catch { } }

    private string _lastFindQuery = "";
    private int _lastFindIndex;
    private bool _lastFindCaseSensitive;

    public async Task<(bool Found, int Current, int Total)> FindInPageAsync(
        string query, bool backwards = false, bool caseSensitive = false, bool stepOnly = false)
    {
        var core = SafeCore;
        if (core == null) return (false, 0, 0);
        try
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                await ClearFindInPageAsync();
                return (false, 0, 0);
            }

            var qJson = JsonSerializer.Serialize(query);
            var backStr = backwards ? "true" : "false";
            var csStr = caseSensitive ? "true" : "false";
            var stepStr = (stepOnly && string.Equals(query, _lastFindQuery, StringComparison.Ordinal) && caseSensitive == _lastFindCaseSensitive)
                ? "true" : "false";

            var js = $$"""
                (function(){
                  const q = {{qJson}};
                  const back = {{backStr}};
                  const cs = {{csStr}};
                  const stepOnly = {{stepStr}};

                  if (!document.getElementById('__aether_find_style')) {
                    const st = document.createElement('style');
                    st.id = '__aether_find_style';
                    st.textContent = `
                      ::highlight(aether-find) { background-color: rgba(250, 204, 21, 0.42); color: inherit; }
                      ::highlight(aether-find-active) { background-color: #f97316; color: #0b0c10; }
                    `;
                    (document.head || document.documentElement).appendChild(st);
                  }

                  const st = window.__aetherFindState;
                  let ranges = null;
                  let idx = 0;

                  if (stepOnly && st && st.q === q && st.cs === cs && Array.isArray(st.ranges) && st.ranges.length > 0) {
                    ranges = st.ranges;
                    idx = back
                      ? (st.idx <= 0 ? ranges.length - 1 : st.idx - 1)
                      : (st.idx >= ranges.length - 1 ? 0 : st.idx + 1);
                  } else {
                    ranges = [];
                    const needle = cs ? q : q.toLowerCase();
                    const nLen = needle.length;
                    const skipTags = new Set(['SCRIPT','STYLE','NOSCRIPT','TEMPLATE','TEXTAREA','IFRAME','SVG']);
                    const walker = document.createTreeWalker(document.body || document.documentElement, NodeFilter.SHOW_TEXT, {
                      acceptNode(node) {
                        const p = node.parentElement;
                        if (!p || skipTags.has(p.tagName)) return NodeFilter.FILTER_REJECT;
                        if (p.offsetParent === null && getComputedStyle(p).position !== 'fixed') return NodeFilter.FILTER_REJECT;
                        return NodeFilter.FILTER_ACCEPT;
                      }
                    });
                    let node;
                    while ((node = walker.nextNode()) && ranges.length < 2500) {
                      const raw = node.nodeValue;
                      if (!raw || raw.length < nLen) continue;
                      const hay = cs ? raw : raw.toLowerCase();
                      let pos = 0;
                      while (pos <= hay.length - nLen && ranges.length < 2500) {
                        const hit = hay.indexOf(needle, pos);
                        if (hit < 0) break;
                        try {
                          const r = document.createRange();
                          r.setStart(node, hit);
                          r.setEnd(node, hit + nLen);
                          ranges.push(r);
                        } catch(_) {}
                        pos = hit + nLen;
                      }
                    }
                    idx = back && ranges.length > 0 ? ranges.length - 1 : 0;
                  }

                  window.__aetherFindState = { q, cs, ranges, idx };

                  if (window.CSS && CSS.highlights) {
                    CSS.highlights.delete('aether-find');
                    CSS.highlights.delete('aether-find-active');
                    if (ranges.length > 0) {
                      CSS.highlights.set('aether-find', new Highlight(...ranges));
                      CSS.highlights.set('aether-find-active', new Highlight(ranges[idx]));
                    }
                  }

                  if (ranges.length > 0) {
                    const active = ranges[idx];
                    try {
                      const rect = active.getBoundingClientRect();
                      const inView = rect.top >= 40 && rect.bottom <= (window.innerHeight - 40);
                      if (!inView) {
                        const el = active.startContainer.parentElement;
                        if (el && el.scrollIntoView) el.scrollIntoView({ behavior: 'smooth', block: 'center', inline: 'nearest' });
                      }
                      if (!window.CSS || !CSS.highlights) {
                        const sel = window.getSelection();
                        sel.removeAllRanges();
                        sel.addRange(active);
                      }
                    } catch(_) {}
                    return JSON.stringify({ found: true, current: idx + 1, total: ranges.length });
                  }
                  return JSON.stringify({ found: false, current: 0, total: 0 });
                })()
                """;
            var raw = await core.ExecuteScriptAsync(js);
            var inner = JsonSerializer.Deserialize<string>(raw) ?? "{}";
            using var doc = JsonDocument.Parse(inner);
            bool found = doc.RootElement.TryGetProperty("found", out var fp) && fp.GetBoolean();
            int current = doc.RootElement.TryGetProperty("current", out var cp) ? cp.GetInt32() : 0;
            int total = doc.RootElement.TryGetProperty("total", out var tp) ? tp.GetInt32() : 0;
            _lastFindQuery = query;
            _lastFindCaseSensitive = caseSensitive;
            _lastFindIndex = current;
            return (found, current, total);
        }
        catch { return (false, 0, 0); }
    }

    public async Task ControlMediaAsync(string action)
    {
        if (action == "pip")
        {
            await TogglePictureInPictureAsync(enterOnly: false);
            return;
        }
        var core = SafeCore;
        if (core == null || IsSleeping) return;

        var act = JsonSerializer.Serialize(action);
        var js = $$"""
            (function(){
                const act={{act}};
                function collectMedia(root, out) {
                    if (!root) return;
                    try {
                        root.querySelectorAll('video,audio').forEach(m => out.push(m));
                        root.querySelectorAll('*').forEach(el => {
                            if (el.shadowRoot) collectMedia(el.shadowRoot, out);
                            if (el.tagName === 'IFRAME') {
                                try { if (el.contentDocument) collectMedia(el.contentDocument, out); } catch(_) {}
                            }
                        });
                    } catch(_) {}
                }
                const list = [];
                collectMedia(document, list);
                const t = list.find(m => !m.paused && !m.ended)
                       || list.find(m => m.tagName === 'VIDEO' && m.readyState >= 1)
                       || list.find(m => m.tagName === 'VIDEO')
                       || list[0];
                if (!t) {
                    // Fallback for Spotify/web players using play button
                    const btn = document.querySelector('[data-testid="control-button-playpause"], .ytp-play-button, [data-a-target="player-play-pause-button"]');
                    if (btn && act === 'toggle') btn.click();
                    return;
                }
                if (act === 'toggle') {
                    if (t.paused) t.play().catch(() => {
                        const btn = document.querySelector('[data-testid="control-button-playpause"], .ytp-play-button, [data-a-target="player-play-pause-button"]');
                        if (btn) btn.click();
                    });
                    else t.pause();
                }
                else if (act === 'back') { t.currentTime = Math.max(0, (t.currentTime || 0) - 10); }
                else if (act === 'fwd') { t.currentTime = (t.currentTime || 0) + 10; }
            })();
            """;
        var cdpParams = JsonSerializer.Serialize(new
        {
            expression = js,
            userGesture = true,
            awaitPromise = false
        });
        try { await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", cdpParams); }
        catch (Exception ex) { App.ActivityLog.Log("MEDIA", "WARN", $"Medya kontrolü başarısız: {ex.Message}"); }
    }

    /// <summary>
    /// Fixed Picture-in-Picture using Chromium CDP Runtime.evaluate(userGesture: true)
    /// so requestPictureInPicture() NEVER fails with NotAllowedError, strips disablePictureInPicture,
    /// and finds videos across Light DOM, Shadow DOM, and same-origin iframes!
    /// </summary>
    public async Task ToggleReaderModeAsync()
    {
        var core = SafeCore;
        if (core == null) return;
        const string js = """
            (function(){
              const existing = document.getElementById('__aether_reader_overlay');
              if (existing) { existing.remove(); document.documentElement.style.overflow = ''; return; }
              const title = (document.querySelector('h1')?.innerText || document.title || '').trim();
              const root = document.querySelector('article') || document.querySelector('main') || document.querySelector('[role="main"]') || document.body;
              const nodes = Array.from(root.querySelectorAll('h1,h2,h3,p,blockquote,li,pre'));
              const blocks = [];
              const seen = new Set();
              for (const el of nodes) {
                if (el.closest('nav,header,footer,aside,.sidebar,.menu,.comments,#comments')) continue;
                const txt = (el.innerText || '').trim();
                if (txt.length < (el.tagName === 'P' ? 35 : 8) || seen.has(txt)) continue;
                seen.add(txt);
                const tag = el.tagName.toLowerCase();
                blocks.push({ tag, txt });
              }
              if (blocks.length === 0) {
                const raw = (document.body.innerText || '').trim().split(/\n{2,}/).filter(x => x.trim().length > 30).slice(0, 60);
                raw.forEach(t => blocks.push({ tag: 'p', txt: t.trim() }));
              }
              const words = blocks.reduce((a, b) => a + b.txt.split(/\s+/).length, 0);
              const mins = Math.max(1, Math.round(words / 220));

              const ov = document.createElement('div');
              ov.id = '__aether_reader_overlay';
              ov.style.cssText = 'position:fixed;inset:0;z-index:2147483647;overflow-y:auto;background:#0f1117;color:#e2e8f0;font-family:Georgia,Cambria,"Segoe UI",serif;padding:0;transition:background .18s,color .18s;';
              let fontSize = 19;
              const themes = {
                dark:  { bg:'#0f1117', fg:'#e2e8f0', muted:'#94a3b8', bar:'#161922', line:'#262b38' },
                sepia: { bg:'#f4ecd8', fg:'#2d2417', muted:'#6b5a42', bar:'#eadfc6', line:'#d6c7a8' },
                light: { bg:'#fafafa', fg:'#1e293b', muted:'#64748b', bar:'#ffffff', line:'#e2e8f0' }
              };
              const bar = document.createElement('div');
              bar.style.cssText = 'position:sticky;top:0;display:flex;justify-content:space-between;align-items:center;padding:10px 24px;border-bottom:1px solid #262b38;background:#161922;font-family:"Segoe UI",sans-serif;font-size:12px;';
              bar.innerHTML = `<div style="font-weight:600;opacity:.9;">◈ Aether Okuyucu Modu • ~${mins} dk okuma (${words} kelime)</div>
                <div style="display:flex;gap:6px;align-items:center;">
                  <button id="__ar_dm" style="padding:4px 9px;border-radius:6px;border:1px solid #334155;background:#1e293b;color:#fff;cursor:pointer;">Koyu</button>
                  <button id="__ar_sp" style="padding:4px 9px;border-radius:6px;border:1px solid #334155;background:#f4ecd8;color:#2d2417;cursor:pointer;">Sepya</button>
                  <button id="__ar_lt" style="padding:4px 9px;border-radius:6px;border:1px solid #334155;background:#fff;color:#0f172a;cursor:pointer;">Açık</button>
                  <button id="__ar_fm" style="padding:4px 9px;border-radius:6px;border:1px solid #334155;background:transparent;color:inherit;cursor:pointer;">A−</button>
                  <button id="__ar_fp" style="padding:4px 9px;border-radius:6px;border:1px solid #334155;background:transparent;color:inherit;cursor:pointer;">A+</button>
                  <button id="__ar_cl" style="padding:4px 10px;border-radius:6px;border:1px solid #475569;background:transparent;color:inherit;cursor:pointer;font-weight:600;">✕ Kapat (F9)</button>
                </div>`;
              const art = document.createElement('article');
              art.style.cssText = 'max-width:740px;margin:40px auto 90px;padding:0 24px;line-height:1.78;font-size:19px;';
              const h = document.createElement('h1');
              h.textContent = title;
              h.style.cssText = 'font-size:30px;line-height:1.25;margin:0 0 24px;font-weight:700;';
              art.appendChild(h);
              for (const b of blocks) {
                const el = document.createElement(b.tag === 'h1' ? 'h2' : b.tag);
                el.textContent = b.txt;
                if (b.tag === 'p') el.style.margin = '0 0 18px';
                else if (b.tag === 'blockquote') el.style.cssText = 'border-left:3px solid #818cf8;padding:4px 16px;margin:18px 0;opacity:.88;font-style:italic;';
                else if (b.tag === 'pre') el.style.cssText = 'background:rgba(128,128,128,.14);padding:12px;border-radius:8px;overflow-x:auto;font-family:Consolas,monospace;font-size:14px;';
                else if (b.tag === 'h2' || b.tag === 'h3') el.style.margin = '26px 0 12px';
                art.appendChild(el);
              }
              ov.appendChild(bar);
              ov.appendChild(art);
              document.body.appendChild(ov);
              document.documentElement.style.overflow = 'hidden';

              function applyT(k) {
                const th = themes[k];
                ov.style.background = th.bg; ov.style.color = th.fg;
                bar.style.background = th.bar; bar.style.borderBottomColor = th.line;
              }
              bar.querySelector('#__ar_dm').onclick = () => applyT('dark');
              bar.querySelector('#__ar_sp').onclick = () => applyT('sepia');
              bar.querySelector('#__ar_lt').onclick = () => applyT('light');
              bar.querySelector('#__ar_fm').onclick = () => { fontSize = Math.max(14, fontSize - 2); art.style.fontSize = fontSize + 'px'; };
              bar.querySelector('#__ar_fp').onclick = () => { fontSize = Math.min(30, fontSize + 2); art.style.fontSize = fontSize + 'px'; };
              bar.querySelector('#__ar_cl').onclick = () => { ov.remove(); document.documentElement.style.overflow = ''; };
            })();
            """;
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    public async Task<bool> TogglePictureInPictureAsync(bool enterOnly = false)
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return false;

        var js = $$"""
            (async function(){
              function collectVideos(root, out) {
                if (!root) return;
                try {
                  root.querySelectorAll('video').forEach(v => out.push(v));
                  root.querySelectorAll('*').forEach(el => {
                    if (el.shadowRoot) collectVideos(el.shadowRoot, out);
                    if (el.tagName === 'IFRAME') {
                      try { if (el.contentDocument) collectVideos(el.contentDocument, out); } catch(_) {}
                    }
                  });
                } catch(_) {}
              }
              if (document.pictureInPictureElement) {
                if ({{(enterOnly ? "true" : "false")}}) return 'already_pip';
                await document.exitPictureInPicture();
                return 'exited';
              }
              const vids = [];
              collectVideos(document, vids);
              if (!document.pictureInPictureEnabled) return 'pip_unsupported';
              const visible = v => { const r=v.getBoundingClientRect(); return r.width>80 && r.height>45 && r.bottom>0 && r.right>0 && r.top<innerHeight && r.left<innerWidth; };
              const score = v => (Number(!v.paused && !v.ended && v.readyState >= 2) * 1e12) + (Number(visible(v)) * 1e9) + (v.videoWidth * v.videoHeight);
              const ready = vids.filter(v => v.readyState >= 1 && v.videoWidth > 0).sort((a,b) => score(b)-score(a));
              const target = ready.find(v => !v.paused && !v.ended) || ({{(enterOnly ? "null" : "ready[0]")}});
              if (!target) return 'no_video';
              target.removeAttribute('disablePictureInPicture');
              target.disablePictureInPicture = false;
              if (typeof target.requestPictureInPicture !== 'function') return 'pip_unsupported';
              await target.requestPictureInPicture();
              return 'entered';
            })();
            """;

        try
        {
            var payload = JsonSerializer.Serialize(new { expression = js, userGesture = true, awaitPromise = true, returnByValue = true });
            var raw = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", payload);
            App.ActivityLog.Log("MEDIA", "INFO", $"PiP sonucu: {raw}");
            return raw.Contains("entered") || raw.Contains("already_pip");
        }
        catch (Exception ex)
        {
            App.ActivityLog.Log("MEDIA", "WARN", $"PiP hatası: {ex.Message}");
            return false;
        }
    }

    public async Task ExitPictureInPictureAsync()
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return;
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                expression = "document.pictureInPictureElement ? document.exitPictureInPicture() : null",
                userGesture = true,
                awaitPromise = true
            });
            await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", payload);
        }
        catch { }
    }

    /// <summary>
    /// Cinema Video Filters: live brightness, contrast, saturation, and 21:9 UltraWide black-bar crop.
    /// </summary>
    public void ApplyCinemaVideoFilter(double brightness, double contrast, double saturate, bool ultrawideCrop)
    {
        var core = SafeCore;
        if (core == null || IsSleeping) return;
        string b = brightness.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        string c = contrast.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        string s = saturate.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        bool isDefault = Math.Abs(brightness - 1.0) < 0.02 && Math.Abs(contrast - 1.0) < 0.02 && Math.Abs(saturate - 1.0) < 0.02 && !ultrawideCrop;
        string css = isDefault
            ? ""
            : $"video {{ filter: brightness({b}) contrast({c}) saturate({s}) !important; {(ultrawideCrop ? "transform: scale(1.34) !important;" : "")} }}";
        var js = $"(function(){{let el=document.getElementById('__aether_cinema_css');if(!el){{el=document.createElement('style');el.id='__aether_cinema_css';(document.head||document.documentElement).appendChild(el);}}el.textContent={JsonSerializer.Serialize(css)};}})();";
        _ = core.ExecuteScriptAsync(js);
    }

    /// <summary>
    /// Burn This Site: wipes ONLY the current origin's cookies, localStorage, sessionStorage, and caches!
    /// </summary>
    public async Task<int> BurnCurrentSiteDataAsync()
    {
        var core = SafeCore;
        if (core == null || !Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http"))
            return 0;
        int deletedCookies = 0;
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(u.GetLeftPart(UriPartial.Authority));
            foreach (var ck in cookies)
            {
                core.CookieManager.DeleteCookie(ck);
                deletedCookies++;
            }
            await core.ExecuteScriptAsync("""
                (async function(){
                  try { localStorage.clear(); } catch(_) {}
                  try { sessionStorage.clear(); } catch(_) {}
                  try {
                    if (window.caches) {
                      const ks = await caches.keys();
                      for (const k of ks) await caches.delete(k);
                    }
                  } catch(_) {}
                })();
                """);
            App.ActivityLog.Log("PRIVACY", "SUCCESS", $"◆ Site yakıldı ({u.Host}): {deletedCookies} çerez + depolama temizlendi.");
            Reload();
        }
        catch { }
        return deletedCookies;
    }

    public async Task<string> GetSelectedTextAsync()
    {
        var core = SafeCore;
        if (core == null) return "";
        try
        {
            var raw = await core.ExecuteScriptAsync("(window.getSelection ? window.getSelection().toString() : '').trim()");
            return JsonSerializer.Deserialize<string>(raw) ?? "";
        }
        catch { return ""; }
    }

    public async Task<List<string>> ScanManhwaImagesAsync(int minWidth = 280, int minHeight = 280, bool autoScroll = true, int scrollDelayMs = 135)
    {
        if (IsSleeping || _engineInvalidated) return [];
        int stepWait = Math.Clamp(scrollDelayMs, 35, 400);
        var jsHeader = $"const minW = {minWidth}, minH = {minHeight}, doScroll = {(autoScroll ? "true" : "false")}, stepWait = {stepWait};\n";
        const string jsBody = """
                const badRe = /(logo|avatar|gravatar|favicon|emoji|smiley|badge|banner|advert|\/ads\/|sponsor|discord|patreon|ko-fi|paypal|loading\.gif|loader\.gif|spinner|blank\.gif|pixel\.gif|placeholder|doubleclick|googlesyndication|cover[-_]?small)/i;
                const skipAncRe = 'header, footer, nav, aside, .comments, #comments, .comment-list, .related, .sidebar, .recommended, .widget, [class*="related"], [class*="popular"], [class*="recommend"], [class*="sidebar"]';

                const domMap = new Map();     // url -> { url, top, ord, area, groupKey, dirKey }
                const scriptUrls = [];        // ordered URLs from embedded JSON (Astro, Next.js, ts_reader, etc.)
                const scriptSet = new Set();
                let seq = 0;

                function absUrl(raw) {
                    if (!raw) return '';
                    raw = String(raw).trim();
                    if (!raw || raw.startsWith('data:image/svg') || raw.startsWith('data:image/gif;base64,R0lGOD')) return '';
                    if (raw.startsWith('data:image/')) return raw;
                    try { return new URL(raw, location.href).href; } catch { return ''; }
                }

                function getDirKey(u) {
                    if (!u || u.startsWith('data:')) return 'data';
                    try {
                        const parsed = new URL(u, location.href);
                        // Normalize numeric shard subdomains (e.g. n03.mbznp.org / cdn2.site.com -> *.mbznp.org / cdn*.site.com)
                        const hostNorm = parsed.hostname.toLowerCase().replace(/^[a-z]{0,4}\d+\./, '*.');
                        const segs = parsed.pathname.split('/').filter(Boolean);
                        if (segs.length > 0) segs.pop(); // remove filename
                        // Normalize pure-digit DB media ID folders (e.g. /storage/media/273819/conversions -> /storage/media/#/conversions)
                        const normPath = segs.map(s => /^\d+$/.test(s) ? '#' : s.toLowerCase()).join('/');
                        return `${hostNorm}/${normPath}`;
                    } catch {
                        const clean = u.split('?')[0].split('#')[0];
                        const sl = clean.lastIndexOf('/');
                        return sl > 8 ? clean.slice(0, sl).toLowerCase().replace(/\/\d+(?=\/|$)/g, '/#') : clean.toLowerCase();
                    }
                }

                function getGroupKey(el) {
                    let p = el.parentElement;
                    if (p && p.children.length <= 2 && p.parentElement) p = p.parentElement;
                    if (p && p.children.length <= 2 && p.parentElement) p = p.parentElement;
                    if (!p) return 'root';
                    if (!p.__aetherGid) p.__aetherGid = 'g' + (++seq);
                    return p.__aetherGid;
                }

                function recordDom(url, top, area, groupKey) {
                    if (!url || badRe.test(url)) return;
                    if (!url.startsWith('http') && !url.startsWith('data:image/')) return;
                    const prev = domMap.get(url);
                    if (!prev) {
                        domMap.set(url, { url, top: top || 0, ord: seq++, area: area || (minW * minH), groupKey: groupKey || 'root', dirKey: getDirKey(url) });
                    } else if ((area || 0) > prev.area) {
                        prev.area = area;
                    }
                }

                function recordScript(url) {
                    const u = absUrl(url);
                    if (!u || badRe.test(u) || !u.startsWith('http')) return;
                    if (!scriptSet.has(u)) { scriptSet.add(u); scriptUrls.push(u); }
                }

                function bestImgSrc(img) {
                    const attrs = ['data-src', 'data-lazy-src', 'data-original', 'data-url', 'data-cfsrc', 'data-full-url', 'data-img', 'data-echo', 'data-srcset'];
                    for (const a of attrs) {
                        const raw = img.getAttribute(a);
                        if (!raw) continue;
                        const val = a === 'data-srcset'
                            ? raw.split(',').map(p => p.trim().split(/\s+/)[0]).filter(Boolean).pop()
                            : raw;
                        const v = absUrl(val);
                        if (v && !badRe.test(v)) return v;
                    }
                    const pic = img.closest && img.closest('picture');
                    if (pic) {
                        const sources = pic.querySelectorAll('source[srcset], source[data-srcset]');
                        for (const s of sources) {
                            const ss = s.getAttribute('data-srcset') || s.getAttribute('srcset') || '';
                            const parts = ss.split(',').map(p => p.trim().split(/\s+/)[0]).filter(Boolean);
                            if (parts.length) {
                                const v = absUrl(parts[parts.length - 1]);
                                if (v && !badRe.test(v)) return v;
                            }
                        }
                    }
                    const ss = img.getAttribute('srcset') || '';
                    if (ss) {
                        const parts = ss.split(',').map(p => p.trim().split(/\s+/)[0]).filter(Boolean);
                        if (parts.length) {
                            const v = absUrl(parts[parts.length - 1]);
                            if (v && !badRe.test(v)) return v;
                        }
                    }
                    return absUrl(img.currentSrc || img.getAttribute('src') || img.src || '');
                }

                function sliceBalancedArrays(text, keyRe) {
                    const out = [];
                    let m;
                    while ((m = keyRe.exec(text)) !== null) {
                        const openIdx = m.index + m[0].length - 1;
                        if (text[openIdx] !== '[') continue;
                        let depth = 0, inStr = false, esc = false;
                        const limit = Math.min(text.length, openIdx + 450000);
                        for (let i = openIdx; i < limit; i++) {
                            const c = text[i];
                            if (inStr) {
                                if (esc) esc = false;
                                else if (c === '\\') esc = true;
                                else if (c === '"') inStr = false;
                            } else {
                                if (c === '"') inStr = true;
                                else if (c === '[') depth++;
                                else if (c === ']') {
                                    depth--;
                                    if (depth === 0) {
                                        out.push(text.slice(openIdx + 1, i));
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    return out;
                }

                function scanRoot(doc) {
                    if (!doc) return;
                    const imgs = [];
                    function collectImgs(node) {
                        if (!node || !node.querySelectorAll) return;
                        node.querySelectorAll('img').forEach(x => imgs.push(x));
                        node.querySelectorAll('*').forEach(el => { if (el.shadowRoot) collectImgs(el.shadowRoot); });
                    }
                    collectImgs(doc);

                    imgs.forEach((i, idx) => {
                        if (i.closest && i.closest(skipAncRe)) return;
                        try { if (i.loading === 'lazy') i.loading = 'eager'; } catch {}
                        const src = bestImgSrc(i);
                        if (!src || badRe.test(src)) return;

                        const attrW = parseInt(i.getAttribute('width') || '0', 10) || 0;
                        const attrH = parseInt(i.getAttribute('height') || '0', 10) || 0;
                        if ((attrW > 0 && attrW < Math.min(minW, 140)) || (attrH > 0 && attrH < Math.min(minH, 140))) return;

                        const rect = i.getBoundingClientRect();
                        const nw = i.naturalWidth || 0;
                        const nh = i.naturalHeight || 0;

                        // If image already finished decoding, strictly check its true pixel dimensions
                        if (i.complete && nw > 0 && nh > 0) {
                            if (nw < minW || nh < minH) return;
                            recordDom(src, (rect.top || 0) + window.scrollY, nw * nh, getGroupKey(i));
                            return;
                        }

                        // Unloaded / lazy-loaded <img> below the fold: accept if not tiny CSS box
                        const cw = Math.max(rect.width || 0, i.width || 0);
                        if (cw === 0 || cw >= Math.min(minW, 180)) {
                            const estTop = (rect.top || 0) + window.scrollY + (idx * 0.01);
                            recordDom(src, estTop, minW * minH, getGroupKey(i));
                        }
                    });

                    // CSS background-image chapter pages
                    doc.querySelectorAll('div, figure, section').forEach(el => {
                        if (el.closest && el.closest(skipAncRe)) return;
                        const rect = el.getBoundingClientRect();
                        if (rect.width < minW || rect.height < minH) return;
                        const bg = getComputedStyle(el).backgroundImage || '';
                        const m = bg.match(/url\(["']?([^"')]+)["']?\)/i);
                        if (m && m[1]) recordDom(absUrl(m[1]), (rect.top || 0) + window.scrollY, rect.width * rect.height, getGroupKey(el));
                    });

                    // <canvas> chapter pages
                    doc.querySelectorAll('canvas').forEach(cv => {
                        if (cv.closest && cv.closest(skipAncRe)) return;
                        const w = Math.max(cv.width || 0, cv.clientWidth || 0);
                        const h = Math.max(cv.height || 0, cv.clientHeight || 0);
                        if (w >= minW && h >= minH) {
                            try {
                                const dataUrl = cv.toDataURL('image/png');
                                if (dataUrl && dataUrl.length > 2000) {
                                    const rect = cv.getBoundingClientRect();
                                    recordDom(dataUrl, (rect.top || 0) + window.scrollY, w * h, getGroupKey(cv));
                                }
                            } catch {}
                        }
                    });
                }

                // 0) Embedded JSON/JS/Astro/Next.js/Inertia page arrays (balanced bracket extraction + CDN clusterer)
                try {
                    const astroProps = Array.from(document.querySelectorAll('astro-island[props], [data-page], [data-props]'))
                        .map(el => el.getAttribute('props') || el.getAttribute('data-page') || el.getAttribute('data-props') || '').join('\n');
                    let nextRsc = '';
                    if (Array.isArray(window.__next_f)) {
                        nextRsc = window.__next_f.map(x => Array.isArray(x) ? String(x[1] || '') : '').join('');
                    }
                    const rawScripts = astroProps + '\n' + nextRsc + '\n' + Array.from(document.querySelectorAll('script:not([src])')).map(s => s.textContent || '').join('\n');
                    const scripts = rawScripts.replace(/&quot;/gi, '"').replace(/&#x2F;/gi, '/').replace(/&amp;/gi, '&')
                        .replace(/\\+u002F/gi, '/').replace(/\\+u0026/gi, '&').replace(/\\+\//g, '/').replace(/\\+"/g, '"');

                    const keyPats = [
                        /"pages"\s*:\s*\[/gi,
                        /"images"\s*:\s*\[/gi,
                        /"chapter_images"\s*:\s*\[/gi,
                        /"page_list"\s*:\s*\[/gi,
                        /chapter_preloaded_images\s*=\s*\[/gi
                    ];
                    let bestScriptBatch = [];
                    for (const pat of keyPats) {
                        const bodies = sliceBalancedArrays(scripts, pat);
                        for (const body of bodies) {
                            const batch = [];
                            const batchSeen = new Set();
                            const reUrl = /["']((?:https?:\/\/|\/\/|\/[^/"'\s<>])[^"'\r\n<>]{3,450}?\.(?:jpe?g|png|webp|avif|gif)(?:\?[^"'\r\n<>]*)?)["']/gi;
                            let um;
                            while ((um = reUrl.exec(body)) !== null) {
                                const u = absUrl(um[1]);
                                if (u && !badRe.test(u) && !/thumb/i.test(u) && !batchSeen.has(u)) {
                                    batchSeen.add(u);
                                    batch.push(u);
                                }
                            }
                            if (batch.length > bestScriptBatch.length) bestScriptBatch = batch;
                        }
                    }
                    if (bestScriptBatch.length >= 3) bestScriptBatch.forEach(recordScript);

                    // Universal CDN pattern-folder clusterer inside embedded state (handles Laravel media/<id>/conversions too!)
                    if (scripts.length > 200) {
                        const allEmbedded = [];
                        const seenEmb = new Set();
                        const reAny = /((?:https?:\/\/)[^"'\s<>\\,\)\]]+?\.(?:jpe?g|png|webp|avif)(?:\?[^"'\s<>\\,\)\]]*)?)/gi;
                        let am;
                        while ((am = reAny.exec(scripts)) !== null) {
                            const u = absUrl(am[1]);
                            if (u && !badRe.test(u) && !/thumb/i.test(u) && !seenEmb.has(u)) {
                                seenEmb.add(u);
                                allEmbedded.push(u);
                            }
                        }
                        const byDir = new Map();
                        for (const u of allEmbedded) {
                            const dk = getDirKey(u);
                            if (!byDir.has(dk)) byDir.set(dk, []);
                            byDir.get(dk).push(u);
                        }
                        let bestArr = [];
                        for (const [, arr] of byDir) {
                            if (arr.length > bestArr.length) bestArr = arr;
                        }
                        if (bestArr.length >= 5 && bestArr.length > scriptUrls.length) {
                            scriptUrls.length = 0;
                            scriptSet.clear();
                            bestArr.forEach(recordScript);
                        }
                    }
                } catch {}

                scanRoot(document);
                document.querySelectorAll('iframe').forEach(fr => {
                    try { if (fr.contentDocument) scanRoot(fr.contentDocument); } catch {}
                });

                // Dynamic-Height Full-Chapter Auto-Scroll: re-evaluates scrollHeight on EVERY step up to 900,000px
                // so lazy/virtualized webtoon chapters that expand as images load are scanned 100% from top to bottom!
                if (doScroll) {
                    const docScroller = document.scrollingElement || document.documentElement;
                    let innerScroller = null;
                    let innerBestH = 0;
                    document.querySelectorAll('div, main, section').forEach(el => {
                        const st = getComputedStyle(el);
                        if ((st.overflowY === 'auto' || st.overflowY === 'scroll') && el.scrollHeight > el.clientHeight + 300 && el.scrollHeight > innerBestH) {
                            innerScroller = el;
                            innerBestH = el.scrollHeight;
                        }
                    });

                    async function scrollContainerFull(sc) {
                        if (!sc) return;
                        const viewH = Math.max(400, sc.clientHeight || window.innerHeight || 900);
                        if (sc.scrollHeight <= viewH * 1.15) return;
                        const origY = sc.scrollTop;
                        const step = Math.max(600, Math.floor(viewH * 0.82));
                        let y = 0;
                        let guard = 0;
                        while (guard++ < 260 && y <= 900000) {
                            sc.scrollTop = y;
                            if (sc === docScroller) { try { window.scrollTo(0, y); } catch {} }
                            await new Promise(r => setTimeout(r, stepWait));
                            scanRoot(document);
                            const curMax = sc.scrollHeight;
                            if (y + viewH >= curMax) {
                                // Settle check at bottom in case progressive loader appends more strips
                                await new Promise(r => setTimeout(r, Math.min(260, stepWait * 2)));
                                scanRoot(document);
                                if (sc.scrollHeight <= curMax + 40) break;
                            }
                            y += step;
                        }
                        sc.scrollTop = origY;
                        if (sc === docScroller) { try { window.scrollTo(0, origY); } catch {} }
                    }

                    if (innerScroller) await scrollContainerFull(innerScroller);
                    await scrollContainerFull(docScroller);
                }

                const allDom = Array.from(domMap.values());
                // Prefer dominant normalized CDN folder or DOM container cluster so stray covers/ads never sneak in
                const dirClusters = new Map();
                for (const it of allDom) {
                    if (!dirClusters.has(it.dirKey)) dirClusters.set(it.dirKey, []);
                    dirClusters.get(it.dirKey).push(it);
                }
                let bestDirArr = null;
                for (const [dk, arr] of dirClusters) {
                    if (dk !== 'data' && arr.length >= 4 && (!bestDirArr || arr.length > bestDirArr.length)) {
                        bestDirArr = arr;
                    }
                }

                let chosen;
                if (bestDirArr && bestDirArr.length >= Math.max(4, Math.floor(allDom.length * 0.4))) {
                    chosen = bestDirArr;
                } else {
                    const clusters = new Map();
                    for (const it of allDom) {
                        if (!clusters.has(it.groupKey)) clusters.set(it.groupKey, []);
                        clusters.get(it.groupKey).push(it);
                    }
                    let bestCluster = null;
                    let bestScore = 0;
                    for (const [, arr] of clusters) {
                        const score = arr.length * arr.reduce((s, x) => s + Math.min(x.area, 2500000), 0);
                        if (arr.length >= 3 && score > bestScore) {
                            bestScore = score;
                            bestCluster = arr;
                        }
                    }
                    chosen = (bestCluster && bestCluster.length >= Math.max(3, Math.floor(allDom.length * 0.4)))
                        ? bestCluster
                        : allDom;
                }

                chosen.sort((a, b) => (Math.abs(a.top - b.top) > 12 ? a.top - b.top : a.ord - b.ord));
                const domUrls = chosen.map(x => x.url);

                // Always return whichever valid chapter page set is MORE complete (embedded JSON vs full DOM scan)!
                if (scriptUrls.length >= 3 && scriptUrls.length > domUrls.length) {
                    return scriptUrls;
                }
                return domUrls;
            """;
        try
        {
            var raw = await ExecuteAsyncJsAsync(jsHeader + jsBody, TimeSpan.FromSeconds(45));
            var list = string.IsNullOrWhiteSpace(raw) ? [] : (JsonSerializer.Deserialize<List<string>>(raw) ?? []);

            // Merge WebView2 network-captured large images if DOM scan missed images (e.g., cross-origin iframe readers)
            if (list.Count < 3)
            {
                List<string> netSnap;
                lock (_capturedPageImages) netSnap = [.. _capturedPageImages];
                var seen = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
                foreach (var nu in netSnap)
                    if (seen.Add(nu)) list.Add(nu);
            }
            return list;
        }
        catch { return []; }
    }

    /// <summary>
    /// Navigates this BrowserTab to <paramref name="url"/> and awaits NavigationCompleted + JS hydration
    /// (used by the invisible headless chapter renderer fallback for client-side SPA / Cloudflare readers).
    /// </summary>
    public async Task<bool> NavigateAndWaitForChapterAsync(string url, TimeSpan timeout, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        string targetHost = Uri.TryCreate(url, UriKind.Absolute, out var tu) ? tu.Host : "";

        void OnLoad(BrowserTab tab, bool isLoading)
        {
            if (!isLoading && !string.IsNullOrWhiteSpace(tab.CurrentUrl) &&
                !tab.CurrentUrl.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                tcs.TrySetResult(true);
            }
        }
        LoadingChanged += OnLoad;
        try
        {
            await Dispatcher.InvokeAsync(async () =>
            {
                // Wait up to 8s if WebView2 core is still initializing (ensures initial about:blank finishes BEFORE we navigate!)
                for (int w = 0; w < 80 && SafeCore == null; w++)
                    await Task.Delay(100, ct);
                if (SafeCore != null)
                {
                    try { SafeCore.IsMuted = true; } catch { }
                    if (!string.Equals(CurrentUrl, url, StringComparison.OrdinalIgnoreCase))
                        Navigate(url);
                }
            }).Task.Unwrap();

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout);
            using var reg = linked.Token.Register(() => tcs.TrySetResult(false));

            // Poll actual location.href + document.readyState inside WebView2 so we NEVER mistake initial about:blank for the chapter!
            var domReadyTask = Task.Run(async () =>
            {
                await Task.Delay(400, linked.Token);
                for (int p = 0; p < 30 && !linked.Token.IsCancellationRequested; p++)
                {
                    var stateJson = await ExecuteAsyncJsAsync("return { href: location.href, rs: document.readyState, imgs: document.images.length, astro: document.querySelectorAll('astro-island').length };", TimeSpan.FromSeconds(2), linked.Token);
                    if (!string.IsNullOrWhiteSpace(stateJson) &&
                        !stateJson.Contains("about:blank", StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(targetHost) || stateJson.Contains(targetHost, StringComparison.OrdinalIgnoreCase)) &&
                        (stateJson.Contains("interactive") || stateJson.Contains("complete")))
                    {
                        return true;
                    }
                    await Task.Delay(250, linked.Token);
                }
                return false;
            }, linked.Token);

            await Task.WhenAny(tcs.Task, domReadyTask);
            return !ct.IsCancellationRequested;
        }
        catch { return false; }
        finally { LoadingChanged -= OnLoad; }
    }

    public record PageEbookLink(string Title, string Url, string Ext);

    /// <summary>
    /// Scans the active page for direct E-Book / PDF / EPUB / CBZ / CBR / MOBI / AZW3 / FB2 / DJVU download links.
    /// </summary>
    public async Task<List<PageEbookLink>> ScanPageEbooksAsync()
    {
        var core = SafeCore;
        if (core == null) return [];
        const string js = """
            (function(){
                const seen = new Set();
                const out = [];
                const extRe = /\.(pdf|epub|cbz|cbr|mobi|azw3|fb2|djvu)(?:[?#]|$)/i;
                const dlHintRe = /(download|indir|get\.php|slow_download|fast_download|library\.lol|libgen|gutenberg\.org\/ebooks\/|archive\.org\/download\/)/i;
                document.querySelectorAll('a[href]').forEach(a => {
                    const href = (a.href || '').trim();
                    if (!href.startsWith('http') || seen.has(href)) return;
                    const m = href.match(extRe);
                    const txt = (a.innerText || a.textContent || a.title || '').replace(/\s+/g, ' ').trim();
                    if (m || (dlHintRe.test(href) && /(pdf|epub|mobi|cbz|cbr|azw3|kitap|book|indir|download)/i.test(txt + ' ' + href))) {
                        seen.add(href);
                        const ext = m ? m[1].toUpperCase() : 'EBOOK';
                        const label = txt.length >= 2 ? txt.slice(0, 100) : decodeURIComponent(href.split('/').pop() || 'E-Kitap').split('?')[0];
                        out.push({ title: label, url: href, ext });
                    }
                });
                return out;
            })();
            """;
        try
        {
            var raw = await core.ExecuteScriptAsync(js);
            using var doc = JsonDocument.Parse(raw);
            var list = new List<PageEbookLink>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var t = el.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "") : "";
                    var u = el.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                    var ex = el.TryGetProperty("ext", out var ep) ? (ep.GetString() ?? "EBOOK") : "EBOOK";
                    if (!string.IsNullOrWhiteSpace(u)) list.Add(new(t, u, ex));
                }
            }
            return list;
        }
        catch { return []; }
    }

    /// <summary>
    /// Fetches raw binary bytes of an image/file URL inside the live WebView2 page context
    /// (inherits Cloudflare cf_clearance, session cookies, and exact Referer/Origin).
    /// </summary>
    public async Task<byte[]?> FetchBytesInPageAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = url.IndexOf(',');
            if (comma > 0)
            {
                try { return Convert.FromBase64String(url[(comma + 1)..]); }
                catch { return null; }
            }
            return null;
        }
        try
        {
            var jsHeader = $"const targetUrl = {JsonSerializer.Serialize(url)};\n";
            const string jsBody = """
                const sameOrigin = (() => { try { return new URL(targetUrl, location.href).origin === location.origin; } catch { return false; } })();
                async function tryFetch(creds) {
                    try {
                        const r = await fetch(targetUrl, { credentials: creds, mode: 'cors' });
                        if (!r.ok) return '';
                        const buf = await r.arrayBuffer();
                        if (!buf || buf.byteLength < 64) return '';
                        const bytes = new Uint8Array(buf);
                        let bin = '';
                        const chunk = 0x8000;
                        for (let i = 0; i < bytes.length; i += chunk) {
                            bin += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
                        }
                        return btoa(bin);
                    } catch { return ''; }
                }
                // Cross-origin CDNs returning Access-Control-Allow-Origin: * reject credentials:'include'; try 'omit' first on cross-origin!
                let b64 = await tryFetch(sameOrigin ? 'include' : 'omit');
                if (!b64) b64 = await tryFetch(sameOrigin ? 'omit' : 'include');
                if (b64) return b64;

                for (const im of Array.from(document.images || [])) {
                    if ((im.currentSrc === targetUrl || im.src === targetUrl) && im.complete && im.naturalWidth > 0) {
                        try {
                            const cv = document.createElement('canvas');
                            cv.width = im.naturalWidth;
                            cv.height = im.naturalHeight;
                            cv.getContext('2d').drawImage(im, 0, 0);
                            const du = cv.toDataURL('image/jpeg', 0.94);
                            const idx = du.indexOf(',');
                            if (idx > 0) return du.slice(idx + 1);
                        } catch {}
                    }
                }
                return '';
                """;
            var raw = await ExecuteAsyncJsAsync(jsHeader + jsBody, TimeSpan.FromSeconds(22), ct);
            var b64 = string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<string>(raw);
            if (!string.IsNullOrWhiteSpace(b64))
                return Convert.FromBase64String(b64);
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Fetches HTML of a same-origin chapter URL inside the live WebView2 session (bypasses Cloudflare 403).
    /// </summary>
    public async Task<string?> FetchTextInPageAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var js = $$"""
                try {
                    const r = await fetch({{JsonSerializer.Serialize(url)}}, { credentials: 'include' });
                    if (!r.ok) return '';
                    return await r.text();
                } catch { return ''; }
                """;
            var raw = await ExecuteAsyncJsAsync(js, TimeSpan.FromSeconds(20), ct);
            var html = string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<string>(raw);
            return string.IsNullOrWhiteSpace(html) ? null : html;
        }
        catch { return null; }
    }

    public async Task<string?> ExtractSpotifyTrackAsync()
    {
        var core = SafeCore;
        if (core == null) return null;
        const string js = """
            (function(){
                const isTrackPage = /\/track\//i.test(location.pathname || '');
                function readTrackPage() {
                    const h1 = (document.querySelector('main [data-testid="entityTitle"] h1, main h1, [data-testid="entityTitle"]')?.textContent || '').trim();
                    const artists = Array.from(document.querySelectorAll('main [data-testid="creator-link"], main section a[href*="/artist/"], main a[href*="/artist/"]'))
                        .map(x => (x.textContent || '').trim()).filter(Boolean);
                    const uniqueArtists = [...new Set(artists)].slice(0, 3).join(', ');
                    if (h1 && !/^spotify$/i.test(h1) && !/kitaplığın|your library/i.test(h1)) {
                        return uniqueArtists ? `${uniqueArtists} - ${h1}` : h1;
                    }
                    const ogT = document.querySelector('meta[property="og:title"]')?.getAttribute('content')?.trim() || '';
                    const ogD = document.querySelector('meta[property="og:description"]')?.getAttribute('content')?.trim() || '';
                    if (ogT) {
                        const m = ogD.match(/^(.+?)\s*[·•]\s*(?:Song|Şarkı|Track|Single)/i);
                        if (m && m[1]) return `${m[1].trim()} - ${ogT}`;
                        return ogT;
                    }
                    return '';
                }
                function readNowPlaying() {
                    const np = document.querySelector('[data-testid="now-playing-widget"], [data-testid="now-playing-bar"]');
                    if (!np) return '';
                    const t = (np.querySelector('[data-testid="context-item-link"], a[href*="/track/"], a[href*="/album/"]')?.textContent || '').trim();
                    const a = [...new Set(Array.from(np.querySelectorAll('[data-testid="context-item-info-subtitles"] a, a[href*="/artist/"]'))
                        .map(x => (x.textContent || '').trim()).filter(Boolean))].slice(0, 3).join(', ');
                    if (t) return a ? `${a} - ${t}` : t;
                    return '';
                }
                const first = isTrackPage ? readTrackPage() : readNowPlaying();
                if (first) return first;
                const second = isTrackPage ? readNowPlaying() : readTrackPage();
                if (second) return second;
                const docTitle = (document.title || '')
                    .replace(/\s*[-•|]\s*(song and lyrics by|şarkısı ve şarkı sözleri|Spotify).*$/i, '')
                    .replace(/\s*[-•|]\s*Spotify.*$/i, '')
                    .trim();
                return (docTitle && !/^spotify$/i.test(docTitle)) ? docTitle : null;
            })();
            """;
        try
        {
            var raw = await core.ExecuteScriptAsync(js);
            var val = JsonSerializer.Deserialize<string>(raw);
            return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
        }
        catch { return null; }
    }

    public record SpotifyPlaylistScanResult(string PlaylistTitle, List<string> Tracks);

    public async Task<SpotifyPlaylistScanResult> ScanSpotifyPlaylistAsync(Action<int>? onProgress = null)
    {
        var core = SafeCore;
        if (core == null) return new("Spotify_Playlist", []);
        _spotifyScanTcs?.TrySetCanceled();
        var tcs = new TaskCompletionSource<SpotifyPlaylistScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _spotifyScanTcs = tcs;
        _spotifyScanProgress = onProgress;

        const string js = """
            (async function(){
                const post = obj => { try { window.chrome.webview.postMessage(JSON.stringify(obj)); } catch(e) {} };
                try {
                    const title = document.querySelector('main h1, [data-testid="entityTitle"] h1, h1')?.textContent?.trim()
                        || (document.title || 'Playlist').replace(/\s*[-•|]\s*Spotify.*$/i, '').trim();

                    // Strictly scope to the CURRENT playlist's own tracklist grid (ignore sidebar, queue & recommended tracks!)
                    const tracklistRoot =
                        document.querySelector('[data-testid="playlist-tracklist"]')
                        || document.querySelector('[data-testid="track-list"]')
                        || document.querySelector('main section [role="grid"]')
                        || document.querySelector('main [role="grid"]');

                    if (!tracklistRoot) {
                        post({ type: 'spotify_scan_done', playlistTitle: title || 'Playlist', tracks: [] });
                        return;
                    }

                    const expectedTotal = Math.max(0, (parseInt(tracklistRoot.getAttribute('aria-rowcount') || '0', 10) || 0) - 1);
                    const seen = new Map();

                    function isInsideRecommendations(el) {
                        return !!el.closest('[data-testid="recommended-track"], [data-testid="playlist-recommended-tracks"], aside, [data-testid="now-playing-bar"]');
                    }

                    function collect() {
                        const rows = tracklistRoot.querySelectorAll('[data-testid="tracklist-row"]');
                        rows.forEach(row => {
                            if (isInsideRecommendations(row)) return;
                            const link = row.querySelector('[data-testid="internal-track-link"], a[href*="/track/"]');
                            if (!link) return;
                            const name = (link.querySelector('div') || link).textContent?.trim() || '';
                            const artists = Array.from(row.querySelectorAll('a[href*="/artist/"]')).map(a => a.textContent.trim()).filter(Boolean);
                            const artist = [...new Set(artists)].join(', ');
                            const rowIdx = row.closest('[aria-rowindex]')?.getAttribute('aria-rowindex') || '';
                            const key = rowIdx ? `${rowIdx}:${artist}-${name}` : `${artist}-${name}`;
                            if (name && !seen.has(key)) seen.set(key, artist ? `${artist} - ${name}` : name);
                        });
                    }
                    collect();
                    post({ type: 'spotify_scan_progress', count: seen.size });

                    // Find actual scrollable container by walking up from tracklistRoot
                    let scroller = null;
                    let cur = tracklistRoot;
                    while (cur && cur !== document.body) {
                        const st = getComputedStyle(cur);
                        if ((st.overflowY === 'auto' || st.overflowY === 'scroll' || st.overflowY === 'overlay') && cur.scrollHeight > cur.clientHeight + 40) {
                            scroller = cur; break;
                        }
                        cur = cur.parentElement;
                    }
                    scroller = scroller || document.querySelector('[data-overlayscrollbars-viewport]') || document.querySelector('main');

                    if (scroller) {
                        let prev = seen.size, stale = 0;
                        const origTop = scroller.scrollTop;
                        scroller.scrollTop = 0;
                        await new Promise(r => setTimeout(r, 220));
                        collect();
                        for (let i = 0; i < 65 && stale < 3; i++) {
                            if (expectedTotal > 0 && seen.size >= expectedTotal) break;
                            // Stop if the bottom of tracklistRoot has scrolled past the viewport
                            const rect = tracklistRoot.getBoundingClientRect();
                            if (rect.bottom < window.innerHeight - 40 && i > 1) break;
                            const before = scroller.scrollTop;
                            scroller.scrollTop += Math.max(420, Math.floor(scroller.clientHeight * 0.72));
                            await new Promise(r => setTimeout(r, 250));
                            collect();
                            post({ type: 'spotify_scan_progress', count: seen.size });
                            if (seen.size === prev && scroller.scrollTop === before) stale++;
                            else { stale = 0; prev = seen.size; }
                        }
                        scroller.scrollTop = origTop;
                    }
                    post({ type: 'spotify_scan_done', playlistTitle: title || 'Playlist', tracks: Array.from(seen.values()) });
                } catch(e) {
                    post({ type: 'spotify_scan_done', playlistTitle: 'Playlist', tracks: [] });
                }
            })();
            """;

        try
        {
            await core.ExecuteScriptAsync(js);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            using var reg = cts.Token.Register(() => tcs.TrySetResult(new("Spotify_Playlist", [])));
            return await tcs.Task;
        }
        catch
        {
            return new("Spotify_Playlist", []);
        }
        finally
        {
            _spotifyScanProgress = null;
            if (ReferenceEquals(_spotifyScanTcs, tcs)) _spotifyScanTcs = null;
        }
    }

    public record ChapterLinkItem(string Title, string Url);

    private static double? ExtractChapterNumber(string title, string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(title ?? "", @"(?:bölüm|bolum|chapter|ch\.?|ep\.?|episode|#)\s*([0-9]+(?:[.,][0-9]+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success)
            m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"(?:bolum|chapter|ch|ep|episode)[-_/\s]?([0-9]+(?:[._-][0-9]+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success)
            m = System.Text.RegularExpressions.Regex.Match(title ?? "", @"\b([0-9]+(?:[.,][0-9]+)?)\b");
        if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.').Replace('_', '.').Replace('-', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var num))
            return num;
        return null;
    }

    public async Task<List<ChapterLinkItem>> ScanSeriesChaptersAsync()
    {
        if (IsSleeping || _engineInvalidated) return [];
        const string js = """
                const seen = new Set();
                const out = [];
                const chUrlRe = /(\/(?:chapter|bolum|bölüm|episode|ep|ch|read|oku)(?:\/|[-_.]?\d)|[-_](?:chapter|bolum|bölüm|episode|ep|ch)[-_.]?\d|\/c\d+(?:\/|$)|\/(?:manga|series|seri|webtoon|comic)\/[^/]+\/[^/]+|viewer\?)/i;
                const chTxtRe = /\b(chapter|bölüm|bolum|episode|ep\.?\s*\d|ch\.?\s*\d|#\s*\d+)\b/i;
                const skipRe = /(#|javascript:|mailto:|\/login|\/register|\/comment|\/genre|\/tag\/|\/author\/|\/artist\/|\/search|\/bookmark|\/history|\/profile|\/discord)/i;
                const skipAncSel = 'header, footer, nav, aside, .sidebar, #sidebar, .related, .recommended, .popular, .trending, .widget, [class*="related"], [class*="popular"], [class*="recommend"], [class*="sidebar"], [class*="trending"], [class*="similar"], [id*="sidebar"], [id*="related"]';
                const genericSegs = new Set(['manga', 'manhwa', 'manhua', 'series', 'seri', 'comic', 'comics', 'webtoon', 'webtoons', 'title', 'titles', 'book', 'read', 'oku', 'tr', 'en', 'list', 'detail', 'chapter', 'chapters', 'bolum', 'episode', 'episodes']);

                const curCleanHref = location.href.split('#')[0].split('?')[0].replace(/\/+$/, '').toLowerCase();

                function stripRandomSuffix(s) {
                    // Strip trailing 6-10 char alphanumeric rotated IDs like -23b95cb6 when preceded by a real slug
                    return s.replace(/^(.{5,}?)-[0-9a-z]{6,10}$/i, '$1');
                }

                function getSeriesKey(u) {
                    try {
                        let p = new URL(u, location.href).pathname.toLowerCase().replace(/\/+$/, '');
                        p = p.replace(/\/(?:chapter|bolum|bölüm|episode|ep|ch|c|read|oku)(?:[-_\/.]?\d[\w.-]*)?$/i, '');
                        p = p.replace(/\/(?:\d+(?:[._-]\d+)?)$/i, (m, off, str) => str.split('/').filter(Boolean).length >= 3 ? '' : m);
                        p = p.replace(/[-_](?:chapter|bolum|bölüm|episode|ep|ch)[-_.]?\d[\w.-]*$/i, '');
                        const parts = p.split('/').filter(Boolean).map(stripRandomSuffix);
                        return '/' + parts.join('/');
                    } catch { return '/'; }
                }

                function getSlugCore(u) {
                    const sk = getSeriesKey(u);
                    const segs = sk.split('/').filter(Boolean);
                    let best = '';
                    for (const seg of segs) {
                        if (seg.length >= 3 && !genericSegs.has(seg) && !/^\d+$/.test(seg)) {
                            if (seg.length >= best.length) best = seg;
                        }
                    }
                    return best;
                }

                const currentSeriesKey = getSeriesKey(location.href);
                const currentSlugCore = getSlugCore(location.href);
                const slugTokens = currentSlugCore.split(/[-_]+/).filter(t => t.length >= 3 && !/^\d+$/.test(t));
                let boxSeq = 0;

                function getListBoxKey(el) {
                    if (!el || !el.parentElement) return 'none';
                    let cur = el.parentElement;
                    for (let d = 0; d < 5 && cur && cur !== document.body; d++) {
                        const tag = cur.tagName;
                        if (tag === 'UL' || tag === 'OL' || tag === 'TBODY' || tag === 'SELECT' || cur.children.length >= 4) {
                            if (!cur.__aetherChBox) cur.__aetherChBox = 'box' + (++boxSeq);
                            return cur.__aetherChBox;
                        }
                        cur = cur.parentElement;
                    }
                    return 'root';
                }

                function matchesCurrentBook(href) {
                    if (!currentSlugCore) return true;
                    const candKey = getSeriesKey(href);
                    if (currentSeriesKey !== '/' && candKey === currentSeriesKey) return true;
                    const candSlug = getSlugCore(href);
                    if (candSlug && (candSlug === currentSlugCore || candSlug.includes(currentSlugCore) || currentSlugCore.includes(candSlug))) {
                        return true;
                    }
                    const low = href.toLowerCase();
                    if (low.includes(currentSlugCore)) return true;
                    if (slugTokens.length >= 2) {
                        const hits = slugTokens.filter(t => low.includes(t)).length;
                        if (hits >= Math.max(2, Math.ceil(slugTokens.length * 0.65))) return true;
                    }
                    return false;
                }

                function cleanChapterLabel(el, fallbackTxt) {
                    if (el && el.querySelectorAll) {
                        // Prefer dedicated heading/title sub-element when card also contains dates or view counts
                        const kids = Array.from(el.querySelectorAll('h1, h2, h3, h4, span, p, div'))
                            .filter(k => k.children.length === 0)
                            .map(k => (k.textContent || '').replace(/\s+/g, ' ').trim())
                            .filter(Boolean);
                        if (kids.length >= 2) {
                            const mainIdx = kids.findIndex(t => chTxtRe.test(t) || /^\d+(?:[.,]\d+)?$/.test(t));
                            if (mainIdx >= 0) {
                                const main = kids[mainIdx];
                                const sub = kids[mainIdx + 1] || '';
                                return (sub && sub.length <= 28 && !/^(manhwa|manga|manhua)$/i.test(sub)) ? `${main}  •  ${sub}` : main;
                            }
                        }
                    }
                    return String(fallbackTxt || '').replace(/\s+/g, ' ').trim();
                }

                function addPair(hrefRaw, txtRaw, el, baseHref) {
                    if (!hrefRaw) return;
                    if (el && el.closest && el.closest(skipAncSel)) return;
                    let href = '';
                    try { href = new URL(String(hrefRaw).trim(), baseHref || location.href).href.split('#')[0]; } catch { return; }
                    if (!href.startsWith('http') || skipRe.test(href) || seen.has(href)) return;
                    try { if (new URL(href).hostname !== location.hostname) return; } catch { return; }
                    const normHref = href.split('?')[0].replace(/\/+$/, '').toLowerCase();
                    if (normHref === curCleanHref) return; // Never add the series overview page itself
                    // Never treat pagination links (?page=2, /page/2/) of the series page itself as chapters!
                    if (/\/page\/\d+\/?$/i.test(normHref) && normHref.replace(/\/page\/\d+\/?$/i, '') === curCleanHref.replace(/\/page\/\d+\/?$/i, '')) return;
                    if (normHref === curCleanHref.replace(/\/page\/\d+\/?$/i, '')) return;

                    const rawFlat = String(txtRaw || '').replace(/\s+/g, ' ').trim();
                    const sameBook = matchesCurrentBook(href);
                    // Reject obvious sidebar series-card badges ("MANHWA Other Title Chapter 15 9.2") from other books
                    if (!sameBook && /^(manhwa|manga|manhua|webtoon|novel)\b/i.test(rawFlat)) return;

                    const txt = cleanChapterLabel(el, rawFlat);
                    if (txt.length >= 1 && txt.length <= 140) {
                        seen.add(href);
                        out.push({ title: txt, url: href, sameBook, seriesKey: getSeriesKey(href), boxKey: getListBoxKey(el) });
                    }
                }

                function collectFromDoc(doc, baseHref) {
                    if (!doc || !doc.querySelectorAll) return;
                    // 1) <select> chapter dropdowns
                    doc.querySelectorAll('select').forEach(sel => {
                        if (sel.closest && sel.closest(skipAncSel)) return;
                        const opts = Array.from(sel.querySelectorAll('option'));
                        const chOpts = opts.filter(o => {
                            const v = (o.value || o.getAttribute('data-redirect') || '').trim();
                            return v && (v.startsWith('http') || v.startsWith('/')) && (chUrlRe.test(v) || chTxtRe.test(o.textContent || ''));
                        });
                        if (chOpts.length >= 2) {
                            chOpts.forEach(o => addPair(o.value || o.getAttribute('data-redirect'), o.textContent, sel, baseHref));
                        }
                    });

                    // 2) Structured chapter containers
                    doc.querySelectorAll('.wp-manga-chapter a[href], #chapterlist a[href], .eplister a[href], #_listUl a[href], .chapter-list a[href], .chapters a[href], [class*="chapter-item"] a[href], [class*="chapter-link"], [class*="chapter"] a[href]').forEach(a => {
                        const rawHref = a.getAttribute('href');
                        if (rawHref) addPair(rawHref, a.innerText || a.textContent || a.getAttribute('title'), a, baseHref);
                    });

                    // 3) data-href / data-url chapter rows (SPA readers)
                    doc.querySelectorAll('[data-href], [data-url]').forEach(el => {
                        const u = el.getAttribute('data-href') || el.getAttribute('data-url') || '';
                        const t = el.innerText || el.textContent || '';
                        if (chUrlRe.test(u) || chTxtRe.test(t)) addPair(u, t, el, baseHref);
                    });

                    // 4) Full <a href> scan (using getAttribute so <svg><a> NEVER throws!)
                    doc.querySelectorAll('a[href]').forEach(a => {
                        const rawHref = a.getAttribute('href');
                        if (!rawHref) return;
                        let resolved = '';
                        try { resolved = new URL(rawHref.trim(), baseHref || location.href).href.split('#')[0]; } catch { return; }
                        const txt = (a.innerText || a.textContent || a.getAttribute('title') || '').replace(/\s+/g, ' ').trim();
                        if ((chUrlRe.test(resolved) || chTxtRe.test(txt)) && txt.length >= 1 && txt.length <= 130) {
                            addPair(resolved, txt, a, baseHref);
                        }
                    });
                }

                // Phase A: Repeatedly click "Show All / Load More / Daha Fazla Göster" buttons while new links appear
                try {
                    const loadMoreRe = /^(tüm bölümleri göster|tümünü göster|daha fazla göster|daha fazla yükle|bölümleri yükle|show all|load more|view all|view all chapters|show more|more chapters)$/i;
                    for (let clickRound = 0; clickRound < 25; clickRound++) {
                        let clicked = false;
                        const beforeLinks = document.querySelectorAll('a[href]').length;
                        const btns = Array.from(document.querySelectorAll('button, a, span, div[role="button"]'));
                        for (const b of btns) {
                            if (b.disabled || b.getAttribute('aria-disabled') === 'true') continue;
                            const t = (b.textContent || '').replace(/\s+/g, ' ').trim();
                            if (loadMoreRe.test(t) && b.offsetParent !== null) {
                                const bh = b.getAttribute('href') || '';
                                if (bh && bh.startsWith('http') && bh.split('#')[0] !== location.href.split('#')[0]) continue;
                                b.click();
                                clicked = true;
                                break;
                            }
                        }
                        if (!clicked) break;
                        await new Promise(r => setTimeout(r, 340));
                        if (document.querySelectorAll('a[href]').length <= beforeLinks && clickRound >= 1) break;
                    }
                } catch {}

                // Initial harvest of current page DOM
                collectFromDoc(document, location.href);

                // Phase B: Scroll inner scrollable/virtualized chapter list containers (top -> bottom -> restore)
                try {
                    const scrollBoxes = Array.from(document.querySelectorAll('div, ul, ol, section')).filter(el => {
                        if (!getComputedStyle) return false;
                        const st = getComputedStyle(el);
                        return (st.overflowY === 'auto' || st.overflowY === 'scroll') && el.scrollHeight > el.clientHeight + 160;
                    });
                    for (const box of scrollBoxes.slice(0, 4)) {
                        const origTop = box.scrollTop;
                        const step = Math.max(250, Math.floor((box.clientHeight || 350) * 0.85));
                        let pos = 0, guard = 0;
                        while (guard++ < 80 && pos <= box.scrollHeight) {
                            box.scrollTop = pos;
                            await new Promise(r => setTimeout(r, 85));
                            collectFromDoc(document, location.href);
                            if (pos + (box.clientHeight || 350) >= box.scrollHeight) break;
                            pos += step;
                        }
                        box.scrollTop = origTop;
                    }
                } catch {}

                async function fetchWithTimeout(u, opts, ms) {
                    const ctrl = new AbortController();
                    const tid = setTimeout(() => ctrl.abort(), ms || 5500);
                    try { return await fetch(u, { ...opts, signal: ctrl.signal }); }
                    finally { clearTimeout(tid); }
                }

                // Phase C: Multi-Page Series URL Pagination Crawler (?page=2..N, ?sayfa=2..N, ?p=2..N, /page/2..N/, rel="next")
                let crawledUrlPagination = false;
                try {
                    const curUrlObj = new URL(location.href);
                    const baseSeriesPath = curUrlObj.pathname.replace(/\/page\/\d+\/?$/i, '').replace(/\/+$/, '').toLowerCase();
                    const pageParamNames = ['page', 'sayfa', 'p', 'pg', 'ch_page', 'chapter_page', 'bolum_sayfa', 'episodes_page', 'lcp_page0'];
                    const discoveredUrls = new Map(); // pageNum -> url
                    let detectedParam = '';
                    let usesPathPage = false;
                    let maxPage = 1;
                    const nextQueue = [];

                    function inspectPaginationDoc(doc, docBaseHref) {
                        if (!doc || !doc.querySelectorAll) return;
                        doc.querySelectorAll('a[href]').forEach(a => {
                            const raw = a.getAttribute('href');
                            if (!raw || raw.startsWith('#') || raw.startsWith('javascript:')) return;
                            let u;
                            try { u = new URL(raw.trim(), docBaseHref || location.href); } catch { return; }
                            if (u.hostname !== curUrlObj.hostname) return;
                            const uCleanPath = u.pathname.replace(/\/+$/, '').toLowerCase();

                            // Pattern 1: /series-path/page/2
                            const pathM = uCleanPath.match(/^(.*)\/page\/(\d+)$/i);
                            if (pathM && pathM[1] === baseSeriesPath) {
                                const pn = parseInt(pathM[2], 10);
                                if (pn >= 1 && pn <= 150) {
                                    usesPathPage = true;
                                    if (pn > maxPage) maxPage = pn;
                                    u.hash = '';
                                    discoveredUrls.set(pn, u.href);
                                }
                                return;
                            }

                            // Pattern 2: same pathname with ?page=2 / ?sayfa=2 / ?p=2 ...
                            if (uCleanPath === baseSeriesPath) {
                                for (const pnName of pageParamNames) {
                                    const val = u.searchParams.get(pnName);
                                    if (val && /^\d+$/.test(val)) {
                                        const pn = parseInt(val, 10);
                                        if (pn >= 1 && pn <= 150) {
                                            if (!detectedParam) detectedParam = pnName;
                                            if (pn > maxPage) maxPage = pn;
                                            u.hash = '';
                                            discoveredUrls.set(pn, u.href);
                                        }
                                        return;
                                    }
                                }
                            }

                            // Pattern 3: explicit rel="next" inside pagination widget on same series path
                            const rel = (a.getAttribute('rel') || '').toLowerCase();
                            const inPag = !!(a.closest && a.closest('.pagination, .page-numbers, .nav-links, .pager, [class*="pagination" i], nav[aria-label*="page" i]'));
                            if ((rel === 'next' || (inPag && /^(next|sonraki|›|»|>)$/i.test((a.textContent || '').trim()))) &&
                                uCleanPath.startsWith(baseSeriesPath) && !chUrlRe.test(u.href)) {
                                u.hash = '';
                                if (u.href !== location.href.split('#')[0] && !nextQueue.includes(u.href)) {
                                    nextQueue.push(u.href);
                                }
                            }
                        });
                    }

                    inspectPaginationDoc(document, location.href);

                    // Determine current page number so we don't re-fetch it (and DO fetch page 1 if user started on page > 1!)
                    let curPageNum = 1;
                    const curPathM = curUrlObj.pathname.replace(/\/+$/, '').match(/\/page\/(\d+)$/i);
                    if (curPathM) curPageNum = parseInt(curPathM[1], 10) || 1;
                    else if (detectedParam && curUrlObj.searchParams.get(detectedParam)) {
                        curPageNum = parseInt(curUrlObj.searchParams.get(detectedParam) || '1', 10) || 1;
                    }

                    function buildPageUrl(pn) {
                        if (discoveredUrls.has(pn)) return discoveredUrls.get(pn);
                        const clone = new URL(location.href);
                        clone.hash = '';
                        if (usesPathPage) {
                            const cleanBase = clone.pathname.replace(/\/page\/\d+\/?$/i, '').replace(/\/+$/, '');
                            clone.pathname = pn === 1 ? `${cleanBase}/` : `${cleanBase}/page/${pn}/`;
                            return clone.href;
                        }
                        if (detectedParam) {
                            clone.searchParams.set(detectedParam, String(pn));
                            return clone.href;
                        }
                        return '';
                    }

                    if ((maxPage >= 2 && (usesPathPage || detectedParam)) || nextQueue.length > 0) {
                        crawledUrlPagination = true;
                        const visitedPages = new Set([location.href.split('#')[0]]);
                        const parser = typeof DOMParser !== 'undefined' ? new DOMParser() : null;

                        if (parser && maxPage >= 2 && (usesPathPage || detectedParam)) {
                            let p = 1;
                            let emptyStreak = 0;
                            while (p <= Math.min(maxPage, 80) && emptyStreak < 2) {
                                const batchUrls = [];
                                while (batchUrls.length < 4 && p <= Math.min(maxPage, 80)) {
                                    if (p !== curPageNum) {
                                        const u = buildPageUrl(p);
                                        if (u && !visitedPages.has(u)) {
                                            visitedPages.add(u);
                                            batchUrls.push(u);
                                        }
                                    }
                                    p++;
                                }
                                if (batchUrls.length === 0) continue;
                                const beforeCnt = out.length;
                                const htmlPages = await Promise.all(batchUrls.map(async u => {
                                    try {
                                        const r = await fetchWithTimeout(u, { credentials: 'include' }, 6000);
                                        return r.ok ? { u, html: await r.text() } : null;
                                    } catch { return null; }
                                }));
                                for (const item of htmlPages) {
                                    if (!item || !item.html) continue;
                                    const pDoc = parser.parseFromString(item.html, 'text/html');
                                    collectFromDoc(pDoc, item.u);
                                    inspectPaginationDoc(pDoc, item.u); // dynamically extends maxPage when '1 2 3 Next' reveals page 4, 5...!
                                }
                                if (out.length === beforeCnt) emptyStreak++;
                                else emptyStreak = 0;
                            }
                        } else if (parser && nextQueue.length > 0) {
                            let hops = 0;
                            while (nextQueue.length > 0 && hops++ < 60) {
                                const nxt = nextQueue.shift();
                                if (!nxt || visitedPages.has(nxt)) continue;
                                visitedPages.add(nxt);
                                const beforeCnt = out.length;
                                try {
                                    const r = await fetchWithTimeout(nxt, { credentials: 'include' }, 6000);
                                    if (!r.ok) break;
                                    const html = await r.text();
                                    const pDoc = parser.parseFromString(html, 'text/html');
                                    collectFromDoc(pDoc, nxt);
                                    inspectPaginationDoc(pDoc, nxt);
                                } catch { break; }
                                if (out.length === beforeCnt) break;
                            }
                        }
                    }
                } catch {}

                // Phase D: SPA Client-Side <button> Pagination Crawler (React / Next.js / Vue / Astro pagination without URL change)
                if (!crawledUrlPagination) {
                    try {
                        function findNextPageBtn() {
                            const pagRoots = Array.from(document.querySelectorAll('.pagination, .page-numbers, .pager, [class*="pagination" i], [aria-label*="pagination" i], nav'));
                            for (const root of pagRoots) {
                                if (root.closest && root.closest('header, footer')) continue;
                                const btns = Array.from(root.querySelectorAll('button, [role="button"], li > a:not([href]), span[role="button"]'));
                                if (btns.length < 2) continue;
                                // Prefer explicit Next / Sonraki / > button
                                for (const b of btns) {
                                    if (b.disabled || b.getAttribute('aria-disabled') === 'true' || b.classList.contains('disabled')) continue;
                                    const t = (b.textContent || '').trim();
                                    const al = (b.getAttribute('aria-label') || '').toLowerCase();
                                    if (/^(next|sonraki|›|»|>)$/i.test(t) || al.includes('next page') || al.includes('sonraki')) {
                                        if (b.offsetParent !== null) return b;
                                    }
                                }
                                // Otherwise find active numbered button and click N + 1
                                const activeIdx = btns.findIndex(b => /^\d+$/.test((b.textContent || '').trim()) &&
                                    (b.getAttribute('aria-current') === 'page' || b.getAttribute('aria-current') === 'true' ||
                                     b.classList.contains('active') || b.classList.contains('current') || b.disabled));
                                if (activeIdx >= 0) {
                                    const curN = parseInt((btns[activeIdx].textContent || '').trim(), 10);
                                    const nextBtn = btns.find(b => parseInt((b.textContent || '').trim(), 10) === curN + 1 && !b.disabled);
                                    if (nextBtn && nextBtn.offsetParent !== null) return nextBtn;
                                }
                            }
                            return null;
                        }

                        // If user is on page > 1 in an SPA pagination bar, jump to page 1 first so earlier pages aren't missed
                        const pagBar = document.querySelector('.pagination, [class*="pagination" i], [aria-label*="pagination" i]');
                        if (pagBar && !(pagBar.closest && pagBar.closest('header, footer'))) {
                            const btn1 = Array.from(pagBar.querySelectorAll('button, [role="button"]'))
                                .find(b => (b.textContent || '').trim() === '1' && !b.disabled && b.getAttribute('aria-current') !== 'page' && !b.classList.contains('active'));
                            if (btn1 && btn1.offsetParent !== null) {
                                btn1.click();
                                await new Promise(r => setTimeout(r, 260));
                                collectFromDoc(document, location.href);
                            }
                        }

                        let stalePages = 0;
                        for (let step = 0; step < 60 && stalePages < 2; step++) {
                            const nxtBtn = findNextPageBtn();
                            if (!nxtBtn) break;
                            const beforeCnt = out.length;
                            nxtBtn.click();
                            await new Promise(r => setTimeout(r, 260));
                            collectFromDoc(document, location.href);
                            if (out.length === beforeCnt) stalePages++;
                            else stalePages = 0;
                        }
                    } catch {}
                }

                // Phase E: WordPress Madara AJAX chapter list fallback (ONLY on genuine WordPress/Madara sites, with 4s timeout!)
                const isWordPressMadara = !!document.querySelector('#manga-chapters-holder, .listing-chapters_wrap, .wp-manga-chapter, link[href*="wp-content"], script[src*="wp-content"]');
                if (out.filter(x => x.sameBook).length < 3 && isWordPressMadara) {
                    try {
                        const ajaxUrl = location.href.split('?')[0].split('#')[0].replace(/\/?$/, '/ajax/chapters/');
                        const r = await fetchWithTimeout(ajaxUrl, { method: 'POST', credentials: 'include' }, 4000);
                        if (r.ok) {
                            const html = await r.text();
                            if (html && !/<!doctype\s+html/i.test(html)) {
                                const tmp = document.createElement('div');
                                tmp.innerHTML = html;
                                tmp.querySelectorAll('a[href]').forEach(a => addPair(a.getAttribute('href'), a.innerText || a.textContent, tmp, location.href));
                            }
                        }
                    } catch {}

                    const holder = document.querySelector('#manga-chapters-holder[data-id]');
                    if (out.filter(x => x.sameBook).length < 3 && holder) {
                        try {
                            const postId = holder.getAttribute('data-id');
                            const body = new URLSearchParams({ action: 'manga_get_chapters', manga: postId || '' });
                            const r2 = await fetchWithTimeout('/wp-admin/admin-ajax.php', {
                                method: 'POST',
                                credentials: 'include',
                                headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
                                body: body.toString()
                            }, 4000);
                            if (r2.ok) {
                                const html2 = await r2.text();
                                if (html2 && !/<!doctype\s+html/i.test(html2)) {
                                    const tmp2 = document.createElement('div');
                                    tmp2.innerHTML = html2;
                                    tmp2.querySelectorAll('a[href]').forEach(a => addPair(a.getAttribute('href'), a.innerText || a.textContent, tmp2, location.href));
                                }
                            }
                        } catch {}
                    }
                }

                if (out.length === 0) return [];

                // Strictly keep ONLY chapters of the currently open book:
                // - When chapter URLs carry the series slug (>= 25% of candidates or >= 3 matching chapters), keep sameBook!
                // - When chapter URLs are numeric (/chapter/678901 with no slug), cluster by dominant (seriesKey + DOM container)!
                const sameBookItems = out.filter(x => x.sameBook);
                let finalList;
                if (sameBookItems.length >= Math.max(2, Math.floor(out.length * 0.25)) || (sameBookItems.length >= 3 && out.length <= 15)) {
                    finalList = sameBookItems;
                } else {
                    const groups = new Map();
                    for (const it of out) {
                        const gk = `${it.boxKey}||${it.seriesKey}`;
                        if (!groups.has(gk)) groups.set(gk, []);
                        groups.get(gk).push(it);
                    }
                    let bestGrp = out;
                    let bestLen = 0;
                    for (const [, arr] of groups) {
                        if (arr.length > bestLen) { bestLen = arr.length; bestGrp = arr; }
                    }
                    finalList = bestLen >= 2 ? bestGrp : out;
                }

                // Final dominant seriesKey guard: if >= 60% of finalList share one exact seriesKey, drop stray outliers
                if (finalList.length >= 4) {
                    const skCounts = new Map();
                    for (const it of finalList) {
                        skCounts.set(it.seriesKey, (skCounts.get(it.seriesKey) || 0) + 1);
                    }
                    let topSk = '', topCnt = 0;
                    for (const [sk, cnt] of skCounts) {
                        if (cnt > topCnt) { topCnt = cnt; topSk = sk; }
                    }
                    if (topSk && topSk !== '/' && topCnt >= Math.max(3, Math.ceil(finalList.length * 0.6))) {
                        finalList = finalList.filter(it => it.seriesKey === topSk);
                    }
                }

                return finalList.map(x => ({ title: x.title, url: x.url }));
            """;
        try
        {
            var raw = await ExecuteAsyncJsAsync(js, TimeSpan.FromSeconds(50));
            if (string.IsNullOrWhiteSpace(raw)) return [];
            using var doc = JsonDocument.Parse(raw);
            var list = new List<ChapterLinkItem>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var t = el.TryGetProperty("title", out var tp) ? (tp.GetString() ?? "") : "";
                    var u = el.TryGetProperty("url", out var up) ? (up.GetString() ?? "") : "";
                    if (!string.IsNullOrWhiteSpace(u)) list.Add(new(t, u));
                }
            }
            // Natural numeric chapter sorting (1 -> 2 -> ... -> 10 -> 100) when chapter numbers exist
            int withNum = list.Count(c => ExtractChapterNumber(c.Title, c.Url).HasValue);
            if (withNum >= Math.Max(2, list.Count / 2))
            {
                list = list
                    .Select((c, idx) => (Item: c, Num: ExtractChapterNumber(c.Title, c.Url), Idx: idx))
                    .OrderBy(x => x.Num ?? double.MaxValue)
                    .ThenBy(x => x.Idx)
                    .Select(x => x.Item)
                    .ToList();
            }
            return list;
        }
        catch { return []; }
    }

    public void ApplyMemoryTargetLevel(bool low)
    {
        var core = SafeCore;
        if (core == null) return;
        try
        {
            core.MemoryUsageTargetLevel = low
                ? CoreWebView2MemoryUsageTargetLevel.Low
                : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch { }
    }

    /// <summary>
    /// Soft-freezes a background tab via native WebView2 TrySuspendAsync() (~0% GPU/CPU, trimmed RAM)
    /// while preserving full DOM, scroll position, and form state for instant 0ms Resume().
    /// </summary>
    public async Task<bool> SuspendTabAsync()
    {
        if (IsSleeping || IsSuspended || IsAudible) return false;
        var core = SafeCore;
        if (core == null) return false;
        try
        {
            ApplyMemoryTargetLevel(true);
            bool ok = await core.TrySuspendAsync();
            if (ok) IsSuspended = true;
            return ok;
        }
        catch { return false; }
    }

    public void ResumeTab()
    {
        if (!IsSuspended) return;
        IsSuspended = false;
        var core = SafeCore;
        if (core == null) return;
        try
        {
            core.Resume();
            ApplyMemoryTargetLevel(App.Settings.Data.EcoMode);
        }
        catch { }
    }

    public void SleepTab()
    {
        if (IsSleeping) return;
        _autoReloadTimer?.Stop();
        _loadingWatchdog?.Stop();
        try { _translateCts?.Cancel(); _translateCts?.Dispose(); } catch { }
        _translateCts = null;
        IsSleeping = true;
        _initStarted = false;
        _readyCore = null;
        _engineInvalidated = true;
        _contentFilterScriptId = null;
        _pendingUrl = CurrentUrl;
        var oldWv = WebView;
        if (oldWv != null)
        {
            oldWv.Visibility = Visibility.Collapsed;
            Children.Remove(oldWv);
            // Defer Dispose off the active WPF/COM event stack to prevent WebView2 re-entrant StackOverflow/deadlock!
            Dispatcher.BeginInvoke(() => { try { oldWv.Dispose(); } catch { } }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    public void WakeTab()
    {
        if (!IsSleeping) return;
        IsSleeping = false;
        _engineInvalidated = false;
        _initStarted = true;
        if (WebView != null && Children.Contains(WebView)) Children.Remove(WebView);
        WebView = CreateWebViewControl();
        Children.Add(WebView);
        _ = InitWebViewAsync();
    }

    /// <summary>
    /// Safely tears down a crashed/invalidated WebView2 control and replaces it with a fresh one,
    /// optionally clearing the cached CoreWebView2Environment when BrowserProcessExited occurred.
    /// </summary>
    private DateTime _crashWindowStartUtc = DateTime.MinValue;
    private int _crashCountInWindow;

    public void RecreateWebViewAfterCrash(bool clearEnvCache = false)
    {
        var now = DateTime.UtcNow;
        if ((now - _crashWindowStartUtc).TotalSeconds > 15)
        {
            _crashWindowStartUtc = now;
            _crashCountInWindow = 0;
        }
        if (++_crashCountInWindow > 3)
        {
            // Circuit-breaker: prevent infinite crash-recreate loop from freezing or crashing Aether
            SleepTab();
            App.ActivityLog.Log("ERR", "WARN", $"Sekme art arda 3 kez çöktüğü için güvenli uykuya alındı: {CurrentUrl}");
            return;
        }

        if (clearEnvCache) InvalidateEnvironmentCache(_profileDir);
        _readyCore = null;
        _engineInvalidated = false;
        IsSleeping = false;
        _initStarted = true;
        _contentFilterScriptId = null;
        _pendingUrl = string.IsNullOrWhiteSpace(CurrentUrl)
            ? App.Settings.WriteSpeedDialHtml()
            : CurrentUrl;

        var oldWv = WebView;
        if (oldWv != null)
        {
            oldWv.Visibility = Visibility.Collapsed;
            Children.Remove(oldWv);
            Dispatcher.BeginInvoke(() => { try { oldWv.Dispose(); } catch { } }, System.Windows.Threading.DispatcherPriority.Background);
        }

        WebView = CreateWebViewControl();
        Children.Add(WebView);
        _ = InitWebViewAsync();
        SyncViewportBounds();
    }

    public bool IsHtmlFullscreen
    {
        get
        {
            try { return SafeCore?.ContainsFullScreenElement == true; }
            catch { return false; }
        }
    }

    public void ExitHtmlFullscreen()
    {
        var core = SafeCore;
        if (IsSleeping || core == null) return;
        try
        {
            const string js = @"(() => {
              try {
                if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(()=>{});
                else if (document.webkitFullscreenElement && document.webkitExitFullscreen) document.webkitExitFullscreen();
              } catch {}
              setTimeout(() => { try { window.dispatchEvent(new Event('resize')); } catch {} }, 80);
            })()";
            _ = core.ExecuteScriptAsync(js);
        }
        catch { }
    }

    public void HardReload()
    {
        if (IsSleeping) { WakeTab(); return; }
        var core = SafeCore;
        if (core != null)
        {
            try { _ = core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"); return; }
            catch { }
        }
        Reload();
    }

    public void CloseEngine()
    {
        _autoReloadTimer?.Stop();
        _loadingWatchdog?.Stop();
        try { _translateCts?.Cancel(); _translateCts?.Dispose(); } catch { }
        _translateCts = null;
        _readyCore = null;
        _engineInvalidated = true;
        var wv = WebView;
        if (wv != null)
        {
            wv.Visibility = Visibility.Collapsed;
            if (Children.Contains(wv)) Children.Remove(wv);
            // Always defer WebView2.Dispose() off the synchronous key/click/COM stack to prevent 0xc00000fd StackOverflow!
            Dispatcher.BeginInvoke(() => { try { wv.Dispose(); } catch { } }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void BuildWebContextMenu(CoreWebView2Environment env, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        CoreWebView2Deferral? deferral = null;
        int deferralCompleted = 0;
        void CompleteDeferral()
        {
            if (System.Threading.Interlocked.Exchange(ref deferralCompleted, 1) == 0)
            {
                try { deferral?.Complete(); } catch { }
            }
        }

        try
        {
            var nativeItems = args.MenuItems;
            var t = args.ContextMenuTarget;

            // Index Chromium's built-in commands by name so native Save As, Print, Inspect, Copy, Paste, Undo, Spellcheck work 100% natively.
            var byName = new Dictionary<string, CoreWebView2ContextMenuItem>(StringComparer.OrdinalIgnoreCase);
            var spellItems = new List<CoreWebView2ContextMenuItem>();
            bool hasBuiltInSaveAs = false;
            foreach (var mi in nativeItems)
            {
                if (!string.IsNullOrEmpty(mi.Name))
                {
                    byName.TryAdd(mi.Name, mi);
                    if (mi.Name.Contains("save", StringComparison.OrdinalIgnoreCase))
                        hasBuiltInSaveAs = true;
                    if (mi.Name.StartsWith("spellcheck", StringComparison.OrdinalIgnoreCase) && mi.Kind == CoreWebView2ContextMenuItemKind.Command)
                        spellItems.Add(mi);
                }
            }
            _saveAsModalDeactivatedTick = 0;
            _lastSaveAsContextMenuTick = hasBuiltInSaveAs ? Environment.TickCount64 : 0;

            CoreWebView2ContextMenuItem? FindCmd(params string[] names)
            {
                foreach (var n in names)
                    if (byName.TryGetValue(n, out var found) && found.CommandId != 0)
                        return found;
                return null;
            }

            deferral = args.GetDeferral();
            args.Handled = true;

            var ctx = new ContextMenu
            {
                Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
                PlacementTarget = this
            };

            System.Windows.Media.SolidColorBrush IconBrush(string hex = "#9AA6B8") =>
                new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));

            static string MapFluent(string g) => g switch
            {
                "←" => "\uE72B", "→" => "\uE72A", "↻" => "\uE72C", "⎙" => "\uE749", "↓" => "\uE896",
                "✂" => "\uE8C6", "⧉" => "\uE8C8", "⎘" => "\uE77F", "↺" => "\uE7A7", "▤" => "\uE8A5",
                "✓" => "\uE73E", "⌕" => "\uE721", "◎" => "\uE722", "◈" => "\uE734", "+" => "\uE710",
                "◌" => "\uE727", "◫" => "\uE745", "✦" => "\uE71B", "▸" => "\uE768", "⬡" => "\uE77B",
                "▯" => "\uED14", "▭" => "\uE91B", "↗" => "\uE8A7", "⌘" => "\uE713", "☾" => "\uE708",
                "▫" => "\uE943", _ => g
            };
            var fluentFamily = new System.Windows.Media.FontFamily("Segoe UI Variable, Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets");

            UIElement MakeGlyph(string glyph, string colorHex = "#9AA6B8") => new TextBlock
            {
                Text = MapFluent(glyph),
                FontFamily = fluentFamily,
                FontSize = 12.5,
                Foreground = IconBrush(colorHex),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            MenuItem MakeItem(string header, string glyph, Action onClick, string? gesture = null, bool enabled = true, string iconColor = "#9AA6B8")
            {
                var mi = new MenuItem
                {
                    Header = header,
                    Icon = MakeGlyph(glyph, iconColor),
                    InputGestureText = gesture ?? "",
                    IsEnabled = enabled
                };
                mi.Click += (_, _) =>
                {
                    CompleteDeferral();
                    Dispatcher.BeginInvoke(onClick);
                };
                return mi;
            }

            MenuItem MakeNativeItem(string header, string glyph, CoreWebView2ContextMenuItem nativeCmd, string? gesture = null, string iconColor = "#9AA6B8")
            {
                var mi = new MenuItem
                {
                    Header = header,
                    Icon = MakeGlyph(glyph, iconColor),
                    InputGestureText = gesture ?? "",
                    IsEnabled = nativeCmd.IsEnabled
                };
                int cmdId = nativeCmd.CommandId;
                mi.Click += (_, _) =>
                {
                    try { args.SelectedCommandId = cmdId; } catch { }
                    CompleteDeferral();
                };
                return mi;
            }

            Button MakeQuickBtn(string glyph, string tip, bool enabled, Action onClick)
            {
                var btn = new Button
                {
                    Content = MapFluent(glyph),
                    FontFamily = fluentFamily,
                    ToolTip = tip,
                    IsEnabled = enabled,
                    Height = 32,
                    MinWidth = 38,
                    FontSize = 13.5,
                    Foreground = enabled ? IconBrush("#E6ECF3") : IconBrush("#505B6C"),
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Cursor = enabled ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                    Margin = new Thickness(2, 0, 2, 0)
                };
                var tpl = new ControlTemplate(typeof(Button));
                var bdFactory = new FrameworkElementFactory(typeof(Border));
                bdFactory.Name = "qbd";
                bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
                bdFactory.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
                bdFactory.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 4));
                var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
                cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                bdFactory.AppendChild(cpFactory);
                tpl.VisualTree = bdFactory;
                var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), "qbd"));
                tpl.Triggers.Add(hoverTrigger);
                btn.Template = tpl;
                btn.Click += (_, _) =>
                {
                    ctx.IsOpen = false;
                    onClick();
                };
                return btn;
            }

            // ── TOP WINDOWS 11 EXPLORER / BRAVE QUICK-ACTION ICON STRIP ──
            var quickStrip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(2, 2, 2, 2) };
            bool isTextContext = t.IsEditable || (t.HasSelection && !string.IsNullOrWhiteSpace(t.SelectionText));
            if (isTextContext)
            {
                var cmdCut = FindCmd("cut");
                var cmdCopy = FindCmd("copy");
                var cmdPaste = FindCmd("paste");
                var cmdUndo = FindCmd("undo");
                var cmdSelAll = FindCmd("selectAll");

                quickStrip.Children.Add(MakeQuickBtn("✂", "Kes (Ctrl+X)", cmdCut?.IsEnabled == true, () =>
                {
                    if (cmdCut != null) try { args.SelectedCommandId = cmdCut.CommandId; } catch { }
                    CompleteDeferral();
                }));
                quickStrip.Children.Add(MakeQuickBtn("⧉", "Kopyala (Ctrl+C)", cmdCopy?.IsEnabled == true || t.HasSelection, () =>
                {
                    if (cmdCopy != null) { try { args.SelectedCommandId = cmdCopy.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); try { if (!string.IsNullOrEmpty(t.SelectionText)) Clipboard.SetText(t.SelectionText); } catch { } }
                }));
                quickStrip.Children.Add(MakeQuickBtn("⎘", "Yapıştır (Ctrl+V)", cmdPaste?.IsEnabled == true, () =>
                {
                    if (cmdPaste != null) try { args.SelectedCommandId = cmdPaste.CommandId; } catch { }
                    CompleteDeferral();
                }));
                quickStrip.Children.Add(MakeQuickBtn("↺", "Geri Al (Ctrl+Z)", cmdUndo?.IsEnabled == true, () =>
                {
                    if (cmdUndo != null) try { args.SelectedCommandId = cmdUndo.CommandId; } catch { }
                    CompleteDeferral();
                }));
                quickStrip.Children.Add(MakeQuickBtn("▤", "Tümünü Seç (Ctrl+A)", cmdSelAll?.IsEnabled == true, () =>
                {
                    if (cmdSelAll != null) try { args.SelectedCommandId = cmdSelAll.CommandId; } catch { }
                    CompleteDeferral();
                }));
            }
            else
            {
                var cmdBack = FindCmd("back");
                var cmdFwd = FindCmd("forward");
                var cmdReload = FindCmd("reload");
                var cmdPrint = FindCmd("print");
                var cmdSave = FindCmd("saveAs");

                quickStrip.Children.Add(MakeQuickBtn("←", "Geri (Alt+←)", cmdBack?.IsEnabled ?? CanGoBack, () =>
                {
                    if (cmdBack != null) { try { args.SelectedCommandId = cmdBack.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); Dispatcher.BeginInvoke(() => GoBack()); }
                }));
                quickStrip.Children.Add(MakeQuickBtn("→", "İleri (Alt+→)", cmdFwd?.IsEnabled ?? CanGoForward, () =>
                {
                    if (cmdFwd != null) { try { args.SelectedCommandId = cmdFwd.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); Dispatcher.BeginInvoke(() => GoForward()); }
                }));
                quickStrip.Children.Add(MakeQuickBtn("↻", "Yenile (Ctrl+R)", true, () =>
                {
                    if (cmdReload != null) { try { args.SelectedCommandId = cmdReload.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); Dispatcher.BeginInvoke(() => Reload()); }
                }));
                quickStrip.Children.Add(MakeQuickBtn("⎙", "Yazdır (Ctrl+P)", cmdPrint?.IsEnabled ?? true, () =>
                {
                    if (cmdPrint != null) { try { args.SelectedCommandId = cmdPrint.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); _ = SafeCore?.ExecuteScriptAsync("window.print()"); }
                }));
                quickStrip.Children.Add(MakeQuickBtn("↓", "Farklı Kaydet (Ctrl+S)", cmdSave?.IsEnabled ?? true, () =>
                {
                    if (cmdSave != null) { try { args.SelectedCommandId = cmdSave.CommandId; } catch { } CompleteDeferral(); }
                    else { CompleteDeferral(); Dispatcher.BeginInvoke(() => ContextActionRequested?.Invoke(this, "save_offline", "")); }
                }));
            }
            ctx.Items.Add(quickStrip);
            ctx.Items.Add(new Separator());

            // 0. Spellcheck suggestions (top of menu, just like Brave)
            if (spellItems.Count > 0)
            {
                foreach (var sp in spellItems.Take(5))
                    ctx.Items.Add(MakeNativeItem(sp.Label.Replace("&", ""), "✓", sp));
                ctx.Items.Add(new Separator());
            }

            // 1. Contextual Selection Actions (Brave order: Search -> Translate -> Notes/Clipboard)
            if (t.HasSelection && !string.IsNullOrWhiteSpace(t.SelectionText))
            {
                var sel = t.SelectionText.Trim();
                var shortSel = sel.Length > 26 ? sel[..26] + "…" : sel;
                ctx.Items.Add(MakeItem($"\"{shortSel}\" için Web'de ara", "⌕", () =>
                    NewTabRequested?.Invoke(this, "https://www.google.com/search?q=" + Uri.EscapeDataString(sel), true)));
                ctx.Items.Add(MakeItem("Seçili metni çevir", "◎", () => SelectionActionRequested?.Invoke(this, "translate", sel)));
                ctx.Items.Add(MakeItem("Notlara kaydet", "▤", () => ContextActionRequested?.Invoke(this, "save_note", sel)));
                ctx.Items.Add(MakeItem("Pano geçmişine sabitle", "◈", () => ContextActionRequested?.Invoke(this, "pin_clip", sel)));
                ctx.Items.Add(new Separator());
            }

            // 2. Contextual Link Actions (Brave familiar order!)
            if (t.HasLinkUri && !string.IsNullOrWhiteSpace(t.LinkUri) && t.LinkUri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var link = t.LinkUri;
                ctx.Items.Add(MakeItem("Bağlantıyı yeni sekmede aç", "+", () => NewTabRequested?.Invoke(this, link, true)));
                ctx.Items.Add(MakeItem("Arka plan sekmesinde aç", "▤", () => NewTabRequested?.Invoke(this, link, false)));
                ctx.Items.Add(MakeItem("Gizli pencerede aç", "◌", () => ContextActionRequested?.Invoke(this, "open_private", link)));
                ctx.Items.Add(MakeItem("Bölünmüş ekranda aç", "◫", () => ContextActionRequested?.Invoke(this, "split", link)));
                ctx.Items.Add(new Separator());

                var cmdCopyLink = FindCmd("copyLinkLocation");
                if (cmdCopyLink != null) ctx.Items.Add(MakeNativeItem("Bağlantı adresini kopyala", "⧉", cmdCopyLink));
                else ctx.Items.Add(MakeItem("Bağlantı adresini kopyala", "⧉", () => { try { Clipboard.SetText(link); } catch { } }));

                ctx.Items.Add(MakeItem("Temiz bağlantıyı kopyala", "✦", () =>
                {
                    try { Clipboard.SetText(PrivacyAndPowerService.StripTrackingParameters(link)); } catch { }
                }));

                var cmdSaveLink = FindCmd("saveLinkAs");
                if (cmdSaveLink != null) ctx.Items.Add(MakeNativeItem("Bağlantıyı farklı kaydet...", "↓", cmdSaveLink));

                var linkMore = new MenuItem { Header = "Bağlantı ile Diğer İşlemler", Icon = MakeGlyph("◈") };
                linkMore.Items.Add(MakeItem("Hızlı Önizlemede Aç", "◎", () => PeekLinkRequested?.Invoke(this, link)));
                linkMore.Items.Add(MakeItem("Aether Pulse ile Aç", "▸", () => ContextActionRequested?.Invoke(this, "open_in_pulse", link)));
                linkMore.Items.Add(MakeItem("Medya Merkezi ile İndir", "↓", () => ContextActionRequested?.Invoke(this, "download_in_mc", link)));
                var containerSub = new MenuItem { Header = "Konteynerde Aç", Icon = MakeGlyph("⬡") };
                foreach (var cDef in App.Settings.Data.Containers)
                {
                    var cn = cDef.Name;
                    containerSub.Items.Add(MakeItem(cn, cDef.Icon, () => ContextActionRequested?.Invoke(this, "open_in_container|" + cn, link)));
                }
                linkMore.Items.Add(containerSub);
                linkMore.Items.Add(MakeItem("QR Kod ile Paylaş", "▯", () => ContextActionRequested?.Invoke(this, "qr", link)));
                ctx.Items.Add(linkMore);
                ctx.Items.Add(new Separator());
            }

            // 3. Contextual Image Actions (Brave familiar order!)
            if (t.Kind == CoreWebView2ContextMenuTargetKind.Image && t.HasSourceUri && !string.IsNullOrWhiteSpace(t.SourceUri))
            {
                var imgUrl = t.SourceUri;
                ctx.Items.Add(MakeItem("Resmi yeni sekmede aç", "▭", () => NewTabRequested?.Invoke(this, imgUrl, true)));
                ctx.Items.Add(MakeItem("Resmi arka planda aç", "▤", () => NewTabRequested?.Invoke(this, imgUrl, false)));

                var cmdSaveImg = FindCmd("saveImageAs");
                if (cmdSaveImg != null) ctx.Items.Add(MakeNativeItem("Resmi farklı kaydet...", "↓", cmdSaveImg));
                else ctx.Items.Add(MakeItem("Resmi indir", "↓", () => ContextActionRequested?.Invoke(this, "download_image", imgUrl)));

                var cmdCopyImg = FindCmd("copyImage");
                if (cmdCopyImg != null) ctx.Items.Add(MakeNativeItem("Resmi kopyala", "⧉", cmdCopyImg));
                else ctx.Items.Add(MakeItem("Resmi panoya kopyala", "⧉", () => ContextActionRequested?.Invoke(this, "copy_image_data", imgUrl)));

                ctx.Items.Add(MakeItem("Resim adresini kopyala", "↗", () => { try { Clipboard.SetText(imgUrl); } catch { } }));
                ctx.Items.Add(MakeItem("Google Lens ile ara", "⌕", () =>
                    NewTabRequested?.Invoke(this, "https://lens.google.com/uploadbyurl?url=" + Uri.EscapeDataString(imgUrl), true)));
                ctx.Items.Add(new Separator());
            }

            // 4. Contextual Video / Audio Actions
            if (t.Kind is CoreWebView2ContextMenuTargetKind.Video or CoreWebView2ContextMenuTargetKind.Audio)
            {
                var mediaUrl = t.HasSourceUri && !string.IsNullOrWhiteSpace(t.SourceUri) ? t.SourceUri : "";
                var targetForApps = !string.IsNullOrWhiteSpace(mediaUrl) && !mediaUrl.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                    ? mediaUrl : CurrentUrl;
                if (t.Kind == CoreWebView2ContextMenuTargetKind.Video)
                {
                    ctx.Items.Add(MakeItem("Yüzen Video (PiP)", "⧉", () => _ = TogglePictureInPictureAsync()));
                    ctx.Items.Add(MakeItem("Videodan kare yakala (PNG)", "◎", () => ContextActionRequested?.Invoke(this, "frame_capture", "")));
                }
                if (!string.IsNullOrWhiteSpace(targetForApps))
                {
                    ctx.Items.Add(MakeItem("Aether Pulse ile aç", "▸", () => ContextActionRequested?.Invoke(this, "open_in_pulse", targetForApps)));
                    ctx.Items.Add(MakeItem("Medya Merkezi ile indir", "↓", () => ContextActionRequested?.Invoke(this, "download_in_mc", targetForApps)));
                }
                if (!string.IsNullOrWhiteSpace(mediaUrl))
                {
                    ctx.Items.Add(MakeItem("Medyayı yeni sekmede aç", "↗", () => NewTabRequested?.Invoke(this, mediaUrl, true)));
                    ctx.Items.Add(MakeItem("Medya adresini kopyala", "⧉", () => { try { Clipboard.SetText(mediaUrl); } catch { } }));
                }
                ctx.Items.Add(new Separator());
            }

            // 5. Google Maps Instant Actions
            if (CurrentUrl.Contains("google.", StringComparison.OrdinalIgnoreCase) &&
                CurrentUrl.Contains("/maps", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Items.Add(MakeItem("Google Maps Temiz Fotoğraf Çek (PNG)", "◎", () =>
                    ContextActionRequested?.Invoke(this, "maps_clean_snap", CurrentTitle)));
                ctx.Items.Add(MakeItem("Google Maps Orijinal HD Görselleri Aç", "▭", () =>
                    _ = SafeCore?.ExecuteScriptAsync("window.__aetherMapsOpenGallery && window.__aetherMapsOpenGallery();")));
                ctx.Items.Add(new Separator());
            }

            // 6. Standard Page Actions (Brave familiar order)
            ctx.Items.Add(MakeItem("Sayfayı çevir", "◎", () => ContextActionRequested?.Invoke(this, "translate_page", "")));
            ctx.Items.Add(MakeItem("Okuyucu Modu", "▤", () => _ = ToggleReaderModeAsync(), "F9"));

            var shotSub = new MenuItem { Header = "Ekran Görüntüsü", Icon = MakeGlyph("◎") };
            shotSub.Items.Add(MakeItem("Görünür Alanı Yakala", "▭", () => ContextActionRequested?.Invoke(this, "viewport_screenshot", "")));
            shotSub.Items.Add(MakeItem("Tam Sayfa Yakala", "▤", () => ContextActionRequested?.Invoke(this, "full_screenshot", "")));
            shotSub.Items.Add(MakeItem("Ekran Alıntısı ve Çizim", "✂", () => ContextActionRequested?.Invoke(this, "snip", "")));
            shotSub.Items.Add(MakeItem("Videodan Kare Yakala (PNG)", "◎", () => ContextActionRequested?.Invoke(this, "frame_capture", "")));
            ctx.Items.Add(shotSub);

            var aetherSub = new MenuItem { Header = "Aether Araçları", Icon = MakeGlyph("◈", "#A78BFA") };
            aetherSub.Items.Add(MakeItem("Görseli Yeni Sekmede Aç (CSS / Overlay)", "▭", () => _ = OpenImageAtPointInNewTabAsync(args.Location.X, args.Location.Y)));
            aetherSub.Items.Add(MakeItem("Bu Sayfayı Aether Pulse ile Aç", "▸", () => ContextActionRequested?.Invoke(this, "open_in_pulse", CurrentUrl)));
            aetherSub.Items.Add(MakeItem("Bu Sayfayı Medya Merkezi ile İndir", "↓", () => ContextActionRequested?.Invoke(this, "download_in_mc", CurrentUrl)));
            aetherSub.Items.Add(new Separator());
            aetherSub.Items.Add(MakeItem("Yüzen Video (PiP)", "⧉", () => _ = TogglePictureInPictureAsync()));
            aetherSub.Items.Add(MakeItem("Önbelleksiz Yenile (Hard Reload)", "↻", () => _ = SafeCore?.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"), "Ctrl+Shift+R"));
            aetherSub.Items.Add(MakeItem("Çevrimdışı Kaydet (.mhtml)", "↓", () => ContextActionRequested?.Invoke(this, "save_offline", "")));
            aetherSub.Items.Add(new Separator());
            aetherSub.Items.Add(MakeItem("Site Profili (Zoom, Ses, İzinler)", "⌘", () => ContextActionRequested?.Invoke(this, "site_profile", "")));
            aetherSub.Items.Add(MakeItem("Karanlık Modu Zorla", "☾", () => ContextActionRequested?.Invoke(this, "force_dark", "")));
            aetherSub.Items.Add(MakeItem("Site Verilerini Temizle", "◌", () => _ = BurnCurrentSiteDataAsync()));
            aetherSub.Items.Add(new Separator());
            aetherSub.Items.Add(MakeItem("Pano Geçmişi", "▤", () => ContextActionRequested?.Invoke(this, "clipboard_history", ""), "Ctrl+Shift+V"));
            aetherSub.Items.Add(MakeItem("Görev Yöneticisi", "▤", () => ContextActionRequested?.Invoke(this, "task_manager", ""), "Shift+Esc"));
            aetherSub.Items.Add(MakeItem("QR Kod ile Paylaş", "▯", () => ContextActionRequested?.Invoke(this, "qr", CurrentUrl)));
            aetherSub.Items.Add(MakeItem("Temiz Sayfa Bağlantısını Kopyala", "✦", () =>
            {
                try { Clipboard.SetText(PrivacyAndPowerService.StripTrackingParameters(CurrentUrl)); } catch { }
            }));
            ctx.Items.Add(aetherSub);

            ctx.Items.Add(new Separator());

            // Developer bottom section (exact Brave/Chrome bottom order!)
            var cmdViewSrc = FindCmd("viewSource");
            if (cmdViewSrc != null) ctx.Items.Add(MakeNativeItem("Sayfa kaynağını görüntüle", "▫", cmdViewSrc, "Ctrl+U"));
            else ctx.Items.Add(MakeItem("Sayfa kaynağını görüntüle", "▫", () => NewTabRequested?.Invoke(this, "view-source:" + CurrentUrl, true), "Ctrl+U"));

            var cmdInspect = FindCmd("inspectElement");
            if (cmdInspect != null) ctx.Items.Add(MakeNativeItem("İncele", "⌘", cmdInspect, "F12"));
            else ctx.Items.Add(MakeItem("İncele", "⌘", () => OpenDevTools(), "F12"));

            ctx.Closed += (_, _) => CompleteDeferral();
            ctx.IsOpen = true;
        }
        catch
        {
            CompleteDeferral();
        }
    }

    private async Task OpenImageAtPointInNewTabAsync(int x, int y)
    {
        var core = SafeCore;
        if (core == null) return;
        try
        {
            string js = $$"""
                (() => {
                  const dpr = window.devicePixelRatio || 1;
                  const pts = [[{{x}}, {{y}}], [Math.round({{x}}/dpr), Math.round({{y}}/dpr)]];
                  const extractBg = (el) => {
                    const bg = getComputedStyle(el).backgroundImage || '';
                    const m = bg.match(/url\(["']?(https?:\/\/[^"')]+|data:image\/[^"')]+)["']?\)/i);
                    return m ? m[1] : '';
                  };
                  for (const [px, py] of pts) {
                    const stack = document.elementsFromPoint ? document.elementsFromPoint(px, py) : [];
                    for (const el of stack) {
                      if (!el) continue;
                      if (el.tagName === 'IMG' && (el.currentSrc || el.src)) return el.currentSrc || el.src;
                      const bg = extractBg(el);
                      if (bg) return bg;
                      const innerImg = el.querySelector && el.querySelector('img');
                      if (innerImg && (innerImg.currentSrc || innerImg.src)) {
                        const r = innerImg.getBoundingClientRect();
                        if (px >= r.left - 8 && px <= r.right + 8 && py >= r.top - 8 && py <= r.bottom + 8)
                          return innerImg.currentSrc || innerImg.src;
                      }
                    }
                  }
                  return '';
                })();
                """;
            var res = await core.ExecuteScriptAsync(js);
            var imgUrl = JsonSerializer.Deserialize<string>(res);
            if (!string.IsNullOrWhiteSpace(imgUrl))
                NewTabRequested?.Invoke(this, imgUrl, true);
        }
        catch { }
    }

    /// <summary>
    /// Captures the largest active HTML5 &lt;video&gt; frame at native resolution (PNG) via canvas,
    /// with automatic CDP clipped screenshot fallback for cross-origin streams (Twitch/YouTube/etc.).
    /// </summary>
    public async Task<(bool Ok, string Message)> CaptureVideoFrameAsync(string savePath)
    {
        var core = SafeCore;
        if (core == null) return (false, "Sekme hazır değil.");
        try
        {
            const string js = @"(() => {
              function findVideos(root, out) {
                if (!root) return;
                try {
                  root.querySelectorAll('video').forEach(v => out.push(v));
                  root.querySelectorAll('*').forEach(el => { if (el.shadowRoot) findVideos(el.shadowRoot, out); });
                } catch {}
              }
              const vids = [];
              findVideos(document, vids);
              document.querySelectorAll('iframe').forEach(f => { try { findVideos(f.contentDocument, vids); } catch {} });
              let best = null, bestArea = 0;
              for (const v of vids) {
                const r = v.getBoundingClientRect();
                const area = r.width * r.height;
                if (area > bestArea && v.readyState >= 2) { best = v; bestArea = area; }
              }
              if (!best) return JSON.stringify({ ok: false, err: 'Aktif video bulunamadı.' });
              const rect = best.getBoundingClientRect();
              try {
                const c = document.createElement('canvas');
                c.width = best.videoWidth || Math.max(1, Math.round(rect.width));
                c.height = best.videoHeight || Math.max(1, Math.round(rect.height));
                const ctx = c.getContext('2d');
                ctx.drawImage(best, 0, 0, c.width, c.height);
                const dataUrl = c.toDataURL('image/png');
                return JSON.stringify({ ok: true, mode: 'canvas', data: dataUrl.split(',')[1], w: c.width, h: c.height });
              } catch {
                return JSON.stringify({ ok: true, mode: 'clip', x: Math.max(0, rect.left), y: Math.max(0, rect.top), w: Math.max(1, rect.width), h: Math.max(1, rect.height) });
              }
            })()";

            var raw = await core.ExecuteScriptAsync(js);
            var jsonStr = JsonSerializer.Deserialize<string>(raw) ?? "{}";
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;
            if (!root.TryGetProperty("ok", out var okEl) || !okEl.GetBoolean())
                return (false, root.TryGetProperty("err", out var e) ? (e.GetString() ?? "Video bulunamadı.") : "Video bulunamadı.");

            var mode = root.GetProperty("mode").GetString();
            byte[] pngBytes;
            if (mode == "canvas")
            {
                pngBytes = Convert.FromBase64String(root.GetProperty("data").GetString() ?? "");
            }
            else
            {
                var cdpParams = JsonSerializer.Serialize(new
                {
                    format = "png",
                    clip = new
                    {
                        x = root.GetProperty("x").GetDouble(),
                        y = root.GetProperty("y").GetDouble(),
                        width = root.GetProperty("w").GetDouble(),
                        height = root.GetProperty("h").GetDouble(),
                        scale = 1
                    }
                });
                var cdpRes = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", cdpParams);
                using var cdpDoc = JsonDocument.Parse(cdpRes);
                pngBytes = Convert.FromBase64String(cdpDoc.RootElement.GetProperty("data").GetString() ?? "");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
            await File.WriteAllBytesAsync(savePath, pngBytes);
            return (true, $"Kare kaydedildi ({pngBytes.Length / 1024} KB)");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task InsertTextAsync(string text)
    {
        var core = SafeCore;
        if (core == null || string.IsNullOrEmpty(text)) return;
        try
        {
            var js = $"(() => {{ const t = {JsonSerializer.Serialize(text)}; const el = document.activeElement; if (el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA')) {{ const s = el.selectionStart ?? el.value.length; const e = el.selectionEnd ?? el.value.length; el.value = el.value.slice(0, s) + t + el.value.slice(e); el.selectionStart = el.selectionEnd = s + t.length; el.dispatchEvent(new Event('input', {{ bubbles: true }})); }} else if (document.execCommand) {{ document.execCommand('insertText', false, t); }} }})()";
            await core.ExecuteScriptAsync(js);
        }
        catch { }
    }

    private void RecordNavStack(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url == "about:blank") return;
        var title = url.EndsWith("newtab.html") ? "Hızlı Başlangıç" : (CurrentTitle ?? url);

        if (_pendingJumpIndex.HasValue)
        {
            int idx = _pendingJumpIndex.Value;
            _pendingJumpIndex = null;
            if (idx >= 0 && idx < _navStack.Count && _navStack[idx].Url == url) { _navIndex = idx; return; }
        }
        if (_navIndex >= 0 && _navIndex < _navStack.Count && _navStack[_navIndex].Url == url) return;
        if (_navIndex > 0 && _navStack[_navIndex - 1].Url == url) { _navIndex--; return; }
        if (_navIndex + 1 < _navStack.Count && _navStack[_navIndex + 1].Url == url) { _navIndex++; return; }

        if (_navIndex >= 0 && _navIndex + 1 < _navStack.Count)
            _navStack.RemoveRange(_navIndex + 1, _navStack.Count - _navIndex - 1);
        _navStack.Add(new NavHistoryItem(url, title));
        if (_navStack.Count > 50) _navStack.RemoveAt(0);
        _navIndex = _navStack.Count - 1;
    }

    public List<(int Index, NavHistoryItem Item)> GetBackHistory()
    {
        var list = new List<(int, NavHistoryItem)>();
        for (int i = _navIndex - 1; i >= 0; i--) list.Add((i, _navStack[i]));
        return list;
    }

    public List<(int Index, NavHistoryItem Item)> GetForwardHistory()
    {
        var list = new List<(int, NavHistoryItem)>();
        for (int i = _navIndex + 1; i < _navStack.Count; i++) list.Add((i, _navStack[i]));
        return list;
    }

    public (List<SavedNavEntry> Entries, int Index) ExportNavHistory()
    {
        if (_navStack.Count == 0) return ([], -1);
        // Keep last 20 entries around _navIndex so session.json stays fast and compact
        int start = Math.Max(0, _navStack.Count - 20);
        var entries = _navStack
            .Skip(start)
            .Select(n => new SavedNavEntry { Url = n.Url, Title = n.Title })
            .ToList();
        int adjIdx = Math.Clamp(_navIndex - start, 0, Math.Max(0, entries.Count - 1));
        return (entries, adjIdx);
    }

    public void RestoreNavHistory(List<SavedNavEntry>? entries, int index)
    {
        if (entries == null || entries.Count == 0) return;
        _navStack.Clear();
        foreach (var e in entries)
        {
            if (!string.IsNullOrWhiteSpace(e.Url) && e.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                _navStack.Add(new NavHistoryItem(e.Url, string.IsNullOrWhiteSpace(e.Title) ? e.Url : e.Title));
        }
        if (_navStack.Count > 0)
            _navIndex = Math.Clamp(index, 0, _navStack.Count - 1);
        else
            _navIndex = -1;
    }

    public void JumpToHistoryIndex(int targetIndex)
    {
        if (targetIndex < 0 || targetIndex >= _navStack.Count) return;
        int delta = targetIndex - _navIndex;
        if (delta == 0) return;
        _pendingJumpIndex = targetIndex;
        var core = SafeCore;
        if (delta == -1 && core?.CanGoBack == true) core.GoBack();
        else if (delta == 1 && core?.CanGoForward == true) core.GoForward();
        else Navigate(_navStack[targetIndex].Url);
    }

    private const string InjectedInteractionsJs = """
        (function() {
            if (window.__aetherInit) return;
            window.__aetherInit = true;
            const post = (obj) => { try { window.chrome.webview.postMessage(JSON.stringify(obj)); } catch(e) {} };

            // 1. Floating bottom-left link hover preview
            let lastHref = '';
            document.addEventListener('mouseover', e => {
                const a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                const h = a && a.href && !a.href.startsWith('javascript:') ? a.href : '';
                if (h !== lastHref) { lastHref = h; post({ type: 'link_hover', url: h }); }
            }, true);

            // 2. Middle-click & Ctrl+Click open link in background tab (Shift = foreground) + Shift+Click Arc Peek
            document.addEventListener('click', e => {
                const a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                if (!a || !(a.href.startsWith('http://') || a.href.startsWith('https://'))) return;
                if (e.ctrlKey && e.button === 0) {
                    e.preventDefault(); e.stopPropagation();
                    post({ type: 'open_tab', url: a.href, switchTo: !!e.shiftKey });
                    return;
                }
                if ((e.shiftKey || e.altKey) && e.button === 0) {
                    e.preventDefault(); e.stopPropagation();
                    post({ type: 'peek_link', url: a.href });
                }
            }, true);
            document.addEventListener('mousedown', e => {
                if (e.button === 1) {
                    const a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                    if (a && (a.href.startsWith('http://') || a.href.startsWith('https://'))) e.preventDefault();
                }
            }, true);
            document.addEventListener('auxclick', e => {
                if (e.button !== 1) return;
                const a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                if (a && (a.href.startsWith('http://') || a.href.startsWith('https://'))) {
                    e.preventDefault(); e.stopPropagation();
                    post({ type: 'open_tab', url: a.href, switchTo: !!e.shiftKey });
                }
            }, true);

            // 3. Instant Omnibox unfocus on page click
            // (Right-click drag gestures are handled exclusively by the unified PowerSuiteService gesture engine;
            //  Mouse XButton1/XButton2 Back/Forward are handled natively by Chromium/WebView2.)
            document.addEventListener('mousedown', () => {
                post({ type: 'page_focus' });
            }, true);

            // 4. Unified Per-tab 0%-300% Volume Maximizer + 3-Band EQ (Single shared AudioContext chain!)
            let actx = null;
            const nodes = new WeakMap();
            const hooked = new WeakSet();
            const nativeVolDesc = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, 'volume');
            let curVol = 100;
            let curEq = { b: 0, m: 0, t: 0 };
            let applying = false;

            function ensureChain(el) {
                let chain = nodes.get(el);
                if (chain) return chain;
                if (!actx) actx = new (window.AudioContext || window.webkitAudioContext)();
                if (actx.state === 'suspended') actx.resume().catch(()=>{});
                const src = actx.createMediaElementSource(el);
                const low = actx.createBiquadFilter(); low.type = 'lowshelf'; low.frequency.value = 180;
                const mid = actx.createBiquadFilter(); mid.type = 'peaking'; mid.frequency.value = 1000; mid.Q.value = 1;
                const high = actx.createBiquadFilter(); high.type = 'highshelf'; high.frequency.value = 4000;
                const gain = actx.createGain();
                const comp = actx.createDynamicsCompressor();
                src.connect(low); low.connect(mid); mid.connect(high); high.connect(gain); gain.connect(comp); comp.connect(actx.destination);
                chain = { low, mid, high, gain };
                nodes.set(el, chain);
                return chain;
            }

            function setNativeVol(el, val) {
                const clamped = Math.max(0, Math.min(1, val));
                try {
                    if (nativeVolDesc && nativeVolDesc.set) nativeVolDesc.set.call(el, clamped);
                    else el.volume = clamped;
                } catch(e) {}
            }

            function collectMedia(root, out) {
                if (!root) return;
                try {
                    root.querySelectorAll('video,audio').forEach(el => out.push(el));
                    root.querySelectorAll('*').forEach(el => { if (el.shadowRoot) collectMedia(el.shadowRoot, out); });
                } catch(e) {}
            }

            function hookEl(el) {
                if (hooked.has(el)) return;
                hooked.add(el);
                const enforce = () => { if (!applying && (curVol !== 100 || curEq.b || curEq.m || curEq.t)) applyTo(el); };
                el.addEventListener('play', enforce, true);
                el.addEventListener('playing', enforce, true);
                el.addEventListener('loadeddata', enforce, true);
                el.addEventListener('volumechange', () => {
                    if (applying || curVol === 100) return;
                    const expected = curVol <= 100 ? Math.max(0, Math.min(1, curVol / 100)) : 1.0;
                    if (!nodes.has(el) && Math.abs(el.volume - expected) > 0.02) applyTo(el);
                }, true);
            }

            function applyTo(el) {
                hookEl(el);
                applying = true;
                try {
                    const needsWebAudio = curVol > 100 || curEq.b !== 0 || curEq.m !== 0 || curEq.t !== 0 || nodes.has(el);
                    if (!needsWebAudio) {
                        setNativeVol(el, Math.max(0, Math.min(1, curVol / 100)));
                    } else {
                        setNativeVol(el, 1.0);
                        try {
                            const ch = ensureChain(el);
                            if (actx.state === 'suspended') actx.resume().catch(()=>{});
                            ch.low.gain.setTargetAtTime(curEq.b, actx.currentTime, 0.02);
                            ch.mid.gain.setTargetAtTime(curEq.m, actx.currentTime, 0.02);
                            ch.high.gain.setTargetAtTime(curEq.t, actx.currentTime, 0.02);
                            ch.gain.gain.setTargetAtTime(Math.max(0, curVol / 100), actx.currentTime, 0.015);
                        } catch(e) {}
                    }
                } finally {
                    setTimeout(() => { applying = false; }, 10);
                }
            }

            function applyAll(v) {
                curVol = Math.max(0, Math.min(300, Number(v) || 0));
                const list = [];
                collectMedia(document, list);
                list.forEach(applyTo);
                if (curVol <= 100) {
                    try {
                        const mp = document.getElementById('movie_player');
                        if (mp && typeof mp.setVolume === 'function') mp.setVolume(curVol);
                    } catch(e) {}
                }
                try {
                    document.querySelectorAll('iframe').forEach(f => {
                        try { f.contentWindow && f.contentWindow.postMessage({ __aetherSetVol: curVol }, '*'); } catch(e) {}
                    });
                } catch(e) {}
            }

            window.__aetherSetVol = applyAll;
            window.__aetherSetEq = (b, m, t) => {
                curEq = { b: Number(b) || 0, m: Number(m) || 0, t: Number(t) || 0 };
                const list = [];
                collectMedia(document, list);
                list.forEach(applyTo);
            };
            window.addEventListener('message', e => {
                if (e.data && typeof e.data === 'object') {
                    if (typeof e.data.__aetherSetVol === 'number') {
                        applyAll(e.data.__aetherSetVol);
                    } else if (e.data.__aetherHlsDecrypted && window === window.top && typeof e.data.body === 'string') {
                        post({ type: 'hls_decrypted', body: e.data.body, hintUrl: e.data.hintUrl || '', pageUrl: e.data.pageUrl || '' });
                    } else if (e.data.__aetherSubDetected && window === window.top && typeof e.data.url === 'string') {
                        post({ type: 'sub_detected', url: e.data.url, label: e.data.label || '', lang: e.data.lang || '', body: e.data.body || '', pageUrl: e.data.pageUrl || '' });
                    } else if (e.data.__aetherMediaDetected && window === window.top && typeof e.data.url === 'string') {
                        post({ type: 'media_detected', url: e.data.url, ct: e.data.ct || '', pageUrl: e.data.pageUrl || '' });
                    } else if (e.data.__aetherLoginCaptured && window === window.top && typeof e.data.password === 'string') {
                        post({ type: 'login_captured', host: e.data.host || location.hostname, username: e.data.username || '', password: e.data.password });
                    }
                }
            });

            // 5. Decrypted HLS (#EXTM3U) Sniffer — captures JS-decrypted/obfuscated playlists in top-level & cross-origin player iframes
            (function() {
                const seenHls = new Set();
                function emitHls(txt, hintUrl) {
                    if (typeof txt !== 'string' || txt.length < 24 || txt.length > 2000000) return;
                    const idx = txt.indexOf('#EXTM3U');
                    if (idx < 0 || idx > 128) return;
                    if (txt.indexOf('#EXTINF') < 0 && txt.indexOf('#EXT-X-STREAM-INF') < 0) return;
                    const clean = idx > 0 ? txt.slice(idx) : txt;
                    const sig = clean.length + ':' + clean.slice(0, 140) + ':' + clean.slice(-60);
                    if (seenHls.has(sig)) return;
                    if (seenHls.size > 24) seenHls.clear();
                    seenHls.add(sig);
                    const payload = { body: clean, hintUrl: hintUrl || '', pageUrl: location.href };
                    if (window === window.top) post({ type: 'hls_decrypted', ...payload });
                    else { try { window.top.postMessage({ __aetherHlsDecrypted: true, ...payload }, '*'); } catch(e) {} }
                }

                // Hook TextDecoder.prototype.decode (catches AES/XOR/WebCrypto decrypted m3u8 bytes)
                try {
                    const origDecode = TextDecoder.prototype.decode;
                    TextDecoder.prototype.decode = function() {
                        const res = origDecode.apply(this, arguments);
                        if (typeof res === 'string' && res.length >= 24 && res.length <= 2000000) {
                            const c0 = res.charCodeAt(0);
                            if (c0 === 35 || c0 === 65279 || c0 <= 32) emitHls(res, '');
                        }
                        return res;
                    };
                } catch(e) {}

                // Hook window.atob (catches Base64-decoded m3u8 playlists)
                try {
                    const origAtob = window.atob;
                    window.atob = function(str) {
                        const res = origAtob.call(this, str);
                        if (typeof res === 'string' && res.length >= 24 && res.indexOf('#EXTM3U') >= 0) emitHls(res, '');
                        return res;
                    };
                } catch(e) {}

                // Hook URL.createObjectURL (catches Blob-wrapped decrypted m3u8 playlists)
                try {
                    const origCreateObj = URL.createObjectURL;
                    URL.createObjectURL = function(obj) {
                        try {
                            if (obj && typeof obj.text === 'function' && obj.size >= 24 && obj.size <= 2000000) {
                                const t = (obj.type || '').toLowerCase();
                                if (!t || t.includes('mpegurl') || t.includes('text') || t.includes('octet-stream')) {
                                    obj.text().then(txt => emitHls(txt, '')).catch(() => {});
                                }
                            }
                        } catch(e) {}
                        return origCreateObj.apply(this, arguments);
                    };
                } catch(e) {}

                const seenSubs = new Set();
                const fetchedSubBodies = new Set();
                const nativeFetchRef = typeof window.fetch === 'function' ? window.fetch.bind(window) : null;
                function postSubPayload(p) {
                    if (window === window.top) post({ type: 'sub_detected', ...p });
                    else { try { window.top.postMessage({ __aetherSubDetected: true, ...p }, '*'); } catch(e) {} }
                }
                function emitSub(subUrl, label, lang, bodyText) {
                    if (!subUrl || typeof subUrl !== 'string') return;
                    const trimmedSrc = subUrl.trim().replace(/\\\//g, '/');
                    if (!trimmedSrc || trimmedSrc === '#' || trimmedSrc.startsWith('data:') || trimmedSrc.startsWith('javascript:') || trimmedSrc.startsWith('about:')) return;
                    let abs = trimmedSrc;
                    try { abs = new URL(trimmedSrc, location.href).href; } catch(e) { return; }
                    if (!abs.startsWith('http://') && !abs.startsWith('https://')) return;
                    if (abs === location.href || abs.split('#')[0] === location.href.split('#')[0]) return;
                    const hasBody = typeof bodyText === 'string' && bodyText.length >= 12 && bodyText.length <= 2000000;
                    if (seenSubs.has(abs) && (!hasBody || fetchedSubBodies.has(abs))) return;
                    if (seenSubs.size > 80) seenSubs.clear();
                    seenSubs.add(abs);
                    if (hasBody) fetchedSubBodies.add(abs);
                    postSubPayload({ url: abs, label: label || '', lang: lang || '', body: hasBody ? bodyText : '', pageUrl: location.href });
                    // Proactively fetch subtitle body inside THIS exact frame (preserves iframe Origin, Referer, Cookies & Cloudflare TLS!)
                    if (!hasBody && !fetchedSubBodies.has(abs) && nativeFetchRef) {
                        fetchedSubBodies.add(abs);
                        try {
                            nativeFetchRef(abs, { credentials: 'include' })
                                .then(r => (r && r.ok) ? r.text() : '')
                                .then(txt => {
                                    if (typeof txt === 'string' && txt.length >= 12 && txt.length <= 2000000 &&
                                        !txt.trimStart().toLowerCase().startsWith('<!doctype') && !txt.trimStart().toLowerCase().startsWith('<html')) {
                                        postSubPayload({ url: abs, label: label || '', lang: lang || '', body: txt, pageUrl: location.href });
                                    }
                                }).catch(() => {});
                        } catch(e) {}
                    }
                }

                // Scan JSON / JS player configs (JWPlayer, Artplayer, Plyr, Video.js, Shaka, anime/film players) for ALL subtitle & stream URLs
                const subUrlRe = /https?:\\?\/\\?\/[^\s"'<>\\]+?\.(?:vtt|srt|ass|ssa)(?:\?[^\s"'<>\\]*)?/gi;
                const m3u8UrlRe = /https?:\\?\/\\?\/[^\s"'<>\\]+?\.(?:m3u8|mpd)(?:\?[^\s"'<>\\]*)?/gi;
                function scanTextForManifestSubs(txt) {
                    if (typeof txt !== 'string' || txt.length < 16 || txt.length > 524288) return;
                    const hasSubExt = txt.indexOf('.vtt') >= 0 || txt.indexOf('.srt') >= 0 || txt.indexOf('.ass') >= 0 || txt.indexOf('.ssa') >= 0;
                    if (hasSubExt) {
                        let m; subUrlRe.lastIndex = 0;
                        let count = 0;
                        while ((m = subUrlRe.exec(txt)) !== null && count++ < 32) {
                            const u = m[0].replace(/\\\//g, '/');
                            // Try to pick nearby "label":"..." or "lang":"..." in JSON object
                            const winStart = Math.max(0, m.index - 140);
                            const winEnd = Math.min(txt.length, m.index + m[0].length + 140);
                            const ctxSlice = txt.slice(winStart, winEnd);
                            const lblM = /"(?:label|name|title)"\s*:\s*"([^"]{1,40})"/i.exec(ctxSlice);
                            const lngM = /"(?:lang|language|srclang|code)"\s*:\s*"([^"]{2,16})"/i.exec(ctxSlice);
                            emitSub(u, lblM ? lblM[1] : '', lngM ? lngM[1] : '');
                        }
                    }
                    if (txt.indexOf('.m3u8') >= 0 || txt.indexOf('.mpd') >= 0) {
                        let m2; m3u8UrlRe.lastIndex = 0;
                        let c2 = 0;
                        while ((m2 = m3u8UrlRe.exec(txt)) !== null && c2++ < 12) {
                            const u2 = m2[0].replace(/\\\//g, '/');
                            emitMedia(u2, u2.toLowerCase().includes('.mpd') ? 'application/dash+xml' : 'application/vnd.apple.mpegurl');
                        }
                    }
                }
                function scanTracks() {
                    try {
                        document.querySelectorAll('track[src]').forEach(tr => {
                            const rawAttr = (tr.getAttribute('src') || '').trim();
                            if (!rawAttr || rawAttr === '#') return;
                            emitSub(rawAttr, tr.label || tr.getAttribute('label') || '', tr.srclang || tr.getAttribute('srclang') || '');
                        });
                    } catch(e) {}
                }
                if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scanTracks, { once: true });
                else scanTracks();
                setTimeout(scanTracks, 1800);
                setTimeout(scanTracks, 4500);
                try {
                    const tmo = new MutationObserver(() => scanTracks());
                    tmo.observe(document.documentElement || document, { childList: true, subtree: true });
                } catch(e) {}

                // Hook XMLHttpRequest (catches decrypted/sub-playlist & WebVTT/SRT/ASS XHR responses inside cross-origin iframes)
                try {
                    const origOpen = XMLHttpRequest.prototype.open;
                    const origSend = XMLHttpRequest.prototype.send;
                    XMLHttpRequest.prototype.open = function(method, url) {
                        try { this.__aetherUrl = typeof url === 'string' ? url : String(url || ''); } catch(e) {}
                        return origOpen.apply(this, arguments);
                    };
                    XMLHttpRequest.prototype.send = function() {
                        try {
                            this.addEventListener('load', () => {
                                try {
                                    if (!this.responseType || this.responseType === 'text') {
                                        const rt = this.responseText;
                                        if (typeof rt === 'string' && rt.length >= 24 && rt.length <= 2000000) {
                                            let absUrl = this.responseURL || this.__aetherUrl || '';
                                            try { absUrl = new URL(absUrl, location.href).href; } catch(e) {}
                                            const c0 = rt.charCodeAt(0);
                                            if (c0 === 35 || c0 === 65279 || c0 <= 32) {
                                                emitHls(rt, absUrl);
                                            }
                                            if (rt.indexOf('<MPD') >= 0 && rt.indexOf('<MPD') < 256) {
                                                emitMedia(absUrl, 'application/dash+xml');
                                            }
                                            const head = rt.slice(0, 96).trimStart();
                                            const headLower = head.toLowerCase();
                                            const looksHtml = headLower.startsWith('<!doctype') || headLower.startsWith('<html') || headLower.startsWith('<head') || headLower.startsWith('<body');
                                            if (!looksHtml && (head.startsWith('WEBVTT') || head.startsWith('[Script Info]') ||
                                                /\.(vtt|srt|ass|ssa)(\?|$)/i.test(absUrl))) {
                                                emitSub(absUrl, '', '', rt);
                                            }
                                            if (head.startsWith('{') || head.startsWith('[')) {
                                                scanTextForManifestSubs(rt);
                                            }
                                        }
                                    }
                                } catch(e) {}
                            });
                        } catch(e) {}
                        return origSend.apply(this, arguments);
                    };
                } catch(e) {}

                // Emit direct <video>/<source>/DASH/HLS URLs from top-level and cross-origin player iframes
                const seenMedia = new Set();
                function emitMedia(rawUrl, ct) {
                    if (!rawUrl || typeof rawUrl !== 'string') return;
                    const tr = rawUrl.trim();
                    if (!tr || tr.startsWith('blob:') || tr.startsWith('data:') || tr.startsWith('javascript:')) return;
                    let abs = tr;
                    try { abs = new URL(tr, location.href).href; } catch(e) { return; }
                    if (!abs.startsWith('http://') && !abs.startsWith('https://')) return;
                    if (seenMedia.has(abs)) return;
                    if (seenMedia.size > 60) seenMedia.clear();
                    seenMedia.add(abs);
                    const p = { url: abs, ct: ct || '', pageUrl: location.href };
                    if (window === window.top) post({ type: 'media_detected', ...p });
                    else { try { window.top.postMessage({ __aetherMediaDetected: true, ...p }, '*'); } catch(e) {} }
                }

                // Hook window.fetch (catches modern hls.js / dash.js / Shaka / JWPlayer / Artplayer streams & subtitles!)
                try {
                    const origFetch = window.fetch;
                    if (typeof origFetch === 'function') {
                        window.fetch = function(input, init) {
                            const reqUrl = typeof input === 'string' ? input : (input && input.url ? String(input.url) : '');
                            const p = origFetch.apply(this, arguments);
                            try {
                                p.then(resp => {
                                    try {
                                        if (!resp || !resp.ok) return;
                                        const finalUrl = resp.url || reqUrl || '';
                                        const ct = (resp.headers && resp.headers.get ? (resp.headers.get('content-type') || '') : '').toLowerCase();
                                        const isHlsLike = ct.includes('mpegurl') || /\.m3u8(\?|$)/i.test(finalUrl) || /\/hls\/.*(master|playlist|index)/i.test(finalUrl);
                                        const isDashLike = ct.includes('dash+xml') || /\.mpd(\?|$)/i.test(finalUrl);
                                        const isSubLike = ct.includes('vtt') || ct.includes('subrip') || /\.(vtt|srt|ass|ssa)(\?|$)/i.test(finalUrl);
                                        const isJsonLike = ct.includes('json') || ct.includes('javascript');
                                        if (isHlsLike || isDashLike || isSubLike) {
                                            if (isDashLike) emitMedia(finalUrl, 'application/dash+xml');
                                            if (isSubLike) {
                                                resp.clone().text().then(txt => emitSub(finalUrl, '', '', txt)).catch(() => emitSub(finalUrl, '', ''));
                                            }
                                            if (isHlsLike) {
                                                emitMedia(finalUrl, 'application/vnd.apple.mpegurl');
                                                resp.clone().text().then(txt => emitHls(txt, finalUrl)).catch(() => {});
                                            }
                                        } else if (isJsonLike) {
                                            resp.clone().text().then(txt => scanTextForManifestSubs(txt)).catch(() => {});
                                        }
                                    } catch(e) {}
                                }).catch(() => {});
                            } catch(e) {}
                            return p;
                        };
                    }
                } catch(e) {}

                // Live DOM <video>/<source>/<audio> scanner (also catches embed players inside cross-origin iframes)
                function scanDomMedia() {
                    try {
                        document.querySelectorAll('video, audio').forEach(el => {
                            const s = el.currentSrc || el.src || el.getAttribute('src') || '';
                            if (s && s.startsWith('http')) emitMedia(s, el.tagName === 'AUDIO' ? 'audio/mpeg' : 'video/mp4');
                            el.querySelectorAll('source[src]').forEach(srcEl => {
                                const ss = srcEl.src || srcEl.getAttribute('src') || '';
                                if (ss && ss.startsWith('http')) emitMedia(ss, srcEl.type || (el.tagName === 'AUDIO' ? 'audio/mpeg' : 'video/mp4'));
                            });
                        });
                    } catch(e) {}
                }
                if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scanDomMedia, { once: true });
                else scanDomMedia();
                setTimeout(scanDomMedia, 1500);
                setTimeout(scanDomMedia, 4000);
                try {
                    const mmo = new MutationObserver(() => scanDomMedia());
                    mmo.observe(document.documentElement || document, { childList: true, subtree: true, attributes: true, attributeFilter: ['src'] });
                } catch(e) {}
            })();
            try {
                const mo = new MutationObserver(() => {
                    if (curVol !== 100) {
                        const list = [];
                        collectMedia(document, list);
                        list.forEach(el => { if (!hooked.has(el)) applyTo(el); });
                    }
                });
                mo.observe(document.documentElement || document, { childList: true, subtree: true });
            } catch(e) {}

            // 5b. Lightweight Video/Player Frame Bounds Tracker (top-level only, event-driven, zero polling!)
            if (window === window.top) (function() {
                let lastKey = '';
                let timer = 0;
                let raf = 0;
                function measure() {
                    raf = 0;
                    try {
                        if (document.hidden || document.fullscreenElement) {
                            emit(false, 0, 0, 0, 0);
                            return;
                        }
                        const vw = window.innerWidth || 0;
                        const vh = window.innerHeight || 0;
                        let best = null;
                        let bestArea = 0;
                        const els = document.querySelectorAll('video, iframe');
                        for (let i = 0; i < els.length; i++) {
                            const el = els[i];
                            const isIframe = el.tagName === 'IFRAME';
                            if (isIframe) {
                                const src = (el.getAttribute('src') || '').toLowerCase();
                                if (!src || src.startsWith('about:') || src.includes('doubleclick') || src.includes('googlesyndication') || src.includes('recaptcha') || src.includes('captcha') || src.includes('chat')) continue;
                            }
                            const r = el.getBoundingClientRect();
                            if (r.width < (isIframe ? 320 : 220) || r.height < (isIframe ? 180 : 120)) continue;
                            if (r.bottom <= 40 || r.top >= vh - 40 || r.right <= 40 || r.left >= vw - 40) continue;
                            const visW = Math.min(r.right, vw) - Math.max(r.left, 0);
                            const visH = Math.min(r.bottom, vh) - Math.max(r.top, 0);
                            const area = visW * visH * (isIframe ? 0.6 : 1.0);
                            if (area > bestArea) { bestArea = area; best = r; }
                        }
                        if (best && bestArea > 20000) emit(true, best.left, best.top, best.right, best.bottom);
                        else emit(false, 0, 0, 0, 0);
                    } catch(e) {}
                }
                function emit(v, l, t, r, b) {
                    const rl = Math.round(l / 4) * 4, rt = Math.round(t / 4) * 4, rr = Math.round(r / 4) * 4, rb = Math.round(b / 4) * 4;
                    const key = v ? `1|${rl}|${rt}|${rr}|${rb}` : '0';
                    if (key === lastKey) return;
                    lastKey = key;
                    post({ type: 'video_rect', v, l: rl, t: rt, r: rr, b: rb });
                }
                function schedule(delay) {
                    if (timer) return;
                    timer = setTimeout(() => { timer = 0; if (!raf) raf = requestAnimationFrame(measure); }, delay);
                }
                window.addEventListener('scroll', () => schedule(60), { passive: true, capture: true });
                window.addEventListener('resize', () => schedule(80), { passive: true });
                document.addEventListener('fullscreenchange', () => schedule(30), { passive: true });
                document.addEventListener('visibilitychange', () => schedule(50), { passive: true });
                document.addEventListener('yt-navigate-finish', () => schedule(250), { passive: true });
                if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => schedule(300), { once: true });
                else schedule(300);
                setTimeout(() => schedule(100), 1500);
                try {
                    const vmo = new MutationObserver(() => schedule(220));
                    vmo.observe(document.documentElement || document, { childList: true, subtree: true });
                } catch(e) {}
            })();

            // 6. Optional Password-Save Detector (NO autofill — only offers saving to Password Vault after manual login)
            (function() {
                let lastSentKey = '';
                let lastSentAt = 0;
                function isVisible(el) {
                    if (!el) return false;
                    const r = el.getBoundingClientRect();
                    return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden';
                }
                function findUserNear(pwInput) {
                    const scope = pwInput.form || pwInput.closest('div,section,main,body') || document;
                    const cands = Array.from(scope.querySelectorAll('input')).filter(i => {
                        if (i === pwInput || i.disabled || !isVisible(i)) return false;
                        const t = (i.type || 'text').toLowerCase();
                        return t === 'email' || t === 'text' || t === 'tel';
                    });
                    const preferred = cands.find(i => /mail|user|login|account|id|nick|phone/i.test((i.name || '') + ' ' + (i.id || '') + ' ' + (i.autocomplete || '') + ' ' + (i.placeholder || '')) && i.value.trim().length > 0);
                    if (preferred) return preferred.value.trim();
                    const nonEmpty = cands.filter(i => i.value.trim().length > 0);
                    return nonEmpty.length > 0 ? nonEmpty[nonEmpty.length - 1].value.trim() : '';
                }
                function emitLogin(pwInput) {
                    try {
                        if (!pwInput || !pwInput.value || pwInput.value.length < 3) return;
                        if (!location.protocol.startsWith('http')) return;
                        const host = (location.hostname || '').replace(/^www\./i, '');
                        if (!host) return;
                        const user = findUserNear(pwInput);
                        const pass = pwInput.value;
                        const key = host + '|' + user + '|' + pass.length;
                        const now = Date.now();
                        if (key === lastSentKey && now - lastSentAt < 4000) return;
                        lastSentKey = key; lastSentAt = now;
                        const payload = { host, username: user, password: pass };
                        if (window === window.top) post({ type: 'login_captured', ...payload });
                        else { try { window.top.postMessage({ __aetherLoginCaptured: true, ...payload }, '*'); } catch(e) {} }
                    } catch(e) {}
                }
                function checkActivePasswords() {
                    const pws = Array.from(document.querySelectorAll('input[type="password"]')).filter(i => i.value && i.value.length >= 3 && isVisible(i));
                    if (pws.length > 0) emitLogin(pws[pws.length - 1]);
                }
                document.addEventListener('submit', e => {
                    const form = e.target;
                    if (!form || !form.querySelector) return;
                    const pw = form.querySelector('input[type="password"]');
                    if (pw && pw.value && pw.value.length >= 3) emitLogin(pw);
                }, true);
                document.addEventListener('keydown', e => {
                    if (e.key === 'Enter' && e.target && e.target.tagName === 'INPUT' && (e.target.type || '').toLowerCase() === 'password') {
                        emitLogin(e.target);
                    }
                }, true);
                document.addEventListener('click', e => {
                    const btn = e.target && e.target.closest ? e.target.closest('button,input[type="submit"],[role="button"]') : null;
                    if (!btn) return;
                    const t = ((btn.type || '') + ' ' + (btn.textContent || '') + ' ' + (btn.value || '')).toLowerCase();
                    if (t.includes('submit') || /giriş|oturum|login|sign\s*in|log\s*in|continue|devam|next|submit/i.test(t)) {
                        checkActivePasswords();
                    }
                }, true);
            })();
        })();
        """;

    private const string SpeedreaderJs = """
        (function() {
            const ex = document.getElementById('__aether_sr');
            if (ex) { ex.remove(); document.documentElement.style.overflow = ''; return; }
            const title = (document.querySelector('h1')?.innerText || document.title || '').trim();
            const root = document.querySelector('article,main,[role="main"],.post-content,.article-body') || document.body;
            const els = Array.from(root.querySelectorAll('h1,h2,h3,p,blockquote,pre')).filter(e => !e.closest('nav,header,footer,aside'));
            if (!els.length) return;
            const ov = document.createElement('div'); ov.id = '__aether_sr';
            ov.style.cssText = 'position:fixed;inset:0;z-index:2147483647;background:#12141a;color:#e6e8f0;overflow-y:auto;padding:48px 24px 96px;font-family:Georgia,"Segoe UI",serif;line-height:1.78;';
            const w = document.createElement('div'); w.style.cssText = 'max-width:740px;margin:0 auto;';
            const bar = document.createElement('div'); bar.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:24px;padding-bottom:12px;border-bottom:1px solid #323648;font-family:"Segoe UI",sans-serif;';
            bar.innerHTML = '<span style="color:#c084fc;font-weight:700;font-size:13px;">▤ Aether Speedreader</span>';
            const cb = document.createElement('button'); cb.textContent = '✕ Orijinal Sayfa (Alt+R)';
            cb.style.cssText = 'background:#262936;color:#fff;border:1px solid #323648;border-radius:8px;padding:6px 12px;cursor:pointer;';
            cb.onclick = () => { ov.remove(); document.documentElement.style.overflow = ''; };
            bar.appendChild(cb); w.appendChild(bar);
            if (title) { const h = document.createElement('h1'); h.textContent = title; h.style.cssText = 'font-size:28px;color:#fff;font-family:"Segoe UI",sans-serif;margin:0 0 22px;'; w.appendChild(h); }
            for (const el of els) {
                const txt = (el.innerText || '').trim(); if (txt.length < 20 && el.tagName === 'P') continue;
                const p = document.createElement(el.tagName === 'H1' ? 'h2' : el.tagName.toLowerCase());
                p.textContent = txt; p.style.cssText = el.tagName.startsWith('H') ? 'color:#fff;font-family:"Segoe UI",sans-serif;margin:24px 0 10px;' : 'font-size:18px;margin:0 0 16px;';
                w.appendChild(p);
            }
            ov.appendChild(w); document.documentElement.style.overflow = 'hidden'; document.body.appendChild(ov);
        })();
        """;

    public void RefreshSelectionMiniToolbarLanguage()
    {
        if (!App.Settings.Data.SelectionMiniToolbar || IsSleeping) return;
        var core = SafeCore;
        if (core == null) return;
        try { _ = core.ExecuteScriptAsync(BuildSelectionMiniToolbarJs()); } catch { }
    }

    private static string BuildSelectionMiniToolbarJs()
    {
        var lblTr = LocalizationService.T("sel.translate");
        var lblSearch = LocalizationService.T("sel.search");
        var lblCopy = LocalizationService.T("sel.copy");
        var lblCopied = LocalizationService.T("sel.copied");
        var lblNote = LocalizationService.T("sel.note");
        var lblHighlight = LocalizationService.T("sel.highlight");
        var lblRead = LocalizationService.T("sel.speak");
        var lblOpenUrl = LocalizationService.T("sel.open");
        var jLabels = JsonSerializer.Serialize(new
        {
            translate = lblTr,
            search = lblSearch,
            copy = lblCopy,
            copied = lblCopied,
            note = lblNote,
            highlight = lblHighlight,
            read = lblRead,
            open_link = lblOpenUrl
        });

        return $$"""
        (function(){
          const labels = {{jLabels}};
          window.__aetherSelLabels = labels;
          const existing = document.getElementById('__aether_sel_bar');
          if (existing) {
            existing.querySelectorAll('button[data-act]').forEach(b => {
              const k = b.getAttribute('data-act');
              const sp = b.querySelector('.__asb_lbl');
              if (k && labels[k] && sp) sp.textContent = labels[k];
            });
            return;
          }
          if (window.__aetherSelBar) return;
          window.__aetherSelBar = true;

          const bar = document.createElement('div');
          bar.id = '__aether_sel_bar';
          bar.style.cssText = 'position:fixed;z-index:2147483647;display:none;align-items:center;gap:2px;padding:4px 6px;background:rgba(16,20,30,.92);backdrop-filter:blur(14px);-webkit-backdrop-filter:blur(14px);border:1px solid rgba(148,163,184,.24);border-radius:11px;box-shadow:0 12px 32px rgba(0,0,0,.52),0 0 0 1px rgba(255,255,255,.04) inset;font-family:"Segoe UI",system-ui,sans-serif;font-size:12px;opacity:0;transform:translateY(4px) scale(.97);transition:opacity .13s ease,transform .13s ease;user-select:none;';

          const postAct = (act, txt) => {
            if (window.chrome && window.chrome.webview)
              window.chrome.webview.postMessage(JSON.stringify({ type: 'selection_action', action: act, text: txt }));
          };

          const mkSep = () => {
            const s = document.createElement('span');
            s.style.cssText = 'width:1px;height:15px;background:rgba(148,163,184,.2);margin:0 2px;flex-shrink:0;';
            return s;
          };

          const mkBtn = (icon, act, accent) => {
            const b = document.createElement('button');
            b.type = 'button';
            b.setAttribute('data-act', act);
            b.style.cssText = 'display:inline-flex;align-items:center;gap:5px;background:transparent;color:' + (accent || '#E2E8F0') + ';border:none;border-radius:7px;padding:5px 8px;cursor:pointer;font-size:11.5px;font-weight:500;line-height:1;transition:background .12s,color .12s;white-space:nowrap;';
            const ic = document.createElement('span');
            ic.textContent = icon;
            ic.style.cssText = 'font-size:12px;opacity:.92;';
            const sp = document.createElement('span');
            sp.className = '__asb_lbl';
            sp.textContent = (window.__aetherSelLabels && window.__aetherSelLabels[act]) || act;
            b.append(ic, sp);
            b.onmouseenter = () => b.style.background = 'rgba(148,163,184,.16)';
            b.onmouseleave = () => b.style.background = 'transparent';
            b.onmousedown = e => {
              e.preventDefault(); e.stopPropagation();
              const sel = window.getSelection();
              const txt = (sel?.toString() || '').trim();
              if (!txt) { hide(); return; }
              if (act === 'copy') {
                navigator.clipboard?.writeText(txt).catch(()=>{});
                const old = sp.textContent;
                sp.textContent = '✓ ' + ((window.__aetherSelLabels && window.__aetherSelLabels.copied) || 'Copied');
                b.style.color = '#34D399';
                setTimeout(() => { sp.textContent = old; b.style.color = accent || '#E2E8F0'; hide(); }, 520);
                return;
              }
              if (act === 'highlight') {
                try {
                  if (sel && sel.rangeCount > 0) {
                    const range = sel.getRangeAt(0);
                    const mark = document.createElement('mark');
                    mark.style.cssText = 'background:rgba(250,204,21,.34);color:inherit;border-radius:3px;padding:0 2px;';
                    range.surroundContents(mark);
                  }
                } catch(_) {}
                hide();
                return;
              }
              if (act === 'read') {
                try {
                  if (window.speechSynthesis) {
                    if (window.speechSynthesis.speaking) { window.speechSynthesis.cancel(); }
                    else { window.speechSynthesis.speak(new SpeechSynthesisUtterance(txt)); }
                  }
                } catch(_) {}
                hide();
                return;
              }
              if (act === 'math') {
                const ans = b.getAttribute('data-math') || '';
                if (ans) navigator.clipboard?.writeText(ans).catch(()=>{});
                const old = sp.textContent;
                sp.textContent = '✓ ' + ans;
                setTimeout(() => { sp.textContent = old; hide(); }, 600);
                return;
              }
              hide();
              postAct(act, txt);
            };
            return b;
          };

          const btnLink = mkBtn('↗', 'open_link', '#7DD3FC');
          btnLink.style.display = 'none';
          const btnMath = mkBtn('=', 'math', '#34D399');
          btnMath.style.display = 'none';
          const dynSep = mkSep();
          dynSep.style.display = 'none';

          bar.append(
            btnLink, btnMath, dynSep,
            mkBtn('◎', 'translate'),
            mkBtn('⌕', 'search'),
            mkBtn('⎘', 'copy'),
            mkSep(),
            mkBtn('✎', 'note'),
            mkBtn('✦', 'highlight', '#FDE047'),
            mkBtn('♫', 'read')
          );
          document.documentElement.appendChild(bar);

          const tryEvalMath = (t) => {
            if (t.length < 3 || t.length > 48) return null;
            const norm = t.replace(/,/g, '.').replace(/×/g, '*').replace(/÷/g, '/').trim();
            if (!/^[0-9.\s+\-*/()%]+$/.test(norm) || !/[+\-*/%]/.test(norm)) return null;
            try {
              const val = Function('"use strict";return (' + norm + ')')();
              if (typeof val === 'number' && isFinite(val)) {
                return Number.isInteger(val) ? String(val) : String(Number(val.toFixed(4)));
              }
            } catch(_) {}
            return null;
          };

          const looksLikeUrl = (t) => {
            if (t.length > 260 || /\s/.test(t)) return false;
            return /^https?:\/\/\S+\.\S+/i.test(t) || /^[a-z0-9-]+(\.[a-z0-9-]+)+\.[a-z]{2,}(\/\S*)?$/i.test(t);
          };

          const hide = () => {
            bar.style.opacity = '0';
            bar.style.transform = 'translateY(4px) scale(.97)';
            setTimeout(() => { if (bar.style.opacity === '0') bar.style.display = 'none'; }, 130);
          };

          document.addEventListener('mouseup', () => {
            setTimeout(() => {
              const ae = document.activeElement;
              if (ae && ae.tagName === 'INPUT' && ae.type === 'password') { hide(); return; }
              const sel = window.getSelection();
              const txt = (sel?.toString() || '').trim();
              if (!txt || txt.length < 2 || txt.length > 1500 || !sel.rangeCount) { hide(); return; }
              const rect = sel.getRangeAt(0).getBoundingClientRect();
              if (!rect || (rect.width === 0 && rect.height === 0)) { hide(); return; }

              // Context-aware smart pills (URL or Math expression)
              const isUrl = looksLikeUrl(txt);
              const mathAns = !isUrl ? tryEvalMath(txt) : null;
              btnLink.style.display = isUrl ? 'inline-flex' : 'none';
              if (mathAns) {
                btnMath.setAttribute('data-math', mathAns);
                const sp = btnMath.querySelector('.__asb_lbl');
                if (sp) sp.textContent = mathAns;
                btnMath.style.display = 'inline-flex';
              } else {
                btnMath.style.display = 'none';
              }
              dynSep.style.display = (isUrl || mathAns) ? 'inline-block' : 'none';

              bar.style.display = 'flex';
              const bw = bar.offsetWidth || 320;
              const bh = bar.offsetHeight || 36;
              const left = Math.max(8, Math.min(window.innerWidth - bw - 8, rect.left + rect.width / 2 - bw / 2));
              const placeBelow = rect.top < bh + 16;
              const top = placeBelow
                ? Math.min(window.innerHeight - bh - 8, rect.bottom + 8)
                : Math.max(8, rect.top - bh - 10);
              bar.style.left = left + 'px';
              bar.style.top = top + 'px';
              requestAnimationFrame(() => {
                bar.style.opacity = '1';
                bar.style.transform = 'translateY(0) scale(1)';
              });
            }, 30);
          });
          document.addEventListener('mousedown', e => { if (!bar.contains(e.target)) hide(); });
          document.addEventListener('keydown', e => { if (e.key === 'Escape') hide(); });
          document.addEventListener('scroll', hide, true);
        })();
        """;
    }

    private const string HoverZoomJs = """
        (function(){
          if (window.__aetherHoverZoom) return;
          window.__aetherHoverZoom = true;
          const box = document.createElement('div');
          box.style.cssText = 'position:fixed;z-index:2147483646;display:none;pointer-events:none;background:#0e1014;border:1px solid #334155;border-radius:10px;padding:4px;box-shadow:0 16px 42px rgba(0,0,0,.65);';
          const img = document.createElement('img');
          img.style.cssText = 'display:block;max-width:58vw;max-height:74vh;border-radius:7px;object-fit:contain;';
          box.appendChild(img);
          document.documentElement.appendChild(box);
          let timer = null;
          const hide = () => { clearTimeout(timer); box.style.display = 'none'; };
          const pos = e => {
            const bw = box.offsetWidth || 320, bh = box.offsetHeight || 240;
            let x = e.clientX + 18, y = e.clientY + 18;
            if (x + bw > window.innerWidth - 10) x = Math.max(10, e.clientX - bw - 18);
            if (y + bh > window.innerHeight - 10) y = Math.max(10, window.innerHeight - bh - 10);
            box.style.left = x + 'px'; box.style.top = y + 'px';
          };
          document.addEventListener('mouseover', e => {
            const el = e.target;
            if (!el || el.tagName !== 'IMG') return;
            const r = el.getBoundingClientRect();
            if (r.width < 36 || r.height < 36 || r.width > window.innerWidth * 0.55) return;
            const src = el.currentSrc || el.src;
            if (!src || src.startsWith('data:image/svg')) return;
            clearTimeout(timer);
            timer = setTimeout(() => {
              img.src = src;
              box.style.display = 'block';
              pos(e);
            }, 280);
          });
          document.addEventListener('mousemove', e => { if (box.style.display === 'block') pos(e); });
          document.addEventListener('mouseout', e => { if (e.target && e.target.tagName === 'IMG') hide(); });
          document.addEventListener('scroll', hide, true);
        })();
        """;
}
