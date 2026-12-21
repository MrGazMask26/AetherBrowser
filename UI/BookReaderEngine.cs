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

public sealed class BookReaderStoreData
{
    public string? LastOpened { get; set; }
    public List<string> CustomRoots { get; set; } = [];
    public Dictionary<string, BookProgressRecord> Books { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<BookBookmarkRecord>> Bookmarks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string PreferredMode { get; set; } = nameof(BookReadingMode.Webtoon);
    public double PreferredZoom { get; set; } = 1.0;
    public double AutoScrollSpeed { get; set; } = 3.0;
    public bool MangaRtl { get; set; } = false;
    public bool CoverPageOffset { get; set; } = false;
    public string EyeCareFilter { get; set; } = "none"; // "none" | "sepia" | "dim" | "amber"
    public string NovelTheme { get; set; } = "night"; // "night" | "sepia" | "amoled" | "paper"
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
    public List<string> PageEntries { get; } = [];

    // Bounded LRU cache of decoded frozen BitmapImages (keyed by page index)
    private readonly ConcurrentDictionary<int, BitmapImage> _decoded = new();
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
                try { _ioLock.Release(); } catch (ObjectDisposedException) { }
            }
        }

        if (rawBytes == null || rawBytes.Length == 0 || ct.IsCancellationRequested || _disposed) return null;

        var decoded = BookReaderEngine.DecodeFrozenBitmap(rawBytes);
        if (decoded == null) return null;

        _decoded[pageIndex] = decoded;
        _lastTouch[pageIndex] = Environment.TickCount64;
        TrimCacheIfNeeded(keepAround: pageIndex);
        return decoded;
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
        _lastTouch.Clear();
        bool taken = false;
        try
        {
            taken = _ioLock.Wait(250);
            try { _zip?.Dispose(); } catch { }
            _zip = null;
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
        { ".txt" };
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

    public static BitmapImage? DecodeFrozenBitmap(byte[] data, int decodePixelWidth = 0)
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
            return bmp;
        }
        catch { return null; }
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
                    var epubText = ExtractEpubPlainText(path);
                    return new BookChapterSession(path, false, false, true, epubText, []);
                }
                if (TextExts.Contains(ext))
                {
                    var raw = await ReadTextSmartEncodingAsync(path, ct).ConfigureAwait(false);
                    return new BookChapterSession(path, false, false, true, RepairMojibake(raw), []);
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
            ("📘 Manhwa", s.DirManhwa),
            ("📚 E-Kitap / Novel", s.DirEbooks),
            ("📙 Manhua", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Manhua")),
            ("📗 Manga", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Manga")),
            ("📖 Novel", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Novel")),
            ("📕 Kitap / Roman", string.IsNullOrWhiteSpace(dl) ? "" : Path.Combine(dl, "Kitap")),
            ("📂 İndirilenler", dl),
        };
        foreach (var custom in store.CustomRoots)
        {
            if (!string.IsNullOrWhiteSpace(custom))
                candidates.Add(($"📁 {Path.GetFileName(custom.TrimEnd('\\', '/'))}", custom));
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
                parent.Children.Add(new LibraryNodeItem { Label = $"📖 {stem}{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (TextExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"📝 {stem}{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (PdfExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"📕 {stem}{badge}", FullPath = f, IsReadable = true });
                count++;
            }
            else if (EpubExts.Contains(ext))
            {
                if (!MatchesFilter(stem, filter)) continue;
                var badge = FormatProgressBadge(store, f);
                parent.Children.Add(new LibraryNodeItem { Label = $"📗 {stem}{badge}", FullPath = f, IsReadable = true });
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
                    Label = $"🖼 {name} ({directImages} sayfa){badge}",
                    FullPath = folder,
                    IsReadable = true
                });
                count++;
            }
        }

        foreach (var sd in dirs)
        {
            var subNode = new LibraryNodeItem { Label = $"📁 {Path.GetFileName(sd)}", FullPath = sd, IsReadable = false };
            int subCount = PopulateFolderTree(sd, subNode, store, filter);
            if (subCount > 0)
            {
                subNode.Label = $"📁 {Path.GetFileName(sd)} ({subCount})";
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
        catch { }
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
    public static string ExtractEpubPlainText(string epubPath)
    {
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

            var sb = new StringBuilder();
            foreach (var cp in chapterPaths)
            {
                var entry = zip.GetEntry(cp) ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(cp, StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;
                using var es = entry.Open();
                using var sr = new StreamReader(es, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var html = sr.ReadToEnd();
                html = Regex.Replace(html, @"<(script|style|head)[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"</(p|div|h[1-6]|li|br|tr)>", "\n\n", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
                html = Regex.Replace(html, @"<[^>]+>", "");
                var decoded = System.Net.WebUtility.HtmlDecode(html);
                var cleaned = Regex.Replace(decoded, @"\n{3,}", "\n\n").Trim();
                if (!string.IsNullOrWhiteSpace(cleaned))
                {
                    if (sb.Length > 0) sb.Append("\n\n──────────\n\n");
                    sb.Append(cleaned);
                }
            }
            return sb.Length > 0 ? RepairMojibake(sb.ToString()) : "EPUB içinde okunabilir metin bulunamadı.";
        }
        catch (Exception ex)
        {
            return $"EPUB okunamadı: {ex.Message}";
        }
    }
}
