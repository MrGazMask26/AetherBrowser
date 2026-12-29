using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace AetherV2.UI;

/// <summary>
/// High-performance native .NET 9 reading engine for Book Reader V2.
/// Features:
/// - Instant index-only chapter opening (&lt;10ms, zero UI-thread blocking)
/// - On-demand async page decoding with bounded LRU memory cache (handles 200+ page strips cleanly)
/// - Background Next/Prev chapter preloading for near-instant 0ms chapter switches
/// - Recursive library scanner + reading progress persistence
/// </summary>
public enum BookReadingMode
{
    Webtoon,
    SinglePage,
    DoublePage
}

public sealed class BookProgressRecord
{
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public double ScrollRatio { get; set; }
    public int Percent { get; set; }
    public long UpdatedAtUnix { get; set; }
}

public sealed class BookBookmarkRecord
{
    public int Page { get; set; }
    public double ScrollRatio { get; set; }
    public string Label { get; set; } = "";
    public long CreatedAtUnix { get; set; }
}

public sealed class BookHighlightRecord
{
    public string Text { get; set; } = "";
    public string Note { get; set; } = "";
    public string Color { get; set; } = "#C86D44";
    public long CreatedAtUnix { get; set; }
}

public sealed record EpubTocEntry(string Title, int ParagraphIndex);

public sealed class BookReaderStoreData
{
    public string? LastOpened { get; set; }
    public List<string> CustomRoots { get; set; } = [];
    public Dictionary<string, BookProgressRecord> Books { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<BookBookmarkRecord>> Bookmarks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<BookHighlightRecord>> Highlights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FavoriteBooks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public double PageBrightness { get; set; } = 1.0; // 0.45..1.0 night dimmer for white scans/PDFs
    public string LastSeenFolioVersion { get; set; } = "";
    public string PreferredMode { get; set; } = nameof(BookReadingMode.Webtoon);
    public double PreferredZoom { get; set; } = 1.0;
    public double AutoScrollSpeed { get; set; } = 3.0;
    public bool MangaRtl { get; set; } = false;
    public bool CoverPageOffset { get; set; } = false;
    public bool AutoCropMargins { get; set; } = false;
    public string EyeCareFilter { get; set; } = "none"; // "none" | "sepia" | "dim" | "amber" | "nightwarm"
    public string NovelTheme { get; set; } = "espresso"; // "espresso" | "paper" | "sepia" | "parchment" | "cinema" | "midnight" | "forest" | "nord"
    public string AccentColor { get; set; } = "#C86D44";
    public string NovelFontFamily { get; set; } = "Georgia";
    public double NovelFontSize { get; set; } = 17.5;
    public double NovelLineHeight { get; set; } = 1.72;
    public double NovelParagraphSpacing { get; set; } = 0.78;
    public double NovelMaxWidth { get; set; } = 740;
    public double NovelPagePadding { get; set; } = 28;
    public bool NovelJustify { get; set; } = true;
    public bool NovelFirstLineIndent { get; set; } = false;
    public string NovelFontWeight { get; set; } = "normal"; // "normal" | "medium"
    public string ImageFitMode { get; set; } = "width"; // "width" | "contain" | "original"
    public int WebtoonPageGap { get; set; } = 0; // 0, 6, 12, 20
    public bool ImagePageBorder { get; set; } = false;
    public bool ShowReadingStats { get; set; } = true;
    public bool ReadingRulerEnabled { get; set; } = false;
    public bool BionicReadingEnabled { get; set; } = false;
    public Dictionary<string, List<string>> CustomShelves { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int PagesReadToday { get; set; }
    public int ReadingSecondsToday { get; set; }
    public int TotalPagesRead { get; set; }
    public long TotalReadingSeconds { get; set; }
    public string StatsDate { get; set; } = "";
}

public sealed class BookPageViewModel : INotifyPropertyChanged
{
    public int Index { get; }
    public string SourceKey { get; }
    public string EntryName { get; }

    private BitmapImage? _image;
    public BitmapImage? Image
    {
        get => _image;
        set
        {
            if (ReferenceEquals(_image, value)) return;
            _image = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoaded));
            OnPropertyChanged(nameof(PlaceholderHeight));
            OnPropertyChanged(nameof(ExactRenderHeight));
        }
    }

    private double _displayWidth = 860;
    public double DisplayWidth
    {
        get => _displayWidth;
        set
        {
            if (Math.Abs(_displayWidth - value) < 0.5) return;
            _displayWidth = Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceholderHeight));
            OnPropertyChanged(nameof(ExactRenderHeight));
        }
    }

    private double _aspectRatio = 1.45; // Typical webtoon/manga slice ratio until decoded
    public double AspectRatio
    {
        get => _aspectRatio;
        set
        {
            if (value > 0.01 && Math.Abs(_aspectRatio - value) > 0.0005)
            {
                _aspectRatio = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PlaceholderHeight));
                OnPropertyChanged(nameof(ExactRenderHeight));
            }
        }
    }

    // Zero MinHeight once decoded; ExactRenderHeight rounds to whole DIPs so Stretch.Fill eliminates fractional seam slits!
    public double PlaceholderHeight => _image != null ? 0.0 : Math.Max(120, Math.Round(DisplayWidth * AspectRatio));
    public double ExactRenderHeight => _image != null ? Math.Max(1.0, Math.Round(DisplayWidth * AspectRatio)) : double.NaN;
    public bool IsLoaded => _image != null;
    public string PageLabel => $"Sayfa {Index + 1}";

    public BookPageViewModel(int index, string sourceKey, string entryName, double displayWidth)
    {
        Index = index;
        SourceKey = sourceKey;
        EntryName = entryName;
        _displayWidth = displayWidth;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class BookChapterSession : IDisposable
{
    public string SourcePath { get; }
    public string DisplayName { get; }
    public bool IsArchive { get; }
    public bool IsDirectory { get; }
    public bool IsNovel { get; }
    public bool IsPdf { get; }
    public string? NovelText { get; }
    public List<EpubTocEntry> TocEntries { get; } = [];
    public Dictionary<string, byte[]> EpubImageBytes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> PageEntries { get; } = [];
    public bool AutoCropMargins { get; set; }

    // Bounded LRU cache of decoded frozen BitmapImages (keyed by page index)
    private readonly ConcurrentDictionary<int, BitmapImage> _decoded = new();
    private readonly ConcurrentDictionary<int, BitmapImage> _thumbCache = new();
    private readonly ConcurrentDictionary<int, long> _lastTouch = new();
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private ZipArchive? _zip;
    private PdfDocument? _pdfDoc;
    private bool _disposed;

    public const int MaxCachedBitmaps = 80;

    public BookChapterSession(
        string sourcePath,
        bool isArchive,
        bool isDirectory,
        bool isNovel,
        string? novelText,
        List<string> entries,
        PdfDocument? pdfDoc = null)
    {
        SourcePath = sourcePath;
        DisplayName = Path.GetFileNameWithoutExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(DisplayName)) DisplayName = Path.GetFileName(sourcePath);
        IsArchive = isArchive;
        IsDirectory = isDirectory;
        IsNovel = isNovel;
        IsPdf = pdfDoc != null;
        NovelText = novelText;
        PageEntries = entries;
        _pdfDoc = pdfDoc;
    }

    public bool TryGetCached(int pageIndex, out BitmapImage? bmp)
    {
        if (_decoded.TryGetValue(pageIndex, out var found))
        {
            _lastTouch[pageIndex] = Environment.TickCount64;
            bmp = found;
            return true;
        }
        bmp = null;
        return false;
    }

    public async Task<BitmapImage?> GetOrDecodePageAsync(int pageIndex, CancellationToken ct)
    {
        if (_disposed || pageIndex < 0 || pageIndex >= PageEntries.Count) return null;
        if (TryGetCached(pageIndex, out var cached)) return cached;

        byte[]? rawBytes = null;
        bool lockTaken = false;
        try
        {
            await _ioLock.WaitAsync(ct).ConfigureAwait(false);
            lockTaken = true;
            if (_disposed) return null;
            if (TryGetCached(pageIndex, out cached)) return cached;

            var entry = PageEntries[pageIndex];
            if (IsPdf && _pdfDoc != null)
            {
                using var page = _pdfDoc.GetPage((uint)pageIndex);
                using var ras = new InMemoryRandomAccessStream();
                double scale = Math.Clamp(1650.0 / Math.Max(1.0, page.Size.Width), 1.25, 2.5);
                var opts = new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
                    BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255)
                };
                await page.RenderToStreamAsync(ras, opts).AsTask(ct).ConfigureAwait(false);
                ras.Seek(0);
                using var netStream = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await netStream.CopyToAsync(ms, ct).ConfigureAwait(false);
                rawBytes = ms.ToArray();
            }
            else if (IsArchive)
            {
                if (_disposed) return null;
                _zip ??= ZipFile.OpenRead(SourcePath);
                var ze = _zip.GetEntry(entry);
                if (ze != null)
                {
                    using var s = ze.Open();
                    using var ms = new MemoryStream((int)Math.Clamp(ze.Length, 4096, 32 * 1024 * 1024));
                    s.CopyTo(ms);
                    rawBytes = ms.ToArray();
                }
            }
            else if (IsDirectory && File.Exists(entry))
            {
                rawBytes = await File.ReadAllBytesAsync(entry, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (ObjectDisposedException) { return null; }
        catch { return null; }
        finally
        {
            if (lockTaken)
            {
                if (_disposed)
                {
                    try { _zip?.Dispose(); } catch { }
                    _zip = null;
                }
                try { _ioLock.Release(); } catch (ObjectDisposedException) { }
            }
        }

        if (rawBytes == null || rawBytes.Length == 0 || ct.IsCancellationRequested || _disposed) return null;

        var decoded = BookReaderEngine.DecodeFrozenBitmap(rawBytes, autoCrop: AutoCropMargins);
        if (decoded == null) return null;

        _decoded[pageIndex] = decoded;
        _lastTouch[pageIndex] = Environment.TickCount64;
        TrimCacheIfNeeded(keepAround: pageIndex);
        return decoded;
    }

    public void ClearDecodedCache()
    {
        _decoded.Clear();
        _thumbCache.Clear();
        _lastTouch.Clear();
    }

    public async Task<BitmapImage?> GetOrDecodeThumbnailAsync(int pageIndex, CancellationToken ct)
    {
        if (_disposed || IsNovel || pageIndex < 0 || pageIndex >= PageEntries.Count) return null;
        if (_thumbCache.TryGetValue(pageIndex, out var cachedThumb)) return cachedThumb;
        if (_decoded.TryGetValue(pageIndex, out var full)) return full;

        byte[]? rawBytes = null;
        bool lockTaken = false;
        try
        {
            await _ioLock.WaitAsync(ct).ConfigureAwait(false);
            lockTaken = true;
            if (_disposed) return null;
            if (_thumbCache.TryGetValue(pageIndex, out cachedThumb)) return cachedThumb;

            var entry = PageEntries[pageIndex];
            if (IsPdf && _pdfDoc != null)
            {
                using var page = _pdfDoc.GetPage((uint)pageIndex);
                using var ras = new InMemoryRandomAccessStream();
                double scale = Math.Clamp(180.0 / Math.Max(1.0, page.Size.Width), 0.2, 1.2);
                var opts = new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
                    BackgroundColor = Windows.UI.Color.FromArgb(255, 250, 248, 244)
                };
                await page.RenderToStreamAsync(ras, opts).AsTask(ct).ConfigureAwait(false);
                ras.Seek(0);
                using var netStream = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await netStream.CopyToAsync(ms, ct).ConfigureAwait(false);
                rawBytes = ms.ToArray();
            }
            else if (IsArchive)
            {
                _zip ??= ZipFile.OpenRead(SourcePath);
                var ze = _zip.GetEntry(entry);
                if (ze != null)
                {
                    using var s = ze.Open();
                    using var ms = new MemoryStream((int)Math.Clamp(ze.Length, 4096, 16 * 1024 * 1024));
                    s.CopyTo(ms);
                    rawBytes = ms.ToArray();
                }
            }
            else if (IsDirectory && File.Exists(entry))
            {
                rawBytes = await File.ReadAllBytesAsync(entry, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { return null; }
        catch { return null; }
        finally
        {
            if (lockTaken)
            {
                if (_disposed)
                {
                    try { _zip?.Dispose(); } catch { }
                    _zip = null;
                }
                try { _ioLock.Release(); } catch (ObjectDisposedException) { }
            }
        }

        if (rawBytes == null || rawBytes.Length == 0 || ct.IsCancellationRequested || _disposed) return null;
        var thumb = BookReaderEngine.DecodeFrozenBitmap(rawBytes, decodePixelWidth: 170, autoCrop: false);
        if (thumb == null) return null;
        if (_thumbCache.Count > 45) _thumbCache.Clear();
        _thumbCache[pageIndex] = thumb;
        return thumb;
    }

    public void TrimCacheIfNeeded(int keepAround)
    {
        if (_decoded.Count <= MaxCachedBitmaps) return;
        // Evict oldest pages farthest from keepAround
        var victims = _decoded.Keys
            .Where(k => Math.Abs(k - keepAround) > 30)
            .OrderBy(k => _lastTouch.GetValueOrDefault(k, 0))
            .Take(_decoded.Count - MaxCachedBitmaps + 10)
            .ToList();

        foreach (var v in victims)
        {
            _decoded.TryRemove(v, out _);
            _lastTouch.TryRemove(v, out _);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _decoded.Clear();
        _thumbCache.Clear();
        _lastTouch.Clear();
        EpubImageBytes.Clear();
        bool taken = false;
        try
        {
            taken = _ioLock.Wait(250);
            if (taken)
            {
                try { _zip?.Dispose(); } catch { }
                _zip = null;
            }
            _pdfDoc = null;
        }
        catch { }
        finally
        {
            if (taken)
            {
                try { _ioLock.Release(); } catch { }
            }
        }
    }
}

public sealed class LibraryNodeItem
{
    public string Label { get; set; } = "";
    public string? FullPath { get; set; }
    public bool IsReadable { get; set; }
    public List<LibraryNodeItem> Children { get; } = [];
}

public static class BookReaderEngine
{
    public static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };
    public static readonly HashSet<string> ArchiveExts = new(StringComparer.OrdinalIgnoreCase)
        { ".cbz", ".zip" };
    public static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".md", ".fb2" };
    public static readonly HashSet<string> PdfExts = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf" };
    public static readonly HashSet<string> EpubExts = new(StringComparer.OrdinalIgnoreCase)
        { ".epub" };

    private static readonly Regex NaturalSplitRe = new(@"(\d+)", RegexOptions.Compiled);

    public static string StoreFilePath =>
        Path.Combine(App.Settings.ProfileDir, "book_reader_v2_progress.json");

    private static string LegacyProgressPath =>
        Path.Combine(App.Settings.ProfileDir, "reader_progress.json");

    public static int CompareNatural(string? a, string? b)
    {
        var pa = NaturalSplitRe.Split(a ?? "");
        var pb = NaturalSplitRe.Split(b ?? "");
        int len = Math.Min(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            if (long.TryParse(pa[i], out long na) && long.TryParse(pb[i], out long nb))
            {
                if (na != nb) return na.CompareTo(nb);
            }
            else if (pa[i].Length > 0 && pb[i].Length > 0 && char.IsAsciiDigit(pa[i][0]) && char.IsAsciiDigit(pb[i][0]))
            {
                var sa = pa[i].TrimStart('0');
                var sb = pb[i].TrimStart('0');
                if (sa.Length != sb.Length) return sa.Length.CompareTo(sb.Length);
                int cmp = StringComparer.Ordinal.Compare(sa, sb);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = StringComparer.OrdinalIgnoreCase.Compare(pa[i], pb[i]);
                if (cmp != 0) return cmp;
            }
        }
        return pa.Length.CompareTo(pb.Length);
    }

    public static BitmapImage? DecodeFrozenBitmap(byte[] data, int decodePixelWidth = 0, bool autoCrop = false)
    {
        try
        {
            using var ms = new MemoryStream(data);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodePixelWidth > 0) bmp.DecodePixelWidth = decodePixelWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            if (autoCrop && decodePixelWidth == 0 && bmp.PixelWidth > 200 && bmp.PixelHeight > 200)
                return TryAutoCropWhiteMargins(bmp) ?? bmp;
            return bmp;
        }
        catch { return null; }
    }

    private static BitmapImage? TryAutoCropWhiteMargins(BitmapImage src)
    {
        try
        {
            var fmt = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = fmt.PixelWidth;
            int h = fmt.PixelHeight;
            int stride = w * 4;
            var px = new byte[stride * h];
            fmt.CopyPixels(px, stride, 0);

            bool IsLight(int x, int y)
            {
                int i = y * stride + x * 4;
                return px[i] > 240 && px[i + 1] > 240 && px[i + 2] > 240;
            }

            int maxTrimX = (int)(w * 0.16);
            int maxTrimY = (int)(h * 0.14);
            int stepY = Math.Max(1, h / 80);
            int stepX = Math.Max(1, w / 80);

            int left = 0;
            while (left < maxTrimX)
            {
                bool allLight = true;
                for (int y = 0; y < h; y += stepY) if (!IsLight(left, y)) { allLight = false; break; }
                if (!allLight) break;
                left += 2;
            }
            int right = w - 1;
            while (right > w - 1 - maxTrimX)
            {
                bool allLight = true;
                for (int y = 0; y < h; y += stepY) if (!IsLight(right, y)) { allLight = false; break; }
                if (!allLight) break;
                right -= 2;
            }
            int top = 0;
            while (top < maxTrimY)
            {
                bool allLight = true;
                for (int x = left; x <= right; x += stepX) if (!IsLight(x, top)) { allLight = false; break; }
                if (!allLight) break;
                top += 2;
            }
            int bottom = h - 1;
            while (bottom > h - 1 - maxTrimY)
            {
                bool allLight = true;
                for (int x = left; x <= right; x += stepX) if (!IsLight(x, bottom)) { allLight = false; break; }
                if (!allLight) break;
                bottom -= 2;
            }

            int cw = right - left + 1;
            int ch = bottom - top + 1;
            if (cw < w * 0.65 || ch < h * 0.65 || (left < 6 && right > w - 7 && top < 6 && bottom > h - 7))
                return null;

            var cropped = new CroppedBitmap(src, new Int32Rect(left, top, cw, ch));
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(cropped));
            using var oms = new MemoryStream();
            enc.Save(oms);
            oms.Position = 0;
            var res = new BitmapImage();
            res.BeginInit();
            res.CacheOption = BitmapCacheOption.OnLoad;
            res.StreamSource = oms;
            res.EndInit();
            res.Freeze();
            return res;
        }
        catch { return null; }
    }

    public static async Task<BitmapImage?> ExtractCoverThumbnailAsync(string path, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (File.Exists(path))
            {
                var ext = Path.GetExtension(path);
                if (ArchiveExts.Contains(ext))
                {
                    return await Task.Run(() =>
                    {
                        using var zip = ZipFile.OpenRead(path);
                        var first = zip.Entries
                            .Where(e => !string.IsNullOrEmpty(e.Name) && ImageExts.Contains(Path.GetExtension(e.Name)))
                            .OrderBy(e => e.FullName, Comparer<string>.Create(CompareNatural))
                            .FirstOrDefault();
                        if (first == null) return null;
                        using var s = first.Open();
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        return DecodeFrozenBitmap(ms.ToArray(), decodePixelWidth: 260);
                    }, ct).ConfigureAwait(false);
                }
                if (EpubExts.Contains(ext))
                {
                    return await Task.Run(() =>
                    {
                        using var zip = ZipFile.OpenRead(path);
                        var cover = zip.Entries
                            .Where(e => !string.IsNullOrEmpty(e.Name) && ImageExts.Contains(Path.GetExtension(e.Name)))
                            .OrderByDescending(e => e.Name.Contains("cover", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                            .ThenByDescending(e => e.Length)
                            .FirstOrDefault();
                        if (cover == null) return null;
                        using var s = cover.Open();
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        return DecodeFrozenBitmap(ms.ToArray(), decodePixelWidth: 260);
                    }, ct).ConfigureAwait(false);
                }
                if (PdfExts.Contains(ext))
                {
                    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct).ConfigureAwait(false);
                    var pdfDoc = await PdfDocument.LoadFromFileAsync(file).AsTask(ct).ConfigureAwait(false);
                    if (pdfDoc.PageCount == 0) return null;
                    using var page = pdfDoc.GetPage(0);
                    using var ras = new InMemoryRandomAccessStream();
                    double scale = Math.Clamp(260.0 / Math.Max(1.0, page.Size.Width), 0.25, 1.5);
                    await page.RenderToStreamAsync(ras, new PdfPageRenderOptions
                    {
                        DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
                        DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
                        BackgroundColor = Windows.UI.Color.FromArgb(255, 250, 248, 244)
                    }).AsTask(ct).ConfigureAwait(false);
                    ras.Seek(0);
                    using var ns = ras.AsStreamForRead();
                    using var ms = new MemoryStream();
                    await ns.CopyToAsync(ms, ct).ConfigureAwait(false);
                    return DecodeFrozenBitmap(ms.ToArray(), decodePixelWidth: 260);
                }
            }
            else if (Directory.Exists(path))
            {
                return await Task.Run(() =>
                {
                    var first = Directory.GetFiles(path)
                        .Where(f => ImageExts.Contains(Path.GetExtension(f)))
                        .OrderBy(f => Path.GetFileName(f), Comparer<string>.Create(CompareNatural))
                        .FirstOrDefault();
                    if (first == null) return null;
                    return DecodeFrozenBitmap(File.ReadAllBytes(first), decodePixelWidth: 260);
                }, ct).ConfigureAwait(false);
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Fast index-only open: reads ZIP central directory or file list without decoding images.
    /// </summary>
    public static Task<BookChapterSession?> OpenSessionAsync(string path, CancellationToken ct)
    {
        return Task.Run<BookChapterSession?>(async () =>
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path)) return null;

            if (File.Exists(path))
            {
                var ext = Path.GetExtension(path);
                if (PdfExts.Contains(ext))
                {
                    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct).ConfigureAwait(false);
                    var pdfDoc = await PdfDocument.LoadFromFileAsync(file).AsTask(ct).ConfigureAwait(false);
                    int pageCount = (int)pdfDoc.PageCount;
                    var entries = new List<string>(pageCount);
                    for (int i = 0; i < pageCount; i++) entries.Add($"pdf_page_{i + 1}");
                    return new BookChapterSession(path, false, false, false, null, entries, pdfDoc: pdfDoc);
                }
                if (EpubExts.Contains(ext))
                {
                    var (epubText, toc, images) = ExtractEpubWithTocAndImages(path);
                    var sess = new BookChapterSession(path, false, false, true, epubText, []);
                    sess.TocEntries.AddRange(toc);
                    foreach (var kv in images) sess.EpubImageBytes[kv.Key] = kv.Value;
                    return sess;
                }
                if (TextExts.Contains(ext))
                {
                    var raw = await ReadTextSmartEncodingAsync(path, ct).ConfigureAwait(false);
                    string formatted = ext.Equals(".fb2", StringComparison.OrdinalIgnoreCase)
                        ? ExtractFb2Text(raw)
                        : (ext.Equals(".md", StringComparison.OrdinalIgnoreCase) ? FormatMarkdownAsNovel(raw) : RepairMojibake(raw));
                    return new BookChapterSession(path, false, false, true, formatted, []);
                }
                if (ArchiveExts.Contains(ext))
                {
                    using var zip = ZipFile.OpenRead(path);
                    var entries = zip.Entries
                        .Where(e => !string.IsNullOrEmpty(e.Name) && ImageExts.Contains(Path.GetExtension(e.Name)))
                        .Select(e => e.FullName)
                        .ToList();
                    entries.Sort(CompareNatural);
                    return new BookChapterSession(path, true, false, false, null, entries);
                }
            }
            else if (Directory.Exists(path))
            {
                var files = Directory.GetFiles(path)
                    .Where(f => ImageExts.Contains(Path.GetExtension(f)))
                    .ToList();
                files.Sort((a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));
                return new BookChapterSession(path, false, true, false, null, files);
            }

            return null;
        }, ct);
    }

    public static List<string> FindReadableItemsRecursive(string rootDir)
    {
        var results = new List<string>();
        if (!Directory.Exists(rootDir)) return results;

        void Walk(string dir)
        {
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(dir);
                dirs = Directory.GetDirectories(dir);
            }
            catch { return; }

            Array.Sort(files, (a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));
            Array.Sort(dirs, (a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));

            bool hasDirectImages = false;
            foreach (var f in files)
            {
                var ext = Path.GetExtension(f);
                if (ArchiveExts.Contains(ext) || TextExts.Contains(ext) || PdfExts.Contains(ext) || EpubExts.Contains(ext))
                    results.Add(f);
                else if (ImageExts.Contains(ext))
                    hasDirectImages = true;
            }
            if (hasDirectImages) results.Add(dir);

            foreach (var sub in dirs) Walk(sub);
        }

        Walk(rootDir);
        return results;
    }

    public static List<string> DiscoverSiblings(string sourcePath, List<string>? explicitSiblings = null)
    {
        if (explicitSiblings is { Count: > 0 })
            return [.. explicitSiblings];

        var parent = Path.GetDirectoryName(sourcePath);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            return [sourcePath];

        try
        {
            if (File.Exists(sourcePath))
            {
                var ext = Path.GetExtension(sourcePath);
                if (ArchiveExts.Contains(ext) || TextExts.Contains(ext) || PdfExts.Contains(ext) || EpubExts.Contains(ext))
                {
                    var list = Directory.GetFiles(parent)
                        .Where(f => Path.GetExtension(f).Equals(ext, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    list.Sort((a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));
                    return list;
                }
            }
            else if (Directory.Exists(sourcePath))
            {
                var list = Directory.GetDirectories(parent)
                    .Where(d =>
                    {
                        try { return Directory.EnumerateFiles(d).Any(f => ImageExts.Contains(Path.GetExtension(f))); }
                        catch { return false; }
                    })
                    .ToList();
                list.Sort((a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));
                return list;
            }
        }
        catch { }

        return [sourcePath];
    }

    public static List<(string Label, string Dir)> CollectLibraryRoots(BookReaderStoreData store)
    {
        var s = App.Settings.Data;
        var dl = s.DownloadsDir;
        var candidates = new List<(string Label, string Dir)>
        {
            ("Manhwa", s.DirManhwa),
            ("E-Kitap / Novel", s.DirEbooks),
            ("Manhua", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Manhua")),
            ("Manga", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Manga")),
            ("Novel", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Novel")),
            ("Kitap / Roman", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Kitap")),
        };
        foreach (var custom in store.CustomRoots)
        {
            if (!string.IsNullOrWhiteSpace(custom))
                candidates.Add((Path.GetFileName(custom.TrimEnd('\\', '/')), custom));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<(string Label, string Dir)>();
        foreach (var (label, dir) in candidates)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            var full = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (seen.Add(full)) unique.Add((label, full));
        }
        return unique;
    }

    public static string FormatProgressBadge(BookReaderStoreData store, string path)
    {
        if (!store.Books.TryGetValue(path, out var rec)) return "";
        if (rec.Percent >= 95) return "  ✓";
        if (rec.Percent > 0) return $"  %{rec.Percent}";
        return "";
    }

    public static int PopulateFolderTree(string folder, LibraryNodeItem parent, BookReaderStoreData store, string? filter)
    {
        string[] files;
        string[] dirs;
        try
        {
            files = Directory.GetFiles(folder);
            dirs = Directory.GetDirectories(folder);
        }
        catch { return 0; }

        Array.Sort(files, (a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));
        Array.Sort(dirs, (a, b) => CompareNatural(Path.GetFileName(a), Path.GetFileName(b)));

        int count = 0;
        int directImages = 0;

        foreach (var f in files)
        {
            var ext = Path.GetExtension(f);
            var stem = Path.GetFileNameWithoutExtension(f);
            if (ArchiveExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"{stem}  [CBZ]{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (TextExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"{stem}  [TXT]{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (PdfExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"{stem}  [PDF]{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (EpubExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"{stem}  [EPUB]{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (ImageExts.Contains(ext))
            {
                directImages++;
            }
        }

        if (directImages > 0)
        {
            var name = Path.GetFileName(folder);
            if (MatchesFilter(name, filter))
            {
                var badge = FormatProgressBadge(store, folder);
                parent.Children.Add(new LibraryNodeItem
                {
                    Label = $"{name}  ({directImages} s.){badge}",
                    FullPath = folder,
                    IsReadable = true
                });
                count++;
            }
        }

        foreach (var sd in dirs)
        {
            var subNode = new LibraryNodeItem { Label = Path.GetFileName(sd), FullPath = sd, IsReadable = false };
            int subCount = PopulateFolderTree(sd, subNode, store, filter);
            if (subCount > 0)
            {
                subNode.Label = $"{Path.GetFileName(sd)} ({subCount})";
                parent.Children.Add(subNode);
                count += subCount;
            }
        }

        return count;
    }

    private static bool MatchesFilter(string text, string? filter) =>
        string.IsNullOrWhiteSpace(filter) || text.Contains(filter, StringComparison.OrdinalIgnoreCase);

    public static BookReaderStoreData LoadStore()
    {
        try
        {
            if (File.Exists(StoreFilePath))
            {
                var rawJson = AetherV2.Core.LocalDataCrypto.ReadDecryptedText(StoreFilePath, out bool wasPlain);
                var data = JsonSerializer.Deserialize<BookReaderStoreData>(rawJson);
                if (data != null)
                {
                    data.Books = new Dictionary<string, BookProgressRecord>(data.Books, StringComparer.OrdinalIgnoreCase);
                    data.Bookmarks = data.Bookmarks != null
                        ? new Dictionary<string, List<BookBookmarkRecord>>(data.Bookmarks, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, List<BookBookmarkRecord>>(StringComparer.OrdinalIgnoreCase);
                    data.Highlights = data.Highlights != null
                        ? new Dictionary<string, List<BookHighlightRecord>>(data.Highlights, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, List<BookHighlightRecord>>(StringComparer.OrdinalIgnoreCase);
                    data.FavoriteBooks = data.FavoriteBooks != null
                        ? new HashSet<string>(data.FavoriteBooks, StringComparer.OrdinalIgnoreCase)
                        : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    data.PageBrightness = Math.Clamp(data.PageBrightness <= 0 ? 1.0 : data.PageBrightness, 0.45, 1.0);
                    if (wasPlain) SaveStore(data); // Auto-upgrade legacy plaintext progress file
                    try { if (File.Exists(LegacyProgressPath)) File.Delete(LegacyProgressPath); } catch { }
                    return data;
                }
            }
            // Migrate legacy simple ratio map if present
            if (File.Exists(LegacyProgressPath))
            {
                var legacy = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(LegacyProgressPath));
                var migrated = new BookReaderStoreData();
                if (legacy != null)
                {
                    foreach (var kv in legacy)
                    {
                        migrated.Books[kv.Key] = new BookProgressRecord
                        {
                            ScrollRatio = Math.Clamp(kv.Value, 0, 1),
                            Percent = (int)Math.Round(Math.Clamp(kv.Value, 0, 1) * 100),
                            UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                        };
                    }
                }
                return migrated;
            }
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(StoreFilePath) && AetherV2.Core.LocalDataCrypto.IsEncryptedText(File.ReadAllText(StoreFilePath, Encoding.UTF8)))
                    throw new InvalidOperationException("Şifreli kitap ilerleme verisi açılamadı; dosyanın korunması için okuma verileri yüklenmedi.", ex);
            }
            catch (InvalidOperationException) { throw; }
            catch { }
        }
        return new BookReaderStoreData();
    }

    public static void SaveStore(BookReaderStoreData store)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFilePath)!);
            AetherV2.Core.LocalDataCrypto.WriteEncryptedTextAtomic(StoreFilePath, JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private static async Task<string> ReadTextSmartEncodingAsync(string path, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        if (bytes.Length == 0) return "";
        // Detect UTF-8 / UTF-16 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        // Try strict UTF-8 first; if invalid byte sequences exist, fall back to Turkish ANSI (Windows-1254)
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(1254).GetString(bytes);
            }
            catch
            {
                return Encoding.UTF8.GetString(bytes);
            }
        }
    }

    private static string NormalizeZipRelativePath(string baseDir, string href)
    {
        var combined = string.IsNullOrEmpty(baseDir) ? href : $"{baseDir}/{href}";
        var stack = new List<string>();
        foreach (var part in combined.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
            else stack.Add(part);
        }
        return string.Join('/', stack);
    }

    public static string RepairMojibake(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // Common UTF-8 read as Latin-1 mojibake markers
        if (text.Contains("Ã") || text.Contains("Ä±") || text.Contains("ÅŸ") || text.Contains("â€™"))
        {
            try
            {
                var latin1 = Encoding.GetEncoding("ISO-8859-1");
                var bytes = latin1.GetBytes(text);
                var fixedText = Encoding.UTF8.GetString(bytes);
                if (!fixedText.Contains('\uFFFD')) return fixedText;
            }
            catch { }
        }
        return text;
    }

    /// <summary>
    /// Native zero-dependency EPUB 2/3 text extractor: follows container.xml -> OPF spine order
    /// and converts XHTML chapters into clean readable paragraphs.
    /// </summary>
    public static (string Text, List<EpubTocEntry> Toc) ExtractEpubWithToc(string epubPath)
    {
        var (text, toc, _) = ExtractEpubWithTocAndImages(epubPath);
        return (text, toc);
    }

    public static (string Text, List<EpubTocEntry> Toc, Dictionary<string, byte[]> Images) ExtractEpubWithTocAndImages(string epubPath)
    {
        var toc = new List<EpubTocEntry>();
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var zip = ZipFile.OpenRead(epubPath);
            string? opfPath = null;
            var container = zip.GetEntry("META-INF/container.xml");
            if (container != null)
            {
                using var cs = container.Open();
                var cdoc = XDocument.Load(cs);
                opfPath = cdoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
            }

            var chapterPaths = new List<string>();
            if (!string.IsNullOrWhiteSpace(opfPath))
            {
                var opfEntry = zip.GetEntry(opfPath);
                if (opfEntry != null)
                {
                    var opfDir = Path.GetDirectoryName(opfPath)?.Replace('\\', '/') ?? "";
                    using var os = opfEntry.Open();
                    var odoc = XDocument.Load(os);
                    var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in odoc.Descendants().Where(e => e.Name.LocalName == "item"))
                    {
                        var id = item.Attribute("id")?.Value;
                        var href = item.Attribute("href")?.Value;
                        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(href))
                            manifest[id] = href;
                    }

                    foreach (var itemref in odoc.Descendants().Where(e => e.Name.LocalName == "itemref"))
                    {
                        var idref = itemref.Attribute("idref")?.Value ?? "";
                        if (manifest.TryGetValue(idref, out var href) && !string.IsNullOrWhiteSpace(href))
                        {
                            var cleanHref = Uri.UnescapeDataString(href.Split('#')[0]);
                            chapterPaths.Add(NormalizeZipRelativePath(opfDir, cleanHref));
                        }
                    }
                }
            }

            if (chapterPaths.Count == 0)
            {
                chapterPaths = zip.Entries
                    .Where(e => e.FullName.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase) ||
                                e.FullName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                                e.FullName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.FullName)
                    .OrderBy(n => n, Comparer<string>.Create(CompareNatural))
                    .ToList();
            }

            var imgTagRe = new Regex(@"<(?:img|image)\b[^>]*(?:src|href)\s*=\s*[""']([^""']+)[""'][^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            var sb = new StringBuilder();
            int paraCount = 0;
            int chapNum = 0;
            foreach (var cp in chapterPaths)
            {
                var entry = zip.GetEntry(cp) ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(cp, StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                using var es = entry.Open();
                using var sr = new StreamReader(es, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var html = sr.ReadToEnd();
                var chapDir = Path.GetDirectoryName(cp)?.Replace('\\', '/') ?? "";

                var hMatch = Regex.Match(html, @"<h[1-3][^>]*>([\s\S]*?)</h[1-3]>", RegexOptions.IgnoreCase);
                string heading = hMatch.Success
                    ? System.Net.WebUtility.HtmlDecode(Regex.Replace(hMatch.Groups[1].Value, "<[^>]+>", "")).Trim()
                    : "";

                html = Regex.Replace(html, @"<(script|style|head)[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);

                // Preserve embedded illustrations (<img> / SVG <image>) as inline markers before stripping tags
                html = imgTagRe.Replace(html, m =>
                {
                    var rawRef = Uri.UnescapeDataString(m.Groups[1].Value.Split('#')[0].Trim());
                    if (string.IsNullOrWhiteSpace(rawRef) || rawRef.StartsWith("http", StringComparison.OrdinalIgnoreCase) || rawRef.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                        return "";
                    var imgPath = NormalizeZipRelativePath(chapDir, rawRef);
                    var imgEntry = zip.GetEntry(imgPath) ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(imgPath, StringComparison.OrdinalIgnoreCase));
                    if (imgEntry == null || imgEntry.Length <= 256 || imgEntry.Length > 18 * 1024 * 1024)
                        return "";
                    if (!images.ContainsKey(imgEntry.FullName) && images.Count < 80)
                    {
                        try
                        {
                            using var ims = imgEntry.Open();
                            using var buf = new MemoryStream((int)imgEntry.Length);
                            ims.CopyTo(buf);
                            images[imgEntry.FullName] = buf.ToArray();
                        }
                        catch { return ""; }
                    }
                    return $"\n\n[[AETHER_IMG:{imgEntry.FullName}]]\n\n";
                });

                html = Regex.Replace(html, @"</(p|div|h[1-6]|li|br|tr)>", "\n\n", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<[^>]+>", "");
                var decoded = System.Net.WebUtility.HtmlDecode(html);
                var cleaned = Regex.Replace(decoded, @"\n{3,}", "\n\n").Trim();
                if (!string.IsNullOrWhiteSpace(cleaned))
                {
                    chapNum++;
                    if (sb.Length > 0) { sb.Append("\n\n──────────\n\n"); paraCount++; }
                    var tocTitle = !string.IsNullOrWhiteSpace(heading) && heading.Length <= 80
                        ? RepairMojibake(heading)
                        : $"Bölüm {chapNum}";
                    toc.Add(new EpubTocEntry(tocTitle, paraCount));

                    var cleanParas = cleaned.Replace("\r\n", "\n")
                        .Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries)
                        .Select(p => p.Trim())
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .Select(p => (p.StartsWith("[[AETHER_IMG:", StringComparison.Ordinal) && p.EndsWith("]]", StringComparison.Ordinal))
                            ? p
                            : RepairMojibake(p))
                        .ToList();
                    sb.Append(string.Join("\n\n", cleanParas));
                    paraCount += cleanParas.Count;
                }
            }
            return (sb.Length > 0 ? sb.ToString() : "EPUB içinde okunabilir metin bulunamadı.", toc, images);
        }
        catch (Exception ex)
        {
            return ($"EPUB okunamadı: {ex.Message}", toc, images);
        }
    }

    public static string ExtractEpubPlainText(string epubPath) => ExtractEpubWithToc(epubPath).Text;

    private static string ExtractFb2Text(string xmlRaw)
    {
        try
        {
            var doc = XDocument.Parse(xmlRaw);
            var body = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "body") ?? doc.Root;
            if (body == null) return RepairMojibake(xmlRaw);
            var sb = new StringBuilder();
            foreach (var el in body.Descendants())
            {
                var ln = el.Name.LocalName;
                if (ln == "title")
                {
                    var t = string.Join(" ", el.Descendants().Where(x => x.Name.LocalName == "p").Select(x => x.Value.Trim())).Trim();
                    if (!string.IsNullOrWhiteSpace(t))
                        sb.AppendLine($"────  {RepairMojibake(t)}  ────").AppendLine();
                }
                else if (ln == "p" && el.Parent?.Name.LocalName != "title")
                {
                    var txt = el.Value.Trim();
                    if (!string.IsNullOrWhiteSpace(txt))
                        sb.AppendLine(RepairMojibake(txt)).AppendLine();
                }
            }
            return sb.Length > 0 ? sb.ToString() : RepairMojibake(xmlRaw);
        }
        catch { return RepairMojibake(xmlRaw); }
    }

    private static string FormatMarkdownAsNovel(string mdRaw)
    {
        var lines = mdRaw.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (string.IsNullOrEmpty(t)) { sb.AppendLine(); continue; }
            if (t.StartsWith('#'))
            {
                var heading = t.TrimStart('#', ' ');
                sb.AppendLine().AppendLine($"────  {RepairMojibake(heading)}  ────").AppendLine();
                continue;
            }
            t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]+\)", "$1");
            t = t.Replace("**", "").Replace("__", "");
            sb.AppendLine(RepairMojibake(t));
        }
        return sb.ToString();
    }
}
