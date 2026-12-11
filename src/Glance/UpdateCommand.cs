using System.Runtime.InteropServices;

namespace Glance;

/// <summary>
/// Glance.exe --update [--local] [--check]: updates the installed Glance from the command line, with no window.
/// The work is <see cref="Updater.Command"/>, the same code the update indicator uses; this only gives it somewhere
/// to print. Exit codes: 0 updated (or, with --check, an update is available), 1 failed, 2 already up to date,
/// 3 another Glance window is open.
/// </summary>
internal static class UpdateCommand
{
    const string K = "kernel32.dll";
    [DllImport(K)] static extern nint GetStdHandle(int which);
    [DllImport(K)] static extern int AttachConsole(uint pid);

    public static int Run(string[] args)
    {
        // Glance is a windowed program, so started from a console without its output redirected it has nowhere to
        // write: borrow the console it was started from.
        nint so = GetStdHandle(-11);
        if (so == 0 || so == -1) AttachConsole(0xFFFFFFFF);
        int code;
        try { code = Updater.Command(args.Contains("--local"), args.Contains("--check"), Say); }
        catch (Exception ex) { Say("Glance --update failed: " + ex.Message); code = Updater.Failed; }
        return code;
    }

    static void Say(string line)
    {
        try { Console.Out.WriteLine(line); Console.Out.Flush(); } catch { }
    }
}
