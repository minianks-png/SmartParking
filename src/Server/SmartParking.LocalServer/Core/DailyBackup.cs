namespace SmartParking.LocalServer.Core;

/// <summary>Mỗi ngày giữ một bản sao database trong data/backups, tối đa 7 bản gần nhất.</summary>
public sealed class DailyBackup : IDisposable
{
    private const int Keep = 7;
    private readonly Timer _timer;

    public DailyBackup(string database) =>
        _timer = new Timer(_ => Run(database), null, TimeSpan.FromSeconds(10), TimeSpan.FromHours(1));

    public static string? Run(string database)
    {
        try
        {
            string folder = Path.Combine(Path.GetDirectoryName(database)!, "backups"), name = Path.GetFileNameWithoutExtension(database);
            string file = Path.Combine(folder, $"{name}-{Clock.Stamp()[..10]}.sqlite3");
            if (File.Exists(file)) return null;
            Directory.CreateDirectory(folder);
            string temporary = file + ".tmp";
            File.Delete(temporary);
            // VACUUM INTO chép nhất quán ngay cả khi server đang ghi.
            using (var c = Sql.Open(database)) c.Run("VACUUM INTO $1", temporary);
            File.Move(temporary, file);
            foreach (var old in Directory.GetFiles(folder, name + "-????-??-??.sqlite3").OrderDescending().Skip(Keep)) File.Delete(old);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Warn("Chưa sao lưu được database: " + ex.Message);
            return null;
        }
    }

    public void Dispose() => _timer.Dispose();
}
