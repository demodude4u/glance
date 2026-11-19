using System.Diagnostics;
using System.Numerics;

namespace Glance;

/// <summary>One model read the way the viewer reads it, with the units decided and explained, analysed and measured.</summary>
internal sealed class Model
{
    public string Path = "";
    public Mesh Mesh = null!;
    public PartFacts? Facts;
    public double ReadMs, AnalysisMs, FactsMs;
    public string UnitSource = "";      // stated | assumed | user_choice | standard | command_line
    public string UnitHow = "";         // one sentence on how the unit was decided
    public readonly List<string> Notes = new();

    /// <summary>Checks that the file can be read at all, before anything is loaded: present, a known kind, not too large, allowed.</summary>
    public static string Check(string file, Options o)
    {
        string path;
        try { path = System.IO.Path.GetFullPath(file); }
        catch { throw new CliError("not_found", $"\"{file}\" is not a usable file name.", Cli.ExitFile, file: file); }
        if (o.ReadRoots.Count > 0 && !o.ReadRoots.Exists(r => Inside(path, r)))
            throw new CliError("outside_read_root", "This file is outside the folders this server was allowed to read.", Cli.ExitUsage,
                "Allowed: " + string.Join("; ", o.ReadRoots), file);
        if (Directory.Exists(path))
            throw new CliError("is_folder", "This is a folder; give a model file.", Cli.ExitUsage, "The facts command takes a folder when it is given as one of several inputs, or with --recursive.", path);
        if (!File.Exists(path)) throw new CliError("not_found", "There is no such file.", Cli.ExitFile, "Check the path; relative paths are taken from the current folder.", path);
        if (!Loaders.Supported(path))
            throw new CliError("unsupported_format", $"Glance does not read \"{System.IO.Path.GetExtension(path)}\" files.", Cli.ExitFile,
                "Supported: " + string.Join(" ", Loaders.Extensions), path);
        long len = new FileInfo(path).Length;
        if (len == 0) throw new CliError("unreadable", "The file is empty.", Cli.ExitFile, file: path);
        if (len > o.MaxBytes)
            throw new CliError("too_large", $"The file is {len / 1048576.0:0.0} MB; the limit is {o.MaxBytes / 1048576.0:0} MB.", Cli.ExitTooLarge,
                "Pass a larger --max-mb if the machine has the memory for it.", path);
        return path;
    }

    public static bool Inside(string path, string root)
    {
        string r = root.TrimEnd('\\', '/') + "\\";
        return path.StartsWith(r, StringComparison.OrdinalIgnoreCase) || string.Equals(path, root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    public static Model Open(string file, Options o, bool facts)
    {
        string path = Check(file, o);
        var model = new Model { Path = path };
        TestMisbehave(path);
        long t0 = Stopwatch.GetTimestamp();
        Mesh m;
        try { m = Loaders.Load(path, _ => { }, Cli.Late); }
        catch (OperationCanceledException) { throw new CliError("timeout", "Ran out of time converting this file.", Cli.ExitTimeout, "Pass a larger --timeout (seconds).", path); }
        catch (OutOfMemoryException) { throw new CliError("out_of_memory", "Ran out of memory reading this model.", Cli.ExitTooLarge, file: path); }
        catch (InvalidOperationException e) { throw new CliError("reader_missing", e.Message, Cli.ExitInternal, "Reinstall Glance; glance-cli has to sit in the Glance folder beside the step folder.", path); }
        catch (Exception e) { throw new CliError("unreadable", e.Message is { Length: > 0 } msg ? msg : "The file could not be read.", Cli.ExitFile, "The file may be damaged or not really of the kind its name says.", path); }
        model.Mesh = m;
        model.ReadMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        model.DecideUnits(o.Units);
        if (MaxSide(m) > 1e7f)
            model.Notes.Add("This model is over 10 km across. The file is most likely damaged, or not the kind of file its name says; its numbers cannot be trusted.");

        long t1 = Stopwatch.GetTimestamp();
        Analysis.Run(m);
        model.AnalysisMs = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        if (m.Weld == null) model.Notes.Add($"The model has {m.TriCount:N0} triangles, more than the analysis takes (6,000,000): no area, volume, watertight check, stock size or holes.");
        if (facts)
        {
            long t2 = Stopwatch.GetTimestamp();
            model.Facts = Glance.Facts.Compute(m);
            model.FactsMs = Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
        }
        return model;
    }

    /// <summary>Records how the unit was decided, and applies --units when it was given.</summary>
    void DecideUnits(string? given)
    {
        Mesh m = Mesh;
        string fmt = m.Format;
        float largest = MaxSide(m) / Loaders.UnitToMm(m.FileUnit);
        switch (fmt)
        {
            case "STL" or "OBJ" or "PLY":
                (UnitSource, UnitHow) = m.UnitSource switch
                {
                    0 => ("stated", $"{fmt} files carry no units, but this one names its unit in its header ({Loaders.UnitLabel(m.FileUnit)})."),
                    2 => ("user_choice", $"Chosen for this file in the Glance viewer (Fix units) and remembered there."),
                    _ => ("assumed", m.FileUnit == "in"
                        ? $"{fmt} files carry no units. The largest size is {largest:0.###}, under 6, so it was taken as inches (a part of a few millimeters is less likely)."
                        : $"{fmt} files carry no units. The largest size is {largest:0.###}, so it was taken as millimeters."),
                };
                break;
            case "glTF" or "GLB":
                if (m.UnitSource == 2 && m.FileUnit != "m") (UnitSource, UnitHow) = ("user_choice", "Chosen for this file in the Glance viewer (Fix units) and remembered there; glTF is meters by its standard.");
                else (UnitSource, UnitHow) = ("standard", "glTF is in meters by its standard.");
                if (m.UnitDoubt) Notes.Add("This model is over 10 m across as meters. CAD exporters often write millimeters into glTF unchanged; if so, pass --units mm.");
                break;
            case "3MF":
                (UnitSource, UnitHow) = ("stated", $"The 3MF file states its unit ({Loaders.UnitLabel(m.FileUnit)}).");
                break;
            default:
                m.FileUnit = "mm";
                (UnitSource, UnitHow) = ("stated", "STEP and IGES files carry their own units; the OpenCASCADE reader converts the geometry to millimeters.");
                break;
        }

        if (given == null || given == m.FileUnit) return;
        float k = Loaders.UnitToMm(given) / Loaders.UnitToMm(m.FileUnit);
        float[] p = m.Pos;
        for (int i = 0; i < p.Length; i++) p[i] *= k;
        m.Min *= k; m.Max *= k;
        UnitHow = $"Given on the command line (--units {given}); Glance alone would have read it as {Loaders.UnitLabel(m.FileUnit)}: {UnitHow}";
        m.FileUnit = given;
        UnitSource = "command_line";
    }

    /// <summary>
    /// Test hook: GLANCE_TEST_CLI = hang, crash or memory makes reading a file whose name contains "misbehave" go
    /// wrong on purpose, so the tests can watch the time limit, a batch and the MCP server cope (tools\test_cli.py).
    /// </summary>
    static unsafe void TestMisbehave(string path)
    {
        if (!System.IO.Path.GetFileName(path).Contains("misbehave", StringComparison.OrdinalIgnoreCase)) return;
        switch (Environment.GetEnvironmentVariable("GLANCE_TEST_CLI"))
        {
            case "hang": Thread.Sleep(Timeout.Infinite); break;
            case "crash": *(int*)0x7FFF_0000_1000 = 1; break;
            case "memory":
                var hoard = new List<byte[]>();
                for (int i = 0; i < 160; i++) { var block = new byte[64 << 20]; Array.Fill(block, (byte)1); hoard.Add(block); }
                break;
        }
    }

    static float MaxSide(Mesh m) { Vector3 s = m.Max - m.Min; return MathF.Max(s.X, MathF.Max(s.Y, s.Z)); }
}
