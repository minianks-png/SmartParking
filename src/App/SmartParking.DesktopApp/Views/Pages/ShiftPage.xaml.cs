using System.Windows.Controls;

using SmartParking.Client;
using SmartParking.Client.ViewModels;

namespace SmartParking.DesktopApp
{
    /// <summary>Chỉ nối giao diện với ShiftViewModel; mọi xử lý nằm trong ViewModel.</summary>
    public partial class ShiftPage : UserControl
    {
        public ShiftViewModel Model { get; } = new(LocalServerClient.ShiftsAsync, LocalServerClient.OpenShiftAsync, LocalServerClient.CloseShiftAsync);

        public ShiftPage()
        {
            InitializeComponent();
            DataContext = Model;
            IsVisibleChanged += async (_, _) => { if (IsVisible) { Model.Say(""); await Model.RefreshAsync(); } };
        }
    }
}
