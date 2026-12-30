using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;

namespace SmartParking.LocalServer.Tools;

/// <summary>Các công cụ dòng lệnh: mô phỏng IoT, kiểm tra kết nối, publish/subscribe.</summary>
public static class ConsoleTools
{
    private static string Env(string name, string fallback = "") => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v.Trim() : fallback;
    private static string Host => Env("SMARTPARKING_MQTT_HOST", "127.0.0.1");
    private static int Port => int.Parse(Env("SMARTPARKING_MQTT_PORT", Env("SP_MQTT_PORT", "1883")));

    private static MqttLabClient Connect(string id, (string, string)? will = null) =>
        new(Host, Port, id + "-" + Guid.NewGuid().ToString("N")[..8], Env("SP_MQTT_USER"), Env("SP_MQTT_PASSWORD"), will);

    /// <summary>Kiểm tra HTTP và MQTT từ máy hiện tại; không tạo giao dịch gửi xe.</summary>
    public static async Task<int> Check()
    {
        string api = Env("SMARTPARKING_API_BASE", "http://127.0.0.1:" + Env("SP_HTTP_PORT", "8080")).TrimEnd('/');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        if (Env("SP_API_TOKEN") is { Length: > 0 } token) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        async Task<JsonNode> Get(string path)
        {
            using var response = await http.GetAsync(api + path);
            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            return response.IsSuccessStatusCode ? body : throw new IOException($"{path}: {body["error"]}");
        }
        try
        {
            var health = await Get("/api/health");
            if ((string?)health["mode"] != "linked") throw new IOException("Server không chạy ở chế độ linked.");
            using var client = Connect("SmartParking-Check");
            client.Subscribe(1, Topics.ServerStatus);
            if ((string?)JsonNode.Parse(client.Expect(Topics.ServerStatus))!["status"] != "online") throw new IOException("Server chưa online.");
            var snapshot = await Get("/api/mqtt");
            Console.WriteLine($"PASS HTTP {api} (phiên bản {health["version"]}) | MQTT {Host}:{Port} QoS 1");
            foreach (var c in snapshot["clients"]!.AsArray()) Console.WriteLine($"  {c!["role"],-14} {c["address"],-16} {c["id"]}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Console.WriteLine("FAIL: " + ex.Message);
            return 1;
        }
    }

    /// <summary>IoT Simulator dạng dòng lệnh, dùng đúng giao thức của bản WPF.</summary>
    public static int Simulate(bool demo)
    {
        using var client = Connect("SmartParking-IotSimulator-CLI");
        client.Subscribe(1, Topics.EntryResult, Topics.ExitResult, Topics.SystemAck);
        void Request(string direction, string plate, string? kind)
        {
            string id = Guid.NewGuid().ToString("N");
            var data = new JsonObject { ["requestId"] = id, ["licensePlate"] = plate };
            if (kind != null) data["vehicleType"] = kind;
            client.Publish($"{Topics.Root}/gate/{direction}/request", Json.Text(data), qos: 1);
            JsonObject? result;
            do result = Json.TryObject(client.Expect($"{Topics.Root}/gate/{direction}/result")); while (result?.Str("requestId") != id);
            Console.WriteLine($"{(result!.Bool("success") == true ? "OK" : "TU CHOI")}: {result.Str("message")}");
        }
        Console.WriteLine($"MQTT {Host}:{Port}. Lệnh: in 30A-12345 car | in 29B1-12345 moto | out 30A-12345 | slot A01 1 | quit");
        if (demo)
        {
            string plate = "DEMO-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            Request("entry", plate, "Car");
            Request("exit", plate, null);
            return 0;
        }
        return Prompt("iot> ", words =>
        {
            switch (words)
            {
                case ["in", var plate, var kind] when kind.ToLowerInvariant() is "car" or "moto" or "motorcycle":
                    Request("entry", plate, kind.Equals("car", StringComparison.OrdinalIgnoreCase) ? "Car" : "Motorcycle");
                    return true;
                case ["out", var plate]:
                    Request("exit", plate, null);
                    return true;
                case ["slot", var slot, "0" or "1"]:
                    client.Publish($"{Topics.Root}/slots/{slot}/status", Json.Text(new { occupied = words[2] == "1" }), qos: 1);
                    Console.WriteLine(client.Expect(Topics.SystemAck));
                    return true;
                default: return false;
            }
        }, client);
    }

    public static int Publish(string topic, string payload, bool retain)
    {
        using var client = Connect("cli");
        client.PublishAndWait(topic, payload, retain);
        Console.WriteLine("Đã nhận PUBACK (mới xác nhận truyền tin; xem /api/events để biết kết quả nghiệp vụ).");
        return 0;
    }

    public static int Subscribe(string[] topics)
    {
        using var client = Connect("cli");
        client.Subscribe(1, topics);
        client.Timeout = TimeSpan.FromSeconds(30);
        Console.WriteLine("Đang nghe " + string.Join(", ", topics) + " (Ctrl+C để dừng)");
        while (true)
        {
            try
            {
                var (topic, payload) = client.Receive();
                if (topic != null) Console.WriteLine($"{topic} {Encoding.UTF8.GetString(payload)}");
            }
            catch (IOException ex) when (MqttLabClient.IsTimeout(ex)) { client.Ping(); }
        }
    }

    private static int Prompt(string prompt, Func<string[], bool> run, MqttLabClient client)
    {
        // Giữ kết nối sống khi người dùng để yên màn hình.
        using var keepAlive = new Timer(_ => { try { client.Ping(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } }, null, 20_000, 20_000);
        while (true)
        {
            Console.Write(prompt);
            var words = Console.ReadLine()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words is null or ["quit"]) return 0;
            if (words.Length == 0) continue;
            try { if (!run(words)) Console.WriteLine("Lệnh không hợp lệ"); }
            catch (TimeoutException ex) { Console.WriteLine(ex.Message + ". Hãy kiểm tra server."); }
        }
    }
}
