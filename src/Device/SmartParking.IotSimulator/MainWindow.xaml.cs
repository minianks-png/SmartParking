using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using SmartParking.GateClient;

namespace SmartParking.IotSimulator
{
    /// <summary>Mô phỏng hai cổng. Phần MQTT nằm ở GateConnection, phần hiển thị từng làn nằm ở GateLane.</summary>
    public partial class MainWindow : Window
    {
        private readonly GateConnection _gate = GateConnection.FromEnvironment();
        private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(5) };
        private readonly GateLane _entry, _exit;
        private bool _isConnecting, _isClosing;

        public MainWindow()
        {
            InitializeComponent();
            _entry = new()
            {
                SendButton = EntryButton, Badge = EntryStatusBadge, Status = EntryStatusTextBlock, Barrier = EntryBarrierTextBlock,
                Placeholder = EntryResultPlaceholderTextBlock, Result = EntryResultContentPanel,
                Arm = EntryArmRotate, Vehicle = EntryVehicleMove, CarView = EntryCarView, BikeView = EntryBikeView
            };
            _exit = new()
            {
                SendButton = ExitButton, Badge = ExitStatusBadge, Status = ExitStatusTextBlock, Barrier = ExitBarrierTextBlock,
                Placeholder = ExitResultPlaceholderTextBlock, Result = ExitResultContentPanel,
                Arm = ExitArmRotate, Vehicle = ExitVehicleMove, CarView = ExitCarView, BikeView = ExitBikeView
            };

            BrokerAddressTextBlock.Text = $"{_gate.Address} · MQTT 3.1.1";
            EntryVehicleTypeComboBox.SelectionChanged += (_, _) => _entry.ShowVehicle(IsEntryCar);
            _entry.ShowVehicle(IsEntryCar);
            ShowConnection(false);

            _gate.ConnectionChanged += connected => OnScreen(() =>
            {
                ShowConnection(connected);
                AddLog("SYSTEM", connected ? "MQTT connected" : "MQTT disconnected");
            });
            _gate.Traffic += (kind, text) => OnScreen(() => AddLog(kind, text));
            _retry.Tick += async (_, _) => { if (!_gate.IsConnected) await ConnectAsync(); };
        }

        private bool IsEntryCar => EntryVehicleTypeComboBox.SelectedIndex == 1;

        /// <summary>Sự kiện MQTT đến từ luồng nền nên phải chuyển về luồng giao diện.</summary>
        private void OnScreen(Action action) => Dispatcher.BeginInvoke(() => { if (!_isClosing) action(); });

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _entry.Reset();
            _exit.Reset();
            await ConnectAsync();
            _retry.Start();
        }

        // =====================================================
        // KẾT NỐI
        // =====================================================

        private async Task ConnectAsync()
        {
            if (_isClosing || _isConnecting) return;
            _isConnecting = true;
            ReconnectButton.IsEnabled = false;
            ConnectionStatusDot.Fill = Brushes.Orange;
            ConnectionStatusTextBlock.Text = "Đang kết nối...";
            AddLog("SYSTEM", "Connecting to " + _gate.Address);
            try
            {
                await _gate.ConnectAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosing) AddLog("ERROR", ex.Message);
            }
            finally
            {
                _isConnecting = false;
                if (!_isClosing)
                {
                    ReconnectButton.IsEnabled = true;
                    ShowConnection(_gate.IsConnected);
                }
            }
        }

        private void ShowConnection(bool connected)
        {
            EntryButton.IsEnabled = connected && !_entry.IsWaiting;
            ExitButton.IsEnabled = connected && !_exit.IsWaiting;
            ConnectionStatusDot.Fill = connected ? Brushes.LimeGreen : Brushes.Red;
            ConnectionStatusTextBlock.Text = connected ? "MQTT Connected" : "MQTT Disconnected";
        }

        private async void ReconnectButton_Click(object sender, RoutedEventArgs e)
        {
            try { await _gate.DisconnectAsync(); }
            catch (Exception ex) { AddLog("ERROR", ex.Message); }
            await ConnectAsync();
        }

        // =====================================================
        // GỬI YÊU CẦU
        // =====================================================

        private async void EntryButton_Click(object sender, RoutedEventArgs e)
        {
            string type = IsEntryCar ? "Car" : "Motorcycle";
            await SendAsync(_entry, EntryLicensePlateTextBox, plate =>
            {
                // Điền sẵn ở làn ra để thử tiếp chiều ngược lại cho nhanh.
                if (string.IsNullOrWhiteSpace(ExitLicensePlateTextBox.Text)) ExitLicensePlateTextBox.Text = plate;
                return _gate.EnterAsync(plate, type);
            }, result =>
            {
                EntryResultPlateTextBlock.Text = GateResult.Dash(result.LicensePlate);
                EntryResultVehicleTypeTextBlock.Text = result.VehicleText;
                EntryResultSlotTextBlock.Text = GateResult.Dash(result.Slot);
                EntryResultTimeTextBlock.Text = result.EntryText;
                EntryResultMessageTextBlock.Text = result.Message ?? "";
            });
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e) =>
            await SendAsync(_exit, ExitLicensePlateTextBox, plate => _gate.LeaveAsync(plate), result =>
            {
                _exit.ShowVehicle(car: result.VehicleType != "Motorcycle");
                ExitResultPlateTextBlock.Text = GateResult.Dash(result.LicensePlate);
                ExitResultVehicleTypeTextBlock.Text = result.VehicleText;
                ExitResultSlotTextBlock.Text = GateResult.Dash(result.Slot);
                ExitResultFeeTextBlock.Text = result.FeeText;
                ExitPaymentStatusTextBlock.Text = result.PaymentText;
                ExitResultTimeTextBlock.Text = result.ExitText;
                ExitResultMessageTextBlock.Text = result.Message ?? "";
            });

        private async Task SendAsync(GateLane lane, TextBox plateBox, Func<string, Task<GateResult>> send, Action<GateResult> show)
        {
            if (lane.IsWaiting) return;
            string plate = GateConnection.Plate(plateBox.Text);
            if (plate.Length == 0)
            {
                MessageBox.Show("Vui lòng nhập biển số xe.", "IoT Simulator", MessageBoxButton.OK, MessageBoxImage.Warning);
                plateBox.Focus();
                return;
            }

            lane.Wait();
            try
            {
                var result = await send(plate);
                if (_isClosing) return;
                if (result.Success) { show(result); lane.Accept(); }
                else lane.Reject(result.Message ?? "Yêu cầu thất bại.");
            }
            catch (Exception ex)
            {
                if (_isClosing) return;
                lane.Reject(ex is TimeoutException ? ex.Message : "Không gửi được yêu cầu: " + ex.Message);
                AddLog("ERROR", ex.Message);
            }
            finally
            {
                if (!_isClosing) lane.Finish(_gate.IsConnected);
            }
        }

        // =====================================================
        // CỬA SỔ
        // =====================================================

        /// <summary>Mở sơ đồ bãi xe trực tiếp của server bằng trình duyệt.</summary>
        private void OpenTrafficSimulation_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string server = Environment.GetEnvironmentVariable("SMARTPARKING_API_BASE") ?? "http://127.0.0.1:8080";
                var address = new UriBuilder(server) { Path = "/", Query = "view=traffic", Fragment = "" };
                if (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("Địa chỉ HTTP của server không hợp lệ.");
                Process.Start(new ProcessStartInfo { FileName = address.Uri.AbsoluteUri, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không mở được sơ đồ bãi xe. " + ex.Message, "SmartParking", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void AddLog(string kind, string message)
        {
            LogListBox.Items.Insert(0, $"{DateTime.Now:HH:mm:ss} {kind,-7} {message}");
            while (LogListBox.Items.Count > 200) LogListBox.Items.RemoveAt(LogListBox.Items.Count - 1);
        }

        private void ClearLogButton_Click(object sender, RoutedEventArgs e) => LogListBox.Items.Clear();
        private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosing = true;
            _retry.Stop();
            // Chờ tối đa 2 giây để ngắt kết nối gọn gàng, không để cửa sổ treo khi đóng.
            Task.Run(async () => await _gate.DisposeAsync()).Wait(TimeSpan.FromSeconds(2));
            base.OnClosed(e);
        }
    }
}
