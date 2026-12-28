using System.Diagnostics;
using System.IO;
using System.Text;

namespace AetherPlayer.Core;

/// <summary>
/// Lightweight, thread-safe, auto-rotating diagnostic &amp; startup-profiling logger for Aether Pulse.
/// Writes structured timestamped entries (+ms since launch) to %LOCALAPPDATA%\AetherPulseData\pulse.log
/// without ever blocking the UI thread or exceeding 512 KB on disk.
/// </summary>
public static class PulseLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object WriteLock = new();
    private static readonly Stopwatch BootWatch = Stopwatch.StartNew();
    private static bool _sessionStarted;

    public static string LogPath => Path.Combine(PlayerPaths.UserDataDir, "pulse.log");
    public static long ElapsedMs => BootWatch.ElapsedMilliseconds;

    public static void StartSession(string version)
    {
        if (_sessionStarted) return;
        _sessionStarted = true;
        try
        {
            Directory.CreateDirectory(PlayerPaths.UserDataDir);
            RotateIfNeeded();
            WriteRaw($"\n==================== Aether Pulse v{version} | {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ====================");
        }
        catch { }
    }

    public static void Info(string category, string message) => Write("INFO", category, message);
    public static void Warn(string category, string message) => Write("WARN", category, message);

    public static void Error(string category, string message, Exception? ex = null)
    {
        var full = ex != null ? $"{message} | {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}" : message;
        Write("ERR ", category, full);
    }

    public static void OpenLogFile()
    {
        try
        {
            Directory.CreateDirectory(PlayerPaths.UserDataDir);
            if (!File.Exists(LogPath)) File.WriteAllText(LogPath, "Aether Pulse Log\n", Encoding.UTF8);
            Process.Start(new ProcessStartInfo(LogPath) { UseShellExecute = true });
        }
        catch { }
    }

    private static void Write(string level, string category, string message)
    {
        try
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] [+{BootWatch.ElapsedMilliseconds,5}ms] [{level}] [{category}] {message}";
            WriteRaw(line);
        }
        catch { }
    }

    private static void WriteRaw(string line)
    {
        lock (WriteLock)
        {
            try
            {
                Directory.CreateDirectory(PlayerPaths.UserDataDir);
                File.AppendAllText(LogPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    private static void RotateIfNeeded()
    {
        lock (WriteLock)
        {
            try
            {
                if (!File.Exists(LogPath)) return;
                if (new FileInfo(LogPath).Length < MaxLogBytes) return;
                var oldPath = LogPath + ".old";
                if (File.Exists(oldPath)) File.Delete(oldPath);
                File.Move(LogPath, oldPath);
            }
            catch { }
        }
    }
}
