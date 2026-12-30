using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Win11Cleaner.Core;

namespace Win11Cleaner.Models;

public enum DriverSourceType
{
    WuaOfficial,
    WuaOptional,
    MicrosoftCatalog,
    NvidiaOfficial,
    LenovoVantage,
    LenovoSupport
}

public sealed class DriverUpdateItem : INotifyPropertyChanged
{
    private bool _selected;
    private bool _isSessionIgnored;
    private bool _isPermanentlyIgnored;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public bool IsSessionIgnored
    {
        get => _isSessionIgnored;
        set
        {
            if (_isSessionIgnored != value)
            {
                _isSessionIgnored = value;
                if (value) Selected = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEffectivelyIgnored));
                OnPropertyChanged(nameof(InstallStateBadgeText));
                OnPropertyChanged(nameof(InstallStateSortRank));
                OnPropertyChanged(nameof(TypeBadgeText));
            }
        }
    }

    public bool IsPermanentlyIgnored
    {
        get => _isPermanentlyIgnored;
        set
        {
            if (_isPermanentlyIgnored != value)
            {
                _isPermanentlyIgnored = value;
                if (value) Selected = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEffectivelyIgnored));
                OnPropertyChanged(nameof(InstallStateBadgeText));
                OnPropertyChanged(nameof(InstallStateSortRank));
                OnPropertyChanged(nameof(TypeBadgeText));
            }
        }
    }

    public bool IsEffectivelyIgnored => IsSessionIgnored || IsPermanentlyIgnored;
    public bool IsMissingDevicePlaceholder { get; init; }

    public string IgnoreKey => IsBiosOrFirmware
        ? "bios|system_firmware"
        : $"{DeviceClass}|{(!string.IsNullOrWhiteSpace(HardwareId) ? HardwareId : Title)}".Trim().ToLowerInvariant();

    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string DeviceClass { get; init; } = "";
    public string Version { get; init; } = "";
    public string InstalledVersion { get; set; } = "";
    public string ReleaseDate { get; init; } = "";
    public string SizeText { get; init; } = "";
    public long SizeBytes { get; set; }
    public string HardwareId { get; init; } = "";
    public string CatalogUpdateId { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string ProductPageUrl { get; set; } = "";
    public string ExpectedSha256 { get; init; } = "";
    public string ReadmeUrl { get; init; } = "";
    public DriverSourceType Source { get; init; } = DriverSourceType.WuaOfficial;
    public bool IsMandatory { get; init; }
    public bool IsWhql { get; init; } = true;
    public bool IsBiosOrFirmware { get; init; }
    public bool IsVerifiedNewUpdate { get; set; } = true;
    /// <summary>"UPDATE" | "INSTALLED" | "OLDER" | "CATALOG" | "MISSING"</summary>
    public string InstallStateCode { get; set; } = "UPDATE";
    public object? WuaUpdateObject { get; init; }

    public long ReleaseDateSortKey =>
        DateTime.TryParse(ReleaseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.Ticks : 0;

    public string DisplayTitle => IsBiosOrFirmware
        ? $"\u2066[BIOS]\u2069 {Title}"
        : Title;

    public string VersionDisplayText =>
        !string.IsNullOrWhiteSpace(InstalledVersion) &&
        !string.IsNullOrWhiteSpace(Version) &&
        !InstalledVersion.Equals(Version, StringComparison.OrdinalIgnoreCase)
            ? $"\u2066{InstalledVersion} -> {Version}\u2069"
            : (string.IsNullOrWhiteSpace(Version) ? "—" : Version);

    public string InstallStateBadgeText
    {
        get
        {
            if (IsPermanentlyIgnored) return L.T("🚫 متجاهَل دائماً", "🚫 Ignored");
            if (IsSessionIgnored) return L.T("⏭️ متجاهَل هذه المرة", "⏭️ Skipped");
            if (IsMissingDevicePlaceholder) return L.T("⚠️ جهاز مفقود", "⚠️ Missing Device");
            return InstallStateCode switch
            {
                "UPDATE" => L.T("🆕 تحديث جديد", "🆕 New Update"),
                "INSTALLED" => L.T("✅ مثبّت", "✅ Installed"),
                "OLDER" => L.T("⏪ أقدم من المثبّت", "⏪ Older"),
                "MISSING" => L.T("⚠️ جهاز مفقود", "⚠️ Missing Device"),
                _ => L.T("📚 كتالوج", "📚 Catalog")
            };
        }
    }

    public int InstallStateSortRank => IsEffectivelyIgnored
        ? 5
        : InstallStateCode switch
        {
            "UPDATE" => 0,
            "MISSING" => 1,
            "CATALOG" => 2,
            "INSTALLED" => 3,
            "OLDER" => 4,
            _ => 4
        };

    public string SourceBadgeText => Source switch
    {
        DriverSourceType.WuaOfficial => L.T("Windows Update (رسمي)", "Windows Update (Official)"),
        DriverSourceType.WuaOptional => L.T("Windows Update (اختياري)", "Windows Update (Optional)"),
        DriverSourceType.MicrosoftCatalog => L.T("Microsoft Catalog (WHQL)", "Microsoft Catalog (WHQL)"),
        DriverSourceType.NvidiaOfficial => L.T("NVIDIA (رسمي)", "NVIDIA (Official)"),
        DriverSourceType.LenovoVantage => L.T("Lenovo Vantage (رسمي)", "Lenovo Vantage (Official)"),
        DriverSourceType.LenovoSupport => L.T("Lenovo PC Support (رسمي)", "Lenovo PC Support (Official)"),
        _ => Source.ToString()
    };

    public string TypeBadgeText
    {
        get
        {
            if (IsPermanentlyIgnored) return L.T("🚫 متجاهَل دائماً", "🚫 Ignored");
            if (IsSessionIgnored) return L.T("⏭️ متجاهَل هذه المرة", "⏭️ Skipped");
            if (IsMissingDevicePlaceholder) return L.T("⚠️ جهاز مفقود", "⚠️ Missing Device");
            if (IsBiosOrFirmware) return "\u2066BIOS / Firmware\u2069";
            return IsWhql
                ? L.T("موقّع WHQL / رسمي", "WHQL / Official")
                : L.T("مراجعة", "Check");
        }
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(SourceBadgeText));
        OnPropertyChanged(nameof(TypeBadgeText));
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(VersionDisplayText));
        OnPropertyChanged(nameof(InstallStateBadgeText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class LocalHardwareDeviceItem : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string DeviceClass { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Provider { get; init; } = "";
    public string DriverVersion { get; init; } = "";
    public string DriverDate { get; init; } = "";
    public string InfName { get; init; } = "";
    public string HardwareId { get; init; } = "";
    public string StatusCode { get; init; } = "OK"; // OK | MISSING | ERROR
    public int ConfigManagerErrorCode { get; init; }
    public bool IsSigned { get; init; } = true;

    public int StatusSortRank => StatusCode switch { "MISSING" => 0, "ERROR" => 1, _ => 2 };
    public long DriverDateSortKey =>
        DateTime.TryParse(DriverDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.Ticks : 0;

    public string StatusDisplay => StatusCode switch
    {
        "MISSING" => L.T("ناقص (Err 28)", "Missing (Err 28)"),
        "ERROR" => L.T($"تنبيه (Err {ConfigManagerErrorCode})", $"Warning (Err {ConfigManagerErrorCode})"),
        _ => L.T("سليم ✓", "OK ✓")
    };

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(StatusDisplay));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class DriverStorePackageItem : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string PublishedName { get; init; } = ""; // oemXX.inf
    public string OriginalFileName { get; init; } = "";
    public string ProviderName { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string Version { get; init; } = "";
    public string Date { get; init; } = "";
    public long SizeBytes { get; init; }
    public bool IsInUse { get; init; }
    public bool IsProtectedRollback { get; init; }
    public bool IsSafeToDelete { get; init; }
    public string GroupKey { get; init; } = "";

    public int SafetySortRank => IsSafeToDelete ? 0 : (IsProtectedRollback ? 1 : 2);
    public long DateSortKey =>
        DateTime.TryParse(Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt.Ticks : 0;

    public string SizeText => SizeBytes >= 1048576
        ? $"{SizeBytes / 1048576.0:F1} MB"
        : (SizeBytes >= 1024 ? $"{SizeBytes / 1024.0:F0} KB" : (SizeBytes > 0 ? $"{SizeBytes} B" : "—"));

    public string SafetyStatusText
    {
        get
        {
            if (IsInUse) return L.T("🔒 مستخدم حالياً (محمي)", "🔒 In Use (Protected)");
            if (IsProtectedRollback) return L.T("🛡️ أحدث نسختين (محمي للتراجع)", "🛡️ Top 2 Version (Rollback Protected)");
            if (IsSafeToDelete) return L.T("🟢 قديم غير مستخدم (آمن للحذف)", "🟢 Old Unused (Safe to Remove)");
            return L.T("محمي", "Protected");
        }
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(SafetyStatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class DetectedGpuDriverInfo
{
    public string Name { get; init; } = "";
    public string Vendor { get; init; } = ""; // NVIDIA | AMD | Intel | Other
    public string InstalledVersion { get; init; } = "";
    public string FormattedVersion { get; init; } = "";
    public string DriverDate { get; init; } = "";
    public string LatestOfficialVersion { get; set; } = "";
    public string LatestOfficialUrl { get; set; } = "";
    public bool HasUpdate { get; set; }
    public string OfficialPageUrl { get; init; } = "";
}

public sealed class GpuOemProfile
{
    public string Manufacturer { get; init; } = "";
    public string Model { get; init; } = "";
    public string BaseBoardManufacturer { get; init; } = "";
    public string BaseBoardProduct { get; init; } = "";
    public string LenovoMachineType { get; init; } = "";
    public string CurrentBiosVersion { get; init; } = "";
    public string CurrentBiosDate { get; init; } = "";
    public string OemSupportUrl { get; init; } = "";
    public string ChipsetUrl { get; init; } = "";
    public List<DetectedGpuDriverInfo> Gpus { get; init; } = new();
    public bool HasNvidiaGpu => Gpus.Any(g => g.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));
    public bool HasAmdGpu => Gpus.Any(g => g.Vendor.Equals("AMD", StringComparison.OrdinalIgnoreCase));
    public bool HasIntelGpu => Gpus.Any(g => g.Vendor.Equals("Intel", StringComparison.OrdinalIgnoreCase));
}

public sealed record FullDriverScanResult(
    List<LocalHardwareDeviceItem> LocalDevices,
    GpuOemProfile GpuOemProfile,
    List<DriverUpdateItem> NewUpdates,
    List<DriverUpdateItem> OemFullCatalog);

public sealed class DriverInstallSummary
{
    public int Succeeded { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public bool RebootRequired { get; set; }
    public List<string> Details { get; } = new();
}
