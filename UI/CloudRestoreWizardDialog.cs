using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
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
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Win11Cleaner.UI;

/// <summary>
/// Interactive Post-Format Selective Restore Wizard.
/// Auto-selects the newest dated backup from Google Drive / GitHub Private Gist / Local Snapshots,
/// lets the user review and pick EXACTLY what settings, tweaks, and .ubundle apps to restore &amp; install,
/// and asks for final explicit confirmation before executing anything!
/// </summary>
public sealed class CloudRestoreWizardDialog : FluentWindow
{
    public sealed class RestoreAppRow : INotifyPropertyChanged
    {
        private bool _selected;
        public bool Selected
        {
            get => _selected;
            set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
        }
        public UbundlePackageEntry Entry { get; init; } = new();
        public bool AlreadyInstalled { get; init; }
        public string DisplayTitle => $"{Entry.Name}  ({Entry.Id})";
        public string MetaLine => AlreadyInstalled
            ? L.T($"المصدر: {Entry.Source}  •  مثبّت مسبقاً على هذا الجهاز ✓", $"Source: {Entry.Source}  •  Already installed on this PC ✓")
            : L.T($"المصدر: {Entry.Source}  •  الإصدار: {(string.IsNullOrWhiteSpace(Entry.Version) ? "الأحدث" : Entry.Version)}  •  جاهز للتثبيت",
                  $"Source: {Entry.Source}  •  Version: {(string.IsNullOrWhiteSpace(Entry.Version) ? "Latest" : Entry.Version)}  •  Ready to install");

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? p = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    private readonly AppSettings _settings;
    private readonly HashSet<string> _currentlyInstalledIds;
    private readonly Action<string>? _log;
    private readonly List<CloudSnapshotEntry> _snapshots;

    private readonly ComboBox _cmbDeviceFilter;
    private readonly ComboBox _cmbSnapshots;
    private readonly List<string> _deviceFilterKeys = new();
    private List<CloudSnapshotEntry> _visibleSnapshots = new();
    private bool _suppressSnapEvents;
    private readonly TextBlock _txtSummary;
    private readonly CheckBox _chkRestoreSettings;
    private readonly CheckBox _chkRestoreProfile;
    private readonly RadioButton _rbReviewProfile;
    private readonly RadioButton _rbApplyProfileNow;
    private readonly CheckBox _chkRestorePinned;
    private readonly CheckBox _chkInstallApps;
    private readonly TextBox _txtSearch;
    private readonly ObservableCollection<RestoreAppRow> _appRows = new();
    private readonly ICollectionView _appsView;
    private readonly Button _btnConfirm;

    public BackupArchivePayload? LoadedPayload { get; private set; }
    public SelectiveRestorePlan? ConfirmedPlan { get; private set; }

    public CloudRestoreWizardDialog(
        Window owner,
        AppSettings settings,
        List<CloudSnapshotEntry> snapshots,
        IEnumerable<string> currentlyInstalledPackageIds,
        Action<string>? log)
    {
        _settings = settings;
        _snapshots = snapshots.OrderByDescending(s => s.CreatedAtSortKey).ToList();
        _currentlyInstalledIds = new HashSet<string>(currentlyInstalledPackageIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
        _log = log;

        Owner = owner;
        Width = 840;
        Height = 680;
        MinWidth = 660;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowBackdropType = WindowBackdropType.Mica;
        WindowCornerPreference = WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        FlowDirection = owner.FlowDirection;
        FontFamily = owner.FontFamily;
        Title = L.T("معالج الاستعادة الشاملة بعد الفرمتة (اختياري وتفاعلي)", "Interactive Post-Format Selective Restore Wizard");
        WindowBoundsHelper.AttachResponsiveDialogBounds(this, owner);

        Brush ResBrush(string key, string fallbackHex) =>
            owner.Resources[key] as Brush ?? (SolidColorBrush)new BrushConverter().ConvertFromString(fallbackHex)!;

        _appsView = CollectionViewSource.GetDefaultView(_appRows);
        _appsView.Filter = obj =>
        {
            if (obj is not RestoreAppRow r) return false;
            string q = (_txtSearch?.Text ?? "").Trim();
            if (string.IsNullOrEmpty(q)) return true;
            return r.Entry.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   r.Entry.Id.Contains(q, StringComparison.OrdinalIgnoreCase);
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new TitleBar { Title = Title, ShowMinimize = false, ShowMaximize = true, ShowClose = true, Height = 36 };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        // Snapshot Selector Card
        var snapCard = new Border
        {
            Margin = new Thickness(16, 6, 16, 8),
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(11),
            Background = ResBrush("BgCard", "#BC1A1E29"),
            BorderBrush = ResBrush("AccentBrush", "#3B82F6"),
            BorderThickness = new Thickness(1)
        };
        var snapStack = new StackPanel();
        snapStack.Children.Add(new TextBlock
        {
            Text = L.T("اختر الجهاز والنسخة الاحتياطية المؤرّخة (معزولة لكل جهاز على حدة داخل نفس الحساب 🖥️):",
                       "Filter by PC and select a dated snapshot (isolated per device on the same account 🖥️):"),
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            FontWeight = FontWeights.Bold,
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 6),
            TextWrapping = TextWrapping.Wrap
        });

        var filterRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lblFilter = new TextBlock
        {
            Text = L.T("الجهاز:", "Device:"),
            Foreground = ResBrush("FgSecondary", "#9CA6BA"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(lblFilter, 0);
        filterRow.Children.Add(lblFilter);

        _cmbDeviceFilter = new ComboBox { Margin = new Thickness(0, 0, 8, 0) };
        _deviceFilterKeys.Add("");
        _cmbDeviceFilter.Items.Add(L.T($"🌐 كل الأجهزة ({_snapshots.Count})", $"🌐 All PCs ({_snapshots.Count})"));

        string thisPc = Environment.MachineName;
        var distinctPcs = _snapshots
            .GroupBy(s => string.IsNullOrWhiteSpace(s.MachineName) ? "PC" : s.MachineName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Key.Equals(thisPc, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(g => g.Max(x => x.CreatedAtSortKey))
            .ToList();

        int thisPcFilterIndex = 0;
        foreach (var grp in distinctPcs)
        {
            bool isThis = grp.Key.Equals(thisPc, StringComparison.OrdinalIgnoreCase);
            _deviceFilterKeys.Add(grp.Key);
            string label = isThis
                ? L.T($"🖥️ هذا الجهاز — {grp.Key} ({grp.Count()})", $"🖥️ This PC — {grp.Key} ({grp.Count()})")
                : $"💻 {grp.Key} ({grp.Count()})";
            _cmbDeviceFilter.Items.Add(label);
            if (isThis) thisPcFilterIndex = _deviceFilterKeys.Count - 1;
        }
        _cmbDeviceFilter.SelectionChanged += (_, _) => PopulateFilteredSnapshots(autoLoadFirst: true);
        Grid.SetColumn(_cmbDeviceFilter, 1);
        filterRow.Children.Add(_cmbDeviceFilter);

        var btnPickLocal = new Button
        {
            Icon = new SymbolIcon(SymbolRegular.FolderOpen24),
            Content = L.T("فتح ملف .zip / .ubundle...", "Open .zip / .ubundle...")
        };
        btnPickLocal.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Filter = "WinMax Backup / UniGetUI Bundle (*.zip;*.ubundle)|*.zip;*.ubundle|All Files (*.*)|*.*",
                InitialDirectory = Directory.Exists(RuntimePaths.SnapshotsDir) ? RuntimePaths.SnapshotsDir : RuntimePaths.BaseDir
            };
            if (dlg.ShowDialog() == true) LoadFromLocalFile(dlg.FileName);
        };
        Grid.SetColumn(btnPickLocal, 2);
        filterRow.Children.Add(btnPickLocal);
        snapStack.Children.Add(filterRow);

        _cmbSnapshots = new ComboBox();
        _cmbSnapshots.SelectionChanged += async (_, _) =>
        {
            if (_suppressSnapEvents) return;
            if (_cmbSnapshots.SelectedIndex >= 0 && _cmbSnapshots.SelectedIndex < _visibleSnapshots.Count)
                await LoadSnapshotAsync(_visibleSnapshots[_cmbSnapshots.SelectedIndex]);
        };
        snapStack.Children.Add(_cmbSnapshots);

        _txtSummary = new TextBlock
        {
            Text = L.T("جارٍ فحص محتويات النسخة...", "Inspecting backup contents..."),
            Foreground = ResBrush("FgSecondary", "#9CA6BA"),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        snapStack.Children.Add(_txtSummary);
        snapCard.Child = snapStack;
        Grid.SetRow(snapCard, 1);
        root.Children.Add(snapCard);

        // Selective Restore Checkboxes Card
        var optsCard = new Border
        {
            Margin = new Thickness(16, 0, 16, 8),
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(11),
            Background = ResBrush("BgCard", "#BC1A1E29"),
            BorderBrush = ResBrush("BorderCard", "#28FFFFFF"),
            BorderThickness = new Thickness(1)
        };
        var optsStack = new StackPanel();
        optsStack.Children.Add(new TextBlock
        {
            Text = L.T("اختر بدقة ما تريد استعادته وتطبيقه على جهازك الجديد:", "Choose exactly what to restore and apply to this PC:"),
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 6)
        });
        _chkRestoreSettings = new CheckBox
        {
            Content = L.T("1. استعادة إعدادات وضبط البرنامج (اللغة، خيار Explorer، جداول التنظيف والتحديث والنسخ، قائمة ألعاب الرام)", "1. Restore app settings (language, Explorer option, schedules, RAM watcher list)"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 2, 0, 4)
        };
        _chkRestoreProfile = new CheckBox
        {
            Content = L.T("2. استعادة بروفايل الأقفال وتعديلات النظام (39 تويك) وقائمة AppX", "2. Restore Policies, 39 System Tweaks & AppX removal profile"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 2, 0, 2)
        };
        var profModeStack = new StackPanel { Margin = new Thickness(24, 0, 0, 4) };
        _rbReviewProfile = new RadioButton
        {
            Content = L.T("تحديدها في واجهة البرنامج فقط لأراجعها بنفسي قبل التطبيق (موصى به وآمن)", "Load into UI checkboxes for review before applying (recommended & safe)"),
            IsChecked = true,
            Foreground = ResBrush("FgSecondary", "#9CA6BA"),
            Margin = new Thickness(0, 1, 0, 1)
        };
        _rbApplyProfileNow = new RadioButton
        {
            Content = L.T("تطبيق الأقفال وتعديلات النظام على الجهاز فوراً بعد التأكيد", "Apply policies & selected system tweaks immediately after confirmation"),
            Foreground = ResBrush("FgSecondary", "#9CA6BA"),
            Margin = new Thickness(0, 1, 0, 1)
        };
        profModeStack.Children.Add(_rbReviewProfile);
        profModeStack.Children.Add(_rbApplyProfileNow);

        _chkRestorePinned = new CheckBox
        {
            Content = L.T("3. استعادة قائمة البرامج المثبّتة/المتجاهَلة من التحديث (Pin / Ignore)", "3. Restore Pinned/Ignored app update list"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 2, 0, 4)
        };
        _chkInstallApps = new CheckBox
        {
            Content = L.T("4. تثبيت البرامج المحددة بالأسفل من ملف apps.ubundle (عبر WinGet / Microsoft Store)", "4. Install checked apps below from apps.ubundle (WinGet / Microsoft Store)"),
            IsChecked = true,
            Foreground = ResBrush("FgPrimary", "#F4F6FB"),
            Margin = new Thickness(0, 2, 0, 4)
        };

        optsStack.Children.Add(_chkRestoreSettings);
        optsStack.Children.Add(_chkRestoreProfile);
        optsStack.Children.Add(profModeStack);
        optsStack.Children.Add(_chkRestorePinned);
        optsStack.Children.Add(_chkInstallApps);

        // Search & Quick Select row for apps
        var appsBar = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var qBtns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(qBtns, Dock.Right);
        var btnNotInst = new Button { Content = L.T("غير المثبّت فقط", "Missing Only"), Appearance = ControlAppearance.Secondary, Padding = new Thickness(8, 3, 8, 3), FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        btnNotInst.Click += (_, _) => { foreach (var r in _appRows) r.Selected = !r.AlreadyInstalled; };
        var btnAll = new Button { Content = L.T("الكل", "All"), Appearance = ControlAppearance.Secondary, Padding = new Thickness(8, 3, 8, 3), FontSize = 11.5, Margin = new Thickness(0, 0, 5, 0) };
        btnAll.Click += (_, _) => { foreach (var r in _appRows) r.Selected = true; };
        var btnNone = new Button { Content = L.T("إلغاء", "None"), Appearance = ControlAppearance.Secondary, Padding = new Thickness(8, 3, 8, 3), FontSize = 11.5 };
        btnNone.Click += (_, _) => { foreach (var r in _appRows) r.Selected = false; };
        qBtns.Children.Add(btnNotInst);
        qBtns.Children.Add(btnAll);
        qBtns.Children.Add(btnNone);
        appsBar.Children.Add(qBtns);

        _txtSearch = new TextBox
        {
            PlaceholderText = L.T("ابحث في برامج النسخة الاحتياطية...", "Search apps inside backup..."),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _txtSearch.TextChanged += (_, _) => _appsView.Refresh();
        appsBar.Children.Add(_txtSearch);
        optsStack.Children.Add(appsBar);

        optsCard.Child = optsStack;
        Grid.SetRow(optsCard, 2);
        root.Children.Add(optsCard);

        // App checklist
        var lst = new ListBox
        {
            Margin = new Thickness(16, 0, 16, 8),
            Background = ResBrush("BgConsole", "#E00E1118"),
            BorderBrush = ResBrush("BorderCard", "#28FFFFFF"),
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _appsView,
            ItemTemplate = BuildAppRowTemplate(ResBrush)
        };
        Grid.SetRow(lst, 3);
        root.Children.Add(lst);

        // Footer
        var footer = new DockPanel { Margin = new Thickness(16, 0, 16, 14) };
        var btnCancel = new Button { Content = L.T("إلغاء", "Cancel"), Appearance = ControlAppearance.Secondary, Padding = new Thickness(16, 7, 16, 7) };
        btnCancel.Click += (_, _) => { DialogResult = false; Close(); };
        DockPanel.SetDock(btnCancel, Dock.Left);
        footer.Children.Add(btnCancel);

        _btnConfirm = new Button
        {
            Icon = new SymbolIcon(SymbolRegular.Checkmark16),
            Content = L.T("تأكيد وبدء الاستعادة المختارة الآن", "Confirm & Start Selective Restore"),
            Appearance = ControlAppearance.Success,
            Padding = new Thickness(18, 7, 18, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = false
        };
        _btnConfirm.Click += BtnConfirm_Click;
        footer.Children.Add(_btnConfirm);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        Content = root;

        Loaded += (_, _) =>
        {
            if (_snapshots.Count > 0)
            {
                _cmbDeviceFilter.SelectedIndex = thisPcFilterIndex;
                if (thisPcFilterIndex == 0)
                    PopulateFilteredSnapshots(autoLoadFirst: true);
            }
            else
            {
                _cmbDeviceFilter.SelectedIndex = 0;
                _txtSummary.Text = L.T("لم يُعثر على نسخ محفوظة بعد — يمكنك فتح ملف .zip أو .ubundle محلي من الزر بالأعلى.",
                                       "No cloud/local snapshots found yet — open a local .zip or .ubundle file above.");
            }
        };
    }

    private void PopulateFilteredSnapshots(bool autoLoadFirst)
    {
        int idx = _cmbDeviceFilter.SelectedIndex;
        string pcKey = (idx >= 0 && idx < _deviceFilterKeys.Count) ? _deviceFilterKeys[idx] : "";

        _visibleSnapshots = string.IsNullOrEmpty(pcKey)
            ? _snapshots.ToList()
            : _snapshots.Where(s => (string.IsNullOrWhiteSpace(s.MachineName) ? "PC" : s.MachineName)
                .Equals(pcKey, StringComparison.OrdinalIgnoreCase)).ToList();

        _suppressSnapEvents = true;
        _cmbSnapshots.Items.Clear();
        bool isCurrentPcFilter = !string.IsNullOrEmpty(pcKey) && pcKey.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < _visibleSnapshots.Count; i++)
        {
            string prefix = i == 0
                ? (isCurrentPcFilter ? L.T("🌟 الأحدث لهذا الجهاز: ", "🌟 Latest for this PC: ") : L.T("🌟 الأحدث: ", "🌟 Latest: "))
                : "";
            _cmbSnapshots.Items.Add(prefix + _visibleSnapshots[i].DisplayLabel);
        }
        _suppressSnapEvents = false;

        if (autoLoadFirst && _visibleSnapshots.Count > 0)
            _cmbSnapshots.SelectedIndex = 0;
    }

    private DataTemplate BuildAppRowTemplate(Func<string, string, Brush> resBrush)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 5, 8, 5));
        border.SetValue(Border.MarginProperty, new Thickness(0, 1, 0, 1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));

        var panel = new FrameworkElementFactory(typeof(DockPanel));
        var chk = new FrameworkElementFactory(typeof(CheckBox));
        chk.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(RestoreAppRow.Selected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        chk.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chk.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        panel.AppendChild(chk);

        var textStack = new FrameworkElementFactory(typeof(StackPanel));
        var t1 = new FrameworkElementFactory(typeof(TextBlock));
        t1.SetBinding(TextBlock.TextProperty, new Binding(nameof(RestoreAppRow.DisplayTitle)));
        t1.SetValue(TextBlock.ForegroundProperty, resBrush("FgPrimary", "#F4F6FB"));
        t1.SetValue(TextBlock.FontSizeProperty, 12.0);
        t1.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        textStack.AppendChild(t1);

        var t2 = new FrameworkElementFactory(typeof(TextBlock));
        t2.SetBinding(TextBlock.TextProperty, new Binding(nameof(RestoreAppRow.MetaLine)));
        t2.SetValue(TextBlock.ForegroundProperty, resBrush("FgSecondary", "#9CA6BA"));
        t2.SetValue(TextBlock.FontSizeProperty, 11.0);
        textStack.AppendChild(t2);

        panel.AppendChild(textStack);
        border.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand);
        border.AddHandler(UIElement.MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((s, ev) =>
        {
            if (ev.OriginalSource is DependencyObject dep)
            {
                for (DependencyObject? cur = dep; cur != null && cur != s; cur = VisualTreeHelper.GetParent(cur))
                {
                    if (cur is System.Windows.Controls.Primitives.ButtonBase)
                        return;
                }
            }
            if (s is FrameworkElement fe && fe.DataContext is RestoreAppRow row)
            {
                row.Selected = !row.Selected;
                ev.Handled = true;
            }
        }));
        border.AppendChild(panel);
        return new DataTemplate { VisualTree = border };
    }

    private async Task LoadSnapshotAsync(CloudSnapshotEntry entry)
    {
        _btnConfirm.IsEnabled = false;
        _txtSummary.Text = L.T($"جارٍ تحميل النسخة من {entry.ProviderLabel}...", $"Downloading snapshot from {entry.ProviderLabel}...");
        string? zipPath = await Task.Run(() => CloudBackupService.MaterializeSnapshotToLocalZipAsync(entry, _settings.CloudBackup, _log));
        if (string.IsNullOrEmpty(zipPath))
        {
            _txtSummary.Text = L.T("تعذّر تحميل هذه النسخة من السحابة.", "Failed to download this snapshot.");
            return;
        }
        LoadFromLocalFile(zipPath);
    }

    private void LoadFromLocalFile(string path)
    {
        var payload = CloudBackupService.ReadBackupArchive(path);
        if (payload == null)
        {
            _txtSummary.Text = L.T("تعذّر قراءة ملف النسخة الاحتياطية.", "Could not read backup archive.");
            _btnConfirm.IsEnabled = false;
            return;
        }

        LoadedPayload = payload;
        _appRows.Clear();
        foreach (var pkg in payload.Ubundle.packages.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            bool already = _currentlyInstalledIds.Contains(pkg.Id);
            _appRows.Add(new RestoreAppRow
            {
                Entry = pkg,
                AlreadyInstalled = already,
                Selected = !already // Smart default: auto-check only apps missing on the new PC!
            });
        }

        int missing = _appRows.Count(r => !r.AlreadyInstalled);
        _txtSummary.Text = L.T(
            $"تاريخ النسخة: {payload.Manifest.CreatedAtLocal}  •  الجهاز: {payload.Manifest.MachineName}  •  " +
            $"تعديلات النظام: {payload.Profile.SystemTweaks?.Count ?? 0}  •  برامج .ubundle: {_appRows.Count} (غير مثبّت حالياً: {missing})",
            $"Date: {payload.Manifest.CreatedAtLocal}  •  PC: {payload.Manifest.MachineName}  •  " +
            $"Tweaks: {payload.Profile.SystemTweaks?.Count ?? 0}  •  .ubundle apps: {_appRows.Count} (missing here: {missing})");
        _btnConfirm.IsEnabled = true;
    }

    private void BtnConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (LoadedPayload == null) return;

        var selectedApps = _chkInstallApps.IsChecked == true
            ? _appRows.Where(r => r.Selected).Select(r => r.Entry).ToList()
            : new List<UbundlePackageEntry>();

        string summary = L.T(
            $"هل أنت متأكد من تطبيق خطة الاستعادة التالية؟\n\n" +
            $"• استعادة إعدادات وضبط البرنامج: {(_chkRestoreSettings.IsChecked == true ? "نعم" : "لا")}\n" +
            $"• استعادة بروفايل الأقفال والتعديلات: {(_chkRestoreProfile.IsChecked == true ? (_rbApplyProfileNow.IsChecked == true ? "نعم (تطبيق فوري!)" : "نعم (للمراجعة في الواجهة)") : "لا")}\n" +
            $"• استعادة قائمة Pin/Ignore: {(_chkRestorePinned.IsChecked == true ? "نعم" : "لا")}\n" +
            $"• تثبيت برامج جديدة عبر WinGet/Store: {selectedApps.Count} برنامج\n\nمتابعة؟",
            $"Confirm this selective restore plan?\n\n" +
            $"• Restore app settings: {(_chkRestoreSettings.IsChecked == true ? "Yes" : "No")}\n" +
            $"• Restore policies & tweaks profile: {(_chkRestoreProfile.IsChecked == true ? (_rbApplyProfileNow.IsChecked == true ? "Yes (Apply NOW!)" : "Yes (Load for review)") : "No")}\n" +
            $"• Restore Pin/Ignore list: {(_chkRestorePinned.IsChecked == true ? "Yes" : "No")}\n" +
            $"• Install apps via WinGet/Store: {selectedApps.Count} app(s)\n\nProceed?");

        if (MessageBox.Show(this, summary, L.T("تأكيد الاستعادة الشاملة", "Confirm Selective Restore"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        ConfirmedPlan = new SelectiveRestorePlan
        {
            RestoreAppSettings = _chkRestoreSettings.IsChecked == true,
            RestoreProfileSelections = _chkRestoreProfile.IsChecked == true,
            ApplyProfileImmediately = _rbApplyProfileNow.IsChecked == true,
            RestorePinnedApps = _chkRestorePinned.IsChecked == true,
            SelectedPackagesToInstall = selectedApps
        };
        DialogResult = true;
        Close();
    }
}
