using System.Net;
using System.Net.Sockets;
using System.Text;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Linked;
using SmartParking.LocalServer.Tools;

const string Help = """
    SmartParking.LocalServer - server local bang C# (HTTP + MQTT + SQLite)

    Chay server:
      (khong tham so)          Che do linked, chi may nay (127.0.0.1)
      --lan                    Cho phep may khac trong mang LAN ket noi
      --port N --mqtt-port N   Doi cong (mac dinh 8080 / 1883)
      --db FILE                Doi file SQLite
      --debug

    Cong cu:
      check | simulate [--demo] | import NGUON
      pub TOPIC NOI_DUNG [--retain] | sub TOPIC...
    """;

Console.OutputEncoding = Encoding.UTF8;
var (folder, data) = ServerOptions.FindFolders();
static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v.Trim() : fallback;

try
{
    switch (args)
    {
        case ["--help" or "-h" or "help", ..]: Console.WriteLine(Help); return 0;
        case ["check"]: return await ConsoleTools.Check();
        case ["simulate", .. var rest]: return ConsoleTools.Simulate(rest.Contains("--demo"));
        case ["pub", var topic, var payload, .. var rest]: return ConsoleTools.Publish(topic, payload, rest.Contains("--retain"));
        case ["sub", _, ..]: return ConsoleTools.Subscribe(args[1..]);
        case ["import", var source]:
            Console.WriteLine("PASS: " + DatabaseImport.Run(source.Trim('"', ' '), Env("SP_WPF_DB", Path.Combine(data, "shared.sqlite3"))));
            return 0;
        case [var first, ..] when !first.StartsWith('-'): Console.WriteLine(Help); return 2;
    }
}
catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or UnauthorizedAccessException)
{
    Console.WriteLine("FAIL: " + ex.Message);
    return 1;
}

// ---------------------------------------------------------------- Chạy server

bool lan = false;
string? database = null, http = null, mqtt = null;
for (int i = 0; i < args.Length; i++)
{
    string Next() => ++i < args.Length ? args[i] : "";
    switch (args[i])
    {
        case "--lan": lan = true; break;
        case "--debug": Log.Verbose = true; break;
        case "--db": database = Next(); break;
        case "--port": http = Next(); break;
        case "--mqtt-port": mqtt = Next(); break;
        default: Console.WriteLine($"Tham số không hợp lệ: {args[i]}\n\n{Help}"); return 2;
    }
}
if (!ushort.TryParse(http ?? Env("SP_HTTP_PORT", "8080"), out ushort httpPort) ||
    !ushort.TryParse(mqtt ?? Env("SP_MQTT_PORT", "1883"), out ushort mqttPort))
{
    Console.WriteLine("Cổng phải là số từ 0 đến 65535.");
    return 2;
}

var address = lan ? IPAddress.Any : IPAddress.Loopback;
var options = new ServerOptions
{
    Folder = folder, HttpPort = httpPort, MqttPort = mqttPort, HttpAddress = address, MqttAddress = address,
    Access = AccessConfig.FromEnvironment(lan, data),
    Database = !string.IsNullOrEmpty(database) ? database : Env("SP_WPF_DB", Path.Combine(data, "shared.sqlite3"))
};

LinkedServer server;
try
{
    server = new LinkedServer(options);
    await server.StartAsync();
}
catch (Exception ex) when (ex is IOException or SocketException)
{
    Console.WriteLine($"Không mở được cổng {httpPort} hoặc {mqttPort}: {ex.Message}");
    Console.WriteLine("Hãy đóng cửa sổ server cũ, hoặc đổi cổng bằng SP_HTTP_PORT / SP_MQTT_PORT.");
    return 1;
}

await using (server)
using (new DailyBackup(server.DatabasePath))
{
    Console.WriteLine($"SmartParking {ServerOptions.Version} | C# / .NET {Environment.Version}");
    Console.WriteLine($"  Máy này : http://127.0.0.1:{server.HttpPort}   MQTT 127.0.0.1:{server.Broker.EndPoint.Port}");
    Console.WriteLine($"  Database: {server.DatabasePath}");
    if (lan)
    {
        Console.WriteLine();
        Console.WriteLine("  MÁY KHÁC: chạy 3_MAY_KHAC_KET_NOI.bat và nhập");
        foreach (var ip in AccessConfig.LanAddresses()) Console.WriteLine($"    Địa chỉ server : {ip}   (web: http://{ip}:{server.HttpPort})");
        Console.WriteLine($"    Mã kết nối     : {options.Access.PairingKey ?? "(SP_API_TOKEN / SP_MQTT_PASSWORD đã đặt)"}");
    }
    Console.WriteLine("Nhấn Ctrl+C để dừng.");

    var stop = new TaskCompletionSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.TrySetResult(); };
    using var terminate = System.Runtime.InteropServices.PosixSignalRegistration.Create(
        System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; stop.TrySetResult(); });
    await stop.Task;
}
return 0;
