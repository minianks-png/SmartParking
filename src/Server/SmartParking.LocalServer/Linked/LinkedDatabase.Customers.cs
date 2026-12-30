using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Vé tháng, danh sách chặn, xe còn nợ và vé điện tử của tài xế.</summary>
public sealed partial class LinkedDatabase
{
    private const int PassWarningDays = 5;

    // ---------------------------------------------------------------- Vé tháng

    /// <summary>
    /// Phí của một lượt gửi: phần thời gian nằm trong vé tháng được miễn, phần nằm ngoài tính như xe thường.
    /// PassId khác null nghĩa là vé tháng có che ít nhất một phần lượt gửi.
    /// </summary>
    private static (long Fee, long? PassId) Charge(SqliteConnection c, Dictionary<VehicleType, PricingRule> prices, string plate, VehicleType type, string entry, string exit)
    {
        DateTime from = DateTime.Parse(entry), to = DateTime.Parse(exit);
        if (to < from) to = from;
        var passes = c.Rows("SELECT * FROM LinkedPasses WHERE LicensePlate=$1 AND VehicleType=$2 AND StartDate<=$3 AND EndDate>=$4 ORDER BY StartDate",
            plate, (int)type, to.ToString("yyyy-MM-dd"), from.ToString("yyyy-MM-dd"));
        if (passes.Count == 0) return ((long)prices[type].CalculateFee(from, to), null);
        long fee = 0;
        var cursor = from;
        foreach (var pass in passes)
        {
            var start = DateTime.Parse(pass.Text("StartDate")!);
            if (start > cursor) fee += (long)prices[type].CalculateFee(cursor, start);
            var end = DateTime.Parse(pass.Text("EndDate")!).AddDays(1);
            if (end > cursor) cursor = end;
        }
        if (cursor < to) fee += (long)prices[type].CalculateFee(cursor, to);
        return (fee, passes[0].Long("ID"));
    }

    private static string? PassEnd(SqliteConnection c, string plate) =>
        (string?)c.Scalar("SELECT MAX(EndDate) FROM LinkedPasses WHERE LicensePlate=$1 AND EndDate>=$2", plate, Clock.Stamp()[..10]);

    private static int DaysLeft(string end) => (DateTime.Parse(end) - DateTime.Parse(Clock.Stamp()[..10])).Days;

    private static string PassNotice(SqliteConnection c, string plate) =>
        PassEnd(c, plate) is { } end ? DaysLeft(end) is var days && days == 0 ? " Vé tháng hết hạn hôm nay." : days <= PassWarningDays ? $" Vé tháng còn {days} ngày." : " Xe có vé tháng." : "";

    public object SellPass(JsonObject data, LoginUser user)
    {
        string plate = PlateOf(data), owner = data.Str("ownerName")?.Trim() ?? "";
        var type = KindOf(data);
        long months = Whole(data, "months", 1, 12);
        if (owner.Length is < 2 or > 80) throw new ApiException("Nhập tên chủ xe");
        return Sql.Write(FilePath, c =>
        {
            long shift = OpenShiftOf(c, user);
            if (c.Exists("SELECT 1 FROM Vehicles WHERE LicensePlate=$1 AND VehicleType<>$2", plate, (int)type) ||
                c.Exists("SELECT 1 FROM LinkedPasses WHERE LicensePlate=$1 AND VehicleType<>$2", plate, (int)type)) throw new ApiException("Loại xe không trùng hồ sơ đã đăng ký.", 409);
            // Gia hạn sớm thì nối tiếp vé cũ, khách không mất ngày nào.
            var start = PassEnd(c, plate) is { } current ? DateTime.Parse(current).AddDays(1) : DateTime.Parse(Clock.Stamp()[..10]);
            string from = start.ToString("yyyy-MM-dd"), to = start.AddMonths((int)months).AddDays(-1).ToString("yyyy-MM-dd");
            long price = months * Setting(c, type == VehicleType.Car ? "pass_price_car" : "pass_price_motorcycle");
            long id = c.Insert("INSERT INTO LinkedPasses(LicensePlate,VehicleType,OwnerName,StartDate,EndDate,Price,ShiftID,CreatedAt) VALUES($1,$2,$3,$4,$5,$6,$7,$8)",
                plate, (int)type, owner, from, to, price, shift, Clock.Stamp());
            AddEvent(c, "pass", new { id, plate, from, to, price, user = user.Username });
            return new { id, license_plate = plate, start_date = from, end_date = to, price };
        });
    }

    // ---------------------------------------------------------------- Chặn xe, nợ cũ

    /// <summary>Lý do không cho xe vào bãi, hoặc null nếu xe bình thường.</summary>
    private static string? EntryRefusal(SqliteConnection c, string plate)
    {
        if (c.First("SELECT Reason FROM LinkedBlocks WHERE LicensePlate=$1", plate) is { } block) return $"Xe {plate} bị chặn: {block.Text("Reason")}";
        if (Setting(c, "block_debt") == 0) return null;
        var debt = c.First("""
            SELECT COUNT(*) AS n, COALESCE(SUM(CAST(b.Amount AS INTEGER)),0) AS total FROM Payments b
            JOIN ParkingSessions p ON p.ID=b.ParkingSessionID JOIN Vehicles v ON v.ID=p.VehicleID WHERE v.LicensePlate=$1 AND b.Status=0
            """, plate)!;
        return debt.Long("n") == 0 ? null : $"Xe {plate} còn nợ {debt.Long("total").ToString("N0", Vnd)} ₫ từ lượt trước. Thu tiền ở trang Thanh toán rồi cho vào lại.";
    }

    public object Block(JsonObject data, LoginUser user)
    {
        string plate = PlateOf(data), reason = ReasonOf(data);
        return Sql.Write(FilePath, c =>
        {
            c.Run("INSERT INTO LinkedBlocks VALUES($1,$2,$3,$4) ON CONFLICT(LicensePlate) DO UPDATE SET Reason=excluded.Reason,CreatedBy=excluded.CreatedBy,CreatedAt=excluded.CreatedAt",
                plate, reason, user.Username, Clock.Stamp());
            c.Run("UPDATE LinkedReservations SET Status=3,ClosedAt=$1 WHERE LicensePlate=$2 AND Status=0", Clock.Stamp(), plate);
            AddEvent(c, "block", new { plate, blocked = true, reason, user = user.Username });
            return new { license_plate = plate, blocked = true };
        });
    }

    public object Unblock(JsonObject data, LoginUser user)
    {
        string plate = PlateOf(data);
        return Sql.Write(FilePath, c =>
        {
            if (c.Run("DELETE FROM LinkedBlocks WHERE LicensePlate=$1", plate) == 0) throw new ApiException("Xe này không bị chặn.", 409);
            AddEvent(c, "block", new { plate, blocked = false, user = user.Username });
            return new { license_plate = plate, blocked = false };
        });
    }

    public object Customers()
    {
        using var c = OpenRead();
        string today = Clock.Stamp()[..10];
        var passes = c.Rows($"""
            SELECT LicensePlate AS license_plate, CASE VehicleType {VehicleKind} AS vehicle_type, MIN(StartDate) AS start_date, MAX(EndDate) AS end_date,
                (SELECT OwnerName FROM LinkedPasses x WHERE x.LicensePlate=LinkedPasses.LicensePlate ORDER BY ID DESC LIMIT 1) AS owner
            FROM LinkedPasses GROUP BY LicensePlate,VehicleType ORDER BY MAX(EndDate)<$1, MAX(EndDate) LIMIT 200
            """, today);
        foreach (var p in passes) p["days_left"] = DaysLeft(p.Text("end_date")!);
        return new
        {
            passes,
            blocks = c.Rows("SELECT LicensePlate AS license_plate, Reason AS reason, CreatedBy AS created_by, CreatedAt AS created_at FROM LinkedBlocks ORDER BY CreatedAt DESC"),
            debts = c.Rows("""
                SELECT v.LicensePlate AS license_plate, COUNT(*) AS bills, SUM(CAST(b.Amount AS INTEGER)) AS total, MIN(p.ExitTime) AS since FROM Payments b
                JOIN ParkingSessions p ON p.ID=b.ParkingSessionID JOIN Vehicles v ON v.ID=p.VehicleID WHERE b.Status=0 GROUP BY v.ID ORDER BY since
                """)
        };
    }

    // ---------------------------------------------------------------- Vé điện tử

    public string TicketToken(long sessionId)
    {
        using var c = OpenRead();
        return c.Exists("SELECT 1 FROM ParkingSessions WHERE ID=$1", sessionId) ? Token(c, "ticket", sessionId) : throw new ApiException("Không tìm thấy lượt gửi xe.", 404);
    }

    public object Ticket(string token)
    {
        using var c = OpenRead();
        long id = Verify(c, "ticket", token);
        var row = c.First("""
            SELECT p.*, v.LicensePlate, v.VehicleType, s.SlotNumber, b.Status AS Paid, CAST(b.Amount AS NUMERIC) AS Amount, k.CreatedAt AS PickupAt
            FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID JOIN ParkingSlots s ON s.ID=p.ParkingSlotID
            LEFT JOIN Payments b ON b.ParkingSessionID=p.ID LEFT JOIN LinkedPickups k ON k.SessionID=p.ID WHERE p.ID=$1
            """, id) ?? throw new ApiException("Không tìm thấy lượt gửi xe.", 404);
        string plate = row.Text("LicensePlate")!, now = Clock.Stamp();
        var type = (VehicleType)row.Long("VehicleType");
        bool parked = row["ExitTime"] == null;
        var charge = Charge(c, Rules(c), plate, type, row.Text("EntryTime")!, parked ? now : row.Text("ExitTime")!);
        return new
        {
            license_plate = plate, vehicle_type = type.ToString(), slot = row.Text("SlotNumber"), entry_time = row.Text("EntryTime"), exit_time = row.Text("ExitTime"), now,
            fee = parked ? charge.Fee : row["Amount"], has_pass = charge.PassId != null, pickup_at = row.Text("PickupAt"),
            status = parked ? "parked" : row.LongOrNull("Paid") switch { 1 => "paid", 2 => "cancelled", _ => "unpaid" },
            slots = c.Rows($"SELECT SlotNumber AS slot, VehicleType AS type FROM ParkingSlots WHERE SlotNumber IN {OperationalSlots} ORDER BY SlotNumber")
        };
    }

    /// <summary>Tài xế báo sắp ra lấy xe; bấm nhiều lần chỉ tính lần đầu. Trả về lời nhắn cho nhân viên, null nếu đã báo rồi.</summary>
    public string? RequestPickup(string token) => Sql.Write(FilePath, c =>
    {
        long id = Verify(c, "ticket", token);
        var row = c.First("SELECT v.LicensePlate, s.SlotNumber FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID JOIN ParkingSlots s ON s.ID=p.ParkingSlotID WHERE p.ID=$1 AND p.ExitTime IS NULL", id)
            ?? throw new ApiException("Xe đã ra khỏi bãi.", 409);
        if (c.Run("INSERT OR IGNORE INTO LinkedPickups VALUES($1,$2)", id, Clock.Stamp()) == 0) return null;
        AddEvent(c, "pickup", new { session = id, plate = row.Text("LicensePlate"), slot = row.Text("SlotNumber") });
        return $"Chủ xe {row.Text("LicensePlate")} sắp ra lấy xe ở ô {row.Text("SlotNumber")}.";
    });
}
