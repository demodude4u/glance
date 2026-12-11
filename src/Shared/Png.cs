using System.Buffers.Binary;
using System.IO.Compression;

namespace Glance;

/// <summary>
/// Writes PNG files for every program that makes pictures: the viewer's saved pictures (src\Glance\AppPicture.cs),
/// glance-thumb's overhang pictures (src\Thumb\Overhang.cs) and glance-cli's pictures (src\Cli\Canvas.cs).
/// </summary>
internal static class Png
{
    /// <param name="px">BGRA, colour multiplied by alpha.</param>
    /// <param name="alpha">Keep the alpha channel; otherwise the picture is written as RGB.</param>
    /// <param name="bottomUp">The first row of <paramref name="px"/> is the bottom of the picture (as OpenGL reads it).</param>
    public static void Write(string path, byte[] px, int w, int h, bool alpha, bool bottomUp) =>
        File.WriteAllBytes(path, Encode(px, w, h, alpha, bottomUp));

    /// <summary>The picture as the bytes of a PNG file. Rows are compressed as they are made, so a large picture needs no second copy.</summary>
    /// <param name="small">
    /// Take the time to make the file small: each row with the PNG filter that suits it, and the strongest compression.
    /// For pictures that travel (glance-cli hands them to an assistant whose answers have a size limit). Without it the
    /// file is quick to write, as a 4K picture saved from the viewer should be.
    /// </param>
    public static byte[] Encode(byte[] px, int w, int h, bool alpha, bool bottomUp, bool small = false)
    {
        int ch = alpha ? 4 : 3, stride = w * ch;
        byte[] prev = new byte[stride], line = new byte[stride], best = new byte[stride + 1], trial = new byte[stride + 1];
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, small ? CompressionLevel.Optimal : CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int n = 0; n < h; n++)
            {
                long s = (long)(bottomUp ? h - 1 - n : n) * w * 4;
                for (int x = 0, q = 0; x < w; x++, s += 4)
                {
                    byte b = px[s], g = px[s + 1], r = px[s + 2], a = px[s + 3];
                    if (alpha)
                    {
                        // PNG keeps colour that has not been multiplied by alpha.
                        if (a == 0) r = g = b = 0;
                        else if (a != 255) { r = Unmultiply(r, a); g = Unmultiply(g, a); b = Unmultiply(b, a); }
                    }
                    line[q++] = r; line[q++] = g; line[q++] = b;
                    if (alpha) line[q++] = a;
                }
                if (!small) { z.WriteByte(0); z.Write(line); }
                else
                {
                    // The filter that leaves the smallest numbers (the usual heuristic): pictures of parts are mostly
                    // flat colour, which the filters turn into runs of zeros.
                    long bestSum = long.MaxValue;
                    for (byte type = 0; type < 5; type++)
                    {
                        long sum = 0;
                        trial[0] = type;
                        for (int i = 0; i < stride; i++)
                        {
                            int left = i >= ch ? line[i - ch] : 0, up = prev[i], ul = i >= ch ? prev[i - ch] : 0;
                            int pred = type switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) >> 1, _ => Paeth(left, up, ul) };
                            byte v = (byte)(line[i] - pred);
                            trial[i + 1] = v;
                            sum += v < 128 ? v : 256 - v;
                        }
                        if (sum < bestSum) { bestSum = sum; (best, trial) = (trial, best); }
                    }
                    z.Write(best);
                }
                (prev, line) = (line, prev);
            }
        }

        using var f = new MemoryStream();
        f.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..], (uint)h);
        ihdr[8] = 8; ihdr[9] = (byte)(alpha ? 6 : 2); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;      // 8 bits per channel; RGBA or RGB
        Chunk(f, "IHDR", ihdr);
        Chunk(f, "IDAT", packed.GetBuffer().AsSpan(0, (int)packed.Length));
        Chunk(f, "IEND", default);
        return f.ToArray();
    }

    static byte Unmultiply(byte c, byte a) => (byte)Math.Min(255, (c * 255 + a / 2) / a);

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static readonly uint[] CrcTable = MakeCrcTable();
    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    static void Chunk(Stream f, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        uint crc = 0xFFFFFFFF;
        for (int i = 4; i < 8; i++) crc = CrcTable[(crc ^ head[i]) & 0xFF] ^ (crc >> 8);
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        f.Write(head); f.Write(data);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc ^ 0xFFFFFFFF);
        f.Write(tail);
    }
}
