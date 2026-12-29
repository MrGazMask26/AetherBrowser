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

    /// <summary>
    /// Hidden helper windows (Ctrl+Tab HUD, previews, log window) would otherwise keep the process alive
    /// as a windowless "ghost" that locks Aether.exe/Aether.dll and breaks in-place updates.
    /// Shuts the app down once no browser window and no other visible window remains.
    /// </summary>
    public static void ShutdownIfNoVisibleWindows(System.Windows.Window? closing = null)
    {
        try
        {
            var app = Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (OpenWindows.Count > 0) return;
                bool anyVisible = app.Windows.OfType<System.Windows.Window>()
                    .Any(w => !ReferenceEquals(w, closing) && w.IsVisible);
                if (!anyVisible) app.Shutdown();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch { }
    }

    private static string GetPipeName() => $"AetherV2_SingleInstance_Pipe_{PowerSuiteService.ActiveProfileName}";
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

        Win11Dwm.SetAppUserModelId(Win11Dwm.AppId);
        Win11Dwm.EnsureTaskbarAppRegistration();
        ConfigureTaskbarJumpList();

        // Automatically apply native Windows 11 dark titlebar, rounded corners & safe owner focus restoration on close
        // (Fixes WPF + WebView2 Z-order bug where closing any child window sends MainWindow behind other apps!)
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is not Window w) return;
                Win11Dwm.ApplyDarkTitleBar(w);
                var iconFile = (w is BookReaderV2Window || w is FolioChangelogWindow)
                    ? Path.Combine(AppContext.BaseDirectory, "Assets", "folio_icon.ico")
                    : null;
                Win11Dwm.ApplyWindowIconFromIco(w, iconFile);
                if (HookedWindows.TryGetValue(w, out object? _)) return;
                HookedWindows.Add(w, new object());
                w.Closing += (sender, _) =>
                {
                    if (sender is not Window closingWin) return;
                    if (closingWin is CommandPaletteWindow cp && cp.ClosedByDeactivate) return;
                    if (closingWin is TabSwitcherWindow) return;
                    var owner = closingWin.Owner;
                    if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized &&
                        (closingWin.IsActive || Win11Dwm.IsWindowForeground(closingWin) || Win11Dwm.IsWindowForeground(owner)))
                    {
                        try { owner.Activate(); } catch { }
                    }
                };
            }));

        string? cliUrl = null;
        string? cliBookPath = null;
        string? cliAction = null;
        string? cliAppUrl = null;
        string? cliAppTitle = null;
        bool launchStandaloneReader = false;
        bool startPrivate = false;
        var positionalArgs = new List<string>();
        foreach (var arg in e.Args)
        {
            if (arg.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
            {
                var p = arg[10..].Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(p)) PowerSuiteService.ActiveProfileName = p;
                continue;
            }
            if (arg.StartsWith("--app=", StringComparison.OrdinalIgnoreCase))
            {
                cliAppUrl = arg[6..].Trim().Trim('"');
                continue;
            }
            if (arg.StartsWith("--app-title=", StringComparison.OrdinalIgnoreCase))
            {
                cliAppTitle = arg[12..].Trim().Trim('"');
                continue;
            }
            if (arg.Equals("--reader", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--book-reader", StringComparison.OrdinalIgnoreCase))
            {
                launchStandaloneReader = true;
                continue;
            }
            if (arg.Equals("--new-tab", StringComparison.OrdinalIgnoreCase))
            {
                cliAction = "__NEW_TAB__";
                continue;
            }
            if (arg.Equals("--new-window", StringComparison.OrdinalIgnoreCase))
            {
                cliAction = "__NEW_WINDOW__";
                continue;
            }
            if (arg.Equals("--incognito", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--private", StringComparison.OrdinalIgnoreCase))
            {
                cliAction = "__INCOGNITO__";
                startPrivate = true;
                continue;
            }
            if (arg.Equals("--ai", StringComparison.OrdinalIgnoreCase))
            {
                cliAction = "__AI__";
                continue;
            }
            if (arg.Equals("--settings", StringComparison.OrdinalIgnoreCase))
            {
                cliAction = "__SETTINGS__";
                continue;
            }
            positionalArgs.Add(arg);
        }

        foreach (var arg in positionalArgs)
        {
            if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith("aether://", StringComparison.OrdinalIgnoreCase))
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

        if (!launchStandaloneReader && string.IsNullOrEmpty(cliBookPath) && string.IsNullOrEmpty(cliAppUrl))
        {
            string forwardPayload = !string.IsNullOrEmpty(cliAction)
                ? cliAction
                : (!string.IsNullOrEmpty(cliUrl) ? cliUrl : "__ACTIVATE__");

            if (TryForwardUrlToRunningInstance(forwardPayload))
            {
                Shutdown(0);
                return;
            }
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

        if (!string.IsNullOrWhiteSpace(cliAppUrl))
        {
            var appWin = new WebAppWindow(cliAppUrl, cliAppTitle ?? "Aether Web App");
            appWin.Show();
            return;
        }

        if (launchStandaloneReader || !string.IsNullOrEmpty(cliBookPath))
        {
            var reader = new UI.BookReaderV2Window(cliBookPath);
            reader.Show();
            return;
        }

        StartIpcListener();

        var win = new MainWindow(initialUrl: cliUrl, isPrivate: startPrivate);
        win.Show();
        if (cliAction == "__AI__")
            _ = Dispatcher.BeginInvoke(() => win.OpenAiStudioFromExternal());
        else if (cliAction == "__SETTINGS__")
            _ = Dispatcher.BeginInvoke(() => win.OpenSettingsTab());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _pipeCts?.Cancel(); } catch { }
        try { Settings?.Save(); } catch { }
        base.OnExit(e);
        // Ensure no stray COM/WinRT/WebView2 thread ever leaves a 1-thread zombie Aether.exe behind
        Environment.Exit(0);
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
            using var client = new NamedPipeClientStream(".", GetPipeName(), PipeDirection.Out);
            client.Connect(250);
            var bytes = Encoding.UTF8.GetBytes(url);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch { return false; }
    }

    private static void ConfigureTaskbarJumpList()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            var jl = new System.Windows.Shell.JumpList
            {
                ShowFrequentCategory = false,
                ShowRecentCategory = false
            };

            void AddTask(string title, string desc, string args, string category = "Görevler")
            {
                jl.JumpItems.Add(new System.Windows.Shell.JumpTask
                {
                    Title = title,
                    Description = desc,
                    ApplicationPath = exe,
                    Arguments = args,
                    IconResourcePath = exe,
                    IconResourceIndex = 0,
                    CustomCategory = category
                });
            }

            AddTask("Yeni Sekme", "Aether'de yeni sekme aç", "--new-tab", "Hızlı İşlemler");
            AddTask("Yeni Pencere", "Yeni Aether penceresi aç", "--new-window", "Hızlı İşlemler");
            AddTask("Yeni Gizli Pencere", "İz bırakmadan gizli pencere aç", "--incognito", "Hızlı İşlemler");
            AddTask("Aether AI Stüdyosu", "Yerel / Bulut AI Stüdyosunu aç", "--ai", "Araçlar");
            AddTask("Ayarlar", "Aether ayarlarını aç", "--settings", "Araçlar");

            System.Windows.Shell.JumpList.SetJumpList(Current, jl);
            jl.Apply();
        }
        catch { }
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
                    using var server = new NamedPipeServerStream(GetPipeName(), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var payload = (await reader.ReadToEndAsync(ct)).Trim();
                    if (!string.IsNullOrEmpty(payload))
                    {
                        _ = Dispatcher.BeginInvoke(() =>
                        {
                            if (payload == "__NEW_WINDOW__")
                            {
                                var nw = new MainWindow(initialUrl: null, isPrivate: false);
                                nw.Show();
                                nw.Activate();
                                return;
                            }
                            if (payload == "__INCOGNITO__")
                            {
                                var pw = new MainWindow(initialUrl: null, isPrivate: true);
                                pw.Show();
                                pw.Activate();
                                return;
                            }

                            var target = OpenWindows.FirstOrDefault(w => !w.IsPrivate) ?? OpenWindows.FirstOrDefault();
                            if (target == null)
                            {
                                target = new MainWindow(initialUrl: null, isPrivate: false);
                                target.Show();
                            }

                            if (target.WindowState == WindowState.Minimized)
                                target.WindowState = WindowState.Normal;
                            target.Activate();

                            if (payload == "__ACTIVATE__") return;
                            if (payload == "__NEW_TAB__")
                            {
                                target.AddNewTab(Settings.WriteSpeedDialHtml(advancePlaylist: true), switchTo: true);
                                return;
                            }
                            if (payload == "__AI__")
                            {
                                target.OpenAiStudioFromExternal();
                                return;
                            }
                            if (payload == "__SETTINGS__" || payload.Equals("aether://settings", StringComparison.OrdinalIgnoreCase))
                            {
                                target.OpenSettingsTab();
                                return;
                            }

                            target.AddNewTab(payload, switchTo: true);
                        });
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(250, ct); }
            }
        }, ct);
    }
}
