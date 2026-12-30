using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Mqtt;

namespace SmartParking.LocalServer.Linked;

/// <summary>Nối MQTT, REST và database; mỗi thay đổi đều được phát lên topic data/changed.</summary>
public sealed class LinkedService(LinkedDatabase db)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionLife = TimeSpan.FromHours(12);
    private readonly ConcurrentDictionary<string, (int Count, DateTime Since)> _failures = new();
    private readonly ConcurrentDictionary<string, (string Client, string Address, string Time)> _lost = new();

    private readonly ConcurrentQueue<(long Id, string Message, string Time)> _alerts = new();
    private long _alertId;

    public LinkedDatabase Db { get; } = db;
    public MqttBroker Broker { get; set; } = null!;

    public void AnnounceOnline() =>
        Broker.Publish(Topics.ServerStatus, Json.Text(new { status = "online", time = Clock.Stamp() }), retain: true);

    /// <summary>Cảnh báo cần nhân viên chú ý ngay: DesktopApp hiện dải đỏ, web đọc qua danh sách này.</summary>
    public void Alert(string message)
    {
        _alerts.Enqueue((Interlocked.Increment(ref _alertId), message, Clock.Stamp()));
        while (_alerts.Count > 20) _alerts.TryDequeue(out _);
        Broker.Publish(Topics.DataChanged, Json.Text(new { kind = "alert", message, time = Clock.Stamp() }));
    }

    public object Alerts() => _alerts.Select(a => new { id = a.Id, message = a.Message, time = a.Time }).ToList();

    public void Changed(string kind) => Broker.Publish(Topics.DataChanged, Json.Text(new { kind, time = Clock.Stamp() }));

    // ---------------------------------------------------------------- Theo dõi thiết bị ở cổng

    /// <summary>
    /// Thiết bị rớt mạng thì cảnh báo cho mọi giao diện. Dựa vào kết nối thật ở broker
    /// nên vẫn phát hiện được cả khi thiết bị không khai báo last will.
    /// </summary>
    public void OnClient(string client, string address, bool online, bool clean)
    {
        if (!client.Contains("IotSimulator", StringComparison.OrdinalIgnoreCase)) return;
        if (online ? _lost.TryRemove(address, out _) : !clean)
        {
            if (!online) _lost[address] = (client, address, Clock.Stamp());
            Db.DeviceEvent(client, address, online);
            if (!online) Alert($"Thiết bị ở cổng ({(address == "127.0.0.1" ? "trên máy chủ" : address)}) mất kết nối.");
            Changed("device");
        }
    }

    public object LostDevices() => _lost.Values.Select(d => new { client = d.Client, address = d.Address, time = d.Time }).ToList();

    // ---------------------------------------------------------------- Cổng vào / ra

    public JsonObject Gate(string direction, JsonObject data, bool fromMqtt, string? user = null)
    {
        var result = Db.Request(direction, data, fromMqtt ? "MQTT" : "REST", user);
        if (fromMqtt) Broker.Publish($"{Topics.Root}/gate/{direction}/result", Json.Text(result));
        if (result.Bool("success") == true) Changed(direction);
        if (result.Bool("alert") == true) Alert(result.Str("message")!);
        return result;
    }

    /// <summary>Mô phỏng trên web: tạo một client MQTT TCP thật, gửi request và chờ result đúng requestId.</summary>
    public JsonObject SimulateGate(string direction, JsonObject data)
    {
        string? id = data.Str("requestId")?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 100) throw new ApiException("RequestId không hợp lệ");
        data["requestId"] = id;
        try
        {
            using var client = new MqttLabClient("127.0.0.1", Broker.EndPoint.Port,
                "SmartParking-WebSimulator-" + Guid.NewGuid().ToString("N")[..12], Broker.Username, Broker.Password);
            string resultTopic = $"{Topics.Root}/gate/{direction}/result";
            client.Subscribe(1, resultTopic);
            client.Publish($"{Topics.Root}/gate/{direction}/request", Json.Text(data), qos: 1);
            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (true)
            {
                var result = Json.TryObject(client.Expect(resultTopic, (deadline - DateTime.UtcNow).TotalSeconds));
                if (result?.Str("requestId") == id) return result;
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            Log.Warn("Mô phỏng MQTT: " + ex.Message);
            throw new ApiException("Chưa xác nhận được kết quả MQTT. Kiểm tra nhật ký trước khi gửi lại.", 504);
        }
    }

    /// <summary>Bộ xử lý bản tin MQTT đến; trả false để broker từ chối và không chuyển tiếp.</summary>
    public bool OnMessage(string topic, byte[] payload)
    {
        if (payload.Length > 16384) return false;
        string raw = Encoding.UTF8.GetString(payload);
        if (topic is Topics.EntryRequest or Topics.ExitRequest)
        {
            Gate(topic == Topics.EntryRequest ? "entry" : "exit", Json.TryObject(raw) ?? [], fromMqtt: true);
            return true;
        }
        if (topic == Topics.SystemStatus) return raw.Trim().ToLowerInvariant() is "online" or "offline";

        if (Db.Sensor(Topics.SlotStatus().Match(topic).Groups[1].Value, raw) is not { } changed) return false;
        Broker.Publish(Topics.SystemAck, $"SLOT MESSAGE RECEIVED | {topic} | {raw}");
        if (changed) Changed("sensor");
        return true;
    }

    public object ClearSensor(string slot, LoginUser user)
    {
        var result = Db.ClearSensor(slot, user.Username);
        Changed("sensor");
        return result;
    }

    public object SetPricing(JsonObject data, LoginUser user)
    {
        RequireAdmin(user);
        var result = Db.SetPricing(data, user.Username);
        Changed("pricing");
        return result;
    }

    public object ConfirmPayment(long id, LoginUser user)
    {
        var result = Db.Confirm(id, user);
        Changed("payment");
        return result;
    }

    // ---------------------------------------------------------------- Tài khoản

    private static object View(User u) => new { id = u.ID, username = u.Username, fullName = u.FullName, role = u.Role.ToString(), isActive = u.IsActive };

    /// <summary>UserService báo lỗi nghiệp vụ bằng Exception thường; đổi thành lỗi API có mã HTTP.</summary>
    private T Users<T>(int status, Func<SqliteUserRepository, Application.Services.UserService, T> work)
    {
        try { return Db.WithUsers(work); }
        catch (Exception ex) when (ex.GetType() == typeof(Exception)) { throw new ApiException(ex.Message, status); }
    }

    /// <summary>Sai 5 lần trong 5 phút thì khóa tạm cặp địa chỉ + tên đăng nhập đó, không ảnh hưởng máy khác.</summary>
    public object Login(JsonObject data, string address)
    {
        string name = data.Str("username")?.Trim() ?? "", key = address + "|" + name.ToLowerInvariant();
        foreach (var old in _failures.Where(f => DateTime.UtcNow - f.Value.Since > FailureWindow)) _failures.TryRemove(old);
        if (_failures.TryGetValue(key, out var failed) && failed.Count >= MaxFailures)
        {
            int minutes = (int)Math.Ceiling((failed.Since + FailureWindow - DateTime.UtcNow).TotalMinutes);
            throw new ApiException($"Sai mật khẩu quá nhiều lần. Thử lại sau {Math.Max(1, minutes)} phút.", 429);
        }
        User user;
        try { user = Users(403, (_, service) => service.Login(name, data.Str("password") ?? "")); }
        catch (ApiException)
        {
            _failures.AddOrUpdate(key, (1, DateTime.UtcNow), (_, f) => (f.Count + 1, f.Since));
            throw;
        }
        _failures.TryRemove(key, out _);
        return new { session = Db.StartLogin(user.ID, SessionLife), user = View(user) };
    }

    /// <summary>Thao tác do con người thực hiện qua REST phải biết ai làm. Thiết bị ở cổng dùng MQTT với mã kết nối.</summary>
    public LoginUser RequireLogin(string? session) =>
        Db.FindLogin(session) ?? throw new ApiException("Hãy đăng nhập để tiếp tục.", 403, "login");

    public LoginUser RequireAdmin(string? session) => RequireAdmin(RequireLogin(session));
    private static LoginUser RequireAdmin(LoginUser user) => user.IsAdmin ? user : throw new ApiException("Chỉ quản trị viên được thực hiện thao tác này.", 403);

    private static User RequireAdmin(SqliteUserRepository users, int id) =>
        users.GetById(id) is { IsActive: true, Role: UserRole.Admin } admin ? admin : throw new ApiException("Chỉ quản trị viên được thực hiện thao tác này.", 403);

    public object CreateUser(string? session, JsonObject data)
    {
        int actor = RequireLogin(session).Id;
        if (!Enum.TryParse<UserRole>(data.Str("role"), out var role) || !Enum.IsDefined(role)) throw new ApiException("Vai trò không hợp lệ");
        var user = Users(400, (users, service) =>
        {
            RequireAdmin(users, actor);
            return service.CreateUser(data.Str("username") ?? "", data.Str("password") ?? "", data.Str("fullName") ?? "", role);
        });
        Changed("user");
        return View(user);
    }

    public object SetUserActive(string? session, int id, JsonObject data)
    {
        int actor = RequireLogin(session).Id;
        bool active = data.Bool("isActive") ?? throw new ApiException("isActive phải là true hoặc false");
        var user = Users(400, (users, _) =>
        {
            RequireAdmin(users, actor);
            var target = users.GetById(id) ?? throw new ApiException("Không tìm thấy tài khoản.", 404);
            if (!active && id == actor) throw new ApiException("Bạn không thể khóa tài khoản đang đăng nhập.");
            target.IsActive = active;
            users.Update(target);
            return target;
        });
        if (!active) Db.EndLoginsOf(id);
        Changed("user");
        return View(user);
    }
}
