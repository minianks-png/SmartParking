using System.Globalization;
using System.Text.Json;

namespace SmartParking.GateClient;

/// <summary>Kết quả server trả cho cổng, đã đổi sang dạng hiển thị được.</summary>
public sealed record GateResult(string? RequestId, bool Success, string? LicensePlate, string? VehicleType, string? Slot, string? EntryTime, string? ExitTime,
    decimal? Fee, string? PaymentStatus, string? Message)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Trả null nếu bản tin không phải JSON đúng dạng.</summary>
    public static GateResult? Parse(string payload)
    {
        try { return JsonSerializer.Deserialize<GateResult>(payload, Options); }
        catch (JsonException) { return null; }
    }

    public string VehicleText => VehicleType switch { "Car" => "Ô tô", "Motorcycle" => "Xe máy", _ => Dash(VehicleType) };
    public string PaymentText => PaymentStatus switch { "Pending" => "Chờ thanh toán", "Paid" => "Không cần thu", "Cancelled" => "Đã hủy", _ => Dash(PaymentStatus) };
    public string FeeText => Fee is { } fee ? fee.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫" : "-";
    public string EntryText => Time(EntryTime);
    public string ExitText => Time(ExitTime);

    public static string Dash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;
    private static string Time(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.ToString("dd/MM/yyyy HH:mm:ss") : Dash(value);
}
