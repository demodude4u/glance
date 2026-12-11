using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Glance;

/// <summary>
/// Keeps an installed Glance up to date from its GitHub releases, and says what it is doing:
///   - as soon as the first picture is on screen, a background thread reads a two-line version.txt
///     (version, SHA-256 of the installer) from the latest release (Stage.Checking);
///   - if that version is newer, it downloads the installer next to Glance's settings and checks the
///     SHA-256 (Stage.Downloading, with Progress);
///   - then the update is ready (Stage.Ready): the Update button installs it and reopens Glance, and
///     otherwise it goes in silently when the last Glance window is closed.
/// Nothing here runs before the first picture is on screen. "autoUpdate=0" in settings.ini turns it off.
///
/// A second source, for trying a build before it is released: a local pre-release, which `build.ps1 -Local` puts in
/// the local-build folder beside Glance's settings (the installer and a version.txt that also names the build's
/// commit). It is only looked at when the folder exists and GitHub has nothing newer, so a real release always wins.
/// It is offered when its version is newer, or the same version built from another commit; it is labelled as a local
/// pre-release, and unlike a release it is never installed silently on close: only the button or the command line
/// installs it.
///
/// The command line does the same without a window: Glance.exe --update [--local] [--check] (see <see cref="Command"/>).
/// </summary>
internal static unsafe class Updater
{
    [DllImport("urlmon.dll")] static extern int URLDownloadToFileW(nint caller, char* url, char* file, uint reserved, nint callback);
    [DllImport("wininet.dll")] static extern int DeleteUrlCacheEntryW(char* url);

    public const string Repository = "demodude4u/glance";
    const string Latest = "https://github.com/" + Repository + "/releases/latest/download/";
    const string Installer = "Glance.Setup.exe";

    public enum Stage { None, Checking, Downloading, Ready }

    static volatile int _stage;
    static volatile float _progress = -1;
    static long _since;
    static string _ready = "";
    static bool _now;                   // the Update button was pressed: reopen Glance once the installer is done
    static string? _reopen;

    public static Stage State => (Stage)_stage;
    /// <summary>0 to 1 while downloading, or below zero while the size is not known yet.</summary>
    public static float Progress => _progress;
    /// <summary>When the current stage began (a Stopwatch timestamp), for the busy animation.</summary>
    public static long Since => Volatile.Read(ref _since);
    /// <summary>The version that is waiting to be installed, once State is Ready.</summary>
    public static string ReadyVersion => _ready;
    /// <summary>What is waiting is a local pre-release, not a release from GitHub.</summary>
    public static bool ReadyLocal { get; private set; }

    /// <summary>
    /// An update on offer: its version, the installer's SHA-256 and, for a local pre-release, the commit it was built
    /// from. Written to ready.txt as "1.8.0", or "1.8.0+abc1234" for a local pre-release.
    /// </summary>
    sealed record Offer(string Version, string Hash, string Commit)
    {
        public bool Local => Commit.Length > 0;
        public string Tag => Local ? $"{Version}+{Commit}" : Version;
        public string Label => Local ? $"local pre-release {Version} ({Commit})" : Version;

        public static Offer FromTag(string tag)
        {
            int plus = tag.IndexOf('+');
            return plus < 0 ? new(tag, "", "") : new(tag[..plus], "", tag[(plus + 1)..]);
        }
    }

    /// <summary>Where `build.ps1 -Local` puts a local pre-release. Glance only looks once the folder exists.</summary>
    public static string LocalDir => Path.Combine(Loaders.DataDir, "local-build");

    // Test hooks: another place to look for releases, and (with GLANCE_TEST_DIR) a stage to show without any network.
    static readonly string Source = Environment.GetEnvironmentVariable("GLANCE_UPDATE_URL") is { Length: > 0 } u ? u : Latest;
    static readonly string? Fake = Environment.GetEnvironmentVariable("GLANCE_TEST_DIR") != null ? Environment.GetEnvironmentVariable("GLANCE_UPDATE_FAKE") : null;

    static string Dir => Path.Combine(Loaders.DataDir, "update");
    static string SetupFile => Path.Combine(Dir, Installer);
    static string ReadyFile => Path.Combine(Dir, "ready.txt");          // the version SetupFile holds, once verified
    static string CheckedFile => Path.Combine(Dir, "checked.txt");      // when we last looked

    static void Set(Stage s)
    {
        Volatile.Write(ref _since, Stopwatch.GetTimestamp());
        _stage = (int)s;
        App.Post(App.Refresh);
    }

    /// <summary>Called once the first picture is on screen, every time Glance opens.</summary>
    public static void Start()
    {
        if (Fake != null)
        {
            string[] f = Fake.Split(':');
            if (f[0] == "downloading") _progress = f.Length > 1 ? float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture) : -1;
            if (f[0] is "ready" or "ready-local") { _ready = f.Length > 1 ? f[1] : "9.9.9"; ReadyLocal = f[0] == "ready-local"; }
            Set(f[0] == "checking" ? Stage.Checking : f[0] == "downloading" ? Stage.Downloading : f[0] is "ready" or "ready-local" ? Stage.Ready : Stage.None);
            return;
        }
        if (!Settings.AutoUpdate || !Installed()) return;
        Set(Stage.Checking);
        new Thread(() =>
        {
            try { Welcome(); }
            catch { }
            try { if (FromGitHub() is Offer o) Fetch(o, progress: true); }
            catch { }       // no network, GitHub down, disk full: try again next time
            try { if (State != Stage.Ready && FromLocal() is Offer o) Fetch(o, progress: true); }        // nothing newer released: a local pre-release, if there is one
            catch { }
            try { if (State != Stage.Ready && Waiting() is Offer w) Ready(w); } catch { }       // one from an earlier run
            if (State != Stage.Ready) Set(Stage.None);
            else if (ReadyLocal) App.Post(() => App.Notify($"A local pre-release is ready: {_ready}  ·  the Local pre-release button installs it"));
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "update" }.Start();
    }

    static void Ready(Offer o)
    {
        _ready = o.Local ? $"{o.Version} ({o.Commit})" : o.Version;
        ReadyLocal = o.Local;
        Set(Stage.Ready);
    }

    /// <summary>Only a copy put there by the installer updates itself; a build run from a folder is left alone.</summary>
    static bool Installed()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Glance");
        string? where = k?.GetValue("InstallLocation") as string;
        string here = Path.GetDirectoryName(Environment.ProcessPath!)!;
        return where != null && string.Equals(where.TrimEnd('\\'), here.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    static bool Newer(string candidate) =>
        Version.TryParse(candidate, out var c) && Version.TryParse(AppVersion.Number, out var mine) && c > mine;

    static bool SameCommit(string commit) =>
        AppVersion.Commit.Length > 0 && commit.Length >= 7 && commit[..7].Equals(AppVersion.Commit[..Math.Min(7, AppVersion.Commit.Length)], StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Is this worth installing over the running copy? A release when its version is newer. A local pre-release also
    /// when it is the same version built from another commit; never an older version.
    /// </summary>
    static bool Wanted(Offer o) =>
        Newer(o.Version) || (o.Local && o.Version == AppVersion.Number && !SameCommit(o.Commit));

    /// <summary>The update already downloaded and verified, if it is still worth installing.</summary>
    static Offer? Waiting()
    {
        if (!File.Exists(ReadyFile) || !File.Exists(SetupFile)) return null;
        Offer o = Offer.FromTag(File.ReadAllText(ReadyFile).Trim());
        return Wanted(o) ? o : null;
    }

    /// <summary>First start after an update: say so once, and clear the downloaded installer away.</summary>
    static void Welcome()
    {
        if (!File.Exists(ReadyFile)) return;
        Offer ready = Offer.FromTag(File.ReadAllText(ReadyFile).Trim());
        if (Wanted(ready)) return;                                      // still waiting to be installed
        try { File.Delete(ReadyFile); File.Delete(SetupFile); } catch { }
        if (ready.Version != AppVersion.Number) return;
        if (!ready.Local) App.Post(() => App.Notify($"Glance was updated to version {ready.Version}"));
        else if (SameCommit(ready.Commit)) App.Post(() => App.Notify($"Glance was updated to the {ready.Label}"));
    }

    // ───────────────────────── Download, with progress ─────────────────────────
    // URLDownloadToFile reports how far it has got through an IBindStatusCallback. Native AOT has no COM
    // marshalling, so the object is laid out by hand: a pointer to a table of eleven functions.

    const int S_OK = 0, E_NOTIMPL = unchecked((int)0x80004001), E_NOINTERFACE = unchecked((int)0x80004002);
    static readonly Guid IUnknown = new("00000000-0000-0000-C000-000000000046"), IBindStatusCallback = new("79eac9c1-baf9-11ce-8c82-00aa004ba90b");
    static nint _callback;

    static nint Callback()
    {
        if (_callback != 0) return _callback;
        void** v = (void**)NativeMemory.Alloc(11, (nuint)sizeof(void*));
        v[0] = (delegate* unmanaged<nint, Guid*, nint*, int>)&QueryInterface;
        v[1] = (delegate* unmanaged<nint, uint>)&AddRef;
        v[2] = (delegate* unmanaged<nint, uint>)&AddRef;                                    // Release: never freed
        v[3] = (delegate* unmanaged<nint, uint, nint, int>)&OnStartBinding;
        v[4] = (delegate* unmanaged<nint, nint, int>)&GetPriority;
        v[5] = (delegate* unmanaged<nint, uint, int>)&OnLowResource;
        v[6] = (delegate* unmanaged<nint, uint, uint, uint, nint, int>)&OnProgress;
        v[7] = (delegate* unmanaged<nint, int, nint, int>)&OnStopBinding;
        v[8] = (delegate* unmanaged<nint, nint, nint, int>)&GetBindInfo;
        v[9] = (delegate* unmanaged<nint, uint, uint, nint, nint, int>)&OnDataAvailable;
        v[10] = (delegate* unmanaged<nint, nint, nint, int>)&OnObjectAvailable;
        void*** obj = (void***)NativeMemory.Alloc(1, (nuint)sizeof(void*));
        *obj = v;
        return _callback = (nint)obj;
    }

    [UnmanagedCallersOnly] static int QueryInterface(nint self, Guid* iid, nint* obj)
    {
        if (*iid == IUnknown || *iid == IBindStatusCallback) { *obj = self; return S_OK; }
        *obj = 0; return E_NOINTERFACE;
    }
    [UnmanagedCallersOnly] static uint AddRef(nint self) => 1;
    [UnmanagedCallersOnly] static int OnStartBinding(nint self, uint reserved, nint binding) => S_OK;
    [UnmanagedCallersOnly] static int GetPriority(nint self, nint priority) => E_NOTIMPL;
    [UnmanagedCallersOnly] static int OnLowResource(nint self, uint reserved) => S_OK;
    [UnmanagedCallersOnly] static int OnProgress(nint self, uint done, uint total, uint status, nint text)
    {
        if (total > 0 && State == Stage.Downloading) _progress = Math.Clamp(done / (float)total, 0, 1);
        return S_OK;
    }
    [UnmanagedCallersOnly] static int OnStopBinding(nint self, int result, nint error) => S_OK;
    [UnmanagedCallersOnly] static int GetBindInfo(nint self, nint flags, nint info) => E_NOTIMPL;
    [UnmanagedCallersOnly] static int OnDataAvailable(nint self, uint flags, uint size, nint format, nint medium) => S_OK;
    [UnmanagedCallersOnly] static int OnObjectAvailable(nint self, nint iid, nint obj) => S_OK;

    static bool Download(string name, string to, bool progress = false)
    {
        string url = Source + name;
        fixed (char* pu = url) fixed (char* pf = to)
        {
            DeleteUrlCacheEntryW(pu);                                   // never a stale copy from the system cache
            return URLDownloadToFileW(0, pu, pf, 0, progress ? Callback() : 0) == 0 && File.Exists(to);
        }
    }

    static string Sha256(string file)
    {
        using var f = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    /// <summary>Reads version.txt from the latest release. Null when there is nothing newer; throws when GitHub cannot be reached.</summary>
    static Offer? FromGitHub()
    {
        Directory.CreateDirectory(Dir);
        string info = Path.Combine(Dir, "version.txt");
        try { File.Delete(info); } catch { }
        if (!Download("version.txt", info)) throw new IOException("Couldn't read the latest release from GitHub.");
        File.WriteAllText(CheckedFile, DateTime.UtcNow.ToString("o"));
        string[] lines = File.ReadAllLines(info);
        if (lines.Length < 2) throw new IOException("The latest release on GitHub has no usable version.txt.");
        var o = new Offer(lines[0].Trim(), lines[1].Trim(), "");
        return Wanted(o) && o.Hash.Length == 64 ? o : null;
    }

    /// <summary>The local pre-release, read from version.txt in the local-build folder: three lines, version, SHA-256, commit.</summary>
    static Offer? ReadLocal()
    {
        string info = Path.Combine(LocalDir, "version.txt");
        if (!File.Exists(info) || !File.Exists(Path.Combine(LocalDir, Installer))) return null;
        string[] lines = File.ReadAllLines(info);
        if (lines.Length < 3 || lines[1].Trim().Length != 64 || lines[2].Trim().Length < 7) return null;
        return new Offer(lines[0].Trim(), lines[1].Trim(), lines[2].Trim()[..7].ToLowerInvariant());
    }

    static Offer? FromLocal() => ReadLocal() is Offer o && Wanted(o) ? o : null;

    /// <summary>
    /// Brings the offer's installer into the update folder (a download from GitHub, a copy of a local pre-release),
    /// checks its SHA-256 and marks it ready. False when it could not be had or did not match.
    /// </summary>
    static bool Fetch(Offer o, bool progress)
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(ReadyFile) && File.ReadAllText(ReadyFile).Trim() == o.Tag && File.Exists(SetupFile)
            && Sha256(SetupFile).Equals(o.Hash, StringComparison.OrdinalIgnoreCase))              // already waiting
        {
            Ready(o);
            return true;
        }

        _progress = -1;
        Set(Stage.Downloading);
        try { File.Delete(ReadyFile); } catch { }
        string part = SetupFile + ".part";
        try { File.Delete(part); } catch { }
        if (o.Local)
        {
            try { File.Copy(Path.Combine(LocalDir, Installer), part, true); } catch { return false; }
        }
        else if (!Download(Installer, part, progress)) return false;
        if (!Sha256(part).Equals(o.Hash, StringComparison.OrdinalIgnoreCase)) { File.Delete(part); return false; }   // damaged or not what was published
        File.Move(part, SetupFile, true);
        File.WriteAllText(ReadyFile, o.Tag);
        _progress = 1;
        Ready(o);
        return true;
    }

    /// <summary>One line per event in update\update.log, so a failed update can be explained afterwards.</summary>
    static void Log(string what)
    {
        try { Directory.CreateDirectory(Dir); File.AppendAllText(Path.Combine(Dir, "update.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Glance {AppVersion.Number}: {what}\r\n"); } catch { }
    }

    /// <summary>Another Glance from this install is open, so its files cannot be replaced yet.</summary>
    static bool OthersOpen()
    {
        string here = Path.GetDirectoryName(Environment.ProcessPath!)!;
        foreach (var p in Process.GetProcessesByName("Glance"))
            try
            {
                if (p.Id != Environment.ProcessId && !p.HasExited && p.MainModule!.FileName.StartsWith(here + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            finally { p.Dispose(); }
        return false;
    }

    /// <summary>
    /// The Update button: true if Glance should now close. The installer then replaces it and opens it again
    /// on the same file. False (with a note on screen) if another Glance window is in the way.
    /// </summary>
    public static bool InstallNow(string? file)
    {
        if (State != Stage.Ready) return false;
        if (OthersOpen()) { App.Notify("Close the other Glance windows, then update"); return false; }
        _now = true; _reopen = file;
        return true;
    }

    /// <summary>
    /// Called as Glance closes: hand over to the downloaded installer, which waits for us to be gone. A release goes
    /// in on any close; a local pre-release only when its button was pressed.
    /// </summary>
    public static void ApplyOnExit()
    {
        try
        {
            if (!Settings.AutoUpdate || Waiting() is not Offer o || !Installed()) return;
            if (o.Local && !_now) return;
            Hand(o, _now, _reopen, (_now ? "Update pressed" : "closing") + "; handing over to the installer for " + o.Label);
        }
        catch (Exception ex) { Log("could not start the installer: " + ex.Message); }
    }

    /// <summary>Starts the verified installer in update mode; it waits for this process to end, then replaces Glance.</summary>
    static void Hand(Offer o, bool reopen, string? file, string why)
    {
        var start = new ProcessStartInfo(SetupFile) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--update");
        start.ArgumentList.Add("--wait-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        if (reopen)
        {
            start.ArgumentList.Add("--reopen");
            if (file != null) start.ArgumentList.Add(file);
        }
        Log(why);
        Process.Start(start)?.Dispose();
    }

    // ───────────────────────── Command line ─────────────────────────

    /// <summary>What <see cref="Command"/> returns, as the process exit code.</summary>
    public const int Updated = 0, Failed = 1, UpToDate = 2, InTheWay = 3;

    /// <summary>
    /// Glance.exe --update [--local] [--check]: the same check, download and SHA-256 test as the update indicator,
    /// without a window. --update takes the latest GitHub release; --local takes the local pre-release instead;
    /// --check only says what there is. Installing hands over to the installer, which finishes a few seconds after
    /// this process ends (its result goes to update.log in the update folder).
    /// Returns <see cref="Updated"/> (or, with --check, an update is there), <see cref="UpToDate"/>,
    /// <see cref="InTheWay"/> (another Glance window from this install is open) or <see cref="Failed"/>.
    /// </summary>
    public static int Command(bool local, bool check, Action<string> say)
    {
        if (!Installed())
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Glance");
            say(k?.GetValue("InstallLocation") is string where
                ? $"This Glance is not the installed one. Run {Path.Combine(where, "Glance.exe")} --update instead."
                : "Glance is not installed, so there is nothing to update. Run Glance Setup.exe to install it.");
            return Failed;
        }
        try { Welcome(); } catch { }
        string from = local ? LocalDir : "GitHub (" + Repository + ")";
        Offer? o;
        try
        {
            if (local)
            {
                if (ReadLocal() is not Offer l) { say($"There is no local pre-release in {LocalDir}. Make one with: build.ps1 -Local"); return Failed; }
                o = Wanted(l) ? l : null;
                if (o == null) { say($"Glance {AppVersion.Full} is up to date: the local pre-release in {LocalDir} is {l.Version} ({l.Commit})."); return UpToDate; }
            }
            else o = FromGitHub();
        }
        catch (Exception ex) { say("Couldn't check " + from + ": " + ex.Message); return Failed; }
        if (o == null) { say($"Glance {AppVersion.Full} is up to date with the latest release on GitHub."); return UpToDate; }
        if (check) { say($"An update is available: {o.Label} (this is {AppVersion.Full})."); return Updated; }
        if (OthersOpen()) { say("Close the other Glance windows, then run this again."); return InTheWay; }
        say(o.Local ? $"Copying the {o.Label} from {from}..." : $"Downloading {o.Label} from {from}...");
        bool got;
        try { got = Fetch(o, progress: false); }
        catch (Exception ex) { say("Couldn't fetch it: " + ex.Message); return Failed; }
        if (!got) { say("Couldn't fetch it, or its SHA-256 did not match version.txt. Nothing was changed."); return Failed; }
        try { Hand(o, reopen: false, null, "command line; handing over to the installer for " + o.Label); }
        catch (Exception ex) { say("Couldn't start the installer: " + ex.Message); return Failed; }
        say($"Installing {o.Label} over {AppVersion.Full}. The installer finishes a few seconds after this; it logs to {Path.Combine(Dir, "update.log")}.");
        return Updated;
    }
}
