using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Hóa đơn: thu tiền, voucher, miễn giảm và hủy có lý do. Chỉ hóa đơn đang chờ mới thay đổi được.</summary>
public sealed partial class LinkedDatabase
{
    private static readonly CultureInfo Vnd = CultureInfo.GetCultureInfo("vi-VN");

    [GeneratedRegex("^[A-Z0-9-]{3,20}$")] private static partial Regex VoucherPattern();

    public override List<Row> Payments(int limit) => Query("""
        SELECT p.ID AS id, p.ParkingSessionID AS session_id, v.LicensePlate AS license_plate, s.SlotNumber AS slot_id,
            CAST(p.Amount AS NUMERIC) AS amount, p.PaymentTime AS payment_time,
            CASE p.Status WHEN 0 THEN 'Pending' WHEN 1 THEN 'Paid' WHEN 2 THEN 'Cancelled' ELSE 'Unknown' END AS status,
            COALESCE(d.OriginalAmount,CAST(p.Amount AS NUMERIC)) AS original_amount, d.VoucherCode AS voucher, d.PassID AS pass_id,
            d.Reason AS reason, d.HandledBy AS handled_by, d.ShiftID AS shift_id
        FROM Payments p JOIN ParkingSessions ps ON ps.ID=p.ParkingSessionID JOIN Vehicles v ON v.ID=ps.VehicleID
        JOIN ParkingSlots s ON s.ID=ps.ParkingSlotID LEFT JOIN LinkedPaymentDetails d ON d.PaymentID=p.ID ORDER BY p.ID DESC LIMIT $1
        """, limit);

    private static (Row Bill, long Amount) Pending(SqliteConnection c, long id)
    {
        var bill = c.First("SELECT * FROM Payments WHERE ID=$1", id) ?? throw new ApiException("Không tìm thấy hóa đơn");
        if (bill.Long("Status") == 1) throw new ApiException("Hóa đơn đã thu tiền, không sửa được nữa.", 409);
        if (bill.Long("Status") == 2) throw new ApiException("Hóa đơn đã hủy.", 409);
        long amount = (long)decimal.Parse(bill.Text("Amount")!, CultureInfo.InvariantCulture);
        c.Run("INSERT OR IGNORE INTO LinkedPaymentDetails(PaymentID,OriginalAmount) VALUES($1,$2)", id, amount); // Hóa đơn của bản cũ chưa có dòng này.
        return (bill, amount);
    }

    public object Confirm(long paymentId, LoginUser user) => Sql.Write(FilePath, c =>
    {
        var payment = c.First("SELECT * FROM Payments WHERE ID=$1", paymentId) ?? throw new ApiException("Không tìm thấy hóa đơn");
        if (payment.Long("Status") == 2) throw new ApiException("Hóa đơn đã hủy");
        if (payment.Long("Status") == 0)
        {
            long shift = OpenShiftOf(c, user);
            Pending(c, paymentId);
            payment["PaymentTime"] = Clock.Stamp();
            c.Run("UPDATE Payments SET Status=1,PaymentTime=$1 WHERE ID=$2", payment["PaymentTime"], paymentId);
            c.Run("UPDATE LinkedPaymentDetails SET ShiftID=$1,HandledBy=$2 WHERE PaymentID=$3", shift, user.Username, paymentId);
            AddEvent(c, "payment", new { payment_id = paymentId, user = user.Username, shift });
        }
        return new
        {
            id = paymentId, session_id = payment.Long("ParkingSessionID"), status = "Paid", payment_time = Clock.Iso(payment.Text("PaymentTime")),
            amount = decimal.Parse(payment.Text("Amount")!, CultureInfo.InvariantCulture)
        };
    });

    public object ApplyVoucher(long paymentId, JsonObject data, LoginUser user)
    {
        string code = (data.Str("code") ?? "").Trim().ToUpperInvariant();
        return Sql.Write(FilePath, c =>
        {
            var (_, amount) = Pending(c, paymentId);
            if (c.Scalar("SELECT VoucherCode FROM LinkedPaymentDetails WHERE PaymentID=$1", paymentId) != null) throw new ApiException("Mỗi hóa đơn chỉ dùng một voucher.", 409);
            var voucher = c.First("SELECT * FROM LinkedVouchers WHERE Code=$1", code) ?? throw new ApiException("Mã voucher không tồn tại.", 404);
            if (voucher.Long("Active") == 0) throw new ApiException("Voucher đã ngừng áp dụng.", 409);
            if (string.CompareOrdinal(voucher.Text("ExpiresOn"), Clock.Stamp()[..10]) < 0) throw new ApiException("Voucher đã hết hạn.", 409);
            if (voucher.Long("Used") >= voucher.Long("MaxUses")) throw new ApiException("Voucher đã dùng hết lượt.", 409);
            if (amount == 0) throw new ApiException("Hóa đơn này không còn gì để giảm.", 409);
            long discount = Math.Min(amount, voucher.Text("Kind") == "percent" ? amount * voucher.Long("Value") / 100 : voucher.Long("Value"));
            c.Run("UPDATE LinkedVouchers SET Used=Used+1 WHERE Code=$1", code);
            c.Run("UPDATE Payments SET Amount=$1 WHERE ID=$2", (amount - discount).ToString(), paymentId);
            c.Run("UPDATE LinkedPaymentDetails SET VoucherCode=$1,HandledBy=$2 WHERE PaymentID=$3", code, user.Username, paymentId);
            AddEvent(c, "voucher", new { payment_id = paymentId, code, discount, user = user.Username });
            return new { id = paymentId, amount = amount - discount, discount };
        });
    }

    public object Discount(long paymentId, JsonObject data, LoginUser user)
    {
        string reason = ReasonOf(data);
        return Sql.Write(FilePath, c =>
        {
            var (_, amount) = Pending(c, paymentId);
            if (amount == 0) throw new ApiException("Hóa đơn này không còn gì để giảm.", 409);
            long discount = Whole(data, "amount", 1, amount);
            c.Run("UPDATE Payments SET Amount=$1 WHERE ID=$2", (amount - discount).ToString(), paymentId);
            c.Run("UPDATE LinkedPaymentDetails SET Reason=$1,HandledBy=$2 WHERE PaymentID=$3", reason, user.Username, paymentId);
            AddEvent(c, "discount", new { payment_id = paymentId, discount, reason, user = user.Username });
            return new { id = paymentId, amount = amount - discount, discount };
        });
    }

    public object CancelPayment(long paymentId, JsonObject data, LoginUser user)
    {
        string reason = ReasonOf(data);
        return Sql.Write(FilePath, c =>
        {
            Pending(c, paymentId);
            c.Run("UPDATE Payments SET Status=2 WHERE ID=$1", paymentId);
            // Trả lại lượt dùng voucher vì khách chưa được hưởng.
            c.Run("UPDATE LinkedVouchers SET Used=Used-1 WHERE Code=(SELECT VoucherCode FROM LinkedPaymentDetails WHERE PaymentID=$1)", paymentId);
            c.Run("UPDATE LinkedPaymentDetails SET Reason=$1,HandledBy=$2 WHERE PaymentID=$3", reason, user.Username, paymentId);
            AddEvent(c, "cancel", new { payment_id = paymentId, reason, user = user.Username });
            return new { id = paymentId, status = "Cancelled" };
        });
    }

    public List<Row> Vouchers() => Query("""
        SELECT Code AS code, Kind AS kind, Value AS value, MaxUses AS max_uses, Used AS used, ExpiresOn AS expires_on, Note AS note,
            CASE WHEN Active=0 THEN 'stopped' WHEN ExpiresOn<$1 THEN 'expired' WHEN Used>=MaxUses THEN 'empty' ELSE 'active' END AS status
        FROM LinkedVouchers ORDER BY Active DESC, ExpiresOn DESC, Code
        """, Clock.Stamp()[..10]);

    public object CreateVoucher(JsonObject data, LoginUser user)
    {
        string code = (data.Str("code") ?? "").Trim().ToUpperInvariant(), kind = data.Str("kind") ?? "", note = (data.Str("note") ?? "").Trim();
        if (!VoucherPattern().IsMatch(code)) throw new ApiException("Mã voucher gồm 3 đến 20 chữ cái không dấu, số hoặc dấu gạch ngang");
        if (kind is not ("percent" or "amount")) throw new ApiException("Chọn giảm theo phần trăm hoặc số tiền");
        long value = Whole(data, "value", 1, kind == "percent" ? 100 : 10_000_000), uses = Whole(data, "max_uses", 1, 100_000);
        if (!DateTime.TryParseExact(data.Str("expires_on"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expires)) throw new ApiException("Chọn ngày hết hạn");
        if (string.CompareOrdinal(expires.ToString("yyyy-MM-dd"), Clock.Stamp()[..10]) < 0) throw new ApiException("Ngày hết hạn đã qua");
        return Sql.Write(FilePath, c =>
        {
            if (c.Exists("SELECT 1 FROM LinkedVouchers WHERE Code=$1", code)) throw new ApiException("Mã voucher này đã có.", 409);
            c.Run("INSERT INTO LinkedVouchers(Code,Kind,Value,MaxUses,ExpiresOn,Note) VALUES($1,$2,$3,$4,$5,$6)", code, kind, value, uses, expires.ToString("yyyy-MM-dd"), note);
            AddEvent(c, "voucher", new { code, created_by = user.Username });
            return new { code };
        });
    }

    public object SetVoucherActive(string code, JsonObject data, LoginUser user) => Sql.Write(FilePath, c =>
    {
        bool active = data.Bool("active") ?? throw new ApiException("active phải là true hoặc false");
        if (c.Run("UPDATE LinkedVouchers SET Active=$1 WHERE Code=$2", active ? 1 : 0, code) == 0) throw new ApiException("Mã voucher không tồn tại.", 404);
        AddEvent(c, "voucher", new { code, active, user = user.Username });
        return new { code, active };
    });
}
