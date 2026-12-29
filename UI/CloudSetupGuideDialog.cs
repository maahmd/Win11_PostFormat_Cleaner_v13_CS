using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Win11Cleaner.Core;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Win11Cleaner.UI;

/// <summary>
/// Step-by-step Arabic/English setup guide for Google Drive Direct API (drive.file)
/// and GitHub Private Gist Vault (DPAPI-encrypted, zero secrets in repo, zero Gmail).
/// </summary>
public sealed class CloudSetupGuideDialog : FluentWindow
{
    public CloudSetupGuideDialog(Window owner)
    {
        Owner = owner;
        Width = 760;
        Height = 620;
        MinWidth = 580;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowBackdropType = WindowBackdropType.Mica;
        WindowCornerPreference = WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        FlowDirection = owner.FlowDirection;
        FontFamily = owner.FontFamily;
        Title = L.T("دليل إعداد النسخ الاحتياطي السحابي خطوة بخطوة", "Cloud Backup Setup Guide (Step-by-Step)");
        WindowBoundsHelper.AttachResponsiveDialogBounds(this, owner);

        Brush ResBrush(string key, string fallbackHex) =>
            owner.Resources[key] as Brush ?? (SolidColorBrush)new BrushConverter().ConvertFromString(fallbackHex)!;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new TitleBar { Title = Title, ShowMinimize = false, ShowMaximize = false, ShowClose = true, Height = 36 };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(18, 6, 18, 8) };
        var stack = new StackPanel();

        // Security Guarantee Card
        stack.Children.Add(BuildCard(ResBrush, "AccentSoft", "AccentBrush",
            L.T("🛡️ أمان وخصوصية 100% (تشفير Windows DPAPI)", "🛡️ 100% Local Security (Windows DPAPI Encryption)"),
            L.T("كل مفاتيح الدخول تُحفَظ على جهازك فقط مشفّرة بتشفير ويندوز الرسمي المرتبط بحسابك وجهازك — لا يتم رفع أي كلمة مرور أو Token إلى GitHub ولا داخل ملفات النسخ الاحتياطي. ولا نستخدم Gmail إطلاقاً.",
                "All credentials stay encrypted locally via Windows DPAPI bound to your user account and PC. Zero tokens or secrets are ever stored in GitHub or inside backup ZIP archives. Gmail is never used."),
            null));

        // Channel 1: Google Drive API Direct
        var driveButtons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        driveButtons.Children.Add(MakeLinkButton(L.T("1. فتح Google Cloud Console", "1. Open Google Cloud Console"), "https://console.cloud.google.com/projectcreate"));
        driveButtons.Children.Add(MakeLinkButton(L.T("2. تفعيل Google Drive API", "2. Enable Google Drive API"), "https://console.cloud.google.com/apis/library/drive.googleapis.com"));
        driveButtons.Children.Add(MakeLinkButton(L.T("3. شاشة الموافقة (Audience)", "3. OAuth Audience Screen"), "https://console.cloud.google.com/auth/audience"));
        driveButtons.Children.Add(MakeLinkButton(L.T("4. إنشاء Desktop OAuth Client", "4. Create Desktop OAuth Client"), "https://console.cloud.google.com/auth/clients"));

        stack.Children.Add(BuildCard(ResBrush, "BgCard", "BorderCard",
            L.T("الخيار الأول: Google Drive API مباشر (بدون تثبيت تطبيق Google Drive!)", "Option 1: Direct Google Drive API (No Drive Desktop Needed!)"),
            L.T("الصلاحية المطلوبة ضيّقة وآمنة جداً (drive.file) — البرنامج لا يستطيع رؤية أو لمس إلا مجلد Win11Cleaner_Backups الذي ينشئه بنفسه فقط:\n\n" +
                "1. افتح Google Cloud Console وأنشئ مشروعاً مجانياً جديداً (مثلاً: Win11CleanerBackup).\n" +
                "2. فعّل Google Drive API من الزر الثاني بالأسفل.\n" +
                "3. افتح OAuth Audience (الزر الثالث) ← اختر External ← واضغط «Publish App / In Production».\n" +
                "   ★ مهم جداً: وضع «In Production» يمنع انتهاء صلاحية الاتصال كل 7 أيام (لا تحتاج توثيق جوجل لحسابك الشخصي!).\n" +
                "4. افتح Clients (الزر الرابع) ← Create Client ← النوع: Desktop App ← انسخ Client ID و Client Secret والصقهما في البرنامج ثم اضغط «ربط Google Drive».\n" +
                "5. بعد أي فرمتة جديدة، أدخل نفس Client ID و Secret وسيسحب البرنامج أحدث نسخة احتياطية مؤرّخة من Drive تلقائياً!",
                "Uses the narrow, non-sensitive drive.file scope — the app can only see files inside its own Win11Cleaner_Backups folder:\n\n" +
                "1. Open Google Cloud Console and create a free project (e.g. Win11CleanerBackup).\n" +
                "2. Enable Google Drive API using button #2 below.\n" +
                "3. Open OAuth Audience (button #3) -> set External -> click 'Publish App (In Production)'.\n" +
                "   ★ Crucial: 'In Production' prevents Google's 7-day Testing token expiry (no verification needed for personal use!).\n" +
                "4. Open Clients (button #4) -> Create Client -> Application Type: Desktop App -> paste Client ID & Client Secret in the app and click 'Connect Google Drive'.\n" +
                "5. After formatting Windows, enter the same Client ID & Secret and the app auto-fetches your newest dated backup!"),
            driveButtons));

        // Channel 2: GitHub Private Gist Vault
        var gistButtons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        gistButtons.Children.Add(MakeLinkButton(L.T("إنشاء Token بصلاحية gist فقط (دقيقة واحدة)", "Create gist-only Token (1 min)"),
            "https://github.com/settings/tokens/new?scopes=gist&description=Win11Cleaner_Cloud_Backup"));

        stack.Children.Add(BuildCard(ResBrush, "BgCard", "BorderCard",
            L.T("الخيار الثاني: GitHub Private Gist (مجاني • خاص وسري • لا تنتهي صلاحيته!)", "Option 2: GitHub Private Gist Vault (Free • Private • Never Expires!)"),
            L.T("أسهل قناة سحابية احتياطية — تخزّن ملفاتك (apps.ubundle + profile.json + الأرشيفات المؤرّخة .zip) داخل Gist خاص لا يراه غيرك:\n\n" +
                "1. اضغط الزر بالأسفل لفتح صفحة إنشاء Token على GitHub (صلاحية gist فقط تلقائياً — بدون أي صلاحية على مستودعاتك).\n" +
                "2. اختر مدة الصلاحية المناسبة (مثلاً No expiration أو سنة) ← اضغط Generate token ← انسخ الرمز.\n" +
                "3. الصق الرمز في قسم GitHub Private Gist داخل البرنامج واضغط «ربط وحفظ».\n" +
                "4. بعد الفرمتة الجديدة، بمجرد لصق نفس الرمز سيكتشف البرنامج خزنتك السرية ويجلب لك أحدث نسخة احتياطية تلقائياً!",
                "The simplest backup vault — stores your apps.ubundle, profile.json, and dated ZIP snapshots inside a secret Gist only you can access:\n\n" +
                "1. Click the button below (pre-selects ONLY the 'gist' scope — no access to your repos).\n" +
                "2. Pick expiration (e.g. No expiration or 1 year) -> Generate token -> copy it.\n" +
                "3. Paste it into the GitHub Private Gist section and click 'Connect & Save'.\n" +
                "4. After formatting Windows, pasting the same token auto-discovers your private vault and pulls your latest backup!"),
            gistButtons));

        // Channel 3: Custom Local Mirror
        stack.Children.Add(BuildCard(ResBrush, "BgCard", "BorderCard",
            L.T("الخيار الثالث: النسخ المحلي والمجلد المخصص (قرص ثاني / USB / Google Drive Desktop)", "Option 3: Local Snapshots & Custom Mirror Folder (D: / USB / Drive Desktop)"),
            L.T("دائماً تُحفَظ نسخة مؤرّخة محلياً في Backups\\Snapshots\\ وملف latest_apps.ubundle في Profiles\\. يمكنك أيضاً تفعيل «مجلد مرآة إضافي» ليحفظ نسخة متزامنة على قرص ثاني أو فلاشة USB أو مجلد Google Drive للكمبيوتر.",
                "Dated snapshots are always saved locally in Backups\\Snapshots\\ plus Profiles\\latest_apps.ubundle. Optionally mirror every backup to a secondary drive, USB stick, or synced Drive Desktop folder."),
            null));

        scroll.Content = stack;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var closeBtn = new Button
        {
            Content = L.T("فهمت — إغلاق الدليل", "Got It — Close Guide"),
            Appearance = ControlAppearance.Primary,
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(18, 7, 18, 7),
            Margin = new Thickness(18, 4, 18, 14)
        };
        closeBtn.Click += (_, _) => Close();
        Grid.SetRow(closeBtn, 2);
        root.Children.Add(closeBtn);

        Content = root;
    }

    private static Border BuildCard(Func<string, string, Brush> resBrush, string bgKey, string borderKey, string heading, string body, UIElement? extra)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = heading,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = resBrush("FgPrimary", "#F4F6FB"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        panel.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 12,
            Foreground = resBrush("FgSecondary", "#9CA6BA"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        });
        if (extra != null) panel.Children.Add(extra);

        return new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Background = resBrush(bgKey, "#BC1A1E29"),
            BorderBrush = resBrush(borderKey, "#28FFFFFF"),
            BorderThickness = new Thickness(1),
            Child = panel
        };
    }

    private static Button MakeLinkButton(string label, string url)
    {
        var b = new Button
        {
            Icon = new SymbolIcon(SymbolRegular.GlobeArrowUp20),
            Content = label,
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 7, 6),
            FontSize = 11.5
        };
        b.Click += (_, _) => ProcessHelper.LaunchDetached(url);
        return b;
    }
}
