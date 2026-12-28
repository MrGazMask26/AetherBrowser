using System.Diagnostics;
using System.IO;
using System.Text;

namespace AetherV2.Core;

/// <summary>
/// Lightweight, thread-safe, auto-rotating diagnostic &amp; performance logger for Aether Folio (Book Reader V3).
/// Writes timestamped entries to %LOCALAPPDATA%\AetherV2\profile_data\folio.log (capped at 512 KB).
/// </summary>
public static class FolioLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object WriteLock = new();

    public static string LogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherV2", "profile_data");

    public static string LogPath => Path.Combine(LogDir, "folio.log");

    public static void StartSession(string? initialPath = null)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            RotateIfNeeded();
            var suffix = string.IsNullOrWhiteSpace(initialPath) ? "" : $" | initial={Path.GetFileName(initialPath)}";
            WriteRaw($"\n==================== Aether Folio | {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}{suffix} ====================");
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
            Directory.CreateDirectory(LogDir);
            if (!File.Exists(LogPath)) File.WriteAllText(LogPath, "Aether Folio Log\n", Encoding.UTF8);
            Process.Start(new ProcessStartInfo(LogPath) { UseShellExecute = true });
        }
        catch { }
    }

    private static void Write(string level, string category, string message)
    {
        try
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] [{category}] {message}";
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
                Directory.CreateDirectory(LogDir);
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
