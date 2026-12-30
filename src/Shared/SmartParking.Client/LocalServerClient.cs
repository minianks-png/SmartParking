using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.Infrastructure.Data;

namespace SmartParking.Client
{
    /// <summary>Một ca làm việc; Difference là tiền đếm được trừ tiền phải có.</summary>
    public sealed record ShiftInfo(long Id, string FullName, string Status, DateTime OpenedAt, DateTime? ClosedAt, long OpeningCash,
        long Bills, long BillTotal, long Passes, long PassTotal, long ExpectedCash, long? CountedCash, long? Difference, string Note, string ReviewNote);

    /// <summary>Một ô đỗ theo server. State là free, occupied, reserved (Plate là xe đã đặt, Until là giờ nhả) hoặc blocked (có vật cản).</summary>
    public sealed record SlotView(string Number, string VehicleType, string State, string? Plate = null, int SessionId = 0, DateTime? EntryTime = null, DateTime? Until = null)
    {
        public bool IsCar => VehicleType == "Car";
        public bool IsOccupied => State == "occupied";
        public bool IsHeld => State is "reserved" or "blocked";
    }

    /// <summary>Xe đang ở trong bãi, kèm phí server tính tại thời điểm hỏi.</summary>
    public sealed record ParkedVehicle(int SessionId, string LicensePlate, string VehicleType, string Slot, DateTime EntryTime, DateTime Now, decimal Fee, bool HasPass);

    /// <summary>Kết quả cho xe ra; Paid là true khi không cần thu tiền (vé tháng).</summary>
    public sealed record ExitReceipt(decimal Fee, bool Paid);

    /// <summary>
    /// Mọi thao tác ghi của DesktopApp đi qua REST API của SmartParking.LocalServer,
    /// kể cả khi server ở máy khác trong mạng LAN.
    /// </summary>
    public static class LocalServerClient
    {
        private const string SessionHeader = "X-SmartParking-Session";

        private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly SemaphoreSlim SyncLock = new(1, 1);
        private static string? _session;
        private static string? _syncedReplica;

        // =====================================================
        // HTTP
        // =====================================================

        private static async Task<JsonElement> CallAsync(HttpMethod method, string path, object? body = null)
        {
            Uri server = SmartParkingDbContext.ServerUri;
            using var request = new HttpRequestMessage(method, new Uri(server, path));

            var token = Environment.GetEnvironmentVariable("SP_API_TOKEN");
            if (!string.IsNullOrWhiteSpace(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            if (_session != null)
                request.Headers.Add(SessionHeader, _session);
            if (body != null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            string text;
            int status;
            bool ok;
            try
            {
                using var response = await Client.SendAsync(request).ConfigureAwait(false);
                text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                (status, ok) = ((int)response.StatusCode, response.IsSuccessStatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new InvalidOperationException(
                    $"Không kết nối được server {server.Host}:{server.Port}. " +
                    "Hãy kiểm tra server đang chạy, hai máy cùng mạng và tường lửa đã mở cổng.", ex);
            }

            JsonElement data;
            try
            {
                using var doc = JsonDocument.Parse(text);
                data = doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"{server.Host}:{server.Port} không phải server SmartParking (HTTP {status}).", ex);
            }

            if (!ok)
            {
                if (data.TryGetProperty("message", out var message) || data.TryGetProperty("error", out message))
                    throw new InvalidOperationException(message.GetString() ?? "Server từ chối yêu cầu.");
                throw new InvalidOperationException($"Server trả về HTTP {status}.");
            }
            return data;
        }

        // =====================================================
        // STARTUP + SYNC
        // =====================================================

        public static async Task EnsureReadyAsync()
        {
            var health = await CallAsync(HttpMethod.Get, "/api/health").ConfigureAwait(false);
            if (health.GetProperty("mode").GetString() != "linked")
                throw new InvalidOperationException("Server đang chạy sai chế độ. Hãy dùng 1_CHAY_TREN_MAY_NAY.bat hoặc 2_MAY_CHU_LAN.bat.");

            if (SmartParkingDbContext.IsRemoteClient)
            {
                RemoteReplica.CreateIfMissing();
                await SyncAsync().ConfigureAwait(false);
                return;
            }

            var path = Path.GetFullPath(SmartParkingDbContext.ResolveLocalDatabasePath());
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant()))).ToLowerInvariant();
            if (!File.Exists(path) || health.GetProperty("database_id").GetString() != id)
                throw new InvalidOperationException("DesktopApp và server phải dùng cùng một file database (SP_WPF_DB).");
        }

        /// <summary>Máy chủ có đang trả lời không; dùng cho dòng trạng thái ở màn đăng nhập.</summary>
        public static async Task<bool> IsOnlineAsync()
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                using var response = await Client.GetAsync(
                    new Uri(SmartParkingDbContext.ServerUri, "/api/health"), timeout.Token).ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                return false;
            }
        }

        /// <summary>Kéo dữ liệu mới nhất về khi server ở máy khác; trên máy server thì không cần làm gì.</summary>
        public static async Task SyncAsync()
        {
            if (!SmartParkingDbContext.IsRemoteClient) return;

            await SyncLock.WaitAsync().ConfigureAwait(false);
            try
            {
                // Lần đầu của mỗi lần mở app tải tất cả; sau đó chỉ tải phần còn có thể thay đổi.
                string replica = SmartParkingDbContext.ResolveLocalDatabasePath();
                if (_syncedReplica == replica && await PullAsync(RemoteReplica.Next()).ConfigureAwait(false)) return;
                _syncedReplica = null;
                if (!await PullAsync(default).ConfigureAwait(false))
                    throw new InvalidOperationException("Dữ liệu đồng bộ từ server không đầy đủ.");
                _syncedReplica = replica;
            }
            finally
            {
                SyncLock.Release();
            }
        }

        private static async Task<bool> PullAsync(SyncPoint from)
        {
            var snapshot = await CallAsync(HttpMethod.Get,
                $"/api/sync?vehicles={from.Vehicles}&sessions={from.Sessions}&payments={from.Payments}").ConfigureAwait(false);
            return await Task.Run(() => RemoteReplica.Apply(snapshot, from)).ConfigureAwait(false);
        }

        // =====================================================
        // PARKING + PAYMENT
        // =====================================================

        public static async Task<string> EntryAsync(string licensePlate, string vehicleType)
        {
            var data = await CallAsync(HttpMethod.Post, "/api/parking/entry",
                new { requestId = Guid.NewGuid().ToString("N"), licensePlate, vehicleType }).ConfigureAwait(false);
            await SyncAfterWriteAsync().ConfigureAwait(false);
            return data.GetProperty("slot").GetString() ?? throw new InvalidOperationException("Server không trả về vị trí đỗ.");
        }

        /// <summary>
        /// Tìm xe đang gửi. Phí lấy từ server chứ không tự tính ở đây, nên luôn đúng bảng giá hiện hành và vé tháng.
        /// </summary>
        public static async Task<ParkedVehicle?> FindParkedAsync(string licensePlate)
        {
            var data = await CallAsync(HttpMethod.Get, "/api/traffic").ConfigureAwait(false);
            DateTime Time(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            foreach (var s in data.GetProperty("slots").EnumerateArray())
                if (s.GetProperty("state").GetString() == "occupied" && s.GetProperty("license_plate").GetString() == licensePlate)
                    return new ParkedVehicle(s.GetProperty("session_id").GetInt32(), licensePlate, s.GetProperty("vehicle_type").GetString()!, s.GetProperty("slot").GetString()!,
                        Time(s.GetProperty("entry_time").GetString()!), Time(data.GetProperty("time").GetString()!), s.GetProperty("fee_now").GetDecimal(), s.GetProperty("has_pass").GetBoolean());
            return null;
        }

        public static async Task<ExitReceipt> ExitAsync(string licensePlate, int sessionId)
        {
            var data = await CallAsync(HttpMethod.Post, "/api/parking/exit",
                new { requestId = Guid.NewGuid().ToString("N"), licensePlate, sessionId }).ConfigureAwait(false);
            await SyncAfterWriteAsync().ConfigureAwait(false);
            return new ExitReceipt(data.GetProperty("fee").GetDecimal(), data.GetProperty("paymentStatus").GetString() == "Paid");
        }

        public static async Task ConfirmAsync(int paymentId)
        {
            await CallAsync(HttpMethod.Post, $"/api/payments/{paymentId}/confirm", new { }).ConfigureAwait(false);
            await SyncAfterWriteAsync().ConfigureAwait(false);
        }

        // =====================================================
        // CA LÀM VIỆC, GIỮ CHỖ, VÉ QR
        // =====================================================

        private static ShiftInfo ReadShift(JsonElement s)
        {
            long Number(string name) => s.GetProperty(name).GetInt64();
            string Text(string name) => s.GetProperty(name).GetString() ?? "";
            DateTime? Time(string name) => s.GetProperty(name).GetString() is { } t ? DateTime.Parse(t, System.Globalization.CultureInfo.InvariantCulture) : null;
            long? Optional(string name) => s.GetProperty(name).ValueKind == JsonValueKind.Null ? null : Number(name);
            return new ShiftInfo(Number("id"), Text("full_name"), Text("status"), Time("opened_at")!.Value, Time("closed_at"), Number("opening_cash"),
                Number("bills"), Number("bill_total"), Number("passes"), Number("pass_total"), Number("expected_cash"), Optional("counted_cash"), Optional("difference"), Text("note"), Text("review_note"));
        }

        public static async Task<(ShiftInfo? Current, List<ShiftInfo> List)> ShiftsAsync()
        {
            var data = await CallAsync(HttpMethod.Get, "/api/shifts").ConfigureAwait(false);
            var current = data.GetProperty("current");
            return (current.ValueKind == JsonValueKind.Null ? null : ReadShift(current), data.GetProperty("list").EnumerateArray().Select(ReadShift).ToList());
        }

        public static Task OpenShiftAsync(long openingCash) => CallAsync(HttpMethod.Post, "/api/shifts/open", new { opening_cash = openingCash });

        public static Task CloseShiftAsync(long countedCash, string note) => CallAsync(HttpMethod.Post, "/api/shifts/close", new { counted_cash = countedCash, note });

        /// <summary>Trạng thái mọi ô, đúng theo server: có xe, giữ chỗ, vật cản hoặc trống.</summary>
        public static async Task<List<SlotView>> SlotsAsync()
        {
            var data = await CallAsync(HttpMethod.Get, "/api/traffic").ConfigureAwait(false);
            return [.. data.GetProperty("slots").EnumerateArray().Select(s =>
            {
                string? Text(string name) => s.GetProperty(name).GetString();
                DateTime? Time(string name) => Text(name) is { } t ? DateTime.Parse(t, System.Globalization.CultureInfo.InvariantCulture) : null;
                string state = Text("state")!;
                return new SlotView(Text("slot")!, Text("vehicle_type")!, state, state == "reserved" ? Text("reserved_plate") : Text("license_plate"),
                    state == "occupied" ? s.GetProperty("session_id").GetInt32() : 0, Time("entry_time"), Time("reserved_until"));
            })];
        }

        public static async Task<(string Url, bool Reachable, string[] Rows)> TicketAsync(int sessionId)
        {
            var data = await CallAsync(HttpMethod.Get, $"/api/sessions/{sessionId}/ticket").ConfigureAwait(false);
            return (data.GetProperty("url").GetString()!, data.GetProperty("reachable").GetBoolean(), data.GetProperty("qr").EnumerateArray().Select(r => r.GetString()!).ToArray());
        }

        // =====================================================
        // USERS
        // =====================================================

        public static async Task<User> LoginAsync(string username, string password)
        {
            var data = await CallAsync(HttpMethod.Post, "/api/auth/login", new { username, password }).ConfigureAwait(false);
            _session = data.GetProperty("session").GetString();
            await SyncAfterWriteAsync().ConfigureAwait(false); // Sau khi đăng nhập server mới gửi danh sách tài khoản.
            var user = data.GetProperty("user");
            return new User
            {
                ID = user.GetProperty("id").GetInt32(),
                Username = user.GetProperty("username").GetString() ?? "",
                FullName = user.GetProperty("fullName").GetString() ?? "",
                Role = Enum.Parse<UserRole>(user.GetProperty("role").GetString() ?? "Staff"),
                IsActive = user.GetProperty("isActive").GetBoolean()
            };
        }

        public static async Task CreateUserAsync(string username, string password, string fullName, UserRole role)
        {
            await CallAsync(HttpMethod.Post, "/api/users", new { username, password, fullName, role = role.ToString() }).ConfigureAwait(false);
            await SyncAfterWriteAsync().ConfigureAwait(false);
        }

        public static async Task SetUserActiveAsync(int userId, bool isActive)
        {
            await CallAsync(HttpMethod.Post, $"/api/users/{userId}/active", new { isActive }).ConfigureAwait(false);
            await SyncAfterWriteAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Giao dịch đã được server ghi nhận. Nếu chỉ bước đồng bộ bị lỗi thì không được báo thất bại,
        /// vì người dùng sẽ gửi lại giao dịch lần nữa.
        /// </summary>
        private static async Task SyncAfterWriteAsync()
        {
            try
            {
                await SyncAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[SYNC] " + ex.Message);
            }
        }
    }
}
