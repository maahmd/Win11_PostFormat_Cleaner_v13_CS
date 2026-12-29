using System.IO;
using System.Text;
using System.Text.Json;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class BackupAndProfileService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppSettings LoadSettings(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                var s = JsonSerializer.Deserialize<AppSettings>(sr.ReadToEnd(), JsonOpts);
                if (s != null)
                {
                    s.ScheduledCleanup ??= new ScheduledCleanupSettings();
                    s.ScheduledUpdates ??= new ScheduledUpdatesSettings();
                    s.RamBooster ??= new RamBoosterSettings();
                    s.RamBooster.WatchedExecutables ??= new List<string> { "steam.exe" };
                    s.CloudBackup ??= new CloudBackupSettings();
                    s.SeenFeatureIds ??= new List<string>();
                    s.AutoCheckedNewTweakIds ??= new List<string>();
                    s.HardwareOverlay ??= new HardwareOverlaySettings();
                    return s;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public static void SaveSettings(string path, AppSettings settings)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".settings_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOpts), new UTF8Encoding(false));
        }
    }

    public static async Task<bool> NewSafetyRestorePointAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ محاولة إنشاء نقطة استعادة للنظام...");
        var r = await ProcessHelper.RunPowerShellAsync(@"
            Enable-ComputerRestore -Drive ""$env:SystemDrive\"" -ErrorAction SilentlyContinue
            Checkpoint-Computer -Description 'Win11_PostFormat_Cleaner_v13' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop
        ", 60_000);

        if (r.ExitCode == 0)
        {
            log?.Invoke("[تم] تم إنشاء نقطة استعادة للنظام بنجاح.");
            return true;
        }
        log?.Invoke("[معلومة] تم تجاوز نقطة الاستعادة (قد تكون أُنشئت نقطة أخرى خلال آخر 24 ساعة أو الميزة معطّلة).");
        return false;
    }

    public static async Task<string> NewRegistrySnapshotBackupAsync(string backupRootDir, Action<string>? log)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string dir = Path.Combine(backupRootDir, $"Backup_{stamp}");
        Directory.CreateDirectory(dir);

        (string FileName, string Key)[] targets =
        {
            ("01_EdgeUpdate.reg",          @"HKLM\SOFTWARE\Microsoft\EdgeUpdate"),
            ("02_EdgeUpdatePolicy.reg",    @"HKLM\SOFTWARE\Policies\Microsoft\EdgeUpdate"),
            ("03_WidgetsDsh.reg",          @"HKLM\SOFTWARE\Policies\Microsoft\Dsh"),
            ("04_ExplorerAdvanced.reg",    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"),
            ("05_CopilotCU.reg",           @"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot"),
            ("06_CopilotLM.reg",           @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot"),
            ("07_OneDrivePolicy.reg",      @"HKLM\SOFTWARE\Policies\Microsoft\Windows\OneDrive"),
            ("08_WindowsAILM.reg",         @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI"),
            ("09_WindowsAICU.reg",         @"HKCU\Software\Policies\Microsoft\Windows\WindowsAI"),
            ("10_ContentDelivery.reg",     @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"),
            ("11_ExplorerPoliciesCU.reg",  @"HKCU\Software\Policies\Microsoft\Windows\Explorer"),
            ("12_WindowsUpdatePolicy.reg", @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate"),
            ("13_DeliveryOptPolicy.reg",   @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization"),
            ("14_PaintPolicies.reg",       @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint"),
            ("15_NotepadPolicies.reg",     @"HKLM\SOFTWARE\Policies\WindowsNotepad"),
            ("16_DeviceGuard_VBS.reg",     @"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard"),
            ("17_SystemPolicies_UAC.reg",  @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"),
            ("18_GraphicsDrivers_OLED.reg",@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers"),
            ("19_SessionManagerPower.reg", @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power"),
            ("20_ExplorerSerialize.reg",   @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize"),
            ("21_GameDVRPolicy.reg",       @"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR"),
            ("22_DirectXUserGpuPrefs.reg", @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences")
        };

        int exported = 0;
        foreach (var (fn, key) in targets)
        {
            string outFile = Path.Combine(dir, fn);
            var r = await ProcessHelper.RunAsync("reg.exe", $"export \"{key}\" \"{outFile}\" /y", 15_000);
            if (r.ExitCode == 0 && File.Exists(outFile)) exported++;
        }

        const string restoreBat =
            "@echo off\r\n" +
            "chcp 65001 >nul\r\n" +
            "net session >nul 2>&1\r\n" +
            "if %errorlevel% neq 0 (\r\n" +
            "    powershell -NoProfile -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"\r\n" +
            "    exit /b\r\n" +
            ")\r\n" +
            "for %%F in (\"%~dp0*.reg\") do (\r\n" +
            "    echo Restoring %%~nxF ...\r\n" +
            "    reg.exe import \"%%F\"\r\n" +
            ")\r\n" +
            "echo Done! Please restart Windows.\r\n" +
            "pause\r\n";

        await File.WriteAllTextAsync(Path.Combine(dir, "Restore_This_Backup.bat"), restoreBat, new UTF8Encoding(false));
        log?.Invoke($"[تم] تم حفظ نسخة احتياطية موسّعة للريجستري ({exported} مفتاحاً) في: Backups\\Backup_{stamp}");
        return dir;
    }

    public static async Task<bool> RestoreRegistryBackupFolderAsync(string folder, Action<string>? log)
    {
        if (!Directory.Exists(folder)) return false;
        var regs = Directory.GetFiles(folder, "*.reg");
        if (regs.Length == 0)
        {
            log?.Invoke("[تنبيه] لم يُعثر على ملفات .reg داخل المجلد المحدد.");
            return false;
        }
        int ok = 0;
        foreach (string reg in regs)
        {
            var r = await ProcessHelper.RunAsync("reg.exe", $"import \"{reg}\"", 20_000);
            if (r.ExitCode == 0) ok++;
        }
        log?.Invoke($"[تم] تمت استعادة {ok} من أصل {regs.Length} ملف ريجستري بنجاح.");
        return ok > 0;
    }

    public static void ExportProfile(string path, UserProfileModel profile)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(profile, JsonOpts), new UTF8Encoding(false));
    }

    public static UserProfileModel? ImportProfile(string path)
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<UserProfileModel>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
    }
}
