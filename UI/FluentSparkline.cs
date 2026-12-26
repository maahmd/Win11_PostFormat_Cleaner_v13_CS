using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Win11Cleaner.UI;

/// <summary>
/// Lightweight GPU-accelerated live scrolling area sparkline for CPU, GPU & RAM hero cards.
/// </summary>
public class FluentSparkline : Border
{
    public static readonly DependencyProperty AccentColorProperty =
        DependencyProperty.Register(nameof(AccentColor), typeof(Color), typeof(FluentSparkline),
            new PropertyMetadata(Color.FromRgb(59, 130, 246), OnVisualPropertyChanged));

    public static readonly DependencyProperty MaxPointsProperty =
        DependencyProperty.Register(nameof(MaxPoints), typeof(int), typeof(FluentSparkline),
            new PropertyMetadata(28));

    public Color AccentColor
    {
        get => (Color)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public int MaxPoints
    {
        get => (int)GetValue(MaxPointsProperty);
        set => SetValue(MaxPointsProperty, value);
    }

    private readonly List<double> _values = new();
    private readonly Canvas _canvas;
    private readonly Polygon _area;
    private readonly Polyline _line;
    private readonly Ellipse _dot;

    public FluentSparkline()
    {
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
        SnapsToDevicePixels = false;

        _area = new Polygon { IsHitTestVisible = false };
        _line = new Polyline
        {
            StrokeThickness = 1.75,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        _dot = new Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };

        _canvas = new Canvas { IsHitTestVisible = false };
        _canvas.Children.Add(_area);
        _canvas.Children.Add(_line);
        _canvas.Children.Add(_dot);
        Child = _canvas;

        ApplyBrushes();
        SizeChanged += (_, _) => Redraw();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FluentSparkline sp)
        {
            sp.ApplyBrushes();
            sp.Redraw();
        }
    }

    private void ApplyBrushes()
    {
        Color c = AccentColor;
        _line.Stroke = new SolidColorBrush(c);
        _dot.Fill = new SolidColorBrush(c);
        _area.Fill = new LinearGradientBrush(
            Color.FromArgb(88, c.R, c.G, c.B),
            Color.FromArgb(0, c.R, c.G, c.B),
            new Point(0, 0),
            new Point(0, 1));
    }

    public void PushValue(double percent0To100)
    {
        double v = Math.Clamp(percent0To100, 0.0, 100.0);
        if (_values.Count == 0)
        {
            // Seed initial flat baseline so the chart draws cleanly on first reading
            _values.Add(v);
        }
        _values.Add(v);
        int cap = Math.Max(4, MaxPoints);
        while (_values.Count > cap)
            _values.RemoveAt(0);
        Redraw();
    }

    private void Redraw()
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 8 || h < 8 || _values.Count < 2)
        {
            _line.Points.Clear();
            _area.Points.Clear();
            _dot.Visibility = Visibility.Collapsed;
            return;
        }

        const double padTop = 3.0;
        const double padBottom = 2.0;
        double plotH = Math.Max(4.0, h - padTop - padBottom);
        double stepX = (w - 4.0) / Math.Max(1, MaxPoints - 1);
        double startX = (w - 4.0) - (_values.Count - 1) * stepX;

        var linePts = new PointCollection(_values.Count);
        var areaPts = new PointCollection(_values.Count + 2);

        double firstX = startX;
        double lastX = startX;
        double lastY = h - padBottom;

        for (int i = 0; i < _values.Count; i++)
        {
            double x = startX + i * stepX;
            double y = padTop + plotH * (1.0 - _values[i] / 100.0);
            var pt = new Point(x, y);
            linePts.Add(pt);
            areaPts.Add(pt);
            if (i == 0) firstX = x;
            lastX = x;
            lastY = y;
        }

        areaPts.Add(new Point(lastX, h));
        areaPts.Add(new Point(firstX, h));

        _line.Points = linePts;
        _area.Points = areaPts;

        Canvas.SetLeft(_dot, lastX - _dot.Width / 2.0);
        Canvas.SetTop(_dot, lastY - _dot.Height / 2.0);
        _dot.Visibility = Visibility.Visible;
    }
}
