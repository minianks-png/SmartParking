using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

using SmartParking.Client;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;

namespace SmartParking.DesktopApp
{
    /// <summary>Cửa sổ chính: điều hướng giữa các trang, sơ đồ bãi xe và dải cảnh báo.</summary>
    public partial class DashboardWindow : Window
    {
        private readonly User _currentUser;
        private readonly Dictionary<Button, UIElement> _pages;
        private readonly DispatcherTimer _alertTimer = new() { Interval = TimeSpan.FromSeconds(20) };
        private bool _isClosed, _isLoading, _reloadPending;

        public int CurrentUserId => _currentUser.ID;

        public DashboardWindow(User currentUser)
        {
            InitializeComponent();
            _currentUser = currentUser;
            _pages = new()
            {
                [DashboardMenuButton] = DashboardPage, [CheckInMenuButton] = CheckInPageControl, [CheckOutMenuButton] = CheckOutPageControl,
                [HistoryMenuButton] = HistoryPageControl, [PaymentMenuButton] = PaymentPageControl, [ShiftMenuButton] = ShiftPageControl,
                [RevenueMenuButton] = RevenueReportPageControl, [UserManagementMenuButton] = UserManagementPageControl
            };
            System.Windows.Application.Current.ShutdownMode = ShutdownMode.OnLastWindowClose;

            ShowCurrentUser();
            OpenPage(DashboardMenuButton);
            CheckInPageControl.Model.Completed += () => _ = LoadSlotsAsync();
            CheckOutPageControl.Model.Completed += () => _ = LoadSlotsAsync();
            _alertTimer.Tick += (_, _) => HideAlert();
            Loaded += async (_, _) => await LoadSlotsAsync(reportError: true);
        }

        private void ShowCurrentUser()
        {
            bool isAdmin = _currentUser.Role == UserRole.Admin;
            string name = string.IsNullOrWhiteSpace(_currentUser.FullName) ? _currentUser.Username : _currentUser.FullName;
            CurrentUserNameTextBlock.Text = name;
            CurrentUserRoleTextBlock.Text = isAdmin ? "Quản trị viên" : "Nhân viên";
            UserAvatarTextBlock.Text = name.Trim() is { Length: > 0 } text ? text[..1].ToUpperInvariant() : "U";
            RevenueMenuButton.Visibility = UserManagementMenuButton.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        }

        // =====================================================
        // ĐIỀU HƯỚNG
        // =====================================================

        private void DashboardMenuButton_Click(object sender, RoutedEventArgs e)
        {
            OpenPage(DashboardMenuButton);
            _ = LoadSlotsAsync();
        }

        private void CheckInMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(CheckInMenuButton);
        private void CheckOutMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(CheckOutMenuButton);
        private void HistoryMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(HistoryMenuButton);
        private void PaymentMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(PaymentMenuButton);
        private void ShiftMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(ShiftMenuButton);
        private void RevenueMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(RevenueMenuButton);
        private void UserManagementMenuButton_Click(object sender, RoutedEventArgs e) => OpenPage(UserManagementMenuButton);

        private void OpenPage(Button menu)
        {
            SlotDetail.Hide();
            // Ẩn hết trước rồi mới hiện, để mỗi trang nhận đúng tín hiệu được mở.
            foreach (var page in _pages.Values) page.Visibility = Visibility.Collapsed;
            _pages[menu].Visibility = Visibility.Visible;

            foreach (var button in _pages.Keys)
            {
                bool active = button == menu;
                button.Background = active ? new SolidColorBrush(Color.FromRgb(36, 49, 74)) : Brushes.Transparent;
                button.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(203, 213, 225));
                button.BorderBrush = active ? new SolidColorBrush(Color.FromArgb(105, 99, 102, 241)) : Brushes.Transparent;
                button.BorderThickness = new Thickness(1);
                button.Effect = active ? new DropShadowEffect { Color = Color.FromRgb(79, 70, 229), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.18 } : null;
            }
        }

        private void SidebarScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            SidebarScrollViewer.ScrollToVerticalOffset(SidebarScrollViewer.VerticalOffset - e.Delta);
            e.Handled = true;
        }

        // =====================================================
        // SƠ ĐỒ BÃI XE
        // =====================================================

        private async void RefreshDashboardButton_Click(object sender, RoutedEventArgs e) => await LoadSlotsAsync(reportError: true);

        /// <summary>Được gọi khi server báo dữ liệu đã đổi.</summary>
        public void RefreshFromMqtt()
        {
            _ = LoadSlotsAsync();
            _ = HistoryPageControl.RefreshFromServerAsync();
            _ = PaymentPageControl.RefreshFromServerAsync();
            if (ShiftPageControl.IsVisible) _ = ShiftPageControl.Model.RefreshAsync();
            _ = RevenueReportPageControl.RefreshFromServerAsync();
            _ = UserManagementPageControl.RefreshFromServerAsync();
        }

        /// <param name="reportError">Chỉ báo lỗi khi người dùng chủ động tải; tự tải lại mà lỗi thì giữ sơ đồ đang có.</param>
        private async Task LoadSlotsAsync(bool reportError = false)
        {
            if (_isLoading) { _reloadPending = true; return; }
            _isLoading = true;
            try
            {
                do
                {
                    _reloadPending = false;
                    var slots = await LocalServerClient.SlotsAsync();
                    if (_isClosed) return;
                    ShowSlots(slots);
                } while (_reloadPending);
            }
            catch (Exception ex)
            {
                if (reportError && !_isClosed)
                    MessageBox.Show("Không tải được sơ đồ bãi xe.\n\n" + ex.Message, "Smart Parking", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void ShowSlots(List<SlotView> slots)
        {
            var a = ShowArea(slots, "A", AreaASlotsPanel, AreaAAvailableTextBlock, AreaAOccupiedTextBlock);
            var b = ShowArea(slots, "B", AreaBSlotsPanel, AreaBAvailableTextBlock, AreaBOccupiedTextBlock);
            TotalSlotsTextBlock.Text = slots.Count.ToString();
            AvailableSlotsTextBlock.Text = (a.Free + b.Free).ToString();
            OccupiedSlotsTextBlock.Text = slots.Count(s => s.IsOccupied).ToString();
            CheckInPageControl.Model.SetAvailability(a.Free, a.Total, b.Free, b.Total);
        }

        private (int Free, int Total) ShowArea(List<SlotView> all, string area, Panel panel, TextBlock freeText, TextBlock occupiedText)
        {
            var slots = all.Where(s => s.Number.StartsWith(area, StringComparison.Ordinal)).ToList();
            int occupied = slots.Count(s => s.IsOccupied), free = slots.Count(s => !s.IsOccupied && !s.IsHeld);
            freeText.Text = $"{free} trống";
            occupiedText.Text = $"{occupied} đang dùng";
            panel.Children.Clear();
            foreach (var slot in slots)
            {
                var card = new SlotCard(slot);
                card.Selected += (_, _) => SlotDetail.Show(slot);
                panel.Children.Add(card);
            }
            return (free, slots.Count);
        }

        /// <summary>Đi thẳng từ ô đang xem sang trang xe vào hoặc xe ra, điền sẵn thông tin.</summary>
        private void SlotDetail_ActionRequested(object? sender, SlotView slot)
        {
            if (!slot.IsOccupied)
            {
                OpenPage(CheckInMenuButton);
                CheckInPageControl.Model.Area = slot.Number[..1];
                if (slot.State == "reserved") CheckInPageControl.Model.LicensePlate = slot.Plate ?? "";
                return;
            }
            OpenPage(CheckOutMenuButton);
            CheckOutPageControl.Model.LicensePlate = slot.Plate ?? "";
            CheckOutPageControl.Model.Search.Execute(null);
        }

        // =====================================================
        // CẢNH BÁO
        // =====================================================

        /// <summary>Hiện dải đỏ trên mọi trang, tự ẩn sau 20 giây.</summary>
        public void ShowAlert(string message)
        {
            AlertText.Text = message;
            AlertBar.Visibility = Visibility.Visible;
            _alertTimer.Stop();
            _alertTimer.Start();
        }

        private void AlertClose_Click(object sender, RoutedEventArgs e) => HideAlert();

        private void HideAlert()
        {
            _alertTimer.Stop();
            AlertBar.Visibility = Visibility.Collapsed;
        }

        // =====================================================
        // ĐĂNG XUẤT, ĐÓNG
        // =====================================================

        private void LogoutButton_Click(object sender, RoutedEventArgs e)
        {
            if (new LogoutDialog { Owner = this }.ShowDialog() != true) return;
            // Mở màn đăng nhập trước khi đóng, để ứng dụng không tự thoát.
            var login = new MainWindow();
            login.Show();
            System.Windows.Application.Current.MainWindow = login;
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosed = true;
            _alertTimer.Stop();
            foreach (var page in _pages.Values.OfType<IDisposable>()) page.Dispose();
            base.OnClosed(e);
        }
    }
}
