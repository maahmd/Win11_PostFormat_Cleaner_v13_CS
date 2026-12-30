using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Win11Cleaner.Core;
using Win11Cleaner.Models;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Win11Cleaner.UI;

public sealed class IgnoredEntryRow
{
    public string Kind { get; init; } = ""; // "APP_SESSION" | "APP_PERM" | "DRV_SESSION" | "DRV_PERM"
    public string Key { get; init; } = "";
    public string TypeLabel { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string ModeLabel { get; init; } = "";
}

/// <summary>
/// Modal dialog listing all currently ignored Software & Driver/BIOS updates (both session-only
/// and permanent) with 1-click Unignore and Restore All actions.
/// </summary>
public sealed class IgnoredUpdatesDialog : FluentWindow
{
    private readonly ObservableCollection<IgnoredEntryRow> _rows = new();
    private readonly Action<IgnoredEntryRow> _onUnignoreSingle;
    private readonly Action _onRestoreAll;
    private readonly TextBlock _emptyLabel;
    private readonly ListBox _listBox;

    public bool ChangedAny { get; private set; }

    public IgnoredUpdatesDialog(
        Window owner,
        IEnumerable<IgnoredEntryRow> entries,
        Action<IgnoredEntryRow> onUnignoreSingle,
        Action onRestoreAll)
    {
        _onUnignoreSingle = onUnignoreSingle;
        _onRestoreAll = onRestoreAll;

        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 650;
        Height = 460;
        MinWidth = 520;
        MinHeight = 360;
        ResizeMode = ResizeMode.CanResize;
        FlowDirection = L.IsEn ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        Title = L.T("إدارة التحديثات المتجاهَلة", "Manage Ignored Updates");

        foreach (var e in entries)
            _rows.Add(e);

        var root = new Grid { Margin = new Thickness(18, 14, 18, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new TextBlock
        {
            Text = L.T("🚫 التحديثات المتجاهَلة (البرامج والتعريفات)", "🚫 Ignored Updates (Apps & Drivers)"),
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        };
        header.SetResourceReference(ForegroundProperty, "AppTextPrimaryBrush");
        root.Children.Add(header);

        var sub = new TextBlock
        {
            Text = L.T(
                "التحديثات المتجاهَلة «هذه المرة فقط» تعود عند إعادة تشغيل البرنامج. المتجاهَلة «دائماً» تُستثنى من الإشعارات والتحديث التلقائي حتى تلغي تجاهلها هنا.",
                "\"This time only\" skips return after restarting WinMax. \"Permanent\" ignores are excluded from notifications and auto-updates until restored here."),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        sub.SetResourceReference(ForegroundProperty, "AppTextMutedBrush");
        Grid.SetRow(sub, 1);
        root.Children.Add(sub);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 0, 12)
        };
        card.SetResourceReference(Border.BackgroundProperty, "AppCardBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
        Grid.SetRow(card, 2);

        var cardGrid = new Grid();
        _listBox = new ListBox
        {
            ItemsSource = _rows,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = BuildRowTemplate()
        };
        _emptyLabel = new TextBlock
        {
            Text = L.T("لا توجد تحديثات متجاهَلة حالياً ✓", "No ignored updates right now ✓"),
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed
        };
        _emptyLabel.SetResourceReference(ForegroundProperty, "AppTextMutedBrush");
        cardGrid.Children.Add(_listBox);
        cardGrid.Children.Add(_emptyLabel);
        card.Child = cardGrid;
        root.Children.Add(card);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetRow(footer, 3);

        var btnRestoreAll = new Button
        {
            Content = L.T("استعادة الكل", "Restore All"),
            Appearance = ControlAppearance.Secondary,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(14, 7, 14, 7)
        };
        btnRestoreAll.Click += (_, _) =>
        {
            if (_rows.Count == 0) return;
            _onRestoreAll();
            _rows.Clear();
            _emptyLabel.Visibility = Visibility.Visible;
            ChangedAny = true;
        };
        footer.Children.Add(btnRestoreAll);

        var btnClose = new Button
        {
            Content = L.T("إغلاق", "Close"),
            Appearance = ControlAppearance.Primary,
            Padding = new Thickness(18, 7, 18, 7)
        };
        btnClose.Click += (_, _) => Close();
        footer.Children.Add(btnClose);

        root.Children.Add(footer);
        Content = root;
    }

    private DataTemplate BuildRowTemplate()
    {
        var template = new DataTemplate(typeof(IgnoredEntryRow));

        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(10, 8, 10, 8));
        borderFactory.SetValue(Border.MarginProperty, new Thickness(0, 2, 0, 2));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        borderFactory.SetResourceReference(Border.BackgroundProperty, "AppSurfaceAltBrush");

        var gridFactory = new FrameworkElementFactory(typeof(Grid));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c0.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c1.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        gridFactory.AppendChild(c0);
        gridFactory.AppendChild(c1);
        gridFactory.AppendChild(c2);

        var infoStack = new FrameworkElementFactory(typeof(StackPanel));
        infoStack.SetValue(Grid.ColumnProperty, 0);
        infoStack.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

        var nameText = new FrameworkElementFactory(typeof(TextBlock));
        nameText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(IgnoredEntryRow.Name)));
        nameText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        nameText.SetValue(TextBlock.FontSizeProperty, 12.5);
        nameText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        nameText.SetResourceReference(TextBlock.ForegroundProperty, "AppTextPrimaryBrush");
        infoStack.AppendChild(nameText);

        var metaText = new FrameworkElementFactory(typeof(TextBlock));
        metaText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(IgnoredEntryRow.TypeLabel)));
        metaText.SetValue(TextBlock.FontSizeProperty, 11.0);
        metaText.SetResourceReference(TextBlock.ForegroundProperty, "AppTextMutedBrush");
        infoStack.AppendChild(metaText);
        gridFactory.AppendChild(infoStack);

        var modeText = new FrameworkElementFactory(typeof(TextBlock));
        modeText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(IgnoredEntryRow.ModeLabel)));
        modeText.SetValue(Grid.ColumnProperty, 1);
        modeText.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        modeText.SetValue(MarginProperty, new Thickness(12, 0, 12, 0));
        modeText.SetValue(TextBlock.FontSizeProperty, 11.5);
        modeText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
        gridFactory.AppendChild(modeText);

        var btnUnignore = new FrameworkElementFactory(typeof(Button));
        btnUnignore.SetValue(Grid.ColumnProperty, 2);
        btnUnignore.SetValue(ContentProperty, L.T("إلغاء التجاهل", "Unignore"));
        btnUnignore.SetValue(PaddingProperty, new Thickness(10, 4, 10, 4));
        btnUnignore.SetValue(FontSizeProperty, 11.5);
        btnUnignore.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is FrameworkElement fe && fe.DataContext is IgnoredEntryRow row)
            {
                _onUnignoreSingle(row);
                _rows.Remove(row);
                _emptyLabel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                ChangedAny = true;
            }
        }));
        gridFactory.AppendChild(btnUnignore);

        borderFactory.AppendChild(gridFactory);
        template.VisualTree = borderFactory;
        return template;
    }
}
