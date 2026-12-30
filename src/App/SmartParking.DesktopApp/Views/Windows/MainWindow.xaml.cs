using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

using SmartParking.Client;
using SmartParking.Domain.DomainModels;
using SmartParking.Infrastructure.Data;

namespace SmartParking.DesktopApp
{
    /// <summary>Cửa sổ đăng nhập.</summary>
    public partial class MainWindow : Window
    {
        private static readonly string LastUserFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmartParking", "last_user.txt");

        private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };
        private bool _isLoggingIn;
        private bool _isCheckingServer;

        public MainWindow()
        {
            InitializeComponent();

            // Màn hình nhỏ hoặc phóng chữ 125%: không để cửa sổ lớn hơn vùng làm việc.
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            Loaded += MainWindow_Loaded;
            _statusTimer.Tick += StatusTimer_Tick;
            PasswordInput.GotKeyboardFocus += (_, _) => UpdateCapsLock();
            PasswordInput.LostKeyboardFocus += (_, _) => UpdateCapsLock();
            PasswordPlainTextBox.GotKeyboardFocus += (_, _) => UpdateCapsLock();
            PasswordPlainTextBox.LostKeyboardFocus += (_, _) => UpdateCapsLock();
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            UsernameTextBox.Text = ReadLastUser();
            if (UsernameTextBox.Text.Length > 0) FocusPassword();
            else UsernameTextBox.Focus();
            PlayArrivingCar();
            _statusTimer.Start();
            await CheckServerAsync();
        }

        /// <summary>Xe chạy vào một lần khi mở cửa sổ; bỏ qua nếu Windows đang tắt hiệu ứng.</summary>
        private void PlayArrivingCar()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            ArrivingCarMove.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-280, 0, TimeSpan.FromSeconds(1.5))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        // =====================================================
        // TRẠNG THÁI MÁY CHỦ
        // =====================================================

        private async void StatusTimer_Tick(object? sender, EventArgs e) => await CheckServerAsync();

        private async Task CheckServerAsync()
        {
            if (_isCheckingServer) return;
            _isCheckingServer = true;
            try
            {
                Uri server = SmartParkingDbContext.ServerUri;
                string address = $"{server.Host}:{server.Port}" + (server.IsLoopback ? " (máy này)" : "");
                if (await LocalServerClient.IsOnlineAsync()) SetServerStatus("#22C55E", "Đã kết nối máy chủ", address);
                else
                    SetServerStatus("#DC2626", "Mất kết nối máy chủ", address + ". Kiểm tra cửa sổ SmartParking Server và mạng.");
            }
            finally
            {
                _isCheckingServer = false;
            }
        }

        private void SetServerStatus(string color, string title, string detail)
        {
            ServerStatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            ServerStatusTextBlock.Text = title;
            ServerAddressTextBlock.Text = detail;
        }

        // =====================================================
        // MẬT KHẨU
        // =====================================================

        private bool IsPasswordVisible => RevealPasswordToggle.IsChecked == true;

        private string CurrentPassword => IsPasswordVisible ? PasswordPlainTextBox.Text : PasswordInput.Password;

        private void RevealPasswordToggle_Click(object sender, RoutedEventArgs e)
        {
            if (IsPasswordVisible) PasswordPlainTextBox.Text = PasswordInput.Password;
            else
            {
                PasswordInput.Password = PasswordPlainTextBox.Text;
                PasswordPlainTextBox.Clear();
            }
            PasswordInput.Visibility = IsPasswordVisible ? Visibility.Collapsed : Visibility.Visible;
            PasswordPlainTextBox.Visibility = IsPasswordVisible ? Visibility.Visible : Visibility.Collapsed;
            RevealPasswordToggle.Content = IsPasswordVisible ? "Ẩn" : "Hiện";
            FocusPassword();
        }

        private void FocusPassword()
        {
            if (IsPasswordVisible)
            {
                PasswordPlainTextBox.Focus();
                PasswordPlainTextBox.CaretIndex = PasswordPlainTextBox.Text.Length;
            }
            else PasswordInput.Focus();
        }

        private void Window_PreviewKey(object sender, KeyEventArgs e) => UpdateCapsLock();

        private void UpdateCapsLock()
        {
            bool typing = PasswordInput.IsKeyboardFocused || PasswordPlainTextBox.IsKeyboardFocused;
            CapsLockTextBlock.Visibility = typing && Keyboard.IsKeyToggled(Key.CapsLock) ? Visibility.Visible
                : Visibility.Collapsed;
        }

        // =====================================================
        // NHỚ TÊN ĐĂNG NHẬP (không bao giờ lưu mật khẩu)
        // =====================================================

        private static string ReadLastUser()
        {
            try { return File.Exists(LastUserFile) ? File.ReadAllText(LastUserFile).Trim() : ""; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
        }

        private void SaveLastUser(string username)
        {
            try
            {
                if (RememberUsernameCheckBox.IsChecked == true)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LastUserFile)!);
                    File.WriteAllText(LastUserFile, username);
                }
                else File.Delete(LastUserFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Không lưu được thì lần sau gõ lại, không cản việc đăng nhập.
            }
        }

        // =====================================================
        // ĐĂNG NHẬP
        // =====================================================

        // IsDefault="True" nên phím Enter ở bất kỳ ô nào cũng gọi vào đây.
        private async void LoginButton_Click(object sender, RoutedEventArgs e) => await LoginAsync();

        private async Task LoginAsync()
        {
            if (_isLoggingIn) return;
            HideLoginMessage();
            string username = UsernameTextBox.Text.Trim();
            string password = CurrentPassword;

            if (username.Length == 0)
            {
                ShowLoginMessage("Nhập tên đăng nhập.");
                UsernameTextBox.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(password))
            {
                ShowLoginMessage("Nhập mật khẩu.");
                FocusPassword();
                return;
            }

            User? user = null;
            string? error = null;
            SetBusy(true);
            try
            {
                user = await LocalServerClient.LoginAsync(username, password);
                if (user == null) error = "Tên đăng nhập hoặc mật khẩu không đúng.";
                else if (!user.IsActive) error = "Tài khoản này đang bị khóa. Liên hệ quản trị viên để mở lại.";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                SetBusy(false);
            }

            if (error != null || user == null)
            {
                // Giữ nguyên những gì đã gõ để sửa, chỉ bôi đen mật khẩu.
                ShowLoginMessage(error!);
                FocusPassword();
                if (IsPasswordVisible) PasswordPlainTextBox.SelectAll();
                else PasswordInput.SelectAll();
                return;
            }

            try
            {
                var dashboard = new DashboardWindow(user);
                dashboard.Show();
                SaveLastUser(username);
                Close();
            }
            catch (Exception ex)
            {
                ShowLoginMessage("Không mở được màn hình chính: " + ex.Message);
            }
        }

        private void SetBusy(bool busy)
        {
            _isLoggingIn = busy;
            LoginForm.IsEnabled = !busy;
            LoginButton.IsEnabled = !busy;
            LoginButton.Content = busy ? "Đang đăng nhập…" : "Đăng nhập";
        }

        private void ShowLoginMessage(string message)
        {
            LoginMessageTextBlock.Text = message;
            LoginMessageBorder.Visibility = Visibility.Visible;
        }

        private void HideLoginMessage() => LoginMessageBorder.Visibility = Visibility.Collapsed;

        protected override void OnClosed(EventArgs e)
        {
            _statusTimer.Stop();
            _statusTimer.Tick -= StatusTimer_Tick;
            Loaded -= MainWindow_Loaded;
            base.OnClosed(e);
        }
    }
}
