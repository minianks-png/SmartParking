using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;
using static TestEnvironment;

/// <summary>Đăng nhập, phân quyền và mã kết nối LAN.</summary>
static class AccountsTests
{
    [Scenario("Đăng nhập: bắt buộc khi thu tiền, khóa tài khoản, giới hạn thử sai, còn hiệu lực sau khởi động lại")]
    public static async Task Logins()
    {
        string path = Db("logins"), admin, staff;
        int staffId;
        await using (var s = await TestServer.Start(path))
        {
            var refused = await s.Http("/api/parking/entry", new { requestId = "a", licensePlate = "30A-1", vehicleType = "Car" }, 403, session: "sai");
            Check.Equal("login", (string?)refused["code"], "Giao diện cần biết phải đăng nhập");
            await s.Http("/api/payments/1/confirm", new { }, 403, session: "sai");
            Check.True((await s.Http("/api/sync"))["Users"] == null, "Chưa đăng nhập thì không gửi danh sách tài khoản");
            admin = (string)(await s.Http("/api/auth/login", new { username = "admin", password = "123456" }))["session"]!;
            Check.Equal(1, (await s.Http("/api/sync", session: admin))["Users"]!.AsArray().Count, "Đã đăng nhập thì có danh sách");
            staffId = (int)(await s.Http("/api/users", new { username = "nv1", password = "matkhau1", fullName = "NV", role = "Staff" }, 201, session: admin))["id"]!;
            staff = (string)(await s.Http("/api/auth/login", new { username = "nv1", password = "matkhau1" }))["session"]!;
            await s.Http("/api/pricing", new { vehicle_type = "Car", day_fee = 1, overnight_fee = 1, min_overnight_hours = 1 }, 403, session: staff);
        }
        using (var c = Sql.Open(path)) Check.True(!c.Exists("SELECT 1 FROM LinkedLogins WHERE TokenHash IN ($1,$2)", admin, staff), "Không lưu token gốc");
        await using (var s = await TestServer.Start(path))
        {
            await s.Http("/api/parking/entry", new { requestId = "b", licensePlate = "30A-222", vehicleType = "Car" }, session: staff);
            await s.Http($"/api/users/{staffId}/active", new { isActive = false }, session: admin);
            await s.Http("/api/parking/exit", new { requestId = "c", licensePlate = "30A-222" }, 403, session: staff);
            await s.Http($"/api/users/{staffId}/active", new { isActive = true }, session: admin);
            await s.Http("/api/parking/exit", new { requestId = "c", licensePlate = "30A-222" }, 403, session: staff); // Mở khóa không làm sống lại phiên cũ.
            for (int i = 0; i < 5; i++) await s.Http("/api/auth/login", new { username = "nv1", password = "sai" }, 403);
            await s.Http("/api/auth/login", new { username = "NV1", password = "matkhau1" }, 429);
            await s.Http("/api/auth/login", new { username = "admin", password = "123456" }); // Người khác không bị ảnh hưởng.
            await s.Http("/api/auth/logout", new { }, session: admin);
            await s.Http("/api/payments/1/confirm", new { }, 403, session: admin);
        }
    }

    [Scenario("Mã kết nối LAN: máy khác bắt buộc có mã, máy server thì không")]
    public static async Task LanAccess()
    {
        var access = AccessConfig.FromEnvironment(true, Temp);
        Check.Equal(access, AccessConfig.FromEnvironment(true, Temp), "Mã kết nối phải giữ nguyên qua các lần chạy");
        await using var s = await TestServer.Start(Db("lan"), access, lan: true);
        await s.Http("/api/dashboard", token: null); // Trình duyệt trên máy server không cần nhập mã.
        using (new MqttLabClient("127.0.0.1", s.MqttPort, "local-app")) { }
        if (LanIp() is not { } ip) { Console.WriteLine("     (máy không có mạng LAN, bỏ qua phần kiểm tra qua IP)"); return; }
        await s.Http("/api/lan", status: 401, token: null, host: ip);
        Check.Equal(access.PairingKey, (string?)(await s.Http("/api/lan", host: ip))["pairing_key"], "Mã kết nối hiện cho người đã có quyền");
        await s.Http("/api/dashboard", status: 401, token: null, host: ip);
        await s.Http("/api/dashboard", status: 401, token: "SAI-MA", host: ip);
        await s.Http("/api/dashboard", host: ip);
        await Check.Throws(() => Task.Run(() => new MqttLabClient(ip, s.MqttPort, "la")), "MQTT qua LAN phải có mã");
        using var remote = s.Mqtt("SmartParking-IotSimulator-LAN", host: ip);
        remote.Subscribe(1, Topics.EntryResult);
        remote.Publish(Topics.EntryRequest, Json.Text(new { requestId = "lan", licensePlate = "LAN-0001", vehicleType = "Car" }), qos: 1);
        Check.True((bool)Parse(remote.Expect(Topics.EntryResult))["success"]!, "IoT Simulator máy khác gửi xe vào");
    }
}
