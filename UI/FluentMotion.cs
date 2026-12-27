using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Win11Cleaner.UI;

/// <summary>
/// GPU-accelerated Fluent 2 micro-interactions, pointer-tracking reveal effects,
/// spring press feedback, smooth page transitions, and sliding nav pill animations.
/// </summary>
public static class FluentMotion
{
    // ==================== 1. TACTILE SPRING PRESS BOUNCE ====================
    public static readonly DependencyProperty EnablePressBounceProperty =
        DependencyProperty.RegisterAttached(
            "EnablePressBounce",
            typeof(bool),
            typeof(FluentMotion),
            new PropertyMetadata(false, OnEnablePressBounceChanged));

    public static bool GetEnablePressBounce(DependencyObject obj) => (bool)obj.GetValue(EnablePressBounceProperty);
    public static void SetEnablePressBounce(DependencyObject obj, bool value) => obj.SetValue(EnablePressBounceProperty, value);

    // ==================== 2. SUBTLE HOVER LIFT ====================
    public static readonly DependencyProperty EnableHoverLiftProperty =
        DependencyProperty.RegisterAttached(
            "EnableHoverLift",
            typeof(bool),
            typeof(FluentMotion),
            new PropertyMetadata(false, OnEnableHoverLiftChanged));

    public static bool GetEnableHoverLift(DependencyObject obj) => (bool)obj.GetValue(EnableHoverLiftProperty);
    public static void SetEnableHoverLift(DependencyObject obj, bool value) => obj.SetValue(EnableHoverLiftProperty, value);

    public static readonly DependencyProperty HoverLiftDistanceProperty =
        DependencyProperty.RegisterAttached(
            "HoverLiftDistance",
            typeof(double),
            typeof(FluentMotion),
            new PropertyMetadata(2.0));

    public static double GetHoverLiftDistance(DependencyObject obj) => (double)obj.GetValue(HoverLiftDistanceProperty);
    public static void SetHoverLiftDistance(DependencyObject obj, double value) => obj.SetValue(HoverLiftDistanceProperty, value);

    // ==================== 3. POINTER-TRACKING NAV / SURFACE GLOW ====================
    public static readonly DependencyProperty EnablePointerGlowProperty =
        DependencyProperty.RegisterAttached(
            "EnablePointerGlow",
            typeof(bool),
            typeof(FluentMotion),
            new PropertyMetadata(false, OnEnablePointerGlowChanged));

    public static bool GetEnablePointerGlow(DependencyObject obj) => (bool)obj.GetValue(EnablePointerGlowProperty);
    public static void SetEnablePointerGlow(DependencyObject obj, bool value) => obj.SetValue(EnablePointerGlowProperty, value);

    private static readonly DependencyProperty GlowBrushCacheProperty =
        DependencyProperty.RegisterAttached("GlowBrushCache", typeof(RadialGradientBrush), typeof(FluentMotion), new PropertyMetadata(null));

    private static readonly DependencyProperty GlowBrushDarkStateProperty =
        DependencyProperty.RegisterAttached("GlowBrushDarkState", typeof(bool?), typeof(FluentMotion), new PropertyMetadata(null));

    private static (ScaleTransform Scale, TranslateTransform Translate) EnsureTransforms(FrameworkElement fe)
    {
        fe.RenderTransformOrigin = new Point(0.5, 0.5);
        if (fe.RenderTransform is TransformGroup tg && tg.Children.Count >= 2 &&
            tg.Children[0] is ScaleTransform existingScale &&
            tg.Children[1] is TranslateTransform existingTranslate)
        {
            return (existingScale, existingTranslate);
        }

        var scale = new ScaleTransform(1.0, 1.0);
        var translate = new TranslateTransform(0.0, 0.0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        fe.RenderTransform = group;
        return (scale, translate);
    }

    private static void OnEnablePressBounceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.PreviewMouseLeftButtonDown -= OnPressDown;
        fe.PreviewMouseLeftButtonUp -= OnPressUp;
        fe.MouseLeave -= OnPressLeave;

        if ((bool)e.NewValue)
        {
            fe.PreviewMouseLeftButtonDown += OnPressDown;
            fe.PreviewMouseLeftButtonUp += OnPressUp;
            fe.MouseLeave += OnPressLeave;
        }
    }

    private static void OnPressDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || !fe.IsEnabled) return;
        var (scale, _) = EnsureTransforms(fe);
        var anim = new DoubleAnimation(0.965, TimeSpan.FromMilliseconds(70))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private static void OnPressUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var (scale, _) = EnsureTransforms(fe);
        var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private static void OnPressLeave(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var (scale, _) = EnsureTransforms(fe);
        if (Math.Abs(scale.ScaleX - 1.0) < 0.001) return;
        var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private static void OnEnableHoverLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.MouseEnter -= OnLiftEnter;
        fe.MouseLeave -= OnLiftLeave;

        if ((bool)e.NewValue)
        {
            fe.MouseEnter += OnLiftEnter;
            fe.MouseLeave += OnLiftLeave;
        }
    }

    private static void OnLiftEnter(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe || !fe.IsEnabled) return;
        var (_, translate) = EnsureTransforms(fe);
        double lift = -Math.Abs(GetHoverLiftDistance(fe));
        var anim = new DoubleAnimation(lift, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        translate.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private static void OnLiftLeave(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var (_, translate) = EnsureTransforms(fe);
        var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(210))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        translate.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private static void OnEnablePointerGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control ctrl) return;
        ctrl.MouseEnter -= OnGlowEnter;
        ctrl.MouseMove -= OnGlowMove;
        ctrl.MouseLeave -= OnGlowLeave;

        if ((bool)e.NewValue)
        {
            ctrl.MouseEnter += OnGlowEnter;
            ctrl.MouseMove += OnGlowMove;
            ctrl.MouseLeave += OnGlowLeave;
        }
    }

    private static Border? FindGlowLayer(Control ctrl) =>
        ctrl.Template?.FindName("PART_PointerGlow", ctrl) as Border;

    private static RadialGradientBrush EnsureGlowBrush(Control ctrl, Border layer)
    {
        if (ctrl.GetValue(GlowBrushCacheProperty) is RadialGradientBrush cached &&
            ctrl.GetValue(GlowBrushDarkStateProperty) is bool cachedDark &&
            cachedDark == FluentCard.IsDarkTheme)
        {
            if (!ReferenceEquals(layer.Background, cached))
                layer.Background = cached;
            return cached;
        }

        Color accent = FluentCard.IsDarkTheme
            ? Color.FromArgb(62, 96, 165, 250)
            : Color.FromArgb(46, 37, 99, 235);

        var brush = new RadialGradientBrush
        {
            RadiusX = 0.65,
            RadiusY = 1.2,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(accent, 0.0),
                new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1.0)
            }
        };
        ctrl.SetValue(GlowBrushCacheProperty, brush);
        ctrl.SetValue(GlowBrushDarkStateProperty, FluentCard.IsDarkTheme);
        layer.Background = brush;
        return brush;
    }

    private static void OnGlowEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Control ctrl) return;
        var layer = FindGlowLayer(ctrl);
        if (layer == null) return;
        EnsureGlowBrush(ctrl, layer);
        UpdateGlowCenter(ctrl, layer, e);
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static void OnGlowMove(object sender, MouseEventArgs e)
    {
        if (sender is not Control ctrl) return;
        var layer = FindGlowLayer(ctrl);
        if (layer == null) return;
        UpdateGlowCenter(ctrl, layer, e);
    }

    private static void OnGlowLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Control ctrl) return;
        var layer = FindGlowLayer(ctrl);
        if (layer == null) return;
        layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static void UpdateGlowCenter(Control ctrl, Border layer, MouseEventArgs e)
    {
        if (ctrl.ActualWidth <= 1 || ctrl.ActualHeight <= 1) return;
        var brush = EnsureGlowBrush(ctrl, layer);
        Point pos = e.GetPosition(ctrl);
        double nx = Math.Clamp(pos.X / ctrl.ActualWidth, 0.0, 1.0);
        double ny = Math.Clamp(pos.Y / ctrl.ActualHeight, 0.0, 1.0);
        brush.Center = new Point(nx, ny);
        brush.GradientOrigin = new Point(nx, ny);
    }

    // ==================== 4. PAGE ENTRANCE TRANSITION ====================
    public static void AnimatePageEnter(FrameworkElement page)
    {
        var (_, translate) = EnsureTransforms(page);
        page.Opacity = 0.0;
        translate.Y = 14.0;

        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(14.0, 0.0, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        page.BeginAnimation(UIElement.OpacityProperty, fade);
        translate.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    // ==================== 5. SLIDING WINUI 3 NAV INDICATOR PILL ====================
    public static void AnimateNavPill(FrameworkElement pill, FrameworkElement targetNav, FrameworkElement navContainer, bool instant = false)
    {
        if (pill == null || targetNav == null || navContainer == null) return;
        if (targetNav.ActualHeight <= 0) return;

        Point pt = targetNav.TranslatePoint(new Point(0, 0), navContainer);
        double pillH = pill.ActualHeight > 0 ? pill.ActualHeight : pill.Height;
        double targetY = pt.Y + (targetNav.ActualHeight - pillH) / 2.0;

        var (scale, translate) = EnsureTransforms(pill);
        if (instant)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = targetY;
            pill.Opacity = 1.0;
            return;
        }

        pill.Opacity = 1.0;
        var moveAnim = new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        translate.BeginAnimation(TranslateTransform.YProperty, moveAnim);

        var stretch = new DoubleAnimationUsingKeyFrames();
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.42, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(95)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)),
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, stretch);
    }

    // ==================== 6. SMOOTH LOG CONSOLE DRAWER ====================
    public static void AnimateConsoleDrawer(FrameworkElement drawer, bool expand, double expandedHeight = 132.0)
    {
        drawer.Tag = expand;
        if (expand)
        {
            drawer.Visibility = Visibility.Visible;
            var hAnim = new DoubleAnimation(expandedHeight, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var oAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            drawer.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
            drawer.BeginAnimation(UIElement.OpacityProperty, oAnim);
        }
        else
        {
            var hAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            hAnim.Completed += (_, _) =>
            {
                if (drawer.Tag is bool exp && !exp)
                    drawer.Visibility = Visibility.Collapsed;
            };
            var oAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140));
            drawer.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
            drawer.BeginAnimation(UIElement.OpacityProperty, oAnim);
        }
    }

    // ==================== 7. BREATHING LIVE STATUS PULSE ====================
    public static void UpdateStatusPulse(Ellipse pulseRing, bool isBusy, Color color)
    {
        pulseRing.Fill = new SolidColorBrush(color);
        var (scale, _) = EnsureTransforms(pulseRing);
        TimeSpan dur = TimeSpan.FromMilliseconds(isBusy ? 1050 : 2600);

        var scaleAnim = new DoubleAnimation(1.0, isBusy ? 2.5 : 2.1, dur)
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var opacityAnim = new DoubleAnimation(isBusy ? 0.65 : 0.42, 0.0, dur)
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        pulseRing.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
    }

    // ==================== 8. NEW FEATURE BADGE BREATHING PULSE ====================
    public static void SetNewBadgePulse(FrameworkElement badge, bool active)
    {
        if (badge == null) return;
        var (scale, _) = EnsureTransforms(badge);

        if (!active)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            badge.BeginAnimation(UIElement.OpacityProperty, null);
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
            badge.Opacity = 1.0;
            badge.Effect = null;
            return;
        }

        var glow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Color.FromRgb(139, 92, 246),
            BlurRadius = 10,
            ShadowDepth = 0,
            Opacity = 0.65
        };
        badge.Effect = glow;

        var pulseScale = new DoubleAnimation(0.96, 1.05, TimeSpan.FromMilliseconds(1150))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        var pulseOpacity = new DoubleAnimation(0.82, 1.0, TimeSpan.FromMilliseconds(1150))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulseScale);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulseScale);
        badge.BeginAnimation(UIElement.OpacityProperty, pulseOpacity);
    }

    // ==================== 9. LUMINOUS NEW-FEATURE SPOTLIGHT HALO ====================
    public static void SetFeatureHighlightGlow(FrameworkElement element, bool active, Color glowColor)
    {
        if (element == null) return;

        if (!active)
        {
            element.Effect = null;
            if (element is FluentCard card)
            {
                card.SetResourceReference(Control.BorderBrushProperty, "BorderCard");
                card.BorderThickness = new Thickness(1);
            }
            else if (element is Border border)
            {
                border.SetResourceReference(Border.BorderBrushProperty, "BorderCard");
                border.BorderThickness = new Thickness(1);
            }
            return;
        }

        var brush = new SolidColorBrush(Color.FromArgb(225, glowColor.R, glowColor.G, glowColor.B));
        if (element is FluentCard fc)
        {
            fc.BorderBrush = brush;
            fc.BorderThickness = new Thickness(1.65);
        }
        else if (element is Border b)
        {
            b.BorderBrush = brush;
            b.BorderThickness = new Thickness(1.65);
        }

        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = glowColor,
            ShadowDepth = 0,
            BlurRadius = 16,
            Opacity = 0.55
        };
        element.Effect = shadow;

        var blurAnim = new DoubleAnimation(10, 24, TimeSpan.FromMilliseconds(950))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(3),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        var opAnim = new DoubleAnimation(0.35, 0.85, TimeSpan.FromMilliseconds(950))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(3),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, blurAnim);
        shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, opAnim);
    }
}
