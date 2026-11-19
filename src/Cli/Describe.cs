using System.Text.Json;

namespace Glance;

/// <summary>How glance-cli describes itself: "help" for people, "describe" as JSON for programs (commands, options, outputs, codes).</summary>
internal static partial class Cli
{
    static string HelpText() => $$"""
        glance-cli {{AppVersion.Full}}: facts and pictures of 3D models, with no window.
        Reads STL, OBJ, 3MF, PLY, glTF, GLB, STEP, STP, IGES, IGS with Glance's own readers.
        Every command prints one JSON document; problems are JSON too, with "ok": false.

          glance-cli facts <model>... [options]       size, units, stock, area, volume, weight, holes
          glance-cli picture <model> --out <png|folder|-> [options]
          glance-cli compare <first> <second> [--out <png|->] [options]
          glance-cli describe                         every command, option and output as JSON
          glance-cli mcp [--output-dir <folder>] [--read-root <folder>]...
                                                     the same as a Model Context Protocol server (stdio)
          glance-cli mcp-setup                        the commands that connect it to Claude Code and
                                                     the Claude desktop app (prints them, runs nothing)
          glance-cli version | help

        Several files or folders (facts, picture) are read one at a time in child processes:
        the answer is {"results": [...]}, one entry per file.

        Reading:   --units mm|in|cm|m|ft   what one unit in the file means (STL, OBJ, PLY carry none)
                   --timeout <s> (120)  --max-mb <MB> (512)  --max-memory-mb <MB> (4096, per file)
                   --recursive  --max-files <n> (200)
        Facts:     --material <name> | --density <g/cm3>    --max-holes <n> (500)
                   materials: {{string.Join(", ", Facts.Materials.Select(m => m.Key))}}
        Pictures:  --view(s) iso,front,back,left,right,top,bottom,all   --sheet (all views in one image)
                   --size <w>x<h> (800x600; 400x300 per view on a sheet)
                   --background transparent|white|light|dark|#RRGGBB   --style edges|shaded
                   --section x|y|z[=<mm>|@<fraction>] [--flip]   --out <file.png | folder | - (base64 in the JSON)>
        Output:    --compact (one line)

        Lengths are millimeters along the file's own axes; keys name their unit (_mm, _mm2, _mm3, grams).
        Exit codes: 0 ok, 1 internal error, 2 usage, 3 file missing/unsupported/unreadable,
                    4 too large or out of memory, 5 out of time, 6 some files of several failed.

        Examples:
          glance-cli facts bracket.step --material aluminum
          glance-cli picture bracket.step --sheet --background white --out bracket-views.png
          glance-cli picture plate.stl --section z@0.5 --view top --out cut.png
          glance-cli compare rev-a.stl rev-b.stl --out diff.png
          glance-cli facts "C:\Parts" --recursive --compact

        """;

    static int Describe(Options o)
    {
        Emit(w =>
        {
            w.WriteBoolean("ok", true);
            w.WriteString("command", "describe");
            w.WriteString("program", "glance-cli");
            w.WriteString("version", AppVersion.Full);
            w.WriteString("summary", "Facts and pictures of 3D model files with no window: one JSON document on stdout per run.");
            w.WriteStartArray("formats"); foreach (string e in Loaders.Extensions) w.WriteStringValue(e); w.WriteEndArray();
            w.WriteStartObject("materials_g_per_cm3"); foreach (var m in Facts.Materials) Num(w, m.Key, m.Density); w.WriteEndObject();
            w.WriteStartArray("views"); foreach (string v in (string[])["iso", "front", "back", "left", "right", "top", "bottom"]) w.WriteStringValue(v); w.WriteEndArray();
            w.WriteStartObject("units"); foreach (string u in Loaders.UnitNames) w.WriteString(u, Loaders.UnitLabel(u)); w.WriteEndObject();
            w.WriteString("conventions", "Lengths in millimeters, areas mm2, volumes mm3, weights grams, densities g/cm3; every key names its unit. "
                + "Positions and sizes are along the file's own axes (Z up for STL, STEP, IGES, 3MF, PLY; Y up for OBJ and glTF). Numbers that cannot be known are null, never missing.");

            w.WriteStartObject("exit_codes");
            w.WriteString("0", "ok"); w.WriteString("1", "internal error"); w.WriteString("2", "usage: a wrong option or value; the error says which");
            w.WriteString("3", "a file is missing, of a kind Glance does not read, or unreadable"); w.WriteString("4", "too large, or out of memory");
            w.WriteString("5", "out of time"); w.WriteString("6", "several files: some failed (each result says why)");
            w.WriteEndObject();
            w.WriteStartObject("error_codes");
            foreach (var (k, v) in new[]
            {
                ("usage", "The command line is wrong; message and hint say how."), ("not_found", "No such file."),
                ("is_folder", "A folder where a file was needed."), ("unsupported_format", "Not a kind of file Glance reads."),
                ("unreadable", "The file is damaged or not what its name says."), ("too_large", "Over --max-mb."),
                ("out_of_memory", "Needed more memory than allowed."), ("timeout", "Over --timeout."),
                ("crashed", "The reader stopped without an answer; the file is probably damaged."), ("reader_missing", "The STEP/IGES reader is not installed beside glance-cli."),
                ("outside_read_root", "MCP server: the file is outside the folders it may read."), ("outside_output_dir", "MCP server: a picture outside its output folder."),
                ("cannot_write", "The picture could not be written."), ("no_models", "A folder without model files."), ("invalid_arguments", "MCP server: the tool's arguments are wrong."),
                ("internal", "A bug in Glance."),
            }) w.WriteString(k, v);
            w.WriteEndObject();
            w.WriteString("error_shape", "{\"ok\": false, \"error\": {\"code\": string, \"message\": string, \"hint\"?: string, \"file\"?: string}}");
            w.WriteString("several_files_shape", "{\"ok\": bool, \"command\": string, \"count\": int, \"failed\": int, \"truncated\"?: string, \"results\": [one answer per file, as for a single file]}");

            w.WriteStartArray("commands");
            Command(w, "facts", "glance-cli facts <model or folder>... [options]",
                "Everything Glance measures about a model.",
                ["units", "material", "density", "max-holes", "timeout", "max-mb", "max-memory-mb", "recursive", "max-files", "compact"],
                """
                {"ok": true, "command": "facts", "file": string, "format": "STL|OBJ|3MF|PLY|GLB|glTF|STEP|IGES", "file_bytes": int,
                 "units": {"file_unit": "mm|in|cm|m|ft|um", "file_unit_name": string, "source": "stated|assumed|user_choice|standard|command_line", "how_decided": string, "reported_in": string},
                 "triangles": int, "vertices": int, "up_axis": "Z|Y",
                 "size_mm": {"x", "y", "z"}, "size_in_file_unit"?: {"unit", "x", "y", "z"}, "bounding_box_mm": {"min": [x,y,z], "max": [x,y,z]},
                 "stock_mm": {"length", "width", "thickness", "turned": bool, "meaning"} | null,
                 "surface_area_mm2": number|null, "watertight": bool|null, "open_edges": int|null, "volume_mm3": number|null,
                 "weight"?: {"material", "material_name", "density_g_per_cm3", "grams": number|null}, "weight_by_material_g"?: {material: grams},
                 "holes": {"known": bool, "count": int|null, "meaning", "groups": [{"diameter_mm", "count", "depth_mm": number|null,
                    "holes": [{"center_mm": [x,y,z], "axis": [x,y,z], "depth_mm", "ends_mm": [[x,y,z],[x,y,z]]}]}], "truncated"?: string},
                 "timing_ms": {"read", "analysis", "facts", "from_step_cache": bool}, "notes": [string]}
                """);
            Command(w, "picture", "glance-cli picture <model> --out <file.png | folder | -> [options]",
                "PNG pictures from the viewer's named views, a contact sheet, a section cut.",
                ["view", "sheet", "size", "background", "style", "section", "flip", "out", "units", "timeout", "max-mb", "compact"],
                """
                {"ok": true, "command": "picture", "file", "format", "size_mm": {"x","y","z"}, "style", "background",
                 "section": {"axis": "X|Y|Z", "at_mm", "kept"} | null, "how_to_read": string,
                 "pictures": [{"view": "iso|front|...|sheet", "path"?: string, "png_base64"?: string (with --out -), "width", "height",
                    "x", "y", "w", "h", "right": "+X|...", "up": "+Z|...", "looking_toward": "+Y|...", "cells"?: [same per view, sheet only], "draw_ms"}],
                 "timing_ms": {"read", "analysis"}, "notes": [string]}
                """);
            Command(w, "compare", "glance-cli compare <first> <second> [--out <file.png | ->] [options]",
                "Two models side by side: the numbers with their change, placement, holes matched, and an overlay picture.",
                ["out", "view", "size", "style", "section", "units", "material", "density", "timeout", "max-mb", "compact"],
                """
                {"ok": true, "command": "compare", "first": {"file", "format", "file_unit", "unit_source", "up_axis"}, "second": {...},
                 "axes": "file|z_up", "reported_in": string,
                 "rows": [{"quantity": "size_x_mm|size_y_mm|size_z_mm|stock_length_mm|stock_width_mm|stock_thickness_mm|surface_area_mm2|volume_mm3|weight_g|triangles|holes",
                    "first": number|null, "second": number|null, "change"?, "change_percent"?: number|null, "same"?: bool}],
                 "watertight": {"first", "second"},
                 "placement": {"same_place": bool, "box_overlap": 0..1, "centers_apart_mm", "min_corner_moved_mm": [x,y,z], "meaning", "units_warning"?: string},
                 "holes": {"known": bool, "same": int, "only_in_first": [{"diameter_mm", "center_mm", "depth_mm"}], "only_in_second": [...], "depth_changed": [{"diameter_mm", "center_mm", "first_depth_mm", "second_depth_mm"}], "meaning"},
                 "picture"?: {"path"?, "png_base64"?, "width", "height", "view", "right", "up", "looking_toward", "how_to_read"}, "notes": [string]}
                """);
            Command(w, "describe", "glance-cli describe", "This document.", ["compact"], "{this document}");
            Command(w, "mcp", "glance-cli mcp [--output-dir <folder>] [--read-root <folder>]... [--timeout <s>] [--max-mb <MB>]",
                "A Model Context Protocol server on stdin/stdout with the tools model_facts, model_pictures and compare_models. Protocol revisions 2026-07-28 and 2025-11-25 back to 2024-11-05.",
                ["output-dir", "read-root", "timeout", "max-mb", "max-memory-mb"], "JSON-RPC 2.0, one message per line");
            Command(w, "mcp-setup", "glance-cli mcp-setup", "Prints the commands and settings that connect this copy to Claude Code and the Claude desktop app. Runs and writes nothing.", ["compact"],
                """{"ok": true, "command": "mcp-setup", "glance_cli", "claude_code": {"claude_exe", "plugin_commands": [string], "after_a_glance_update": [string], "server_only", "server_only_with_saving", "check"}, "claude_desktop": {"config_file", "config_exists", "how", "entry": {"glance": {"command", "args"}}}}""");
            w.WriteEndArray();

            w.WriteStartObject("options");
            foreach (var (k, v) in new[]
            {
                ("units", "mm|in|cm|m|ft: what one unit in the file means, overriding Glance's reading."),
                ("material", "One of materials_g_per_cm3: adds the weight in that material."), ("density", "g/cm3: adds the weight at this density."),
                ("max-holes", "List at most this many holes one by one (default 500)."),
                ("timeout", "Seconds for the whole run, or for each file of several (default 120)."), ("max-mb", "Largest file read, MB (default 512)."),
                ("max-memory-mb", "Memory allowed per file when several are read, MB (default 4096)."),
                ("recursive", "Folders include their subfolders."), ("max-files", "Most files read from folders (default 200)."),
                ("view", "Comma-separated views, or all (default iso; with a section also the view facing the cut)."), ("sheet", "All the views in one labelled image, four to a row."),
                ("size", "<w>x<h> pixels, 32 to 2048 (default 800x600; 400x300 per view on a sheet)."), ("background", "transparent (default), white, light, dark or #RRGGBB."),
                ("style", "edges (default: shaded with edge lines) or shaded."), ("section", "x, y or z, optionally =mm or @fraction (default the middle). Keeps the side below."),
                ("flip", "With --section: keep the side above."), ("out", "A .png file, a folder (<model>-<view>.png), or - for base64 inside the JSON."),
                ("compact", "One line of JSON."), ("output-dir", "MCP server: the only folder pictures may be saved in."), ("read-root", "MCP server: read only below this folder (repeatable)."),
            }) w.WriteString(k, v);
            w.WriteEndObject();
        });
        return ExitOk;
    }

    static void Command(Utf8JsonWriter w, string name, string usage, string what, string[] options, string output)
    {
        w.WriteStartObject();
        w.WriteString("name", name); w.WriteString("usage", usage); w.WriteString("what", what);
        w.WriteStartArray("options"); foreach (string o in options) w.WriteStringValue("--" + o); w.WriteEndArray();
        w.WriteString("output", string.Join(" ", output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)));
        w.WriteEndObject();
    }
}
