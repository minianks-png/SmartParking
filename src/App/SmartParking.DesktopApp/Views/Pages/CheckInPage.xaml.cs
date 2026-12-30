using System.Windows.Controls;

using SmartParking.Client;
using SmartParking.Client.ViewModels;

namespace SmartParking.DesktopApp
{
    /// <summary>Chỉ nối giao diện với CheckInViewModel; mọi xử lý nằm trong ViewModel.</summary>
    public partial class CheckInPage : UserControl
    {
        public CheckInViewModel Model { get; } = new(LocalServerClient.EntryAsync);

        public CheckInPage()
        {
            InitializeComponent();
            DataContext = Model;
            IsVisibleChanged += (_, _) => { if (IsVisible) { Model.Say(""); PlateBox.Focus(); } };
        }
    }
}
