using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Glance;

/// <summary>
/// glance-cli.exe: what Glance knows about a model, with no window. Every command prints one JSON document on
/// standard output and nothing else; problems are JSON too ({"ok": false, "error": {...}}) with an exit code that
/// says what kind of problem it was. "glance-cli help" is the text for people, "glance-cli describe" the same for
/// programs, and "glance-cli mcp" runs the same commands as a Model Context Protocol server on stdin / stdout.
/// </summary>
internal static partial class Cli
{
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

    // Exit codes. They are part of the contract (see Describe.cs) and must not change meaning.
    public const int ExitOk = 0, ExitInternal = 1, ExitUsage = 2, ExitFile = 3, ExitTooLarge = 4, ExitTimeout = 5, ExitPartial = 6;

    static int Main(string[] args)
    {
        SetErrorMode(0x8003);                        // never a system error box
        Console.InputEncoding = new UTF8Encoding(false);
        try { return Run(args); }
        catch (CliError e) { return Fail(e); }
        catch (OutOfMemoryException) { return Fail(new CliError("out_of_memory", "Ran out of memory reading this model.", ExitTooLarge)); }
        catch (Exception e) { return Fail(new CliError("internal", "Unexpected error: " + e.Message, ExitInternal)); }
    }

    static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h" or "/?") { Console.Out.Write(HelpText()); Console.Out.Flush(); return ExitOk; }
        _compact |= Array.Exists(args, a => a.Equals("--compact", StringComparison.OrdinalIgnoreCase));      // before parsing: its errors are compact too
        string cmd = args[0].ToLowerInvariant();
        if (cmd is "version" or "--version") { Emit(w => { w.WriteBoolean("ok", true); w.WriteString("version", AppVersion.Full); }); return ExitOk; }
        if (cmd == "mcp") return Mcp.Serve(Options.Parse("mcp", args.AsSpan(1)));
        var o = Options.Parse(cmd, args.AsSpan(1));
        _compact |= o.Compact;
        return cmd switch
        {
            "describe" => Describe(o),
            "facts" => FactsCommand(o),
            "picture" => PictureCommand(o),
            "compare" => CompareCommand(o),
            "mcp-setup" => McpSetup(o),
            _ => throw new CliError("usage", $"Unknown command \"{args[0]}\".", ExitUsage, "Commands: facts, picture, compare, describe, mcp, mcp-setup, help, version."),
        };
    }

    // ───────────────────────── Output ─────────────────────────

    /// <summary>One line of JSON instead of an indented document (--compact; the MCP server asks for it).</summary>
    static bool _compact = Environment.GetEnvironmentVariable("GLANCE_CLI_COMPACT") == "1";

    public static byte[] Json(Action<Utf8JsonWriter> body, bool compact)
    {
        var buf = new MemoryStream();
        using (var w = new Utf8JsonWriter(buf, new JsonWriterOptions { Indented = !compact, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return buf.ToArray();
    }

    static void Emit(Action<Utf8JsonWriter> body)
    {
        byte[] b = Json(body, _compact);
        using var o = Console.OpenStandardOutput();
        o.Write(b); o.WriteByte((byte)'\n'); o.Flush();
    }

    static int Fail(CliError e)
    {
        Emit(w => { w.WriteBoolean("ok", false); WriteError(w, e); });
        return e.Exit;
    }

    public static void WriteError(Utf8JsonWriter w, CliError e)
    {
        w.WriteStartObject("error");
        w.WriteString("code", e.Code);
        w.WriteString("message", e.Message);
        if (e.Hint != null) w.WriteString("hint", e.Hint);
        if (e.File != null) w.WriteString("file", e.File);
        w.WriteEndObject();
    }

    /// <summary>A number rounded for people and programs alike: lengths to a ten-thousandth of a millimeter.</summary>
    public static void Num(Utf8JsonWriter w, string name, double v, int digits = 4)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) w.WriteNull(name);
        else w.WriteNumber(name, Math.Round(v, digits));
    }

    public static void Vec(Utf8JsonWriter w, string name, System.Numerics.Vector3 v, int digits = 4)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(Math.Round(v.X, digits)); w.WriteNumberValue(Math.Round(v.Y, digits)); w.WriteNumberValue(Math.Round(v.Z, digits));
        w.WriteEndArray();
    }

    // ───────────────────────── Time limit ─────────────────────────

    static volatile bool _late;

    /// <summary>
    /// The whole process gets this long. When the time is up a running STEP conversion is stopped, the answer is a
    /// timeout error, and the process ends whatever the readers are doing.
    /// </summary>
    static void StartClock(int ms)
    {
        new Thread(() =>
        {
            Thread.Sleep(ms);
            _late = true;
            Loaders.KillWorkers();
            Fail(new CliError("timeout", $"Gave up after {ms / 1000.0:0.#} s.", ExitTimeout, "Pass a larger --timeout (seconds), or try a smaller file."));
            Environment.Exit(ExitTimeout);
        }) { IsBackground = true, Name = "clock" }.Start();
    }

    public static bool Late() => _late;
}

/// <summary>A problem the caller can act on: a short machine code, a sentence, and what to do about it.</summary>
internal sealed class CliError(string code, string message, int exit, string? hint = null, string? file = null) : Exception(message)
{
    public string Code = code;
    public int Exit = exit;
    public string? Hint = hint;
    public string? File = file;
}
