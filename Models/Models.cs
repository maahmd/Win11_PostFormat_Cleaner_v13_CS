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
    public ScheduledCleanupSettings ScheduledCleanup { get; set; } = new();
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

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Friendly));
        OnPropertyChanged(nameof(RiskAr));
        OnPropertyChanged(nameof(Note));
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
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(StatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class SystemHealthSnapshot
{
    public double UsedRamGB { get; set; }
    public double TotalRamGB { get; set; }
    public double RamPercent { get; set; }
    public int Processes { get; set; }
    public string WSAIFabric { get; set; } = "غير موجودة";
    public double CFreeGB { get; set; }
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
