using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Win11Cleaner.Core;

namespace Win11Cleaner.Models;

// ==================== PACKAGE MANAGER & .UBUNDLE MODELS ====================

public sealed class ManagedPackageItem : INotifyPropertyChanged
{
    private bool _selected;
    private bool _isPinnedOrIgnored;
    private bool _isSessionIgnored;
    private bool _hasUpdate;
    private string _availableVersion = "";
    private System.Windows.Media.ImageSource? _appIcon;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string InstalledVersion { get; set; } = "";

    public string AvailableVersion
    {
        get => _availableVersion;
        set
        {
            if (_availableVersion != value)
            {
                _availableVersion = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(VersionTransitionText));
            }
        }
    }

    /// <summary>"winget" | "msstore" | "local"</summary>
    public string Source { get; set; } = "winget";
    public string Publisher { get; set; } = "";
    public string InstallLocation { get; set; } = "";
    public string UninstallString { get; set; } = "";
    public string QuietUninstallString { get; set; } = "";
    public string UninstallRegistryKeyPath { get; set; } = "";
    public string DisplayIconPath { get; set; } = "";
    public string RemoteIconUrl { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public System.Windows.Media.ImageSource? AppIcon
    {
        get => _appIcon;
        set { if (!ReferenceEquals(_appIcon, value)) { _appIcon = value; OnPropertyChanged(); } }
    }

    public bool HasUpdate
    {
        get => _hasUpdate;
        set
        {
            if (_hasUpdate != value)
            {
                _hasUpdate = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(VersionTransitionText));
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(StatusColorHex));
            }
        }
    }

    public bool IsPinnedOrIgnored
    {
        get => _isPinnedOrIgnored;
        set
        {
            if (_isPinnedOrIgnored != value)
            {
                _isPinnedOrIgnored = value;
                if (value) Selected = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEffectivelyIgnored));
                OnPropertyChanged(nameof(StatusSortRank));
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(StatusColorHex));
            }
        }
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
                OnPropertyChanged(nameof(StatusSortRank));
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(StatusColorHex));
            }
        }
    }

    public bool IsEffectivelyIgnored => IsPinnedOrIgnored || IsSessionIgnored;

    public bool IsStoreApp { get; set; }
    public double? EstimatedSizeMB { get; set; }
    public DateTime? InstallDate { get; set; }

    public string InstallDateText => InstallDate.HasValue ? InstallDate.Value.ToString("yyyy-MM-dd") : "—";
    public long InstallDateSortKey => InstallDate?.Ticks ?? 0;
    public double SizeSortKey => EstimatedSizeMB ?? -1;
    public string SizeDisplayText => EstimatedSizeMB.HasValue
        ? (EstimatedSizeMB.Value >= 1024 ? $"{EstimatedSizeMB.Value / 1024.0:F2} GB" : $"{EstimatedSizeMB.Value:F1} MB")
        : "—";
    public int StatusSortRank => IsEffectivelyIgnored ? 3 : (HasUpdate ? 0 : (Source.Equals("local", StringComparison.OrdinalIgnoreCase) ? 2 : 1));

    public string VersionTransitionText => HasUpdate && !string.IsNullOrWhiteSpace(AvailableVersion)
        ? $"\u2066{(string.IsNullOrWhiteSpace(InstalledVersion) ? "?" : InstalledVersion)} -> {AvailableVersion}\u2069"
        : (string.IsNullOrWhiteSpace(InstalledVersion) ? "—" : InstalledVersion);

    public string SourceBadgeText => Source.ToLowerInvariant() switch
    {
        "msstore" => "MS Store",
        "winget" => "WinGet",
        _ => "Win32"
    };

    public string StatusBadgeText
    {
        get
        {
            if (IsPinnedOrIgnored) return L.T("🚫 متجاهَل دائماً", "🚫 Ignored (Always)");
            if (IsSessionIgnored) return L.T("⏭️ متجاهَل هذه المرة", "⏭️ Skipped (Once)");
            if (HasUpdate) return L.T("تحديث متاح ⬆️", "Update ⬆️");
            if (Source.Equals("local", StringComparison.OrdinalIgnoreCase)) return L.T("محلي (Win32)", "Local (Win32)");
            return L.T("محدّث ✓", "Up to date ✓");
        }
    }

    public string StatusColorHex
    {
        get
        {
            if (IsPinnedOrIgnored) return "#6E7681";
            if (IsSessionIgnored) return "#8B949E";
            if (HasUpdate) return "#3B82F6";
            if (Source.Equals("local", StringComparison.OrdinalIgnoreCase)) return "#9CA6BA";
            return "#10B981";
        }
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(VersionTransitionText));
        OnPropertyChanged(nameof(SourceBadgeText));
        OnPropertyChanged(nameof(StatusBadgeText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class StarterPackAppItem : INotifyPropertyChanged
{
    private bool _selected;
    private bool _isAlreadyInstalled;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string Id { get; set; } = "";
    public string Source { get; set; } = "winget";
    public string Name { get; set; } = "";
    public string CategoryAr { get; set; } = "";
    public string CategoryEn { get; set; } = "";
    public string DescAr { get; set; } = "";
    public string DescEn { get; set; } = "";
    public bool IsRecommended { get; set; }

    public bool IsAlreadyInstalled
    {
        get => _isAlreadyInstalled;
        set
        {
            if (_isAlreadyInstalled != value)
            {
                _isAlreadyInstalled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string Category => L.T(CategoryAr, CategoryEn);
    public string Description => L.T(DescAr, DescEn);
    public string StatusText => IsAlreadyInstalled
        ? L.T("مثبّت مسبقاً ✓", "Installed ✓")
        : L.T("جاهز للتثبيت", "Ready");

    public bool MatchesFilter(string? category, string? query)
    {
        if (!string.IsNullOrWhiteSpace(category) && !category.Equals("ALL", StringComparison.OrdinalIgnoreCase))
        {
            bool catMatch = CategoryAr.Equals(category, StringComparison.OrdinalIgnoreCase)
                         || CategoryEn.Equals(category, StringComparison.OrdinalIgnoreCase)
                         || Category.Equals(category, StringComparison.OrdinalIgnoreCase);
            if (!catMatch) return false;
        }
        if (string.IsNullOrWhiteSpace(query)) return true;
        string q = query.Trim();
        return Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || Id.Contains(q, StringComparison.OrdinalIgnoreCase)
            || CategoryAr.Contains(q, StringComparison.OrdinalIgnoreCase)
            || CategoryEn.Contains(q, StringComparison.OrdinalIgnoreCase)
            || DescAr.Contains(q, StringComparison.OrdinalIgnoreCase)
            || DescEn.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(StatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

/// <summary>UniGetUI v3 compatible .ubundle JSON document.</summary>
public sealed class UbundleDocument
{
    public double export_version { get; set; } = 3.0;
    public List<UbundlePackageEntry> packages { get; set; } = new();
    public string incompatible_packages_info { get; set; } =
        "Incompatible packages cannot be installed from WinGet/UniGetUI, either because they came from a local source or the manager was unavailable. Listed here for logging purposes.";
    public List<UbundleIncompatibleEntry> incompatible_packages { get; set; } = new();
}

public sealed class UbundlePackageEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Source { get; set; } = "winget";
    public string ManagerName { get; set; } = "Winget";
    public JsonObject? InstallationOptions { get; set; }
    public UbundleUpdateOptions Updates { get; set; } = new();
}

public sealed class UbundleUpdateOptions
{
    public bool UpdatesIgnored { get; set; }
    public string IgnoredVersion { get; set; } = "";
}

public sealed class UbundleIncompatibleEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Prompt { get; set; } = "Local Win32 installer";
}

public sealed class ScheduledUpdatesSettings
{
    public bool Enabled { get; set; }
    public string Frequency { get; set; } = "Weekly";
    public int DayOfWeek { get; set; } = 5;
    public int DayOfMonth { get; set; } = 1;
    public int Hour { get; set; } = 12;
    public int Minute { get; set; }
    public bool RunMissed { get; set; } = true;
    public bool AllowOnBattery { get; set; }
    public bool IncludeMsStore { get; set; } = true;
}

// ==================== DEEP UNINSTALLER MODELS ====================

public enum LeftoverScanMode
{
    Safe = 0,
    Moderate = 1,
    Deep = 2
}

public enum LeftoverKind
{
    Folder,
    File,
    RegistryKey,
    RegistryValue,
    Shortcut,
    StartupEntry
}

public enum LeftoverConfidence
{
    High = 0,
    Review = 1
}

public sealed class UninstallTargetSnapshot
{
    public string DisplayName { get; set; } = "";
    public string CoreProductToken { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string CorePublisherToken { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string Source { get; set; } = "local";
    public string InstallLocation { get; set; } = "";
    public string UninstallString { get; set; } = "";
    public string QuietUninstallString { get; set; } = "";
    public string UninstallRegistryKeyPath { get; set; } = "";
    public List<string> KnownExecutableNames { get; set; } = new();
    public bool IsStoreApp { get; set; }
}

public sealed class LeftoverJunkItem : INotifyPropertyChanged
{
    private bool _selected;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public LeftoverKind Kind { get; set; }
    public LeftoverConfidence Confidence { get; set; }
    public int Score { get; set; }
    public string PathOrKey { get; set; } = "";
    public string ValueName { get; set; } = "";
    public string ReasonAr { get; set; } = "";
    public string ReasonEn { get; set; } = "";
    public long SizeBytes { get; set; }

    public string CategoryLabel => Kind switch
    {
        LeftoverKind.Folder => L.T("مجلد", "Folder"),
        LeftoverKind.File => L.T("ملف", "File"),
        LeftoverKind.RegistryKey => L.T("مفتاح ريجستري", "Registry Key"),
        LeftoverKind.RegistryValue => L.T("قيمة ريجستري", "Registry Value"),
        LeftoverKind.Shortcut => L.T("اختصار", "Shortcut"),
        LeftoverKind.StartupEntry => L.T("بدء تشغيل", "Startup Entry"),
        _ => Kind.ToString()
    };

    public string ConfidenceLabel => Confidence == LeftoverConfidence.High
        ? L.T("🟢 ثقة عالية", "🟢 High")
        : L.T("🟡 للمراجعة", "🟡 Review");

    public string SizeText
    {
        get
        {
            if (Kind is LeftoverKind.RegistryKey or LeftoverKind.RegistryValue or LeftoverKind.StartupEntry)
                return "—";
            if (SizeBytes <= 0) return "0 KB";
            double kb = SizeBytes / 1024.0;
            if (kb < 1024.0) return $"{kb:F0} KB";
            double mb = kb / 1024.0;
            if (mb < 1024.0) return $"{mb:F1} MB";
            return $"{mb / 1024.0:F2} GB";
        }
    }

    public string ReasonText => L.T(ReasonAr, ReasonEn);

    public string DisplayPath => string.IsNullOrWhiteSpace(ValueName)
        ? PathOrKey
        : $"{PathOrKey}  [{ValueName}]";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

// ==================== SMART RAM BOOSTER MODELS ====================

public sealed class RamBoosterSettings
{
    /// <summary>اختياري ومعطّل افتراضياً — يحرّر الرام تلقائياً عند فتح Steam أو أي لعبة مضافة.</summary>
    public bool AutoBoostOnGameLaunch { get; set; }
    public bool PurgeStandbyList { get; set; } = true;
    /// <summary>عند التفعيل (افتراضي): يتجاهل البرامج/Steam المفتوحة مسبقاً عند بدء المراقب ويحرّر عند التشغيل الجديد فقط.</summary>
    public bool IgnoreAlreadyRunningOnStart { get; set; } = true;
    public int CooldownMinutes { get; set; } = 10;
    public List<string> WatchedExecutables { get; set; } = new() { "steam.exe" };
}

public sealed class RamProcessTrimEntry
{
    public string Name { get; set; } = "";
    public int InstanceCount { get; set; } = 1;
    public double BeforeMB { get; set; }
    public double AfterMB { get; set; }
    public double FreedMB { get; set; }
    public string DisplaySummary => InstanceCount > 1 ? $"{Name} (×{InstanceCount})" : Name;
}

public sealed class RamOptimizeResult
{
    public double BeforeUsedGB { get; set; }
    public double AfterUsedGB { get; set; }
    public double TotalGB { get; set; }
    public double FreedMB { get; set; }
    public double WorkingSetFreedMB { get; set; }
    public double StandbyEstimatedFreedMB { get; set; }
    public int TrimmedProcesses { get; set; }
    public int ClosedProcessesCount { get; set; }
    public bool StandbyPurged { get; set; }
    public string TriggerSource { get; set; } = "Manual";
    public List<RamProcessTrimEntry> TopTrimmedProcesses { get; set; } = new();
    public List<string> ProtectedProcessNames { get; set; } = new();
}

// ==================== CLOUD & LOCAL DATED BACKUP MODELS (NO GMAIL) ====================

public sealed class CloudBackupSettings
{
    // Google Drive Direct REST API (drive.file OAuth 2.0 PKCE)
    public bool EnableGoogleDriveApi { get; set; }
    public string GoogleConnectedEmail { get; set; } = "";
    public string GoogleDriveFolderId { get; set; } = "";

    // GitHub Private Gist Vault
    public bool EnableGitHubGist { get; set; }
    public string GitHubConnectedUser { get; set; } = "";
    public string GitHubVaultGistId { get; set; } = "";

    // Optional Custom Local Mirror Folder (Secondary drive / USB / Drive Desktop)
    public bool EnableCustomLocalMirror { get; set; }
    public string CustomLocalMirrorDir { get; set; } = "";

    public int MaxBackupsToKeep { get; set; } = 10;

    // Periodic Auto-Backup Schedule (\Win11Cleaner\ScheduledCloudBackup)
    public bool AutoScheduleEnabled { get; set; }
    public string Frequency { get; set; } = "Weekly";
    public int DayOfWeek { get; set; } = 5;
    public int DayOfMonth { get; set; } = 1;
    public int Hour { get; set; } = 14;
    public int Minute { get; set; }
    public bool RunMissed { get; set; } = true;
    public bool AllowOnBattery { get; set; } = true;

    public string LastBackupAt { get; set; } = "";
    public string LastBackupSummary { get; set; } = "";
}

public sealed class CloudBackupManifest
{
    public string BackupId { get; set; } = Guid.NewGuid().ToString("N");
    public string SchemaVersion { get; set; } = "14.0";
    public string AppVersion { get; set; } = App.AppVersion;
    public string CreatedAtUtc { get; set; } = DateTime.UtcNow.ToString("O");
    public string CreatedAtLocal { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string MachineName { get; set; } = Environment.MachineName;
    public string UserName { get; set; } = Environment.UserName;
    public string OsVersion { get; set; } = Environment.OSVersion.VersionString;
    public int PackagesCount { get; set; }
    public int TweaksCount { get; set; }
    public int AppxRemovedCount { get; set; }
    public int PinnedCount { get; set; }
}

public sealed class CloudSnapshotEntry
{
    public string Id { get; set; } = "";
    /// <summary>"GoogleDrive" | "GitHubGist" | "Local"</summary>
    public string Provider { get; set; } = "Local";
    public string FileName { get; set; } = "";
    public string CreatedAtLocal { get; set; } = "";
    public DateTimeOffset CreatedAtSortKey { get; set; } = DateTimeOffset.MinValue;
    public string MachineName { get; set; } = "";
    public int PackagesCount { get; set; }
    public int TweaksCount { get; set; }
    public long SizeBytes { get; set; }

    public string ProviderLabel => Provider switch
    {
        "GoogleDrive" => "Google Drive",
        "GitHubGist" => "GitHub Gist",
        _ => L.T("محلي", "Local")
    };

    public string DisplayLabel
    {
        get
        {
            string sizeStr = SizeBytes > 0 ? $"{SizeBytes / 1024.0:F0} KB" : "";
            string meta = PackagesCount > 0 || TweaksCount > 0
                ? L.T($" • {PackagesCount} برنامج • {TweaksCount} تعديل", $" • {PackagesCount} apps • {TweaksCount} tweaks")
                : "";
            string sz = !string.IsNullOrEmpty(sizeStr) ? $" • {sizeStr}" : "";
            return $"{CreatedAtLocal} — {MachineName} ({ProviderLabel}{meta}{sz})";
        }
    }
}

public sealed class BackupArchivePayload
{
    public CloudBackupManifest Manifest { get; set; } = new();
    public UbundleDocument Ubundle { get; set; } = new();
    public List<string> PinnedOrIgnoredIds { get; set; } = new();
    public UserProfileModel Profile { get; set; } = new();
    public AppSettings PortableSettings { get; set; } = new();
}

public sealed class SelectiveRestorePlan
{
    public bool RestoreAppSettings { get; set; } = true;
    public bool RestoreProfileSelections { get; set; } = true;
    public bool ApplyProfileImmediately { get; set; }
    public bool RestorePinnedApps { get; set; } = true;
    public List<UbundlePackageEntry> SelectedPackagesToInstall { get; set; } = new();
}
