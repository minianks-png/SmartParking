using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;

/// <summary>Đánh dấu một kịch bản kiểm thử; Program.cs tự tìm, không cần khai báo ở đâu khác.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class ScenarioAttribute(string name) : Attribute { public string Name => name; }

/// <summary>Thư mục tạm dùng chung cho một lần chạy.</summary>
static class TestEnvironment
{
    public static readonly string Temp = Directory.CreateTempSubdirectory("smartparking-tests-").FullName;
    public static string Db(string name) => Path.Combine(Temp, name + ".sqlite3");
    public static JsonNode Parse(string text) => JsonNode.Parse(text)!;
    public static string? LanIp() => AccessConfig.LanAddresses().FirstOrDefault();
}

/// <summary>Server thật trên cổng ngẫu nhiên, dùng cho từng kịch bản kiểm thử.</summary>
sealed class TestServer : IAsyncDisposable
{
    public required LinkedServer Server { get; init; }
    public required AccessConfig Access { get; init; }
    private string? _admin;
    public int HttpPort => Server.HttpPort;
    public int MqttPort => Server.Broker.EndPoint.Port;

    public static async Task<TestServer> Start(string database, AccessConfig? access = null, bool lan = false)
    {
        access ??= new AccessConfig("test", "test-local", "test-api", false, null);
        var address = lan ? IPAddress.Any : IPAddress.Loopback;
        var options = new ServerOptions
        {
            Folder = ServerOptions.FindFolders().Folder, Database = database, Access = access,
            HttpPort = 0, MqttPort = 0, HttpAddress = address, MqttAddress = address
        };
        var server = new LinkedServer(options);
        await server.StartAsync();
        return new TestServer { Server = server, Access = access };
    }

    public MqttLabClient Mqtt(string id, (string, string)? will = null, string host = "127.0.0.1") =>
        new(host, MqttPort, id, Access.MqttUser, Access.MqttPassword, will);

    /// <summary>Tài khoản quản trị mẫu, đã mở sẵn một ca để thu tiền được.</summary>
    public async Task<string> Admin()
    {
        if (_admin != null) return _admin;
        _admin = (string)(await Http("/api/auth/login", new { username = "admin", password = "123456" }))["session"]!;
        if ((await Http("/api/shifts", session: _admin))["current"] == null) await Http("/api/shifts/open", new { opening_cash = 0 }, 201, session: _admin);
        return _admin;
    }

    public async Task<JsonNode> Http(string path, object? body = null, int status = 200, string? token = "", string host = "127.0.0.1", string? session = null)
    {
        // Thao tác của nhân viên cần đăng nhập: tự dùng tài khoản mẫu, trừ khi kịch bản truyền session riêng.
        if (session == null && body != null && (path.StartsWith("/api/parking/") || path.StartsWith("/api/payments/")))
            session = await Admin();
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, $"http://{host}:{HttpPort}{path}");
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token == "" ? Access.ApiToken : token);
        if (session != null) request.Headers.Add("X-SmartParking-Session", session);
        if (body != null) request.Content = new StringContent(Json.Text(body), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Check.Equal(status, (int)response.StatusCode, $"{path}: {text}");
        return JsonNode.Parse(text)!;
    }

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}

static class Check
{
    public static void True(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{message} (mong đợi {expected}, nhận {actual})");
    }
    public static void Same(JsonNode expected, JsonNode actual, string message) => True(JsonNode.DeepEquals(expected, actual), message);
    public static async Task Throws(Func<Task> work, string message)
    {
        try { await work(); }
        catch { return; }
        throw new Exception(message);
    }
    public static async Task Eventually(Func<Task<bool>> condition, string message)
    {
        for (int i = 0; i < 100; i++) { if (await condition()) return; await Task.Delay(50); }
        throw new Exception(message);
    }
}
