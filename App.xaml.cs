using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using AetherV2.Core;
using AetherV2.UI;

namespace AetherV2;

public partial class App : Application
{
    public static SettingsService Settings { get; private set; } = null!;
    public static HistoryService History { get; private set; } = null!;
    public static FaviconService Favicons { get; private set; } = null!;
    public static VaultAndDataService Vault { get; private set; } = null!;
    public static ActivityLogService ActivityLog { get; private set; } = null!;
    public static ClipboardHistoryService ClipboardHistory { get; private set; } = null!;
    public static List<MainWindow> OpenWindows { get; } = [];

    private const string PipeName = "AetherV2_SingleInstance_Pipe";
    private CancellationTokenSource? _pipeCts;
    private static readonly object CrashLogLock = new();
    private const long MaxCrashLogBytes = 512 * 1024;
    private static readonly ConditionalWeakTable<Window, object> HookedWindows = new();

    public static void LogError(string context, Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherV2", "profile_data");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            lock (CrashLogLock)
            {
                if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxCrashLogBytes)
                {
                    try { File.Move(logPath, Path.Combine(dir, "crash.old.log"), overwrite: true); } catch { }
                }
                File.AppendAllText(logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{context}] {ex}\n{new string('-', 60)}\n");
            }
            ActivityLog?.Log("ERR", "ERROR", $"[{context}] {ex.Message}");
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogError("DomainUnhandled", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("UnobservedTask", args.Exception);
            args.SetObserved();
        };

        Win11Dwm.SetAppUserModelId("Aether.Browser.2");

        // Automatically apply native Windows 11 dark titlebar, rounded corners & safe owner focus restoration on close
        // (Fixes WPF + WebView2 Z-order bug where closing any child window sends MainWindow behind other apps!)
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is not Window w) return;
                Win11Dwm.ApplyDarkTitleBar(w);
                if (HookedWindows.TryGetValue(w, out object? _)) return;
                HookedWindows.Add(w, new object());
                w.Closing += (sender, _) =>
                {
                    if (sender is not Window closingWin) return;
                    if (closingWin is CommandPaletteWindow cp && cp.ClosedByDeactivate) return;
                    var owner = closingWin.Owner;
                    if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized)
                    {
                        try { owner.Activate(); } catch { }
                    }
                };
            }));

        string? cliUrl = null;
        string? cliBookPath = null;
        bool launchStandaloneReader = false;
        foreach (var arg in e.Args)
        {
            if (arg.Equals("--reader", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--book-reader", StringComparison.OrdinalIgnoreCase))
            {
                launchStandaloneReader = true;
                continue;
            }
            if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                cliUrl = arg;
                break;
            }
            if ((arg.EndsWith(".cbz", StringComparison.OrdinalIgnoreCase) ||
                 arg.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                 arg.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                 arg.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) ||
                 (launchStandaloneReader && arg.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))) &&
                File.Exists(arg))
            {
                cliBookPath = Path.GetFullPath(arg);
                launchStandaloneReader = true;
                break;
            }
            if (launchStandaloneReader && Directory.Exists(arg))
            {
                cliBookPath = Path.GetFullPath(arg);
                break;
            }
            if ((arg.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                 arg.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
                 arg.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) &&
                File.Exists(arg))
            {
                cliUrl = new Uri(Path.GetFullPath(arg)).AbsoluteUri;
                break;
            }
        }

        if (!string.IsNullOrEmpty(cliUrl) && TryForwardUrlToRunningInstance(cliUrl))
        {
            Shutdown(0);
            return;
        }

        Settings = new SettingsService();
        Win11Dwm.ApplyWindowsGpuPreference(Settings.Data.GpuPreference);
        ActivityLog = new ActivityLogService(Settings.ProfileDir);
        History = new HistoryService(Settings.HistoryDbPath);
        Favicons = new FaviconService(Settings.FaviconCacheDir);
        Vault = new VaultAndDataService(Settings.ProfileDir);
        ClipboardHistory = new ClipboardHistoryService(Settings.ProfileDir);

        // Parse 140k+ uBlock filter rules on a background thread so MainWindow renders instantaneously!
        var filtersDir = Path.Combine(Settings.ProfileDir, "ublock_filters");
        _ = Task.Run(() =>
        {
            try
            {
                ShieldsService.Initialize(filtersDir);
                ActivityLog.Log("SYS", "SUCCESS", $"Aether v2 kalkan kuralları yüklendi ({ShieldsService.TotalRulesCount:N0} kural).");
            }
            catch (Exception ex) { LogError("ShieldsService.Init", ex); }
        });

        if (string.Equals(Settings.Data.GpuPreference, "no_gpu", StringComparison.OrdinalIgnoreCase))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        var startupMode = Settings.GetActiveBrowserMode();
        var startupTheme = (startupMode != null && SettingsService.ThemeExists(startupMode.Theme))
            ? startupMode.Theme
            : Settings.Data.Theme;
        ApplyTheme(startupTheme);

        if (launchStandaloneReader || !string.IsNullOrEmpty(cliBookPath))
        {
            var reader = new UI.BookReaderV2Window(cliBookPath);
            reader.Show();
            return;
        }

        StartIpcListener();

        var win = new MainWindow(initialUrl: cliUrl, isPrivate: false);
        win.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        base.OnExit(e);
    }

    public static void ApplyTheme(string themeName)
    {
        var t = SettingsService.GetTheme(themeName);
        var customAccent = Settings?.Data.CustomAccent ?? "";
        var a1 = string.IsNullOrWhiteSpace(customAccent) ? t.Accent1 : customAccent;
        var ab = string.IsNullOrWhiteSpace(customAccent) ? t.AccentBright : customAccent;

        static SolidColorBrush Frozen(string hex, string fallback = "#0E1014")
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(hex); }
            catch { c = (Color)ColorConverter.ConvertFromString(fallback); }
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        var res = Current.Resources;
        res["BgBrush"] = Frozen(t.Bg);
        res["SurfaceBrush"] = Frozen(t.Surface);
        res["CardBrush"] = Frozen(t.Card);
        res["LineBrush"] = Frozen(t.Border);
        res["Accent1Brush"] = Frozen(a1);
        res["Accent2Brush"] = Frozen(t.Accent2);
        res["AccentBrightBrush"] = Frozen(ab);
        res["HighlightBrush"] = Frozen(t.Highlight);

        foreach (var w in OpenWindows)
        {
            w.ApplyAestheticPreferences();
            w.ApplyEffectiveThemeForActiveTab(force: true);
        }
    }

    private static bool TryForwardUrlToRunningInstance(string url)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(250);
            var bytes = Encoding.UTF8.GetBytes(url);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch { return false; }
    }

    private void StartIpcListener()
    {
        _pipeCts = new CancellationTokenSource();
        var ct = _pipeCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var url = (await reader.ReadToEndAsync(ct)).Trim();
                    if (!string.IsNullOrEmpty(url))
                    {
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            var target = OpenWindows.FirstOrDefault(w => !w.IsPrivate) ?? OpenWindows.FirstOrDefault();
                            if (target != null)
                            {
                                target.AddNewTab(url, switchTo: true);
                                if (target.WindowState == WindowState.Minimized)
                                    target.WindowState = WindowState.Normal;
                                target.Activate();
                            }
                        });
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(250, ct); }
            }
        }, ct);
    }
}
