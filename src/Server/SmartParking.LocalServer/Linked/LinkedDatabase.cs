using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SmartParking.Application.Services;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>
/// Nghiệp vụ gửi xe. MQTT, REST và DesktopApp cùng dùng một database SQLite;
/// chỉ lớp này được phép ghi phiên gửi xe và hóa đơn.
/// </summary>
public sealed partial class LinkedDatabase : ReadDatabase
{
    private const string OperationalSlots = "('A01','A02','A03','A04','B01','B02','B03','B04')";
    private const double SensorValidSeconds = 90;

    [GeneratedRegex(@"^[A-Z0-9.-]{3,24}$")] private static partial Regex PlatePattern();

    public LinkedDatabase(string path, string schemaFile) : base(path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using (var c = Sql.Open(FilePath)) c.Run(File.ReadAllText(schemaFile));
        Sql.Write(FilePath, Seed);
    }

    private static int Seed(SqliteConnection c)
    {
        foreach (var (area, name, description, type) in new[]
                 { ("A", "Khu A", "Khu vực dành cho xe máy", 0), ("B", "Khu B", "Khu vực dành cho ô tô", 1) })
        {
            var id = c.Scalar("SELECT ID FROM ParkingAreas WHERE AreaName=$1", name)
                ?? c.Insert("INSERT INTO ParkingAreas(AreaName,Description,IsActive) VALUES($1,$2,1)", name, description);
            for (int i = 1; i <= 4; i++)
                c.Run("INSERT OR IGNORE INTO ParkingSlots(SlotNumber,Status,ParkingAreaID,VehicleType) VALUES($1,0,$2,$3)", $"{area}{i:00}", id, type);
        }
        foreach (var type in Enum.GetValues<VehicleType>())
        {
            var rule = PricingRule.Default(type);
            c.Run("INSERT OR IGNORE INTO LinkedPricing VALUES($1,$2,$3,$4)", (int)type, (long)rule.DayFee, (long)rule.OvernightFee, rule.MinOvernightHours);
        }
        SeedSettings(c);
        var users = new SqliteUserRepository(c);
        if (users.GetByUsername("admin") == null)
            new UserService(users).CreateUser("admin", Environment.GetEnvironmentVariable("SP_WPF_ADMIN_PASSWORD") ?? "123456", "Administrator", UserRole.Admin);
        return c.Run("""
            UPDATE ParkingSlots SET Status=CASE WHEN EXISTS(
                SELECT 1 FROM ParkingSessions p WHERE p.ParkingSlotID=ParkingSlots.ID AND p.ExitTime IS NULL) THEN 1 ELSE 0 END
            """);
    }

    private static void AddEvent(SqliteConnection c, string kind, object detail, string? topic = null) =>
        c.Run("INSERT INTO LinkedEvents(Kind,Topic,Detail,CreatedAt) VALUES($1,$2,$3,$4)", kind, topic, Json.Text(detail), Clock.Stamp());

    // ---------------------------------------------------------------- Đọc dữ liệu

    public List<Row> Events(int limit) =>
        Query("SELECT ID AS id, Kind AS kind, Topic AS topic, Detail AS detail, CreatedAt AS created_at FROM LinkedEvents ORDER BY ID DESC LIMIT $1", limit);

    public override Dictionary<string, object?> Dashboard()
    {
        var data = base.Dashboard();
        data["mode"] = "linked";
        var sensors = Query("SELECT SlotNumber, Occupied FROM LinkedSensors").ToDictionary(r => r.Text("SlotNumber")!, r => r.Long("Occupied") == 1);
        var reserved = Query("SELECT s.SlotNumber FROM LinkedReservations r JOIN ParkingSlots s ON s.ID=r.SlotID WHERE r.Status=0 AND r.ExpiresAt>$1", Clock.Stamp())
            .Select(r => r.Text("SlotNumber")!).ToHashSet();
        var stats = (Dictionary<string, object?>)data["stats"]!;
        int held = 0;
        foreach (var slot in (List<Row>)data["slots"]!)
        {
            if (slot.Text("state") == "free" && reserved.Contains(slot.Text("slot")!)) { slot["state"] = "reserved"; held++; }
            slot["sensor_state"] = !sensors.TryGetValue(slot.Text("slot")!, out var occupied) ? "unknown" : occupied ? "occupied" : "free";
        }
        stats["free"] = (int)stats["free"]! - held;
        stats["reserved"] = held;
        return data;
    }

    /// <summary>Ảnh chụp nhất quán của sơ đồ kèm con trỏ sự kiện để giao diện chỉ diễn mỗi giao dịch một lần.</summary>
    public object Traffic(long? after, int limit)
    {
        using var c = OpenRead();
        using var snapshot = c.BeginTransaction(deferred: true);
        long latest = (long)c.Scalar("SELECT COALESCE(MAX(ID),0) FROM LinkedEvents WHERE Kind IN ('entry','exit')")!;
        var slots = c.Rows($"""
            SELECT s.SlotNumber AS slot, CASE WHEN s.VehicleType=0 THEN 'Motorcycle' ELSE 'Car' END AS vehicle_type,
                v.LicensePlate AS license_plate, p.ID AS session_id, p.EntryTime AS entry_time,
                CASE WHEN p.ID IS NOT NULL THEN 'occupied'
                     WHEN s.Status=1 OR q.Occupied=1 THEN 'blocked' WHEN r.ID IS NOT NULL THEN 'reserved' ELSE 'free' END AS state,
                CASE WHEN q.Occupied=1 AND q.UpdatedAt<$1 THEN 1 ELSE 0 END AS sensor_silent, q.UpdatedAt AS sensor_time,
                r.LicensePlate AS reserved_plate, r.CreatedAt AS reserved_at, r.ExpiresAt AS reserved_until, k.CreatedAt AS pickup_at
            FROM ParkingSlots s LEFT JOIN ParkingSessions p ON p.ParkingSlotID=s.ID AND p.ExitTime IS NULL
            LEFT JOIN Vehicles v ON v.ID=p.VehicleID LEFT JOIN LinkedSensors q ON q.SlotNumber=s.SlotNumber
            LEFT JOIN LinkedReservations r ON r.SlotID=s.ID AND r.Status=0 AND r.ExpiresAt>$2 LEFT JOIN LinkedPickups k ON k.SessionID=p.ID
            WHERE s.SlotNumber IN {OperationalSlots} ORDER BY s.SlotNumber
            """, Clock.Stamp(-SensorValidSeconds), Clock.Stamp());

        var prices = Rules(c);
        // Phí tạm tính nếu xe ra ngay lúc này, để nhân viên báo trước cho khách.
        foreach (var slot in slots.Where(s => s["entry_time"] != null))
        {
            var charge = Charge(c, prices, slot.Text("license_plate")!, slot.Text("vehicle_type") == "Car" ? VehicleType.Car : VehicleType.Motorcycle, slot.Text("entry_time")!, Clock.Stamp());
            slot["fee_now"] = charge.Fee;
            slot["has_pass"] = charge.PassId != null;
        }

        bool reset = after is null || after > latest;
        var history = c.Rows("SELECT * FROM LinkedEvents WHERE Kind IN ('entry','exit') ORDER BY ID DESC LIMIT 8").Select(TrafficEvent).ToList();
        var rows = reset ? [] : c.Rows("SELECT * FROM LinkedEvents WHERE Kind IN ('entry','exit') AND ID>$1 ORDER BY ID LIMIT $2", after, limit);
        long cursor = reset ? latest : rows.Count > 0 ? rows[^1].Long("ID") : after!.Value;
        int Count(string state) => slots.Count(s => s.Text("state") == state);
        return new
        {
            time = Clock.Stamp(), slots, stats = new { free = Count("free"), occupied = Count("occupied"), blocked = Count("blocked"), reserved = Count("reserved") },
            cursor, events = rows.Select(TrafficEvent).ToList(), history, reset, has_more = cursor < latest
        };
    }

    /// <summary>Doanh thu đã thu và số lượt xe vào theo từng ngày gần nhất, ngày trống có giá trị 0.</summary>
    public object Report(int days)
    {
        using var c = OpenRead();
        var paid = c.Rows("SELECT substr(PaymentTime,1,10) AS day, SUM(CAST(Amount AS NUMERIC)) AS total FROM Payments WHERE Status=1 GROUP BY 1")
            .Where(r => r["day"] != null).ToDictionary(r => r.Text("day")!, r => r["total"]);
        var visits = c.Rows("SELECT substr(EntryTime,1,10) AS day, COUNT(*) AS total FROM ParkingSessions GROUP BY 1").ToDictionary(r => r.Text("day")!, r => r["total"]);
        var today = DateTime.Parse(Clock.Stamp()).Date;
        return Enumerable.Range(0, days).Select(i => today.AddDays(i - days + 1).ToString("yyyy-MM-dd"))
            .Select(day => new { day, revenue = paid.GetValueOrDefault(day) ?? 0, visits = visits.GetValueOrDefault(day) ?? 0 }).ToList();
    }

    private static object TrafficEvent(Row row)
    {
        var d = Json.TryObject(row.Text("Detail")!) ?? [];
        return new
        {
            id = row.Long("ID"), direction = row.Text("Kind"), time = row.Text("CreatedAt"), source = d.Str("source") ?? "Linked",
            success = d.Bool("success") ?? false, license_plate = d["licensePlate"], vehicle_type = d["vehicleType"],
            slot = d["slot"], session_id = d["sessionId"], fee = d["fee"], message = d.Str("message") ?? ""
        };
    }

    /// <summary>
    /// Dữ liệu cho bản sao của DesktopApp ở máy khác. Phiên đã đóng và hóa đơn đã thu không đổi nữa, nên máy khách
    /// chỉ xin từ dòng cũ nhất còn có thể đổi (from = 0 là lấy tất cả). Bộ đếm giúp máy khách biết bản sao có thiếu dòng không.
    /// Danh sách tài khoản chỉ gửi khi đã đăng nhập; mã băm mật khẩu không bao giờ được gửi.
    /// </summary>
    public object SyncSnapshot(long vehiclesFrom = 0, long sessionsFrom = 0, long paymentsFrom = 0, bool withUsers = true)
    {
        using var c = OpenRead();
        using var snapshot = c.BeginTransaction(deferred: true);
        return new
        {
            ParkingAreas = c.Rows("SELECT ID,AreaName,Description,IsActive FROM ParkingAreas"),
            ParkingSlots = c.Rows("SELECT ID,SlotNumber,Status,ParkingAreaID,VehicleType FROM ParkingSlots"),
            Vehicles = c.Rows("SELECT ID,LicensePlate,VehicleType FROM Vehicles WHERE ID>=$1", vehiclesFrom),
            ParkingSessions = c.Rows("SELECT ID,VehicleID,ParkingSlotID,EntryTime,ExitTime,Fee,Status FROM ParkingSessions WHERE ID>=$1", sessionsFrom),
            Payments = c.Rows("SELECT ID,ParkingSessionID,Amount,PaymentTime,Status FROM Payments WHERE ID>=$1", paymentsFrom),
            Users = withUsers ? c.Rows("SELECT ID,Username,FullName,Role,IsActive FROM Users") : null,
            Counts = c.First("SELECT (SELECT COUNT(*) FROM Vehicles) AS Vehicles, (SELECT COUNT(*) FROM ParkingSessions) AS ParkingSessions, (SELECT COUNT(*) FROM Payments) AS Payments")
        };
    }

    // ---------------------------------------------------------------- Xe vào / ra

    /// <summary>
    /// Xử lý một yêu cầu trong một transaction. Gửi lại cùng requestId và cùng nội dung sẽ nhận đúng kết quả cũ.
    /// </summary>
    public JsonObject Request(string direction, JsonObject data, string source, string? user = null)
    {
        bool entry = direction == "entry";
        string? requestId = data.Str("requestId")?.Trim();
        string plate = Regex.Replace(data.Str("licensePlate") ?? "", @"\s+", "").ToUpperInvariant();
        VehicleType? type = data.Str("vehicleType")?.ToLowerInvariant() switch
        {
            "motorcycle" => VehicleType.Motorcycle, "car" => VehicleType.Car, _ => null
        };
        var sessionNode = entry ? null : data["sessionId"];

        var result = new JsonObject
        {
            ["requestId"] = requestId, ["success"] = false, ["licensePlate"] = plate == "" ? null : plate, ["vehicleType"] = type?.ToString(),
            ["slot"] = null, ["sessionId"] = null, ["entryTime"] = null, ["message"] = ""
        };
        if (!entry) { result["exitTime"] = null; result["fee"] = null; result["paymentStatus"] = null; }

        if (string.IsNullOrEmpty(requestId) || requestId.Length > 100)
        {
            result["message"] = "RequestId không hợp lệ";
            return result;
        }

        // Dạng chuẩn hóa để nhận ra yêu cầu lặp; giữ đúng định dạng của các bản ghi đã có trong database.
        static string Text(string? value) => JsonSerializer.Serialize(value);
        string body = $"{{\"licensePlate\": {Text(plate)}, \"sessionId\": {sessionNode?.ToJsonString() ?? "null"}, \"vehicleType\": {Text(entry ? type?.ToString() : null)}}}";

        return Sql.Write(FilePath, c =>
        {
            if (c.First("SELECT Body,Result FROM LinkedRequests WHERE Direction=$1 AND RequestID=$2", direction, requestId) is { } old)
            {
                if (old.Text("Body") == body) return Json.TryObject(old.Text("Result")!)!;
                result["message"] = "RequestId đã sử dụng với nội dung khác";
                return result;
            }

            if (!PlatePattern().IsMatch(plate)) result["message"] = "Biển số không hợp lệ";
            else if (entry && type is null) result["message"] = "Chọn Motorcycle hoặc Car";
            else if (sessionNode != null && !(sessionNode is JsonValue v && v.TryGetValue(out long id) && id > 0)) result["message"] = "SessionId không hợp lệ";
            else if (entry) Enter(c, plate, type!.Value, result);
            else Leave(c, plate, sessionNode?.GetValue<long>(), result);

            c.Run("INSERT INTO LinkedRequests VALUES($1,$2,$3,$4,$5)", direction, requestId, body, Json.Text(result), Clock.Stamp());
            var detail = result.DeepClone().AsObject();
            detail["source"] = source;
            if (user != null) detail["user"] = user;
            AddEvent(c, direction, detail, $"{Topics.Root}/gate/{direction}/request");
            return result;
        });
    }

    private static Row? ActiveSession(SqliteConnection c, long vehicleId) => c.First("""
        SELECT p.*, s.SlotNumber FROM ParkingSessions p JOIN ParkingSlots s ON s.ID=p.ParkingSlotID
        WHERE p.VehicleID=$1 AND p.ExitTime IS NULL
        """, vehicleId);

    private static void Enter(SqliteConnection c, string plate, VehicleType type, JsonObject result)
    {
        var vehicle = c.First("SELECT * FROM Vehicles WHERE LicensePlate=$1", plate);
        if (vehicle != null && vehicle.Long("VehicleType") != (int)type) { result["message"] = "Loại xe không trùng hồ sơ đã đăng ký"; return; }
        if (vehicle != null && ActiveSession(c, vehicle.Long("ID")) != null) { result["message"] = "Xe đang có lượt gửi hoạt động"; return; }
        if (EntryRefusal(c, plate) is { } refusal) { result["message"] = refusal; result["alert"] = true; return; }

        var booking = c.First("SELECT r.*, s.SlotNumber FROM LinkedReservations r JOIN ParkingSlots s ON s.ID=r.SlotID WHERE r.LicensePlate=$1 AND r.Status=0 AND r.ExpiresAt>$2", plate, Clock.Stamp());
        if (booking != null && booking.Long("VehicleType") != (int)type) { result["message"] = "Loại xe khác với lúc đặt chỗ"; return; }

        // Xe đã đặt chỗ được ưu tiên ô của mình. Ô đang giữ cho xe khác thì không cấp.
        // Ô trống theo phiên gửi, trừ ô mà cảm biến báo có vật chiếm chỗ. Cảm biến im lặng sau đó thì ô vẫn bị giữ, đến khi có tin mới hoặc nhân viên xác nhận.
        var slot = c.First($"""
            SELECT s.ID, s.SlotNumber FROM ParkingSlots s JOIN ParkingAreas a ON a.ID=s.ParkingAreaID
            WHERE s.VehicleType=$1 AND a.IsActive=1 AND s.SlotNumber IN {OperationalSlots}
              AND NOT EXISTS(SELECT 1 FROM ParkingSessions p WHERE p.ParkingSlotID=s.ID AND p.ExitTime IS NULL)
              AND NOT EXISTS(SELECT 1 FROM LinkedSensors q WHERE q.SlotNumber=s.SlotNumber AND q.Occupied=1)
              AND NOT EXISTS(SELECT 1 FROM LinkedReservations r WHERE r.SlotID=s.ID AND r.Status=0 AND r.ExpiresAt>$2 AND r.LicensePlate<>$3)
            ORDER BY CASE WHEN s.ID=$4 THEN 0 ELSE 1 END, s.SlotNumber LIMIT 1
            """, (int)type, Clock.Stamp(), plate, booking?["SlotID"]);
        if (slot == null) { result["message"] = "Bãi không còn vị trí phù hợp"; return; }

        long vehicleId = vehicle?.Long("ID") ?? c.Insert("INSERT INTO Vehicles(LicensePlate,VehicleType) VALUES($1,$2)", plate, (int)type);
        string now = Clock.Stamp();
        long session = c.Insert("INSERT INTO ParkingSessions(VehicleID,ParkingSlotID,EntryTime,Fee,Status) VALUES($1,$2,$3,'0.0',0)",
            vehicleId, slot.Long("ID"), now);
        c.Run("UPDATE ParkingSlots SET Status=1 WHERE ID=$1", slot.Long("ID"));

        // Đặt chỗ đã quá giờ nhưng tác vụ nền chưa kịp nhả thì khép lại luôn, để ô có thể được giữ lần nữa.
        c.Run("UPDATE LinkedReservations SET Status=2,ClosedAt=$1 WHERE Status=0 AND SlotID=$2 AND ExpiresAt<=$1", now, slot.Long("ID"));
        if (booking != null) c.Run("UPDATE LinkedReservations SET Status=1,ClosedAt=$1,SessionID=$2 WHERE ID=$3", now, session, booking.Long("ID"));

        result["success"] = true;
        result["slot"] = slot.Text("SlotNumber");
        result["sessionId"] = session;
        result["entryTime"] = Clock.Iso(now);
        result["message"] = $"Xe {plate} đã vào bãi tại vị trí {slot.Text("SlotNumber")}."
            + (booking == null ? "" : booking.Long("SlotID") == slot.Long("ID") ? " Đúng ô đã đặt." : $" Ô {booking.Text("SlotNumber")} đã đặt đang có vật cản nên đổi ô.")
            + PassNotice(c, plate);
    }

    private static void Leave(SqliteConnection c, string plate, long? sessionId, JsonObject result)
    {
        var vehicle = c.First("SELECT * FROM Vehicles WHERE LicensePlate=$1", plate);
        var active = vehicle == null ? null : ActiveSession(c, vehicle.Long("ID"));
        if (active == null || (sessionId != null && active.Long("ID") != sessionId))
        {
            result["message"] = "Không có phiên đang hoạt động phù hợp";
            return;
        }
        string now = Clock.Stamp();
        var type = (VehicleType)vehicle!.Long("VehicleType");
        var (fee, passId) = Charge(c, Rules(c), plate, type, active.Text("EntryTime")!, now);
        bool covered = passId != null && fee == 0;
        c.Run("UPDATE ParkingSessions SET ExitTime=$1,Fee=$2,Status=1 WHERE ID=$3", now, fee.ToString(), active.Long("ID"));
        c.Run("UPDATE ParkingSlots SET Status=0 WHERE ID=$1", active.Long("ParkingSlotID"));
        long payment = c.Insert("INSERT INTO Payments(ParkingSessionID,Amount,PaymentTime,Status) VALUES($1,$2,$3,$4)", active.Long("ID"), fee.ToString(), covered ? now : null, covered ? 1 : 0);
        c.Run("INSERT INTO LinkedPaymentDetails(PaymentID,OriginalAmount,PassID) VALUES($1,$2,$3)", payment, fee, passId);
        c.Run("DELETE FROM LinkedPickups WHERE SessionID=$1", active.Long("ID"));

        result["success"] = true;
        result["vehicleType"] = type.ToString();
        result["slot"] = active.Text("SlotNumber");
        result["sessionId"] = active.Long("ID");
        result["entryTime"] = Clock.Iso(active.Text("EntryTime"));
        result["exitTime"] = Clock.Iso(now);
        result["fee"] = fee;
        result["paymentStatus"] = covered ? "Paid" : "Pending";
        result["message"] = covered ? $"Xe {plate} đã ra bãi. Vé tháng, không thu phí." : $"Xe {plate} đã ra bãi. Phí {fee.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} VND; hóa đơn chờ thanh toán.";
    }

    // ---------------------------------------------------------------- Thanh toán, cảm biến, tài khoản

    /// <summary>Trả null nếu bản tin không hợp lệ, true nếu trạng thái đổi, false nếu chỉ báo lại trạng thái cũ.</summary>
    public bool? Sensor(string slot, string raw)
    {
        if (ParseOccupied(raw) is not { } occupied) return null;
        return Sql.Write<bool?>(FilePath, c =>
        {
            if (!c.Exists("SELECT 1 FROM ParkingSlots WHERE SlotNumber=$1", slot)) return null;
            bool changed = !c.Exists("SELECT 1 FROM LinkedSensors WHERE SlotNumber=$1 AND Occupied=$2", slot, occupied ? 1 : 0);
            c.Run("""
                INSERT INTO LinkedSensors VALUES($1,$2,$3)
                ON CONFLICT(SlotNumber) DO UPDATE SET Occupied=excluded.Occupied, UpdatedAt=excluded.UpdatedAt
                """, slot, occupied ? 1 : 0, Clock.Stamp());
            if (changed) AddEvent(c, "sensor", new { slot, occupied });
            return changed;
        });
    }

    /// <summary>Nhân viên đã ra tận ô kiểm tra và xác nhận không còn vật cản.</summary>
    public object ClearSensor(string slot, string user) => Sql.Write(FilePath, c =>
    {
        if (c.Run("UPDATE LinkedSensors SET Occupied=0,UpdatedAt=$1 WHERE SlotNumber=$2 AND Occupied=1", Clock.Stamp(), slot) == 0)
            throw new ApiException("Ô này không bị cảm biến báo vật cản.", 409);
        AddEvent(c, "sensor", new { slot, occupied = false, user });
        return new { slot, state = "free" };
    });

    public void DeviceEvent(string client, string address, bool online) =>
        Sql.Write(FilePath, c => { AddEvent(c, "device", new { client, address, online }); return 0; });

    /// <summary>Chấp nhận true/false, 1/0, occupied/available/free hoặc JSON object có trường occupied/status.</summary>
    public static bool? ParseOccupied(string raw)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(raw); }
        catch (JsonException) { node = JsonValue.Create(raw.Trim()); }
        if (node is JsonObject o) node = o["occupied"] ?? o["status"];
        return node?.ToString().ToLowerInvariant() switch
        {
            "occupied" or "true" or "1" => true,
            "available" or "free" or "false" or "0" => false,
            _ => null
        };
    }

    public T WithUsers<T>(Func<SqliteUserRepository, UserService, T> work) => Sql.Write(FilePath, c =>
    {
        var repository = new SqliteUserRepository(c);
        return work(repository, new UserService(repository));
    });
}
