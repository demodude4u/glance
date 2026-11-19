using System.Diagnostics;

namespace Glance;

/// <summary>
/// Replacing or removing the thumbnail files while Windows may be using them. Explorer loads the handler DLL into a
/// short-lived helper process of its own ("COM Surrogate", dllhost.exe), which can still be running when Glance is
/// updated or removed. A DLL that is loaded cannot be deleted or overwritten, but it can be renamed, so it is moved
/// out of the way and deleted the next time round.
/// </summary>
internal static class ThumbFiles
{
    const string Old = "glance-thumbs-old-";

    /// <summary>Makes sure nothing in <paramref name="dir"/> belonging to thumbnails is still held. Returns a file left behind, if any.</summary>
    public static string? Free(string dir)
    {
        Sweep(dir);
        // The helper first: once it is gone, a handler that is still loaded can no longer start one.
        string helper = Path.Combine(dir, ThumbTypes.Helper);
        for (int attempt = 0; attempt < 15 && File.Exists(helper); attempt++)
        {
            foreach (var p in Process.GetProcessesByName(ThumbTypes.HelperProcess))
                try { if (p.MainModule!.FileName.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) { p.Kill(true); p.WaitForExit(3000); } }
                catch { }
                finally { p.Dispose(); }
            try { File.Delete(helper); } catch { Thread.Sleep(200); }
        }

        // glance-cli.exe may be running as an assistant's MCP server, which lives as long as the assistant's session.
        // It is not stopped: a running program can be moved, so it is moved aside and goes on working. Its next
        // command runs the glance-cli.exe that is then in the folder.
        string cli = Path.Combine(dir, "glance-cli.exe");
        if (File.Exists(cli))
            try { File.Delete(cli); } catch { MoveAside(dir, cli, ".exe"); }

        string dll = Path.Combine(dir, ThumbTypes.Dll);
        if (!File.Exists(dll)) return null;
        try { File.Delete(dll); return null; } catch { }

        if (MoveAside(dir, dll, ".dll") is string moved) return moved;

        // Renaming failed too (another disk, a policy): stop the thumbnail processes that hold the file. Explorer starts new ones as needed.
        foreach (var p in Process.GetProcessesByName("dllhost"))
            try
            {
                foreach (ProcessModule m in p.Modules)
                    if (string.Equals(m.FileName, dll, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); break; }
            }
            catch { }
            finally { p.Dispose(); }
        try { File.Delete(dll); } catch { }
        return null;
    }

    /// <summary>Moves a file that is in use out of the folder: into %TEMP%, or else beside the folder. Returns where it went.</summary>
    static string? MoveAside(string dir, string file, string ext)
    {
        string name = Old + Guid.NewGuid().ToString("N") + ext;
        foreach (string to in (string[])[Path.Combine(Path.GetTempPath(), name), Path.Combine(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? dir, name)])
            try { File.Move(file, to); return to; } catch { }
        return null;
    }

    /// <summary>Deletes files that were moved out of the way earlier and are no longer in use.</summary>
    public static void Sweep(string dir)
    {
        foreach (string where in (string[])[Path.GetTempPath(), Path.GetDirectoryName(dir.TrimEnd('\\')) ?? dir])
            try
            {
                foreach (string f in Directory.EnumerateFiles(where, Old + "*.*"))
                    if (f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        try { File.Delete(f); } catch { }
            }
            catch { }
    }
}
