using System.Buffers.Binary;
using System.IO.Compression;

namespace Glance;

/// <summary>Writes PNG files: the viewer's saved pictures (src\Glance\AppPicture.cs) and glance-thumb's overhang pictures.</summary>
internal static class Png
{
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

    /// <param name="px">BGRA, premultiplied by alpha.</param>
    /// <param name="alpha">Keep the alpha channel; otherwise the picture is written as RGB.</param>
    /// <param name="bottomUp">The first row of <paramref name="px"/> is the bottom of the picture (as OpenGL reads it).</param>
    public static void Write(string path, byte[] px, int w, int h, bool alpha, bool bottomUp)
    {
        int bpp = alpha ? 4 : 3, stride = w * bpp + 1;
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] row = new byte[stride];
            for (int n = 0; n < h; n++)
            {
                int y = bottomUp ? h - 1 - n : n;
                int s = y * w * 4, d = 1;
                row[0] = 0;
                for (int x = 0; x < w; x++, s += 4)
                {
                    byte b = px[s], g = px[s + 1], r = px[s + 2], a = px[s + 3];
                    if (alpha && a != 255 && a != 0)        // PNG stores colour that has not been multiplied by alpha
                    {
                        r = (byte)Math.Min(255, r * 255 / a); g = (byte)Math.Min(255, g * 255 / a); b = (byte)Math.Min(255, b * 255 / a);
                    }
                    row[d++] = r; row[d++] = g; row[d++] = b;
                    if (alpha) row[d++] = a;
                }
                z.Write(row);
            }
        }
        using var f = File.Create(path);
        f.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..], (uint)h);
        ihdr[8] = 8; ihdr[9] = (byte)(alpha ? 6 : 2); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk(f, "IHDR", ihdr);
        Chunk(f, "IDAT", packed.GetBuffer().AsSpan(0, (int)packed.Length));
        Chunk(f, "IEND", default);
    }
}
