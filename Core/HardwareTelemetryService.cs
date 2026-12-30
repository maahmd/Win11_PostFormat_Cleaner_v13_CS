using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// Defender-safe Windows 11 hardware telemetry engine (WinRing0-free).
/// Combines LibreHardwareMonitorLib 0.9.6 (PawnIO-native) for GPUs, NVMe/SSD temps,
/// Battery health, CPU & Fans with native Win32/WMI fallbacks and per-drive storage
/// before/after baseline tracking.
/// </summary>
public static class HardwareTelemetryService
{
    private static readonly object Sync = new();
    private static Computer? _computer;
    private static bool _initialized;

    // Native Win32 GetSystemTimes state for reliable CPU load % even without PawnIO
    private static ulong _prevIdle;
    private static ulong _prevKernel;
    private static ulong _prevUser;
    private static bool _hasPrevCpuTimes;

    // Cached static identity & drive-letter -> physical disk index map (avoid repeated WMI overhead)
    private static string? _cachedCpuName;
    private static string? _cachedOsVersion;
    private static Dictionary<string, int>? _driveToDiskIndex;
    private static List<string>? _cachedWmiGpuNames;
    private static bool _batteryStaticChecked;
    private static double? _cachedBatteryDesignedMWh;
    private static double? _cachedBatteryFullMWh;
    private static bool _batteryCycleQueried;
    private static int? _cachedBatteryCycles;

    // Cached OEM laptop WMI fan reader availability (Lenovo Legion V3/V2/GameZone & ASUS ATK)
    private static bool _oemFanProbeDone;
    private static bool _lenovoOtherFansAvailable;
    private static bool _lenovoFanMethodAvailable;
    private static bool _lenovoGameZoneAvailable;
    private static bool _asusAtkFansAvailable;
    private static int _lenovoCpuMaxRpm;
    private static int _lenovoGpuMaxRpm;

    // Per-drive Before/After baseline storage snapshot (DriveLetter -> FreeGB)
    private static readonly Dictionary<string, double> DriveBaselines = new(StringComparer.OrdinalIgnoreCase);
    public static DateTime? BaselineCapturedAt { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    private sealed class SensorUpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            try
            {
                hardware.Update();
                foreach (var sub in hardware.SubHardware)
                    sub.Accept(this);
            }
            catch { }
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }

    private static readonly SensorUpdateVisitor Updater = new();

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            var c = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsStorageEnabled = true,
                IsBatteryEnabled = true,
                IsNetworkEnabled = false,
                IsPsuEnabled = false
            };
            c.Open();
            _computer = c;
        }
        catch
        {
            _computer = null;
        }
    }

    public static void Reinitialize()
    {
        lock (Sync)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
            _initialized = false;
            EnsureInitialized();
        }
    }

    public static void Shutdown()
    {
        lock (Sync)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
            _initialized = false;
        }
    }

    public static bool IsPawnIoInstalled()
    {
        try
        {
            if (File.Exists(@"C:\Program Files\PawnIO\PawnIO.sys") ||
                File.Exists(@"C:\Program Files\PawnIO\PawnIOLib.dll"))
                return true;

            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (k != null) return true;

            using var sc = new ServiceController("PawnIO");
            _ = sc.Status;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> InstallSignedPawnIoAsync(Action<string>? log)
    {
        log?.Invoke(L.T(
            "جارٍ تثبيت تعريف PawnIO الموقّع رسمياً عبر WinGet (آمن 100% وخالٍ من WinRing0)...",
            "Installing officially signed PawnIO driver via WinGet (100% WinRing0-free)..."));

        var r = await ProcessHelper.RunAsync(
            "winget.exe",
            "install --id namazso.PawnIO -e --accept-package-agreements --accept-source-agreements --silent",
            180_000);

        if (r.ExitCode == 0 || IsPawnIoInstalled())
        {
            log?.Invoke(L.T(
                "[تم] تم تثبيت PawnIO الموقّع بنجاح! جارٍ إعادة تهيئة حساسات المعالج والمراوح...",
                "[OK] Signed PawnIO installed! Reinitializing CPU & fan sensors..."));
            Reinitialize();
            return true;
        }

        log?.Invoke(L.T(
            "[تنبيه] لم يكتمل التثبيت عبر WinGet — سيتم فتح صفحة PawnIO الرسمية (https://pawnio.eu/) للتنزيل اليدوي السريع.",
            "[Notice] WinGet install did not complete — opening official PawnIO site (https://pawnio.eu/) for quick install."));
        ProcessHelper.LaunchDetached("https://pawnio.eu/");
        return false;
    }

    public static void CaptureDriveBaseline(IEnumerable<DriveStorageItem>? drives = null)
    {
        var list = drives?.ToList() ?? GetLogicalDrivesSnapshot(null);
        lock (Sync)
        {
            DriveBaselines.Clear();
            foreach (var d in list)
                DriveBaselines[d.DriveLetter] = d.FreeGB;
            BaselineCapturedAt = DateTime.Now;
        }
    }

    public static void ClearDriveBaseline()
    {
        lock (Sync)
        {
            DriveBaselines.Clear();
            BaselineCapturedAt = null;
        }
    }

    public static List<DriveStorageItem> GetLogicalDrivesSnapshot(List<PhysicalDiskThermalItem>? physicalDisks)
    {
        Dictionary<string, double> baselineCopy;
        lock (Sync)
            baselineCopy = new Dictionary<string, double>(DriveBaselines, StringComparer.OrdinalIgnoreCase);

        var map = GetDriveToDiskIndexMap();
        var list = new List<DriveStorageItem>();

        foreach (var di in DriveInfo.GetDrives())
        {
            try
            {
                if (!di.IsReady) continue;
                if (di.DriveType != DriveType.Fixed && di.DriveType != DriveType.Removable) continue;
                if (di.TotalSize <= 0) continue;

                string letter = di.Name.TrimEnd('\\');
                double totalGb = Math.Round(di.TotalSize / (1024.0 * 1024.0 * 1024.0), 2);
                double freeGb = Math.Round(di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 2);
                double usedGb = Math.Round(Math.Max(0, totalGb - freeGb), 2);
                double usedPct = totalGb > 0 ? Math.Round((usedGb / totalGb) * 100.0, 1) : 0;

                double? baselineFree = null;
                if (baselineCopy.TryGetValue(letter, out double b))
                    baselineFree = b;

                double? tempC = null;
                double? lifePct = null;
                if (physicalDisks is { Count: > 0 })
                {
                    PhysicalDiskThermalItem? matched = null;
                    if (map.TryGetValue(letter, out int diskIdx))
                        matched = physicalDisks.FirstOrDefault(p => p.DiskIndex == diskIdx);
                    matched ??= (physicalDisks.Count == 1 && di.DriveType == DriveType.Fixed)
                        ? physicalDisks[0]
                        : null;

                    if (matched != null)
                    {
                        tempC = matched.TemperatureC;
                        lifePct = matched.RemainingLifePercent;
                    }
                }

                list.Add(new DriveStorageItem
                {
                    DriveLetter = letter,
                    VolumeLabel = di.VolumeLabel ?? "",
                    FileSystem = di.DriveFormat ?? "",
                    DriveTypeName = di.DriveType == DriveType.Removable ? L.T("قابل للإزالة", "Removable") : L.T("داخلي", "Local Disk"),
                    TotalGB = totalGb,
                    FreeGB = freeGb,
                    UsedGB = usedGb,
                    UsedPercent = usedPct,
                    BaselineFreeGB = baselineFree,
                    TemperatureC = tempC,
                    RemainingLifePercent = lifePct
                });
            }
            catch { }
        }

        return list.OrderBy(d => d.DriveLetter, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static HardwareTelemetrySnapshot CaptureSnapshot()
    {
        lock (Sync)
        {
            EnsureInitialized();

            var snap = new HardwareTelemetrySnapshot
            {
                CapturedAt = DateTime.Now,
                LogicalCores = Environment.ProcessorCount,
                IsPawnIoInstalled = IsPawnIoInstalled(),
                OsVersionText = GetOsVersionCached(),
                UptimeText = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64))
            };

            // Base Win32 memory, processes & WSAIFabricSvc
            var basic = SystemTweaksService.GetSystemHealthSnapshot(includeDrives: false);
            snap.UsedRamGB = basic.UsedRamGB;
            snap.TotalRamGB = basic.TotalRamGB;
            snap.RamPercent = basic.RamPercent;
            snap.Processes = basic.Processes;
            snap.WSAIFabric = basic.WSAIFabric;

            double win32CpuLoad = ReadWin32CpuLoadPercent();
            snap.CpuLoadPercent = win32CpuLoad;
            snap.CpuName = GetRegistryCpuNameCached();

            if (_computer != null)
            {
                try
                {
                    _computer.Accept(Updater);
                    ExtractLibreHardwareSensors(_computer, snap);
                }
                catch { }
            }

            // Fallback CPU load if LHM returned 0 or failed
            if (snap.CpuLoadPercent <= 0.01 && win32CpuLoad > 0)
                snap.CpuLoadPercent = win32CpuLoad;

            // Fallback CPU temperature via native Windows ACPI Thermal Zones when PawnIO isn't installed
            if (!snap.CpuTempC.HasValue)
            {
                double? acpiTemp = TryReadAcpiThermalZoneTempC();
                if (acpiTemp.HasValue)
                {
                    snap.CpuTempC = acpiTemp;
                    snap.CpuTempSource = "ACPI";
                }
            }

            // Fallback GPU names via WMI if no GPU was exposed (e.g. basic display driver / VM)
            if (snap.Gpus.Count == 0)
            {
                foreach (var gName in GetWmiGpuNamesCached())
                    snap.Gpus.Add(new GpuTelemetryItem { Name = gName, Vendor = DetectVendor(gName) });
            }

            // OEM laptop WMI EC fan readers (Lenovo Legion Gen 9/10/8/7 & ASUS ATK) when SuperIO didn't report System fans
            if (!snap.Fans.Any(f => f.Source is "System" or "OEM"))
                TryAppendOemLaptopFans(snap.Fans);

            // Fallback WMI fan check if zero fans detected
            if (snap.Fans.Count == 0)
                TryAppendWmiFans(snap.Fans);

            // Fallback WMI laptop battery health / wear level if LHM didn't populate full battery metrics
            EnrichBatteryViaWmi(snap.Battery);

            // Per-drive storage snapshot (with matched NVMe/SSD temps & Before/After deltas)
            snap.Drives = GetLogicalDrivesSnapshot(snap.PhysicalDisks);

            return snap;
        }
    }

    private static void ExtractLibreHardwareSensors(Computer computer, HardwareTelemetrySnapshot snap)
    {
        var seenFans = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int storageOrder = 0;
        double? cpuIntegratedGpuPowerWatts = null;

        foreach (var hw in computer.Hardware)
        {
            var allSensors = CollectAllSensors(hw);

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                {
                    if (!string.IsNullOrWhiteSpace(hw.Name))
                        snap.CpuName = hw.Name.Trim();

                    var totalLoad = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Load &&
                        s.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase) &&
                        s.Value.HasValue);
                    if (totalLoad?.Value is float lv && lv >= 0 && lv <= 100)
                        snap.CpuLoadPercent = Math.Round(lv, 1);

                    // Priority order for accurate CPU temperature
                    string[] preferredTempNames =
                    {
                        "Core (Tctl/Tdie)", "CPU Package", "Package", "Core Average", "Core Max", "Tdie", "Tctl", "CCD1 (Tdie)"
                    };
                    ISensor? cpuTemp = null;
                    foreach (string pref in preferredTempNames)
                    {
                        cpuTemp = allSensors.FirstOrDefault(s =>
                            s.SensorType == SensorType.Temperature &&
                            s.Value is > 10f and < 125f &&
                            s.Name.Contains(pref, StringComparison.OrdinalIgnoreCase));
                        if (cpuTemp != null) break;
                    }
                    cpuTemp ??= allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Temperature && s.Value is > 10f and < 125f);

                    if (cpuTemp?.Value is float tv)
                    {
                        snap.CpuTempC = Math.Round(tv, 1);
                        snap.CpuTempSource = "Package";
                    }

                    var cpuPowerSensors = allSensors
                        .Where(s => s.SensorType == SensorType.Power && s.Value is > 0f and < 500f)
                        .ToList();
                    var pkgPower =
                        cpuPowerSensors.FirstOrDefault(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                        ?? cpuPowerSensors.FirstOrDefault(s => s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
                                                               s.Name.Contains("Processor", StringComparison.OrdinalIgnoreCase))
                        ?? cpuPowerSensors.FirstOrDefault(s => s.Name.Contains("Core (SMU)", StringComparison.OrdinalIgnoreCase) ||
                                                               s.Name.Contains("Cores", StringComparison.OrdinalIgnoreCase))
                        ?? cpuPowerSensors.FirstOrDefault();
                    if (pkgPower?.Value is float pw)
                        snap.CpuPowerWatts = Math.Round(pw, 1);

                    var igpuPwr = cpuPowerSensors.FirstOrDefault(s =>
                        s.Value is > 0f and < 200f &&
                        !s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) &&
                        (s.Name.Contains("Graphics", StringComparison.OrdinalIgnoreCase) ||
                         s.Name.Contains("iGPU", StringComparison.OrdinalIgnoreCase) ||
                         s.Name.Contains("GT", StringComparison.OrdinalIgnoreCase)));
                    if (igpuPwr?.Value is float ipw)
                        cpuIntegratedGpuPowerWatts = Math.Round(ipw, 1);

                    var clocks = allSensors
                        .Where(s => s.SensorType == SensorType.Clock &&
                                    s.Value is > 200f and < 10000f &&
                                    !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                        .Select(s => (double)s.Value!.Value)
                        .ToList();
                    if (clocks.Count > 0)
                        snap.CpuClockMHz = Math.Round(clocks.Max(), 0);
                    break;
                }

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                {
                    var gpu = new GpuTelemetryItem
                    {
                        Name = hw.Name?.Trim() ?? "GPU",
                        Vendor = hw.HardwareType switch
                        {
                            HardwareType.GpuNvidia => "NVIDIA",
                            HardwareType.GpuAmd => "AMD",
                            _ => "Intel"
                        }
                    };

                    var tempCore = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Temperature && s.Value is > 5f and < 125f &&
                        s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        ?? allSensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 5f and < 125f);
                    if (tempCore?.Value is float gt) gpu.TemperatureC = Math.Round(gt, 1);

                    var tempHot = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Temperature && s.Value is > 5f and < 130f &&
                        s.Name.Contains("Hot", StringComparison.OrdinalIgnoreCase));
                    if (tempHot?.Value is float gh) gpu.HotspotC = Math.Round(gh, 1);

                    var loadCore = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Load && s.Value.HasValue &&
                        (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                         s.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)))
                        ?? allSensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Value.HasValue);
                    if (loadCore?.Value is float gl) gpu.LoadPercent = Math.Round(Math.Clamp(gl, 0, 100), 1);

                    var fanRpm = allSensors.FirstOrDefault(s => s.SensorType == SensorType.Fan && s.Value is >= 0f);
                    if (fanRpm?.Value is float fr) gpu.FanRpm = Math.Round(fr, 0);

                    var fanCtrl = allSensors.FirstOrDefault(s => s.SensorType == SensorType.Control && s.Value is >= 0f and <= 100f);
                    if (fanCtrl?.Value is float fc) gpu.FanPercent = Math.Round(fc, 0);

                    var vramUsed = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.SmallData && s.Value is >= 0f &&
                        s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase));
                    var vramTotal = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.SmallData && s.Value is > 0f &&
                        s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase));
                    if (vramUsed?.Value is float vu) gpu.VramUsedMB = Math.Round(vu, 0);
                    if (vramTotal?.Value is float vt) gpu.VramTotalMB = Math.Round(vt, 0);

                    var gpuPowerSensors = allSensors
                        .Where(s => s.SensorType == SensorType.Power && s.Value is > 0f and < 1000f)
                        .ToList();
                    var pwr =
                        gpuPowerSensors.FirstOrDefault(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                                            s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                                                            s.Name.Contains("Board", StringComparison.OrdinalIgnoreCase) ||
                                                            s.Name.Contains("PPT", StringComparison.OrdinalIgnoreCase))
                        ?? gpuPowerSensors.FirstOrDefault(s => s.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
                                                               s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        ?? gpuPowerSensors.FirstOrDefault();
                    if (pwr?.Value is float gp) gpu.PowerWatts = Math.Round(gp, 1);

                    var clk = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Clock && s.Value is > 50f and < 5000f &&
                        s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase));
                    if (clk?.Value is float gclk) gpu.CoreClockMHz = Math.Round(gclk, 0);

                    snap.Gpus.Add(gpu);

                    // Add GPU fans to unified cooling strip
                    var gpuFans = allSensors.Where(s => s.SensorType == SensorType.Fan && s.Value is >= 0f and < 20000f).ToList();
                    var gpuCtrls = allSensors.Where(s => s.SensorType == SensorType.Control && s.Value is >= 0f and <= 100f).ToList();
                    if (gpuFans.Count > 0)
                    {
                        for (int i = 0; i < gpuFans.Count; i++)
                        {
                            string key = $"GPU:{hw.Name}:{gpuFans[i].Name}";
                            if (seenFans.Add(key))
                            {
                                snap.Fans.Add(new FanTelemetryItem
                                {
                                    Name = $"{gpu.Vendor} {gpuFans[i].Name}",
                                    Source = "GPU",
                                    Rpm = Math.Round(gpuFans[i].Value!.Value, 0),
                                    Percent = i < gpuCtrls.Count ? Math.Round(gpuCtrls[i].Value!.Value, 0) : null
                                });
                            }
                        }
                    }
                    else if (gpuCtrls.Count > 0 && gpuCtrls[0].Value is > 0f)
                    {
                        string key = $"GPUCTRL:{hw.Name}:{gpuCtrls[0].Name}";
                        if (seenFans.Add(key))
                        {
                            snap.Fans.Add(new FanTelemetryItem
                            {
                                Name = $"{gpu.Vendor} {gpuCtrls[0].Name}",
                                Source = "GPU",
                                Percent = Math.Round(gpuCtrls[0].Value!.Value, 0)
                            });
                        }
                    }
                    break;
                }

                case HardwareType.Motherboard:
                case HardwareType.SuperIO:
                case HardwareType.EmbeddedController:
                case HardwareType.Cooler:
                {
                    var fans = allSensors.Where(s => s.SensorType == SensorType.Fan && s.Value is >= 0f and < 20000f).ToList();
                    var ctrls = allSensors.Where(s => s.SensorType == SensorType.Control && s.Value is >= 0f and <= 100f).ToList();
                    for (int i = 0; i < fans.Count; i++)
                    {
                        string key = $"MB:{fans[i].Identifier}";
                        if (!seenFans.Add(key)) continue;
                        var matchCtrl = ctrls.FirstOrDefault(c => c.Index == fans[i].Index);
                        snap.Fans.Add(new FanTelemetryItem
                        {
                            Name = fans[i].Name,
                            Source = "System",
                            Rpm = Math.Round(fans[i].Value!.Value, 0),
                            Percent = matchCtrl?.Value != null ? Math.Round(matchCtrl.Value.Value, 0) : null
                        });
                    }
                    break;
                }

                case HardwareType.Storage:
                {
                    var temp = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Temperature && s.Value is > 5f and < 110f);
                    var life = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Level && s.Value is >= 0f and <= 100f &&
                        (s.Name.Contains("Remaining Life", StringComparison.OrdinalIgnoreCase) ||
                         s.Name.Contains("Life", StringComparison.OrdinalIgnoreCase)));

                    int? diskIdx = TryExtractDiskIndex(hw.Identifier?.ToString());
                    if (!diskIdx.HasValue) diskIdx = storageOrder;
                    storageOrder++;

                    snap.PhysicalDisks.Add(new PhysicalDiskThermalItem
                    {
                        DiskIndex = diskIdx,
                        Name = hw.Name?.Trim() ?? $"Disk {diskIdx}",
                        TemperatureC = temp?.Value != null ? Math.Round(temp.Value.Value, 0) : null,
                        RemainingLifePercent = life?.Value != null ? Math.Round(life.Value.Value, 0) : null
                    });
                    break;
                }

                case HardwareType.Battery:
                {
                    snap.Battery.IsPresent = true;
                    var chg = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Level && s.Name.Contains("Charge Level", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue);
                    if (chg?.Value is float cl) snap.Battery.ChargePercent = (int)Math.Round(Math.Clamp(cl, 0, 100));

                    var degr = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Level && s.Name.Contains("Degradation", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue);
                    if (degr?.Value is float dl && dl >= 0 && dl <= 100)
                    {
                        snap.Battery.WearPercent = Math.Round(dl, 1);
                        snap.Battery.HealthPercent = Math.Round(100.0 - dl, 1);
                    }

                    var designed = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Energy && s.Name.Contains("Designed", StringComparison.OrdinalIgnoreCase) && s.Value is > 0f);
                    var full = allSensors.FirstOrDefault(s =>
                        s.SensorType == SensorType.Energy && s.Name.Contains("Fully-Charged", StringComparison.OrdinalIgnoreCase) && s.Value is > 0f);
                    if (designed?.Value is float dVal && full?.Value is float fVal)
                    {
                        snap.Battery.DesignedMWh = Math.Round(dVal, 0);
                        snap.Battery.FullChargedMWh = Math.Round(fVal, 0);
                        if (!snap.Battery.HealthPercent.HasValue)
                        {
                            double hp = Math.Clamp((fVal / dVal) * 100.0, 0, 100);
                            snap.Battery.HealthPercent = Math.Round(hp, 1);
                            snap.Battery.WearPercent = Math.Round(100.0 - hp, 1);
                        }
                    }

                    var chgRate = allSensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Charge Rate", StringComparison.OrdinalIgnoreCase) && s.Value is > 0.1f);
                    var disRate = allSensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Discharge Rate", StringComparison.OrdinalIgnoreCase) && s.Value is > 0.1f);
                    if (chgRate?.Value is float cr)
                    {
                        snap.Battery.IsCharging = true;
                        snap.Battery.IsPluggedIn = true;
                        snap.Battery.PowerRateWatts = Math.Round(cr, 1);
                    }
                    else if (disRate?.Value is float dr)
                    {
                        snap.Battery.IsCharging = false;
                        snap.Battery.PowerRateWatts = Math.Round(dr, 1);
                    }
                    break;
                }
            }
        }

        if (cpuIntegratedGpuPowerWatts.HasValue)
        {
            foreach (var g in snap.Gpus)
            {
                if (!g.PowerWatts.HasValue &&
                    g.Vendor == "Intel" &&
                    !g.Name.Contains("Arc A", StringComparison.OrdinalIgnoreCase) &&
                    !g.Name.Contains("Arc B", StringComparison.OrdinalIgnoreCase))
                {
                    g.PowerWatts = cpuIntegratedGpuPowerWatts;
                }
            }
        }

        // Order discrete GPUs (NVIDIA / discrete AMD RX / Intel Arc) before integrated GPUs
        snap.Gpus = snap.Gpus
            .OrderByDescending(g =>
                g.Vendor == "NVIDIA" ||
                (g.Vendor == "AMD" && (g.Name.Contains("RX ", StringComparison.OrdinalIgnoreCase) ||
                                       g.Name.Contains("Radeon Pro", StringComparison.OrdinalIgnoreCase) ||
                                       (g.VramTotalMB ?? 0) >= 3500)) ||
                (g.Vendor == "Intel" && g.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(g => g.TemperatureC.HasValue)
            .ThenByDescending(g => g.VramTotalMB ?? 0)
            .ToList();
    }

    private static List<ISensor> CollectAllSensors(IHardware hw)
    {
        var list = new List<ISensor>();
        void Walk(IHardware node)
        {
            list.AddRange(node.Sensors);
            foreach (var sub in node.SubHardware)
                Walk(sub);
        }
        Walk(hw);
        return list;
    }

    private static int? TryExtractDiskIndex(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        var m = Regex.Match(identifier, @"/(\d+)$");
        return m.Success && int.TryParse(m.Groups[1].Value, out int idx) ? idx : null;
    }

    private static double ReadWin32CpuLoadPercent()
    {
        try
        {
            if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
                return 0;

            ulong idle = idleFt.ToUInt64();
            ulong kernel = kernelFt.ToUInt64();
            ulong user = userFt.ToUInt64();

            if (!_hasPrevCpuTimes)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasPrevCpuTimes = true;
                return 0;
            }

            ulong idleDiff = idle >= _prevIdle ? idle - _prevIdle : 0;
            ulong kernelDiff = kernel >= _prevKernel ? kernel - _prevKernel : 0;
            ulong userDiff = user >= _prevUser ? user - _prevUser : 0;
            ulong total = kernelDiff + userDiff;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            if (total == 0) return 0;
            double busy = total >= idleDiff ? (total - idleDiff) * 100.0 / total : 0;
            return Math.Round(Math.Clamp(busy, 0, 100), 1);
        }
        catch
        {
            return 0;
        }
    }

    private static double? TryReadAcpiThermalZoneTempC()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            using var col = s.Get();
            var temps = new List<double>();
            foreach (ManagementBaseObject obj in col)
            {
                using (obj)
                {
                    if (obj["CurrentTemperature"] != null)
                    {
                        double raw = Convert.ToDouble(obj["CurrentTemperature"]);
                        double c = (raw - 2732.0) / 10.0;
                        if (c is > 15 and < 115) temps.Add(c);
                    }
                }
            }
            if (temps.Count > 0) return Math.Round(temps.Max(), 1);
        }
        catch { }

        try
        {
            using var s = new ManagementObjectSearcher(@"root\CIMV2", "SELECT HighPrecisionTemperature, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            using var col = s.Get();
            var temps = new List<double>();
            foreach (ManagementBaseObject obj in col)
            {
                using (obj)
                {
                    if (obj["HighPrecisionTemperature"] != null)
                    {
                        double raw = Convert.ToDouble(obj["HighPrecisionTemperature"]);
                        double c = (raw - 2732.0) / 10.0;
                        if (c is > 15 and < 115) { temps.Add(c); continue; }
                    }
                    if (obj["Temperature"] != null)
                    {
                        double raw = Convert.ToDouble(obj["Temperature"]);
                        double c = raw - 273.15;
                        if (c is > 15 and < 115) temps.Add(c);
                    }
                }
            }
            if (temps.Count > 0) return Math.Round(temps.Max(), 1);
        }
        catch { }

        return null;
    }

    private static void TryAppendOemLaptopFans(List<FanTelemetryItem> fans)
    {
        if (!_oemFanProbeDone)
        {
            _oemFanProbeDone = true;
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_OTHER_METHOD");
                using var col = s.Get();
                foreach (ManagementObject obj in col)
                {
                    using (obj)
                    {
                        var val = ReadLenovoOtherFeature(obj, 0x04030001u);
                        if (val.HasValue && val.Value < 15000u)
                        {
                            _lenovoOtherFansAvailable = true;
                            break;
                        }
                    }
                }
            }
            catch { }

            if (_lenovoOtherFansAvailable)
            {
                TryCacheLenovoFanTableMaxRpms();
            }
            else
            {
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_FAN_METHOD");
                    using var col = s.Get();
                    foreach (ManagementObject obj in col)
                    {
                        using (obj)
                        {
                            var val = ReadLenovoFanMethodSpeed(obj, 0);
                            if (val.HasValue && val.Value < 15000)
                            {
                                _lenovoFanMethodAvailable = true;
                                break;
                            }
                        }
                    }
                }
                catch { }
            }

            if (!_lenovoOtherFansAvailable && !_lenovoFanMethodAvailable)
            {
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
                    using var col = s.Get();
                    foreach (ManagementObject obj in col)
                    {
                        using (obj)
                        {
                            var val = InvokeSimpleUintWmi(obj, "GetFan1Speed");
                            if (val.HasValue && val.Value < 15000u)
                            {
                                _lenovoGameZoneAvailable = true;
                                break;
                            }
                        }
                    }
                }
                catch { }
            }

            if (!_lenovoOtherFansAvailable && !_lenovoFanMethodAvailable && !_lenovoGameZoneAvailable)
            {
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM AsusAtkWmi_WMNB");
                    using var col = s.Get();
                    foreach (ManagementObject obj in col)
                    {
                        using (obj)
                        {
                            var status = ReadAsusDsts(obj, 0x00110013u);
                            if (status.HasValue && (status.Value & 0x10000u) != 0)
                            {
                                _asusAtkFansAvailable = true;
                                break;
                            }
                        }
                    }
                }
                catch { }
            }
        }

        if (_lenovoOtherFansAvailable)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_OTHER_METHOD");
                using var col = s.Get();
                foreach (ManagementObject obj in col)
                {
                    using (obj)
                    {
                        var cpuRpm = ReadLenovoOtherFeature(obj, 0x04030001u);
                        if (cpuRpm is < 15000u)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة المعالج (Lenovo EC)", "CPU Fan (Lenovo EC)"),
                                Source = "OEM",
                                Rpm = cpuRpm.Value,
                                Percent = _lenovoCpuMaxRpm > 0 ? Math.Clamp(Math.Round(cpuRpm.Value * 100.0 / _lenovoCpuMaxRpm, 0), 0, 100) : null
                            });
                        }

                        var gpuRpm = ReadLenovoOtherFeature(obj, 0x04030002u);
                        if (gpuRpm is < 15000u)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة كرت الشاشة (Lenovo EC)", "GPU Fan (Lenovo EC)"),
                                Source = "OEM",
                                Rpm = gpuRpm.Value,
                                Percent = _lenovoGpuMaxRpm > 0 ? Math.Clamp(Math.Round(gpuRpm.Value * 100.0 / _lenovoGpuMaxRpm, 0), 0, 100) : null
                            });
                        }

                        var midRpm = ReadLenovoOtherFeature(obj, 0x04030003u);
                        if (midRpm is > 0u and < 15000u)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة الهيكل (Lenovo EC)", "System Fan (Lenovo EC)"),
                                Source = "OEM",
                                Rpm = midRpm.Value
                            });
                        }
                    }
                    break;
                }
            }
            catch { }
            return;
        }

        if (_lenovoFanMethodAvailable)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_FAN_METHOD");
                using var col = s.Get();
                foreach (ManagementObject obj in col)
                {
                    using (obj)
                    {
                        var cpuRpm = ReadLenovoFanMethodSpeed(obj, 0);
                        if (cpuRpm is >= 0 and < 15000)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة المعالج (Lenovo EC)", "CPU Fan (Lenovo EC)"),
                                Source = "OEM",
                                Rpm = cpuRpm.Value
                            });
                        }

                        var gpuRpm = ReadLenovoFanMethodSpeed(obj, 1);
                        if (gpuRpm is >= 0 and < 15000)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة كرت الشاشة (Lenovo EC)", "GPU Fan (Lenovo EC)"),
                                Source = "OEM",
                                Rpm = gpuRpm.Value
                            });
                        }
                    }
                    break;
                }
            }
            catch { }
            return;
        }

        if (_lenovoGameZoneAvailable)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
                using var col = s.Get();
                foreach (ManagementObject obj in col)
                {
                    using (obj)
                    {
                        var f1 = InvokeSimpleUintWmi(obj, "GetFan1Speed");
                        if (f1 is < 15000u)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة المعالج (Lenovo GZ)", "CPU Fan (Lenovo GZ)"),
                                Source = "OEM",
                                Rpm = f1.Value
                            });
                        }
                        var f2 = InvokeSimpleUintWmi(obj, "GetFan2Speed");
                        if (f2 is < 15000u)
                        {
                            fans.Add(new FanTelemetryItem
                            {
                                Name = L.T("مروحة كرت الشاشة (Lenovo GZ)", "GPU Fan (Lenovo GZ)"),
                                Source = "OEM",
                                Rpm = f2.Value
                            });
                        }
                    }
                    break;
                }
            }
            catch { }
            return;
        }

        if (_asusAtkFansAvailable)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM AsusAtkWmi_WMNB");
                using var col = s.Get();
                foreach (ManagementObject obj in col)
                {
                    using (obj)
                    {
                        (uint id, string ar, string en)[] asusFans =
                        {
                            (0x00110013u, "مروحة المعالج (ASUS ATK)", "CPU Fan (ASUS ATK)"),
                            (0x00110014u, "مروحة كرت الشاشة (ASUS ATK)", "GPU Fan (ASUS ATK)"),
                            (0x00110031u, "مروحة الوسط (ASUS ATK)", "Mid Fan (ASUS ATK)")
                        };
                        foreach (var (id, ar, en) in asusFans)
                        {
                            var status = ReadAsusDsts(obj, id);
                            if (!status.HasValue || (status.Value & 0x10000u) == 0) continue;
                            uint rpm = (status.Value & 0xFFFFu) * 100u;
                            if (rpm < 15000u)
                            {
                                fans.Add(new FanTelemetryItem
                                {
                                    Name = L.T(ar, en),
                                    Source = "OEM",
                                    Rpm = rpm
                                });
                            }
                        }
                    }
                    break;
                }
            }
            catch { }
        }
    }

    private static uint? ReadLenovoOtherFeature(ManagementObject obj, uint featureId)
    {
        try
        {
            using var inParams = obj.GetMethodParameters("GetFeatureValue");
            inParams["IDs"] = featureId;
            using var outParams = obj.InvokeMethod("GetFeatureValue", inParams, null);
            if (outParams?["Value"] != null)
                return Convert.ToUInt32(outParams["Value"]);
        }
        catch { }
        return null;
    }

    private static void TryCacheLenovoFanTableMaxRpms()
    {
        try
        {
            var rows = new List<(int SensorId, int FanId, int MaxRpm)>();
            using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT Sensor_ID, Fan_Id, CurrentFanMaxSpeed FROM LENOVO_FAN_TABLE_DATA");
            using var col = s.Get();
            foreach (ManagementBaseObject row in col)
            {
                using (row)
                {
                    if (row["Sensor_ID"] == null || row["Fan_Id"] == null || row["CurrentFanMaxSpeed"] == null) continue;
                    int sensorId = Convert.ToInt32(row["Sensor_ID"]);
                    int fanId = Convert.ToInt32(row["Fan_Id"]);
                    int maxRpm = Convert.ToInt32(row["CurrentFanMaxSpeed"]);
                    if (maxRpm is <= 500 or >= 15000) continue;
                    rows.Add((sensorId, fanId, maxRpm));
                }
            }

            if (rows.Count == 0) return;

            bool usesOneBased = rows.Any(r => r.FanId == 2);
            if (usesOneBased)
            {
                // Gen 9/10 (1-based): CPU = (4,1) fallback FanId==1; GPU = (5,2) fallback FanId==2
                var cpuRow = rows.FirstOrDefault(r => r.SensorId == 4 && r.FanId == 1);
                if (cpuRow.MaxRpm == 0) cpuRow = rows.FirstOrDefault(r => r.FanId == 1);
                var gpuRow = rows.FirstOrDefault(r => r.SensorId == 5 && r.FanId == 2);
                if (gpuRow.MaxRpm == 0) gpuRow = rows.FirstOrDefault(r => r.FanId == 2);
                if (cpuRow.MaxRpm > 0) _lenovoCpuMaxRpm = cpuRow.MaxRpm;
                if (gpuRow.MaxRpm > 0) _lenovoGpuMaxRpm = gpuRow.MaxRpm;
            }
            else
            {
                // Gen 7/8 (0-based): CPU = (3,0) fallback FanId==0; GPU = (4,1) fallback FanId==1
                var cpuRow = rows.FirstOrDefault(r => r.SensorId == 3 && r.FanId == 0);
                if (cpuRow.MaxRpm == 0) cpuRow = rows.FirstOrDefault(r => r.FanId == 0);
                var gpuRow = rows.FirstOrDefault(r => r.SensorId == 4 && r.FanId == 1);
                if (gpuRow.MaxRpm == 0) gpuRow = rows.FirstOrDefault(r => r.FanId == 1);
                if (cpuRow.MaxRpm > 0) _lenovoCpuMaxRpm = cpuRow.MaxRpm;
                if (gpuRow.MaxRpm > 0) _lenovoGpuMaxRpm = gpuRow.MaxRpm;
            }
        }
        catch { }
    }

    private static int? ReadLenovoFanMethodSpeed(ManagementObject obj, byte fanId)
    {
        try
        {
            using var inParams = obj.GetMethodParameters("Fan_GetCurrentFanSpeed");
            inParams["FanID"] = fanId;
            using var outParams = obj.InvokeMethod("Fan_GetCurrentFanSpeed", inParams, null);
            object? raw = outParams?["CurrentFanSpeed"] ?? outParams?["ReturnValue"];
            if (raw != null) return Convert.ToInt32(raw);
        }
        catch { }
        return null;
    }

    private static uint? InvokeSimpleUintWmi(ManagementObject obj, string methodName)
    {
        try
        {
            using var outParams = obj.InvokeMethod(methodName, null, null);
            object? raw = outParams?["Data"] ?? outParams?["ReturnValue"];
            if (raw != null) return Convert.ToUInt32(raw);
        }
        catch { }
        return null;
    }

    private static uint? ReadAsusDsts(ManagementObject obj, uint deviceId)
    {
        try
        {
            using var inParams = obj.GetMethodParameters("DSTS");
            inParams["Device_ID"] = deviceId;
            using var outParams = obj.InvokeMethod("DSTS", inParams, null);
            object? raw = outParams?["device_status"] ?? outParams?["ReturnValue"];
            if (raw != null) return Convert.ToUInt32(raw);
        }
        catch { }
        return null;
    }

    private static void TryAppendWmiFans(List<FanTelemetryItem> fans)
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\CIMV2", "SELECT Name, DesiredSpeed FROM Win32_Fan");
            using var col = s.Get();
            int idx = 1;
            foreach (ManagementBaseObject obj in col)
            {
                using (obj)
                {
                    if (obj["DesiredSpeed"] == null) continue;
                    double rpm = Convert.ToDouble(obj["DesiredSpeed"]);
                    if (rpm is > 0 and < 20000)
                    {
                        fans.Add(new FanTelemetryItem
                        {
                            Name = obj["Name"]?.ToString() ?? $"System Fan {idx++}",
                            Source = "ACPI",
                            Rpm = Math.Round(rpm, 0)
                        });
                    }
                }
            }
        }
        catch { }
    }

    private static void EnrichBatteryViaWmi(BatteryTelemetryInfo bat)
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\CIMV2", "SELECT EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery");
            using var col = s.Get();
            foreach (ManagementBaseObject obj in col)
            {
                using (obj)
                {
                    bat.IsPresent = true;
                    if (!bat.ChargePercent.HasValue && obj["EstimatedChargeRemaining"] != null)
                        bat.ChargePercent = Math.Clamp(Convert.ToInt32(obj["EstimatedChargeRemaining"]), 0, 100);
                    if (obj["BatteryStatus"] != null)
                    {
                        int st = Convert.ToInt32(obj["BatteryStatus"]);
                        // 2 = AC / Plugged in, 6/7/8/9 = Charging
                        bat.IsPluggedIn = st is 2 or 6 or 7 or 8 or 9;
                        bat.IsCharging = st is 6 or 7 or 8 or 9;
                    }
                }
                break;
            }
        }
        catch { }

        if (!bat.IsPresent || bat.HealthPercent.HasValue) return;

        if (!_batteryStaticChecked)
        {
            _batteryStaticChecked = true;
            try
            {
                double designed = 0, full = 0;
                using (var s1 = new ManagementObjectSearcher(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData"))
                using (var c1 = s1.Get())
                    foreach (ManagementBaseObject obj in c1)
                        using (obj)
                            if (obj["DesignedCapacity"] != null) { designed = Convert.ToDouble(obj["DesignedCapacity"]); break; }

                using (var s2 = new ManagementObjectSearcher(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                using (var c2 = s2.Get())
                    foreach (ManagementBaseObject obj in c2)
                        using (obj)
                            if (obj["FullChargedCapacity"] != null) { full = Convert.ToDouble(obj["FullChargedCapacity"]); break; }

                if (designed > 0 && full > 0)
                {
                    _cachedBatteryDesignedMWh = Math.Round(designed, 0);
                    _cachedBatteryFullMWh = Math.Round(full, 0);
                }
            }
            catch { }
        }

        if (_cachedBatteryDesignedMWh is > 0 && _cachedBatteryFullMWh is > 0)
        {
            bat.DesignedMWh = _cachedBatteryDesignedMWh;
            bat.FullChargedMWh = _cachedBatteryFullMWh;
            double hp = Math.Clamp((_cachedBatteryFullMWh.Value / _cachedBatteryDesignedMWh.Value) * 100.0, 0, 100);
            bat.HealthPercent = Math.Round(hp, 1);
            bat.WearPercent = Math.Round(100.0 - hp, 1);
        }

        if (!_batteryCycleQueried)
        {
            _batteryCycleQueried = true;
            try
            {
                int cycles = 0;
                using (var s3 = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount"))
                using (var c3 = s3.Get())
                {
                    foreach (ManagementBaseObject obj in c3)
                    {
                        using (obj)
                        {
                            if (obj["CycleCount"] != null)
                            {
                                int v = Convert.ToInt32(obj["CycleCount"]);
                                if (v > cycles && v < 10000) cycles = v;
                            }
                        }
                    }
                }

                if (cycles <= 0)
                {
                    string tmpXml = Path.Combine(Path.GetTempPath(), $"winmax_bat_{Guid.NewGuid():N}.xml");
                    try
                    {
                        using var p = Process.Start(new ProcessStartInfo
                        {
                            FileName = "powercfg.exe",
                            Arguments = $"/batteryreport /xml /output \"{tmpXml}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                        p?.WaitForExit(4000);
                        if (File.Exists(tmpXml))
                        {
                            string xml = File.ReadAllText(tmpXml);
                            var m = System.Text.RegularExpressions.Regex.Match(xml, @"<CycleCount>\s*(\d+)\s*</CycleCount>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed) && parsed is > 0 and < 10000)
                                cycles = parsed;
                        }
                    }
                    finally
                    {
                        try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
                    }
                }

                if (cycles > 0)
                    _cachedBatteryCycles = cycles;
            }
            catch { }
        }

        if (_cachedBatteryCycles is > 0)
        {
            bat.CycleCount = _cachedBatteryCycles.Value;
            bat.CycleRemainingLifePercent = Math.Clamp(Math.Round(((800.0 - _cachedBatteryCycles.Value) / 800.0) * 100.0, 0), 0, 100);
        }
    }

    private static Dictionary<string, int> GetDriveToDiskIndexMap()
    {
        if (_driveToDiskIndex != null) return _driveToDiskIndex;
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var diskSearcher = new ManagementObjectSearcher("SELECT DeviceID, Index FROM Win32_DiskDrive");
            using var disks = diskSearcher.Get();
            foreach (ManagementBaseObject disk in disks)
            {
                using (disk)
                {
                    if (disk["Index"] == null || disk["DeviceID"] == null) continue;
                    int diskIndex = Convert.ToInt32(disk["Index"]);
                    string devId = disk["DeviceID"].ToString()!.Replace(@"\", @"\\");
                    using var partSearcher = new ManagementObjectSearcher(
                        $"ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='{devId}'}} WHERE AssocClass=Win32_DiskDriveToDiskPartition");
                    using var parts = partSearcher.Get();
                    foreach (ManagementBaseObject part in parts)
                    {
                        using (part)
                        {
                            if (part["DeviceID"] == null) continue;
                            string partId = part["DeviceID"].ToString()!;
                            using var logSearcher = new ManagementObjectSearcher(
                                $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{partId}'}} WHERE AssocClass=Win32_LogicalDiskToPartition");
                            using var logicals = logSearcher.Get();
                            foreach (ManagementBaseObject logical in logicals)
                            {
                                using (logical)
                                {
                                    string? letter = logical["DeviceID"]?.ToString();
                                    if (!string.IsNullOrWhiteSpace(letter))
                                        map[letter] = diskIndex;
                                }
                            }
                        }
                    }
                }
            }
        }
        catch { }
        _driveToDiskIndex = map;
        return map;
    }

    private static List<string> GetWmiGpuNamesCached()
    {
        if (_cachedWmiGpuNames != null) return _cachedWmiGpuNames;
        var list = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            using var col = s.Get();
            foreach (ManagementBaseObject obj in col)
            {
                using (obj)
                {
                    string? name = obj["Name"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
                }
            }
        }
        catch { }
        _cachedWmiGpuNames = list;
        return list;
    }

    private static string GetRegistryCpuNameCached()
    {
        if (_cachedCpuName != null) return _cachedCpuName;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string? name = k?.GetValue("ProcessorNameString")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(name))
            {
                _cachedCpuName = Regex.Replace(name, @"\s+", " ");
                return _cachedCpuName;
            }
        }
        catch { }
        _cachedCpuName = "Windows Processor";
        return _cachedCpuName;
    }

    private static string GetOsVersionCached()
    {
        if (_cachedOsVersion != null) return _cachedOsVersion;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string disp = k?.GetValue("DisplayVersion")?.ToString() ?? "";
            string build = k?.GetValue("CurrentBuildNumber")?.ToString() ?? "";
            _cachedOsVersion = string.IsNullOrWhiteSpace(disp)
                ? $"Windows 11 (Build {build})"
                : $"Windows 11 {disp} (Build {build})";
        }
        catch
        {
            _cachedOsVersion = "Windows 11";
        }
        return _cachedOsVersion;
    }

    private static string DetectVendor(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA";
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            return "AMD";
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
            return "Intel";
        return "GPU";
    }

    private static string FormatUptime(TimeSpan ts)
    {
        if (ts.TotalDays >= 1)
            return L.T($"{(int)ts.TotalDays}ي {ts.Hours}س {ts.Minutes}د", $"{(int)ts.TotalDays}d {ts.Hours}h {ts.Minutes}m");
        if (ts.TotalHours >= 1)
            return L.T($"{ts.Hours}س {ts.Minutes}د", $"{ts.Hours}h {ts.Minutes}m");
        return L.T($"{Math.Max(1, ts.Minutes)}د", $"{Math.Max(1, ts.Minutes)}m");
    }
}
