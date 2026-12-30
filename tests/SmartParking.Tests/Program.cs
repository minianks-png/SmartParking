using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.Data.Sqlite;
using SmartParking.LocalServer.Core;

// Chạy tất cả:       dotnet run --project tests/SmartParking.Tests
// Chạy một phần:     dotnet run --project tests/SmartParking.Tests -- Money "vé QR"
Console.OutputEncoding = Encoding.UTF8;
Log.Quiet = true;

var tests = (from type in Assembly.GetExecutingAssembly().GetTypes()
             from method in type.GetMethods(BindingFlags.Public | BindingFlags.Static)
             let scenario = method.GetCustomAttribute<ScenarioAttribute>()
             where scenario != null
             let name = $"{type.Name.Replace("Tests", "")}: {scenario.Name}"
             where args.Length == 0 || args.Any(a => name.Contains(a, StringComparison.OrdinalIgnoreCase) || method.Name.Contains(a, StringComparison.OrdinalIgnoreCase))
             orderby type.Name, method.MetadataToken
             select (name, method)).ToList();
if (tests.Count == 0) { Console.WriteLine("Không có kịch bản nào khớp: " + string.Join(", ", args)); return 1; }

int failed = 0;
foreach (var (name, method) in tests)
{
    var watch = Stopwatch.StartNew();
    try { await (Task)method.Invoke(null, null)!; Console.WriteLine($"PASS {name} ({watch.ElapsedMilliseconds} ms)"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}\n     {ex}"); }
}
SqliteConnection.ClearAllPools();
try { Directory.Delete(TestEnvironment.Temp, true); } catch (IOException) { }
Console.WriteLine(failed == 0 ? $"\nTẤT CẢ {tests.Count} KỊCH BẢN ĐẠT" : $"\n{failed}/{tests.Count} KỊCH BẢN LỖI");
return failed == 0 ? 0 : 1;
