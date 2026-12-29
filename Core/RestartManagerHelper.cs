using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Win11Cleaner.Core;

public sealed record RunningAppProcessInfo(
    int ProcessId,
    string ProcessName,
    string ExecutablePath,
    string WindowTitle);

/// <summary>
/// Safe managed Windows Restart Manager (rstrtmgr.dll) helper for detecting
/// and gracefully closing running/file-locking apps before updates or uninstalls.
/// </summary>
public static class RestartManagerHelper
{
    private const int ErrorMoreData = 234;
    private const int RmSessionKeyLength = 33;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Win11Cleaner", "explorer", "dwm", "svchost", "csrss", "lsass",
        "winlogon", "wininit", "services", "System", "Idle", "Registry",
        "smss", "fontdrvhost", "audiodg", "sihost", "taskhostw"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        string[] rgsFileNames,
        uint nApplications,
        RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
        out uint lpdwRebootReasons);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static string TryGetProcessImagePath(int pid)
    {
        IntPtr hProc = IntPtr.Zero;
        try
        {
            hProc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (hProc == IntPtr.Zero) return "";
            var sb = new StringBuilder(1024);
            int cap = sb.Capacity;
            return QueryFullProcessImageNameW(hProc, 0, sb, ref cap) ? sb.ToString(0, cap) : "";
        }
        catch
        {
            return "";
        }
        finally
        {
            if (hProc != IntPtr.Zero)
                CloseHandle(hProc);
        }
    }

    public static List<RunningAppProcessInfo> FindRunningProcessesForApp(
        string? installLocation,
        IEnumerable<string>? knownExeNames)
    {
        var results = new Dictionary<int, RunningAppProcessInfo>();
        int myPid = Environment.ProcessId;

        string normalizedDir = "";
        if (!string.IsNullOrWhiteSpace(installLocation))
        {
            try
            {
                string full = Path.GetFullPath(installLocation.Trim().Trim('"'));
                if (full.Length > 4 && Directory.Exists(full))
                    normalizedDir = full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            }
            catch { }
        }

        var exeNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (knownExeNames != null)
        {
            foreach (string raw in knownExeNames)
            {
                string clean = Path.GetFileNameWithoutExtension(raw?.Trim() ?? "");
                if (clean.Length >= 3 && !ProtectedProcessNames.Contains(clean))
                    exeNameSet.Add(clean);
            }
        }

        // 1. Direct path / known executable match across live processes
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id == myPid || ProtectedProcessNames.Contains(proc.ProcessName))
                        continue;

                    string path = TryGetProcessImagePath(proc.Id);
                    bool matched = false;
                    if (!string.IsNullOrEmpty(normalizedDir) && !string.IsNullOrEmpty(path) &&
                        path.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                    }
                    else if (exeNameSet.Contains(proc.ProcessName))
                    {
                        matched = true;
                    }

                    if (matched)
                    {
                        results[proc.Id] = new RunningAppProcessInfo(
                            proc.Id,
                            proc.ProcessName,
                            path,
                            SafeGetMainWindowTitle(proc));
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { }

        // 2. Restart Manager locked-file detection on up to 64 executables/DLLs in installLocation
        if (!string.IsNullOrEmpty(normalizedDir))
        {
            try
            {
                var files = EnumerateSampleBinaries(normalizedDir, 64);
                if (files.Length > 0)
                {
                    foreach (int pid in FindProcessIdsLockingFiles(files))
                    {
                        if (pid == myPid || results.ContainsKey(pid)) continue;
                        try
                        {
                            using var p = Process.GetProcessById(pid);
                            if (ProtectedProcessNames.Contains(p.ProcessName)) continue;
                            results[pid] = new RunningAppProcessInfo(
                                pid,
                                p.ProcessName,
                                TryGetProcessImagePath(pid),
                                SafeGetMainWindowTitle(p));
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        return results.Values.OrderBy(r => r.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<int> FindProcessIdsLockingFiles(string[] filePaths)
    {
        var pids = new List<int>();
        if (filePaths.Length == 0) return pids;

        uint handle = 0;
        var sessionKey = new StringBuilder(RmSessionKeyLength + 8);
        try
        {
            if (RmStartSession(out handle, 0, sessionKey) != 0)
                return pids;

            if (RmRegisterResources(handle, (uint)filePaths.Length, filePaths, 0, null, 0, null) != 0)
                return pids;

            uint needed = 0;
            uint count = 0;
            int res = RmGetList(handle, out needed, ref count, null, out _);
            if (res == ErrorMoreData && needed > 0)
            {
                var infos = new RM_PROCESS_INFO[needed];
                count = needed;
                res = RmGetList(handle, out needed, ref count, infos, out _);
                if (res == 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (infos[i].Process.dwProcessId > 0)
                            pids.Add(infos[i].Process.dwProcessId);
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (handle != 0)
            {
                try { RmEndSession(handle); } catch { }
            }
        }
        return pids;
    }

    public static async Task<int> CloseProcessesSafelyAsync(
        IReadOnlyList<RunningAppProcessInfo> targets,
        Action<string>? log)
    {
        if (targets.Count == 0) return 0;
        int closedCount = 0;

        foreach (var t in targets)
        {
            if (ProtectedProcessNames.Contains(t.ProcessName)) continue;
            try
            {
                using var p = Process.GetProcessById(t.ProcessId);
                if (p.HasExited) continue;
                p.CloseMainWindow();
            }
            catch { }
        }

        await Task.Delay(3500);

        foreach (var t in targets)
        {
            if (ProtectedProcessNames.Contains(t.ProcessName)) continue;
            try
            {
                using var p = Process.GetProcessById(t.ProcessId);
                if (p.HasExited)
                {
                    closedCount++;
                    log?.Invoke(L.T($"[إغلاق آمن] أُغلق {t.ProcessName} (PID {t.ProcessId}) بلطف.", $"[Safe Close] Closed {t.ProcessName} (PID {t.ProcessId}) gracefully."));
                    continue;
                }
                p.Kill(entireProcessTree: true);
                closedCount++;
                log?.Invoke(L.T($"[إغلاق] تم إنهاء العملية {t.ProcessName} (PID {t.ProcessId}).", $"[Closed] Terminated {t.ProcessName} (PID {t.ProcessId})."));
            }
            catch { }
        }
        return closedCount;
    }

    private static string[] EnumerateSampleBinaries(string dir, int maxCount)
    {
        var list = new List<string>(maxCount);
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
            {
                list.Add(f);
                if (list.Count >= maxCount) return list.ToArray();
            }
            foreach (string f in Directory.EnumerateFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                list.Add(f);
                if (list.Count >= maxCount) return list.ToArray();
            }
        }
        catch { }
        return list.ToArray();
    }

    private static string SafeGetMainWindowTitle(Process p)
    {
        try { return p.MainWindowTitle ?? ""; } catch { return ""; }
    }
}
