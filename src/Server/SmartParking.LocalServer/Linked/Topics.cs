using System.Text.RegularExpressions;

namespace SmartParking.LocalServer.Linked;

/// <summary>Danh sách topic MQTT. Trùng với hằng số trong DesktopApp và IoT Simulator.</summary>
public static partial class Topics
{
    public const string Root = "smartparking";
    public const string EntryRequest = Root + "/gate/entry/request", EntryResult = Root + "/gate/entry/result";
    public const string ExitRequest = Root + "/gate/exit/request", ExitResult = Root + "/gate/exit/result";
    public const string SystemStatus = Root + "/system/status", SystemAck = Root + "/system/ack";
    public const string DataChanged = Root + "/system/data/changed", ServerStatus = Root + "/server/status";

    [GeneratedRegex("^smartparking/slots/([AB]0[1-4])/status$")] public static partial Regex SlotStatus();

    /// <summary>Client chỉ được phát request, trạng thái và cảm biến; result do server phát.</summary>
    public static bool ClientMayPublish(string topic) =>
        topic is EntryRequest or ExitRequest or SystemStatus || SlotStatus().IsMatch(topic);
}
