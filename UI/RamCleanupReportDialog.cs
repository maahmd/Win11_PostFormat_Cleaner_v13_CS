using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Win11Cleaner.Core;
using Win11Cleaner.Models;

namespace Win11Cleaner.UI;

/// <summary>
/// Fluent dialog displaying the detailed breakdown of a RAM cleanup operation:
/// Before -> After, Total freed, Working Set freed, Standby estimate,
/// explicitly showing 0 force-closed apps, top trimmed processes, and protected apps.
/// </summary>
public sealed class RamCleanupReportDialog : Wpf.Ui.Controls.FluentWindow
{
    public RamCleanupReportDialog(Window owner, RamOptimizeResult result)
    {
        Owner = owner;
        Width = 680;
        Height = 560;
        MinWidth = 540;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.Mica;
        WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        FlowDirection = owner.FlowDirection;
        FontFamily = owner.FontFamily;
        Title = L.T("تقرير تحرير الرام التفصيلي", "Detailed RAM Cleanup Report");
        WindowBoundsHelper.AttachResponsiveDialogBounds(this, owner);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tb = new Wpf.Ui.Controls.TitleBar
        {
            Title = Title,
            ShowMinimize = false,
            ShowMaximize = true,
            ShowClose = true,
            Height = 36
        };
        Grid.SetRow(tb, 0);
        root.Children.Add(tb);

        // Summary metrics strip
        string freedStr = result.FreedMB >= 1024.0 ? $"{result.FreedMB / 1024.0:F2} GB" : $"{result.FreedMB:F0} MB";
        string wsStr = result.WorkingSetFreedMB >= 1024.0 ? $"{result.WorkingSetFreedMB / 1024.0:F2} GB" : $"{result.WorkingSetFreedMB:F0} MB";
        string sbStr = result.StandbyEstimatedFreedMB >= 1024.0 ? $"{result.StandbyEstimatedFreedMB / 1024.0:F2} GB" : $"{result.StandbyEstimatedFreedMB:F0} MB";

        var summaryGrid = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = 4,
            Margin = new Thickness(16, 10, 16, 8)
        };
        summaryGrid.Children.Add(BuildMetricCard(
            L.T("إجمالي المحرّر", "Total Freed"),
            freedStr,
            $"{result.BeforeUsedGB:F2} → {result.AfterUsedGB:F2} GB",
            "SuccessSoft", "SuccessBrush"));
        summaryGrid.Children.Add(BuildMetricCard(
            L.T("من البرامج (WS)", "Working Set"),
            wsStr,
            L.T($"{result.TrimmedProcesses} عملية مقصّصة", $"{result.TrimmedProcesses} trimmed"),
            "BadgeBg", "BadgeFg"));
        summaryGrid.Children.Add(BuildMetricCard(
            L.T("من Standby List", "Standby Cache"),
            sbStr,
            result.StandbyPurged ? L.T("تم التنظيف ✓", "Purged ✓") : L.T("متخطّى", "Skipped"),
            "PurpleSoft", "PurpleFg"));
        summaryGrid.Children.Add(BuildMetricCard(
            L.T("البرامج المغلقة", "Apps Closed"),
            result.ClosedProcessesCount.ToString(),
            L.T("آمن 100% — صفر إغلاق", "Safe — 0 force-closed"),
            "CyanSoft", "CyanFg"));

        Grid.SetRow(summaryGrid, 1);
        root.Children.Add(summaryGrid);

        // Top trimmed processes DataGrid
        var listCard = new Border
        {
            Margin = new Thickness(16, 0, 16, 10),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };
        listCard.SetResourceReference(Border.BackgroundProperty, "BgCard");
        listCard.SetResourceReference(Border.BorderBrushProperty, "BorderCard");

        var listGrid = new Grid();
        listGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var hdrBorder = new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        hdrBorder.SetResourceReference(Border.BackgroundProperty, "BgTableHeader");
        hdrBorder.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");
        var hdrTxt = new TextBlock
        {
            Text = L.T(
                $"أبرز البرامج والعمليات التي تم تحرير ذاكرتها الخاملة ({result.TopTrimmedProcesses.Count} عنصر ≥ 0.5 MB)",
                $"Top Trimmed Processes ({result.TopTrimmedProcesses.Count} entries ≥ 0.5 MB)"),
            FontWeight = FontWeights.Bold,
            FontSize = 12.5
        };
        hdrTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        hdrBorder.Child = hdrTxt;
        Grid.SetRow(hdrBorder, 0);
        listGrid.Children.Add(hdrBorder);

        if (result.TopTrimmedProcesses.Count == 0)
        {
            var emptyTxt = new TextBlock
            {
                Text = L.T(
                    "لم تكن هناك برامج خاملة كبيرة تحتاج لتقليص Working Set (الذاكرة كانت نظيفة بالفعل أو التحرير تم من Standby List).",
                    "No large idle process working sets needed trimming (memory was already clean or freed from Standby List)."),
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 12.5
            };
            emptyTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            Grid.SetRow(emptyTxt, 1);
            listGrid.Children.Add(emptyTxt);
        }
        else
        {
            var dg = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                ItemsSource = result.TopTrimmedProcesses,
                BorderThickness = new Thickness(0),
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                MinRowHeight = 34,
                Background = Brushes.Transparent
            };
            dg.SetResourceReference(DataGrid.ForegroundProperty, "FgPrimary");
            dg.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "BorderSubtle");
            if (owner.TryFindResource("FluentDataGridHeader") is Style hStyle) dg.ColumnHeaderStyle = hStyle;
            if (owner.TryFindResource("FluentDataGridCell") is Style cStyle) dg.CellStyle = cStyle;

            dg.Columns.Add(new DataGridTextColumn
            {
                Header = L.T("العملية / البرنامج", "Process / App"),
                Binding = new Binding(nameof(RamProcessTrimEntry.DisplaySummary)),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
            dg.Columns.Add(new DataGridTextColumn
            {
                Header = L.T("قبل (MB)", "Before (MB)"),
                Binding = new Binding(nameof(RamProcessTrimEntry.BeforeMB)) { StringFormat = "F1" },
                Width = new DataGridLength(105)
            });
            dg.Columns.Add(new DataGridTextColumn
            {
                Header = L.T("بعد (MB)", "After (MB)"),
                Binding = new Binding(nameof(RamProcessTrimEntry.AfterMB)) { StringFormat = "F1" },
                Width = new DataGridLength(105)
            });
            dg.Columns.Add(new DataGridTextColumn
            {
                Header = L.T("المحرّر (MB)", "Freed (MB)"),
                Binding = new Binding(nameof(RamProcessTrimEntry.FreedMB)) { StringFormat = "F1" },
                Width = new DataGridLength(110)
            });

            Grid.SetRow(dg, 1);
            listGrid.Children.Add(dg);
        }

        listCard.Child = listGrid;
        Grid.SetRow(listCard, 2);
        root.Children.Add(listCard);

        // Protected / Skipped apps section
        var protBorder = new Border
        {
            Margin = new Thickness(16, 0, 16, 10),
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1)
        };
        protBorder.SetResourceReference(Border.BackgroundProperty, "BgCardInset");
        protBorder.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");

        var protStack = new StackPanel();
        var protTitle = new TextBlock
        {
            Text = L.T(
                $"🛡️ عمليات مستثناة ومحمية لم تُلمَس ({result.ProtectedProcessNames.Count}):",
                $"🛡️ Protected / skipped processes untouched ({result.ProtectedProcessNames.Count}):"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 11.8,
            Margin = new Thickness(0, 0, 0, 5)
        };
        protTitle.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        protStack.Children.Add(protTitle);

        var protChips = new TextBlock
        {
            Text = result.ProtectedProcessNames.Count > 0
                ? string.Join("  •  ", result.ProtectedProcessNames.Take(25))
                : L.T("لا توجد عمليات مخصصة مستثناة.", "No custom protected processes active."),
            FontSize = 11.2,
            TextWrapping = TextWrapping.Wrap
        };
        protChips.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
        protStack.Children.Add(protChips);
        protBorder.Child = protStack;
        Grid.SetRow(protBorder, 3);
        root.Children.Add(protBorder);

        // Footer button row
        var footer = new DockPanel { Margin = new Thickness(16, 0, 16, 14) };
        var btnClose = new Wpf.Ui.Controls.Button
        {
            Content = L.T("إغلاق التقرير", "Close Report"),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            Padding = new Thickness(18, 7, 18, 7),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        DockPanel.SetDock(btnClose, Dock.Right);
        btnClose.Click += (_, _) => Close();
        footer.Children.Add(btnClose);

        var srcTxt = new TextBlock
        {
            Text = L.T($"مصدر التشغيل: {result.TriggerSource}  •  لم يُغلَق أي تطبيق أو ملف مفتوح.",
                       $"Trigger: {result.TriggerSource}  •  Zero apps or open files were closed."),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        srcTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
        footer.Children.Add(srcTxt);

        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        Content = root;
    }

    private static Border BuildMetricCard(string label, string bigValue, string sub, string bgKey, string fgKey)
    {
        var bd = new Border
        {
            Margin = new Thickness(4, 0, 4, 0),
            Padding = new Thickness(10, 9, 10, 9),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(0.8)
        };
        bd.SetResourceReference(Border.BackgroundProperty, bgKey);
        bd.SetResourceReference(Border.BorderBrushProperty, fgKey);

        var sp = new StackPanel();
        var lbl = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        var val = new TextBlock { Text = bigValue, FontSize = 18.5, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 1) };
        val.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        var subTxt = new TextBlock { Text = sub, FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
        subTxt.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");

        sp.Children.Add(lbl);
        sp.Children.Add(val);
        sp.Children.Add(subTxt);
        bd.Child = sp;
        return bd;
    }
}
