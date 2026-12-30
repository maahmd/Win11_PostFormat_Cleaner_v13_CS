using System.IO;
using System.Text;
using System.Windows;
using Win11Cleaner.Core;

namespace Win11Cleaner;

public partial class App : Application
{
    public const string AuthorName = "Mohamad Saad";
    public const string AuthorEmail = "maahmd@gmail.com";
    public const string RepoUrl = "https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS";

    public static string AppVersion { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var v = typeof(App).Assembly.GetName().Version;
        return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "17.0.1";
    }

    public static int? ParseInitialTabFromArgs(string[] args)
    {
        foreach (var raw in args)
        {
            string a = raw.Trim().ToLowerInvariant();
            if (a is "--open-updates" or "winmax://updates" or "winmax://updates/" || a.StartsWith("winmax://updates?"))
                return 4;
            if (a is "--open-drivers" or "winmax://drivers" or "winmax://drivers/" || a.StartsWith("winmax://drivers?"))
                return 5;
        }
        return null;
    }

    private static bool _crashHandlersAttached;

    private static void WriteCrashLog(Exception? ex, string source)
    {
        try
        {
            Directory.CreateDirectory(RuntimePaths.LogsDir);
            string path = Path.Combine(RuntimePaths.LogsDir, $"Crash_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            string text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] WinMax v{AppVersion} — {source}{Environment.NewLine}{ex}{Environment.NewLine}";
            File.WriteAllText(path, text, Encoding.UTF8);
        }
        catch { }
    }

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        RuntimePaths.EnsureInitialized();

        var args = e.Args;
        bool isSilent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("-Silent", StringComparison.OrdinalIgnoreCase));
        bool isDeepClean = args.Any(a => a.Equals("--deep-clean", StringComparison.OrdinalIgnoreCase) || a.Equals("-DeepCleanOnly", StringComparison.OrdinalIgnoreCase));
        bool isScheduledClean = args.Any(a => a.Equals(ScheduledCleanupService.CliArgument, StringComparison.OrdinalIgnoreCase));
        bool isScheduledUpdates = args.Any(a => a.Equals(PackageManagerService.UpdatesCliArgument, StringComparison.OrdinalIgnoreCase));
        bool isScheduledBackup = args.Any(a => a.Equals(CloudBackupService.BackupCliArgument, StringComparison.OrdinalIgnoreCase));
        bool isNotifyCheck = args.Any(a => a.Equals(PeriodicUpdateCheckService.NotifierCliArgument, StringComparison.OrdinalIgnoreCase));
        bool isRamWatcher = args.Any(a => a.Equals(RamOptimizerService.WatcherCliArgument, StringComparison.OrdinalIgnoreCase));

        var initSettings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
        bool isHeadless = isSilent || isDeepClean || isScheduledClean || isScheduledUpdates || isScheduledBackup || isNotifyCheck || isRamWatcher;
        L.SetLanguage(L.ResolveInitialLanguage(initSettings.Language), updateWpfResources: !isHeadless);

        if (!_crashHandlersAttached)
        {
            _crashHandlersAttached = true;
            AppDomain.CurrentDomain.UnhandledException += (_, argsEx) =>
                WriteCrashLog(argsEx.ExceptionObject as Exception, "AppDomain.UnhandledException");
            DispatcherUnhandledException += (_, argsEx) =>
            {
                WriteCrashLog(argsEx.Exception, "DispatcherUnhandledException");
                if (!isHeadless)
                {
                    MessageBox.Show(
                        L.T($"حدث خطأ غير متوقع في WinMax وتم حفظ التفاصيل في مجلد السجلات:\n\n{argsEx.Exception.Message}\n\n{RuntimePaths.LogsDir}",
                            $"An unexpected error occurred in WinMax. Details were saved to:\n\n{argsEx.Exception.Message}\n\n{RuntimePaths.LogsDir}"),
                        "WinMax — Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                argsEx.Handled = true;
                Shutdown(1);
            };
        }

        if (isRamWatcher)
        {
            await RamOptimizerService.RunRamWatcherDaemonAsync();
            Shutdown(0);
            return;
        }

        if (isHeadless)
        {
            string logFile = Path.Combine(RuntimePaths.LogsDir, $"CLI_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            void Log(string m) => File.AppendAllText(logFile, $"[{DateTime.Now:HH:mm:ss}] {m}{Environment.NewLine}", Encoding.UTF8);

            if (isNotifyCheck)
            {
                try
                {
                    await PeriodicUpdateCheckService.RunBackgroundCheckCliAsync(Log);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Log($"[Error] Periodic check failed: {ex.Message}");
                    Shutdown(1);
                }
                return;
            }

            if (isScheduledUpdates)
            {
                try
                {
                    var updSettings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath).ScheduledUpdates ?? new();
                    await PackageManagerService.RunScheduledUpdatesCliAsync(updSettings, Log);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Log($"[خطأ] فشل تحديث البرامج المجدول: {ex.Message}");
                    Shutdown(1);
                }
                return;
            }

            if (isScheduledBackup)
            {
                try
                {
                    await CloudBackupService.RunScheduledBackupCliAsync(Log);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Log($"[خطأ] فشل النسخ الاحتياطي المجدول: {ex.Message}");
                    Shutdown(1);
                }
                return;
            }

            if (isScheduledClean)
            {
                try
                {
                    var schedSettings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath).ScheduledCleanup ?? new();
                    await ScheduledCleanupService.RunScheduledCleanupAsync(schedSettings, Log);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Log($"[خطأ] فشل التنظيف المجدول: {ex.Message}");
                    Shutdown(1);
                }
                return;
            }

            if (isDeepClean)
            {
                await SystemTweaksService.InvokeDeepCleanupAsync(true, true, true, true, false, Log);
                Shutdown(0);
                return;
            }

            string profPath = RuntimePaths.DefaultProfilePath;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals("--profile", StringComparison.OrdinalIgnoreCase) || args[i].Equals("-ProfilePath", StringComparison.OrdinalIgnoreCase))
                    profPath = args[i + 1];
            }

            var prof = BackupAndProfileService.ImportProfile(profPath);
            if (prof == null) { Log($"[خطأ] تعذّر العثور على البروفايل: {profPath}"); Shutdown(1); return; }

            var settings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
            if (settings.CreateRegistryBackupBeforeApply) await BackupAndProfileService.NewRegistrySnapshotBackupAsync(RuntimePaths.BackupsDir, Log);
            if (settings.CreateRestorePointBeforeApply) await BackupAndProfileService.NewSafetyRestorePointAsync(Log);

            if (prof.Policies.CleanOldIfeo) EdgeAndPoliciesService.CleanOldIfeoHooks(Log);
            if (prof.Policies.RemoveEdge) await EdgeAndPoliciesService.UninstallEdgeCompletelyAsync(Log);
            if (prof.Policies.BlockEdge) EdgeAndPoliciesService.ApplyEdgeReinstallLock(Log);
            if (prof.Policies.RecallLock) await EdgeAndPoliciesService.ApplyRecallLockAsync(Log);
            if (prof.Policies.AISvcLock) await EdgeAndPoliciesService.ApplyAiSvcManualLockAsync(Log);
            if (prof.Policies.ClickToDoLock) EdgeAndPoliciesService.ApplyClickToDoLock(Log);
            if (prof.Policies.WidgetsLock) await EdgeAndPoliciesService.ApplyWidgetsRemovalAndLockAsync(Log);
            if (prof.Policies.CopilotLock) await EdgeAndPoliciesService.ApplyCopilotRemovalAndLockAsync(Log);
            if (prof.Policies.OneDriveLock) await EdgeAndPoliciesService.ApplyOneDriveRemovalAndLockAsync(Log);

            foreach (var appId in prof.RemoveAppxIds)
                await AppxScannerService.UninstallSingleAppxAsync(appId, appId, Log);

            bool isInsider = EdgeAndPoliciesService.TestWindowsInsiderEnrolled();
            foreach (var tid in prof.SystemTweaks)
                await SystemTweaksService.InvokeTweakAsync(tid, apply: true, isInsider, Log);

            await SystemTweaksService.RestartExplorerAsync(Log);
            Log("اكتمل التشغيل الصامت بنجاح.");
            Shutdown(0);
            return;
        }

        int? initialTab = ParseInitialTabFromArgs(args);
        PeriodicUpdateCheckService.EnsureToastProtocolAndShortcutRegistered();

        var win = new MainWindow(initialTab);
        MainWindow = win;
        win.Show();
    }
}
