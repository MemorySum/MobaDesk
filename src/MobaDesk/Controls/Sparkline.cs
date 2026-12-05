using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MobaDesk.Controls;

/// <summary>
/// Lightweight real-time line chart (no charting dependency).
/// </summary>
public sealed class Sparkline : Control
{
    private readonly List<double> _values = new();
    private Color _color = Color.FromArgb(255, 56, 189, 248);
    private double _maximum = 100;
    private double _minimum;
    private double _strokeThickness = 1.8;
    private bool _autoScale;

    public Sparkline()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public int Capacity { get; set; } = 90;

    public double Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value <= 0 ? 1 : value;
            InvalidateVisual();
        }
    }

    public double Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            InvalidateVisual();
        }
    }

    public bool AutoScale
    {
        get => _autoScale;
        set
        {
            _autoScale = value;
            InvalidateVisual();
        }
    }

    public Color Color
    {
        get => _color;
        set
        {
            _color = value;
            InvalidateVisual();
        }
    }

    public double StrokeThickness
    {
        get => _strokeThickness;
        set
        {
            _strokeThickness = value;
            InvalidateVisual();
        }
    }

    public void Push(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            value = 0;
        }

        _values.Add(value);
        if (_values.Count > Capacity)
        {
            _values.RemoveRange(0, _values.Count - Capacity);
        }

        InvalidateVisual();
    }

    public void Clear()
    {
        _values.Clear();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => availableSize;

    public override void Render(DrawingContext dc)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 4 || height < 4 || _values.Count == 0)
        {
            return;
        }

        var max = _maximum;
        if (_autoScale)
        {
            max = Math.Max(1, _values.Max() * 1.2);
        }

        var range = Math.Max(0.0001, max - _minimum);
        var stepX = width / Math.Max(1, Capacity - 1);
        var startIndex = Capacity - _values.Count;

        var points = new List<Point>(_values.Count);
        for (var i = 0; i < _values.Count; i++)
        {
            var x = (startIndex + i) * stepX;
            var normalized = Math.Clamp((_values[i] - _minimum) / range, 0, 1);
            var y = height - normalized * (height - 2) - 1;
            points.Add(new Point(x, y));
        }

        if (_values.Count > 1)
        {
            var area = new StreamGeometry();
            using (var context = area.Open())
            {
                context.BeginFigure(new Point(points[0].X, height), true);
                foreach (var point in points)
                {
                    context.LineTo(point);
                }

                context.EndFigure(true);
            }

            var fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative)
            };
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(90, _color.R, _color.G, _color.B), 0));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0, _color.R, _color.G, _color.B), 1));
            dc.DrawGeometry(fill, null, area);
        }

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(points[0], false);
            foreach (var point in points)
            {
                context.LineTo(point);
            }

            context.EndFigure(false);
        }

        var pen = new Pen(new SolidColorBrush(_color), _strokeThickness)
        {
            LineJoin = PenLineJoin.Round
        };
        dc.DrawGeometry(null, pen, line);
    }
}
