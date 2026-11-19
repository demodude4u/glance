using System.Text.Json;

namespace Glance;

internal static partial class Cli
{
    /// <summary>
    /// Several files, or folders: each file in a child process of its own (Runner), one after another, and every
    /// answer gathered into {"results": [...]}. A file that fails is a result with "ok": false; the others still come.
    /// </summary>
    static int Batch(Options o, string command)
    {
        List<string> files = Expand(o.Files, o.Recursive, o.MaxFiles, out bool cut);
        if (files.Count == 0) throw new CliError("no_models", "No model files were found there.", ExitFile, "Supported: " + string.Join(" ", Loaders.Extensions));

        // A picture of several files: each goes to its own PNG in the --out folder.
        string? outDir = null;
        if (command == "picture")
        {
            if (o.Out == null) throw Options.Usage("Pictures of several files need --out naming a folder to put them in.");
            outDir = Path.GetFullPath(o.Out);
            Directory.CreateDirectory(outDir);
        }

        var results = new List<JsonDocument>();
        int failed = 0;
        foreach (string file in files)
        {
            var args = new List<string> { command, file };
            foreach (string r in o.Raw) if (!r.StartsWith("--out=", StringComparison.OrdinalIgnoreCase)) args.Add(r);
            if (outDir != null) args.Add("--out=" + outDir);                    // each file's pictures go in as <model>-<view>.png
            args.Add("--compact");
            var run = Runner.Run(args, o.TimeoutMs + 10_000);
            JsonDocument doc = Runner.Answer(run, file, o.TimeoutMs);
            if (!doc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean()) failed++;
            results.Add(doc);
        }

        Emit(w =>
        {
            w.WriteBoolean("ok", failed == 0);
            w.WriteString("command", command);
            w.WriteNumber("count", files.Count);
            w.WriteNumber("failed", failed);
            if (cut) w.WriteString("truncated", $"Only the first {o.MaxFiles} files were read (--max-files).");
            w.WriteStartArray("results");
            foreach (var d in results) d.RootElement.WriteTo(w);
            w.WriteEndArray();
        });
        return failed == 0 ? ExitOk : failed == files.Count ? ExitFile : ExitPartial;
    }

    /// <summary>Files as given, and the model files in folders as given (with their subfolders when asked), sorted by name.</summary>
    public static List<string> Expand(List<string> inputs, bool recursive, int max, out bool cut)
    {
        var files = new List<string>();
        foreach (string input in inputs)
        {
            string full = Path.GetFullPath(input);
            if (Directory.Exists(full))
            {
                var found = Directory.EnumerateFiles(full, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(Loaders.Supported).ToList();
                found.Sort(StringComparer.OrdinalIgnoreCase);
                files.AddRange(found);
            }
            else files.Add(full);                                   // a missing or unsupported file is reported as its own result
        }
        cut = files.Count > max;
        if (cut) files.RemoveRange(max, files.Count - max);
        return files;
    }
}
