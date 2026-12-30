using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmartParking.DesktopApp
{
    /// <summary>Vé điện tử: mã QR để tài xế quét bằng điện thoại.</summary>
    public sealed class TicketWindow : Window
    {
        public TicketWindow(string plate, string slot, string url, bool reachable, string[] rows)
        {
            Title = "Vé QR - " + plate;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = Brushes.White;

            var panel = new StackPanel { Margin = new Thickness(32, 26, 32, 28), Width = 320 };
            panel.Children.Add(Text($"Xe {plate}, ô {slot}", 20, FontWeights.SemiBold, "#111827"));
            panel.Children.Add(Text("Tài xế quét mã để xem vị trí, thời gian gửi và phí tạm tính.", 13, FontWeights.Normal, "#667085"));
            panel.Children.Add(new Image { Source = Draw(rows), Width = 280, Height = 280, Margin = new Thickness(0, 18, 0, 14) });
            panel.Children.Add(Text(reachable ? url : "Server đang chạy cho một máy nên điện thoại chưa mở được vé. Hãy chạy 2_MAY_CHU_LAN.bat.", 12, FontWeights.Normal, reachable ? "#667085" : "#B91C1C"));
            var close = new Button { Content = "Đóng", Height = 44, Margin = new Thickness(0, 18, 0, 0), IsCancel = true, IsDefault = true, Style = (Style)FindResource("PrimaryButtonStyle") };
            close.Click += (_, _) => Close();
            panel.Children.Add(close);
            Content = panel;
        }

        private static TextBlock Text(string text, double size, FontWeight weight, string color) => new()
        {
            Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 5),
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color))
        };

        /// <summary>Vẽ dạng vector nên phóng to vẫn sắc nét; chừa lề trắng 4 ô để máy quét nhận được.</summary>
        private static ImageSource Draw(string[] rows)
        {
            int size = rows.Length + 8;
            var dark = new GeometryGroup();
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows.Length; x++)
                    if (rows[y][x] == '1') dark.Children.Add(new RectangleGeometry(new Rect(x + 4, y + 4, 1.02, 1.02)));
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, size, size))));
            drawing.Children.Add(new GeometryDrawing(Brushes.Black, null, dark));
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
