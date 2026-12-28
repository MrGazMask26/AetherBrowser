using System.IO;

namespace AetherPlayer.Core;

/// <summary>
/// Separates Aether Pulse user data (%LOCALAPPDATA%\AetherPulseData) from the installation binaries
/// (%LOCALAPPDATA%\AetherPlayer) so updates or reinstalls can NEVER wipe volume, shortcuts, EQ,
/// watch history, or saved playlists. Seamlessly migrates existing legacy user data on first launch.
/// </summary>
public static class PlayerPaths
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    public static string UserDataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherPulseData");

    private static string LegacyInstallDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherPlayer");

    public static void EnsureInitializedAndMigrated()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                Directory.CreateDirectory(UserDataDir);
                var marker = Path.Combine(UserDataDir, ".migrated_v1");
                if (File.Exists(marker)) return;
                if (!Directory.Exists(LegacyInstallDir))
                {
                    try { File.WriteAllText(marker, "ok"); } catch { }
                    return;
                }

                // One-time non-destructive migration of user files (never overwrites existing UserDataDir files!)
                string[] filesToMigrate = ["settings.json", "history.db", "history.db-wal", "history.db-shm"];
                foreach (var name in filesToMigrate)
                {
                    var src = Path.Combine(LegacyInstallDir, name);
                    var dst = Path.Combine(UserDataDir, name);
                    if (File.Exists(src) && !File.Exists(dst))
                    {
                        try { File.Copy(src, dst, overwrite: false); } catch { }
                    }
                }

                string[] dirsToMigrate = ["playlists", "subtitles", "tools"];
                foreach (var sub in dirsToMigrate)
                {
                    var srcDir = Path.Combine(LegacyInstallDir, sub);
                    var dstDir = Path.Combine(UserDataDir, sub);
                    if (!Directory.Exists(srcDir)) continue;
                    CopyDirectoryNonDestructive(srcDir, dstDir);
                }

                try { File.WriteAllText(marker, DateTime.UtcNow.ToString("O")); } catch { }
            }
            catch { }
        }
    }

    private static void CopyDirectoryNonDestructive(string srcDir, string dstDir)
    {
        try
        {
            Directory.CreateDirectory(dstDir);
            foreach (var file in Directory.GetFiles(srcDir))
            {
                var target = Path.Combine(dstDir, Path.GetFileName(file));
                if (!File.Exists(target))
                {
                    try { File.Copy(file, target, overwrite: false); } catch { }
                }
            }
            foreach (var sub in Directory.GetDirectories(srcDir))
                CopyDirectoryNonDestructive(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
        }
        catch { }
    }
}
