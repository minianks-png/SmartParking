using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SmartParking.LocalServer.Core;

/// <summary>
/// Quyền truy cập khi mở server cho máy khác trong mạng LAN.
/// Nếu chưa cấu hình SP_API_TOKEN / SP_MQTT_*, server tự sinh một "mã kết nối" và lưu trong data/lan_access.json.
/// </summary>
public sealed record AccessConfig(string MqttUser, string MqttPassword, string ApiToken, bool TrustLoopback, string? PairingKey)
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // Bỏ các ký tự dễ nhầm.
    public const string DefaultUser = "smartparking";

    public static AccessConfig FromEnvironment(bool lan, string dataFolder)
    {
        static string Env(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? "";
        var user = Env("SP_MQTT_USER");
        var password = Env("SP_MQTT_PASSWORD");
        var token = Env("SP_API_TOKEN");
        if (!lan) return new(user, password, token, false, null);
        if (user != "" && password != "" && token != "") return new(user, password, token, false, null);

        var key = LoadOrCreateKey(Path.Combine(dataFolder, "lan_access.json"));
        // App chạy ngay trên máy server (127.0.0.1) không cần nhập mã; máy khác bắt buộc phải có mã.
        return new(DefaultUser, key, key, true, key);
    }

    private static string LoadOrCreateKey(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                using var saved = JsonDocument.Parse(File.ReadAllText(path));
                if (saved.RootElement.GetProperty("key").GetString() is { Length: >= 8 } old) return old;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        }
        var key = RandomNumberGenerator.GetString(Alphabet, 12);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new { key }));
        return key;
    }

    public static bool SameSecret(string? actual, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actual ?? ""), Encoding.UTF8.GetBytes(expected));

    /// <summary>Các địa chỉ IPv4 mà máy khác có thể dùng; card mạng có gateway được xếp trước.</summary>
    public static List<string> LanAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(n => n.GetIPProperties())
        .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .SelectMany(p => p.UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
        .Select(a => a.Address.ToString()).Distinct().ToList();
}
