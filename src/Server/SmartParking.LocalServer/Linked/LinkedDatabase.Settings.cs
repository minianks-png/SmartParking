using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Quy định của bãi, chữ ký cho đường dẫn của tài xế và vài hàm kiểm tra đầu vào dùng chung.</summary>
public sealed partial class LinkedDatabase
{
    private static readonly (string Key, long Default, long Min, long Max)[] Rulebook =
    [
        ("reserve_minutes", 15, 1, 120), ("block_debt", 1, 0, 1),
        ("pass_price_motorcycle", 100_000, 0, 100_000_000), ("pass_price_car", 1_200_000, 0, 100_000_000)
    ];

    private static void SeedSettings(SqliteConnection c)
    {
        foreach (var rule in Rulebook) c.Run("INSERT OR IGNORE INTO LinkedSettings VALUES($1,$2)", rule.Key, rule.Default.ToString());
        c.Run("INSERT OR IGNORE INTO LinkedSettings VALUES('link_secret',$1)", RandomNumberGenerator.GetHexString(64, lowercase: true));
    }

    private static long Setting(SqliteConnection c, string key) => long.Parse((string)c.Scalar("SELECT Value FROM LinkedSettings WHERE Key=$1", key)!);

    /// <summary>Khóa ký đường dẫn không bao giờ nằm trong kết quả này.</summary>
    public Dictionary<string, long> Settings()
    {
        using var c = OpenRead();
        return Rulebook.ToDictionary(r => r.Key, r => Setting(c, r.Key));
    }

    public Dictionary<string, long> SetSettings(JsonObject data, string user)
    {
        Sql.Write(FilePath, c =>
        {
            foreach (var rule in Rulebook)
                if (data.ContainsKey(rule.Key)) c.Run("UPDATE LinkedSettings SET Value=$1 WHERE Key=$2", Whole(data, rule.Key, rule.Min, rule.Max).ToString(), rule.Key);
            AddEvent(c, "settings", new { user });
            return 0;
        });
        return Settings();
    }

    // ---------------------------------------------------------------- Đường dẫn có chữ ký cho tài xế

    private static string Signature(SqliteConnection c, string kind, long id)
    {
        var secret = Encoding.UTF8.GetBytes((string)c.Scalar("SELECT Value FROM LinkedSettings WHERE Key='link_secret'")!);
        var mac = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"{kind}:{id}"));
        return Convert.ToBase64String(mac, 0, 16).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string Token(SqliteConnection c, string kind, long id) => $"{id}.{Signature(c, kind, id)}";

    private static long Verify(SqliteConnection c, string kind, string token)
    {
        var parts = token.Split('.');
        if (parts.Length == 2 && long.TryParse(parts[0], out long id) && id > 0 && parts[0] == id.ToString() && AccessConfig.SameSecret(parts[1], Signature(c, kind, id))) return id;
        throw new ApiException("Đường dẫn không hợp lệ. Hãy quét lại mã QR.", 404);
    }

    // ---------------------------------------------------------------- Đầu vào

    private static string PlateOf(JsonObject data)
    {
        string plate = Regex.Replace(data.Str("licensePlate") ?? "", @"\s+", "").ToUpperInvariant();
        return PlatePattern().IsMatch(plate) ? plate : throw new ApiException("Biển số không hợp lệ");
    }

    private static VehicleType KindOf(JsonObject data) =>
        Enum.TryParse<VehicleType>(data.Str("vehicleType"), out var type) && Enum.IsDefined(type) ? type : throw new ApiException("Chọn xe máy hoặc ô tô");

    private static long Whole(JsonObject data, string name, long min, long max) =>
        data[name] is JsonValue v && v.TryGetValue(out long n) && n >= min && n <= max ? n : throw new ApiException($"{Label(name)} phải là số nguyên từ {min:N0} đến {max:N0}");

    private static string Label(string name) => name switch
    {
        "opening_cash" => "Tiền đầu ca", "counted_cash" => "Tiền đếm được", "months" => "Số tháng", "value" => "Mức giảm", "max_uses" => "Số lượt dùng",
        "amount" => "Số tiền giảm", "reserve_minutes" => "Thời gian giữ chỗ (phút)", "pass_price_motorcycle" or "pass_price_car" => "Giá vé tháng", _ => name
    };

    /// <summary>Lý do bắt buộc: đủ dài để người xem lại hiểu được.</summary>
    private static string ReasonOf(JsonObject data, string name = "reason")
    {
        string text = data.Str(name)?.Trim() ?? "";
        return text.Length is >= 5 and <= 200 ? text : throw new ApiException("Ghi lý do từ 5 đến 200 ký tự");
    }
}
