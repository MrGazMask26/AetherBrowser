using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace AetherPlayer.Core;

public sealed record SyncPacket(
    string Type,
    long TimeMs,
    bool IsPlaying,
    double Rate,
    string? StreamUrl = null,
    string? MediaTitle = null,
    string? SenderId = null);

/// <summary>
/// LAN / Direct IP WatchTogether (Sync-Play) service with built-in zero-admin HTTP/1.1 Range Media Server.
/// Host listens on TCP 47820 (sync) + TCP 47821 (LAN media streaming so phones/peers automatically play the host's local file!).
/// </summary>
public sealed class WatchTogetherService : IDisposable
{
    public string LocalSenderId { get; } = Guid.NewGuid().ToString("N")[..8];
    private TcpListener? _listener;
    private TcpListener? _mediaListener;
    private readonly List<StreamWriter> _clientWriters = [];
    private TcpClient? _client;
    private StreamWriter? _serverWriter;
    private CancellationTokenSource? _cts;
    private readonly object _lock = new();

    private string _hostIp = "127.0.0.1";
    private int _syncPort = 47820;
    private int _mediaPort = 47821;
    private volatile string _hostedLocalFile = "";
    private volatile string _hostedMediaToken = "";

    public bool IsActive => _listener != null || _client != null;
    public bool IsHost => _listener != null;
    public string StatusText { get; private set; } = "Bağlı değil";
    public int ConnectedPeersCount { get { lock (_lock) return _clientWriters.Count; } }

    public event Action<SyncPacket>? OnRemoteSync;
    public event Action<string>? OnStatusChanged;
    public event Action? OnPeerConnected;
    public event Action? OnSyncRequested;

    /// <summary>
    /// Updates the local file served over LAN HTTP (port 47821) so joined mobile/PC peers can stream it directly.
    /// </summary>
    public string? SetHostedLocalMedia(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            _hostedLocalFile = "";
            _hostedMediaToken = "";
            return null;
        }
        if (!string.Equals(_hostedLocalFile, filePath, StringComparison.OrdinalIgnoreCase))
        {
            _hostedLocalFile = filePath;
            _hostedMediaToken = Guid.NewGuid().ToString("N")[..8];
        }
        return IsHost ? $"http://{_hostIp}:{_mediaPort}/media?v={_hostedMediaToken}" : null;
    }

    public string? GetHostedMediaUrl() =>
        (IsHost && !string.IsNullOrWhiteSpace(_hostedLocalFile) && File.Exists(_hostedLocalFile))
            ? $"http://{_hostIp}:{_mediaPort}/media?v={_hostedMediaToken}"
            : null;

    public string StartHost(int port = 47820)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _syncPort = port;
        _mediaPort = port + 1;
        _hostIp = GetLocalIpv4();

        _listener = new TcpListener(IPAddress.Any, _syncPort);
        _listener.Start();

        // Start zero-admin LAN HTTP/1.1 Range media server for sharing local files with mobile/PC peers
        try
        {
            _mediaListener = new TcpListener(IPAddress.Any, _mediaPort);
            _mediaListener.Start();
            _ = Task.Run(() => RunMediaServerLoopAsync(_mediaListener, ct), ct);
        }
        catch
        {
            try { _mediaListener?.Stop(); } catch { }
            _mediaListener = null;
        }

        StatusText = $"Oda Aktif: {_hostIp}:{_syncPort}";
        OnStatusChanged?.Invoke(StatusText);

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var tcp = await _listener.AcceptTcpClientAsync(ct);
                    _ = HandlePeerAsync(tcp, ct, isHostPeer: true);
                }
                catch { break; }
            }
        }, ct);

        return $"{_hostIp}:{_syncPort}";
    }

    public async Task<(bool Ok, string Message)> ConnectAsync(string hostPort)
    {
        Stop();
        try
        {
            var parts = hostPort.Trim().Split(':');
            string host = parts[0];
            int port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 47820;

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _client = new TcpClient { NoDelay = true };
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(6));
            await _client.ConnectAsync(host, port, connectCts.Token);

            var stream = _client.GetStream();
            _serverWriter = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
            StatusText = $"Odaya Bağlı: {host}:{port}";
            OnStatusChanged?.Invoke(StatusText);

            _ = HandlePeerAsync(_client, ct, isHostPeer: false);
            return (true, StatusText);
        }
        catch (Exception ex)
        {
            Stop();
            return (false, "Bağlantı hatası: " + ex.Message);
        }
    }

    public void Broadcast(SyncPacket pkt)
    {
        if (!IsActive) return;
        var json = JsonSerializer.Serialize(pkt);
        _ = Task.Run(() =>
        {
            lock (_lock)
            {
                if (_serverWriter != null)
                {
                    try { _serverWriter.WriteLine(json); } catch { }
                }
                for (int i = _clientWriters.Count - 1; i >= 0; i--)
                {
                    try { _clientWriters[i].WriteLine(json); }
                    catch { _clientWriters.RemoveAt(i); }
                }
            }
        });
    }

    private async Task HandlePeerAsync(TcpClient tcp, CancellationToken ct, bool isHostPeer)
    {
        StreamWriter? writer = null;
        try
        {
            tcp.NoDelay = true;
            var ns = tcp.GetStream();
            using var reader = new StreamReader(ns, Encoding.UTF8);
            if (isHostPeer)
            {
                writer = new StreamWriter(ns, Encoding.UTF8) { AutoFlush = true };
                lock (_lock) _clientWriters.Add(writer);
                OnStatusChanged?.Invoke($"{StatusText} ({ConnectedPeersCount} izleyici)");
                OnPeerConnected?.Invoke();
            }

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                var pkt = JsonSerializer.Deserialize<SyncPacket>(line);
                if (pkt != null && !string.Equals(pkt.SenderId, LocalSenderId, StringComparison.Ordinal))
                {
                    // Host-only authority: Host ONLY responds to "request_sync" from Clients, NEVER accepts client play/pause/seek overrides!
                    if (isHostPeer)
                    {
                        if (string.Equals(pkt.Type, "request_sync", StringComparison.OrdinalIgnoreCase))
                            OnSyncRequested?.Invoke();
                        continue;
                    }
                    OnRemoteSync?.Invoke(pkt);
                }
            }
        }
        catch { }
        finally
        {
            if (writer != null)
            {
                int remaining;
                lock (_lock)
                {
                    _clientWriters.Remove(writer);
                    remaining = _clientWriters.Count;
                }
                try { writer.Dispose(); } catch { }
                if (isHostPeer && _listener != null)
                    OnStatusChanged?.Invoke($"{StatusText} ({remaining} izleyici)");
            }
            try { tcp.Close(); } catch { }
            if (!isHostPeer && ReferenceEquals(_client, tcp))
                Stop();
        }
    }

    // === Built-in Zero-Admin HTTP/1.1 Range Media Server (Port 47821) ===
    private async Task RunMediaServerLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => ServeMediaClientAsync(client, ct), ct);
            }
            catch { break; }
        }
    }

    private async Task ServeMediaClientAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                using var ns = client.GetStream();
                using var reader = new StreamReader(ns, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

                var reqLine = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(reqLine)) return;

                string? rangeHeader = null;
                while (true)
                {
                    var hdr = await reader.ReadLineAsync(ct);
                    if (string.IsNullOrEmpty(hdr)) break;
                    if (hdr.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        rangeHeader = hdr[6..].Trim();
                }

                var filePath = _hostedLocalFile;
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    var notFound = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await ns.WriteAsync(notFound, ct);
                    return;
                }

                var fi = new FileInfo(filePath);
                long fileLen = fi.Length;
                long start = 0;
                long end = fileLen - 1;
                bool isPartial = false;

                if (!string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    var spec = rangeHeader[6..].Split(',')[0].Trim();
                    var dash = spec.IndexOf('-');
                    if (dash >= 0)
                    {
                        var sPart = spec[..dash].Trim();
                        var ePart = spec[(dash + 1)..].Trim();
                        if (long.TryParse(sPart, out var sVal)) start = Math.Clamp(sVal, 0, Math.Max(0, fileLen - 1));
                        if (long.TryParse(ePart, out var eVal)) end = Math.Clamp(eVal, start, Math.Max(0, fileLen - 1));
                        isPartial = true;
                    }
                }

                long contentLen = Math.Max(0, end - start + 1);
                string mime = GetMimeType(filePath);
                var sb = new StringBuilder();
                sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
                sb.Append($"Content-Type: {mime}\r\n");
                sb.Append("Accept-Ranges: bytes\r\n");
                sb.Append($"Content-Length: {contentLen}\r\n");
                if (isPartial) sb.Append($"Content-Range: bytes {start}-{end}/{fileLen}\r\n");
                sb.Append("Connection: close\r\n\r\n");

                var hdrBytes = Encoding.ASCII.GetBytes(sb.ToString());
                await ns.WriteAsync(hdrBytes, ct);

                if (reqLine.StartsWith("HEAD ", StringComparison.OrdinalIgnoreCase)) return;

                await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
                fs.Seek(start, SeekOrigin.Begin);
                var buf = new byte[65536];
                long remaining = contentLen;
                while (remaining > 0 && !ct.IsCancellationRequested)
                {
                    int toRead = (int)Math.Min(buf.Length, remaining);
                    int read = await fs.ReadAsync(buf.AsMemory(0, toRead), ct);
                    if (read <= 0) break;
                    await ns.WriteAsync(buf.AsMemory(0, read), ct);
                    remaining -= read;
                }
            }
        }
        catch { }
    }

    private static string GetMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".avi" => "video/x-msvideo",
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".wav" => "audio/wav",
        ".ogg" or ".oga" => "audio/ogg",
        ".opus" => "audio/opus",
        ".m4a" or ".aac" => "audio/mp4",
        _ => "application/octet-stream"
    };

    public void Stop()
    {
        try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
        _cts = null;
        try { _listener?.Stop(); } catch { }
        _listener = null;
        try { _mediaListener?.Stop(); } catch { }
        _mediaListener = null;
        lock (_lock)
        {
            foreach (var w in _clientWriters) { try { w.Dispose(); } catch { } }
            _clientWriters.Clear();
            try { _serverWriter?.Dispose(); } catch { }
            _serverWriter = null;
        }
        try { _client?.Close(); _client?.Dispose(); } catch { }
        _client = null;
        StatusText = "Bağlı değil";
        OnStatusChanged?.Invoke(StatusText);
    }

    private static string GetLocalIpv4()
    {
        try
        {
            using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udp.Connect("8.8.8.8", 65530);
            if (udp.LocalEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address))
                return ep.Address.ToString();
        }
        catch { }
        try
        {
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip.ToString();
            }
        }
        catch { }
        return "127.0.0.1";
    }

    public void Dispose() => Stop();
}
