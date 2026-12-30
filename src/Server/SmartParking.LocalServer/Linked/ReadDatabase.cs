using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Phần chỉ đọc của database SQLite có cấu trúc trùng với EF Core trong DesktopApp.</summary>
public class ReadDatabase(string path)
{
    public string FilePath { get; } = Path.GetFullPath(path);

    protected const string VehicleKind = "WHEN 0 THEN 'Motorcycle' WHEN 1 THEN 'Car' ELSE 'Unknown' END";

    protected SqliteConnection OpenRead()
    {
        if (!File.Exists(FilePath)) throw new FileNotFoundException("Database chưa được tạo.", FilePath);
        return Sql.Open(FilePath, readOnly: true);
    }

    protected List<Row> Query(string sql, params object?[] args)
    {
        using var c = OpenRead();
        return c.Rows(sql, args);
    }

    public virtual Dictionary<string, object?> Dashboard()
    {
        using var c = OpenRead();
        using var snapshot = c.BeginTransaction(deferred: true);
        var slots = c.Rows($"""
            SELECT s.ID AS id, s.SlotNumber AS slot, CASE s.VehicleType {VehicleKind} AS vehicle_type, a.AreaName AS area,
                CASE WHEN s.Status=1 OR EXISTS(SELECT 1 FROM ParkingSessions p WHERE p.ParkingSlotID=s.ID AND p.ExitTime IS NULL) THEN 'occupied'
                     WHEN s.Status=0 THEN 'free' ELSE 'unknown' END AS state
            FROM ParkingSlots s LEFT JOIN ParkingAreas a ON a.ID=s.ParkingAreaID ORDER BY s.SlotNumber
            """);
        var stats = new Dictionary<string, object?>();
        foreach (var state in new[] { "free", "occupied", "unknown" }) stats[state] = slots.Count(s => s.Text("state") == state);
        stats["total"] = slots.Count;
        stats["active_visits"] = c.Scalar("SELECT COUNT(*) FROM ParkingSessions WHERE ExitTime IS NULL");
        stats["pending_payments"] = c.Scalar("SELECT COUNT(*) FROM Payments WHERE Status=0");
        stats["revenue"] = c.Scalar("SELECT COALESCE(SUM(CAST(Amount AS NUMERIC)),0) FROM Payments WHERE Status=1");
        return new() { ["mode"] = "wpf", ["stats"] = stats, ["slots"] = slots };
    }

    public List<Row> Sessions(int limit) => Query($"""
        SELECT p.ID AS id, v.LicensePlate AS license_plate, CASE v.VehicleType {VehicleKind} AS vehicle_type, s.SlotNumber AS slot_id,
            p.EntryTime AS entry_time, p.ExitTime AS exit_time, CAST(p.Fee AS NUMERIC) AS fee,
            CASE p.Status WHEN 0 THEN 'Active' WHEN 1 THEN 'Completed' ELSE 'Unknown' END AS status
        FROM ParkingSessions p JOIN Vehicles v ON v.ID=p.VehicleID JOIN ParkingSlots s ON s.ID=p.ParkingSlotID
        ORDER BY p.ID DESC LIMIT $1
        """, limit);

    public virtual List<Row> Payments(int limit) => Query("""
        SELECT p.ID AS id, p.ParkingSessionID AS session_id, v.LicensePlate AS license_plate, s.SlotNumber AS slot_id,
            CAST(p.Amount AS NUMERIC) AS amount, p.PaymentTime AS payment_time,
            CASE p.Status WHEN 0 THEN 'Pending' WHEN 1 THEN 'Paid' WHEN 2 THEN 'Cancelled' ELSE 'Unknown' END AS status
        FROM Payments p JOIN ParkingSessions ps ON ps.ID=p.ParkingSessionID
        JOIN Vehicles v ON v.ID=ps.VehicleID JOIN ParkingSlots s ON s.ID=ps.ParkingSlotID ORDER BY p.ID DESC LIMIT $1
        """, limit);

    public List<Row> Vehicles(int limit) => Query(
        $"SELECT ID AS id, LicensePlate AS license_plate, CASE VehicleType {VehicleKind} AS vehicle_type FROM Vehicles ORDER BY ID DESC LIMIT $1", limit);

    public List<Row> Areas() => Query("SELECT ID AS id, AreaName AS name, Description AS description, IsActive AS active FROM ParkingAreas ORDER BY ID");

    public bool Ready()
    {
        try { return File.Exists(FilePath) && Query("SELECT 1 FROM sqlite_master WHERE type='table' AND name='ParkingSessions'").Count > 0; }
        catch (SqliteException) { return false; }
    }
}
