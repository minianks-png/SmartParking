using System.Text;

namespace SmartParking.LocalServer.Mqtt;

/// <summary>Mã hóa / giải mã gói tin MQTT 3.1.1 dùng chung cho broker và client.</summary>
public static class MqttPacket
{
    public const int MaxSize = 65536;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] Text(string value) => Text(Encoding.UTF8.GetBytes(value));

    public static byte[] Text(byte[] value)
    {
        if (value.Length > ushort.MaxValue) throw new InvalidDataException("Chuỗi MQTT quá dài.");
        return [(byte)(value.Length >> 8), (byte)value.Length, .. value];
    }

    public static byte[] ReadBytes(byte[] body, ref int position)
    {
        if (position + 2 > body.Length) throw new InvalidDataException("Chuỗi MQTT bị thiếu.");
        int length = body[position] << 8 | body[position + 1];
        position += 2;
        if (position + length > body.Length) throw new InvalidDataException("Chuỗi MQTT bị thiếu.");
        position += length;
        return body[(position - length)..position];
    }

    public static string ReadText(byte[] body, ref int position)
    {
        try { return StrictUtf8.GetString(ReadBytes(body, ref position)); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Chuỗi MQTT không phải UTF-8.", ex); }
    }

    public static byte[] Build(int header, params byte[][] parts)
    {
        int length = parts.Sum(p => p.Length);
        var packet = new List<byte>(length + 5) { (byte)header };
        int remaining = length;
        do
        {
            int digit = remaining % 128;
            remaining /= 128;
            packet.Add((byte)(remaining > 0 ? digit | 128 : digit));
        } while (remaining > 0);
        foreach (var part in parts) packet.AddRange(part);
        return packet.ToArray();
    }

    public static (int Header, byte[] Body) Read(Stream stream)
    {
        int header = ReadByte(stream), length = 0, multiplier = 1;
        for (int i = 0; ; i++)
        {
            if (i == 4) throw new InvalidDataException("Độ dài gói MQTT không hợp lệ.");
            int digit = ReadByte(stream);
            length += (digit & 127) * multiplier;
            multiplier *= 128;
            if ((digit & 128) == 0) break;
        }
        if (length > MaxSize) throw new InvalidDataException("Gói MQTT quá lớn.");
        var body = new byte[length];
        stream.ReadExactly(body);
        return (header, body);
    }

    private static int ReadByte(Stream stream)
    {
        int value = stream.ReadByte();
        return value >= 0 ? value : throw new EndOfStreamException();
    }

    public static bool Matches(string filter, string topic)
    {
        if (topic.StartsWith('$') && !filter.StartsWith('$')) return false;
        string[] f = filter.Split('/'), t = topic.Split('/');
        for (int i = 0; i < f.Length; i++)
        {
            if (f[i] == "#") return i == f.Length - 1;
            if (i >= t.Length || (f[i] != "+" && f[i] != t[i])) return false;
        }
        return f.Length == t.Length;
    }

    public static bool ValidFilter(string filter)
    {
        var parts = filter.Split('/');
        return filter != "" && parts.Select((p, i) =>
            (!p.Contains('#') || (p == "#" && i == parts.Length - 1)) && (!p.Contains('+') || p == "+")).All(ok => ok);
    }
}
