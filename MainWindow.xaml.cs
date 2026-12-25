using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Win11Cleaner.Core;
using Win11Cleaner.Models;

namespace Win11Cleaner;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly AppSettings _settings;
    private readonly string _logFile;
    private readonly bool _isInsider;

    private readonly ObservableCollection<InstalledAppItem> _apps = new();
    private readonly ICollectionView _appsView;
    private readonly ObservableCollection<SystemTweakItem> _tweaks = new();
    private readonly ICollectionView _tweaksView;

    private UpdateCheckResult? _pendingUpdate;
    private Task? _startupLoadTask;
    private bool _isBusy;
    private bool _logExpanded = true;
    private bool _suppressDangerCheck;
    private bool _schedTaskExists;

    public MainWindow()
    {
        InitializeComponent();

        Title = $"منظّف ومتحكّم ويندوز 11 بعد الفرمتة — v{App.AppVersion} | {App.AuthorName}";
        mainTitleBar.Title = $"منظّف ومتحكّم ويندوز 11 بعد الفرمتة — الإصدار v{App.AppVersion} | {App.AuthorName}";
        txtSidebarVer.Text = $"v{App.AppVersion}  •  {(RuntimePaths.IsInstalledMode ? "مثبّت (Installed)" : "محمول (Portable)")}";

        _settings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
        _settings.ScheduledCleanup ??= new ScheduledCleanupSettings();
        _logFile = Path.Combine(RuntimePaths.LogsDir, $"Run_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        _isInsider = EdgeAndPoliciesService.TestWindowsInsiderEnrolled();

        _appsView = CollectionViewSource.GetDefaultView(_apps);
        _appsView.Filter = FilterAppPredicate;
        dgApps.ItemsSource = _appsView;

        _tweaksView = CollectionViewSource.GetDefaultView(_tweaks);
        _tweaksView.Filter = FilterTweakPredicate;
        dgTweaks.ItemsSource = _tweaksView;

        InitSchedulePickers();
        LoadSettingsIntoUi();
        ApplyTheme(_settings.Theme != "Light");
    }

    private void InitSchedulePickers()
    {
        cmbSchedDayOfWeek.Items.Clear();
        foreach (string d in ScheduledCleanupService.DayNamesAr)
            cmbSchedDayOfWeek.Items.Add(d);

        cmbSchedDayOfMonth.Items.Clear();
        for (int d = 1; d <= 28; d++)
            cmbSchedDayOfMonth.Items.Add(d.ToString());

        cmbSchedHour.Items.Clear();
        for (int h = 0; h < 24; h++)
            cmbSchedHour.Items.Add($"{h:00}");

        cmbSchedMinute.Items.Clear();
        for (int m = 0; m < 60; m++)
            cmbSchedMinute.Items.Add($"{m:00}");
    }

    private void LoadSettingsIntoUi()
    {
        txtGithubRepo.Text = _settings.GitHubRepo;
        txtGithubBranch.Text = _settings.GitHubBranch;
        chkAutoSyncDb.IsChecked = _settings.AutoSyncAppsDbOnStart;
        chkAutoCheckUpdate.IsChecked = _settings.AutoCheckUpdatesOnStart;
        chkAutoRestorePoint.IsChecked = _settings.CreateRestorePointBeforeApply;
        chkAutoRegBackup.IsChecked = _settings.CreateRegistryBackupBeforeApply;

        var sc = _settings.ScheduledCleanup ?? new ScheduledCleanupSettings();
        int freqIdx = sc.Frequency switch { "Daily" => 0, "Monthly" => 2, _ => 1 };
        cmbSchedFrequency.SelectedIndex = freqIdx;
        cmbSchedDayOfWeek.SelectedIndex = Math.Clamp(sc.DayOfWeek, 0, 6);
        cmbSchedDayOfMonth.SelectedIndex = Math.Clamp(sc.DayOfMonth - 1, 0, 27);
        cmbSchedHour.SelectedIndex = Math.Clamp(sc.Hour, 0, 23);
        cmbSchedMinute.SelectedIndex = Math.Clamp(sc.Minute, 0, 59);
        chkSchedRunMissed.IsChecked = sc.RunMissed;
        chkSchedOnBattery.IsChecked = sc.AllowOnBattery;

        if (sc.Enabled)
        {
            chkCleanTempWU.IsChecked = sc.CleanTempWu;
            chkCleanShaders.IsChecked = sc.CleanShaders;
            chkCleanDelivWer.IsChecked = sc.CleanDelivWer;
            chkFlushDns.IsChecked = sc.FlushDns;
            chkRunDism.IsChecked = sc.RunDism;
            chkRunSfc.IsChecked = sc.RunSfc;
        }
        UpdateScheduleDayPickerVisibility();
    }

    private void ApplyTheme(bool isDark)
    {
        ApplicationThemeManager.Apply(
            isDark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            Wpf.Ui.Controls.WindowBackdropType.Mica,
            true);

        static SolidColorBrush BrushOf(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        if (isDark)
        {
            Resources["BgNav"] = BrushOf("#88141519");
            Resources["BgCard"] = BrushOf("#B022242B");
            Resources["BgNavSelected"] = BrushOf("#CC282C37");
            Resources["BgHover"] = BrushOf("#99313542");
            Resources["BorderCard"] = BrushOf("#33FFFFFF");
            Resources["FgPrimary"] = BrushOf("#F3F5F9");
            Resources["FgSecondary"] = BrushOf("#A6AEBE");
            Resources["AccentSoft"] = BrushOf("#CC1D3254");
            Resources["WarningBg"] = BrushOf("#CC362C14");
            Resources["WarningFg"] = BrushOf("#FDE68A");

            Resources["RowOkBg"] = BrushOf("#142C1F");
            Resources["RowOkFg"] = BrushOf("#B4F5CC");
            Resources["RowWarnBg"] = BrushOf("#342A14");
            Resources["RowWarnFg"] = BrushOf("#FDE68A");
            Resources["RowDangerBg"] = BrushOf("#3A1818");
            Resources["RowDangerFg"] = BrushOf("#FCA5A5");
            Resources["RowUnknownBg"] = BrushOf("#162940");
            Resources["RowUnknownFg"] = BrushOf("#BAE6FD");
        }
        else
        {
            Resources["BgNav"] = BrushOf("#99EAECEF");
            Resources["BgCard"] = BrushOf("#E6FFFFFF");
            Resources["BgNavSelected"] = BrushOf("#CCDCE6F5");
            Resources["BgHover"] = BrushOf("#99E2E8F0");
            Resources["BorderCard"] = BrushOf("#28000000");
            Resources["FgPrimary"] = BrushOf("#111827");
            Resources["FgSecondary"] = BrushOf("#4B5563");
            Resources["AccentSoft"] = BrushOf("#E8EFFD");
            Resources["WarningBg"] = BrushOf("#FEF3C7");
            Resources["WarningFg"] = BrushOf("#92400E");

            Resources["RowOkBg"] = BrushOf("#DCFCE7");
            Resources["RowOkFg"] = BrushOf("#14532D");
            Resources["RowWarnBg"] = BrushOf("#FEF3C7");
            Resources["RowWarnFg"] = BrushOf("#78350F");
            Resources["RowDangerBg"] = BrushOf("#FEE2E2");
            Resources["RowDangerFg"] = BrushOf("#7F1D1D");
            Resources["RowUnknownBg"] = BrushOf("#E0F2FE");
            Resources["RowUnknownFg"] = BrushOf("#0C4A6E");
        }
        _settings.Theme = isDark ? "Dark" : "Light";
    }

    private void AppendLog(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        try { File.AppendAllText(_logFile, line + Environment.NewLine, Encoding.UTF8); } catch { }
        Dispatcher.InvokeAsync(() =>
        {
            txtLog.AppendText(line + Environment.NewLine);
            txtLog.ScrollToEnd();
        });
    }

    private void SetProgress(double val, double max, string? status = null, bool indeterminate = false)
    {
        Dispatcher.InvokeAsync(() =>
        {
            pbMain.IsIndeterminate = indeterminate;
            if (!indeterminate)
            {
                pbMain.Maximum = Math.Max(1, max);
                pbMain.Value = Math.Min(val, pbMain.Maximum);
            }
            if (!string.IsNullOrEmpty(status)) txtAsyncStatus.Text = status;
        });
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _isBusy = busy;
        FrameworkElement[] buttons =
        {
            btnApplyPoliciesOnly, btnCheckDrift, btnRepairDrift,
            btnRescanApps, btnUninstallAppsOnly,
            btnDetectTweaks, btnApplyTweaksOnly, btnUndoSelectedTweaks, btnRestartExplorer,
            btnRunDeepCleanup, btnHealthSnapshot, btnSleepStudyReport, btnSchedSave,
            btnCheckUpdatesNow, btnApplySelfUpdate, btnCreateBackupNow, btnRestoreBackup,
            btnRunEverythingAll, btnLaunchOrInstallUniGetUI, btnQuickUniGetHeader
        };
        foreach (var b in buttons) b.IsEnabled = !busy;
        btnSchedRunNow.IsEnabled = !busy && _schedTaskExists;
        btnSchedRemove.IsEnabled = !busy && _schedTaskExists;

        var conv = new BrushConverter();
        if (busy)
        {
            dotStatus.Fill = (SolidColorBrush)conv.ConvertFromString("#F59E0B")!;
            pbMain.IsIndeterminate = true;
            if (!string.IsNullOrEmpty(status)) txtAsyncStatus.Text = status;
        }
        else
        {
            dotStatus.Fill = (SolidColorBrush)conv.ConvertFromString("#1F8A5B")!;
            pbMain.IsIndeterminate = false;
            pbMain.Value = 0;
            txtAsyncStatus.Text = status ?? "جاهز — تطبيق C# أصلي غير متزامن (Async/Await)";
        }
    }

    private async Task RunBusyAsync(string title, Func<Task> work)
    {
        if (_isBusy)
        {
            AppendLog("[تنبيه] توجد عملية أخرى قيد التنفيذ حالياً، انتظر لحظة حتى تكتمل.");
            return;
        }
        SetBusy(true, title);
        try
        {
            if (_startupLoadTask is { IsCompleted: false })
            {
                SetProgress(0, 1, "انتظار اكتمال الفحص الأولي السريع...", indeterminate: true);
                try { await _startupLoadTask; } catch { }
                SetProgress(0, 1, title, indeterminate: true);
            }
            await work();
            SetBusy(false);
        }
        catch (Exception ex)
        {
            AppendLog($"[خطأ] {ex.Message}");
            SetBusy(false, "انتهت العملية مع تنبيه (راجع السجل)");
        }
    }

    // ==================== STARTUP ====================
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        AppendLog($"مرحباً بك في منظّف ومتحكّم ويندوز 11 الشامل v{App.AppVersion} — تطوير {App.AuthorName} ({App.AuthorEmail}).");
        AppendLog($"[الوضع] {(RuntimePaths.IsInstalledMode ? "نسخة مثبّتة على النظام" : "نسخة محمولة (Portable)")} | مجلد البيانات والنسخ: {RuntimePaths.BaseDir}");
        if (_isInsider)
        {
            brdInsiderPill.Visibility = Visibility.Visible;
            AppendLog("[حماية Insider] تم اكتشاف اشتراك Windows Insider — تم تفعيل الحماية التلقائية لمنع تعطيل Telemetry.");
        }

        pbMain.IsIndeterminate = true;
        txtAsyncStatus.Text = "جارٍ تحميل القوائم في الخلفية...";

        _startupLoadTask = RunInitialScanAsync();
        await _startupLoadTask;

        if (_settings.AutoCheckUpdatesOnStart || _settings.AutoSyncAppsDbOnStart)
        {
            _ = CheckUpdatesSilentlyAsync();
        }
    }

    private async Task RunInitialScanAsync()
    {
        try
        {
            var healthAndDriftTask = Task.Run(() =>
            {
                var snap = SystemTweaksService.GetSystemHealthSnapshot();
                var drift = EdgeAndPoliciesService.GetPolicyDriftStatus();
                return (snap, drift);
            });

            var tweaksTask = Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(selectDefaults: true));
            var appsTask = Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog));
            var schedTask = Task.Run(ScheduledCleanupService.GetStatusAsync);

            var (snap, drift) = await healthAndDriftTask;
            UpdateHealthCards(snap);
            PopulateDrift(drift);

            var tweaks = await tweaksTask;
            PopulateTweaks(tweaks);

            var scan = await appsTask;
            PopulateApps(scan, autoSelectSafe: true);

            ApplyScheduledTaskStatus(await schedTask);

            AppendLog("[جاهز] اكتمل الفحص المحلي السريع بنجاح.");
        }
        catch (Exception ex)
        {
            AppendLog($"[تنبيه] {ex.Message}");
        }
        finally
        {
            if (!_isBusy)
            {
                pbMain.IsIndeterminate = false;
                pbMain.Value = 0;
                txtAsyncStatus.Text = "جاهز — تطبيق C# أصلي غير متزامن (Async/Await)";
            }
        }
    }

    private async Task CheckUpdatesSilentlyAsync()
    {
        try
        {
            var upd = await UpdaterService.CheckUpdatesAsync(
                App.AppVersion, _settings.GitHubRepo, _settings.GitHubBranch,
                _settings.AutoSyncAppsDbOnStart, RuntimePaths.AppsDbPath, AppendLog);

            if (upd.DbUpdated && !_isBusy)
            {
                var rescan = await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog));
                if (!_isBusy)
                    PopulateApps(rescan, autoSelectSafe: false);
            }
            ShowUpdateBannerIfAvailable(upd);
        }
        catch { }
    }

    // ==================== NAVIGATION & SHELL ====================
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (pagePolicies == null) return;
        pagePolicies.Visibility = navPolicies.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageApps.Visibility = navApps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageTweaks.Visibility = navTweaks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageCleanup.Visibility = navCleanup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageProfile.Visibility = navProfile.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme(_settings.Theme != "Dark");
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
    {
        _logExpanded = !_logExpanded;
        rowLogArea.Height = new GridLength(_logExpanded ? 125 : 0);
        txtLog.Visibility = _logExpanded ? Visibility.Visible : Visibility.Collapsed;
        btnToggleLog.Content = _logExpanded ? "إخفاء السجل" : "إظهار السجل";
    }

    private async void BtnUniGet_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ فتح أو تثبيت UniGetUI...", async () =>
        {
            string st = await Task.Run(() => SystemTweaksService.LaunchOrInstallUniGetUiAsync(AppendLog));
            if (st == "INSTALLED")
                System.Windows.MessageBox.Show("تم تثبيت UniGetUI بنجاح! افتح تبويب Package Bundles لاستعادة ملف حزمك (.ubundle).", "UniGetUI جاهز", MessageBoxButton.OK, MessageBoxImage.Information);
            else if (st == "FAILED")
                System.Windows.MessageBox.Show("تعذّر تثبيت UniGetUI تلقائياً. يمكنك تنزيله مباشرة من github.com/marticliment/UniGetUI", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    // ==================== AUTHOR & QUICK DIAGNOSTIC SHORTCUTS ====================
    private void CopyAuthorEmailToClipboard()
    {
        Clipboard.SetText(App.AuthorEmail);
        AppendLog($"[تم النسخ] تم نسخ بريد المطوّر ({App.AuthorName}): {App.AuthorEmail}");
    }

    private void TxtAuthorEmail_Click(object sender, MouseButtonEventArgs e) => CopyAuthorEmailToClipboard();
    private void BtnCopyAuthorEmail_Click(object sender, RoutedEventArgs e) => CopyAuthorEmailToClipboard();
    private void BtnMailAuthor_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached($"mailto:{App.AuthorEmail}");
    private void BtnOpenGithubRepo_Click(object sender, RoutedEventArgs e)
    {
        string repo = txtGithubRepo.Text.Trim();
        string url = string.IsNullOrWhiteSpace(repo) ? App.RepoUrl : $"https://github.com/{repo}";
        ProcessHelper.LaunchDetached(url);
    }

    private void BtnOpenDeviceManager_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached("devmgmt.msc");
    private void BtnOpenStartupApps_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached("ms-settings:startupapps");
    private void BtnOpenWindowsUpdate_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached("ms-settings:windowsupdate");
    private void BtnOpenPowerCpl_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached("powercfg.cpl");
    private void BtnOpenLogsFolder_Click(object sender, RoutedEventArgs e) => ProcessHelper.LaunchDetached("explorer.exe", $"\"{RuntimePaths.LogsDir}\"");

    // ==================== UI POPULATION HELPERS ====================
    private void UpdateHealthCards(SystemHealthSnapshot snap)
    {
        txtCardRam.Text = $"{snap.UsedRamGB} / {snap.TotalRamGB} GB";
        txtCardRamPct.Text = $"النسبة المستهلكة: {snap.RamPercent}%";
        txtCardProcs.Text = snap.Processes.ToString();
        txtCardAiSvc.Text = snap.WSAIFabric;
        txtCardCFree.Text = $"{snap.CFreeGB} GB";
        txtRamMiniHeader.Text = $"الرام: {snap.UsedRamGB} GB ({snap.RamPercent}%)  |  عمليات: {snap.Processes}";
    }

    private void PopulateDrift(List<DriftItem> list)
    {
        dgDrift.ItemsSource = list;
        int drifted = list.Count(x => x.StatusCode == "DRIFT");
        AppendLog(drifted > 0
            ? $"[فحص الأقفال] تم رصد {drifted} بند/قفل مكسور أو غير مفعّل."
            : "[فحص الأقفال] ممتاز! جميع الأقفال الـ 12 سليمة وEdge محذوف.");
    }

    private void PopulateApps(AppScanResult scan, bool autoSelectSafe)
    {
        txtDbVersionHeader.Text = $"قاعدة التطبيقات: {scan.DbVersion}";
        var prev = new HashSet<string>(_apps.Where(a => a.Selected).Select(a => a.Name), StringComparer.OrdinalIgnoreCase);

        _suppressDangerCheck = true;
        _apps.Clear();
        foreach (var a in scan.Apps)
        {
            a.Selected = autoSelectSafe ? (a.RiskCode == "SAFE" && !a.NonRemovable) : prev.Contains(a.Name);
            a.PropertyChanged += AppItem_PropertyChanged;
            _apps.Add(a);
        }
        _suppressDangerCheck = false;
        _appsView.Refresh();
        UpdateAppsStats();
        AppendLog($"[تم] تم رصد {scan.Apps.Count} حزمة تطبيق على الجهاز.");
    }

    private void AppItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressDangerCheck || e.PropertyName != nameof(InstalledAppItem.Selected)) return;
        if (sender is InstalledAppItem item && item.Selected && item.RiskCode == "DANGER")
        {
            var ans = System.Windows.MessageBox.Show(
                $"تحذير خطير: التطبيق «{item.Friendly}» مصنّف [خطر]!\nالسبب: {item.Note}\n\nحذفه قد يعطّل المتجر أو أمن ويندوز أو الألعاب. هل أنت متأكد من تحديده؟",
                "تحذير خطورة عالية", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ans != MessageBoxResult.Yes)
            {
                _suppressDangerCheck = true;
                item.Selected = false;
                _suppressDangerCheck = false;
            }
        }
        UpdateAppsStats();
    }

    private void UpdateAppsStats()
    {
        int tot = _apps.Count;
        int safe = _apps.Count(a => a.RiskCode == "SAFE");
        int caut = _apps.Count(a => a.RiskCode == "CAUTION");
        int dang = _apps.Count(a => a.RiskCode == "DANGER");
        int unk = _apps.Count(a => a.RiskCode == "UNKNOWN");
        int sel = _apps.Count(a => a.Selected);
        txtAppsStats.Text = $"الإجمالي: {tot}  |  آمن: {safe}  |  حذر: {caut}  |  خطر: {dang}  |  غير معروف: {unk}  |  المحدد للحذف: {sel}";
    }

    private bool FilterAppPredicate(object obj)
    {
        if (obj is not InstalledAppItem a) return false;
        int idx = cmbAppFilter?.SelectedIndex ?? 0;
        bool catOk = idx switch
        {
            0 => !a.IsFramework && !(a.NonRemovable && a.RiskCode == "DANGER"),
            1 => a.RiskCode == "SAFE",
            2 => a.RiskCode is "SAFE" or "CAUTION",
            3 => a.RiskCode == "DANGER",
            4 => a.RiskCode == "UNKNOWN",
            _ => true
        };
        if (!catOk) return false;

        string q = txtAppSearch?.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(q)) return true;
        return a.Friendly.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               a.Note.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               a.RiskAr.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void PopulateTweaks(List<SystemTweakItem> list)
    {
        _tweaks.Clear();
        foreach (var t in list) _tweaks.Add(t);
        _tweaksView.Refresh();
        int applied = _tweaks.Count(t => t.IsApplied);
        txtTweaksStats.Text = $"المطبّق حالياً على جهازك: {applied} من أصل {_tweaks.Count} تعديلاً (25 موصى به + 4 اختياري).";
    }

    private bool FilterTweakPredicate(object obj)
    {
        if (obj is not SystemTweakItem t) return false;
        string q = txtTweakSearch?.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(q)) return true;
        return t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               t.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               t.Note.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               t.StatusText.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void ShowUpdateBannerIfAvailable(UpdateCheckResult upd)
    {
        if (!upd.HasAppUpdate) return;
        _pendingUpdate = upd;
        string notes = (upd.Changelog ?? "").Replace("**", "").Split('\n')[0].Trim();
        if (notes.Length > 70) notes = notes[..70] + "...";
        txtUpdateBannerMsg.Text = string.IsNullOrEmpty(notes)
            ? $"يتوفر إصدار جديد: v{upd.RemoteVersion} (الحالي: v{App.AppVersion})"
            : $"يتوفر إصدار جديد: v{upd.RemoteVersion} (الحالي: v{App.AppVersion}) — {notes}";
        brdUpdateBanner.Visibility = Visibility.Visible;
    }

    private async Task RunSafetyNetAsync()
    {
        if (chkAutoRegBackup.IsChecked == true)
            await BackupAndProfileService.NewRegistrySnapshotBackupAsync(RuntimePaths.BackupsDir, AppendLog);
        if (chkAutoRestorePoint.IsChecked == true)
            await BackupAndProfileService.NewSafetyRestorePointAsync(AppendLog);
    }

    // ==================== PAGE 0: POLICIES ====================
    private async void BtnCheckDrift_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ فحص حالة الأقفال الـ 12...", async () =>
        {
            var drift = await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus);
            PopulateDrift(drift);
        });
    }

    private async void BtnRepairDrift_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show("سيتم إصلاح الأقفال المكسورة فقط وإزالة Edge إن عاد بعد التحديث. متابعة؟", "إصلاح التراجع", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync("جارٍ إصلاح الأقفال المكسورة...", async () =>
        {
            await RunSafetyNetAsync();
            int fixedCnt = await Task.Run(() => EdgeAndPoliciesService.RepairDriftedPoliciesAsync(AppendLog));
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            System.Windows.MessageBox.Show($"انتهى فحص وإصلاح الأقفال ({fixedCnt} إجراءات).", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private List<string> CollectSelectedPolicySteps()
    {
        var steps = new List<string>();
        if (chkCleanOldIfeo.IsChecked == true) steps.Add("CleanOldIfeo");
        if (chkRemoveEdge.IsChecked == true) steps.Add("RemoveEdge");
        if (chkBlockEdge.IsChecked == true) steps.Add("BlockEdge");
        if (chkRecallLock.IsChecked == true) steps.Add("RecallLock");
        if (chkAISvcLock.IsChecked == true) steps.Add("AISvcLock");
        if (chkClickToDoLock.IsChecked == true) steps.Add("ClickToDoLock");
        if (chkWidgetsLock.IsChecked == true) steps.Add("WidgetsLock");
        if (chkCopilotLock.IsChecked == true) steps.Add("CopilotLock");
        if (chkOneDriveLock.IsChecked == true) steps.Add("OneDriveLock");
        return steps;
    }

    private async Task ExecutePolicyStepAsync(string step)
    {
        switch (step)
        {
            case "CleanOldIfeo": EdgeAndPoliciesService.CleanOldIfeoHooks(AppendLog); break;
            case "RemoveEdge": await EdgeAndPoliciesService.UninstallEdgeCompletelyAsync(AppendLog); break;
            case "BlockEdge": EdgeAndPoliciesService.ApplyEdgeReinstallLock(AppendLog); break;
            case "RecallLock": await EdgeAndPoliciesService.ApplyRecallLockAsync(AppendLog); break;
            case "AISvcLock": await EdgeAndPoliciesService.ApplyAiSvcManualLockAsync(AppendLog); break;
            case "ClickToDoLock": EdgeAndPoliciesService.ApplyClickToDoLock(AppendLog); break;
            case "WidgetsLock": await EdgeAndPoliciesService.ApplyWidgetsRemovalAndLockAsync(AppendLog); break;
            case "CopilotLock": await EdgeAndPoliciesService.ApplyCopilotRemovalAndLockAsync(AppendLog); break;
            case "OneDriveLock": await EdgeAndPoliciesService.ApplyOneDriveRemovalAndLockAsync(AppendLog); break;
        }
    }

    private async void BtnApplyPoliciesOnly_Click(object sender, RoutedEventArgs e)
    {
        var steps = CollectSelectedPolicySteps();
        if (steps.Count == 0) return;
        if (System.Windows.MessageBox.Show($"تطبيق {steps.Count} قفل وإجراء محدد (مع حماية WebView2)؟", "تأكيد التنفيذ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync("جارٍ تطبيق الأقفال وحذف Edge...", async () =>
        {
            await RunSafetyNetAsync();
            for (int i = 0; i < steps.Count; i++)
            {
                SetProgress(i + 1, steps.Count, $"تنفيذ ({i + 1}/{steps.Count}): {steps[i]}");
                await Task.Run(() => ExecutePolicyStepAsync(steps[i]));
            }
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            System.Windows.MessageBox.Show("تم تطبيق الأقفال بنجاح! يُنصح بإعادة التشغيل مرة واحدة.", "اكتمل", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ==================== PAGE 1: APPS ====================
    private void AppFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_appsView == null) return;
        _appsView.Refresh();
        UpdateAppsStats();
    }

    private async void BtnRescanApps_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ إعادة فحص التطبيقات المثبّتة...", async () =>
        {
            var scan = await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog));
            PopulateApps(scan, autoSelectSafe: false);
        });
    }

    private void BtnSelectAllSafe_Click(object sender, RoutedEventArgs e)
    {
        _suppressDangerCheck = true;
        foreach (var a in _apps) a.Selected = a.RiskCode == "SAFE" && !a.NonRemovable;
        _suppressDangerCheck = false;
        UpdateAppsStats();
    }

    private void BtnClearApps_Click(object sender, RoutedEventArgs e)
    {
        _suppressDangerCheck = true;
        foreach (var a in _apps) a.Selected = false;
        _suppressDangerCheck = false;
        UpdateAppsStats();
    }

    private async void BtnUninstallAppsOnly_Click(object sender, RoutedEventArgs e)
    {
        var targets = _apps.Where(a => a.Selected).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show("لم يتم تحديد أي تطبيق للحذف.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        int dang = targets.Count(a => a.RiskCode == "DANGER");
        string extra = dang > 0 ? $"\n!!! تنبيه: يوجد {dang} تطبيق(ات) مصنّفة [خطر] !!!" : "";
        if (System.Windows.MessageBox.Show($"هل تريد حذف {targets.Count} تطبيق(ات) محددة؟{extra}", "تأكيد الحذف", MessageBoxButton.YesNo, dang > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync("جارٍ حذف التطبيقات المحددة...", async () =>
        {
            await RunSafetyNetAsync();
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                SetProgress(i + 1, targets.Count, $"حذف ({i + 1}/{targets.Count}): {t.Friendly}");
                await Task.Run(() => AppxScannerService.UninstallSingleAppxAsync(t.Name, $"{t.Friendly} [{t.RiskAr}]", AppendLog));
            }
            SetProgress(0, 1, "إعادة فحص القائمة بعد الحذف...", indeterminate: true);
            PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            System.Windows.MessageBox.Show("انتهى حذف التطبيقات وتحديث القائمة بنجاح!", "اكتمل", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ==================== PAGE 2: TWEAKS ====================
    private void TweakFilter_Changed(object sender, RoutedEventArgs e) => _tweaksView?.Refresh();

    private async void BtnDetectTweaks_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ فحص التعديلات المطبّقة...", async () =>
        {
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            var list = await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev));
            PopulateTweaks(list);
        });
    }

    private void BtnSelectRecommendedTweaks_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tweaks) t.Selected = t.IsDefault;
        AppendLog("[تم] تم تحديد التعديلات الـ 25 الموصى بها حسب بروفايلك.");
    }

    private async void BtnRestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ إعادة تشغيل Explorer...", () => Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog)));
    }

    private async void BtnApplyTweaksOnly_Click(object sender, RoutedEventArgs e) => await RunTweaksBatchAsync(apply: true);
    private async void BtnUndoSelectedTweaks_Click(object sender, RoutedEventArgs e) => await RunTweaksBatchAsync(apply: false);

    private async Task RunTweaksBatchAsync(bool apply)
    {
        var sel = _tweaks.Where(t => t.Selected).ToList();
        if (sel.Count == 0)
        {
            System.Windows.MessageBox.Show("حدّد تعديلاً واحداً على الأقل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string msg = apply ? $"تطبيق {sel.Count} تعديل تحكم على النظام؟" : $"التراجع وإعادة الإعداد الافتراضي لويندوز لـ {sel.Count} تعديل(ات)؟";
        if (System.Windows.MessageBox.Show(msg, apply ? "تأكيد التطبيق" : "تأكيد التراجع", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(apply ? "جارٍ تطبيق التعديلات..." : "جارٍ التراجع عن التعديلات...", async () =>
        {
            if (apply) await RunSafetyNetAsync();
            for (int i = 0; i < sel.Count; i++)
            {
                SetProgress(i + 1, sel.Count, $"{(apply ? "تطبيق" : "تراجع")} ({i + 1}/{sel.Count}): {sel[i].Id}");
                await Task.Run(() => SystemTweaksService.InvokeTweakAsync(sel[i].Id, apply, _isInsider, AppendLog));
            }
            await Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog));
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));
            System.Windows.MessageBox.Show(apply ? "تم تطبيق التعديلات وإعادة تشغيل Explorer بنجاح!" : "تم التراجع عن التعديلات المحددة بنجاح!", "اكتمل", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ==================== PAGE 3: CLEANUP & DIAGNOSTICS ====================
    private async void BtnHealthSnapshot_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ تحديث لقطة الأداء...", async () =>
        {
            var snap = await Task.Run(SystemTweaksService.GetSystemHealthSnapshot);
            UpdateHealthCards(snap);
            AppendLog($"[لقطة الأداء] الرام: {snap.UsedRamGB}/{snap.TotalRamGB} GB ({snap.RamPercent}%) | العمليات: {snap.Processes} | WSAIFabricSvc: {snap.WSAIFabric} | الحر على C: {snap.CFreeGB} GB");
        });
    }

    private async void BtnSleepStudy_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ توليد تقرير السكون المحلي (SleepStudy)...", () =>
            Task.Run(() => SystemTweaksService.GenerateSleepStudyReportAsync(RuntimePaths.LogsDir, AppendLog)));
    }

    private async void BtnRunDeepCleanup_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show("بدء التنظيف العميق للملفات المؤقتة والكاش المحدد؟", "تأكيد التنظيف", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        bool tWu = chkCleanTempWU.IsChecked == true;
        bool sh = chkCleanShaders.IsChecked == true;
        bool dw = chkCleanDelivWer.IsChecked == true;
        bool dns = chkFlushDns.IsChecked == true;
        bool dism = chkRunDism.IsChecked == true;
        bool sfc = chkRunSfc.IsChecked == true;

        await RunBusyAsync("جارٍ تنفيذ التنظيف العميق...", async () =>
        {
            var before = await Task.Run(SystemTweaksService.GetSystemHealthSnapshot);
            double freed = await Task.Run(() => SystemTweaksService.InvokeDeepCleanupAsync(tWu, sh, dw, dns, dism, AppendLog, sfc));
            var after = await Task.Run(SystemTweaksService.GetSystemHealthSnapshot);
            UpdateHealthCards(after);
            string? rep = SystemTweaksService.SaveHealthComparisonReport(RuntimePaths.LogsDir, before, after, "التنظيف العميق");
            if (rep != null) AppendLog($"[تقرير] تم حفظ تقرير المقارنة في: {rep}");
            System.Windows.MessageBox.Show($"اكتمل التنظيف العميق بنجاح! تم تحرير {freed} MB من الملفات المؤقتة والكاش.", "تم التنظيف", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ==================== SCHEDULED AUTO-CLEANUP (TASK SCHEDULER) ====================
    private string GetSelectedFrequency()
    {
        if (cmbSchedFrequency.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            return tag;
        return cmbSchedFrequency.SelectedIndex switch { 0 => "Daily", 2 => "Monthly", _ => "Weekly" };
    }

    private void UpdateScheduleDayPickerVisibility()
    {
        if (lblSchedDay == null || cmbSchedDayOfWeek == null || cmbSchedDayOfMonth == null) return;
        string freq = GetSelectedFrequency();
        if (freq == "Daily")
        {
            lblSchedDay.Visibility = Visibility.Collapsed;
            cmbSchedDayOfWeek.Visibility = Visibility.Collapsed;
            cmbSchedDayOfMonth.Visibility = Visibility.Collapsed;
        }
        else if (freq == "Monthly")
        {
            lblSchedDay.Text = "يوم الشهر:";
            lblSchedDay.Visibility = Visibility.Visible;
            cmbSchedDayOfWeek.Visibility = Visibility.Collapsed;
            cmbSchedDayOfMonth.Visibility = Visibility.Visible;
        }
        else
        {
            lblSchedDay.Text = "اليوم:";
            lblSchedDay.Visibility = Visibility.Visible;
            cmbSchedDayOfWeek.Visibility = Visibility.Visible;
            cmbSchedDayOfMonth.Visibility = Visibility.Collapsed;
        }
    }

    private void CmbSchedFrequency_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateScheduleDayPickerVisibility();

    private ScheduledCleanupSettings ReadScheduleFromUi()
    {
        var sc = _settings.ScheduledCleanup ?? new ScheduledCleanupSettings();
        sc.Frequency = GetSelectedFrequency();
        sc.DayOfWeek = Math.Clamp(cmbSchedDayOfWeek.SelectedIndex >= 0 ? cmbSchedDayOfWeek.SelectedIndex : 5, 0, 6);
        sc.DayOfMonth = Math.Clamp(cmbSchedDayOfMonth.SelectedIndex >= 0 ? cmbSchedDayOfMonth.SelectedIndex + 1 : 1, 1, 28);
        sc.Hour = Math.Clamp(cmbSchedHour.SelectedIndex >= 0 ? cmbSchedHour.SelectedIndex : 10, 0, 23);
        sc.Minute = Math.Clamp(cmbSchedMinute.SelectedIndex >= 0 ? cmbSchedMinute.SelectedIndex : 0, 0, 59);
        sc.RunMissed = chkSchedRunMissed.IsChecked == true;
        sc.AllowOnBattery = chkSchedOnBattery.IsChecked == true;

        sc.CleanTempWu = chkCleanTempWU.IsChecked == true;
        sc.CleanShaders = chkCleanShaders.IsChecked == true;
        sc.CleanDelivWer = chkCleanDelivWer.IsChecked == true;
        sc.FlushDns = chkFlushDns.IsChecked == true;
        sc.RunDism = chkRunDism.IsChecked == true;
        sc.RunSfc = chkRunSfc.IsChecked == true;
        _settings.ScheduledCleanup = sc;
        return sc;
    }

    private void ApplyScheduledTaskStatus(ScheduledTaskStatus st)
    {
        Dispatcher.Invoke(() =>
        {
            _schedTaskExists = st.Exists;
            btnSchedRunNow.IsEnabled = !_isBusy && st.Exists;
            btnSchedRemove.IsEnabled = !_isBusy && st.Exists;

            if (!st.Exists)
            {
                txtSchedStatus.Text = "الحالة: غير مفعّل حالياً — اختر التكرار والوقت وخيارات التنظيف بالأعلى ثم اضغط «حفظ وتفعيل الجدولة».";
                return;
            }

            var sb = new StringBuilder();
            sb.Append($"الحالة: {ScheduledCleanupService.DescribeState(st.State)}");
            sb.Append($"  |  الموعد المحفوظ: {ScheduledCleanupService.DescribeSchedule(_settings.ScheduledCleanup)}");
            if (!string.IsNullOrWhiteSpace(st.NextRun))
                sb.Append($"\nالتشغيل القادم: {st.NextRun}");
            if (!string.IsNullOrWhiteSpace(st.LastRun))
            {
                string resAr = ScheduledCleanupService.DescribeLastResult(st.LastResult);
                sb.Append($"  |  آخر تشغيل: {st.LastRun}{(string.IsNullOrEmpty(resAr) ? "" : $" ({resAr})")}");
            }

            string? currentExe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(currentExe) &&
                !string.IsNullOrWhiteSpace(st.ExecutablePath) &&
                !string.Equals(st.ExecutablePath, currentExe, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("\n[تنبيه] يبدو أنك نقلت ملف البرنامج لمجلد آخر — اضغط «حفظ وتفعيل الجدولة» لتحديث المسار في Task Scheduler.");
            }

            txtSchedStatus.Text = sb.ToString();
        });
    }

    private async void BtnSchedSave_Click(object sender, RoutedEventArgs e)
    {
        var sc = ReadScheduleFromUi();
        if (!sc.CleanTempWu && !sc.CleanShaders && !sc.CleanDelivWer && !sc.FlushDns && !sc.RunDism && !sc.RunSfc)
        {
            System.Windows.MessageBox.Show("يرجى تفعيل خيار تنظيف واحد على الأقل بالأعلى قبل حفظ الجدولة.", "لا توجد خيارات محددة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await RunBusyAsync("جارٍ حفظ وتفعيل مهمة التنظيف التلقائي المجدول...", async () =>
        {
            sc.Enabled = true;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            bool ok = await Task.Run(() => ScheduledCleanupService.RegisterAsync(sc, AppendLog));
            if (!ok)
            {
                sc.Enabled = false;
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            }
            var st = await Task.Run(ScheduledCleanupService.GetStatusAsync);
            ApplyScheduledTaskStatus(st);

            if (ok)
                System.Windows.MessageBox.Show(
                    $"تم تفعيل التنظيف التلقائي المجدول بنجاح!\n\nالموعد: {ScheduledCleanupService.DescribeSchedule(sc)}" +
                    (string.IsNullOrWhiteSpace(st.NextRun) ? "" : $"\nالتشغيل القادم: {st.NextRun}") +
                    "\n\nسيعمل البرنامج بالخلفية بصمت بدون نافذة UAC ويحفظ تقريراً في مجلد Logs.",
                    "تم تفعيل الجدولة", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                System.Windows.MessageBox.Show("تعذّر إنشاء مهمة التنظيف المجدول. راجع السجل بالأسفل للتفاصيل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private async void BtnSchedRunNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ تشغيل مهمة التنظيف المجدول في الخلفية...", async () =>
        {
            bool ok = await Task.Run(() => ScheduledCleanupService.RunNowAsync(AppendLog));
            await Task.Delay(1200);
            var st = await Task.Run(ScheduledCleanupService.GetStatusAsync);
            ApplyScheduledTaskStatus(st);
            if (ok)
                System.Windows.MessageBox.Show("بدأ تشغيل التنظيف المجدول بالخلفية الآن.\nبعد انتهائه خلال ثوانٍ ستجد التقرير داخل مجلد Logs (ويمكنك فتحه من الزر بالأسفل).", "قيد التشغيل", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnSchedRemove_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show("هل تريد إيقاف وحذف التنظيف التلقائي المجدول من Windows Task Scheduler؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync("جارٍ إيقاف وحذف مهمة التنظيف المجدول...", async () =>
        {
            await Task.Run(() => ScheduledCleanupService.UnregisterAsync(AppendLog));
            _settings.ScheduledCleanup.Enabled = false;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            var st = await Task.Run(ScheduledCleanupService.GetStatusAsync);
            ApplyScheduledTaskStatus(st);
        });
    }

    // ==================== PAGE 4: GITHUB, BACKUPS, PROFILE & RUN-ALL ====================
    private void SaveUiSettingsToDisk()
    {
        _settings.GitHubRepo = txtGithubRepo.Text.Trim();
        _settings.GitHubBranch = txtGithubBranch.Text.Trim();
        _settings.AutoSyncAppsDbOnStart = chkAutoSyncDb.IsChecked == true;
        _settings.AutoCheckUpdatesOnStart = chkAutoCheckUpdate.IsChecked == true;
        _settings.CreateRestorePointBeforeApply = chkAutoRestorePoint.IsChecked == true;
        _settings.CreateRegistryBackupBeforeApply = chkAutoRegBackup.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        SaveUiSettingsToDisk();
        AppendLog("[تم] تم حفظ إعدادات التحديث والأمان في Data\\settings.json.");
    }

    private async void BtnCheckUpdatesNow_Click(object sender, RoutedEventArgs e)
    {
        SaveUiSettingsToDisk();
        await RunBusyAsync("جارٍ فحص التحديثات وقاعدة التطبيقات من GitHub...", async () =>
        {
            var upd = await UpdaterService.CheckUpdatesAsync(
                App.AppVersion, _settings.GitHubRepo, _settings.GitHubBranch,
                syncAppsDb: true, RuntimePaths.AppsDbPath, AppendLog);
            if (upd.DbUpdated)
                PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            ShowUpdateBannerIfAvailable(upd);
        });
    }

    private async void BtnApplySelfUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        bool willUseSetup = RuntimePaths.IsInstalledMode && !string.IsNullOrWhiteSpace(_pendingUpdate.SetupDownloadUrl);
        string confirmMsg = willUseSetup
            ? $"تنزيل مثبّت التحديث v{_pendingUpdate.RemoteVersion} والتحقق من SHA-256 ثم الترقية الصامتة وإعادة تشغيل التطبيق تلقائياً؟\n(ستبقى جميع إعداداتك ونسخك الاحتياطية محفوظة في ProgramData)"
            : $"تنزيل الإصدار v{_pendingUpdate.RemoteVersion} والتحقق من SHA-256 ثم إعادة تشغيل التطبيق تلقائياً؟";
        if (System.Windows.MessageBox.Show(confirmMsg, "تحديث التطبيق", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync("جارٍ تنزيل والتحقق من التحديث...", async () =>
        {
            bool ok = await UpdaterService.DownloadAndApplySelfUpdateAsync(
                _pendingUpdate,
                AppendLog,
                (pct, msg) =>
                {
                    SetProgress(pct, 100, msg, indeterminate: false);
                    Dispatcher.InvokeAsync(() => txtUpdateBannerMsg.Text = msg);
                });
            if (ok)
            {
                System.Windows.MessageBox.Show("تم التحقق من التحديث! سيُغلق التطبيق ويُعاد تشغيله تلقائياً بالإصدار الجديد.", "جاري التحديث", MessageBoxButton.OK, MessageBoxImage.Information);
                Application.Current.Shutdown();
            }
        });
    }

    private void BtnCopyOneLiner_Click(object sender, RoutedEventArgs e)
    {
        string repo = txtGithubRepo.Text.Trim();
        string br = txtGithubBranch.Text.Trim();
        string cmd = $"irm \"https://raw.githubusercontent.com/{repo}/{br}/Install_Online.ps1\" | iex";
        Clipboard.SetText(cmd);
        AppendLog($"[تم النسخ] أمر التشغيل المباشر بعد الفرمتة: {cmd}");
    }

    private async void BtnCreateBackupNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("جارٍ إنشاء نسخة احتياطية للريجستري ونقطة استعادة...", async () =>
        {
            await BackupAndProfileService.NewRegistrySnapshotBackupAsync(RuntimePaths.BackupsDir, AppendLog);
            if (chkAutoRestorePoint.IsChecked == true)
                await BackupAndProfileService.NewSafetyRestorePointAsync(AppendLog);
        });
    }

    private async void BtnRestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "اختر مجلد النسخة الاحتياطية (Backup_...) من داخل مجلد Backups",
            InitialDirectory = RuntimePaths.BackupsDir
        };
        if (dlg.ShowDialog() != true) return;

        await RunBusyAsync("جارٍ استعادة نسخة الريجستري الاحتياطية...", async () =>
        {
            await Task.Run(() => BackupAndProfileService.RestoreRegistryBackupFolderAsync(dlg.FolderName, AppendLog));
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));
        });
    }

    private void BtnOpenBackups_Click(object sender, RoutedEventArgs e) =>
        ProcessHelper.LaunchDetached("explorer.exe", $"\"{RuntimePaths.BackupsDir}\"");

    private void BtnExportProfile_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new SaveFileDialog
        {
            InitialDirectory = RuntimePaths.ProfilesDir,
            Filter = "JSON Profile (*.json)|*.json",
            FileName = "default_profile.json"
        };
        if (sfd.ShowDialog() != true) return;

        var prof = new UserProfileModel
        {
            SchemaVersion = "13.1",
            ProfileName = Path.GetFileNameWithoutExtension(sfd.FileName),
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Policies = new PolicySelections
            {
                RemoveEdge = chkRemoveEdge.IsChecked == true,
                BlockEdge = chkBlockEdge.IsChecked == true,
                CleanOldIfeo = chkCleanOldIfeo.IsChecked == true,
                RecallLock = chkRecallLock.IsChecked == true,
                AISvcLock = chkAISvcLock.IsChecked == true,
                ClickToDoLock = chkClickToDoLock.IsChecked == true,
                WidgetsLock = chkWidgetsLock.IsChecked == true,
                CopilotLock = chkCopilotLock.IsChecked == true,
                OneDriveLock = chkOneDriveLock.IsChecked == true
            },
            SystemTweaks = _tweaks.Where(t => t.Selected).Select(t => t.Id).ToList(),
            RemoveAppxIds = _apps.Where(a => a.Selected).Select(a => a.Name).ToList()
        };
        BackupAndProfileService.ExportProfile(sfd.FileName, prof);
        AppendLog($"[تم] تم تصدير بروفايل التنظيف والتحكم إلى: {sfd.FileName}");
    }

    private void BtnImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            InitialDirectory = RuntimePaths.ProfilesDir,
            Filter = "JSON Profile (*.json)|*.json"
        };
        if (ofd.ShowDialog() != true) return;

        var prof = BackupAndProfileService.ImportProfile(ofd.FileName);
        if (prof == null) { AppendLog("[خطأ] تعذّر قراءة ملف البروفايل."); return; }

        chkRemoveEdge.IsChecked = prof.Policies.RemoveEdge;
        chkBlockEdge.IsChecked = prof.Policies.BlockEdge;
        chkCleanOldIfeo.IsChecked = prof.Policies.CleanOldIfeo;
        chkRecallLock.IsChecked = prof.Policies.RecallLock;
        chkAISvcLock.IsChecked = prof.Policies.AISvcLock;
        chkClickToDoLock.IsChecked = prof.Policies.ClickToDoLock;
        chkWidgetsLock.IsChecked = prof.Policies.WidgetsLock;
        chkCopilotLock.IsChecked = prof.Policies.CopilotLock;
        chkOneDriveLock.IsChecked = prof.Policies.OneDriveLock;

        var appSet = new HashSet<string>(prof.RemoveAppxIds, StringComparer.OrdinalIgnoreCase);
        _suppressDangerCheck = true;
        foreach (var a in _apps) a.Selected = appSet.Contains(a.Name);
        _suppressDangerCheck = false;
        UpdateAppsStats();

        var twSet = new HashSet<string>(prof.SystemTweaks, StringComparer.OrdinalIgnoreCase);
        foreach (var t in _tweaks) t.Selected = twSet.Contains(t.Id);

        AppendLog($"[تم] تم استيراد بروفايل التنظيف والتحكم بنجاح: {ofd.FileName}");
    }

    private void BtnCopySilentCmd_Click(object sender, RoutedEventArgs e)
    {
        string exe = Environment.ProcessPath ?? Path.Combine(RuntimePaths.InstallDir, "Win11Cleaner.exe");
        string cmd = $"\"{exe}\" --profile \"{RuntimePaths.DefaultProfilePath}\" --silent";
        Clipboard.SetText(cmd);
        AppendLog($"[تم النسخ] أمر التشغيل الصامت: {cmd}");
    }

    private async void BtnRunEverythingAll_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                "سيتم الآن تنفيذ التنظيف والتحكم الشامل بالكامل:\n1. حفظ نقطة استعادة ونسخة ريجستري احتياطية (22 مفتاحاً)\n2. تطبيق الأقفال وإزالة Edge وRecall وClick to Do\n3. حذف تطبيقات AppX المحددة\n4. تطبيق تعديلات النظام المحددة\n5. تنظيف الكاش وإعادة تشغيل Explorer + حفظ تقرير مقارنة قبل ← بعد\n\n(تثبيت برامجك متروك لـ UniGetUI) — متابعة؟",
                "التنفيذ الشامل بعد الفرمتة", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var polSteps = CollectSelectedPolicySteps();
        var appTargets = _apps.Where(a => a.Selected).ToList();
        var tweakTargets = _tweaks.Where(t => t.Selected).ToList();
        bool tWu = chkCleanTempWU.IsChecked == true;
        bool sh = chkCleanShaders.IsChecked == true;
        bool dw = chkCleanDelivWer.IsChecked == true;
        bool dns = chkFlushDns.IsChecked == true;
        bool dism = chkRunDism.IsChecked == true;
        bool sfc = chkRunSfc.IsChecked == true;

        await RunBusyAsync("جارٍ تنفيذ التنظيف والتحكم الشامل...", async () =>
        {
            var before = await Task.Run(SystemTweaksService.GetSystemHealthSnapshot);
            AppendLog($"[قبل التنظيف] رام: {before.UsedRamGB}/{before.TotalRamGB} GB ({before.RamPercent}%) | عمليات: {before.Processes} | WSAIFabric: {before.WSAIFabric} | C حر: {before.CFreeGB} GB");

            await RunSafetyNetAsync();

            int total = Math.Max(1, polSteps.Count + appTargets.Count + tweakTargets.Count + 2);
            int cur = 0;

            foreach (var st in polSteps)
            {
                cur++; SetProgress(cur, total, $"الأقفال ({cur}/{total}): {st}");
                await Task.Run(() => ExecutePolicyStepAsync(st));
            }
            foreach (var a in appTargets)
            {
                cur++; SetProgress(cur, total, $"حذف تطبيق ({cur}/{total}): {a.Friendly}");
                await Task.Run(() => AppxScannerService.UninstallSingleAppxAsync(a.Name, $"{a.Friendly} [{a.RiskAr}]", AppendLog));
            }
            foreach (var t in tweakTargets)
            {
                cur++; SetProgress(cur, total, $"تعديل النظام ({cur}/{total}): {t.Id}");
                await Task.Run(() => SystemTweaksService.InvokeTweakAsync(t.Id, apply: true, _isInsider, AppendLog));
            }

            cur++; SetProgress(cur, total, "التنظيف العميق للكاش...");
            double freedMb = await Task.Run(() => SystemTweaksService.InvokeDeepCleanupAsync(tWu, sh, dw, dns, dism, AppendLog, sfc));

            cur++; SetProgress(cur, total, "إعادة تشغيل Explorer وتحديث اللقطة...");
            await Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog));
            var after = await Task.Run(SystemTweaksService.GetSystemHealthSnapshot);
            AppendLog($"[بعد التنظيف] رام: {after.UsedRamGB}/{after.TotalRamGB} GB ({after.RamPercent}%) | عمليات: {after.Processes} | WSAIFabric: {after.WSAIFabric} | كاش محرّر: {freedMb} MB");

            string? repPath = SystemTweaksService.SaveHealthComparisonReport(RuntimePaths.LogsDir, before, after, "التنفيذ الشامل بعد الفرمتة");
            if (repPath != null) AppendLog($"[تقرير] تم حفظ تقرير المقارنة في: {repPath}");

            UpdateHealthCards(after);
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));

            string summary =
                $"اكتمل التنظيف والتحكم الشامل بنجاح!\n\nمقارنة قبل ← بعد:\n" +
                $"• الرام المستهلكة: {before.UsedRamGB} GB ← {after.UsedRamGB} GB\n" +
                $"• عدد العمليات: {before.Processes} ← {after.Processes}\n" +
                $"• الكاش المحرّر: {freedMb} MB\n" +
                $"• خدمة WSAIFabricSvc: {before.WSAIFabric} ← {after.WSAIFabric}\n\n" +
                $"يمكنك الآن فتح UniGetUI لاستعادة برامجك ثم إعادة تشغيل الجهاز.";
            System.Windows.MessageBox.Show(summary, "اكتمل التنظيف الشامل", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }
}