using System.Numerics;
using System.Text.Json;

namespace Glance;

internal static partial class Cli
{
    // ───────────────────────── facts ─────────────────────────

    static int FactsCommand(Options o)
    {
        if (o.Files.Count == 0) throw Options.Usage("facts needs a model file (or several, or a folder).", "glance-cli facts part.step --material aluminum");
        if (IsSingle(o)) return Single(o, () =>
        {
            Model model = Model.Open(o.Files[0], o, facts: true);
            Emit(w => WriteFacts(w, model, o));
            return ExitOk;
        });
        return Batch(o, "facts");
    }

    /// <summary>One file and not a folder: done in this process. Anything else goes file by file through child processes.</summary>
    static bool IsSingle(Options o) => o.Files.Count == 1 && !Directory.Exists(o.Files[0]);

    static int Single(Options o, Func<int> work)
    {
        StartClock(o.TimeoutMs);
        try { return work(); }
        catch (CliError e) { e.File ??= o.Files.Count > 0 ? o.Files[0] : null; return Fail(e); }
    }

    public static void WriteFacts(Utf8JsonWriter w, Model model, Options o)
    {
        Mesh m = model.Mesh;
        PartFacts? f = model.Facts;
        bool analysed = m.Weld != null;
        w.WriteBoolean("ok", true);
        w.WriteString("command", "facts");
        w.WriteString("file", model.Path);
        w.WriteString("format", m.Format);
        w.WriteNumber("file_bytes", m.FileSize);

        w.WriteStartObject("units");
        w.WriteString("file_unit", m.FileUnit);
        w.WriteString("file_unit_name", Loaders.UnitLabel(m.FileUnit));
        w.WriteString("source", model.UnitSource);
        w.WriteString("how_decided", model.UnitHow);
        w.WriteString("reported_in", "Every length below is in millimeters (keys end in _mm, _mm2, _mm3); weights in grams.");
        w.WriteEndObject();

        w.WriteNumber("triangles", m.TriCount);
        w.WriteNumber("vertices", m.VertexCount);
        w.WriteString("up_axis", m.YUp ? "Y" : "Z");

        Vector3 size = m.Max - m.Min;
        w.WriteStartObject("size_mm");
        Num(w, "x", size.X); Num(w, "y", size.Y); Num(w, "z", size.Z);
        w.WriteEndObject();
        if (m.FileUnit != "mm")
        {
            float k = 1 / Loaders.UnitToMm(m.FileUnit);
            w.WriteStartObject("size_in_file_unit");
            w.WriteString("unit", m.FileUnit);
            Num(w, "x", size.X * k, 5); Num(w, "y", size.Y * k, 5); Num(w, "z", size.Z * k, 5);
            w.WriteEndObject();
        }
        w.WriteStartObject("bounding_box_mm");
        Vec(w, "min", m.Min); Vec(w, "max", m.Max);
        w.WriteEndObject();

        if (f != null && analysed)
        {
            w.WriteStartObject("stock_mm");
            Num(w, "length", f.Stock.X); Num(w, "width", f.Stock.Y); Num(w, "thickness", f.Stock.Z);
            w.WriteBoolean("turned", f.StockTurned);
            w.WriteString("meaning", f.StockTurned
                ? "The smallest box the part fits in when it may be turned; it is smaller than the box along the file's own axes."
                : "The smallest box the part fits in; it lies along the file's own axes.");
            w.WriteEndObject();
        }
        else w.WriteNull("stock_mm");

        if (analysed) Num(w, "surface_area_mm2", m.Area, 3); else w.WriteNull("surface_area_mm2");
        if (analysed) w.WriteBoolean("watertight", m.Closed); else w.WriteNull("watertight");
        if (analysed) w.WriteNumber("open_edges", m.OpenEdges); else w.WriteNull("open_edges");
        bool solid = analysed && m.Closed;
        if (solid) Num(w, "volume_mm3", m.Volume, 3); else w.WriteNull("volume_mm3");
        if (analysed && !m.Closed) model.Notes.Add("The mesh is not watertight, so it has no volume and no weight.");

        // Weight: for the material asked for, or for every known material when none was.
        double density = o.Density;
        string matName = "Custom", matKey = "custom";
        if (o.Material != null) foreach (var mat in Facts.Materials) if (mat.Key == o.Material) { density = mat.Density; matName = mat.Name; matKey = mat.Key; }
        if (density > 0)
        {
            w.WriteStartObject("weight");
            w.WriteString("material", matKey);
            w.WriteString("material_name", matName);
            Num(w, "density_g_per_cm3", density);
            if (solid) Num(w, "grams", Facts.Grams(m.Volume, density), 3); else w.WriteNull("grams");
            w.WriteEndObject();
        }
        else if (solid)
        {
            w.WriteStartObject("weight_by_material_g");
            foreach (var mat in Facts.Materials) Num(w, mat.Key, Facts.Grams(m.Volume, mat.Density), 3);
            w.WriteEndObject();
        }

        WriteHoles(w, f, o);

        w.WriteStartObject("timing_ms");
        Num(w, "read", model.ReadMs, 1); Num(w, "analysis", model.AnalysisMs, 1); Num(w, "facts", model.FactsMs, 1);
        w.WriteBoolean("from_step_cache", m.FromCache);
        w.WriteEndObject();
        WriteNotes(w, model.Notes);
    }

    static void WriteHoles(Utf8JsonWriter w, PartFacts? f, Options o)
    {
        w.WriteStartObject("holes");
        bool known = f is { HolesKnown: true };
        w.WriteBoolean("known", known);
        if (!known) { w.WriteNull("count"); w.WriteEndObject(); return; }
        w.WriteNumber("count", f!.HoleCount);
        w.WriteString("meaning", "Round holes: inward-facing cylindrical faces that go all the way round. Grouped by diameter. "
            + "center_mm is the middle of the hole along its axis; ends_mm are the centres of its two ends; axis is a unit vector in the file's axes.");
        int listed = 0;
        w.WriteStartArray("groups");
        foreach (HoleGroup g in f.Holes)
        {
            w.WriteStartObject();
            Num(w, "diameter_mm", g.Diameter);
            w.WriteNumber("count", g.Holes.Count);
            Num(w, "depth_mm", g.Depth);                                // null when the holes of this size differ in depth
            w.WriteStartArray("holes");
            foreach (var h in g.Holes)
            {
                if (listed++ >= o.MaxHoles) break;
                Vector3 axis = Canonical(h.Axis);
                w.WriteStartObject();
                Vec(w, "center_mm", h.Center);
                Vec(w, "axis", axis, 5);
                Num(w, "depth_mm", h.Depth);
                w.WriteStartArray("ends_mm");
                foreach (float e in (ReadOnlySpan<float>)[-0.5f, 0.5f])
                {
                    Vector3 p = h.Center + axis * (h.Depth * e);
                    w.WriteStartArray(); w.WriteNumberValue(Math.Round(p.X, 4)); w.WriteNumberValue(Math.Round(p.Y, 4)); w.WriteNumberValue(Math.Round(p.Z, 4)); w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (listed > o.MaxHoles) w.WriteString("truncated", $"Only the first {o.MaxHoles} holes are listed one by one (--max-holes); the groups and counts are complete.");
        w.WriteEndObject();
    }

    /// <summary>An axis has no direction of its own: point it along its largest component, positive.</summary>
    static Vector3 Canonical(Vector3 a)
    {
        float ax = MathF.Abs(a.X), ay = MathF.Abs(a.Y), az = MathF.Abs(a.Z);
        float big = ax >= ay && ax >= az ? a.X : ay >= az ? a.Y : a.Z;
        a = big < 0 ? -a : a;
        // Snap the tiny residue of a fitted axis to the file's axes when it is that close.
        if (MathF.Abs(a.X) > 0.99999f) return new Vector3(MathF.Sign(a.X), 0, 0);
        if (MathF.Abs(a.Y) > 0.99999f) return new Vector3(0, MathF.Sign(a.Y), 0);
        if (MathF.Abs(a.Z) > 0.99999f) return new Vector3(0, 0, MathF.Sign(a.Z));
        return a;
    }

    static void WriteNotes(Utf8JsonWriter w, List<string> notes)
    {
        w.WriteStartArray("notes");
        foreach (string n in notes) w.WriteStringValue(n);
        w.WriteEndArray();
    }
}
