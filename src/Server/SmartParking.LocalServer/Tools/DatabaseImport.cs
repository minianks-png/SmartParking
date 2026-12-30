using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Tools;

/// <summary>Sao chép database Linked cũ; chỉ đọc nguồn và không bao giờ ghi đè đích.</summary>
public static class DatabaseImport
{
    private static readonly string[] Required = ["ParkingAreas", "ParkingSlots", "Vehicles", "ParkingSessions", "Payments", "Users"];

    public static string Run(string source, string destination)
    {
        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);
        if (Directory.Exists(source)) source = new[] { Path.Combine(source, "data"), Path.Combine(source, "SmartParking.LocalServer", "data") }
            .Select(d => Path.Combine(d, "shared.sqlite3")).FirstOrDefault(File.Exists) ?? source;
        if (!File.Exists(source)) throw new FileNotFoundException("Không tìm thấy database nguồn: " + source);
        if (source == destination || File.Exists(destination)) throw new IOException("Database đích đã tồn tại; không ghi đè dữ liệu.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var old = new SqliteConnection($"Data Source={source};Mode=ReadOnly;Pooling=False"))
            using (var copy = new SqliteConnection($"Data Source={temporary};Pooling=False"))
            {
                old.Open();
                copy.Open();
                var tables = old.Rows("SELECT name FROM sqlite_master WHERE type='table'").Select(r => r.Text("name")).ToHashSet();
                if (!Required.All(tables.Contains)) throw new InvalidDataException("Đây không phải database Linked tương thích.");
                old.BackupDatabase(copy);
                if (copy.Scalar("PRAGMA integrity_check") as string != "ok") throw new InvalidDataException("Database nguồn bị lỗi.");
            }
            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally { File.Delete(temporary); }
    }
}
