using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace SmartParking.LocalServer.Core;

/// <summary>Các hàm SQLite mỏng; tham số được đánh số $1, $2, ... để không bao giờ nối chuỗi SQL.</summary>
public static class Sql
{
    /// <param name="pooling">Đặt false khi sắp xóa hoặc đổi tên file: kết nối trong pool vẫn giữ file sau Dispose, và Windows không cho xóa.</param>
    public static SqliteConnection Open(string path, bool readOnly = false, bool pooling = true)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = pooling,
            DefaultTimeout = 5
        }.ToString());
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection c, string sql, object?[] args)
    {
        var command = c.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < args.Length; i++)
            command.Parameters.AddWithValue("$" + (i + 1), args[i] ?? DBNull.Value);
        return command;
    }

    public static int Run(this SqliteConnection c, string sql, params object?[] args)
    {
        using var command = Command(c, sql, args);
        return command.ExecuteNonQuery();
    }

    public static long Insert(this SqliteConnection c, string sql, params object?[] args)
    {
        c.Run(sql, args);
        return (long)c.Scalar("SELECT last_insert_rowid()")!;
    }

    public static object? Scalar(this SqliteConnection c, string sql, params object?[] args)
    {
        using var command = Command(c, sql, args);
        return command.ExecuteScalar() is var value && value is DBNull ? null : value;
    }

    public static bool Exists(this SqliteConnection c, string sql, params object?[] args) => c.Scalar(sql, args) != null;

    public static List<Row> Rows(this SqliteConnection c, string sql, params object?[] args)
    {
        using var command = Command(c, sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            var row = new Row();
            for (int i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    public static Row? First(this SqliteConnection c, string sql, params object?[] args) => c.Rows(sql, args).FirstOrDefault();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lock> Writers = new();

    /// <summary>Bỏ hàng đợi của database tạm đã xóa.</summary>
    public static void Forget(string path) => Writers.TryRemove(path, out _);

    /// <summary>
    /// Chạy một giao dịch ghi (BEGIN IMMEDIATE); tự rollback khi có lỗi. SQLite chỉ cho một người ghi tại một thời điểm,
    /// nên các luồng trong server xếp hàng ở đây thay vì để SQLite ngủ rồi thử lại, nhanh hơn nhiều khi có tranh chấp.
    /// </summary>
    public static T Write<T>(string path, Func<SqliteConnection, T> work)
    {
        lock (Writers.GetOrAdd(path, _ => new Lock()))
        {
            using var c = Open(path);
            using var transaction = c.BeginTransaction(deferred: false);
            var result = work(c);
            transaction.Commit();
            return result;
        }
    }
}

/// <summary>Một dòng dữ liệu, giữ nguyên thứ tự cột khi xuất JSON.</summary>
public sealed class Row : Dictionary<string, object?>
{
    public long Long(string name) => Convert.ToInt64(this[name]);
    public long? LongOrNull(string name) => this[name] is null ? null : Long(name);
    public string? Text(string name) => this[name]?.ToString();
}
