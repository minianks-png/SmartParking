using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SmartParking.Client.ViewModels;

/// <summary>Lớp gốc: báo cho giao diện khi một thuộc tính đổi giá trị.</summary>
public abstract class ViewModel : INotifyPropertyChanged
{
    protected static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    private string _message = "";
    private bool _isSuccess;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Lời nhắn dưới biểu mẫu; IsSuccess quyết định màu xanh hay đỏ.</summary>
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsSuccess { get => _isSuccess; private set => Set(ref _isSuccess, value); }

    public void Say(string message, bool success = false) { IsSuccess = success; Message = message; }

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    /// <summary>name = null nghĩa là mọi thuộc tính đều cần đọc lại.</summary>
    protected void Raise(string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public static string Plate(string text) => text.Replace(" ", "").Trim().ToUpperInvariant();
    public static string Money(decimal value) => value.ToString("N0", Vietnamese) + " ₫";
    public static string KindName(string type) => type == "Car" ? "Ô tô" : "Xe máy";
}

/// <summary>Lệnh bất đồng bộ cho nút bấm: đang chạy thì nút tự khóa, tránh gửi hai lần.</summary>
public sealed class Command(Func<object?, Task> run, Func<bool>? can = null) : ICommand
{
    private bool _running;

    public Command(Func<Task> run, Func<bool>? can = null) : this(_ => run(), can) { }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter = null) => !_running && (can?.Invoke() ?? true);
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    public async void Execute(object? parameter) => await ExecuteAsync(parameter);

    public async Task ExecuteAsync(object? parameter = null)
    {
        if (!CanExecute(parameter)) return;
        _running = true;
        Refresh();
        try { await run(parameter); }
        finally { _running = false; Refresh(); }
    }
}
