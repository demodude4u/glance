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

    /// <summary>The image as a PNG: RGB when it is opaque all over, RGBA otherwise, made small (src\Shared\Png.cs).</summary>
    public byte[] ToPng()
    {
        bool opaque = true;
        for (long d = 3; d < Px.Length && opaque; d += 4) opaque = Px[d] == 255;
        return Png.Encode(Px, Width, Height, alpha: !opaque, bottomUp: false, small: true);
    }
}
