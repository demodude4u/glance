using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Glance;

/// <summary>
/// glance-thumb.exe --overhang: the viewer's Overhangs shading as a PNG, with no window, for scripts (a slicing
/// assistant checking a plate before it prints). The model stands as it lies in the file, z up, on a bed at its lowest
/// point. It is seen from below and to the front, so the undersides show.
///
///   glance-thumb.exe --overhang [--limit 45] [--size 768] [--transparent] [--timeout 120] MODEL OUT.png
///
/// --limit    how far past vertical (degrees) a downward face may lean before it is marked; 45 unless given
/// --size     the picture's width and height in pixels; 768 unless given
/// --transparent  no backdrop behind the model
/// --timeout  seconds before giving up (a large STEP file is converted first); 120 unless given
///
/// Faces leaning past the limit that are not on the bed (all three corners within 0.3 mm of the lowest point) are
/// overhangs, in the viewer's amber turning to red as they approach level. A level downward patch held up on two
/// opposite sides (a nut pocket's roof) is a bridge, in blue: it usually prints fine when short.
///
/// Prints lines of the form NAME VALUE... to standard output (see Report), for instance
///   OVERHANG_AREA_MM2 36.2
/// Exit codes: 0 done, 1 not asked properly, 2 the model cannot be read or the picture cannot be written, 3 out of
/// time, 4 out of memory, 6 a STEP or IGES file that could not be read before. The reason goes to standard error.
/// </summary>
internal static class OverhangCommand
{
    const string K = "kernel32.dll";
    [DllImport(K)] static extern nint GetStdHandle(int which);
    [DllImport(K)] static extern int AttachConsole(uint pid);

    const float BelowPitch = -0.70f;     // 40° below level, from the viewer's front-right isometric direction

    public static int Run(string[] a)
    {
        // glance-thumb is a windowed program (Explorer must never see a console flash up), so when it is started from a
        // console without its output redirected it has nowhere to write: borrow the console it was started from.
        nint so = GetStdHandle(-11);
        if (so == 0 || so == -1) AttachConsole(0xFFFFFFFF);
        try { return Go(a); }
        catch (OutOfMemoryException) { return Fail(4, "out of memory"); }
        catch (Exception e) { return Fail(2, e.Message); }
    }

    static int Fail(int code, string why)
    {
        try { Console.Error.WriteLine("glance-thumb --overhang: " + why); Console.Error.Flush(); } catch { }
        return code;
    }

    static int Go(string[] a)
    {
        double limit = 45; int size = 768, timeout = 120; bool transparent = false;
        var files = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            string arg = a[i], name = arg, value = "";
            int eq = arg.IndexOf('=');
            if (arg.StartsWith("--", StringComparison.Ordinal) && eq > 0) { name = arg[..eq]; value = arg[(eq + 1)..]; }
            bool NextValue() { if (value.Length > 0) return true; if (i + 1 >= a.Length) return false; value = a[++i]; return true; }
            switch (name)
            {
                case "--overhang": break;
                case "--limit":
                    if (!NextValue() || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out limit) || !(limit >= 1 && limit <= 89))
                        return Fail(1, "--limit is a number of degrees past vertical, 1 to 89");
                    break;
                case "--size":
                    if (!NextValue() || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size) || size < 64 || size > 2048)
                        return Fail(1, "--size is the picture's width in pixels, 64 to 2048");
                    break;
                case "--timeout":
                    if (!NextValue() || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out timeout) || timeout < 1 || timeout > 3600)
                        return Fail(1, "--timeout is a number of seconds, 1 to 3600");
                    break;
                case "--transparent": transparent = true; break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal)) return Fail(1, $"unknown option {arg}");
                    files.Add(arg);
                    break;
            }
        }
        if (files.Count != 2) return Fail(1, "usage: glance-thumb.exe --overhang [--limit 45] [--size 768] [--transparent] [--timeout 120] MODEL OUT.png");

        string path = Path.GetFullPath(files[0]), output = Path.GetFullPath(files[1]);
        if (!File.Exists(path)) return Fail(2, $"no such file: {path}");
        string ext = Path.GetExtension(path).ToLowerInvariant(), format = "";
        foreach (var f in ThumbTypes.Formats) if (f.Extensions.Contains(ext)) format = f.Format;
        if (format == "") return Fail(2, $"Glance does not read {(ext == "" ? "files without an extension" : ext + " files")}");

        new Thread(() =>
        {
            Thread.Sleep(timeout * 1000);
            Loaders.OutOfTime();
            Fail(3, $"gave up after {timeout} s");
            Environment.Exit(3);
        }) { IsBackground = true, Name = "time" }.Start();

        byte[] data;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
        {
            if (fs.Length <= 0) return Fail(2, $"{Path.GetFileName(path)} is empty");
            data = new byte[fs.Length];
            fs.ReadExactly(data);
        }
        Mesh m;
        try { m = Loaders.ForThumbnail(path, format, data, true, () => false, out _, patient: true); }
        catch (GivenUpException) { return Fail(6, $"{Path.GetFileName(path)} could not be read the last time it was tried"); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Fail(2, $"can't read {Path.GetFileName(path)}" + (string.IsNullOrWhiteSpace(e.Message) ? "" : ": " + e.Message));
        }

        var check = OverhangCheck.Run(m, limit);
        if (m.TriCount <= 300_000) Analysis.Run(m);      // edge lines and smooth shading, as for a thumbnail

        // The model a little inside the square, so it does not touch the picture's edge.
        int inner = Math.Max(16, (int)MathF.Round(size * 0.9f));
        var shot = new Shot { Width = inner, Pitch = BelowPitch, FileColors = false, LightFromBelow = true, Paint = check.Paint };
        byte[] model = Raster.Draw([m], shot, out int w, out int h, out _);
        byte[] image = Compose(model, w, h, size, transparent);
        try
        {
            if (Path.GetDirectoryName(output) is string dir) Directory.CreateDirectory(dir);
            Png.Write(output, image, size, size, transparent, bottomUp: false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // In words of our own: the built program carries no text for the system's exceptions.
            string why = e switch
            {
                UnauthorizedAccessException => "not allowed to write there",
                DirectoryNotFoundException or DriveNotFoundException => "its folder does not exist and cannot be made",
                PathTooLongException => "the path is too long",
                IOException => "the file is in use, or the disk refused it",
                _ => e.Message,
            };
            return Fail(2, $"can't write {output}: {why}");
        }

        var o = new StringBuilder();
        check.Report(o, m);
        o.Append("PNG ").Append(output).Append('\n');
        o.Append("PNG_PX ").Append(size).Append(' ').Append(size).Append('\n');
        var stdout = Console.OpenStandardOutput();
        stdout.Write(Encoding.UTF8.GetBytes(o.ToString()));
        stdout.Flush();
        return 0;
    }

    /// <summary>
    /// The model in the middle of a square <paramref name="size"/> pixels across, over the viewer's light backdrop
    /// (Renderer.cs BgFs with the light theme's colours, Settings.cs) unless the picture is to be transparent.
    /// </summary>
    static byte[] Compose(byte[] model, int w, int h, int size, bool transparent)
    {
        var center = new Vector3(1, 1, 1) * 255;
        var edge = new Vector3(0xE3, 0xE6, 0xEA);
        byte[] img = new byte[size * size * 4];
        int x0 = (size - w) / 2, y0 = (size - h) / 2;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int o = (y * size + x) * 4;
            Vector3 bg = default; float bgA = 0;
            if (!transparent)
            {
                float u = (x + 0.5f) / size, v = 1 - (y + 0.5f) / size;      // as OpenGL's uv: v counts up from the bottom
                float qx = (u - 0.5f) * 0.85f, qy = (v - 0.56f) * 1.15f;
                float t = MathF.Max(Smooth(0, 0.95f, MathF.Sqrt(qx * qx + qy * qy)), Smooth(0.70f, 1, v));
                bg = center + (edge - center) * t; bgA = 1;
            }
            int mx = x - x0, my = y - y0;
            float r = 0, g = 0, b = 0, alpha = 0;
            if (mx >= 0 && my >= 0 && mx < w && my < h)
            {
                int s = (my * w + mx) * 4;
                b = model[s]; g = model[s + 1]; r = model[s + 2]; alpha = model[s + 3] / 255f;
            }
            float k = 1 - alpha;                                               // the model's colour is already multiplied by its alpha
            img[o] = (byte)Math.Clamp(b + bg.Z * k * bgA + 0.5f, 0, 255);
            img[o + 1] = (byte)Math.Clamp(g + bg.Y * k * bgA + 0.5f, 0, 255);
            img[o + 2] = (byte)Math.Clamp(r + bg.X * k * bgA + 0.5f, 0, 255);
            img[o + 3] = (byte)Math.Clamp((alpha + k * bgA) * 255 + 0.5f, 0, 255);
        }
        return img;
    }

    static float Smooth(float e0, float e1, float x) { float t = Math.Clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); }
}

/// <summary>
/// Which faces of a model are overhangs or bridges, and how much of each there is. The rules are those of the
/// viewer's Overhangs shading (Renderer.cs), worked out per triangle so that they can be measured:
/// <list type="bullet">
/// <item>An overhang leans further past vertical than the limit (its normal points down by more than the sine of the
/// limit) and is not on the bed: not all of its corners are within <see cref="OnBed"/> of the lowest point.</item>
/// <item>A bridge is a connected patch of overhang within 10° of level, at one height, that has a wall coming down
/// from its edge on two opposite sides.</item>
/// </list>
/// </summary>
internal sealed class OverhangCheck
{
    public const double OnBed = 0.3;                       // mm: this close to the bed is the first layer, not an overhang
    static readonly double FlatCos = Math.Cos(10 * Math.PI / 180);
    const double SameZ = 0.05;                             // mm
    const int Listed = 50;                                 // spots of each kind printed, the largest first

    public double Limit, SinLimit, BedZ;
    public byte[] Kind = [];                               // per triangle: 0 fine, 1 overhang, 2 bridge
    public float[] Down = [];                              // per triangle: how far its normal points down (-1 up, 1 straight down)
    public Vector3 Min, Max;                               // the model, z up, in mm
    public readonly List<Spot> Overhangs = [], Bridges = [];
    public double OverhangArea, BridgeArea;

    /// <summary>A connected patch of one kind: its area, the middle of its box (x, y), the bottom and top of it above the bed, and its width and depth.</summary>
    public readonly record struct Spot(double Area, double X, double Y, double Z, double Top, double W, double D);

    public static OverhangCheck Run(Mesh m, double limit)
    {
        var r = new OverhangCheck { Limit = limit, SinLimit = Math.Sin(limit * Math.PI / 180) };
        int T = m.TriCount, V = m.VertexCount;

        // Where each vertex is with z up (a y-up file is turned as the viewer turns it), and one id per position, so
        // that triangles meet across the edges of CAD faces and the seams of unshared vertices.
        var p = new Vector3[V];
        var id = new int[V];
        var ids = new Dictionary<(long, long, long), int>(Math.Min(V, 1 << 20));
        double zmin = double.MaxValue;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (int i = 0; i < V; i++)
        {
            var q = m.P(i);
            if (m.YUp) q = new Vector3(q.X, -q.Z, q.Y);
            p[i] = q;
            lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q);
            var key = ((long)Math.Round(q.X * 1e4), (long)Math.Round(q.Y * 1e4), (long)Math.Round(q.Z * 1e4));
            if (!ids.TryGetValue(key, out int w)) { w = ids.Count; ids[key] = w; }
            id[i] = w;
        }
        zmin = lo.Z;
        r.BedZ = zmin; r.Min = lo; r.Max = hi;

        var kind = r.Kind = new byte[T];
        var down = r.Down = new float[T];
        var area = new double[T];
        var zMid = new double[T];
        var corner = new int[T * 3];                       // welded ids
        for (int t = 0; t < T; t++)
        {
            int a = m.Corner(t, 0), b = m.Corner(t, 1), c = m.Corner(t, 2);
            corner[t * 3] = id[a]; corner[t * 3 + 1] = id[b]; corner[t * 3 + 2] = id[c];
            Vector3 A = p[a], B = p[b], C = p[c];
            var n = Vector3.Cross(B - A, C - A);
            double len = n.Length();
            area[t] = len / 2;
            down[t] = len > 0 ? (float)(-n.Z / len) : 0;
            zMid[t] = ((double)A.Z + B.Z + C.Z) / 3;
            bool onBed = A.Z - zmin < OnBed && B.Z - zmin < OnBed && C.Z - zmin < OnBed;
            if (len > 0 && down[t] > r.SinLimit && !onBed) kind[t] = 1;
        }

        // The triangles on each edge: the edges sorted by their two welded ends, and for every triangle corner (the edge
        // from that corner to the next) the run of the sorted list that is the same edge.
        var keys = new long[T * 3];
        var items = new int[T * 3];
        for (int t = 0; t < T; t++)
            for (int k = 0; k < 3; k++)
            {
                long u = corner[t * 3 + k], v = corner[t * 3 + (k + 1) % 3];
                keys[t * 3 + k] = u < v ? u << 32 | v : v << 32 | u;
                items[t * 3 + k] = t * 3 + k;
            }
        Array.Sort(keys, items);
        var runStart = new int[T * 3];
        var runEnd = new int[T * 3];
        for (int s = 0; s < keys.Length;)
        {
            int e = s + 1;
            while (e < keys.Length && keys[e] == keys[s]) e++;
            for (int i = s; i < e; i++) { runStart[items[i]] = s; runEnd[items[i]] = e; }
            s = e;
        }

        // Grows a patch from one triangle across its edges, to every triangle that joins.
        List<int> Grow(int start, Func<int, int, bool> joins, byte[] seen)
        {
            var list = new List<int> { start };
            seen[start] = 1;
            for (int i = 0; i < list.Count; i++)
            {
                int t = list[i];
                for (int k = 0; k < 3; k++)
                    for (int j = runStart[t * 3 + k]; j < runEnd[t * 3 + k]; j++)
                    {
                        int o = items[j] / 3;
                        if (o != t && seen[o] == 0 && joins(t, o)) { seen[o] = 1; list.Add(o); }
                    }
            }
            return list;
        }

        // Level downward patches: a bridge when a wall comes down from its edge on two opposite sides.
        bool Flat(int t) => kind[t] != 0 && down[t] > FlatCos;
        var seenFlat = new byte[T];
        var inPatch = new byte[T];
        var holds = new List<Vector2>();
        for (int t0 = 0; t0 < T; t0++)
        {
            if (!Flat(t0) || seenFlat[t0] != 0) continue;
            var patch = Grow(t0, (a, b) => Flat(b) && Math.Abs(zMid[a] - zMid[b]) < SameZ, seenFlat);
            foreach (int t in patch) inPatch[t] = 1;
            double z = zMid[t0];
            holds.Clear();
            foreach (int t in patch)
            {
                Vector3 mid = (p[m.Corner(t, 0)] + p[m.Corner(t, 1)] + p[m.Corner(t, 2)]) / 3;
                for (int k = 0; k < 3 && holds.Count <= 400; k++)
                {
                    bool shared = false, held = false;
                    for (int j = runStart[t * 3 + k]; j < runEnd[t * 3 + k]; j++)
                    {
                        int o = items[j] / 3;
                        if (o == t) continue;
                        if (inPatch[o] != 0) { shared = true; break; }
                        // Held here when the face across this edge goes down from it: a wall under the patch's edge.
                        for (int c = 0; c < 3; c++) if (p[m.Corner(o, c)].Z < z - SameZ) held = true;
                    }
                    if (shared || !held) continue;
                    Vector3 A = p[m.Corner(t, k)], B = p[m.Corner(t, (k + 1) % 3)];
                    var outward = new Vector2(B.Y - A.Y, A.X - B.X);
                    float l = outward.Length();
                    if (!(l > 0)) continue;
                    if (((A.X + B.X) / 2 - mid.X) * outward.X + ((A.Y + B.Y) / 2 - mid.Y) * outward.Y < 0) outward = -outward;
                    holds.Add(outward / l);
                }
            }
            bool bridge = false;
            for (int i = 0; i < holds.Count && !bridge; i++)
                for (int j = i + 1; j < holds.Count; j++)
                    if (Vector2.Dot(holds[i], holds[j]) < -0.7f) { bridge = true; break; }
            foreach (int t in patch) { inPatch[t] = 0; if (bridge) kind[t] = 2; }
        }

        // The spots: each a connected patch of one kind.
        var seen = new byte[T];
        for (int t0 = 0; t0 < T; t0++)
        {
            if (kind[t0] == 0 || seen[t0] != 0) continue;
            byte k0 = kind[t0];
            var patch = Grow(t0, (_, b) => kind[b] == k0, seen);
            Vector3 bl = new(float.MaxValue), bh = new(float.MinValue);
            double sum = 0;
            foreach (int t in patch)
            {
                sum += area[t];
                for (int c = 0; c < 3; c++) { var q = p[m.Corner(t, c)]; bl = Vector3.Min(bl, q); bh = Vector3.Max(bh, q); }
            }
            var spot = new Spot(sum, (bl.X + bh.X) / 2.0, (bl.Y + bh.Y) / 2.0, bl.Z - zmin, bh.Z - zmin, bh.X - bl.X, bh.Y - bl.Y);
            if (k0 == 1) { r.Overhangs.Add(spot); r.OverhangArea += sum; }
            else { r.Bridges.Add(spot); r.BridgeArea += sum; }
        }
        r.Overhangs.Sort((x, y) => y.Area.CompareTo(x.Area));
        r.Bridges.Sort((x, y) => y.Area.CompareTo(x.Area));
        return r;
    }

    // ── The colours: the viewer's Overhangs shading (the uStyle 3 branch of MeshFs in src\Glance\Renderer.cs), with the
    // same numbers. Change the two together. Bridges are this picture's own: the viewer does not tell them apart. ──
    static readonly Vector3 Amber = new(1.0f, 0.757f, 0.027f), Red = new(0.86f, 0.20f, 0.13f);
    static readonly Vector3 BridgeBlue = new(0.16f, 0.47f, 0.90f);

    /// <summary>For <see cref="Shot.Paint"/>: a triangle's colour as the viewer's Overhangs shading has it.</summary>
    public Vector3 Paint(int tri, Vector3 n, Vector3 diffuse)
    {
        if (Kind[tri] == 0)
            return new Vector3(Vector3.Dot(diffuse, new Vector3(0.3f, 0.59f, 0.11f)) * 0.92f + 0.04f);      // calm: the lit material in grey
        float facing = 0.72f + 0.28f * (0.5f + 0.5f * n.Z);
        if (Kind[tri] == 2) return BridgeBlue * facing;
        float s = (float)SinLimit, x = Math.Clamp((Down[tri] - s) / (1 - s), 0, 1);
        return Vector3.Lerp(Amber, Red, x * x * (3 - 2 * x)) * facing;                                       // amber at the limit, red when level
    }

    /// <summary>
    /// The results as lines of NAME VALUE..., numbers in mm with a point for decimals:
    ///   LIMIT_DEG 45
    ///   BED_Z_MM, SIZE_MM (x y z), TRIANGLES
    ///   OVERHANG_AREA_MM2, OVERHANG_SPOTS (how many), BRIDGE_AREA_MM2, BRIDGE_SPOTS
    ///   OVERHANG_SPOT / BRIDGE_SPOT area=… x=… y=… z=… top=… w=… d=…   (the 50 largest of each; x, y the middle of the
    ///   spot's box, z and top its bottom and top above the bed, w × d its size)
    /// </summary>
    public void Report(StringBuilder o, Mesh m)
    {
        static string F(double v, int digits = 1) => Math.Round(v, digits).ToString("0." + new string('0', digits), CultureInfo.InvariantCulture);
        o.Append("LIMIT_DEG ").Append(F(Limit, Limit == Math.Round(Limit) ? 0 : 1)).Append('\n');
        o.Append("BED_Z_MM ").Append(F(BedZ, 3)).Append('\n');
        o.Append("SIZE_MM ").Append(F(Max.X - Min.X)).Append(' ').Append(F(Max.Y - Min.Y)).Append(' ').Append(F(Max.Z - Min.Z)).Append('\n');
        o.Append("TRIANGLES ").Append(m.TriCount).Append('\n');
        o.Append("OVERHANG_AREA_MM2 ").Append(F(OverhangArea)).Append('\n');
        o.Append("OVERHANG_SPOTS ").Append(Overhangs.Count).Append('\n');
        o.Append("BRIDGE_AREA_MM2 ").Append(F(BridgeArea)).Append('\n');
        o.Append("BRIDGE_SPOTS ").Append(Bridges.Count).Append('\n');
        foreach (var (name, list) in (ReadOnlySpan<(string, List<Spot>)>)[("OVERHANG_SPOT", Overhangs), ("BRIDGE_SPOT", Bridges)])
            for (int i = 0; i < list.Count && i < Listed; i++)
            {
                var s = list[i];
                o.Append(name).Append(" area=").Append(F(s.Area)).Append(" x=").Append(F(s.X)).Append(" y=").Append(F(s.Y))
                    .Append(" z=").Append(F(s.Z)).Append(" top=").Append(F(s.Top)).Append(" w=").Append(F(s.W)).Append(" d=").Append(F(s.D)).Append('\n');
            }
    }
}
