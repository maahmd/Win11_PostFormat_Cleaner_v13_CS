using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class SystemTweaksService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static SystemHealthSnapshot GetSystemHealthSnapshot()
    {
        var snap = new SystemHealthSnapshot();
        try
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem))
            {
                double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                snap.TotalRamGB = Math.Round(totalGb, 2);
                snap.UsedRamGB = Math.Round(totalGb - availGb, 2);
                snap.RamPercent = totalGb > 0 ? Math.Round(((totalGb - availGb) / totalGb) * 100.0, 1) : 0;
            }
        }
        catch { }

        try { snap.Processes = Process.GetProcesses().Length; } catch { }

        try
        {
            using var sc = new ServiceController("WSAIFabricSvc");
            snap.WSAIFabric = sc.Status.ToString();
        }
        catch { snap.WSAIFabric = "غير موجودة"; }

        try
        {
            var cDrive = new DriveInfo("C");
            if (cDrive.IsReady) snap.CFreeGB = Math.Round(cDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 2);
        }
        catch { }

        return snap;
    }

    public static List<SystemTweakItem> GetCatalog() => new()
    {
        // AI & Privacy
        new() { Id = "DisablePaintNotepadAI", Category = "الذكاء الاصطناعي", Title = "تعطيل ميزات AI في الرسام (Paint) والمفكرة (Notepad)", IsDefault = true, Note = "سياسة رسمية تزيل أدوات التوليد السحابي (Cocreator وRewrite)" },
        new() { Id = "DisableSearchWebView2", Category = "الذكاء الاصطناعي", Title = "تعطيل عمليات WebView2 داخل بحث ويندوز (SearchHost)", IsDefault = true, Note = "يوقف MSEdgeWebView2.exe داخل البحث لتوفير الرام (يبقي Runtime سليماً)" },
        new() { Id = "DisableInputInsights", Category = "الخصوصية", Title = "تعطيل Input Insights وتتبع الكتابة والحبر وجمع جهات الاتصال", IsDefault = true, Note = "آمن تماماً لـ Windows Insider ولا يمس بيانات التشخيص الاختيارية" },
        new() { Id = "DisableSuggestionsAds", Category = "الخصوصية", Title = "تعطيل الإعلانات والتطبيقات الترويجية (مع إبقاء أضواء شاشة التأمين)", IsDefault = true, Note = "يزيل إعلانات المستكشف والترحيب والمشاركة دون إطفاء أضواء شاشة التأمين" },
        new() { Id = "DisableBingSearch", Category = "البحث", Title = "تعطيل بحث Bing وCortana والبحث السحابي (مع إبقاء تمييزات البحث)", IsDefault = true, Note = "يحصر البحث محلياً ويُبقي تمييزات البحث (Search Highlights) مفعّلة" },

        // Boot, Taskbar, Start & Explorer
        new() { Id = "DisableStartupDelay", Category = "الإقلاع", Title = "إلغاء تأخير بدء التشغيل فوراً (0ms — معيار 25H2/26H2 المزدوج)", IsDefault = true, Note = "يضبط WaitForIdleState=0 وStartupDelayInMSec=0 لإقلاع فوري للبرامج" },
        new() { Id = "ClassicContextMenu", Category = "الواجهة", Title = "استعادة قائمة النقر بالزر الأيمن الكلاسيكية (معرّفي 26H2)", IsDefault = true, Note = "يسجّل المعرّفين معاً لتجاوز تغيّر تحديث نوفمبر 2026 (KB5132061)" },
        new() { Id = "TaskbarUserPrefs", Category = "شريط المهام", Title = "تخصيص شريط المهام (يسار + صغير + End Task + LastActiveClick)", IsDefault = true, Note = "يطابق تفضيلاتك في Winhance مع إبقاء شريط المهام ظاهراً دائماً" },
        new() { Id = "StartMenuCleanKeepRecent", Category = "قائمة ابدأ", Title = "تنظيف قائمة ابدأ (مع إبقاء «المضاف مؤخراً» ظاهراً)", IsDefault = true, Note = "يخفي الإعلانات والمقترحات لكنه يبقي التطبيقات الجديدة ظاهرة بسهولة" },
        new() { Id = "ExplorerToThisPC", Category = "مستكشف الملفات", Title = "فتح المستكشف على «هذا الكمبيوتر» + الامتدادات + NumLock", IsDefault = true, Note = "يفتح الأقراص مباشرة ويظهر لاحقات الملفات ويفعّل NumLock عند الإقلاع" },
        new() { Id = "DarkModeAndStartupSound", Category = "الواجهة", Title = "الوضع الداكن + إبقاء أيقونات سطح المكتب + إيقاف صوت الإقلاع", IsDefault = true, Note = "الداكن مع إبقاء كل أيقونات سطح المكتب ظاهرة وإخفاء أيقونة Spotlight فقط" },
        new() { Id = "HideExplorerClutter", Category = "مستكشف الملفات", Title = "إخفاء «المعرض (Gallery)» و«OneDrive» من الشريط الجانبي", IsDefault = true, Note = "تعديل على مستوى المستخدم فقط وقابل للعكس الفوري" },

        // Gaming, VBS/HVCI & OLED / Auto HDR
        new() { Id = "DisableAccessibilityShortcuts", Category = "الألعاب", Title = "تعطيل اختصارات Sticky/Filter/Toggle/Mouse Keys والراوي", IsDefault = true, Note = "يمنع النوافذ المزعجة أثناء اللعب دون لمس إعداد «تحسين دقة المؤشر»" },
        new() { Id = "GamingPipelineClean", Category = "الألعاب وHDR", Title = "تعطيل GameDVR + تفعيل Auto HDR وGame Bar وGame Mode وHAGS وVRR", IsDefault = true, Note = "يرقّي ألعاب SDR إلى HDR تلقائياً عند التفعيل ويبقي Win+Alt+B سليماً" },
        new() { Id = "DisableVbsHvciForGaming", Category = "الألعاب (أداء)", Title = "تعطيل VBS وHVCI وKernelShadowStacks لأقصى FPS وتوافق VMware", IsDefault = true, Note = "يعطّلها تلقائياً بعد الفرمتة لأقصى أداء (قابل للعكس؛ يتطلب إعادة تشغيل)" },
        new() { Id = "OledColorAndAutoHdr", Category = "شاشة OLED وHDR", Title = "ضبط ألوان OLED وHDR (إيقاف ACM وCABC + تفعيل بث فيديو HDR)", IsDefault = true, Note = "يحمي دقة X-Rite P3 ويقلب الفيديوهات لـ HDR تلقائياً دون HDR دائم للسطح" },

        // Power, UAC, Audio, Storage & System
        new() { Id = "PowerPlanAndTimersUserPrefs", Category = "الطاقة والأزرار", Title = "حزمة الطاقة الكاملة (متوازن + شاشة 5/3 + الغطاء لا شيء + PCIe Off)", IsDefault = true, Note = "يطابق Winhance: سكون بطارية 5 ساعات، زر الطاقة سكون، توفير الطاقة 30%" },
        new() { Id = "DisableModernStandbyNet", Category = "طاقة اللابتوب", Title = "تعطيل الشبكة في السكون الحديث (S0 Disconnected عبر powercfg)", IsDefault = true, Note = "يمنع استنزاف البطارية والحرارة أثناء السكون دون إقفال واجهة الطاقة" },
        new() { Id = "DisableFastStartup", Category = "الإقلاع واللابتوب", Title = "تعطيل الإقلاع السريع الهجين (Fast Startup) مع إبقاء السبات", IsDefault = true, Note = "إغلاق نظيف للنواة والتعريفات يمنع تعليق التعريفات دون إلغاء Hibernate" },
        new() { Id = "DisableUacPrompts", Category = "التحكم (UAC)", Title = "ضبط مستوى UAC على «عدم الإعلام» (مع إبقاء EnableLUA=1 للمتجر)", IsDefault = true, Note = "يزيل نوافذ تنبيه UAC تماماً دون كسر متجر مايكروسوفت وتطبيقات ويندوز" },
        new() { Id = "KeepCommDucking80", Category = "الصوت", Title = "تثبيت خفض الصوت عند التواصل (80% افتراضياً)", IsDefault = true, Note = "يضمن بقاء خيار خفض الأصوات الأخرى بنسبة 80% مفعّلاً بعد الفرمتة" },
        new() { Id = "WinhanceExtrasUserPrefs", Category = "تخصيصات النظام", Title = "حزمة تخصيصاتك الإضافية (Storage Sense + Photo Viewer + RemoteSigned)", IsDefault = true, Note = "يضبط تحسّس التخزين أسبوعياً وServicesPipeTimeout وMapsTask والإشعارات" },
        new() { Id = "DisableBitlockerAuto", Category = "النظام", Title = "منع التشفير التلقائي الإجباري للأقراص عبر BitLocker", IsDefault = true, Note = "يمنع تشفير ويندوز التلقائي بعد الفرمتة (لا يفك تشفير أقراص مشفّرة)" },
        new() { Id = "DisableDeliveryOpt", Category = "تحديث ويندوز", Title = "تعطيل مشاركة التحديثات P2P (Delivery Optimization لـ Home وPro)", IsDefault = true, Note = "يوقف رفع التحديثات بالخلفية عبر مساري Policies وS-1-5-20 معاً" },
        new() { Id = "PreventAutoReboot", Category = "تحديث ويندوز", Title = "منع إعادة التشغيل التلقائي بعد التحديثات أثناء تسجيل الدخول", IsDefault = true, Note = "يمنع ويندوز من إغلاق عملك وإعادة التشغيل فجأة بعد التحديث" },

        // Optional (Unchecked by Default)
        new() { Id = "FixMpoOverlayMinFps", Category = "اختياري (رسوميات)", Title = "إصلاح تجمّد المتصفح وDiscord الآمن (OverlayMinFPS=0 دون كسر MPO)", IsDefault = false, Note = "فعّله فقط عند ملاحظة وميض أو تجمّد نصف الشاشة؛ يحافظ على RTX HDR" },
        new() { Id = "HideSettingsHomePage", Category = "اختياري (واجهة)", Title = "إخفاء تبويب «الصفحة الرئيسية (Home)» من تطبيق الإعدادات", IsDefault = false, Note = "يفتح الإعدادات مباشرة على النظام (يُظهر شريط تدار بواسطة مؤسستك)" },
        new() { Id = "DisableDriverUpdatesWU", Category = "اختياري (تحديثات)", Title = "إيقاف تحديثات التعريفات عبر Windows Update", IsDefault = false, Note = "غير محدد افتراضياً لإبقاء تحديثات التعريفات واللوحة الأم مفعّلة دائماً" },
        new() { Id = "DisableTelemetryOptional", Category = "اختياري (محمي)", Title = "تعطيل Telemetry (محمي تلقائياً على Windows Insider)", IsDefault = false, Note = "مقفل تلقائياً إذا كان جهازك على Windows Insider لحماية التحديثات" }
    };

    public static async Task<List<SystemTweakItem>> DetectAllTweaksAsync(bool selectDefaults = true, HashSet<string>? preserveSelection = null)
    {
        var items = GetCatalog();
        foreach (var t in items)
        {
            t.IsApplied = await TestTweakAppliedAsync(t.Id);
            t.Selected = preserveSelection != null ? preserveSelection.Contains(t.Id) : (selectDefaults && t.IsDefault);
        }
        return items;
    }

    public static async Task<bool> TestTweakAppliedAsync(string id)
    {
        return id switch
        {
            "DisablePaintNotepadAI" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableCocreator") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures") == 1,

            "DisableSearchWebView2" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FeatureManagement\Overrides\8\1694661260", "EnabledState") == 1,

            "DisableInputInsights" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Input\Settings", "InsightsEnabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Input\TIPC", "Enabled") == 0,

            "DisableSuggestionsAds" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications") == 0,

            "DisableBingSearch" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableSearchHighlights") != 1,

            "DisableStartupDelay" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") == 0,

            "ClassicContextMenu" =>
                RegistryHelper.KeyExists(Registry.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32") &&
                RegistryHelper.KeyExists(Registry.CurrentUser, @"Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}\InprocServer32"),

            "TaskbarUserPrefs" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LastActiveClick") == 1,

            "StartMenuCleanKeepRecent" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_AccountNotifications") == 0,

            "ExplorerToThisPC" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt") == 0,

            "DarkModeAndStartupSound" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") == 0 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound") == 1,

            "HideExplorerClutter" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree") == 0,

            "DisableAccessibilityShortcuts" =>
                RegistryHelper.GetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\StickyKeys", "Flags") is "506" or "26",

            "GamingPipelineClean" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR") == 0 &&
                (RegistryHelper.GetString(@"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings")?.Contains("AutoHDREnable=1") ?? false),

            "DisableVbsHvciForGaming" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity") == 0,

            "OledColorAndAutoHdr" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "CABCOption") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\VideoSettings", "EnableHDRForPlayback") == 1,

            "PowerPlanAndTimersUserPrefs" => await CheckPowerPlanAppliedAsync(),
            "DisableModernStandbyNet" => await CheckModernStandbyNetOffAsync(),

            "DisableFastStartup" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 0,

            "DisableUacPrompts" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin") == 0 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop") == 0,

            "KeepCommDucking80" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference") == 1,

            "WinhanceExtrasUserPrefs" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control", "ServicesPipeTimeout") == 30000,

            "DisableBitlockerAuto" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\BitLocker", "PreventDeviceEncryption") == 1,

            "DisableDeliveryOpt" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode") == 0 ||
                RegistryHelper.GetInt(@"HKEY_USERS\S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode") == 0,

            "PreventAutoReboot" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers") == 1,

            "FixMpoOverlayMinFps" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm", "OverlayMinFPS") == 0,

            "HideSettingsHomePage" =>
                RegistryHelper.GetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "SettingsPageVisibility")?.Contains("hide:home", StringComparison.OrdinalIgnoreCase) ?? false,

            "DisableDriverUpdatesWU" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate") == 1,

            "DisableTelemetryOptional" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry") == 0,

            _ => false
        };
    }

    private static async Task<bool> CheckPowerPlanAppliedAsync()
    {
        var lid = await ProcessHelper.RunAsync("powercfg.exe", "/query SCHEME_CURRENT SUB_BUTTONS 5ca83367-6e45-459f-a27b-476b1d01c936", 10_000);
        var mon = await ProcessHelper.RunAsync("powercfg.exe", "/query SCHEME_CURRENT SUB_VIDEO VIDEOIDLE", 10_000);
        return lid.StdOut.Contains("0x00000000", StringComparison.OrdinalIgnoreCase) &&
               mon.StdOut.Contains("0x0000012c", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> CheckModernStandbyNetOffAsync()
    {
        var q = await ProcessHelper.RunAsync("powercfg.exe", "/query SCHEME_CURRENT SUB_NONE F15576E8-98B7-4186-B944-EAFA664402D9", 10_000);
        return q.StdOut.Contains("0x00000000", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> InvokeTweakAsync(string id, bool apply, bool isInsider, Action<string>? log)
    {
        if (id == "DisableTelemetryOptional" && apply && isInsider)
        {
            log?.Invoke("[حماية Insider] تم تجاوز تعطيل Telemetry تلقائياً لأن جهازك مشترك في Windows Insider (حمايةً لتحديثاتك).");
            return false;
        }

        try
        {
            switch (id)
            {
                case "DisablePaintNotepadAI":
                {
                    const string pKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint";
                    const string nKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\WindowsNotepad";
                    string[] paintVals = { "DisableCocreator", "DisableGenerativeFill", "DisableImageCreator", "DisableGenerativeErase", "DisableRemoveBackground" };
                    if (apply)
                    {
                        foreach (var v in paintVals) RegistryHelper.SetDword(pKey, v, 1, log);
                        RegistryHelper.SetDword(nKey, "DisableAIFeatures", 1, log);
                    }
                    else
                    {
                        foreach (var v in paintVals) RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", v);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures");
                    }
                    break;
                }
                case "DisableSearchWebView2":
                {
                    const string ovKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FeatureManagement\Overrides\8\1694661260";
                    if (apply)
                    {
                        RegistryHelper.SetDword(ovKey, "EnabledState", 1, log);
                        RegistryHelper.SetDword(ovKey, "EnabledStateOptions", 0, log);
                        RegistryHelper.SetDword(ovKey, "Variant", 0, log);
                        RegistryHelper.SetDword(ovKey, "VariantPayload", 0, log);
                        RegistryHelper.SetDword(ovKey, "VariantPayloadKind", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteSubKeyTree(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FeatureManagement\Overrides\8\1694661260");
                    }
                    break;
                }
                case "DisableInputInsights":
                {
                    int off = apply ? 0 : 1;
                    int restrict = apply ? 1 : 0;
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Input\Settings", "InsightsEnabled", off, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Input\TIPC", "Enabled", off, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", restrict, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", restrict, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", off, log);
                    break;
                }
                case "DisableSuggestionsAds":
                {
                    // Strictly keeps Lock Screen Spotlight (RotatingLockScreenEnabled) untouched!
                    int val = apply ? 0 : 1;
                    const string cdm = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    string[] cdmVals =
                    {
                        "SilentInstalledAppsEnabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled",
                        "SoftLandingEnabled", "SystemPaneSuggestionsEnabled", "SubscribedContent-310093Enabled",
                        "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled",
                        "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled"
                    };
                    foreach (var v in cdmVals) RegistryHelper.SetDword(cdm, v, val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CDP", "EnablePromotionalAppsForShare", val, log);

                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableConsumerAccountStateContent", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableGetStarted", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedPersonalizedSites", 1, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableConsumerAccountStateContent");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableGetStarted");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedPersonalizedSites");
                    }
                    break;
                }
                case "DisableBingSearch":
                {
                    // Explicitly keeps Search Highlights ON!
                    RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableSearchHighlights");
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "ConnectedSearchUseWeb", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "ConnectedSearchUseWeb");
                    }
                    break;
                }
                case "DisableStartupDelay":
                {
                    const string ser = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize";
                    if (apply)
                    {
                        RegistryHelper.SetDword(ser, "WaitForIdleState", 0, log);
                        RegistryHelper.SetDword(ser, "StartupDelayInMSec", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                    }
                    break;
                }
                case "ClassicContextMenu":
                {
                    if (apply)
                    {
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "", log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}\InprocServer32", "", "", log);
                    }
                    else
                    {
                        RegistryHelper.DeleteSubKeyTree(Registry.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}");
                        RegistryHelper.DeleteSubKeyTree(Registry.CurrentUser, @"Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}");
                    }
                    break;
                }
                case "TaskbarUserPrefs":
                {
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    if (apply)
                    {
                        RegistryHelper.SetDword(adv, "TaskbarAl", 0, log);
                        RegistryHelper.SetDword(adv, "TaskbarSi", 0, log);
                        RegistryHelper.SetDword(adv, "ShowTaskViewButton", 0, log);
                        RegistryHelper.SetDword(adv, "TaskbarBadges", 0, log);
                        RegistryHelper.SetDword(adv, "LastActiveClick", 1, log);
                        RegistryHelper.SetDword(adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(adv, "TaskbarAl", 1, log);
                        RegistryHelper.SetDword(adv, "TaskbarSi", 1, log);
                        RegistryHelper.SetDword(adv, "ShowTaskViewButton", 1, log);
                        RegistryHelper.SetDword(adv, "TaskbarBadges", 1, log);
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LastActiveClick");
                        RegistryHelper.SetDword(adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 2, log);
                    }
                    break;
                }
                case "StartMenuCleanKeepRecent":
                {
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    if (apply)
                    {
                        RegistryHelper.SetDword(adv, "Start_IrisRecommendations", 0, log);
                        RegistryHelper.SetDword(adv, "Start_AccountNotifications", 0, log);
                        RegistryHelper.SetDword(adv, "Start_TrackProgs", 0, log);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecentlyAddedApps");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "HideRecentlyAddedApps");
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Start", "ShowRecentList", 1, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(adv, "Start_IrisRecommendations", 1, log);
                        RegistryHelper.SetDword(adv, "Start_AccountNotifications", 1, log);
                        RegistryHelper.SetDword(adv, "Start_TrackProgs", 1, log);
                    }
                    break;
                }
                case "ExplorerToThisPC":
                {
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    if (apply)
                    {
                        RegistryHelper.SetDword(adv, "LaunchTo", 1, log);
                        RegistryHelper.SetDword(adv, "HideFileExt", 0, log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(adv, "LaunchTo", 2, log);
                        RegistryHelper.SetDword(adv, "HideFileExt", 1, log);
                    }
                    break;
                }
                case "DarkModeAndStartupSound":
                {
                    const string pers = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    const string sp = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
                    if (apply)
                    {
                        RegistryHelper.SetDword(pers, "AppsUseLightTheme", 0, log);
                        RegistryHelper.SetDword(pers, "SystemUsesLightTheme", 0, log);
                        RegistryHelper.SetDword(adv, "HideIcons", 0, log);
                        RegistryHelper.SetDword(sp, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 0, log);
                        RegistryHelper.SetDword(sp, "{645FF040-5081-101B-9F08-00AA002F954E}", 0, log);
                        RegistryHelper.SetDword(sp, "{2cc5ca98-6485-489a-920e-b3e88a6ccce3}", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound", 1, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(pers, "AppsUseLightTheme", 1, log);
                        RegistryHelper.SetDword(pers, "SystemUsesLightTheme", 1, log);
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel", "{2cc5ca98-6485-489a-920e-b3e88a6ccce3}");
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound", 0, log);
                    }
                    break;
                }
                case "HideExplorerClutter":
                {
                    int val = apply ? 0 : 1;
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{018D5C66-4533-4307-9B53-224DE2ED1FE6}", "System.IsPinnedToNameSpaceTree", val, log);
                    break;
                }
                case "DisableAccessibilityShortcuts":
                {
                    RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\StickyKeys", "Flags", apply ? "506" : "510", log);
                    RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\Keyboard Response", "Flags", apply ? "122" : "126", log);
                    RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\ToggleKeys", "Flags", apply ? "58" : "62", log);
                    RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\MouseKeys", "Flags", apply ? "58" : "62", log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Narrator\NoRoam", "WinEnterLaunchEnabled", apply ? 0 : 1, log);
                    break;
                }
                case "GamingPipelineClean":
                {
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;AutoHDREnable=1;", log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 1, log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;AutoHDREnable=0;", log);
                    }
                    break;
                }
                case "DisableVbsHvciForGaming":
                {
                    const string dg = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard";
                    if (apply)
                    {
                        RegistryHelper.SetDword(dg, "EnableVirtualizationBasedSecurity", 0, log);
                        RegistryHelper.SetDword(dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0, log);
                        RegistryHelper.SetDword(dg + @"\Scenarios\KernelShadowStacks", "Enabled", 0, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(dg, "EnableVirtualizationBasedSecurity", 1, log);
                        RegistryHelper.SetDword(dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 1, log);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\KernelShadowStacks", "Enabled");
                    }
                    break;
                }
                case "OledColorAndAutoHdr":
                {
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "CABCOption", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\VideoSettings", "EnableHDRForPlayback", 1, log);
                        try
                        {
                            using var mds = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore", writable: false);
                            if (mds != null)
                            {
                                foreach (string sub in mds.GetSubKeyNames())
                                {
                                    RegistryHelper.SetDword($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore\{sub}", "AutoColorManagementEnabled", 0);
                                }
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "CABCOption", 2, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\VideoSettings", "EnableHDRForPlayback", 0, log);
                        try
                        {
                            using var mds = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore", writable: false);
                            if (mds != null)
                            {
                                foreach (string sub in mds.GetSubKeyNames())
                                {
                                    RegistryHelper.DeleteValue(Registry.LocalMachine, $@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore\{sub}", "AutoColorManagementEnabled");
                                }
                            }
                        }
                        catch { }
                    }
                    break;
                }
                case "PowerPlanAndTimersUserPrefs":
                {
                    string[] cmds = apply
                        ? new[]
                        {
                            "/setactive 381b4222-f694-41f0-9685-ff5bb260df2e",
                            "/hibernate on",
                            "/change disk-timeout-ac 20",
                            "/change disk-timeout-dc 10",
                            "/change monitor-timeout-ac 5",
                            "/change monitor-timeout-dc 3",
                            "/change standby-timeout-ac 0",
                            "/change standby-timeout-dc 300",
                            "/change hibernate-timeout-ac 0",
                            "/change hibernate-timeout-dc 0",
                            "/setacvalueindex SCHEME_CURRENT SUB_SLEEP BD3B718A-0680-4D9D-8AB2-E1D2B4AC806D 1",
                            "/setdcvalueindex SCHEME_CURRENT SUB_SLEEP BD3B718A-0680-4D9D-8AB2-E1D2B4AC806D 0",
                            "/setacvalueindex SCHEME_CURRENT SUB_BUTTONS 7648efa3-dd9c-4e3e-b566-50f929386280 1",
                            "/setdcvalueindex SCHEME_CURRENT SUB_BUTTONS 7648efa3-dd9c-4e3e-b566-50f929386280 1",
                            "/setacvalueindex SCHEME_CURRENT SUB_BUTTONS 96996bc0-ad50-47ec-923b-6f41874dd9eb 1",
                            "/setdcvalueindex SCHEME_CURRENT SUB_BUTTONS 96996bc0-ad50-47ec-923b-6f41874dd9eb 1",
                            "/setacvalueindex SCHEME_CURRENT SUB_BUTTONS 5ca83367-6e45-459f-a27b-476b1d01c936 0",
                            "/setdcvalueindex SCHEME_CURRENT SUB_BUTTONS 5ca83367-6e45-459f-a27b-476b1d01c936 0",
                            "/setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0",
                            "/setdcvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0",
                            "/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR 94d3a615-a999-461e-9262-1231637e728b 1",
                            "/setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR 94d3a615-a999-461e-9262-1231637e728b 0",
                            "/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD 30",
                            "/setactive SCHEME_CURRENT"
                        }
                        : new[]
                        {
                            "/setacvalueindex SCHEME_CURRENT SUB_BUTTONS 5ca83367-6e45-459f-a27b-476b1d01c936 1",
                            "/setdcvalueindex SCHEME_CURRENT SUB_BUTTONS 5ca83367-6e45-459f-a27b-476b1d01c936 1",
                            "/change monitor-timeout-ac 10",
                            "/change monitor-timeout-dc 5",
                            "/change standby-timeout-ac 30",
                            "/change standby-timeout-dc 15",
                            "/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD 20",
                            "/setactive SCHEME_CURRENT"
                        };
                    foreach (var c in cmds) await ProcessHelper.RunAsync("powercfg.exe", c, 15_000);
                    if (apply)
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings", "ShowHibernateOption", 0, log);
                    else
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings", "ShowHibernateOption");
                    break;
                }
                case "DisableModernStandbyNet":
                {
                    RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "DCSettingIndex");
                    RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "ACSettingIndex");
                    if (apply)
                    {
                        await ProcessHelper.RunAsync("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT SUB_NONE F15576E8-98B7-4186-B944-EAFA664402D9 0", 15_000);
                        await ProcessHelper.RunAsync("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_NONE F15576E8-98B7-4186-B944-EAFA664402D9 0", 15_000);
                    }
                    else
                    {
                        await ProcessHelper.RunAsync("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT SUB_NONE F15576E8-98B7-4186-B944-EAFA664402D9 2", 15_000);
                        await ProcessHelper.RunAsync("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_NONE F15576E8-98B7-4186-B944-EAFA664402D9 1", 15_000);
                    }
                    await ProcessHelper.RunAsync("powercfg.exe", "/setactive SCHEME_CURRENT", 15_000);
                    break;
                }
                case "DisableFastStartup":
                    RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", apply ? 0 : 1, log);
                    break;

                case "DisableUacPrompts":
                {
                    const string uac = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
                    RegistryHelper.SetDword(uac, "ConsentPromptBehaviorAdmin", apply ? 0 : 5, log);
                    RegistryHelper.SetDword(uac, "PromptOnSecureDesktop", apply ? 0 : 1, log);
                    RegistryHelper.SetDword(uac, "EnableLUA", 1, log);
                    break;
                }
                case "KeepCommDucking80":
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", apply ? 1 : 3, log);
                    break;

                case "WinhanceExtrasUserPrefs":
                {
                    const string ssKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
                    const string pvKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities\FileAssociations";
                    string[] photoExts = { ".bmp", ".dib", ".gif", ".jfif", ".jpe", ".jpeg", ".jpg", ".jxr", ".png", ".tif", ".tiff", ".wdp" };
                    if (apply)
                    {
                        await ProcessHelper.RunPowerShellAsync("Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope LocalMachine -Force -ErrorAction SilentlyContinue", 15_000);
                        RegistryHelper.SetDword(ssKey, "01", 1, log);
                        RegistryHelper.SetDword(ssKey, "2048", 7, log);
                        RegistryHelper.SetDword(ssKey, "04", 1, log);
                        RegistryHelper.SetDword(ssKey, "08", 1, log);
                        RegistryHelper.SetDword(ssKey, "256", 30, log);
                        RegistryHelper.SetDword(ssKey, "32", 0, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control", "ServicesPipeTimeout", 30000, log);
                        await ProcessHelper.RunAsync("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\Maps\\MapsUpdateTask\" /Disable", 15_000);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.StartupApp", "Enabled", 0, log);
                        foreach (string ext in photoExts)
                            RegistryHelper.SetString(pvKey, ext, "PhotoViewer.FileAssoc.Tiff", log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(ssKey, "01", 0, log);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "ServicesPipeTimeout");
                        await ProcessHelper.RunAsync("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\Maps\\MapsUpdateTask\" /Enable", 15_000);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\Windows.SystemToast.StartupApp", "Enabled", 1, log);
                        foreach (string ext in photoExts)
                            RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities\FileAssociations", ext);
                    }
                    break;
                }
                case "DisableBitlockerAuto":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\BitLocker", "PreventDeviceEncryption", 1, log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\BitLocker", "PreventDeviceEncryption");
                    break;

                case "DisableDeliveryOpt":
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, log);
                        RegistryHelper.SetDword(@"HKEY_USERS\S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode", 0);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");
                        RegistryHelper.SetDword(@"HKEY_USERS\S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode", 1);
                    }
                    break;

                case "PreventAutoReboot":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers");
                    break;

                case "FixMpoOverlayMinFps":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm", "OverlayMinFPS", 0, log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayMinFPS");
                    break;

                case "HideSettingsHomePage":
                    if (apply) RegistryHelper.SetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "SettingsPageVisibility", "hide:home", log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "SettingsPageVisibility");
                    break;

                case "DisableDriverUpdatesWU":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate");
                    break;

                case "DisableTelemetryOptional":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, log);
                    else RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
                    break;
            }

            log?.Invoke($"[تم] {(apply ? "تطبيق" : "تراجع عن")} التعديل: {id}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[تنبيه] فشل {id}: {ex.Message}");
            return false;
        }
    }

    public static async Task RestartExplorerAsync(Action<string>? log)
    {
        log?.Invoke("جارٍ إعادة تشغيل مستكشف ويندوز (Explorer) لتفعيل التغييرات فوراً...");
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); } catch { }
        }
        await Task.Delay(1000);
        if (Process.GetProcessesByName("explorer").Length == 0)
            ProcessHelper.LaunchDetached("explorer.exe");
        log?.Invoke("[تم] أُعيد تشغيل مستكشف ويندوز بنجاح.");
    }

    private static long ClearFolderSafe(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long freed = 0;
        try
        {
            foreach (var file in Directory.GetFiles(path))
            {
                try
                {
                    long len = new FileInfo(file).Length;
                    File.Delete(file);
                    freed += len;
                }
                catch { }
            }
            foreach (var dir in Directory.GetDirectories(path))
            {
                try
                {
                    long sz = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                        .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                    Directory.Delete(dir, recursive: true);
                    freed += sz;
                }
                catch { }
            }
        }
        catch { }
        return freed;
    }

    public static async Task<double> InvokeDeepCleanupAsync(
        bool cleanTempWu, bool cleanShaders, bool cleanDelivWer, bool flushDns, bool runDism, Action<string>? log, bool runSfc = false)
    {
        long total = 0;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        if (cleanTempWu)
        {
            log?.Invoke("تنظيف الملفات المؤقتة وذاكرة تنزيل تحديثات ويندوز...");
            total += ClearFolderSafe(Path.GetTempPath());
            total += ClearFolderSafe(Path.Combine(winDir, "Temp"));

            bool wuWasRunning = false;
            try
            {
                using var wu = new ServiceController("wuauserv");
                if (wu.Status == ServiceControllerStatus.Running)
                {
                    wuWasRunning = true;
                    wu.Stop();
                    try { wu.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); } catch { }
                }
            }
            catch { }

            total += ClearFolderSafe(Path.Combine(winDir, @"SoftwareDistribution\Download"));

            if (wuWasRunning)
            {
                try { using var wu = new ServiceController("wuauserv"); wu.Start(); } catch { }
            }
        }

        if (cleanShaders)
        {
            log?.Invoke("تنظيف ذاكرة DirectX / NVIDIA / AMD Shader Cache...");
            total += ClearFolderSafe(Path.Combine(localApp, "D3DSCache"));
            total += ClearFolderSafe(Path.Combine(localApp, @"NVIDIA\DXCache"));
            total += ClearFolderSafe(Path.Combine(localApp, @"NVIDIA\GLCache"));
            total += ClearFolderSafe(Path.Combine(localApp, @"AMD\DxCache"));
        }

        if (cleanDelivWer)
        {
            log?.Invoke("تنظيف ذاكرة Delivery Optimization وتقارير الأعطال (WER)...");
            total += ClearFolderSafe(Path.Combine(winDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"));
            total += ClearFolderSafe(Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"));
            total += ClearFolderSafe(Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue"));
            total += ClearFolderSafe(Path.Combine(localApp, @"Microsoft\Windows\WER\ReportArchive"));
        }

        if (flushDns)
        {
            log?.Invoke("مسح ذاكرة DNS (ipconfig /flushdns)...");
            await ProcessHelper.RunAsync("ipconfig.exe", "/flushdns", 15_000);
        }

        if (runDism)
        {
            log?.Invoke("تشغيل تنظيف مخلفات التحديثات WinSxS عبر DISM (آمن بدون /ResetBase)...");
            var r = await ProcessHelper.RunAsync("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", 300_000);
            log?.Invoke($"[تم] انتهى تنظيف WinSxS عبر DISM (رمز الانتهاء: {r.ExitCode}).");
        }

        if (runSfc)
        {
            log?.Invoke("تشغيل فحص سلامة ملفات النظام (sfc /scannow) — قد يستغرق بضع دقائق...");
            var r = await ProcessHelper.RunAsync("sfc.exe", "/scannow", 360_000);
            log?.Invoke($"[تم] اكتمل فحص سلامة ملفات النظام SFC (رمز الانتهاء: {r.ExitCode}).");
        }

        double mb = Math.Round(total / (1024.0 * 1024.0), 2);
        log?.Invoke($"[تم] اكتمل التنظيف العميق — تم تحرير {mb} MB من الملفات المؤقتة والكاش.");
        return mb;
    }

    public static string? SaveHealthComparisonReport(
        string logsDir, SystemHealthSnapshot before, SystemHealthSnapshot after, string operationTitle)
    {
        try
        {
            Directory.CreateDirectory(logsDir);
            string path = Path.Combine(logsDir, $"Report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            double ramDiffMb = Math.Round((before.UsedRamGB - after.UsedRamGB) * 1024.0, 1);
            int procDiff = before.Processes - after.Processes;
            double diskDiffGb = Math.Round(after.CFreeGB - before.CFreeGB, 2);

            string content =
                $"============================================================{Environment.NewLine}" +
                $"  Win11 Post-Format Cleaner v{App.AppVersion} — By {App.AuthorName} ({App.AuthorEmail}){Environment.NewLine}" +
                $"  تقرير مقارنة الأداء: {operationTitle}{Environment.NewLine}" +
                $"  التاريخ: {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}" +
                $"============================================================{Environment.NewLine}" +
                $"• استهلاك الرام (قبل -> بعد): {before.UsedRamGB} GB ({before.RamPercent}%) -> {after.UsedRamGB} GB ({after.RamPercent}%) | الوفر: {ramDiffMb} MB{Environment.NewLine}" +
                $"• العمليات النشطة (قبل -> بعد): {before.Processes} -> {after.Processes} | الفرق: {procDiff}{Environment.NewLine}" +
                $"• المساحة الحرة على C: (قبل -> بعد): {before.CFreeGB} GB -> {after.CFreeGB} GB | الزيادة: {diskDiffGb} GB{Environment.NewLine}" +
                $"• حالة خدمة WSAIFabricSvc: {before.WSAIFabric} -> {after.WSAIFabric}{Environment.NewLine}";

            File.WriteAllText(path, content, System.Text.Encoding.UTF8);
            return path;
        }
        catch { return null; }
    }

    public static async Task<string?> GenerateSleepStudyReportAsync(string logsDir, Action<string>? log)
    {
        string outHtml = Path.Combine(logsDir, $"SleepStudy_{DateTime.Now:yyyyMMdd_HHmmss}.html");
        log?.Invoke("جارٍ توليد تقرير السكون الحديث المحلي (powercfg /sleepstudy)...");
        var r = await ProcessHelper.RunAsync("powercfg.exe", $"/sleepstudy /output \"{outHtml}\"", 45_000);
        if (r.ExitCode == 0 && File.Exists(outHtml))
        {
            log?.Invoke($"[تم] تم حفظ التقرير المحلي في: {outHtml} (يُفتح بالمتصفح للعرض فقط بدون إنترنت).");
            ProcessHelper.LaunchDetached(outHtml);
            return outHtml;
        }
        log?.Invoke("[تنبيه] تعذّر توليد تقرير SleepStudy (قد لا يدعم الجهاز السكون الحديث S0).");
        return null;
    }

    public static async Task<string> LaunchOrInstallUniGetUiAsync(Action<string>? log)
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(pf, @"UniGetUI\UniGetUI.exe"),
            Path.Combine(localApp, @"Programs\UniGetUI\UniGetUI.exe"),
            Path.Combine(localApp, @"Microsoft\WindowsApps\UniGetUI.exe")
        };

        foreach (string exe in candidates)
        {
            if (File.Exists(exe))
            {
                log?.Invoke("[تم] تم العثور على UniGetUI — جارٍ فتحه لاستعادة حزمك (.ubundle)...");
                ProcessHelper.LaunchDetached(exe);
                return "LAUNCHED";
            }
        }

        log?.Invoke("UniGetUI غير مثبّت بعد — جارٍ تثبيت MartiCliment.UniGetUI عبر winget...");
        var r = await ProcessHelper.RunAsync("winget.exe",
            "install --id MartiCliment.UniGetUI --exact --source winget --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            240_000);

        if (r.ExitCode == 0)
        {
            log?.Invoke("[تم] تم تثبيت UniGetUI بنجاح! يمكنك فتحه الآن لاستيراد ملف .ubundle الخاص بك.");
            foreach (string exe in candidates)
            {
                if (File.Exists(exe)) { ProcessHelper.LaunchDetached(exe); break; }
            }
            return "INSTALLED";
        }
        log?.Invoke($"[تنبيه] تعذّر تثبيت UniGetUI تلقائياً (رمز: {r.ExitCode}).");
        return "FAILED";
    }
}
