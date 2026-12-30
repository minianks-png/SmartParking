using System.Net;
using System.Net.Sockets;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Mqtt;

/// <summary>Một client đang kết nối đến broker; mỗi client chạy trên một luồng riêng.</summary>
internal sealed class MqttPeer(TcpClient client, MqttBroker broker)
{
    private const int MaxPending = 256;
    private readonly NetworkStream _stream = client.GetStream();
    private readonly Socket _socket = client.Client; // TcpClient.Client thành null sau khi đóng.
    private readonly Dictionary<string, int> _filters = [];
    private readonly HashSet<int> _pending = [];
    private readonly Lock _sendLock = new(), _stateLock = new();
    private (string Topic, byte[] Payload, bool Retain, int Qos)? _will;
    private bool _cleanDisconnect;
    private int _packetId;

    public string ClientId { get; private set; } = "";
    public string ConnectedAt { get; } = Clock.UtcIso();
    public string LastSeen { get; private set; } = Clock.UtcIso();
    public string Address { get; } = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();

    public Dictionary<string, int> Filters() { lock (_stateLock) return new(_filters); }

    public void Close()
    {
        try { _socket.Shutdown(SocketShutdown.Both); }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    public void Run()
    {
        client.NoDelay = true;
        client.ReceiveTimeout = client.SendTimeout = 10_000;
        try
        {
            var (header, body) = MqttPacket.Read(_stream);
            if (header != 0x10 || !Connect(body)) return;
            while (!_cleanDisconnect)
            {
                (header, body) = MqttPacket.Read(_stream);
                LastSeen = Clock.UtcIso();
                Handle(header, body);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or SocketException or ObjectDisposedException)
        {
            Log.Debug($"MQTT ngắt {ClientId}: {ex.Message}");
        }
        finally
        {
            if (ClientId != "")
            {
                broker.Unregister(this, _cleanDisconnect);
                if (_will is { } will && !_cleanDisconnect) broker.Publish(will.Topic, will.Payload, will.Retain, will.Qos, this, out _);
            }
        }
    }

    private bool Refuse(byte code)
    {
        Send(MqttPacket.Build(0x20, [0, code]));
        return false;
    }

    private bool Connect(byte[] body)
    {
        int p = 0;
        string protocol = MqttPacket.ReadText(body, ref p);
        if (p + 4 > body.Length) throw new InvalidDataException("CONNECT bị thiếu.");
        int version = body[p], flags = body[p + 1], keepAlive = body[p + 2] << 8 | body[p + 3];
        p += 4;
        if (protocol != "MQTT" || version != 4) return Refuse(1);
        if ((flags & 1) != 0 || (flags & 2) == 0 || ((flags & 0x40) != 0 && (flags & 0x80) == 0)) return Refuse(2);

        string id = MqttPacket.ReadText(body, ref p);
        if (id == "" || id.Length > 128) return Refuse(2);

        if ((flags & 4) != 0)
        {
            string topic = MqttPacket.ReadText(body, ref p);
            byte[] payload = MqttPacket.ReadBytes(body, ref p);
            int qos = flags >> 3 & 3;
            if (qos > 1) throw new InvalidDataException("Không hỗ trợ QoS 2.");
            _will = (topic, payload, (flags & 32) != 0, qos);
        }
        else if ((flags & 0x38) != 0) throw new InvalidDataException("Cờ will không hợp lệ.");

        string user = (flags & 128) != 0 ? MqttPacket.ReadText(body, ref p) : "";
        string password = (flags & 64) != 0 ? MqttPacket.ReadText(body, ref p) : "";
        if (p != body.Length) throw new InvalidDataException("CONNECT không hợp lệ.");

        bool trusted = broker.TrustLoopback && IPAddress.IsLoopback(IPAddress.Parse(Address));
        if (broker.Username != "" && !trusted &&
            !(AccessConfig.SameSecret(user, broker.Username) & AccessConfig.SameSecret(password, broker.Password)))
            return Refuse(4);

        ClientId = id;
        client.ReceiveTimeout = keepAlive > 0 ? Math.Max(10_000, keepAlive * 1500) : 300_000;
        // Trả CONNACK trước khi đăng ký để không bản tin nào chen vào trước.
        if (!Send(MqttPacket.Build(0x20, [0, 0]))) return false;
        broker.Register(this);
        return true;
    }

    private void Handle(int header, byte[] body)
    {
        switch (header)
        {
            case var h when h >> 4 == 3: HandlePublish(h, body); break;
            case 0x82: HandleSubscribe(body); break;
            case 0xA2: HandleUnsubscribe(body); break;
            case 0xC0 when body.Length == 0: Send(MqttPacket.Build(0xD0)); break;
            case 0xE0 when body.Length == 0: _cleanDisconnect = true; break;
            case 0x40 when body.Length == 2:
                lock (_stateLock) _pending.Remove(body[0] << 8 | body[1]);
                break;
            default: throw new InvalidDataException("Loại gói MQTT không hỗ trợ.");
        }
    }

    private void HandlePublish(int header, byte[] body)
    {
        int qos = header >> 1 & 3, p = 0;
        if (qos > 1) throw new InvalidDataException("Không hỗ trợ QoS 2.");
        string topic = MqttPacket.ReadText(body, ref p);
        byte[] id = [];
        if (qos == 1)
        {
            if (p + 2 > body.Length) throw new InvalidDataException("Thiếu packet ID.");
            id = body[p..(p += 2)];
            if (id[0] == 0 && id[1] == 0) throw new InvalidDataException("Packet ID không hợp lệ.");
        }
        bool accepted = broker.Publish(topic, body[p..], (header & 1) != 0, qos, this, out bool temporary);
        // MQTT 3.1.1 không có gói "từ chối". Bản tin sai thì vẫn PUBACK để client không gửi lại mãi;
        // lỗi tạm thời thì ngắt kết nối mà không PUBACK, client sẽ kết nối và gửi lại, requestId chống xử lý hai lần.
        if (qos == 1 && !accepted && temporary) throw new IOException("Chưa xử lý được bản tin, chờ client gửi lại.");
        if (qos == 1) Send(MqttPacket.Build(0x40, id));
    }

    private void HandleSubscribe(byte[] body)
    {
        if (body.Length < 5) throw new InvalidDataException("SUBSCRIBE không hợp lệ.");
        var codes = new List<byte>();
        var added = new Dictionary<string, int>();
        for (int p = 2; p < body.Length;)
        {
            string filter = MqttPacket.ReadText(body, ref p);
            if (p >= body.Length) throw new InvalidDataException("Thiếu QoS.");
            int qos = body[p++];
            if (qos > 2 || !MqttPacket.ValidFilter(filter)) { codes.Add(0x80); continue; }
            qos = Math.Min(qos, 1);
            lock (_stateLock) _filters[filter] = qos;
            added[filter] = qos;
            codes.Add((byte)qos);
            broker.Record("subscribe", ClientId, filter, qos);
        }
        Send(MqttPacket.Build(0x90, body[..2], [.. codes]));
        foreach (var (topic, (payload, qos)) in broker.Retained())
        {
            var levels = added.Where(f => MqttPacket.Matches(f.Key, topic)).Select(f => f.Value).ToList();
            if (levels.Count > 0) Deliver(topic, payload, true, Math.Min(qos, levels.Max()));
        }
    }

    private void HandleUnsubscribe(byte[] body)
    {
        if (body.Length < 4) throw new InvalidDataException("UNSUBSCRIBE không hợp lệ.");
        for (int p = 2; p < body.Length;)
        {
            string filter = MqttPacket.ReadText(body, ref p);
            lock (_stateLock) _filters.Remove(filter);
            broker.Record("unsubscribe", ClientId, filter);
        }
        Send(MqttPacket.Build(0xB0, body[..2]));
    }

    /// <summary>Gửi bản tin nếu client có đăng ký topic phù hợp.</summary>
    public bool Offer(string topic, byte[] payload, bool retain, int qos)
    {
        var levels = Filters().Where(f => MqttPacket.Matches(f.Key, topic)).Select(f => f.Value).ToList();
        return levels.Count > 0 && Deliver(topic, payload, retain, Math.Min(qos, levels.Max()));
    }

    private bool Deliver(string topic, byte[] payload, bool retain, int qos)
    {
        byte[] id = [];
        if (qos > 0)
        {
            lock (_stateLock)
            {
                if (_pending.Count >= MaxPending) { Close(); return false; }
                do _packetId = _packetId % 65535 + 1; while (!_pending.Add(_packetId));
                id = [(byte)(_packetId >> 8), (byte)_packetId];
            }
        }
        return Send(MqttPacket.Build(0x30 | (retain ? 1 : 0) | (qos > 0 ? 2 : 0), MqttPacket.Text(topic), id, payload));
    }

    private bool Send(byte[] packet)
    {
        try
        {
            lock (_sendLock) _stream.Write(packet);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Close();
            return false;
        }
    }
}
