using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AetherV2.Core;

/// <summary>
/// 100% Offline, zero-dependency ISO/IEC 18004 QR Code Generator (Byte mode, ECC Level L, Versions 1..10).
/// Renders directly to a crisp WPF WriteableBitmap in memory — zero internet or external API needed.
/// </summary>
public static class LocalQrGenerator
{
    // Total data codewords & EC codewords per block for ECC Level L (Versions 1..10)
    // Tuple: (version, dataBytes, ecBytesPerBlock, blockCountGroup1, dataPerBlockG1, blockCountGroup2, dataPerBlockG2)
    private static readonly (int Ver, int TotalData, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)[] VersionTable =
    [
        (1,  19,  7, 1, 19, 0, 0),
        (2,  34, 10, 1, 34, 0, 0),
        (3,  55, 15, 1, 55, 0, 0),
        (4,  80, 20, 1, 80, 0, 0),
        (5, 108, 26, 1, 108, 0, 0),
        (6, 136, 18, 2, 68, 0, 0),
        (7, 156, 20, 2, 78, 0, 0),
        (8, 194, 24, 2, 97, 0, 0),
        (9, 232, 30, 2, 116, 0, 0),
        (10, 274, 18, 2, 68, 2, 69)
    ];

    private static readonly int[][] AlignmentCoords =
    [
        [],
        [6, 18],
        [6, 22],
        [6, 26],
        [6, 30],
        [6, 34],
        [6, 22, 38],
        [6, 24, 42],
        [6, 26, 46],
        [6, 28, 50]
    ];

    public static BitmapSource RenderQrBitmap(string text, int targetPixels = 240, int quietZone = 4)
    {
        bool[,] modules = Encode(text);
        int n = modules.GetLength(0);
        int totalMods = n + quietZone * 2;
        int scale = Math.Max(2, targetPixels / totalMods);
        int imgSize = totalMods * scale;

        var pixels = new byte[imgSize * imgSize * 4];
        // Fill white
        Array.Fill(pixels, (byte)255);

        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                if (!modules[y, x]) continue;
                int px0 = (x + quietZone) * scale;
                int py0 = (y + quietZone) * scale;
                for (int dy = 0; dy < scale; dy++)
                {
                    int rowOffset = ((py0 + dy) * imgSize + px0) * 4;
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int off = rowOffset + dx * 4;
                        pixels[off] = 15;     // B
                        pixels[off + 1] = 15; // G
                        pixels[off + 2] = 20; // R
                        pixels[off + 3] = 255;
                    }
                }
            }
        }

        var wb = new WriteableBitmap(imgSize, imgSize, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, imgSize, imgSize), pixels, imgSize * 4, 0);
        wb.Freeze();
        return wb;
    }

    public static bool[,] Encode(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text ?? "");
        // Choose smallest version 1..10 that fits Byte mode header (4 + 8/16 bits) + data
        int verIdx = -1;
        for (int i = 0; i < VersionTable.Length; i++)
        {
            int countBits = VersionTable[i].Ver <= 9 ? 8 : 16;
            int capacityBits = VersionTable[i].TotalData * 8;
            if (4 + countBits + utf8.Length * 8 <= capacityBits)
            {
                verIdx = i;
                break;
            }
        }
        if (verIdx < 0)
        {
            // Truncate cleanly to fit Version 10 max (271 bytes)
            utf8 = utf8[..Math.Min(utf8.Length, 271)];
            verIdx = VersionTable.Length - 1;
        }

        var info = VersionTable[verIdx];
        int ver = info.Ver;
        int size = 17 + ver * 4;

        // 1. Build bit stream: Byte mode (0100) + length + payload + terminator + pad
        var bits = new List<bool>(info.TotalData * 8);
        AppendBits(bits, 0b0100, 4);
        AppendBits(bits, utf8.Length, ver <= 9 ? 8 : 16);
        foreach (byte b in utf8) AppendBits(bits, b, 8);

        int maxBits = info.TotalData * 8;
        int termLen = Math.Min(4, maxBits - bits.Count);
        AppendBits(bits, 0, termLen);
        while (bits.Count % 8 != 0) bits.Add(false);

        byte[] padBytes = [0xEC, 0x11];
        int padIdx = 0;
        while (bits.Count < maxBits)
        {
            AppendBits(bits, padBytes[padIdx % 2], 8);
            padIdx++;
        }

        var dataBytes = new byte[info.TotalData];
        for (int i = 0; i < dataBytes.Length; i++)
        {
            int val = 0;
            for (int b = 0; b < 8; b++)
                val = (val << 1) | (bits[i * 8 + b] ? 1 : 0);
            dataBytes[i] = (byte)val;
        }

        // 2. Split into blocks + Reed-Solomon ECC + Interleave
        var dataBlocks = new List<byte[]>();
        var ecBlocks = new List<byte[]>();
        int offset = 0;
        for (int i = 0; i < info.G1Blocks; i++)
        {
            var blk = dataBytes[offset..(offset + info.G1Data)];
            offset += info.G1Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(ComputeReedSolomon(blk, info.EcPerBlock));
        }
        for (int i = 0; i < info.G2Blocks; i++)
        {
            var blk = dataBytes[offset..(offset + info.G2Data)];
            offset += info.G2Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(ComputeReedSolomon(blk, info.EcPerBlock));
        }

        var finalCodewords = new List<byte>();
        int maxDataLen = Math.Max(info.G1Data, info.G2Data);
        for (int i = 0; i < maxDataLen; i++)
            foreach (var blk in dataBlocks)
                if (i < blk.Length) finalCodewords.Add(blk[i]);
        for (int i = 0; i < info.EcPerBlock; i++)
            foreach (var ec in ecBlocks)
                finalCodewords.Add(ec[i]);

        // 3. Place function patterns
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFinder(modules, isFunction, 0, 0);
        DrawFinder(modules, isFunction, size - 7, 0);
        DrawFinder(modules, isFunction, 0, size - 7);

        // Timing patterns
        for (int i = 8; i < size - 8; i++)
        {
            SetFunc(modules, isFunction, i, 6, i % 2 == 0);
            SetFunc(modules, isFunction, 6, i, i % 2 == 0);
        }

        // Alignment patterns
        var coords = AlignmentCoords[ver - 1];
        foreach (int ay in coords)
        {
            foreach (int ax in coords)
            {
                if ((ax == 6 && ay == 6) || (ax == 6 && ay == size - 7) || (ax == size - 7 && ay == 6)) continue;
                DrawAlignment(modules, isFunction, ax, ay);
            }
        }

        // Reserve format info + dark module
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6) { isFunction[8, i] = true; isFunction[i, 8] = true; }
        }
        for (int i = size - 8; i < size; i++)
        {
            isFunction[8, i] = true;
            isFunction[i, 8] = true;
        }
        SetFunc(modules, isFunction, 8, size - 8, true);

        // Version info (ver >= 7)
        if (ver >= 7) DrawVersionBits(modules, isFunction, ver, size);

        // 4. Place data bits in zigzag columns
        int bitIdx = 0;
        int totalBits = finalCodewords.Count * 8;
        bool upward = true;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                int y = upward ? (size - 1 - vert) : vert;
                for (int dx = 0; dx < 2; dx++)
                {
                    int x = right - dx;
                    if (isFunction[y, x]) continue;
                    bool bit = false;
                    if (bitIdx < totalBits)
                    {
                        bit = ((finalCodewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }
                    // Apply Mask 0: (y + x) % 2 == 0
                    modules[y, x] = bit ^ (((y + x) & 1) == 0);
                }
            }
            upward = !upward;
        }

        // 5. Write Format Information for ECC Level L (01) + Mask 0 (000) -> 0b01000 -> BCH+XOR = 0x77C4
        DrawFormatBits(modules, size, 0x77C4);
        return modules;
    }

    private static void SetFunc(bool[,] m, bool[,] f, int x, int y, bool val)
    {
        if (x < 0 || y < 0 || x >= m.GetLength(1) || y >= m.GetLength(0)) return;
        m[y, x] = val;
        f[y, x] = true;
    }

    private static void DrawFinder(bool[,] m, bool[,] f, int ox, int oy)
    {
        for (int dy = -1; dy <= 7; dy++)
        {
            for (int dx = -1; dx <= 7; dx++)
            {
                int x = ox + dx, y = oy + dy;
                if (x < 0 || y < 0 || x >= m.GetLength(1) || y >= m.GetLength(0)) continue;
                bool dark = dx >= 0 && dx <= 6 && dy >= 0 && dy <= 6 &&
                            (dx == 0 || dx == 6 || dy == 0 || dy == 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4));
                SetFunc(m, f, x, y, dark);
            }
        }
    }

    private static void DrawAlignment(bool[,] m, bool[,] f, int cx, int cy)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                SetFunc(m, f, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    private static void DrawFormatBits(bool[,] m, int size, int fmt)
    {
        // Bits 0..14 from MSB (bit 14) to LSB (bit 0)
        int[] r1 = [8, 8, 8, 8, 8, 8, 8, 8, 7, 5, 4, 3, 2, 1, 0];
        int[] c1 = [0, 1, 2, 3, 4, 5, 7, 8, 8, 8, 8, 8, 8, 8, 8];
        for (int i = 0; i < 15; i++)
        {
            bool bit = ((fmt >> (14 - i)) & 1) != 0;
            m[r1[i], c1[i]] = bit;
            if (i < 7) m[size - 1 - i, 8] = bit;
            else m[8, size - 15 + i] = bit;
        }
    }

    private static void DrawVersionBits(bool[,] m, bool[,] f, int ver, int size)
    {
        int rem = ver;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        int bits = (ver << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = size - 11 + (i % 3);
            int b = i / 3;
            SetFunc(m, f, a, b, bit);
            SetFunc(m, f, b, a, bit);
        }
    }

    private static void AppendBits(List<bool> list, int val, int len)
    {
        for (int i = len - 1; i >= 0; i--)
            list.Add(((val >> i) & 1) != 0);
    }

    private static byte[] ComputeReedSolomon(byte[] data, int ecLen)
    {
        // Generator polynomial in GF(256) with primitive poly 0x11D
        var gen = new byte[ecLen + 1];
        gen[ecLen] = 1;
        int root = 1;
        for (int i = 0; i < ecLen; i++)
        {
            for (int j = 0; j < ecLen; j++)
                gen[j] = (byte)(GfMul(gen[j], root) ^ gen[j + 1]);
            gen[ecLen] = (byte)GfMul(gen[ecLen], root);
            root = GfMul(root, 2);
        }

        var rem = new byte[ecLen];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecLen - 1);
            rem[ecLen - 1] = 0;
            for (int i = 0; i < ecLen; i++)
                rem[i] ^= (byte)GfMul(gen[i + 1], factor);
        }
        return rem;
    }

    private static int GfMul(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z;
    }
}
