using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SmartParking.IotSimulator
{
    /// <summary>
    /// Phần hiển thị của một làn cổng: nhãn trạng thái, thanh chắn, xe chạy qua và khung kết quả.
    /// Làn vào và làn ra dùng chung lớp này.
    /// </summary>
    internal sealed class GateLane
    {
        private const string Green = "#15803D", Red = "#B91C1C", Amber = "#B45309", Gray = "#64748B", Dark = "#475569";

        public required Button SendButton { get; init; }
        public required Border Badge { get; init; }
        public required TextBlock Status { get; init; }
        public required TextBlock Barrier { get; init; }
        public required TextBlock Placeholder { get; init; }
        public required FrameworkElement Result { get; init; }
        public required RotateTransform Arm { get; init; }
        public required TranslateTransform Vehicle { get; init; }
        public required UIElement CarView { get; init; }
        public required UIElement BikeView { get; init; }

        public bool IsWaiting { get; private set; }

        public void Reset() => Show("CHỜ", Gray, "#F1F5F9", Dark, "Chưa gửi yêu cầu.", Gray);

        public void Wait()
        {
            IsWaiting = true;
            SendButton.IsEnabled = false;
            Show("ĐANG XỬ LÝ", Amber, "#FEF3C7", Dark, "Đang chờ phản hồi từ SmartParking...", Dark);
        }

        /// <summary>Xong một yêu cầu. Chỉ mở lại nút khi còn kết nối.</summary>
        public void Finish(bool connected)
        {
            IsWaiting = false;
            SendButton.IsEnabled = connected;
        }

        public void Accept()
        {
            Show("THÀNH CÔNG", Green, "#DCFCE7", Green, message: null, Gray);
            // Cuộn tới kết quả ngay khi server trả lời, kể cả khi cửa sổ thấp.
            Result.Dispatcher.BeginInvoke(new Action(Result.BringIntoView), DispatcherPriority.Loaded);
        }

        public void Reject(string message) => Show("TỪ CHỐI", Red, "#FEE2E2", Red, message, Red);

        public void ShowVehicle(bool car)
        {
            CarView.Visibility = car ? Visibility.Visible : Visibility.Collapsed;
            BikeView.Visibility = car ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <param name="message">null nghĩa là được chấp nhận: hiện khung kết quả và mở thanh chắn.</param>
        private void Show(string status, string statusColor, string badgeColor, string barrierColor, string? message, string messageColor)
        {
            bool open = message == null;
            Status.Text = status;
            Status.Foreground = Brush(statusColor);
            Badge.Background = Brush(badgeColor);
            Barrier.Text = open ? "MỞ" : "ĐÓNG";
            Barrier.Foreground = Brush(barrierColor);
            Result.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Placeholder.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            Placeholder.Text = message ?? "";
            Placeholder.Foreground = Brush(messageColor);

            Arm.BeginAnimation(RotateTransform.AngleProperty, Move(open ? -90 : 0, 0.35, 0));
            // Xe chờ thanh chắn mở xong mới đi qua; khi đóng thì trở về vị trí chờ.
            Vehicle.BeginAnimation(TranslateTransform.XProperty, Move(open ? 134 : 0, open ? 1.1 : 0, open ? 0.35 : 0));
        }

        private static DoubleAnimation Move(double to, double seconds, double delay) => new(to, TimeSpan.FromSeconds(seconds))
        {
            BeginTime = TimeSpan.FromSeconds(delay),
            EasingFunction = new QuadraticEase()
        };

        private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    }
}
