using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>
/// Ca làm việc và đối soát tiền mặt. Vòng đời: đang mở -> chờ duyệt -> đã duyệt | cần làm rõ (có thể duyệt lại).
/// Tiền phải có = tiền đầu ca + hóa đơn đã thu + vé tháng đã bán trong ca.
/// </summary>
public sealed partial class LinkedDatabase
{
    private const string ShiftSql = """
        SELECT h.*, u.Username, u.FullName, v.Username AS Reviewer,
            (SELECT COUNT(*) FROM LinkedPaymentDetails d JOIN Payments p ON p.ID=d.PaymentID WHERE d.ShiftID=h.ID AND p.Status=1) AS Bills,
            (SELECT COALESCE(SUM(CAST(p.Amount AS INTEGER)),0) FROM LinkedPaymentDetails d JOIN Payments p ON p.ID=d.PaymentID WHERE d.ShiftID=h.ID AND p.Status=1) AS BillTotal,
            (SELECT COUNT(*) FROM LinkedPasses s WHERE s.ShiftID=h.ID) AS Passes,
            (SELECT COALESCE(SUM(s.Price),0) FROM LinkedPasses s WHERE s.ShiftID=h.ID) AS PassTotal
        FROM LinkedShifts h JOIN Users u ON u.ID=h.UserID LEFT JOIN Users v ON v.ID=h.ReviewedBy
        """;

    private static object? ViewShift(Row? r)
    {
        if (r == null) return null;
        long expected = r.LongOrNull("ExpectedCash") ?? r.Long("OpeningCash") + r.Long("BillTotal") + r.Long("PassTotal");
        return new
        {
            id = r.Long("ID"), user_id = r.Long("UserID"), username = r.Text("Username"), full_name = r.Text("FullName"),
            status = r.Long("Status") switch { 0 => "open", 1 => "waiting", 2 => "approved", _ => "questioned" },
            opened_at = r.Text("OpenedAt"), closed_at = r.Text("ClosedAt"), opening_cash = r.Long("OpeningCash"),
            bills = r.Long("Bills"), bill_total = r.Long("BillTotal"), passes = r.Long("Passes"), pass_total = r.Long("PassTotal"),
            expected_cash = expected, counted_cash = r.LongOrNull("CountedCash"), difference = r.LongOrNull("CountedCash") - expected,
            note = r.Text("Note"), reviewer = r.Text("Reviewer"), reviewed_at = r.Text("ReviewedAt"), review_note = r.Text("ReviewNote")
        };
    }

    /// <summary>Nhân viên chỉ xem ca của mình, quản trị viên xem tất cả.</summary>
    public object Shifts(LoginUser user)
    {
        using var c = OpenRead();
        return new
        {
            current = ViewShift(c.First(ShiftSql + " WHERE h.UserID=$1 AND h.Status=0", user.Id)),
            list = c.Rows(ShiftSql + " WHERE ($1 OR h.UserID=$2) ORDER BY h.ID DESC LIMIT 100", user.IsAdmin ? 1 : 0, user.Id).Select(ViewShift).ToList()
        };
    }

    /// <summary>Mọi khoản tiền mặt đều phải gắn với một ca đang mở.</summary>
    private static long OpenShiftOf(SqliteConnection c, LoginUser user) =>
        (long?)c.Scalar("SELECT ID FROM LinkedShifts WHERE UserID=$1 AND Status=0", user.Id) ?? throw new ApiException("Mở ca làm việc trước khi thu tiền.", 409, "shift");

    public object? OpenShift(JsonObject data, LoginUser user)
    {
        long cash = Whole(data, "opening_cash", 0, 1_000_000_000);
        return Sql.Write(FilePath, c =>
        {
            if (c.Exists("SELECT 1 FROM LinkedShifts WHERE UserID=$1 AND Status=0", user.Id)) throw new ApiException("Bạn đang có một ca chưa chốt.", 409);
            long id = c.Insert("INSERT INTO LinkedShifts(UserID,OpenedAt,OpeningCash) VALUES($1,$2,$3)", user.Id, Clock.Stamp(), cash);
            AddEvent(c, "shift", new { id, status = "open", user = user.Username, opening_cash = cash });
            return ViewShift(c.First(ShiftSql + " WHERE h.ID=$1", id));
        });
    }

    public object? CloseShift(JsonObject data, LoginUser user)
    {
        long counted = Whole(data, "counted_cash", 0, 1_000_000_000);
        string note = data.Str("note")?.Trim() ?? "";
        return Sql.Write(FilePath, c =>
        {
            var shift = c.First(ShiftSql + " WHERE h.UserID=$1 AND h.Status=0", user.Id) ?? throw new ApiException("Bạn chưa mở ca.", 409);
            long expected = shift.Long("OpeningCash") + shift.Long("BillTotal") + shift.Long("PassTotal");
            if (counted != expected && note.Length < 5)
                throw new ApiException($"Tiền {(counted > expected ? "thừa" : "thiếu")} {Math.Abs(counted - expected).ToString("N0", Vnd)} ₫ so với sổ. Ghi lý do chênh lệch rồi chốt lại.", 409, "difference");
            c.Run("UPDATE LinkedShifts SET Status=1,ClosedAt=$1,ExpectedCash=$2,CountedCash=$3,Note=$4 WHERE ID=$5", Clock.Stamp(), expected, counted, note, shift.Long("ID"));
            AddEvent(c, "shift", new { id = shift.Long("ID"), status = "waiting", user = user.Username, expected, counted });
            return ViewShift(c.First(ShiftSql + " WHERE h.ID=$1", shift.Long("ID")));
        });
    }

    public object? ReviewShift(long id, JsonObject data, LoginUser user)
    {
        bool approve = data.Bool("approve") ?? throw new ApiException("Chọn duyệt hoặc yêu cầu làm rõ");
        string note = approve ? data.Str("note")?.Trim() ?? "" : ReasonOf(data, "note");
        return Sql.Write(FilePath, c =>
        {
            var shift = c.First("SELECT * FROM LinkedShifts WHERE ID=$1", id) ?? throw new ApiException("Không tìm thấy ca.", 404);
            if (shift.Long("Status") is 0 or 2) throw new ApiException(shift.Long("Status") == 0 ? "Ca này chưa chốt." : "Ca này đã được duyệt.", 409);
            // Người giữ tiền không tự duyệt cho mình, trừ khi bãi chỉ có một quản trị viên.
            if (shift.Long("UserID") == user.Id && c.Exists("SELECT 1 FROM Users WHERE Role=0 AND IsActive=1 AND ID<>$1", user.Id))
                throw new ApiException("Ca của bạn phải do quản trị viên khác duyệt.", 403);
            c.Run("UPDATE LinkedShifts SET Status=$1,ReviewedBy=$2,ReviewedAt=$3,ReviewNote=$4 WHERE ID=$5", approve ? 2 : 3, user.Id, Clock.Stamp(), note, id);
            AddEvent(c, "shift", new { id, status = approve ? "approved" : "questioned", user = user.Username, note });
            return ViewShift(c.First(ShiftSql + " WHERE h.ID=$1", id));
        });
    }
}
