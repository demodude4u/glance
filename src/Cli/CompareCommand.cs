using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Glance;

internal static partial class Cli
{
    // ───────────────────────── compare ─────────────────────────

    static int CompareCommand(Options o)
    {
        if (o.Files.Count != 2) throw Options.Usage("compare takes exactly two model files: the first (older) and the second (newer).", "glance-cli compare rev-a.step rev-b.step --picture diff.png");
        StartClock(o.TimeoutMs);
        try
        {
            Model a = Model.Open(o.Files[0], o, facts: true), b = Model.Open(o.Files[1], o, facts: true);
            Made? pic = o.Out != null ? ComparePicture(a, b, o) : null;
            Emit(w => WriteCompare(w, a, b, o, pic));
            return ExitOk;
        }
        catch (CliError e) { return Fail(e); }
    }

    /// <summary>A model's box in the world the viewer shows (Z up), where both models of a compare stand.</summary>
    static void WorldBox(Mesh m, out Vector3 lo, out Vector3 hi)
    {
        lo = m.Min; hi = m.Max;
        if (m.YUp) (lo, hi) = (new Vector3(lo.X, -hi.Z, lo.Y), new Vector3(hi.X, -lo.Z, hi.Y));
    }

    /// <summary>How close two surfaces must be to count as the same: about a thousandth of the pair's size, in a round number (AppCompare.cs).</summary>
    static float OverlayTolerance(float diag)
    {
        float v = MathF.Max(diag * 0.001f, 1e-9f);
        float e = MathF.Pow(10, MathF.Floor(MathF.Log10(v))), f = v / e;
        return (f < 1.5f ? 1 : f < 3.5f ? 2 : f < 7.5f ? 5 : 10) * e;
    }

    static Made ComparePicture(Model a, Model b, Options o)
    {
        WorldBox(a.Mesh, out var aMin, out var aMax); WorldBox(b.Mesh, out var bMin, out var bMax);
        float diag = (Vector3.Max(aMax, bMax) - Vector3.Min(aMin, bMin)).Length();
        var view = o.Views.Count > 0 ? o.Views[0] : "iso";
        var shot = new Shot { Edges = o.Style == "edges", Compare = true, Tolerance = OverlayTolerance(diag), Width = o.Width, Height = o.Height };
        (shot.Yaw, shot.Pitch) = ViewAngles(view);
        if (o.Section != null)
        {
            // One plane for both, given in the first model's axes (as in the viewer); the second gets it in its own.
            Vector4? p = SectionPlane(a.Mesh, o, out _, out _);
            Vector4? q = p;
            if (p is Vector4 pa && a.Mesh.YUp != b.Mesh.YUp)
            {
                Vector3 n = new(pa.X, pa.Y, pa.Z);
                Vector3 world = a.Mesh.YUp ? new Vector3(n.X, -n.Z, n.Y) : n;
                q = new Vector4(b.Mesh.YUp ? new Vector3(world.X, world.Z, -world.Y) : world, pa.W);
            }
            shot.Clip = [p, q];
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        byte[] px = Raster.Draw([a.Mesh, b.Mesh], shot, out int w, out int h, out var ax);
        var canvas = new Canvas(w, h);
        canvas.Put(px, w, h, 0, 0);
        canvas.Under(BackgroundColor(o.Background) ?? Vector3.One);

        // The legend, so that the picture explains itself.
        int k = Math.Clamp(Math.Min(w, h) / 300, 1, 3), y = 6 * k;
        string Name(Model m) { string s = Path.GetFileName(m.Path); return s.Length > 34 ? s[..33] + "~" : s; }
        foreach (var (color, text) in new[] { (Raster.FirstOnly, "ONLY IN 1  " + Name(a)), (Raster.SecondOnly, "ONLY IN 2  " + Name(b)), (Raster.Shared, "IN BOTH") })
        {
            canvas.Rect(6 * k, y, 8 * k, 8 * k, color, 1);
            canvas.Text(text, 18 * k, y + k / 2, k, new Vector3(0.2f));
            y += 11 * k;
        }
        var mk = new Made { Name = "compare", View = view, Width = w, Height = h };
        mk.Cells.Add((view, 0, 0, w, h, ax.Right, ax.Up));
        mk.Ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Save(mk, canvas, o, Path.GetFileNameWithoutExtension(a.Path) + "-vs-" + Path.GetFileNameWithoutExtension(b.Path));
        return mk;
    }

    static void WriteCompare(Utf8JsonWriter w, Model a, Model b, Options o, Made? pic)
    {
        Mesh ma = a.Mesh, mb = b.Mesh;
        w.WriteBoolean("ok", true);
        w.WriteString("command", "compare");
        foreach (var (key, m) in new[] { ("first", a), ("second", b) })
        {
            w.WriteStartObject(key);
            w.WriteString("file", m.Path);
            w.WriteString("format", m.Mesh.Format);
            w.WriteString("file_unit", m.Mesh.FileUnit);
            w.WriteString("unit_source", m.UnitSource);
            w.WriteString("up_axis", m.Mesh.YUp ? "Y" : "Z");
            w.WriteEndObject();
        }
        // One frame for both. Files that stand the same way up are compared in their own axes; a Z-up file (STL, STEP)
        // against a Y-up one (OBJ, glTF) in the viewer's frame, Z up, where the Y-up file's Y becomes Z.
        bool world = ma.YUp != mb.YUp;
        Func<Mesh, Vector3, Vector3> frame = (m, v) => world && m.YUp ? new Vector3(v.X, -v.Z, v.Y) : v;
        w.WriteString("axes", world ? "z_up" : "file");
        w.WriteString("reported_in", "Lengths in mm, areas mm2, volumes mm3, weights g. change = second - first. "
            + (world ? "One file is Y-up and the other Z-up, so sizes and places are in one frame with Z up (the Y-up file's Y is Z there, and its Z is -Y)."
                     : "Sizes and places are along the files' own axes."));

        double density = o.Density;
        if (o.Material != null) foreach (var mat in Facts.Materials) if (mat.Key == o.Material) density = mat.Density;

        w.WriteStartArray("rows");
        void Row(string q, double? x, double? y, int digits = 4)
        {
            w.WriteStartObject();
            w.WriteString("quantity", q);
            if (x is double xv) Num(w, "first", xv, digits); else w.WriteNull("first");
            if (y is double yv) Num(w, "second", yv, digits); else w.WriteNull("second");
            if (x is double x2 && y is double y2)
            {
                Num(w, "change", y2 - x2, digits);
                if (Math.Abs(x2) > 1e-12) Num(w, "change_percent", (y2 - x2) / Math.Abs(x2) * 100, 2); else w.WriteNull("change_percent");
                w.WriteBoolean("same", Math.Abs(y2 - x2) <= Math.Max(Math.Abs(x2), Math.Abs(y2)) * 1e-5 + Math.Pow(10, -digits));
            }
            w.WriteEndObject();
        }
        Vector3 sa = Vector3.Abs(frame(ma, ma.Max - ma.Min)), sb = Vector3.Abs(frame(mb, mb.Max - mb.Min));
        Row("size_x_mm", sa.X, sb.X); Row("size_y_mm", sa.Y, sb.Y); Row("size_z_mm", sa.Z, sb.Z);
        PartFacts? fa = a.Facts, fb = b.Facts;
        bool an = ma.Weld != null, bn = mb.Weld != null;
        Row("stock_length_mm", an ? fa?.Stock.X : null, bn ? fb?.Stock.X : null);
        Row("stock_width_mm", an ? fa?.Stock.Y : null, bn ? fb?.Stock.Y : null);
        Row("stock_thickness_mm", an ? fa?.Stock.Z : null, bn ? fb?.Stock.Z : null);
        Row("surface_area_mm2", an ? ma.Area : null, bn ? mb.Area : null, 3);
        Row("volume_mm3", an && ma.Closed ? ma.Volume : null, bn && mb.Closed ? mb.Volume : null, 3);
        if (density > 0) Row("weight_g", an && ma.Closed ? Facts.Grams(ma.Volume, density) : null, bn && mb.Closed ? Facts.Grams(mb.Volume, density) : null, 3);
        Row("triangles", ma.TriCount, mb.TriCount, 0);
        Row("holes", fa is { HolesKnown: true } ? fa.HoleCount : null, fb is { HolesKnown: true } ? fb.HoleCount : null, 0);
        w.WriteEndArray();
        w.WriteStartObject("watertight");
        if (an) w.WriteBoolean("first", ma.Closed); else w.WriteNull("first");
        if (bn) w.WriteBoolean("second", mb.Closed); else w.WriteNull("second");
        w.WriteEndObject();

        // Placement: are they in the same place, as the files stand?
        WorldBox(ma, out var aMin, out var aMax); WorldBox(mb, out var bMin, out var bMax);
        float shared = Facts.SharedFraction(aMin, aMax, bMin, bMax);
        float da = (aMax - aMin).Length(), db = (bMax - bMin).Length();
        string? unitNote = Facts.UnitMixUp(da, db, "the first", "the second");
        w.WriteStartObject("placement");
        w.WriteBoolean("same_place", shared >= 0.5f);
        Num(w, "box_overlap", shared, 3);
        Num(w, "centers_apart_mm", ((bMin + bMax) * 0.5f - (aMin + aMax) * 0.5f).Length());
        Vec(w, "min_corner_moved_mm", bMin - aMin);
        w.WriteString("meaning", "same_place: their boxes, as the files place them, share at least half of the smaller one along every axis. Nothing is moved or aligned to make them fit.");
        if (unitNote != null) w.WriteString("units_warning", unitNote);
        w.WriteEndObject();

        CompareHoles(w, fa, fb, MathF.Max(da, db), v => frame(ma, v), v => frame(mb, v));

        if (pic != null)
        {
            w.WriteStartObject("picture");
            if (pic.Path != null) w.WriteString("path", pic.Path);
            w.WriteNumber("width", pic.Width); w.WriteNumber("height", pic.Height);
            CellInfo(w, pic.Cells[0]);
            w.WriteString("how_to_read", "Both models drawn together from one camera. Blue: surface only the first has. Amber: only the second. Grey: both have a surface there, within "
                + OverlayTolerance((Vector3.Max(aMax, bMax) - Vector3.Min(aMin, bMin)).Length()).ToString("0.####", CultureInfo.InvariantCulture)
                + " mm. Judged per pixel on what is visible from this view, so a change hidden behind other surfaces does not show; try other views."
                + (shared < 0.5f ? " The two are not in the same place, so most of each shows in its own colour." : ""));
            if (pic.Png != null) w.WriteBase64String("png_base64", pic.Png);
            w.WriteEndObject();
        }
        var notes = new List<string>();
        foreach (string n in a.Notes) notes.Add("first: " + n);
        foreach (string n in b.Notes) notes.Add("second: " + n);
        if (a.UnitSource == "assumed" || b.UnitSource == "assumed") notes.Add("At least one file's unit was assumed from its size; if the sizes differ by 25.4, check the units.");
        WriteNotes(w, notes);
    }

    /// <summary>Holes matched by diameter, axis and place: the same in both, only in the first (removed), only in the second (added).</summary>
    static void CompareHoles(Utf8JsonWriter w, PartFacts? fa, PartFacts? fb, float diag, Func<Vector3, Vector3> toA, Func<Vector3, Vector3> toB)
    {
        w.WriteStartObject("holes");
        if (fa is not { HolesKnown: true } || fb is not { HolesKnown: true }) { w.WriteBoolean("known", false); w.WriteEndObject(); return; }
        w.WriteBoolean("known", true);
        var la = new List<(double D, (Vector3 Center, Vector3 Axis, float Radius, float Depth) H)>();
        var lb = new List<(double D, (Vector3 Center, Vector3 Axis, float Radius, float Depth) H)>();
        foreach (var g in fa.Holes) foreach (var h in g.Holes) la.Add((g.Diameter, (toA(h.Center), toA(h.Axis), h.Radius, h.Depth)));
        foreach (var g in fb.Holes) foreach (var h in g.Holes) lb.Add((g.Diameter, (toB(h.Center), toB(h.Axis), h.Radius, h.Depth)));
        float near = MathF.Max(diag * 1e-4f, 0.01f);
        bool[] used = new bool[lb.Count];
        int same = 0;
        var removed = new List<(double, Vector3, float)>(); var changedDepth = new List<(double, Vector3, float, float)>();
        foreach (var (d, h) in la)
        {
            int hit = -1;
            for (int j = 0; j < lb.Count && hit < 0; j++)
            {
                var (d2, h2) = lb[j];
                if (used[j] || Math.Abs(d2 - d) > Math.Max(0.01, d * 0.002) || MathF.Abs(Vector3.Dot(h.Axis, h2.Axis)) < 0.9995f) continue;
                Vector3 off = h2.Center - h.Center; off -= h.Axis * Vector3.Dot(off, h.Axis);          // along the axis is depth, not place
                if (off.Length() <= near) hit = j;
            }
            if (hit < 0) { removed.Add((d, h.Center, h.Depth)); continue; }
            used[hit] = true; same++;
            if (MathF.Abs(lb[hit].H.Depth - h.Depth) > MathF.Max(0.01f, h.Depth * 0.002f)) changedDepth.Add((d, h.Center, h.Depth, lb[hit].H.Depth));
        }
        w.WriteNumber("same", same);
        void List(string name, IEnumerable<(double D, Vector3 C, float Depth)> items)
        {
            w.WriteStartArray(name);
            foreach (var (d, c, depth) in items) { w.WriteStartObject(); Num(w, "diameter_mm", d); Vec(w, "center_mm", c); Num(w, "depth_mm", depth); w.WriteEndObject(); }
            w.WriteEndArray();
        }
        List("only_in_first", removed);
        List("only_in_second", lb.Where((_, j) => !used[j]).Select(x => (x.D, x.H.Center, x.H.Depth)));
        w.WriteStartArray("depth_changed");
        foreach (var (d, c, d1, d2) in changedDepth) { w.WriteStartObject(); Num(w, "diameter_mm", d); Vec(w, "center_mm", c); Num(w, "first_depth_mm", d1); Num(w, "second_depth_mm", d2); w.WriteEndObject(); }
        w.WriteEndArray();
        w.WriteString("meaning", "Holes are the same when diameter, axis and place across the axis match; a hole that moved or changed size shows as one only in the first and one only in the second.");
        w.WriteEndObject();
    }
}
