using System.IO;
using System.Media;

namespace AetherV2.Core;

/// <summary>
/// Zero-dependency Opera GX-style UI sound synthesizer (tab open/close, click, key tick, download done).
/// Generates crisp short PCM WAV tones in memory on demand.
/// </summary>
public static class UiSoundService
{
    public static void Play(string kind)
    {
        var pack = App.Settings.Data.SoundPack;
        if (string.IsNullOrWhiteSpace(pack) || pack == "off") return;
        int vol = Math.Clamp(App.Settings.Data.SoundVolume, 0, 100);
        if (vol == 0) return;

        _ = Task.Run(() =>
        {
            try
            {
                var (freq1, freq2, ms) = (pack, kind) switch
                {
                    ("gx", "tab_open") => (520.0, 780.0, 55),
                    ("gx", "tab_close") => (460.0, 240.0, 55),
                    ("gx", "download_done") => (660.0, 990.0, 110),
                    ("gx", _) => (420.0, 520.0, 28),
                    ("mech", "tab_open") => (180.0, 110.0, 22),
                    ("mech", "tab_close") => (140.0, 90.0, 22),
                    ("mech", _) => (210.0, 120.0, 18),
                    ("glass", "tab_open") => (880.0, 1180.0, 65),
                    ("glass", "tab_close") => (720.0, 520.0, 60),
                    ("glass", "download_done") => (960.0, 1320.0, 120),
                    _ => (640.0, 720.0, 35)
                };
                var wav = SynthesizeToneWav(freq1, freq2, ms, vol / 100.0 * 0.25);
                using var msStream = new MemoryStream(wav);
                using var player = new SoundPlayer(msStream);
                player.PlaySync();
            }
            catch { }
        });
    }

    private static byte[] SynthesizeToneWav(double fStart, double fEnd, int durationMs, double amp)
    {
        const int sampleRate = 22050;
        int samples = Math.Max(64, sampleRate * durationMs / 1000);
        int dataSize = samples * 2;
        using var ms = new MemoryStream(44 + dataSize);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataSize);

        double phase = 0;
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / samples;
            double freq = fStart + (fEnd - fStart) * t;
            double env = Math.Sin(Math.PI * t); // smooth click-free envelope
            phase += 2.0 * Math.PI * freq / sampleRate;
            short sample = (short)(Math.Sin(phase) * env * amp * 32767.0);
            bw.Write(sample);
        }
        return ms.ToArray();
    }
}
