using System.Net;
using SmartParking.LocalServer.Mqtt;

namespace SmartParking.LocalServer.Core;

public sealed record ServerOptions
{
    public const string Version = "9.0";
    public required string Folder { get; init; }
    public required string Database { get; init; }
    public required AccessConfig Access { get; init; }
    public int HttpPort { get; init; } = 8080;
    public int MqttPort { get; init; } = 1883;
    public IPAddress HttpAddress { get; init; } = IPAddress.Loopback;
    public IPAddress MqttAddress { get; init; } = IPAddress.Loopback;

    /// <summary>
    /// Folder chứa Database/*.sql và public; Data chứa file SQLite. Khi chạy từ mã nguồn, dữ liệu luôn nằm ở
    /// thư mục data cạnh SmartParking.slnx, không phụ thuộc Debug/Release.
    /// </summary>
    public static (string Folder, string Data) FindFolders()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (DirectoryInfo? d = new(start); d != null; d = d.Parent)
            {
                var project = Path.Combine(d.FullName, "src", "Server", "SmartParking.LocalServer");
                if (File.Exists(Path.Combine(d.FullName, "SmartParking.slnx")) && Directory.Exists(project))
                    return (project, Path.Combine(d.FullName, "data"));
            }
        return (AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "data"));
    }
}
