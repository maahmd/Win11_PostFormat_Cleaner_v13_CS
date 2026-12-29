using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Win11Cleaner.Core;

public sealed record GameFpsSnapshot(
    bool IsEtwActive,
    int ActivePid,
    string ActiveAppName,
    int CurrentFps,
    double AvgFrameTimeMs,
    int OnePercentLowFps);

/// <summary>
/// External Windows 11 x64 Real-Time ETW Frame-Rate Monitor (PresentMon / Xbox Game Bar architecture).
/// 100% Anti-Cheat Safe: zero DLL injection, zero process memory hooks, zero kernel drivers.
/// Listens externally to Microsoft-Windows-DXGI (DX10/11/12), Microsoft-Windows-D3D9 (DX9),
/// and Microsoft-Windows-DxgKrnl (Vulkan/OpenGL fallback) ONLY while the floating HUD is open,
/// and stops the ETW session immediately when the HUD closes.
/// </summary>
public static class GameFpsMonitorService
{
    private const string SessionName = "Win11Cleaner_FpsHud_Session";

    // Official Microsoft ETW Provider GUIDs (verified against Intel PresentMon)
    private static readonly Guid DxgiProviderGuid = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9ProviderGuid = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnlProviderGuid = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    // Official Event IDs
    private const ushort DxgiPresentStartId = 42;            // 0x002A
    private const ushort DxgiPresentMpoStartId = 55;         // 0x0037
    private const ushort D3D9PresentStartId = 1;             // 0x0001
    private const ushort DxgKrnlPresentInfoId = 184;         // 0x00B8
    private const uint DxgiPresentTestFlag = 1;

    // ETW Win32 Constants
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const uint EventTraceRealTimeMode = 0x00000100;
    private const uint ProcessTraceModeRealTime = 0x00000100;
    private const uint ProcessTraceModeEventRecord = 0x10000000;
    private const uint EventControlCodeDisableProvider = 0;
    private const uint EventControlCodeEnableProvider = 1;
    private const uint EventTraceControlStop = 1;
    private const byte TraceLevelVerbose = 5;
    private const ulong InvalidTraceHandle = unchecked((ulong)-1);

    private static readonly HashSet<string> NonGameShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Win11Cleaner", "explorer", "dwm", "SearchHost",
        "StartMenuExperienceHost", "ShellExperienceHost", "ApplicationFrameHost",
        "TextInputHost", "LockApp", "Widgets", "WidgetService", "Taskmgr",
        "csrss", "winlogon", "sihost", "RuntimeBroker", "SystemSettings",
        "ScreenClippingHost", "SnippingTool", "GameBar", "GameBarFTServer"
    };

    private sealed class ProcessFrameBuffer
    {
        public readonly object Gate = new();
        public readonly long[] Ring = new long[512];
        public int WriteIndex;
        public int Count;
        public long LastDxgiOrD3d9SwTick;
        public long LastAnyPresentSwTick;

        public void PushFrame(long swTick, bool isExplicitDxRuntime)
        {
            lock (Gate)
            {
                if (isExplicitDxRuntime)
                    LastDxgiOrD3d9SwTick = swTick;
                LastAnyPresentSwTick = swTick;
                Ring[WriteIndex] = swTick;
                WriteIndex = (WriteIndex + 1) & 511;
                if (Count < 512) Count++;
            }
        }

        public (int Fps, double AvgMs, int OnePctLow) ComputeMetrics(long nowTick, long freq)
        {
            long window1s = freq;          // 1.0s rolling window
            long staleCutoff = freq * 2;   // 2.0s max inactivity

            Span<long> recent = stackalloc long[512];
            int recentCount = 0;

            lock (Gate)
            {
                if (Count == 0 || (nowTick - LastAnyPresentSwTick) > staleCutoff)
                    return (0, 0, 0);

                int start = (WriteIndex - Count + 512) & 511;
                for (int i = 0; i < Count; i++)
                {
                    long t = Ring[(start + i) & 511];
                    if (nowTick - t <= window1s)
                        recent[recentCount++] = t;
                }
            }

            if (recentCount < 2)
                return (recentCount, 0, 0);

            long spanTicks = recent[recentCount - 1] - recent[0];
            if (spanTicks <= 0)
                return (recentCount, 0, 0);

            double spanSec = (double)spanTicks / freq;
            // Extrapolate smoothly when window has >= 0.25s of samples
            double rawFps = spanSec >= 0.15
                ? (recentCount - 1) / spanSec
                : recentCount;

            int fps = (int)Math.Clamp(Math.Round(rawFps), 1, 2000);
            double avgMs = Math.Round(1000.0 / Math.Max(1.0, rawFps), 1);

            // Compute 1% Low FPS (99th percentile slowest frame interval in the 1s window)
            int intervalsCount = recentCount - 1;
            Span<double> intervalsMs = stackalloc double[512];
            for (int i = 0; i < intervalsCount; i++)
                intervalsMs[i] = ((recent[i + 1] - recent[i]) * 1000.0) / freq;

            var slice = intervalsMs[..intervalsCount];
            slice.Sort();
            int p99Idx = Math.Clamp((int)Math.Floor(intervalsCount * 0.98), 0, intervalsCount - 1);
            double worstMs = slice[p99Idx];
            int onePctLow = worstMs > 0.05 ? (int)Math.Clamp(Math.Round(1000.0 / worstMs), 1, fps) : fps;

            return (fps, avgMs, onePctLow);
        }
    }

    private static readonly object LifecycleLock = new();
    private static readonly ConcurrentDictionary<int, ProcessFrameBuffer> Buffers = new();
    private static readonly ConcurrentDictionary<int, (string Name, bool IsShell, long CheckedAtTick)> PidNameCache = new();

    private static ulong _sessionHandle;
    private static ulong _consumerHandle = InvalidTraceHandle;
    private static Thread? _consumerThread;
    private static EventTraceEventCallback? _pinnedCallback;
    private static volatile bool _running;
    private static int _lastTrackedGamePid;
    private static string _lastTrackedGameName = "";

    // ==================== WIN64 ETW P/INVOKE DEFINITIONS ====================

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint EventTraceBufferCallback(IntPtr logfile);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventTraceEventCallback(ref EVENT_RECORD rawData);

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_HEADER
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort EventProperty;
        public int ThreadId;
        public int ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
        public uint KernelTime;
        public uint UserTime;
        public Guid ActivityId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ETW_BUFFER_CONTEXT
    {
        public byte ProcessorNumber;
        public byte Alignment;
        public ushort LoggerId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_RECORD
    {
        public EVENT_HEADER EventHeader;
        public ETW_BUFFER_CONTEXT BufferContext;
        public ushort ExtendedDataCount;
        public ushort UserDataLength;
        public IntPtr ExtendedData;
        public IntPtr UserData;
        public IntPtr UserContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE_HEADER
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public byte Type;
        public byte Level;
        public ushort Version;
        public int ThreadId;
        public int ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public uint KernelTime;
        public uint UserTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EVENT_TRACE
    {
        public EVENT_TRACE_HEADER Header;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public IntPtr MofData;
        public int MofLength;
        public ETW_BUFFER_CONTEXT BufferContext;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TIME_ZONE_INFORMATION
    {
        public int Bias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string StandardName;
        [MarshalAs(UnmanagedType.ByValArray, ArraySubType = UnmanagedType.U2, SizeConst = 8)]
        public ushort[] StandardDate;
        public int StandardBias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DaylightName;
        [MarshalAs(UnmanagedType.ByValArray, ArraySubType = UnmanagedType.U2, SizeConst = 8)]
        public ushort[] DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public uint StartBuffers;
        public uint PointerSize;
        public uint EventsLost;
        public uint CpuSpeedInMHz;
        public IntPtr LoggerName;
        public IntPtr LogFileName;
        public TIME_ZONE_INFORMATION TimeZone;
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EVENT_TRACE_LOGFILEW
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? LogFileName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint LogFileMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public EventTraceBufferCallback? BufferCallback;
        public int BufferSize;
        public int Filled;
        public int EventsLost;
        public EventTraceEventCallback? EventCallback;
        public int IsKernelTrace;
        public IntPtr Context;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")]
    private static extern uint StartTraceW(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")]
    private static extern uint ControlTraceW(ulong sessionHandle, string? sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll", EntryPoint = "EnableTraceEx2")]
    private static extern uint EnableTraceEx2(
        ulong traceHandle,
        ref Guid providerId,
        uint controlCode,
        byte level,
        ulong matchAnyKeyword,
        ulong matchAllKeyword,
        uint timeout,
        IntPtr enableParameters);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenTraceW", SetLastError = true)]
    private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);

    [DllImport("advapi32.dll", EntryPoint = "ProcessTrace")]
    private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll", EntryPoint = "CloseTrace")]
    private static extern uint CloseTrace(ulong traceHandle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    // ==================== SESSION LIFECYCLE ====================

    public static bool IsRunning => _running;

    public static bool Start()
    {
        if (!Environment.Is64BitProcess) return false;

        lock (LifecycleLock)
        {
            if (_running) return true;

            Buffers.Clear();
            PidNameCache.Clear();
            _lastTrackedGamePid = 0;
            _lastTrackedGameName = "";

            // Clean up any stale session left over from an abrupt exit
            StopExistingNamedSessionSafe();

            IntPtr propsPtr = AllocateTracePropertiesBuffer();
            try
            {
                uint status = StartTraceW(out _sessionHandle, SessionName, propsPtr);
                if (status != 0)
                {
                    _sessionHandle = 0;
                    return false;
                }

                Guid dxgi = DxgiProviderGuid;
                Guid d3d9 = D3D9ProviderGuid;
                Guid dxgk = DxgKrnlProviderGuid;

                // MatchAnyKeyword = 0x2 (Events) for DXGI & D3D9; 0x1 (Base) for DxgKrnl
                _ = EnableTraceEx2(_sessionHandle, ref dxgi, EventControlCodeEnableProvider, TraceLevelVerbose, 0x2UL, 0, 0, IntPtr.Zero);
                _ = EnableTraceEx2(_sessionHandle, ref d3d9, EventControlCodeEnableProvider, TraceLevelVerbose, 0x2UL, 0, 0, IntPtr.Zero);
                _ = EnableTraceEx2(_sessionHandle, ref dxgk, EventControlCodeEnableProvider, TraceLevelVerbose, 0x1UL, 0, 0, IntPtr.Zero);

                _pinnedCallback = OnEtwEventRecord;
                var logFile = new EVENT_TRACE_LOGFILEW
                {
                    LoggerName = SessionName,
                    LogFileMode = ProcessTraceModeRealTime | ProcessTraceModeEventRecord,
                    EventCallback = _pinnedCallback
                };

                _consumerHandle = OpenTraceW(ref logFile);
                if (_consumerHandle == InvalidTraceHandle || _consumerHandle == 0)
                {
                    StopExistingNamedSessionSafe();
                    _sessionHandle = 0;
                    _consumerHandle = InvalidTraceHandle;
                    return false;
                }

                _running = true;
                ulong handleCopy = _consumerHandle;
                _consumerThread = new Thread(() =>
                {
                    try
                    {
                        ProcessTrace(new[] { handleCopy }, 1, IntPtr.Zero, IntPtr.Zero);
                    }
                    catch { }
                })
                {
                    IsBackground = true,
                    Name = "Win11Cleaner_ETW_FpsConsumer",
                    Priority = ThreadPriority.AboveNormal
                };
                _consumerThread.Start();
                return true;
            }
            catch
            {
                Stop();
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(propsPtr);
            }
        }
    }

    public static void Stop()
    {
        lock (LifecycleLock)
        {
            _running = false;

            if (_sessionHandle != 0)
            {
                try
                {
                    Guid dxgi = DxgiProviderGuid;
                    Guid d3d9 = D3D9ProviderGuid;
                    Guid dxgk = DxgKrnlProviderGuid;
                    _ = EnableTraceEx2(_sessionHandle, ref dxgi, EventControlCodeDisableProvider, 0, 0, 0, 0, IntPtr.Zero);
                    _ = EnableTraceEx2(_sessionHandle, ref d3d9, EventControlCodeDisableProvider, 0, 0, 0, 0, IntPtr.Zero);
                    _ = EnableTraceEx2(_sessionHandle, ref dxgk, EventControlCodeDisableProvider, 0, 0, 0, 0, IntPtr.Zero);
                }
                catch { }
            }

            if (_consumerHandle != InvalidTraceHandle && _consumerHandle != 0)
            {
                try { _ = CloseTrace(_consumerHandle); } catch { }
                _consumerHandle = InvalidTraceHandle;
            }

            StopExistingNamedSessionSafe();
            _sessionHandle = 0;

            try { _consumerThread?.Join(500); } catch { }
            _consumerThread = null;
            _pinnedCallback = null;
            Buffers.Clear();
        }
    }

    /// <summary>
    /// Allocates an exact 64-bit EVENT_TRACE_PROPERTIES block (120-byte struct + trailing room for SessionName/LogFileName).
    /// </summary>
    private static IntPtr AllocateTracePropertiesBuffer()
    {
        const int structSize = 120; // Exact sizeof(EVENT_TRACE_PROPERTIES) on win-x64
        const int totalSize = 512;
        IntPtr ptr = Marshal.AllocHGlobal(totalSize);
        for (int i = 0; i < totalSize; i++)
            Marshal.WriteByte(ptr, i, 0);

        Marshal.WriteInt32(ptr, 0, totalSize);                     // Wnode.BufferSize
        byte[] guidBytes = Guid.NewGuid().ToByteArray();
        Marshal.Copy(guidBytes, 0, IntPtr.Add(ptr, 24), 16);       // Wnode.Guid
        Marshal.WriteInt32(ptr, 40, 1);                            // Wnode.ClientContext = 1 (QPC)
        Marshal.WriteInt32(ptr, 44, unchecked((int)WnodeFlagTracedGuid));
        Marshal.WriteInt32(ptr, 48, 64);                           // BufferSize (KB)
        Marshal.WriteInt32(ptr, 52, 4);                            // MinimumBuffers
        Marshal.WriteInt32(ptr, 56, 16);                           // MaximumBuffers
        Marshal.WriteInt32(ptr, 64, unchecked((int)EventTraceRealTimeMode));
        Marshal.WriteInt32(ptr, 68, 1);                            // FlushTimer = 1s
        Marshal.WriteInt32(ptr, 112, 0);                           // LogFileNameOffset = 0
        Marshal.WriteInt32(ptr, 116, structSize);                  // LoggerNameOffset = 120
        return ptr;
    }

    private static void StopExistingNamedSessionSafe()
    {
        IntPtr propsPtr = AllocateTracePropertiesBuffer();
        try
        {
            _ = ControlTraceW(0, SessionName, propsPtr, EventTraceControlStop);
        }
        catch { }
        finally
        {
            Marshal.FreeHGlobal(propsPtr);
        }
    }

    // ==================== HIGH-SPEED REAL-TIME ETW CALLBACK ====================

    private static void OnEtwEventRecord(ref EVENT_RECORD rec)
    {
        if (!_running) return;

        int pid = rec.EventHeader.ProcessId;
        if (pid <= 4 || pid == Environment.ProcessId) return;

        ushort id = rec.EventHeader.Id;
        Guid prov = rec.EventHeader.ProviderId;

        bool isDxExplicit = false;
        if (prov == DxgiProviderGuid)
        {
            if (id != DxgiPresentStartId && id != DxgiPresentMpoStartId)
                return;

            // Skip DXGI_PRESENT_TEST (1) calls so capability probes don't inflate FPS!
            // On x64: offset 0..7 = pIDXGISwapChain (8 bytes), offset 8..11 = Flags (uint32)
            if (id == DxgiPresentStartId && rec.UserData != IntPtr.Zero && rec.UserDataLength >= 12)
            {
                uint flags = unchecked((uint)Marshal.ReadInt32(rec.UserData, 8));
                if ((flags & DxgiPresentTestFlag) != 0)
                    return;
            }
            isDxExplicit = true;
        }
        else if (prov == D3D9ProviderGuid)
        {
            if (id != D3D9PresentStartId) return;
            isDxExplicit = true;
        }
        else if (prov == DxgKrnlProviderGuid)
        {
            if (id != DxgKrnlPresentInfoId) return;
            isDxExplicit = false;
        }
        else
        {
            return;
        }

        long nowSw = Stopwatch.GetTimestamp();
        var buf = Buffers.GetOrAdd(pid, _ => new ProcessFrameBuffer());

        // If this process is already emitting explicit DXGI/D3D9 Presents, skip DxgKrnl so frames are never double-counted;
        // Vulkan & OpenGL apps don't emit DXGI/D3D9 Presents, so DxgKrnl::Present_Info captures their exact frames!
        if (!isDxExplicit && (nowSw - buf.LastDxgiOrD3d9SwTick) < Stopwatch.Frequency * 2)
            return;

        buf.PushFrame(nowSw, isDxExplicit);
    }

    // ==================== SNAPSHOT QUERY FOR HUD ====================

    public static GameFpsSnapshot GetCurrentSnapshot()
    {
        if (!_running)
            return new GameFpsSnapshot(false, 0, "", 0, 0, 0);

        long now = Stopwatch.GetTimestamp();
        long freq = Stopwatch.Frequency;
        int myPid = Environment.ProcessId;

        // 1. Check currently focused window first
        int fgPid = 0;
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(hwnd, out uint rawPid);
                fgPid = (int)rawPid;
            }
        }
        catch { }

        // If user is currently interacting with our own app/overlay, keep displaying the active game behind it!
        if (fgPid > 4 && fgPid != myPid)
        {
            var (fgName, isShell) = ResolveProcessInfo(fgPid, now, freq);
            if (!isShell && Buffers.TryGetValue(fgPid, out var fgBuf))
            {
                var m = fgBuf.ComputeMetrics(now, freq);
                if (m.Fps >= 2)
                {
                    _lastTrackedGamePid = fgPid;
                    _lastTrackedGameName = fgName;
                    return new GameFpsSnapshot(true, fgPid, fgName, m.Fps, m.AvgMs, m.OnePctLow);
                }
            }
        }

        // 2. If user clicked the HUD overlay (fgPid == myPid) or alt-tabbed briefly, keep showing the active running game
        if (_lastTrackedGamePid > 4 && Buffers.TryGetValue(_lastTrackedGamePid, out var prevBuf))
        {
            var pm = prevBuf.ComputeMetrics(now, freq);
            if (pm.Fps >= 3)
                return new GameFpsSnapshot(true, _lastTrackedGamePid, _lastTrackedGameName, pm.Fps, pm.AvgMs, pm.OnePctLow);
        }

        // 3. Fallback: pick highest-FPS non-shell 3D process actively presenting frames (e.g. borderless game on 2nd monitor)
        int bestPid = 0;
        string bestName = "";
        (int Fps, double AvgMs, int OnePctLow) bestMetrics = (0, 0, 0);

        foreach (var kv in Buffers)
        {
            if (kv.Key <= 4 || kv.Key == myPid) continue;
            var m = kv.Value.ComputeMetrics(now, freq);
            if (m.Fps < 10) continue; // Ignore background idle browser cursor blinks (<10 FPS)

            var (pName, isShell) = ResolveProcessInfo(kv.Key, now, freq);
            if (isShell || string.IsNullOrEmpty(pName)) continue;

            if (m.Fps > bestMetrics.Fps)
            {
                bestPid = kv.Key;
                bestName = pName;
                bestMetrics = m;
            }
        }

        if (bestPid > 0)
        {
            _lastTrackedGamePid = bestPid;
            _lastTrackedGameName = bestName;
            return new GameFpsSnapshot(true, bestPid, bestName, bestMetrics.Fps, bestMetrics.AvgMs, bestMetrics.OnePctLow);
        }

        return new GameFpsSnapshot(true, 0, "", 0, 0, 0);
    }

    private static (string Name, bool IsShell) ResolveProcessInfo(int pid, long nowTick, long freq)
    {
        if (PidNameCache.TryGetValue(pid, out var cached) && (nowTick - cached.CheckedAtTick) < freq * 15)
            return (cached.Name, cached.IsShell);

        try
        {
            using var p = Process.GetProcessById(pid);
            string name = p.ProcessName ?? "";
            bool shell = string.IsNullOrWhiteSpace(name) || NonGameShellProcesses.Contains(name);
            PidNameCache[pid] = (name, shell, nowTick);
            return (name, shell);
        }
        catch
        {
            PidNameCache[pid] = ("", true, nowTick);
            return ("", true);
        }
    }
}
