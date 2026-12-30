using System.Text;

namespace SmartParking.LocalServer.Core;

/// <summary>Tạo mã QR (chế độ byte, mức sửa lỗi M, phiên bản 1 đến 10) theo ISO/IEC 18004, không cần thư viện ngoài.</summary>
public static class QrCode
{
    // Mức M: số byte sửa lỗi mỗi khối và số khối, theo phiên bản 1..10.
    private static readonly int[] EccPerBlock = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26], Blocks = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5];

    /// <summary>Trả về từng hàng của mã, "1" là ô đen.</summary>
    public static string[] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        for (int version = 1; version <= 10; version++)
        {
            int capacity = RawModules(version) / 8 - EccPerBlock[version - 1] * Blocks[version - 1], countBits = version < 10 ? 8 : 16;
            if (4 + countBits + data.Length * 8 <= capacity * 8) return Draw(version, Interleave(version, Pack(data, countBits, capacity)));
        }
        throw new ArgumentException("Nội dung quá dài cho mã QR.");
    }

    private static int RawModules(int v)
    {
        int result = (16 * v + 128) * v + 64;
        if (v >= 2) { int n = v / 7 + 2; result -= (25 * n - 10) * n - 55; if (v >= 7) result -= 36; }
        return result;
    }

    private static byte[] Pack(byte[] data, int countBits, int capacity)
    {
        var bits = new List<bool>();
        void Add(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) == 1); }
        Add(4, 4);
        Add(data.Length, countBits);
        foreach (var b in data) Add(b, 8);
        Add(0, Math.Min(4, capacity * 8 - bits.Count));
        Add(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < capacity * 8; pad ^= 0xEC ^ 0x11) Add(pad, 8);
        return [.. Enumerable.Range(0, capacity).Select(i => (byte)Enumerable.Range(0, 8).Aggregate(0, (n, j) => n << 1 | (bits[i * 8 + j] ? 1 : 0)))];
    }

    private static int Multiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (y >> i & 1) * x; }
        return z;
    }

    private static byte[] Remainder(byte[] data, int degree)
    {
        var divisor = new int[degree];
        divisor[^1] = 1;
        for (int i = 0, root = 1; i < degree; i++, root = Multiply(root, 2))
            for (int j = 0; j < degree; j++) { divisor[j] = Multiply(divisor[j], root); if (j + 1 < degree) divisor[j] ^= divisor[j + 1]; }
        var result = new int[degree];
        foreach (var b in data)
        {
            int factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, degree - 1);
            result[^1] = 0;
            for (int i = 0; i < degree; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return [.. result.Select(x => (byte)x)];
    }

    private static byte[] Interleave(int version, byte[] data)
    {
        int blocks = Blocks[version - 1], ecc = EccPerBlock[version - 1], raw = RawModules(version) / 8, shortBlocks = blocks - raw % blocks, shortData = raw / blocks - ecc;
        var parts = new List<byte[]>();
        for (int i = 0, k = 0; i < blocks; i++) { int size = shortData + (i < shortBlocks ? 0 : 1); parts.Add(data[k..(k += size)]); }
        var codes = parts.Select(p => Remainder(p, ecc)).ToList();
        var result = new List<byte>();
        for (int i = 0; i <= shortData; i++) foreach (var p in parts) if (i < p.Length) result.Add(p[i]);
        for (int i = 0; i < ecc; i++) foreach (var c in codes) result.Add(c[i]);
        return [.. result];
    }

    private static string[] Draw(int version, byte[] codewords)
    {
        int size = version * 4 + 17;
        bool[,] dark = new bool[size, size], fixedCell = new bool[size, size];
        void Set(int x, int y, bool on) { dark[y, x] = on; fixedCell[y, x] = true; }

        for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy, distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (x >= 0 && x < size && y >= 0 && y < size) Set(x, y, distance is not (2 or 4));
            }
        var align = AlignmentPositions(version, size);
        for (int i = 0; i < align.Count; i++) for (int j = 0; j < align.Count; j++)
        {
            if (i == 0 && j == 0 || i == 0 && j == align.Count - 1 || i == align.Count - 1 && j == 0) continue;
            for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) Set(align[i] + dx, align[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        void Format(int mask)
        {
            int value = mask, rest = value; // Mức M có mã 00.
            for (int i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
            int bits = (value << 10 | rest) ^ 0x5412;
            bool Bit(int i) => (bits >> i & 1) == 1;
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
            Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
            for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) Set(8, size - 15 + i, Bit(i));
            Set(8, size - 8, true);
        }
        Format(0);
        if (version >= 7)
        {
            int rest = version;
            for (int i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
            int bits = version << 12 | rest;
            for (int i = 0; i < 18; i++) { int a = size - 11 + i % 3, b = i / 3; bool on = (bits >> i & 1) == 1; Set(a, b, on); Set(b, a, on); }
        }

        for (int right = size - 1, k = 0; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vertical = 0; vertical < size; vertical++) for (int j = 0; j < 2; j++)
            {
                int x = right - j, y = (right + 1 & 2) == 0 ? size - 1 - vertical : vertical;
                if (fixedCell[y, x] || k >= codewords.Length * 8) continue;
                dark[y, x] = (codewords[k >> 3] >> 7 - (k & 7) & 1) == 1;
                k++;
            }
        }

        void Mask(int mask)
        {
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                bool flip = mask switch
                {
                    0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0, 4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0
                };
                if (flip && !fixedCell[y, x]) dark[y, x] ^= true;
            }
        }
        int best = 0, lowest = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            Mask(mask); Format(mask);
            int penalty = Penalty(dark, size);
            if (penalty < lowest) (best, lowest) = (mask, penalty);
            Mask(mask);
        }
        Mask(best); Format(best);
        return [.. Enumerable.Range(0, size).Select(y => string.Concat(Enumerable.Range(0, size).Select(x => dark[y, x] ? '1' : '0')))];
    }

    private static List<int> AlignmentPositions(int version, int size)
    {
        if (version == 1) return [];
        int count = version / 7 + 2, step = (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var result = new List<int> { 6 };
        for (int i = count - 2, pos = size - 7; i >= 0; i--, pos -= step) result.Insert(1, pos);
        return result;
    }

    /// <summary>Điểm phạt: dải dài cùng màu, khối 2x2, hình giống ô định vị và lệch tỉ lệ đen trắng.</summary>
    private static int Penalty(bool[,] m, int size)
    {
        int score = 0, black = 0;
        bool[] finder = [true, false, true, true, true, false, true];
        for (int pass = 0; pass < 2; pass++) for (int a = 0; a < size; a++)
        {
            bool At(int b) => pass == 0 ? m[a, b] : m[b, a];
            for (int b = 0, run = 0; b < size; b++)
            {
                run = b > 0 && At(b) == At(b - 1) ? run + 1 : 1;
                if (run == 5) score += 3; else if (run > 5) score++;
                if (b + 7 > size || !Enumerable.Range(0, 7).All(i => At(b + i) == finder[i])) continue;
                bool Light(int from) => Enumerable.Range(from, 4).All(i => i < 0 || i >= size || !At(i));
                if (Light(b - 4) || Light(b + 7)) score += 40;
            }
        }
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            if (m[y, x]) black++;
            if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
        }
        return score + Math.Abs(black * 20 - size * size * 10) / (size * size) * 10;
    }
}
