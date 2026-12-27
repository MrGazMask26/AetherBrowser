using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using AetherPlayer.Core;

namespace AetherPlayer;

public sealed record PlayerLaunchRequest(
    string FilePath,
    double StartSeconds = 0,
    string? SubtitlePath = null,
    string? Title = null,
    bool Enqueue = false);

public partial class App : Application
{
    private const string PipeName = "AetherPlayer_SingleInstance_Pipe_v1";
    private const string MutexName = "Local\\AetherPlayer_SingleInstance_Mutex_v1";
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;
    public static ResumeDbService ResumeDb { get; private set; } = null!;
    public static PlayerSettingsService Settings { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash("DispatcherUnhandled", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogCrash("DomainUnhandled", ex);
        };

        Win11Dwm.SetAppId();
        PlayerLocalization.InitializeFromAetherBrowser();

        var req = ParseArgs(e.Args);
        _instanceMutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance && TryForwardToRunningInstance(req))
        {
            Shutdown(0);
            return;
        }

        Settings = new PlayerSettingsService();
        ResumeDb = new ResumeDbService();
        StartIpcListener();

        var win = new MainWindow(req);
        MainWindow = win;
        win.Show();
    }

    public static void LogCrash(string context, Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AetherPlayer");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{context}] {ex}\n{new string('-', 50)}\n");
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _pipeCts?.Cancel(); _pipeCts?.Dispose(); } catch { }
        try { _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }

    private static PlayerLaunchRequest ParseArgs(string[] args)
    {
        string file = "";
        double start = 0;
        string? sub = null;
        string? title = null;
        bool enqueue = false;

        foreach (var raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (raw.StartsWith("--start=", StringComparison.OrdinalIgnoreCase))
            {
                double.TryParse(raw[8..].Trim().Trim('"'), System.Globalization.CultureInfo.InvariantCulture, out start);
            }
            else if (raw.StartsWith("--sub=", StringComparison.OrdinalIgnoreCase))
            {
                sub = raw[6..].Trim().Trim('"');
            }
            else if (raw.StartsWith("--title=", StringComparison.OrdinalIgnoreCase))
            {
                title = raw[8..].Trim().Trim('"');
            }
            else if (raw.Equals("--enqueue", StringComparison.OrdinalIgnoreCase))
            {
                enqueue = true;
            }
            else if (!raw.StartsWith("--", StringComparison.Ordinal) && string.IsNullOrEmpty(file))
            {
                file = raw.Trim().Trim('"');
            }
        }

        return new PlayerLaunchRequest(file, start, sub, title, enqueue);
    }

    private static bool TryForwardToRunningInstance(PlayerLaunchRequest req)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(220);
            var json = JsonSerializer.Serialize(req);
            var bytes = Encoding.UTF8.GetBytes(json);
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
                    var raw = await reader.ReadToEndAsync(ct);
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        var req = JsonSerializer.Deserialize<PlayerLaunchRequest>(raw);
                        if (req != null)
                        {
                            _ = Dispatcher.BeginInvoke(() =>
                            {
                                if (MainWindow is MainWindow mw)
                                    mw.HandleExternalRequest(req);
                            });
                        }
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, ct); }
            }
        }, ct);
    }
}
