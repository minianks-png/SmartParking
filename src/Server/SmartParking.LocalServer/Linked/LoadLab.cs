using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;
using SmartParking.LocalServer.Mqtt;

namespace SmartParking.LocalServer.Linked;

/// <summary>
/// Sân kiểm thử tải. Mỗi lần chạy dựng một broker, một bộ nghiệp vụ và một database tạm riêng,
/// rồi cho nhiều thiết bị MQTT thật gửi yêu cầu cùng lúc. Code xử lý đúng là code đang phục vụ bãi xe.
/// </summary>
public sealed class LoadLab(string schemaFile)
{
    private readonly Lock _running = new();

    private sealed record Shot(string Plate, string Kind, string RequestId, JsonObject? Result, double At, double Latency);

    public object Run(JsonObject options)
    {
        string scenario = options.Str("scenario") ?? "";
        int cars = options["cars"] is JsonValue v && v.TryGetValue(out int n) ? n : 30;
        if (cars is < 2 or > 60) throw new ApiException("Số xe phải từ 2 đến 60");
        if (scenario is not ("rush" or "duplicate" or "sensor" or "reconnect")) throw new ApiException("Kịch bản không hợp lệ");
        if (!_running.TryEnter()) throw new ApiException("Đang có một lượt kiểm thử khác, chờ vài giây rồi chạy lại.", 409);

        string folder = Directory.CreateTempSubdirectory("smartparking-lab-").FullName, path = Path.Combine(folder, "lab.sqlite3");
        try
        {
            var db = new LinkedDatabase(path, schemaFile);
            var service = new LinkedService(db);
            using var broker = new MqttBroker(IPAddress.Loopback, 0, service.OnMessage, Topics.ClientMayPublish, new AccessConfig("", "", "", false, null));
            service.Broker = broker;
            broker.Start();

            var watch = Stopwatch.StartNew();
            var shots = scenario switch
            {
                "duplicate" => Fire(broker, watch, Enumerable.Range(0, cars).Select(_ => ("30A-11111", "Car", "lab-cung-mot-ma"))),
                "sensor" => Sensor(broker, watch, path, cars),
                "reconnect" => Reconnect(broker, watch, Cars(cars)),
                _ => Fire(broker, watch, Cars(cars))
            };
            return Report(scenario, shots, path, db);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            throw new ApiException("Lượt kiểm thử bị dừng: " + ex.Message, 504);
        }
        finally
        {
            _running.Exit();
            // Chỉ xóa đúng thư mục tạm vừa tạo.
            SqliteConnection.ClearAllPools();
            Sql.Forget(path);
            try { Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Debug(ex.Message); }
        }
    }

    private static IEnumerable<(string, string, string)> Cars(int count) => Enumerable.Range(0, count)
        .Select(i => ($"{(i % 2 == 0 ? "30A" : "29B1")}-{10001 + i * 137}", i % 2 == 0 ? "Car" : "Motorcycle", "lab-" + i));

    /// <summary>Mỗi yêu cầu do một client MQTT riêng gửi; tất cả chờ ở vạch xuất phát rồi bắn cùng lúc.</summary>
    private static List<Shot> Fire(MqttBroker broker, Stopwatch watch, IEnumerable<(string Plate, string Kind, string Id)> requests, bool dropFirst = false)
    {
        var list = requests.ToList();
        var shots = new Shot[list.Count];
        var errors = new Exception?[list.Count];
        using var start = new Barrier(list.Count);
        var threads = list.Select((r, i) => new Thread(() =>
        {
            MqttLabClient? device = null;
            try
            {
                try { device = Connect(broker, "a" + i); }
                finally { start.SignalAndWait(TimeSpan.FromSeconds(10)); }
                string body = Json.Text(new { requestId = r.Id, licensePlate = r.Plate, vehicleType = r.Kind });
                double sent = watch.Elapsed.TotalMilliseconds;
                device.Publish(Topics.EntryRequest, body, qos: 1);
                if (dropFirst)
                {
                    // Rớt mạng ngay sau khi gửi: thiết bị không biết server đã nhận hay chưa nên phải gửi lại.
                    device.Abort();
                    device.Dispose();
                    Thread.Sleep(60);
                    device = Connect(broker, "b" + i);
                    device.Publish(Topics.EntryRequest, body, qos: 1);
                }
                var result = WaitResult(device, r.Id);
                double done = watch.Elapsed.TotalMilliseconds;
                shots[i] = new Shot(r.Plate, r.Kind, r.Id, result, done, done - sent);
            }
            catch (Exception ex) { errors[i] = ex; }
            finally { device?.Dispose(); }
        }) { IsBackground = true, Name = "lab-device" }).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        for (int i = 0; i < shots.Length; i++)
            shots[i] ??= new Shot(list[i].Plate, list[i].Kind, list[i].Id, null, watch.Elapsed.TotalMilliseconds, 0);
        foreach (var error in errors) if (error != null) Log.Debug("Lab: " + error.Message);
        return [.. shots];
    }

    private static MqttLabClient Connect(MqttBroker broker, string name)
    {
        var device = new MqttLabClient("127.0.0.1", broker.EndPoint.Port, "lab-" + name);
        device.Subscribe(1, Topics.EntryResult);
        return device;
    }

    private static JsonObject WaitResult(MqttLabClient device, string id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
            if (Json.TryObject(device.Expect(Topics.EntryResult, Math.Max(.05, (deadline - DateTime.UtcNow).TotalSeconds))) is { } result && result.Str("requestId") == id) return result;
    }

    private static List<Shot> Reconnect(MqttBroker broker, Stopwatch watch, IEnumerable<(string, string, string)> cars) => Fire(broker, watch, cars, dropFirst: true);

    /// <summary>Cảm biến B02 báo có vật cản rồi im lặng 5 phút; sau đó xe mới ùa vào.</summary>
    private static List<Shot> Sensor(MqttBroker broker, Stopwatch watch, string path, int cars)
    {
        using (var device = new MqttLabClient("127.0.0.1", broker.EndPoint.Port, "lab-sensor"))
        {
            device.Subscribe(1, Topics.SystemAck);
            device.Publish($"{Topics.Root}/slots/B02/status", "occupied", qos: 1);
            device.Expect(Topics.SystemAck, 5);
        }
        using (var c = Sql.Open(path)) c.Run("UPDATE LinkedSensors SET UpdatedAt=$1", Clock.Stamp(-300));
        return Fire(broker, watch, Cars(cars));
    }

    private static object Report(string scenario, List<Shot> shots, string path, LinkedDatabase db)
    {
        using var c = Sql.Open(path);
        long Count(string sql) => (long)c.Scalar(sql)!;
        long active = Count("SELECT COUNT(*) FROM ParkingSessions WHERE ExitTime IS NULL");
        long doubled = Count("SELECT COUNT(*) FROM (SELECT ParkingSlotID FROM ParkingSessions WHERE ExitTime IS NULL GROUP BY 1 HAVING COUNT(*)>1)");
        long onB02 = Count("SELECT COUNT(*) FROM ParkingSessions p JOIN ParkingSlots s ON s.ID=p.ParkingSlotID WHERE s.SlotNumber='B02'");
        var accepted = shots.Where(s => s.Result?.Bool("success") == true).ToList();
        int unanswered = shots.Count(s => s.Result == null), cars = shots.Count(s => s.Kind == "Car"), bikes = shots.Count - cars;
        var latency = shots.Where(s => s.Result != null).Select(s => s.Latency).Order().ToList();
        double At(double p) => latency.Count == 0 ? 0 : Math.Round(latency[(int)Math.Ceiling(p * latency.Count) - 1], 1);

        var checks = new List<object>();
        void Check(string text, bool pass) => checks.Add(new { text, pass });
        Check("Không ô nào bị cấp cho hai xe", doubled == 0);
        Check("Mọi yêu cầu đều có trả lời", unanswered == 0);
        switch (scenario)
        {
            case "duplicate":
                Check($"{shots.Count} lần gửi chỉ tạo đúng 1 lượt gửi xe", active == 1);
                Check("Mọi lần gửi nhận cùng một kết quả", shots.Select(s => s.Result == null ? "" : Json.Text(s.Result)).Distinct().Count() == 1);
                break;
            case "sensor":
                Check("Ô B02 không được cấp dù cảm biến đã im lặng 5 phút", onB02 == 0);
                Check($"Ô tô chỉ dùng 3 ô còn lại, xe máy dùng tối đa 4 ô", active == Math.Min(3, cars) + Math.Min(4, bikes));
                break;
            case "reconnect":
                Check("Gửi lại sau khi rớt mạng không tạo lượt trùng", active == Math.Min(4, cars) + Math.Min(4, bikes));
                break;
            default:
                Check($"Cấp vừa đủ {Math.Min(4, cars) + Math.Min(4, bikes)} ô, không thiếu không thừa", active == Math.Min(4, cars) + Math.Min(4, bikes));
                break;
        }
        return new
        {
            scenario, total = shots.Count, accepted = accepted.Count, rejected = shots.Count - accepted.Count - unanswered, unanswered,
            double_booked = doubled, sessions = active, wall_ms = shots.Count == 0 ? 0 : Math.Round(shots.Max(s => s.At) - shots.Min(s => s.At - s.Latency), 1),
            latency_ms = new { median = At(.5), p95 = At(.95), max = At(1) }, checks, passed = checks.All(x => (bool)x.GetType().GetProperty("pass")!.GetValue(x)!),
            slots = ((List<Row>)db.Dashboard()["slots"]!).Select(s => new { slot = s["slot"], vehicle_type = s["vehicle_type"], state = scenario == "sensor" && s.Text("slot") == "B02" ? "blocked" : "free", license_plate = (string?)null }),
            shots = shots.OrderBy(s => s.At).Select((s, i) => new
            {
                id = i + 1, direction = "entry", success = s.Result?.Bool("success") ?? false, answered = s.Result != null, license_plate = s.Plate, vehicle_type = s.Kind,
                slot = s.Result?.Str("slot"), message = s.Result?.Str("message") ?? "Không có trả lời", latency_ms = Math.Round(s.Latency, 1)
            })
        };
    }
}
