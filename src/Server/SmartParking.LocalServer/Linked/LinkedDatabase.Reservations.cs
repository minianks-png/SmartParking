using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>
/// Đặt chỗ trước. Vòng đời: đang giữ -> đã vào bãi | hết giờ | đã hủy; không có đường quay lại.
/// Chỉ mục duy nhất trong database bảo đảm mỗi xe và mỗi ô chỉ có một lượt giữ.
/// </summary>
public sealed partial class LinkedDatabase
{
    private const int MaxPerDevice = 2, RetryAfterMinutes = 30;

    private static object View(SqliteConnection c, Row r, bool withToken)
    {
        double left = (DateTime.Parse(r.Text("ExpiresAt")!) - DateTime.Parse(Clock.Stamp())).TotalSeconds;
        long status = r.Long("Status");
        if (status == 0 && left <= 0) status = 2; // Tác vụ nền chưa chạy tới nhưng chỗ đã hết hạn.
        return new
        {
            id = r.Long("ID"), license_plate = r.Text("LicensePlate"), vehicle_type = ((VehicleType)r.Long("VehicleType")).ToString(), slot = r.Text("SlotNumber"),
            status = status switch { 0 => "holding", 1 => "arrived", 2 => "expired", _ => "cancelled" },
            created_at = r.Text("CreatedAt"), expires_at = r.Text("ExpiresAt"), seconds_left = status == 0 ? (int)Math.Ceiling(left) : 0,
            total_seconds = (int)(DateTime.Parse(r.Text("ExpiresAt")!) - DateTime.Parse(r.Text("CreatedAt")!)).TotalSeconds,
            by_driver = r.Text("CreatedBy")!.StartsWith("driver:"),
            token = withToken ? Token(c, "reserve", r.Long("ID")) : null,
            ticket = withToken && r.LongOrNull("SessionID") is { } session ? Token(c, "ticket", session) : null
        };
    }

    private const string ReservationSql = "SELECT r.*, s.SlotNumber FROM LinkedReservations r JOIN ParkingSlots s ON s.ID=r.SlotID ";

    public object Reservations()
    {
        using var c = OpenRead();
        return c.Rows(ReservationSql + "ORDER BY r.Status<>0, r.ID DESC LIMIT 50").Select(r => View(c, r, withToken: false)).ToList();
    }

    public object Reservation(string token)
    {
        using var c = OpenRead();
        return View(c, c.First(ReservationSql + "WHERE r.ID=$1", Verify(c, "reserve", token)) ?? throw new ApiException("Không tìm thấy lượt đặt chỗ.", 404), withToken: true);
    }

    /// <param name="driver">Địa chỉ thiết bị của tài xế, hoặc null nếu nhân viên đặt hộ.</param>
    public object Reserve(JsonObject data, string? driver, string? user)
    {
        string plate = PlateOf(data);
        var type = KindOf(data);
        return Sql.Write(FilePath, c =>
        {
            Expire(c);
            string now = Clock.Stamp(), by = driver == null ? user! : "driver:" + driver;
            // Không nói rõ lý do cho người lạ, vì ai cũng gõ được biển số của xe khác.
            string Hide(string reason) => driver == null ? reason : "Biển số này chưa đặt trước được. Hãy liên hệ nhân viên bãi xe.";
            if (c.Exists("SELECT 1 FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID WHERE v.LicensePlate=$1 AND p.ExitTime IS NULL", plate)) throw new ApiException(Hide("Xe đang ở trong bãi."), 409);
            if (EntryRefusal(c, plate) is { } refusal) throw new ApiException(Hide(refusal), 409);
            if (c.Exists("SELECT 1 FROM Vehicles WHERE LicensePlate=$1 AND VehicleType<>$2", plate, (int)type)) throw new ApiException(Hide("Loại xe không trùng hồ sơ đã đăng ký."), 409);
            if (c.Exists("SELECT 1 FROM LinkedReservations WHERE LicensePlate=$1 AND Status=0", plate)) throw new ApiException("Biển số này đang có một chỗ được giữ.", 409);
            if (driver != null)
            {
                if ((long)c.Scalar("SELECT COUNT(*) FROM LinkedReservations WHERE CreatedBy=$1 AND Status=0", by)! >= MaxPerDevice)
                    throw new ApiException($"Mỗi điện thoại giữ được tối đa {MaxPerDevice} chỗ cùng lúc.", 409);
                if (c.Exists("SELECT 1 FROM LinkedReservations WHERE LicensePlate=$1 AND Status=2 AND ClosedAt>$2", plate, Clock.Stamp(-RetryAfterMinutes * 60)))
                    throw new ApiException($"Xe vừa để quá giờ một chỗ đã giữ. Đặt lại sau {RetryAfterMinutes} phút hoặc đến thẳng bãi.", 409);
            }
            // Tối đa một nửa số ô được giữ trước, để xe đến trực tiếp luôn còn cơ hội.
            long all = (long)c.Scalar($"SELECT COUNT(*) FROM ParkingSlots WHERE VehicleType=$1 AND SlotNumber IN {OperationalSlots}", (int)type)!;
            if ((long)c.Scalar("SELECT COUNT(*) FROM LinkedReservations WHERE VehicleType=$1 AND Status=0", (int)type)! >= all / 2)
                throw new ApiException("Đã hết suất đặt trước cho loại xe này. Bạn vẫn có thể đến thẳng bãi.", 409);
            var slot = c.First($"""
                SELECT s.ID FROM ParkingSlots s JOIN ParkingAreas a ON a.ID=s.ParkingAreaID
                WHERE s.VehicleType=$1 AND a.IsActive=1 AND s.SlotNumber IN {OperationalSlots}
                  AND NOT EXISTS(SELECT 1 FROM ParkingSessions p WHERE p.ParkingSlotID=s.ID AND p.ExitTime IS NULL)
                  AND NOT EXISTS(SELECT 1 FROM LinkedSensors q WHERE q.SlotNumber=s.SlotNumber AND q.Occupied=1)
                  AND NOT EXISTS(SELECT 1 FROM LinkedReservations r WHERE r.SlotID=s.ID AND r.Status=0)
                ORDER BY s.SlotNumber DESC LIMIT 1
                """, (int)type) ?? throw new ApiException("Bãi không còn ô trống cho loại xe này.", 409);
            long id = c.Insert("INSERT INTO LinkedReservations(LicensePlate,VehicleType,SlotID,CreatedBy,CreatedAt,ExpiresAt) VALUES($1,$2,$3,$4,$5,$6)",
                plate, (int)type, slot.Long("ID"), by, now, Clock.Stamp(Setting(c, "reserve_minutes") * 60));
            var row = c.First(ReservationSql + "WHERE r.ID=$1", id)!;
            AddEvent(c, "reservation", new { id, plate, slot = row.Text("SlotNumber"), status = "holding", by });
            return View(c, row, withToken: true);
        });
    }

    public object CancelReservation(string token) => Sql.Write(FilePath, c => Cancel(c, Verify(c, "reserve", token), "driver"));
    public object CancelReservation(long id, string user) => Sql.Write(FilePath, c => Cancel(c, id, user));

    private static object Cancel(SqliteConnection c, long id, string by)
    {
        Expire(c);
        if (c.Run("UPDATE LinkedReservations SET Status=3,ClosedAt=$1 WHERE ID=$2 AND Status=0", Clock.Stamp(), id) == 0)
            throw new ApiException("Chỗ này không còn được giữ.", 409);
        AddEvent(c, "reservation", new { id, status = "cancelled", by });
        return new { id, status = "cancelled" };
    }

    private static int Expire(SqliteConnection c)
    {
        var due = c.Rows(ReservationSql + "WHERE r.Status=0 AND r.ExpiresAt<=$1", Clock.Stamp());
        foreach (var r in due)
        {
            c.Run("UPDATE LinkedReservations SET Status=2,ClosedAt=$1 WHERE ID=$2 AND Status=0", Clock.Stamp(), r.Long("ID"));
            AddEvent(c, "reservation", new { id = r.Long("ID"), plate = r.Text("LicensePlate"), slot = r.Text("SlotNumber"), status = "expired" });
        }
        return due.Count;
    }

    /// <summary>Tác vụ nền gọi định kỳ; chỉ mở giao dịch ghi khi có chỗ quá giờ.</summary>
    public int ExpireReservations() =>
        Query("SELECT 1 FROM LinkedReservations WHERE Status=0 AND ExpiresAt<=$1 LIMIT 1", Clock.Stamp()).Count == 0 ? 0 : Sql.Write(FilePath, Expire);
}
