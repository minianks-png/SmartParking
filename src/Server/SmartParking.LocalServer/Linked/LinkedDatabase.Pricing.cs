using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Bảng giá lưu trong database, quản trị viên đổi được khi đang chạy.</summary>
public sealed partial class LinkedDatabase
{
    private static Dictionary<VehicleType, PricingRule> Rules(SqliteConnection c) =>
        c.Rows("SELECT * FROM LinkedPricing").Select(r => new PricingRule
        {
            VehicleType = (VehicleType)r.Long("VehicleType"), DayFee = r.Long("DayFee"),
            OvernightFee = r.Long("OvernightFee"), MinOvernightHours = (int)r.Long("MinOvernightHours")
        }).ToDictionary(r => r.VehicleType);

    private static object View(PricingRule r) => new
    {
        vehicle_type = r.VehicleType.ToString(), day_fee = (long)r.DayFee, overnight_fee = (long)r.OvernightFee, min_overnight_hours = r.MinOvernightHours
    };

    public object Pricing()
    {
        using var c = OpenRead();
        return Rules(c).Values.OrderBy(r => r.VehicleType).Select(View).ToList();
    }

    public object SetPricing(JsonObject data, string user)
    {
        if (!Enum.TryParse<VehicleType>(data.Str("vehicle_type"), out var type) || !Enum.IsDefined(type)) throw new ApiException("Chọn Motorcycle hoặc Car");
        long Number(string name, long max) => data[name] is JsonValue v && v.TryGetValue(out long n) && n >= 0 && n <= max
            ? n : throw new ApiException($"{name} phải là số nguyên từ 0 đến {max}");
        long day = Number("day_fee", 10_000_000), night = Number("overnight_fee", 10_000_000), hours = Number("min_overnight_hours", 24);
        return Sql.Write(FilePath, c =>
        {
            var old = View(Rules(c)[type]);
            c.Run("UPDATE LinkedPricing SET DayFee=$1,OvernightFee=$2,MinOvernightHours=$3 WHERE VehicleType=$4", day, night, hours, (int)type);
            var updated = View(Rules(c)[type]);
            AddEvent(c, "pricing", new { user, old, updated });
            return updated;
        });
    }
}
