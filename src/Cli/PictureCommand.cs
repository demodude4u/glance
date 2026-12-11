using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Glance;

internal static partial class Cli
{
    // ───────────────────────── picture ─────────────────────────

    /// <summary>The named views: the viewer's own (keys 0 to 6), as yaw and pitch.</summary>
    public static (float Yaw, float Pitch) ViewAngles(string view) => view switch
    {
        "front" => (-MathF.PI / 2, 0), "back" => (MathF.PI / 2, 0), "left" => (MathF.PI, 0), "right" => (0, 0),
        "top" => (-MathF.PI / 2, MathF.PI / 2), "bottom" => (-MathF.PI / 2, -MathF.PI / 2),
        _ => (Raster.IsoYaw, Raster.IsoPitch),
    };

    static readonly string[] SheetViews = ["iso", "front", "right", "top", "back", "left", "bottom"];

    public static Vector3? BackgroundColor(string bg) => bg switch
    {
        "transparent" => null,
        "white" => Vector3.One,
        "light" => new Vector3(0.93f, 0.94f, 0.95f),
        "dark" => new Vector3(0x30 / 255f, 0x34 / 255f, 0x3B / 255f),
        _ => new Vector3(int.Parse(bg[1..3], NumberStyles.HexNumber) / 255f, int.Parse(bg[3..5], NumberStyles.HexNumber) / 255f, int.Parse(bg[5..7], NumberStyles.HexNumber) / 255f),
    };

    static int PictureCommand(Options o)
    {
        if (o.Files.Count == 0) throw Options.Usage("picture needs a model file.", "glance-cli picture part.stl --view front --out front.png");
        if (o.Out == null) throw Options.Usage("picture needs --out: a .png file, or a folder for several pictures.", "glance-cli picture part.stl --sheet --out part.png");
        if (!IsSingle(o)) return Batch(o, "picture");
        return Single(o, () =>
        {
            Model model = Model.Open(o.Files[0], o, facts: false);
            var shots = Pictures(model, o);
            Emit(w => WritePictures(w, model, o, shots));
            return ExitOk;
        });
    }

    /// <summary>One picture made: where it went (or its bytes when it goes back inline) and what it shows.</summary>
    public sealed class Made
    {
        public string Name = "", View = "";
        public string? Path; public byte[]? Png;
        public int Width, Height;
        public List<(string View, int X, int Y, int W, int H, Vector3 Right, Vector3 Up)> Cells = new();
        public double Ms;
    }

    /// <summary>The section plane for a model, in its own axes, from --section (x, y or z, then =mm or @fraction) and --flip.</summary>
    public static Vector4? SectionPlane(Mesh m, Options o, out string axisName, out float at)
    {
        axisName = ""; at = float.NaN;
        if (o.Section == null) return null;
        string s = o.Section;
        int a = s[0] - 'x';
        axisName = s[..1].ToUpperInvariant();
        float lo = a == 0 ? m.Min.X : a == 1 ? m.Min.Y : m.Min.Z, hi = a == 0 ? m.Max.X : a == 1 ? m.Max.Y : m.Max.Z;
        float frac = 0.5f;
        if (s.Length > 1)
        {
            if (!float.TryParse(s[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || s[1] is not ('=' or '@'))
                throw Options.Usage("--section takes x, y or z, then optionally =mm (z=5) or @fraction (z@0.25).");
            if (s[1] == '@') { if (v < 0 || v > 1) throw Options.Usage("A section's @fraction runs from 0 to 1."); frac = v; at = lo + (hi - lo) * v; }
            else at = v;
        }
        if (float.IsNaN(at)) at = lo + (hi - lo) * frac;
        if (at < lo || at > hi)
            throw Options.Usage($"The section at {axisName} = {at:0.###} mm misses the part, which runs from {lo:0.###} to {hi:0.###} mm along {axisName}.");
        Vector3 n = a == 0 ? Vector3.UnitX : a == 1 ? Vector3.UnitY : Vector3.UnitZ;
        return o.SectionFlip ? new Vector4(n, -at) : new Vector4(-n, at);       // the viewer's convention: keep what is below, or above when flipped
    }

    static List<Made> Pictures(Model model, Options o)
    {
        Mesh m = model.Mesh;
        Vector4? clip = SectionPlane(m, o, out string axis, out _);
        var views = new List<string>(o.Views);
        if (views.Count == 0)
        {
            if (o.Sheet) views.AddRange(SheetViews);
            else
            {
                views.Add("iso");
                // A section is best seen face on: the view from the side that was cut away.
                if (clip.HasValue) views.Add(axis switch { "X" => o.SectionFlip ? "left" : "right", "Y" => o.SectionFlip ? "front" : "back", _ => o.SectionFlip ? "bottom" : "top" });
            }
        }
        var shot = new Shot { Edges = o.Style == "edges", Clip = clip.HasValue ? [clip] : null };
        Vector3? bg = BackgroundColor(o.Background);
        string stem = System.IO.Path.GetFileNameWithoutExtension(model.Path);
        var made = new List<Made>();

        if (o.Sheet)
        {
            // A contact sheet: every view in one image, four to a row, each labelled.
            bool fixedSize = o.Raw.Exists(r => r.StartsWith("--size", StringComparison.OrdinalIgnoreCase) || r.StartsWith("--width", StringComparison.OrdinalIgnoreCase));
            int cw = fixedSize ? o.Width : 400, ch = fixedSize ? o.Height : 300;
            int cols = Math.Min(4, views.Count), rows = (views.Count + cols - 1) / cols;
            if ((long)cols * cw > 4096 || (long)rows * ch > 4096) throw Options.Usage("That sheet would be over 4096 pixels across; give a smaller --size per view.");
            var sheet = new Canvas(cols * cw, rows * ch);
            var mk = new Made { Name = stem + "-sheet", View = "sheet", Width = sheet.Width, Height = sheet.Height };
            long t0 = Stopwatch.GetTimestamp();
            bool darkBg = bg is Vector3 b0 && b0.X + b0.Y + b0.Z < 1.2f;
            Vector3 ink = darkBg ? new Vector3(0.91f, 0.91f, 0.90f) : new Vector3(0.2f, 0.2f, 0.2f);
            Vector3 dim = darkBg ? new Vector3(0.62f, 0.68f, 0.73f) : new Vector3(0.44f, 0.5f, 0.56f);
            int k = Math.Clamp(Math.Min(cw, ch) / 150, 1, 4), band = 12 * k;          // the labels' strips above and below each view
            for (int i = 0; i < views.Count; i++)
            {
                (shot.Yaw, shot.Pitch) = ViewAngles(views[i]);
                shot.Width = cw; shot.Height = Math.Max(32, ch - 2 * band);
                byte[] px = Raster.Draw([m], shot, out int w, out int h, out var ax);
                int x = i % cols * cw, y = i / cols * ch;
                sheet.Put(px, w, h, x, y + band);
                mk.Cells.Add((views[i], x, y, cw, ch, ax.Right, ax.Up));
            }
            if (bg is Vector3 under) sheet.Under(under);
            foreach (var c in mk.Cells)
            {
                string label = c.View == "iso" ? "ISOMETRIC" : c.View.ToUpperInvariant();
                sheet.Text(label, c.X + 4 * k, c.Y + 4 * k, k, ink);
                Vector3 from = Vector3.Cross(c.Right, c.Up);                                     // towards the camera
                string axes = AxisName(c.Right).StartsWith('(')
                    ? $"SEEN FROM {(from.X >= 0 ? "+" : "-")}X {(from.Y >= 0 ? "+" : "-")}Y {(from.Z >= 0 ? "+" : "-")}Z"
                    : AxisName(c.Right) + " RIGHT  " + AxisName(c.Up) + " UP";
                sheet.Text(axes, c.X + 4 * k, c.Y + c.H - 11 * k, k, dim);
                if (c.X > 0) sheet.Rect(c.X, c.Y + 8, 1, c.H - 16, ink, 0.12f);                   // thin rules between the cells
                if (c.Y > 0) sheet.Rect(c.X + 8, c.Y, c.W - 16, 1, ink, 0.12f);
            }
            mk.Ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            Save(mk, sheet, o, stem + "-sheet");
            made.Add(mk);
            return made;
        }

        foreach (string view in views)
        {
            long t0 = Stopwatch.GetTimestamp();
            (shot.Yaw, shot.Pitch) = ViewAngles(view);
            shot.Width = o.Width; shot.Height = o.Height;
            byte[] px = Raster.Draw([m], shot, out int w, out int h, out var ax);
            var canvas = new Canvas(w, h);
            canvas.Put(px, w, h, 0, 0);
            if (bg is Vector3 under) canvas.Under(under);
            var mk = new Made { Name = stem + "-" + view, View = view, Width = w, Height = h };
            mk.Cells.Add((view, 0, 0, w, h, ax.Right, ax.Up));
            mk.Ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            Save(mk, canvas, o, stem + "-" + view, views.Count > 1);
            made.Add(mk);
        }
        return made;
    }

    /// <summary>--out -: the bytes go back in the JSON. A .png name: that file (with -view added when there are several). Otherwise a folder.</summary>
    static void Save(Made mk, Canvas c, Options o, string name, bool several = false)
    {
        byte[] png = c.ToPng();
        if (o.Out == "-") { mk.Png = png; return; }
        string target = System.IO.Path.GetFullPath(o.Out!);
        string path = target.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? several ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target)!, System.IO.Path.GetFileNameWithoutExtension(target) + "-" + mk.View + ".png") : target
            : System.IO.Path.Combine(target, name + ".png");
        if (o.OutputDir != null && !Model.Inside(path, o.OutputDir))
            throw new CliError("outside_output_dir", "Pictures may only be written inside the server's output folder.", ExitUsage, "Folder: " + o.OutputDir);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, png);
        }
        catch (Exception e) { throw new CliError("cannot_write", "Could not write the picture: " + e.Message, ExitFile, file: path); }
        mk.Path = path;
    }

    /// <summary>"+X" when a direction is one of the file's axes, otherwise its components.</summary>
    public static string AxisName(Vector3 v)
    {
        if (MathF.Abs(v.X) > 0.999f) return v.X > 0 ? "+X" : "-X";
        if (MathF.Abs(v.Y) > 0.999f) return v.Y > 0 ? "+Y" : "-Y";
        if (MathF.Abs(v.Z) > 0.999f) return v.Z > 0 ? "+Z" : "-Z";
        return string.Create(CultureInfo.InvariantCulture, $"({v.X:0.00} {v.Y:0.00} {v.Z:0.00})");
    }

    static void WritePictures(Utf8JsonWriter w, Model model, Options o, List<Made> made)
    {
        Mesh m = model.Mesh;
        w.WriteBoolean("ok", true);
        w.WriteString("command", "picture");
        w.WriteString("file", model.Path);
        w.WriteString("format", m.Format);
        Vector3 size = m.Max - m.Min;
        w.WriteStartObject("size_mm");
        Num(w, "x", size.X); Num(w, "y", size.Y); Num(w, "z", size.Z);
        w.WriteEndObject();
        w.WriteString("style", o.Style == "edges" ? "shaded with edge lines" : "shaded");
        w.WriteString("background", o.Background);
        WriteSection(w, m, o);
        w.WriteString("how_to_read", "Perspective views with the viewer's lighting. right/up say which of the file's axes run to the right of and up the picture; "
            + "looking_toward is the direction the camera looks. Edge lines mark sharp edges and the boundaries of CAD faces." + (o.Section != null ? " Hatched amber is the cut face of the section." : ""));
        w.WriteStartArray("pictures");
        foreach (Made mk in made)
        {
            w.WriteStartObject();
            if (mk.View == "sheet") w.WriteString("view", "sheet");                // otherwise CellInfo names the view
            if (mk.Path != null) w.WriteString("path", mk.Path);
            w.WriteNumber("width", mk.Width); w.WriteNumber("height", mk.Height);
            if (mk.View == "sheet")
            {
                w.WriteStartArray("cells");
                foreach (var c in mk.Cells) { w.WriteStartObject(); CellInfo(w, c); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            else CellInfo(w, mk.Cells[0]);
            Num(w, "draw_ms", mk.Ms, 1);
            if (mk.Png != null) w.WriteBase64String("png_base64", mk.Png);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartObject("timing_ms");
        Num(w, "read", model.ReadMs, 1); Num(w, "analysis", model.AnalysisMs, 1);
        w.WriteEndObject();
        WriteNotes(w, model.Notes);
    }

    static void CellInfo(Utf8JsonWriter w, (string View, int X, int Y, int W, int H, Vector3 Right, Vector3 Up) c)
    {
        w.WriteString("view", c.View);
        w.WriteNumber("x", c.X); w.WriteNumber("y", c.Y); w.WriteNumber("w", c.W); w.WriteNumber("h", c.H);
        w.WriteString("right", AxisName(c.Right));
        w.WriteString("up", AxisName(c.Up));
        w.WriteString("looking_toward", AxisName(-Vector3.Cross(c.Right, c.Up)));
    }

    static void WriteSection(Utf8JsonWriter w, Mesh m, Options o)
    {
        Vector4? plane = SectionPlane(m, o, out string axis, out float at);
        if (plane == null) { w.WriteNull("section"); return; }
        w.WriteStartObject("section");
        w.WriteString("axis", axis);
        Num(w, "at_mm", at);
        w.WriteString("kept", o.SectionFlip ? $"{axis} >= {at.ToString("0.###", CultureInfo.InvariantCulture)} mm" : $"{axis} <= {at.ToString("0.###", CultureInfo.InvariantCulture)} mm");
        w.WriteEndObject();
    }
}
