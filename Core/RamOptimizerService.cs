using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// Smart RAM Booster (Defender-safe, zero kernel drivers):
/// - Manual 1-click RAM trim (Working Sets + optional Standby/Modified list purge)
/// - Optional Task Scheduler background watcher (\Win11Cleaner\GameRamWatcher)
///   that frees idle RAM when Steam or user-specified games launch (never trims active game or drivers!).
/// </summary>
public static class RamOptimizerService
{
    public const string WatcherTaskFolder = @"\Win11Cleaner\";
    public const string WatcherTaskName = "GameRamWatcher";
    public const string WatcherFullTaskName = WatcherTaskFolder + WatcherTaskName;
    public const string WatcherCliArgument = "--ram-watcher";

    private const string MutexName = @"Local\Win11Cleaner_RamWatcher_Mutex";
    private const string StopEventName = @"Local\Win11Cleaner_StopRamWatcher";

    private const int SystemMemoryListInformation = 80;
    private const int MemoryFlushModifiedList = 3;
    private const int MemoryPurgeStandbyList = 4;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x0002;
    private const string SeProfileSingleProcessPrivilege = "SeProfileSingleProcessPrivilege";

    private static readonly HashSet<string> NeverTrimProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "MemCompression", "smss", "csrss", "wininit",
        "services", "lsass", "winlogon", "dwm", "audiodg", "fontdrvhost", "explorer",
        "nvcontainer", "nvdisplay.container", "amdrsserv", "radeonsoftware", "Win11Cleaner",
        "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int SystemInformationClass, ref int SystemInformation, int SystemInformationLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValueW(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState,
        int BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private static (double UsedGB, double TotalGB) ReadPhysicalMemory()
    {
        var mem = new MEMORYSTATUSEX();
        if (!GlobalMemoryStatusEx(mem) || mem.ullTotalPhys == 0)
            return (0, 0);
        double total = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        double avail = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
        return (Math.Max(0, total - avail), total);
    }

    private static bool EnableProfileSingleProcessPrivilege()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            using var current = Process.GetCurrentProcess();
            if (!OpenProcessToken(current.Handle, TokenAdjustPrivileges | TokenQuery, out token))
                return false;
            if (!LookupPrivilegeValueW(null, SeProfileSingleProcessPrivilege, out var luid))
                return false;
            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled
            };
            return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) &&
                   Marshal.GetLastWin32Error() == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    public static async Task<RamOptimizeResult> OptimizeRamAsync(
        bool purgeStandbyList,
        IEnumerable<string>? extraExcludedExeNames,
        string triggerSource,
        Action<string>? log)
    {
        var (beforeUsed, total) = ReadPhysicalMemory();
        var excluded = new HashSet<string>(NeverTrimProcesses, StringComparer.OrdinalIgnoreCase);

        if (extraExcludedExeNames != null)
        {
            foreach (string raw in extraExcludedExeNames)
            {
                string clean = Path.GetFileNameWithoutExtension(raw?.Trim() ?? "");
                if (!string.IsNullOrWhiteSpace(clean))
                    excluded.Add(clean);
            }
        }

        // Protect currently focused window/game so active gameplay never stutters
        int fgPid = 0;
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                fgPid = (int)pid;
            }
        }
        catch { }

        int myPid = Environment.ProcessId;
        int trimmed = 0;
        var trimmedSamples = new List<(string Name, int Pid, long BeforeBytes)>();
        var protectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                string pName = p.ProcessName;
                if (p.Id == myPid || p.Id == fgPid || excluded.Contains(pName))
                {
                    if (p.Id == fgPid ||
                        pName.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("Win11Cleaner", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("nvcontainer", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("amdrsserv", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("audiodg", StringComparison.OrdinalIgnoreCase) ||
                        (extraExcludedExeNames != null && extraExcludedExeNames.Any(x =>
                            string.Equals(Path.GetFileNameWithoutExtension(x?.Trim() ?? ""), pName, StringComparison.OrdinalIgnoreCase))))
                    {
                        protectedNames.Add(p.Id == fgPid ? $"{pName} ({L.T("نشط بالأمام", "Active")})" : pName);
                    }
                    continue;
                }

                long beforeBytes = 0;
                try { beforeBytes = p.WorkingSet64; } catch { }
                if (EmptyWorkingSet(p.Handle))
                {
                    trimmed++;
                    if (beforeBytes > 0)
                        trimmedSamples.Add((pName, p.Id, beforeBytes));
                }
            }
            catch { }
            finally
            {
                p.Dispose();
            }
        }

        // Measure post-trim working sets per process (grouped by name)
        var groupedDeltas = new Dictionary<string, (int Count, long BeforeBytes, long AfterBytes)>(StringComparer.OrdinalIgnoreCase);
        long totalWsFreedBytes = 0;
        foreach (var sample in trimmedSamples)
        {
            long afterBytes = sample.BeforeBytes;
            try
            {
                using var proc = Process.GetProcessById(sample.Pid);
                afterBytes = proc.WorkingSet64;
            }
            catch
            {
                afterBytes = sample.BeforeBytes;
            }

            long delta = Math.Max(0, sample.BeforeBytes - afterBytes);
            totalWsFreedBytes += delta;

            if (groupedDeltas.TryGetValue(sample.Name, out var acc))
                groupedDeltas[sample.Name] = (acc.Count + 1, acc.BeforeBytes + sample.BeforeBytes, acc.AfterBytes + afterBytes);
            else
                groupedDeltas[sample.Name] = (1, sample.BeforeBytes, afterBytes);
        }

        bool standbyPurged = false;
        if (purgeStandbyList && EnableProfileSingleProcessPrivilege())
        {
            try
            {
                int cmdFlush = MemoryFlushModifiedList;
                NtSetSystemInformation(SystemMemoryListInformation, ref cmdFlush, sizeof(int));
                int cmdPurge = MemoryPurgeStandbyList;
                standbyPurged = NtSetSystemInformation(SystemMemoryListInformation, ref cmdPurge, sizeof(int)) == 0;
            }
            catch { }
        }

        await Task.Delay(300);
        var (afterUsed, _) = ReadPhysicalMemory();
        double freedMb = Math.Max(0, Math.Round((beforeUsed - afterUsed) * 1024.0, 0));
        double wsFreedMb = Math.Round(totalWsFreedBytes / 1048576.0, 1);
        double standbyEstMb = Math.Max(0, Math.Round(freedMb - wsFreedMb, 1));

        var topEntries = groupedDeltas
            .Select(kv => new RamProcessTrimEntry
            {
                Name = kv.Key,
                InstanceCount = kv.Value.Count,
                BeforeMB = Math.Round(kv.Value.BeforeBytes / 1048576.0, 1),
                AfterMB = Math.Round(kv.Value.AfterBytes / 1048576.0, 1),
                FreedMB = Math.Round(Math.Max(0, kv.Value.BeforeBytes - kv.Value.AfterBytes) / 1048576.0, 1)
            })
            .Where(e => e.FreedMB >= 0.5)
            .OrderByDescending(e => e.FreedMB)
            .Take(25)
            .ToList();

        var res = new RamOptimizeResult
        {
            BeforeUsedGB = Math.Round(beforeUsed, 2),
            AfterUsedGB = Math.Round(afterUsed, 2),
            TotalGB = Math.Round(total, 1),
            FreedMB = freedMb,
            WorkingSetFreedMB = wsFreedMb,
            StandbyEstimatedFreedMB = standbyEstMb,
            TrimmedProcesses = trimmed,
            ClosedProcessesCount = 0,
            StandbyPurged = standbyPurged,
            TriggerSource = triggerSource,
            TopTrimmedProcesses = topEntries,
            ProtectedProcessNames = protectedNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(20).ToList()
        };

        string freedText = freedMb >= 1024.0 ? $"{freedMb / 1024.0:F2} GB" : $"{freedMb:F0} MB";
        string topSummary = topEntries.Count > 0
            ? string.Join("، ", topEntries.Take(6).Select(t => $"{t.DisplaySummary}: -{t.FreedMB:F0} MB"))
            : L.T("لا توجد برامج ثقيلة", "None significant");
        log?.Invoke(L.T(
            $"[تحرير الرام — {triggerSource}] تم تحرير {freedText} ({res.BeforeUsedGB:F2} GB ← {res.AfterUsedGB:F2} GB من {res.TotalGB:F1} GB) | مقلّصة: {trimmed} | مغلقة قسراً: 0 | Standby: {(standbyPurged ? $"نعم (~{standbyEstMb:F0} MB)" : "لا")}\n    ↳ أبرز البرامج المقلّصة: {topSummary}",
            $"[RAM Boost — {triggerSource}] Freed {freedText} ({res.BeforeUsedGB:F2} GB -> {res.AfterUsedGB:F2} GB of {res.TotalGB:F1} GB) | Trimmed: {trimmed} | Force-closed: 0 | Standby: {(standbyPurged ? $"Yes (~{standbyEstMb:F0} MB)" : "No")}\n    ↳ Top trimmed: {topSummary}"));
        return res;
    }

    // ==================== OPTIONAL TASK SCHEDULER GAME/STEAM WATCHER ====================

    public static async Task<bool> IsWatcherTaskRegisteredAsync()
    {
        var st = await PackageManagerService.QueryTaskStatusAsync(WatcherFullTaskName);
        return st.Exists;
    }

    public static async Task<bool> SetAutoGameWatcherEnabledAsync(RamBoosterSettings settings, Action<string>? log)
    {
        if (!settings.AutoBoostOnGameLaunch)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(StopEventName, out var ev))
                {
                    ev.Set();
                    ev.Dispose();
                }
            }
            catch { }

            await ProcessHelper.RunAsync("schtasks.exe", $"/End /TN \"{WatcherFullTaskName}\"", 10_000);
            await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{WatcherFullTaskName}\" /F", 15_000);
            log?.Invoke(L.T(
                "[مراقب الألعاب] تم تعطيل وحذف مراقب تحرير الرام التلقائي بالكامل (صفر استهلاك بالخلفية).",
                "[Game Watcher] Disabled and removed auto RAM watcher task (zero background usage)."));
            return true;
        }

        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
        {
            log?.Invoke(L.T("[تنبيه] يتطلب تفعيل مراقب الألعاب التشغيل من ملف Win11Cleaner.exe.",
                            "[Notice] Game watcher requires running from Win11Cleaner.exe."));
            return false;
        }

        string userSid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        if (string.IsNullOrEmpty(userSid)) return false;

        string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{SecurityElement.Escape(App.AuthorName)} (Win11Cleaner)</Author>
    <Description>Optional Game/Steam RAM Booster Watcher (Win11Cleaner v14.0).</Description>
    <URI>{WatcherFullTaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger><Enabled>true</Enabled><UserId>{userSid}</UserId></LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{userSid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>{WatcherCliArgument}</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tmpXml = Path.Combine(Path.GetTempPath(), $"w11c_ram_task_{Guid.NewGuid():N}.xml");
        try
        {
            // Stop any running instance so newly saved settings take effect immediately on restart
            try
            {
                if (EventWaitHandle.TryOpenExisting(StopEventName, out var ev))
                {
                    ev.Set();
                    ev.Dispose();
                }
            }
            catch { }
            await ProcessHelper.RunAsync("schtasks.exe", $"/End /TN \"{WatcherFullTaskName}\"", 8_000);

            await File.WriteAllTextAsync(tmpXml, xml, Encoding.Unicode);
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{WatcherFullTaskName}\" /XML \"{tmpXml}\" /F", 20_000);
            if (r.ExitCode != 0)
            {
                log?.Invoke(L.T($"[خطأ] تعذّر تسجيل مهمة مراقب الرام: {r.StdErr}",
                                $"[Error] Failed to register RAM watcher task: {r.StdErr}"));
                return false;
            }

            // Start watcher immediately so user doesn't have to reboot
            await ProcessHelper.RunAsync("schtasks.exe", $"/Run /TN \"{WatcherFullTaskName}\"", 10_000);
            log?.Invoke(L.T(
                $"[مراقب الألعاب] تم التفعيل بنجاح! سيُحرَّر الرام تلقائياً عند تشغيل ({string.Join(", ", settings.WatchedExecutables)}).",
                $"[Game Watcher] Enabled! RAM will auto-boost on launch of ({string.Join(", ", settings.WatchedExecutables)})."));
            return true;
        }
        finally
        {
            try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
        }
    }

    public static async Task RunRamWatcherDaemonAsync()
    {
        using var mutex = new Mutex(false, MutexName, out bool createdNew);
        if (!createdNew) return;

        using var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
        string logFile = Path.Combine(RuntimePaths.LogsDir, "RamBooster.log");
        void Log(string msg)
        {
            try { File.AppendAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}{Environment.NewLine}", Encoding.UTF8); } catch { }
        }

        DateTime lastSettingsMtime = DateTime.MinValue;
        RamBoosterSettings cfg = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath).RamBooster ?? new RamBoosterSettings();
        var previouslyRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime lastBoostUtc = DateTime.MinValue;
        bool isFirstScan = true;

        Log("Game RAM Watcher daemon started.");

        while (true)
        {
            try
            {
                if (File.Exists(RuntimePaths.SettingsPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(RuntimePaths.SettingsPath);
                    if (mtime != lastSettingsMtime)
                    {
                        var loaded = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath).RamBooster;
                        if (loaded != null)
                        {
                            bool wasIgnoring = cfg.IgnoreAlreadyRunningOnStart;
                            cfg = loaded;
                            lastSettingsMtime = mtime;
                            if (wasIgnoring && !cfg.IgnoreAlreadyRunningOnStart)
                                previouslyRunning.Clear();
                        }
                    }
                }
            }
            catch { }

            if (!cfg.AutoBoostOnGameLaunch)
            {
                Log("AutoBoostOnGameLaunch disabled in settings — exiting daemon.");
                break;
            }

            var watched = (cfg.WatchedExecutables ?? new List<string>())
                .Select(x => Path.GetFileNameWithoutExtension(x?.Trim() ?? ""))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var currentlyRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? newlyLaunched = null;

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (watched.Contains(p.ProcessName))
                    {
                        currentlyRunning.Add(p.ProcessName);
                        if ((!isFirstScan || !cfg.IgnoreAlreadyRunningOnStart) && !previouslyRunning.Contains(p.ProcessName))
                            newlyLaunched ??= p.ProcessName;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            previouslyRunning = currentlyRunning;
            isFirstScan = false;

            if (newlyLaunched != null &&
                DateTime.UtcNow - lastBoostUtc >= TimeSpan.FromMinutes(Math.Max(1, cfg.CooldownMinutes)))
            {
                lastBoostUtc = DateTime.UtcNow;
                await Task.Delay(1500);
                await OptimizeRamAsync(cfg.PurgeStandbyList, cfg.WatchedExecutables, newlyLaunched + ".exe", Log);
            }

            if (stopEvent.WaitOne(4000))
            {
                Log("Stop signal received — exiting daemon.");
                break;
            }
        }
    }
}
