using System.Globalization;

namespace Glance;

/// <summary>The command line after the command: file names, and options written --name value or --flag.</summary>
internal sealed class Options
{
    public string Command = "";
    public readonly List<string> Files = new();

    // Reading
    public string? Units;                       // what one unit in the file means, overriding Glance's choice: mm, cm, m, in, ft
    public int TimeoutMs = 120_000;
    public long MaxBytes = 512L << 20;
    public bool Recursive;
    public int MaxFiles = 200;

    // Facts
    public string? Material;
    public double Density;                      // g/cm³
    public int MaxHoles = 500;                  // individual holes listed; groups always complete

    // Pictures
    public readonly List<string> Views = new();
    public int Width = 800, Height = 600;
    public string Background = "transparent";
    public string Style = "edges";              // edges | shaded
    public string? Section;                     // x | y | z, optionally =value (mm) or @fraction
    public bool SectionFlip;
    public string? Out;                         // a PNG file, or a folder for several
    public bool Sheet;

    // MCP server
    public string? OutputDir;                   // the one folder the server may write pictures into
    public readonly List<string> ReadRoots = new();

    public bool Compact;

    /// <summary>The options as given, each as one --name=value token: handed on to the child process for each file of a batch.</summary>
    public readonly List<string> Raw = new();

    static readonly string[] Flags = ["recursive", "sheet", "compact", "flip"];

    public static Options Parse(string command, ReadOnlySpan<string> a)
    {
        var o = new Options { Command = command };
        for (int i = 0; i < a.Length; i++)
        {
            string s = a[i];
            if (!s.StartsWith("--", StringComparison.Ordinal)) { o.Files.Add(s); continue; }
            string name = s[2..].ToLowerInvariant(), value = "";
            int eq = name.IndexOf('=');
            if (eq >= 0) { value = s[(2 + eq + 1)..]; name = name[..eq]; }
            else if (Array.IndexOf(Flags, name) < 0)
            {
                if (i + 1 >= a.Length) throw Usage($"--{name} needs a value.");
                value = a[++i];
            }
            o.Raw.Add(eq >= 0 || Array.IndexOf(Flags, name) >= 0 ? s : s + "=" + value);
            switch (name)
            {
                case "units":
                    value = value.ToLowerInvariant();
                    if (Array.IndexOf(Loaders.UnitNames, value) < 0) throw Usage($"--units must be one of {string.Join(", ", Loaders.UnitNames)}.");
                    o.Units = value; break;
                case "timeout": o.TimeoutMs = (int)(Number(name, value, 1, 3600) * 1000); break;
                case "max-mb": o.MaxBytes = (long)(Number(name, value, 1, 4096) * (1 << 20)); break;
                case "max-memory-mb": Runner.MemoryLimit = (long)Number(name, value, 256, 65536) << 20; break;
                case "max-files": o.MaxFiles = (int)Number(name, value, 1, 10_000); break;
                case "max-holes": o.MaxHoles = (int)Number(name, value, 0, 1_000_000); break;
                case "recursive": o.Recursive = true; break;
                case "material":
                    value = value.ToLowerInvariant();
                    if (!Array.Exists(Facts.Materials, m => m.Key == value))
                        throw Usage($"Unknown material \"{value}\".", "Materials: " + string.Join(", ", Facts.Materials.Select(m => m.Key)) + "; or give --density in g/cm³.");
                    o.Material = value; break;
                case "density": o.Density = Number(name, value, 0.001, 100); break;
                case "view" or "views":
                    foreach (string v in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        string k = v.ToLowerInvariant();
                        if (k == "all") { o.Views.AddRange(Views6); o.Views.Add("iso"); continue; }
                        if (Array.IndexOf(ViewNames, k) < 0) throw Usage($"Unknown view \"{v}\".", "Views: " + string.Join(", ", ViewNames) + ", or all.");
                        o.Views.Add(k == "isometric" ? "iso" : k);
                    }
                    break;
                case "size":
                {
                    string[] p = value.ToLowerInvariant().Split('x');
                    o.Width = (int)Number(name, p[0], 32, 2048);
                    o.Height = p.Length > 1 ? (int)Number(name, p[1], 32, 2048) : o.Width;
                    break;
                }
                case "width": o.Width = (int)Number(name, value, 32, 2048); break;
                case "height": o.Height = (int)Number(name, value, 32, 2048); break;
                case "background":
                    value = value.ToLowerInvariant();
                    if (value is not ("transparent" or "white" or "light" or "dark") && !(value.StartsWith('#') && value.Length == 7 && int.TryParse(value[1..], NumberStyles.HexNumber, null, out _)))
                        throw Usage("--background must be transparent, white, light, dark or a colour like #RRGGBB.");
                    o.Background = value; break;
                case "style":
                    value = value.ToLowerInvariant();
                    if (value is not ("edges" or "shaded")) throw Usage("--style must be edges (shaded with edge lines) or shaded.");
                    o.Style = value; break;
                case "section":
                    value = value.ToLowerInvariant();
                    if (value.Length == 0 || value[0] is not ('x' or 'y' or 'z')) throw Usage("--section takes an axis, x, y or z, optionally with a place: z=5 (mm) or z@0.25 (fraction of the part).");
                    o.Section = value; break;
                case "flip": o.SectionFlip = true; break;
                case "out": o.Out = value; break;
                case "sheet": o.Sheet = true; break;
                case "output-dir": o.OutputDir = Path.GetFullPath(value); break;
                case "read-root": o.ReadRoots.Add(Path.GetFullPath(value)); break;
                case "compact": o.Compact = true; break;
                default: throw Usage($"Unknown option --{name}.", "glance-cli help lists the options of every command.");
            }
        }
        return o;
    }

    public static readonly string[] ViewNames = ["iso", "isometric", "front", "back", "left", "right", "top", "bottom"];
    public static readonly string[] Views6 = ["front", "back", "left", "right", "top", "bottom"];

    static double Number(string name, string v, double lo, double hi)
    {
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || !(d >= lo && d <= hi))
            throw Usage($"--{name} must be a number from {lo.ToString(CultureInfo.InvariantCulture)} to {hi.ToString(CultureInfo.InvariantCulture)}.");
        return d;
    }

    public static CliError Usage(string message, string? hint = null) => new("usage", message, Cli.ExitUsage, hint);
}
