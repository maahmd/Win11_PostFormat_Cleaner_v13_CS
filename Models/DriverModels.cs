using System.ComponentModel;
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
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string DeviceClass { get; init; } = "";
    public string Version { get; init; } = "";
    public string ReleaseDate { get; init; } = "";
    public string SizeText { get; init; } = "";
    public string HardwareId { get; init; } = "";
    public string CatalogUpdateId { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string ExpectedSha256 { get; init; } = "";
    public string ReadmeUrl { get; init; } = "";
    public DriverSourceType Source { get; init; } = DriverSourceType.WuaOfficial;
    public bool IsMandatory { get; init; }
    public bool IsWhql { get; init; } = true;
    public bool IsBiosOrFirmware { get; init; }
    public object? WuaUpdateObject { get; init; }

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
            if (IsBiosOrFirmware) return L.T("⚠️ BIOS/Firmware", "⚠️ BIOS/Firmware");
            return IsWhql
                ? L.T("موقّع WHQL / رسمي", "WHQL / Official")
                : L.T("مراجعة", "Check");
        }
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(SourceBadgeText));
        OnPropertyChanged(nameof(TypeBadgeText));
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
    public string OemSupportUrl { get; init; } = "";
    public string ChipsetUrl { get; init; } = "";
    public List<DetectedGpuDriverInfo> Gpus { get; init; } = new();
    public bool HasNvidiaGpu => Gpus.Any(g => g.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));
    public bool HasAmdGpu => Gpus.Any(g => g.Vendor.Equals("AMD", StringComparison.OrdinalIgnoreCase));
    public bool HasIntelGpu => Gpus.Any(g => g.Vendor.Equals("Intel", StringComparison.OrdinalIgnoreCase));
}

public sealed class DriverInstallSummary
{
    public int Succeeded { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public bool RebootRequired { get; set; }
    public List<string> Details { get; } = new();
}
