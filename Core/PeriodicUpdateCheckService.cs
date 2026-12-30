using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// Configurable periodic update checker for Software (WinGet/Store) and Drivers/BIOS (WUA + OEM + NVIDIA).
/// Registers WinMax.Suite AUMID and winmax:// URI protocol for clickable background Toast alerts.
/// </summary>
public static class PeriodicUpdateCheckService
{
    public const string NotifierTaskFolder = @"\Win11Cleaner\";
    public const string NotifierTaskName = "PeriodicUpdateNotifier";
    public const string NotifierFullTaskName = NotifierTaskFolder + NotifierTaskName;
    public const string NotifierCliArgument = "--check-updates-notify";
    public const string ToastAppId = "WinMax.Suite";

    public static void EnsureToastProtocolAndShortcutRegistered()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
                return;

            using (var protoKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\winmax"))
            {
                protoKey?.SetValue("", "URL:WinMax Protocol");
                protoKey?.SetValue("URL Protocol", "");
            }
            using (var cmdKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\winmax\shell\open\command"))
            {
                cmdKey?.SetValue("", $"\"{exe}\" \"%1\"");
            }

            string toastIconPath = Path.Combine(RuntimePaths.DataDir, "winmax_toast.ico");
            if (!File.Exists(toastIconPath))
            {
                try
                {
                    var resStream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
                    if (resStream != null)
                    {
                        Directory.CreateDirectory(RuntimePaths.DataDir);
                        using var fs = File.Create(toastIconPath);
                        resStream.Stream.CopyTo(fs);
                    }
                }
                catch { }
            }

            using var aumidKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{ToastAppId}");
            if (aumidKey != null)
            {
                aumidKey.SetValue("DisplayName", "WinMax");
                aumidKey.SetValue("IconBackgroundColor", "001829");
                if (File.Exists(toastIconPath))
                    aumidKey.SetValue("IconUri", toastIconPath);
            }
        }
        catch { }
    }

    public static bool IsCheckDue(string? lastCheckUtc, int intervalHours)
    {
        if (intervalHours == 0) return false;   // Manual only
        if (intervalHours < 0) return true;     // Every app launch
        if (string.IsNullOrWhiteSpace(lastCheckUtc)) return true;

        if (DateTime.TryParse(lastCheckUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastUtc))
            return (DateTime.UtcNow - lastUtc.ToUniversalTime()).TotalHours >= intervalHours;

        return true;
    }

    public static string FormatLastChecked(string? lastCheckUtc)
    {
        if (string.IsNullOrWhiteSpace(lastCheckUtc))
            return L.T("لم يُفحص بعد", "Not checked yet");

        if (!DateTime.TryParse(lastCheckUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastUtc))
            return L.T("غير معروف", "Unknown");

        var local = lastUtc.ToLocalTime();
        var span = DateTime.UtcNow - lastUtc.ToUniversalTime();
        if (span.TotalMinutes < 2)
            return L.T("الآن", "Just now");
        if (span.TotalHours < 1)
            return L.T($"منذ {(int)span.TotalMinutes} دقيقة ({local:HH:mm})", $"{(int)span.TotalMinutes} min ago ({local:HH:mm})");
        if (span.TotalDays < 1)
            return L.T($"منذ {(int)span.TotalHours} ساعة ({local:HH:mm})", $"{(int)span.TotalHours} hr ago ({local:HH:mm})");
        return L.T($"منذ {(int)span.TotalDays} يوم ({local:yyyy-MM-dd HH:mm})", $"{(int)span.TotalDays} day(s) ago ({local:yyyy-MM-dd HH:mm})");
    }

    public static int ComboIndexToHours(int idx) => idx switch
    {
        0 => 0,     // Manual only
        1 => -1,    // On app launch
        2 => 6,     // Every 6 hours
        3 => 12,    // Every 12 hours
        4 => 24,    // Daily
        5 => 72,    // Every 3 days
        6 => 168,   // Weekly
        7 => 336,   // Every 2 weeks
        _ => 24
    };

    public static int HoursToComboIndex(int hours) => hours switch
    {
        0 => 0,
        < 0 => 1,
        <= 6 => 2,
        <= 12 => 3,
        <= 24 => 4,
        <= 72 => 5,
        <= 168 => 6,
        _ => 7
    };

    public static async Task<bool> SendWindowsToastNotificationAsync(
        string title,
        string body,
        string launchUri = "winmax://updates",
        bool includeDriversButton = false)
    {
        EnsureToastProtocolAndShortcutRegistered();
        try
        {
            string xmlEscTitle = SecurityElement.Escape((title ?? "").Replace("\r", " ").Replace("\n", " ")) ?? "WinMax";
            string xmlEscBody = SecurityElement.Escape((body ?? "").Replace("\r", " ").Replace("\n", " ")) ?? "";
            string xmlEscLaunch = SecurityElement.Escape(launchUri) ?? "winmax://updates";
            string btnApps = SecurityElement.Escape(L.T("فتح التحديثات في WinMax", "Open Updates in WinMax")) ?? "Open Updates";
            string btnDrv = SecurityElement.Escape(L.T("مدير التعريفات", "Driver Manager")) ?? "Driver Manager";

            string actionsXml = includeDriversButton
                ? $"<actions><action content=\"{btnApps}\" arguments=\"winmax://updates\" activationType=\"protocol\"/><action content=\"{btnDrv}\" arguments=\"winmax://drivers\" activationType=\"protocol\"/></actions>"
                : $"<actions><action content=\"{btnApps}\" arguments=\"{xmlEscLaunch}\" activationType=\"protocol\"/></actions>";

            string toastXml = $@"<toast activationType=""protocol"" launch=""{xmlEscLaunch}""><visual><binding template=""ToastGeneric""><text>{xmlEscTitle}</text><text>{xmlEscBody}</text></binding></visual>{actionsXml}</toast>";
            string psEscXml = toastXml.Replace("'", "''");

            string ps = $@"
                $ErrorActionPreference = 'SilentlyContinue'
                [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] > $null
                [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] > $null
                $xml = [Windows.Data.Xml.Dom.XmlDocument]::new()
                $xml.LoadXml('{psEscXml}')
                $toast = [Windows.UI.Notifications.ToastNotification]::new($xml)
                [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('{ToastAppId}').Show($toast)
            ";
            var res = await ProcessHelper.RunPowerShellAsync(ps, 15_000);
            return res.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> RegisterBackgroundNotifierTaskAsync(PeriodicUpdateCheckSettings s, Action<string>? log)
    {
        EnsureToastProtocolAndShortcutRegistered();
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
        {
            log?.Invoke(L.T("[تنبيه] إشعارات الخلفية متاحة عند التشغيل من ملف EXE فقط.", "[Notice] Background notifier requires running from the EXE."));
            return false;
        }

        string userSid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        if (string.IsNullOrEmpty(userSid)) return false;

        string start = DateTime.Now.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ss");
        string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{SecurityElement.Escape(App.AuthorName)} (WinMax)</Author>
    <Description>Lightweight periodic update check notifier for WinMax (Software &amp; Drivers/BIOS). Skips while gaming.</Description>
    <URI>{NotifierFullTaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    <TimeTrigger>
      <Repetition>
        <Interval>PT2H</Interval>
        <StopAtDurationEnd>false</StopAtDurationEnd>
      </Repetition>
      <StartBoundary>{start}</StartBoundary>
      <Enabled>true</Enabled>
    </TimeTrigger>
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
    <DisallowStartIfOnBatteries>{(s.SkipOnBattery ? "true" : "false")}</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <ExecutionTimeLimit>PT10M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>{NotifierCliArgument}</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe) ?? "")}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tmpXml = Path.Combine(Path.GetTempPath(), $"winmax_notify_{Guid.NewGuid():N}.xml");
        try
        {
            await File.WriteAllTextAsync(tmpXml, xml, Encoding.Unicode);
            var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Create /TN \"{NotifierFullTaskName}\" /XML \"{tmpXml}\" /F", 20_000);
            if (r.ExitCode == 0)
            {
                log?.Invoke(L.T("[تم] تم تفعيل خدمة الفحص الدوري وإشعارات ويندوز الخفيفة.", "[Done] Periodic update notifier task enabled."));
                return true;
            }
            log?.Invoke(L.T($"[خطأ] تعذّر إنشاء مهمة الفحص الدوري: {r.StdErr}", $"[Error] Failed to create notifier task: {r.StdErr}"));
            return false;
        }
        finally
        {
            try { if (File.Exists(tmpXml)) File.Delete(tmpXml); } catch { }
        }
    }

    public static async Task<bool> UnregisterBackgroundNotifierTaskAsync(Action<string>? log)
    {
        var r = await ProcessHelper.RunAsync("schtasks.exe", $"/Delete /TN \"{NotifierFullTaskName}\" /F", 15_000);
        log?.Invoke(L.T("[تم] تم إيقاف مهمة الفحص الدوري بالخلفية.", "[Done] Background update notifier removed."));
        return r.ExitCode == 0;
    }

    public static Task<ScheduledTaskStatus> GetNotifierTaskStatusAsync() =>
        PackageManagerService.QueryTaskStatusAsync(NotifierFullTaskName);

    public static async Task RunBackgroundCheckCliAsync(Action<string> log)
    {
        var settings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
        var pc = settings.PeriodicChecks ??= new PeriodicUpdateCheckSettings();

        // Skip silently while any watched game is running (zero gaming interference!)
        var watched = settings.RamBooster?.WatchedExecutables ?? new List<string>();
        if (watched.Count > 0)
        {
            var running = Process.GetProcesses()
                .Select(p => { try { return p.ProcessName + ".exe"; } catch { return ""; } finally { p.Dispose(); } })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (watched.Any(w => !string.Equals(w, "steam.exe", StringComparison.OrdinalIgnoreCase) && running.Contains(w)))
            {
                log("[Skip] Game running — deferring periodic update check.");
                return;
            }
        }

        int appUpdates = 0;
        int drvUpdates = 0;
        bool hasBios = false;
        bool changed = false;

        if (pc.SoftwareIntervalHours > 0 && IsCheckDue(pc.LastSoftwareCheckUtc, pc.SoftwareIntervalHours))
        {
            var ignoredApps = PackageManagerService.LoadLocalIgnoredIds();
            var apps = await PackageManagerService.ScanInstalledAndUpdatesAsync(log, saveLatestUbundle: true);
            appUpdates = apps.Count(a => a.HasUpdate && !a.IsPinnedOrIgnored && !ignoredApps.Contains(a.Id));
            pc.LastSoftwareCheckUtc = DateTime.UtcNow.ToString("O");
            changed = true;
        }

        if (pc.DriverIntervalHours > 0 && IsCheckDue(pc.LastDriverCheckUtc, pc.DriverIntervalHours))
        {
            var ignoredDrvs = settings.IgnoredDrivers ?? new List<IgnoredDriverEntry>();
            var drv = await DriverManagerService.ScanAllDriverSourcesAsync(log);
            var activeDrvs = drv.NewUpdates
                .Where(d => !d.IsMissingDevicePlaceholder &&
                            !ignoredDrvs.Any(ig =>
                                string.Equals(ig.Key, d.IgnoreKey, StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(ig.Version) || string.Equals(ig.Version, d.Version, StringComparison.OrdinalIgnoreCase))))
                .ToList();
            drvUpdates = activeDrvs.Count;
            hasBios = activeDrvs.Any(d => d.IsBiosOrFirmware);
            pc.LastDriverCheckUtc = DateTime.UtcNow.ToString("O");
            changed = true;
        }

        if (changed)
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, settings);

        if (pc.EnableWindowsToastNotifications && (appUpdates > 0 || drvUpdates > 0))
        {
            var parts = new List<string>();
            if (appUpdates > 0) parts.Add(L.T($"{appUpdates} تحديث برامج", $"{appUpdates} app update(s)"));
            if (drvUpdates > 0) parts.Add(L.T($"{drvUpdates} تعريف/BIOS", $"{drvUpdates} driver/BIOS update(s)"));
            string biosNote = hasBios ? L.T(" (يتضمن BIOS جديد!)", " (includes new BIOS!)") : "";
            string launchUri = appUpdates == 0 && drvUpdates > 0 ? "winmax://drivers" : "winmax://updates";
            await SendWindowsToastNotificationAsync(
                L.T("WinMax — تحديثات جديدة متوفرة!", "WinMax — Updates Available!"),
                string.Join(" • ", parts) + biosNote,
                launchUri,
                includeDriversButton: drvUpdates > 0 && appUpdates > 0);
        }
    }
}
