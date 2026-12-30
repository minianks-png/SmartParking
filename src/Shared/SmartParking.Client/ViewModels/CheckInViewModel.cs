namespace SmartParking.Client.ViewModels;

/// <summary>Trang xe vào: chọn khu vực (quyết định loại xe), nhập biển số, gửi server.</summary>
public sealed class CheckInViewModel : ViewModel
{
    private readonly Dictionary<string, (int Free, int Total)> _areas = new() { ["A"] = (0, 0), ["B"] = (0, 0) };
    private readonly Func<string, string, Task<string>> _enter;
    private string _licensePlate = "";
    private string? _area;

    /// <param name="enter">Nhận biển số và loại xe, trả về ô được cấp.</param>
    public CheckInViewModel(Func<string, string, Task<string>> enter)
    {
        _enter = enter;
        Choose = new Command(area => { Area = (string?)area; Say(""); return Task.CompletedTask; });
        Confirm = new Command(ConfirmAsync, () => CanConfirm);
    }

    /// <summary>Phát sau khi xe vào thành công để sơ đồ được tải lại.</summary>
    public event Action? Completed;

    public Command Choose { get; }
    public Command Confirm { get; }

    public string LicensePlate { get => _licensePlate; set => Set(ref _licensePlate, value); }
    public string? Area { get => _area; set { if (Set(ref _area, value)) Refresh(); } }

    public bool IsAreaA => Area == "A";
    public bool IsAreaB => Area == "B";
    public bool IsAreaAFull => _areas["A"].Free == 0;
    public bool IsAreaBFull => _areas["B"].Free == 0;
    public string AreaAText => Describe("A");
    public string AreaBText => Describe("B");
    public bool CanConfirm => Area != null && _areas[Area].Free > 0;
    public bool IsChosenFull => Area != null && _areas[Area].Free == 0;
    public string Summary => Area == null ? "Chưa chọn khu vực"
        : $"Khu {Area}, {KindName(VehicleType).ToLower()}, " + (CanConfirm ? $"còn {_areas[Area].Free} vị trí" : "hết chỗ");

    private string VehicleType => Area == "B" ? "Car" : "Motorcycle";
    private string Describe(string area) => _areas[area] is var (free, total) && free > 0 ? $"{free}/{total} vị trí trống" : "Hết chỗ";

    public void SetAvailability(int freeA, int totalA, int freeB, int totalB)
    {
        _areas["A"] = (freeA, totalA);
        _areas["B"] = (freeB, totalB);
        Refresh();
    }

    private void Refresh() { Raise(); Confirm.Refresh(); }

    private async Task ConfirmAsync()
    {
        string plate = Plate(LicensePlate), type = VehicleType;
        if (plate.Length == 0) { Say("Nhập biển số xe."); return; }
        try
        {
            string slot = await _enter(plate, type);
            LicensePlate = "";
            Area = null;
            Say($"{KindName(type)} {plate} đã vào vị trí {slot}.", success: true);
            Completed?.Invoke();
        }
        catch (Exception ex) { Say(ex.Message); }
    }
}
