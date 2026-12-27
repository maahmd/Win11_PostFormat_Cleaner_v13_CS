using Wpf.Ui.Controls;
using Win11Cleaner.Models;

namespace Win11Cleaner.Core;

public sealed class ReleaseFeatureHighlight
{
    public string Id { get; init; } = "";
    public string IntroducedInVersion { get; init; } = "13.8.0";
    /// <summary>0=Policies, 1=Apps, 2=Tweaks, 3=Hardware&Cleanup, 4=Profile&About</summary>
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
        0 => L.T("Edge وأقفال الذكاء الاصطناعي", "Edge & AI Locks"),
        1 => L.T("الماسح الحي للتطبيقات", "Live AppX Scanner"),
        2 => L.T("التحكم بالنظام وOLED", "System & OLED Tweaks"),
        3 => L.T("مراقب العتاد والتنظيف", "Hardware & Cleanup"),
        _ => L.T("البروفايل والنسخ الاحتياطي", "Profiles & Backups")
    };
}

/// <summary>
/// Central declarative registry of newly added app features per release.
/// Automatically powers:
///  1. Post-update glowing "What's New" banner & full modal
///  2. Glowing pulsing "✨ جديد / NEW" pills on sidebar tabs
///  3. First-visit in-tab spotlight banner + luminous glow on the exact new card/tweak
///  4. Automatic persistence in Data/settings.json after the user visits the tab once
/// </summary>
public static class ReleaseHighlightsCatalog
{
    public static IReadOnlyList<ReleaseFeatureHighlight> AllFeatures { get; } = new List<ReleaseFeatureHighlight>
    {
        new()
        {
            Id = "feat_winhance_ai_2026_13_10",
            IntroducedInVersion = "13.10.0",
            PageIndex = 2,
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
            PageIndex = 2,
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
            PageIndex = 2,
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
            PageIndex = 4,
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
            PageIndex = 2,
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
            PageIndex = 4,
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
            PageIndex = 3,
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
            PageIndex = 3,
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
            PageIndex = 3,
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
            PageIndex = 2,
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
    /// Returns all currently unseen new features eligible to be highlighted for this user's upgrade/install.
    /// </summary>
    public static List<ReleaseFeatureHighlight> GetUnseenHighlights(AppSettings settings, string currentVersion)
    {
        settings.SeenFeatureIds ??= new List<string>();
        var seen = new HashSet<string>(settings.SeenFeatureIds, StringComparer.OrdinalIgnoreCase);

        string baselineVer = CompareVersions(settings.LastSeenVersion, currentVersion) < 0
            ? settings.LastSeenVersion
            : settings.PreviousVersionBeforeUpgrade;

        bool hasBaseline = !string.IsNullOrWhiteSpace(baselineVer);

        var result = new List<ReleaseFeatureHighlight>();
        foreach (var f in AllFeatures)
        {
            if (seen.Contains(f.Id)) continue;
            if (CompareVersions(f.IntroducedInVersion, currentVersion) > 0) continue;

            if (!hasBaseline)
            {
                // Fresh install or first upgrade from a version before tracking existed (<= v13.7.0)
                if (f.HighlightOnFreshUpgrade || CompareVersions(f.IntroducedInVersion, currentVersion) == 0)
                    result.Add(f);
            }
            else if (CompareVersions(f.IntroducedInVersion, baselineVer) > 0)
            {
                // Highlight every feature added strictly after the user's previous installed version
                result.Add(f);
            }
        }
        return result;
    }

    public static bool ShouldShowPostUpdateBanner(AppSettings settings, string currentVersion)
    {
        if (CompareVersions(settings.DismissedWhatsNewVersion, currentVersion) >= 0)
            return false;
        return GetUnseenHighlights(settings, currentVersion).Count > 0;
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
