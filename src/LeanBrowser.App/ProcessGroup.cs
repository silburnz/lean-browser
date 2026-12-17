using System.Runtime.InteropServices;
using System.Text;

namespace LeanBrowser.App;

/// <summary>Puts Lean Browser and all its CEF helper processes in one Win32 job object, so every helper dies with the app
/// and no orphan LeanBrowser.exe helpers are left behind. Programs we launch on purpose (VPN client, Explorer, Notepad, Edge)
/// are started outside the job so closing the browser doesn't close them.</summary>
static class ProcessGroup
{
    const int JobObjectExtendedLimitInformation = 9;
    const uint JOB_OBJECT_LIMIT_BREAKAWAY_OK = 0x00000800;
    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
    const uint CREATE_BREAKAWAY_FROM_JOB = 0x01000000;
    const uint CREATE_NO_WINDOW = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_PROCESS_ID_LIST { public uint NumberOfAssignedProcesses, NumberOfProcessIdsInList; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int cls, IntPtr info, int len, out int ret);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string? r1; public string? desktop; public string? title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, r2; public IntPtr r3, stdin, stdout, stderr; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static IntPtr _job = IntPtr.Zero;
    public static bool InJob { get; private set; }
    public static string Status { get; private set; } = "not set up";

    public static void Setup()
    {
        try
        {
            _job = CreateJobObject(IntPtr.Zero, null);
            if (_job == IntPtr.Zero) { Status = "CreateJobObject failed (" + Marshal.GetLastWin32Error() + ")"; Diag.Log("startup", "job object: " + Status, DiagLevel.Warn); return; }
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_BREAKAWAY_OK;
            if (!SetInformationJobObject(_job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            { Status = "SetInformationJobObject failed (" + Marshal.GetLastWin32Error() + ")"; Diag.Log("startup", "job object: " + Status, DiagLevel.Warn); return; }
            if (!AssignProcessToJobObject(_job, GetCurrentProcess()))
            {
                bool already; IsProcessInJob(GetCurrentProcess(), IntPtr.Zero, out already);
                Status = "couldn't assign the main process (" + Marshal.GetLastWin32Error() + (already ? ", already in another job" : "") + ")";
                Diag.Log("startup", "job object: " + Status, DiagLevel.Warn); return;
            }
            InJob = true;
            Status = "main process in job (kill helpers on close, breakaway allowed for launched apps)";
            Diag.Log("startup", "job object: " + Status, DiagLevel.Ok);
        }
        catch (Exception ex) { Status = "not available: " + ex.Message; Diag.Log("startup", "job object: " + Status, DiagLevel.Warn); }
    }

    /// <summary>Process ids in the job, including the main process. -1 if unknown.</summary>
    public static int ProcessCount()
    {
        if (!InJob) return -1;
        int len = 8 + 64 * IntPtr.Size;
        var buf = Marshal.AllocHGlobal(len);
        try
        {
            if (!QueryInformationJobObject(_job, 3 /* JobObjectBasicProcessIdList */, buf, len, out _)) return -1;
            return Marshal.ReadInt32(buf, 0);
        }
        catch { return -1; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static int _lastCount = -2;
    public static void LogChildren()
    {
        int n = ProcessCount();
        if (n == _lastCount) return;
        _lastCount = n;
        if (n < 0) Diag.Log("startup", "helper processes: count unavailable (job object not active)");
        else Diag.Log("startup", "helper processes: " + Math.Max(0, n - 1) + " (job has " + n + " process(es) including the main one)");
    }

    /// <summary>Starts a program outside our job (it keeps running after Lean Browser closes). Returns the process, or null on failure.</summary>
    public static System.Diagnostics.Process? StartOutsideJob(string exe, string args, bool noWindow = false)
    {
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            var cmd = new StringBuilder("\"" + exe + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args));
            uint flags = (InJob ? CREATE_BREAKAWAY_FROM_JOB : 0) | (noWindow ? CREATE_NO_WINDOW : 0);
            if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, null, ref si, out var pi))
            {
                Diag.Log("startup", "launch outside job failed for " + Path.GetFileName(exe) + " (" + Marshal.GetLastWin32Error() + "), using normal start");
                return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = noWindow });
            }
            CloseHandle(pi.thread);
            var p = System.Diagnostics.Process.GetProcessById(pi.pid);
            CloseHandle(pi.process);
            return p;
        }
        catch (Exception ex)
        {
            Diag.Log("startup", "launch failed for " + Path.GetFileName(exe) + ": " + ex.Message, DiagLevel.Warn);
            return null;
        }
    }

    /// <summary>Makes sure a helper we started (the 32-bit IE mode host) is in our job, so it closes with the browser.
    /// Children normally join automatically; this checks and assigns it if not. Returns a short status for the log.</summary>
    public static string Adopt(System.Diagnostics.Process p)
    {
        try
        {
            if (!InJob) return "job object not active (" + Status + ")";
            if (IsProcessInJob(p.Handle, _job, out var inJob) && inJob) return "in Lean Browser's job";
            return AssignProcessToJobObject(_job, p.Handle) ? "added to Lean Browser's job" : "couldn't add to the job (" + Marshal.GetLastWin32Error() + ")";
        }
        catch (Exception ex) { return "job check failed: " + ex.Message; }
    }

    /// <summary>Opens a file/folder with a Windows program (explorer, notepad) outside the job.</summary>
    public static void OpenOutsideJob(string exe, string args) => StartOutsideJob(exe, args);
}
