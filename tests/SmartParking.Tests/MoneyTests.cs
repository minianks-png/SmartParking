using System.Text.Json.Nodes;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Mqtt;
using static TestEnvironment;

/// <summary>Tính phí, hóa đơn, vé tháng và ca làm việc.</summary>
static class MoneyTests
{
    [Scenario("Tính phí: qua đêm, qua 0 giờ vài phút, đổi bảng giá khi đang chạy")]
    public static async Task Overnight()
    {
        string path = Db("overnight");
        await using var s = await TestServer.Start(path);
        await s.Http("/api/parking/entry", new { requestId = "n1", licensePlate = "30A-00001", vehicleType = "Car" });
        using (var c = Sql.Open(path)) c.Run("UPDATE ParkingSessions SET EntryTime=$1", Clock.Stamp(-2 * 86400));
        Check.Equal(120000, (int)(await s.Http("/api/parking/exit", new { requestId = "n2", licensePlate = "30A-00001" }))["fee"]!, "Ô tô gửi 2 đêm");

        var bike = PricingRule.Default(VehicleType.Motorcycle);
        DateTime At(int day, int hour, int minute) => new(2026, 1, day, hour, minute, 0);
        Check.Equal(5000m, bike.CalculateFee(At(1, 23, 55), At(2, 0, 5)), "Vào 23:55 ra 00:05 không tính đêm");
        Check.Equal(5000m, bike.CalculateFee(At(1, 20, 30), At(2, 0, 29)), "Dưới 4 giờ");
        Check.Equal(10000m, bike.CalculateFee(At(1, 20, 30), At(2, 0, 30)), "Đúng 4 giờ và qua 0 giờ là một đêm");
        Check.Equal(5000m, bike.CalculateFee(At(1, 0, 0), At(1, 23, 59)), "Cả ngày nhưng không qua 0 giờ");
        Check.Equal(30000m, bike.CalculateFee(At(1, 8, 0), At(4, 8, 0)), "3 đêm");

        string admin = (string)(await s.Http("/api/auth/login", new { username = "admin", password = "123456" }))["session"]!;
        var price = new { vehicle_type = "Car", day_fee = 25000, overnight_fee = 50000, min_overnight_hours = 6 };
        await s.Http("/api/pricing", price, 403);
        await s.Http("/api/pricing", price with { day_fee = -1 }, 400, session: admin);
        await s.Http("/api/pricing", price, session: admin);
        await s.Http("/api/payments/1/confirm", new { }); // Trả hết nợ lượt trước thì mới được vào lại.
        await s.Http("/api/parking/entry", new { requestId = "n3", licensePlate = "30A-00001", vehicleType = "Car" });
        Check.Equal(25000, (int)(await s.Http("/api/parking/exit", new { requestId = "n4", licensePlate = "30A-00001" }))["fee"]!, "Giá mới có hiệu lực ngay");
    }

    [Scenario("Hóa đơn: voucher, miễn giảm, hủy có lý do, không sửa sau khi thu")]
    public static async Task Billing()
    {
        string path = Db("billing");
        await using var s = await TestServer.Start(path);
        string admin = await s.Admin();
        await s.Http("/api/users", new { username = "nv", password = "matkhau1", fullName = "NV", role = "Staff" }, 201, session: admin);
        string staff = (string)(await s.Http("/api/auth/login", new { username = "nv", password = "matkhau1" }))["session"]!;
        int n = 0;
        async Task<int> Bill()
        {
            string plate = $"30A-{100 + ++n}";
            await s.Http("/api/parking/entry", new { requestId = "e" + n, licensePlate = plate, vehicleType = "Car" });
            await s.Http("/api/parking/exit", new { requestId = "o" + n, licensePlate = plate });
            return (int)(await s.Http("/api/payments"))[0]!["id"]!;
        }
        string today = Clock.Stamp()[..10];
        var voucher = new { code = "sieuthi", kind = "percent", value = 50, max_uses = 1, expires_on = today, note = "Siêu thị A" };
        await s.Http("/api/vouchers", voucher, 403, session: staff);
        await s.Http("/api/vouchers", voucher with { value = 101 }, 400, session: admin);
        await s.Http("/api/vouchers", voucher with { expires_on = "2020-01-01" }, 400, session: admin);
        await s.Http("/api/vouchers", voucher, 201, session: admin);
        await s.Http("/api/vouchers", voucher, 409, session: admin);
        await s.Http("/api/vouchers", voucher with { code = "GIAM100K", kind = "amount", value = 100000, max_uses = 10 }, 201, session: admin);

        int a = await Bill(), b = await Bill(), c = await Bill();
        Check.Equal(15000, (int)(await s.Http($"/api/payments/{a}/voucher", new { code = " SieuThi " }, session: staff))["amount"]!, "Giảm 50%, dùng được trong ngày hết hạn");
        await s.Http($"/api/payments/{a}/voucher", new { code = "GIAM100K" }, 409, session: staff); // Một voucher mỗi hóa đơn.
        await s.Http($"/api/payments/{b}/voucher", new { code = "SIEUTHI" }, 409, session: staff);  // Hết lượt.
        await s.Http($"/api/payments/{b}/voucher", new { code = "KHONG-CO" }, 404, session: staff);
        Check.Equal(0, (int)(await s.Http($"/api/payments/{b}/voucher", new { code = "GIAM100K" }, session: staff))["amount"]!, "Giảm quá giá trị thì về 0, không âm");
        await s.Http($"/api/payments/{a}/cancel", new { reason = "Tính nhầm xe" }, 403, session: staff);
        await s.Http($"/api/payments/{a}/cancel", new { reason = "   ok  " }, 400, session: admin);
        await s.Http($"/api/payments/{a}/cancel", new { reason = "Tính nhầm xe" }, session: admin);
        await s.Http($"/api/payments/{a}/confirm", new { }, 400);
        Check.Equal(15000, (int)(await s.Http($"/api/payments/{c}/voucher", new { code = "SIEUTHI" }, session: staff))["amount"]!, "Hủy hóa đơn thì lượt voucher được trả lại");
        await s.Http($"/api/payments/{c}/discount", new { amount = 15001, reason = "Khách quen lâu năm" }, 400, session: admin);
        await s.Http($"/api/payments/{c}/discount", new { amount = 5000, reason = "Khách quen lâu năm" }, 403, session: staff);
        Check.Equal(10000, (int)(await s.Http($"/api/payments/{c}/discount", new { amount = 5000, reason = "Khách quen lâu năm" }, session: admin))["amount"]!, "Miễn giảm thêm");
        await s.Http($"/api/payments/{c}/confirm", new { });
        await s.Http($"/api/payments/{c}/cancel", new { reason = "Muốn sửa sau khi thu" }, 409, session: admin);
        var bill = (await s.Http("/api/payments")).AsArray().Single(x => (int)x!["id"]! == c)!;
        Check.True((int)bill["original_amount"]! == 30000 && (string?)bill["voucher"] == "SIEUTHI" && (string?)bill["reason"] == "Khách quen lâu năm", "Lưu đủ giá gốc, voucher, lý do");
        Check.Equal(10000, (int)(await s.Http("/api/dashboard"))["stats"]!["revenue"]!, "Doanh thu là số thực thu");
        // Voucher còn 9 lượt, 12 người bấm cùng lúc trên 12 hóa đơn: không vượt số lượt.
        var bills = new List<int>();
        for (int i = 0; i < 12; i++) bills.Add(await Bill());
        var db = s.Server.Service.Db;
        var who = db.FindLogin(admin)!;
        int applied = (await Task.WhenAll(bills.Select(x => Task.Run(() => { try { db.ApplyVoucher(x, new JsonObject { ["code"] = "GIAM100K" }, who); return 1; } catch (ApiException) { return 0; } })))).Sum();
        Check.Equal(9, applied, "Không dùng quá số lượt");
        await s.Http("/api/vouchers/GIAM100K/active", new { active = false }, session: admin);
    }

    [Scenario("Vé tháng, xe bị chặn, xe còn nợ")]
    public static async Task Customers()
    {
        string path = Db("customers");
        await using var s = await TestServer.Start(path);
        string admin = await s.Admin();
        using var watcher = s.Mqtt("SmartParking-WPF-c");
        watcher.Subscribe(1, Topics.DataChanged);
        Task<JsonNode> Enter(string id, string plate, string kind = "Car", int status = 200) => s.Http("/api/parking/entry", new { requestId = id, licensePlate = plate, vehicleType = kind }, status);
        Task<JsonNode> Leave(string id, string plate) => s.Http("/api/parking/exit", new { requestId = id, licensePlate = plate });
        var pass = await s.Http("/api/passes", new { licensePlate = "30A-111", vehicleType = "Car", ownerName = "Chị Lan", months = 1 }, 201, session: admin);
        string today = Clock.Stamp()[..10];
        Check.True((string?)pass["start_date"] == today && (int)pass["price"]! == 1200000, "Vé tháng từ hôm nay: " + pass);
        var renewed = await s.Http("/api/passes", new { licensePlate = "30A-111", vehicleType = "Car", ownerName = "Chị Lan", months = 2 }, 201, session: admin);
        Check.Equal(DateTime.Parse((string)pass["end_date"]!).AddDays(1).ToString("yyyy-MM-dd"), (string?)renewed["start_date"], "Gia hạn nối tiếp, không mất ngày");
        await s.Http("/api/passes", new { licensePlate = "30A-111", vehicleType = "Motorcycle", ownerName = "Chị Lan", months = 1 }, 409, session: admin);
        Check.True(((string)(await Enter("p1", "30A-111"))["message"]!).Contains("vé tháng"), "Cổng báo xe có vé tháng");
        var free = await Leave("p2", "30A-111");
        Check.True((int)free["fee"]! == 0 && (string?)free["paymentStatus"] == "Paid", "Vé tháng không thu phí, không để lại nợ");
        await Enter("p3", "30A-111");
        using (var c = Sql.Open(path))
        {
            // Vé hết hạn hôm kia, xe gửi từ 3 ngày trước: chỉ tính phần nằm ngoài vé.
            c.Run("DELETE FROM LinkedPasses WHERE ID=2");
            c.Run("UPDATE LinkedPasses SET StartDate=$1,EndDate=$2", Clock.Stamp(-20 * 86400)[..10], Clock.Stamp(-2 * 86400)[..10]);
            c.Run("UPDATE ParkingSessions SET EntryTime=$1 WHERE ExitTime IS NULL", Clock.Stamp(-3 * 86400));
        }
        var partly = await Leave("p4", "30A-111");
        // Từ 0 giờ hôm qua đến bây giờ là 1 đêm.
        Check.Equal(60000, (int)partly["fee"]!, "Chỉ trả phần quá hạn vé tháng");

        // Còn nợ thì không vào được; thu xong là vào được ngay.
        var debt = await Enter("d1", "30A-111", status: 409);
        Check.True(((string)debt["message"]!).Contains("còn nợ 60.000"), "Báo số nợ: " + debt["message"]);
        while (true) { var m = Parse(watcher.Expect(Topics.DataChanged)); if ((string?)m["kind"] == "alert") { Check.True(((string)m["message"]!).Contains("30A-111"), "Cảnh báo tới DesktopApp"); break; } }
        Check.Equal(1, (await s.Http("/api/customers", session: admin))["debts"]!.AsArray().Count, "Danh sách xe còn nợ");
        await s.Http("/api/public/reservations", new { licensePlate = "30A-111", vehicleType = "Car" }, 409, token: null);
        await s.Http($"/api/payments/{(await s.Http("/api/payments"))[0]!["id"]}/confirm", new { });
        await Enter("d2", "30A-111");

        await s.Http("/api/blocks", new { licensePlate = "51F-666", reason = "Gây rối trong bãi" }, 201, session: admin);
        Check.True(((string)(await Enter("b1", "51f-666", status: 409))["message"]!).Contains("Gây rối"), "Xe bị chặn");
        var hidden = await s.Http("/api/public/reservations", new { licensePlate = "51F-666", vehicleType = "Car" }, 409, token: null);
        Check.True(!hidden.ToJsonString().Contains("Gây rối"), "Không nói lý do chặn cho người lạ");
        await s.Http("/api/blocks/remove", new { licensePlate = "51F-666" }, session: admin);
        await Enter("b2", "51F-666");
        await s.Http("/api/settings", new { block_debt = 0 }, session: admin);
        await Leave("b3", "51F-666");
        await Enter("b4", "51F-666"); // Tắt quy định chặn nợ.
        await s.Http("/api/customers", status: 403);
    }

    [Scenario("Ca làm việc: mở, thu tiền, chốt lệch, duyệt, phân quyền")]
    public static async Task Shifts()
    {
        await using var s = await TestServer.Start(Db("shifts"));
        async Task<string> Login(string name, string password) => (string)(await s.Http("/api/auth/login", new { username = name, password }))["session"]!;
        string admin = await Login("admin", "123456");
        await s.Http("/api/users", new { username = "thu", password = "matkhau1", fullName = "Thu", role = "Staff" }, 201, session: admin);
        string staff = await Login("thu", "matkhau1");
        async Task<int> Bill(string plate, string kind)
        {
            await s.Http("/api/parking/entry", new { requestId = "e" + plate, licensePlate = plate, vehicleType = kind }, session: staff);
            await s.Http("/api/parking/exit", new { requestId = "o" + plate, licensePlate = plate }, session: staff);
            return (int)(await s.Http("/api/payments"))[0]!["id"]!;
        }
        int car = await Bill("30A-001", "Car"), bike = await Bill("29A-001", "Motorcycle"), later = await Bill("29A-002", "Motorcycle");
        Check.Equal("shift", (string?)(await s.Http($"/api/payments/{car}/confirm", new { }, 409, session: staff))["code"], "Phải mở ca trước");
        await s.Http("/api/shifts/open", new { opening_cash = -1 }, 400, session: staff);
        var shift = await s.Http("/api/shifts/open", new { opening_cash = 200000 }, 201, session: staff);
        await s.Http("/api/shifts/open", new { opening_cash = 0 }, 409, session: staff);
        await s.Http($"/api/payments/{car}/confirm", new { }, session: staff);
        await s.Http($"/api/payments/{car}/confirm", new { }, session: staff); // Bấm hai lần không cộng dồn.
        await s.Http($"/api/payments/{bike}/confirm", new { }, session: staff);
        await s.Http("/api/passes", new { licensePlate = "29V-1234", vehicleType = "Motorcycle", ownerName = "Anh Ba", months = 1 }, 201, session: staff);
        await s.Http("/api/shifts/open", new { opening_cash = 0 }, 201, session: admin);
        await s.Http($"/api/payments/{later}/confirm", new { }, session: admin); // Hai người cùng làm, tiền không lẫn ca.
        var current = (await s.Http("/api/shifts", session: staff))["current"]!;
        Check.Equal(335000, (int)current["expected_cash"]!, "200.000 + 30.000 + 5.000 + vé tháng 100.000");
        Check.Equal("difference", (string?)(await s.Http("/api/shifts/close", new { counted_cash = 330000, note = " " }, 409, session: staff))["code"], "Lệch tiền phải ghi lý do");
        var closed = await s.Http("/api/shifts/close", new { counted_cash = 330000, note = "Trả nhầm tiền thừa" }, session: staff);
        Check.True((int)closed["difference"]! == -5000 && (string?)closed["status"] == "waiting", "Chốt ca thiếu 5.000: " + closed);
        await s.Http("/api/shifts/close", new { counted_cash = 0 }, 409, session: staff);
        int id = (int)shift["id"]!;
        await s.Http($"/api/shifts/{id}/review", new { approve = true }, 403, session: staff);
        await s.Http($"/api/shifts/{id}/review", new { approve = false, note = "" }, 400, session: admin);
        Check.Equal("questioned", (string?)(await s.Http($"/api/shifts/{id}/review", new { approve = false, note = "Đếm lại giúp mình" }, session: admin))["status"], "Yêu cầu làm rõ");
        Check.Equal("approved", (string?)(await s.Http($"/api/shifts/{id}/review", new { approve = true }, session: admin))["status"], "Duyệt sau khi làm rõ");
        await s.Http($"/api/shifts/{id}/review", new { approve = false, note = "Đổi ý rồi" }, 409, session: admin); // Đã duyệt là chốt sổ.
        Check.Equal(1, (await s.Http("/api/shifts", session: staff))["list"]!.AsArray().Count, "Nhân viên chỉ thấy ca của mình");
        Check.Equal(2, (await s.Http("/api/shifts", session: admin))["list"]!.AsArray().Count, "Quản trị viên thấy tất cả");
        await s.Http("/api/shifts", status: 403);
        // Có quản trị viên thứ hai thì không ai được tự duyệt ca của mình.
        int own = (int)(await s.Http("/api/shifts/close", new { counted_cash = 5000 }, session: admin))["id"]!;
        await s.Http("/api/users", new { username = "sep", password = "matkhau1", fullName = "Sếp", role = "Admin" }, 201, session: admin);
        await s.Http($"/api/shifts/{own}/review", new { approve = true }, 403, session: admin);
        await s.Http($"/api/shifts/{own}/review", new { approve = true }, session: await Login("sep", "matkhau1"));
    }
}
