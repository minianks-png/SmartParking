using System.Globalization;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Dựng lại một ngày đã qua. Xe vào/ra lấy từ bảng phiên gửi; lượt bị từ chối và cảm biến lấy từ nhật ký sự kiện.</summary>
public sealed partial class LinkedDatabase
{
    public object Replay(string? date)
    {
        using var c = OpenRead();
        using var snapshot = c.BeginTransaction(deferred: true);
        var days = c.Rows("""
            SELECT day, SUM(n) AS passes FROM (
                SELECT substr(EntryTime,1,10) AS day, COUNT(*) AS n FROM ParkingSessions GROUP BY 1
                UNION ALL SELECT substr(ExitTime,1,10), COUNT(*) FROM ParkingSessions WHERE ExitTime IS NOT NULL GROUP BY 1
            ) GROUP BY day ORDER BY day DESC LIMIT 60
            """);
        string day = date ?? (days.Count > 0 ? days[0].Text("day")! : Clock.Stamp()[..10]);
        if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            throw new ApiException("Ngày phải có dạng yyyy-MM-dd");
        string from = day, to = start.AddDays(1).ToString("yyyy-MM-dd");

        // Trạng thái lúc 0 giờ: những xe vào trước ngày này và chưa ra.
        var slots = c.Rows($"""
            SELECT s.SlotNumber AS slot, CASE WHEN s.VehicleType=0 THEN 'Motorcycle' ELSE 'Car' END AS vehicle_type,
                MAX(v.LicensePlate) AS license_plate, CASE WHEN MAX(p.ID) IS NULL THEN 'free' ELSE 'occupied' END AS state
            FROM ParkingSlots s LEFT JOIN ParkingSessions p ON p.ParkingSlotID=s.ID AND p.EntryTime<$1 AND (p.ExitTime IS NULL OR p.ExitTime>=$1)
            LEFT JOIN Vehicles v ON v.ID=p.VehicleID WHERE s.SlotNumber IN {OperationalSlots} GROUP BY s.ID ORDER BY s.SlotNumber
            """, from);

        const string pass = """
            v.LicensePlate AS license_plate, CASE WHEN s.VehicleType=0 THEN 'Motorcycle' ELSE 'Car' END AS vehicle_type, s.SlotNumber AS slot
            FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID JOIN ParkingSlots s ON s.ID=p.ParkingSlotID
            """;
        var events = c.Rows($"SELECT p.EntryTime AS time, 'entry' AS direction, 1 AS ok, NULL AS fee, '' AS message, {pass} WHERE p.EntryTime>=$1 AND p.EntryTime<$2", from, to);
        events.AddRange(c.Rows($"SELECT p.ExitTime AS time, 'exit' AS direction, 1 AS ok, CAST(p.Fee AS NUMERIC) AS fee, '' AS message, {pass} WHERE p.ExitTime>=$1 AND p.ExitTime<$2", from, to));
        foreach (var row in c.Rows("SELECT * FROM LinkedEvents WHERE Kind IN ('entry','exit','sensor') AND CreatedAt>=$1 AND CreatedAt<$2", from, to))
        {
            var d = Json.TryObject(row.Text("Detail")!) ?? [];
            bool sensor = row.Text("Kind") == "sensor";
            if (!sensor && d.Bool("success") != false) continue; // Lượt thành công đã có ở trên.
            events.Add(new Row
            {
                ["time"] = row.Text("CreatedAt"), ["direction"] = sensor ? d.Bool("occupied") == true ? "blocked" : "cleared" : row.Text("Kind"), ["ok"] = sensor ? 1L : 0L,
                ["fee"] = null, ["message"] = d.Str("message") ?? "", ["license_plate"] = d.Str("licensePlate"), ["vehicle_type"] = d.Str("vehicleType"), ["slot"] = d.Str("slot")
            });
        }
        foreach (var e in events) { e["success"] = e.Long("ok") == 1; e.Remove("ok"); }
        return new { date = day, days, slots, events = events.OrderBy(e => e.Text("time"), StringComparer.Ordinal).ToList() };
    }

    /// <summary>Các lượt gửi kèm hóa đơn, dùng cho file Excel.</summary>
    public List<Row> ExportRows() => Query("""
        SELECT v.LicensePlate AS plate, v.VehicleType AS type, s.SlotNumber AS slot, p.EntryTime AS entry, p.ExitTime AS exit,
            CASE WHEN p.ExitTime IS NULL THEN NULL ELSE CAST(p.Fee AS NUMERIC) END AS fee, b.Status AS paid, b.PaymentTime AS paid_at
        FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID JOIN ParkingSlots s ON s.ID=p.ParkingSlotID
        LEFT JOIN Payments b ON b.ParkingSessionID=p.ID ORDER BY p.ID
        """);
}
