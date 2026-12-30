using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Protocol;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;
using static TestEnvironment;

/// <summary>Cổng, MQTT và tranh chấp.</summary>
static class GateTests
{
    [Scenario("MQTT + REST + SQLite: vào, ra, chống trùng, phí, thanh toán, cảm biến")]
    public static async Task Linked()
    {
        JsonNode entry;
        await using (var s = await TestServer.Start(Db("linked")))
        {
            await s.Http("/api/dashboard", status: 401, token: null);
            await s.Http("/api/khong-co", status: 404);
            await Check.Throws(() => Task.Run(() => new MqttLabClient("127.0.0.1", s.MqttPort, "sai", "sai", "sai")), "MQTT phải từ chối mật khẩu sai");

            using var device = s.Mqtt("SmartParking-IotSimulator-1");
            using var desktop = s.Mqtt("SmartParking-WPF-1");
            device.Subscribe(1, Topics.EntryResult, Topics.ExitResult, Topics.SystemAck);
            desktop.Subscribe(1, Topics.EntryResult, Topics.DataChanged, Topics.ServerStatus);
            Check.Equal("online", (string?)Parse(desktop.Expect(Topics.ServerStatus))["status"], "Bản tin retained");

            var request = new { requestId = "iot-1", licensePlate = "29a-12345", vehicleType = "Motorcycle" };
            device.Publish(Topics.EntryRequest, Json.Text(request), qos: 1);
            entry = Parse(device.Expect(Topics.EntryResult));
            Check.True((bool)entry["success"]! && (string?)entry["slot"] == "A01", "Xe máy phải vào A01: " + entry);
            Check.Same(entry, Parse(desktop.Expect(Topics.EntryResult)), "DesktopApp nhận cùng kết quả");
            Check.Equal("entry", (string?)Parse(desktop.Expect(Topics.DataChanged))["kind"], "data/changed");

            device.Publish(Topics.EntryRequest, Json.Text(request), qos: 1);
            Check.Same(entry, Parse(device.Expect(Topics.EntryResult)), "Gửi lại cùng requestId phải trả kết quả cũ");
            await s.Http("/api/parking/entry", request with { licensePlate = "29X-99999" }, 409);
            await s.Http("/api/parking/entry", new { requestId = "x", licensePlate = "!!", vehicleType = "Car" }, 409);

            var car = await s.Http("/api/parking/entry", new { requestId = "rest-1", licensePlate = "30A-55555", vehicleType = "Car" });
            Check.Equal("B01", (string?)car["slot"], "Ô tô phải vào B01");
            device.Publish(Topics.ExitRequest, Json.Text(new { requestId = "exit-1", licensePlate = "29A-12345" }), qos: 1);
            Check.Equal(5000, (int)Parse(device.Expect(Topics.ExitResult))["fee"]!, "Phí xe máy trong ngày");
            await s.Http("/api/parking/exit", new { requestId = "rest-2", licensePlate = "30A-55555", sessionId = 999 }, 409);
            var exit = await s.Http("/api/parking/exit", new { requestId = "rest-3", licensePlate = "30A-55555", sessionId = (int)car["sessionId"]! });
            Check.Equal(30000, (int)exit["fee"]!, "Phí ô tô trong ngày");

            var payments = (await s.Http("/api/payments")).AsArray();
            Check.Equal(2, payments.Count, "Mỗi phiên một hóa đơn");
            await s.Http($"/api/payments/{payments[0]!["id"]}/confirm", new { });
            await s.Http($"/api/payments/{payments[0]!["id"]}/confirm", new { }); // Bấm hai lần không cộng dồn.
            await s.Http("/api/payments/9999/confirm", new { }, 400);

            device.Publish("smartparking/slots/A02/status", "occupied");
            Check.True(device.Expect(Topics.SystemAck).StartsWith("SLOT MESSAGE RECEIVED"), "ACK cảm biến");
            device.Publish(Topics.EntryResult, "GIA MAO", qos: 1);
            await Check.Eventually(async () => (int)(await s.Http("/api/mqtt"))["messages_rejected"]! == 1, "Client không được giả mạo result");
            var next = await s.Http("/api/parking/entry", new { requestId = "rest-5", licensePlate = "29B-10001", vehicleType = "Motorcycle" });
            Check.True((string?)next["slot"] is "A01", "Ô A01 đã trống lại: " + next);
            next = await s.Http("/api/parking/entry", new { requestId = "rest-6", licensePlate = "29B-10002", vehicleType = "Motorcycle" });
            Check.Equal("A03", (string?)next["slot"], "Bỏ qua ô A02 đang bị cảm biến báo có xe");
        }
        await using (var s = await TestServer.Start(Db("linked")))
            Check.Equal(30000, (int)(await s.Http("/api/dashboard"))["stats"]!["revenue"]!, "Doanh thu còn nguyên sau khi khởi động lại");
    }

    [Scenario("Mô phỏng web qua MQTT thật, con trỏ sự kiện, từ chối")]
    public static async Task Traffic()
    {
        await using var s = await TestServer.Start(Db("traffic"));
        var start = await s.Http("/api/traffic");
        Check.Equal(8, (int)start["stats"]!["free"]!, "Ban đầu 8 ô trống");
        using var device = s.Mqtt("SmartParking-IotSimulator-2");
        device.Subscribe(1, Topics.EntryResult);
        var request = new { requestId = "web-1", licensePlate = "29A-12345", vehicleType = "Motorcycle" };
        var result = await s.Http("/api/simulator/entry", request);
        Check.Same(result, Parse(device.Expect(Topics.EntryResult)), "IoT Simulator thấy cùng kết quả với web");
        var state = await s.Http($"/api/traffic?after={start["cursor"]}");
        Check.Equal("MQTT", (string?)state["events"]![0]!["source"], "Nguồn sự kiện");
        Check.Same(result, await s.Http("/api/simulator/entry", request), "Gửi lại không đổi kết quả");
        await s.Http("/api/simulator/entry", new { requestId = "web-2", licensePlate = "29A-12345", vehicleType = "Motorcycle" }, 409);
        state = await s.Http($"/api/traffic?after={state["cursor"]}");
        Check.True(state["events"]!.AsArray().Count == 1 && !(bool)state["events"]![0]!["success"]!, "Chỉ có một sự kiện bị từ chối");
        await s.Http("/api/parking/exit", new { requestId = "web-3", licensePlate = "29A-12345" });
        Check.True((bool)(await s.Http("/api/traffic?after=99999"))["reset"]!, "Con trỏ lạ phải reset");
        await s.Http("/api/traffic?after=-1", status: 400);
        var today = (await s.Http("/api/report?days=7")).AsArray();
        Check.True(today.Count == 7 && (int)today[6]!["visits"]! == 1, "Báo cáo 7 ngày");
        await s.Http("/legacy/index.html", status: 404);
        await s.Http("/..%2fProgram.cs", status: 404);
        using var http = new HttpClient();
        foreach (var (path, marker) in new[] { ("/", "SmartParking"), ("/js/main.js", "import"), ("/js/lot-scene.js", "export"), ("/css/app.css", "{") })
            Check.True((await http.GetStringAsync($"http://127.0.0.1:{s.HttpPort}{path}")).Contains(marker), "Trang web thiếu " + path);
    }

    [Scenario("Tranh chấp: 40 yêu cầu đồng thời chỉ cấp đúng 8 ô")]
    public static async Task Concurrent()
    {
        await using var s = await TestServer.Start(Db("concurrent"));
        var db = s.Server.Service;
        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => db.Gate("entry", new JsonObject
        {
            ["requestId"] = "c" + i, ["licensePlate"] = $"30A-{10000 + i}", ["vehicleType"] = i % 2 == 0 ? "Car" : "Motorcycle"
        }, false))));
        var slots = results.Where(r => (bool)r["success"]!).Select(r => (string)r["slot"]!).ToList();
        Check.True(slots.Count == 8 && slots.Distinct().Count() == 8, "Cấp trùng ô: " + string.Join(",", slots));
    }

    [Scenario("Database bận: không PUBACK, gửi lại chỉ tạo một lượt")]
    public static async Task BusyDatabase()
    {
        string path = Db("busy"), body = Json.Text(new { requestId = "busy-1", licensePlate = "30A-55555", vehicleType = "Car" });
        await using var s = await TestServer.Start(path);
        using (var blocker = Sql.Open(path))
        {
            using var hold = blocker.BeginTransaction(deferred: false); // Chiếm quyền ghi lâu hơn thời gian chờ 5 giây của server.
            using var device = s.Mqtt("SmartParking-IotSimulator-busy");
            device.Timeout = TimeSpan.FromSeconds(12);
            await Check.Throws(() => Task.Run(() => device.PublishAndWait(Topics.EntryRequest, body)), "Chưa lưu được thì không được PUBACK");
        }
        using var again = s.Mqtt("SmartParking-IotSimulator-busy");
        again.Subscribe(1, Topics.EntryResult);
        again.Publish(Topics.EntryRequest, body, qos: 1);
        Check.True((bool)Parse(again.Expect(Topics.EntryResult))["success"]!, "Gửi lại thành công");
        again.Publish(Topics.EntryRequest, body, qos: 1);
        again.Expect(Topics.EntryResult);
        using var c = Sql.Open(path);
        Check.Equal(1L, (long)c.Scalar("SELECT COUNT(*) FROM ParkingSessions")!, "Chỉ một lượt gửi xe");
    }

    [Scenario("Thư viện MQTTnet 5.2 (thư viện của hai app WPF)")]
    public static async Task MqttNet()
    {
        await using var s = await TestServer.Start(Db("mqttnet"));
        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        var received = new TaskCompletionSource<string>();
        client.ApplicationMessageReceivedAsync += e => { received.TrySetResult(e.ApplicationMessage.ConvertPayloadToString()); return Task.CompletedTask; };
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithClientId("SmartParking-WPF-test").WithTcpServer("127.0.0.1", s.MqttPort)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311).WithCleanSession().WithCredentials("test", "test-local").Build());
        await client.SubscribeAsync(factory.CreateSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic(Topics.EntryResult).WithAtLeastOnceQoS()).Build());
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(Topics.EntryRequest).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithPayload(Json.Text(new { requestId = "net", licensePlate = "NET-0001", vehicleType = "Car" })).Build());
        Check.True((bool)Parse(await received.Task.WaitAsync(TimeSpan.FromSeconds(5)))["success"]!, "MQTTnet nhận kết quả");
        await client.DisconnectAsync();
    }

    [Scenario("Cảm biến im lặng vẫn giữ cảnh báo; thiết bị rớt mạng được báo")]
    public static async Task SensorsAndDevices()
    {
        string path = Db("sensors");
        await using var s = await TestServer.Start(path);
        using var watcher = s.Mqtt("SmartParking-WPF-s");
        watcher.Subscribe(1, Topics.DataChanged, Topics.SystemAck);
        using (var device = s.Mqtt("SmartParking-IotSimulator-s"))
        {
            device.PublishAndWait("smartparking/slots/B01/status", "occupied");
            device.PublishAndWait("smartparking/slots/B01/status", "occupied"); // Báo lại y nguyên không sinh thêm nhật ký.
            device.PublishAndWait("smartparking/slots/Z99/status", "occupied");
        }
        using (var c = Sql.Open(path))
        {
            Check.Equal(1L, (long)c.Scalar("SELECT COUNT(*) FROM LinkedEvents WHERE Kind='sensor'")!, "Chỉ ghi khi trạng thái đổi");
            c.Run("UPDATE LinkedSensors SET UpdatedAt=$1", Clock.Stamp(-600));
        }
        var b01 = (await s.Http("/api/traffic"))["slots"]!.AsArray().Single(x => (string?)x!["slot"] == "B01")!;
        Check.True((string?)b01["state"] == "blocked" && (int)b01["sensor_silent"]! == 1, "Cảm biến im 10 phút: ô vẫn bị giữ, có cờ cảnh báo");
        Check.Equal("B02", (string?)(await s.Http("/api/parking/entry", new { requestId = "s1", licensePlate = "30A-333", vehicleType = "Car" }))["slot"], "Không cấp ô đang có vật cản");
        string admin = (string)(await s.Http("/api/auth/login", new { username = "admin", password = "123456" }))["session"]!;
        await s.Http("/api/sensors/B01/clear", new { }, 403);
        await s.Http("/api/sensors/B01/clear", new { }, session: admin);
        await s.Http("/api/sensors/B01/clear", new { }, 409, session: admin);
        Check.Equal("B01", (string?)(await s.Http("/api/parking/entry", new { requestId = "s2", licensePlate = "30A-444", vehicleType = "Car" }))["slot"], "Nhân viên xác nhận xong thì cấp lại được");

        Check.Equal(0, (await s.Http("/api/dashboard"))["lost_devices"]!.AsArray().Count, "Tắt đúng cách thì không cảnh báo");
        s.Mqtt("SmartParking-IotSimulator-t").Abort();
        await Check.Eventually(async () => (await s.Http("/api/dashboard"))["lost_devices"]!.AsArray().Count == 1, "Rớt mạng thì cảnh báo");
        using var back = s.Mqtt("SmartParking-IotSimulator-u");
        await Check.Eventually(async () => (await s.Http("/api/dashboard"))["lost_devices"]!.AsArray().Count == 0, "Kết nối lại thì hết cảnh báo");
    }
}
