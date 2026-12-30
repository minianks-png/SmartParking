using System;
using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace SmartParking.Infrastructure.Data
{
    /// <summary>Mốc ID bắt đầu tải lại; 0 là tải tất cả.</summary>
    public readonly record struct SyncPoint(long Vehicles, long Sessions, long Payments);

    /// <summary>
    /// Khi DesktopApp chạy trên máy khác, nó không mở được file SQLite của server.
    /// App giữ một bản sao chỉ để hiển thị; mọi thao tác ghi đều đi qua REST API của server.
    /// </summary>
    public static class RemoteReplica
    {
        private static readonly (string Table, string[] Columns)[] Tables =
        {
            ("ParkingAreas", new[] { "ID", "AreaName", "Description", "IsActive" }),
            ("ParkingSlots", new[] { "ID", "SlotNumber", "Status", "ParkingAreaID", "VehicleType" }),
            ("Vehicles", new[] { "ID", "LicensePlate", "VehicleType" }),
            ("ParkingSessions", new[] { "ID", "VehicleID", "ParkingSlotID", "EntryTime", "ExitTime", "Fee", "Status" }),
            ("Payments", new[] { "ID", "ParkingSessionID", "Amount", "PaymentTime", "Status" }),
            // Server không gửi mã băm mật khẩu; đăng nhập được kiểm tra tại server.
            ("Users", new[] { "ID", "Username", "FullName", "Role", "IsActive" })
        };

        public static void CreateIfMissing()
        {
            using var db = new SmartParkingDbContext();
            db.InitializeLocalDatabase();
        }

        /// <summary>
        /// Dòng cũ nhất còn có thể thay đổi ở mỗi bảng lớn. Phiên đã đóng, hóa đơn đã xử lý và hồ sơ xe không đổi nữa,
        /// nên chỉ cần tải lại từ các mốc này thay vì chép lại cả bảng.
        /// </summary>
        public static SyncPoint Next()
        {
            using var db = new SmartParkingDbContext();
            db.Database.OpenConnection();
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT (SELECT COALESCE(MAX(ID),0)+1 FROM Vehicles),
                    COALESCE((SELECT MIN(ID) FROM ParkingSessions WHERE ExitTime IS NULL),(SELECT COALESCE(MAX(ID),0)+1 FROM ParkingSessions)),
                    COALESCE((SELECT MIN(ID) FROM Payments WHERE Status=0),(SELECT COALESCE(MAX(ID),0)+1 FROM Payments))
                """;
            using var reader = command.ExecuteReader();
            reader.Read();
            return new SyncPoint(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }

        /// <summary>
        /// Cập nhật bản sao trong một transaction, màn hình đang đọc không thấy dữ liệu dở dang.
        /// Trả false nếu số dòng không khớp server (ví dụ server vừa đổi database), khi đó cần tải lại từ đầu.
        /// </summary>
        public static bool Apply(JsonElement snapshot, SyncPoint from)
        {
            using var db = new SmartParkingDbContext();
            db.Database.OpenConnection();
            var connection = (SqliteConnection)db.Database.GetDbConnection();

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA foreign_keys=OFF;";
                pragma.ExecuteNonQuery();
            }

            try
            {
                using var transaction = connection.BeginTransaction();

                foreach (var (table, columns) in Tables)
                {
                    // Server không gửi danh sách tài khoản khi chưa đăng nhập: giữ nguyên phần đang có.
                    if (snapshot.GetProperty(table).ValueKind == JsonValueKind.Null) continue;

                    long first = table switch { "Vehicles" => from.Vehicles, "ParkingSessions" => from.Sessions, "Payments" => from.Payments, _ => 0 };
                    using var clear = connection.CreateCommand();
                    clear.CommandText = $"DELETE FROM {table} WHERE ID >= {first};";
                    clear.ExecuteNonQuery();

                    bool users = table == "Users";
                    using var insert = connection.CreateCommand();
                    insert.CommandText =
                        $"INSERT INTO {table}({string.Join(",", columns)}{(users ? ",PasswordHash" : "")}) " +
                        $"VALUES({string.Join(",", Array.ConvertAll(columns, c => "$" + c))}{(users ? ",''" : "")});";
                    foreach (var column in columns)
                        insert.Parameters.Add(new SqliteParameter { ParameterName = "$" + column });

                    foreach (var row in snapshot.GetProperty(table).EnumerateArray())
                    {
                        for (int i = 0; i < columns.Length; i++)
                            insert.Parameters[i].Value = Value(row.GetProperty(columns[i]));
                        insert.ExecuteNonQuery();
                    }
                }

                foreach (var count in snapshot.GetProperty("Counts").EnumerateObject())
                {
                    using var check = connection.CreateCommand();
                    check.CommandText = $"SELECT COUNT(*) FROM {Array.Find(Tables, t => t.Table == count.Name).Table};";
                    if ((long)check.ExecuteScalar()! != count.Value.GetInt64()) return false;
                }

                transaction.Commit();
                return true;
            }
            finally
            {
                using var pragma = connection.CreateCommand();
                pragma.CommandText = "PRAGMA foreign_keys=ON;";
                pragma.ExecuteNonQuery();
            }
        }

        private static object Value(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Null => DBNull.Value,
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number when value.TryGetInt64(out long number) => number,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => 1L,
            JsonValueKind.False => 0L,
            _ => throw new InvalidOperationException("Dữ liệu đồng bộ không hợp lệ.")
        };
    }
}
