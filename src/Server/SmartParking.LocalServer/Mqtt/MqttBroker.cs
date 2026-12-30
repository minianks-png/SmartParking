using System.Net;
using System.Net.Sockets;
using System.Text;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Mqtt;

/// <summary>
/// Broker MQTT 3.1.1 nhỏ gọn cho phòng lab: clean session, QoS 0/1, retained, wildcard +/#, last will, ping.
/// Không hỗ trợ TLS, MQTT 5, QoS 2 và persistent session.
/// </summary>
public sealed class MqttBroker : IDisposable
{
    private const int MaxPeers = 200, MaxRetained = 1024, MaxTrace = 300;

    private readonly TcpListener _listener;
    private readonly Func<string, byte[], bool> _handler;
    private readonly Func<string, bool> _publishAllowed;
    private readonly Dictionary<string, MqttPeer> _peers = [];
    private readonly Dictionary<string, (byte[] Payload, int Qos)> _retained = [];
    private readonly LinkedList<object> _trace = new();
    private readonly Lock _lock = new();
    private readonly long _started = Environment.TickCount64;
    private int _connections;
    private long _received, _published, _rejected;
    private volatile bool _stopping;

    /// <summary>Báo khi một client kết nối hoặc rời đi (online = false, clean = client có chào tạm biệt).</summary>
    public event Action<string, string, bool, bool>? ClientChanged;

    public string Username { get; }
    public string Password { get; }
    public bool TrustLoopback { get; }
    public IPEndPoint EndPoint { get; }

    /// <param name="handler">Xử lý bản tin từ client; trả false để từ chối.</param>
    public MqttBroker(IPAddress address, int port, Func<string, byte[], bool> handler, Func<string, bool> publishAllowed, AccessConfig access)
    {
        (_handler, _publishAllowed) = (handler, publishAllowed);
        (Username, Password, TrustLoopback) = (access.MqttUser, access.MqttPassword, access.TrustLoopback);
        _listener = new TcpListener(address, port);
        if (OperatingSystem.IsWindows()) _listener.ExclusiveAddressUse = true; // Không cho hai server dùng chung cổng.
        _listener.Start();
        EndPoint = (IPEndPoint)_listener.LocalEndpoint;
    }

    /// <summary>Bắt đầu nhận client. Gọi sau khi phần nghiệp vụ đã sẵn sàng.</summary>
    public void Start() => new Thread(AcceptLoop) { IsBackground = true, Name = "mqtt-accept" }.Start();

    private void AcceptLoop()
    {
        while (!_stopping)
        {
            TcpClient client;
            try { client = _listener.AcceptTcpClient(); }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (_stopping) return;
                Thread.Sleep(50);
                continue;
            }
            if (Interlocked.Increment(ref _connections) > MaxPeers)
            {
                Interlocked.Decrement(ref _connections);
                client.Dispose();
                continue;
            }
            new Thread(() =>
            {
                try { new MqttPeer(client, this).Run(); }
                catch (Exception ex) { Log.Error("Lỗi luồng MQTT", ex); }
                finally { client.Dispose(); Interlocked.Decrement(ref _connections); }
            }) { IsBackground = true, Name = "mqtt-peer" }.Start();
        }
    }

    internal void Record(string kind, string client, string topic = "", int qos = 0, byte[]? payload = null, string outcome = "accepted", int? delivered = null)
    {
        lock (_lock)
        {
            if (kind == "rx") _received++;
            if (kind == "tx") _published++;
            if (kind == "rx" && outcome == "rejected") _rejected++;
            _trace.AddFirst(new
            {
                time = Clock.UtcIso(), @event = kind, client, topic, qos,
                payload = payload is null ? "" : Encoding.UTF8.GetString(payload, 0, Math.Min(1000, payload.Length)),
                outcome, delivered
            });
            if (_trace.Count > MaxTrace) _trace.RemoveLast();
        }
    }

    public object Snapshot(int limit)
    {
        lock (_lock)
        {
            var clients = _peers.Values.Select(p => new
            {
                id = p.ClientId, role = Role(p.ClientId), address = p.Address,
                connected_at = p.ConnectedAt, last_seen = p.LastSeen,
                subscriptions = p.Filters().Select(f => new { topic = f.Key, qos = f.Value }).ToList()
            }).ToList();
            return new
            {
                host = EndPoint.Address.ToString(), port = EndPoint.Port, protocol = "MQTT 3.1.1",
                uptime_seconds = (Environment.TickCount64 - _started) / 1000,
                connected = clients.Count, clients,
                messages_received = _received, messages_published = _published, messages_rejected = _rejected,
                trace = _trace.Take(Math.Min(MaxTrace, limit)).ToList()
            };
        }
    }

    private static string Role(string clientId)
    {
        var name = clientId.ToLowerInvariant();
        if (name.Contains("iot") || name.Contains("simulator")) return "IoT Simulator";
        return name.Contains("desktop") || name.Contains("wpf") ? "DesktopApp" : "MQTT client";
    }

    internal void Register(MqttPeer peer)
    {
        MqttPeer? old;
        lock (_lock)
        {
            _peers.TryGetValue(peer.ClientId, out old);
            _peers[peer.ClientId] = peer;
            Record("connect", peer.ClientId);
        }
        ClientChanged?.Invoke(peer.ClientId, peer.Address, true, true);
        old?.Close(); // Theo chuẩn MQTT: client ID trùng thì phiên cũ bị ngắt.
    }

    internal void Unregister(MqttPeer peer, bool clean)
    {
        lock (_lock)
        {
            if (!_peers.TryGetValue(peer.ClientId, out var current) || current != peer) return;
            _peers.Remove(peer.ClientId);
            Record("disconnect", peer.ClientId, outcome: clean ? "accepted" : "lost");
        }
        if (!_stopping) ClientChanged?.Invoke(peer.ClientId, peer.Address, false, clean);
    }

    internal List<KeyValuePair<string, (byte[] Payload, int Qos)>> Retained()
    {
        lock (_lock) return [.. _retained];
    }

    public int ConnectedCount { get { lock (_lock) return _peers.Count; } }

    public bool Publish(string topic, string payload, bool retain = false, int qos = 1) =>
        Publish(topic, Encoding.UTF8.GetBytes(payload), retain, qos, null, out _);

    /// <param name="temporary">true khi server chưa xử lý được (ví dụ database bận) và client nên gửi lại.</param>
    internal bool Publish(string topic, byte[] payload, bool retain, int qos, MqttPeer? source, out bool temporary)
    {
        temporary = false;
        if (topic == "" || topic.AsSpan().IndexOfAny("+#\0") >= 0) return false;
        if (source != null)
        {
            bool accepted = !(retain && topic.EndsWith("/request")) && _publishAllowed(topic);
            if (accepted)
            {
                try { accepted = _handler(topic, payload); }
                catch (Exception ex)
                {
                    temporary = ex is Microsoft.Data.Sqlite.SqliteException or IOException;
                    Log.Warn($"Từ chối bản tin MQTT {topic}: {ex.Message}");
                    accepted = false;
                }
            }
            Record("rx", source.ClientId, topic, qos, payload, accepted ? "accepted" : "rejected");
            if (!accepted) return false;
        }
        List<MqttPeer> peers;
        lock (_lock)
        {
            if (retain)
            {
                if (payload.Length > 0 && (_retained.ContainsKey(topic) || _retained.Count < MaxRetained)) _retained[topic] = (payload, qos);
                else _retained.Remove(topic);
            }
            peers = [.. _peers.Values];
        }
        int delivered = peers.Count(p => p.Offer(topic, payload, false, qos));
        if (source == null) Record("tx", "Local server", topic, qos, payload, delivered: delivered);
        return true;
    }

    public void Dispose()
    {
        _stopping = true;
        _listener.Stop();
        List<MqttPeer> peers;
        lock (_lock) peers = [.. _peers.Values];
        peers.ForEach(p => p.Close());
    }
}
