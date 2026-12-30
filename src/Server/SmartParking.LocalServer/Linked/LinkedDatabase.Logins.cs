using System.Security.Cryptography;
using System.Text;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

public sealed record LoginUser(int Id, string Username, bool IsAdmin);

/// <summary>
/// Phiên đăng nhập. Lưu trong database nên khởi động lại server không bị văng ra;
/// chỉ lưu mã băm của token để người đọc được file cũng không dùng lại được phiên.
/// </summary>
public sealed partial class LinkedDatabase
{
    private static string TokenHash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public string StartLogin(int userId, TimeSpan life)
    {
        string token = RandomNumberGenerator.GetHexString(48, lowercase: true);
        Sql.Write(FilePath, c =>
        {
            c.Run("DELETE FROM LinkedLogins WHERE ExpiresAt<$1", Clock.Stamp());
            return c.Run("INSERT INTO LinkedLogins VALUES($1,$2,$3)", TokenHash(token), userId, Clock.Stamp(life.TotalSeconds));
        });
        return token;
    }

    public LoginUser? FindLogin(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var row = Query("""
            SELECT u.ID,u.Username,u.Role FROM LinkedLogins l JOIN Users u ON u.ID=l.UserID
            WHERE l.TokenHash=$1 AND l.ExpiresAt>$2 AND u.IsActive=1
            """, TokenHash(token), Clock.Stamp()).FirstOrDefault();
        return row == null ? null : new((int)row.Long("ID"), row.Text("Username")!, row.Long("Role") == (long)UserRole.Admin);
    }

    public void EndLogin(string? token) =>
        Sql.Write(FilePath, c => c.Run("DELETE FROM LinkedLogins WHERE TokenHash=$1", TokenHash(token ?? "")));

    public void EndLoginsOf(int userId) => Sql.Write(FilePath, c => c.Run("DELETE FROM LinkedLogins WHERE UserID=$1", userId));
}
