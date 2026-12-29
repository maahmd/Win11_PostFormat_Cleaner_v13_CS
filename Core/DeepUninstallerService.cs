using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

/// <summary>
/// Revo-style Deep Uninstaller &amp; BCUninstaller Confidence-Scoring Leftover Scanner.
/// Safety guarantees:
/// - Pre-uninstall metadata snapshot
/// - Hardcoded OS, KnownFolders &amp; hardware vendor protection list
/// - Cross-checks all remaining installed apps &amp; shared publishers
/// - High-confidence (🟢) items auto-selected; Review (🟡) items unchecked by default
/// - Automatic .reg Undo backup before deleting any registry key/value
/// - Sends files/folders to Recycle Bin by default via Win64-safe SHFileOperationW
/// </summary>
public static class DeepUninstallerService
{
    private const int FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    // Natural alignment (NO Pack=1) for Win64 ABI correctness!
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    private static readonly HashSet<string> ProtectedVendorOrSystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "WindowsApps", "Packages", "Common Files",
        "Intel", "NVIDIA", "NVIDIA Corporation", "AMD", "ATI", "Realtek",
        "Dolby", "ASUS", "Lenovo", "HP", "Hewlett-Packard", "Dell", "Acer", "MSI",
        "OpenSSH", "Internet Explorer", "Windows Defender", "Windows NT",
        "Windows Mail", "Windows Photo Viewer", "Windows Security", "Windows Kits",
        "WindowsPowerShell", "System32", "SysWOW64", "WinSxS", "Win11Cleaner",
        "Reference Assemblies", "MSBuild", "Package Cache", "ModifiableWindowsApps",
        "Microsoft Visual Studio", "dotnet", "Google", "Mozilla", "Apple"
    };

    private static readonly HashSet<string> ProtectedRegKeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "WOW6432Node", "Classes", "Clients",
        "RegisteredApplications", "Policies", "Intel", "NVIDIA Corporation",
        "AMD", "Realtek", "ODBC", "InstalledVersion", "Windows Defender"
    };

    private static readonly Regex StripProductNoiseRegex = new(
        @"\s*(\(\s*(?:x64|x86|64-bit|32-bit|64bit|32bit)\s*\)|\b(?:x64|x86|64-bit|32-bit|v?\d+(?:\.\d+)+|setup|installer|edition|release)\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StripPublisherNoiseRegex = new(
        @"[,.]?\s*\b(?:inc|incorporated|llc|ltd|limited|corp|corporation|co|gmbh|s\.?a\.?|software|technologies|labs|group|holdings)\b\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static UninstallTargetSnapshot CreatePreUninstallSnapshot(ManagedPackageItem app)
    {
        string coreProduct = CleanProductToken(app.Name);
        string corePub = CleanPublisherToken(app.Publisher);
        var knownExes = new List<string>();

        if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            try
            {
                foreach (string exe in Directory.EnumerateFiles(app.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly).Take(12))
                {
                    string n = Path.GetFileName(exe);
                    if (!n.StartsWith("unins", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("setup", StringComparison.OrdinalIgnoreCase))
                        knownExes.Add(n);
                }
            }
            catch { }
        }

        return new UninstallTargetSnapshot
        {
            DisplayName = app.Name,
            CoreProductToken = coreProduct,
            Publisher = app.Publisher,
            CorePublisherToken = corePub,
            PackageId = app.Id,
            Source = app.Source,
            InstallLocation = app.InstallLocation?.Trim().Trim('"') ?? "",
            UninstallString = app.UninstallString,
            QuietUninstallString = app.QuietUninstallString,
            UninstallRegistryKeyPath = app.UninstallRegistryKeyPath,
            KnownExecutableNames = knownExes,
            IsStoreApp = app.IsStoreApp
        };
    }

    public static UninstallTargetSnapshot CreateManualOrphanSnapshot(string appName, string? optionalFolder = null) =>
        new()
        {
            DisplayName = appName.Trim(),
            CoreProductToken = CleanProductToken(appName),
            InstallLocation = optionalFolder?.Trim().Trim('"') ?? "",
            Source = "orphan"
        };

    public static string CleanProductToken(string raw)
    {
        string s = StripProductNoiseRegex.Replace(raw ?? "", " ").Trim();
        return Regex.Replace(s, @"\s{2,}", " ").Trim('-', '_', ' ', '.');
    }

    public static string CleanPublisherToken(string raw)
    {
        string s = StripPublisherNoiseRegex.Replace((raw ?? "").Trim(), "").Trim();
        return s.Trim(',', '.', ' ');
    }

    public static async Task<int> RunOfficialUninstallerAsync(
        UninstallTargetSnapshot snap,
        bool preferSilent,
        Action<string>? log)
    {
        // 1. WinGet / Microsoft Store path
        if (snap.Source is "winget" or "msstore" && !string.IsNullOrWhiteSpace(snap.PackageId))
        {
            string mode = preferSilent ? "--silent --disable-interactivity" : "--interactive";
            log?.Invoke(L.T($"جارٍ تشغيل مزيل التثبيت عبر WinGet لـ {snap.DisplayName} ...",
                            $"Running WinGet uninstaller for {snap.DisplayName} ..."));
            var wg = await PackageManagerService.RunWinGetStreamingAsync(
                $"uninstall --id \"{snap.PackageId}\" --exact {mode} --accept-source-agreements",
                300_000, log);
            if (wg.ExitCode == 0) return 0;
            if (string.IsNullOrWhiteSpace(snap.UninstallString) && string.IsNullOrWhiteSpace(snap.QuietUninstallString))
                return wg.ExitCode;
        }

        // 2. Native Win32 UninstallString / QuietUninstallString
        string cmd = preferSilent && !string.IsNullOrWhiteSpace(snap.QuietUninstallString)
            ? snap.QuietUninstallString
            : snap.UninstallString;

        if (string.IsNullOrWhiteSpace(cmd))
        {
            log?.Invoke(L.T("[معلومة] لا يوجد أمر إلغاء تثبيت مسجّل — سننتقل مباشرة لفحص المخلفات.",
                            "[Info] No registered uninstall string — proceeding directly to leftover scan."));
            return -1;
        }

        var (file, args) = SplitCommandLine(cmd);
        if (file.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase) || file.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            args = args.Replace("/I", "/X", StringComparison.OrdinalIgnoreCase).Replace("/i ", "/X ");
            if (preferSilent && !args.Contains("/q", StringComparison.OrdinalIgnoreCase))
                args += " /qn /norestart";
        }

        log?.Invoke(L.T($"جارٍ تشغيل: {file} {args}", $"Running: {file} {args}"));
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                UseShellExecute = !preferSilent
            });
            if (proc == null) return -1;
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            await proc.WaitForExitAsync(cts.Token);
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
            log?.Invoke(L.T($"[تنبيه] {ex.Message}", $"[Notice] {ex.Message}"));
            return -1;
        }
    }

    private static (string File, string Args) SplitCommandLine(string commandLine)
    {
        string s = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (s.StartsWith('"'))
        {
            int endQuote = s.IndexOf('"', 1);
            if (endQuote > 1)
                return (s[1..endQuote], s[(endQuote + 1)..].Trim());
        }
        int exeIdx = s.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return (s[..(exeIdx + 4)], s[(exeIdx + 5)..].Trim());
        int spaceIdx = s.IndexOf(' ');
        if (spaceIdx > 0)
            return (s[..spaceIdx], s[(spaceIdx + 1)..].Trim());
        return (s, "");
    }

    // ==================== CONFIDENCE-SCORED LEFTOVER SCANNER ====================

    public static Task<List<LeftoverJunkItem>> ScanLeftoversAsync(
        UninstallTargetSnapshot snap,
        LeftoverScanMode mode,
        IReadOnlyList<ManagedPackageItem> remainingInstalledApps,
        Action<string>? log) =>
        Task.Run(() => ScanLeftoversInternal(snap, mode, remainingInstalledApps, log));

    private static List<LeftoverJunkItem> ScanLeftoversInternal(
        UninstallTargetSnapshot snap,
        LeftoverScanMode mode,
        IReadOnlyList<ManagedPackageItem> remainingInstalledApps,
        Action<string>? log)
    {
        log?.Invoke(L.T($"جارٍ فحص مخلفات {snap.DisplayName} (المستوى: {mode})...",
                        $"Scanning leftovers for {snap.DisplayName} (mode: {mode})..."));

        var protectedRoots = BuildProtectedLocations();
        var otherInstallDirs = remainingInstalledApps
            .Where(a => !string.IsNullOrWhiteSpace(a.InstallLocation) &&
                        !a.Name.Equals(snap.DisplayName, StringComparison.OrdinalIgnoreCase))
            .Select(a => NormalizeDir(a.InstallLocation))
            .Where(d => d.Length > 4)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool publisherStillUsed = !string.IsNullOrWhiteSpace(snap.CorePublisherToken) &&
                                  snap.CorePublisherToken.Length >= 4 &&
                                  remainingInstalledApps.Any(a =>
                                      !a.Name.Equals(snap.DisplayName, StringComparison.OrdinalIgnoreCase) &&
                                      !string.IsNullOrWhiteSpace(a.Publisher) &&
                                      a.Publisher.Contains(snap.CorePublisherToken, StringComparison.OrdinalIgnoreCase));

        var otherAppNames = remainingInstalledApps
            .Where(a => !a.Name.Equals(snap.DisplayName, StringComparison.OrdinalIgnoreCase))
            .Select(a => CleanProductToken(a.Name))
            .Where(n => n.Length >= 4)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var found = new List<LeftoverJunkItem>();
        var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddItem(LeftoverJunkItem item)
        {
            string key = $"{item.Kind}|{item.PathOrKey}|{item.ValueName}".ToLowerInvariant();
            if (!dedup.Add(key)) return;
            item.Selected = item.Confidence == LeftoverConfidence.High;
            found.Add(item);
        }

        string productLow = (snap.CoreProductToken ?? "").Trim().ToLowerInvariant();
        string fullDisplayLow = (snap.DisplayName ?? "").Trim().ToLowerInvariant();
        string pubLow = (snap.CorePublisherToken ?? "").Trim().ToLowerInvariant();
        string normInstallLoc = NormalizeDir(snap.InstallLocation);

        // 1. Exact leftover InstallLocation
        if (!string.IsNullOrEmpty(normInstallLoc) && Directory.Exists(normInstallLoc) &&
            !IsProtectedFolder(normInstallLoc, protectedRoots, otherInstallDirs))
        {
            AddItem(new LeftoverJunkItem
            {
                Kind = LeftoverKind.Folder,
                Confidence = LeftoverConfidence.High,
                Score = 98,
                PathOrKey = normInstallLoc.TrimEnd('\\'),
                SizeBytes = SafeDirectorySize(normInstallLoc),
                ReasonAr = "مجلد التثبيت الأساسي المتبقي بعد الإزالة",
                ReasonEn = "Remaining primary installation folder"
            });
        }

        // 2. Scan standard Windows file/folder locations (depth 1 & Publisher\Product depth 2)
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow");
        string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        string[] scanRoots = new[] { localApp, roamingApp, localLow, progData, pf, pfx86 }
            .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (productLow.Length >= 4 || fullDisplayLow.Length >= 4)
        {
            foreach (string root in scanRoots)
            {
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        string dirName = Path.GetFileName(dir);
                        if (string.IsNullOrWhiteSpace(dirName)) continue;

                        if (IsExactNameMatch(dirName, fullDisplayLow, productLow, snap.PackageId))
                        {
                            if (!IsProtectedFolder(dir, protectedRoots, otherInstallDirs) &&
                                !otherAppNames.Contains(dirName))
                            {
                                AddItem(new LeftoverJunkItem
                                {
                                    Kind = LeftoverKind.Folder,
                                    Confidence = LeftoverConfidence.High,
                                    Score = 92,
                                    PathOrKey = dir,
                                    SizeBytes = SafeDirectorySize(dir),
                                    ReasonAr = "تطابق تام مع اسم البرنامج داخل مجلد بيانات النظام",
                                    ReasonEn = "Exact app name match inside Windows data folder"
                                });
                            }
                            continue;
                        }

                        // Publisher folder: check child product folders first!
                        bool isPubDir = pubLow.Length >= 4 && dirName.Equals(pubLow, StringComparison.OrdinalIgnoreCase);
                        if (isPubDir && !ProtectedVendorOrSystemNames.Contains(dirName))
                        {
                            try
                            {
                                foreach (string sub in Directory.EnumerateDirectories(dir))
                                {
                                    string subName = Path.GetFileName(sub);
                                    if (IsExactNameMatch(subName, fullDisplayLow, productLow, snap.PackageId) &&
                                        !IsProtectedFolder(sub, protectedRoots, otherInstallDirs))
                                    {
                                        AddItem(new LeftoverJunkItem
                                        {
                                            Kind = LeftoverKind.Folder,
                                            Confidence = LeftoverConfidence.High,
                                            Score = 94,
                                            PathOrKey = sub,
                                            SizeBytes = SafeDirectorySize(sub),
                                            ReasonAr = "مجلد البرنامج داخل مجلد الشركة الناشرة",
                                            ReasonEn = "Product folder under publisher directory"
                                        });
                                    }
                                }
                            }
                            catch { }

                            if (mode >= LeftoverScanMode.Moderate && !publisherStillUsed && pubLow.Length >= 5 &&
                                !IsProtectedFolder(dir, protectedRoots, otherInstallDirs))
                            {
                                AddItem(new LeftoverJunkItem
                                {
                                    Kind = LeftoverKind.Folder,
                                    Confidence = LeftoverConfidence.Review,
                                    Score = 60,
                                    PathOrKey = dir,
                                    SizeBytes = SafeDirectorySize(dir),
                                    ReasonAr = "مجلد يحمل اسم الشركة الناشرة (راجع قبل الحذف)",
                                    ReasonEn = "Publisher-named folder (review before deleting)"
                                });
                            }
                            continue;
                        }

                        // Moderate/Deep fuzzy contains match (never auto-checked!)
                        if (mode >= LeftoverScanMode.Moderate && productLow.Length >= 6 &&
                            !ProtectedVendorOrSystemNames.Contains(dirName) &&
                            dirName.Contains(productLow, StringComparison.OrdinalIgnoreCase) &&
                            !IsProtectedFolder(dir, protectedRoots, otherInstallDirs) &&
                            !otherAppNames.Any(on => dirName.Equals(on, StringComparison.OrdinalIgnoreCase)))
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.Folder,
                                Confidence = LeftoverConfidence.Review,
                                Score = 62,
                                PathOrKey = dir,
                                SizeBytes = SafeDirectorySize(dir),
                                ReasonAr = "تشابه جزئي مع اسم البرنامج — يحتاج مراجعتك",
                                ReasonEn = "Partial name match — review before deleting"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        // 3. Prefetch & WER crash reports (Moderate / Deep)
        if (mode >= LeftoverScanMode.Moderate)
        {
            var exeTokens = snap.KnownExecutableNames
                .Select(e => Path.GetFileNameWithoutExtension(e).ToUpperInvariant())
                .Where(e => e.Length >= 4)
                .ToList();
            if (productLow.Length >= 5 && !productLow.Contains(' '))
                exeTokens.Add(productLow.ToUpperInvariant());

            string prefetch = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");
            if (Directory.Exists(prefetch))
            {
                try
                {
                    foreach (string pfFile in Directory.EnumerateFiles(prefetch, "*.pf"))
                    {
                        string fn = Path.GetFileName(pfFile).ToUpperInvariant();
                        if (exeTokens.Any(tok => fn.StartsWith(tok + "-", StringComparison.OrdinalIgnoreCase)))
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.File,
                                Confidence = LeftoverConfidence.High,
                                Score = 88,
                                PathOrKey = pfFile,
                                SizeBytes = SafeFileSize(pfFile),
                                ReasonAr = "ملف تسريع مؤقت (Prefetch) للبرنامج المحذوف",
                                ReasonEn = "Orphaned Windows Prefetch cache file"
                            });
                        }
                    }
                }
                catch { }
            }

            string werDir = Path.Combine(localApp, @"Microsoft\Windows\WER\ReportArchive");
            if (Directory.Exists(werDir) && exeTokens.Count > 0)
            {
                try
                {
                    foreach (string sub in Directory.EnumerateDirectories(werDir))
                    {
                        string sn = Path.GetFileName(sub).ToUpperInvariant();
                        if (exeTokens.Any(tok => sn.Contains(tok)))
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.Folder,
                                Confidence = LeftoverConfidence.High,
                                Score = 86,
                                PathOrKey = sub,
                                SizeBytes = SafeDirectorySize(sub),
                                ReasonAr = "تقرير أعطال قديم (WER) للبرنامج المحذوف",
                                ReasonEn = "Old Windows Error Report for removed app"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        // 4. Registry Leftovers
        if (!string.IsNullOrWhiteSpace(snap.UninstallRegistryKeyPath))
        {
            var (root, subKey) = ParseHiveAndSubKey(snap.UninstallRegistryKeyPath);
            if (root != null && RegistryHelper.KeyExists(root, subKey))
            {
                AddItem(new LeftoverJunkItem
                {
                    Kind = LeftoverKind.RegistryKey,
                    Confidence = LeftoverConfidence.High,
                    Score = 99,
                    PathOrKey = snap.UninstallRegistryKeyPath,
                    ReasonAr = "مفتاح Uninstall المتبقي في سجل ويندوز",
                    ReasonEn = "Orphaned Uninstall registry key"
                });
            }
        }

        if (productLow.Length >= 4 || fullDisplayLow.Length >= 4)
        {
            (RegistryKey Root, string SubPath, string Hive)[] regRoots =
            {
                (Registry.CurrentUser, @"Software", "HKCU"),
                (Registry.LocalMachine, @"SOFTWARE", "HKLM"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node", "HKLM"),
                (Registry.CurrentUser, @"Software\Classes\VirtualStore\MACHINE\SOFTWARE", "HKCU")
            };

            foreach (var (root, subPath, hive) in regRoots)
            {
                ScanSoftwareRegKey(root, subPath, hive, snap, mode, publisherStillUsed, otherAppNames, AddItem);
            }
        }

        // 5. AppCompatFlags\Layers entries pointing to removed InstallLocation (Moderate/Deep)
        if (mode >= LeftoverScanMode.Moderate && !string.IsNullOrEmpty(normInstallLoc))
        {
            foreach (var (root, hive) in new[] { (Registry.CurrentUser, "HKCU"), (Registry.LocalMachine, "HKLM") })
            {
                const string layersSub = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
                try
                {
                    using var k = root.OpenSubKey(layersSub, writable: false);
                    if (k == null) continue;
                    foreach (string valName in k.GetValueNames())
                    {
                        if (valName.StartsWith(normInstallLoc, StringComparison.OrdinalIgnoreCase))
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.RegistryValue,
                                Confidence = LeftoverConfidence.High,
                                Score = 94,
                                PathOrKey = $@"{hive}\{layersSub}",
                                ValueName = valName,
                                ReasonAr = "إعداد توافقية (AppCompat) مرتبط بملف محذوف",
                                ReasonEn = "Orphaned AppCompat compatibility value"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        // 6. Orphaned Startup Run entries
        if (!string.IsNullOrEmpty(normInstallLoc))
        {
            foreach (var (root, hive) in new[] { (Registry.CurrentUser, "HKCU"), (Registry.LocalMachine, "HKLM") })
            {
                const string runSub = @"Software\Microsoft\Windows\CurrentVersion\Run";
                try
                {
                    using var k = root.OpenSubKey(runSub, writable: false);
                    if (k == null) continue;
                    foreach (string valName in k.GetValueNames())
                    {
                        string valData = k.GetValue(valName)?.ToString() ?? "";
                        if (!string.IsNullOrWhiteSpace(valData) &&
                            valData.Contains(normInstallLoc, StringComparison.OrdinalIgnoreCase))
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.StartupEntry,
                                Confidence = LeftoverConfidence.High,
                                Score = 95,
                                PathOrKey = $@"{hive}\{runSub}",
                                ValueName = valName,
                                ReasonAr = "بند بدء تشغيل يشير مباشرةً إلى مسار البرنامج المحذوف",
                                ReasonEn = "Startup entry pointing to removed app path"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        // 7. Broken Shortcuts (.lnk) on Desktop & Start Menu
        if (productLow.Length >= 4 || fullDisplayLow.Length >= 4)
        {
            string[] shortcutRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            };
            foreach (string sr in shortcutRoots.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (string lnk in Directory.EnumerateFiles(sr, "*.lnk", SearchOption.AllDirectories))
                    {
                        string baseName = Path.GetFileNameWithoutExtension(lnk);
                        bool matchesName = IsExactNameMatch(baseName, fullDisplayLow, productLow, snap.PackageId);
                        bool matchesTarget = !string.IsNullOrEmpty(normInstallLoc) && FileContainsPathAsciiOrUnicode(lnk, normInstallLoc);
                        if (matchesName || matchesTarget)
                        {
                            AddItem(new LeftoverJunkItem
                            {
                                Kind = LeftoverKind.Shortcut,
                                Confidence = LeftoverConfidence.High,
                                Score = 90,
                                PathOrKey = lnk,
                                SizeBytes = SafeFileSize(lnk),
                                ReasonAr = "اختصار سطح مكتب أو قائمة ابدأ يتيم للبرنامج",
                                ReasonEn = "Orphaned desktop/Start Menu shortcut"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        var sorted = found
            .OrderBy(i => i.Confidence)
            .ThenByDescending(i => i.Score)
            .ThenBy(i => i.Kind)
            .ThenBy(i => i.PathOrKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int high = sorted.Count(i => i.Confidence == LeftoverConfidence.High);
        int rev = sorted.Count - high;
        log?.Invoke(L.T(
            $"[الفحص العميق] تم العثور على {sorted.Count} مخلفاً (🟢 ثقة عالية: {high} — محددة تلقائياً | 🟡 للمراجعة: {rev}).",
            $"[Deep Scan] Found {sorted.Count} leftover(s) (🟢 High confidence: {high} auto-checked | 🟡 Review: {rev})."));
        return sorted;
    }

    private static void ScanSoftwareRegKey(
        RegistryKey root,
        string subPath,
        string hive,
        UninstallTargetSnapshot snap,
        LeftoverScanMode mode,
        bool publisherStillUsed,
        HashSet<string> otherAppNames,
        Action<LeftoverJunkItem> addItem)
    {
        string fullDisplayLow = (snap.DisplayName ?? "").Trim().ToLowerInvariant();
        string productLow = (snap.CoreProductToken ?? "").Trim().ToLowerInvariant();
        string pubLow = (snap.CorePublisherToken ?? "").Trim().ToLowerInvariant();
        string normInstallLoc = NormalizeDir(snap.InstallLocation);

        try
        {
            using var baseKey = root.OpenSubKey(subPath, writable: false);
            if (baseKey == null) return;

            foreach (string keyName in baseKey.GetSubKeyNames())
            {
                if (ProtectedRegKeyNames.Contains(keyName)) continue;
                string keyRel = $@"{subPath}\{keyName}";
                string keyFull = $@"{hive}\{keyRel}";

                bool exactMatch = IsExactNameMatch(keyName, fullDisplayLow, productLow, snap.PackageId);
                bool hasExplicitPath = false;
                if (!string.IsNullOrEmpty(normInstallLoc))
                    hasExplicitPath = KeyValuesContainPath(root, keyRel, normInstallLoc);

                if ((exactMatch || hasExplicitPath) && !otherAppNames.Contains(keyName))
                {
                    addItem(new LeftoverJunkItem
                    {
                        Kind = LeftoverKind.RegistryKey,
                        Confidence = LeftoverConfidence.High,
                        Score = hasExplicitPath ? 96 : 91,
                        PathOrKey = keyFull,
                        ReasonAr = hasExplicitPath ? "مفتاح ريجستري يحتوي مسار التثبيت صراحةً" : "مفتاح ريجستري مطابق تماماً لاسم البرنامج",
                        ReasonEn = hasExplicitPath ? "Registry key explicitly references install path" : "Registry key matches app name exactly"
                    });
                    continue;
                }

                // Check publisher\product subkeys
                bool isPubKey = pubLow.Length >= 4 && keyName.Equals(pubLow, StringComparison.OrdinalIgnoreCase);
                if (isPubKey)
                {
                    try
                    {
                        using var pubKey = root.OpenSubKey(keyRel, writable: false);
                        if (pubKey != null)
                        {
                            foreach (string child in pubKey.GetSubKeyNames())
                            {
                                string childRel = $@"{keyRel}\{child}";
                                if (IsExactNameMatch(child, fullDisplayLow, productLow, snap.PackageId) ||
                                    (!string.IsNullOrEmpty(normInstallLoc) && KeyValuesContainPath(root, childRel, normInstallLoc)))
                                {
                                    addItem(new LeftoverJunkItem
                                    {
                                        Kind = LeftoverKind.RegistryKey,
                                        Confidence = LeftoverConfidence.High,
                                        Score = 94,
                                        PathOrKey = $@"{hive}\{childRel}",
                                        ReasonAr = "مفتاح البرنامج داخل مفتاح الشركة الناشرة",
                                        ReasonEn = "Product registry key under publisher key"
                                    });
                                }
                            }
                        }
                    }
                    catch { }

                    if (mode == LeftoverScanMode.Deep && !publisherStillUsed && pubLow.Length >= 5)
                    {
                        addItem(new LeftoverJunkItem
                        {
                            Kind = LeftoverKind.RegistryKey,
                            Confidence = LeftoverConfidence.Review,
                            Score = 58,
                            PathOrKey = keyFull,
                            ReasonAr = "مفتاح الشركة الناشرة (راجع قبل الحذف)",
                            ReasonEn = "Publisher registry key (review before deleting)"
                        });
                    }
                }
                else if (mode == LeftoverScanMode.Deep && productLow.Length >= 6 &&
                         keyName.Contains(productLow, StringComparison.OrdinalIgnoreCase) &&
                         !otherAppNames.Contains(keyName))
                {
                    addItem(new LeftoverJunkItem
                    {
                        Kind = LeftoverKind.RegistryKey,
                        Confidence = LeftoverConfidence.Review,
                        Score = 55,
                        PathOrKey = keyFull,
                        ReasonAr = "تشابه جزئي في الريجستري — راجع قبل الحذف",
                        ReasonEn = "Partial registry key match — review first"
                    });
                }
            }
        }
        catch { }
    }

    private static bool KeyValuesContainPath(RegistryKey root, string subKey, string normDir)
    {
        try
        {
            using var k = root.OpenSubKey(subKey, writable: false);
            if (k == null) return false;
            foreach (string vn in k.GetValueNames().Take(40))
            {
                string val = k.GetValue(vn)?.ToString() ?? "";
                if (val.Length >= normDir.Length && val.Contains(normDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    // ==================== SAFE CLEANUP WITH RECYCLE BIN & .REG UNDO ====================

    public static async Task<(int CleanedCount, string? UndoBackupDir, HashSet<LeftoverJunkItem> CleanedItems)> CleanSelectedLeftoversAsync(
        string appName,
        IReadOnlyList<LeftoverJunkItem> selectedItems,
        bool sendFilesToRecycleBin,
        bool backupRegistryBeforeDelete,
        Action<string>? log)
    {
        var cleanedSet = new HashSet<LeftoverJunkItem>();
        if (selectedItems.Count == 0) return (0, null, cleanedSet);

        var protectedRoots = BuildProtectedLocations();
        int cleaned = 0;
        string? undoDir = null;

        // 1. Automatic .reg Undo backup before deleting ANY registry entry
        var regItems = selectedItems.Where(i => i.Kind is LeftoverKind.RegistryKey or LeftoverKind.RegistryValue or LeftoverKind.StartupEntry).ToList();
        if (backupRegistryBeforeDelete && regItems.Count > 0)
        {
            string safeApp = SanitizeFileName(appName);
            undoDir = Path.Combine(RuntimePaths.UninstallUndoDir, $"{safeApp}_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(undoDir);
            int idx = 1;
            var exportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in regItems)
            {
                if (!exportedKeys.Add(item.PathOrKey)) continue;
                string outFile = Path.Combine(undoDir, $"{idx++:00}_{SanitizeFileName(Path.GetFileName(item.PathOrKey))}.reg");
                await ProcessHelper.RunAsync("reg.exe", $"export \"{item.PathOrKey}\" \"{outFile}\" /y", 15_000);
            }

            const string bat = "@echo off\r\nchcp 65001 >nul\r\nfor %%F in (\"%~dp0*.reg\") do reg.exe import \"%%F\"\r\necho Restored!\r\npause\r\n";
            await File.WriteAllTextAsync(Path.Combine(undoDir, "Restore_Undo.bat"), bat, new UTF8Encoding(false));
            log?.Invoke(L.T($"[نسخة أمان] تم حفظ نسخة تراجعية للريجستري (.reg) في: {undoDir}",
                            $"[Safety Backup] Registry undo files saved to: {undoDir}"));
        }

        // 2. Delete selected items safely
        foreach (var item in selectedItems)
        {
            try
            {
                switch (item.Kind)
                {
                    case LeftoverKind.Folder:
                        if (!Directory.Exists(item.PathOrKey))
                        {
                            cleanedSet.Add(item);
                            continue;
                        }
                        if (IsProtectedFolder(item.PathOrKey, protectedRoots, new HashSet<string>()))
                        {
                            log?.Invoke(L.T($"[حماية] تم تخطي مجلد محمي: {item.PathOrKey}", $"[Protected] Skipped protected folder: {item.PathOrKey}"));
                            continue;
                        }
                        if (DeleteFileSystemEntry(item.PathOrKey, isDir: true, sendFilesToRecycleBin, log))
                        {
                            cleaned++;
                            cleanedSet.Add(item);
                        }
                        break;

                    case LeftoverKind.File:
                    case LeftoverKind.Shortcut:
                        if (!File.Exists(item.PathOrKey))
                        {
                            cleanedSet.Add(item);
                            continue;
                        }
                        if (DeleteFileSystemEntry(item.PathOrKey, isDir: false, sendFilesToRecycleBin, log))
                        {
                            cleaned++;
                            cleanedSet.Add(item);
                        }
                        break;

                    case LeftoverKind.RegistryKey:
                        var (kRoot, kSub) = ParseHiveAndSubKey(item.PathOrKey);
                        if (kRoot != null && !string.IsNullOrEmpty(kSub) && kSub.Contains('\\'))
                        {
                            kRoot.DeleteSubKeyTree(kSub, throwOnMissingSubKey: false);
                            cleaned++;
                            cleanedSet.Add(item);
                        }
                        break;

                    case LeftoverKind.RegistryValue:
                    case LeftoverKind.StartupEntry:
                        var (vRoot, vSub) = ParseHiveAndSubKey(item.PathOrKey);
                        if (vRoot != null && !string.IsNullOrEmpty(vSub) && !string.IsNullOrEmpty(item.ValueName))
                        {
                            RegistryHelper.DeleteValue(vRoot, vSub, item.ValueName);
                            cleaned++;
                            cleanedSet.Add(item);
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(L.T($"[تنبيه] تعذّر حذف {item.DisplayPath}: {ex.Message}",
                                $"[Notice] Could not delete {item.DisplayPath}: {ex.Message}"));
            }
        }

        log?.Invoke(L.T($"[تم] تم تنظيف {cleaned} من أصل {selectedItems.Count} مخلف بنجاح.",
                        $"[Done] Cleaned {cleaned} of {selectedItems.Count} selected leftover(s)."));
        return (cleaned, undoDir, cleanedSet);
    }

    private static bool DeleteFileSystemEntry(string fullPath, bool isDir, bool toRecycleBin, Action<string>? log)
    {
        if (toRecycleBin)
        {
            var op = new SHFILEOPSTRUCTW
            {
                wFunc = FO_DELETE,
                pFrom = fullPath + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
            };
            int rc = SHFileOperationW(ref op);
            if (rc == 0 && !op.fAnyOperationsAborted)
                return true;

            // Never violate the user's Recycle Bin safety promise by silently permanently deleting!
            log?.Invoke(L.T(
                $"[حماية سلة المحذوفات] تعذّر نقل «{fullPath}» إلى سلة المحذوفات (قد يكون مفتوحاً — رمز 0x{rc:X}). لم يتم حذفه نهائياً.",
                $"[Recycle Bin Safety] Could not move '{fullPath}' to Recycle Bin (may be locked — code 0x{rc:X}). Skipped permanent delete."));
            return false;
        }

        if (isDir)
            Directory.Delete(fullPath, recursive: true);
        else
            File.Delete(fullPath);
        return true;
    }

    // ==================== SAFETY & MATCHING HELPERS ====================

    private static HashSet<string> BuildProtectedLocations()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { set.Add(Path.GetFullPath(p).TrimEnd('\\').ToLowerInvariant()); } catch { }
        }

        foreach (Environment.SpecialFolder sf in Enum.GetValues<Environment.SpecialFolder>())
        {
            try { Add(Environment.GetFolderPath(sf)); } catch { }
        }
        Add(RuntimePaths.InstallDir);
        Add(RuntimePaths.BaseDir);
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Common Files"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Common Files"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"));
        return set;
    }

    private static bool IsSameOrSubPath(string candidateFull, string basePath)
    {
        string b = (basePath ?? "").Trim().TrimEnd('\\');
        if (string.IsNullOrEmpty(b)) return false;
        return candidateFull.Equals(b, StringComparison.OrdinalIgnoreCase) ||
               candidateFull.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtectedFolder(string path, HashSet<string> protectedRoots, HashSet<string> otherAppDirs)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (full.Length <= 3) return true; // Drive root like C:\
            if (protectedRoots.Contains(full.ToLowerInvariant())) return true;
            if (IsSameOrSubPath(full, RuntimePaths.InstallDir)) return true;
            if (IsSameOrSubPath(full, RuntimePaths.BaseDir)) return true;

            string leaf = Path.GetFileName(full);
            string parentLeaf = Path.GetFileName(Path.GetDirectoryName(full) ?? "");
            if (ProtectedVendorOrSystemNames.Contains(leaf)) return true;
            if (parentLeaf.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                !leaf.Contains("Edge", StringComparison.OrdinalIgnoreCase)) return true;

            string withSlash = full + "\\";
            foreach (string other in otherAppDirs)
            {
                if (other.StartsWith(withSlash, StringComparison.OrdinalIgnoreCase) ||
                    withSlash.StartsWith(other, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { return true; }
        return false;
    }

    private static bool IsExactNameMatch(string candidate, string fullDisplayLow, string productLow, string packageId)
    {
        string c = candidate.Trim().ToLowerInvariant();
        if (c.Length < 4 || ProtectedVendorOrSystemNames.Contains(candidate)) return false;
        if (!string.IsNullOrEmpty(fullDisplayLow) && fullDisplayLow.Length >= 4 && c.Equals(fullDisplayLow, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(productLow) && productLow.Length >= 4 && c.Equals(productLow, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(packageId) && packageId.Contains('.'))
        {
            string tail = packageId.Split('.').Last().ToLowerInvariant();
            if (tail.Length >= 5 && c.Equals(tail, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static (RegistryKey? Root, string SubKey) ParseHiveAndSubKey(string fullPath)
    {
        int idx = fullPath.IndexOf('\\');
        if (idx <= 0) return (null, "");
        string hive = fullPath[..idx].ToUpperInvariant();
        string sub = fullPath[(idx + 1)..];
        RegistryKey? root = hive switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            _ => null
        };
        return (root, sub);
    }

    private static bool FileContainsPathAsciiOrUnicode(string filePath, string needle)
    {
        try
        {
            if (new FileInfo(filePath).Length > 64 * 1024) return false;
            byte[] bytes = File.ReadAllBytes(filePath);
            string target = needle.TrimEnd('\\');
            string ascii = Encoding.Latin1.GetString(bytes);
            if (ascii.Contains(target, StringComparison.OrdinalIgnoreCase)) return true;
            string utf16 = Encoding.Unicode.GetString(bytes);
            return utf16.Contains(target, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string NormalizeDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return "";
        try { return Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd('\\') + "\\"; }
        catch { return ""; }
    }

    private static long SafeFileSize(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }

    private static long SafeDirectorySize(string dir, int maxFiles = 2000)
    {
        long total = 0;
        int seen = 0;
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
                if (++seen >= maxFiles) break;
            }
        }
        catch { }
        return total;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((name ?? "app").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "app" : (clean.Length > 40 ? clean[..40] : clean);
    }
}
