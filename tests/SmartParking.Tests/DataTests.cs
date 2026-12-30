using Microsoft.Data.Sqlite;
using SmartParking.Client;
using SmartParking.Infrastructure.Data;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Tools;
using static TestEnvironment;

/// <summary>Đồng bộ, xem lại, sao lưu và nhập dữ liệu.</summary>
static class DataTests
{
    [Scenario("Đồng bộ phần thay đổi khớp với tải lại từ đầu")]
    public static async Task IncrementalSync()
    {
        if (LanIp() is not { } ip) { Console.WriteLine("     (máy không có mạng LAN, bỏ qua)"); return; }
        var access = new AccessConfig("smartparking", "MA-KET-NOI", "MA-KET-NOI", true, "MA-KET-NOI");
        string path = Db("sync");
        await using var s = await TestServer.Start(path, access, lan: true);
        var saved = new[] { "SMARTPARKING_API_BASE", "SP_API_TOKEN" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        Environment.SetEnvironmentVariable("SMARTPARKING_API_BASE", $"http://{ip}:{s.HttpPort}");
        Environment.SetEnvironmentVariable("SP_API_TOKEN", access.ApiToken);
        string? replica = null;
        string Dump(string file, string table, string columns)
        {
            using var c = Sql.Open(file);
            return string.Join("\n", c.Rows($"SELECT {columns} FROM {table} ORDER BY ID").Select(r => string.Join("|", r.Values)));
        }
        void Same(string when)
        {
            foreach (var (table, columns) in new[] { ("Vehicles", "ID,LicensePlate"), ("ParkingSessions", "ID,EntryTime,ExitTime,Fee,Status"), ("Payments", "ID,Amount,PaymentTime,Status"), ("ParkingSlots", "ID,Status") })
                Check.Equal(Dump(path, table, columns), Dump(replica!, table, columns), $"{when}: bảng {table} phải khớp server");
        }
        try
        {
            replica = SmartParkingDbContext.ResolveLocalDatabasePath();
            for (int i = 0; i < 12; i++)
            {
                await s.Http("/api/parking/entry", new { requestId = "i" + i, licensePlate = $"30A-{100 + i}", vehicleType = "Car" });
                if (i != 1) await s.Http("/api/parking/exit", new { requestId = "o" + i, licensePlate = $"30A-{100 + i}" });
            }
            await LocalServerClient.EnsureReadyAsync();
            Same("Lần đầu");
            await s.Http("/api/payments/2/confirm", new { });       // Hóa đơn cũ
            await s.Http("/api/parking/exit", new { requestId = "o1", licensePlate = "30A-101" }); // Phiên cũ vẫn mở
            await s.Http("/api/parking/entry", new { requestId = "new", licensePlate = "29A-999", vehicleType = "Motorcycle" });
            await LocalServerClient.SyncAsync();
            Same("Sau khi dữ liệu cũ và mới cùng đổi");
            for (int id = 1; id <= 12; id++) await s.Http($"/api/payments/{id}/confirm", new { });
            await LocalServerClient.SyncAsync();
            var next = RemoteReplica.Next();
            Check.True(next is { Payments: 13, Sessions: 13, Vehicles: 14 }, "Lần sau chỉ tải phần còn đổi được: " + next);
            using (var c = Sql.Open(path)) c.Run("DELETE FROM LinkedPaymentDetails WHERE PaymentID=3;DELETE FROM Payments WHERE ID=3"); // Giả lập server đổi sang database khác.
            await LocalServerClient.SyncAsync();
            Same("Số dòng lệch thì tự tải lại từ đầu");
        }
        finally
        {
            foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
            SqliteConnection.ClearAllPools();
            if (replica != null) foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(replica + suffix);
        }
    }

    [Scenario("Tua lại lịch sử, xuất Excel, sao lưu hằng ngày")]
    public static async Task ReplayExportBackup()
    {
        string path = Db("replay");
        await using var s = await TestServer.Start(path);
        await s.Http("/api/parking/entry", new { requestId = "r1", licensePlate = "30A-111", vehicleType = "Car" });
        await s.Http("/api/parking/entry", new { requestId = "r2", licensePlate = "30A-111", vehicleType = "Car" }, 409);
        await s.Http("/api/parking/entry", new { requestId = "r3", licensePlate = "29A-222", vehicleType = "Motorcycle" });
        await s.Http("/api/parking/exit", new { requestId = "r4", licensePlate = "29A-222" });
        using (var c = Sql.Open(path)) c.Run("UPDATE ParkingSessions SET EntryTime=$1 WHERE ID=1", Clock.Stamp(-86400));
        string today = Clock.Stamp()[..10], yesterday = Clock.Stamp(-86400)[..10];
        var now = await s.Http("/api/replay");
        Check.Equal(today, (string?)now["date"], "Mặc định là ngày mới nhất");
        Check.Equal(2, now["days"]!.AsArray().Count, "Hai ngày có dữ liệu");
        Check.True(now["slots"]!.AsArray().Count(x => (string?)x!["state"] == "occupied") == 1, "Đầu ngày còn xe từ hôm trước");
        var kinds = now["events"]!.AsArray().Select(e => $"{e!["direction"]}:{e["success"]}").ToList();
        Check.Equal("entry:false,entry:true,exit:true", string.Join(",", kinds), "Thứ tự sự kiện trong ngày");
        var past = await s.Http("/api/replay?date=" + yesterday);
        Check.True(past["events"]!.AsArray().Count == 1 && past["slots"]!.AsArray().All(x => (string?)x!["state"] == "free"), "Hôm trước: bãi trống rồi một xe vào");
        await s.Http("/api/replay?date=hom-qua", status: 400);

        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", s.Access.ApiToken);
        var excel = await http.GetByteArrayAsync($"http://127.0.0.1:{s.HttpPort}/api/export/sessions.xlsx");
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(excel)))
        using (var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()))
            Check.True(reader.ReadToEnd() is var xml && xml.Contains("30A-111") && xml.Contains("Chờ thu"), "File Excel có dữ liệu");

        string? copy = DailyBackup.Run(path);
        using (var c = Sql.Open(copy!, readOnly: true, pooling: false)) Check.Equal(2L, (long)c.Scalar("SELECT COUNT(*) FROM ParkingSessions")!, "Bản sao lưu đọc được");
        Check.True(DailyBackup.Run(path) == null, "Mỗi ngày chỉ sao lưu một lần");
        for (int i = 1; i <= 9; i++) File.Copy(copy!, copy!.Replace(today, $"2020-01-0{i}"));
        File.Delete(copy!);
        DailyBackup.Run(path);
        Check.Equal(7, Directory.GetFiles(Path.GetDirectoryName(copy)!).Length, "Chỉ giữ 7 bản gần nhất");
    }

    [Scenario("Nhập database cũ, không ghi đè")]
    public static async Task Import()
    {
        await using (var s = await TestServer.Start(Db("source")))
            await s.Http("/api/parking/entry", new { requestId = "i", licensePlate = "IMP-0001", vehicleType = "Car" });
        string copy = DatabaseImport.Run(Db("source"), Db("copy"));
        using (var c = Sql.Open(copy)) Check.Equal(1L, (long)c.Scalar("SELECT COUNT(*) FROM ParkingSessions")!, "Dữ liệu được chép");
        await Check.Throws(() => Task.Run(() => DatabaseImport.Run(Db("source"), Db("copy"))), "Không được ghi đè");
    }

    [Scenario("Sân kiểm thử tải: 4 kịch bản, không đụng dữ liệu thật")]
    public static async Task Lab()
    {
        string path = Db("lab");
        await using var s = await TestServer.Start(path);
        // Chạy lặp với 60 thiết bị để lộ các lỗi chỉ xuất hiện khi thiết bị ngắt đúng lúc server đang phát kết quả.
        foreach (var (scenario, accepted) in new[] { ("duplicate", 60), ("sensor", 7), ("rush", 8), ("reconnect", 8), ("rush", 8), ("reconnect", 8) })
        {
            var r = await s.Http("/api/lab/run", new { scenario, cars = 60 });
            Check.True((bool)r["passed"]! && (int)r["accepted"]! == accepted && (int)r["unanswered"]! == 0, $"{scenario}: {r["checks"]}, nhận {r["accepted"]}");
        }
        await s.Http("/api/lab/run", new { scenario = "xoa-het", cars = 20 }, 400);
        await s.Http("/api/lab/run", new { scenario = "rush", cars = 5000 }, 400);
        using var c = Sql.Open(path);
        Check.Equal(0L, (long)c.Scalar("SELECT COUNT(*) FROM ParkingSessions")!, "Dữ liệu thật không bị đụng tới");
    }
}
