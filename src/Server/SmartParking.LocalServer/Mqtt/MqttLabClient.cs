using System.Net.Sockets;
using System.Text;

namespace SmartParking.LocalServer.Mqtt;

/// <summary>Client MQTT 3.1.1 tối giản cho mô phỏng trên web, công cụ dòng lệnh và kiểm thử.</summary>
public sealed class MqttLabClient : IDisposable
{
    private readonly TcpClient _tcp = new();
    private readonly NetworkStream _stream;
    private readonly Lock _sendLock = new();
    private readonly Queue<(string Topic, byte[] Payload)> _queue = new();
    private int _packetId;

    public MqttLabClient(string host, int port, string clientId, string user = "", string password = "", (string Topic, string Message)? will = null)
    {
        try
        {
            if (!_tcp.ConnectAsync(host, port).Wait(TimeSpan.FromSeconds(5)))
                throw new IOException($"Quá thời gian kết nối MQTT {host}:{port}.");
            _tcp.NoDelay = true;
            _tcp.SendTimeout = 5000;
            _stream = _tcp.GetStream();
            Timeout = TimeSpan.FromSeconds(5);
            int flags = 2 | (user != "" ? 128 : 0) | (user != "" && password != "" ? 64 : 0) | (will != null ? 36 : 0);
            var parts = new List<byte[]> { MqttPacket.Text("MQTT"), new byte[] { 4, (byte)flags, 0, 60 }, MqttPacket.Text(clientId) };
            if (will is { } w) { parts.Add(MqttPacket.Text(w.Topic)); parts.Add(MqttPacket.Text(w.Message)); }
            if (user != "") parts.Add(MqttPacket.Text(user));
            if (user != "" && password != "") parts.Add(MqttPacket.Text(password));
            Send(MqttPacket.Build(0x10, [.. parts]));
            var (header, body) = MqttPacket.Read(_stream);
            if (header != 0x20 || body is not [_, 0])
                throw new IOException(body is [_, 4 or 5] ? "MQTT từ chối: sai user hoặc mã kết nối." : "MQTT kết nối bị từ chối.");
        }
        catch (AggregateException ex)
        {
            _tcp.Dispose();
            throw new IOException($"Không kết nối được MQTT {host}:{port}: {ex.InnerException?.Message}", ex);
        }
        catch { _tcp.Dispose(); throw; }
    }

    public TimeSpan Timeout { set => _tcp.ReceiveTimeout = Math.Max(1, (int)value.TotalMilliseconds); }

    private void Send(byte[] packet) { lock (_sendLock) _stream.Write(packet); }

    private byte[] NextId()
    {
        int id = Interlocked.Increment(ref _packetId) % 65535 + 1;
        return [(byte)(id >> 8), (byte)id];
    }

    public byte[] Publish(string topic, string payload, bool retain = false, int qos = 0)
    {
        byte[] id = qos > 0 ? NextId() : [];
        Send(MqttPacket.Build(0x30 | (qos > 0 ? 2 : 0) | (retain ? 1 : 0), MqttPacket.Text(topic), id, Encoding.UTF8.GetBytes(payload)));
        return id;
    }

    /// <summary>Publish QoS 1 và chờ đúng gói PUBACK.</summary>
    public void PublishAndWait(string topic, string payload, bool retain = false)
    {
        var id = Publish(topic, payload, retain, 1);
        while (true)
        {
            var (header, body) = MqttPacket.Read(_stream);
            if (header == 0x40 && body.AsSpan().SequenceEqual(id)) return;
            if (header >> 4 == 3) _queue.Enqueue(Decode(header, body));
        }
    }

    public void Subscribe(int qos, params string[] topics)
    {
        var id = NextId();
        Send(MqttPacket.Build(0x82, [id, .. topics.Select(t => (byte[])[.. MqttPacket.Text(t), (byte)qos])]));
        while (true)
        {
            var (header, body) = MqttPacket.Read(_stream);
            if (header >> 4 == 3) { _queue.Enqueue(Decode(header, body)); continue; }
            if (header != 0x90) continue;
            if (body.Length < 3 || !body.AsSpan(0, 2).SequenceEqual(id) || body.Skip(2).Any(code => code == 0x80))
                throw new IOException("MQTT subscribe thất bại.");
            return;
        }
    }

    /// <summary>Đọc một gói; Topic là null nếu không phải PUBLISH (PUBACK, PINGRESP).</summary>
    public (string? Topic, byte[] Payload) Receive()
    {
        if (_queue.TryDequeue(out var queued)) return queued;
        var (header, body) = MqttPacket.Read(_stream);
        return header >> 4 == 3 ? Decode(header, body) : (null, []);
    }

    /// <summary>Chờ bản tin của đúng topic, bỏ qua các bản tin khác.</summary>
    public string Expect(string topic, double seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) throw new TimeoutException("Không nhận được " + topic);
            Timeout = left;
            try
            {
                var (received, payload) = Receive();
                if (received == topic) return Encoding.UTF8.GetString(payload);
            }
            catch (IOException ex) when (IsTimeout(ex)) { throw new TimeoutException("Không nhận được " + topic, ex); }
        }
    }

    public static bool IsTimeout(IOException ex) =>
        ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut or SocketError.WouldBlock };

    private (string, byte[]) Decode(int header, byte[] body)
    {
        int p = 0;
        string topic = MqttPacket.ReadText(body, ref p);
        if ((header >> 1 & 3) == 1) Send(MqttPacket.Build(0x40, body[p..(p += 2)]));
        return (topic, body[p..]);
    }

    public void Ping() => Send(MqttPacket.Build(0xC0));

    /// <summary>Ngắt đột ngột (không gửi DISCONNECT) để kiểm tra last will.</summary>
    public void Abort() => _tcp.Dispose();

    public void Dispose()
    {
        try { Send(MqttPacket.Build(0xE0)); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        _tcp.Dispose();
    }
}
