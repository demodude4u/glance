namespace Glance;

internal static partial class Cli
{
    /// <summary>
    /// glance-cli mcp-setup: the exact commands that connect this copy of Glance to Claude Code and to the Claude
    /// desktop app, with this machine's paths filled in. It runs none of them and writes nothing: both apps keep
    /// their own settings, and their own command line is what should change them.
    /// </summary>
    static int McpSetup(Options o)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "glance-cli.exe");
        string market = Path.Combine(AppContext.BaseDirectory, "claude");
        string? claude = FindClaude();
        string c = claude != null ? $"& \"{claude}\"" : "claude";
        string desktopConfig = DesktopConfig();
        Emit(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("command", "mcp-setup");
            w.WriteString("glance_cli", exe);
            w.WriteString("note", "Nothing here has been run or written. Each step changes only your own user settings and needs no administrator. Restart the app afterwards.");

            w.WriteStartObject("claude_code");
            if (claude != null) w.WriteString("claude_exe", claude); else w.WriteNull("claude_exe");
            w.WriteString("recommended", "The plugin: the glance skill (when and how to use Glance) and the MCP server, kept up to date with Glance itself. PowerShell:");
            w.WriteStartArray("plugin_commands");
            if (Directory.Exists(market))
            {
                w.WriteStringValue($"{c} plugin marketplace add \"{market}\" --scope user");
                w.WriteStringValue($"{c} plugin install glance@glance --scope user");
            }
            w.WriteEndArray();
            w.WriteStartArray("after_a_glance_update");
            w.WriteStringValue($"{c} plugin marketplace update glance");
            w.WriteStringValue($"{c} plugin update glance@glance --scope user");
            w.WriteEndArray();
            w.WriteString("server_only", $"{c} mcp add --scope user glance -- \"{exe}\" mcp");
            w.WriteString("server_only_with_saving", $"{c} mcp add --scope user glance -- \"{exe}\" mcp --output-dir \"{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Glance")}\"");
            w.WriteString("check", $"{c} mcp list");
            w.WriteEndObject();

            w.WriteStartObject("claude_desktop");
            w.WriteString("config_file", desktopConfig);
            w.WriteBoolean("config_exists", File.Exists(desktopConfig));
            w.WriteString("how", "Add this under \"mcpServers\" in that file (Settings, Developer, Edit Config opens it), keeping what is there, then quit and restart the app.");
            w.WriteStartObject("entry");
            w.WriteStartObject("glance");
            w.WriteString("command", exe);
            w.WriteStartArray("args"); w.WriteStringValue("mcp"); w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
        });
        return ExitOk;
    }

    /// <summary>
    /// Where the Claude desktop app keeps its data for this Windows account, most likely first: the packaged app's own
    /// folder (%LOCALAPPDATA%\Claude-Data\&lt;id&gt;), the packaged app's redirected roaming folder, and the classic
    /// %APPDATA%\Claude. Only folders that exist.
    /// </summary>
    static List<string> DesktopDataDirs()
    {
        var dirs = new List<string>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void Add(string d) { if (Directory.Exists(d) && !dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d); }
        try { foreach (string d in Directory.EnumerateDirectories(Path.Combine(local, "Claude-Data"))) Add(d); } catch { }
        try { foreach (string p in Directory.EnumerateDirectories(Path.Combine(local, "Packages"), "Claude_*")) Add(Path.Combine(p, "LocalCache", "Roaming", "Claude")); } catch { }
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));
        dirs.Sort((a, b) => File.Exists(Path.Combine(b, "claude_desktop_config.json")).CompareTo(File.Exists(Path.Combine(a, "claude_desktop_config.json"))));
        return dirs;
    }

    static string DesktopConfig()
    {
        var dirs = DesktopDataDirs();
        return Path.Combine(dirs.Count > 0 ? dirs[0] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"), "claude_desktop_config.json");
    }

    /// <summary>Claude Code's command line: on PATH, or the newest copy the desktop app bundles (&lt;data&gt;\claude-code\&lt;version&gt;\&lt;hash&gt;\claude.exe).</summary>
    static string? FindClaude()
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            try { string f = Path.Combine(dir.Trim('"'), "claude.exe"); if (File.Exists(f)) return f; } catch { }
        var found = new List<(string File, Version Version)>();
        foreach (string data in DesktopDataDirs())
            try
            {
                string root = Path.Combine(data, "claude-code");
                if (!Directory.Exists(root)) continue;
                foreach (string ver in Directory.EnumerateDirectories(root))
                    foreach (string hash in Directory.EnumerateDirectories(ver))
                    {
                        string f = Path.Combine(hash, "claude.exe");
                        if (File.Exists(f)) found.Add((f, Version.TryParse(Path.GetFileName(ver), out var v) ? v : new Version(0, 0)));
                    }
            }
            catch { }
        return found.OrderByDescending(x => x.Version).ThenByDescending(x => File.GetLastWriteTimeUtc(x.File)).Select(x => x.File).FirstOrDefault();
    }
}
