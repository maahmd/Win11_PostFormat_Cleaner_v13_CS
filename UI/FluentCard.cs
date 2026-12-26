using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Win11Cleaner.UI;

/// <summary>
/// Windows 11 Fluent 2 glass card with pointer-tracking Reveal spotlight,
/// luminous border edge highlight, optional hover lift, and optional click ripple.
/// Clips cleanly inside ScrollViewers and adapts automatically to Dark/Light + RTL/LTR.
/// </summary>
public class FluentCard : ContentControl
{
    public static bool IsDarkTheme { get; set; } = true;

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(FluentCard),
            new PropertyMetadata(new CornerRadius(12)));

    public static readonly DependencyProperty EnableSpotlightProperty =
        DependencyProperty.Register(nameof(EnableSpotlight), typeof(bool), typeof(FluentCard),
            new PropertyMetadata(true));

    public static readonly DependencyProperty EnableHoverLiftProperty =
        DependencyProperty.Register(nameof(EnableHoverLift), typeof(bool), typeof(FluentCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty EnableClickRippleProperty =
        DependencyProperty.Register(nameof(EnableClickRipple), typeof(bool), typeof(FluentCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty AccentGlowColorProperty =
        DependencyProperty.Register(nameof(AccentGlowColor), typeof(Color), typeof(FluentCard),
            new PropertyMetadata(Color.FromRgb(59, 130, 246), OnGlowColorChanged));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool EnableSpotlight
    {
        get => (bool)GetValue(EnableSpotlightProperty);
        set => SetValue(EnableSpotlightProperty, value);
    }

    public bool EnableHoverLift
    {
        get => (bool)GetValue(EnableHoverLiftProperty);
        set => SetValue(EnableHoverLiftProperty, value);
    }

    public bool EnableClickRipple
    {
        get => (bool)GetValue(EnableClickRippleProperty);
        set => SetValue(EnableClickRippleProperty, value);
    }

    public Color AccentGlowColor
    {
        get => (Color)GetValue(AccentGlowColorProperty);
        set => SetValue(AccentGlowColorProperty, value);
    }

    private Border? _spotFill;
    private Border? _spotRim;
    private Ellipse? _rippleEllipse;
    private RadialGradientBrush? _fillBrush;
    private RadialGradientBrush? _rimBrush;
    private TranslateTransform? _liftTransform;
    private bool _lastDarkState = true;

    static FluentCard()
    {
        FocusableProperty.OverrideMetadata(typeof(FluentCard), new FrameworkPropertyMetadata(false));
    }

    public FluentCard()
    {
        MouseEnter += OnCardMouseEnter;
        MouseMove += OnCardMouseMove;
        MouseLeave += OnCardMouseLeave;
        PreviewMouseLeftButtonDown += OnCardPreviewMouseDown;
    }

    private static void OnGlowColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FluentCard card)
            card.RefreshBrushes();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _spotFill = GetTemplateChild("PART_SpotFill") as Border;
        _spotRim = GetTemplateChild("PART_SpotRim") as Border;
        _rippleEllipse = GetTemplateChild("PART_RippleEllipse") as Ellipse;

        RefreshBrushes();
    }

    private void RefreshBrushes()
    {
        _lastDarkState = IsDarkTheme;
        Color c = AccentGlowColor;

        byte fillCenterAlpha = IsDarkTheme ? (byte)36 : (byte)26;
        byte fillMidAlpha = IsDarkTheme ? (byte)14 : (byte)10;
        byte rimCenterAlpha = IsDarkTheme ? (byte)195 : (byte)155;
        byte rimMidAlpha = IsDarkTheme ? (byte)70 : (byte)55;

        _fillBrush = new RadialGradientBrush
        {
            RadiusX = 0.55,
            RadiusY = 0.78,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(fillCenterAlpha, c.R, c.G, c.B), 0.0),
                new GradientStop(Color.FromArgb(fillMidAlpha, c.R, c.G, c.B), 0.45),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0)
            }
        };

        _rimBrush = new RadialGradientBrush
        {
            RadiusX = 0.36,
            RadiusY = 0.58,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(rimCenterAlpha, c.R, c.G, c.B), 0.0),
                new GradientStop(Color.FromArgb(rimMidAlpha, c.R, c.G, c.B), 0.48),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0)
            }
        };

        if (_spotFill != null) _spotFill.Background = _fillBrush;
        if (_spotRim != null) _spotRim.BorderBrush = _rimBrush;
    }

    private TranslateTransform EnsureLiftTransform()
    {
        if (_liftTransform != null) return _liftTransform;
        if (RenderTransform is TranslateTransform existing)
        {
            _liftTransform = existing;
            return existing;
        }
        _liftTransform = new TranslateTransform(0, 0);
        RenderTransform = _liftTransform;
        return _liftTransform;
    }

    private void OnCardMouseEnter(object sender, MouseEventArgs e)
    {
        if (_lastDarkState != IsDarkTheme)
            RefreshBrushes();

        if (EnableSpotlight)
        {
            UpdatePointerSpot(e);
            var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _spotFill?.BeginAnimation(OpacityProperty, fadeIn);
            _spotRim?.BeginAnimation(OpacityProperty, fadeIn);
        }

        if (EnableHoverLift)
        {
            var tr = EnsureLiftTransform();
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-3.0, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    private void OnCardMouseMove(object sender, MouseEventArgs e)
    {
        if (!EnableSpotlight) return;
        if (_lastDarkState != IsDarkTheme)
            RefreshBrushes();
        UpdatePointerSpot(e);
    }

    private void OnCardMouseLeave(object sender, MouseEventArgs e)
    {
        if (EnableSpotlight)
        {
            var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _spotFill?.BeginAnimation(OpacityProperty, fadeOut);
            _spotRim?.BeginAnimation(OpacityProperty, fadeOut);
        }

        if (EnableHoverLift && _liftTransform != null)
        {
            _liftTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    private void UpdatePointerSpot(MouseEventArgs e)
    {
        if (_fillBrush == null || _rimBrush == null || ActualWidth <= 1 || ActualHeight <= 1) return;
        Point p = e.GetPosition(this);
        double nx = Math.Clamp(p.X / ActualWidth, 0.0, 1.0);
        double ny = Math.Clamp(p.Y / ActualHeight, 0.0, 1.0);
        var pt = new Point(nx, ny);
        _fillBrush.Center = pt;
        _fillBrush.GradientOrigin = pt;
        _rimBrush.Center = pt;
        _rimBrush.GradientOrigin = pt;
    }

    private void OnCardPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!EnableClickRipple || _rippleEllipse == null || ActualWidth <= 1 || ActualHeight <= 1)
            return;

        Point p = e.GetPosition(this);
        double maxDiam = Math.Sqrt(ActualWidth * ActualWidth + ActualHeight * ActualHeight) * 1.45;
        Color c = AccentGlowColor;

        _rippleEllipse.Width = maxDiam;
        _rippleEllipse.Height = maxDiam;
        _rippleEllipse.Fill = new SolidColorBrush(Color.FromArgb(IsDarkTheme ? (byte)55 : (byte)42, c.R, c.G, c.B));
        Canvas.SetLeft(_rippleEllipse, p.X - maxDiam / 2.0);
        Canvas.SetTop(_rippleEllipse, p.Y - maxDiam / 2.0);

        var scale = new ScaleTransform(0.05, 0.05);
        _rippleEllipse.RenderTransformOrigin = new Point(0.5, 0.5);
        _rippleEllipse.RenderTransform = scale;

        var scaleAnim = new DoubleAnimation(0.05, 1.0, TimeSpan.FromMilliseconds(420))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var fadeAnim = new DoubleAnimation(0.85, 0.0, TimeSpan.FromMilliseconds(440))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        _rippleEllipse.BeginAnimation(OpacityProperty, fadeAnim);
    }
}
