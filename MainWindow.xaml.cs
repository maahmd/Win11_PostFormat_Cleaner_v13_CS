using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Win11Cleaner.UI;

namespace Win11Cleaner;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly AppSettings _settings;
    private readonly string _logFile;
    private readonly bool _isInsider;

    private readonly ObservableCollection<DriftItem> _driftItems = new();
    private readonly ICollectionView _driftView;
    private readonly ObservableCollection<InstalledAppItem> _apps = new();
    private readonly ICollectionView _appsView;
    private readonly ObservableCollection<SystemTweakItem> _tweaks = new();
    private readonly ICollectionView _tweaksView;
    private bool _driftSortDesc;
    private bool _appsSortDesc = true;
    private bool _tweaksSortDesc;
    private long _lastHudToggleTicks;

    private UpdateCheckResult? _pendingUpdate;
    private SystemHealthSnapshot? _lastHealthSnap;
    private HardwareTelemetrySnapshot? _lastHwSnap;
    private string? _lastDbVersion;
    private ScheduledTaskStatus? _lastSchedStatus;
    private Task? _startupLoadTask;
    private FrameworkElement? _activePage;
    private int _activePageIndex;
    private List<ReleaseFeatureHighlight> _unseenHighlights = new();
    private List<string> _currentlyDisplayedTabHighlightIds = new();
    private readonly System.Windows.Threading.DispatcherTimer _hwTimer;
    private bool _hwPollInFlight;
    private bool _pawnIoBannerDismissed;
    private bool _isBusy;
    private readonly Dictionary<string, (string Title, FrameworkElement? Button)> _activeScans = new(StringComparer.OrdinalIgnoreCase);
    private bool _logExpanded = true;
    private bool _suppressDangerCheck;
    private bool _schedTaskExists;
    private HardwareOverlayWindow? _hwOverlayWindow;
    private CancellationTokenSource? _updateDownloadCts;
    private HwndSource? _hwndSource;
    private bool _isRecordingHudHotkey;
    private bool _suppressHotkeyToggle;
    private bool _hudHotkeyRegistered;

    public MainWindow()
    {
        InitializeComponent();

        _hwTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
        _hwTimer.Tick += HwTimer_Tick;

        _settings = BackupAndProfileService.LoadSettings(RuntimePaths.SettingsPath);
        _settings.ScheduledCleanup ??= new ScheduledCleanupSettings();
        _settings.PeriodicChecks ??= new PeriodicUpdateCheckSettings();
        _settings.SeenFeatureIds ??= new List<string>();
        _settings.AutoCheckedNewTweakIds ??= new List<string>();
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        _settings.LayoutSizes ??= new LayoutSizesSettings();
        _settings.Language = L.ResolveInitialLanguage(_settings.Language);
        _logFile = Path.Combine(RuntimePaths.LogsDir, $"Run_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        _isInsider = EdgeAndPoliciesService.TestWindowsInsiderEnrolled();

        _driftView = CollectionViewSource.GetDefaultView(_driftItems);
        dgDrift.ItemsSource = _driftView;
        GridSortHelper.ApplySort(_driftView, "StatusSortRank", _driftSortDesc, "Item", false);

        _appsView = CollectionViewSource.GetDefaultView(_apps);
        _appsView.Filter = FilterAppPredicate;
        dgApps.ItemsSource = _appsView;
        GridSortHelper.ApplySort(_appsView, "InstallDateSortKey", _appsSortDesc, "Friendly", false);

        _tweaksView = CollectionViewSource.GetDefaultView(_tweaks);
        _tweaksView.Filter = FilterTweakPredicate;
        dgTweaks.ItemsSource = _tweaksView;
        GridSortHelper.ApplySort(_tweaksView, "Category", _tweaksSortDesc, "Title", false);

        InitSchedulePickers();
        ApplyTheme(_settings.Theme != "Light");
        ApplyLanguage(_settings.Language, save: false, refreshCollections: false);
        LoadSettingsIntoUi();
        LoadLayoutSizesIntoUi();
        InitV14Features();
        InitDriverManagerUi();
        InitContextMenus();
        LoadHudHotkeyIntoUi();
    }

    private void InitSchedulePickers()
    {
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

    private void ApplyLanguage(string lang, bool save, bool refreshCollections)
    {
        L.SetLanguage(lang, updateWpfResources: true);
        _settings.Language = L.CurrentLang;
        if (save)
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        FlowDirection = L.IsEn ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;

        Title = L.IsEn
            ? $"WinMax — Windows 11 Suite v{App.AppVersion} | {App.AuthorName}"
            : $"WinMax — منظومة ويندوز 11 الشاملة v{App.AppVersion} | {App.AuthorName}";
        mainTitleBar.Title = L.IsEn
            ? $"WinMax — v{App.AppVersion} | {App.AuthorName}"
            : $"WinMax — v{App.AppVersion} | {App.AuthorName}";
        txtSidebarVer.Text = $"v{App.AppVersion}  •  {(RuntimePaths.IsInstalledMode ? L.T("مثبّت (Installed)", "Installed") : L.T("محمول (Portable)", "Portable"))}";

        btnToggleLang.Content = L.IsEn ? "العربية" : "English";
        txtToggleLog.Text = _logExpanded
            ? L.T("إخفاء السجل", "Hide Log")
            : L.T("إظهار السجل", "Show Log");
        iconToggleLog.Symbol = _logExpanded
            ? Wpf.Ui.Controls.SymbolRegular.ChevronDown20
            : Wpf.Ui.Controls.SymbolRegular.ChevronUp20;
        txtBadgeTweaksNav.Text = _tweaks.Count > 0 ? _tweaks.Count.ToString() : "39";

        if (IsLoaded && navActivePill != null && navRailHost != null)
        {
            _ = Dispatcher.InvokeAsync(
                () => FluentMotion.AnimateNavPill(navActivePill, GetActiveNavButton(), navRailHost, instant: true),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        if (!_isBusy)
            txtAsyncStatus.Text = L.T("جاهز — تطبيق C# أصلي غير متزامن (Async/Await)", "Ready — Native async C# app (Async/Await)");

        // DataGrid column headers (not inside Visual Tree for DynamicResource)
        colDriftItem.Header = L.T("البند", "Item");
        colDriftStatus.Header = L.T("الحالة", "Status");
        colDriftExpected.Header = L.T("المطلوب", "Expected");
        colDriftActual.Header = L.T("الحالي", "Actual");

        colAppDelete.Header = L.T("حذف", "Remove");
        colAppName.Header = L.T("التطبيق المثبّت", "Installed App");
        colAppRisk.Header = L.T("الخطورة", "Risk");
        colAppDate.Header = L.T("تاريخ التثبيت", "Install Date");
        colAppNote.Header = L.T("التأثير", "Impact");
        colAppPkg.Header = L.T("معرّف الحزمة", "Package ID");

        colTweakApply.Header = L.T("تطبيق", "Apply");
        colTweakCat.Header = L.T("الفئة", "Category");
        colTweakTitle.Header = L.T("التعديل", "Tweak");
        colTweakStatus.Header = L.T("الحالة", "Status");
        colTweakNote.Header = L.T("الشرح", "Description");

        GridSortHelper.UpdateDirectionButton(btnDriftSortDir, _driftSortDesc);
        GridSortHelper.UpdateDirectionButton(btnAppsSortDir, _appsSortDesc);
        GridSortHelper.UpdateDirectionButton(btnTweaksSortDir, _tweaksSortDesc);

        // Repopulate weekday names while preserving selected index
        int savedDayIdx = cmbSchedDayOfWeek.SelectedIndex >= 0
            ? cmbSchedDayOfWeek.SelectedIndex
            : Math.Clamp(_settings.ScheduledCleanup?.DayOfWeek ?? 5, 0, 6);
        cmbSchedDayOfWeek.Items.Clear();
        foreach (string d in ScheduledCleanupService.GetDayNames())
            cmbSchedDayOfWeek.Items.Add(d);
        cmbSchedDayOfWeek.SelectedIndex = Math.Clamp(savedDayIdx, 0, 6);
        UpdateScheduleDayPickerVisibility();

        if (!refreshCollections) return;

        foreach (var a in _apps) a.NotifyLanguageChanged();
        _appsView.Refresh();
        UpdateAppsStats();

        foreach (var t in _tweaks) t.NotifyLanguageChanged();
        _tweaksView.Refresh();
        UpdateTweaksStats();

        try { PopulateDrift(EdgeAndPoliciesService.GetPolicyDriftStatus(), logResult: false); } catch { }

        if (_lastHealthSnap != null)
            UpdateHealthCards(_lastHealthSnap);
        if (_lastHwSnap != null)
            UpdateHardwareDashboard(_lastHwSnap, pushSparklines: false);
        if (_lastDbVersion != null)
            txtDbVersionHeader.Text = L.T($"قاعدة التطبيقات: {_lastDbVersion}", $"Apps DB: {_lastDbVersion}");
        if (_lastSchedStatus != null)
            ApplyScheduledTaskStatus(_lastSchedStatus);
        if (_pendingUpdate != null)
            ShowUpdateBannerIfAvailable(_pendingUpdate);
        UpdateExplorerRestartModeBadge();
        UpdateV14LanguageHeaders();
        UpdateDriverLanguageHeaders();
        _hwOverlayWindow?.RefreshLocalization();
        LoadHudHotkeyIntoUi();
        if (IsLoaded)
            RefreshNewFeatureExperience(animateBanner: false);
    }

    private void LoadSettingsIntoUi()
    {
        txtGithubRepo.Text = _settings.GitHubRepo;
        txtGithubBranch.Text = _settings.GitHubBranch;
        chkAutoSyncDb.IsChecked = _settings.AutoSyncAppsDbOnStart;
        chkAutoCheckUpdate.IsChecked = _settings.AutoCheckUpdatesOnStart;
        chkAutoRestorePoint.IsChecked = _settings.CreateRestorePointBeforeApply;
        chkAutoRegBackup.IsChecked = _settings.CreateRegistryBackupBeforeApply;
        chkRestartExplorerOnApply.IsChecked = _settings.RestartExplorerAfterTweaks;
        UpdateExplorerRestartModeBadge();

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
        FluentCard.IsDarkTheme = isDark;
        var theme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(
            theme,
            Wpf.Ui.Controls.WindowBackdropType.Mica,
            false);
        ApplicationAccentColorManager.Apply(
            isDark ? Color.FromRgb(59, 130, 246) : Color.FromRgb(37, 99, 235),
            theme,
            false);

        if (iconTheme != null)
        {
            iconTheme.Symbol = isDark
                ? Wpf.Ui.Controls.SymbolRegular.WeatherSunny20
                : Wpf.Ui.Controls.SymbolRegular.WeatherMoon20;
        }

        static SolidColorBrush BrushOf(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        if (isDark)
        {
            Resources["BgNav"] = BrushOf("#A611141C");
            Resources["BgCard"] = BrushOf("#BC1A1E29");
            Resources["BgCardInset"] = BrushOf("#CC141822");
            Resources["BgNavSelected"] = BrushOf("#D4232B3D");
            Resources["BgHover"] = BrushOf("#992A3142");
            Resources["BgTableHeader"] = BrushOf("#D4161B26");
            Resources["BgConsole"] = BrushOf("#E00E1118");
            Resources["BorderCard"] = BrushOf("#28FFFFFF");
            Resources["BorderSubtle"] = BrushOf("#1AFFFFFF");
            Resources["TopSheenBrush"] = BrushOf("#32FFFFFF");

            Resources["FgPrimary"] = BrushOf("#F4F6FB");
            Resources["FgSecondary"] = BrushOf("#9CA6BA");
            Resources["AccentBrush"] = BrushOf("#3B82F6");
            Resources["AccentBright"] = BrushOf("#60A5FA");
            Resources["AccentSoft"] = BrushOf("#CC172B4D");
            Resources["SuccessBrush"] = BrushOf("#10B981");
            Resources["SuccessSoft"] = BrushOf("#2610B981");
            Resources["DangerBrush"] = BrushOf("#EF4444");
            Resources["DangerSoft"] = BrushOf("#26EF4444");
            Resources["WarningBg"] = BrushOf("#CC362912");
            Resources["WarningFg"] = BrushOf("#FDE68A");
            Resources["PurpleSoft"] = BrushOf("#268B5CF6");
            Resources["PurpleFg"] = BrushOf("#C4B5FD");
            Resources["CyanSoft"] = BrushOf("#2606B6D4");
            Resources["CyanFg"] = BrushOf("#67E8F9");
            Resources["BadgeBg"] = BrushOf("#2A3B82F6");
            Resources["BadgeFg"] = BrushOf("#93C5FD");

            Resources["RowOkBg"] = BrushOf("#142921");
            Resources["RowOkFg"] = BrushOf("#B6F7D0");
            Resources["RowWarnBg"] = BrushOf("#302713");
            Resources["RowWarnFg"] = BrushOf("#FDE68A");
            Resources["RowDangerBg"] = BrushOf("#36171C");
            Resources["RowDangerFg"] = BrushOf("#FCA5A5");
            Resources["RowUnknownBg"] = BrushOf("#14253B");
            Resources["RowUnknownFg"] = BrushOf("#BAE6FD");
            Resources["RowDefaultBg"] = BrushOf("#08FFFFFF");
            Resources["RowHoverTint"] = BrushOf("#2660A5FA");
        }
        else
        {
            Resources["BgNav"] = BrushOf("#CCF0F3F8");
            Resources["BgCard"] = BrushOf("#F0FFFFFF");
            Resources["BgCardInset"] = BrushOf("#F5F4F7FC");
            Resources["BgNavSelected"] = BrushOf("#E6DCE8FC");
            Resources["BgHover"] = BrushOf("#B8E3EAF5");
            Resources["BgTableHeader"] = BrushOf("#EBF1F5F9");
            Resources["BgConsole"] = BrushOf("#F5F8FAFC");
            Resources["BorderCard"] = BrushOf("#220F172A");
            Resources["BorderSubtle"] = BrushOf("#140F172A");
            Resources["TopSheenBrush"] = BrushOf("#CCFFFFFF");

            Resources["FgPrimary"] = BrushOf("#0F172A");
            Resources["FgSecondary"] = BrushOf("#475569");
            Resources["AccentBrush"] = BrushOf("#2563EB");
            Resources["AccentBright"] = BrushOf("#1D4ED8");
            Resources["AccentSoft"] = BrushOf("#E6EFFD");
            Resources["SuccessBrush"] = BrushOf("#059669");
            Resources["SuccessSoft"] = BrushOf("#22059669");
            Resources["DangerBrush"] = BrushOf("#DC2626");
            Resources["DangerSoft"] = BrushOf("#22DC2626");
            Resources["WarningBg"] = BrushOf("#FEF3C7");
            Resources["WarningFg"] = BrushOf("#92400E");
            Resources["PurpleSoft"] = BrushOf("#1F7C3AED");
            Resources["PurpleFg"] = BrushOf("#6D28D9");
            Resources["CyanSoft"] = BrushOf("#1F0891B2");
            Resources["CyanFg"] = BrushOf("#0E7490");
            Resources["BadgeBg"] = BrushOf("#222563EB");
            Resources["BadgeFg"] = BrushOf("#1D4ED8");

            Resources["RowOkBg"] = BrushOf("#DCFCE7");
            Resources["RowOkFg"] = BrushOf("#14532D");
            Resources["RowWarnBg"] = BrushOf("#FEF3C7");
            Resources["RowWarnFg"] = BrushOf("#78350F");
            Resources["RowDangerBg"] = BrushOf("#FEE2E2");
            Resources["RowDangerFg"] = BrushOf("#7F1D1D");
            Resources["RowUnknownBg"] = BrushOf("#E0F2FE");
            Resources["RowUnknownFg"] = BrushOf("#0C4A6E");
            Resources["RowDefaultBg"] = BrushOf("#05000000");
            Resources["RowHoverTint"] = BrushOf("#222563EB");
        }
        _settings.Theme = isDark ? "Dark" : "Light";
        RefreshCloudStatusPills();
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

    private void SetProgress(double val, double max, string? status = null, bool indeterminate = false, string? speedBadge = null)
    {
        Dispatcher.InvokeAsync(() =>
        {
            pbMain.IsIndeterminate = indeterminate;
            if (!indeterminate)
            {
                double safeMax = Math.Max(1.0, max);
                pbMain.Maximum = safeMax;
                pbMain.Value = Math.Clamp(val, 0.0, safeMax);
                int pct = (int)Math.Clamp(Math.Round((pbMain.Value * 100.0) / safeMax), 0, 100);
                txtStatusPct.Text = $"{pct}%";
                brdStatusPct.Visibility = Visibility.Visible;
            }
            else
            {
                brdStatusPct.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(speedBadge))
            {
                txtStatusSpeed.Text = speedBadge.Trim().Trim('(', ')').Trim();
                brdStatusSpeed.Visibility = Visibility.Visible;
            }
            else
            {
                brdStatusSpeed.Visibility = Visibility.Collapsed;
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
            btnRunDeepCleanup, btnHealthSnapshot, btnRefreshHwNow, btnInstallPawnIo, btnCaptureBaseline, btnSleepStudyReport, btnSchedSave,
            btnCheckUpdatesNow, btnApplySelfUpdate, btnCreateBackupNow, btnRestoreBackup,
            btnRunEverythingAll,
            btnFreeRamNow, btnSaveRamWatcher,
            btnSoftScanTop, btnSoftUpdateSel, btnSoftUpdateAll, btnSoftDeepUninstall, btnSoftMoreTools,
            btnCatalogSearch, btnCatalogInstallSelected, btnInstallStarterPacks,
            btnRunCloudBackupNow, btnOpenCloudRestoreWizard, btnCloudFetchLatest, btnGoogleDriveConnect, btnGitHubGistConnect,
            btnDrvScanTop, btnDrvCatalogSearch, btnDrvInstallSelected, btnOemDownloadSel, btnDrvSearchHwid, btnDrvLaunchSdio, btnDrvBackupAll, btnDrvBackupCustom, btnDrvRestore, btnDrvScanStore, btnDrvCleanStore
        };
        var activeButtons = new HashSet<FrameworkElement>();
        foreach (var entry in _activeScans.Values)
        {
            if (entry.Button != null) activeButtons.Add(entry.Button);
        }
        foreach (var b in buttons) b.IsEnabled = !busy && !activeButtons.Contains(b);
        btnSchedRunNow.IsEnabled = !busy && _schedTaskExists;
        btnSchedRemove.IsEnabled = !busy && _schedTaskExists;

        if (busy)
        {
            var busyCol = Color.FromRgb(245, 158, 11);
            dotStatus.Fill = new SolidColorBrush(busyCol);
            FluentMotion.UpdateStatusPulse(dotStatusPulse, true, busyCol);
            pbMain.IsIndeterminate = true;
            brdStatusPct.Visibility = Visibility.Collapsed;
            brdStatusSpeed.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrEmpty(status)) txtAsyncStatus.Text = status;
        }
        else
        {
            if (_activeScans.Count > 0)
            {
                RefreshGlobalStatusIndicator();
            }
            else
            {
                var okCol = Color.FromRgb(16, 185, 129);
                dotStatus.Fill = new SolidColorBrush(okCol);
                FluentMotion.UpdateStatusPulse(dotStatusPulse, false, okCol);
                pbMain.IsIndeterminate = false;
                pbMain.Value = 0;
                brdStatusPct.Visibility = Visibility.Collapsed;
                brdStatusSpeed.Visibility = Visibility.Collapsed;
                txtAsyncStatus.Text = status ?? L.T("جاهز — تطبيق C# أصلي غير متزامن (Async/Await)", "Ready — Native async C# app (Async/Await)");
            }
        }
    }

    private async Task RunBusyAsync(string title, Func<Task> work)
    {
        if (_isBusy)
        {
            AppendLog(L.T("[تنبيه] توجد عملية أخرى قيد التنفيذ حالياً، انتظر لحظة حتى تكتمل.", "[Notice] Another operation is currently running. Please wait for it to finish."));
            return;
        }
        SetBusy(true, title);
        try
        {
            if (_startupLoadTask is { IsCompleted: false })
            {
                SetProgress(0, 1, L.T("انتظار اكتمال الفحص الأولي السريع...", "Waiting for initial quick scan..."), indeterminate: true);
                try { await _startupLoadTask; } catch { }
                SetProgress(0, 1, title, indeterminate: true);
            }
            await work();
            SetBusy(false);
        }
        catch (Exception ex)
        {
            AppendLog(L.T($"[خطأ] {ex.Message}", $"[Error] {ex.Message}"));
            SetBusy(false, L.T("انتهت العملية مع تنبيه (راجع السجل)", "Completed with notice (check log)"));
        }
        finally
        {
            RefreshGlobalStatusIndicator();
        }
    }

    private void RefreshGlobalStatusIndicator()
    {
        if (_isBusy) return;
        if (_activeScans.Count > 0)
        {
            var scanCol = Color.FromRgb(6, 182, 212);
            dotStatus.Fill = new SolidColorBrush(scanCol);
            FluentMotion.UpdateStatusPulse(dotStatusPulse, true, scanCol);
            pbMain.IsIndeterminate = true;
            txtAsyncStatus.Text = _activeScans.Count == 1
                ? _activeScans.Values.First().Title
                : L.T($"جارٍ تشغيل {_activeScans.Count} عمليات فحص بالتوازي: {string.Join(" • ", _activeScans.Values.Select(v => v.Title).Take(2))}",
                      $"Running {_activeScans.Count} scans in parallel: {string.Join(" • ", _activeScans.Values.Select(v => v.Title).Take(2))}");
        }
        else
        {
            var okCol = Color.FromRgb(16, 185, 129);
            dotStatus.Fill = new SolidColorBrush(okCol);
            FluentMotion.UpdateStatusPulse(dotStatusPulse, false, okCol);
            pbMain.IsIndeterminate = false;
            pbMain.Value = 0;
            brdStatusPct.Visibility = Visibility.Collapsed;
            brdStatusSpeed.Visibility = Visibility.Collapsed;
            txtAsyncStatus.Text = L.T("جاهز — تطبيق C# أصلي غير متزامن (Async/Await)", "Ready — Native async C# app (Async/Await)");
        }
    }

    private async Task RunConcurrentScanAsync(string scanKey, string title, Func<Task> work, FrameworkElement? sourceButton = null)
    {
        if (_activeScans.ContainsKey(scanKey))
        {
            AppendLog(L.T($"[تنبيه] الفحص قيد التشغيل بالفعل: {title}", $"[Notice] Scan already running: {title}"));
            return;
        }
        _activeScans[scanKey] = (title, sourceButton);
        if (sourceButton != null) sourceButton.IsEnabled = false;
        RefreshGlobalStatusIndicator();
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            AppendLog(L.T($"[خطأ فحص] {ex.Message}", $"[Scan Error] {ex.Message}"));
        }
        finally
        {
            _activeScans.Remove(scanKey);
            if (sourceButton != null && !_isBusy) sourceButton.IsEnabled = true;
            RefreshGlobalStatusIndicator();
        }
    }

    private void LoadLayoutSizesIntoUi()
    {
        var ls = _settings.LayoutSizes ?? new LayoutSizesSettings();
        var wa = WindowBoundsHelper.GetWorkAreaDip(this);
        bool compact = wa.Height < 740;

        colSidebar.Width = new GridLength(Math.Clamp(ls.SidebarWidth, 200, 420));
        double logH = compact ? Math.Min(ls.LogDrawerHeight, 96) : ls.LogDrawerHeight;
        double polH = compact ? Math.Min(ls.PoliciesTopHeight, 210) : ls.PoliciesTopHeight;
        rowLogDrawer.MinHeight = _logExpanded ? 60 : 0;
        rowLogDrawer.Height = new GridLength(_logExpanded ? Math.Clamp(logH, 60, 440) : 0);
        rowPoliciesTop.Height = new GridLength(Math.Clamp(polH, 100, 520));
        rowDrvDevicesTop.Height = new GridLength(Math.Clamp(ls.DrvDevicesTopHeight, 96, 440));

        double oemRatio = Math.Clamp(ls.DrvOemColRatio, 0.35, 3.5);
        colDrvOem.Width = new GridLength(oemRatio, GridUnitType.Star);
        colDrvSdio.Width = new GridLength(1, GridUnitType.Star);

        double gpuRatio = Math.Clamp(ls.CleanupGpuColRatio, 0.35, 3.5);
        colCleanupGpu.Width = new GridLength(gpuRatio, GridUnitType.Star);
        colCleanupFans.Width = new GridLength(1, GridUnitType.Star);
    }

    private void LayoutSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var ls = _settings.LayoutSizes ??= new LayoutSizesSettings();
        if (colSidebar.ActualWidth > 0) ls.SidebarWidth = Math.Round(colSidebar.ActualWidth, 0);
        if (_logExpanded && rowLogDrawer.ActualHeight > 0) ls.LogDrawerHeight = Math.Round(rowLogDrawer.ActualHeight, 0);
        if (rowPoliciesTop.ActualHeight > 0) ls.PoliciesTopHeight = Math.Round(rowPoliciesTop.ActualHeight, 0);
        if (rowDrvDevicesTop.ActualHeight > 0) ls.DrvDevicesTopHeight = Math.Round(rowDrvDevicesTop.ActualHeight, 0);
        if (colDrvOem.ActualWidth > 0 && colDrvSdio.ActualWidth > 0)
            ls.DrvOemColRatio = Math.Round(colDrvOem.ActualWidth / colDrvSdio.ActualWidth, 2);
        if (colCleanupGpu.ActualWidth > 0 && colCleanupFans.ActualWidth > 0)
            ls.CleanupGpuColRatio = Math.Round(colCleanupGpu.ActualWidth / colCleanupFans.ActualWidth, 2);

        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private void BtnResetLayoutSizes_Click(object sender, RoutedEventArgs e)
    {
        _settings.LayoutSizes = new LayoutSizesSettings();
        _logExpanded = true;
        brdLogContainer.Visibility = Visibility.Visible;
        splitLogDrawer.Visibility = Visibility.Visible;
        LoadLayoutSizesIntoUi();
        txtToggleLog.Text = L.T("إخفاء السجل", "Hide Log");
        iconToggleLog.Symbol = Wpf.Ui.Controls.SymbolRegular.ChevronDown20;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        AppendLog(L.T("[الواجهة] تمت استعادة الأحجام الافتراضية لجميع القوائم والصناديق.", "[Layout] Reset all panel and splitter sizes to defaults."));
    }

    // ==================== STARTUP & SHUTDOWN ====================
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowBoundsHelper.ApplyResponsiveMainWindowBounds(this, _settings.LayoutSizes);
        LoadLayoutSizesIntoUi();

        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
            RegisterHudGlobalHotkey(logResult: false);
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == GlobalHotkeyHelper.WM_HOTKEY &&
            wParam.ToInt32() == GlobalHotkeyHelper.HotkeyIdHudToggle &&
            !_isRecordingHudHotkey)
        {
            handled = true;
            Dispatcher.InvokeAsync(() => BtnToggleHwOverlay_Click(this, new RoutedEventArgs()));
        }
        return IntPtr.Zero;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            GlobalHotkeyHelper.Unregister(hwnd);
            _hwndSource?.RemoveHook(WndProc);
            _hwndSource = null;
        }
        catch { }

        try
        {
            _settings.LayoutSizes ??= new LayoutSizesSettings();
            WindowBoundsHelper.SaveMainWindowBounds(this, _settings.LayoutSizes);
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        }
        catch { }

        try { _updateDownloadCts?.Cancel(); _updateDownloadCts?.Dispose(); } catch { }
        try { _hwOverlayWindow?.Close(); } catch { }
        try { GameFpsMonitorService.Stop(); } catch { }
        try { _hwTimer.Stop(); } catch { }
        try { HardwareTelemetryService.Shutdown(); } catch { }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _activePage = pagePolicies;
        _activePageIndex = 0;
        FluentMotion.AnimatePageEnter(pagePolicies);
        _ = Dispatcher.InvokeAsync(
            () => FluentMotion.AnimateNavPill(navActivePill, GetActiveNavButton(), navRailHost, instant: true),
            System.Windows.Threading.DispatcherPriority.Loaded);

        InitializeReleaseHighlights();

        var scanCol = Color.FromRgb(59, 130, 246);
        dotStatus.Fill = new SolidColorBrush(scanCol);
        FluentMotion.UpdateStatusPulse(dotStatusPulse, true, scanCol);

        AppendLog(L.T(
            $"مرحباً بك في WinMax — منظومة ويندوز 11 الشاملة v{App.AppVersion} — تطوير {App.AuthorName} ({App.AuthorEmail}).",
            $"Welcome to WinMax — Windows 11 All-in-One Suite v{App.AppVersion} — by {App.AuthorName} ({App.AuthorEmail})."));
        AppendLog(L.T(
            $"[الوضع] {(RuntimePaths.IsInstalledMode ? "نسخة مثبّتة على النظام" : "نسخة محمولة (Portable)")} | مجلد البيانات والنسخ: {RuntimePaths.BaseDir}",
            $"[Mode] {(RuntimePaths.IsInstalledMode ? "Installed" : "Portable")} | Data & backups folder: {RuntimePaths.BaseDir}"));
        if (_isInsider)
        {
            brdInsiderPill.Visibility = Visibility.Visible;
            AppendLog(L.T(
                "[حماية Insider] تم اكتشاف اشتراك Windows Insider — تم تفعيل الحماية التلقائية لمنع تعطيل Telemetry.",
                "[Insider Safety] Windows Insider enrollment detected — Telemetry disabling is automatically skipped."));
        }

        pbMain.IsIndeterminate = true;
        txtAsyncStatus.Text = L.T("جارٍ تحميل القوائم وحساسات العتاد في الخلفية...", "Loading lists & hardware sensors in background...");

        _startupLoadTask = RunInitialScanAsync();
        await _startupLoadTask;

        if (chkLiveHwPolling.IsChecked == true)
        {
            UpdateHwTimerInterval();
            _hwTimer.Start();
        }

        if (_settings.AutoCheckUpdatesOnStart || _settings.AutoSyncAppsDbOnStart)
        {
            _ = CheckUpdatesSilentlyAsync();
        }

        _ = RunV14BackgroundStartupChecksAsync();
        _ = RunDriverStartupBackgroundCheckAsync();
    }

    private async Task RunInitialScanAsync()
    {
        try
        {
            var healthAndDriftTask = Task.Run(() =>
            {
                var snap = SystemTweaksService.GetSystemHealthSnapshot(includeDrives: true);
                var drift = EdgeAndPoliciesService.GetPolicyDriftStatus();
                return (snap, drift);
            });

            var hwTask = Task.Run(HardwareTelemetryService.CaptureSnapshot);
            var tweaksTask = Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(selectDefaults: false));
            var appsTask = Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog));
            var schedTask = Task.Run(ScheduledCleanupService.GetStatusAsync);

            var (snap, drift) = await healthAndDriftTask;
            UpdateHealthCards(snap);
            PopulateDrift(drift);

            var hw = await hwTask;
            UpdateHardwareDashboard(hw, pushSparklines: true);

            var tweaks = await tweaksTask;
            PopulateTweaks(tweaks);
            AutoCheckNewPostUpdateTweaksOnly();

            var scan = await appsTask;
            PopulateApps(scan, autoSelectSafe: false);

            ApplyScheduledTaskStatus(await schedTask);

            AppendLog(L.T("[جاهز] اكتمل الفحص المحلي وقراءة حساسات العتاد والأقراص بنجاح.", "[Ready] Local scan and hardware/storage telemetry initialized."));
        }
        catch (Exception ex)
        {
            AppendLog(L.T($"[تنبيه] {ex.Message}", $"[Notice] {ex.Message}"));
        }
        finally
        {
            if (!_isBusy)
            {
                var okCol = Color.FromRgb(16, 185, 129);
                dotStatus.Fill = new SolidColorBrush(okCol);
                FluentMotion.UpdateStatusPulse(dotStatusPulse, false, okCol);
                pbMain.IsIndeterminate = false;
                pbMain.Value = 0;
                txtAsyncStatus.Text = L.T("جاهز — تطبيق C# أصلي غير متزامن (Async/Await)", "Ready — Native async C# app (Async/Await)");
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
    private FrameworkElement GetActiveNavButton()
    {
        if (navTweaks?.IsChecked == true) return navTweaks;
        if (navHardware?.IsChecked == true) return navHardware;
        if (navCleanup?.IsChecked == true) return navCleanup;
        if (navSoftware?.IsChecked == true) return navSoftware;
        if (navDrivers?.IsChecked == true) return navDrivers;
        if (navProfile?.IsChecked == true) return navProfile;
        return navPolicies;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (pagePolicies == null) return;

        FrameworkElement targetPage;
        FrameworkElement activeNav;
        int targetIndex;
        if (navTweaks.IsChecked == true) { targetPage = pageTweaks; activeNav = navTweaks; targetIndex = 1; }
        else if (navHardware.IsChecked == true) { targetPage = pageHardware; activeNav = navHardware; targetIndex = 2; }
        else if (navCleanup.IsChecked == true) { targetPage = pageCleanup; activeNav = navCleanup; targetIndex = 3; }
        else if (navSoftware.IsChecked == true) { targetPage = pageSoftware; activeNav = navSoftware; targetIndex = 4; }
        else if (navDrivers.IsChecked == true) { targetPage = pageDrivers; activeNav = navDrivers; targetIndex = 5; }
        else if (navProfile.IsChecked == true) { targetPage = pageProfile; activeNav = navProfile; targetIndex = 6; }
        else { targetPage = pagePolicies; activeNav = navPolicies; targetIndex = 0; }

        _activePageIndex = targetIndex;

        pagePolicies.Visibility = ReferenceEquals(targetPage, pagePolicies) ? Visibility.Visible : Visibility.Collapsed;
        pageTweaks.Visibility = ReferenceEquals(targetPage, pageTweaks) ? Visibility.Visible : Visibility.Collapsed;
        pageHardware.Visibility = ReferenceEquals(targetPage, pageHardware) ? Visibility.Visible : Visibility.Collapsed;
        pageCleanup.Visibility = ReferenceEquals(targetPage, pageCleanup) ? Visibility.Visible : Visibility.Collapsed;
        pageSoftware.Visibility = ReferenceEquals(targetPage, pageSoftware) ? Visibility.Visible : Visibility.Collapsed;
        pageDrivers.Visibility = ReferenceEquals(targetPage, pageDrivers) ? Visibility.Visible : Visibility.Collapsed;
        pageProfile.Visibility = ReferenceEquals(targetPage, pageProfile) ? Visibility.Visible : Visibility.Collapsed;

        if (!ReferenceEquals(_activePage, targetPage))
        {
            _activePage = targetPage;
            FluentMotion.AnimatePageEnter(targetPage);
        }

        if (IsLoaded)
        {
            if (navActivePill != null && navRailHost != null)
                FluentMotion.AnimateNavPill(navActivePill, activeNav, navRailHost);
            UpdateHwTimerInterval();
            RefreshNewFeatureExperience(animateBanner: true);
            if (ReferenceEquals(targetPage, pageHardware))
                _ = PollHardwareTelemetryOnceAsync();
        }
    }

    private void ProfSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (pnlProfBackup == null) return;
        pnlProfBackup.Visibility = rbProfTabBackup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlProfSafety.Visibility = rbProfTabSafety.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlProfAbout.Visibility = rbProfTabAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ==================== RELEASE HIGHLIGHTS & PERSISTENT CURRENT-RELEASE NEW SPOTLIGHT ====================
    private void InitializeReleaseHighlights()
    {
        // Record previous installed version before bumping LastSeenVersion when upgrading
        if (ReleaseHighlightsCatalog.CompareVersions(_settings.LastSeenVersion, App.AppVersion) < 0)
        {
            _settings.PreviousVersionBeforeUpgrade = _settings.LastSeenVersion;
            _settings.LastSeenVersion = App.AppVersion;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        }

        var currentHighlights = ReleaseHighlightsCatalog.GetCurrentReleaseHighlights(App.AppVersion);
        _unseenHighlights = ReleaseHighlightsCatalog.GetUnseenHighlights(_settings, App.AppVersion);
        SyncTweakNewFlags();
        RefreshNewFeatureExperience(animateBanner: true);

        if (currentHighlights.Count > 0)
        {
            string activeVer = ReleaseHighlightsCatalog.GetActiveLatestVersion(App.AppVersion);
            AppendLog(L.T(
                $"[ما الجديد في v{activeVer}] تم إبراز {currentHighlights.Count} ميزة جديدة بشارة «✨ جديد» (تبقى مفعّلة حتى صدور تحديث أحدث).",
                $"[What's New in v{activeVer}] Highlighted {currentHighlights.Count} current-release feature(s) with '✨ NEW' badges (stay active until a newer update replaces them)."));
        }
    }

    private void SyncTweakNewFlags()
    {
        // Always mark tweaks belonging to the active latest release; older releases are automatically cleared
        var newTweakIds = ReleaseHighlightsCatalog.GetCurrentReleaseTweakIds(App.AppVersion);
        foreach (var t in _tweaks)
            t.IsNewFeature = newTweakIds.Contains(t.Id);
    }

    private void RefreshNewFeatureExperience(bool animateBanner)
    {
        var currentHighlights = ReleaseHighlightsCatalog.GetCurrentReleaseHighlights(App.AppVersion);
        _unseenHighlights = ReleaseHighlightsCatalog.GetUnseenHighlights(_settings, App.AppVersion);

        // 1. Sidebar persistent glowing "✨ جديد / NEW" pills on every tab containing features from the active latest release
        Border[] navBadges = { badgeNewNav0, badgeNewNav1, badgeNewNav2, badgeNewNav3, badgeNewNav4, badgeNewNav5, badgeNewNav6 };
        for (int i = 0; i < navBadges.Length; i++)
        {
            bool hasNew = currentHighlights.Any(h => h.PageIndex == i);
            navBadges[i].Visibility = hasNew ? Visibility.Visible : Visibility.Collapsed;
            FluentMotion.SetNewBadgePulse(navBadges[i], hasNew);
        }

        // 2. Post-update top luminous "What's New in vX.Y.Z" banner with quick-jump chips (collapsible via "Got it")
        bool showTopBanner = ReleaseHighlightsCatalog.ShouldShowPostUpdateBanner(_settings, App.AppVersion);
        if (showTopBanner)
        {
            txtWhatsNewTitle.Text = L.T(
                $"✨ التحديث الحالي v{App.AppVersion} — {currentHighlights.Count} ميزات جديدة ومُميّزة!",
                $"✨ Current Release v{App.AppVersion} — {currentHighlights.Count} New Feature(s)!");
            txtWhatsNewSub.Text = L.T(
                "التبويبات التي تحتوي ميزات التحديث الحالي مضيئة دائماً بشارة «✨ جديد» حتى صدور تحديث أحدث — اضغط للانتقال مباشرةً:",
                "Tabs with current-release features stay badged with '✨ NEW' until a newer update arrives — click any chip to jump right to it:");

            pnlWhatsNewChips.Children.Clear();
            foreach (var h in currentHighlights)
            {
                var chipBtn = new Wpf.Ui.Controls.Button
                {
                    Content = h.ShortChip,
                    Icon = new Wpf.Ui.Controls.SymbolIcon(h.Icon),
                    Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
                    Padding = new Thickness(9, 4, 9, 4),
                    Margin = new Thickness(0, 0, 7, 5),
                    FontSize = 11.5,
                    ToolTip = h.Description
                };
                var targetHighlight = h;
                chipBtn.Click += (_, _) => SwitchToPage(targetHighlight.PageIndex, targetHighlight);
                pnlWhatsNewChips.Children.Add(chipBtn);
            }

            bool wasHidden = brdWhatsNewBanner.Visibility != Visibility.Visible;
            brdWhatsNewBanner.Visibility = Visibility.Visible;
            if (wasHidden && animateBanner)
                FluentMotion.AnimatePageEnter(brdWhatsNewBanner);
        }
        else
        {
            brdWhatsNewBanner.Visibility = Visibility.Collapsed;
        }

        // 3. Per-Tab collapsible explanation box for current-release features (stays visible unless user clicks "Got it")
        var tabItems = _unseenHighlights.Where(h => h.PageIndex == _activePageIndex).ToList();
        _currentlyDisplayedTabHighlightIds = tabItems.Select(h => h.Id).ToList();

        if (tabItems.Count > 0)
        {
            pnlTabNewItems.Children.Clear();
            foreach (var item in tabItems)
            {
                var row = new StackPanel { Margin = new Thickness(0, 3, 0, 2) };
                var titleLine = new TextBlock
                {
                    Text = $"• {item.Title}  (v{item.IntroducedInVersion})",
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                };
                titleLine.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
                row.Children.Add(titleLine);

                var descLine = new TextBlock
                {
                    Text = item.Description,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(12, 1, 0, 0)
                };
                descLine.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                row.Children.Add(descLine);
                pnlTabNewItems.Children.Add(row);
            }

            bool wasHidden = brdTabNewFeatureBanner.Visibility != Visibility.Visible;
            brdTabNewFeatureBanner.Visibility = Visibility.Visible;
            if (wasHidden && animateBanner)
                FluentMotion.AnimatePageEnter(brdTabNewFeatureBanner);
        }
        else
        {
            brdTabNewFeatureBanner.Visibility = Visibility.Collapsed;
        }

        // 4. Direct persistent on-feature glowing spotlight halos & inline "✨ جديد" pills for the active latest release
        bool hwNew = currentHighlights.Any(h => h.TargetTag == "hw_hero");
        bool drivesNew = currentHighlights.Any(h => h.TargetTag == "drives_card");
        bool whatsNewCardNew = currentHighlights.Any(h => h.TargetTag == "whats_new_card");
        bool tweaksToolbarNew = currentHighlights.Any(h => h.TargetTag == "tweaks_toolbar");
        bool softwareHeroNew = currentHighlights.Any(h => h.TargetTag == "software_manager_hero");

        brdNewRibbonHw.Visibility = hwNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewRibbonHw, hwNew);
        FluentMotion.SetFeatureHighlightGlow(cardCpuHero, hwNew, Color.FromRgb(59, 130, 246));
        FluentMotion.SetFeatureHighlightGlow(cardGpuHero, hwNew, Color.FromRgb(139, 92, 246));
        FluentMotion.SetFeatureHighlightGlow(cardRamHero, hwNew, Color.FromRgb(6, 182, 212));
        FluentMotion.SetFeatureHighlightGlow(cardCoolHero, hwNew, Color.FromRgb(16, 185, 129));
        FluentMotion.SetFeatureHighlightGlow(cardGpusDetail, hwNew, Color.FromRgb(139, 92, 246));
        FluentMotion.SetFeatureHighlightGlow(cardFansDetail, hwNew, Color.FromRgb(16, 185, 129));

        brdNewPillDrives.Visibility = drivesNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillDrives, drivesNew);
        FluentMotion.SetFeatureHighlightGlow(cardDrivesStorage, drivesNew, Color.FromRgb(6, 182, 212));

        brdNewPillWhatsNew.Visibility = whatsNewCardNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillWhatsNew, whatsNewCardNew);
        FluentMotion.SetFeatureHighlightGlow(cardAboutWhatsNew, whatsNewCardNew, Color.FromRgb(139, 92, 246));

        brdNewPillTweaksBar.Visibility = tweaksToolbarNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillTweaksBar, tweaksToolbarNew);
        FluentMotion.SetFeatureHighlightGlow(cardTweaksToolbar, tweaksToolbarNew, Color.FromRgb(16, 185, 129));

        bool ramBoostNew = currentHighlights.Any(h => h.TargetTag == "ram_booster_card");
        brdNewPillRamBooster.Visibility = ramBoostNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillRamBooster, ramBoostNew);
        FluentMotion.SetFeatureHighlightGlow(cardRamBooster, ramBoostNew, Color.FromRgb(16, 185, 129));

        bool hotkeyNew = currentHighlights.Any(h => h.TargetTag == "hud_hotkey_card");
        FluentMotion.SetFeatureHighlightGlow(cardHudHotkey, hotkeyNew, Color.FromRgb(6, 182, 212));

        bool cloudBackupNew = currentHighlights.Any(h => h.TargetTag == "cloud_backup_card");
        brdNewPillCloudBackup.Visibility = cloudBackupNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillCloudBackup, cloudBackupNew);
        FluentMotion.SetFeatureHighlightGlow(cardCloudBackup, cloudBackupNew, Color.FromRgb(139, 92, 246));

        brdNewPillSoftware.Visibility = softwareHeroNew ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillSoftware, softwareHeroNew);

        bool deepUninstNew = currentHighlights.Any(h => h.TargetTag == "deep_uninstaller_bar");
        FluentMotion.SetFeatureHighlightGlow(cardDeepUninstallerBar, deepUninstNew, Color.FromRgb(239, 68, 68));

        bool drvHeroNew = currentHighlights.Any(h => h.TargetTag == "drivers_hero");
        bool drvOemNew = currentHighlights.Any(h => h.TargetTag == "drivers_oem_card");
        bool drvBackupNew = currentHighlights.Any(h => h.TargetTag == "drivers_backup_card");
        brdNewPillDrivers.Visibility = (drvHeroNew || drvOemNew || drvBackupNew) ? Visibility.Visible : Visibility.Collapsed;
        FluentMotion.SetNewBadgePulse(brdNewPillDrivers, drvHeroNew || drvOemNew || drvBackupNew);
        FluentMotion.SetFeatureHighlightGlow(cardDrvOemHub, drvOemNew, Color.FromRgb(59, 130, 246));
        FluentMotion.SetFeatureHighlightGlow(cardDrvBackup, drvBackupNew, Color.FromRgb(16, 185, 129));

        SyncTweakNewFlags();
    }

    private void SwitchToPage(int pageIndex, ReleaseFeatureHighlight? focusHighlight = null)
    {
        RadioButton targetNav = pageIndex switch
        {
            1 => navTweaks,
            2 => navHardware,
            3 => navCleanup,
            4 => navSoftware,
            5 => navDrivers,
            6 => navProfile,
            _ => navPolicies
        };
        targetNav.IsChecked = true;

        if (focusHighlight == null) return;

        _ = Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (focusHighlight.TargetTag == "drift_header")
                    dgDrift.BringIntoView();
                else if (focusHighlight.TargetTag == "drives_card")
                    cardDrivesStorage.BringIntoView();
                else if (focusHighlight.TargetTag == "hud_hotkey_card")
                    cardHudHotkey.BringIntoView();
                else if (focusHighlight.TargetTag == "ram_booster_card")
                    cardRamBooster.BringIntoView();
                else if (focusHighlight.TargetTag == "cloud_backup_card")
                {
                    rbProfTabBackup.IsChecked = true;
                    cardCloudBackup.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "software_manager_hero")
                {
                    rbSoftTabInstalled.IsChecked = true;
                    hdrSoftwareHero.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "software_appx")
                {
                    rbSoftTabAppx.IsChecked = true;
                    hdrSoftwareHero.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "deep_uninstaller_bar")
                {
                    rbSoftTabInstalled.IsChecked = true;
                    cardDeepUninstallerBar.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "drivers_hero")
                {
                    rbDrvTabUpdates.IsChecked = true;
                    hdrDriversHero.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "drivers_oem_catalog")
                {
                    rbDrvTabOemCatalog.IsChecked = true;
                    hdrDriversHero.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "drivers_oem_card")
                {
                    rbDrvTabDevices.IsChecked = true;
                    cardDrvOemHub.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "drivers_backup_card")
                {
                    rbDrvTabBackup.IsChecked = true;
                    cardDrvBackup.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "hw_hero")
                    ugHwHeroCards.BringIntoView();
                else if (focusHighlight.TargetTag == "pawnio_banner" && brdPawnIoBanner.Visibility == Visibility.Visible)
                    brdPawnIoBanner.BringIntoView();
                else if (focusHighlight.TargetTag == "whats_new_card")
                {
                    rbProfTabAbout.IsChecked = true;
                    cardAboutWhatsNew.BringIntoView();
                }
                else if (focusHighlight.TargetTag == "tweaks_toolbar")
                    cardTweaksToolbar.BringIntoView();
                else if (!string.IsNullOrWhiteSpace(focusHighlight.TweakId))
                {
                    var match = _tweaks.FirstOrDefault(t => t.Id.Equals(focusHighlight.TweakId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        dgTweaks.SelectedItem = match;
                        dgTweaks.ScrollIntoView(match);
                    }
                }
            }
            catch { }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void BtnDismissWhatsNew_Click(object sender, RoutedEventArgs e)
    {
        _settings.DismissedWhatsNewVersion = App.AppVersion;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        brdWhatsNewBanner.Visibility = Visibility.Collapsed;
    }

    private void BtnAckTabNewFeatures_Click(object sender, RoutedEventArgs e)
    {
        if (_currentlyDisplayedTabHighlightIds.Count > 0)
        {
            ReleaseHighlightsCatalog.MarkFeatureIdsSeen(_settings, _currentlyDisplayedTabHighlightIds);
            _currentlyDisplayedTabHighlightIds.Clear();
        }
        RefreshNewFeatureExperience(animateBanner: false);
    }

    private void BtnReplayNewTour_Click(object sender, RoutedEventArgs e)
    {
        ReleaseHighlightsCatalog.ReplayHighlightsTour(_settings);
        _settings.LastSeenVersion = App.AppVersion;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        RefreshNewFeatureExperience(animateBanner: true);
        AppendLog(L.T(
            "[ما الجديد] تمت إعادة تفعيل شارات «✨ جديد» وإضاءة الميزات الجديدة في جميع التبويبات.",
            "[What's New] Re-enabled '✨ NEW' badges and first-visit feature highlights across all tabs."));
    }

    private void BtnOpenWhatsNew_Click(object sender, RoutedEventArgs e)
    {
        var currentFeatureIds = new HashSet<string>(
            ReleaseHighlightsCatalog.GetCurrentReleaseHighlights(App.AppVersion).Select(f => f.Id),
            StringComparer.OrdinalIgnoreCase);

        var dlg = new Wpf.Ui.Controls.FluentWindow
        {
            Owner = this,
            Width = 720,
            Height = 560,
            MinWidth = 540,
            MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.Mica,
            WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference.Round,
            ExtendsContentIntoTitleBar = true,
            FlowDirection = FlowDirection,
            FontFamily = FontFamily,
            Title = L.T($"✨ ما الجديد في الإصدار v{App.AppVersion}", $"✨ What's New in v{App.AppVersion}")
        };
        WindowBoundsHelper.AttachResponsiveDialogBounds(dlg, this);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new Wpf.Ui.Controls.TitleBar
        {
            Title = dlg.Title,
            ShowMinimize = false,
            ShowMaximize = false,
            ShowClose = true,
            Height = 36
        };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        var intro = new TextBlock
        {
            Text = L.T(
                "هذه قائمة أبرز الميزات الجديدة المضافة حديثاً إلى التطبيق. اضغط على «انتقال للميزة» بجانب أي بند لفتح التبويب المخصص لها مباشرةً:",
                "Here are the latest features added to the application. Click 'Go to Feature' beside any item to jump straight to its tab:"),
            Foreground = Resources["FgSecondary"] as Brush,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(18, 8, 18, 10)
        };
        Grid.SetRow(intro, 1);
        root.Children.Add(intro);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(16, 0, 16, 8)
        };
        var itemsPanel = new StackPanel();
        var brushConv = new BrushConverter();

        foreach (var feat in ReleaseHighlightsCatalog.AllFeatures)
        {
            bool isUnseen = currentFeatureIds.Contains(feat.Id);
            var card = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(isUnseen ? 1.4 : 1.0),
                Padding = new Thickness(13, 11, 13, 11),
                Margin = new Thickness(0, 0, 0, 9),
                Background = Resources["BgCard"] as Brush,
                BorderBrush = isUnseen
                    ? (SolidColorBrush)brushConv.ConvertFromString(feat.GlowHex)!
                    : Resources["BorderCard"] as Brush
            };

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBox = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(9),
                Background = Resources["PurpleSoft"] as Brush,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new Wpf.Ui.Controls.SymbolIcon(feat.Icon)
                {
                    FontSize = 18,
                    Foreground = (SolidColorBrush)brushConv.ConvertFromString(feat.GlowHex)!
                }
            };
            Grid.SetColumn(iconBox, 0);
            rowGrid.Children.Add(iconBox);

            var textCol = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            var badgeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };

            var verPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 6, 2),
                Background = Resources["BadgeBg"] as Brush,
                Child = new TextBlock
                {
                    Text = $"v{feat.IntroducedInVersion}",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = Resources["BadgeFg"] as Brush
                }
            };
            badgeRow.Children.Add(verPill);

            var tabPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 6, 2),
                Background = Resources["BgCardInset"] as Brush,
                Child = new TextBlock
                {
                    Text = feat.TabName,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Resources["FgSecondary"] as Brush
                }
            };
            badgeRow.Children.Add(tabPill);

            if (isUnseen)
            {
                var newPill = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(0, 0, 0, 2),
                    Background = Resources["PurpleSoft"] as Brush,
                    Child = new TextBlock
                    {
                        Text = L.T("✨ جديد", "✨ NEW"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = Resources["PurpleFg"] as Brush
                    }
                };
                badgeRow.Children.Add(newPill);
            }
            textCol.Children.Add(badgeRow);

            textCol.Children.Add(new TextBlock
            {
                Text = feat.Title,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = Resources["FgPrimary"] as Brush,
                TextWrapping = TextWrapping.Wrap
            });
            textCol.Children.Add(new TextBlock
            {
                Text = feat.Description,
                FontSize = 12,
                Foreground = Resources["FgSecondary"] as Brush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetColumn(textCol, 1);
            rowGrid.Children.Add(textCol);

            var btnGo = new Wpf.Ui.Controls.Button
            {
                Content = L.T("انتقال للميزة", "Go to Feature"),
                Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.ArrowForward16),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
                Padding = new Thickness(10, 6, 10, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            var targetFeat = feat;
            btnGo.Click += (_, _) =>
            {
                dlg.Close();
                SwitchToPage(targetFeat.PageIndex, targetFeat);
            };
            Grid.SetColumn(btnGo, 2);
            rowGrid.Children.Add(btnGo);

            card.Child = rowGrid;
            itemsPanel.Children.Add(card);
        }

        scroll.Content = itemsPanel;
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);

        var footer = new DockPanel { Margin = new Thickness(16, 4, 16, 14) };

        var btnReplay = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إعادة تفعيل شارات «جديد»", "Replay 'NEW' Badges"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.FlashSparkle20),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            Padding = new Thickness(11, 6, 11, 6)
        };
        DockPanel.SetDock(btnReplay, Dock.Left);
        btnReplay.Click += (_, _) =>
        {
            BtnReplayNewTour_Click(sender, e);
            dlg.Close();
        };
        footer.Children.Add(btnReplay);

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var btnMarkAll = new Wpf.Ui.Controls.Button
        {
            Content = L.T("تحديد الكل كمقروء", "Mark All Seen"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Checkmark16),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(11, 6, 11, 6)
        };
        btnMarkAll.Click += (_, _) =>
        {
            ReleaseHighlightsCatalog.MarkFeatureIdsSeen(_settings, ReleaseHighlightsCatalog.AllFeatures.Select(f => f.Id));
            _settings.DismissedWhatsNewVersion = App.AppVersion;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshNewFeatureExperience(animateBanner: false);
            dlg.Close();
        };
        rightBtns.Children.Add(btnMarkAll);

        var btnClose = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إغلاق", "Close"),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            Padding = new Thickness(16, 6, 16, 6)
        };
        btnClose.Click += (_, _) => dlg.Close();
        rightBtns.Children.Add(btnClose);
        footer.Children.Add(rightBtns);

        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        dlg.Content = root;
        dlg.ShowDialog();
    }

    private void BtnToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme(_settings.Theme != "Dark");
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private void BtnToggleLang_Click(object sender, RoutedEventArgs e)
    {
        ApplyLanguage(L.IsEn ? "ar" : "en", save: true, refreshCollections: true);
        AppendLog(L.T("[اللغة] تم التبديل إلى العربية.", "[Language] Switched to English."));
    }

    private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
    {
        _logExpanded = !_logExpanded;
        if (_logExpanded)
        {
            double targetH = Math.Clamp(_settings.LayoutSizes?.LogDrawerHeight ?? 132.0, 64.0, 440.0);
            brdLogContainer.Visibility = Visibility.Visible;
            splitLogDrawer.Visibility = Visibility.Visible;
            rowLogDrawer.MinHeight = 64;
            rowLogDrawer.Height = new GridLength(targetH);
        }
        else
        {
            if (rowLogDrawer.ActualHeight >= 64)
            {
                _settings.LayoutSizes ??= new LayoutSizesSettings();
                _settings.LayoutSizes.LogDrawerHeight = Math.Round(rowLogDrawer.ActualHeight, 0);
            }
            rowLogDrawer.MinHeight = 0;
            rowLogDrawer.Height = new GridLength(0);
            splitLogDrawer.Visibility = Visibility.Collapsed;
            brdLogContainer.Visibility = Visibility.Collapsed;
        }
        txtToggleLog.Text = _logExpanded
            ? L.T("إخفاء السجل", "Hide Log")
            : L.T("إظهار السجل", "Show Log");
        iconToggleLog.Symbol = _logExpanded
            ? Wpf.Ui.Controls.SymbolRegular.ChevronDown20
            : Wpf.Ui.Controls.SymbolRegular.ChevronUp20;
    }

    // ==================== AUTHOR & QUICK DIAGNOSTIC SHORTCUTS ====================
    private void CopyAuthorEmailToClipboard()
    {
        Clipboard.SetText(App.AuthorEmail);
        AppendLog(L.T($"[تم النسخ] تم نسخ بريد المطوّر ({App.AuthorName}): {App.AuthorEmail}",
                      $"[Copied] Developer email copied ({App.AuthorName}): {App.AuthorEmail}"));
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

    // ==================== UI POPULATION & LIVE HARDWARE TELEMETRY ====================
    private void UpdateHwTimerInterval()
    {
        if (_hwTimer == null) return;
        bool onMonitorTab = pageHardware != null && pageHardware.Visibility == Visibility.Visible;
        _hwTimer.Interval = onMonitorTab ? TimeSpan.FromSeconds(2.2) : TimeSpan.FromSeconds(5.5);
    }

    private async void HwTimer_Tick(object? sender, EventArgs e)
    {
        if (_isBusy || _hwPollInFlight || WindowState == WindowState.Minimized) return;
        if (chkLiveHwPolling?.IsChecked != true) return;
        await PollHardwareTelemetryOnceAsync();
    }

    private async Task PollHardwareTelemetryOnceAsync()
    {
        if (_hwPollInFlight || _isBusy) return;
        _hwPollInFlight = true;
        try
        {
            var snap = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
            UpdateHardwareDashboard(snap, pushSparklines: true);
        }
        catch { }
        finally { _hwPollInFlight = false; }
    }

    private void UpdateHealthCards(SystemHealthSnapshot snap)
    {
        _lastHealthSnap = snap;
        double ramPct = Math.Clamp(snap.RamPercent, 0, 100);
        txtCardRam.Text = $"{snap.UsedRamGB} / {snap.TotalRamGB} GB";
        txtCardRamPct.Text = L.T($"النسبة المستهلكة: {snap.RamPercent}%", $"Usage: {snap.RamPercent}%");
        pbCardRam.Value = ramPct;
        pbMiniRam.Value = ramPct;
        txtCardProcs.Text = L.T($"العمليات: {snap.Processes}", $"Procs: {snap.Processes}");
        string aiState = snap.WSAIFabric == "غير موجودة" && L.IsEn
            ? "Not installed"
            : snap.WSAIFabric == "Not installed" && !L.IsEn
                ? "غير موجودة"
                : snap.WSAIFabric;
        txtCardAiSvc.Text = $"WSAIFabricSvc: {aiState}";
        txtCardCFree.Text = L.T($"الحر على C: {snap.CFreeGB} GB", $"C: Free: {snap.CFreeGB} GB");
        txtRamMiniHeader.Text = L.T(
            $"الرام: {snap.UsedRamGB} GB ({snap.RamPercent}%)  |  عمليات: {snap.Processes}",
            $"RAM: {snap.UsedRamGB} GB ({snap.RamPercent}%)  |  Procs: {snap.Processes}");
    }

    private static (string BgKey, string FgKey) GetThermalResourceKeys(double? tempC)
    {
        if (!tempC.HasValue) return ("BadgeBg", "FgSecondary");
        if (tempC.Value >= 80.0) return ("DangerSoft", "DangerBrush");
        if (tempC.Value >= 65.0) return ("WarningBg", "WarningFg");
        return ("SuccessSoft", "SuccessBrush");
    }

    private void UpdateHardwareDashboard(HardwareTelemetrySnapshot snap, bool pushSparklines = true)
    {
        _lastHwSnap = snap;

        // 1. System Identity & Uptime Strip
        string biosPart = !string.IsNullOrWhiteSpace(_lastGpuOemProfile?.CurrentBiosVersion)
            ? $"  •  BIOS {_lastGpuOemProfile.CurrentBiosVersion}"
            : "";
        txtSysCpuBanner.Text = $"{snap.CpuName} ({snap.LogicalCores}T)  •  {snap.OsVersionText}{biosPart}";
        txtSysUptimeBanner.Text = L.T($"مدة التشغيل: {snap.UptimeText}", $"Uptime: {snap.UptimeText}");
        txtCardProcs.Text = L.T($"العمليات: {snap.Processes}", $"Procs: {snap.Processes}");
        string aiState = snap.WSAIFabric == "غير موجودة" && L.IsEn
            ? "Not installed"
            : snap.WSAIFabric == "Not installed" && !L.IsEn
                ? "غير موجودة"
                : snap.WSAIFabric;
        txtCardAiSvc.Text = $"WSAIFabricSvc: {aiState}";

        // PawnIO signed driver hint banner
        brdPawnIoBanner.Visibility = (!_pawnIoBannerDismissed && snap.NeedsPawnIoHint)
            ? Visibility.Visible
            : Visibility.Collapsed;

        // 2. Hero Card 1: CPU
        txtCardCpuLoad.Text = $"{snap.CpuLoadPercent:F0}%";
        txtCardCpuTemp.Text = snap.CpuTempC.HasValue
            ? (snap.CpuTempSource == "ACPI" ? $"{snap.CpuTempC.Value:F0}°C ACPI" : $"{snap.CpuTempC.Value:F0}°C")
            : L.T("يحتاج PawnIO", "Needs PawnIO");
        var (cpuBg, cpuFg) = GetThermalResourceKeys(snap.CpuTempC);
        brdCpuTempPill.SetResourceReference(Border.BackgroundProperty, cpuBg);
        txtCardCpuTemp.SetResourceReference(TextBlock.ForegroundProperty, cpuFg);

        var cpuParts = new List<string>();
        if (snap.CpuClockMHz is > 0) cpuParts.Add($"{snap.CpuClockMHz.Value / 1000.0:F2} GHz");
        if (snap.CpuPowerWatts is > 0) cpuParts.Add($"{snap.CpuPowerWatts.Value:F0}W");
        cpuParts.Add($"{snap.LogicalCores}T");
        txtCardCpuDetails.Text = string.Join("  •  ", cpuParts);
        if (pushSparklines) sparkCpu.PushValue(snap.CpuLoadPercent);

        // 3. Hero Card 2: Primary GPU
        var primaryGpu = snap.Gpus.FirstOrDefault();
        if (primaryGpu != null)
        {
            txtCardGpuTemp.Text = primaryGpu.TempText;
            var (gpuBg, gpuFg) = GetThermalResourceKeys(primaryGpu.TemperatureC);
            brdGpuTempPill.SetResourceReference(Border.BackgroundProperty, gpuBg);
            txtCardGpuTemp.SetResourceReference(TextBlock.ForegroundProperty, gpuFg);

            txtCardGpuLoad.Text = primaryGpu.LoadPercent.HasValue ? $"{primaryGpu.LoadPercent.Value:F0}%" : primaryGpu.Vendor;
            txtCardGpuName.Text = primaryGpu.Name;
            if (pushSparklines) sparkGpu.PushValue(primaryGpu.LoadPercent ?? (primaryGpu.TemperatureC ?? 0));
        }
        else
        {
            txtCardGpuTemp.Text = "—";
            txtCardGpuLoad.Text = "—";
            txtCardGpuName.Text = L.T("لم يُكتشف كرت شاشة مدعوم", "No supported GPU detected");
        }

        // 4. Hero Card 3: RAM
        double ramPct = Math.Clamp(snap.RamPercent, 0, 100);
        txtCardRam.Text = $"{snap.UsedRamGB} / {snap.TotalRamGB} GB";
        txtCardRamPct.Text = L.T($"المستهلك: {snap.RamPercent}%  •  عمليات: {snap.Processes}", $"Used: {snap.RamPercent}%  •  Procs: {snap.Processes}");
        pbCardRam.Value = ramPct;
        pbMiniRam.Value = ramPct;
        if (pushSparklines) sparkRam.PushValue(ramPct);

        // 5. Hero Card 4: Cooling Fans & Battery Health
        var fastestFan = snap.Fans.OrderByDescending(f => f.Rpm ?? 0).ThenByDescending(f => f.Percent ?? 0).FirstOrDefault();
        if (fastestFan != null)
            txtCardCoolingMain.Text = fastestFan.DisplayValue;
        else if (snap.Battery.IsPresent && snap.Battery.ChargePercent.HasValue)
            txtCardCoolingMain.Text = $"{snap.Battery.ChargePercent.Value}%";
        else
            txtCardCoolingMain.Text = L.T("هادئ / تلقائي", "Quiet / Auto");

        if (snap.Battery.IsPresent)
        {
            string pwrState = snap.Battery.IsCharging
                ? L.T("شحن", "Charging")
                : snap.Battery.IsPluggedIn ? L.T("على الشاحن", "AC") : L.T("بطارية", "Battery");
            string chgStr = snap.Battery.ChargePercent.HasValue ? $"{snap.Battery.ChargePercent.Value}% ({pwrState})" : pwrState;
            string healthStr = snap.Battery.HealthPercent.HasValue
                ? L.T($" • الصحة: {snap.Battery.HealthPercent.Value:F0}%", $" • Health: {snap.Battery.HealthPercent.Value:F0}%")
                : "";
            string wattStr = snap.Battery.PowerRateWatts is > 0 ? $" • {snap.Battery.PowerRateWatts.Value:F1}W" : "";
            txtCardBatteryStatus.Text = L.T($"البطارية: {chgStr}{healthStr}{wattStr}", $"Battery: {chgStr}{healthStr}{wattStr}");
        }
        else
        {
            txtCardBatteryStatus.Text = L.T(
                $"المراوح المرصودة: {snap.Fans.Count}  •  طاقة AC مكتبية",
                $"Detected fans: {snap.Fans.Count}  •  Desktop AC Power");
        }

        var cDrive = snap.Drives.FirstOrDefault(d => d.DriveLetter.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                     ?? snap.Drives.FirstOrDefault();
        txtCardCFree.Text = cDrive != null
            ? L.T($"الحر على \u2066{cDrive.DriveLetter}\u2069 {cDrive.FreeGB:F1} GB ({snap.Drives.Count} أقراص)",
                  $"{cDrive.DriveLetter} Free: {cDrive.FreeGB:F1} GB ({snap.Drives.Count} drives)")
            : "—";

        // 6. Sidebar Mini Telemetry Live Summary
        txtRamMiniHeader.Text = L.T(
            $"الرام: {snap.UsedRamGB} GB ({snap.RamPercent}%)  |  عمليات: {snap.Processes}",
            $"RAM: {snap.UsedRamGB} GB ({snap.RamPercent}%)  |  Procs: {snap.Processes}");
        string miniCpu = snap.CpuTempC.HasValue ? $"CPU {snap.CpuLoadPercent:F0}% ({snap.CpuTempC.Value:F0}°C)" : $"CPU {snap.CpuLoadPercent:F0}%";
        string miniGpu = primaryGpu?.TemperatureC.HasValue == true ? $"  •  GPU {primaryGpu.TemperatureC.Value:F0}°C" : "";
        txtThermalMiniHeader.Text = miniCpu + miniGpu;

        // 7. Dynamic Multi-GPU, Fans & Per-Drive Lists
        RenderGpusList(snap.Gpus);
        RenderFansList(snap.Fans, snap.IsPawnIoInstalled);
        RenderDrivesList(snap.Drives);
    }

    private void RenderGpusList(List<GpuTelemetryItem> gpus)
    {
        pnlGpusList.Children.Clear();
        if (gpus.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = L.T("لم يتم رصد كروت شاشة متوافقة بعد.", "No compatible GPU sensors detected yet."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            pnlGpusList.Children.Add(empty);
            return;
        }

        foreach (var gpu in gpus)
        {
            var tile = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 7)
            };
            tile.SetResourceReference(Border.BackgroundProperty, "BgCardInset");
            tile.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };

            var tempPill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(tempPill, Dock.Right);
            var (tBg, tFg) = GetThermalResourceKeys(gpu.TemperatureC);
            tempPill.SetResourceReference(Border.BackgroundProperty, tBg);
            var tempTxt = new TextBlock
            {
                Text = gpu.HotspotC.HasValue && gpu.TemperatureC.HasValue
                    ? $"{gpu.TemperatureC.Value:F0}°C (Hot {gpu.HotspotC.Value:F0}°C)"
                    : gpu.TempText,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                FlowDirection = FlowDirection.LeftToRight
            };
            tempTxt.SetResourceReference(TextBlock.ForegroundProperty, tFg);
            tempPill.Child = tempTxt;
            top.Children.Add(tempPill);

            var nameTxt = new TextBlock
            {
                Text = gpu.Name,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 8, 0)
            };
            nameTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
            top.Children.Add(nameTxt);
            sp.Children.Add(top);

            var detailsTxt = new TextBlock
            {
                Text = gpu.SummaryLine,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            detailsTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            sp.Children.Add(detailsTxt);

            tile.Child = sp;
            pnlGpusList.Children.Add(tile);
        }
    }

    private void RenderFansList(List<FanTelemetryItem> fans, bool pawnIoInstalled)
    {
        pnlFansList.Children.Clear();
        if (fans.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = pawnIoInstalled
                    ? L.T("المراوح في وضع السكون (0 RPM / Zero-RPM) أو اللابتوب يخفي قراءة EC عن النظام.",
                          "Fans are at 0 RPM (Zero-RPM quiet mode) or this laptop EC does not expose RPMs.")
                    : L.T("لم تُرصد سرعات مراوح حالياً — ثبّت PawnIO الموقّع بالأعلى لقراءة مراوح اللوحة/المعالج إن كان جهازك يدعمها.",
                          "No fan RPM sensors exposed yet — install signed PawnIO above to read motherboard/CPU fans if supported."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            pnlFansList.Children.Add(empty);
            return;
        }

        foreach (var fan in fans)
        {
            var tile = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 7)
            };
            tile.SetResourceReference(Border.BackgroundProperty, "BgCardInset");
            tile.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

            var rpmTxt = new TextBlock
            {
                Text = fan.DisplayValue,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                FlowDirection = FlowDirection.LeftToRight,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(rpmTxt, Dock.Right);
            rpmTxt.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            top.Children.Add(rpmTxt);

            var nameTxt = new TextBlock
            {
                Text = $"{fan.Name}  ({fan.Source})",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 8, 0)
            };
            nameTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
            top.Children.Add(nameTxt);
            sp.Children.Add(top);

            var bar = new ProgressBar
            {
                Height = 5,
                Minimum = 0,
                Maximum = 100,
                Value = fan.BarPercent
            };
            sp.Children.Add(bar);

            tile.Child = sp;
            pnlFansList.Children.Add(tile);
        }
    }

    private void RenderDrivesList(List<DriveStorageItem> drives)
    {
        pnlDrivesList.Children.Clear();
        bool hasBaseline = HardwareTelemetryService.BaselineCapturedAt.HasValue;
        btnClearBaseline.Visibility = hasBaseline ? Visibility.Visible : Visibility.Collapsed;
        brdBaselineBadge.Visibility = hasBaseline ? Visibility.Visible : Visibility.Collapsed;
        if (hasBaseline)
        {
            txtBaselineBadge.Text = L.T(
                $"نقطة المقارنة (قبل): {HardwareTelemetryService.BaselineCapturedAt:HH:mm:ss}",
                $"Baseline (Before): {HardwareTelemetryService.BaselineCapturedAt:HH:mm:ss}");
        }

        if (drives.Count == 0) return;

        var conv = new BrushConverter();
        foreach (var drv in drives)
        {
            var tile = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 10, 13, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            tile.SetResourceReference(Border.BackgroundProperty, "BgCardInset");
            tile.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");

            var sp = new StackPanel();

            // Row 1: Drive title + Temp / Health badges
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var badgesPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badgesPanel, Dock.Right);

            if (drv.HasTemperature)
            {
                var (tb, tf) = GetThermalResourceKeys(drv.TemperatureC);
                var tBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(6, 0, 0, 0) };
                tBadge.SetResourceReference(Border.BackgroundProperty, tb);
                var tTxt = new TextBlock { Text = drv.TempText, FontSize = 11.5, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight };
                tTxt.SetResourceReference(TextBlock.ForegroundProperty, tf);
                tBadge.Child = tTxt;
                badgesPanel.Children.Add(tBadge);
            }

            if (drv.HasHealth)
            {
                var hBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(6, 0, 0, 0) };
                hBadge.SetResourceReference(Border.BackgroundProperty, "BadgeBg");
                var hTxt = new TextBlock { Text = drv.HealthText, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
                hTxt.SetResourceReference(TextBlock.ForegroundProperty, "BadgeFg");
                hBadge.Child = hTxt;
                badgesPanel.Children.Add(hBadge);
            }
            top.Children.Add(badgesPanel);

            var titleTxt = new TextBlock
            {
                Text = $"{drv.TitleText}  —  {drv.DriveTypeName}",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            titleTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
            top.Children.Add(titleTxt);
            sp.Children.Add(top);

            // Row 2: Color-coded usage progress bar
            var barBg = new Border { Height = 7, CornerRadius = new CornerRadius(4), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 5) };
            barBg.SetResourceReference(Border.BackgroundProperty, "BorderSubtle");
            var barGrid = new Grid { FlowDirection = FlowDirection.LeftToRight };
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.5, drv.UsedPercent), GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.1, 100.0 - drv.UsedPercent), GridUnitType.Star) });
            var barFill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = (SolidColorBrush)conv.ConvertFromString(drv.BarColorHex)!
            };
            Grid.SetColumn(barFill, 0);
            barGrid.Children.Add(barFill);
            barBg.Child = barGrid;
            sp.Children.Add(barBg);

            // Row 3: Space summary
            var spaceTxt = new TextBlock
            {
                Text = drv.SpaceText,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            spaceTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            sp.Children.Add(spaceTxt);

            // Row 4: Before -> After Cleanup Comparison Pill (when baseline exists)
            if (drv.HasBaseline)
            {
                var deltaBorder = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 6, 0, 0),
                    BorderThickness = new Thickness(0.8)
                };
                bool positiveGain = drv.DeltaFreedMB is > 0.5;
                deltaBorder.SetResourceReference(Border.BackgroundProperty, positiveGain ? "SuccessSoft" : "BadgeBg");
                deltaBorder.SetResourceReference(Border.BorderBrushProperty, positiveGain ? "SuccessBrush" : "AccentBrush");

                var deltaTxt = new TextBlock
                {
                    Text = drv.BeforeAfterText,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                };
                deltaTxt.SetResourceReference(TextBlock.ForegroundProperty, positiveGain ? "SuccessBrush" : "AccentBright");
                deltaBorder.Child = deltaTxt;
                sp.Children.Add(deltaBorder);
            }

            tile.Child = sp;
            pnlDrivesList.Children.Add(tile);
        }
    }

    private void PopulateDrift(List<DriftItem> list, bool logResult = true)
    {
        _driftItems.Clear();
        foreach (var d in list) _driftItems.Add(d);
        ApplyDriftSort();
        int drifted = list.Count(x => x.StatusCode == "DRIFT");
        txtBadgeDriftNav.Text = drifted > 0 ? $"! {drifted}" : $"{list.Count} ✓";
        badgeDriftNav.SetResourceReference(Border.BackgroundProperty, drifted > 0 ? "DangerSoft" : "SuccessSoft");
        txtBadgeDriftNav.SetResourceReference(TextBlock.ForegroundProperty, drifted > 0 ? "DangerBrush" : "SuccessBrush");

        if (!logResult) return;
        AppendLog(drifted > 0
            ? L.T($"[فحص الأقفال] تم رصد {drifted} بند/قفل مكسور أو غير مفعّل.",
                  $"[Drift Audit] Detected {drifted} drifted or disabled lock(s).")
            : L.T("[فحص الأقفال] ممتاز! جميع الأقفال الـ 12 سليمة وEdge محذوف.",
                  "[Drift Audit] All 12 locks are healthy and Edge is removed."));
    }

    private void ApplyDriftSort()
    {
        GridSortHelper.ApplySort(_driftView, GridSortHelper.SelectedTag(cmbDriftSort, "StatusSortRank"), _driftSortDesc, "Item", false);
        GridSortHelper.UpdateDirectionButton(btnDriftSortDir, _driftSortDesc);
    }

    private void DriftSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyDriftSort();
    }

    private void DriftSortDir_Click(object sender, RoutedEventArgs e)
    {
        _driftSortDesc = !_driftSortDesc;
        ApplyDriftSort();
    }

    private void ApplyAppsSort()
    {
        GridSortHelper.ApplySort(_appsView, GridSortHelper.SelectedTag(cmbAppsSort, "InstallDateSortKey"), _appsSortDesc, "Friendly", false);
        GridSortHelper.UpdateDirectionButton(btnAppsSortDir, _appsSortDesc);
    }

    private void AppsSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyAppsSort();
    }

    private void AppsSortDir_Click(object sender, RoutedEventArgs e)
    {
        _appsSortDesc = !_appsSortDesc;
        ApplyAppsSort();
    }

    private void ApplyTweaksSort()
    {
        GridSortHelper.ApplySort(_tweaksView, GridSortHelper.SelectedTag(cmbTweaksSort, "Category"), _tweaksSortDesc, "Title", false);
        GridSortHelper.UpdateDirectionButton(btnTweaksSortDir, _tweaksSortDesc);
    }

    private void TweaksSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyTweaksSort();
    }

    private void TweaksSortDir_Click(object sender, RoutedEventArgs e)
    {
        _tweaksSortDesc = !_tweaksSortDesc;
        ApplyTweaksSort();
    }

    private void PopulateApps(AppScanResult scan, bool autoSelectSafe)
    {
        _lastDbVersion = scan.DbVersion;
        txtDbVersionHeader.Text = L.T($"قاعدة التطبيقات: {scan.DbVersion}", $"Apps DB: {scan.DbVersion}");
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
        AppendLog(L.T($"[تم] تم رصد {scan.Apps.Count} حزمة تطبيق على الجهاز.",
                      $"[OK] Detected {scan.Apps.Count} AppX packages on this PC."));
    }

    private void AppItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressDangerCheck || e.PropertyName != nameof(InstalledAppItem.Selected)) return;
        if (sender is InstalledAppItem item && item.Selected && item.RiskCode == "DANGER")
        {
            var ans = System.Windows.MessageBox.Show(
                L.T($"تحذير خطير: التطبيق «{item.Friendly}» مصنّف [خطر]!\nالسبب: {item.Note}\n\nحذفه قد يعطّل المتجر أو أمن ويندوز أو الألعاب. هل أنت متأكد من تحديده؟",
                    $"Danger Warning: \"{item.Friendly}\" is rated [Danger]!\nReason: {item.Note}\n\nRemoving it may break the Store, Windows Security, or gaming. Are you sure you want to select it?"),
                L.T("تحذير خطورة عالية", "High Risk Warning"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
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
        txtAppsStats.Text = L.T(
            $"الإجمالي: {tot}  |  آمن: {safe}  |  حذر: {caut}  |  خطر: {dang}  |  غير معروف: {unk}  |  المحدد للحذف: {sel}",
            $"Total: {tot}  |  Safe: {safe}  |  Caution: {caut}  |  Danger: {dang}  |  Unknown: {unk}  |  Selected: {sel}");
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
        foreach (var old in _tweaks) old.PropertyChanged -= TweakItem_PropertyChanged;
        _tweaks.Clear();
        foreach (var t in list)
        {
            t.PropertyChanged += TweakItem_PropertyChanged;
            _tweaks.Add(t);
        }
        SyncTweakNewFlags();
        _tweaksView.Refresh();
        UpdateTweaksStats();
    }

    private void TweakItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemTweakItem.Selected))
            UpdateTweaksStats();
    }

    private void UpdateTweaksStats()
    {
        int applied = _tweaks.Count(t => t.IsApplied);
        int rec = _tweaks.Count(t => t.IsDefault);
        int opt = _tweaks.Count - rec;
        int sel = _tweaks.Count(t => t.Selected);
        txtTweaksStats.Text = L.T(
            $"المطبّق حالياً على جهازك: {applied} من أصل {_tweaks.Count} تعديلاً ({rec} موصى به + {opt} اختياري)  |  المحدد حالياً: {sel}",
            $"Currently applied on this PC: {applied} of {_tweaks.Count} tweaks ({rec} recommended + {opt} optional)  |  Selected: {sel}");
        txtBadgeTweaksNav.Text = _tweaks.Count > 0 ? _tweaks.Count.ToString() : "39";
    }

    private static bool IsInsideVisualType<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null)
        {
            if (source is T) return true;
            source = source is Visual || source is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    /// <summary>
    /// Single-click toggle on any row in dgTweaks or dgApps without requiring double-click.
    /// Direct clicks on the CheckBox itself are handled natively in 1 click (never double-toggled).
    /// </summary>
    private void DgSelectableRow_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1) return;
        if (IsInsideVisualType<CheckBox>(e.OriginalSource as DependencyObject)) return;
        if (sender is not DataGridRow row) return;

        if (row.Item is SystemTweakItem tweak)
        {
            tweak.Selected = !tweak.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
        else if (row.Item is InstalledAppItem app)
        {
            app.Selected = !app.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
        else if (row.Item is ManagedPackageItem pkg)
        {
            pkg.Selected = !pkg.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
        else if (row.Item is StarterPackAppItem pack)
        {
            pack.Selected = !pack.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
        else if (row.Item is DriverUpdateItem drv)
        {
            drv.Selected = !drv.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
        else if (row.Item is DriverStorePackageItem storePkg && storePkg.IsSafeToDelete && !storePkg.IsInUse)
        {
            storePkg.Selected = !storePkg.Selected;
            row.IsSelected = true;
            e.Handled = true;
        }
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
        string notes = (upd.Changelog ?? "")
            .Replace("**", "")
            .Replace("`", "")
            .Split('\n')[0]
            .Trim();
        txtUpdateBannerTitle.Text = L.T(
            $"يتوفر إصدار جديد: v{upd.RemoteVersion}  (الإصدار الحالي: v{App.AppVersion})",
            $"New version available: v{upd.RemoteVersion}  (Current: v{App.AppVersion})");
        txtUpdateBannerMsg.Text = notes;
        txtUpdateBannerMsg.Visibility = string.IsNullOrEmpty(notes) ? Visibility.Collapsed : Visibility.Visible;

        bool wasHidden = brdUpdateBanner.Visibility != Visibility.Visible;
        brdUpdateBanner.Visibility = Visibility.Visible;
        if (wasHidden && IsLoaded)
            FluentMotion.AnimatePageEnter(brdUpdateBanner);
    }

    private async Task RunSafetyNetAsync()
    {
        if (chkAutoRegBackup.IsChecked == true)
            await BackupAndProfileService.NewRegistrySnapshotBackupAsync(RuntimePaths.BackupsDir, AppendLog);
        if (chkAutoRestorePoint.IsChecked == true)
            await BackupAndProfileService.NewSafetyRestorePointAsync(AppendLog);
    }

    private void AutoCheckNewPostUpdateTweaksOnly()
    {
        // Always auto-check tweaks belonging to the active latest release on every launch;
        // when a newer update arrives, old release tweaks automatically clear and only the new release's tweaks get checked.
        var currentTweakIds = ReleaseHighlightsCatalog.GetCurrentReleaseTweakIds(App.AppVersion);
        int newlySelected = 0;

        foreach (var t in _tweaks)
        {
            bool isCurrentNew = currentTweakIds.Contains(t.Id);
            t.IsNewFeature = isCurrentNew;
            if (isCurrentNew && t.IsDefault)
            {
                t.Selected = true;
                newlySelected++;
            }
        }

        if (newlySelected > 0)
        {
            UpdateTweaksStats();
            string activeVer = ReleaseHighlightsCatalog.GetActiveLatestVersion(App.AppVersion);
            AppendLog(L.T(
                $"[تحديث v{activeVer}] تم وضع علامة التحديد تلقائياً على {newlySelected} تعديلاً جديداً خاصاً بالتحديث الحالي (تنتقل تلقائياً للجديد عند صدور تحديث أحدث؛ واضغط «⭐ المستحسن» متى أردت تحديد بروفايلك الكامل).",
                $"[Update v{activeVer}] Auto-checked {newlySelected} new tweak(s) from the current release (automatically shifts to newer items on the next update; click '⭐ Recommended' anytime for your full preset)."));
        }
    }

    private void LoadHudHotkeyIntoUi()
    {
        if (chkHudHotkeyEnabled == null || btnRecordHudHotkey == null || txtHudHotkeyStatus == null) return;
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        var ov = _settings.HardwareOverlay;
        if (ov.HotkeyVirtualKey <= 0)
        {
            ov.HotkeyModifiers = GlobalHotkeyHelper.DefaultModifiers;
            ov.HotkeyVirtualKey = GlobalHotkeyHelper.DefaultVirtualKey;
        }

        _suppressHotkeyToggle = true;
        chkHudHotkeyEnabled.IsChecked = ov.HotkeyEnabled;
        _suppressHotkeyToggle = false;

        string combo = GlobalHotkeyHelper.FormatHotkey(ov.HotkeyModifiers, ov.HotkeyVirtualKey);
        if (!_isRecordingHudHotkey)
            btnRecordHudHotkey.Content = combo;

        UpdateHudHotkeyStatusBadge();
    }

    private void UpdateHudHotkeyStatusBadge()
    {
        if (txtHudHotkeyStatus == null || brdHudHotkeyStatus == null || cardSidebarLiveHealth == null) return;
        var ov = _settings.HardwareOverlay ?? new HardwareOverlaySettings();
        string combo = GlobalHotkeyHelper.FormatHotkey(ov.HotkeyModifiers, ov.HotkeyVirtualKey);

        if (!ov.HotkeyEnabled)
        {
            brdHudHotkeyStatus.SetResourceReference(Border.BackgroundProperty, "RowUnknownBg");
            txtHudHotkeyStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            txtHudHotkeyStatus.Text = L.T("معطّل", "Disabled");
            cardSidebarLiveHealth.ToolTip = L.T("اضغط لفتح/إغلاق عرض شاشة مراقبة FPS", "Click to toggle FPS Monitor HUD");
        }
        else if (_hudHotkeyRegistered)
        {
            brdHudHotkeyStatus.SetResourceReference(Border.BackgroundProperty, "SuccessSoft");
            txtHudHotkeyStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            txtHudHotkeyStatus.Text = L.T($"● مفعّل ({combo})", $"● Active ({combo})");
            cardSidebarLiveHealth.ToolTip = L.T($"اضغط أو اضغط ({combo}) لإظهار/إخفاء شاشة مراقبة FPS", $"Click or press ({combo}) to toggle FPS Monitor HUD");
        }
        else
        {
            brdHudHotkeyStatus.SetResourceReference(Border.BackgroundProperty, "WarningBg");
            txtHudHotkeyStatus.SetResourceReference(TextBlock.ForegroundProperty, "WarningFg");
            txtHudHotkeyStatus.Text = L.T("⚠️ محجوز — اختر غيره", "⚠️ In use — pick another");
            cardSidebarLiveHealth.ToolTip = L.T("اضغط لفتح/إغلاق عرض شاشة مراقبة FPS", "Click to toggle FPS Monitor HUD");
        }
    }

    private void RegisterHudGlobalHotkey(bool logResult)
    {
        var ov = _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!ov.HotkeyEnabled)
        {
            GlobalHotkeyHelper.Unregister(hwnd);
            _hudHotkeyRegistered = false;
            UpdateHudHotkeyStatusBadge();
            if (logResult)
                AppendLog(L.T("[اختصار FPS] تم تعطيل اختصار الكيبورد العام.", "[FPS Hotkey] Global hotkey disabled."));
            return;
        }

        if (ov.HotkeyVirtualKey <= 0)
        {
            ov.HotkeyModifiers = GlobalHotkeyHelper.DefaultModifiers;
            ov.HotkeyVirtualKey = GlobalHotkeyHelper.DefaultVirtualKey;
        }

        bool ok = GlobalHotkeyHelper.Register(hwnd, ov.HotkeyModifiers, ov.HotkeyVirtualKey);
        _hudHotkeyRegistered = ok;
        UpdateHudHotkeyStatusBadge();

        string combo = GlobalHotkeyHelper.FormatHotkey(ov.HotkeyModifiers, ov.HotkeyVirtualKey);
        if (logResult)
        {
            AppendLog(ok
                ? L.T($"[اختصار FPS] تم تفعيل الاختصار العام ({combo}) لإظهار/إخفاء شاشة مراقبة FPS من أي مكان.",
                      $"[FPS Hotkey] Global hotkey ({combo}) registered to toggle the FPS Monitor HUD anywhere.")
                : L.T($"[تنبيه اختصار FPS] الاختصار ({combo}) مستخدم من برنامج آخر على النظام — اختر اختصاراً مختلفاً.",
                      $"[FPS Hotkey Warning] Shortcut ({combo}) is already in use by another app — choose a different combo."));
        }
    }

    private void ChkHudHotkeyEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressHotkeyToggle || !IsLoaded) return;
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        _settings.HardwareOverlay.HotkeyEnabled = chkHudHotkeyEnabled.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        RegisterHudGlobalHotkey(logResult: true);
    }

    private void BtnRecordHudHotkey_Click(object sender, RoutedEventArgs e)
    {
        _isRecordingHudHotkey = true;
        btnRecordHudHotkey.Content = L.T("اضغط الاختصار... (Esc إلغاء)", "Press keys... (Esc cancel)");
        btnRecordHudHotkey.Appearance = Wpf.Ui.Controls.ControlAppearance.Caution;
        btnRecordHudHotkey.Focus();
    }

    private void BtnRecordHudHotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingHudHotkey) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            StopRecordingHudHotkey();
            return;
        }
        if (GlobalHotkeyHelper.IsModifierKey(key)) return;

        uint mods = GlobalHotkeyHelper.GetModifiersFromKeyboard(Keyboard.Modifiers);
        if (!GlobalHotkeyHelper.IsValidCombo(mods, key))
        {
            txtHudHotkeyStatus.Text = L.T("⚠️ أضف Ctrl/Alt/Shift أو اختر F1-F12", "⚠️ Add Ctrl/Alt/Shift or pick F1-F12");
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        _settings.HardwareOverlay.HotkeyModifiers = mods;
        _settings.HardwareOverlay.HotkeyVirtualKey = vk;
        _settings.HardwareOverlay.HotkeyEnabled = true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        StopRecordingHudHotkey();
        RegisterHudGlobalHotkey(logResult: true);
    }

    private void BtnRecordHudHotkey_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isRecordingHudHotkey)
            StopRecordingHudHotkey();
    }

    private void StopRecordingHudHotkey()
    {
        _isRecordingHudHotkey = false;
        btnRecordHudHotkey.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
        LoadHudHotkeyIntoUi();
    }

    private void BtnResetHudHotkey_Click(object sender, RoutedEventArgs e)
    {
        _isRecordingHudHotkey = false;
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        _settings.HardwareOverlay.HotkeyModifiers = GlobalHotkeyHelper.DefaultModifiers;
        _settings.HardwareOverlay.HotkeyVirtualKey = GlobalHotkeyHelper.DefaultVirtualKey;
        _settings.HardwareOverlay.HotkeyEnabled = true;
        btnRecordHudHotkey.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        LoadHudHotkeyIntoUi();
        RegisterHudGlobalHotkey(logResult: true);
    }

    private void CardSidebarLiveHealth_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        BtnToggleHwOverlay_Click(sender, e);
    }

    private void BtnToggleHwOverlay_Click(object sender, RoutedEventArgs e)
    {
        long now = Environment.TickCount64;
        if (now - _lastHudToggleTicks < 350) return;
        _lastHudToggleTicks = now;

        if (_hwOverlayWindow != null && _hwOverlayWindow.IsLoaded)
        {
            _hwOverlayWindow.Close();
            _hwOverlayWindow = null;
            return;
        }

        _hwOverlayWindow = new HardwareOverlayWindow(_settings, AppendLog);
        _hwOverlayWindow.Closed += (_, _) => _hwOverlayWindow = null;
        _hwOverlayWindow.Show();
        _hwOverlayWindow.Activate();
        AppendLog(L.T(
            "[عرض شاشة مراقبة FPS] تم فتح نافذة مراقبة الـ FPS والحرارة — يمكنك تثبيتها بالأعلى (📌) أو تركها حرّة (📍) وسحبها لأي زاوية.",
            "[FPS Monitor HUD] Opened FPS & Thermal HUD — use 📌 to pin Always-on-Top or 📍 to unpin, and drag anywhere."));
    }

    // ==================== PAGE 0: POLICIES ====================
    private void SetAllPoliciesChecked(bool isChecked)
    {
        chkRemoveEdge.IsChecked = isChecked;
        chkBlockEdge.IsChecked = isChecked;
        chkCleanOldIfeo.IsChecked = isChecked;
        chkRecallLock.IsChecked = isChecked;
        chkWidgetsLock.IsChecked = isChecked;
        chkCopilotLock.IsChecked = isChecked;
        chkOneDriveLock.IsChecked = isChecked;
        chkAISvcLock.IsChecked = isChecked;
        chkClickToDoLock.IsChecked = isChecked;
    }

    private void BtnPoliciesRecommended_Click(object sender, RoutedEventArgs e)
    {
        SetAllPoliciesChecked(true);
        AppendLog(L.T("[⭐ المستحسن] تم تحديد الأقفال الـ 9 الموصى بها لبروفايلك.", "[⭐ Recommended] Selected all 9 recommended locks from your preset."));
    }

    private void BtnPoliciesSelectAll_Click(object sender, RoutedEventArgs e) => SetAllPoliciesChecked(true);

    private void BtnPoliciesClearAll_Click(object sender, RoutedEventArgs e)
    {
        SetAllPoliciesChecked(false);
        AppendLog(L.T("[تم] تم إلغاء تحديد جميع الأقفال.", "[OK] Cleared all policy lock selections."));
    }

    private async void BtnCheckDrift_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("drift", L.T("جارٍ فحص حالة الأقفال الـ 12...", "Auditing all 12 policy locks..."), async () =>
        {
            var drift = await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus);
            PopulateDrift(drift);
        }, btnCheckDrift);
    }

    private async void BtnRepairDrift_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                L.T("سيتم إصلاح الأقفال المكسورة فقط وإزالة Edge إن عاد بعد التحديث. متابعة؟",
                    "Repair only drifted locks and remove Edge if restored by Windows Update. Continue?"),
                L.T("إصلاح التراجع", "Repair Drift"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ إصلاح الأقفال المكسورة...", "Repairing drifted policy locks..."), async () =>
        {
            await RunSafetyNetAsync();
            int fixedCnt = await Task.Run(() => EdgeAndPoliciesService.RepairDriftedPoliciesAsync(AppendLog));
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            System.Windows.MessageBox.Show(
                L.T($"انتهى فحص وإصلاح الأقفال ({fixedCnt} إجراءات).",
                    $"Drift audit and repair completed ({fixedCnt} action(s))."),
                L.T("تم", "Done"), MessageBoxButton.OK, MessageBoxImage.Information);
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
        if (steps.Count == 0)
        {
            if (System.Windows.MessageBox.Show(
                    L.T("لم يتم تحديد أي قفل حالياً.\nهل تريد تحديد الأقفال الـ 9 في إعدادك (⭐ المستحسن) وتطبيقها الآن؟",
                        "No policy locks are currently selected.\nWould you like to select your 9 (⭐ Recommended) locks and apply them now?"),
                    L.T("تنبيه — لم يُحدَّد أي قفل", "Notice — No Locks Selected"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            SetAllPoliciesChecked(true);
            steps = CollectSelectedPolicySteps();
        }
        if (System.Windows.MessageBox.Show(
                L.T($"تطبيق {steps.Count} قفل وإجراء محدد (مع حماية WebView2)؟",
                    $"Apply {steps.Count} selected policy lock(s) (with WebView2 protected)?"),
                L.T("تأكيد التنفيذ", "Confirm Action"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ تطبيق الأقفال وحذف Edge...", "Applying locks and removing Edge..."), async () =>
        {
            await RunSafetyNetAsync();
            for (int i = 0; i < steps.Count; i++)
            {
                SetProgress(i + 1, steps.Count, L.T($"تنفيذ ({i + 1}/{steps.Count}): {steps[i]}", $"Running ({i + 1}/{steps.Count}): {steps[i]}"));
                await Task.Run(() => ExecutePolicyStepAsync(steps[i]));
            }
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            System.Windows.MessageBox.Show(
                L.T("تم تطبيق الأقفال بنجاح! يُنصح بإعادة التشغيل مرة واحدة.",
                    "Policy locks applied successfully! A single restart is recommended."),
                L.T("اكتمل", "Completed"), MessageBoxButton.OK, MessageBoxImage.Information);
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
        await RunConcurrentScanAsync("apps_rescan", L.T("جارٍ إعادة فحص التطبيقات المثبّتة...", "Rescanning installed apps..."), async () =>
        {
            var scan = await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog));
            PopulateApps(scan, autoSelectSafe: false);
        }, btnRescanApps);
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
            System.Windows.MessageBox.Show(
                L.T("لم يتم تحديد أي تطبيق للحذف.", "No apps are selected for removal."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        int dang = targets.Count(a => a.RiskCode == "DANGER");
        string extra = dang > 0
            ? L.T($"\n!!! تنبيه: يوجد {dang} تطبيق(ات) مصنّفة [خطر] !!!",
                  $"\n!!! Warning: {dang} selected app(s) are rated [Danger] !!!")
            : "";
        if (System.Windows.MessageBox.Show(
                L.T($"هل تريد حذف {targets.Count} تطبيق(ات) محددة؟{extra}",
                    $"Remove {targets.Count} selected app(s)?{extra}"),
                L.T("تأكيد الحذف", "Confirm Removal"), MessageBoxButton.YesNo, dang > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ حذف التطبيقات المحددة...", "Removing selected apps..."), async () =>
        {
            await RunSafetyNetAsync();
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                SetProgress(i + 1, targets.Count, L.T($"حذف ({i + 1}/{targets.Count}): {t.Friendly}", $"Removing ({i + 1}/{targets.Count}): {t.Friendly}"));
                await Task.Run(() => AppxScannerService.UninstallSingleAppxAsync(t.Name, $"{t.Friendly} [{t.RiskAr}]", AppendLog));
            }
            SetProgress(0, 1, L.T("إعادة فحص القائمة بعد الحذف...", "Rescanning apps list..."), indeterminate: true);
            PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            System.Windows.MessageBox.Show(
                L.T("انتهى حذف التطبيقات وتحديث القائمة بنجاح!", "Selected apps removed and list refreshed!"),
                L.T("اكتمل", "Completed"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    // ==================== PAGE 2: TWEAKS ====================
    private void TweakFilter_Changed(object sender, RoutedEventArgs e) => _tweaksView?.Refresh();

    private void UpdateExplorerRestartModeBadge()
    {
        if (chkRestartExplorerOnApply == null || brdExplorerModePill == null || txtExplorerModePill == null) return;
        bool restartNow = chkRestartExplorerOnApply.IsChecked == true;
        if (restartNow)
        {
            brdExplorerModePill.SetResourceReference(Border.BackgroundProperty, "SuccessSoft");
            txtExplorerModePill.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            txtExplorerModePill.Text = L.T("⚡ فوري: مع إعادة تشغيل Explorer", "⚡ Instant: Restarts Explorer");
        }
        else
        {
            brdExplorerModePill.SetResourceReference(Border.BackgroundProperty, "WarningBg");
            txtExplorerModePill.SetResourceReference(TextBlock.ForegroundProperty, "WarningFg");
            txtExplorerModePill.Text = L.T("🔄 هادئ: بدون إعادة تشغيل Explorer (بعد إعادة التشغيل)", "🔄 Quiet: No Explorer restart (On Reboot)");
        }
    }

    private void ChkRestartExplorerOnApply_Changed(object sender, RoutedEventArgs e)
    {
        UpdateExplorerRestartModeBadge();
        if (!IsLoaded) return;
        _settings.RestartExplorerAfterTweaks = chkRestartExplorerOnApply.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private async void BtnDetectTweaks_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("tweaks_detect", L.T("جارٍ فحص التعديلات المطبّقة...", "Scanning applied tweaks..."), async () =>
        {
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            var list = await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev));
            PopulateTweaks(list);
        }, btnDetectTweaks);
    }

    private void BtnSelectRecommendedTweaks_Click(object sender, RoutedEventArgs e)
    {
        int rec = 0;
        foreach (var t in _tweaks)
        {
            t.Selected = t.IsDefault;
            if (t.IsDefault) rec++;
        }
        UpdateTweaksStats();
        AppendLog(L.T($"[تم] تم تحديد التعديلات الـ {rec} الموصى بها حسب بروفايلك.",
                      $"[OK] Selected the {rec} recommended tweaks from your profile."));
    }

    private void BtnSelectAllTweaks_Click(object sender, RoutedEventArgs e)
    {
        int count = 0;
        foreach (object obj in _tweaksView)
        {
            if (obj is SystemTweakItem t)
            {
                t.Selected = true;
                count++;
            }
        }
        UpdateTweaksStats();
        AppendLog(L.T($"[تم] تم تحديد جميع التعديلات المعروضة ({count}).",
                      $"[OK] Selected all visible tweaks ({count})."));
    }

    private void BtnClearAllTweaks_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tweaks) t.Selected = false;
        UpdateTweaksStats();
        AppendLog(L.T("[تم] تم إلغاء تحديد جميع التعديلات.",
                      "[OK] Cleared all tweak selections."));
    }

    private async void BtnRestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ إعادة تشغيل Explorer...", "Restarting Explorer..."), () => Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog)));
    }

    private async void BtnApplyTweaksOnly_Click(object sender, RoutedEventArgs e) => await RunTweaksBatchAsync(apply: true);
    private async void BtnUndoSelectedTweaks_Click(object sender, RoutedEventArgs e) => await RunTweaksBatchAsync(apply: false);

    private enum TweaksApplyChoice { Cancel, ApplyAndRestartExplorer, ApplyOnRebootNoExplorerRestart }

    private TweaksApplyChoice ShowTweaksApplyModeDialog(bool apply, int count, bool defaultRestartExplorer)
    {
        TweaksApplyChoice result = TweaksApplyChoice.Cancel;

        var dlg = new Wpf.Ui.Controls.FluentWindow
        {
            Owner = this,
            Width = 570,
            SizeToContent = SizeToContent.Height,
            MinWidth = 460,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.Mica,
            WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference.Round,
            ExtendsContentIntoTitleBar = true,
            FlowDirection = FlowDirection,
            FontFamily = FontFamily,
            Title = apply ? L.T("تأكيد تطبيق التعديلات", "Confirm Apply Tweaks") : L.T("تأكيد التراجع عن التعديلات", "Confirm Revert Tweaks")
        };
        WindowBoundsHelper.AttachResponsiveDialogBounds(dlg, this);

        var root = new StackPanel();
        root.Children.Add(new Wpf.Ui.Controls.TitleBar
        {
            Title = dlg.Title,
            ShowMinimize = false,
            ShowMaximize = false,
            ShowClose = true,
            Height = 36
        });

        var body = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        body.Children.Add(new TextBlock
        {
            Text = apply
                ? L.T($"اختر طريقة تطبيق {count} تعديل(ات) محددة على النظام:", $"Choose how to apply the {count} selected system tweak(s):")
                : L.T($"اختر طريقة التراجع عن {count} تعديل(ات) محددة وإعادتها لافتراضي ويندوز:", $"Choose how to revert the {count} selected tweak(s) to Windows defaults:"),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = Resources["FgPrimary"] as Brush,
            TextWrapping = TextWrapping.Wrap
        });

        body.Children.Add(new TextBlock
        {
            Text = L.T(
                "• الخيار الأول: يُطبّق التعديلات ويعيد تشغيل مستعرض Explorer فوراً لتظهر تغييرات الواجهة وشريط المهام مباشرةً.\n• الخيار الثاني: يُطبّق التعديلات بهدوء دون إغلاق نوافذ المجلدات المفتوحة، وتظهر تغييرات الواجهة بعد إعادة تشغيل الجهاز.",
                "• Option 1: Applies tweaks and restarts Explorer immediately so UI/taskbar changes take effect right away.\n• Option 2: Applies tweaks quietly without closing your open Explorer folders; UI changes take effect on next PC reboot."),
            FontSize = 12.2,
            Foreground = Resources["FgSecondary"] as Brush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 16)
        });

        var btnRestartNow = new Wpf.Ui.Controls.Button
        {
            Content = apply
                ? L.T("تطبيق التعديلات مع إعادة تشغيل Explorer فوراً", "Apply Tweaks & Restart Explorer Now")
                : L.T("التراجع مع إعادة تشغيل Explorer فوراً", "Revert Tweaks & Restart Explorer Now"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.ArrowClockwise20),
            Appearance = defaultRestartExplorer ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Secondary,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 0, 8)
        };
        btnRestartNow.Click += (_, _) => { result = TweaksApplyChoice.ApplyAndRestartExplorer; dlg.Close(); };
        body.Children.Add(btnRestartNow);

        var btnNoRestart = new Wpf.Ui.Controls.Button
        {
            Content = apply
                ? L.T("تطبيق بدون إعادة تشغيل Explorer (يُفعّل بعد إعادة تشغيل الجهاز)", "Apply Without Restarting Explorer (Takes Effect After Reboot)")
                : L.T("تراجع بدون إعادة تشغيل Explorer (يُفعّل بعد إعادة تشغيل الجهاز)", "Revert Without Restarting Explorer (Takes Effect After Reboot)"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle20),
            Appearance = !defaultRestartExplorer ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Secondary,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 0, 10)
        };
        btnNoRestart.Click += (_, _) => { result = TweaksApplyChoice.ApplyOnRebootNoExplorerRestart; dlg.Close(); };
        body.Children.Add(btnNoRestart);

        var btnCancel = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إلغاء", "Cancel"),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(16, 6, 16, 6)
        };
        btnCancel.Click += (_, _) => { result = TweaksApplyChoice.Cancel; dlg.Close(); };
        body.Children.Add(btnCancel);

        root.Children.Add(body);
        dlg.Content = root;
        dlg.ShowDialog();
        return result;
    }

    private async Task RunTweaksBatchAsync(bool apply)
    {
        var sel = _tweaks.Where(t => t.Selected).ToList();
        if (sel.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("حدّد تعديلاً واحداً على الأقل أولاً.", "Select at least one tweak first."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var choice = ShowTweaksApplyModeDialog(apply, sel.Count, chkRestartExplorerOnApply.IsChecked == true);
        if (choice == TweaksApplyChoice.Cancel)
            return;

        bool restartExplorer = choice == TweaksApplyChoice.ApplyAndRestartExplorer;
        // Sync the visible toolbar switch to match the user's chosen mode
        chkRestartExplorerOnApply.IsChecked = restartExplorer;

        await RunBusyAsync(
            apply ? L.T("جارٍ تطبيق التعديلات...", "Applying tweaks...") : L.T("جارٍ التراجع عن التعديلات...", "Reverting tweaks..."),
            async () =>
            {
                if (apply) await RunSafetyNetAsync();
                for (int i = 0; i < sel.Count; i++)
                {
                    SetProgress(i + 1, sel.Count,
                        $"{(apply ? L.T("تطبيق", "Applying") : L.T("تراجع", "Reverting"))} ({i + 1}/{sel.Count}): {sel[i].Id}");
                    await Task.Run(() => SystemTweaksService.InvokeTweakAsync(sel[i].Id, apply, _isInsider, AppendLog));
                }

                if (restartExplorer)
                {
                    await Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog));
                }
                else
                {
                    AppendLog(L.T(
                        "[بدون إعادة تشغيل Explorer] تم حفظ جميع التعديلات بنجاح دون إغلاق نوافذك المفتوحة — ستُفعّل تغييرات الواجهة بعد إعادة تشغيل الجهاز.",
                        "[No Explorer Restart] All tweaks saved without closing open folders — UI changes will take effect after PC reboot."));
                }

                var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
                PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));

                string doneMsg = (apply, restartExplorer) switch
                {
                    (true, true) => L.T("تم تطبيق التعديلات وإعادة تشغيل Explorer بنجاح!", "Tweaks applied and Explorer restarted!"),
                    (true, false) => L.T("تم تطبيق التعديلات بنجاح بدون إعادة تشغيل Explorer!\nستظهر تغييرات الواجهة تلقائياً بعد إعادة تشغيل الجهاز (أو عند الضغط على «إعادة تشغيل Explorer» متى شئت).",
                                         "Tweaks applied without restarting Explorer!\nUI changes will take effect after your next PC reboot (or whenever you click 'Restart Explorer')."),
                    (false, true) => L.T("تم التراجع عن التعديلات المحددة وإعادة تشغيل Explorer بنجاح!", "Selected tweaks reverted and Explorer restarted!"),
                    (false, false) => L.T("تم التراجع عن التعديلات المحددة بنجاح بدون إعادة تشغيل Explorer!\nستظهر التغييرات بعد إعادة تشغيل الجهاز.",
                                          "Selected tweaks reverted without restarting Explorer!\nChanges will take effect after your next PC reboot.")
                };
                System.Windows.MessageBox.Show(doneMsg, L.T("اكتمل", "Completed"), MessageBoxButton.OK, MessageBoxImage.Information);
            });
    }

    // ==================== PAGE 3: HARDWARE TELEMETRY, DRIVES, CLEANUP & DIAGNOSTICS ====================
    private void ChkLiveHwPolling_Changed(object sender, RoutedEventArgs e)
    {
        if (_hwTimer == null) return;
        if (chkLiveHwPolling.IsChecked == true)
        {
            UpdateHwTimerInterval();
            if (!_hwTimer.IsEnabled) _hwTimer.Start();
            _ = PollHardwareTelemetryOnceAsync();
        }
        else
        {
            _hwTimer.Stop();
        }
    }

    private void BtnDismissPawnIoBanner_Click(object sender, RoutedEventArgs e)
    {
        _pawnIoBannerDismissed = true;
        brdPawnIoBanner.Visibility = Visibility.Collapsed;
    }

    private async void BtnInstallPawnIo_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                L.T("سيتم تثبيت تعريف PawnIO الموقّع رسمياً (البديل الآمن والحديث لـ WinRing0، بدون أي إنذار من Windows Defender) لفتح قراءة حرارة المعالج الدقيقة ومراوح اللوحة/اللابتوب. متابعة؟",
                    "Install the officially signed PawnIO driver (modern Defender-safe replacement for WinRing0) to unlock exact CPU Package temps & motherboard/laptop fan RPMs. Continue?"),
                L.T("تثبيت تعريف PawnIO الموقّع", "Install Signed PawnIO"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ تثبيت تعريف PawnIO الموقّع وتحديث الحساسات...", "Installing signed PawnIO driver and reloading sensors..."), async () =>
        {
            bool ok = await Task.Run(() => HardwareTelemetryService.InstallSignedPawnIoAsync(AppendLog));
            var hw = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
            UpdateHardwareDashboard(hw, pushSparklines: true);
            if (ok)
                System.Windows.MessageBox.Show(
                    L.T("تم تثبيت PawnIO الموقّع وتحديث حساسات المعالج والمراوح بنجاح!",
                        "Signed PawnIO installed and CPU/fan sensors refreshed successfully!"),
                    L.T("تم التفعيل", "Enabled"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnCaptureBaseline_Click(object sender, RoutedEventArgs e)
    {
        var drives = await Task.Run(() => HardwareTelemetryService.GetLogicalDrivesSnapshot(_lastHwSnap?.PhysicalDisks));
        HardwareTelemetryService.CaptureDriveBaseline(drives);
        var hw = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
        UpdateHardwareDashboard(hw, pushSparklines: false);
        AppendLog(L.T(
            $"[مقارنة الأقراص] تم التقاط نقطة أساس لـ {drives.Count} قرص/أقراص ({string.Join(" | ", drives.Select(d => $"{d.DriveLetter} {d.FreeGB:F2} GB"))}).",
            $"[Drive Baseline] Captured baseline for {drives.Count} drive(s) ({string.Join(" | ", drives.Select(d => $"{d.DriveLetter} {d.FreeGB:F2} GB"))})."));
    }

    private async void BtnClearBaseline_Click(object sender, RoutedEventArgs e)
    {
        HardwareTelemetryService.ClearDriveBaseline();
        var hw = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
        UpdateHardwareDashboard(hw, pushSparklines: false);
        AppendLog(L.T("[مقارنة الأقراص] تم مسح نقطة المقارنة.", "[Drive Baseline] Cleared storage baseline."));
    }

    private async void BtnHealthSnapshot_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("hw_snapshot", L.T("جارٍ قراءة حساسات العتاد والأقراص الحية...", "Reading live hardware sensors & drives..."), async () =>
        {
            var hw = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
            UpdateHardwareDashboard(hw, pushSparklines: true);
            string cpuT = hw.CpuTempC.HasValue ? $"{hw.CpuTempC.Value:F0}°C" : "—";
            string gpuT = hw.Gpus.FirstOrDefault()?.TempText ?? "—";
            string fans = hw.Fans.Count > 0 ? string.Join(", ", hw.Fans.Select(f => $"{f.Name}: {f.DisplayValue}")) : L.T("لا توجد مراوح مقروءة", "None detected");
            AppendLog(L.T(
                $"[حساسات العتاد] CPU: {hw.CpuLoadPercent:F0}% ({cpuT}) | GPU: {gpuT} | الرام: {hw.UsedRamGB}/{hw.TotalRamGB} GB ({hw.RamPercent}%) | المراوح: {fans}",
                $"[Hardware] CPU: {hw.CpuLoadPercent:F0}% ({cpuT}) | GPU: {gpuT} | RAM: {hw.UsedRamGB}/{hw.TotalRamGB} GB ({hw.RamPercent}%) | Fans: {fans}"));
        }, btnRefreshHwNow);
    }

    private async void BtnSleepStudy_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ توليد تقرير السكون المحلي (SleepStudy)...", "Generating local SleepStudy report..."), () =>
            Task.Run(() => SystemTweaksService.GenerateSleepStudyReportAsync(RuntimePaths.LogsDir, AppendLog)));
    }

    private async void BtnRunDeepCleanup_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                L.T("بدء التنظيف العميق للملفات المؤقتة والكاش المحدد؟", "Start deep cleanup of the selected temp/cache items?"),
                L.T("تأكيد التنظيف", "Confirm Cleanup"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        bool tWu = chkCleanTempWU.IsChecked == true;
        bool sh = chkCleanShaders.IsChecked == true;
        bool dw = chkCleanDelivWer.IsChecked == true;
        bool dns = chkFlushDns.IsChecked == true;
        bool dism = chkRunDism.IsChecked == true;
        bool sfc = chkRunSfc.IsChecked == true;

        await RunBusyAsync(L.T("جارٍ تنفيذ التنظيف العميق...", "Running deep cleanup..."), async () =>
        {
            var before = await Task.Run(() => SystemTweaksService.GetSystemHealthSnapshot(includeDrives: true));
            HardwareTelemetryService.CaptureDriveBaseline(before.Drives);
            double freed = await Task.Run(() => SystemTweaksService.InvokeDeepCleanupAsync(tWu, sh, dw, dns, dism, AppendLog, sfc));
            var after = await Task.Run(() => SystemTweaksService.GetSystemHealthSnapshot(includeDrives: true));
            var hwAfter = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
            UpdateHealthCards(after);
            UpdateHardwareDashboard(hwAfter, pushSparklines: true);
            string? rep = SystemTweaksService.SaveHealthComparisonReport(RuntimePaths.LogsDir, before, after, L.T("التنظيف العميق", "Deep Cleanup"));
            if (rep != null) AppendLog(L.T($"[تقرير] تم حفظ تقرير المقارنة في: {rep}", $"[Report] Comparison report saved to: {rep}"));

            string drivesLines = string.Join("\n", hwAfter.Drives
                .Where(d => d.HasBaseline)
                .Select(d => $"• {d.DriveLetter} {d.BeforeAfterText}"));
            System.Windows.MessageBox.Show(
                L.T($"اكتمل التنظيف العميق بنجاح! تم تحرير {freed} MB من الملفات المؤقتة والكاش." +
                    (string.IsNullOrEmpty(drivesLines) ? "" : $"\n\nمقارنة المساحة لكل قرص:\n{drivesLines}"),
                    $"Deep cleanup completed! Freed {freed} MB of temp & cache files." +
                    (string.IsNullOrEmpty(drivesLines) ? "" : $"\n\nPer-Drive Storage Delta:\n{drivesLines}")),
                L.T("تم التنظيف", "Cleanup Complete"), MessageBoxButton.OK, MessageBoxImage.Information);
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
            lblSchedDay.Text = L.T("يوم الشهر:", "Day of month:");
            lblSchedDay.Visibility = Visibility.Visible;
            cmbSchedDayOfWeek.Visibility = Visibility.Collapsed;
            cmbSchedDayOfMonth.Visibility = Visibility.Visible;
        }
        else
        {
            lblSchedDay.Text = L.T("اليوم:", "Day:");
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
        _lastSchedStatus = st;
        Dispatcher.Invoke(() =>
        {
            _schedTaskExists = st.Exists;
            btnSchedRunNow.IsEnabled = !_isBusy && st.Exists;
            btnSchedRemove.IsEnabled = !_isBusy && st.Exists;

            if (!st.Exists)
            {
                txtSchedStatus.Text = L.T(
                    "الحالة: غير مفعّل حالياً — اختر التكرار والوقت وخيارات التنظيف بالأعلى ثم اضغط «حفظ وتفعيل الجدولة».",
                    "Status: Not active — pick frequency, time, and cleanup items above, then click \"Save & Enable Schedule\".");
                return;
            }

            var sb = new StringBuilder();
            sb.Append(L.T(
                $"الحالة: {ScheduledCleanupService.DescribeState(st.State)}  |  الموعد المحفوظ: {ScheduledCleanupService.DescribeSchedule(_settings.ScheduledCleanup)}",
                $"Status: {ScheduledCleanupService.DescribeState(st.State)}  |  Saved Schedule: {ScheduledCleanupService.DescribeSchedule(_settings.ScheduledCleanup)}"));
            if (!string.IsNullOrWhiteSpace(st.NextRun))
                sb.Append(L.T($"\nالتشغيل القادم: {st.NextRun}", $"\nNext Run: {st.NextRun}"));
            if (!string.IsNullOrWhiteSpace(st.LastRun))
            {
                string resText = ScheduledCleanupService.DescribeLastResult(st.LastResult);
                sb.Append(L.T(
                    $"  |  آخر تشغيل: {st.LastRun}{(string.IsNullOrEmpty(resText) ? "" : $" ({resText})")}",
                    $"  |  Last Run: {st.LastRun}{(string.IsNullOrEmpty(resText) ? "" : $" ({resText})")}"));
            }

            string? currentExe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(currentExe) &&
                !string.IsNullOrWhiteSpace(st.ExecutablePath) &&
                !string.Equals(st.ExecutablePath, currentExe, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(L.T(
                    "\n[تنبيه] يبدو أنك نقلت ملف البرنامج لمجلد آخر — اضغط «حفظ وتفعيل الجدولة» لتحديث المسار في Task Scheduler.",
                    "\n[Notice] Executable path changed — click \"Save & Enable Schedule\" to update Task Scheduler."));
            }

            txtSchedStatus.Text = sb.ToString();
        });
    }

    private async void BtnSchedSave_Click(object sender, RoutedEventArgs e)
    {
        var sc = ReadScheduleFromUi();
        if (!sc.CleanTempWu && !sc.CleanShaders && !sc.CleanDelivWer && !sc.FlushDns && !sc.RunDism && !sc.RunSfc)
        {
            System.Windows.MessageBox.Show(
                L.T("يرجى تفعيل خيار تنظيف واحد على الأقل بالأعلى قبل حفظ الجدولة.",
                    "Please enable at least one cleanup option above before saving the schedule."),
                L.T("لا توجد خيارات محددة", "No Options Selected"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await RunBusyAsync(L.T("جارٍ حفظ وتفعيل مهمة التنظيف التلقائي المجدول...", "Saving and enabling scheduled cleanup task..."), async () =>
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
                    L.T($"تم تفعيل التنظيف التلقائي المجدول بنجاح!\n\nالموعد: {ScheduledCleanupService.DescribeSchedule(sc)}" +
                        (string.IsNullOrWhiteSpace(st.NextRun) ? "" : $"\nالتشغيل القادم: {st.NextRun}") +
                        "\n\nسيعمل البرنامج بالخلفية بصمت بدون نافذة UAC ويحفظ تقريراً في مجلد Logs.",
                        $"Scheduled auto-cleanup enabled!\n\nSchedule: {ScheduledCleanupService.DescribeSchedule(sc)}" +
                        (string.IsNullOrWhiteSpace(st.NextRun) ? "" : $"\nNext Run: {st.NextRun}") +
                        "\n\nIt runs silently in the background without UAC prompts and writes reports to Logs."),
                    L.T("تم تفعيل الجدولة", "Schedule Enabled"), MessageBoxButton.OK, MessageBoxImage.Information);
            else
                System.Windows.MessageBox.Show(
                    L.T("تعذّر إنشاء مهمة التنظيف المجدول. راجع السجل بالأسفل للتفاصيل.",
                        "Failed to create scheduled cleanup task. Check the log below for details."),
                    L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private async void BtnSchedRunNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ تشغيل مهمة التنظيف المجدول في الخلفية...", "Starting scheduled cleanup task in background..."), async () =>
        {
            bool ok = await Task.Run(() => ScheduledCleanupService.RunNowAsync(AppendLog));
            await Task.Delay(1200);
            var st = await Task.Run(ScheduledCleanupService.GetStatusAsync);
            ApplyScheduledTaskStatus(st);
            if (ok)
                System.Windows.MessageBox.Show(
                    L.T("بدأ تشغيل التنظيف المجدول بالخلفية الآن.\nبعد انتهائه خلال ثوانٍ ستجد التقرير داخل مجلد Logs (ويمكنك فتحه من الزر بالأسفل).",
                        "Scheduled cleanup is running in the background.\nIn a few seconds, find the report in the Logs folder."),
                    L.T("قيد التشغيل", "Running"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnSchedRemove_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                L.T("هل تريد إيقاف وحذف التنظيف التلقائي المجدول من Windows Task Scheduler؟",
                    "Disable and remove scheduled auto-cleanup from Windows Task Scheduler?"),
                L.T("تأكيد الحذف", "Confirm Removal"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ إيقاف وحذف مهمة التنظيف المجدول...", "Removing scheduled cleanup task..."), async () =>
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
        AppendLog(L.T("[تم] تم حفظ إعدادات التحديث والأمان في Data\\settings.json.",
                      "[OK] Update and safety settings saved to Data\\settings.json."));
    }

    private async void BtnCheckUpdatesNow_Click(object sender, RoutedEventArgs e)
    {
        SaveUiSettingsToDisk();
        await RunConcurrentScanAsync("check_updates", L.T("جارٍ فحص التحديثات وقاعدة التطبيقات من GitHub...", "Checking GitHub for updates and Apps DB..."), async () =>
        {
            var upd = await UpdaterService.CheckUpdatesAsync(
                App.AppVersion, _settings.GitHubRepo, _settings.GitHubBranch,
                syncAppsDb: true, RuntimePaths.AppsDbPath, AppendLog);
            if (upd.DbUpdated)
                PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            ShowUpdateBannerIfAvailable(upd);
        }, btnCheckUpdatesNow);
    }

    private void BtnDismissUpdateBanner_Click(object sender, RoutedEventArgs e)
    {
        brdUpdateBanner.Visibility = Visibility.Collapsed;
    }

    private void BtnUpdateDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        string body = !string.IsNullOrWhiteSpace(_pendingUpdate.FullChangelog)
            ? _pendingUpdate.FullChangelog
            : _pendingUpdate.Changelog;
        if (string.IsNullOrWhiteSpace(body))
            body = L.T("لا تتوفر ملاحظات إضافية لهذا الإصدار.", "No additional release notes were provided.");

        var dlg = new Wpf.Ui.Controls.FluentWindow
        {
            Owner = this,
            Width = 680,
            Height = 480,
            MinWidth = 520,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.Mica,
            WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference.Round,
            ExtendsContentIntoTitleBar = true,
            FlowDirection = FlowDirection,
            FontFamily = FontFamily,
            Title = L.T($"ما الجديد في الإصدار v{_pendingUpdate.RemoteVersion}", $"What's New in v{_pendingUpdate.RemoteVersion}")
        };
        WindowBoundsHelper.AttachResponsiveDialogBounds(dlg, this);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new Wpf.Ui.Controls.TitleBar
        {
            Title = dlg.Title,
            ShowMinimize = false,
            ShowMaximize = false,
            ShowClose = true,
            Height = 36
        };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        var bodyBox = new TextBox
        {
            Text = body,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Resources["BgCard"] as Brush,
            Foreground = Resources["FgPrimary"] as Brush,
            BorderBrush = Resources["BorderCard"] as Brush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(16, 10, 16, 10),
            FontSize = 13
        };
        Grid.SetRow(bodyBox, 1);
        root.Children.Add(bodyBox);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 4, 16, 14)
        };

        if (!string.IsNullOrWhiteSpace(_pendingUpdate.ReleasePageUrl))
        {
            var btnOpenWeb = new Wpf.Ui.Controls.Button
            {
                Content = L.T("فتح الصفحة على GitHub", "Open on GitHub"),
                Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Globe24),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 6, 12, 6)
            };
            btnOpenWeb.Click += (_, _) => ProcessHelper.LaunchDetached(_pendingUpdate.ReleasePageUrl);
            footer.Children.Add(btnOpenWeb);
        }

        var btnClose = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إغلاق", "Close"),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            Padding = new Thickness(16, 6, 16, 6)
        };
        btnClose.Click += (_, _) => dlg.Close();
        footer.Children.Add(btnClose);

        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        dlg.Content = root;
        dlg.ShowDialog();
    }

    private async void BtnApplySelfUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        bool willUseSetup = RuntimePaths.IsInstalledMode && !string.IsNullOrWhiteSpace(_pendingUpdate.SetupDownloadUrl);
        string confirmMsg = willUseSetup
            ? L.T($"تنزيل مثبّت التحديث v{_pendingUpdate.RemoteVersion} والتحقق من SHA-256 ثم الترقية الصامتة وإعادة تشغيل التطبيق تلقائياً؟\n(ستبقى جميع إعداداتك ونسخك الاحتياطية محفوظة في ProgramData)",
                  $"Download update installer v{_pendingUpdate.RemoteVersion}, verify SHA-256, silently upgrade, and relaunch automatically?\n(All settings and backups in ProgramData will be preserved)")
            : L.T($"تنزيل الإصدار v{_pendingUpdate.RemoteVersion} والتحقق من SHA-256 ثم إعادة تشغيل التطبيق تلقائياً؟",
                  $"Download v{_pendingUpdate.RemoteVersion}, verify SHA-256, and relaunch automatically?");
        if (System.Windows.MessageBox.Show(confirmMsg, L.T("تحديث التطبيق", "Update Application"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBusyAsync(L.T("جارٍ تنزيل والتحقق من التحديث...", "Downloading and verifying update..."), async () =>
        {
            _updateDownloadCts?.Cancel();
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = new CancellationTokenSource();
            var dlToken = _updateDownloadCts.Token;
            try
            {
                bool ok = await UpdaterService.DownloadAndApplySelfUpdateAsync(
                    _pendingUpdate,
                    AppendLog,
                    (pct, msg, speed) =>
                    {
                        SetProgress(pct, 100, msg, indeterminate: false, speedBadge: speed);
                        Dispatcher.InvokeAsync(() =>
                        {
                            txtUpdateBannerMsg.Visibility = Visibility.Visible;
                            txtUpdateBannerMsg.Text = msg;
                        });
                    },
                    dlToken);
                if (ok)
                {
                    System.Windows.MessageBox.Show(
                        L.T("تم التحقق من التحديث! سيُغلق التطبيق ويُعاد تشغيله تلقائياً بالإصدار الجديد.",
                            "Update verified! The app will close and relaunch automatically with the new version."),
                        L.T("جاري التحديث", "Updating"), MessageBoxButton.OK, MessageBoxImage.Information);
                    Application.Current.Shutdown();
                }
            }
            finally
            {
                try { _updateDownloadCts?.Dispose(); } catch { }
                _updateDownloadCts = null;
            }
        });
    }

    private void BtnCopyOneLiner_Click(object sender, RoutedEventArgs e)
    {
        string repo = txtGithubRepo.Text.Trim();
        string br = txtGithubBranch.Text.Trim();
        string cmd = $"irm \"https://raw.githubusercontent.com/{repo}/{br}/Install_Online.ps1\" | iex";
        Clipboard.SetText(cmd);
        AppendLog(L.T($"[تم النسخ] أمر التشغيل المباشر بعد الفرمتة: {cmd}",
                      $"[Copied] Post-format one-liner command: {cmd}"));
    }

    private async void BtnCreateBackupNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ إنشاء نسخة احتياطية للريجستري ونقطة استعادة...", "Creating registry backup and restore point..."), async () =>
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
            Title = L.T("اختر مجلد النسخة الاحتياطية (Backup_...) من داخل مجلد Backups",
                        "Select a backup folder (Backup_...) inside Backups"),
            InitialDirectory = RuntimePaths.BackupsDir
        };
        if (dlg.ShowDialog() != true) return;

        await RunBusyAsync(L.T("جارٍ استعادة نسخة الريجستري الاحتياطية...", "Restoring registry backup..."), async () =>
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
        AppendLog(L.T($"[تم] تم تصدير بروفايل التنظيف والتحكم إلى: {sfd.FileName}",
                      $"[OK] Profile exported to: {sfd.FileName}"));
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
        if (prof == null)
        {
            AppendLog(L.T("[خطأ] تعذّر قراءة ملف البروفايل.", "[Error] Could not read profile file."));
            return;
        }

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

        AppendLog(L.T($"[تم] تم استيراد بروفايل التنظيف والتحكم بنجاح: {ofd.FileName}",
                      $"[OK] Profile imported successfully: {ofd.FileName}"));
    }

    private void BtnCopySilentCmd_Click(object sender, RoutedEventArgs e)
    {
        string exe = Environment.ProcessPath ?? Path.Combine(RuntimePaths.InstallDir, "Win11Cleaner.exe");
        string cmd = $"\"{exe}\" --profile \"{RuntimePaths.DefaultProfilePath}\" --silent";
        Clipboard.SetText(cmd);
        AppendLog(L.T($"[تم النسخ] أمر التشغيل الصامت: {cmd}",
                      $"[Copied] Silent execution command: {cmd}"));
    }

    private async void BtnRunEverythingAll_Click(object sender, RoutedEventArgs e)
    {
        var polSteps = CollectSelectedPolicySteps();
        var appTargets = _apps.Where(a => a.Selected).ToList();
        var tweakTargets = _tweaks.Where(t => t.Selected).ToList();

        if (polSteps.Count == 0 && appTargets.Count == 0 && tweakTargets.Count == 0)
        {
            var presetAns = System.Windows.MessageBox.Show(
                L.T("لم يتم تحديد أي قفل أو تطبيق AppX أو تعديل نظام حالياً.\n\n• اضغط «نعم» لتحديد إعدادك (⭐ المستحسن: 9 أقفال + تطبيقات AppX الآمنة + 34 تعديلاً) وتنفيذه.\n• اضغط «لا» لتشغيل التنظيف العميق للكاش فقط.\n• اضغط «إلغاء الأمر» للتراجع.",
                    "No policy locks, AppX apps, or system tweaks are currently selected.\n\n• Click 'Yes' to auto-select your (⭐ Recommended: 9 locks + Safe AppX apps + 34 tweaks) preset and continue.\n• Click 'No' to run Deep Cache Cleanup only.\n• Click 'Cancel' to abort."),
                L.T("تحديد الإعداد المستحسن؟", "Load Recommended Preset?"),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            if (presetAns == MessageBoxResult.Cancel)
                return;

            if (presetAns == MessageBoxResult.Yes)
            {
                SetAllPoliciesChecked(true);
                _suppressDangerCheck = true;
                foreach (var a in _apps) a.Selected = a.RiskCode == "SAFE" && !a.NonRemovable;
                _suppressDangerCheck = false;
                UpdateAppsStats();
                foreach (var t in _tweaks) t.Selected = t.IsDefault;

                polSteps = CollectSelectedPolicySteps();
                appTargets = _apps.Where(a => a.Selected).ToList();
                tweakTargets = _tweaks.Where(t => t.Selected).ToList();
            }
        }

        if (System.Windows.MessageBox.Show(
                L.T($"سيتم الآن تنفيذ التنظيف والتحكم الشامل بالكامل:\n1. حفظ نقطة استعادة ونسخة ريجستري احتياطية (22 مفتاحاً)\n2. تطبيق الأقفال المحددة ({polSteps.Count})\n3. حذف تطبيقات AppX المحددة ({appTargets.Count})\n4. تطبيق تعديلات النظام المحددة ({tweakTargets.Count})\n5. تنظيف الكاش + حفظ تقرير مقارنة قبل ← بعد\n\n(استعادة البرامج متاحة مباشرة من تبويب «البرامج والتحديثات» أو معالج الاستعادة السحابية) — متابعة؟",
                    $"This will execute the full post-format suite:\n1. Create a restore point and registry backup (22 keys)\n2. Apply selected locks ({polSteps.Count})\n3. Remove selected AppX apps ({appTargets.Count})\n4. Apply selected system tweaks ({tweakTargets.Count})\n5. Deep cache cleanup and save before/after report\n\n(App restores are built right into the 'Apps & Updates' tab or Cloud Restore Wizard) — Continue?"),
                L.T("التنفيذ الشامل بعد الفرمتة", "Full Post-Format Run"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        bool tWu = chkCleanTempWU.IsChecked == true;
        bool sh = chkCleanShaders.IsChecked == true;
        bool dw = chkCleanDelivWer.IsChecked == true;
        bool dns = chkFlushDns.IsChecked == true;
        bool dism = chkRunDism.IsChecked == true;
        bool sfc = chkRunSfc.IsChecked == true;

        await RunBusyAsync(L.T("جارٍ تنفيذ التنظيف والتحكم الشامل...", "Running full post-format suite..."), async () =>
        {
            var before = await Task.Run(() => SystemTweaksService.GetSystemHealthSnapshot(includeDrives: true));
            HardwareTelemetryService.CaptureDriveBaseline(before.Drives);
            AppendLog(L.T(
                $"[قبل التنظيف] رام: {before.UsedRamGB}/{before.TotalRamGB} GB ({before.RamPercent}%) | عمليات: {before.Processes} | WSAIFabric: {before.WSAIFabric} | C حر: {before.CFreeGB} GB",
                $"[Before] RAM: {before.UsedRamGB}/{before.TotalRamGB} GB ({before.RamPercent}%) | Procs: {before.Processes} | WSAIFabric: {before.WSAIFabric} | C: Free: {before.CFreeGB} GB"));

            await RunSafetyNetAsync();

            int total = Math.Max(1, polSteps.Count + appTargets.Count + tweakTargets.Count + 2);
            int cur = 0;

            foreach (var st in polSteps)
            {
                cur++; SetProgress(cur, total, L.T($"الأقفال ({cur}/{total}): {st}", $"Locks ({cur}/{total}): {st}"));
                await Task.Run(() => ExecutePolicyStepAsync(st));
            }
            foreach (var a in appTargets)
            {
                cur++; SetProgress(cur, total, L.T($"حذف تطبيق ({cur}/{total}): {a.Friendly}", $"Removing app ({cur}/{total}): {a.Friendly}"));
                await Task.Run(() => AppxScannerService.UninstallSingleAppxAsync(a.Name, $"{a.Friendly} [{a.RiskAr}]", AppendLog));
            }
            foreach (var t in tweakTargets)
            {
                cur++; SetProgress(cur, total, L.T($"تعديل النظام ({cur}/{total}): {t.Id}", $"Tweak ({cur}/{total}): {t.Id}"));
                await Task.Run(() => SystemTweaksService.InvokeTweakAsync(t.Id, apply: true, _isInsider, AppendLog));
            }

            cur++; SetProgress(cur, total, L.T("التنظيف العميق للكاش...", "Deep cache cleanup..."));
            double freedMb = await Task.Run(() => SystemTweaksService.InvokeDeepCleanupAsync(tWu, sh, dw, dns, dism, AppendLog, sfc));

            bool restartExplorer = chkRestartExplorerOnApply.IsChecked == true;
            cur++;
            if (restartExplorer)
            {
                SetProgress(cur, total, L.T("إعادة تشغيل Explorer وتحديث اللقطة...", "Restarting Explorer and refreshing health snapshot..."));
                await Task.Run(() => SystemTweaksService.RestartExplorerAsync(AppendLog));
            }
            else
            {
                SetProgress(cur, total, L.T("تحديث اللقطة (بدون إعادة تشغيل Explorer)...", "Refreshing health snapshot (no Explorer restart)..."));
                AppendLog(L.T(
                    "[بدون إعادة تشغيل Explorer] تم تخطي إعادة تشغيل Explorer حسب اختيارك — ستُفعّل تغييرات الواجهة بعد إعادة تشغيل الجهاز.",
                    "[No Explorer Restart] Skipped Explorer restart per your preference — UI changes will take effect after PC reboot."));
            }
            var after = await Task.Run(() => SystemTweaksService.GetSystemHealthSnapshot(includeDrives: true));
            var hwAfter = await Task.Run(HardwareTelemetryService.CaptureSnapshot);
            AppendLog(L.T(
                $"[بعد التنظيف] رام: {after.UsedRamGB}/{after.TotalRamGB} GB ({after.RamPercent}%) | عمليات: {after.Processes} | WSAIFabric: {after.WSAIFabric} | كاش محرّر: {freedMb} MB",
                $"[After] RAM: {after.UsedRamGB}/{after.TotalRamGB} GB ({after.RamPercent}%) | Procs: {after.Processes} | WSAIFabric: {after.WSAIFabric} | Cache freed: {freedMb} MB"));

            string? repPath = SystemTweaksService.SaveHealthComparisonReport(
                RuntimePaths.LogsDir, before, after, L.T("التنفيذ الشامل بعد الفرمتة", "Full Post-Format Run"));
            if (repPath != null) AppendLog(L.T($"[تقرير] تم حفظ تقرير المقارنة في: {repPath}", $"[Report] Comparison report saved to: {repPath}"));

            UpdateHealthCards(after);
            UpdateHardwareDashboard(hwAfter, pushSparklines: true);
            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
            PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
            var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
            PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));

            string drivesLines = string.Join("\n", hwAfter.Drives
                .Where(d => d.HasBaseline)
                .Select(d => $"• {d.DriveLetter} {d.BeforeAfterText}"));

            string summary = L.T(
                $"اكتمل التنظيف والتحكم الشامل بنجاح!\n\nمقارنة قبل ← بعد:\n" +
                $"• الرام المستهلكة: {before.UsedRamGB} GB ← {after.UsedRamGB} GB\n" +
                $"• عدد العمليات: {before.Processes} ← {after.Processes}\n" +
                $"• الكاش المحرّر: {freedMb} MB\n" +
                $"• خدمة WSAIFabricSvc: {before.WSAIFabric} ← {after.WSAIFabric}\n" +
                (string.IsNullOrEmpty(drivesLines) ? "" : $"\nالأقراص:\n{drivesLines}\n") +
                $"\nيمكنك الآن فتح تبويب «البرامج والتحديثات» أو «استعادة شاملة» لتثبيت برامجك ثم إعادة تشغيل الجهاز.",
                $"Full post-format run completed!\n\nBefore -> After:\n" +
                $"• RAM Used: {before.UsedRamGB} GB -> {after.UsedRamGB} GB\n" +
                $"• Processes: {before.Processes} -> {after.Processes}\n" +
                $"• Cache Freed: {freedMb} MB\n" +
                $"• WSAIFabricSvc: {before.WSAIFabric} -> {after.WSAIFabric}\n" +
                (string.IsNullOrEmpty(drivesLines) ? "" : $"\nDrives:\n{drivesLines}\n") +
                $"\nYou can now open the 'Apps & Updates' tab or Cloud Restore Wizard to install your apps, then restart your PC.");
            System.Windows.MessageBox.Show(summary, L.T("اكتمل التنظيف الشامل", "Full Run Completed"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }
}