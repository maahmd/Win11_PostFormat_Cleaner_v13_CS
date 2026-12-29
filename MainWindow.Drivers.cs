using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Win11Cleaner.UI;

namespace Win11Cleaner;

public partial class MainWindow
{
    private readonly ObservableCollection<DriverUpdateItem> _driverUpdates = new();
    private ICollectionView? _drvUpdView;
    private readonly ObservableCollection<DriverUpdateItem> _oemCatalog = new();
    private ICollectionView? _oemView;
    private readonly ObservableCollection<LocalHardwareDeviceItem> _localDevices = new();
    private ICollectionView? _devView;
    private readonly ObservableCollection<DriverStorePackageItem> _driverStorePackages = new();
    private ICollectionView? _storeView;
    private bool _drvUpdSortDesc = true;
    private bool _oemSortDesc;
    private bool _devSortDesc;
    private bool _storeSortDesc;
    private GpuOemProfile? _lastGpuOemProfile;
    private bool _driversAutoScanned;
    private bool _driversFullScanDone;

    private void InitDriverManagerUi()
    {
        _drvUpdView = CollectionViewSource.GetDefaultView(_driverUpdates);
        dgDriverUpdates.ItemsSource = _drvUpdView;

        _oemView = CollectionViewSource.GetDefaultView(_oemCatalog);
        _oemView.Filter = FilterOemCatalogPredicate;
        dgOemCatalog.ItemsSource = _oemView;

        _devView = CollectionViewSource.GetDefaultView(_localDevices);
        dgLocalDevices.ItemsSource = _devView;

        _storeView = CollectionViewSource.GetDefaultView(_driverStorePackages);
        dgDriverStore.ItemsSource = _storeView;

        ApplyDrvUpdSort();
        ApplyOemSort();
        ApplyDevSort();
        ApplyStoreSort();

        txtDrvBackupStatus.Text = L.T(
            $"مجلد النسخ الافتراضي: {RuntimePaths.DriverBackupsDir}",
            $"Default backup folder: {RuntimePaths.DriverBackupsDir}");
        txtDrvStoreSummary.Text = L.T(
            "اضغط «فحص حزم DriverStore» لاكتشاف الحزم القديمة المكررة غير المستخدمة (تُحمى المستخدمة وآخر نسختين دائماً).",
            "Click 'Scan DriverStore' to detect old unused duplicates (in-use & top 2 newest versions are always protected).");

        UpdateDriverLanguageHeaders();
        UpdateDriverStats();
    }

    private void UpdateDriverLanguageHeaders()
    {
        colDrvSel.Header = "✓";
        colDrvTitle.Header = L.T("التعريف / الحزمة", "Driver / Package");
        colDrvSource.Header = L.T("المصدر", "Source");
        colDrvClass.Header = L.T("الفئة", "Class");
        colDrvVer.Header = L.T("الإصدار (الحالي ← الجديد)", "Version");
        colDrvDate.Header = L.T("التاريخ", "Date");
        colDrvSize.Header = L.T("الحجم", "Size");
        colDrvWhql.Header = L.T("الحالة / التوقيع", "Status / Signature");

        colOemSel.Header = "✓";
        colOemTitle.Header = L.T("الحزمة", "Package");
        colOemState.Header = L.T("المقارنة", "Comparison");
        colOemVer.Header = L.T("الإصدار (الحالي ← الكتالوج)", "Version");
        colOemClass.Header = L.T("الفئة", "Class");
        colOemSource.Header = L.T("المصدر", "Source");
        colOemDate.Header = L.T("التاريخ", "Date");
        colOemSize.Header = L.T("الحجم", "Size");

        colDevStatus.Header = L.T("الحالة", "Status");
        colDevName.Header = L.T("اسم الجهاز", "Device Name");
        colDevClass.Header = L.T("الفئة", "Class");
        colDevProvider.Header = L.T("المزوّد", "Provider");
        colDevVer.Header = L.T("الإصدار", "Version");
        colDevDate.Header = L.T("التاريخ", "Date");
        colDevInf.Header = "INF";
        colDevHwid.Header = L.T("معرّف القطعة (HWID)", "Hardware ID");

        colStoreSel.Header = "✓";
        colStorePub.Header = L.T("الحزمة", "Published");
        colStoreOrig.Header = L.T("ملف INF", "Original INF");
        colStoreProvider.Header = L.T("الشركة", "Provider");
        colStoreClass.Header = L.T("الفئة", "Class");
        colStoreVer.Header = L.T("الإصدار", "Version");
        colStoreDate.Header = L.T("التاريخ", "Date");
        colStoreSize.Header = L.T("الحجم", "Size");
        colStoreSafety.Header = L.T("حالة الأمان", "Safety Status");

        GridSortHelper.UpdateDirectionButton(btnDrvUpdSortDir, _drvUpdSortDesc);
        GridSortHelper.UpdateDirectionButton(btnOemSortDir, _oemSortDesc);
        GridSortHelper.UpdateDirectionButton(btnDevSortDir, _devSortDesc);
        GridSortHelper.UpdateDirectionButton(btnStoreSortDir, _storeSortDesc);

        foreach (var d in _driverUpdates) d.NotifyLanguageChanged();
        foreach (var o in _oemCatalog) o.NotifyLanguageChanged();
        foreach (var dev in _localDevices) dev.NotifyLanguageChanged();
        foreach (var p in _driverStorePackages) p.NotifyLanguageChanged();

        if (_lastGpuOemProfile != null)
            RenderGpuOemHub(_lastGpuOemProfile);

        UpdateDriverStats();
    }

    private void UpdateDriverStats()
    {
        int missing = _localDevices.Count(d => d.StatusCode == "MISSING");
        int errors = _localDevices.Count(d => d.StatusCode == "ERROR");
        int updCount = _driverUpdates.Count;
        int oemCount = _oemCatalog.Count;
        int safeOld = _driverStorePackages.Count(p => p.IsSafeToDelete);
        double safeMb = _driverStorePackages.Where(p => p.IsSafeToDelete).Sum(p => p.SizeBytes) / 1048576.0;

        txtDrvStats.Text = L.T(
            $"تحديثات جديدة: {updCount}  •  كتالوج OEM: {oemCount}  •  الأجهزة: {_localDevices.Count} (ناقص: {missing} | تنبيه: {errors})  •  DriverStore قديم آمن: {safeOld} (~{safeMb:F1} MB)",
            $"New updates: {updCount}  •  OEM Catalog: {oemCount}  •  Devices: {_localDevices.Count} (missing: {missing} | warnings: {errors})  •  Safe old DriverStore: {safeOld} (~{safeMb:F1} MB)");

        if (brdDrvAllUpToDate != null)
            brdDrvAllUpToDate.Visibility = (_driversFullScanDone && updCount == 0) ? Visibility.Visible : Visibility.Collapsed;

        int badgeNum = updCount + missing;
        if (badgeNum > 0)
        {
            txtBadgeDriversNav.Text = badgeNum.ToString();
            badgeDriversNav.Visibility = Visibility.Visible;
        }
        else
        {
            badgeDriversNav.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyFullDriverScanResult(FullDriverScanResult res, bool preserveManualCatalog = false)
    {
        _localDevices.Clear();
        foreach (var d in res.LocalDevices) _localDevices.Add(d);

        _lastGpuOemProfile = res.GpuOemProfile;
        RenderGpuOemHub(res.GpuOemProfile);
        if (_lastHwSnap != null)
        {
            string biosPart = !string.IsNullOrWhiteSpace(res.GpuOemProfile.CurrentBiosVersion)
                ? $"  •  BIOS {res.GpuOemProfile.CurrentBiosVersion}"
                : "";
            txtSysCpuBanner.Text = $"{_lastHwSnap.CpuName} ({_lastHwSnap.LogicalCores}T)  •  {_lastHwSnap.OsVersionText}{biosPart}";
        }

        var existingManualCat = preserveManualCatalog
            ? _driverUpdates.Where(x => x.Source == DriverSourceType.MicrosoftCatalog && !res.NewUpdates.Any(n => n.CatalogUpdateId == x.CatalogUpdateId)).ToList()
            : new List<DriverUpdateItem>();

        _driverUpdates.Clear();
        foreach (var u in res.NewUpdates) _driverUpdates.Add(u);
        foreach (var c in existingManualCat) _driverUpdates.Add(c);

        _oemCatalog.Clear();
        foreach (var o in res.OemFullCatalog) _oemCatalog.Add(o);

        _driversFullScanDone = true;
        ApplyDrvUpdSort();
        ApplyOemSort();
        ApplyDevSort();
        _oemView?.Refresh();
        UpdateDriverStats();
    }

    private async Task RunDriverStartupBackgroundCheckAsync()
    {
        try
        {
            if (_driversAutoScanned) return;
            _driversAutoScanned = true;

            if (PeriodicUpdateCheckService.IsCheckDue(_settings.PeriodicChecks?.LastDriverCheckUtc, _settings.PeriodicChecks?.DriverIntervalHours ?? 168))
            {
                var res = await DriverManagerService.ScanAllDriverSourcesAsync();
                _settings.PeriodicChecks!.LastDriverCheckUtc = DateTime.UtcNow.ToString("O");
                BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);

                Dispatcher.Invoke(() =>
                {
                    ApplyFullDriverScanResult(res, preserveManualCatalog: false);
                    RefreshPeriodicLastCheckedLabels();
                });
                return;
            }

            var localTask = DriverManagerService.ScanLocalHardwareAsync();
            var oemTask = DriverManagerService.DetectGpuAndOemProfileAsync();

            var local = await localTask;
            var oem = await oemTask;

            Dispatcher.Invoke(() =>
            {
                _localDevices.Clear();
                foreach (var d in local) _localDevices.Add(d);
                _lastGpuOemProfile = oem;
                RenderGpuOemHub(oem);
                ApplyDevSort();
                UpdateDriverStats();
            });
        }
        catch { }
    }

    private void RenderGpuOemHub(GpuOemProfile profile)
    {
        pnlDrvOemDetails.Children.Clear();

        string boardText = string.Join(" ", new[] { profile.Manufacturer, profile.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));
        string moboText = string.Join(" ", new[] { profile.BaseBoardManufacturer, profile.BaseBoardProduct }.Where(s => !string.IsNullOrWhiteSpace(s)));
        string mtmPart = !string.IsNullOrWhiteSpace(profile.LenovoMachineType) ? $"  |  MTM: {profile.LenovoMachineType}" : "";
        string biosPart = !string.IsNullOrWhiteSpace(profile.CurrentBiosVersion)
            ? $"  |  BIOS: {profile.CurrentBiosVersion}{(string.IsNullOrWhiteSpace(profile.CurrentBiosDate) ? "" : $" ({profile.CurrentBiosDate})")}"
            : "";

        var sysLine = new TextBlock
        {
            Text = L.T(
                $"الجهاز: {(string.IsNullOrWhiteSpace(boardText) ? "—" : boardText)}{mtmPart}{biosPart}  |  اللوحة: {(string.IsNullOrWhiteSpace(moboText) ? "—" : moboText)}",
                $"System: {(string.IsNullOrWhiteSpace(boardText) ? "—" : boardText)}{mtmPart}{biosPart}  |  Board: {(string.IsNullOrWhiteSpace(moboText) ? "—" : moboText)}"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        sysLine.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        pnlDrvOemDetails.Children.Add(sysLine);

        foreach (var g in profile.Gpus)
        {
            string updateHint = !string.IsNullOrWhiteSpace(g.LatestOfficialVersion)
                ? (g.HasUpdate
                    ? L.T($"  •  ⚡ يتوفر أحدث WHQL: {g.LatestOfficialVersion}", $"  •  ⚡ Newer WHQL: {g.LatestOfficialVersion}")
                    : L.T($"  •  ✅ محدّث (WHQL {g.LatestOfficialVersion})", $"  •  ✅ Up-to-date (WHQL {g.LatestOfficialVersion})"))
                : "";

            var gpuText = new TextBlock
            {
                Text = $"• {g.Name} ({g.Vendor}) — v{g.FormattedVersion}" + (string.IsNullOrWhiteSpace(g.DriverDate) ? "" : $" [{g.DriverDate}]") + updateHint,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 1, 0, 3)
            };
            gpuText.SetResourceReference(TextBlock.ForegroundProperty, g.HasUpdate ? "WarningFg" : "FgSecondary");
            pnlDrvOemDetails.Children.Add(gpuText);
        }

        var btnRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };

        if (!string.IsNullOrWhiteSpace(profile.LenovoMachineType))
        {
            var lnvBtn = new Wpf.Ui.Controls.Button
            {
                Content = TryFindResource("S_BtnDrvVantageScan") as string ?? L.T("💻 فحص Lenovo Vantage", "💻 Scan Lenovo Vantage"),
                Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Laptop24),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
                Margin = new Thickness(0, 0, 6, 4)
            };
            lnvBtn.Click += BtnDrvScanLenovoVantage_Click;
            btnRow.Children.Add(lnvBtn);
        }

        var oemBtn = new Wpf.Ui.Controls.Button
        {
            Content = L.T("صفحة الشركة المصنّعة (OEM)", "OEM Official Support"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Globe24),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            Margin = new Thickness(0, 0, 6, 4)
        };
        oemBtn.Click += (_, _) => ProcessHelper.LaunchDetached(profile.OemSupportUrl);
        btnRow.Children.Add(oemBtn);

        var chipBtn = new Wpf.Ui.Controls.Button
        {
            Content = L.T("تعريفات الشيبست الرسمية", "Official Chipset Drivers"),
            Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.DeveloperBoard24),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            Margin = new Thickness(0, 0, 6, 4)
        };
        chipBtn.Click += (_, _) => ProcessHelper.LaunchDetached(profile.ChipsetUrl);
        btnRow.Children.Add(chipBtn);

        foreach (var g in profile.Gpus.Where(x => x.Vendor is "NVIDIA" or "AMD" or "Intel").GroupBy(x => x.Vendor).Select(gr => gr.First()))
        {
            string url = !string.IsNullOrWhiteSpace(g.LatestOfficialUrl) ? g.LatestOfficialUrl : g.OfficialPageUrl;
            var gpuBtn = new Wpf.Ui.Controls.Button
            {
                Content = g.HasUpdate && !string.IsNullOrWhiteSpace(g.LatestOfficialVersion)
                    ? L.T($"تحميل {g.Vendor} {g.LatestOfficialVersion}", $"Download {g.Vendor} {g.LatestOfficialVersion}")
                    : L.T($"صفحة {g.Vendor} الرسمية", $"{g.Vendor} Official Page"),
                Appearance = g.HasUpdate ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary,
                Margin = new Thickness(0, 0, 6, 4)
            };
            gpuBtn.Click += (_, _) => ProcessHelper.LaunchDetached(url);
            btnRow.Children.Add(gpuBtn);
        }

        if (profile.HasNvidiaGpu)
        {
            var nvCleanBtn = new Wpf.Ui.Controls.Button
            {
                Content = L.T("NVCleanstall (تثبيت NVIDIA نظيف)", "NVCleanstall (Clean NVIDIA)"),
                Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.WrenchScrewdriver24),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
                Margin = new Thickness(0, 0, 6, 4)
            };
            nvCleanBtn.Click += async (_, _) =>
            {
                await RunBusyAsync(L.T("تشغيل / تثبيت NVCleanstall...", "Launching / installing NVCleanstall..."), async () =>
                {
                    await DriverManagerService.LaunchOrInstallNVCleanstallAsync(AppendLog);
                });
            };
            btnRow.Children.Add(nvCleanBtn);
        }

        pnlDrvOemDetails.Children.Add(btnRow);
    }

    private void DrvSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (pnlDrvUpdates == null) return;
        pnlDrvUpdates.Visibility = rbDrvTabUpdates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlDrvOemCatalog.Visibility = rbDrvTabOemCatalog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlDrvDevices.Visibility = rbDrvTabDevices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlDrvBackup.Visibility = rbDrvTabBackup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlDrvStore.Visibility = rbDrvTabStore.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pnlDrvSchedule.Visibility = rbDrvTabSchedule.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool FilterOemCatalogPredicate(object obj)
    {
        if (obj is not DriverUpdateItem d) return false;
        int idx = cmbOemFilter?.SelectedIndex ?? 0;
        bool pass = idx switch
        {
            1 => d.InstallStateCode == "UPDATE",
            2 => d.IsBiosOrFirmware,
            3 => d.InstallStateCode == "INSTALLED",
            4 => d.InstallStateCode == "OLDER",
            _ => true
        };
        if (!pass) return false;

        string q = (txtOemSearch?.Text ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return true;
        return d.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               d.DeviceClass.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               d.Version.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               d.SourceBadgeText.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void OemFilter_Changed(object sender, EventArgs e) => _oemView?.Refresh();

    private void ApplyDrvUpdSort()
    {
        GridSortHelper.ApplySort(_drvUpdView, GridSortHelper.SelectedTag(cmbDrvUpdSort, "ReleaseDateSortKey"), _drvUpdSortDesc, "Title", false);
        GridSortHelper.UpdateDirectionButton(btnDrvUpdSortDir, _drvUpdSortDesc);
    }

    private void DrvUpdSort_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyDrvUpdSort(); }
    private void DrvUpdSortDir_Click(object sender, RoutedEventArgs e) { _drvUpdSortDesc = !_drvUpdSortDesc; ApplyDrvUpdSort(); }

    private void ApplyOemSort()
    {
        GridSortHelper.ApplySort(_oemView, GridSortHelper.SelectedTag(cmbOemSort, "InstallStateSortRank"), _oemSortDesc, "ReleaseDateSortKey", true);
        GridSortHelper.UpdateDirectionButton(btnOemSortDir, _oemSortDesc);
    }

    private void OemSort_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyOemSort(); }
    private void OemSortDir_Click(object sender, RoutedEventArgs e) { _oemSortDesc = !_oemSortDesc; ApplyOemSort(); }

    private void ApplyDevSort()
    {
        GridSortHelper.ApplySort(_devView, GridSortHelper.SelectedTag(cmbDevSort, "StatusSortRank"), _devSortDesc, "Name", false);
        GridSortHelper.UpdateDirectionButton(btnDevSortDir, _devSortDesc);
    }

    private void DevSort_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyDevSort(); }
    private void DevSortDir_Click(object sender, RoutedEventArgs e) { _devSortDesc = !_devSortDesc; ApplyDevSort(); }

    private void ApplyStoreSort()
    {
        GridSortHelper.ApplySort(_storeView, GridSortHelper.SelectedTag(cmbStoreSort, "SafetySortRank"), _storeSortDesc, "SizeBytes", true);
        GridSortHelper.UpdateDirectionButton(btnStoreSortDir, _storeSortDesc);
    }

    private void StoreSort_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyStoreSort(); }
    private void StoreSortDir_Click(object sender, RoutedEventArgs e) { _storeSortDesc = !_storeSortDesc; ApplyStoreSort(); }

    private void BtnDrvOpenOemWeb_Click(object sender, RoutedEventArgs e)
    {
        string url = (dgDriverUpdates.SelectedItem as DriverUpdateItem)?.ProductPageUrl ?? "";
        if (string.IsNullOrWhiteSpace(url)) url = _lastGpuOemProfile?.OemSupportUrl ?? "https://pcsupport.lenovo.com/";
        ProcessHelper.LaunchDetached(url);
    }

    private void BtnOemOpenWeb_Click(object sender, RoutedEventArgs e)
    {
        string url = (dgOemCatalog.SelectedItem as DriverUpdateItem)?.ProductPageUrl ?? "";
        if (string.IsNullOrWhiteSpace(url)) url = _lastGpuOemProfile?.OemSupportUrl ?? "https://pcsupport.lenovo.com/";
        ProcessHelper.LaunchDetached(url);
    }

    private async void BtnOemDownloadSel_Click(object sender, RoutedEventArgs e)
    {
        var selected = _oemCatalog.Where(x => x.Selected).ToList();
        if (selected.Count == 0 && dgOemCatalog.SelectedItem is DriverUpdateItem cur)
            selected.Add(cur);
        if (selected.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("حدّد حزمة واحدة على الأقل من كتالوج الشركة للتنزيل أو التثبيت.", "Select at least one OEM catalog package to download or install."),
                L.T("كتالوج الشركة (OEM)", "OEM Catalog"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await InstallDriverItemsAsync(selected);
    }

    private async void BtnDrvScanLenovoVantage_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("lenovo_vantage", L.T("فحص كل مصادر الشركة المصنّعة (Vantage + PC Support API)...", "Scanning all OEM sources (Vantage + PC Support API)..."), async () =>
        {
            var res = await DriverManagerService.ScanAllDriverSourcesAsync(AppendLog, (pct, msg) => SetProgress(pct, 100, msg));
            ApplyFullDriverScanResult(res, preserveManualCatalog: true);
            rbDrvTabOemCatalog.IsChecked = true;
            _settings.PeriodicChecks.LastDriverCheckUtc = DateTime.UtcNow.ToString("O");
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshPeriodicLastCheckedLabels();
        }, btnDrvScanTop);
    }

    private async void BtnDrvScanAll_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("drivers_all", L.T("فحص شامل لكل المصادر بالتوازي (WUA + Lenovo + NVIDIA + Catalog)...", "Scanning all driver & BIOS sources in parallel..."), async () =>
        {
            var res = await DriverManagerService.ScanAllDriverSourcesAsync(AppendLog, (pct, msg) => SetProgress(pct, 100, msg));
            ApplyFullDriverScanResult(res, preserveManualCatalog: true);
            _settings.PeriodicChecks.LastDriverCheckUtc = DateTime.UtcNow.ToString("O");
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
            RefreshPeriodicLastCheckedLabels();
            SetProgress(100, 100, L.T("اكتمل الفحص الشامل لجميع المصادر!", "All-source driver scan complete!"));
        }, btnDrvScanTop);
    }

    private async Task SearchCatalogConcurrentAsync(string q)
    {
        await RunConcurrentScanAsync("driver_catalog", L.T($"البحث في Microsoft Update Catalog عن: {q}", $"Searching Microsoft Update Catalog for: {q}"), async () =>
        {
            var results = await DriverManagerService.SearchMicrosoftCatalogAsync(q, AppendLog);
            var existingOther = _driverUpdates.Where(x => x.Source != DriverSourceType.MicrosoftCatalog).ToList();
            _driverUpdates.Clear();
            foreach (var u in existingOther) _driverUpdates.Add(u);
            foreach (var r in results) _driverUpdates.Add(r);
            ApplyDrvUpdSort();
            rbDrvTabUpdates.IsChecked = true;
            UpdateDriverStats();
        }, btnDrvCatalogSearch);
    }

    private async void BtnDrvCatalogSearch_Click(object sender, RoutedEventArgs e)
    {
        string q = txtDrvCatalogQuery.Text.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            System.Windows.MessageBox.Show(
                L.T("اكتب اسم الجهاز أو معرّف القطعة (مثل PCI\\VEN_10DE&DEV_...) للبحث في Microsoft Update Catalog.",
                    "Enter a device name or Hardware ID (e.g. PCI\\VEN_10DE&DEV_...) to search Microsoft Update Catalog."),
                L.T("بحث Catalog الرسمي", "Catalog Search"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await SearchCatalogConcurrentAsync(q);
    }

    private void BtnDrvSelectAll_Click(object sender, RoutedEventArgs e)
    {
        // Never auto-select BIOS/Firmware packages for safety
        foreach (var d in _driverUpdates) d.Selected = !d.IsBiosOrFirmware;
    }

    private void BtnDrvClearAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var d in _driverUpdates) d.Selected = false;
    }

    private async void BtnDrvInstallSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _driverUpdates.Where(x => x.Selected).ToList();
        if (selected.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("حدّد تعريفاً واحداً على الأقل من القائمة قبل التثبيت.", "Select at least one driver update to install."),
                L.T("مدير التعريفات الآمن", "Safe Driver Manager"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await InstallDriverItemsAsync(selected);
    }

    private async Task InstallDriverItemsAsync(List<DriverUpdateItem> selected)
    {
        if (selected.Count == 0) return;

        bool hasBios = selected.Any(x => x.IsBiosOrFirmware);
        if (hasBios)
        {
            var biosWarn = System.Windows.MessageBox.Show(
                L.T("⚠️ تحذير حرج: قائمتك تتضمن تحديث BIOS / Firmware!\n\nيجب أن يكون اللابتوب موصولاً بالشاحن (AC) وأن تكون البطارية أعلى من 30%، ولا تطفئ الجهاز إطلاقاً أثناء التحديث.\n\nهل تريد فعلاً تنزيل وتشغيل مثبّت Lenovo الرسمي للـ BIOS؟",
                    "⚠️ Critical Warning: Your selection includes a BIOS / Firmware update!\n\nEnsure your laptop is plugged into AC power with battery > 30% and DO NOT power off during flashing.\n\nProceed to download & launch the official Lenovo installer?"),
                L.T("تحذير تحديث BIOS/Firmware", "BIOS / Firmware Warning"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (biosWarn != MessageBoxResult.Yes) return;
        }
        else
        {
            var confirm = System.Windows.MessageBox.Show(
                L.T($"سيتم إنشاء نقطة استعادة احتياطية أولاً ثم تثبيت/تشغيل {selected.Count} تعريف رسمي موقّع (تحقق WHQL لحزم Catalog وSHA-256 + التوقيع الرقمي لحزم Lenovo).\n\nهل تريد المتابعة؟",
                    $"A safety System Restore Point will be created first, then {selected.Count} official signed driver(s) will be installed/launched (WHQL for Catalog & SHA-256 + Authenticode for Lenovo).\n\nContinue?"),
                L.T("تأكيد تثبيت التعريفات", "Confirm Driver Install"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }

        await RunBusyAsync(L.T($"تثبيت {selected.Count} تعريف رسمي...", $"Installing {selected.Count} official driver(s)..."), async () =>
        {
            await RunSafetyNetAsync();

            var wuaTargets = selected.Where(x => x.Source is DriverSourceType.WuaOfficial or DriverSourceType.WuaOptional).ToList();
            var catTargets = selected.Where(x => x.Source == DriverSourceType.MicrosoftCatalog).ToList();
            var lnvTargets = selected.Where(x => x.Source is DriverSourceType.LenovoVantage or DriverSourceType.LenovoSupport).ToList();
            var nvTargets = selected.Where(x => x.Source == DriverSourceType.NvidiaOfficial).ToList();

            int totalOk = 0, totalFail = 0;
            bool rebootNeeded = false;

            if (wuaTargets.Count > 0)
            {
                var wuaRes = await DriverManagerService.InstallWuaDriverUpdatesAsync(
                    wuaTargets, AppendLog, (pct, msg) => SetProgress(pct, 100, msg));
                totalOk += wuaRes.Succeeded;
                totalFail += wuaRes.Failed;
                rebootNeeded |= wuaRes.RebootRequired;
            }

            foreach (var c in catTargets)
            {
                var catRes = await DriverManagerService.InstallCatalogDriverAsync(
                    c, AppendLog, (pct, msg) => SetProgress(pct, 100, msg));
                totalOk += catRes.Succeeded;
                totalFail += catRes.Failed;
                rebootNeeded |= catRes.RebootRequired;
            }

            foreach (var l in lnvTargets)
            {
                var lnvRes = await DriverManagerService.DownloadAndLaunchLenovoOemPackageAsync(
                    l, AppendLog, (pct, msg) => SetProgress(pct, 100, msg));
                totalOk += lnvRes.Succeeded;
                totalFail += lnvRes.Failed;
            }

            foreach (var nv in nvTargets)
            {
                string nvUrl = !string.IsNullOrWhiteSpace(nv.DownloadUrl) ? nv.DownloadUrl : nv.ProductPageUrl;
                if (!string.IsNullOrWhiteSpace(nvUrl))
                {
                    ProcessHelper.LaunchDetached(nvUrl);
                    totalOk++;
                    AppendLog(L.T($"[NVIDIA الرسمي] تم فتح رابط التحميل الرسمي: {nvUrl}", $"[NVIDIA Official] Opened official download link: {nvUrl}"));
                }
                else
                {
                    totalFail++;
                }
            }

            string lnvNote = lnvTargets.Count > 0
                ? L.T("\n\n💻 ملاحظة: تم فتح مثبّت(ات) Lenovo الرسمية الموثّقة لإكمال التثبيت التفاعلي بأمان.",
                      "\n\n💻 Note: Verified official Lenovo installer(s) were launched interactively.")
                : "";
            string nvNote = nvTargets.Count > 0
                ? L.T("\n\n🎮 ملاحظة: تم فتح صفحة التحميل الرسمية من NVIDIA.",
                      "\n\n🎮 Note: Official NVIDIA download link was opened in your browser.")
                : "";
            string msg = L.T(
                $"اكتملت عملية التعريفات:\n• نجح: {totalOk}\n• فشل أو مرفوض أمنياً: {totalFail}{lnvNote}{nvNote}" +
                (rebootNeeded ? "\n\n⚠️ يُنصح بإعادة تشغيل الجهاز لتفعيل التعريفات الجديدة." : ""),
                $"Driver operation complete:\n• Succeeded: {totalOk}\n• Failed / rejected: {totalFail}{lnvNote}{nvNote}" +
                (rebootNeeded ? "\n\n⚠️ Reboot recommended to finalize new drivers." : ""));
            System.Windows.MessageBox.Show(msg, L.T("نتيجة تثبيت التعريفات", "Driver Install Result"), MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void BtnDrvSearchHwid_Click(object sender, RoutedEventArgs e)
    {
        if (dgLocalDevices.SelectedItem is not LocalHardwareDeviceItem dev || string.IsNullOrWhiteSpace(dev.HardwareId))
        {
            System.Windows.MessageBox.Show(
                L.T("اختر جهازاً من الجدول يحتوي على معرّف قطعة (HWID) للبحث عن تعريفه الرسمي.",
                    "Select a device row with a Hardware ID (HWID) to search for its official driver."),
                L.T("بحث HWID", "HWID Search"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        txtDrvCatalogQuery.Text = dev.HardwareId;
        rbDrvTabUpdates.IsChecked = true;
        await SearchCatalogConcurrentAsync(dev.HardwareId);
    }

    private async void BtnDrvLaunchSdio_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(L.T("تشغيل / تثبيت Snappy Driver Installer Origin...", "Launching / installing clean SDIO..."), async () =>
        {
            await DriverManagerService.LaunchOrInstallSdioAsync(AppendLog);
        });
    }

    private async void BtnDrvBackupAll_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = Path.Combine(RuntimePaths.DriverBackupsDir, $"Drivers_{DateTime.Now:yyyyMMdd_HHmmss}");
        await RunBusyAsync(L.T("نسخ كل تعريفات النظام احتياطياً...", "Backing up all system drivers..."), async () =>
        {
            var (ok, folder, _) = await DriverManagerService.BackupAllDriversAsync(targetDir, AppendLog);
            txtDrvBackupStatus.Text = ok
                ? L.T($"✅ تم حفظ نسخة التعريفات في: {folder}", $"✅ Driver backup saved to: {folder}")
                : L.T($"⚠️ تعذّر إكمال النسخ الاحتياطي — راجع السجل.", "⚠️ Driver backup did not complete — check log.");
        });
    }

    private async void BtnDrvBackupCustom_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("اختر مجلداً خارجياً أو فلاشة USB لحفظ نسخة التعريفات", "Select an external folder or USB drive for driver backup")
        };
        if (dlg.ShowDialog() != true) return;
        string targetDir = Path.Combine(dlg.FolderName, $"Win11Cleaner_Drivers_{DateTime.Now:yyyyMMdd_HHmmss}");
        await RunBusyAsync(L.T("تصدير التعريفات إلى المجلد المحدد...", "Exporting drivers to selected folder..."), async () =>
        {
            var (ok, folder, _) = await DriverManagerService.BackupAllDriversAsync(targetDir, AppendLog);
            txtDrvBackupStatus.Text = ok
                ? L.T($"✅ تم حفظ نسخة التعريفات في: {folder}", $"✅ Driver backup saved to: {folder}")
                : L.T("⚠️ تعذّر إكمال النسخ الاحتياطي — راجع السجل.", "⚠️ Driver backup did not complete — check log.");
        });
    }

    private async void BtnDrvRestore_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("اختر مجلد نسخة التعريفات الاحتياطية للاستعادة", "Select the driver backup folder to restore"),
            InitialDirectory = Directory.Exists(RuntimePaths.DriverBackupsDir) ? RuntimePaths.DriverBackupsDir : null
        };
        if (dlg.ShowDialog() != true) return;

        var confirm = System.Windows.MessageBox.Show(
            L.T($"سيتم إنشاء نقطة استعادة احتياطية ثم استيراد وتثبيت التعريفات من:\n{dlg.FolderName}\n\nمتابعة؟",
                $"A System Restore Point will be created, then drivers will be restored from:\n{dlg.FolderName}\n\nContinue?"),
            L.T("استعادة التعريفات", "Restore Drivers"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await RunBusyAsync(L.T("استعادة التعريفات بدون إنترنت...", "Restoring drivers offline..."), async () =>
        {
            await RunSafetyNetAsync();
            var (ok, reboot, _) = await DriverManagerService.RestoreDriversFromFolderAsync(dlg.FolderName, AppendLog);
            txtDrvBackupStatus.Text = ok
                ? L.T(
                    reboot ? "✅ اكتملت الاستعادة — يُنصح بإعادة تشغيل الجهاز." : "✅ اكتملت استعادة التعريفات بنجاح!",
                    reboot ? "✅ Restore complete — reboot recommended." : "✅ Driver restore completed successfully!")
                : L.T("⚠️ انتهت الاستعادة مع تنبيهات — راجع السجل.", "⚠️ Restore finished with warnings — check log.");
        });
    }

    private void BtnDrvOpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(RuntimePaths.DriverBackupsDir);
        ProcessHelper.LaunchDetached("explorer.exe", $"\"{RuntimePaths.DriverBackupsDir}\"");
    }

    private async void BtnDrvScanStore_Click(object sender, RoutedEventArgs e)
    {
        await RunConcurrentScanAsync("driver_store", L.T("فحص حزم DriverStore القديمة...", "Scanning DriverStore packages..."), async () =>
        {
            var pkgs = await DriverManagerService.ScanDriverStoreAsync(AppendLog);
            _driverStorePackages.Clear();
            foreach (var p in pkgs) _driverStorePackages.Add(p);

            int safe = pkgs.Count(p => p.IsSafeToDelete);
            double mb = pkgs.Where(p => p.IsSafeToDelete).Sum(p => p.SizeBytes) / 1048576.0;
            txtDrvStoreSummary.Text = L.T(
                $"الإجمالي: {pkgs.Count} حزمة  •  مستخدم/BootCritical وآخر نسختين: محمي تلقائياً  •  آمن للحذف: {safe} حزمة (~{mb:F1} MB)",
                $"Total: {pkgs.Count} package(s)  •  In-use/BootCritical & top 2 versions: protected  •  Safe to remove: {safe} (~{mb:F1} MB)");
            UpdateDriverStats();
        }, btnDrvScanStore);
    }

    private void BtnDrvSelectOldStore_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _driverStorePackages)
            p.Selected = p.IsSafeToDelete && !p.IsInUse;
    }

    private async void BtnDrvCleanStore_Click(object sender, RoutedEventArgs e)
    {
        var targets = _driverStorePackages.Where(p => p.Selected && p.IsSafeToDelete && !p.IsInUse).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show(
                L.T("لا توجد حزم قديمة آمنة محددة للحذف (الحزم المستخدمة وآخر نسختين محمية دائماً).",
                    "No safe old packages selected (in-use and top 2 newest versions are always protected)."),
                L.T("تنظيف DriverStore", "DriverStore Cleanup"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        double estMb = targets.Sum(p => p.SizeBytes) / 1048576.0;
        var confirm = System.Windows.MessageBox.Show(
            L.T($"سيتم حذف {targets.Count} حزمة تعريف قديمة غير مستخدمة (~{estMb:F1} MB) بأمان بدون /force.\n\nمتابعة؟",
                $"Safely remove {targets.Count} old unused driver package(s) (~{estMb:F1} MB) without /force?\n\nContinue?"),
            L.T("تأكيد تنظيف DriverStore", "Confirm DriverStore Cleanup"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await RunBusyAsync(L.T($"تنظيف {targets.Count} حزمة قديمة من DriverStore...", $"Cleaning {targets.Count} old DriverStore package(s)..."), async () =>
        {
            var (removed, failed, freed) = await DriverManagerService.CleanOldDriverStorePackagesAsync(
                targets, AppendLog, (pct, msg) => SetProgress(pct, 100, msg));

            var refreshed = await DriverManagerService.ScanDriverStoreAsync(AppendLog);
            _driverStorePackages.Clear();
            foreach (var p in refreshed) _driverStorePackages.Add(p);

            double freedMb = freed / 1048576.0;
            txtDrvStoreSummary.Text = L.T(
                $"✅ تم حذف {removed} حزمة وتحرير ~{freedMb:F1} MB (تخطي/محمي: {failed}).",
                $"✅ Removed {removed} package(s), freed ~{freedMb:F1} MB (skipped/protected: {failed}).");
            UpdateDriverStats();
        });
    }
}
