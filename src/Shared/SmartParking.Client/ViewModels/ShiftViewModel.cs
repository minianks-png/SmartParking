using System.Globalization;

namespace SmartParking.Client.ViewModels;

/// <summary>Một dòng trong danh sách ca đã chốt.</summary>
public sealed record ShiftRow(string Name, string Time, string Counted, string Gap, bool IsBalanced, string Status, bool IsQuestioned);

/// <summary>Trang ca làm việc: mở ca, chốt ca, xem kết quả đối soát. Quản trị viên duyệt ca trên trang web.</summary>
public sealed class ShiftViewModel : ViewModel
{
    private readonly Func<Task<(ShiftInfo? Current, List<ShiftInfo> List)>> _load;
    private readonly Func<long, Task> _open;
    private readonly Func<long, string, Task> _close;
    private string _openingCash = "", _countedCash = "", _note = "";
    private ShiftInfo? _current;

    public ShiftViewModel(Func<Task<(ShiftInfo? Current, List<ShiftInfo> List)>> load, Func<long, Task> open, Func<long, string, Task> close)
    {
        (_load, _open, _close) = (load, open, close);
        Open = new Command(() => RunAsync(OpeningCash, "tiền lẻ đầu ca", async cash => { await _open(cash); OpeningCash = ""; Say("Đã mở ca.", success: true); }));
        Close = new Command(() => RunAsync(CountedCash, "số tiền đếm được", async cash =>
        {
            await _close(cash, Note.Trim());
            CountedCash = Note = "";
            Say("Đã chốt ca, chờ quản trị viên duyệt.", success: true);
        }));
    }

    public Command Open { get; }
    public Command Close { get; }

    public string OpeningCash { get => _openingCash; set => Set(ref _openingCash, value); }
    public string CountedCash { get => _countedCash; set => Set(ref _countedCash, value); }
    public string Note { get => _note; set => Set(ref _note, value); }

    public bool IsOpen => _current != null;
    public bool IsNotOpen => _current == null;
    public string Title => _current == null ? "" : $"Ca số {_current.Id}, mở lúc {_current.OpenedAt:HH:mm dd/MM}";
    public string OpeningText => _current == null ? "" : Money(_current.OpeningCash);
    public string BillsText => _current == null ? "" : $"{Money(_current.BillTotal)} ({_current.Bills})";
    public string PassesText => _current == null ? "" : $"{Money(_current.PassTotal)} ({_current.Passes})";
    public string ExpectedText => _current == null ? "" : Money(_current.ExpectedCash);
    public IReadOnlyList<ShiftRow> History { get; private set; } = [];
    public bool HasNoHistory => History.Count == 0;

    public async Task RefreshAsync()
    {
        try
        {
            (_current, var list) = await _load();
            History = [.. list.Where(s => s.Status != "open").Take(20).Select(Row)];
            Raise();
        }
        catch (Exception ex) { Say(ex.Message); }
    }

    private static ShiftRow Row(ShiftInfo s)
    {
        long gap = s.Difference ?? 0;
        return new($"Ca {s.Id}, {s.FullName}", $"{s.OpenedAt:HH:mm} đến {s.ClosedAt:HH:mm dd/MM}", Money(s.CountedCash ?? 0),
            gap == 0 ? "Khớp sổ" : (gap > 0 ? "Thừa " : "Thiếu ") + Money(Math.Abs(gap)), gap == 0,
            s.Status switch { "waiting" => "Chờ duyệt", "approved" => "Đã duyệt", _ => "Cần làm rõ: " + s.ReviewNote }, s.Status == "questioned");
    }

    private async Task RunAsync(string text, string name, Func<long, Task> work)
    {
        if (ParseMoney(text) is not { } cash) { Say($"Nhập {name} bằng số, ví dụ 500.000."); return; }
        try { await work(cash); }
        catch (Exception ex) { Say(ex.Message); return; }
        await RefreshAsync();
    }

    /// <summary>Chấp nhận cách viết 500000, 500.000, 500 000 hoặc 500.000 ₫; không nhận số âm.</summary>
    public static long? ParseMoney(string text) =>
        long.TryParse(text.Replace(".", "").Replace(",", "").Replace(" ", "").Replace("₫", ""), NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;
}
