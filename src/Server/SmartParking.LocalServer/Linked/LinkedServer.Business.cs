using System.Net;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>API của các nghiệp vụ: đặt chỗ, ca làm việc, hóa đơn, khách hàng và vé điện tử.</summary>
public sealed partial class LinkedServer
{
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Tác vụ nền: cứ 2 giây nhả các chỗ đặt trước đã quá giờ rồi báo cho mọi giao diện.</summary>
    private async Task ReleaseReservations()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                try { if (Service.Db.ExpireReservations() > 0) Service.Changed("reservation"); }
                catch (Microsoft.Data.Sqlite.SqliteException ex) { Log.Warn("Chưa nhả được chỗ quá giờ, sẽ thử lại: " + ex.Message); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void MapBusiness(ServerOptions o)
    {
        var db = Service.Db;
        LoginUser Login(HttpRequest r) => Service.RequireLogin(r.Headers[SessionHeader]);
        LoginUser Admin(HttpRequest r) => Service.RequireAdmin(r.Headers[SessionHeader]);
        IResult Done(string kind, object? result, int status = 200) { Service.Changed(kind); return WebHost.Reply(result, status); }

        // Quy định của bãi
        _web.MapGet("/api/settings", () => WebHost.Reply(db.Settings()));
        _web.MapPost("/api/settings", async (HttpRequest r) => { var u = Admin(r); return Done("settings", db.SetSettings(await WebHost.Body(r), u.Username)); });

        // Đặt chỗ do nhân viên thao tác
        _web.MapGet("/api/reservations", (HttpRequest r) => { Login(r); return WebHost.Reply(db.Reservations()); });
        _web.MapPost("/api/reservations", async (HttpRequest r) => { var u = Login(r); return Done("reservation", db.Reserve(await WebHost.Body(r), null, u.Username), 201); });
        _web.MapPost("/api/reservations/{id:long}/cancel", (long id, HttpRequest r) => Done("reservation", db.CancelReservation(id, Login(r).Username)));

        // Ca làm việc
        _web.MapGet("/api/shifts", (HttpRequest r) => WebHost.Reply(db.Shifts(Login(r))));
        _web.MapPost("/api/shifts/open", async (HttpRequest r) => { var u = Login(r); return Done("shift", db.OpenShift(await WebHost.Body(r), u), 201); });
        _web.MapPost("/api/shifts/close", async (HttpRequest r) => { var u = Login(r); return Done("shift", db.CloseShift(await WebHost.Body(r), u)); });
        _web.MapPost("/api/shifts/{id:long}/review", async (long id, HttpRequest r) => { var u = Admin(r); return Done("shift", db.ReviewShift(id, await WebHost.Body(r), u)); });

        // Hóa đơn: nhân viên áp voucher, chỉ quản trị viên miễn giảm và hủy
        _web.MapPost("/api/payments/{id:long}/voucher", async (long id, HttpRequest r) => { var u = Login(r); return Done("payment", db.ApplyVoucher(id, await WebHost.Body(r), u)); });
        _web.MapPost("/api/payments/{id:long}/discount", async (long id, HttpRequest r) => { var u = Admin(r); return Done("payment", db.Discount(id, await WebHost.Body(r), u)); });
        _web.MapPost("/api/payments/{id:long}/cancel", async (long id, HttpRequest r) => { var u = Admin(r); return Done("payment", db.CancelPayment(id, await WebHost.Body(r), u)); });
        _web.MapGet("/api/vouchers", (HttpRequest r) => { Login(r); return WebHost.Reply(db.Vouchers()); });
        _web.MapPost("/api/vouchers", async (HttpRequest r) => { var u = Admin(r); return Done("voucher", db.CreateVoucher(await WebHost.Body(r), u), 201); });
        _web.MapPost("/api/vouchers/{code}/active", async (string code, HttpRequest r) => { var u = Admin(r); return Done("voucher", db.SetVoucherActive(code, await WebHost.Body(r), u)); });

        // Khách hàng
        _web.MapGet("/api/customers", (HttpRequest r) => { Login(r); return WebHost.Reply(db.Customers()); });
        _web.MapPost("/api/passes", async (HttpRequest r) => { var u = Login(r); return Done("pass", db.SellPass(await WebHost.Body(r), u), 201); });
        _web.MapPost("/api/blocks", async (HttpRequest r) => { var u = Admin(r); return Done("block", db.Block(await WebHost.Body(r), u), 201); });
        _web.MapPost("/api/blocks/remove", async (HttpRequest r) => { var u = Admin(r); return Done("block", db.Unblock(await WebHost.Body(r), u)); });

        // Mã QR cho tài xế
        object Link(HttpRequest r, string page)
        {
            // Điện thoại không mở được 127.0.0.1, nên ưu tiên địa chỉ trong mạng LAN.
            bool lan = !IPAddress.IsLoopback(o.HttpAddress), local = r.Host.Host is "127.0.0.1" or "localhost";
            string host = local ? lan && AccessConfig.LanAddresses().FirstOrDefault() is { } ip ? ip : "127.0.0.1" : r.Host.Host;
            string url = $"http://{host}{(HttpPort == 80 ? "" : ":" + HttpPort)}/{page}";
            return new { url, reachable = host != "127.0.0.1", qr = QrCode.Encode(url) };
        }
        _web.MapGet("/api/sessions/{id:long}/ticket", (long id, HttpRequest r) => WebHost.Reply(Link(r, "ve.html#" + db.TicketToken(id))));
        _web.MapGet("/api/reserve-link", (HttpRequest r) => WebHost.Reply(Link(r, "dat-cho.html")));

        // Phần của tài xế: không cần mã kết nối, chỉ xem được đúng lượt của mình
        static string Phone(HttpRequest r) => r.HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "";
        _web.MapPost("/api/public/reservations", async (HttpRequest r) => Done("reservation", db.Reserve(await WebHost.Body(r), Phone(r), null), 201));
        _web.MapGet("/api/public/reservations/{token}", (string token) => WebHost.Reply(db.Reservation(token)));
        _web.MapPost("/api/public/reservations/{token}/cancel", (string token) => Done("reservation", db.CancelReservation(token)));
        _web.MapGet("/api/public/tickets/{token}", (string token) => WebHost.Reply(db.Ticket(token)));
        _web.MapPost("/api/public/tickets/{token}/pickup", (string token) =>
        {
            if (db.RequestPickup(token) is { } message) { Service.Alert(message); Service.Changed("pickup"); }
            return WebHost.Reply(db.Ticket(token));
        });
    }
}
