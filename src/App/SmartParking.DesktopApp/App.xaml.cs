using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

using SmartParking.Client;

namespace SmartParking.DesktopApp
{
    public partial class App : System.Windows.Application
    {
        private readonly ServerNotifications _notifications = new();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (!WaitForServer()) return;

            _notifications.Changed += async () => await SyncAndRefreshAsync();
            _notifications.Alert += message => OnDashboards(dashboard => dashboard.ShowAlert(message));
            _notifications.Start();
        }

        /// <summary>Server chưa bật thì cho thử lại, không phải mở lại app. Trả về false nếu người dùng thôi.</summary>
        private bool WaitForServer()
        {
            while (true)
            {
                try
                {
                    LocalServerClient.EnsureReadyAsync().GetAwaiter().GetResult();
                    return true;
                }
                catch (Exception ex)
                {
                    var answer = MessageBox.Show(ex.Message + "\n\nBạn có muốn thử lại không?",
                        "Smart Parking - Chưa sẵn sàng", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (answer == MessageBoxResult.Yes) continue;
                    Shutdown();
                    return false;
                }
            }
        }

        private async Task SyncAndRefreshAsync()
        {
            try { await LocalServerClient.SyncAsync(); }
            catch (Exception ex)
            {
                // Mất mạng tạm thời: giữ dữ liệu cũ, lần kết nối lại sẽ đồng bộ tiếp.
                Debug.WriteLine("[SYNC] " + ex.Message);
            }
            OnDashboards(dashboard => dashboard.RefreshFromMqtt());
        }

        private void OnDashboards(Action<DashboardWindow> action) =>
            Dispatcher.BeginInvoke(() => { foreach (var dashboard in Windows.OfType<DashboardWindow>().ToList()) action(dashboard); });

        protected override void OnExit(ExitEventArgs e)
        {
            // Chờ tối đa 2 giây để chào tạm biệt broker, không để app treo khi đóng.
            Task.Run(async () => await _notifications.DisposeAsync()).Wait(TimeSpan.FromSeconds(2));
            base.OnExit(e);
        }
    }
}
