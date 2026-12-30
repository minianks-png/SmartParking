namespace SmartParking.Client.ViewModels;

/// <summary>Trang xe ra: tìm xe đang gửi, xem phí server tính, xác nhận cho ra.</summary>
public sealed class CheckOutViewModel : ViewModel
{
    private readonly Func<string, Task<ParkedVehicle?>> _find;
    private readonly Func<string, int, Task<ExitReceipt>> _leave;
    private string _licensePlate = "";
    private ParkedVehicle? _vehicle;

    public CheckOutViewModel(Func<string, Task<ParkedVehicle?>> find, Func<string, int, Task<ExitReceipt>> leave)
    {
        (_find, _leave) = (find, leave);
        Search = new Command(SearchAsync);
        Confirm = new Command(ConfirmAsync, () => Vehicle != null);
    }

    public event Action? Completed;

    public Command Search { get; }
    public Command Confirm { get; }

    public string LicensePlate { get => _licensePlate; set => Set(ref _licensePlate, value); }
    public ParkedVehicle? Vehicle { get => _vehicle; private set { if (Set(ref _vehicle, value)) { Raise(); Confirm.Refresh(); } } }

    public bool HasVehicle => Vehicle != null;
    public bool HasNoVehicle => Vehicle == null;
    public string TypeText => Vehicle == null ? "" : KindName(Vehicle.VehicleType);
    public string EntryText => Vehicle?.EntryTime.ToString("dd/MM/yyyy HH:mm") ?? "";
    public string ExitText => Vehicle?.Now.ToString("dd/MM/yyyy HH:mm") ?? "";
    public string FeeText => Vehicle == null ? "" : Money(Vehicle.Fee) + (Vehicle.HasPass ? " (đã tính vé tháng)" : "");

    private async Task SearchAsync()
    {
        Vehicle = null;
        Say("");
        string plate = Plate(LicensePlate);
        if (plate.Length == 0) { Say("Nhập biển số xe."); return; }
        try
        {
            Vehicle = await _find(plate);
            if (Vehicle == null) Say($"Xe {plate} không có trong bãi.");
        }
        catch (Exception ex) { Say(ex.Message); }
    }

    private async Task ConfirmAsync()
    {
        if (Vehicle is not { } vehicle) return;
        try
        {
            var receipt = await _leave(vehicle.LicensePlate, vehicle.SessionId);
            Vehicle = null;
            LicensePlate = "";
            Say($"Xe {vehicle.LicensePlate} đã ra bãi. " + (receipt.Paid ? "Vé tháng, không thu phí." : $"Thu {Money(receipt.Fee)} ở trang Thanh toán."), success: true);
            Completed?.Invoke();
        }
        catch (Exception ex) { Say(ex.Message); }
    }
}
