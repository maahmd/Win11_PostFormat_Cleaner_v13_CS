using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public static class SystemTweaksService
{
    private static readonly Guid SubPciExpressGuid = new("501a4d13-42af-4429-9fd1-a8218c268e20");
    private static readonly Guid AspmSettingGuid = new("ee12f906-d277-404b-b6da-e5fa1a576df5");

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

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("powrprof.dll", SetLastError = false)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = false)]
    private static extern uint PowerReadACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint acValueIndex);

    [DllImport("powrprof.dll", SetLastError = false)]
    private static extern uint PowerReadDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint dcValueIndex);

    public static SystemHealthSnapshot GetSystemHealthSnapshot(bool includeDrives = true)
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
        catch { snap.WSAIFabric = L.T("غير موجودة", "Not Present"); }

        try
        {
            var cDrive = new DriveInfo("C");
            if (cDrive.IsReady) snap.CFreeGB = Math.Round(cDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 2);
        }
        catch { }

        if (includeDrives)
        {
            try { snap.Drives = HardwareTelemetryService.GetLogicalDrivesSnapshot(null); } catch { }
        }

        return snap;
    }

    public static List<SystemTweakItem> GetCatalog() => new()
    {
        // AI & Privacy
        new() { Id = "DisablePaintNotepadAI", CategoryAr = "الذكاء الاصطناعي", CategoryEn = "AI", TitleAr = "تعطيل ميزات AI في الرسام (Paint) والمفكرة (Notepad)", TitleEn = "Disable AI features in Paint & Notepad", IsDefault = true, NoteAr = "سياسة رسمية بالمسارين المزدوجين (Policies\\Microsoft\\Paint و CurrentVersion) لتعطيل Cocreator و Rewrite بالكامل", NoteEn = "Official dual-path policy removing cloud AI tools (Cocreator & Rewrite) across all Win11 builds" },
        new() { Id = "DisableAgenticAi2026", CategoryAr = "الذكاء الاصطناعي", CategoryEn = "AI", TitleAr = "قفل وكلاء AI 2026 وزر Copilot وحظر وصول التطبيقات للذكاء الاصطناعي", TitleEn = "Lock 2026 Agentic AI, Copilot Key & App AI Access", IsDefault = true, NoteAr = "يعطّل Agent Connectors و Workspaces و Remote Agents وزر Copilot الفيزيائي و Copilot Nudges ومايكروفون Copilot", NoteEn = "Disables Agent Connectors, Workspaces, Remote Agents, Copilot hardware key, Copilot Nudges & Generative/System AI access" },
        new() { Id = "DisableOfficeAiCopilot", CategoryAr = "الذكاء الاصطناعي", CategoryEn = "AI", TitleAr = "تعطيل AI و Copilot وتدريب النماذج داخل Microsoft Office", TitleEn = "Disable AI, Copilot & AI Training in Microsoft Office", IsDefault = true, NoteAr = "يوقف Copilot في Word و Excel و OneNote ويمنع تدريب AI والخدمات المتصلة (قابل للعكس 100%)", NoteEn = "Turns off Copilot in Word, Excel & OneNote and disables Office AI training & connected experiences" },
        new() { Id = "DisableSearchWebView2", CategoryAr = "الذكاء الاصطناعي", CategoryEn = "AI", TitleAr = "تعطيل عمليات WebView2 داخل بحث ويندوز (SearchHost)", TitleEn = "Disable WebView2 inside Windows Search (SearchHost)", IsDefault = true, NoteAr = "يوقف MSEdgeWebView2.exe داخل البحث لتوفير الرام (يبقي Runtime سليماً)", NoteEn = "Stops MSEdgeWebView2.exe inside Search to free RAM (keeps Runtime intact)" },
        new() { Id = "DisableInputInsights", CategoryAr = "الخصوصية", CategoryEn = "Privacy", TitleAr = "تعطيل Input Insights وتتبع الكتابة والحبر وجمع جهات الاتصال", TitleEn = "Disable Input Insights, typing/inking & contact harvesting", IsDefault = true, NoteAr = "آمن تماماً لـ Windows Insider ولا يمس بيانات التشخيص الاختيارية", NoteEn = "100% safe for Windows Insider — does not touch optional diagnostics" },
        new() { Id = "DisableSuggestionsAds", CategoryAr = "الخصوصية", CategoryEn = "Privacy", TitleAr = "تعطيل الإعلانات والتطبيقات الترويجية (مع ضمان شاشة القفل و Spotlight)", TitleEn = "Disable ads & suggested apps (guarantees Lock Screen Spotlight)", IsDefault = true, NoteAr = "يزيل إعلانات المستكشف والترحيب ويزيل NoLockScreen ويضمن ظهور خلفيات Spotlight على شاشة القفل", NoteEn = "Removes Explorer/welcome promos, clears NoLockScreen, and ensures Lock Screen Spotlight wallpapers stay ON" },
        new() { Id = "PrivacyAndUpdatesWinhance", CategoryAr = "الخصوصية والنظام", CategoryEn = "Privacy & System", TitleAr = "حزمة الخصوصية والأمان الإضافية (WER + المساعدة عن بُعد + التقييمات + تحديثات MS)", TitleEn = "Extended Privacy & Security (No WER, Remote Assist, Feedback + MS Updates)", IsDefault = true, NoteAr = "يعطّل تقارير الأعطال والمساعدة عن بُعد والتقييمات وتتبع اللغات وإشعارات الإعدادات و FamilySafety ويفعّل تحديث منتجات MS", NoteEn = "Disables WER, Remote Assistance, Feedback prompts, language tracking, Settings notifications & FamilySafety; enables MS product updates" },
        new() { Id = "DisableBingSearch", CategoryAr = "البحث", CategoryEn = "Search", TitleAr = "تعطيل بحث Bing و Cortana والبحث السحابي (مع إبقاء تمييزات البحث)", TitleEn = "Disable Bing & cloud search (keeps Search Highlights)", IsDefault = true, NoteAr = "يحصر البحث محلياً ويُبقي تمييزات البحث (Search Highlights) مفعّلة", NoteEn = "Keeps search local while preserving Search Highlights" },

        // Boot, Taskbar, Start & Explorer
        new() { Id = "DisableStartupDelay", CategoryAr = "الإقلاع", CategoryEn = "Startup", TitleAr = "إلغاء تأخير بدء التشغيل فوراً (0ms — معيار 25H2/26H2 المزدوج)", TitleEn = "Remove startup delay (0ms — dual 25H2/26H2 method)", IsDefault = true, NoteAr = "يضبط WaitForIdleState=0 و StartupDelayInMSec=0 لإقلاع فوري للبرامج", NoteEn = "Sets WaitForIdleState=0 & StartupDelayInMSec=0 for instant app startup" },
        new() { Id = "ClassicContextMenu", CategoryAr = "الواجهة", CategoryEn = "UI", TitleAr = "استعادة قائمة النقر بالزر الأيمن الكلاسيكية (معرّفي 26H2)", TitleEn = "Restore classic right-click context menu (26H2 dual GUID)", IsDefault = true, NoteAr = "يسجّل المعرّفين معاً لتجاوز تغيّر تحديث نوفمبر 2026 (KB5132061)", NoteEn = "Registers both GUIDs to handle Nov 2026 update (KB5132061)" },
        new() { Id = "TaskbarUserPrefs", CategoryAr = "شريط المهام", CategoryEn = "Taskbar", TitleAr = "تخصيص شريط المهام (يسار + صغير + End Task + LastActiveClick)", TitleEn = "Taskbar prefs (left + compact + End Task + LastActiveClick)", IsDefault = true, NoteAr = "يطابق تفضيلاتك في Winhance مع إبقاء شريط المهام ظاهراً دائماً", NoteEn = "Matches Winhance prefs while keeping the taskbar always visible" },
        new() { Id = "TaskbarStartWinhanceLayout", CategoryAr = "شريط المهام وابدأ", CategoryEn = "Taskbar & Start", TitleAr = "تخطيط شريط المهام وابدأ (عدم تجميع الأزرار + شبكة التطبيقات + إيقاف Jump Lists)", TitleEn = "Taskbar & Start Layout (Never Combine + All Apps Grid + No Jump Lists)", IsDefault = true, NoteAr = "يُظهر عناوين النوافذ على شريط المهام بدون تجميع ويعرض كل التطبيقات كشبكة ويوقف تتبع الملفات الأخيرة", NoteEn = "Never combines taskbar buttons, sets Start All Apps view to Grid, and disables recent jump-list tracking" },
        new() { Id = "StartMenuCleanKeepRecent", CategoryAr = "قائمة ابدأ", CategoryEn = "Start Menu", TitleAr = "تنظيف قائمة ابدأ (مع إبقاء «المضاف مؤخراً» ظاهراً)", TitleEn = "Clean Start menu (keeps Recently Added visible)", IsDefault = true, NoteAr = "يخفي الإعلانات والمقترحات لكنه يبقي التطبيقات الجديدة ظاهرة بسهولة", NoteEn = "Hides promos/recommendations while keeping new apps easy to find" },
        new() { Id = "ExplorerToThisPC", CategoryAr = "مستكشف الملفات", CategoryEn = "Explorer", TitleAr = "فتح المستكشف على «هذا الكمبيوتر» + الامتدادات + NumLock", TitleEn = "Open Explorer to This PC + file extensions + NumLock", IsDefault = true, NoteAr = "يفتح الأقراص مباشرة ويظهر لاحقات الملفات ويفعّل NumLock عند الإقلاع", NoteEn = "Opens drives directly, shows extensions, enables NumLock at boot" },
        new() { Id = "ExplorerPowerTweaksWinhance", CategoryAr = "مستكشف الملفات", CategoryEn = "Explorer", TitleAr = "تخصيصات المستكشف المتقدمة (الملفات المخفية + المسارات الطويلة + Win+V + netplwiz)", TitleEn = "Advanced Explorer (Hidden Files + Long Paths + Clipboard History + netplwiz)", IsDefault = true, NoteAr = "يُظهر الملفات المخفية ويفعّل المسارات الطويلة (>260 حرف) وسجل الحافظة Win+V وخيار الدخول التلقائي netplwiz", NoteEn = "Shows hidden files, enables Long Paths (>260 chars), Clipboard History (Win+V) & netplwiz auto-login option" },
        new() { Id = "DarkModeAndStartupSound", CategoryAr = "الواجهة", CategoryEn = "UI", TitleAr = "الوضع الداكن + إبقاء أيقونات سطح المكتب + إيقاف صوت الإقلاع", TitleEn = "Dark mode + keep desktop icons + mute startup sound", IsDefault = true, NoteAr = "الداكن مع إبقاء كل أيقونات سطح المكتب ظاهرة وإخفاء أيقونة Spotlight فقط", NoteEn = "Enables dark mode, keeps desktop icons, hides Spotlight icon only" },
        new() { Id = "AccentColorStartTitleBars", CategoryAr = "الواجهة", CategoryEn = "UI", TitleAr = "إظهار لون التمييز على شريط المهام وقائمة ابدأ وأشرطة العنوان", TitleEn = "Show Accent Color on Start, Taskbar & Window Title Bars", IsDefault = true, NoteAr = "يفعّل ColorPrevalence للثيم وشريط العنوان وحدود النوافذ وفق تفضيلاتك في Winhance", NoteEn = "Enables Windows accent color on Start, taskbar, title bars, and window borders" },
        new() { Id = "HideExplorerClutter", CategoryAr = "مستكشف الملفات", CategoryEn = "Explorer", TitleAr = "إخفاء «المعرض (Gallery)» و «OneDrive» من الشريط الجانبي", TitleEn = "Hide Gallery & OneDrive from Explorer sidebar", IsDefault = true, NoteAr = "تعديل على مستوى المستخدم فقط وقابل للعكس الفوري", NoteEn = "Per-user tweak only — instantly reversible" },

        // Gaming, VBS/HVCI & OLED / Auto HDR
        new() { Id = "DisableAccessibilityShortcuts", CategoryAr = "الألعاب", CategoryEn = "Gaming", TitleAr = "تعطيل اختصارات Sticky/Filter/Toggle/Mouse Keys والراوي", TitleEn = "Disable Sticky/Filter/Toggle/Mouse Keys & Narrator hotkeys", IsDefault = true, NoteAr = "يمنع النوافذ المزعجة أثناء اللعب دون لمس إعداد «تحسين دقة المؤشر»", NoteEn = "Stops accidental popups while gaming without touching mouse accel" },
        new() { Id = "VisualQualityMouseGameBar", CategoryAr = "الأداء والواجهة", CategoryEn = "Perf & UI", TitleAr = "جودة خلفية 4K/OLED (100%) + تحويم الماوس 200ms + التباين وتلميحات Game Bar", TitleEn = "Lossless 4K/OLED Wallpaper (100%) + 200ms Mouse Hover + No High Contrast / Tips", IsDefault = true, NoteAr = "يمنع ضغط الخلفية (JPEGImportQuality=100) ويسرّع تحويم الماوس لـ 200ms ويعطّل اختصار التباين وتلميحات Game Bar", NoteEn = "Disables wallpaper JPEG compression (100%), sets 200ms hover speed, and disables High Contrast hotkey & Game Bar tips" },
        new() { Id = "GamingPipelineClean", CategoryAr = "الألعاب و HDR", CategoryEn = "Gaming & HDR", TitleAr = "تعطيل GameDVR + تفعيل Auto HDR و Game Bar و Game Mode و HAGS و VRR", TitleEn = "Disable GameDVR + enable Auto HDR, Game Mode, HAGS & VRR", IsDefault = true, NoteAr = "يرقّي ألعاب SDR إلى HDR تلقائياً عند التفعيل ويبقي Win+Alt+B سليماً", NoteEn = "Upgrades SDR games to HDR and keeps Win+Alt+B Game Bar toggle" },
        new() { Id = "DisableVbsHvciForGaming", CategoryAr = "الألعاب (أداء)", CategoryEn = "Gaming Perf", TitleAr = "تعطيل VBS و HVCI و KernelShadowStacks لأقصى FPS وتوافق VMware", TitleEn = "Disable VBS, HVCI & KernelShadowStacks for max FPS/VMware", IsDefault = true, NoteAr = "يعطّلها تلقائياً بعد الفرمتة لأقصى أداء (قابل للعكس؛ يتطلب إعادة تشغيل)", NoteEn = "Boosts FPS & VMware performance (reversible; reboot required)" },
        new() { Id = "OledColorAndAutoHdr", CategoryAr = "شاشة OLED و HDR", CategoryEn = "OLED & HDR", TitleAr = "ضبط ألوان OLED و HDR (إيقاف ACM و CABC + تفعيل بث فيديو HDR)", TitleEn = "OLED & HDR tuning (disable ACM/CABC + enable HDR video)", IsDefault = true, NoteAr = "يحمي دقة X-Rite P3 ويقلب الفيديوهات لـ HDR تلقائياً دون HDR دائم للسطح", NoteEn = "Protects X-Rite P3 accuracy & enables HDR video streaming" },

        // Power, UAC, Audio, Storage & System
        new() { Id = "PowerPlanAndTimersUserPrefs", CategoryAr = "الطاقة والأزرار", CategoryEn = "Power", TitleAr = "حزمة الطاقة الكاملة (متوازن + شاشة 5/3 + الغطاء لا شيء + توفير 30%)", TitleEn = "Full power profile (Balanced + screen 5/3 + lid do nothing + 30% saver)", IsDefault = true, NoteAr = "يطابق Winhance: سكون بطارية 5 ساعات، زر الطاقة سكون، توفير الطاقة 30%", NoteEn = "Matches Winhance: screen 5/3 min, lid do nothing, power saver 30%" },
        new() { Id = "DisablePcieAspmOnAc", CategoryAr = "الطاقة والأداء", CategoryEn = "Power & Perf", TitleAr = "تعطيل توفير طاقة PCIe (ASPM = Off) على الشاحن فقط", TitleEn = "Disable PCIe Link State Power Management (ASPM = Off) on AC only", IsDefault = true, NoteAr = "يضبط AC=0 (أقصى ثبات وأداء لـ NVMe وكرت الشاشة على الشاحن) ويبقي توفير الطاقة على البطارية", NoteEn = "Sets AC=0 (max NVMe/GPU stability when plugged in) while preserving battery power saving on DC" },
        new() { Id = "DisableModernStandbyNet", CategoryAr = "طاقة اللابتوب", CategoryEn = "Laptop Power", TitleAr = "تعطيل الشبكة في السكون الحديث (S0 Disconnected عبر powercfg)", TitleEn = "Disable network in Modern Standby (S0 Disconnected)", IsDefault = true, NoteAr = "يمنع استنزاف البطارية والحرارة أثناء السكون دون إقفال واجهة الطاقة", NoteEn = "Prevents battery drain & heat in sleep without locking power UI" },
        new() { Id = "DisableFastStartup", CategoryAr = "الإقلاع واللابتوب", CategoryEn = "Boot & Laptop", TitleAr = "تعطيل الإقلاع السريع الهجين (Fast Startup) مع إبقاء السبات", TitleEn = "Disable Fast Startup (keeps Hibernate enabled)", IsDefault = true, NoteAr = "إغلاق نظيف للنواة والتعريفات يمنع تعليق التعريفات دون إلغاء Hibernate", NoteEn = "Clean kernel shutdown prevents driver glitches while keeping Hibernate" },
        new() { Id = "SysMainManualForSsd", CategoryAr = "الأداء والقرص", CategoryEn = "SSD & Perf", TitleAr = "تحويل خدمة SysMain (Superfetch) إلى اليدوي (Manual) لأقراص NVMe SSD", TitleEn = "Set SysMain (Superfetch) Service to Manual for NVMe SSDs", IsDefault = true, NoteAr = "يخفف الكتابة العشوائية في الخلفية على أقراص NVMe SSD دون تعطيل الخدمة نهائياً", NoteEn = "Reduces unnecessary background disk writes on NVMe SSDs while keeping service available on demand" },
        new() { Id = "DisableUacPrompts", CategoryAr = "التحكم (UAC)", CategoryEn = "UAC", TitleAr = "ضبط مستوى UAC على «عدم الإعلام» (مع إبقاء EnableLUA=1 للمتجر)", TitleEn = "Set UAC to Never Notify (keeps EnableLUA=1 for Store)", IsDefault = true, NoteAr = "يزيل نوافذ تنبيه UAC تماماً دون كسر متجر مايكروسوفت وتطبيقات ويندوز", NoteEn = "Removes UAC prompts without breaking Microsoft Store apps" },
        new() { Id = "KeepCommDucking80", CategoryAr = "الصوت", CategoryEn = "Audio", TitleAr = "تثبيت خفض الصوت عند التواصل (80% افتراضياً)", TitleEn = "Keep communication audio ducking at 80%", IsDefault = true, NoteAr = "يضمن بقاء خيار خفض الأصوات الأخرى بنسبة 80% مفعّلاً بعد الفرمتة", NoteEn = "Keeps Windows reducing background audio by 80% during calls" },
        new() { Id = "WinhanceExtrasUserPrefs", CategoryAr = "تخصيصات النظام", CategoryEn = "System Extras", TitleAr = "حزمة تخصيصاتك الإضافية (Storage Sense + Photo Viewer + RemoteSigned)", TitleEn = "Winhance extras (Storage Sense + Photo Viewer + RemoteSigned)", IsDefault = true, NoteAr = "يضبط تحسّس التخزين أسبوعياً و ServicesPipeTimeout و MapsTask والإشعارات", NoteEn = "Configures weekly Storage Sense, Photo Viewer, MapsTask & PowerShell policy" },
        new() { Id = "DisableBitlockerAuto", CategoryAr = "النظام", CategoryEn = "System", TitleAr = "منع التشفير التلقائي الإجباري للأقراص عبر BitLocker", TitleEn = "Prevent automatic forced BitLocker encryption", IsDefault = true, NoteAr = "يمنع تشفير ويندوز التلقائي بعد الفرمتة (لا يفك تشفير أقراص مشفّرة)", NoteEn = "Prevents auto-encryption after clean install (does not decrypt drives)" },
        new() { Id = "DisableDeliveryOpt", CategoryAr = "تحديث ويندوز", CategoryEn = "Windows Update", TitleAr = "تعطيل مشاركة التحديثات P2P (Delivery Optimization لـ Home و Pro)", TitleEn = "Disable P2P update sharing (Delivery Optimization)", IsDefault = true, NoteAr = "يوقف رفع التحديثات بالخلفية عبر مساري Policies و S-1-5-20 معاً", NoteEn = "Stops background P2P uploads across both Home and Pro paths" },
        new() { Id = "PreventAutoReboot", CategoryAr = "تحديث ويندوز", CategoryEn = "Windows Update", TitleAr = "منع إعادة التشغيل التلقائي بعد التحديثات أثناء تسجيل الدخول", TitleEn = "Prevent auto-reboot after updates while signed in", IsDefault = true, NoteAr = "يمنع ويندوز من إغلاق عملك وإعادة التشغيل فجأة بعد التحديث", NoteEn = "Stops Windows from abruptly restarting while you are working" },

        // Optional (Unchecked by Default)
        new() { Id = "DisablePowerThrottlingOptional", CategoryAr = "اختياري (طاقة)", CategoryEn = "Optional (Power)", TitleAr = "تعطيل اختناق الطاقة (Power Throttling Off) — لأداء ثابت بالخلفية", TitleEn = "Disable Power Throttling (PowerThrottlingOff = 1)", IsDefault = false, NoteAr = "غير محدد افتراضياً للابتوب حفاظاً على عمر البطارية وحرارة الخمول؛ فعّله فقط إذا أردت تعطيل الخنق للخلفية", NoteEn = "Unchecked by default on laptops to preserve battery life; enable only if you want background tasks unthrottled" },
        new() { Id = "FixMpoOverlayMinFps", CategoryAr = "اختياري (رسوميات)", CategoryEn = "Optional (GPU)", TitleAr = "إصلاح تجمّد المتصفح و Discord الآمن (OverlayMinFPS=0 دون كسر MPO)", TitleEn = "Safe browser/Discord freeze fix (OverlayMinFPS=0)", IsDefault = false, NoteAr = "فعّله فقط عند ملاحظة وميض أو تجمّد نصف الشاشة؛ يحافظ على RTX HDR", NoteEn = "Enable only if seeing flicker/half-screen freeze; preserves RTX HDR" },
        new() { Id = "HideSettingsHomePage", CategoryAr = "اختياري (واجهة)", CategoryEn = "Optional (UI)", TitleAr = "إخفاء تبويب «الصفحة الرئيسية (Home)» من تطبيق الإعدادات", TitleEn = "Hide Home tab in Windows Settings app", IsDefault = false, NoteAr = "يفتح الإعدادات مباشرة على النظام (يُظهر شريط تدار بواسطة مؤسستك)", NoteEn = "Opens Settings straight to System (shows managed-by-org note)" },
        new() { Id = "DisableDriverUpdatesWU", CategoryAr = "اختياري (تحديثات)", CategoryEn = "Optional (Updates)", TitleAr = "إيقاف تحديثات التعريفات عبر Windows Update", TitleEn = "Block driver updates via Windows Update", IsDefault = false, NoteAr = "غير محدد افتراضياً لإبقاء تحديثات التعريفات واللوحة الأم مفعّلة دائماً", NoteEn = "Unchecked by default to keep driver & motherboard updates enabled" },
        new() { Id = "DisableTelemetryOptional", CategoryAr = "اختياري (محمي)", CategoryEn = "Optional (Guarded)", TitleAr = "تعطيل Telemetry (محمي تلقائياً على Windows Insider)", TitleEn = "Disable Telemetry (auto-guarded on Windows Insider)", IsDefault = false, NoteAr = "مقفل تلقائياً إذا كان جهازك على Windows Insider لحماية التحديثات", NoteEn = "Automatically skipped on Windows Insider to protect beta builds" }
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
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Paint", "DisableCocreator") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableCocreator") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures") == 1,

            "DisableAgenticAi2026" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAgentConnectors") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAgentWorkspaces") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessGenerativeAI") == 2 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotNudges") == 0,

            "DisableOfficeAiCopilot" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\office\16.0\common\ai\training", "optionalconnectedexperiencesenabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Office\16.0\Word\Options", "EnableCopilot") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Office\16.0\Excel\Options", "EnableCopilot") == 0,

            "DisableSearchWebView2" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FeatureManagement\Overrides\8\1694661260", "EnabledState") == 1,

            "DisableInputInsights" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Input\Settings", "InsightsEnabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Input\TIPC", "Enabled") == 0,

            "DisableSuggestionsAds" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications") == 0 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen") != 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "RotatingLockScreenEnabled") == 1,

            "PrivacyAndUpdatesWinhance" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Control Panel\International\User Profile", "HttpAcceptLanguageOptOut") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsUpdate\UX\Settings", "AllowMUUpdateService") == 1,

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

            "TaskbarStartWinhanceLayout" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarGlomLevel") == 2 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Start", "AllAppsViewMode") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackDocs") == 0,

            "StartMenuCleanKeepRecent" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations") == 0 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_AccountNotifications") == 0,

            "ExplorerToThisPC" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt") == 0,

            "ExplorerPowerTweaksWinhance" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Clipboard", "EnableClipboardHistory") == 1 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", "DevicePasswordLessBuildVersion") == 0,

            "DarkModeAndStartupSound" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") == 0 &&
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound") == 1,

            "AccentColorStartTitleBars" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "ColorPrevalence") == 1 &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "ColorPrevalence") == 1,

            "HideExplorerClutter" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree") == 0,

            "DisableAccessibilityShortcuts" =>
                RegistryHelper.GetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\StickyKeys", "Flags") is "506" or "26",

            "VisualQualityMouseGameBar" =>
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Control Panel\Desktop", "JPEGImportQuality") == 100 &&
                RegistryHelper.GetString(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseHoverTime") == "200" &&
                RegistryHelper.GetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\HighContrast", "Flags") == "4194" &&
                RegistryHelper.GetInt(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "ShowStartupPanel") == 0,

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
            "DisablePcieAspmOnAc" => await CheckPcieAspmAcOnlyOffAsync(),
            "DisableModernStandbyNet" => await CheckModernStandbyNetOffAsync(),

            "DisableFastStartup" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 0,

            "SysMainManualForSsd" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SysMain", "Start") == 3,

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

            "DisablePowerThrottlingOptional" =>
                RegistryHelper.GetInt(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff") == 1,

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

    private static async Task<(uint? Ac, uint? Dc)> TryReadPcieAspmIndexesAsync()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr schemePtr) == 0 && schemePtr != IntPtr.Zero)
            {
                try
                {
                    Guid scheme = Marshal.PtrToStructure<Guid>(schemePtr);
                    Guid sub = SubPciExpressGuid;
                    Guid setting = AspmSettingGuid;

                    uint? ac = PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out uint acVal) == 0 ? acVal : null;
                    uint? dc = PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out uint dcVal) == 0 ? dcVal : null;
                    if (ac.HasValue || dc.HasValue)
                        return (ac, dc);
                }
                finally
                {
                    LocalFree(schemePtr);
                }
            }
        }
        catch { }

        // Locale-independent fallback: last two 0xXXXXXXXX indices in powercfg /query are always AC then DC
        try
        {
            var q = await ProcessHelper.RunAsync("powercfg.exe", "/query SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5", 10_000);
            var matches = Regex.Matches(q.StdOut, @"0x([0-9a-fA-F]{8})");
            if (matches.Count >= 2)
            {
                uint acVal = Convert.ToUInt32(matches[^2].Groups[1].Value, 16);
                uint dcVal = Convert.ToUInt32(matches[^1].Groups[1].Value, 16);
                return (acVal, dcVal);
            }
        }
        catch { }

        return (null, null);
    }

    private static async Task<bool> CheckPcieAspmAcOnlyOffAsync()
    {
        var (ac, dc) = await TryReadPcieAspmIndexesAsync();
        return ac == 0 && (!dc.HasValue || dc.Value != 0);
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
                    const string pKeyOfficial = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Paint";
                    const string pKeyLegacy = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint";
                    const string nKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\WindowsNotepad";
                    string[] paintVals = { "DisableCocreator", "DisableGenerativeFill", "DisableImageCreator", "DisableGenerativeErase", "DisableRemoveBackground" };
                    if (apply)
                    {
                        foreach (var v in paintVals)
                        {
                            RegistryHelper.SetDword(pKeyOfficial, v, 1, log);
                            RegistryHelper.SetDword(pKeyLegacy, v, 1, log);
                        }
                        RegistryHelper.SetDword(nKey, "DisableAIFeatures", 1, log);
                    }
                    else
                    {
                        foreach (var v in paintVals)
                        {
                            RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Paint", v);
                            RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", v);
                        }
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures");
                    }
                    break;
                }
                case "DisableAgenticAi2026":
                {
                    const string winAi = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI";
                    const string appPriv = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
                    const string genStore = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\generativeAI";
                    const string sysStore = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\systemAIModels";
                    const string copMic1 = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\Microsoft.Copilot_8wekyb3d8bbwe";
                    const string copMic2 = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe";
                    if (apply)
                    {
                        RegistryHelper.SetDword(winAi, "DisableAgentConnectors", 1, log);
                        RegistryHelper.SetDword(winAi, "DisableAgentWorkspaces", 1, log);
                        RegistryHelper.SetDword(winAi, "DisableRemoteAgentConnectors", 1, log);
                        RegistryHelper.SetString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CopilotKey", "SetCopilotHardwareKey", "", log);
                        RegistryHelper.SetString(genStore, "Value", "Deny", log);
                        RegistryHelper.SetDword(appPriv, "LetAppsAccessGenerativeAI", 2, log);
                        RegistryHelper.SetString(sysStore, "Value", "Deny", log);
                        RegistryHelper.SetDword(sysStore, "RecordUsageData", 0, log);
                        RegistryHelper.SetDword(appPriv, "LetAppsAccessSystemAIModels", 2, log);
                        RegistryHelper.SetString(copMic1, "Value", "Deny", log);
                        RegistryHelper.SetString(copMic2, "Value", "Deny", log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotNudges", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAgentConnectors");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAgentWorkspaces");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableRemoteAgentConnectors");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CopilotKey", "SetCopilotHardwareKey");
                        RegistryHelper.SetString(genStore, "Value", "Allow", log);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessGenerativeAI");
                        RegistryHelper.SetString(sysStore, "Value", "Allow", log);
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\systemAIModels", "RecordUsageData");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessSystemAIModels");
                        RegistryHelper.SetString(copMic1, "Value", "Allow", log);
                        RegistryHelper.SetString(copMic2, "Value", "Allow", log);
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotNudges");
                    }
                    break;
                }
                case "DisableOfficeAiCopilot":
                {
                    const string aiTrain = @"HKEY_CURRENT_USER\Software\Policies\Microsoft\office\16.0\common\ai\training";
                    const string aiRoot = @"HKEY_CURRENT_USER\Software\Policies\Microsoft\office\16.0\common\ai";
                    const string priv = @"HKEY_CURRENT_USER\Software\Policies\Microsoft\office\16.0\common\privacy";
                    const string wordOpt = @"HKEY_CURRENT_USER\Software\Microsoft\Office\16.0\Word\Options";
                    const string excelOpt = @"HKEY_CURRENT_USER\Software\Microsoft\Office\16.0\Excel\Options";
                    const string oneNoteOpt = @"HKEY_CURRENT_USER\Software\Microsoft\Office\16.0\OneNote\Options\Other";
                    if (apply)
                    {
                        RegistryHelper.SetDword(aiTrain, "optionalconnectedexperiencesenabled", 0, log);
                        RegistryHelper.SetDword(aiRoot, "contentsafetyserviceenabled", 0, log);
                        RegistryHelper.SetDword(priv, "controllerconnectedservicesenabled", 2, log);
                        RegistryHelper.SetDword(priv, "usercontentdisabled", 2, log);
                        RegistryHelper.SetDword(wordOpt, "EnableCopilot", 0, log);
                        RegistryHelper.SetDword(excelOpt, "EnableCopilot", 0, log);
                        RegistryHelper.SetDword(oneNoteOpt, "EnableCopilot", 0, log);
                        RegistryHelper.SetDword(oneNoteOpt, "EnableCopilotNotebooks", 0, log);
                        RegistryHelper.SetDword(oneNoteOpt, "EnableCopilotSkittle", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common\ai\training", "optionalconnectedexperiencesenabled");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common\ai", "contentsafetyserviceenabled");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common\privacy", "controllerconnectedservicesenabled");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common\privacy", "usercontentdisabled");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Office\16.0\Word\Options", "EnableCopilot");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Office\16.0\Excel\Options", "EnableCopilot");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Office\16.0\OneNote\Options\Other", "EnableCopilot");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Office\16.0\OneNote\Options\Other", "EnableCopilotNotebooks");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Office\16.0\OneNote\Options\Other", "EnableCopilotSkittle");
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
                    // Guarantees Lock Screen + Windows Spotlight background stay ON (clears NoLockScreen & restores Spotlight subscription)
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
                        // Ensure Lock Screen + Windows Spotlight wallpapers are enabled and never blocked
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen");
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "DisableLockWorkstation", 0, log);
                        RegistryHelper.SetDword(cdm, "RotatingLockScreenEnabled", 1, log);
                        RegistryHelper.SetDword(cdm, "SubscribedContent-338387Enabled", 1, log);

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
                case "PrivacyAndUpdatesWinhance":
                {
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\SystemSettings\AccountNotifications", "EnableAccountNotifications", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsUpdate\UX\Settings", "AllowMUUpdateService", 1, log);
                        await ProcessHelper.RunAsync("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\Shell\\FamilySafetyMonitor\" /Disable", 15_000);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled");
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 1, log);
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications");
                        RegistryHelper.DeleteValue(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SystemSettings\AccountNotifications", "EnableAccountNotifications");
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut");
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsUpdate\UX\Settings", "AllowMUUpdateService", 0, log);
                        await ProcessHelper.RunAsync("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\Shell\\FamilySafetyMonitor\" /Enable", 15_000);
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
                case "TaskbarStartWinhanceLayout":
                {
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    const string startKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Start";
                    if (apply)
                    {
                        RegistryHelper.SetDword(adv, "TaskbarGlomLevel", 2, log);
                        RegistryHelper.SetDword(adv, "IconSizePreference", 1, log);
                        RegistryHelper.SetDword(startKey, "AllAppsViewMode", 1, log);
                        RegistryHelper.SetDword(adv, "Start_TrackDocs", 0, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(adv, "TaskbarGlomLevel", 0, log);
                        RegistryHelper.SetDword(adv, "IconSizePreference", 2, log);
                        RegistryHelper.SetDword(startKey, "AllAppsViewMode", 0, log);
                        RegistryHelper.SetDword(adv, "Start_TrackDocs", 1, log);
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
                case "ExplorerPowerTweaksWinhance":
                {
                    const string adv = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                    if (apply)
                    {
                        RegistryHelper.SetDword(adv, "Hidden", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Clipboard", "EnableClipboardHistory", 1, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", "DevicePasswordLessBuildVersion", 0, log);
                    }
                    else
                    {
                        RegistryHelper.SetDword(adv, "Hidden", 2, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Clipboard", "EnableClipboardHistory", 0, log);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", "DevicePasswordLessBuildVersion", 2, log);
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
                case "AccentColorStartTitleBars":
                {
                    int val = apply ? 1 : 0;
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "ColorPrevalence", val, log);
                    RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "ColorPrevalence", val, log);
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
                case "VisualQualityMouseGameBar":
                {
                    if (apply)
                    {
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Control Panel\Desktop", "JPEGImportQuality", 100, log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseHoverTime", "200", log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\HighContrast", "Flags", "4194", log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "ShowStartupPanel", 0, log);
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, log);
                    }
                    else
                    {
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Control Panel\Desktop", "JPEGImportQuality");
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseHoverTime", "400", log);
                        RegistryHelper.SetString(@"HKEY_CURRENT_USER\Control Panel\Accessibility\HighContrast", "Flags", "126", log);
                        RegistryHelper.DeleteValue(Registry.CurrentUser, @"Software\Microsoft\GameBar", "ShowStartupPanel");
                        RegistryHelper.SetDword(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 1, log);
                    }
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
                case "DisablePcieAspmOnAc":
                {
                    if (apply)
                    {
                        await ProcessHelper.RunAsync("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0", 15_000);
                        // Preserve battery (DC) power savings; if an older build had forced DC=0, restore Windows default (2 = Maximum power savings)
                        var (_, dc) = await TryReadPcieAspmIndexesAsync();
                        if (dc == 0)
                        {
                            await ProcessHelper.RunAsync("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 2", 15_000);
                            dc = 2;
                        }
                        await ProcessHelper.RunAsync("powercfg.exe", "/setactive SCHEME_CURRENT", 15_000);
                        log?.Invoke(L.T(
                            $"[تم] تم تعطيل PCIe ASPM على الشاحن فقط (AC=0 Off)، مع الحفاظ على توفير الطاقة للبطارية (DC={dc?.ToString() ?? "افتراضي"}).",
                            $"[OK] Disabled PCIe ASPM on AC power only (AC=0 Off), keeping battery power savings on DC (DC={dc?.ToString() ?? "default"})."));
                    }
                    else
                    {
                        // Restore Windows 11 Balanced defaults: AC=1 (Moderate), DC=2 (Maximum power savings)
                        await ProcessHelper.RunAsync("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 1", 15_000);
                        await ProcessHelper.RunAsync("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 2", 15_000);
                        await ProcessHelper.RunAsync("powercfg.exe", "/setactive SCHEME_CURRENT", 15_000);
                        log?.Invoke(L.T(
                            "[تم] تمت استعادة إعدادات PCIe ASPM الافتراضية لويندوز (الشاحن AC=1 متوسط، البطارية DC=2 أقصى توفير).",
                            "[OK] Restored Windows Balanced PCIe ASPM defaults (AC=1 Moderate, DC=2 Maximum power savings)."));
                    }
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

                case "SysMainManualForSsd":
                {
                    if (apply)
                    {
                        await ProcessHelper.RunAsync("sc.exe", "config SysMain start= demand", 15_000);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SysMain", "Start", 3, log);
                        try
                        {
                            using var sc = new ServiceController("SysMain");
                            if (sc.Status == ServiceControllerStatus.Running)
                            {
                                sc.Stop();
                                try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); } catch { }
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        await ProcessHelper.RunAsync("sc.exe", "config SysMain start= auto", 15_000);
                        RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SysMain", "Start", 2, log);
                        try
                        {
                            using var sc = new ServiceController("SysMain");
                            if (sc.Status == ServiceControllerStatus.Stopped)
                                sc.Start();
                        }
                        catch { }
                    }
                    break;
                }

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

                case "DisablePowerThrottlingOptional":
                    if (apply) RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, log);
                    else RegistryHelper.SetDword(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 0, log);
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

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("============================================================");
            sb.AppendLine($"  Win11 Post-Format Cleaner v{App.AppVersion} — By {App.AuthorName} ({App.AuthorEmail})");
            sb.AppendLine($"  {L.T("تقرير مقارنة الأداء", "Health Comparison Report")}: {operationTitle}");
            sb.AppendLine($"  {L.T("التاريخ", "Date")}: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("============================================================");
            sb.AppendLine($"• {L.T("استهلاك الرام (قبل -> بعد)", "RAM Usage (Before -> After)")}: {before.UsedRamGB} GB ({before.RamPercent}%) -> {after.UsedRamGB} GB ({after.RamPercent}%) | {L.T("الوفر", "Saved")}: {ramDiffMb} MB");
            sb.AppendLine($"• {L.T("العمليات النشطة (قبل -> بعد)", "Active Processes (Before -> After)")}: {before.Processes} -> {after.Processes} | {L.T("الفرق", "Delta")}: {procDiff}");
            sb.AppendLine($"• {L.T("المساحة الحرة على C: (قبل -> بعد)", "Free Space on C: (Before -> After)")}: {before.CFreeGB} GB -> {after.CFreeGB} GB | {L.T("الزيادة", "Gain")}: {diskDiffGb} GB");
            sb.AppendLine($"• {L.T("حالة خدمة WSAIFabricSvc", "WSAIFabricSvc State")}: {before.WSAIFabric} -> {after.WSAIFabric}");

            if (after.Drives.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"--- {L.T("المساحة التخزينية لكل قرص (قبل -> بعد)", "Per-Drive Storage Space (Before -> After)")} ---");
                var beforeMap = before.Drives.ToDictionary(d => d.DriveLetter, d => d, StringComparer.OrdinalIgnoreCase);
                foreach (var ad in after.Drives)
                {
                    if (beforeMap.TryGetValue(ad.DriveLetter, out var bd))
                    {
                        double deltaMb = Math.Round((ad.FreeGB - bd.FreeGB) * 1024.0, 1);
                        string deltaTxt = Math.Abs(deltaMb) >= 1024.0
                            ? $"{(deltaMb >= 0 ? "+" : "")}{deltaMb / 1024.0:F2} GB"
                            : $"{(deltaMb >= 0 ? "+" : "")}{deltaMb:F1} MB";
                        sb.AppendLine($"  • {ad.TitleText}: {bd.FreeGB:F2} GB -> {ad.FreeGB:F2} GB / {ad.TotalGB:F1} GB ({L.T("الفرق", "Delta")}: {deltaTxt})");
                    }
                    else
                    {
                        sb.AppendLine($"  • {ad.TitleText}: {ad.FreeGB:F2} GB / {ad.TotalGB:F1} GB");
                    }
                }
            }

            File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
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
