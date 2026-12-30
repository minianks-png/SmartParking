using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartParking.LocalServer.Core;

/// <summary>Lỗi có chủ đích, được trả về client dưới dạng {"error": ...} kèm mã HTTP.</summary>
public sealed class ApiException(string message, int status = 400, string? code = null) : Exception(message)
{
    public int Status { get; } = status;
    /// <summary>Mã để giao diện xử lý riêng, ví dụ "login" thì hiện hộp đăng nhập.</summary>
    public string? Code { get; } = code;
}

public static class Json
{
    /// <summary>JSON gọn, giữ nguyên dấu tiếng Việt.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Text(object? value) => value is JsonNode node
        ? node.ToJsonString(Options)
        : JsonSerializer.Serialize(value, Options);

    public static byte[] Bytes(object? value) => System.Text.Encoding.UTF8.GetBytes(Text(value));

    /// <summary>Đọc JSON object; trả null nếu payload không phải object hợp lệ.</summary>
    public static JsonObject? TryObject(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    public static string? Str(this JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    public static bool? Bool(this JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue(out bool flag) ? flag : null;
}

public static class Clock
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    /// <summary>Giờ Việt Nam, đúng định dạng TEXT mà EF Core SQLite đọc được.</summary>
    public static string Stamp(double offsetSeconds = 0) =>
        DateTimeOffset.UtcNow.ToOffset(Vietnam).AddSeconds(offsetSeconds).ToString("yyyy-MM-dd HH:mm:ss.fff");

    public static string UtcIso(double offsetSeconds = 0) =>
        DateTimeOffset.UtcNow.AddSeconds(offsetSeconds).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");

    public static string? Iso(string? stamp) => stamp?.Replace(' ', 'T');

    public static DateTime VietnamDate(string iso) => DateTimeOffset.Parse(iso).ToOffset(Vietnam).Date;
}

public static class Log
{
    public static bool Verbose { get; set; }
    public static bool Quiet { get; set; }
    public static void Debug(string text) { if (Verbose) Write("DEBUG", text); }
    public static void Warn(string text) => Write("WARN", text);
    public static void Error(string text, Exception ex) => Write("ERROR", text + Environment.NewLine + ex);
    private static void Write(string level, string text)
    {
        if (!Quiet) Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} {level} {text}");
    }
}
