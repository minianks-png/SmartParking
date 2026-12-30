using Microsoft.Data.Sqlite;
using SmartParking.Client;
using SmartParking.Domain.Enums;
using SmartParking.Infrastructure.Data;
using SmartParking.LocalServer.Core;
using static TestEnvironment;

/// <summary>DesktopApp chạy ở máy khác.</summary>
static class DesktopTests
{
    [Scenario("DesktopApp ở máy khác: đăng nhập, đồng bộ, vào/ra, thanh toán, tài khoản")]
    public static async Task RemoteDesktop()
    {
        if (LanIp() is not { } ip) { Console.WriteLine("     (máy không có mạng LAN, bỏ qua)"); return; }
        var access = new AccessConfig("smartparking", "MA-KET-NOI", "MA-KET-NOI", true, "MA-KET-NOI");
        await using var s = await TestServer.Start(Db("remote"), access, lan: true);
        var saved = new[] { "SMARTPARKING_API_BASE", "SP_API_TOKEN", "SP_WPF_DB" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        Environment.SetEnvironmentVariable("SMARTPARKING_API_BASE", $"http://{ip}:{s.HttpPort}");
        Environment.SetEnvironmentVariable("SP_WPF_DB", Db("khong-duoc-dung"));
        string? replica = null;
        try
        {
            Environment.SetEnvironmentVariable("SP_API_TOKEN", "SAI");
            await Check.Throws(LocalServerClient.EnsureReadyAsync, "Sai mã kết nối thì app không được mở");
            Environment.SetEnvironmentVariable("SP_API_TOKEN", access.ApiToken);
            Check.True(SmartParkingDbContext.IsRemoteClient, "Phải nhận ra server ở máy khác");
            replica = SmartParkingDbContext.ResolveLocalDatabasePath();
            await LocalServerClient.EnsureReadyAsync();
            await Check.Throws(() => LocalServerClient.LoginAsync("admin", "sai"), "Sai mật khẩu");
            await Check.Throws(() => LocalServerClient.CreateUserAsync("x", "123456", "X", UserRole.Staff), "Chưa đăng nhập thì không tạo được tài khoản");
            var admin = await LocalServerClient.LoginAsync("ADMIN", "123456");
            Check.Equal(UserRole.Admin, admin.Role, "Vai trò admin");

            Check.Equal("B01", await LocalServerClient.EntryAsync("30A-77777", "Car"), "Xe vào từ máy khác");
            int session, payment;
            using (var db = new SmartParkingDbContext())
            {
                session = db.ParkingSessions.Single().ID;
                Check.Equal(8, db.ParkingSlots.Count(), "Bản sao có đủ 8 ô");
                Check.True(db.Users.All(u => u.PasswordHash == ""), "Không được gửi mã băm mật khẩu sang máy khác");
            }
            // Máy thứ ba thay đổi dữ liệu, bản sao thấy ngay sau khi đồng bộ.
            await s.Http("/api/parking/entry", new { requestId = "other", licensePlate = "29A-88888", vehicleType = "Motorcycle" },
                session: (string)(await s.Http("/api/auth/login", new { username = "admin", password = "123456" }))["session"]!);
            await LocalServerClient.SyncAsync();
            using (var db = new SmartParkingDbContext()) Check.Equal(2, db.ParkingSessions.Count(), "Đồng bộ phiên từ máy khác");

            await LocalServerClient.ExitAsync("30A-77777", session);
            using (var db = new SmartParkingDbContext())
            {
                Check.Equal(30000m, db.ParkingSessions.Single(x => x.ID == session).Fee, "Phí trong bản sao");
                payment = db.Payments.Single().ID;
            }
            await Check.Throws(() => LocalServerClient.ConfirmAsync(payment), "Chưa mở ca thì không thu tiền được");
            await LocalServerClient.OpenShiftAsync(500_000);
            await LocalServerClient.ConfirmAsync(payment);
            var (shift, _) = await LocalServerClient.ShiftsAsync();
            Check.Equal(530_000, shift!.ExpectedCash, "DesktopApp thấy tiền phải có trong ca");
            await Check.Throws(() => LocalServerClient.CloseShiftAsync(1, ""), "Chốt lệch phải có lý do");
            await LocalServerClient.CloseShiftAsync(530_000, "");
            await s.Http("/api/public/reservations", new { licensePlate = "51F-111", vehicleType = "Car" }, 201, token: null, host: ip);
            Check.True((await LocalServerClient.SlotsAsync()).Single(x => x.IsHeld) is { Number: "B04", Plate: "51F-111", Until: not null }, "DesktopApp thấy ô đang giữ chỗ");
            Check.True((await LocalServerClient.TicketAsync(session)) is { Reachable: true, Rows.Length: > 20 }, "DesktopApp lấy được vé QR");
            using (var db = new SmartParkingDbContext())
                Check.True(db.Payments.Single() is { Status: PaymentStatus.Paid, PaymentTime: not null }, "Hóa đơn đã thanh toán");

            await LocalServerClient.CreateUserAsync("nhanvien", "matkhau1", "Nhân viên A", UserRole.Staff);
            await Check.Throws(() => LocalServerClient.CreateUserAsync("NhanVien", "matkhau1", "Trùng", UserRole.Staff), "Trùng tên đăng nhập");
            await Check.Throws(() => LocalServerClient.SetUserActiveAsync(admin.ID, false), "Không được tự khóa mình");
            int staff;
            using (var db = new SmartParkingDbContext()) staff = db.Users.Single(u => u.Username == "nhanvien").ID;
            await LocalServerClient.LoginAsync("nhanvien", "matkhau1");
            await Check.Throws(() => LocalServerClient.SetUserActiveAsync(admin.ID, false), "Nhân viên không được khóa admin");
            await LocalServerClient.LoginAsync("admin", "123456");
            await LocalServerClient.SetUserActiveAsync(staff, false);
            await Check.Throws(() => LocalServerClient.LoginAsync("nhanvien", "matkhau1"), "Tài khoản đã khóa");
        }
        finally
        {
            foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
            SqliteConnection.ClearAllPools();
            if (replica != null) foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(replica + suffix);
        }
    }
}
