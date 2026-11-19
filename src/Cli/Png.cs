using System.IO.Compression;
using System.Numerics;

namespace Glance;

/// <summary>An image being put together (BGRA, colour multiplied by alpha, top row first) and written as a PNG.</summary>
internal sealed class Canvas(int width, int height)
{
    public readonly int Width = width, Height = height;
    public readonly byte[] Px = new byte[(long)width * height * 4];

    /// <summary>Lays a picture from the rasterizer over this one at (x, y).</summary>
    public void Put(byte[] src, int w, int h, int x, int y)
    {
        for (int j = 0; j < h; j++)
        {
            int yy = y + j;
            if (yy < 0 || yy >= Height) continue;
            for (int i = 0; i < w; i++)
            {
                int xx = x + i;
                if (xx < 0 || xx >= Width) continue;
                long s = ((long)j * w + i) * 4, d = ((long)yy * Width + xx) * 4;
                int a = src[s + 3];
                if (a == 0) continue;
                for (int k = 0; k < 4; k++) Px[d + k] = (byte)(src[s + k] + Px[d + k] * (255 - a) / 255);
            }
        }
    }

    /// <summary>A filled rectangle of one colour with an opacity from 0 to 1.</summary>
    public void Rect(int x, int y, int w, int h, Vector3 rgb, float alpha)
    {
        int a = (int)(alpha * 255 + 0.5f);
        byte b = (byte)(rgb.Z * a + 0.5f), g = (byte)(rgb.Y * a + 0.5f), r = (byte)(rgb.X * a + 0.5f);
        for (int j = Math.Max(0, y); j < Math.Min(Height, y + h); j++)
            for (int i = Math.Max(0, x); i < Math.Min(Width, x + w); i++)
            {
                long d = ((long)j * Width + i) * 4;
                Px[d] = (byte)(b + Px[d] * (255 - a) / 255); Px[d + 1] = (byte)(g + Px[d + 1] * (255 - a) / 255);
                Px[d + 2] = (byte)(r + Px[d + 2] * (255 - a) / 255); Px[d + 3] = (byte)(a + Px[d + 3] * (255 - a) / 255);
            }
    }

    /// <summary>Puts a plain background under everything drawn so far.</summary>
    public void Under(Vector3 rgb)
    {
        for (long d = 0; d < Px.Length; d += 4)
        {
            int a = Px[d + 3];
            Px[d] = (byte)(Px[d] + rgb.Z * (255 - a) + 0.5f); Px[d + 1] = (byte)(Px[d + 1] + rgb.Y * (255 - a) + 0.5f);
            Px[d + 2] = (byte)(Px[d + 2] + rgb.X * (255 - a) + 0.5f); Px[d + 3] = 255;
        }
    }

    // ───────────────────────── Text ─────────────────────────

    /// <summary>
    /// A 5 x 7 pixel capital alphabet, enough to name the views on a contact sheet. Each glyph is seven rows of five
    /// bits, the high bit on the left. Letters without a glyph are drawn as a small box.
    /// </summary>
    static readonly Dictionary<char, int[]> Glyphs = new()
    {
        ['A'] = [14, 17, 17, 31, 17, 17, 17], ['B'] = [30, 17, 17, 30, 17, 17, 30], ['C'] = [14, 17, 16, 16, 16, 17, 14],
        ['D'] = [30, 17, 17, 17, 17, 17, 30], ['E'] = [31, 16, 16, 30, 16, 16, 31], ['F'] = [31, 16, 16, 30, 16, 16, 16],
        ['G'] = [14, 17, 16, 23, 17, 17, 15], ['H'] = [17, 17, 17, 31, 17, 17, 17], ['I'] = [14, 4, 4, 4, 4, 4, 14],
        ['J'] = [7, 2, 2, 2, 2, 18, 12], ['K'] = [17, 18, 20, 24, 20, 18, 17], ['L'] = [16, 16, 16, 16, 16, 16, 31],
        ['M'] = [17, 27, 21, 21, 17, 17, 17], ['N'] = [17, 17, 25, 21, 19, 17, 17], ['O'] = [14, 17, 17, 17, 17, 17, 14],
        ['P'] = [30, 17, 17, 30, 16, 16, 16], ['Q'] = [14, 17, 17, 17, 21, 18, 13], ['R'] = [30, 17, 17, 30, 20, 18, 17],
        ['S'] = [15, 16, 16, 14, 1, 1, 30], ['T'] = [31, 4, 4, 4, 4, 4, 4], ['U'] = [17, 17, 17, 17, 17, 17, 14],
        ['V'] = [17, 17, 17, 17, 17, 10, 4], ['W'] = [17, 17, 17, 21, 21, 21, 10], ['X'] = [17, 17, 10, 4, 10, 17, 17],
        ['Y'] = [17, 17, 10, 4, 4, 4, 4], ['Z'] = [31, 1, 2, 4, 8, 16, 31],
        ['0'] = [14, 17, 19, 21, 25, 17, 14], ['1'] = [4, 12, 4, 4, 4, 4, 14], ['2'] = [14, 17, 1, 2, 4, 8, 31],
        ['3'] = [31, 2, 4, 2, 1, 17, 14], ['4'] = [2, 6, 10, 18, 31, 2, 2], ['5'] = [31, 16, 30, 1, 1, 17, 14],
        ['6'] = [6, 8, 16, 30, 17, 17, 14], ['7'] = [31, 1, 2, 4, 8, 8, 8], ['8'] = [14, 17, 17, 14, 17, 17, 14],
        ['9'] = [14, 17, 17, 15, 1, 2, 12],
        [' '] = [0, 0, 0, 0, 0, 0, 0], ['-'] = [0, 0, 0, 31, 0, 0, 0], ['+'] = [0, 4, 4, 31, 4, 4, 0], ['.'] = [0, 0, 0, 0, 0, 12, 12],
        [':'] = [0, 12, 12, 0, 12, 12, 0], ['/'] = [1, 1, 2, 4, 8, 16, 16], ['='] = [0, 0, 31, 0, 31, 0, 0], ['_'] = [0, 0, 0, 0, 0, 0, 31],
        ['('] = [2, 4, 8, 8, 8, 4, 2], [')'] = [8, 4, 2, 2, 2, 4, 8], [','] = [0, 0, 0, 0, 12, 4, 8], ['@'] = [14, 17, 23, 21, 23, 16, 14],
        ['#'] = [10, 10, 31, 10, 31, 10, 10], ['%'] = [24, 25, 2, 4, 8, 19, 3], ['\''] = [4, 4, 8, 0, 0, 0, 0],
    };

    public static int TextWidth(string s, int k) => s.Length * 6 * k - k;

    /// <summary>Text in capitals, <paramref name="k"/> screen pixels per font pixel, with its top left at (x, y).</summary>
    public void Text(string s, int x, int y, int k, Vector3 rgb)
    {
        foreach (char ch in s.ToUpperInvariant())
        {
            int[] rows = Glyphs.TryGetValue(ch, out var g) ? g : [31, 17, 17, 17, 17, 17, 31];
            for (int r = 0; r < 7; r++)
                for (int c = 0; c < 5; c++)
                    if ((rows[r] >> (4 - c) & 1) != 0) Rect(x + c * k, y + r * k, k, k, rgb, 1);
            x += 6 * k;
        }
    }

    // ───────────────────────── PNG ─────────────────────────

    /// <summary>The image as a PNG: RGB when it is opaque all over, RGBA (colour divided by alpha again) otherwise.</summary>
    public byte[] Png()
    {
        bool opaque = true;
        for (long d = 3; d < Px.Length && opaque; d += 4) opaque = Px[d] == 255;
        int ch = opaque ? 3 : 4, stride = Width * ch;
        byte[] raw = new byte[(long)Height * (stride + 1)];
        byte[] prev = new byte[stride], line = new byte[stride], best = new byte[stride], trial = new byte[stride];
        long o = 0;
        for (int y = 0; y < Height; y++)
        {
            int q = 0;
            for (int x = 0; x < Width; x++)
            {
                long s = ((long)y * Width + x) * 4;
                int a = Px[s + 3];
                if (opaque) { line[q++] = Px[s + 2]; line[q++] = Px[s + 1]; line[q++] = Px[s]; continue; }
                if (a == 0) { line[q++] = 0; line[q++] = 0; line[q++] = 0; line[q++] = 0; continue; }
                line[q++] = (byte)Math.Min(255, (Px[s + 2] * 255 + a / 2) / a);
                line[q++] = (byte)Math.Min(255, (Px[s + 1] * 255 + a / 2) / a);
                line[q++] = (byte)Math.Min(255, (Px[s] * 255 + a / 2) / a);
                line[q++] = (byte)a;
            }
            // Each row with the PNG filter that leaves the smallest numbers (the usual heuristic): pictures of parts
            // are mostly flat colour, which the filters turn into runs of zeros.
            long bestSum = long.MaxValue; byte bestType = 0;
            for (byte type = 0; type < 5; type++)
            {
                long sum = 0;
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= ch ? line[i - ch] : 0, up = prev[i], ul = i >= ch ? prev[i - ch] : 0;
                    int pred = type switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) >> 1, _ => Paeth(left, up, ul) };
                    byte v = (byte)(line[i] - pred);
                    trial[i] = v;
                    sum += v < 128 ? v : 256 - v;
                }
                if (sum < bestSum) { bestSum = sum; bestType = type; (best, trial) = (trial, best); }
            }
            raw[o++] = bestType;
            best.CopyTo(raw, o); o += stride;
            (prev, line) = (line, prev);
        }

        var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BE(head, 0, (uint)Width); BE(head, 4, (uint)Height);
        head[8] = 8; head[9] = (byte)(opaque ? 2 : 6);           // 8 bits per channel; RGB or RGBA
        Chunk(png, "IHDR", head);
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) zs.Write(raw);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static void BE(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var b = new byte[4];
        BE(b, 0, (uint)data.Length); s.Write(b);
        byte[] t = [(byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]];
        s.Write(t); s.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, t), data) ^ 0xFFFFFFFF;
        BE(b, 0, crc); s.Write(b);
    }

    static readonly uint[] CrcTable = MakeCrc();

    static uint[] MakeCrc()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    static uint Crc(uint c, byte[] data)
    {
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c;
    }
}
