using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Win11Cleaner.Core;
using Win11Cleaner.Models;

namespace Win11Cleaner.UI;

/// <summary>
/// Floating Glassmorphic Hardware &amp; Game FPS Mini-HUD Popup Window ("نافذة مراقبة العتاد والـ FPS المنبثقة").
/// - Pinnable / Unpinnable Always-on-Top toggle (📌 مثبّت عالوش &lt;-&gt; 📍 حرّ)
/// - Compact 1-line Gaming Pill mode vs. Detailed 2x2 Thermal &amp; FPS HUD mode
/// - Translucent opacity toggle (92% / 78% / 62%)
/// - 1-click Quick Free RAM button
/// - Draggable anywhere on screen + remembers position &amp; settings in AppSettings
/// </summary>
public sealed class HardwareOverlayWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<string>? _log;
    private readonly DispatcherTimer _timer;
    private bool _pollBusy;

    private readonly Border _outerShell;
    private readonly Button _btnPin;
    private readonly Button _btnLayout;
    private readonly Button _btnOpacity;
    private readonly Button _btnRam;

    private readonly StackPanel _expandedPanel;
    private readonly WrapPanel _compactPanel;

    // Expanded view elements
    private readonly TextBlock _txtFpsBig;
    private readonly TextBlock _txtFpsSub;
    private readonly TextBlock _txtGameBadge;
    private readonly TextBlock _txtCpuVal;
    private readonly TextBlock _txtCpuSub;
    private readonly TextBlock _txtGpuVal;
    private readonly TextBlock _txtGpuSub;
    private readonly TextBlock _txtRamVal;
    private readonly TextBlock _txtFanSub;

    // Compact 1-line bar elements
    private readonly TextBlock _txtCompactFps;
    private readonly TextBlock _txtCompactCpu;
    private readonly TextBlock _txtCompactGpu;
    private readonly TextBlock _txtCompactRam;

    public HardwareOverlayWindow(AppSettings settings, Action<string>? log)
    {
        _settings = settings;
        _settings.HardwareOverlay ??= new HardwareOverlaySettings();
        _log = log;

        Title = L.T("مراقب الأداء والـ FPS المنبثق", "Floating FPS & Hardware HUD");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = _settings.HardwareOverlay.IsPinnedTopmost;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FlowDirection = FlowDirection.LeftToRight; // Keep HUD numbers & units crisp LTR!

        RestorePositionSafely();

        _outerShell = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(8),
            Background = BrushHex("#EB0F141F"),
            BorderBrush = Topmost ? BrushHex("#8838BDF8") : BrushHex("#38FFFFFF"),
            BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 16,
                ShadowDepth = 3,
                Opacity = 0.65
            }
        };
        ApplyOpacitySetting();

        // Drag anywhere on the HUD
        _outerShell.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); SaveOverlaySettings(); } catch { }
            }
        };

        var rootStack = new StackPanel();

        // ==================== TOP CONTROL HEADER ====================
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btnBar, Dock.Right);

        _btnPin = MakeHudIconButton("", "", TogglePin_Click);
        _btnLayout = MakeHudIconButton("📐", L.T("تبديل الوضع المدمج / المفصّل", "Toggle Compact / Detailed HUD"), ToggleLayout_Click);
        _btnOpacity = MakeHudIconButton("👁️", L.T("تغيير شفافية النافذة (92% / 78% / 62%)", "Cycle HUD Opacity (92% / 78% / 62%)"), CycleOpacity_Click);
        _btnRam = MakeHudIconButton("⚡", L.T("تحرير الرام الخامل الآن بضغطة", "Free Idle RAM Now"), QuickFreeRam_Click);
        var btnClose = MakeHudIconButton("✕", L.T("إغلاق النافذة المنبثقة", "Close Floating HUD"), (_, _) => Close());
        btnClose.Foreground = BrushHex("#FCA5A5");

        btnBar.Children.Add(_btnPin);
        btnBar.Children.Add(_btnLayout);
        btnBar.Children.Add(_btnOpacity);
        btnBar.Children.Add(_btnRam);
        btnBar.Children.Add(btnClose);
        header.Children.Add(btnBar);

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        titleRow.Children.Add(new TextBlock
        {
            Text = "🎮",
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        });
        _txtGameBadge = new TextBlock
        {
            Text = L.T("مراقب العتاد والـ FPS", "FPS & Thermal HUD"),
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#E2E8F0"),
            MaxWidth = 170,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleRow.Children.Add(_txtGameBadge);
        header.Children.Add(titleRow);

        rootStack.Children.Add(header);

        // ==================== EXPANDED 2x2 MINI-DASHBOARD ====================
        _expandedPanel = new StackPanel { Width = 348 };

        var grid2x2 = new UniformGrid { Columns = 2, Rows = 2 };

        // Tile 1: FPS + FrameTime + 1% Low
        (_txtFpsBig, _txtFpsSub, var tileFps) = MakeMetricTile("🎮 FPS", "—", L.T("بانتظار لعبة 3D", "Waiting for 3D game"), "#2210B981", "#34D399");
        // Tile 2: CPU Temp + Load + Power Draw (W)
        (_txtCpuVal, _txtCpuSub, var tileCpu) = MakeMetricTile("🔥 CPU", "— °C", "Load: —%  •  ⚡ — W", "#223B82F6", "#60A5FA");
        // Tile 3: GPU Temp + Load
        (_txtGpuVal, _txtGpuSub, var tileGpu) = MakeMetricTile("🖥️ GPU", "— °C", "Load: —%", "#228B5CF6", "#C4B5FD");
        // Tile 4: RAM + Fans
        (_txtRamVal, _txtFanSub, var tileRam) = MakeMetricTile("🧠 RAM & ❄️ Fan", "— GB", "Fan: —", "#2206B6D4", "#67E8F9");

        tileFps.Margin = new Thickness(0, 0, 5, 5);
        tileCpu.Margin = new Thickness(5, 0, 0, 5);
        tileGpu.Margin = new Thickness(0, 5, 5, 0);
        tileRam.Margin = new Thickness(5, 5, 0, 0);

        grid2x2.Children.Add(tileFps);
        grid2x2.Children.Add(tileCpu);
        grid2x2.Children.Add(tileGpu);
        grid2x2.Children.Add(tileRam);
        _expandedPanel.Children.Add(grid2x2);
        rootStack.Children.Add(_expandedPanel);

        // ==================== COMPACT 1-LINE GAMING PILL ====================
        _compactPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _txtCompactFps = MakeCompactPill("🎮 — FPS", "#34D399");
        _txtCompactCpu = MakeCompactPill("🔥 CPU —", "#60A5FA");
        _txtCompactGpu = MakeCompactPill("🖥️ GPU —", "#C4B5FD");
        _txtCompactRam = MakeCompactPill("🧠 —%", "#67E8F9", last: true);
        _compactPanel.Children.Add(_txtCompactFps);
        _compactPanel.Children.Add(_txtCompactCpu);
        _compactPanel.Children.Add(_txtCompactGpu);
        _compactPanel.Children.Add(_txtCompactRam);
        rootStack.Children.Add(_compactPanel);

        _outerShell.Child = rootStack;
        Content = _outerShell;

        UpdatePinVisuals();
        UpdateLayoutModeVisuals();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
        _timer.Tick += Timer_Tick;

        Loaded += async (_, _) =>
        {
            _ = Task.Run(GameFpsMonitorService.Start);
            await RefreshTelemetryOnceAsync();
            _timer.Start();
        };

        Closed += (_, _) =>
        {
            _timer.Stop();
            SaveOverlaySettings();
            _ = Task.Run(GameFpsMonitorService.Stop);
        };
    }

    public void RefreshLocalization()
    {
        Title = L.T("مراقب الأداء والـ FPS المنبثق", "Floating FPS & Hardware HUD");
        UpdatePinVisuals();
        _btnLayout.ToolTip = L.T("تبديل الوضع المدمج / المفصّل", "Toggle Compact / Detailed HUD");
        _btnOpacity.ToolTip = L.T("تغيير شفافية النافذة (92% / 78% / 62%)", "Cycle HUD Opacity (92% / 78% / 62%)");
        _btnRam.ToolTip = L.T("تحرير الرام الخامل الآن بضغطة", "Free Idle RAM Now");
    }

    private void RestorePositionSafely()
    {
        double sw = SystemParameters.WorkArea.Width;
        double sh = SystemParameters.WorkArea.Height;
        double savedL = _settings.HardwareOverlay.Left;
        double savedT = _settings.HardwareOverlay.Top;

        if (savedL >= 0 && savedT >= 0 && savedL < sw - 80 && savedT < sh - 60)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = savedL;
            Top = savedT;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Math.Max(16, sw - 365);
            Top = 24;
        }
    }

    private void SaveOverlaySettings()
    {
        try
        {
            _settings.HardwareOverlay.IsPinnedTopmost = Topmost;
            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                _settings.HardwareOverlay.Left = Left;
                _settings.HardwareOverlay.Top = Top;
            }
            BackupAndProfileService.SaveSettings(RuntimePaths.SettingsPath, _settings);
        }
        catch { }
    }

    private void TogglePin_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _settings.HardwareOverlay.IsPinnedTopmost = Topmost;
        UpdatePinVisuals();
        SaveOverlaySettings();
    }

    private void UpdatePinVisuals()
    {
        _btnPin.Content = Topmost
            ? L.T("📌 مثبّت", "📌 Pinned")
            : L.T("📍 حرّ", "📍 Unpinned");
        _btnPin.Background = Topmost ? BrushHex("#380284C7") : BrushHex("#1AFFFFFF");
        _btnPin.BorderBrush = Topmost ? BrushHex("#7DD3FC") : BrushHex("#28FFFFFF");
        _btnPin.Foreground = Topmost ? BrushHex("#BAE6FD") : BrushHex("#CBD5E1");
        _btnPin.ToolTip = Topmost
            ? L.T("مثبّت دائماً فوق النوافذ والألعاب (اضغط لإلغاء التثبيت)", "Pinned Always-on-Top (click to unpin)")
            : L.T("غير مثبّت (اضغط لتثبيته فوق كل النوافذ عالوش)", "Unpinned (click to pin Always-on-Top)");
        _outerShell.BorderBrush = Topmost ? BrushHex("#8838BDF8") : BrushHex("#38FFFFFF");
    }

    private void ToggleLayout_Click(object sender, RoutedEventArgs e)
    {
        _settings.HardwareOverlay.CompactMode = !_settings.HardwareOverlay.CompactMode;
        UpdateLayoutModeVisuals();
        SaveOverlaySettings();
    }

    private void UpdateLayoutModeVisuals()
    {
        bool compact = _settings.HardwareOverlay.CompactMode;
        _expandedPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        _compactPanel.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CycleOpacity_Click(object sender, RoutedEventArgs e)
    {
        int cur = _settings.HardwareOverlay.OpacityPercent;
        _settings.HardwareOverlay.OpacityPercent = cur switch
        {
            >= 88 => 76,
            >= 70 => 62,
            _ => 92
        };
        ApplyOpacitySetting();
        SaveOverlaySettings();
    }

    private void ApplyOpacitySetting()
    {
        int pct = Math.Clamp(_settings.HardwareOverlay.OpacityPercent, 55, 100);
        _outerShell.Opacity = pct / 100.0;
    }

    private async void QuickFreeRam_Click(object sender, RoutedEventArgs e)
    {
        _btnRam.IsEnabled = false;
        try
        {
            var r = await Task.Run(() => RamOptimizerService.OptimizeRamAsync(
                _settings.RamBooster?.PurgeStandbyList ?? true,
                _settings.RamBooster?.WatchedExecutables,
                "HUD Quick Boost",
                _log));
            _txtGameBadge.Text = L.T($"⚡ تحرّر {r.FreedMB:F0} MB رام!", $"⚡ Freed {r.FreedMB:F0} MB!");
        }
        catch { }
        finally
        {
            _btnRam.IsEnabled = true;
        }
    }

    private async void Timer_Tick(object? sender, EventArgs e)
    {
        if (_pollBusy) return;
        await RefreshTelemetryOnceAsync();
    }

    private async Task RefreshTelemetryOnceAsync()
    {
        _pollBusy = true;
        try
        {
            var (hw, fps) = await Task.Run(() =>
            {
                var h = HardwareTelemetryService.CaptureSnapshot();
                var f = GameFpsMonitorService.GetCurrentSnapshot();
                return (h, f);
            });

            // 1. Game FPS
            if (fps.CurrentFps > 0)
            {
                _txtFpsBig.Text = $"{fps.CurrentFps} FPS";
                _txtFpsBig.Foreground = fps.CurrentFps >= 60 ? BrushHex("#34D399") : fps.CurrentFps >= 35 ? BrushHex("#FBBF24") : BrushHex("#F87171");
                _txtFpsSub.Text = $"{fps.AvgFrameTimeMs:F1} ms  •  1%L: {fps.OnePercentLowFps}";
                _txtGameBadge.Text = $"🎮 {fps.ActiveAppName}";
                _txtCompactFps.Text = $"🎮 {fps.CurrentFps} FPS ({fps.AvgFrameTimeMs:F1}ms)";
            }
            else
            {
                _txtFpsBig.Text = "— FPS";
                _txtFpsBig.Foreground = BrushHex("#94A3B8");
                _txtFpsSub.Text = fps.IsEtwActive
                    ? L.T("بانتظار لعبة (DX/VK/GL)", "Waiting for 3D game")
                    : L.T("وضع سطح المكتب", "Desktop Idle");
                _txtGameBadge.Text = L.T("مراقب العتاد والـ FPS", "FPS & Thermal HUD");
                _txtCompactFps.Text = "🎮 — FPS";
            }

            // 2. CPU Temp, Load & Power Draw (Watts)
            string cpuTempStr = hw.CpuTempC.HasValue ? $"{hw.CpuTempC.Value:F0}°C" : $"{hw.CpuLoadPercent:F0}%";
            if (hw.CpuTempC.HasValue && hw.CpuPowerWatts.HasValue)
                _txtCpuVal.Text = $"{hw.CpuTempC.Value:F0}°C • {hw.CpuPowerWatts.Value:F0}W";
            else if (hw.CpuTempC.HasValue)
                _txtCpuVal.Text = $"{hw.CpuTempC.Value:F0}°C";
            else if (hw.CpuPowerWatts.HasValue)
                _txtCpuVal.Text = $"{hw.CpuLoadPercent:F0}% • {hw.CpuPowerWatts.Value:F0}W";
            else
                _txtCpuVal.Text = $"{hw.CpuLoadPercent:F0}%";

            _txtCpuVal.Foreground = TempBrush(hw.CpuTempC, "#60A5FA");
            if (hw.CpuPowerWatts.HasValue)
            {
                _txtCpuSub.Text = $"Load: {hw.CpuLoadPercent:F0}%  •  ⚡ {hw.CpuPowerWatts.Value:F1} W";
                _txtCpuSub.ToolTip = L.T("استهلاك المعالج وسحب الطاقة الفعلي بالواط (CPU Package Power)", "CPU load and live CPU package power draw in Watts");
            }
            else
            {
                _txtCpuSub.Text = $"Load: {hw.CpuLoadPercent:F0}%  •  ⚡ — W";
                _txtCpuSub.ToolTip = L.T("ثبّت تعريف PawnIO من تبويب العتاد لقراءة سحب الواط الدقيق للمعالج", "Install signed PawnIO in the Hardware tab to unlock exact CPU Watts");
            }

            if (hw.CpuTempC.HasValue && hw.CpuPowerWatts.HasValue)
                _txtCompactCpu.Text = $"🔥 CPU {hw.CpuTempC.Value:F0}°C • {hw.CpuLoadPercent:F0}% • ⚡{hw.CpuPowerWatts.Value:F0}W";
            else if (hw.CpuTempC.HasValue)
                _txtCompactCpu.Text = $"🔥 CPU {hw.CpuTempC.Value:F0}°C ({hw.CpuLoadPercent:F0}%)";
            else if (hw.CpuPowerWatts.HasValue)
                _txtCompactCpu.Text = $"🔥 CPU {hw.CpuLoadPercent:F0}% • ⚡{hw.CpuPowerWatts.Value:F0}W";
            else
                _txtCompactCpu.Text = $"🔥 CPU {hw.CpuLoadPercent:F0}%";

            // 3. Primary GPU (prefer discrete NVIDIA/AMD with highest load/temp)
            var gpu = hw.Gpus
                .OrderByDescending(g => g.Vendor is "NVIDIA" or "AMD" ? 1 : 0)
                .ThenByDescending(g => g.LoadPercent ?? 0)
                .ThenByDescending(g => g.TemperatureC ?? 0)
                .FirstOrDefault();

            if (gpu != null)
            {
                _txtGpuVal.Text = gpu.TemperatureC.HasValue ? $"{gpu.TemperatureC.Value:F0}°C" : (gpu.LoadPercent.HasValue ? $"{gpu.LoadPercent.Value:F0}%" : "—");
                _txtGpuVal.Foreground = TempBrush(gpu.TemperatureC, "#C4B5FD");
                string gLoad = gpu.LoadPercent.HasValue ? $"Load: {gpu.LoadPercent.Value:F0}%" : "Idle";
                string gVram = gpu.VramUsedMB.HasValue ? $" • {gpu.VramUsedMB.Value / 1024.0:F1}GB" : "";
                string gPwr = gpu.PowerWatts.HasValue ? $" • {gpu.PowerWatts.Value:F0}W" : "";
                _txtGpuSub.Text = gLoad + gVram + gPwr;
                _txtCompactGpu.Text = gpu.TemperatureC.HasValue
                    ? $"🖥️ GPU {gpu.TemperatureC.Value:F0}°C" + (gpu.LoadPercent.HasValue ? $" ({gpu.LoadPercent.Value:F0}%)" : "")
                    : $"🖥️ GPU {(gpu.LoadPercent.HasValue ? $"{gpu.LoadPercent.Value:F0}%" : "—")}";
            }
            else
            {
                _txtGpuVal.Text = "—";
                _txtGpuSub.Text = cpuTempStr;
                _txtCompactGpu.Text = "🖥️ GPU —";
            }

            // 4. RAM & Fan RPM
            _txtRamVal.Text = $"{hw.UsedRamGB:F1}/{hw.TotalRamGB:F0} GB";
            var topFan = hw.Fans.OrderByDescending(f => f.Rpm ?? 0).FirstOrDefault();
            string fanTxt = topFan?.Rpm is > 0
                ? $"❄️ {topFan.Rpm.Value:F0} RPM"
                : topFan?.Percent.HasValue == true
                    ? $"❄️ {topFan.Percent.Value:F0}%"
                    : $"RAM: {hw.RamPercent:F0}%";
            _txtFanSub.Text = $"{hw.RamPercent:F0}%  •  {fanTxt}";
            _txtCompactRam.Text = $"🧠 {hw.RamPercent:F0}%";
        }
        catch { }
        finally
        {
            _pollBusy = false;
        }
    }

    private static Brush TempBrush(double? tempC, string normalHex)
    {
        if (!tempC.HasValue) return BrushHex(normalHex);
        if (tempC.Value >= 85) return BrushHex("#F87171");
        if (tempC.Value >= 74) return BrushHex("#FBBF24");
        return BrushHex("#34D399");
    }

    private static (TextBlock MainVal, TextBlock SubVal, Border Card) MakeMetricTile(
        string label,
        string initVal,
        string initSub,
        string bgHex,
        string accentHex)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex("#94A3B8")
        });
        var main = new TextBlock
        {
            Text = initVal,
            FontSize = 17.5,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex(accentHex),
            Margin = new Thickness(0, 1, 0, 1)
        };
        var sub = new TextBlock
        {
            Text = initSub,
            FontSize = 10.5,
            Foreground = BrushHex("#CBD5E1"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        stack.Children.Add(main);
        stack.Children.Add(sub);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 7, 10, 7),
            Background = BrushHex(bgHex),
            BorderBrush = BrushHex("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Child = stack
        };
        return (main, sub, card);
    }

    private static TextBlock MakeCompactPill(string text, string colorHex, bool last = false) =>
        new()
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = BrushHex(colorHex),
            Margin = new Thickness(0, 0, last ? 0 : 11, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

    private static Button MakeHudIconButton(string content, string tooltip, RoutedEventHandler onClick)
    {
        var btn = new Button
        {
            Content = content,
            ToolTip = tooltip,
            Cursor = Cursors.Hand,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushHex("#E2E8F0"),
            Background = BrushHex("#1AFFFFFF"),
            BorderBrush = BrushHex("#2AFFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(3, 0, 0, 0)
        };

        var tpl = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        btn.Template = tpl;

        btn.Click += onClick;
        return btn;
    }

    private static SolidColorBrush BrushHex(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}
