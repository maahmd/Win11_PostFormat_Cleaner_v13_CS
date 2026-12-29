using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Win11Cleaner.UI;

namespace Win11Cleaner;

/// <summary>
/// Global dynamic bilingual right-click ContextMenus for all 9 DataGrids.
/// Auto-selects the row under the mouse cursor before opening the menu.
/// </summary>
public partial class MainWindow
{
    private void InitContextMenus()
    {
        AttachDynamicMenu(dgDrift, BuildDriftMenu);
        AttachDynamicMenu(dgApps, BuildAppsMenu);
        AttachDynamicMenu(dgTweaks, BuildTweaksMenu);
        AttachDynamicMenu(dgSoftware, BuildSoftwareMenu);
        AttachDynamicMenu(dgCatalogResults, BuildCatalogMenu);
        AttachDynamicMenu(dgStarterPacks, BuildStarterPackMenu);
        AttachDynamicMenu(dgDriverUpdates, BuildDriverUpdateMenu);
        AttachDynamicMenu(dgOemCatalog, BuildOemCatalogMenu);
        AttachDynamicMenu(dgLocalDevices, BuildLocalDeviceMenu);
        AttachDynamicMenu(dgDriverStore, BuildDriverStoreMenu);
    }

    private static void AttachDynamicMenu(DataGrid dg, Action<ContextMenu> builder)
    {
        var menu = new ContextMenu();
        dg.ContextMenu = menu;
        dg.ContextMenuOpening += (_, _) =>
        {
            menu.Items.Clear();
            builder(menu);
            if (menu.Items.Count == 0)
                menu.IsOpen = false;
        };
    }

    private void DgRow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row) return;
        if (!row.IsSelected)
        {
            var dg = FindVisualParent<DataGrid>(row);
            if (dg != null)
            {
                dg.SelectedItem = row.Item;
                row.Focus();
            }
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? obj) where T : DependencyObject
    {
        while (obj != null)
        {
            if (obj is T match) return match;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return null;
    }

    private static MenuItem MakeMenuItem(string header, Action onClick, bool isEnabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = isEnabled };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private void CopyTextWithLog(string text, string labelAr, string labelEn)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Clipboard.SetText(text);
        AppendLog(L.T($"[تم النسخ] {labelAr}: {text}", $"[Copied] {labelEn}: {text}"));
    }

    // ==================== 1. DRIFT TABLE (dgDrift) ====================
    private void BuildDriftMenu(ContextMenu menu)
    {
        if (dgDrift.SelectedItem is DriftItem item)
        {
            if (item.StatusCode != "OK")
            {
                menu.Items.Add(MakeMenuItem(
                    L.T($"🛠️ إصلاح هذا البند الآن ({item.Id})", $"🛠️ Repair This Lock Now ({item.Id})"),
                    async () =>
                    {
                        await RunBusyAsync(L.T($"جارٍ إصلاح {item.Item}...", $"Repairing {item.Item}..."), async () =>
                        {
                            await RunSafetyNetAsync();
                            bool ok = await Task.Run(() => EdgeAndPoliciesService.RepairSingleDriftItemAsync(item.Id, AppendLog));
                            PopulateDrift(await Task.Run(EdgeAndPoliciesService.GetPolicyDriftStatus));
                            AppendLog(ok
                                ? L.T($"[تم] أُصلح البند: {item.Item}", $"[OK] Repaired: {item.Item}")
                                : L.T($"[تنبيه] لم يُطبَّق إصلاح على البند: {item.Item}", $"[Notice] No change applied for: {item.Item}"));
                        });
                    }));
                menu.Items.Add(new Separator());
            }

            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم البند والحالة", "📋 Copy Item & Status"),
                () => CopyTextWithLog($"{item.Item} | {item.Status} | {item.Actual}", "بند التراجع", "Drift item")));
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ القيمة الفعلية (Actual)", "📋 Copy Actual Value"),
                () => CopyTextWithLog(item.Actual, "القيمة الفعلية", "Actual value")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔍 إعادة فحص كل الأقفال الآن", "🔍 Recheck All Locks"), () => BtnCheckDrift_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("🛠️ إصلاح جميع المكسور فقط", "🛠️ Repair All Drifted"), () => BtnRepairDrift_Click(this, new RoutedEventArgs())));
    }

    // ==================== 2. APPX SCANNER (dgApps) ====================
    private void BuildAppsMenu(ContextMenu menu)
    {
        if (dgApps.SelectedItem is InstalledAppItem app)
        {
            menu.Items.Add(MakeMenuItem(
                app.Selected ? L.T("⬜ إلغاء تحديد هذا التطبيق", "⬜ Uncheck This App") : L.T("☑️ تحديد هذا التطبيق", "☑️ Check This App"),
                () =>
                {
                    if (!app.Selected && app.RiskCode == "DANGER" && !_suppressDangerCheck)
                    {
                        var warn = System.Windows.MessageBox.Show(
                            L.T($"تحذير: {app.Friendly} مصنّف [خطر] وقد يؤثر على وظائف النظام. متابعة التحديد؟",
                                $"Warning: {app.Friendly} is rated [Danger] and may break system features. Select anyway?"),
                            L.T("تنبيه أمان", "Safety Warning"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                        if (warn != MessageBoxResult.Yes) return;
                    }
                    app.Selected = !app.Selected;
                    UpdateAppsStats();
                }, !app.NonRemovable));

            menu.Items.Add(MakeMenuItem(
                L.T($"🗑️ حذف هذا التطبيق فقط ({app.Friendly})", $"🗑️ Remove This App Only ({app.Friendly})"),
                async () =>
                {
                    if (System.Windows.MessageBox.Show(
                            L.T($"هل تريد حذف {app.Friendly} ({app.Name})؟", $"Remove {app.Friendly} ({app.Name})?"),
                            L.T("تأكيد الحذف", "Confirm Removal"), MessageBoxButton.YesNo,
                            app.RiskCode == "DANGER" ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;

                    await RunBusyAsync(L.T($"جارٍ حذف {app.Friendly}...", $"Removing {app.Friendly}..."), async () =>
                    {
                        await RunSafetyNetAsync();
                        await Task.Run(() => AppxScannerService.UninstallSingleAppxAsync(app.Name, $"{app.Friendly} [{app.RiskAr}]", AppendLog));
                        PopulateApps(await Task.Run(() => AppxScannerService.ScanInstalledAppsAsync(RuntimePaths.AppsDbPath, AppendLog)), autoSelectSafe: false);
                    });
                }, !app.NonRemovable));

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف الحزمة (Package ID)", "📋 Copy Package ID"),
                () => CopyTextWithLog(app.Name, "معرّف الحزمة", "Package ID")));
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم التطبيق", "📋 Copy App Name"),
                () => CopyTextWithLog(app.Friendly, "اسم التطبيق", "App name")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 إعادة فحص التطبيقات", "🔄 Rescan Apps"), () => BtnRescanApps_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⭐ تحديد الآمنة فقط", "⭐ Select Safe Only"), () => BtnSelectAllSafe_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء تحديد الكل", "⬜ Clear All"), () => BtnClearApps_Click(this, new RoutedEventArgs())));
    }

    // ==================== 3. SYSTEM TWEAKS (dgTweaks) ====================
    private void BuildTweaksMenu(ContextMenu menu)
    {
        if (dgTweaks.SelectedItem is SystemTweakItem tweak)
        {
            menu.Items.Add(MakeMenuItem(
                tweak.Selected ? L.T("⬜ إلغاء تحديد هذا التعديل", "⬜ Uncheck This Tweak") : L.T("☑️ تحديد هذا التعديل", "☑️ Check This Tweak"),
                () => { tweak.Selected = !tweak.Selected; UpdateTweaksStats(); }));

            menu.Items.Add(MakeMenuItem(
                L.T($"✅ تطبيق هذا التعديل فقط", $"✅ Apply This Tweak Only"),
                async () =>
                {
                    await RunBusyAsync(L.T($"تطبيق: {tweak.Title}", $"Applying: {tweak.Title}"), async () =>
                    {
                        await RunSafetyNetAsync();
                        await Task.Run(() => SystemTweaksService.InvokeTweakAsync(tweak.Id, true, _isInsider, AppendLog));
                        var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
                        PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));
                    });
                }));

            menu.Items.Add(MakeMenuItem(
                L.T($"↩️ التراجع عن هذا التعديل فقط", $"↩️ Revert This Tweak Only"),
                async () =>
                {
                    await RunBusyAsync(L.T($"تراجع: {tweak.Title}", $"Reverting: {tweak.Title}"), async () =>
                    {
                        await Task.Run(() => SystemTweaksService.InvokeTweakAsync(tweak.Id, false, _isInsider, AppendLog));
                        var prev = new HashSet<string>(_tweaks.Where(t => t.Selected).Select(t => t.Id));
                        PopulateTweaks(await Task.Run(() => SystemTweaksService.DetectAllTweaksAsync(false, prev)));
                    });
                }));

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف التعديل (ID)", "📋 Copy Tweak ID"),
                () => CopyTextWithLog(tweak.Id, "معرّف التعديل", "Tweak ID")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص المطبّق", "🔄 Detect Applied"), () => BtnDetectTweaks_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⭐ المستحسن (إعداداتي)", "⭐ Recommended Preset"), () => BtnSelectRecommendedTweaks_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("☑️ تحديد الكل", "☑️ Select All"), () => BtnSelectAllTweaks_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء الكل", "⬜ Clear All"), () => BtnClearAllTweaks_Click(this, new RoutedEventArgs())));
    }

    // ==================== 4. INSTALLED APPS & UPDATES (dgSoftware) ====================
    private void BuildSoftwareMenu(ContextMenu menu)
    {
        if (dgSoftware.SelectedItem is ManagedPackageItem pkg)
        {
            bool isManaged = pkg.Source is "winget" or "msstore";

            if (isManaged && pkg.HasUpdate && !pkg.IsPinnedOrIgnored)
            {
                menu.Items.Add(MakeMenuItem(
                    L.T($"⬆️ تحديث هذا البرنامج الآن ({pkg.Name})", $"⬆️ Update This App Now ({pkg.Name})"),
                    async () => await RunBatchPackageOpsAsync(new List<ManagedPackageItem> { pkg }, isUpgrade: true)));
            }

            menu.Items.Add(MakeMenuItem(
                L.T($"🧹 إلغاء تثبيت عميق (Revo) — {pkg.Name}", $"🧹 Deep Uninstall (Revo) — {pkg.Name}"),
                async () =>
                {
                    var dlg = new DeepUninstallDialog(this, pkg, _softPackages.ToList(), AppendLog);
                    dlg.ShowDialog();
                    if (dlg.DidRunUninstaller || dlg.DidCleanSomething)
                    {
                        await RunConcurrentScanAsync("software", L.T("تحديث قائمة البرامج...", "Refreshing apps list..."), async () =>
                        {
                            var apps = await Task.Run(() => PackageManagerService.ScanInstalledAndUpdatesAsync(AppendLog, saveLatestUbundle: true));
                            PopulateSoftwareList(apps);
                        });
                    }
                }));

            if (isManaged)
            {
                menu.Items.Add(MakeMenuItem(
                    pkg.IsPinnedOrIgnored
                        ? L.T("📍 إلغاء تثبيت/تجاهل التحديثات (Unpin)", "📍 Unpin Updates")
                        : L.T("📌 تثبيت النسخة الحالية / تجاهل التحديثات (Pin)", "📌 Pin / Ignore Updates"),
                    async () =>
                    {
                        await RunBusyAsync(L.T("تحديث حالة Pin/Ignore...", "Updating Pin/Ignore..."), async () =>
                        {
                            bool nextPin = !pkg.IsPinnedOrIgnored;
                            await Task.Run(() => PackageManagerService.SetPackagePinnedOrIgnoredAsync(pkg, nextPin, AppendLog));
                            if (nextPin) pkg.HasUpdate = false;
                            UpdateSoftwareStats();
                            _softView?.Refresh();
                        });
                    }));
            }

            if (!string.IsNullOrWhiteSpace(pkg.InstallLocation) && Directory.Exists(pkg.InstallLocation))
            {
                menu.Items.Add(MakeMenuItem(L.T("📁 فتح مجلد التثبيت", "📁 Open Install Folder"),
                    () => ProcessHelper.LaunchDetached("explorer.exe", $"\"{pkg.InstallLocation}\"")));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم البرنامج", "📋 Copy App Name"),
                () => CopyTextWithLog(pkg.Name, "اسم البرنامج", "App name")));
            if (!string.IsNullOrWhiteSpace(pkg.Id))
            {
                menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف الحزمة (Package ID)", "📋 Copy Package ID"),
                    () => CopyTextWithLog(pkg.Id, "معرّف الحزمة", "Package ID")));
            }
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص البرامج والتحديثات", "🔄 Scan Apps & Updates"), () => BtnSoftScan_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("☑️ تحديد الكل", "☑️ Select All"), () => BtnSoftSelectAll_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء الكل", "⬜ Clear All"), () => BtnSoftClearAll_Click(this, new RoutedEventArgs())));
    }

    // ==================== 5. SOFTWARE CATALOG SEARCH (dgCatalogResults) ====================
    private void BuildCatalogMenu(ContextMenu menu)
    {
        if (dgCatalogResults.SelectedItem is ManagedPackageItem pkg)
        {
            menu.Items.Add(MakeMenuItem(
                L.T($"⬇️ تثبيت هذا البرنامج الآن ({pkg.Name})", $"⬇️ Install This App Now ({pkg.Name})"),
                async () => await RunBatchPackageOpsAsync(new List<ManagedPackageItem> { pkg }, isUpgrade: false)));
            menu.Items.Add(MakeMenuItem(
                pkg.Selected ? L.T("⬜ إلغاء التحديد", "⬜ Uncheck") : L.T("☑️ تحديد", "☑️ Check"),
                () => pkg.Selected = !pkg.Selected));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف الحزمة (Package ID)", "📋 Copy Package ID"),
                () => CopyTextWithLog(pkg.Id, "معرّف الحزمة", "Package ID")));
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم البرنامج", "📋 Copy App Name"),
                () => CopyTextWithLog(pkg.Name, "اسم البرنامج", "App name")));
        }
    }

    // ==================== 6. STARTER PACKS (dgStarterPacks) ====================
    private void BuildStarterPackMenu(ContextMenu menu)
    {
        if (dgStarterPacks.SelectedItem is StarterPackAppItem item)
        {
            menu.Items.Add(MakeMenuItem(
                L.T($"⬇️ تثبيت هذا التطبيق الآن ({item.Name})", $"⬇️ Install This App Now ({item.Name})"),
                async () =>
                {
                    var target = new ManagedPackageItem { Id = item.Id, Name = item.Name, Source = item.Source, IsStoreApp = item.Source == "msstore" };
                    await RunBatchPackageOpsAsync(new List<ManagedPackageItem> { target }, isUpgrade: false);
                }));
            menu.Items.Add(MakeMenuItem(
                item.Selected ? L.T("⬜ إلغاء التحديد", "⬜ Uncheck") : L.T("☑️ تحديد", "☑️ Check"),
                () => item.Selected = !item.Selected));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف الحزمة", "📋 Copy Package ID"),
                () => CopyTextWithLog(item.Id, "معرّف الحزمة", "Package ID")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("⭐ تحديد المستحسن", "⭐ Select Recommended"), () => BtnPacksSelectRec_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء الكل", "⬜ Clear All"), () => BtnPacksClear_Click(this, new RoutedEventArgs())));
    }

    // ==================== 7. DRIVER UPDATES (dgDriverUpdates) ====================
    private void BuildDriverUpdateMenu(ContextMenu menu)
    {
        if (dgDriverUpdates.SelectedItem is DriverUpdateItem drv)
        {
            menu.Items.Add(MakeMenuItem(
                L.T("⬇️ تثبيت / تنزيل هذا التعريف فقط", "⬇️ Install / Download This Driver Only"),
                async () => await InstallDriverItemsAsync(new List<DriverUpdateItem> { drv })));

            if (!string.IsNullOrWhiteSpace(drv.HardwareId) && !drv.HardwareId.StartsWith("LENOVO:", StringComparison.OrdinalIgnoreCase))
            {
                menu.Items.Add(MakeMenuItem(
                    L.T("🔎 بحث Microsoft Catalog عن نفس القطعة", "🔎 Search Microsoft Catalog for This HWID"),
                    async () =>
                    {
                        txtDrvCatalogQuery.Text = drv.HardwareId;
                        rbDrvTabUpdates.IsChecked = true;
                        await SearchCatalogConcurrentAsync(drv.HardwareId);
                    }));
            }

            if (!string.IsNullOrWhiteSpace(drv.ProductPageUrl))
            {
                menu.Items.Add(MakeMenuItem(L.T("🌐 فتح صفحة التحميل الرسمية", "🌐 Open Official Support Page"),
                    () => ProcessHelper.LaunchDetached(drv.ProductPageUrl)));
            }

            if (!string.IsNullOrWhiteSpace(drv.ReadmeUrl))
            {
                menu.Items.Add(MakeMenuItem(L.T("📖 فتح ملف الملاحظات (Readme)", "📖 Open Official Readme"),
                    () => ProcessHelper.LaunchDetached(drv.ReadmeUrl)));
            }

            if (!string.IsNullOrWhiteSpace(drv.DownloadUrl))
            {
                menu.Items.Add(MakeMenuItem(L.T("🔗 نسخ رابط التحميل الرسمي", "🔗 Copy Official Download URL"),
                    () => CopyTextWithLog(drv.DownloadUrl, "رابط التعريف", "Driver URL")));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم التعريف", "📋 Copy Driver Title"),
                () => CopyTextWithLog(drv.Title, "اسم التعريف", "Driver title")));
            if (!string.IsNullOrWhiteSpace(drv.HardwareId))
            {
                menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف القطعة (HWID)", "📋 Copy Hardware ID"),
                    () => CopyTextWithLog(drv.HardwareId, "معرّف القطعة", "Hardware ID")));
            }
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص شامل لكل التعريفات", "🔄 Scan All Drivers"), () => BtnDrvScanAll_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("☑️ تحديد الكل (باستثناء BIOS)", "☑️ Select All (Skip BIOS)"), () => BtnDrvSelectAll_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("⬜ إلغاء الكل", "⬜ Clear All"), () => BtnDrvClearAll_Click(this, new RoutedEventArgs())));
    }

    // ==================== 7b. OEM CATALOG (dgOemCatalog) ====================
    private void BuildOemCatalogMenu(ContextMenu menu)
    {
        if (dgOemCatalog.SelectedItem is DriverUpdateItem drv)
        {
            menu.Items.Add(MakeMenuItem(
                L.T("⬇️ تنزيل / تثبيت هذه الحزمة", "⬇️ Download / Install This Package"),
                async () => await InstallDriverItemsAsync(new List<DriverUpdateItem> { drv })));

            string webUrl = !string.IsNullOrWhiteSpace(drv.ProductPageUrl)
                ? drv.ProductPageUrl
                : (_lastGpuOemProfile?.OemSupportUrl ?? "https://pcsupport.lenovo.com/");
            menu.Items.Add(MakeMenuItem(
                L.T("🌐 فتح الموقع الرسمي (للتحديث براحتك)", "🌐 Open Official Website"),
                () => ProcessHelper.LaunchDetached(webUrl)));

            if (!string.IsNullOrWhiteSpace(drv.ReadmeUrl))
            {
                menu.Items.Add(MakeMenuItem(L.T("📖 فتح ملف الملاحظات (Readme)", "📖 Open Official Readme"),
                    () => ProcessHelper.LaunchDetached(drv.ReadmeUrl)));
            }

            if (!string.IsNullOrWhiteSpace(drv.DownloadUrl))
            {
                menu.Items.Add(MakeMenuItem(L.T("🔗 نسخ رابط التحميل الرسمي", "🔗 Copy Official Download URL"),
                    () => CopyTextWithLog(drv.DownloadUrl, "رابط الحزمة", "Package URL")));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم الحزمة", "📋 Copy Package Title"),
                () => CopyTextWithLog(drv.Title, "اسم الحزمة", "Package title")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص شامل لكل المصادر", "🔄 Scan All Sources"), () => BtnDrvScanAll_Click(this, new RoutedEventArgs())));
    }

    // ==================== 8. LOCAL HARDWARE DEVICES (dgLocalDevices) ====================
    private void BuildLocalDeviceMenu(ContextMenu menu)
    {
        if (dgLocalDevices.SelectedItem is LocalHardwareDeviceItem dev)
        {
            if (!string.IsNullOrWhiteSpace(dev.HardwareId))
            {
                menu.Items.Add(MakeMenuItem(
                    L.T("🔎 بحث عن هذا التحديث/التعريف في Catalog الرسمي", "🔎 Search Official Catalog for This Device"),
                    async () =>
                    {
                        txtDrvCatalogQuery.Text = dev.HardwareId;
                        rbDrvTabUpdates.IsChecked = true;
                        await SearchCatalogConcurrentAsync(dev.HardwareId);
                    }));
                menu.Items.Add(MakeMenuItem(L.T("📋 نسخ معرّف القطعة (HWID)", "📋 Copy Hardware ID"),
                    () => CopyTextWithLog(dev.HardwareId, "معرّف القطعة", "Hardware ID")));
            }

            if (!string.IsNullOrWhiteSpace(dev.InfName))
            {
                menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم ملف INF", "📋 Copy INF Name"),
                    () => CopyTextWithLog(dev.InfName, "ملف INF", "INF name")));
            }
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم الجهاز", "📋 Copy Device Name"),
                () => CopyTextWithLog(dev.Name, "اسم الجهاز", "Device name")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص شامل لكل التعريفات والأجهزة", "🔄 Scan All Drivers & Devices"), () => BtnDrvScanAll_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("🛠️ فتح إدارة الأجهزة (devmgmt.msc)", "🛠️ Open Device Manager"), () => ProcessHelper.LaunchDetached("devmgmt.msc")));
    }

    // ==================== 9. DRIVERSTORE CLEANUP (dgDriverStore) ====================
    private void BuildDriverStoreMenu(ContextMenu menu)
    {
        if (dgDriverStore.SelectedItem is DriverStorePackageItem pkg)
        {
            bool canDelete = pkg.IsSafeToDelete && !pkg.IsInUse;
            menu.Items.Add(MakeMenuItem(
                L.T($"🧹 حذف هذه الحزمة القديمة بأمان ({pkg.PublishedName})", $"🧹 Safely Remove This Old Package ({pkg.PublishedName})"),
                async () =>
                {
                    if (System.Windows.MessageBox.Show(
                            L.T($"سيتم حذف الحزمة القديمة غير المستخدمة {pkg.PublishedName} ({pkg.OriginalFileName}) بدون /force.\n\nمتابعة؟",
                                $"Safely remove unused old package {pkg.PublishedName} ({pkg.OriginalFileName}) without /force?\n\nContinue?"),
                            L.T("حذف حزمة DriverStore", "Remove DriverStore Package"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;

                    await RunBusyAsync(L.T($"حذف {pkg.PublishedName}...", $"Removing {pkg.PublishedName}..."), async () =>
                    {
                        await DriverManagerService.CleanOldDriverStorePackagesAsync(new List<DriverStorePackageItem> { pkg }, AppendLog, null);
                        var refreshed = await DriverManagerService.ScanDriverStoreAsync(AppendLog);
                        _driverStorePackages.Clear();
                        foreach (var p in refreshed) _driverStorePackages.Add(p);
                        UpdateDriverStats();
                    });
                }, canDelete));

            menu.Items.Add(new Separator());
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ الاسم المنشور (oemXX.inf)", "📋 Copy Published Name"),
                () => CopyTextWithLog(pkg.PublishedName, "اسم الحزمة", "Published name")));
            menu.Items.Add(MakeMenuItem(L.T("📋 نسخ اسم ملف INF الأصلي", "📋 Copy Original INF"),
                () => CopyTextWithLog(pkg.OriginalFileName, "ملف INF", "Original INF")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MakeMenuItem(L.T("🔄 فحص حزم DriverStore", "🔄 Scan DriverStore"), () => BtnDrvScanStore_Click(this, new RoutedEventArgs())));
        menu.Items.Add(MakeMenuItem(L.T("🟢 تحديد القديم الآمن فقط", "🟢 Select Safe Old Only"), () => BtnDrvSelectOldStore_Click(this, new RoutedEventArgs())));
    }
}
