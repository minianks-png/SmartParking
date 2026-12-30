using System.Buffers;
using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Formatter;

namespace SmartParking.Client;

/// <summary>
/// Nghe thông báo "dữ liệu đã đổi" và cảnh báo từ server qua MQTT. Mất kết nối thì thử lại mỗi 5 giây.
/// Các sự kiện phát từ luồng nền.
/// </summary>
public sealed class ServerNotifications : IAsyncDisposable
{
    private const string Topic = "smartparking/system/data/changed";
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly CancellationTokenSource _stop = new();
    private Task _loop = Task.CompletedTask;

    /// <summary>Dữ liệu đã đổi, hoặc vừa kết nối lại nên có thể đã lỡ thông báo.</summary>
    public event Action? Changed;
    /// <summary>Việc cần nhân viên chú ý ngay.</summary>
    public event Action<string>? Alert;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    public void Start()
    {
        _client.ApplicationMessageReceivedAsync += e =>
        {
            if (AlertOf(Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray())) is { } message) Alert?.Invoke(message);
            else Changed?.Invoke();
            return Task.CompletedTask;
        };
        _loop = KeepConnectedAsync();
    }

    /// <summary>Lời cảnh báo trong bản tin, hoặc null nếu là thông báo thường.</summary>
    public static string? AlertOf(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
                && kind.GetString() == "alert" && doc.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private async Task KeepConnectedAsync()
    {
        static string? Env(params string[] names) => names.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        var options = new MqttClientOptionsBuilder().WithClientId($"SmartParking-WPF-{Guid.NewGuid():N}").WithProtocolVersion(MqttProtocolVersion.V311).WithCleanSession()
            .WithTcpServer(Env("SMARTPARKING_MQTT_HOST") ?? "127.0.0.1", int.TryParse(Env("SMARTPARKING_MQTT_PORT"), out int port) ? port : 1883);
        if (Env("SMARTPARKING_MQTT_USER", "SP_MQTT_USER") is { } user) options.WithCredentials(user, Env("SMARTPARKING_MQTT_PASSWORD", "SP_MQTT_PASSWORD") ?? "");
        var built = options.Build();
        try
        {
            while (true)
            {
                if (!_client.IsConnected)
                {
                    try
                    {
                        await _client.ConnectAsync(built, _stop.Token).ConfigureAwait(false);
                        await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic(Topic).WithAtLeastOnceQoS()).Build(), _stop.Token).ConfigureAwait(false);
                        Changed?.Invoke();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !_stop.IsCancellationRequested) { System.Diagnostics.Debug.WriteLine("[MQTT] " + ex.Message); }
                }
                await Task.Delay(RetryDelay, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        try { if (_client.IsConnected) await _client.DisconnectAsync().ConfigureAwait(false); } catch (Exception) { /* Đang đóng app, mạng đã mất cũng không sao. */ }
        _client.Dispose();
    }
}
