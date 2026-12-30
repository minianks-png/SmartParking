using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace SmartParking.GateClient;

/// <summary>
/// Một thiết bị ở cổng. Mỗi yêu cầu mang requestId riêng và chỉ nhận kết quả có cùng mã, vì mọi cổng đều nghe chung một topic kết quả.
/// Các sự kiện có thể phát từ luồng nền.
/// </summary>
public sealed class GateConnection : IAsyncDisposable
{
    private const string Gate = "smartparking/gate/";
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<GateResult>> _waiting = new();
    private readonly SemaphoreSlim _connecting = new(1, 1);
    private readonly string _clientId = "SmartParking-IotSimulator-" + Guid.NewGuid().ToString("N");
    private readonly string _host;
    private readonly int _port;
    private readonly string? _user, _password;

    public GateConnection(string host, int port, string? user = null, string? password = null)
    {
        (_host, _port, _user, _password) = (host, port, user, password);
        _client.ApplicationMessageReceivedAsync += OnMessage;
        _client.DisconnectedAsync += _ => { ConnectionChanged?.Invoke(false); return Task.CompletedTask; };
    }

    /// <summary>Đọc địa chỉ và mã kết nối mà các file .bat đã đặt.</summary>
    public static GateConnection FromEnvironment()
    {
        static string? Env(params string[] names) => names.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        return new(Env("SMARTPARKING_MQTT_HOST") ?? "127.0.0.1", int.TryParse(Env("SMARTPARKING_MQTT_PORT"), out int port) ? port : 1883,
            Env("SMARTPARKING_MQTT_USER", "SP_MQTT_USER"), Env("SMARTPARKING_MQTT_PASSWORD", "SP_MQTT_PASSWORD"));
    }

    public event Action<bool>? ConnectionChanged;
    /// <summary>Loại (SEND, RECV, IGNORE) và nội dung bản tin.</summary>
    public event Action<string, string>? Traffic;

    public string Address => $"{_host}:{_port}";
    public bool IsConnected => _client.IsConnected;
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public async Task ConnectAsync()
    {
        await _connecting.WaitAsync();
        try
        {
            if (_client.IsConnected) return;
            var options = new MqttClientOptionsBuilder().WithClientId(_clientId).WithTcpServer(_host, _port)
                .WithProtocolVersion(MqttProtocolVersion.V311).WithCleanSession();
            if (!string.IsNullOrWhiteSpace(_user)) options.WithCredentials(_user, _password ?? "");
            await _client.ConnectAsync(options.Build());
            try
            {
                await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                    .WithTopicFilter(f => f.WithTopic(Gate + "entry/result").WithAtLeastOnceQoS())
                    .WithTopicFilter(f => f.WithTopic(Gate + "exit/result").WithAtLeastOnceQoS()).Build());
            }
            catch { await DisconnectAsync(); throw; }
            ConnectionChanged?.Invoke(true);
        }
        finally { _connecting.Release(); }
    }

    public async Task DisconnectAsync()
    {
        if (_client.IsConnected) await _client.DisconnectAsync();
    }

    public Task<GateResult> EnterAsync(string licensePlate, string vehicleType, CancellationToken stop = default) =>
        SendAsync("entry", id => new { requestId = id, licensePlate = Plate(licensePlate), vehicleType }, stop);

    public Task<GateResult> LeaveAsync(string licensePlate, CancellationToken stop = default) =>
        SendAsync("exit", id => new { requestId = id, licensePlate = Plate(licensePlate) }, stop);

    public static string Plate(string text) => text.Replace(" ", "").Trim().ToUpperInvariant();

    private async Task<GateResult> SendAsync(string direction, Func<string, object> body, CancellationToken stop)
    {
        string id = Guid.NewGuid().ToString("N"), topic = $"{Gate}{direction}/request", payload = JsonSerializer.Serialize(body(id));
        var result = _waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);
            Traffic?.Invoke("SEND", $"{topic} | {payload}");
            return await result.Task.WaitAsync(ResponseTimeout, stop);
        }
        catch (TimeoutException) { throw new TimeoutException("Hết thời gian chờ phản hồi từ SmartParking."); }
        finally { _waiting.TryRemove(id, out _); }
    }

    private Task OnMessage(MqttApplicationMessageReceivedEventArgs e)
    {
        string payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray());
        var result = GateResult.Parse(payload);
        bool mine = result?.RequestId is { } id && _waiting.TryRemove(id, out var waiting) && waiting.TrySetResult(result);
        Traffic?.Invoke(mine ? "RECV" : "IGNORE", $"{e.ApplicationMessage.Topic} | {payload}");
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        try { await DisconnectAsync(); } catch (Exception) { /* Mạng đã mất thì không cần chào tạm biệt. */ }
        _client.Dispose();
    }
}
