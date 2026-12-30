using Wpf.Ui.Controls;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public sealed class ReleaseFeatureHighlight
{
    public string Id { get; init; } = "";
    public string IntroducedInVersion { get; init; } = "13.8.0";
    /// <summary>0=Policies, 1=Tweaks, 2=Hardware, 3=Cleanup, 4=Software+AppX, 5=Drivers, 6=Backup&amp;Settings</summary>
    public int PageIndex { get; init; }
    /// <summary>Optional logical target group on the page (e.g. "hw_hero", "drives_card", "whats_new_card")</summary>
    public string TargetTag { get; init; } = "";
    /// <summary>Optional SystemTweakItem.Id when highlighting a newly added tweak inside dgTweaks</summary>
    public string? TweakId { get; init; }
    /// <summary>Optional list of SystemTweakItem.Ids highlighted together by this feature card inside dgTweaks</summary>
    public IReadOnlyList<string>? TweakIds { get; init; }
    public SymbolRegular Icon { get; init; } = SymbolRegular.Sparkle24;
    public string GlowHex { get; init; } = "#06B6D4";
    public string TitleAr { get; init; } = "";
    public string TitleEn { get; init; } = "";
    public string ShortChipAr { get; init; } = "";
    public string ShortChipEn { get; init; } = "";
    public string DescAr { get; init; } = "";
    public string DescEn { get; init; } = "";
    /// <summary>
    /// Shown once when upgrading from an older build that did not yet track LastSeenVersion (e.g. <= v13.7.0).
    /// For all future releases (v13.9.0+), version comparison automatically activates new features.
    /// </summary>
    public bool HighlightOnFreshUpgrade { get; init; }

    public string Title => L.T(TitleAr, TitleEn);
    public string ShortChip => L.T(ShortChipAr, ShortChipEn);
    public string Description => L.T(DescAr, DescEn);
    public string TabName => PageIndex switch
    {
        0 => L.T("الأقفال و Edge", "Locks & Edge"),
        1 => L.T("تعديلات النظام", "System Tweaks"),
        2 => L.T("مراقبة العتاد", "Hardware Monitor"),
        3 => L.T("التنظيف والجدولة", "Cleanup & Schedule"),
        4 => L.T("البرامج والتحديثات", "Apps & Updates"),
        5 => L.T("مدير التعريفات", "Driver Manager"),
        _ => L.T("النسخ والإعدادات", "Backup & Settings")
    };
}

/// <summary>
/// Central declarative registry of newly added app features per release.
/// Automatically powers:
///  1. Post-update glowing "What's New" banner & full modal
///  2. Glowing pulsing "✨" pills on sidebar tabs
///  3. First-visit in-tab spotlight banner + luminous glow on the exact new card/tweak
///  4. Automatic persistence in Data/settings.json after the user visits the tab once
/// </summary>
public static class ReleaseHighlightsCatalog
{
    public static IReadOnlyList<ReleaseFeatureHighlight> AllFeatures { get; } = new List<ReleaseFeatureHighlight>
    {
        new()
        {
            Id = "feat_v17_ignore_store_icons_packs",
            IntroducedInVersion = "17.0.0",
            PageIndex = 4,
            TargetTag = "software_manager_hero",
            Icon = SymbolRegular.AppsAddIn24,
            GlowHex = "#3B82F6",
            TitleAr = "WinMax v17.0.0: تجاهل التحديثات (مرة/دائم) + بحث متجر Microsoft (Intel APO) + أيقونات البرامج + 96 برنامج مجاني",
            TitleEn = "WinMax v17.0.0: Ignore Updates (Once/Always) + MS Store Search (Intel APO) + App Icons + 96 Free Apps",
            ShortChipAr = "🚫 تجاهل + متجر + أيقونات",
            ShortChipEn = "🚫 Ignore + Store + Icons",
            DescAr = "تجاهل أي تحديث برنامج أو تعريف هذه المرة فقط أو دائماً، بحث وتثبيت تطبيقات متجر Microsoft المخفية (مثل Intel Application Optimization)، أيقونة كل تطبيق بجانب اسمه، إصلاح اكتشاف تحديثات WinGet المقتطعة، و96 برنامجاً مجانياً وموثوقاً في باقات ما بعد الفرمتة.",
            DescEn = "Ignore any app or driver update once or permanently, search & install hidden OEM Microsoft Store apps (like Intel Application Optimization), real app icons next to every name, fixed WinGet truncated update detection, and 96 verified free starter pack apps.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_v17_toasts_battery_declutter",
            IntroducedInVersion = "17.0.0",
            PageIndex = 5,
            TargetTag = "drivers_hero",
            Icon = SymbolRegular.Alert24,
            GlowHex = "#10B981",
            TitleAr = "إشعارات تحديثات قابلة للنقر بالخلفية + عمر البطارية بالدورات + واجهة مبسّطة بالكامل",
            TitleEn = "Clickable Background Update Toasts + Battery Cycle Lifespan + Streamlined UI",
            ShortChipAr = "🔔 إشعارات + واجهة مبسّطة",
            ShortChipEn = "🔔 Toasts + Clean UI",
            DescAr = "إشعارات ويندوز باسم WinMax تفتح مباشرةً تبويب التحديثات أو التعريفات حتى عند إغلاق البرنامج، عرض عدد التحديثات الجديدة في التبويب، عمر البطارية المتبقي في الشريط الجانبي، دمج السجل والإعدادات، وإزالة كل العناصر والتكرارات غير الضرورية.",
            DescEn = "Branded WinMax clickable toast notifications opening Updates or Drivers even while closed, live update counts on tab headers, battery cycle lifespan in the sidebar, merged log bar, and full UI decluttering.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_multisource_drivers_bios_16_0",
            IntroducedInVersion = "16.0.0",
            PageIndex = 5,
            TargetTag = "drivers_hero",
            Icon = SymbolRegular.PlugConnected24,
            GlowHex = "#06B6D4",
            TitleAr = "محرّك تعريفات وBIOS متعدد المصادر بالتوازي + فصل التحديثات الجديدة عن كتالوج OEM",
            TitleEn = "Parallel Multi-Source Driver & BIOS Engine + Separated New Updates vs OEM Catalog",
            ShortChipAr = "💻 تعريفات وBIOS متعددة المصادر",
            ShortChipEn = "💻 Multi-Source Drivers & BIOS",
            DescAr = "يفحص WUA وLenovo PC Support API v4 وVantage XML وNVIDIA WHQL الحي وMicrosoft Catalog بالتوازي، يكتشف أحدث BIOS (مثل QNCN41WW)، ويستبعد المثبّت أو الأقدم مع زر الموقع الرسمي لتحديث BIOS براحتك.",
            DescEn = "Scans WUA, Lenovo PC Support API v4, Vantage XML, live NVIDIA WHQL & Microsoft Catalog in parallel, catches newer BIOS (e.g. QNCN41WW), filters out older/installed items, and adds an Official Website link.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_winget_fix_appx_sort_16_0",
            IntroducedInVersion = "16.0.0",
            PageIndex = 4,
            TargetTag = "software_manager_hero",
            Icon = SymbolRegular.AppsAddIn24,
            GlowHex = "#3B82F6",
            TitleAr = "إصلاح WinGet وApp Installer + دمج ماسح AppX + تواريخ التثبيت والفرز الموحّد",
            TitleEn = "WinGet/App Installer Fix + Merged AppX Sub-Tab + Install Dates & Global Sorting",
            ShortChipAr = "📦 إصلاح WinGet والفرز الموحّد",
            ShortChipEn = "📦 WinGet Fix & Global Sort",
            DescAr = "إصلاح انهيار Dictionary المكرّر، محلّل WinGet الجديد متعدد الجداول، دمج ماسح AppX داخل البرامج مع قائمة «أدوات إضافية ▾»، وعرض تواريخ التثبيت (الأحدث أولاً) وقوائم الفرز في كل جداول البرنامج الـ 10.",
            DescEn = "Fixes duplicate dictionary key crash, upgrades WinGet multi-table parser, merges AppX Scanner inside Apps with 'More Tools ▾', adds install dates (newest-first), and adds sorting across all 10 tables.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_standalone_hw_3tab_settings_16_0",
            IntroducedInVersion = "16.0.0",
            PageIndex = 2,
            TargetTag = "hw_hero",
            Icon = SymbolRegular.Gauge24,
            GlowHex = "#10B981",
            TitleAr = "صفحة مستقلة لمراقبة العتاد + مركز نسخ وإعدادات منظّم في 3 تبويبات",
            TitleEn = "Standalone Hardware Monitor Page + Decluttered 3-Tab Backup & Settings Hub",
            ShortChipAr = "🌡️ صفحة مراقبة العتاد المستقلة",
            ShortChipEn = "🌡️ Standalone Hardware Page",
            DescAr = "فصل مراقبة العتاد وشاشة FPS في صفحة مستقلة، وإعادة تنظيم مركز النسخ الاحتياطي والإعدادات إلى 3 تبويبات واضحة مع Expanders قابلة للطيّ، وحذف البطاقة المكرّرة، وإزالة الأشرطة الداخلية المقصوصة.",
            DescEn = "Splits Hardware Monitor & FPS HUD into its own sidebar page, reorganizes Backup & Settings into 3 clean tabs with collapsible Expanders, removes duplicate cards, and fixes inner scrollbar clipping.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_periodic_autocheck_16_0",
            IntroducedInVersion = "16.0.0",
            PageIndex = 6,
            TargetTag = "cloud_backup_card",
            Icon = SymbolRegular.Alert24,
            GlowHex = "#8B5CF6",
            TitleAr = "الفحص الدوري التلقائي للبرامج والتعريفات مع إشعارات ويندوز (Toast)",
            TitleEn = "Configurable Periodic Auto-Check for Software & Drivers with Windows Toast Alerts",
            ShortChipAr = "🔔 الفحص الدوري وإشعارات ويندوز",
            ShortChipEn = "🔔 Periodic Auto-Check & Toast",
            DescAr = "حدّد مدة الفحص الدوري بشكل مستقل للبرامج والتعريفات (يدوي، عند الفتح، 6س، 12س، يومي، أسبوعي...) مع خيار إشعارات ويندوز ومهمة خلفية خفيفة تتخطّى الفحص تلقائياً أثناء الألعاب.",
            DescEn = "Configure independent intervals for Software and Driver/BIOS checks (manual, on launch, 6h, 12h, daily, weekly...) with optional Windows Toast notifications and a game-aware background task.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_winmax_rebrand_15_0",
            IntroducedInVersion = "15.0.0",
            PageIndex = 6,
            TargetTag = "whats_new_card",
            Icon = SymbolRegular.Rocket24,
            GlowHex = "#3B82F6",
            TitleAr = "الهوية الجديدة: WinMax (ترقية سلسة من الإصدارات السابقة بدون فقدان أي إعدادات)",
            TitleEn = "New Identity: WinMax (Seamless In-Place Upgrade Preserving All Settings & Backups)",
            ShortChipAr = "🚀 الاسم الجديد: WinMax",
            ShortChipEn = "🚀 Rebranded: WinMax",
            DescAr = "تحوّل التطبيق رسمياً إلى WinMax — منظومة ويندوز 11 الشاملة للأداء والتحكم والمراقبة، مع ملفات إصدار واضحة (WinMax_Setup_v15.0.0.exe و WinMax_Portable_v15.0.0.exe) وترقية سلسة 100% تحفظ كل إعداداتك ومهامك المجدولة ونسخك.",
            DescEn = "Officially rebranded to WinMax — the all-in-one Windows 11 performance, control & monitoring suite, with versioned artifacts (WinMax_Setup_v15.0.0.exe & WinMax_Portable_v15.0.0.exe) and seamless in-place upgrade.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_per_device_cloud_backup_15_0",
            IntroducedInVersion = "15.0.0",
            PageIndex = 6,
            TargetTag = "cloud_backup_card",
            Icon = SymbolRegular.CloudArrowDown24,
            GlowHex = "#8B5CF6",
            TitleAr = "عزل كامل للنسخ الاحتياطية لكل جهاز على حدة داخل نفس الحساب السحابي",
            TitleEn = "Full Per-Device Isolated Cloud & Local Backups on the Same Account",
            ShortChipAr = "🖥️ عزل النسخ لكل جهاز",
            ShortChipEn = "🖥️ Per-PC Backup Isolation",
            DescAr = "لكل جهاز الآن مجلد فرعي مستقل على Google Drive والمجلد المحلي + ملفات وفهرس معزول على GitHub Gist، مع حد احتفاظ مستقل لكل جهاز (لا تحذف نسخ جهازٍ نسخَ جهازٍ آخر أبداً) وفلتر لاختيار الجهاز داخل معالج الاستعادة.",
            DescEn = "Every PC gets its own isolated subfolder on Google Drive and local mirrors plus per-PC latest files & rotation on GitHub Private Gist, with a Device Filter dropdown and current-PC auto-selection in the Restore Wizard.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_hud_global_hotkey_15_0",
            IntroducedInVersion = "15.0.0",
            PageIndex = 2,
            TargetTag = "hud_hotkey_card",
            Icon = SymbolRegular.Keyboard24,
            GlowHex = "#06B6D4",
            TitleAr = "اختصار كيبورد مخصص (Global Hotkey) لإظهار/إخفاء شاشة مراقبة FPS من أي مكان",
            TitleEn = "Customizable Global Hotkey to Show/Hide the FPS Monitor HUD Anywhere",
            ShortChipAr = "⌨️ اختصار FPS مخصص",
            ShortChipEn = "⌨️ Custom FPS Hotkey",
            DescAr = "اختر الاختصار الذي يناسبك (الافتراضي Ctrl + Alt + F) لإظهار أو إخفاء شاشة مراقبة FPS والحرارة فوراً بضغطة واحدة حتى وأنت داخل الألعاب، مع حفظ تلقائي وإمكانية التفعيل أو التعطيل.",
            DescEn = "Record any custom system-wide shortcut (default Ctrl + Alt + F) to instantly show or hide the FPS & Thermal Monitor HUD from anywhere in Windows, including while gaming.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_responsive_dpi_window_15_0",
            IntroducedInVersion = "15.0.0",
            PageIndex = 2,
            TargetTag = "hud_hotkey_card",
            Icon = SymbolRegular.FullScreenMaximize24,
            GlowHex = "#10B981",
            TitleAr = "ملاءمة ذكية تلقائية لحجم الشاشة والـ DPI (إصلاح قصّ الأزرار على 1366×768 و125%/150%)",
            TitleEn = "Smart DPI-Aware Responsive Window & Dialog Bounds (Fixes Small Laptop Clipping)",
            ShortChipAr = "📐 ملاءمة الشاشات والـ DPI",
            ShortChipEn = "📐 Smart DPI Window Sizing",
            DescAr = "تضبط WinMax نفسها وكل النوافذ المنبثقة تلقائياً داخل مساحة الشاشة الفعلية (WorkArea) دون خروج شريط العنوان أو أي زر للأعلى، مع تكبير تلقائي على الشاشات الصغيرة وحفظ حجم وموضع النافذة.",
            DescEn = "Automatically clamps WinMax and every dialog inside the active monitor's DPI-scaled WorkArea so title bars and buttons never clip on 1366×768 or 125%/150% scaled laptops, persisting your window bounds.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_lenovo_vantage_fans_14_2",
            IntroducedInVersion = "14.2.0",
            PageIndex = 5,
            TargetTag = "drivers_oem_card",
            Icon = SymbolRegular.Toolbox24,
            GlowHex = "#06B6D4",
            TitleAr = "كتالوج Lenovo Vantage الرسمي + قراءة مراوح اللابتوب (Lenovo Legion / ASUS) عبر WMI",
            TitleEn = "Official Lenovo Vantage OEM Catalog + Laptop WMI Fan Telemetry (Lenovo Legion / ASUS)",
            ShortChipAr = "💻 Lenovo Vantage والمراوح",
            ShortChipEn = "💻 Lenovo Vantage & Fans",
            DescAr = "يكتشف رمز MTM للابتوب Lenovo ويجلب تحديثات Lenovo Vantage / PC Support الرسمية مع تحقق SHA-256 والتوقيع الرقمي وحماية BIOS، ويقرأ سرعة مراوح المعالج وكرت الشاشة مباشرةً من WMI EC حتى في وضع السكون (0 RPM).",
            DescEn = "Detects Lenovo MTM codes to fetch official Vantage / PC Support driver packages with SHA-256 & Authenticode verification and BIOS safeguards, plus direct WMI EC fan RPM reads (including 0 RPM quiet mode) for Lenovo Legion & ASUS.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_context_menus_concurrent_14_2",
            IntroducedInVersion = "14.2.0",
            PageIndex = 4,
            TargetTag = "software_manager_hero",
            Icon = SymbolRegular.CursorHover24,
            GlowHex = "#3B82F6",
            TitleAr = "قوائم زر الماوس الأيمن الشاملة + الفحص المتوازي لعدة تبويبات معاً",
            TitleEn = "Global Right-Click Context Menus + Concurrent Multi-Tab Scanning",
            ShortChipAr = "🖱️ زر اليمين + فحص متوازي",
            ShortChipEn = "🖱️ Context Menus + Parallel",
            DescAr = "انقر بزر الماوس الأيمن على أي سطر في جميع جداول البرنامج الـ 9 لتنفيذ أوامر فورية (تحديث، إزالة عميقة، بحث Catalog بمعرّف القطعة، نسخ المعرّف...)، وافحص البرامج والتعريفات والتعديلات بالتوازي في نفس اللحظة دون تجميد.",
            DescEn = "Right-click any row across all 9 DataGrids for instant single-item actions (update, deep uninstall, Catalog HWID search, copy ID, etc.), and run Apps, Drivers, Catalog & Drift scans concurrently without blocking other tabs.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_resizable_splitters_14_2",
            IntroducedInVersion = "14.2.0",
            PageIndex = 0,
            TargetTag = "drift_header",
            Icon = SymbolRegular.PanelLeftExpand24,
            GlowHex = "#8B5CF6",
            TitleAr = "مقابض سحب مرنة لتغيير أحجام جميع القوائم والصناديق مع حفظ تلقائي",
            TitleEn = "Resizable Splitters Across All Panels & Lists with Auto-Save",
            ShortChipAr = "↕️ تحكم مرن بالأحجام",
            ShortChipEn = "↕️ Resizable Panels",
            DescAr = "اسحب الفواصل بين الشريط الجانبي والصفحات وسجل العمليات وداخل كل تبويب (كاشف التراجع، التطبيقات، التعديلات، العتاد، البرامج، والتعريفات) لتوسيع أي قائمة كما تحب، مع حفظ المقاسات تلقائياً وزر استعادة المقاسات الافتراضية.",
            DescEn = "Drag splitters on the sidebar, log drawer, and inside every page (Drift, Apps, Tweaks, Hardware, Software, Drivers) to resize lists freely — persisted automatically with a 1-click Reset Layout button.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_ram_detailed_report_14_2",
            IntroducedInVersion = "14.2.0",
            PageIndex = 3,
            TargetTag = "ram_booster_card",
            Icon = SymbolRegular.Ram20,
            GlowHex = "#10B981",
            TitleAr = "تقرير تحرير الرام التفصيلي + فتح شاشة مراقبة FPS من بطاقة الشريط الجانبي مباشرةً",
            TitleEn = "Detailed RAM Cleanup Report + Clickable Sidebar Health Card for FPS HUD",
            ShortChipAr = "⚡ تقرير الرام + شاشة FPS",
            ShortChipEn = "⚡ RAM Report + FPS Card",
            DescAr = "يعرض بعد كل تحرير رام نافذة تفصيلية توضّح ما تم تحريره لكل برنامج (قبل ← بعد) والذاكرة المحرّرة من Standby وعدد البرامج المغلقة قسرياً (0 دائماً!) والتطبيقات المحمية — مع تحويل بطاقة «مراقبة النظام الحية» الجانبية إلى زر مباشر لفتح شاشة مراقبة FPS.",
            DescEn = "Displays a full breakdown dialog after every RAM boost (per-process before → after MB freed, Standby estimate, 0 force-closed apps, protected apps), and turns the sidebar Live System Telemetry card into a 1-click FPS HUD toggle.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_safe_driver_manager_14_1",
            IntroducedInVersion = "14.1.0",
            PageIndex = 5,
            TargetTag = "drivers_hero",
            Icon = SymbolRegular.PlugConnected24,
            GlowHex = "#06B6D4",
            TitleAr = "مدير التعريفات الآمن (Windows Update الرسمي + Microsoft Update Catalog مع تحقق WHQL رقمي إلزامي)",
            TitleEn = "Safe Driver Manager (Official Windows Update + Microsoft Catalog with Mandatory WHQL Check)",
            ShortChipAr = "🔌 مدير التعريفات الآمن",
            ShortChipEn = "🔌 Safe Driver Manager",
            DescAr = "فحص وتثبيت التعريفات الرسمية والاختيارية من Windows Update وMicrosoft Update Catalog مباشرةً مع إنشاء نقطة استعادة تلقائية وفحص توقيع WHQL (.cat) الإلزامي قبل أي تثبيت.",
            DescEn = "Scan and install official & optional Windows Update and Microsoft Update Catalog drivers with automatic Restore Points and mandatory WHQL (.cat) Authenticode verification.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_gpu_oem_sdio_hub_14_1",
            IntroducedInVersion = "14.1.0",
            PageIndex = 5,
            TargetTag = "drivers_oem_card",
            Icon = SymbolRegular.Toolbox24,
            GlowHex = "#3B82F6",
            TitleAr = "مركز GPU/OEM/الشيبست الذكي + فحص NVIDIA WHQL الحي + جسر NVCleanstall وSDIO النظيف (اختياري)",
            TitleEn = "Smart GPU/OEM/Chipset Hub + Live NVIDIA WHQL Check + Optional NVCleanstall & Clean SDIO Bridge",
            ShortChipAr = "🎮 مركز GPU/OEM وSDIO",
            ShortChipEn = "🎮 GPU/OEM & SDIO Hub",
            DescAr = "يكتشف جهازك ولوحتك وكروت الشاشة ويعرض روابط الدعم الرسمية، يفحص أحدث تعريف NVIDIA WHQL لحظياً، ويوفّر تشغيل اختياري لـ NVCleanstall وSnappy Driver Installer Origin المفتوح المصدر.",
            DescEn = "Auto-detects your PC, board, and GPUs with official support links, checks the latest NVIDIA WHQL release live, and offers optional launchers for NVCleanstall & open-source SDIO.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_driver_backup_store_14_1",
            IntroducedInVersion = "14.1.0",
            PageIndex = 5,
            TargetTag = "drivers_backup_card",
            Icon = SymbolRegular.Save16,
            GlowHex = "#10B981",
            TitleAr = "نسخ احتياطي واستعادة لكل التعريفات بدون إنترنت + تنظيف DriverStore الآمن",
            TitleEn = "1-Click Offline Driver Backup/Restore + Safe DriverStore Cleanup",
            ShortChipAr = "💾 نسخ التعريفات وDriverStore",
            ShortChipEn = "💾 Driver Backup & Store",
            DescAr = "احفظ كل تعريفات النظام في مجلد أو فلاشة USB لاستعادتها بضغطة بعد الفرمتة بدون إنترنت، ونظّف النسخ القديمة المكررة في DriverStore مع حماية المستخدم وآخر نسختين دائماً.",
            DescEn = "Export all system drivers to a folder or USB for offline post-format restore, and safely prune 3rd+ unused older DriverStore packages while protecting in-use & top 2 versions.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_segmented_updater_14_1",
            IntroducedInVersion = "14.1.0",
            PageIndex = 6,
            TargetTag = "whats_new_card",
            Icon = SymbolRegular.Rocket24,
            GlowHex = "#8B5CF6",
            TitleAr = "محرّك تحديثات مجزّأ وسريع (4× HTTP/1.1 Range على طريقة IDM) مع استكمال تلقائي لا ينقطع",
            TitleEn = "4-Segment Parallel Fast Resumable Updater (IDM-Style HTTP/1.1 Range)",
            ShortChipAr = "🚀 تحديث مجزّأ 4× سريع",
            ShortChipEn = "🚀 4× Segmented Fast Updater",
            DescAr = "يُحمّل التحديثات بـ 4 أجزاء متوازية لتسريع التنزيل على الخطوط البطيئة أو المتذبذبة، مع حفظ كل جزء لحظياً وإعادة اتصال لا نهائية مستقلة لكل جزء وتحقق SHA-256 قبل التثبيت.",
            DescEn = "Downloads app updates across 4 parallel HTTP/1.1 Range segments for faster, rock-solid downloads on slow connections — with independent infinite per-segment resume and SHA-256 checks.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_software_manager_14_0",
            IntroducedInVersion = "14.0.0",
            PageIndex = 4,
            TargetTag = "software_manager_hero",
            Icon = SymbolRegular.AppsAddIn24,
            GlowHex = "#3B82F6",
            TitleAr = "مدير البرامج والتحديثات المدمج (بديل UniGetUI عبر WinGet + Microsoft Store + .ubundle)",
            TitleEn = "Built-in Apps & Updates Manager (UniGetUI Replacement: WinGet + Store + .ubundle)",
            ShortChipAr = "📦 مدير البرامج والتحديثات",
            ShortChipEn = "📦 Apps & Updates Manager",
            DescAr = "تحديث كل برامجك بضغطة مع عدّاد تحديثات تلقائي، بحث وتثبيت جديد، باقات ما بعد الفرمتة، Pin/Ignore، استيراد وتصدير ملفات UniGetUI .ubundle، جدولة التحديثات، كشف البرامج المفتوحة عبر RestartManager، وزر إصلاح WinGet.",
            DescEn = "1-click updates with sidebar badge, WinGet/Store catalog search, starter packs, Pin/Ignore, native UniGetUI .ubundle import/export, scheduled updates, RestartManager check, and 1-click WinGet repair.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_deep_uninstaller_14_0",
            IntroducedInVersion = "14.0.0",
            PageIndex = 4,
            TargetTag = "deep_uninstaller_bar",
            Icon = SymbolRegular.Broom24,
            GlowHex = "#EF4444",
            TitleAr = "الإزالة العميقة وتنظيف المخلفات (بأسلوب Revo السهل + نظام الثقة العالية)",
            TitleEn = "Revo-Style Deep Uninstaller & Confidence-Scored Leftover Cleaner",
            ShortChipAr = "🧹 الإزالة العميقة (Revo)",
            ShortChipEn = "🧹 Deep Uninstaller",
            DescAr = "يمسح مخلفات البرامج بعد الإزالة (ملفات، مجلدات، ريجستري، اختصارات، بدء تشغيل) بـ 3 مستويات. الثقة العالية 🟢 تُحدَّد تلقائياً مع إرسال الملفات لسلة المحذوفات وحفظ نسخة تراجعية .reg، بالإضافة لفحص مخلفات البرامج المحذوفة مسبقاً.",
            DescEn = "3-level leftover scan (files, registry, shortcuts, startup) with auto-checked high-confidence (🟢) items, Recycle Bin safety, automatic .reg undo backup, and orphan scanning for already-removed apps.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_smart_ram_booster_14_0",
            IntroducedInVersion = "14.0.0",
            PageIndex = 3,
            TargetTag = "ram_booster_card",
            Icon = SymbolRegular.Ram20,
            GlowHex = "#10B981",
            TitleAr = "محرّر الرام الذكي (يدوي + خيار تلقائي اختياري عند فتح Steam والألعاب)",
            TitleEn = "Smart RAM Booster (Manual + Optional Steam & Game Launch Auto-Boost)",
            ShortChipAr = "⚡ محرّر الرام للألعاب",
            ShortChipEn = "⚡ Smart RAM Booster",
            DescAr = "زر تحرير فوري للرام والـ Standby List، وخيار اختياري (معطّل افتراضياً) لمراقبة تشغيل steam.exe أو أي لعبة تحددها وتحرير الذاكرة الخاملة تلقائياً دون لمس اللعبة أو تعريفات الصوت والشاشة.",
            DescEn = "1-click Working Set & Standby List trim plus an optional (off by default) Task Scheduler watcher for steam.exe or custom games — never trims the active game or GPU/audio drivers.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_fps_thermal_overlay_14_0",
            IntroducedInVersion = "14.0.0",
            PageIndex = 2,
            TargetTag = "hw_hero",
            Icon = SymbolRegular.Games24,
            GlowHex = "#06B6D4",
            TitleAr = "نافذة مراقبة الـ FPS والحرارة المنبثقة (قابلة للتثبيت 📌 وآمنة 100% مع أنظمة Anti-Cheat)",
            TitleEn = "Pinnable Floating Game FPS & Thermal Overlay HUD (100% Anti-Cheat Safe via Windows ETW)",
            ShortChipAr = "🎮 شاشة FPS والحرارة المنبثقة",
            ShortChipEn = "🎮 Floating FPS & Thermal HUD",
            DescAr = "نافذة شفافة منبثقة تعرض إطارات الألعاب الحية (FPS + زمن الإطار ms + 1% Low) لـ DirectX و Vulkan و OpenGL عبر ETW بدون أي حقن DLL، مع حرارة وسحب الواط للمعالج (CPU W) ولكرت الشاشة الفعّال (Active GPU W مع تبديل ذكي للأجهزة ذات الكرتين) والرام والمراوح، وزر تثبيت بالأعلى 📌 أو تركها حرّة.",
            DescEn = "Floating translucent HUD tracking real-time DX9/11/12, Vulkan & OpenGL FPS, frame-time (ms), 1% Low, CPU & active dual-GPU temps and power draw (W) with smart active-GPU switching, RAM & fans via external ETW (zero DLL hooks), and Always-on-Top Pin/Unpin toggle.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_cloud_backup_restore_14_0",
            IntroducedInVersion = "14.0.0",
            PageIndex = 6,
            TargetTag = "cloud_backup_card",
            Icon = SymbolRegular.CloudArrowDown24,
            GlowHex = "#8B5CF6",
            TitleAr = "النسخ الاحتياطي السحابي والمحلي المؤرَّخ + معالج الاستعادة الشاملة التفاعلي",
            TitleEn = "Dated Local & Cloud Backup (Drive API + GitHub Gist) & Selective Restore",
            ShortChipAr = "☁️ نسخ سحابي واستعادة",
            ShortChipEn = "☁️ Cloud Backup & Restore",
            DescAr = "حفظ مؤرّخ مشفّر بـ Windows DPAPI لإعدادات البرنامج والتعديلات وملف apps.ubundle محلياً وعلى Google Drive API مباشرةً (بدون تطبيق Drive) أو GitHub Private Gist — مع جلب تلقائي لأحدث نسخة ومعالج استعادة يسألك قبل تطبيق أو تثبيت أي بند.",
            DescEn = "DPAPI-secured dated ZIP backups of settings, profile & apps.ubundle to Local/USB, direct Google Drive API (drive.file, no Desktop app), or GitHub Private Gist — with auto-fetch & interactive selective restore wizard.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_winhance_ai_2026_13_10",
            IntroducedInVersion = "13.10.0",
            PageIndex = 1,
            TargetTag = "tweak_row",
            TweakId = "DisableAgenticAi2026",
            TweakIds = new[] { "DisableAgenticAi2026", "DisableOfficeAiCopilot", "DisablePaintNotepadAI" },
            Icon = SymbolRegular.Bot24,
            GlowHex = "#8B5CF6",
            TitleAr = "حزمة الذكاء الاصطناعي 2026: قفل وكلاء AI وزر Copilot + تعطيل Office AI + إصلاح Paint AI المزدوج",
            TitleEn = "2026 AI Lock Suite: Agentic AI & Copilot Key + Office AI/Copilot Off + Dual Paint AI Fix",
            ShortChipAr = "🤖 قفل AI 2026 و Office",
            ShortChipEn = "🤖 2026 Agentic & Office AI",
            DescAr = "إضافة خيارين محددين افتراضياً لقفل وكلاء AI الجدد (Agent Connectors/Workspaces وزر Copilot) وتعطيل AI/Copilot داخل Word و Excel و OneNote، مع ترقية Paint AI للمسار الرسمي المزدوج.",
            DescEn = "Two new default-checked tweaks blocking 2026 Agentic AI, Copilot hardware key & Office Word/Excel/OneNote AI, plus upgraded dual-path Paint AI blocking.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_winhance_ui_explorer_13_10",
            IntroducedInVersion = "13.10.0",
            PageIndex = 1,
            TargetTag = "tweak_row",
            TweakId = "AccentColorStartTitleBars",
            TweakIds = new[] { "AccentColorStartTitleBars", "ExplorerPowerTweaksWinhance", "TaskbarStartWinhanceLayout", "VisualQualityMouseGameBar", "DisableSuggestionsAds" },
            Icon = SymbolRegular.Color24,
            GlowHex = "#06B6D4",
            TitleAr = "تخصيصات Winhance للواجهة والمستكشف وشريط المهام + ضمان خلفيات Spotlight بشاشة القفل",
            TitleEn = "Winhance UI, Explorer & Taskbar Tweaks + Guaranteed Lock Screen Spotlight",
            ShortChipAr = "🎨 تخصيصات Winhance و Spotlight",
            ShortChipEn = "🎨 Winhance UI & Spotlight",
            DescAr = "ألوان التمييز لابدأ والعناوين، إظهار المخفي + المسارات الطويلة + سجل الحافظة Win+V + netplwiz، عدم تجميع أزرار شريط المهام وشبكة ابدأ، جودة خلفية 4K/OLED بدون ضغط + تحويم 200ms، وإزالة NoLockScreen لضمان Spotlight.",
            DescEn = "Accent colors on Start/title bars, Hidden Files + Long Paths + Win+V + netplwiz, Never Combine taskbar & Start Grid, 100% lossless 4K/OLED wallpaper + 200ms hover, and guaranteed Lock Screen Spotlight.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_winhance_privacy_perf_13_10",
            IntroducedInVersion = "13.10.0",
            PageIndex = 1,
            TargetTag = "tweak_row",
            TweakId = "PrivacyAndUpdatesWinhance",
            TweakIds = new[] { "PrivacyAndUpdatesWinhance", "SysMainManualForSsd", "DisablePowerThrottlingOptional" },
            Icon = SymbolRegular.ShieldLock24,
            GlowHex = "#10B981",
            TitleAr = "الخصوصية الإضافية + SysMain Manual لـ NVMe SSD + خيار Power Throttling الاختياري",
            TitleEn = "Extended Privacy + SysMain Manual (NVMe SSD) + Optional Power Throttling",
            ShortChipAr = "🛡️ الخصوصية و SysMain",
            ShortChipEn = "🛡️ Privacy & SysMain SSD",
            DescAr = "تعطيل تقارير الأعطال WER والمساعدة عن بُعد والتقييمات وتتبع اللغة ومهمة FamilySafety وتفعيل تحديثات منتجات MS، وتحويل SysMain إلى Manual للـ SSD، مع خيار Power Throttling Off اختياري للابتوب.",
            DescEn = "Disables WER, Remote Assistance, Feedback, language tracking & FamilySafety; enables MS product updates; sets SysMain to Manual for NVMe SSDs; adds optional Power Throttling Off toggle.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_update_speed_meter_13_9_1",
            IntroducedInVersion = "13.9.1",
            PageIndex = 6,
            TargetTag = "whats_new_card",
            Icon = SymbolRegular.ArrowDownload20,
            GlowHex = "#06B6D4",
            TitleAr = "مؤشر نسبة التحميل (%) وسرعة التنزيل الحية (MB/s) والوقت المتبقي في الشريط السفلي",
            TitleEn = "Live Update Download Percentage (%), Speed (MB/s) & ETA in Bottom Status Bar",
            ShortChipAr = "⬇️ نسبة وسرعة التحميل",
            ShortChipEn = "⬇️ Live Download % & Speed",
            DescAr = "أثناء تنزيل أي تحديث جديد يعرض الشريط السفلي (وشريط التحديث العلوي) النسبة المئوية الدقيقة (0–100%) وكمية الملف المحمّلة بالـ MB وسرعة التحميل اللحظية (MB/s أو KB/s) والوقت المتبقي.",
            DescEn = "Displays exact download percentage (0–100%), downloaded/total MB, live transfer speed (MB/s or KB/s), and remaining ETA right in the bottom status bar and top banner.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_tweaks_ux_13_9",
            IntroducedInVersion = "13.9.0",
            PageIndex = 1,
            TargetTag = "tweaks_toolbar",
            Icon = SymbolRegular.Options24,
            GlowHex = "#10B981",
            TitleAr = "تحديد بنقرة واحدة + أزرار تحديد/إلغاء الكل + خيار التطبيق بدون إعادة تشغيل Explorer",
            TitleEn = "1-Click Checkboxes + Select/Clear All + Apply Without Restarting Explorer",
            ShortChipAr = "☑️ نقرة واحدة وخيار Explorer",
            ShortChipEn = "☑️ 1-Click & Explorer Choice",
            DescAr = "أصبح التحديد بنقرة ماوس واحدة على المربع أو السطر في جدولي التعديلات والتطبيقات، مع زري «تحديد الكل» و«إلغاء تحديد الكل»، وخيار التطبيق بدون إعادة تشغيل Explorer (يُفعّل بعد إعادة تشغيل الجهاز) أو مع إعادة تشغيله فوراً.",
            DescEn = "Single-click checkbox and row toggling in Tweaks & Apps, Select All / Clear All buttons, and a persistent + confirmation choice between restarting Explorer now or applying on next PC reboot.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_whats_new_discovery_13_8",
            IntroducedInVersion = "13.8.0",
            PageIndex = 6,
            TargetTag = "whats_new_card",
            Icon = SymbolRegular.Sparkle24,
            GlowHex = "#8B5CF6",
            TitleAr = "نظام إشعارات وإبراز الميزات الجديدة تلقائياً بعد كل تحديث",
            TitleEn = "Post-Update What's New Banner & First-Visit Feature Spotlight",
            ShortChipAr = "✨ إشعارات الميزات الجديدة",
            ShortChipEn = "✨ What's New Spotlight",
            DescAr = "عند أي تحديث جديد يضيء التطبيق التبويبات والبطاقات الجديدة بشارة «✨ جديد» في أول زيارة فقط، ثم يخفيها تلقائياً مع زر لإعادة استعراضها متى شئت.",
            DescEn = "After every update, new tabs, cards, and tweaks glow with a first-visit '✨ NEW' badge and automatically clear once visited — with a replay button anytime.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_live_hw_monitor_13_7",
            IntroducedInVersion = "13.7.0",
            PageIndex = 2,
            TargetTag = "hw_hero",
            Icon = SymbolRegular.Gauge24,
            GlowHex = "#3B82F6",
            TitleAr = "لوحة مراقبة العتاد الحية + المخططات (CPU / GPU / RAM / المراوح / البطارية)",
            TitleEn = "Live Hardware Monitor & GPU-Accelerated Sparklines (CPU / GPU / Fans / Battery)",
            ShortChipAr = "🌡️ مراقب العتاد الحيّ",
            ShortChipEn = "🌡️ Live Hardware Monitor",
            DescAr = "قراءة حية كل ثانيتين لحرارة المعالج وكروت الشاشة (NVIDIA/AMD/Intel) وسرعة المراوح وصحة بطارية اللابتوب، خالية 100% من WinRing0 وآمنة تماماً مع Windows Defender.",
            DescEn = "Real-time 2-second CPU/GPU temps, fan RPMs, laptop battery health & live scrolling sparklines — 100% WinRing0-free and Defender-safe.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_drives_before_after_13_7",
            IntroducedInVersion = "13.7.0",
            PageIndex = 2,
            TargetTag = "drives_card",
            Icon = SymbolRegular.HardDrive24,
            GlowHex = "#06B6D4",
            TitleAr = "مراقب كل الأقراص (C:, D:, E:) ومقارنة المساحة قبل ← بعد التنظيف",
            TitleEn = "All-Drives Storage Monitor & Before -> After Cleanup Comparison",
            ShortChipAr = "💾 مقارنة الأقراص (قبل ← بعد)",
            ShortChipEn = "💾 Per-Drive Before/After",
            DescAr = "يعرض كل قرص مع حرارة الـ NVMe/SSD ونسبة العمر المتبقي، ويلتقط تلقائياً (أو يدوياً) نقطة أساس قبل التنظيف ليُظهر لك بالضبط كم MB/GB تحرّر على كل قرص.",
            DescEn = "Tracks every local/removable drive with NVMe/SSD temp & remaining life, and calculates exact MB/GB freed per drive before vs after cleanup.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_pawnio_driver_13_7",
            IntroducedInVersion = "13.7.0",
            PageIndex = 2,
            TargetTag = "pawnio_banner",
            Icon = SymbolRegular.ShieldCheckmark24,
            GlowHex = "#F59E0B",
            TitleAr = "دعم تعريف PawnIO الموقّع رسمياً بضغطة زر (البديل الآمن لـ WinRing0)",
            TitleEn = "1-Click Signed PawnIO Driver Support (Defender-Safe WinRing0 Replacement)",
            ShortChipAr = "🛡️ تعريف PawnIO الآمن",
            ShortChipEn = "🛡️ Signed PawnIO Support",
            DescAr = "إذا احتاج جهازك لقراءة حرارة المعالج الدقيقة أو مراوح اللوحة/اللابتوب، يمكنك تثبيت تعريف PawnIO الموقّع بضغطة زر بدون إعادة تشغيل وبدون أي إنذار أمني.",
            DescEn = "Unlock exact CPU Package temperatures and motherboard/laptop EC fan RPMs in 1 click using the officially signed PawnIO driver with zero Defender alerts.",
            HighlightOnFreshUpgrade = true
        },
        new()
        {
            Id = "feat_tweak_pcie_aspm_ac_13_5",
            IntroducedInVersion = "13.5.0",
            PageIndex = 1,
            TargetTag = "tweak_row",
            TweakId = "DisablePcieAspmOnAc",
            Icon = SymbolRegular.Flash24,
            GlowHex = "#10B981",
            TitleAr = "تعديل جديد: تعطيل PCIe ASPM (Off = 0) على الشاحن فقط (AC)",
            TitleEn = "New Tweak: Disable PCIe ASPM (Off = 0) on AC Power Only",
            ShortChipAr = "⚡ تعطيل PCIe ASPM على الشاحن",
            ShortChipEn = "⚡ PCIe ASPM Off (AC Only)",
            DescAr = "يضبط توفير طاقة PCIe على Off (0) عند توصيل الشاحن لأقصى استقرار وأداء لقرص NVMe وكرت الشاشة، مع الحفاظ على توفير الطاقة عند العمل على البطارية (DC).",
            DescEn = "Disables PCIe Link State Power Management (Off = 0) on AC for max NVMe & GPU stability while preserving battery power saving on DC.",
            HighlightOnFreshUpgrade = true
        }
    };

    public static int CompareVersions(string? a, string? b)
    {
        Version va = ParseSafe(a);
        Version vb = ParseSafe(b);
        return va.CompareTo(vb);
    }

    private static Version ParseSafe(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Version(0, 0, 0);
        string cleaned = raw.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out var v) ? v : new Version(0, 0, 0);
    }

    /// <summary>
    /// Returns the highest release version in AllFeatures that is &lt;= currentVersion.
    /// When a newer release adds features, this automatically advances and replaces the previous release's highlights.
    /// </summary>
    public static string GetActiveLatestVersion(string currentVersion)
    {
        string best = "";
        foreach (var f in AllFeatures)
        {
            if (CompareVersions(f.IntroducedInVersion, currentVersion) > 0) continue;
            if (string.IsNullOrEmpty(best) || CompareVersions(f.IntroducedInVersion, best) > 0)
                best = f.IntroducedInVersion;
        }
        return best;
    }

    /// <summary>
    /// Returns all features introduced in the active latest release.
    /// These stay persistently badged ('✨ جديد / NEW') across restarts until a newer update arrives and replaces them.
    /// </summary>
    public static List<ReleaseFeatureHighlight> GetCurrentReleaseHighlights(string currentVersion)
    {
        string activeVer = GetActiveLatestVersion(currentVersion);
        if (string.IsNullOrEmpty(activeVer)) return new List<ReleaseFeatureHighlight>();
        return AllFeatures
            .Where(f => CompareVersions(f.IntroducedInVersion, activeVer) == 0)
            .ToList();
    }

    /// <summary>
    /// Returns all SystemTweakItem IDs introduced in the active latest release.
    /// </summary>
    public static HashSet<string> GetCurrentReleaseTweakIds(string currentVersion)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in GetCurrentReleaseHighlights(currentVersion))
        {
            if (!string.IsNullOrWhiteSpace(h.TweakId))
                ids.Add(h.TweakId);
            if (h.TweakIds != null)
            {
                foreach (var tid in h.TweakIds)
                {
                    if (!string.IsNullOrWhiteSpace(tid))
                        ids.Add(tid);
                }
            }
        }
        return ids;
    }

    /// <summary>
    /// Returns current-release features whose explanatory text banner hasn't been explicitly collapsed yet.
    /// Persistent badges/marks use GetCurrentReleaseHighlights directly so they remain until the next update.
    /// </summary>
    public static List<ReleaseFeatureHighlight> GetUnseenHighlights(AppSettings settings, string currentVersion)
    {
        settings.SeenFeatureIds ??= new List<string>();
        var seen = new HashSet<string>(settings.SeenFeatureIds, StringComparer.OrdinalIgnoreCase);
        return GetCurrentReleaseHighlights(currentVersion)
            .Where(f => !seen.Contains(f.Id))
            .ToList();
    }

    public static bool ShouldShowPostUpdateBanner(AppSettings settings, string currentVersion)
    {
        if (CompareVersions(settings.DismissedWhatsNewVersion, currentVersion) >= 0)
            return false;
        return GetCurrentReleaseHighlights(currentVersion).Count > 0;
    }

    public static void MarkFeatureIdsSeen(AppSettings settings, IEnumerable<string> featureIds)
    {
        settings.SeenFeatureIds ??= new List<string>();
        var set = new HashSet<string>(settings.SeenFeatureIds, StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        foreach (string id in featureIds)
        {
            if (!string.IsNullOrWhiteSpace(id) && set.Add(id))
            {
                settings.SeenFeatureIds.Add(id);
                changed = true;
            }
        }
        if (changed)
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, settings);
    }

    public static void ReplayHighlightsTour(AppSettings settings)
    {
        settings.SeenFeatureIds = new List<string>();
        settings.DismissedWhatsNewVersion = "";
        settings.PreviousVersionBeforeUpgrade = "";
        BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, settings);
    }
}
