using System.ComponentModel;
using System.Runtime.CompilerServices;
using Win11Cleaner.Core;

namespace Win11Cleaner.Models;

public sealed class AppSettings
{
    public string GitHubRepo { get; set; } = "maahmd/Win11_PostFormat_Cleaner_v13_CS";
    public string GitHubBranch { get; set; } = "main";
    public bool AutoCheckUpdatesOnStart { get; set; } = true;
    public bool AutoSyncAppsDbOnStart { get; set; } = true;
    public string Theme { get; set; } = "Dark";
    public string Language { get; set; } = "";
    public bool CreateRestorePointBeforeApply { get; set; } = true;
    public bool CreateRegistryBackupBeforeApply { get; set; } = true;
    /// <summary>إعادة تشغيل explorer.exe تلقائياً بعد تطبيق التعديلات (false = يُطبّق بعد إعادة تشغيل الجهاز دون إغلاق النوافذ).</summary>
    public bool RestartExplorerAfterTweaks { get; set; } = true;
    public ScheduledCleanupSettings ScheduledCleanup { get; set; } = new();
    public ScheduledUpdatesSettings ScheduledUpdates { get; set; } = new();
    public PeriodicUpdateCheckSettings PeriodicChecks { get; set; } = new();
    public RamBoosterSettings RamBooster { get; set; } = new();
    public CloudBackupSettings CloudBackup { get; set; } = new();

    /// <summary>آخر إصدار شغّله المستخدم (لتفعيل تنبيه «ما الجديد» عند الترقية تلقائياً).</summary>
    public string LastSeenVersion { get; set; } = "";
    /// <summary>الإصدار السابق قبل آخر ترقية (لضمان بقاء الميزات غير المُشاهَدة مضيئة حتى لو أُغلق التطبيق قبل زيارة كل التبويبات).</summary>
    public string PreviousVersionBeforeUpgrade { get; set; } = "";
    /// <summary>الإصدار الذي أغلق المستخدم شريط «ما الجديد» العلوي الخاص به.</summary>
    public string DismissedWhatsNewVersion { get; set; } = "";
    /// <summary>معرّفات الميزات الجديدة التي زارها المستخدم بالفعل حتى لا تظهر شارة «جديد» مرة أخرى.</summary>
    public List<string> SeenFeatureIds { get; set; } = new();
    /// <summary>معرّفات التعديلات الجديدة التي وُضع عليها تحديد تلقائي لمرة واحدة بعد التحديث فقط.</summary>
    public List<string> AutoCheckedNewTweakIds { get; set; } = new();
    /// <summary>إعدادات النافذة المنبثقة لمراقبة العتاد والـ FPS (التثبيت بالأعلى، الشفافية، الوضع المدمج، والموقع).</summary>
    public HardwareOverlaySettings HardwareOverlay { get; set; } = new();
    /// <summary>مقاسات فواصل السحب المرنة المحفوظة للشريط الجانبي، السجل، وكل قوائم البرنامج.</summary>
    public LayoutSizesSettings LayoutSizes { get; set; } = new();
    /// <summary>التعريفات/BIOS المتجاهَلة بشكل دائم (لا تظهر كإشعارات ولا تُحدّث تلقائياً).</summary>
    public List<IgnoredDriverEntry> IgnoredDrivers { get; set; } = new();
}

/// <summary>عنصر تعريف أو BIOS متجاهَل بشكل دائم.</summary>
public sealed class IgnoredDriverEntry
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Version { get; set; } = "";
    public string IgnoredAt { get; set; } = "";
}

/// <summary>إعدادات البحث الدوري التلقائي عن تحديثات البرامج والتعريفات.</summary>
public sealed class PeriodicUpdateCheckSettings
{
    /// <summary>0 = يدوي فقط، -1 = عند فتح البرنامج، 6/12/24/72/168/336 ساعة.</summary>
    public int SoftwareIntervalHours { get; set; } = 24;
    /// <summary>0 = يدوي فقط، -1 = عند فتح البرنامج، 6/12/24/72/168/336 ساعة (افتراضياً أسبوعياً).</summary>
    public int DriverIntervalHours { get; set; } = 168;
    public string LastSoftwareCheckUtc { get; set; } = "";
    public string LastDriverCheckUtc { get; set; } = "";
    public bool EnableWindowsToastNotifications { get; set; } = true;
    public bool SkipOnBattery { get; set; } = true;
    public bool EnableBackgroundTask { get; set; } = true;
    public bool BackgroundTaskInitialized { get; set; }
}

public sealed class LayoutSizesSettings
{
    public double SidebarWidth { get; set; } = 268;
    public double LogDrawerHeight { get; set; } = 132;
    public double PoliciesTopHeight { get; set; } = 330;
    public double AppsTopHeight { get; set; } = 76;
    public double TweaksTopHeight { get; set; } = 118;
    public double SoftTopHeight { get; set; } = 108;
    public double DrvUpdatesTopHeight { get; set; } = 108;
    public double DrvDevicesTopHeight { get; set; } = 190;
    public double DrvOemColRatio { get; set; } = 1.35;
    public double DrvStoreTopHeight { get; set; } = 128;
    public double CleanupGpuColRatio { get; set; } = 1.35;
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
}

public sealed class HardwareOverlaySettings
{
    public bool IsPinnedTopmost { get; set; } = true;
    public bool CompactMode { get; set; }
    public int OpacityPercent { get; set; } = 92;
    public double Left { get; set; } = -1;
    public double Top { get; set; } = -1;
    /// <summary>تفعيل اختصار لوحة المفاتيح العام لإظهار/إخفاء شاشة مراقبة FPS (يعمل حتى داخل الألعاب).</summary>
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>Win32 modifiers: Alt=1, Ctrl=2, Shift=4, Win=8 (الافتراضي: Ctrl + Alt).</summary>
    public uint HotkeyModifiers { get; set; } = 0x0003;
    /// <summary>Win32 Virtual-Key code (الافتراضي: 0x46 = F -> Ctrl + Alt + F).</summary>
    public int HotkeyVirtualKey { get; set; } = 0x46;
}

/// <summary>إعدادات التنظيف التلقائي المجدول (تُنفّذ عبر Windows Task Scheduler باسم \Win11Cleaner\ScheduledDeepClean).</summary>
public sealed class ScheduledCleanupSettings
{
    public bool Enabled { get; set; }
    /// <summary>Daily / Weekly / Monthly</summary>
    public string Frequency { get; set; } = "Weekly";
    /// <summary>0 = الأحد ... 6 = السبت (افتراضياً الجمعة)</summary>
    public int DayOfWeek { get; set; } = 5;
    /// <summary>1..28 لضمان وجود اليوم في كل الأشهر</summary>
    public int DayOfMonth { get; set; } = 1;
    public int Hour { get; set; } = 10;
    public int Minute { get; set; }
    public bool RunMissed { get; set; } = true;
    public bool AllowOnBattery { get; set; }

    public bool CleanTempWu { get; set; } = true;
    public bool CleanShaders { get; set; } = true;
    public bool CleanDelivWer { get; set; } = true;
    public bool FlushDns { get; set; } = true;
    public bool RunDism { get; set; }
    public bool RunSfc { get; set; }
}

public sealed class ScheduledTaskStatus
{
    public bool Exists { get; set; }
    public string State { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string NextRun { get; set; } = "";
    public string LastRun { get; set; } = "";
    public string LastResult { get; set; } = "";
}

public sealed class DriftItem
{
    public string Id { get; set; } = "";
    public string Item { get; set; } = "";
    public string Expected { get; set; } = "";
    public string Actual { get; set; } = "";
    public string Status { get; set; } = "";
    public string StatusCode { get; set; } = "OK";
    public int StatusSortRank => StatusCode switch { "DRIFT" => 0, "WARN" => 1, _ => 2 };
}

public sealed class InstalledAppItem : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                OnPropertyChanged();
            }
        }
    }

    public string Name { get; set; } = "";
    public string FriendlyAr { get; set; } = "";
    public string FriendlyEn { get; set; } = "";
    public string Friendly
    {
        get => L.IsEn && !string.IsNullOrEmpty(FriendlyEn) ? FriendlyEn : FriendlyAr;
        set => FriendlyAr = value;
    }

    public string RiskCode { get; set; } = "UNKNOWN";
    public string RiskArStored { get; set; } = "غير معروف";
    public string RiskAr
    {
        get => L.IsEn
            ? RiskCode switch { "SAFE" => "Safe", "CAUTION" => "Caution", "DANGER" => "Danger", _ => "Unknown" }
            : RiskArStored;
        set => RiskArStored = value;
    }

    public string NoteAr { get; set; } = "";
    public string NoteEn { get; set; } = "";
    public string Note
    {
        get => L.IsEn && !string.IsNullOrEmpty(NoteEn) ? NoteEn : NoteAr;
        set => NoteAr = value;
    }

    public bool IsFramework { get; set; }
    public bool NonRemovable { get; set; }
    public DateTime? InstallDate { get; set; }
    public string InstallDateText => InstallDate.HasValue ? InstallDate.Value.ToString("yyyy-MM-dd") : "—";
    public long InstallDateSortKey => InstallDate?.Ticks ?? 0;
    public int RiskRank => RiskCode switch { "SAFE" => 0, "CAUTION" => 1, "UNKNOWN" => 2, "DANGER" => 3, _ => 4 };

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Friendly));
        OnPropertyChanged(nameof(RiskAr));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(InstallDateText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class AppScanResult
{
    public string DbVersion { get; set; } = "2026.12.25";
    public List<InstalledAppItem> Apps { get; set; } = new();
}

public sealed class SystemTweakItem : INotifyPropertyChanged
{
    private bool _selected;
    private bool _isApplied;
    private bool _isNewFeature;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public bool IsApplied
    {
        get => _isApplied;
        set
        {
            if (_isApplied != value)
            {
                _isApplied = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public bool IsNewFeature
    {
        get => _isNewFeature;
        set
        {
            if (_isNewFeature != value)
            {
                _isNewFeature = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public string StatusText => IsApplied ? L.T("مطبّق ✓", "Applied ✓") : L.T("افتراضي", "Default");

    public string Id { get; set; } = "";
    public string CategoryAr { get; set; } = "";
    public string CategoryEn { get; set; } = "";
    public string Category
    {
        get => L.IsEn && !string.IsNullOrEmpty(CategoryEn) ? CategoryEn : CategoryAr;
        set => CategoryAr = value;
    }

    public string TitleAr { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string Title
    {
        get => L.IsEn && !string.IsNullOrEmpty(TitleEn) ? TitleEn : TitleAr;
        set => TitleAr = value;
    }

    public string DisplayTitle => IsNewFeature
        ? $"{Title}  {L.T("✨ [جديد]", "✨ [NEW]")}"
        : Title;

    public string NoteAr { get; set; } = "";
    public string NoteEn { get; set; } = "";
    public string Note
    {
        get => L.IsEn && !string.IsNullOrEmpty(NoteEn) ? NoteEn : NoteAr;
        set => NoteAr = value;
    }

    public bool IsDefault { get; set; }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(StatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class DriveStorageItem
{
    public string DriveLetter { get; set; } = "";
    public string VolumeLabel { get; set; } = "";
    public string FileSystem { get; set; } = "";
    public string DriveTypeName { get; set; } = "";
    public double TotalGB { get; set; }
    public double FreeGB { get; set; }
    public double UsedGB { get; set; }
    public double UsedPercent { get; set; }
    public double? BaselineFreeGB { get; set; }
    public double? TemperatureC { get; set; }
    public double? RemainingLifePercent { get; set; }

    public double? DeltaFreedMB => BaselineFreeGB.HasValue
        ? Math.Round((FreeGB - BaselineFreeGB.Value) * 1024.0, 1)
        : null;

    public bool HasBaseline => BaselineFreeGB.HasValue;
    public bool HasTemperature => TemperatureC.HasValue;
    public bool HasHealth => RemainingLifePercent.HasValue;

    public string TitleText => string.IsNullOrWhiteSpace(VolumeLabel)
        ? $"\u2066{DriveLetter}\u2069 ({FileSystem})"
        : $"\u2066{DriveLetter}\u2069 {VolumeLabel} ({FileSystem})";

    public string SpaceText => L.T(
        $"الحر: {FreeGB:F2} GB  •  المستخدم: {UsedGB:F2} / {TotalGB:F1} GB ({UsedPercent:F0}%)",
        $"Free: {FreeGB:F2} GB  •  Used: {UsedGB:F2} / {TotalGB:F1} GB ({UsedPercent:F0}%)");

    public string TempText => TemperatureC.HasValue ? $"{TemperatureC.Value:F0}°C" : "";
    public string HealthText => RemainingLifePercent.HasValue
        ? L.T($"صحة القرص: {RemainingLifePercent.Value:F0}%", $"Health: {RemainingLifePercent.Value:F0}%")
        : "";

    public string BeforeAfterText
    {
        get
        {
            if (!BaselineFreeGB.HasValue) return "";
            double diffMb = Math.Round((FreeGB - BaselineFreeGB.Value) * 1024.0, 1);
            string diffStr = Math.Abs(diffMb) >= 1024.0
                ? $"{(diffMb >= 0 ? "+" : "")}{diffMb / 1024.0:F2} GB"
                : $"{(diffMb >= 0 ? "+" : "")}{diffMb:F1} MB";
            return L.T(
                $"قبل: {BaselineFreeGB.Value:F2} GB  ←  بعد: {FreeGB:F2} GB  (\u2066{diffStr}\u2069)",
                $"Before: {BaselineFreeGB.Value:F2} GB  ->  After: {FreeGB:F2} GB  ({diffStr})");
        }
    }

    public string DeltaColorHex
    {
        get
        {
            if (!DeltaFreedMB.HasValue) return "#9CA6BA";
            if (DeltaFreedMB.Value > 1.0) return "#10B981";
            if (DeltaFreedMB.Value < -1.0) return "#F59E0B";
            return "#60A5FA";
        }
    }

    public string BarColorHex => UsedPercent >= 90 ? "#EF4444" : UsedPercent >= 78 ? "#F59E0B" : "#3B82F6";
}

public sealed class GpuTelemetryItem
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public double? TemperatureC { get; set; }
    public double? HotspotC { get; set; }
    public double? LoadPercent { get; set; }
    public double? FanRpm { get; set; }
    public double? FanPercent { get; set; }
    public double? VramUsedMB { get; set; }
    public double? VramTotalMB { get; set; }
    public double? PowerWatts { get; set; }
    public double? CoreClockMHz { get; set; }

    public string TempText => TemperatureC.HasValue ? $"{TemperatureC.Value:F0}°C" : "—";
    public string TempColorHex => !TemperatureC.HasValue ? "#9CA6BA"
        : TemperatureC.Value >= 80 ? "#EF4444"
        : TemperatureC.Value >= 65 ? "#F59E0B"
        : "#10B981";

    public string SummaryLine
    {
        get
        {
            var parts = new List<string>();
            if (LoadPercent.HasValue) parts.Add(L.T($"الاستخدام: {LoadPercent.Value:F0}%", $"Load: {LoadPercent.Value:F0}%"));
            if (VramUsedMB.HasValue && VramTotalMB is > 0)
                parts.Add($"VRAM: {VramUsedMB.Value / 1024.0:F1}/{VramTotalMB.Value / 1024.0:F1} GB");
            else if (VramUsedMB.HasValue)
                parts.Add($"VRAM: {VramUsedMB.Value / 1024.0:F1} GB");
            if (PowerWatts.HasValue) parts.Add($"{PowerWatts.Value:F0}W");
            if (FanRpm is > 0) parts.Add($"{FanRpm.Value:F0} RPM");
            else if (FanPercent.HasValue) parts.Add(L.T($"مروحة: {FanPercent.Value:F0}%", $"Fan: {FanPercent.Value:F0}%"));
            if (CoreClockMHz is > 0) parts.Add($"{CoreClockMHz.Value:F0} MHz");
            return parts.Count > 0 ? string.Join("  •  ", parts) : L.T("وضع الخمول أو السكون", "Idle / Low Power");
        }
    }
}

public sealed class FanTelemetryItem
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public double? Rpm { get; set; }
    public double? Percent { get; set; }

    public string DisplayValue
    {
        get
        {
            if (Rpm.HasValue && Rpm.Value <= 0.1)
                return L.T("0 RPM (سكون)", "0 RPM (Quiet)");
            if (Rpm.HasValue && Percent.HasValue) return $"{Rpm.Value:F0} RPM ({Percent.Value:F0}%)";
            if (Rpm.HasValue) return $"{Rpm.Value:F0} RPM";
            if (Percent.HasValue) return $"{Percent.Value:F0}%";
            return "—";
        }
    }

    public double BarPercent
    {
        get
        {
            if (Percent.HasValue) return Math.Clamp(Percent.Value, 0, 100);
            if (Rpm.HasValue) return Math.Clamp((Rpm.Value / 4500.0) * 100.0, 0, 100);
            return 0;
        }
    }
}

public sealed class PhysicalDiskThermalItem
{
    public int? DiskIndex { get; set; }
    public string Name { get; set; } = "";
    public double? TemperatureC { get; set; }
    public double? RemainingLifePercent { get; set; }
}

public sealed class BatteryTelemetryInfo
{
    public bool IsPresent { get; set; }
    public int? ChargePercent { get; set; }
    public bool IsPluggedIn { get; set; }
    public bool IsCharging { get; set; }
    public double? PowerRateWatts { get; set; }
    public double? HealthPercent { get; set; }
    public double? WearPercent { get; set; }
    public double? DesignedMWh { get; set; }
    public double? FullChargedMWh { get; set; }
    public int? CycleCount { get; set; }
    public double? CycleRemainingLifePercent { get; set; }
}

public sealed class HardwareTelemetrySnapshot
{
    public DateTime CapturedAt { get; set; } = DateTime.Now;
    public string CpuName { get; set; } = "";
    public double CpuLoadPercent { get; set; }
    public double? CpuTempC { get; set; }
    public string CpuTempSource { get; set; } = "";
    public double? CpuPowerWatts { get; set; }
    public double? CpuClockMHz { get; set; }
    public int LogicalCores { get; set; } = Environment.ProcessorCount;

    public double UsedRamGB { get; set; }
    public double TotalRamGB { get; set; }
    public double RamPercent { get; set; }
    public int Processes { get; set; }
    public string WSAIFabric { get; set; } = "غير موجودة";
    public string UptimeText { get; set; } = "";
    public string OsVersionText { get; set; } = "";

    public List<GpuTelemetryItem> Gpus { get; set; } = new();
    public List<FanTelemetryItem> Fans { get; set; } = new();
    public List<PhysicalDiskThermalItem> PhysicalDisks { get; set; } = new();
    public List<DriveStorageItem> Drives { get; set; } = new();
    public BatteryTelemetryInfo Battery { get; set; } = new();

    public bool IsPawnIoInstalled { get; set; }
    public bool NeedsPawnIoHint => !IsPawnIoInstalled && (!CpuTempC.HasValue || Fans.Count == 0);
}

public sealed class SystemHealthSnapshot
{
    public double UsedRamGB { get; set; }
    public double TotalRamGB { get; set; }
    public double RamPercent { get; set; }
    public int Processes { get; set; }
    public string WSAIFabric { get; set; } = "غير موجودة";
    public double CFreeGB { get; set; }
    public List<DriveStorageItem> Drives { get; set; } = new();
}

public sealed class PolicySelections
{
    public bool RemoveEdge { get; set; } = true;
    public bool BlockEdge { get; set; } = true;
    public bool CleanOldIfeo { get; set; } = true;
    public bool RecallLock { get; set; } = true;
    public bool AISvcLock { get; set; } = true;
    public bool ClickToDoLock { get; set; } = true;
    public bool WidgetsLock { get; set; } = true;
    public bool CopilotLock { get; set; } = true;
    public bool OneDriveLock { get; set; } = true;
}

public sealed class UserProfileModel
{
    public string SchemaVersion { get; set; } = "13.1";
    public string ProfileName { get; set; } = "default_profile";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public PolicySelections Policies { get; set; } = new();
    public List<string> SystemTweaks { get; set; } = new();
    public List<string> RemoveAppxIds { get; set; } = new();
}

public sealed class UpdateCheckResult
{
    public bool HasAppUpdate { get; set; }
    public string RemoteVersion { get; set; } = "";
    public string Changelog { get; set; } = "";
    public string FullChangelog { get; set; } = "";
    public string ExeDownloadUrl { get; set; } = "";
    public string SetupDownloadUrl { get; set; } = "";
    public string Sha256DownloadUrl { get; set; } = "";
    public string ReleasePageUrl { get; set; } = "";
    public bool DbUpdated { get; set; }
}
