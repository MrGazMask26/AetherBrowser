using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace AetherPlayer.Core;

/// <summary>
/// Fast lossless MP4 clip cutter and high-quality GIF creator using ffmpeg from A-B Loop markers.
/// </summary>
public static class ClipExportService
{
    public static async Task<(bool Ok, string OutputPath, string Error)> ExportClipAsync(
        string? ffmpegPath,
        string sourceFile,
        long startMs,
        long endMs,
        bool asGif)
    {
        if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath))
            return (false, "", "ffmpeg.exe bulunamadı.");
        if (!File.Exists(sourceFile) || endMs <= startMs)
            return (false, "", "Geçerli A-B aralığı seçilmedi.");

        try
        {
            var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "AetherPlayer Clips");
            Directory.CreateDirectory(outDir);

            var baseName = Path.GetFileNameWithoutExtension(sourceFile);
            var safe = string.Concat(baseName.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (safe.Length > 36) safe = safe[..36];

            var ext = asGif ? ".gif" : ".mp4";
            var outPath = Path.Combine(outDir, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");

            double startSec = startMs / 1000.0;
            double durSec = Math.Max(0.5, (endMs - startMs) / 1000.0);
            var sStr = startSec.ToString("0.###", CultureInfo.InvariantCulture);
            var dStr = durSec.ToString("0.###", CultureInfo.InvariantCulture);

            string args = asGif
                ? $"-y -nostdin -hide_banner -loglevel error -ss {sStr} -t {Math.Min(durSec, 20.0).ToString("0.###", CultureInfo.InvariantCulture)} -i \"{sourceFile}\" -vf \"fps=15,scale=640:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse\" \"{outPath}\""
                : $"-y -nostdin -hide_banner -loglevel error -ss {sStr} -i \"{sourceFile}\" -t {dStr} -c copy -avoid_negative_ts make_zero \"{outPath}\"";

            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return (false, "", "ffmpeg başlatılamadı.");
            var err = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            if (proc.ExitCode == 0 && File.Exists(outPath))
                return (true, outPath, "");

            return (false, "", string.IsNullOrWhiteSpace(err) ? "Dışa aktarma başarısız." : err.Trim());
        }
        catch (Exception ex)
        {
            return (false, "", ex.Message);
        }
    }
}
