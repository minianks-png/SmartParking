using Microsoft.Data.Sqlite;
using SmartParking.Application.Interfaces;
using SmartParking.Domain.DomainModels;
using SmartParking.Domain.Enums;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Cho phép server dùng lại UserService (băm PBKDF2, kiểm tra mật khẩu) của tầng Application.</summary>
public sealed class SqliteUserRepository(SqliteConnection c) : IUserRepository
{
    public void Add(User u) => u.ID = (int)c.Insert(
        "INSERT INTO Users(Username,PasswordHash,FullName,Role,IsActive) VALUES($1,$2,$3,$4,$5)",
        u.Username, u.PasswordHash, u.FullName, (int)u.Role, u.IsActive ? 1 : 0);

    public void Update(User u) => c.Run(
        "UPDATE Users SET Username=$1,PasswordHash=$2,FullName=$3,Role=$4,IsActive=$5 WHERE ID=$6",
        u.Username, u.PasswordHash, u.FullName, (int)u.Role, u.IsActive ? 1 : 0, u.ID);

    public List<User> GetAll() => c.Rows("SELECT * FROM Users ORDER BY ID").Select(Map).ToList();
    public User? GetById(int id) => c.First("SELECT * FROM Users WHERE ID=$1", id) is { } r ? Map(r) : null;
    public User? GetByUsername(string name) => c.First("SELECT * FROM Users WHERE Username=$1 COLLATE NOCASE", name) is { } r ? Map(r) : null;

    private static User Map(Row r) => new()
    {
        ID = (int)r.Long("ID"), Username = r.Text("Username")!, PasswordHash = r.Text("PasswordHash")!, FullName = r.Text("FullName")!,
        Role = (UserRole)r.Long("Role"), IsActive = r.Long("IsActive") == 1
    };
}
