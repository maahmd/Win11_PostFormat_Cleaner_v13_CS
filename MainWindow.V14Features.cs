using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Win11Cleaner.UI;

namespace Win11Cleaner;

/// <summary>
/// v14.0.0 partial class implementing:
/// - Apps &amp; Updates Manager (WinGet + Microsoft Store + .ubundle + Pin/Ignore + Repair + Scheduled Updates)
/// - Revo-style Deep Uninstaller &amp; Leftover Cleaner launch
/// - Smart RAM Booster (manual trim + optional Steam/Game Launch Task Scheduler watcher)
/// - Dated Local &amp; Cloud Backup (Google Drive API PKCE + GitHub Private Gist + Local Mirror, DPAPI, no Gmail)
/// - Interactive Post-Format Selective Restore Wizard &amp; auto-fetch on account connect
/// </summary>
public partial class MainWindow
{
    private readonly ObservableCollection<ManagedPackageItem> _softPackages = new();
    private ICollectionView? _softView;
    private readonly ObservableCollection<ManagedPackageItem> _catalogResults = new();
    private ICollectionView? _catView;
    private readonly ObservableCollection<StarterPackAppItem> _starterPacks = new();
    private ICollectionView? _packView;
    private bool _softSortDesc = true;
    private bool _catSortDesc;
    private bool _packSortDesc;
    private List<CloudSnapshotEntry> _latestKnownSnapshots = new();
    private RamOptimizeResult? _lastRamResult;
    private bool _suppressCloudToggleSave;

    private void InitV14Features()
    {
        _softView = CollectionViewSource.GetDefaultView(_softPackages);
        _softView.Filter = FilterSoftwarePredicate;
        dgSoftware.ItemsSource = _softView;
        GridSortHelper.ApplySort(_softView, "InstallDateSortKey", _softSortDesc, "Name", false);

        _catView = CollectionViewSource.GetDefaultView(_catalogResults);
        dgCatalogResults.ItemsSource = _catView;
        GridSortHelper.ApplySort(_catView, "Name", _catSortDesc, "Id", false);

        _packView = CollectionViewSource.GetDefaultView(_starterPacks);
        dgStarterPacks.ItemsSource = _packView;
        PopulateStarterPackCategories();
        GridSortHelper.ApplySort(_packView, "Category", _packSortDesc, "Name", false);

        PopulateStarterPacks();
        InitV14SchedulePickers();
        LoadV14SettingsIntoUi();
        LoadPeriodicCheckSettingsIntoUi();
        UpdateV14LanguageHeaders();
    }

    private void InitV14SchedulePickers()
    {
        cmbUpdSchedDayOfMonth.Items.Clear();
        cmbBkpSchedDayOfMonth.Items.Clear();
        for (int d = 1; d <= 28; d++)
        {
            cmbUpdSchedDayOfMonth.Items.Add(d.ToString());
            cmbBkpSchedDayOfMonth.Items.Add(d.ToString());
        }

        cmbUpdSchedHour.Items.Clear();
        cmbBkpSchedHour.Items.Clear();
        for (int h = 0; h < 24; h++)
        {
            cmbUpdSchedHour.Items.Add($"{h:00}");
            cmbBkpSchedHour.Items.Add($"{h:00}");
        }

        cmbUpdSchedMinute.Items.Clear();
        cmbBkpSchedMinute.Items.Clear();
        for (int m = 0; m < 60; m++)
        {
            cmbUpdSchedMinute.Items.Add($"{m:00}");
            cmbBkpSchedMinute.Items.Add($"{m:00}");
        }
    }

    private void UpdateV14LanguageHeaders()
    {
        if (colSoftName == null) return;

        colSoftSel.Header = "✓";
        colSoftName.Header = L.T("البرنامج", "App");
        colSoftVer.Header = L.T("الإصدار (الحالي ← الجديد)", "Version");
        colSoftDate.Header = L.T("تاريخ التثبيت", "Install Date");
        colSoftSize.Header = L.T("الحجم", "Size");
        colSoftSrc.Header = L.T("المصدر", "Source");
        colSoftStatus.Header = L.T("الحالة", "Status");
        colSoftId.Header = L.T("معرّف الحزمة", "Package ID");

        GridSortHelper.UpdateDirectionButton(btnSoftSortDir, _softSortDesc);
        GridSortHelper.UpdateDirectionButton(btnCatSortDir, _catSortDesc);
        GridSortHelper.UpdateDirectionButton(btnPackSortDir, _packSortDesc);
        RefreshPeriodicLastCheckedLabels();

        colCatName.Header = L.T("البرنامج", "Name");
        colCatId.Header = L.T("معرّف الحزمة", "Package ID");
        colCatVer.Header = L.T("الإصدار", "Version");
        colCatSrc.Header = L.T("المصدر", "Source");

        colPackCat.Header = L.T("الفئة", "Category");
        colPackName.Header = L.T("البرنامج", "App");
        colPackStatus.Header = L.T("الحالة", "Status");
        colPackDesc.Header = L.T("الوصف", "Description");

        if (btnSoftIgnoreMenu != null)
            btnSoftIgnoreMenu.Content = L.T("تجاهل ▾", "Ignore ▾");
        if (txtStarterPackSearch != null)
            txtStarterPackSearch.PlaceholderText = L.T("ابحث في 96 برنامجاً مجانياً وموثوقاً...", "Search 96 free trusted apps...");
        PopulateStarterPackCategories();

        int updDay = cmbUpdSchedDayOfWeek.SelectedIndex >= 0
            ? cmbUpdSchedDayOfWeek.SelectedIndex
            : Math.Clamp(_settings.ScheduledUpdates?.DayOfWeek ?? 5, 0, 6);
        int bkpDay = cmbBkpSchedDayOfWeek.SelectedIndex >= 0
            ? cmbBkpSchedDayOfWeek.SelectedIndex
            : Math.Clamp(_settings.CloudBackup?.DayOfWeek ?? 5, 0, 6);

        cmbUpdSchedDayOfWeek.Items.Clear();
        cmbBkpSchedDayOfWeek.Items.Clear();
        foreach (string d in ScheduledCleanupService.GetDayNames())
        {
            cmbUpdSchedDayOfWeek.Items.Add(d);
            cmbBkpSchedDayOfWeek.Items.Add(d);
        }
        cmbUpdSchedDayOfWeek.SelectedIndex = Math.Clamp(updDay, 0, 6);
        cmbBkpSchedDayOfWeek.SelectedIndex = Math.Clamp(bkpDay, 0, 6);

        foreach (var p in _softPackages) p.NotifyLanguageChanged();
        foreach (var p in _catalogResults) p.NotifyLanguageChanged();
        foreach (var p in _starterPacks) p.NotifyLanguageChanged();
        _softView?.Refresh();

        UpdateSoftwareStats();
        RefreshCloudStatusPills();
        RefreshWatchedGamesChips();

        if (IsLoaded)
        {
            var rb = _settings.RamBooster ?? new RamBoosterSettings();
            brdRamBoosterStatus.Visibility = rb.AutoBoostOnGameLaunch ? Visibility.Visible : Visibility.Collapsed;
            txtRamBoosterStatus.Text = rb.AutoBoostOnGameLaunch
                ? L.T($"مراقب الألعاب مفعّل — يحرّر الرام تلقائياً عند تشغيل ({string.Join(", ", rb.WatchedExecutables)}).",
                      $"Game watcher enabled — auto-boosts RAM when ({string.Join(", ", rb.WatchedExecutables)}) launches.")
                : L.T("المراقبة التلقائية معطّلة (صفر استهلاك بالخلفية). يمكنك استخدام زر «تحرير الرام الآن» يدوياً أو تفعيل المراقب لألعابك.",
                      "Auto watcher is disabled (zero background footprint). Use 'Free RAM Now' manually or enable the watcher for your games.");

            var cb = _settings.CloudBackup ?? new CloudBackupSettings();
            if (_latestKnownSnapshots.Count > 0)
            {
                txtLatestCloudSnap.Text = FormatLatestSnapshotsSummary(_latestKnownSnapshots);
            }
            else
            {
                txtLatestCloudSnap.Text = !string.IsNullOrWhiteSpace(cb.LastBackupSummary)
                    ? L.T($"آخر نسخة محفوظة: {cb.LastBackupSummary}", $"Last saved backup: {cb.LastBackupSummary}")
                    : L.T("لم تُسجَّل نسخة احتياطية سحابية بعد — اربط Google Drive أو GitHub Private Gist أو اضغط «نسخ احتياطي الآن».",
                          "No cloud backup recorded yet — connect Google Drive or GitHub Private Gist, or click 'Backup Now'.");
            }
        }
    }

    private void LoadV14SettingsIntoUi()
    {
        // RAM Booster
        var rb = _settings.RamBooster ?? new RamBoosterSettings();
        chkAutoRamBoostGame.IsChecked = rb.AutoBoostOnGameLaunch;
        chkRamPurgeStandby.IsChecked = rb.PurgeStandbyList;
        chkRamIgnoreAlreadyOpen.IsChecked = rb.IgnoreAlreadyRunningOnStart;
        RefreshWatchedGamesChips();
        brdRamBoosterStatus.Visibility = rb.AutoBoostOnGameLaunch ? Visibility.Visible : Visibility.Collapsed;
            txtRamBoosterStatus.Text = rb.AutoBoostOnGameLaunch
            ? L.T($"مراقب الألعاب مفعّل — يحرّر الرام تلقائياً عند تشغيل ({string.Join(", ", rb.WatchedExecutables)}).",
                  $"Game watcher enabled — auto-boosts RAM when ({string.Join(", ", rb.WatchedExecutables)}) launches.")
            : L.T("المراقبة التلقائية معطّلة (صفر استهلاك بالخلفية). يمكنك استخدام زر «تحرير الرام الآن» يدوياً أو تفعيل المراقب لألعابك.",
                  "Auto watcher is disabled (zero background footprint). Use 'Free RAM Now' manually or enable the watcher for your games.");

        // Scheduled App Updates
        var su = _settings.ScheduledUpdates ?? new ScheduledUpdatesSettings();
        cmbUpdSchedFreq.SelectedIndex = su.Frequency switch { "Daily" => 0, "Monthly" => 2, _ => 1 };
        cmbUpdSchedDayOfWeek.SelectedIndex = Math.Clamp(su.DayOfWeek, 0, 6);
        cmbUpdSchedDayOfMonth.SelectedIndex = Math.Clamp(su.DayOfMonth - 1, 0, 27);
        cmbUpdSchedHour.SelectedIndex = Math.Clamp(su.Hour, 0, 23);
        cmbUpdSchedMinute.SelectedIndex = Math.Clamp(su.Minute, 0, 59);
        chkUpdIncludeStore.IsChecked = su.IncludeMsStore;
        chkUpdSchedMissed.IsChecked = su.RunMissed;
        chkUpdSchedBattery.IsChecked = su.AllowOnBattery;
        UpdateV14SchedulePickerVisibility();

        // Cloud Backup
        var cb = _settings.CloudBackup ?? new CloudBackupSettings();
        _suppressCloudToggleSave = true;
        chkEnableGoogleDrive.IsChecked = cb.EnableGoogleDriveApi;
        chkEnableGitHubGist.IsChecked = cb.EnableGitHubGist;
        chkEnableLocalMirror.IsChecked = cb.EnableCustomLocalMirror;
        txtLocalMirrorDir.Text = cb.CustomLocalMirrorDir;
        txtGoogleClientId.Text = DpapiSecretStore.GetSecret(DpapiSecretStore.KeyGoogleClientId);
        cmbBkpSchedFreq.SelectedIndex = cb.Frequency switch { "Daily" => 0, "Monthly" => 2, _ => 1 };
        cmbBkpSchedDayOfWeek.SelectedIndex = Math.Clamp(cb.DayOfWeek, 0, 6);
        cmbBkpSchedDayOfMonth.SelectedIndex = Math.Clamp(cb.DayOfMonth - 1, 0, 27);
        cmbBkpSchedHour.SelectedIndex = Math.Clamp(cb.Hour, 0, 23);
        cmbBkpSchedMinute.SelectedIndex = Math.Clamp(cb.Minute, 0, 59);
        _suppressCloudToggleSave = false;
        UpdateV14SchedulePickerVisibility();
        RefreshCloudStatusPills();

        txtLatestCloudSnap.Text = !string.IsNullOrWhiteSpace(cb.LastBackupSummary)
            ? L.T($"آخر نسخة محفوظة: {cb.LastBackupSummary}", $"Last saved backup: {cb.LastBackupSummary}")
            : L.T("لم تُسجَّل نسخة احتياطية سحابية بعد — اربط Google Drive أو GitHub Private Gist أو اضغط «نسخ احتياطي الآن».",
                  "No cloud backup recorded yet — connect Google Drive or GitHub Private Gist, or click 'Backup Now'.");
    }

    private async Task RunV14BackgroundStartupChecksAsync()
    {
        try
        {
            // 1. Check RAM watcher status
            bool watcherActive = await Task.Run(RamOptimizerService.IsWatcherTaskRegisteredAsync);
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (watcherActive)
                    brdRamBoosterStatus.Visibility = Visibility.Visible;
                    txtRamBoosterStatus.Text = L.T(
                        $"🟢 مراقب الألعاب نشط في Task Scheduler ({string.Join(", ", _settings.RamBooster.WatchedExecutables)}).",
                        $"🟢 Game watcher active in Task Scheduler ({string.Join(", ", _settings.RamBooster.WatchedExecutables)}).");
            });

            // 2. Check scheduled updates & backup task status
            var updSt = await Task.Run(PackageManagerService.GetScheduledUpdatesStatusAsync);
            var bkpSt = await Task.Run(CloudBackupService.GetScheduledBackupStatusAsync);
            _ = Dispatcher.InvokeAsync(() =>
            {
                txtUpdSchedStatus.Text = updSt.Exists
                    ? L.T($"🟢 مفعّل — التشغيل القادم: {updSt.NextRun}", $"🟢 Active — Next run: {updSt.NextRun}")
                    : L.T("غير مفعّل حالياً.", "Not currently scheduled.");
                txtBkpSchedStatus.Text = bkpSt.Exists
                    ? L.T($"🟢 مفعّل — التشغيل القادم: {bkpSt.NextRun}", $"🟢 Active — Next run: {bkpSt.NextRun}")
                    : L.T("غير مفعّل حالياً.", "Not currently scheduled.");
            });

            // 3. Background WinGet/Store scan only when due per user's PeriodicChecks interval
            if (PeriodicUpdateCheckService.IsCheckDue(_settings.PeriodicChecks?.LastSoftwareCheckUtc, _settings.PeriodicChecks?.SoftwareIntervalHours ?? 24))
            {
                var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(null, saveLatestUbundle: true));
                _settings.PeriodicChecks!.LastSoftwareCheckUtc = DateTime.UtcNow.ToString("O");
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                _ = Dispatcher.InvokeAsync(() =>
                {
                    PopulateSoftwareList(apps);
                    RefreshPeriodicLastCheckedLabels();
                });
            }

            // 4. Silently fetch latest cloud/local snapshot metadata if connected
            var snaps = await Task.Run(() => CloudBackupService.FetchAvailableCloudAndLocalSnapshotsAsync(_settings, null));
            _latestKnownSnapshots = snaps;
            if (snaps.Count > 0)
            {
                _ = Dispatcher.InvokeAsync(() =>
                    txtLatestCloudSnap.Text = FormatLatestSnapshotsSummary(snaps));
            }
        }
        catch { }
    }

    // ==================== SMART RAM BOOSTER HANDLERS ====================

    private void RefreshWatchedGamesChips()
    {
        if (pnlWatchedGames == null) return;
        pnlWatchedGames.Children.Clear();
        _settings.RamBooster.WatchedExecutables ??= new List<string> { "steam.exe" };

        foreach (string exe in _settings.RamBooster.WatchedExecutables.ToList())
        {
            var pill = new Border
            {
                Background = Resources["SuccessSoft"] as Brush,
                BorderBrush = Resources["SuccessBrush"] as Brush,
                BorderThickness = new Thickness(0.7),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 3, 5, 3),
                Margin = new Thickness(0, 0, 6, 4)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
            sp.Children.Add(new TextBlock
            {
                Text = exe,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Resources["FgPrimary"] as Brush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var btnX = new Wpf.Ui.Controls.Button
            {
                Content = "×",
                Padding = new Thickness(4, 0, 4, 0),
                FontSize = 11,
                Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
            };
            string toRemove = exe;
            btnX.Click += (_, _) =>
            {
                _settings.RamBooster.WatchedExecutables.RemoveAll(x => x.Equals(toRemove, StringComparison.OrdinalIgnoreCase));
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                RefreshWatchedGamesChips();
            };
            sp.Children.Add(btnX);
            pill.Child = sp;
            pnlWatchedGames.Children.Add(pill);
        }
    }

    private async void BtnFreeRamNow_Click(object sender, RoutedEventArgs e)
    {
        bool purgeStandby = chkRamPurgeStandby.IsChecked == true;
        RamOptimizeResult? lastRes = null;
        await RunBusyAsync(L.T("جارٍ تحرير الرام الخاملة...", "Optimizing RAM..."), async () =>
        {
            var res = await Task.Run(() => RamOptimizerService.OptimizeRamAsync(
                purgeStandby, _settings.RamBooster.WatchedExecutables, L.T("يدوي", "Manual"), AppendLog));
            lastRes = res;
            _lastRamResult = res;
            btnRamLastReport.IsEnabled = true;

            string freedStr = res.FreedMB >= 1024.0 ? $"{res.FreedMB / 1024.0:F2} GB" : $"{res.FreedMB:F0} MB";
            txtRamBoosterStatus.Text = L.T(
                $"✅ تم تحرير {freedStr} من الرام ({res.BeforeUsedGB:F2} GB ← {res.AfterUsedGB:F2} GB من أصل {res.TotalGB:F1} GB) • أُغلقت 0 تطبيقات.",
                $"✅ Freed {freedStr} RAM ({res.BeforeUsedGB:F2} GB -> {res.AfterUsedGB:F2} GB of {res.TotalGB:F1} GB) • 0 apps closed.");
            var snap = await Task.Run(() => SystemTweaksService.GetSystemHealthSnapshot(includeDrives: false));
            UpdateHealthCards(snap);
        });

        if (lastRes != null)
        {
            var dlg = new RamCleanupReportDialog(this, lastRes);
            dlg.ShowDialog();
        }
    }

    private void BtnRamLastReport_Click(object sender, RoutedEventArgs e)
    {
        if (_lastRamResult == null) return;
        var dlg = new RamCleanupReportDialog(this, _lastRamResult);
        dlg.ShowDialog();
    }

    private void BtnAddGameExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T("اختر ملف تشغيل اللعبة أو البرنامج (.exe)", "Select game or app executable (.exe)"),
            Filter = "Executable Files (*.exe)|*.exe"
        };
        if (dlg.ShowDialog() != true) return;
        string name = Path.GetFileName(dlg.FileName);
        if (!_settings.RamBooster.WatchedExecutables.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.RamBooster.WatchedExecutables.Add(name);
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshWatchedGamesChips();
        }
    }

    private void BtnAddRunningGameExe_Click(object sender, RoutedEventArgs e)
    {
        var runningNames = Process.GetProcesses()
            .Select(p => { try { return p.ProcessName + ".exe"; } catch { return ""; } finally { p.Dispose(); } })
            .Where(n => !string.IsNullOrWhiteSpace(n) && n.Length > 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pickWin = new Wpf.Ui.Controls.FluentWindow
        {
            Owner = this,
            Width = 380,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.Mica,
            ExtendsContentIntoTitleBar = true,
            FlowDirection = FlowDirection,
            Title = L.T("اختيار برنامج يعمل حالياً", "Pick Running Process")
        };
        WindowBoundsHelper.AttachResponsiveDialogBounds(pickWin, this);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tb = new Wpf.Ui.Controls.TitleBar { Title = pickWin.Title, ShowMinimize = false, ShowMaximize = false, ShowClose = true, Height = 34 };
        Grid.SetRow(tb, 0); root.Children.Add(tb);

        var lst = new ListBox { ItemsSource = runningNames, Margin = new Thickness(14, 6, 14, 8) };
        Grid.SetRow(lst, 1); root.Children.Add(lst);

        var btnAdd = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إضافة المحدد", "Add Selected"),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            Margin = new Thickness(14, 0, 14, 12),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        btnAdd.Click += (_, _) =>
        {
            if (lst.SelectedItem is string chosen &&
                !_settings.RamBooster.WatchedExecutables.Any(x => x.Equals(chosen, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.RamBooster.WatchedExecutables.Add(chosen);
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                RefreshWatchedGamesChips();
            }
            pickWin.Close();
        };
        Grid.SetRow(btnAdd, 2); root.Children.Add(btnAdd);
        pickWin.Content = root;
        pickWin.ShowDialog();
    }

    private void RamOptionToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.RamBooster.PurgeStandbyList = chkRamPurgeStandby.IsChecked == true;
        _settings.RamBooster.IgnoreAlreadyRunningOnStart = chkRamIgnoreAlreadyOpen.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        AppendLog(_settings.RamBooster.IgnoreAlreadyRunningOnStart
            ? L.T("[مراقب الرام] تم تفعيل تجاهل البرامج/Steam المفتوحة مسبقاً عند بدء المراقب (التحرير عند التشغيل الجديد فقط).",
                  "[RAM Watcher] Enabled ignoring already-open apps/Steam on watcher startup (boost on new launches only).")
            : L.T("[مراقب الرام] تم إلغاء تجاهل البرامج المفتوحة مسبقاً (سيحرّر الرام حتى لو كان Steam مفتوحاً عند بدء المراقب).",
                  "[RAM Watcher] Disabled ignoring already-open apps (will boost even if Steam is already running at watcher start)."));
    }

    private async void BtnSaveRamWatcher_Click(object sender, RoutedEventArgs e)
    {
        _settings.RamBooster.AutoBoostOnGameLaunch = chkAutoRamBoostGame.IsChecked == true;
        _settings.RamBooster.PurgeStandbyList = chkRamPurgeStandby.IsChecked == true;
        _settings.RamBooster.IgnoreAlreadyRunningOnStart = chkRamIgnoreAlreadyOpen.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        await RunBusyAsync(L.T("جارٍ حفظ وتطبيق مراقب الألعاب...", "Saving game RAM watcher..."), async () =>
        {
            bool ok = await Task.Run(() => RamOptimizerService.SetAutoGameWatcherEnabledAsync(_settings.RamBooster, AppendLog));
            brdRamBoosterStatus.Visibility = _settings.RamBooster.AutoBoostOnGameLaunch ? Visibility.Visible : Visibility.Collapsed;
            txtRamBoosterStatus.Text = _settings.RamBooster.AutoBoostOnGameLaunch
                ? (ok
                    ? L.T($"🟢 مفعّل ونشط — سيُحرّر الرام تلقائياً عند فتح ({string.Join(", ", _settings.RamBooster.WatchedExecutables)}).",
                          $"🟢 Enabled & active — auto-boosts RAM on launch of ({string.Join(", ", _settings.RamBooster.WatchedExecutables)}).")
                    : L.T("⚠️ تعذّر تسجيل المهمة (تأكد من التشغيل من ملف Win11Cleaner.exe).",
                          "⚠️ Could not register watcher task (requires running Win11Cleaner.exe)."))
                : L.T("تم إيقاف وحذف مراقب الألعاب بالكامل (صفر استهلاك بالخلفية).",
                      "Game watcher disabled and removed (zero background usage).");
        });
    }

    // ==================== PAGE 4: APPS & UPDATES MANAGER + DEEP UNINSTALLER ====================

    private void SoftSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (pnlSoftInstalled == null) return;
        pnlSoftInstalled.Visibility = rbSoftTabInstalled.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlSoftAppx.Visibility = rbSoftTabAppx.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlSoftSearch.Visibility = rbSoftTabSearch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlSoftPacks.Visibility = rbSoftTabPacks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlSoftSchedule.Visibility = rbSoftTabSchedule.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnSoftMoreTools_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = btnSoftMoreTools, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(MakeMenuItem(L.T("☑️ تحديد الكل", "☑️ Select All"), () => BtnSoftSelectAll_Click(sender, e)));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء تحديد الكل", "⬜ Clear All"), () => BtnSoftClearAll_Click(sender, e)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeMenuItem(L.T("📌 تثبيت / إلغاء تجاهل التحديثات (Pin)", "📌 Pin / Unpin Updates"), () => BtnSoftTogglePin_Click(sender, e)));
        menu.Items.Add(MakeMenuItem(L.T("🕵️ فحص مخلفات برنامج محذوف", "🕵️ Scan Removed App Leftovers"), () => BtnSoftScanOrphan_Click(sender, e)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeMenuItem(L.T("📥 استيراد .ubundle / JSON", "📥 Import .ubundle / JSON"), () => BtnSoftImportBundle_Click(sender, e)));
        menu.Items.Add(MakeMenuItem(L.T("📤 تصدير .ubundle / JSON", "📤 Export .ubundle / JSON"), () => BtnSoftExportBundle_Click(sender, e)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeMenuItem(L.T("🛠️ إصلاح WinGet", "🛠️ Repair WinGet"), () => BtnSoftRepairWinGet_Click(sender, e)));
        menu.IsOpen = true;
    }

    private void ApplySoftSort()
    {
        GridSortHelper.ApplySort(_softView, GridSortHelper.SelectedTag(cmbSoftSort, "InstallDateSortKey"), _softSortDesc, "Name", false);
        GridSortHelper.UpdateDirectionButton(btnSoftSortDir, _softSortDesc);
    }

    private void SoftSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplySoftSort();
    }

    private void SoftSortDir_Click(object sender, RoutedEventArgs e)
    {
        _softSortDesc = !_softSortDesc;
        ApplySoftSort();
    }

    private void ApplyCatSort()
    {
        GridSortHelper.ApplySort(_catView, GridSortHelper.SelectedTag(cmbCatSort, "Name"), _catSortDesc, "Id", false);
        GridSortHelper.UpdateDirectionButton(btnCatSortDir, _catSortDesc);
    }

    private void CatSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyCatSort();
    }

    private void CatSortDir_Click(object sender, RoutedEventArgs e)
    {
        _catSortDesc = !_catSortDesc;
        ApplyCatSort();
    }

    private void ApplyPackSort()
    {
        GridSortHelper.ApplySort(_packView, GridSortHelper.SelectedTag(cmbPackSort, "Category"), _packSortDesc, "Name", false);
        GridSortHelper.UpdateDirectionButton(btnPackSortDir, _packSortDesc);
    }

    private void PackSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyPackSort();
    }

    private void PackSortDir_Click(object sender, RoutedEventArgs e)
    {
        _packSortDesc = !_packSortDesc;
        ApplyPackSort();
    }

    private void PopulateSoftwareList(List<ManagedPackageItem> apps)
    {
        _softPackages.Clear();
        foreach (var a in apps) _softPackages.Add(a);
        ApplySoftSort();
        _softView?.Refresh();
        PopulateStarterPacks();
        UpdateSoftwareStats();
    }

    private void PopulateStarterPacks()
    {
        // Categories synced after load
        var list = PackageManagerService.GetStarterPacksCatalog(_softPackages);
        _starterPacks.Clear();
        foreach (var s in list) _starterPacks.Add(s);
        ApplyPackSort();
    }

    private bool FilterSoftwarePredicate(object obj)
    {
        if (obj is not ManagedPackageItem p) return false;
        int fIdx = cmbFilterSoftware?.SelectedIndex ?? 0;
        bool passFilter = fIdx switch
        {
            1 => p.HasUpdate,
            2 => p.Source == "winget",
            3 => p.Source == "msstore",
            4 => p.IsEffectivelyIgnored,
            _ => true
        };
        if (!passFilter) return false;

        string q = (txtSearchSoftware?.Text ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return true;
        return p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               p.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSoftwareStats()
    {
        if (txtSoftStats == null) return;
        int total = _softPackages.Count;
        int updates = _softPackages.Count(p => p.HasUpdate && !p.IsEffectivelyIgnored);
        int pinned = _softPackages.Count(p => p.IsEffectivelyIgnored);
        int wg = _softPackages.Count(p => p.Source is "winget" or "msstore");

        txtSoftStats.Text = L.T(
            $"إجمالي البرامج: {total}  |  WinGet/Store: {wg}  |  تحديثات متاحة: {updates}  |  مثبّت/متجاهَل: {pinned}  |  أحدث نسخة: Profiles\\latest_apps.ubundle",
            $"Total Apps: {total}  |  WinGet/Store: {wg}  |  Updates Available: {updates}  |  Pinned: {pinned}  |  Auto-saved: Profiles\\latest_apps.ubundle");

        if (badgeUpdatesNav != null && txtBadgeUpdatesNav != null)
        {
            txtBadgeUpdatesNav.Text = updates.ToString();
            badgeUpdatesNav.Visibility = updates > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void TxtSearchSoftware_TextChanged(object sender, TextChangedEventArgs e) => _softView?.Refresh();
    private void CmbFilterSoftware_SelectionChanged(object sender, SelectionChangedEventArgs e) => _softView?.Refresh();

    private void BtnSoftSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_softView == null) return;
        foreach (var item in _softView.Cast<ManagedPackageItem>()) item.Selected = true;
    }

    private void BtnSoftClearAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _softPackages) item.Selected = false;
    }

    private async void BtnSoftScan_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("software", L.T("جارٍ فحص البرامج والتحديثات...", "Scanning apps & updates..."), async () =>
        {
            var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
            PopulateSoftwareList(apps);
            _settings.PeriodicChecks.LastSoftwareCheckUtc = DateTime.UtcNow.ToString("O");
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshPeriodicLastCheckedLabels();
        }, btnSoftScanTop);
    }

    private void LoadPeriodicCheckSettingsIntoUi()
    {
        var pc = _settings.PeriodicChecks ??= new PeriodicUpdateCheckSettings();
        if (cmbSoftPeriodicInterval != null)
        {
            cmbSoftPeriodicInterval.SelectedIndex = PeriodicUpdateCheckService.HoursToComboIndex(pc.SoftwareIntervalHours);
            chkSoftPeriodicToast.IsChecked = pc.EnableWindowsToastNotifications;
            chkSoftPeriodicBattery.IsChecked = pc.SkipOnBattery;
            chkSoftPeriodicBgTask.IsChecked = pc.EnableBackgroundTask;
        }
        if (cmbDrvPeriodicInterval != null)
        {
            cmbDrvPeriodicInterval.SelectedIndex = PeriodicUpdateCheckService.HoursToComboIndex(pc.DriverIntervalHours);
            chkDrvPeriodicToast.IsChecked = pc.EnableWindowsToastNotifications;
            chkDrvPeriodicBattery.IsChecked = pc.SkipOnBattery;
            chkDrvPeriodicBgTask.IsChecked = pc.EnableBackgroundTask;
        }
        RefreshPeriodicLastCheckedLabels();
    }

    private void RefreshPeriodicLastCheckedLabels()
    {
        var pc = _settings.PeriodicChecks ?? new PeriodicUpdateCheckSettings();
        if (txtSoftPeriodicLast != null)
            txtSoftPeriodicLast.Text = L.T(
                $"آخر فحص: {PeriodicUpdateCheckService.FormatLastChecked(pc.LastSoftwareCheckUtc)}",
                $"Last checked: {PeriodicUpdateCheckService.FormatLastChecked(pc.LastSoftwareCheckUtc)}");
        if (txtDrvPeriodicLast != null)
            txtDrvPeriodicLast.Text = L.T(
                $"آخر فحص: {PeriodicUpdateCheckService.FormatLastChecked(pc.LastDriverCheckUtc)}",
                $"Last checked: {PeriodicUpdateCheckService.FormatLastChecked(pc.LastDriverCheckUtc)}");
    }

    private async void BtnPeriodicSave_Click(object sender, RoutedEventArgs e)
    {
        var pc = _settings.PeriodicChecks ??= new PeriodicUpdateCheckSettings();
        bool fromDrivers = ReferenceEquals(sender, btnDrvPeriodicSave);

        if (cmbSoftPeriodicInterval != null)
            pc.SoftwareIntervalHours = PeriodicUpdateCheckService.ComboIndexToHours(cmbSoftPeriodicInterval.SelectedIndex);
        if (cmbDrvPeriodicInterval != null)
            pc.DriverIntervalHours = PeriodicUpdateCheckService.ComboIndexToHours(cmbDrvPeriodicInterval.SelectedIndex);

        if (fromDrivers)
        {
            pc.EnableWindowsToastNotifications = chkDrvPeriodicToast.IsChecked == true;
            pc.SkipOnBattery = chkDrvPeriodicBattery.IsChecked == true;
            pc.EnableBackgroundTask = chkDrvPeriodicBgTask.IsChecked == true;
        }
        else
        {
            pc.EnableWindowsToastNotifications = chkSoftPeriodicToast.IsChecked == true;
            pc.SkipOnBattery = chkSoftPeriodicBattery.IsChecked == true;
            pc.EnableBackgroundTask = chkSoftPeriodicBgTask.IsChecked == true;
        }

        // Keep both tabs in sync
        if (chkSoftPeriodicToast != null) chkSoftPeriodicToast.IsChecked = pc.EnableWindowsToastNotifications;
        if (chkSoftPeriodicBattery != null) chkSoftPeriodicBattery.IsChecked = pc.SkipOnBattery;
        if (chkSoftPeriodicBgTask != null) chkSoftPeriodicBgTask.IsChecked = pc.EnableBackgroundTask;
        if (chkDrvPeriodicToast != null) chkDrvPeriodicToast.IsChecked = pc.EnableWindowsToastNotifications;
        if (chkDrvPeriodicBattery != null) chkDrvPeriodicBattery.IsChecked = pc.SkipOnBattery;
        if (chkDrvPeriodicBgTask != null) chkDrvPeriodicBgTask.IsChecked = pc.EnableBackgroundTask;

        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        await RunBusyAsync(L.T("جارٍ حفظ إعدادات الفحص الدوري...", "Saving periodic auto-check settings..."), async () =>
        {
            if (pc.EnableBackgroundTask)
                await PeriodicUpdateCheckService.RegisterBackgroundNotifierTaskAsync(pc, AppendLog);
            else
                await PeriodicUpdateCheckService.UnregisterBackgroundNotifierTaskAsync(AppendLog);

            AppendLog(L.T(
                $"[الفحص الدوري] تم الحفظ (البرامج: {pc.SoftwareIntervalHours}س | التعريفات: {pc.DriverIntervalHours}س | إشعار Toast: {(pc.EnableWindowsToastNotifications ? "مفعّل" : "معطّل")}).",
                $"[Auto-Check] Saved (Software: {pc.SoftwareIntervalHours}h | Drivers: {pc.DriverIntervalHours}h | Toast: {(pc.EnableWindowsToastNotifications ? "On" : "Off")})."));
        });
    }

    private async void BtnSoftUpdateSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _softPackages.Where(p => p.Selected && p.Source is "winget" or "msstore").ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("حدّد برنامجاً واحداً على الأقل من WinGet أو Microsoft Store للتحديث.", "Select at least one WinGet or Microsoft Store app to update."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await RunBatchPackageOpsAsync(targets, isUpgrade: true);
    }

    private async void BtnSoftUpdateAll_Click(object sender, RoutedEventArgs e)
    {
        var targets = _softPackages.Where(p => p.HasUpdate && !p.IsEffectivelyIgnored).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("كل برامجك محدّثة بالفعل! 🎉", "All your apps are already up to date! 🎉"),
                L.T("محدّث", "Up to date"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (System.Windows.MessageBox.Show(
                L.T($"سيتم تحديث {targets.Count} برنامج متاح (مع فحص البرامج المفتوحة عبر RestartManager). متابعة؟",
                    $"Update {targets.Count} available app(s) (with RestartManager running-app check)?"),
                L.T("تحديث كل البرامج", "Update All Apps"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await RunBatchPackageOpsAsync(targets, isUpgrade: true);
    }

    private async Task RunBatchPackageOpsAsync(List<ManagedPackageItem> targets, bool isUpgrade)
    {
        await RunBusyAsync(L.T(isUpgrade ? "جارٍ تحديث البرامج..." : "جارٍ تثبيت البرامج...", isUpgrade ? "Updating apps..." : "Installing apps..."), async () =>
        {
            int ok = 0, fail = 0;
            bool anyReboot = false;
            for (int i = 0; i < targets.Count; i++)
            {
                var pkg = targets[i];
                SetProgress(i, targets.Count, L.T($"({i + 1}/{targets.Count}) {pkg.Name}", $"({i + 1}/{targets.Count}) {pkg.Name}"));

                if (isUpgrade)
                {
                    var running = RestartManagerHelper.FindRunningProcessesForApp(pkg.InstallLocation, null);
                    if (running.Count > 0)
                    {
                        var ans = System.Windows.MessageBox.Show(
                            L.T($"البرنامج {pkg.Name} مفتوح حالياً ({string.Join(", ", running.Select(r => r.ProcessName))}).\nهل تريد إغلاقه بأمان لإكمال التحديث؟ (لا = تخطي)",
                                $"{pkg.Name} is currently open ({string.Join(", ", running.Select(r => r.ProcessName))}).\nClose it safely to continue? (No = skip)"),
                            L.T("برنامج مفتوح", "App Running"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                        if (ans == MessageBoxResult.Yes)
                            await RestartManagerHelper.CloseProcessesSafelyAsync(running, AppendLog);
                        else
                            continue;
                    }
                }

                var (success, reboot, _) = await Task.Run(() => PackageManagerService.InstallOrUpdatePackageAsync(
                    pkg, isUpgrade, interactive: false, AppendLog,
                    (pct, spd) => SetProgress(
                        pct, 100,
                        L.T($"📦 \u2066[{i + 1}/{targets.Count}]\u2069 \u2066{pkg.Name}\u2069 — \u2066{pct}%\u2069",
                            $"📦 [{i + 1}/{targets.Count}] {pkg.Name} — {pct}%"),
                        indeterminate: false, speedBadge: spd)));

                if (success) ok++;
                else fail++;
                if (reboot) anyReboot = true;
            }

            var refreshed = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
            PopulateSoftwareList(refreshed);

            System.Windows.MessageBox.Show(
                L.T($"اكتملت العملية!\n• نجح: {ok}\n• فشل/تُخطّي: {fail}" + (anyReboot ? "\n• يُنصح بإعادة تشغيل الجهاز لإكمال بعض التحديثات." : ""),
                    $"Finished!\n• Succeeded: {ok}\n• Failed/Skipped: {fail}" + (anyReboot ? "\n• PC restart recommended to finish some updates." : "")),
                L.T("مدير البرامج", "Apps Manager"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnSoftDeepUninstall_Click(object sender, RoutedEventArgs e)
    {
        var target = _softPackages.FirstOrDefault(p => p.Selected) ?? dgSoftware.SelectedItem as ManagedPackageItem;
        if (target == null)
        {
            System.Windows.MessageBox.Show(
                L.T("اختر برنامجاً واحداً من الجدول لإزالته بعمق مع مخلفاته.", "Select one app from the list to deep-uninstall with leftovers."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new DeepUninstallDialog(this, target, _softPackages.ToList(), AppendLog);
        dlg.ShowDialog();
        if (dlg.DidRunUninstaller || dlg.DidCleanSomething)
        {
            await RunBusyAsync(L.T("جارٍ تحديث قائمة البرامج...", "Refreshing apps list..."), async () =>
            {
                var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
                PopulateSoftwareList(apps);
            });
        }
    }

    private void BtnSoftScanOrphan_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DeepUninstallDialog(this, null, _softPackages.ToList(), AppendLog);
        dlg.ShowDialog();
    }

    private async void BtnSoftTogglePin_Click(object sender, RoutedEventArgs e)
    {
        var targets = _softPackages.Where(p => p.Selected && p.Source is "winget" or "msstore").ToList();
        if (targets.Count == 0 && dgSoftware.SelectedItem is ManagedPackageItem sel && sel.Source is "winget" or "msstore")
            targets.Add(sel);

        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("حدّد برنامجاً من WinGet/Store لتثبيت نسخته أو إلغاء التجاهل.", "Select a WinGet/Store app to pin or unpin updates."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await RunBusyAsync(L.T("جارٍ تحديث حالة Pin/Ignore...", "Updating Pin/Ignore status..."), async () =>
        {
            foreach (var p in targets)
            {
                bool nextPin = !p.IsPinnedOrIgnored;
                await Task.Run(() => PackageManagerService.SetPackagePinnedOrIgnoredAsync(p, nextPin, AppendLog));
                if (nextPin) p.HasUpdate = false;
            }
            UpdateSoftwareStats();
            _softView?.Refresh();
        });
    }

    private async void BtnSoftImportBundle_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "UniGetUI Bundle / WinGet JSON (*.ubundle;*.json)|*.ubundle;*.json|All Files (*.*)|*.*",
            InitialDirectory = RuntimePaths.ProfilesDir
        };
        if (dlg.ShowDialog() != true) return;

        var doc = PackageManagerService.ImportBundleFile(dlg.FileName);
        if (doc.packages.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("لم يُعثر على حزم WinGet أو Microsoft Store صالحة داخل الملف.", "No valid WinGet or Microsoft Store packages found in file."),
                L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var syntheticSnap = new CloudSnapshotEntry
        {
            Id = dlg.FileName,
            Provider = "Local",
            FileName = Path.GetFileName(dlg.FileName),
            CreatedAtLocal = File.GetLastWriteTime(dlg.FileName).ToString("yyyy-MM-dd HH:mm:ss"),
            MachineName = "Imported Bundle",
            PackagesCount = doc.packages.Count
        };
        var installedIds = _softPackages.Where(p => !string.IsNullOrWhiteSpace(p.Id)).Select(p => p.Id);
        var wizard = new CloudRestoreWizardDialog(this, _settings, new List<CloudSnapshotEntry> { syntheticSnap }, installedIds, AppendLog);
        if (wizard.ShowDialog() == true && wizard.ConfirmedPlan != null && wizard.LoadedPayload != null)
            await ExecuteSelectiveRestorePlanAsync(wizard.LoadedPayload, wizard.ConfirmedPlan);
    }

    private void BtnSoftExportBundle_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "UniGetUI Bundle (*.ubundle)|*.ubundle|WinGet Export JSON (*.json)|*.json",
            FileName = $"Win11Cleaner_Apps_{DateTime.Now:yyyy-MM-dd}.ubundle",
            InitialDirectory = RuntimePaths.ProfilesDir
        };
        if (dlg.ShowDialog() != true) return;
        PackageManagerService.ExportBundleFile(dlg.FileName, _softPackages);
        AppendLog(L.T($"[تم التصدير] تم تصدير قائمة البرامج إلى: {dlg.FileName}", $"[Exported] Exported app list to: {dlg.FileName}"));
    }

    private async void BtnSoftRepairWinGet_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ إصلاح WinGet...", "Repairing WinGet..."), async () =>
        {
            await Task.Run(() => PackageManagerService.RepairWinGetAsync(AppendLog));
            var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
            PopulateSoftwareList(apps);
        });
    }

    private void TxtCatalogQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnCatalogSearch_Click(sender, e);
    }

    private async void BtnCatalogSearch_Click(object sender, RoutedEventArgs e)
    {
        string q = txtCatalogQuery.Text.Trim();
        if (q.Length < 2) return;
        await RunConcurrentScanAsync("soft_catalog", L.T($"جارٍ البحث عن {q}...", $"Searching for {q}..."), async () =>
        {
            var found = await Task.Run(() => PackageManagerService.SearchCatalogAsync(q, AppendLog));
            _catalogResults.Clear();
            foreach (var f in found) _catalogResults.Add(f);
        }, btnCatalogSearch);
    }

    private async void BtnCatalogInstallSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _catalogResults.Where(p => p.Selected).ToList();
        if (targets.Count == 0) return;
        await RunBatchPackageOpsAsync(targets, isUpgrade: false);
    }

    private void BtnPacksSelectRec_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in _starterPacks) s.Selected = s.IsRecommended && !s.IsAlreadyInstalled;
    }

    private void BtnPacksClear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in _starterPacks) s.Selected = false;
    }

    private async void BtnInstallStarterPacks_Click(object sender, RoutedEventArgs e)
    {
        var targets = _starterPacks
            .Where(s => s.Selected)
            .Select(s => new ManagedPackageItem { Id = s.Id, Name = s.Name, Source = s.Source, IsStoreApp = s.Source == "msstore" })
            .ToList();
        if (targets.Count == 0) return;
        await RunBatchPackageOpsAsync(targets, isUpgrade: false);
    }

    private void CmbUpdSchedFreq_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateV14SchedulePickerVisibility();
    private void CmbBkpSchedFreq_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateV14SchedulePickerVisibility();

    private void UpdateV14SchedulePickerVisibility()
    {
        if (cmbUpdSchedFreq == null || cmbBkpSchedFreq == null) return;
        string uFreq = (cmbUpdSchedFreq.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Weekly";
        cmbUpdSchedDayOfWeek.Visibility = uFreq == "Weekly" ? Visibility.Visible : Visibility.Collapsed;
        cmbUpdSchedDayOfMonth.Visibility = uFreq == "Monthly" ? Visibility.Visible : Visibility.Collapsed;

        string bFreq = (cmbBkpSchedFreq.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Weekly";
        cmbBkpSchedDayOfWeek.Visibility = bFreq == "Weekly" ? Visibility.Visible : Visibility.Collapsed;
        cmbBkpSchedDayOfMonth.Visibility = bFreq == "Monthly" ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BtnUpdSchedSave_Click(object sender, RoutedEventArgs e)
    {
        var s = _settings.ScheduledUpdates;
        s.Enabled = true;
        s.Frequency = (cmbUpdSchedFreq.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Weekly";
        s.DayOfWeek = Math.Clamp(cmbUpdSchedDayOfWeek.SelectedIndex, 0, 6);
        s.DayOfMonth = Math.Clamp(cmbUpdSchedDayOfMonth.SelectedIndex + 1, 1, 28);
        s.Hour = Math.Clamp(cmbUpdSchedHour.SelectedIndex, 0, 23);
        s.Minute = Math.Clamp(cmbUpdSchedMinute.SelectedIndex, 0, 59);
        s.IncludeMsStore = chkUpdIncludeStore.IsChecked == true;
        s.RunMissed = chkUpdSchedMissed.IsChecked == true;
        s.AllowOnBattery = chkUpdSchedBattery.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        await RunBusyAsync(L.T("جارٍ تفعيل جدولة تحديث البرامج...", "Registering app updates schedule..."), async () =>
        {
            await Task.Run(() => PackageManagerService.RegisterScheduledUpdatesAsync(s, AppendLog));
            var st = await Task.Run(PackageManagerService.GetScheduledUpdatesStatusAsync);
            txtUpdSchedStatus.Text = st.Exists
                ? L.T($"🟢 مفعّل — التشغيل القادم: {st.NextRun}", $"🟢 Active — Next run: {st.NextRun}")
                : L.T("غير مفعّل حالياً.", "Not currently scheduled.");
        });
    }

    private async void BtnUpdSchedRunNow_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ تشغيل تحديث البرامج المجدول الآن...", "Running scheduled app updates now..."), async () =>
        {
            await Task.Run(() => PackageManagerService.RunScheduledUpdatesCliAsync(_settings.ScheduledUpdates, AppendLog));
            var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
            PopulateSoftwareList(apps);
        });
    }

    private async void BtnUpdSchedRemove_Click(object sender, RoutedEventArgs e)
    {
        _settings.ScheduledUpdates.Enabled = false;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        await Task.Run(() => PackageManagerService.UnregisterScheduledUpdatesAsync(AppendLog));
        txtUpdSchedStatus.Text = L.T("تم إيقاف وحذف الجدولة.", "Schedule disabled and deleted.");
    }

    // ==================== PAGE 5: CLOUD & LOCAL DATED BACKUP + SELECTIVE RESTORE ====================

    private void RefreshCloudStatusPills()
    {
        if (txtDriveConnStatus == null) return;
        bool driveOk = CloudBackupService.IsGoogleDriveConnected(_settings.CloudBackup);
        txtDriveConnStatus.Text = driveOk
            ? L.T($"🟢 متصل ({(string.IsNullOrEmpty(_settings.CloudBackup.GoogleConnectedEmail) ? "Drive" : _settings.CloudBackup.GoogleConnectedEmail)})",
                  $"🟢 Connected ({(string.IsNullOrEmpty(_settings.CloudBackup.GoogleConnectedEmail) ? "Drive" : _settings.CloudBackup.GoogleConnectedEmail)})")
            : L.T("غير متصل", "Disconnected");
        brdDriveConnStatus.Background = (Brush)Resources[driveOk ? "SuccessSoft" : "RowUnknownBg"];
        txtDriveConnStatus.Foreground = (Brush)Resources[driveOk ? "SuccessBrush" : "RowUnknownFg"];

        bool gistOk = CloudBackupService.IsGitHubGistConnected(_settings.CloudBackup);
        txtGistConnStatus.Text = gistOk
            ? L.T($"🟢 متصل (@{_settings.CloudBackup.GitHubConnectedUser})", $"🟢 Connected (@{_settings.CloudBackup.GitHubConnectedUser})")
            : L.T("غير متصل", "Disconnected");
        brdGistConnStatus.Background = (Brush)Resources[gistOk ? "SuccessSoft" : "RowUnknownBg"];
        txtGistConnStatus.Foreground = (Brush)Resources[gistOk ? "SuccessBrush" : "RowUnknownFg"];
    }

    private void CloudChannelToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressCloudToggleSave || _settings.CloudBackup == null) return;
        _settings.CloudBackup.EnableGoogleDriveApi = chkEnableGoogleDrive.IsChecked == true;
        _settings.CloudBackup.EnableGitHubGist = chkEnableGitHubGist.IsChecked == true;
        _settings.CloudBackup.EnableCustomLocalMirror = chkEnableLocalMirror.IsChecked == true;
        _settings.CloudBackup.CustomLocalMirrorDir = txtLocalMirrorDir.Text.Trim();
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private void BtnOpenCloudGuide_Click(object sender, RoutedEventArgs e)
    {
        new CloudSetupGuideDialog(this).ShowDialog();
    }

    private void BtnPickLocalMirror_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("اختر مجلداً لحفظ النسخ المؤرّخة المطابقة", "Choose folder for dated mirror backups") };
        if (dlg.ShowDialog() != true) return;
        txtLocalMirrorDir.Text = dlg.FolderName;
        _settings.CloudBackup.CustomLocalMirrorDir = dlg.FolderName;
        _settings.CloudBackup.EnableCustomLocalMirror = true;
        chkEnableLocalMirror.IsChecked = true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
    }

    private async void BtnGoogleDriveConnect_Click(object sender, RoutedEventArgs e)
    {
        string cid = txtGoogleClientId.Text.Trim();
        string csec = pwdGoogleClientSecret.Password.Trim();
        await RunBusyAsync(L.T("بانتظار تسجيل الدخول إلى Google Drive في المتصفح...", "Waiting for Google Drive sign-in in browser..."), async () =>
        {
            var (ok, email, err) = await CloudBackupService.ConnectGoogleDriveInteractiveAsync(cid, csec, AppendLog);
            if (!ok)
            {
                System.Windows.MessageBox.Show(err, L.T("Google Drive", "Google Drive"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            pwdGoogleClientSecret.Password = "";
            _settings.CloudBackup.GoogleConnectedEmail = email;
            _settings.CloudBackup.EnableGoogleDriveApi = true;
            _suppressCloudToggleSave = true;
            chkEnableGoogleDrive.IsChecked = true;
            _suppressCloudToggleSave = false;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshCloudStatusPills();

            await AutoFetchAfterConnectAndPromptRestoreAsync();
        });
    }

    private void BtnGoogleDriveDisconnect_Click(object sender, RoutedEventArgs e)
    {
        DpapiSecretStore.ClearGoogleCredentials();
        _settings.CloudBackup.GoogleConnectedEmail = "";
        _settings.CloudBackup.EnableGoogleDriveApi = false;
        _suppressCloudToggleSave = true;
        chkEnableGoogleDrive.IsChecked = false;
        _suppressCloudToggleSave = false;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        RefreshCloudStatusPills();
        AppendLog(L.T("[Google Drive] تم فصل الحساب وحذف رمز التحديث المشفّر محلياً.", "[Google Drive] Disconnected and cleared local DPAPI refresh token."));
    }

    private async void BtnGitHubGistConnect_Click(object sender, RoutedEventArgs e)
    {
        string pat = pwdGitHubGistToken.Password.Trim();
        await RunBusyAsync(L.T("جارٍ ربط خزنة GitHub Private Gist...", "Connecting GitHub Private Gist vault..."), async () =>
        {
            var (ok, user, gistId, err) = await CloudBackupService.ConnectGitHubGistAsync(pat, AppendLog);
            if (!ok)
            {
                System.Windows.MessageBox.Show(err, "GitHub Private Gist", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            pwdGitHubGistToken.Password = "";
            _settings.CloudBackup.GitHubConnectedUser = user;
            if (!string.IsNullOrEmpty(gistId))
                _settings.CloudBackup.GitHubVaultGistId = gistId;
            _settings.CloudBackup.EnableGitHubGist = true;
            _suppressCloudToggleSave = true;
            chkEnableGitHubGist.IsChecked = true;
            _suppressCloudToggleSave = false;
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshCloudStatusPills();

            await AutoFetchAfterConnectAndPromptRestoreAsync();
        });
    }

    private void BtnGitHubGistDisconnect_Click(object sender, RoutedEventArgs e)
    {
        DpapiSecretStore.ClearGitHubGistCredentials();
        _settings.CloudBackup.GitHubConnectedUser = "";
        _settings.CloudBackup.GitHubVaultGistId = "";
        _settings.CloudBackup.EnableGitHubGist = false;
        _suppressCloudToggleSave = true;
        chkEnableGitHubGist.IsChecked = false;
        _suppressCloudToggleSave = false;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        RefreshCloudStatusPills();
        AppendLog(L.T("[GitHub Gist] تم فصل الخزنة وحذف التوكن المحلي.", "[GitHub Gist] Disconnected and removed local DPAPI token."));
    }

    private async Task AutoFetchAfterConnectAndPromptRestoreAsync()
    {
        var snaps = await Task.Run(() => CloudBackupService.FetchAvailableCloudAndLocalSnapshotsAsync(_settings, AppendLog));
        _latestKnownSnapshots = snaps;
        if (snaps.Count == 0) return;

        var newest = snaps.FirstOrDefault(s => s.MachineName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) ?? snaps[0];
        txtLatestCloudSnap.Text = FormatLatestSnapshotsSummary(snaps);

        if (System.Windows.MessageBox.Show(
                L.T($"تم العثور تلقائياً على نسخة احتياطية سحابية/محلية مؤرّخة!\n\n{newest.DisplayLabel}\n\nهل تريد فتح معالج الاستعادة التفاعلي الآن لمراجعة واختيار ما يُستعاد؟",
                    $"Automatically discovered a dated backup!\n\n{newest.DisplayLabel}\n\nOpen the interactive Selective Restore Wizard now to review & choose what to restore?"),
                L.T("تم اكتشاف نسخة احتياطية!", "Backup Discovered!"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            OpenRestoreWizardWithSnapshots(snaps);
        }
    }

    private static string FormatLatestSnapshotsSummary(List<CloudSnapshotEntry> snaps)
    {
        if (snaps.Count == 0)
            return L.T("لم يُعثر على أي نسخ محفوظة حتى الآن.", "No snapshots found yet.");

        string thisPc = Environment.MachineName;
        var thisPcSnap = snaps.FirstOrDefault(s => s.MachineName.Equals(thisPc, StringComparison.OrdinalIgnoreCase));
        var chosen = thisPcSnap ?? snaps[0];
        int pcCount = snaps
            .Select(s => string.IsNullOrWhiteSpace(s.MachineName) ? "PC" : s.MachineName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        string scopeNote = pcCount > 1
            ? L.T($" • ({pcCount} أجهزة / {snaps.Count} نسخة)", $" • ({pcCount} PCs / {snaps.Count} snapshots)")
            : L.T($" • (إجمالي {snaps.Count} نسخة)", $" • ({snaps.Count} snapshot(s))");

        return thisPcSnap != null
            ? L.T($"🌟 أحدث نسخة لهذا الجهاز: {chosen.DisplayLabel}{scopeNote}",
                  $"🌟 Latest for this PC: {chosen.DisplayLabel}{scopeNote}")
            : L.T($"🌟 أحدث نسخة مكتشفة: {chosen.DisplayLabel}{scopeNote}",
                  $"🌟 Latest detected backup: {chosen.DisplayLabel}{scopeNote}");
    }

    private async void BtnCloudFetchLatest_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("جارٍ البحث عن أحدث نسخة احتياطية سحابية ومحلية...", "Fetching latest cloud & local snapshots..."), async () =>
        {
            var snaps = await Task.Run(() => CloudBackupService.FetchAvailableCloudAndLocalSnapshotsAsync(_settings, AppendLog));
            _latestKnownSnapshots = snaps;
            txtLatestCloudSnap.Text = snaps.Count > 0
                ? FormatLatestSnapshotsSummary(snaps)
                : L.T("لم يُعثر على أي نسخ محفوظة حتى الآن.", "No snapshots found yet.");
        });
    }

    private async void BtnRunCloudBackupNow_Click(object sender, RoutedEventArgs e)
    {
        _settings.CloudBackup.CustomLocalMirrorDir = txtLocalMirrorDir.Text.Trim();
        _settings.CloudBackup.EnableCustomLocalMirror = chkEnableLocalMirror.IsChecked == true;
        _settings.CloudBackup.EnableGoogleDriveApi = chkEnableGoogleDrive.IsChecked == true;
        _settings.CloudBackup.EnableGitHubGist = chkEnableGitHubGist.IsChecked == true;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

        var profile = BuildCurrentProfileModel();
        try { BackupAndProfileService.ExportProfile(RuntimePaths.DefaultProfilePath, profile); } catch { }
        await RunBusyAsync(L.T("جارٍ إنشاء ورفع النسخة الاحتياطية المؤرّخة (محلي + سحابي)...", "Creating & uploading dated local + cloud backup..."), async () =>
        {
            var (anyCloud, _, manifest) = await Task.Run(() =>
                CloudBackupService.RunFullBackupNowAsync(_settings, profile, _softPackages.Count > 0 ? _softPackages.ToList() : null, AppendLog));
            txtLatestCloudSnap.Text = L.T(
                $"✅ تم حفظ النسخة بنجاح: {_settings.CloudBackup.LastBackupSummary}",
                $"✅ Backup saved: {_settings.CloudBackup.LastBackupSummary}");
            System.Windows.MessageBox.Show(
                L.T($"تم حفظ النسخة الاحتياطية المؤرّخة ({manifest.CreatedAtLocal}) بنجاح!\n• البرامج (.ubundle): {manifest.PackagesCount}\n• التعديلات: {manifest.TweaksCount}\n• الرفع السحابي: {(anyCloud ? "تم بنجاح ✓" : "محلي فقط (فعّل Drive أو Gist للرفع السحابي)")}",
                    $"Dated backup ({manifest.CreatedAtLocal}) saved!\n• .ubundle apps: {manifest.PackagesCount}\n• Tweaks: {manifest.TweaksCount}\n• Cloud upload: {(anyCloud ? "Succeeded ✓" : "Local only (connect Drive or Gist for cloud)")}"),
                L.T("اكتمل النسخ الاحتياطي", "Backup Complete"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnOpenCloudRestoreWizard_Click(object sender, RoutedEventArgs e)
    {
        List<CloudSnapshotEntry> snaps = _latestKnownSnapshots;
        await RunBusyAsync(L.T("جارٍ جلب قائمة النسخ الاحتياطية المؤرّخة...", "Loading dated backup snapshots..."), async () =>
        {
            snaps = await Task.Run(() => CloudBackupService.FetchAvailableCloudAndLocalSnapshotsAsync(_settings, AppendLog));
            _latestKnownSnapshots = snaps;
        });
        OpenRestoreWizardWithSnapshots(snaps);
    }

    private async void OpenRestoreWizardWithSnapshots(List<CloudSnapshotEntry> snaps)
    {
        var installedIds = _softPackages.Where(p => !string.IsNullOrWhiteSpace(p.Id)).Select(p => p.Id);
        var wizard = new CloudRestoreWizardDialog(this, _settings, snaps, installedIds, AppendLog);
        if (wizard.ShowDialog() == true && wizard.ConfirmedPlan != null && wizard.LoadedPayload != null)
            await ExecuteSelectiveRestorePlanAsync(wizard.LoadedPayload, wizard.ConfirmedPlan);
    }

    private async Task ExecuteSelectiveRestorePlanAsync(BackupArchivePayload payload, SelectiveRestorePlan plan)
    {
        await RunBusyAsync(L.T("جارٍ تنفيذ الاستعادة المختارة...", "Executing selective restore..."), async () =>
        {
            // 1. App settings (preserve live cloud connection identifiers on this PC)
            if (plan.RestoreAppSettings && payload.PortableSettings != null)
            {
                var ps = payload.PortableSettings;
                _settings.Theme = ps.Theme;
                _settings.Language = string.IsNullOrWhiteSpace(ps.Language) ? _settings.Language : ps.Language;
                _settings.RestartExplorerAfterTweaks = ps.RestartExplorerAfterTweaks;
                _settings.CreateRegistryBackupBeforeApply = ps.CreateRegistryBackupBeforeApply;
                _settings.CreateRestorePointBeforeApply = ps.CreateRestorePointBeforeApply;
                _settings.ScheduledCleanup = ps.ScheduledCleanup ?? _settings.ScheduledCleanup;
                _settings.ScheduledUpdates = ps.ScheduledUpdates ?? _settings.ScheduledUpdates;
                _settings.RamBooster = ps.RamBooster ?? _settings.RamBooster;
                if (ps.HardwareOverlay != null)
                {
                    _settings.HardwareOverlay.HotkeyEnabled = ps.HardwareOverlay.HotkeyEnabled;
                    _settings.HardwareOverlay.HotkeyModifiers = ps.HardwareOverlay.HotkeyModifiers;
                    _settings.HardwareOverlay.HotkeyVirtualKey = ps.HardwareOverlay.HotkeyVirtualKey;
                }
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                LoadSettingsIntoUi();
                LoadV14SettingsIntoUi();
                LoadHudHotkeyIntoUi();
                RegisterHudGlobalHotkey(logResult: false);
                ApplyTheme(_settings.Theme != "Light");
                ApplyLanguage(_settings.Language, save: false, refreshCollections: true);
                AppendLog(L.T("[استعادة] تمت استعادة إعدادات وضبط البرنامج بنجاح.", "[Restore] Restored app settings successfully."));
            }

            // 2. Pinned / ignored package list
            if (plan.RestorePinnedApps && payload.PinnedOrIgnoredIds.Count > 0)
            {
                PackageManagerService.SaveLocalIgnoredIds(payload.PinnedOrIgnoredIds);
                AppendLog(L.T($"[استعادة] تمت استعادة {payload.PinnedOrIgnoredIds.Count} برنامج مثبّت/متجاهَل.",
                              $"[Restore] Restored {payload.PinnedOrIgnoredIds.Count} pinned/ignored app(s)."));
            }

            // 3. Profile policies, AppX & 39 System Tweaks
            if (plan.RestoreProfileSelections && payload.Profile != null)
            {
                var p = payload.Profile;
                chkRemoveEdge.IsChecked = p.Policies.RemoveEdge;
                chkBlockEdge.IsChecked = p.Policies.BlockEdge;
                chkCleanOldIfeo.IsChecked = p.Policies.CleanOldIfeo;
                chkRecallLock.IsChecked = p.Policies.RecallLock;
                chkAISvcLock.IsChecked = p.Policies.AISvcLock;
                chkClickToDoLock.IsChecked = p.Policies.ClickToDoLock;
                chkWidgetsLock.IsChecked = p.Policies.WidgetsLock;
                chkCopilotLock.IsChecked = p.Policies.CopilotLock;
                chkOneDriveLock.IsChecked = p.Policies.OneDriveLock;

                var twSet = new HashSet<string>(p.SystemTweaks ?? new(), StringComparer.OrdinalIgnoreCase);
                foreach (var t in _tweaks) t.Selected = twSet.Contains(t.Id);

                var appxSet = new HashSet<string>(p.RemoveAppxIds ?? new(), StringComparer.OrdinalIgnoreCase);
                foreach (var a in _apps) a.Selected = appxSet.Contains(a.Name);

                BackupAndProfileService.ExportProfile(RuntimePaths.DefaultProfilePath, p);
                UpdateAppsStats();
                UpdateTweaksStats();

                if (plan.ApplyProfileImmediately)
                {
                    await RunSafetyNetAsync();
                    foreach (var st in CollectSelectedPolicySteps())
                        await Task.Run(() => ExecutePolicyStepAsync(st));
                    foreach (var tid in twSet)
                        await Task.Run(() => SystemTweaksService.InvokeTweakAsync(tid, apply: true, _isInsider, AppendLog));
                    AppendLog(L.T("[استعادة] تم تطبيق الأقفال وتعديلات النظام المستعادة فوراً.", "[Restore] Applied restored policies & tweaks immediately."));
                }
                else
                {
                    AppendLog(L.T("[استعادة] تم تحميل الأقفال والتعديلات داخل الواجهة لمراجعتك قبل التطبيق.", "[Restore] Loaded policies & tweaks into UI for your review."));
                }
            }

            // 4. Install selected .ubundle apps via WinGet / Microsoft Store
            int instOk = 0, instFail = 0;
            if (plan.SelectedPackagesToInstall.Count > 0)
            {
                for (int i = 0; i < plan.SelectedPackagesToInstall.Count; i++)
                {
                    var u = plan.SelectedPackagesToInstall[i];
                    var pkg = new ManagedPackageItem
                    {
                        Id = u.Id,
                        Name = string.IsNullOrWhiteSpace(u.Name) ? u.Id : u.Name,
                        Source = u.Source,
                        IsStoreApp = u.Source == "msstore"
                    };
                    SetProgress(i, plan.SelectedPackagesToInstall.Count, L.T($"تثبيت ({i + 1}/{plan.SelectedPackagesToInstall.Count}): {pkg.Name}", $"Installing ({i + 1}/{plan.SelectedPackagesToInstall.Count}): {pkg.Name}"));
                    var (ok, _, _) = await Task.Run(() => PackageManagerService.InstallOrUpdatePackageAsync(pkg, isUpgrade: false, interactive: false, AppendLog));
                    if (ok) instOk++;
                    else instFail++;
                }

                var refreshed = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
                PopulateSoftwareList(refreshed);
            }

            System.Windows.MessageBox.Show(
                L.T($"اكتملت الاستعادة المختارة بنجاح! 🎉\n• البرامج المثبّتة: {instOk} (فشل: {instFail})\n• يمكنك مراجعة أي تعديل في التبويبات ثم إعادة تشغيل الجهاز عند الانتهاء.",
                    $"Selective restore completed! 🎉\n• Installed apps: {instOk} (failed: {instFail})\n• You can review tweaks in their tabs and restart when ready."),
                L.T("اكتملت الاستعادة", "Restore Complete"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnBkpSchedSave_Click(object sender, RoutedEventArgs e)
    {
        var cb = _settings.CloudBackup;
        cb.AutoScheduleEnabled = true;
        cb.Frequency = (cmbBkpSchedFreq.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Weekly";
        cb.DayOfWeek = Math.Clamp(cmbBkpSchedDayOfWeek.SelectedIndex, 0, 6);
        cb.DayOfMonth = Math.Clamp(cmbBkpSchedDayOfMonth.SelectedIndex + 1, 1, 28);
        cb.Hour = Math.Clamp(cmbBkpSchedHour.SelectedIndex, 0, 23);
        cb.Minute = Math.Clamp(cmbBkpSchedMinute.SelectedIndex, 0, 59);
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        try { BackupAndProfileService.ExportProfile(RuntimePaths.DefaultProfilePath, BuildCurrentProfileModel()); } catch { }

        await RunBusyAsync(L.T("جارٍ تفعيل جدولة النسخ الاحتياطي الدوري...", "Registering periodic backup schedule..."), async () =>
        {
            await Task.Run(() => CloudBackupService.RegisterScheduledBackupAsync(cb, AppendLog));
            var st = await Task.Run(CloudBackupService.GetScheduledBackupStatusAsync);
            txtBkpSchedStatus.Text = st.Exists
                ? L.T($"🟢 مفعّل — التشغيل القادم: {st.NextRun}", $"🟢 Active — Next run: {st.NextRun}")
                : L.T("غير مفعّل حالياً.", "Not currently scheduled.");
        });
    }

    private async void BtnBkpSchedRemove_Click(object sender, RoutedEventArgs e)
    {
        _settings.CloudBackup.AutoScheduleEnabled = false;
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        await Task.Run(() => CloudBackupService.UnregisterScheduledBackupAsync(AppendLog));
        txtBkpSchedStatus.Text = L.T("تم إيقاف وحذف جدولة النسخ الاحتياطي.", "Backup schedule disabled and deleted.");
    }

    private UserProfileModel BuildCurrentProfileModel() => new()
    {
        SchemaVersion = App.AppVersion,
        ProfileName = $"profile_{DateTime.Now:yyyyMMdd_HHmm}",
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

    // ==================== v17.0.0: IGNORE UPDATES (ONCE / PERMANENT) + STARTER PACK FILTERS ====================

    private void PopulateStarterPackCategories()
    {
        if (cmbStarterPackCategory == null) return;
        string? prev = (cmbStarterPackCategory.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString();
        cmbStarterPackCategory.Items.Clear();
        cmbStarterPackCategory.Items.Add(new System.Windows.Controls.ComboBoxItem
        {
            Content = L.T("كل الفئات (الكل)", "All Categories"),
            Tag = "ALL"
        });

        var cats = _starterPacks
            .Select(x => (x.CategoryAr, x.CategoryEn))
            .Distinct()
            .ToList();
        foreach (var (ar, en) in cats)
        {
            cmbStarterPackCategory.Items.Add(new System.Windows.Controls.ComboBoxItem
            {
                Content = L.T(ar, en),
                Tag = ar
            });
        }

        int sel = 0;
        if (!string.IsNullOrWhiteSpace(prev))
        {
            for (int i = 0; i < cmbStarterPackCategory.Items.Count; i++)
            {
                if ((cmbStarterPackCategory.Items[i] as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() == prev)
                {
                    sel = i;
                    break;
                }
            }
        }
        cmbStarterPackCategory.SelectedIndex = sel;
    }

    private void StarterPackFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_packView == null) return;
        string cat = (cmbStarterPackCategory?.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() ?? "ALL";
        string q = txtStarterPackSearch?.Text?.Trim() ?? "";
        _packView.Filter = obj => obj is StarterPackAppItem item && item.MatchesFilter(cat, q);
        _packView.Refresh();
    }

    private int GetTotalIgnoredUpdatesCount()
    {
        int appIgnored = _softPackages.Count(p => p.IsEffectivelyIgnored);
        int drvIgnored = _driverUpdates.Count(d => d.IsEffectivelyIgnored);
        int permOnlyDrv = (_settings.IgnoredDrivers?.Count ?? 0);
        return appIgnored + Math.Max(drvIgnored, permOnlyDrv);
    }

    private void BtnSoftIgnoreMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var targets = _softPackages.Where(p => p.Selected).ToList();
        if (targets.Count == 0 && dgSoftware.SelectedItem is ManagedPackageItem single)
            targets.Add(single);

        var miOnce = new System.Windows.Controls.MenuItem
        {
            Header = L.T("⏭️ تجاهل هذه المرة فقط (المحدد)", "⏭️ Skip This Time Only (Selected)"),
            IsEnabled = targets.Count > 0
        };
        miOnce.Click += (_, _) => IgnoreSoftwareItemsOnce(targets);
        menu.Items.Add(miOnce);

        var miPerm = new System.Windows.Controls.MenuItem
        {
            Header = L.T("🚫 تجاهل بشكل دائم (المحدد)", "🚫 Ignore Permanently (Selected)"),
            IsEnabled = targets.Count > 0
        };
        miPerm.Click += async (_, _) => await IgnoreSoftwareItemsPermanentlyAsync(targets);
        menu.Items.Add(miPerm);

        var miUnignore = new System.Windows.Controls.MenuItem
        {
            Header = L.T("✅ إلغاء التجاهل (المحدد)", "✅ Unignore Selected"),
            IsEnabled = targets.Any(t => t.IsEffectivelyIgnored)
        };
        miUnignore.Click += async (_, _) => await UnignoreSoftwareItemsAsync(targets);
        menu.Items.Add(miUnignore);

        menu.Items.Add(new System.Windows.Controls.Separator());

        int totalIgnored = GetTotalIgnoredUpdatesCount();
        var miManage = new System.Windows.Controls.MenuItem
        {
            Header = L.T($"📋 إدارة التحديثات المتجاهَلة ({totalIgnored})...", $"📋 Manage Ignored Updates ({totalIgnored})...")
        };
        miManage.Click += (_, _) => OpenIgnoredUpdatesDialog();
        menu.Items.Add(miManage);

        menu.PlacementTarget = btnSoftIgnoreMenu;
        menu.IsOpen = true;
    }

    private void IgnoreSoftwareItemsOnce(IReadOnlyList<ManagedPackageItem> targets)
    {
        foreach (var p in targets)
        {
            p.IsSessionIgnored = true;
            p.Selected = false;
        }
        _softView?.Refresh();
        UpdateSoftwareStats();
        AppendLog(L.T($"[تجاهل مؤقت] تم تجاهل {targets.Count} برنامج هذه المرة فقط.", $"[Skipped Once] Skipped {targets.Count} app(s) for this session."));
    }

    private async Task IgnoreSoftwareItemsPermanentlyAsync(IReadOnlyList<ManagedPackageItem> targets)
    {
        foreach (var p in targets)
        {
            p.IsSessionIgnored = false;
            p.Selected = false;
            await PackageManagerService.SetPackagePinnedOrIgnoredAsync(p, true, AppendLog);
        }
        _softView?.Refresh();
        UpdateSoftwareStats();
    }

    private async Task UnignoreSoftwareItemsAsync(IReadOnlyList<ManagedPackageItem> targets)
    {
        foreach (var p in targets)
        {
            p.IsSessionIgnored = false;
            if (p.IsPinnedOrIgnored)
                await PackageManagerService.SetPackagePinnedOrIgnoredAsync(p, false, AppendLog);
        }
        _softView?.Refresh();
        UpdateSoftwareStats();
    }

    private void OpenIgnoredUpdatesDialog()
    {
        var rows = new List<Win11Cleaner.UI.IgnoredEntryRow>();

        foreach (var p in _softPackages.Where(x => x.IsPinnedOrIgnored))
            rows.Add(new Win11Cleaner.UI.IgnoredEntryRow { Kind = "APP_PERM", Key = p.Id, TypeLabel = L.T("برنامج", "App"), Name = p.Name, Version = p.AvailableVersion, ModeLabel = L.T("🚫 دائم", "🚫 Permanent") });
        foreach (var p in _softPackages.Where(x => !x.IsPinnedOrIgnored && x.IsSessionIgnored))
            rows.Add(new Win11Cleaner.UI.IgnoredEntryRow { Kind = "APP_SESSION", Key = p.Id, TypeLabel = L.T("برنامج", "App"), Name = p.Name, Version = p.AvailableVersion, ModeLabel = L.T("⏭️ هذه المرة", "⏭️ This Time") });

        foreach (var ig in _settings.IgnoredDrivers ?? new List<IgnoredDriverEntry>())
            rows.Add(new Win11Cleaner.UI.IgnoredEntryRow { Kind = "DRV_PERM", Key = ig.Key, TypeLabel = L.T("تعريف/BIOS", "Driver/BIOS"), Name = ig.Title, Version = ig.Version, ModeLabel = L.T("🚫 دائم", "🚫 Permanent") });
        foreach (var d in _driverUpdates.Where(x => !x.IsPermanentlyIgnored && x.IsSessionIgnored))
            rows.Add(new Win11Cleaner.UI.IgnoredEntryRow { Kind = "DRV_SESSION", Key = d.IgnoreKey, TypeLabel = L.T("تعريف/BIOS", "Driver/BIOS"), Name = d.Title, Version = d.Version, ModeLabel = L.T("⏭️ هذه المرة", "⏭️ This Time") });

        var dlg = new Win11Cleaner.UI.IgnoredUpdatesDialog(
            this,
            rows,
            onUnignoreSingle: row =>
            {
                if (row.Kind == "APP_SESSION")
                {
                    var pkg = _softPackages.FirstOrDefault(x => x.Id.Equals(row.Key, StringComparison.OrdinalIgnoreCase));
                    if (pkg != null) pkg.IsSessionIgnored = false;
                }
                else if (row.Kind == "APP_PERM")
                {
                    var pkg = _softPackages.FirstOrDefault(x => x.Id.Equals(row.Key, StringComparison.OrdinalIgnoreCase));
                    if (pkg != null) _ = PackageManagerService.SetPackagePinnedOrIgnoredAsync(pkg, false, AppendLog);
                    else
                    {
                        var set = PackageManagerService.LoadLocalIgnoredIds();
                        set.Remove(row.Key);
                        PackageManagerService.SaveLocalIgnoredIds(set);
                    }
                }
                else if (row.Kind == "DRV_SESSION")
                {
                    foreach (var d in _driverUpdates.Where(x => x.IgnoreKey.Equals(row.Key, StringComparison.OrdinalIgnoreCase)))
                        d.IsSessionIgnored = false;
                }
                else if (row.Kind == "DRV_PERM")
                {
                    _settings.IgnoredDrivers?.RemoveAll(x => x.Key.Equals(row.Key, StringComparison.OrdinalIgnoreCase));
                    BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                    foreach (var d in _driverUpdates.Where(x => x.IgnoreKey.Equals(row.Key, StringComparison.OrdinalIgnoreCase)))
                        d.IsPermanentlyIgnored = false;
                }
            },
            onRestoreAll: () =>
            {
                foreach (var p in _softPackages)
                {
                    p.IsSessionIgnored = false;
                    if (p.IsPinnedOrIgnored) _ = PackageManagerService.SetPackagePinnedOrIgnoredAsync(p, false, AppendLog);
                }
                PackageManagerService.SaveLocalIgnoredIds(Array.Empty<string>());
                _settings.IgnoredDrivers?.Clear();
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
                foreach (var d in _driverUpdates)
                {
                    d.IsSessionIgnored = false;
                    d.IsPermanentlyIgnored = false;
                }
            });

        dlg.ShowDialog();
        if (dlg.ChangedAny)
        {
            _softView?.Refresh();
            UpdateSoftwareStats();
            _drvUpdView?.Refresh();
            UpdateDriverStats();
        }
    }

}
