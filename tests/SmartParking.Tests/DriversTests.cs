using System.Text.Json.Nodes;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using static TestEnvironment;

/// <summary>Đặt chỗ và vé QR của tài xế.</summary>
static class DriversTests
{
    [Scenario("Đặt chỗ: vòng đời, đếm ngược, tự nhả, giới hạn, đúng ô")]
    public static async Task Reservations()
    {
        string path = Db("reserve");
        await using var s = await TestServer.Start(path);
        Task<JsonNode> Reserve(string plate, string kind, int status) => s.Http("/api/public/reservations", new { licensePlate = plate, vehicleType = kind }, status, token: null);
        Task<JsonNode> Enter(string id, string plate, int status = 200) => s.Http("/api/parking/entry", new { requestId = id, licensePlate = plate, vehicleType = "Car" }, status);
        void Age(string plate, int seconds) { using var c = Sql.Open(path); c.Run("UPDATE LinkedReservations SET ExpiresAt=$1 WHERE LicensePlate=$2 AND Status=0", Clock.Stamp(seconds), plate); }

        var mine = await Reserve(" 30a-111 ", "Car", 201);
        string token = (string)mine["token"]!;
        Check.True((string?)mine["status"] == "holding" && (int)mine["total_seconds"]! == 900 && (int)mine["seconds_left"]! is > 890 and <= 900, "Giữ 15 phút: " + mine);
        Check.Equal("B04", (string?)mine["slot"], "Ô được giữ");
        await Reserve("30A-111", "Car", 409);
        await Reserve("!!", "Car", 400);
        var map = await s.Http("/api/traffic");
        Check.Equal(1, (int)map["stats"]!["reserved"]!, "Sơ đồ có một ô giữ chỗ");
        Check.Equal(7, (int)(await s.Http("/api/dashboard"))["stats"]!["free"]!, "Ô giữ chỗ không tính là trống");

        // Xe khác không bao giờ được cấp ô đang giữ, kể cả khi bãi hết chỗ.
        for (int i = 1; i <= 3; i++) Check.Equal("B0" + i, (string?)(await Enter("r" + i, "30B-00" + i))["slot"], "Xe thường lấy ô khác");
        await Enter("r4", "30B-004", 409);
        var arrived = await Enter("r5", "30A-111");
        Check.True((string?)arrived["slot"] == "B04" && ((string)arrived["message"]!).Contains("Đúng ô đã đặt"), "Xe đã đặt vào đúng ô: " + arrived);
        var used = await s.Http("/api/public/reservations/" + token, token: null);
        Check.True((string?)used["status"] == "arrived" && used["ticket"] != null, "Đặt chỗ chuyển thành vé điện tử");
        await s.Http($"/api/public/reservations/{token}/cancel", new { }, 409, token: null);

        // Hết giờ: tự nhả, xe đó phải chờ mới đặt lại được, xe khác thì được ngay.
        var bike = await Reserve("29A-222", "Motorcycle", 201);
        Age("29A-222", -1);
        Check.Equal("expired", (string?)(await s.Http("/api/public/reservations/" + bike["token"], token: null))["status"], "Quá giờ là hết hạn ngay, không chờ tác vụ nền");
        await Check.Eventually(async () => { using var c = Sql.Open(path); await Task.Yield(); return (long)c.Scalar("SELECT Status FROM LinkedReservations WHERE LicensePlate='29A-222'")! == 2; }, "Tác vụ nền tự nhả chỗ");
        await Reserve("29A-222", "Motorcycle", 409);
        var second = await Reserve("29A-333", "Motorcycle", 201);
        await Reserve("29A-444", "Motorcycle", 201);
        await Reserve("29A-555", "Motorcycle", 409); // Mỗi điện thoại tối đa 2 chỗ.
        await s.Http("/api/reservations", new { licensePlate = "29A-555", vehicleType = "Motorcycle" }, 409, session: await s.Admin()); // Hết suất: tối đa nửa số ô.
        await s.Http($"/api/public/reservations/{second["token"]}/cancel", new { }, token: null);
        await s.Http("/api/reservations", new { licensePlate = "29A-555", vehicleType = "Motorcycle" }, 201, session: await s.Admin());
        await s.Http("/api/reservations", new { licensePlate = "29A-666", vehicleType = "Motorcycle" }, 403);
        await s.Http("/api/parking/entry", new { requestId = "r6", licensePlate = "29A-444", vehicleType = "Car" }, 409); // Đặt xe máy, đến bằng ô tô.
    }

    [Scenario("Đặt chỗ: 30 người giành 2 suất cuối, xe đến đúng lúc hết giờ")]
    public static async Task ReservationRace()
    {
        string path = Db("reserve-race");
        await using var s = await TestServer.Start(path);
        var db = s.Server.Service.Db;
        int won = (await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(() =>
        {
            try { db.Reserve(new JsonObject { ["licensePlate"] = $"30A-{100 + i}", ["vehicleType"] = "Car" }, "10.0.0." + i, null); return 1; }
            catch (ApiException) { return 0; }
        })))).Sum();
        Check.Equal(2, won, "Chỉ giữ đúng nửa số ô");
        using var c = Sql.Open(path);
        Check.Equal(0L, (long)c.Scalar("SELECT COUNT(*) FROM (SELECT SlotID FROM LinkedReservations WHERE Status=0 GROUP BY 1 HAVING COUNT(*)>1)")!, "Không ô nào giữ hai lần");
        // Vừa hết giờ mà tác vụ nền chưa chạy: xe khác vẫn lấy được ô, và chỗ cũ khép lại thành hết hạn.
        c.Run("UPDATE LinkedReservations SET ExpiresAt=$1", Clock.Stamp(-0.001));
        for (int i = 0; i < 4; i++) await s.Http("/api/parking/entry", new { requestId = "x" + i, licensePlate = "51F-00" + i, vehicleType = "Car" });
        Check.Equal(0L, (long)c.Scalar("SELECT COUNT(*) FROM LinkedReservations WHERE Status=0")!, "Không còn chỗ giữ treo");
    }

    [Scenario("Vé QR: chữ ký, đúng lượt, không lộ dữ liệu, mã QR đọc được")]
    public static async Task Tickets()
    {
        await using var s = await TestServer.Start(Db("tickets"));
        var one = await s.Http("/api/parking/entry", new { requestId = "t1", licensePlate = "30A-111", vehicleType = "Car" });
        var two = await s.Http("/api/parking/entry", new { requestId = "t2", licensePlate = "30A-222", vehicleType = "Car" });
        var link = await s.Http($"/api/sessions/{one["sessionId"]}/ticket");
        await s.Http($"/api/sessions/{one["sessionId"]}/ticket", status: 401, token: null);
        string url = (string)link["url"]!, token = url[(url.IndexOf('#') + 1)..], signature = token[(token.IndexOf('.') + 1)..];
        var ticket = await s.Http("/api/public/tickets/" + token, token: null);
        Check.True((string?)ticket["license_plate"] == "30A-111" && (int)ticket["fee"]! == 30000 && (string?)ticket["status"] == "parked", "Vé hiện đúng xe: " + ticket);
        // Đổi số lượt, sửa chữ ký, dùng chữ ký của đặt chỗ: đều không xem được.
        foreach (var bad in new[] { $"{two["sessionId"]}.{signature}", token[..^1] + (token[^1] == 'A' ? 'Q' : 'A'), "1", "0" + token, "x.y" })
            await s.Http("/api/public/tickets/" + bad, status: 404, token: null);
        await s.Http("/api/public/reservations/" + token, status: 404, token: null);
        await s.Http($"/api/public/tickets/{token}/pickup", new { }, token: null);
        Check.True((await s.Http($"/api/public/tickets/{token}/pickup", new { }, token: null))["pickup_at"] != null, "Báo trước khi lấy xe");
        Check.Equal(1, (await s.Http("/api/dashboard"))["alerts"]!.AsArray().Count, "Bấm nhiều lần chỉ nhắc nhân viên một lần");
        await s.Http("/api/parking/exit", new { requestId = "t3", licensePlate = "30A-111" });
        ticket = await s.Http("/api/public/tickets/" + token, token: null);
        Check.True((string?)ticket["status"] == "unpaid" && (int)ticket["fee"]! == 30000, "Sau khi ra: còn chờ thanh toán");
        await s.Http($"/api/public/tickets/{token}/pickup", new { }, 409, token: null);
        Check.True(!(await s.Http("/api/settings")).ToJsonString().Contains("secret"), "Không lộ khóa ký");
        var qr = QrCode.Encode(url);
        Check.True(qr.Length >= 21 && qr.All(r => r.Length == qr.Length) && qr[0].StartsWith("1111111"), "Mã QR hợp lệ về kích thước");
    }
}
