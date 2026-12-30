using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Mqtt;

namespace SmartParking.LocalServer.Linked;

/// <summary>Server mặc định: DesktopApp + IoT Simulator + Web dùng chung một broker, một REST API và một database.</summary>
public sealed partial class LinkedServer : IAsyncDisposable
{
    private const string SessionHeader = "X-SmartParking-Session";
    private readonly WebApplication _web;
    private readonly LoadLab _lab;
    public LinkedService Service { get; }
    public MqttBroker Broker { get; }
    public int HttpPort { get; private set; }
    public string DatabasePath => Service.Db.FilePath;

    public LinkedServer(ServerOptions o)
    {
        Service = new LinkedService(new LinkedDatabase(o.Database, Path.Combine(o.Folder, "Database", "schema_wpf.sql")));
        Service.Broker = Broker = new MqttBroker(o.MqttAddress, o.MqttPort, Service.OnMessage, Topics.ClientMayPublish, o.Access);
        Broker.ClientChanged += Service.OnClient;
        _lab = new LoadLab(Path.Combine(o.Folder, "Database", "schema_wpf.sql"));
        try
        {
            _web = WebHost.Create(o.HttpAddress, o.HttpPort, Path.Combine(o.Folder, "public"), o.Access, WebHost.Site(Path.Combine(o.Folder, "public")));
            MapRoutes(o);
        }
        catch { Broker.Dispose(); throw; }
    }

    private void MapRoutes(ServerOptions o)
    {
        var db = Service.Db;
        // Mã nhận dạng để DesktopApp trên cùng máy biết hai bên đang mở đúng một database.
        string databaseId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(db.FilePath.ToLowerInvariant())));

        _web.MapGet("/api/health", () => WebHost.Reply(new
        {
            status = "ok", mode = "linked", runtime = "C# / .NET", database = "sqlite", database_id = databaseId,
            mqtt_port = Broker.EndPoint.Port, mqtt_clients = Broker.ConnectedCount, mqtt_monitor = true, traffic_sim = true,
            lan = !IPAddress.IsLoopback(o.HttpAddress), auth_required = o.Access.ApiToken != "", version = ServerOptions.Version
        }));
        _web.MapGet("/api/dashboard", () =>
        {
            var data = db.Dashboard();
            data["lost_devices"] = Service.LostDevices();
            data["alerts"] = Service.Alerts();
            return WebHost.Reply(data);
        });
        _web.MapGet("/api/areas", () => WebHost.Reply(db.Areas()));
        _web.MapGet("/api/sync", (HttpRequest r) =>
        {
            long From(string name) => long.TryParse(r.Query[name], out long id) && id > 0 ? id : 0;
            return WebHost.Reply(db.SyncSnapshot(From("vehicles"), From("sessions"), From("payments"), withUsers: db.FindLogin(r.Headers[SessionHeader]) != null));
        });
        _web.MapGet("/api/pricing", () => WebHost.Reply(db.Pricing()));
        _web.MapGet("/api/replay", (HttpRequest r) => WebHost.Reply(db.Replay(r.Query["date"].FirstOrDefault())));
        _web.MapGet("/api/export/sessions.xlsx", () => Results.Bytes(ExcelExport.Sessions(db.ExportRows()),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
        _web.MapGet("/api/sessions", (HttpRequest r) => WebHost.Reply(db.Sessions(WebHost.Limit(r))));
        _web.MapGet("/api/payments", (HttpRequest r) => WebHost.Reply(db.Payments(WebHost.Limit(r))));
        _web.MapGet("/api/vehicles", (HttpRequest r) => WebHost.Reply(db.Vehicles(WebHost.Limit(r))));
        _web.MapGet("/api/events", (HttpRequest r) => WebHost.Reply(db.Events(WebHost.Limit(r))));
        _web.MapGet("/api/mqtt", (HttpRequest r) => WebHost.Reply(Broker.Snapshot(WebHost.Limit(r))));
        _web.MapGet("/api/report", (HttpRequest r) => WebHost.Reply(db.Report(Math.Min(31, WebHost.Limit(r, "days", 7)))));
        // Thông tin để máy khác kết nối; chỉ trả cho người đã có quyền truy cập.
        _web.MapGet("/api/lan", () => WebHost.Reply(new
        {
            enabled = !IPAddress.IsLoopback(o.HttpAddress), addresses = AccessConfig.LanAddresses(),
            http_port = HttpPort, mqtt_port = Broker.EndPoint.Port, pairing_key = o.Access.PairingKey
        }));
        _web.MapGet("/api/traffic", (HttpRequest r) =>
        {
            long? after = null;
            if (r.Query.TryGetValue("after", out var text))
                after = long.TryParse(text, out long value) && value >= 0 ? value : throw new ApiException("Cursor không hợp lệ");
            return WebHost.Reply(db.Traffic(after, Math.Min(100, WebHost.Limit(r))));
        });

        static IResult Gate(JsonObject result) => WebHost.Reply(result, result.Bool("success") == true ? 200 : 409);
        foreach (var direction in new[] { "entry", "exit" })
        {
            _web.MapPost("/api/parking/" + direction, async (HttpRequest r) => 
            {
                var user = Service.RequireLogin(r.Headers[SessionHeader]);
                return Gate(Service.Gate(direction, await WebHost.Body(r), fromMqtt: false, user.Username));
            });
            _web.MapPost("/api/simulator/" + direction, async (HttpRequest r) =>
            {
                var body = await WebHost.Body(r);
                return Gate(await Task.Run(() => Service.SimulateGate(direction, body)));
            });
        }
        _web.MapPost("/api/payments/{id:long}/confirm", (long id, HttpRequest r) =>
            WebHost.Reply(Service.ConfirmPayment(id, Service.RequireLogin(r.Headers[SessionHeader]))));
        _web.MapPost("/api/sensors/{slot}/clear", (string slot, HttpRequest r) =>
            WebHost.Reply(Service.ClearSensor(slot, Service.RequireLogin(r.Headers[SessionHeader]))));
        _web.MapPost("/api/pricing", async (HttpRequest r) =>
            WebHost.Reply(Service.SetPricing(await WebHost.Body(r), Service.RequireLogin(r.Headers[SessionHeader]))));

        MapBusiness(o);

        // Kiểm thử tải chạy trên server và database tạm, không đụng tới dữ liệu thật.
        _web.MapPost("/api/lab/run", async (HttpRequest r) =>
        {
            var body = await WebHost.Body(r);
            return WebHost.Reply(await Task.Run(() => _lab.Run(body)));
        });

        _web.MapPost("/api/auth/login", async (HttpRequest r) => WebHost.Reply(Service.Login(await WebHost.Body(r), r.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "")));
        _web.MapPost("/api/auth/logout", (HttpRequest r) => { db.EndLogin(r.Headers[SessionHeader]); return WebHost.Reply(new { ok = true }); });
        _web.MapPost("/api/users", async (HttpRequest r) => WebHost.Reply(Service.CreateUser(r.Headers[SessionHeader], await WebHost.Body(r)), 201));
        _web.MapPost("/api/users/{id:int}/active", async (int id, HttpRequest r) =>
            WebHost.Reply(Service.SetUserActive(r.Headers[SessionHeader], id, await WebHost.Body(r))));
    }

    public async Task StartAsync()
    {
        await _web.StartAsync();
        HttpPort = _web.Port();
        Service.AnnounceOnline();
        Broker.Start();
        _ = ReleaseReservations();
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        Broker.Dispose();
        await _web.DisposeAsync();
    }
}
