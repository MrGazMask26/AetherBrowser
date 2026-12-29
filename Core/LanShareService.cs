using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AetherV2.Core;

public sealed record LanSharedTab(string Title, string Url, bool IsActive);

/// <summary>
/// Cloud-free, zero-dependency Local-Network (LAN / Wi-Fi) Tab Sharing server.
/// Uses raw TcpListener (requires NO admin/urlacl permissions on Windows) to serve a mobile-friendly
/// web UI on http://&lt;LocalIP&gt;:&lt;Port&gt;/ where phones/tablets on the same Wi-Fi can:
/// 1) Open Aether's active tab or any open tab with 1 tap
/// 2) Send any link or text back to Aether PC to open immediately in a new tab.
/// </summary>
public sealed class LanShareService : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Func<List<LanSharedTab>>? _tabsProvider;
    private string _accessToken = "";

    public event Action<string, string>? LinkReceivedFromDevice;
    public string ShareUrl { get; private set; } = "";
    public bool IsRunning { get; private set; }

    public string Start(Func<List<LanSharedTab>> tabsProvider)
    {
        Stop();
        _tabsProvider = tabsProvider;
        _cts = new CancellationTokenSource();
        _accessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        var ip = GetLocalLanIpv4() ?? "127.0.0.1";
        _listener = new TcpListener(IPAddress.Any, 0);
        _listener.Start();
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        ShareUrl = $"http://{ip}:{port}/?key={_accessToken}";
        IsRunning = true;
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        return ShareUrl;
    }

    public void Stop()
    {
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _accessToken = "";
        ShareUrl = "";
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client), ct);
            }
            catch { break; }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var request = new MemoryStream();
                var buf = new byte[4096];
                int headerEnd = -1;
                int expectedLength = -1;
                while (request.Length < 1_048_576)
                {
                    int read = await stream.ReadAsync(buf, timeout.Token);
                    if (read <= 0) return;
                    request.Write(buf, 0, read);
                    var bytes = request.ToArray();
                    if (headerEnd < 0)
                    {
                        headerEnd = FindHeaderEnd(bytes);
                        if (headerEnd >= 0)
                        {
                            var headerText = Encoding.UTF8.GetString(bytes, 0, headerEnd);
                            expectedLength = 0;
                            foreach (var line in headerText.Split("\r\n").Skip(1))
                            {
                                var colon = line.IndexOf(':');
                                if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                                    int.TryParse(line[(colon + 1)..].Trim(), out var bodyLength))
                                    expectedLength = Math.Clamp(bodyLength, 0, 65536);
                            }
                        }
                    }
                    if (headerEnd >= 0 && bytes.Length >= headerEnd + 4 + expectedLength) break;
                }

                var reqBytes = request.ToArray();
                if (headerEnd < 0) { await WriteResponseAsync(stream, "400 Bad Request", "text/plain", "Invalid request"); return; }
                var reqText = Encoding.UTF8.GetString(reqBytes, 0, headerEnd);
                var firstLine = reqText.Split("\r\n", 2)[0];
                var parts = firstLine.Split(' ');
                if (parts.Length < 2) return;
                string method = parts[0];
                string path = parts[1];
                var query = path.Contains('?') ? path[(path.IndexOf('?') + 1)..] : "";
                string presentedKey = query.Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Split('=', 2))
                    .Where(p => p.Length == 2 && Uri.UnescapeDataString(p[0]) == "key")
                    .Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault() ?? "";
                var expectedKeyBytes = Encoding.UTF8.GetBytes(_accessToken);
                var presentedKeyBytes = Encoding.UTF8.GetBytes(presentedKey);
                if (expectedKeyBytes.Length == 0 || !CryptographicOperations.FixedTimeEquals(expectedKeyBytes, presentedKeyBytes))
                {
                    await WriteResponseAsync(stream, "403 Forbidden", "text/plain; charset=utf-8", "Paylaşım anahtarı geçersiz.");
                    return;
                }

                if (method == "POST" && path.StartsWith("/push"))
                {
                    var bodyStart = headerEnd + 4;
                    var body = Encoding.UTF8.GetString(reqBytes, bodyStart, Math.Max(0, Math.Min(expectedLength, reqBytes.Length - bodyStart))).Trim();
                    string url = "";
                    try
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.TryGetProperty("url", out var u)) url = (u.GetString() ?? "").Trim();
                    }
                    catch
                    {
                        await WriteResponseAsync(stream, "400 Bad Request", "application/json; charset=utf-8", "{\"ok\":false}");
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(url))
                    {
                        await WriteResponseAsync(stream, "400 Bad Request", "application/json; charset=utf-8", "{\"ok\":false}");
                        return;
                    }
                    var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "Cihaz";
                    LinkReceivedFromDevice?.Invoke(url, remoteIp);
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                    return;
                }

                var tabs = _tabsProvider?.Invoke() ?? [];
                string html = BuildMobileShareHtml(tabs);
                await WriteResponseAsync(stream, "200 OK", "text/html; charset=utf-8", html);
            }
            catch { }
        }
    }

    private static int FindHeaderEnd(byte[] bytes)
    {
        for (int i = 0; i <= bytes.Length - 4; i++)
            if (bytes[i] == 13 && bytes[i + 1] == 10 && bytes[i + 2] == 13 && bytes[i + 3] == 10) return i;
        return -1;
    }

    private static async Task WriteResponseAsync(NetworkStream stream, string status, string contentType, string body)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var hdr = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n";
        var hdrBytes = Encoding.ASCII.GetBytes(hdr);
        await stream.WriteAsync(hdrBytes);
        await stream.WriteAsync(bodyBytes);
    }

    private static string BuildMobileShareHtml(List<LanSharedTab> tabs)
    {
        var sb = new StringBuilder();
        sb.Append("""
<!doctype html><html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Aether LAN Paylaşım</title>
<style>
body{margin:0;background:#0b0e17;color:#f1f5f9;font-family:-apple-system,Segoe UI,sans-serif;padding:18px;max-width:640px;margin:0 auto}
.hdr{display:flex;align-items:center;gap:10px;margin-bottom:16px}
.badge{background:#312e81;color:#c4b5fd;padding:3px 10px;border-radius:99px;font-size:12px;font-weight:700}
.card{background:#131828;border:1px solid #25304d;border-radius:14px;padding:14px;margin-bottom:14px}
h3{margin:0 0 10px;font-size:14px;color:#a5b4fc}
.tab{display:block;padding:10px 12px;background:#0d111d;border:1px solid #1f2942;border-radius:10px;margin-bottom:8px;text-decoration:none;color:#e2e8f0}
.tab.active{border-color:#8b5cf6;background:#191533}
.tab b{display:block;font-size:13.5px;margin-bottom:3px;word-break:break-word}
.tab span{display:block;font-size:11px;color:#94a3b8;word-break:break-all}
input{width:100%;box-sizing:border-box;background:#0b0e17;border:1px solid #334155;color:#fff;padding:11px;border-radius:10px;font-size:14px;margin-bottom:10px}
button{width:100%;background:linear-gradient(135deg,#7c3aed,#4f46e5);border:none;color:#fff;padding:12px;border-radius:10px;font-size:14px;font-weight:700;cursor:pointer}
#st{margin-top:8px;font-size:12.5px;color:#34d399;text-align:center}
</style></head><body>
<div class="hdr"><div style="font-size:24px">📡</div><div><div style="font-weight:800;font-size:18px">Aether LAN Sekme Paylaşımı</div><span class="badge">Bulutsuz • Yerel Wi-Fi</span></div></div>
<div class="card"><h3>📲 Bu Cihazdan PC'ye Link / Sekme Gönder</h3>
<input id="u" type="url" placeholder="https://... veya aranacak metin yazın">
<button onclick="sendUrl()">🚀 PC'de Yeni Sekmede Aç</button><div id="st"></div></div>
<div class="card"><h3>💻 PC'deki Açık Sekmeler</h3>
""");
        foreach (var t in tabs)
        {
            var cls = t.IsActive ? "tab active" : "tab";
            var tag = t.IsActive ? "★ " : "";
            sb.Append($"<a class=\"{cls}\" href=\"{WebUtility.HtmlEncode(t.Url)}\"><b>{tag}{WebUtility.HtmlEncode(t.Title)}</b><span>{WebUtility.HtmlEncode(t.Url)}</span></a>");
        }
        sb.Append("""
</div>
<script>
async function sendUrl(){
  const v = document.getElementById('u').value.trim(); if(!v) return;
  const st = document.getElementById('st'); st.textContent = 'Gönderiliyor...';
  try {
    const key = new URLSearchParams(location.search).get('key') || '';
    const response = await fetch('/push?key='+encodeURIComponent(key),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({url:v})});
    if(!response.ok) throw new Error('HTTP '+response.status);
    st.textContent = '✅ PC tarayıcısında açıldı!'; document.getElementById('u').value='';
  } catch(e){ st.textContent = '❌ Gönderilemedi'; }
}
</script></body></html>
""");
        return sb.ToString();
    }

    public static string? GetLocalLanIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var desc = ni.Description.ToLowerInvariant();
                if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vbox") || desc.Contains("hyper-v")) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172."))
                        return ip;
                }
            }
        }
        catch { }
        return null;
    }

    public void Dispose() => Stop();
}
