using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Glance;

/// <summary>
/// glance-cli mcp: the commands as a Model Context Protocol server on stdin / stdout, written by hand (no SDK).
///
/// It answers both eras of the protocol, because the Claude apps run either: the current revision, 2026-07-28, in
/// which every request carries its protocol version in _meta and the server answers server/discover; and the older
/// revisions (2025-11-25 back to 2024-11-05), which open with initialize. Messages are one JSON object per line.
///
/// Every tool call runs in a child glance-cli process inside a job (Runner): a damaged file, a hang or a memory hog
/// ends that one call with an error, never the server. The server writes nothing except pictures, and only into the
/// folder named by --output-dir; with --read-root it reads only below the folders named. (Converting a STEP or IGES
/// file also fills Glance's own cache in %LOCALAPPDATA%\Glance, as the viewer does.)
/// </summary>
internal static partial class Mcp
{
    public const string Modern = "2026-07-28";
    static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    static Options _o = null!;
    static readonly object _out = new();
    static Stream _stdout = null!;
    static readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    static readonly SemaphoreSlim _slots = new(2);              // two calls at once; more wait their turn

    public static int Serve(Options o)
    {
        _o = o;
        if (o.OutputDir != null) Directory.CreateDirectory(o.OutputDir);
        _stdout = Console.OpenStandardOutput();
        Log($"glance-cli {AppVersion.Full} MCP server: protocol {Modern} and {string.Join(", ", Legacy)}"
            + (o.OutputDir != null ? $"; pictures may be saved in {o.OutputDir}" : "; saves nothing")
            + (o.ReadRoots.Count > 0 ? $"; reads only below {string.Join("; ", o.ReadRoots)}" : ""));
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var work = new List<Task>();
        while (input.ReadLine() is string line)
        {
            if (line.Length == 0) continue;
            if (line.Length > 1 << 20) { Error(null, -32600, "Request too large."); continue; }
            work.RemoveAll(t => t.IsCompleted);
            var t = Handle(line);
            if (t != null) work.Add(t);
        }
        // stdin closed: the client is done. Calls still running are stopped (their jobs end their processes).
        foreach (var c in _running.Values) c.Cancel();
        Task.WaitAll(work.ToArray(), 3000);
        return 0;
    }

    static void Log(string s) { try { Console.Error.WriteLine(s); } catch { } }

    static readonly string? _trace = Environment.GetEnvironmentVariable("GLANCE_MCP_LOG");

    /// <summary>GLANCE_MCP_LOG names a file that gets one line per request: the method, and the revision it came under. For finding out what a client speaks.</summary>
    static void Trace(string method, JsonElement p)
    {
        if (_trace == null) return;
        string era = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty("io.modelcontextprotocol/protocolVersion", out var v) ? v.ToString()
            : method == "initialize" && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("protocolVersion", out var iv) ? "initialize " + iv : "-";
        try { lock (_out) File.AppendAllText(_trace, $"{DateTime.Now:HH:mm:ss.fff} {method} {era}\n"); } catch { }
    }

    // ───────────────────────── Messages ─────────────────────────

    static Task? Handle(string line)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(line); }
        catch { Error(null, -32700, "Parse error: each line must be one JSON-RPC message."); return null; }
        JsonElement m = doc.RootElement;
        if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("method", out var me) || me.ValueKind != JsonValueKind.String)
        {
            if (m.ValueKind == JsonValueKind.Object && !m.TryGetProperty("method", out _) && (m.TryGetProperty("result", out _) || m.TryGetProperty("error", out _)))
                return null;                                    // a response to nothing we asked: ignore
            Error(Id(m), -32600, "Invalid request: expected a JSON-RPC 2.0 object with a method.");
            return null;
        }
        string method = me.GetString()!;
        JsonElement? id = m.TryGetProperty("id", out var ie) ? ie.Clone() : null;
        JsonElement p = m.TryGetProperty("params", out var pe) && pe.ValueKind == JsonValueKind.Object ? pe.Clone() : default;
        Trace(method, p);

        if (id == null)                                         // a notification: never answered
        {
            if (method == "notifications/cancelled" && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("requestId", out var rid)
                && _running.TryGetValue(rid.ToString(), out var cts))
                cts.Cancel();
            return null;
        }

        // Which era: a request that carries the current revision's _meta is served by it; anything else by the older ones.
        bool modern = false;
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty("io.modelcontextprotocol/protocolVersion", out var pv))
        {
            modern = true;
            if (pv.GetString() != Modern)
            {
                Error(id, -32022, "Unsupported protocol version", w =>
                {
                    w.WriteStartArray("supported"); w.WriteStringValue(Modern); w.WriteEndArray();
                    w.WriteString("requested", pv.ToString());
                });
                return null;
            }
            if (!meta.TryGetProperty("io.modelcontextprotocol/clientCapabilities", out _))
            {
                Error(id, -32602, "Invalid params: _meta must include io.modelcontextprotocol/clientCapabilities.");
                return null;
            }
        }

        switch (method)
        {
            case "server/discover":
                Result(id, true, w =>
                {
                    w.WriteStartArray("supportedVersions"); w.WriteStringValue(Modern); w.WriteEndArray();
                    Capabilities(w);
                    w.WriteString("instructions", Instructions);
                    w.WriteNumber("ttlMs", 3_600_000); w.WriteString("cacheScope", "public");
                });
                return null;
            case "initialize":
            {
                string asked = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("protocolVersion", out var v) ? v.GetString() ?? "" : "";
                string chosen = Array.IndexOf(Legacy, asked) >= 0 ? asked : Legacy[0];
                Result(id, false, w =>
                {
                    w.WriteString("protocolVersion", chosen);
                    Capabilities(w);
                    w.WriteStartObject("serverInfo"); ServerInfo(w); w.WriteEndObject();
                    w.WriteString("instructions", Instructions);
                });
                return null;
            }
            case "ping":
                Result(id, modern, _ => { });
                return null;
            case "tools/list":
                Result(id, modern, w =>
                {
                    w.WritePropertyName("tools");
                    Tools.RootElement.WriteTo(w);
                    if (modern) { w.WriteNumber("ttlMs", 3_600_000); w.WriteString("cacheScope", "public"); }
                });
                return null;
            case "tools/call":
                return Task.Run(() => Call(id.Value, p, modern));
            case "resources/list" or "prompts/list":
                Error(id, -32601, $"Method not found: this server offers tools only ({method}).");
                return null;
            default:
                Error(id, -32601, $"Method not found: {method}");
                return null;
        }
    }

    static JsonElement? Id(JsonElement m) => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var i) ? i.Clone() : null;

    static void Capabilities(Utf8JsonWriter w)
    {
        w.WriteStartObject("capabilities");
        w.WriteStartObject("tools"); w.WriteBoolean("listChanged", false); w.WriteEndObject();
        w.WriteEndObject();
    }

    static void ServerInfo(Utf8JsonWriter w)
    {
        w.WriteString("name", "glance");
        w.WriteString("title", "Glance 3D model inspector");
        w.WriteString("version", AppVersion.Number);
    }

    static void Send(Action<Utf8JsonWriter> body)
    {
        byte[] b = Cli.Json(body, compact: true);
        lock (_out) { _stdout.Write(b); _stdout.WriteByte((byte)'\n'); _stdout.Flush(); }
    }

    static void WriteId(Utf8JsonWriter w, JsonElement? id)
    {
        w.WritePropertyName("id");
        if (id is JsonElement e) e.WriteTo(w); else w.WriteNullValue();
    }

    static void Result(JsonElement? id, bool modern, Action<Utf8JsonWriter> body) => Send(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        WriteId(w, id);
        w.WriteStartObject("result");
        if (modern) w.WriteString("resultType", "complete");
        body(w);
        if (modern)
        {
            w.WriteStartObject("_meta");
            w.WriteStartObject("io.modelcontextprotocol/serverInfo"); ServerInfo(w); w.WriteEndObject();
            w.WriteEndObject();
        }
        w.WriteEndObject();
    });

    static void Error(JsonElement? id, int code, string message, Action<Utf8JsonWriter>? data = null) => Send(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        WriteId(w, id);
        w.WriteStartObject("error");
        w.WriteNumber("code", code);
        w.WriteString("message", message);
        if (data != null) { w.WriteStartObject("data"); data(w); w.WriteEndObject(); }
        w.WriteEndObject();
    });

    // ───────────────────────── Tool calls ─────────────────────────

    /// <summary>A mistake in the arguments: reported as a tool error the model can correct, not a protocol error.</summary>
    sealed class Bad(string message) : Exception(message);

    static void Call(JsonElement id, JsonElement p, bool modern)
    {
        string key = id.ToString();
        using var cts = new CancellationTokenSource();
        _running[key] = cts;
        try
        {
            string name = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            JsonElement args = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
            if (Array.IndexOf(ToolNames, name) < 0) { Error(id, -32602, $"Unknown tool: {name}. Tools: {string.Join(", ", ToolNames)}."); return; }

            List<string> cli;
            try { cli = Arguments(name, args); }
            catch (Bad e) { ToolError(id, modern, "invalid_arguments", e.Message); return; }

            _slots.Wait(cts.Token);
            Runner.Result run;
            try { run = Runner.Run(cli, _o.TimeoutMs + 15_000, cts.Token); }
            finally { _slots.Release(); }
            if (cts.IsCancellationRequested) return;                         // cancelled: no answer at all

            using JsonDocument answer = Runner.Answer(run, name, _o.TimeoutMs);
            JsonElement root = answer.RootElement;
            bool ok = root.TryGetProperty("ok", out var okv) && okv.ValueKind == JsonValueKind.True;
            bool partial = root.TryGetProperty("results", out _);           // several files: failures are inside, not an error of the call
            var images = new List<string>();
            Collect(root, images);
            // Pictures saved with save_as are shown as well, unless return_images is false.
            bool show = !(args.ValueKind == JsonValueKind.Object && args.TryGetProperty("return_images", out var ri) && ri.ValueKind == JsonValueKind.False);
            if (show && _o.OutputDir != null)
            {
                var made = new List<JsonElement>();
                if (root.TryGetProperty("pictures", out var pics) && pics.ValueKind == JsonValueKind.Array) made.AddRange(pics.EnumerateArray());
                if (root.TryGetProperty("picture", out var one) && one.ValueKind == JsonValueKind.Object) made.Add(one);
                foreach (var pic in made)
                    if (pic.TryGetProperty("path", out var pp) && pp.GetString() is string saved && Model.Inside(saved, _o.OutputDir) && File.Exists(saved))
                        images.Add(Convert.ToBase64String(File.ReadAllBytes(saved)));
            }
            if (!show) images.Clear();
            string text = Encoding.UTF8.GetString(Cli.Json(w => { foreach (var prop in root.EnumerateObject()) { w.WritePropertyName(prop.Name); Strip(prop.Value, w); } }, true));
            Result(id, modern, w =>
            {
                w.WriteStartArray("content");
                w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", text); w.WriteEndObject();
                foreach (string b64 in images)
                {
                    w.WriteStartObject(); w.WriteString("type", "image"); w.WriteString("data", b64); w.WriteString("mimeType", "image/png"); w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteBoolean("isError", !ok && !partial);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ToolError(id, modern, "internal", "Unexpected error: " + e.Message); }
        finally { _running.TryRemove(key, out _); }
    }

    static void ToolError(JsonElement id, bool modern, string code, string message) => Result(id, modern, w =>
    {
        string text = Encoding.UTF8.GetString(Cli.Json(j => { j.WriteBoolean("ok", false); Cli.WriteError(j, new CliError(code, message, Cli.ExitUsage)); }, true));
        w.WriteStartArray("content");
        w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", text); w.WriteEndObject();
        w.WriteEndArray();
        w.WriteBoolean("isError", true);
    });

    /// <summary>Every png_base64 in the answer, in order.</summary>
    static void Collect(JsonElement e, List<string> into)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
                if (p.Name == "png_base64" && p.Value.ValueKind == JsonValueKind.String) into.Add(p.Value.GetString()!);
                else Collect(p.Value, into);
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var x in e.EnumerateArray()) Collect(x, into);
    }

    /// <summary>The answer without the pictures' bytes, which travel as image content instead.</summary>
    static void Strip(JsonElement e, Utf8JsonWriter w)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            w.WriteStartObject();
            foreach (var p in e.EnumerateObject())
            {
                if (p.Name == "png_base64") continue;
                w.WritePropertyName(p.Name); Strip(p.Value, w);
            }
            w.WriteEndObject();
        }
        else if (e.ValueKind == JsonValueKind.Array) { w.WriteStartArray(); foreach (var x in e.EnumerateArray()) Strip(x, w); w.WriteEndArray(); }
        else e.WriteTo(w);
    }

    // ───────────────────────── From tool arguments to a command line ─────────────────────────

    static List<string> Arguments(string tool, JsonElement a)
    {
        var cli = new List<string>();
        string Str(string k) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new Bad($"\"{k}\" must be a string.") : "";
        bool Has(string k) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null;
        double Number(string k, double lo, double hi)
        {
            var v = a.GetProperty(k);
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d) || d < lo || d > hi) throw new Bad($"\"{k}\" must be a number from {lo} to {hi}.");
            return d;
        }
        bool Bool(string k) => Has(k) && (a.GetProperty(k).ValueKind == JsonValueKind.True ? true : a.GetProperty(k).ValueKind == JsonValueKind.False ? false : throw new Bad($"\"{k}\" must be true or false."));
        string Inv(double d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string Path(string k)
        {
            string s = Str(k);
            if (s.Length == 0) throw new Bad($"\"{k}\" is required: the full path of a model file.");
            return Readable(s);
        }

        void Common()
        {
            if (Has("units")) cli.Add("--units=" + Str("units"));
            if (Has("material")) cli.Add("--material=" + Str("material"));
            if (Has("density_g_per_cm3")) cli.Add("--density=" + Inv(Number("density_g_per_cm3", 0.001, 100)));
        }

        switch (tool)
        {
            case "model_facts":
            {
                cli.Add("facts");
                if (!Has("paths") || a.GetProperty("paths").ValueKind != JsonValueKind.Array || a.GetProperty("paths").GetArrayLength() == 0)
                    throw new Bad("\"paths\" is required: a list of full paths of model files or folders, for example [\"C:\\\\parts\\\\bracket.step\"].");
                foreach (var v in a.GetProperty("paths").EnumerateArray())
                {
                    if (v.ValueKind != JsonValueKind.String) throw new Bad("\"paths\" must hold strings.");
                    cli.Add(Readable(v.GetString()!));
                }
                Common();
                if (Bool("recursive")) cli.Add("--recursive");
                if (Has("max_holes")) cli.Add("--max-holes=" + Inv(Number("max_holes", 0, 100000)));
                break;
            }
            case "model_pictures":
            {
                cli.Add("picture"); cli.Add(Path("path"));
                if (Has("units")) cli.Add("--units=" + Str("units"));
                if (Has("views"))
                {
                    var v = a.GetProperty("views");
                    if (v.ValueKind != JsonValueKind.Array) throw new Bad("\"views\" must be a list, for example [\"front\", \"top\"].");
                    cli.Add("--views=" + string.Join(",", v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : throw new Bad("\"views\" must hold strings."))));
                }
                if (Bool("sheet")) cli.Add("--sheet");
                int w = Has("width") ? (int)Number("width", 64, 2048) : 0, h = Has("height") ? (int)Number("height", 64, 2048) : 0;
                if (w > 0 || h > 0) cli.Add($"--size={(w > 0 ? w : Bool("sheet") ? 400 : 800)}x{(h > 0 ? h : Bool("sheet") ? 300 : 600)}");
                cli.Add("--background=" + (Has("background") ? Str("background") : "white"));
                if (Has("style")) cli.Add("--style=" + Str("style"));
                Section();
                Out();
                break;
            }
            case "compare_models":
            {
                cli.Add("compare"); cli.Add(Path("first")); cli.Add(Path("second"));
                Common();
                if (Has("view")) cli.Add("--view=" + Str("view"));
                int w = Has("width") ? (int)Number("width", 64, 2048) : 800, h = Has("height") ? (int)Number("height", 64, 2048) : 600;
                cli.Add($"--size={w}x{h}");
                cli.Add("--background=white");
                Section();
                if (!Has("picture") || Bool("picture")) Out();
                else if (Has("save_as")) throw new Bad("save_as saves the picture; it cannot be given with picture false.");
                break;
            }
        }

        void Section()
        {
            if (Has("section_axis"))
            {
                string axis = Str("section_axis").ToLowerInvariant();
                if (Has("section_at_mm") && Has("section_at_fraction")) throw new Bad("Give section_at_mm or section_at_fraction, not both.");
                string at = Has("section_at_mm") ? "=" + Inv(Number("section_at_mm", -1e9, 1e9)) : Has("section_at_fraction") ? "@" + Inv(Number("section_at_fraction", 0, 1)) : "";
                cli.Add("--section=" + axis + at);
                if (Bool("section_flip")) cli.Add("--flip");
            }
            else if (Has("section_at_mm") || Has("section_at_fraction") || Has("section_flip")) throw new Bad("A section needs section_axis (x, y or z).");
        }

        // Pictures come back in the answer (--out -), or are saved in the output folder and read back from there.
        void Out()
        {
            if (!Has("save_as")) { cli.Add("--out=-"); return; }
            if (_o.OutputDir == null) throw new Bad("This server was started without --output-dir, so it saves nothing; leave out save_as and the pictures come back in the answer.");
            string file = Str("save_as");
            if (file.Length == 0 || file.IndexOfAny(['\\', '/', ':']) >= 0 || file.Contains("..") || file.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
                throw new Bad("\"save_as\" must be a plain file name such as bracket-front.png; it is saved in " + _o.OutputDir + ".");
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) file += ".png";
            cli.Add("--out=" + System.IO.Path.Combine(_o.OutputDir, file));
            cli.Add("--output-dir=" + _o.OutputDir);
        }
        cli.Add("--timeout=" + Inv(_o.TimeoutMs / 1000.0));
        cli.Add("--max-mb=" + Inv(_o.MaxBytes / 1048576.0));
        foreach (string r in _o.ReadRoots) cli.Add("--read-root=" + r);
        cli.Add("--compact");
        return cli;
    }

    /// <summary>A path the model gave: absolute, and below one of the --read-root folders when there are any.</summary>
    static string Readable(string s)
    {
        if (!System.IO.Path.IsPathFullyQualified(s)) throw new Bad($"\"{s}\" is not a full path. Give the whole path, starting with a drive letter (C:\\...) or \\\\server\\share.");
        string full = System.IO.Path.GetFullPath(s);
        if (_o.ReadRoots.Count > 0 && !_o.ReadRoots.Exists(r => Model.Inside(full, r)))
            throw new Bad($"\"{s}\" is outside the folders this server may read: {string.Join("; ", _o.ReadRoots)}.");
        return full;
    }
}
