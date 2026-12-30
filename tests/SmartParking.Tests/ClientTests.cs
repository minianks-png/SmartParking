using System.Text.Json.Nodes;
using SmartParking.Client;
using SmartParking.Client.ViewModels;
using SmartParking.GateClient;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;
using static TestEnvironment;

/// <summary>Phần xử lý của hai app Windows, kiểm thử được mà không cần mở cửa sổ.</summary>
static class ClientTests
{
    [Scenario("Trang xe vào: chọn khu, hết chỗ, báo lỗi, chống bấm hai lần")]
    public static async Task CheckInPage()
    {
        var sent = new List<string>();
        var reply = new TaskCompletionSource<string>();
        int completed = 0;
        var page = new CheckInViewModel((plate, type) => { sent.Add($"{plate} {type}"); return reply.Task; });
        page.Completed += () => completed++;
        Check.True(!page.Confirm.CanExecute(), "Chưa chọn khu thì chưa bấm được");
        page.SetAvailability(4, 4, 0, 4);
        await page.Choose.ExecuteAsync("B");
        Check.True(page is { IsAreaB: true, IsChosenFull: true, Summary: "Khu B, ô tô, hết chỗ" } && !page.Confirm.CanExecute(), "Khu hết chỗ: " + page.Summary);
        await page.Choose.ExecuteAsync("A");
        Check.Equal("Khu A, xe máy, còn 4 vị trí", page.Summary, "Tóm tắt lựa chọn");
        await page.Confirm.ExecuteAsync();
        Check.True(sent.Count == 0 && page is { Message: "Nhập biển số xe.", IsSuccess: false }, "Thiếu biển số thì không gửi");

        page.LicensePlate = " 29a 12345 ";
        Task first = page.Confirm.ExecuteAsync(), second = page.Confirm.ExecuteAsync();
        await second;
        reply.SetResult("A01");
        await first;
        Check.Equal("29A12345 Motorcycle", string.Join(";", sent), "Bấm hai lần chỉ gửi một lần");
        Check.True(page is { IsSuccess: true, LicensePlate: "", Area: null } && page.Message.Contains("A01") && completed == 1, "Xong thì xóa biểu mẫu: " + page.Message);

        var broken = new CheckInViewModel((_, _) => throw new InvalidOperationException("Xe còn nợ 5.000 ₫"));
        broken.SetAvailability(1, 4, 1, 4);
        (broken.Area, broken.LicensePlate) = ("A", "29A-1");
        await broken.Confirm.ExecuteAsync();
        Check.True(broken is { Message: "Xe còn nợ 5.000 ₫", LicensePlate: "29A-1", IsSuccess: false } && broken.Confirm.CanExecute(), "Lỗi thì giữ dữ liệu để sửa");
    }

    [Scenario("Trang xe ra và chi tiết ô: phí lấy từ server, vé tháng")]
    public static async Task CheckOutPage()
    {
        await using var s = await TestServer.Start(Db("checkout"));
        using var env = new ApiEnvironment(s);
        await LocalServerClient.LoginAsync("admin", "123456");
        await s.Http("/api/pricing", new { vehicle_type = "Car", day_fee = 45000, overnight_fee = 90000, min_overnight_hours = 4 }, session: await s.Admin());
        await LocalServerClient.EntryAsync("30A-111", "Car");
        var slot = (await LocalServerClient.SlotsAsync()).Single(x => x.IsOccupied);
        Check.True(slot is { Number: "B01", IsCar: true, Plate: "30A-111", SessionId: > 0, EntryTime: not null }, "Sơ đồ thấy xe: " + slot);

        var page = new CheckOutViewModel(LocalServerClient.FindParkedAsync, LocalServerClient.ExitAsync) { LicensePlate = "30a-999" };
        await page.Search.ExecuteAsync();
        Check.True(page.HasNoVehicle && page.Message.Contains("không có trong bãi") && !page.Confirm.CanExecute(), "Không tìm thấy");
        page.LicensePlate = "30a-111";
        await page.Search.ExecuteAsync();
        Check.Equal("45.000 ₫", page.FeeText, "Phí xem trước theo bảng giá đang dùng ở server");
        await page.Confirm.ExecuteAsync();
        Check.True(page is { IsSuccess: true, HasVehicle: false } && page.Message.Contains("45.000"), "Cho xe ra: " + page.Message);

        await s.Http("/api/passes", new { licensePlate = "30A-222", vehicleType = "Car", ownerName = "Chị Lan", months = 1 }, 201, session: await s.Admin());
        await LocalServerClient.EntryAsync("30A-222", "Car");
        page.LicensePlate = "30A-222";
        await page.Search.ExecuteAsync();
        Check.Equal("0 ₫ (đã tính vé tháng)", page.FeeText, "Xem trước đã trừ vé tháng");
        await page.Confirm.ExecuteAsync();
        Check.True(page.Message.Contains("không thu phí"), "Xe vé tháng: " + page.Message);
    }

    [Scenario("Trang ca làm việc: cách viết số tiền, chốt lệch, danh sách")]
    public static async Task ShiftPage()
    {
        foreach (var (text, value) in new (string, long?)[] { ("500000", 500000), ("500.000 ₫", 500000), ("500 000", 500000), ("0", 0), ("", null), ("-5", null), ("abc", null), ("1e5", null) })
            Check.Equal(value, ShiftViewModel.ParseMoney(text), $"Đọc số tiền '{text}'");
        await using var s = await TestServer.Start(Db("shiftpage"));
        using var env = new ApiEnvironment(s);
        await LocalServerClient.LoginAsync("admin", "123456");
        var page = new ShiftViewModel(LocalServerClient.ShiftsAsync, LocalServerClient.OpenShiftAsync, LocalServerClient.CloseShiftAsync);
        await page.RefreshAsync();
        Check.True(page is { IsOpen: false, HasNoHistory: true }, "Chưa có ca");
        page.OpeningCash = "nhiều";
        await page.Open.ExecuteAsync();
        Check.True(!page.IsOpen && !page.IsSuccess, "Số tiền sai thì không mở ca");
        page.OpeningCash = "200.000";
        await page.Open.ExecuteAsync();
        Check.True(page is { IsOpen: true, ExpectedText: "200.000 ₫", OpeningCash: "" }, "Đã mở ca: " + page.ExpectedText);
        page.CountedCash = "195000";
        await page.Close.ExecuteAsync();
        Check.True(page is { IsOpen: true, IsSuccess: false, CountedCash: "195000" }, "Lệch mà thiếu lý do: giữ nguyên biểu mẫu");
        page.Note = "Trả nhầm";
        await page.Close.ExecuteAsync();
        Check.True(page is { IsOpen: false, IsSuccess: true } && page.History.Single() is { Gap: "Thiếu 5.000 ₫", IsBalanced: false, Status: "Chờ duyệt" }, "Ca đã chốt: " + page.Message);
    }

    [Scenario("Cổng IoT: vào, ra, từ chối, đúng mã yêu cầu, hết giờ chờ")]
    public static async Task Gate()
    {
        await using var s = await TestServer.Start(Db("gate"));
        await using var one = new GateConnection("127.0.0.1", s.MqttPort, s.Access.MqttUser, s.Access.MqttPassword);
        await using var two = new GateConnection("127.0.0.1", s.MqttPort, s.Access.MqttUser, s.Access.MqttPassword);
        int ignored = 0;
        one.Traffic += (kind, _) => { if (kind == "IGNORE") Interlocked.Increment(ref ignored); };
        await one.ConnectAsync();
        await two.ConnectAsync();
        // Hai cổng nghe chung topic kết quả: mỗi cổng phải nhận đúng xe của mình.
        var results = await Task.WhenAll(one.EnterAsync("30a 111", "Car"), two.EnterAsync("29A-222", "Motorcycle"));
        Check.True(results[0] is { Success: true, LicensePlate: "30A111", VehicleText: "Ô tô" } && results[1] is { Success: true, LicensePlate: "29A-222", Slot: "A01" }, $"Nhận nhầm kết quả: {results[0]} {results[1]}");
        await Check.Eventually(() => Task.FromResult(Volatile.Read(ref ignored) == 1), "Kết quả của cổng khác phải bị bỏ qua");
        Check.True(await one.EnterAsync("30A111", "Car") is { Success: false, Message.Length: > 0 }, "Xe đang ở trong bãi bị từ chối");
        Check.True(await one.LeaveAsync("30A111") is { Success: true, FeeText: "30.000 ₫", PaymentText: "Chờ thanh toán" }, "Xe ra");

        // Server nhận yêu cầu nhưng không bao giờ trả lời.
        using var silent = new MqttBroker(System.Net.IPAddress.Loopback, 0, (_, _) => true, Topics.ClientMayPublish, new AccessConfig("", "", "", false, null));
        silent.Start();
        await using var hasty = new GateConnection("127.0.0.1", silent.EndPoint.Port) { ResponseTimeout = TimeSpan.FromMilliseconds(200) };
        await hasty.ConnectAsync();
        try { await hasty.EnterAsync("30A-333", "Car"); throw new Exception("Phải báo hết giờ"); }
        catch (TimeoutException ex) { Check.True(ex.Message.Contains("Hết thời gian"), ex.Message); }
        await using var wrong = new GateConnection("127.0.0.1", s.MqttPort, "sai", "sai");
        await Check.Throws(wrong.ConnectAsync, "Sai mã kết nối");
        Check.True(GateResult.Parse("không phải json") == null && GateResult.Parse("{\"success\":false}") is { Success: false, FeeText: "-", EntryText: "-" }, "Bản tin hỏng không làm app dừng");
    }

    [Scenario("Thông báo tới DesktopApp: dữ liệu đổi và cảnh báo")]
    public static async Task Notifications()
    {
        Check.Equal("Xe còn nợ", ServerNotifications.AlertOf("{\"kind\":\"alert\",\"message\":\"Xe còn nợ\"}"), "Cảnh báo");
        foreach (var other in new[] { "{\"kind\":\"entry\",\"message\":\"x\"}", "{\"kind\":1}", "[]", "hỏng", "" })
            Check.Equal(null, ServerNotifications.AlertOf(other), "Không phải cảnh báo: " + other);
        await using var s = await TestServer.Start(Db("notify"));
        using var env = new ApiEnvironment(s);
        await using var listener = new ServerNotifications();
        int changed = 0;
        listener.Changed += () => Interlocked.Increment(ref changed);
        listener.Start();
        await Check.Eventually(() => Task.FromResult(Volatile.Read(ref changed) == 1), "Vừa kết nối thì tải lại một lần");
        await s.Http("/api/parking/entry", new { requestId = "n", licensePlate = "30A-1", vehicleType = "Car" });
        await Check.Eventually(() => Task.FromResult(Volatile.Read(ref changed) >= 2), "Xe vào thì được báo");
    }

    /// <summary>Trỏ lớp LocalServerClient vào server thử, trả lại biến môi trường khi xong.</summary>
    private sealed class ApiEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _saved;

        public ApiEnvironment(TestServer s)
        {
            var values = new Dictionary<string, string?>
            {
                ["SMARTPARKING_API_BASE"] = "http://127.0.0.1:" + s.HttpPort, ["SP_API_TOKEN"] = s.Access.ApiToken,
                ["SMARTPARKING_MQTT_HOST"] = "127.0.0.1", ["SMARTPARKING_MQTT_PORT"] = s.MqttPort.ToString(),
                ["SMARTPARKING_MQTT_USER"] = s.Access.MqttUser, ["SMARTPARKING_MQTT_PASSWORD"] = s.Access.MqttPassword
            };
            _saved = values.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
            foreach (var (name, value) in values) Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() { foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value); }
    }
}
