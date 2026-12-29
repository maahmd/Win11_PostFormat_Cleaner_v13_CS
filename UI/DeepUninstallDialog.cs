using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Button = Wpf.Ui.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Win11Cleaner.UI;

/// <summary>
/// Revo-style Deep Uninstaller &amp; Leftover Cleaner Mica Dialog.
/// Supports:
/// - Mode A: Uninstall an installed app (with RestartManager check) then scan leftovers
/// - Mode B: Scan leftovers of an already-removed app by name / optional folder
/// - 3 Scan Modes: Safe / Moderate (Recommended) / Deep
/// - Confidence-based auto-selection (High 🟢 auto-checked; Review 🟡 unchecked)
/// - Recycle Bin deletion + automatic .reg Undo backup enabled by default
/// </summary>
public sealed class DeepUninstallDialog : FluentWindow
{
    private readonly Window _owner;
    private readonly Action<string>? _log;
    private readonly IReadOnlyList<ManagedPackageItem> _allInstalled;
    private UninstallTargetSnapshot? _snapshot;
    private readonly bool _isOrphanMode;
    private bool _uninstallStepDone;

    private readonly ObservableCollection<LeftoverJunkItem> _items = new();
    private readonly ComboBox _cmbScanMode;
    private readonly CheckBox _chkSilent;
    private readonly CheckBox _chkRecycleBin;
    private readonly CheckBox _chkBackupReg;
    private readonly TextBox _txtOrphanName;
    private readonly TextBox _txtOrphanFolder;
    private readonly TextBlock _txtStatus;
    private readonly TextBlock _txtCounts;
    private readonly Button _btnPrimaryAction;
    private readonly Button _btnRescan;
    private readonly Button _btnSelectHigh;
    private readonly Button _btnSelectAll;
    private readonly Button _btnClearAll;
    private readonly StackPanel _panelOrphanInputs;
    private readonly StackPanel _panelUninstallOpts;
    private readonly ListBox _lstLeftovers;

    public bool DidCleanSomething { get; private set; }
    public bool DidRunUninstaller { get; private set; }

    public DeepUninstallDialog(
        Window owner,
        ManagedPackageItem? targetApp,
        IReadOnlyList<ManagedPackageItem> allInstalled,
        Action<string>? log)
    {
        _owner = owner;
        _allInstalled = allInstalled;
        _log = log;
        _isOrphanMode = targetApp == null;
        if (targetApp != null)
            _snapshot = DeepUninstallerService.CreatePreUninstallSnapshot(targetApp);

        Owner = owner;
        Width = 820;
        Height = 640;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowBackdropType = WindowBackdropType.Mica;
        WindowCornerPreference = WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        FlowDirection = owner.FlowDirection;
        FontFamily = owner.FontFamily;
        Title = _isOrphanMode
            ? L.T("فحص مخلفات برنامج محذوف مسبقاً", "Scan Leftovers of Removed App")
            : L.T($"إلغاء تثبيت عميق — {targetApp!.Name}", $"Deep Uninstall — {targetApp!.Name}");
        WindowBoundsHelper.AttachResponsiveDialogBounds(this, owner);

        Brush ResBrush(string key, string fallbackHex) =>
            owner.Resources[key] as Brush ?? (SolidColorBrush)new BrushConverter().ConvertFromString(fallbackHex)!;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new TitleBar
        {
            Title = Title,
            ShowMinimize = false,
            ShowMaximize = true,
            ShowClose = true,
            Height = 36
        };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        // Top Controls Card
        var topCard = new Border
        {
            Margin = new Thickness(16, 6, 16, 8),
            Padding = new Thickness(14, 11, 14, 11),
            CornerRadius = new CornerRadius(11),
            Background = ResBrush("BgCard", "#BC1A1E29"),
            BorderBrush = ResBrush("BorderCard", "#28FFFFFF"),
            BorderThickness = new Thickness(1)
        };
        var topStack = new StackPanel();

        // Orphan input fields (shown when scanning an already-removed app)
        _panelOrphanInputs = new StackPanel { Visibility = _isOrphanMode ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        var orphanRow = new Grid();
        orphanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        orphanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        orphanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        orphanRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _txtOrphanName = new TextBox { PlaceholderText = L.T("اسم البرنامج المحذوف (مثال: Discord)", "Removed app name (e.g. Discord)") };
        Grid.SetColumn(_txtOrphanName, 0);
        orphanRow.Children.Add(_txtOrphanName);

        _txtOrphanFolder = new TextBox { PlaceholderText = L.T("مجلد التثبيت القديم (اختياري)", "Old install folder (optional)") };
        Grid.SetColumn(_txtOrphanFolder, 2);
        orphanRow.Children.Add(_txtOrphanFolder);

        var btnBrowse = new Button
        {
            Icon = new SymbolIcon(SymbolRegular.FolderOpen24),
            Content = L.T("استعراض", "Browse"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        btnBrowse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = L.T("اختر مجلد البرنامج القديم", "Select old app folder") };
            if (dlg.ShowDialog() == true) _txtOrphanFolder.Text = dlg.FolderName;
        };
        Grid.SetColumn(btnBrowse, 3);
        orphanRow.Children.Add(btnBrowse);
        _panelOrphanInputs.Children.Add(orphanRow);
        topStack.Children.Add(_panelOrphanInputs);

        // Pre-uninstall summary (Mode A)
        _panelUninstallOpts = new StackPanel { Visibility = _isOrphanMode ? Visibility.Collapsed : Visibility.Visible, Margin = new Thickness(0, 0, 0, 8) };
        if (_snapshot != null)
        {
            _panelUninstallOpts.Children.Add(new TextBlock
            {
                Text = L.T(
                    $"البرنامج: {_snapshot.DisplayName}  •  المصدر: {_snapshot.Source}  •  الناشر: {(string.IsNullOrEmpty(_snapshot.Publisher) ? "—" : _snapshot.Publisher)}",
                    $"App: {_snapshot.DisplayName}  •  Source: {_snapshot.Source}  •  Publisher: {(string.IsNullOrEmpty(_snapshot.Publisher) ? "—" : _snapshot.Publisher)}"),
                Foreground = ResBrush("FgPrimary", "#F4F6FB"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(_snapshot.InstallLocation))
            {
                _panelUninstallOpts.Children.Add(new TextBlock
                {
                    Text = L.T($"المسار المُلتقَط قبل الحذف: {_snapshot.InstallLocation}", $"Pre-uninstall path snapshot: {_snapshot.InstallLocation}"),
                    Foreground = ResBrush("FgSecondary", "#9CA6BA"),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 2, 0, 4),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }
        _chkSilent = new CheckBox
        {
            Content = L.T("تشغيل مزيل التثبيت الرسمي بالوضع الصامت (موصى به — ألغِ التحديد إذا أردت رؤية نافذة البرنامج)", "Run official uninstaller silently (recommended — uncheck to see app wizard)"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 2, 0, 0)
        };
        _panelUninstallOpts.Children.Add(_chkSilent);
        topStack.Children.Add(_panelUninstallOpts);

        // Scan mode bar
        var modeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        modeRow.Children.Add(new TextBlock
        {
            Text = L.T("مستوى فحص المخلفات:", "Leftover scan mode:"),
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 4)
        });
        _cmbScanMode = new ComboBox { Width = 230, Margin = new Thickness(0, 0, 10, 4) };
        _cmbScanMode.Items.Add(L.T("آمن (المخلفات المباشرة فقط)", "Safe (Direct leftovers only)"));
        _cmbScanMode.Items.Add(L.T("متوازن — موصى به (Moderate)", "Moderate — Recommended"));
        _cmbScanMode.Items.Add(L.T("عميق (شامل — مع مراجعة الناشر)", "Deep (Thorough incl. publisher)"));
        _cmbScanMode.SelectedIndex = 1;
        modeRow.Children.Add(_cmbScanMode);

        _btnRescan = new Button
        {
            Icon = new SymbolIcon(SymbolRegular.ArrowSync24),
            Content = _isOrphanMode ? L.T("بدء الفحص الآن", "Start Scan") : L.T("فحص المخلفات الآن", "Scan Leftovers"),
            Appearance = ControlAppearance.Primary,
            Margin = new Thickness(0, 0, 8, 4)
        };
        _btnRescan.Click += async (_, _) => await RunScanAsync();
        modeRow.Children.Add(_btnRescan);
        topStack.Children.Add(modeRow);

        topCard.Child = topStack;
        Grid.SetRow(topCard, 1);
        root.Children.Add(topCard);

        // Selection & Status Strip
        var strip = new DockPanel { Margin = new Thickness(18, 0, 18, 8) };
        var selBtns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(selBtns, Dock.Right);

        _btnSelectHigh = new Button
        {
            Content = L.T("تحديد الثقة العالية 🟢", "Select High 🟢"),
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(9, 4, 9, 4),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 6, 0)
        };
        _btnSelectHigh.Click += (_, _) =>
        {
            foreach (var it in _items) it.Selected = it.Confidence == LeftoverConfidence.High;
            UpdateCounts();
        };
        selBtns.Children.Add(_btnSelectHigh);

        _btnSelectAll = new Button
        {
            Content = L.T("تحديد الكل", "Select All"),
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(9, 4, 9, 4),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 6, 0)
        };
        _btnSelectAll.Click += (_, _) => { foreach (var it in _items) it.Selected = true; UpdateCounts(); };
        selBtns.Children.Add(_btnSelectAll);

        _btnClearAll = new Button
        {
            Content = L.T("إلغاء الكل", "Clear All"),
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(9, 4, 9, 4),
            FontSize = 11.5
        };
        _btnClearAll.Click += (_, _) => { foreach (var it in _items) it.Selected = false; UpdateCounts(); };
        selBtns.Children.Add(_btnClearAll);
        strip.Children.Add(selBtns);

        var statStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _txtStatus = new TextBlock
        {
            Text = _isOrphanMode
                ? L.T("أدخل اسم البرنامج المحذوف ثم اضغط «بدء الفحص الآن».", "Enter the removed app name and click 'Start Scan'.")
                : L.T("جاهز — سيُشغَّل مزيل التثبيت الرسمي أولاً ثم يُفحص كل ما تبقّى من مخلفات.", "Ready — official uninstaller runs first, then leftovers are scanned automatically."),
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        _txtCounts = new TextBlock
        {
            Text = "",
            Foreground = ResBrush("FgSecondary", "#9CA6BA"),
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 0)
        };
        statStack.Children.Add(_txtStatus);
        statStack.Children.Add(_txtCounts);
        strip.Children.Add(statStack);
        Grid.SetRow(strip, 2);
        root.Children.Add(strip);

        // Single-click Leftover List
        _lstLeftovers = new ListBox
        {
            Margin = new Thickness(16, 0, 16, 8),
            Background = ResBrush("BgConsole", "#E00E1118"),
            BorderBrush = ResBrush("BorderCard", "#28FFFFFF"),
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _items,
            ItemTemplate = BuildItemTemplate(ResBrush)
        };
        Grid.SetRow(_lstLeftovers, 3);
        root.Children.Add(_lstLeftovers);

        // Footer safety switches + Primary button
        var footer = new StackPanel { Margin = new Thickness(16, 0, 16, 14) };
        _chkRecycleBin = new CheckBox
        {
            Content = L.T("إرسال الملفات والمجلدات إلى سلة المحذوفات (Recycle Bin) — آمن وقابل للاسترجاع", "Send deleted files/folders to Recycle Bin (recoverable safety net)"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 0, 0, 3)
        };
        _chkBackupReg = new CheckBox
        {
            Content = L.T("أخذ نسخة احتياطية تراجعية (.reg) لمفاتيح الريجستري قبل الحذف في Backups\\Uninstall_Undo", "Auto-backup registry keys (.reg) to Backups\\Uninstall_Undo before deleting"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        footer.Children.Add(_chkRecycleBin);
        footer.Children.Add(_chkBackupReg);

        var btnRow = new DockPanel();
        var btnClose = new Button
        {
            Content = L.T("إغلاق", "Close"),
            Appearance = ControlAppearance.Secondary,
            Padding = new Thickness(16, 7, 16, 7)
        };
        btnClose.Click += (_, _) => Close();
        DockPanel.SetDock(btnClose, Dock.Left);
        btnRow.Children.Add(btnClose);

        _btnPrimaryAction = new Button
        {
            Icon = new SymbolIcon(_isOrphanMode ? SymbolRegular.DeleteDismiss20 : SymbolRegular.Broom24),
            Content = _isOrphanMode
                ? L.T("تنظيف المخلفات المحددة الآن", "Clean Selected Leftovers")
                : L.T("بدء الإزالة الرسمية ثم فحص المخلفات", "Uninstall & Scan Leftovers"),
            Appearance = ControlAppearance.Danger,
            Padding = new Thickness(18, 7, 18, 7),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _btnPrimaryAction.Click += async (_, _) => await HandlePrimaryActionAsync();
        btnRow.Children.Add(_btnPrimaryAction);
        footer.Children.Add(btnRow);

        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        Content = root;
    }

    private DataTemplate BuildItemTemplate(Func<string, string, Brush> resBrush)
    {
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(8, 6, 8, 6));
        borderFactory.SetValue(Border.MarginProperty, new Thickness(0, 2, 0, 2));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        borderFactory.SetValue(Border.BackgroundProperty, resBrush("RowDefaultBg", "#08FFFFFF"));

        var grid = new FrameworkElementFactory(typeof(Grid));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition)); c0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition)); c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition)); c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        grid.AppendChild(c0);
        grid.AppendChild(c1);
        grid.AppendChild(c2);

        var chk = new FrameworkElementFactory(typeof(CheckBox));
        chk.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(LeftoverJunkItem.Selected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        chk.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chk.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        chk.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((_, _) => UpdateCounts()));
        chk.SetValue(Grid.ColumnProperty, 0);
        grid.AppendChild(chk);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        var topLine = new FrameworkElementFactory(typeof(TextBlock));
        topLine.SetBinding(TextBlock.TextProperty, new Binding(nameof(LeftoverJunkItem.DisplayPath)));
        topLine.SetValue(TextBlock.ForegroundProperty, resBrush("FgPrimary", "#F4F6FB"));
        topLine.SetValue(TextBlock.FontSizeProperty, 12.0);
        topLine.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        topLine.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        stack.AppendChild(topLine);

        var subLine = new FrameworkElementFactory(typeof(TextBlock));
        var mb = new MultiBinding { StringFormat = "{0}  •  {1}  •  {2}  •  {3}" };
        mb.Bindings.Add(new Binding(nameof(LeftoverJunkItem.ConfidenceLabel)));
        mb.Bindings.Add(new Binding(nameof(LeftoverJunkItem.CategoryLabel)));
        mb.Bindings.Add(new Binding(nameof(LeftoverJunkItem.SizeText)));
        mb.Bindings.Add(new Binding(nameof(LeftoverJunkItem.ReasonText)));
        subLine.SetBinding(TextBlock.TextProperty, mb);
        subLine.SetValue(TextBlock.ForegroundProperty, resBrush("FgSecondary", "#9CA6BA"));
        subLine.SetValue(TextBlock.FontSizeProperty, 11.0);
        stack.AppendChild(subLine);

        stack.SetValue(Grid.ColumnProperty, 1);
        grid.AppendChild(stack);

        var btnOpen = new FrameworkElementFactory(typeof(Button));
        btnOpen.SetValue(ContentControl.ContentProperty, L.T("فتح", "Open"));
        btnOpen.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        btnOpen.SetValue(Control.PaddingProperty, new Thickness(8, 3, 8, 3));
        btnOpen.SetValue(Control.FontSizeProperty, 11.0);
        btnOpen.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is FrameworkElement fe && fe.DataContext is LeftoverJunkItem item)
            {
                try
                {
                    if (item.Kind == LeftoverKind.Folder && Directory.Exists(item.PathOrKey))
                        System.Diagnostics.Process.Start("explorer.exe", $"\"{item.PathOrKey}\"");
                    else if ((item.Kind == LeftoverKind.File || item.Kind == LeftoverKind.Shortcut) && File.Exists(item.PathOrKey))
                        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{item.PathOrKey}\"");
                    else
                        Clipboard.SetText(item.DisplayPath);
                }
                catch { }
            }
        }));
        btnOpen.SetValue(Grid.ColumnProperty, 2);
        grid.AppendChild(btnOpen);

        borderFactory.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand);
        borderFactory.AddHandler(UIElement.MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((s, ev) =>
        {
            if (ev.OriginalSource is DependencyObject dep)
            {
                for (DependencyObject? cur = dep; cur != null && cur != s; cur = VisualTreeHelper.GetParent(cur))
                {
                    if (cur is System.Windows.Controls.Primitives.ButtonBase)
                        return;
                }
            }
            if (s is FrameworkElement fe && fe.DataContext is LeftoverJunkItem rowItem)
            {
                rowItem.Selected = !rowItem.Selected;
                UpdateCounts();
                ev.Handled = true;
            }
        }));
        borderFactory.AppendChild(grid);
        return new DataTemplate { VisualTree = borderFactory };
    }

    private void SetControlsEnabled(bool enabled)
    {
        _btnPrimaryAction.IsEnabled = enabled;
        _btnRescan.IsEnabled = enabled;
        _btnSelectHigh.IsEnabled = enabled;
        _btnSelectAll.IsEnabled = enabled;
        _btnClearAll.IsEnabled = enabled;
    }

    private async Task HandlePrimaryActionAsync()
    {
        if (!_isOrphanMode && !_uninstallStepDone && _snapshot != null)
        {
            // Check RestartManager for running/locked app processes before uninstalling!
            var running = RestartManagerHelper.FindRunningProcessesForApp(_snapshot.InstallLocation, _snapshot.KnownExecutableNames);
            if (running.Count > 0)
            {
                string procList = string.Join("\n", running.Select(r => $"• {r.ProcessName} (PID {r.ProcessId})"));
                var ans = MessageBox.Show(this,
                    L.T($"البرنامج يعمل حالياً في الخلفية:\n{procList}\n\nهل تريد إغلاقه بأمان الآن قبل بدء الإزالة العميقة؟",
                        $"This app is currently running:\n{procList}\n\nClose it safely before deep uninstall?"),
                    L.T("تنبيه — البرنامج مفتوح", "App Currently Running"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (ans == MessageBoxResult.Cancel) return;
                if (ans == MessageBoxResult.Yes)
                    await RestartManagerHelper.CloseProcessesSafelyAsync(running, _log);
            }

            SetControlsEnabled(false);
            _txtStatus.Text = L.T("جارٍ تشغيل مزيل التثبيت الرسمي...", "Running official uninstaller...");
            bool silent = _chkSilent.IsChecked == true;
            await DeepUninstallerService.RunOfficialUninstallerAsync(_snapshot, silent, _log);
            DidRunUninstaller = true;
            _uninstallStepDone = true;

            await RunScanAsync();
            _btnPrimaryAction.Content = L.T("حذف المخلفات المحددة وتنظيف الجهاز", "Clean Selected Leftovers");
            SetControlsEnabled(true);
            return;
        }

        // Clean selected leftovers
        var selected = _items.Where(i => i.Selected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this,
                L.T("لم يتم تحديد أي مخلفات للحذف.", "No leftovers selected for deletion."),
                L.T("معلومة", "Info"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show(this,
                L.T($"سيتم تنظيف {selected.Count} مخلف محدد (الملفات إلى سلة المحذوفات: {(_chkRecycleBin.IsChecked == true ? "نعم" : "لا")} | نسخة .reg احتياطية: {(_chkBackupReg.IsChecked == true ? "نعم" : "لا")}).\n\nمتابعة؟",
                    $"Clean {selected.Count} selected leftover(s)? (Recycle Bin: {(_chkRecycleBin.IsChecked == true ? "Yes" : "No")} | .reg Undo Backup: {(_chkBackupReg.IsChecked == true ? "Yes" : "No")})"),
                L.T("تأكيد تنظيف المخلفات", "Confirm Leftover Cleanup"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        SetControlsEnabled(false);
        _txtStatus.Text = L.T("جارٍ تنظيف المخلفات المحددة بأمان...", "Cleaning selected leftovers safely...");
        string appName = _snapshot?.DisplayName ?? _txtOrphanName.Text.Trim();
        var (cleaned, undoDir, cleanedItems) = await DeepUninstallerService.CleanSelectedLeftoversAsync(
            appName, selected, _chkRecycleBin.IsChecked == true, _chkBackupReg.IsChecked == true, _log);

        if (cleaned > 0) DidCleanSomething = true;
        foreach (var s in cleanedItems) _items.Remove(s);
        UpdateCounts();

        _txtStatus.Text = L.T(
            $"اكتمل التنظيف! تم حذف {cleaned} من أصل {selected.Count} مخلف بنجاح." + (undoDir != null ? " (تم حفظ نسخة .reg)" : ""),
            $"Cleanup complete! Removed {cleaned} of {selected.Count} item(s)." + (undoDir != null ? " (.reg backup saved)" : ""));
        SetControlsEnabled(true);

        if (_items.Count == 0)
        {
            MessageBox.Show(this,
                L.T($"🎉 الجهاز نظيف تماماً من مخلفات {appName}!\nتم تنظيف {cleaned} بند بنجاح.",
                    $"🎉 All leftovers for {appName} are cleaned!\nRemoved {cleaned} item(s)."),
                L.T("اكتملت الإزالة العميقة", "Deep Uninstall Complete"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async Task RunScanAsync()
    {
        if (_isOrphanMode)
        {
            string name = _txtOrphanName.Text.Trim();
            if (name.Length < 4)
            {
                MessageBox.Show(this,
                    L.T("أدخل اسماً من 4 أحرف على الأقل للبرنامج المحذوف.", "Enter at least 4 characters for the removed app name."),
                    L.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _snapshot = DeepUninstallerService.CreateManualOrphanSnapshot(name, _txtOrphanFolder.Text.Trim());
        }

        if (_snapshot == null) return;
        SetControlsEnabled(false);
        _txtStatus.Text = L.T("جارٍ الفحص العميق للملفات والريجستري والاختصارات...", "Deep-scanning files, registry, shortcuts & startup...");
        var mode = (LeftoverScanMode)Math.Clamp(_cmbScanMode.SelectedIndex, 0, 2);

        var remaining = _isOrphanMode
            ? _allInstalled
            : _allInstalled.Where(a => !a.Name.Equals(_snapshot.DisplayName, StringComparison.OrdinalIgnoreCase)).ToList();

        var found = await DeepUninstallerService.ScanLeftoversAsync(_snapshot, mode, remaining, _log);
        _items.Clear();
        foreach (var f in found) _items.Add(f);
        UpdateCounts();

        _txtStatus.Text = found.Count == 0
            ? L.T("🎉 لم يُعثر على أي مخلفات متبقية لهذا البرنامج!", "🎉 No leftover files or registry entries found!")
            : L.T("تم الفحص! المخلفات ذات الثقة العالية (🟢) محددة تلقائياً وجاهزة للتنظيف.", "Scan finished! High-confidence (🟢) items are auto-checked.");
        SetControlsEnabled(true);
    }

    private void UpdateCounts()
    {
        int high = _items.Count(i => i.Confidence == LeftoverConfidence.High);
        int rev = _items.Count - high;
        int sel = _items.Count(i => i.Selected);
        double totalMb = _items.Where(i => i.Selected && i.Kind is LeftoverKind.Folder or LeftoverKind.File or LeftoverKind.Shortcut)
                               .Sum(i => i.SizeBytes) / (1024.0 * 1024.0);
        _txtCounts.Text = L.T(
            $"الإجمالي: {_items.Count}  |  🟢 ثقة عالية: {high}  |  🟡 للمراجعة: {rev}  |  المحدد للحذف: {sel} ({totalMb:F1} MB)",
            $"Total: {_items.Count}  |  🟢 High: {high}  |  🟡 Review: {rev}  |  Selected: {sel} ({totalMb:F1} MB)");
    }
}
