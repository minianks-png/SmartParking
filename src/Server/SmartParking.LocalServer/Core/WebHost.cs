using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace SmartParking.LocalServer.Core;

/// <summary>Phần HTTP dùng chung: tệp tĩnh, xác thực, đọc JSON và đổi lỗi thành {"error": ...}.</summary>
public static class WebHost
{
    public static WebApplication Create(IPAddress address, int port, string publicFolder, AccessConfig access, Dictionary<string, string> files)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = publicFolder });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 16384;
            k.Listen(address, port);
        });
        var app = builder.Build();
        app.Use((context, next) => Guard(context, next, access));
        foreach (var (route, file) in files)
        {
            var path = Path.Combine(publicFolder, file);
            var type = Path.GetExtension(file) switch
            {
                ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
                ".svg" => "image/svg+xml", ".woff2" => "font/woff2", _ => "text/plain; charset=utf-8"
            };
            app.MapGet(route, () => Results.Bytes(File.ReadAllBytes(path), type));
        }
        app.MapFallback("{*path}", IResult () => throw new ApiException("API không tồn tại", 404));
        return app;
    }

    /// <summary>Liệt kê sẵn các tệp của trang web, nên đường dẫn lạ không thể đọc tệp ngoài thư mục public.</summary>
    public static Dictionary<string, string> Site(string publicFolder)
    {
        var files = Directory.EnumerateFiles(publicFolder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(publicFolder, f))
            .ToDictionary(f => "/" + f.Replace('\\', '/'));
        files["/"] = "index.html";
        return files;
    }

    private static async Task Guard(HttpContext context, RequestDelegate next, AccessConfig access)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        try
        {
            var path = context.Request.Path;
            // /api/public là phần của tài xế, tự bảo vệ bằng đường dẫn có chữ ký.
            if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/public") && path != "/api/health" && !Authorized(context, access))
                throw new ApiException("Cần mã kết nối / API token hợp lệ", 401);
            await next(context);
        }
        catch (ApiException ex) { await Fail(context, ex.Status, ex.Message, ex.Code); }
        catch (BadHttpRequestException ex) { await Fail(context, ex.StatusCode, "Yêu cầu không hợp lệ"); }
        catch (Exception ex) when (ex is FileNotFoundException or SqliteException { SqliteErrorCode: 14 })
        {
            await Fail(context, 503, "Database chưa sẵn sàng. Hãy mở DesktopApp local và thử lại.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Error($"{context.Request.Method} {context.Request.Path}", ex);
            await Fail(context, 500, "Lỗi server");
        }
    }

    private static async Task Fail(HttpContext context, int status, string message, string? code = null)
    {
        if (!context.Response.HasStarted) await Reply(code == null ? new { error = message } : new { error = message, code }, status).ExecuteAsync(context);
    }

    private static bool Authorized(HttpContext context, AccessConfig access)
    {
        if (access.ApiToken == "") return true;
        // Chỉ tin máy server khi trình duyệt cũng gọi bằng tên máy local (tránh DNS rebinding).
        if (access.TrustLoopback && context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
            && context.Request.Host.Host is "127.0.0.1" or "localhost") return true;
        return AccessConfig.SameSecret(context.Request.Headers.Authorization, "Bearer " + access.ApiToken);
    }

    public static IResult Reply(object? data, int status = 200) => Results.Text(Json.Text(data), "application/json; charset=utf-8", statusCode: status);

    public static async Task<JsonObject> Body(HttpRequest request)
    {
        if (!request.HasJsonContentType()) throw new ApiException("Content-Type phải là application/json");
        using var reader = new StreamReader(request.Body);
        return Json.TryObject(await reader.ReadToEndAsync()) ?? throw new ApiException("Body phải là JSON object");
    }

    public static int Limit(HttpRequest request, string name = "limit", int fallback = 100)
    {
        if (!request.Query.TryGetValue(name, out var text)) return fallback;
        return int.TryParse(text, out int limit) ? Math.Clamp(limit, 1, 500) : throw new ApiException(name + " không hợp lệ");
    }

    public static int Port(this WebApplication app) => new Uri(app.Urls.First()).Port;
}
