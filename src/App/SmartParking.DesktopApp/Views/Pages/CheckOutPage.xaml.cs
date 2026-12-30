using System.Windows.Controls;

using SmartParking.Client;
using SmartParking.Client.ViewModels;

namespace SmartParking.DesktopApp
{
    /// <summary>Chỉ nối giao diện với CheckOutViewModel; mọi xử lý nằm trong ViewModel.</summary>
    public partial class CheckOutPage : UserControl
    {
        public CheckOutViewModel Model { get; } = new(LocalServerClient.FindParkedAsync, LocalServerClient.ExitAsync);

        public CheckOutPage()
        {
            InitializeComponent();
            DataContext = Model;
            IsVisibleChanged += (_, _) => { if (IsVisible) { Model.Say(""); PlateBox.Focus(); } };
        }
    }
}
