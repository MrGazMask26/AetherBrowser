using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AetherV2.Core;

public class FaviconService
{
    private readonly string _cacheDir;
    private readonly ConcurrentDictionary<string, BitmapImage> _mem = new();
    private readonly ConcurrentDictionary<string, byte> _inflight = new();
    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(6) };

    public event Action<string, BitmapImage>? FaviconLoaded;

    public FaviconService(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
    }

    public static string DomainForUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) &&
            (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
        {
            return u.Host.ToLowerInvariant();
        }
        return "";
    }

    private string CachePath(string domain)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(domain)))[..16];
        return Path.Combine(_cacheDir, $"{hash}.png");
    }

    public BitmapImage? GetIcon(string url)
    {
        var domain = DomainForUrl(url);
        if (string.IsNullOrEmpty(domain)) return null;
        if (_mem.TryGetValue(domain, out var cached)) return cached;

        var fp = CachePath(domain);
        if (File.Exists(fp))
        {
            var img = LoadImageFromBytes(File.ReadAllBytes(fp));
            if (img != null)
            {
                _mem[domain] = img;
                return img;
            }
        }

        if (_inflight.TryAdd(domain, 1))
        {
            _ = FetchAsync(domain, fp);
        }
        return null;
    }

    private async Task FetchAsync(string domain, string fp)
    {
        try
        {
            var urls = new[]
            {
                $"https://www.google.com/s2/favicons?domain={domain}&sz=32",
                $"https://{domain}/favicon.ico"
            };
            byte[]? data = null;
            foreach (var u in urls)
            {
                try
                {
                    var bytes = await _http.GetByteArrayAsync(u);
                    if (bytes.Length > 40) { data = bytes; break; }
                }
                catch { }
            }
            if (data != null)
            {
                try { await File.WriteAllBytesAsync(fp, data); } catch { }
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        var img = LoadImageFromBytes(data);
                        if (img != null)
                        {
                            _mem[domain] = img;
                            FaviconLoaded?.Invoke(domain, img);
                        }
                    }
                    catch { }
                });
            }
        }
        finally
        {
            _inflight.TryRemove(domain, out _);
        }
    }

    private static BitmapImage? LoadImageFromBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 16;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
