using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace AetherPlayer.Core;

public sealed record SyncPacket(string Type, long TimeMs, bool IsPlaying, double Rate, string? StreamUrl = null);

/// <summary>
/// Lightweight LAN / Direct IP WatchTogether (Sync-Play) service.
/// Host listens on a TCP port; clients connect and automatically stay synchronized on Play, Pause, Seek, and Speed.
/// </summary>
public sealed class WatchTogetherService : IDisposable
{
    private TcpListener? _listener;
    private readonly List<StreamWriter> _clientWriters = [];
    private TcpClient? _client;
    private StreamWriter? _serverWriter;
    private CancellationTokenSource? _cts;
    private readonly object _lock = new();

    public bool IsActive => _listener != null || _client != null;
    public bool IsHost => _listener != null;
    public string StatusText { get; private set; } = "Bağlı değil";

    public event Action<SyncPacket>? OnRemoteSync;
    public event Action<string>? OnStatusChanged;
    public event Action? OnPeerConnected;

    public string StartHost(int port = 47820)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        var ip = GetLocalIpv4();
        StatusText = $"Oda Aktif: {ip}:{port}";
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

        return $"{ip}:{port}";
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
                OnStatusChanged?.Invoke($"{StatusText} ({_clientWriters.Count} izleyici)");
                OnPeerConnected?.Invoke();
            }

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                var pkt = JsonSerializer.Deserialize<SyncPacket>(line);
                if (pkt != null)
                {
                    OnRemoteSync?.Invoke(pkt);
                    // Host relays client actions to other peers
                    if (isHostPeer)
                    {
                        lock (_lock)
                        {
                            foreach (var w in _clientWriters)
                            {
                                if (!ReferenceEquals(w, writer))
                                    try { w.WriteLine(line); } catch { }
                            }
                        }
                    }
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

    public void Stop()
    {
        try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
        _cts = null;
        try { _listener?.Stop(); } catch { }
        _listener = null;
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
