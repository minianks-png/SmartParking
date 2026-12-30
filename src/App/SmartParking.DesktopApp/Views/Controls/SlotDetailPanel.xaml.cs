using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using SmartParking.Client;
using SmartParking.Client.ViewModels;

namespace SmartParking.DesktopApp
{
    /// <summary>Khung bên phải hiện chi tiết ô vừa chọn trên sơ đồ.</summary>
    public partial class SlotDetailPanel : UserControl
    {
        private SlotView? _slot;

        public SlotDetailPanel() => InitializeComponent();

        /// <summary>Người dùng muốn cho xe vào hoặc ra ở ô này.</summary>
        public event EventHandler<SlotView>? ActionRequested;

        public void Show(SlotView slot)
        {
            _slot = slot;
            bool occupied = slot.IsOccupied, blocked = slot.State == "blocked", reserved = slot.State == "reserved";

            DetailSlotTextBlock.Text = slot.Number;
            DetailAreaTextBlock.Text = "Khu " + slot.Number[..1];
            DetailVehicleTypeTextBlock.Text = ViewModel.KindName(slot.VehicleType);
            var (status, color, background) = slot.State switch
            {
                "occupied" => ("Đang sử dụng", "#B91C1C", "#FEF2F2"),
                "reserved" => ("Đang giữ chỗ", "#92400E", "#FFFAEB"),
                "blocked" => ("Tạm khóa", "#92400E", "#FFFAEB"),
                _ => ("Sẵn sàng", "#15803D", "#ECFDF3")
            };
            DetailStatusTextBlock.Text = status;
            DetailStatusTextBlock.Foreground = Brush(color);
            DetailStatusBadge.Background = Brush(background);

            OccupiedVehicleDetailPanel.Visibility = When(occupied);
            DetailTicketButton.Visibility = When(occupied);
            AvailableSlotInfoBorder.Visibility = When(!occupied);
            DetailFreeTextBlock.Visibility = When(!occupied);
            DetailCarView.Visibility = When(occupied && slot.IsCar);
            DetailBikeView.Visibility = When(occupied && !slot.IsCar);

            DetailLicensePlateTextBlock.Text = slot.Plate ?? "Không xác định";
            DetailEntryTimeTextBlock.Text = slot.EntryTime?.ToString("dd/MM/yyyy HH:mm") ?? "-";
            DetailDurationTextBlock.Text = slot.EntryTime is { } entry ? SlotCard.FormatDuration(entry) : "-";

            DetailFreeTextBlock.Text = blocked ? "Vật cản" : reserved ? "Giữ chỗ" : "Trống";
            DetailInfoTitle.Text = blocked ? "Cảm biến báo có vật cản" : reserved ? $"Đang giữ cho xe {slot.Plate}" : "Vị trí đang sẵn sàng";
            DetailInfoText.Text = blocked ? "Hãy ra kiểm tra, sau đó mở lại ô trên trang web."
                : reserved ? $"Chỗ tự nhả lúc {slot.Until:HH:mm} nếu xe chưa tới. Xe khác sẽ được cấp ô khác."
                : "Có thể tiếp nhận phương tiện phù hợp ngay lúc này.";
            DetailActionButton.Content = occupied ? "Cho xe này ra" : slot.IsCar ? "Cho ô tô vào" : "Cho xe máy vào";
            DetailActionButton.IsEnabled = !blocked;
            Visibility = Visibility.Visible;
        }

        public void Hide() => Visibility = Visibility.Collapsed;

        private void Close_Click(object sender, RoutedEventArgs e) => Hide();

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            Hide();
            if (_slot != null) ActionRequested?.Invoke(this, _slot);
        }

        private async void Ticket_Click(object sender, RoutedEventArgs e)
        {
            if (_slot is not { IsOccupied: true } slot) return;
            DetailTicketButton.IsEnabled = false;
            try
            {
                var (url, reachable, rows) = await LocalServerClient.TicketAsync(slot.SessionId);
                new TicketWindow(slot.Plate ?? "", slot.Number, url, reachable, rows) { Owner = Window.GetWindow(this) }.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không tạo được vé QR.\n\n" + ex.Message, "Smart Parking", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                DetailTicketButton.IsEnabled = true;
            }
        }

        private static Visibility When(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
        private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    }
}
