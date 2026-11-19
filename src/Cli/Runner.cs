using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Glance;

/// <summary>
/// Runs one command on one file in a child glance-cli process, inside a job that caps its memory and ends it (and a
/// STEP conversion it started) when it is closed. Several files, and every MCP tool call, go through here: whatever
/// one damaged or enormous file does, it does to its own process, and the batch or the server carries on.
/// </summary>
internal static unsafe class Runner
{
    /// <summary>The most memory one file's work may take. A 6,000,000-triangle mesh with its analysis fits well inside.</summary>
    public static long MemoryLimit = 4096L << 20;

    public readonly record struct Result(int Exit, byte[] Output, bool Killed, double Ms);

    public static Result Run(IEnumerable<string> args, int timeoutMs, CancellationToken cancel = default)
    {
        // The glance-cli.exe in the Glance folder (fixed at start): after an update has moved this running copy aside
        // (ThumbFiles.Free), the new version answers.
        string self = Path.Combine(AppContext.BaseDirectory, "glance-cli.exe");
        if (!File.Exists(self)) self = Environment.ProcessPath ?? self;
        var psi = new ProcessStartInfo(self)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        psi.Environment["GLANCE_CLI_COMPACT"] = "1";
        long t0 = Stopwatch.GetTimestamp();
        using var proc = Process.Start(psi) ?? throw new CliError("internal", "Could not start a glance-cli process.", Cli.ExitInternal);
        nint job = Job();
        if (job != 0) AssignProcessToJobObject(job, proc.Handle);
        try
        {
            proc.StandardInput.Close();
            var output = new MemoryStream();
            var copy = proc.StandardOutput.BaseStream.CopyToAsync(output);
            var err = proc.StandardError.ReadToEndAsync();                  // drained so the child never blocks on it
            bool done;
            while (!(done = proc.WaitForExit(50)) && !cancel.IsCancellationRequested && Stopwatch.GetElapsedTime(t0).TotalMilliseconds < timeoutMs) { }
            if (!done) { try { proc.Kill(true); } catch { } proc.WaitForExit(5000); }
            copy.Wait(5000);
            return new Result(done ? proc.ExitCode : Cli.ExitTimeout, output.ToArray(), !done, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        finally { if (job != 0) CloseHandle(job); }                         // kill-on-close: nothing outlives the call
    }

    /// <summary>The child's JSON answer, or an error object standing in for it when the child died or said nothing usable.</summary>
    public static JsonDocument Answer(Result r, string file, int timeoutMs)
    {
        if (!r.Killed && r.Output.Length > 0)
            try { return JsonDocument.Parse(r.Output); } catch { }
        CliError e = r.Killed
            ? new CliError("timeout", $"Gave up after {timeoutMs / 1000.0:0.#} s.", Cli.ExitTimeout, "Pass a larger --timeout (seconds).", file)
            : r.Exit == unchecked((int)0xC0000017) || r.Exit == -1073741571 || r.Exit == unchecked((int)0xE0434352)
                ? new CliError("out_of_memory", $"Reading this model needed more than {MemoryLimit >> 20} MB of memory.", Cli.ExitTooLarge, file: file)
                : new CliError("crashed", $"The reader stopped without an answer (exit code {r.Exit}).", Cli.ExitFile, "The file is probably damaged.", file);
        return JsonDocument.Parse(Cli.Json(w => { w.WriteBoolean("ok", false); Cli.WriteError(w, e); }, true));
    }

    static nint Job()
    {
        nint job = CreateJobObjectW(0, null);
        if (job == 0) return 0;
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = 0x2000 | 0x100 | 0x400;     // KILL_ON_JOB_CLOSE | PROCESS_MEMORY | DIE_ON_UNHANDLED_EXCEPTION
        info.ProcessMemoryLimit = (nuint)MemoryLimit;
        if (SetInformationJobObject(job, 9, &info, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)) == 0) { CloseHandle(job); return 0; }
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll")] static extern int SetInformationJobObject(nint job, int infoClass, void* info, uint length);
    [DllImport("kernel32.dll")] static extern int AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] static extern int CloseHandle(nint handle);
}
