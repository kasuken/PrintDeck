using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace PrintDeck.Controls;

public readonly record struct ChartPoint(DateTimeOffset At, double Value, double Target);

/// <summary>
/// One temperature over the last minutes: a 2 px line for the measured value and a dashed line for the target.
/// Hovering shows the reading at that moment.
/// </summary>
public sealed class TemperatureChart : Grid
{
    private readonly Canvas _canvas = new();
    private readonly Polyline _line = new() { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Polyline _target = new() { StrokeThickness = 1, StrokeDashArray = [4, 3] };
    private readonly Line _cross = new() { StrokeThickness = 1, Visibility = Visibility.Collapsed };
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, Visibility = Visibility.Collapsed };
    private readonly Border _tip = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    private readonly TextBlock _tipText = new() { FontSize = 12 };
    private readonly TextBlock _maxLabel = new() { FontSize = 11 };
    private readonly TextBlock _minLabel = new() { FontSize = 11 };
    private readonly Line[] _grid = [new() { StrokeThickness = 1 }, new() { StrokeThickness = 1 }, new() { StrokeThickness = 1 }];
    private IReadOnlyList<ChartPoint> _points = [];
    private double _min, _max;

    public TemperatureChart()
    {
        foreach (var g in _grid) _canvas.Children.Add(g);
        _canvas.Children.Add(_target);
        _canvas.Children.Add(_line);
        _canvas.Children.Add(_cross);
        _canvas.Children.Add(_dot);
        _canvas.Children.Add(_minLabel);
        _canvas.Children.Add(_maxLabel);
        _tip.Child = _tipText;
        _canvas.Children.Add(_tip);
        Children.Add(_canvas);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // so the whole area takes pointer input

        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => Redraw();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => HideHover();
    }

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(TemperatureChart), new PropertyMetadata(null, (d, _) => ((TemperatureChart)d).Redraw()));

    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public static readonly DependencyProperty ChartTextBrushProperty = RegisterBrush(nameof(ChartTextBrush));
    public static readonly DependencyProperty ChartGridBrushProperty = RegisterBrush(nameof(ChartGridBrush));
    public static readonly DependencyProperty ChartSurfaceBrushProperty = RegisterBrush(nameof(ChartSurfaceBrush));
    public static readonly DependencyProperty ChartBorderBrushProperty = RegisterBrush(nameof(ChartBorderBrush));
    public static readonly DependencyProperty TipTextBrushProperty = RegisterBrush(nameof(TipTextBrush));
    public Brush? ChartTextBrush { get => (Brush?)GetValue(ChartTextBrushProperty); set => SetValue(ChartTextBrushProperty, value); }
    public Brush? ChartGridBrush { get => (Brush?)GetValue(ChartGridBrushProperty); set => SetValue(ChartGridBrushProperty, value); }
    public Brush? ChartSurfaceBrush { get => (Brush?)GetValue(ChartSurfaceBrushProperty); set => SetValue(ChartSurfaceBrushProperty, value); }
    public Brush? ChartBorderBrush { get => (Brush?)GetValue(ChartBorderBrushProperty); set => SetValue(ChartBorderBrushProperty, value); }
    public Brush? TipTextBrush { get => (Brush?)GetValue(TipTextBrushProperty); set => SetValue(TipTextBrushProperty, value); }

    private static DependencyProperty RegisterBrush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(TemperatureChart),
            new PropertyMetadata(null, (d, _) => ((TemperatureChart)d).Redraw()));

    public string Unit { get; set; } = "°C";

    public void SetPoints(IReadOnlyList<ChartPoint> points)
    {
        _points = points;
        Redraw();
    }

    private void Redraw()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 20 || h < 20) return;

        var text = ChartTextBrush;
        var gridBrush = ChartGridBrush;
        var stroke = Stroke ?? text;
        _line.Stroke = stroke;
        _target.Stroke = text;
        _cross.Stroke = text;
        _dot.Fill = stroke;
        _dot.Stroke = ChartSurfaceBrush;
        _dot.StrokeThickness = 2;
        _tip.Background = ChartSurfaceBrush;
        _tip.BorderBrush = ChartBorderBrush;
        _tipText.Foreground = TipTextBrush;
        _minLabel.Foreground = text;
        _maxLabel.Foreground = text;

        if (_points.Count < 2)
        {
            _line.Points.Clear();
            _target.Points.Clear();
            _minLabel.Text = _maxLabel.Text = "";
            foreach (var g in _grid) g.Visibility = Visibility.Collapsed;
            return;
        }

        var values = _points.SelectMany(p => p.Target > 0 ? new[] { p.Value, p.Target } : [p.Value]).ToList();
        _min = Math.Floor((values.Min() - 5) / 10) * 10;
        _max = Math.Ceiling((values.Max() + 5) / 10) * 10;
        if (_max - _min < 20) _max = _min + 20;

        const double labelGutter = 34;
        var plotW = w - labelGutter;
        for (var i = 0; i < _grid.Length; i++)
        {
            var y = h * i / (_grid.Length - 1);
            _grid[i].X1 = 0; _grid[i].X2 = plotW; _grid[i].Y1 = _grid[i].Y2 = Math.Clamp(y, 0.5, h - 0.5);
            _grid[i].Stroke = gridBrush;
            _grid[i].Visibility = Visibility.Visible;
        }
        _maxLabel.Text = $"{_max:0}°";
        _minLabel.Text = $"{_min:0}°";
        Canvas.SetLeft(_maxLabel, plotW + 6); Canvas.SetTop(_maxLabel, -2);
        Canvas.SetLeft(_minLabel, plotW + 6); Canvas.SetTop(_minLabel, h - 14);

        _line.Points.Clear();
        _target.Points.Clear();
        foreach (var p in _points)
        {
            _line.Points.Add(Map(p.At, p.Value, plotW, h));
            _target.Points.Add(Map(p.At, p.Target, plotW, h));
        }
        _target.Visibility = _points.Any(p => p.Target > 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    private Point Map(DateTimeOffset at, double value, double plotW, double h)
    {
        var start = _points[0].At;
        var span = Math.Max(1, (_points[^1].At - start).TotalSeconds);
        var x = (at - start).TotalSeconds / span * plotW;
        var y = h - (value - _min) / (_max - _min) * h;
        return new Point(x, Math.Clamp(y, 1, h - 1));
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_points.Count < 2) return;
        var pos = e.GetCurrentPoint(this).Position;
        var plotW = ActualWidth - 34;
        var start = _points[0].At;
        var span = (_points[^1].At - start).TotalSeconds;
        var t = start.AddSeconds(Math.Clamp(pos.X / plotW, 0, 1) * span);
        var nearest = _points.MinBy(p => Math.Abs((p.At - t).TotalSeconds));
        var pt = Map(nearest.At, nearest.Value, plotW, ActualHeight);

        _cross.X1 = _cross.X2 = pt.X; _cross.Y1 = 0; _cross.Y2 = ActualHeight;
        _cross.Visibility = Visibility.Visible;
        Canvas.SetLeft(_dot, pt.X - 4); Canvas.SetTop(_dot, pt.Y - 4);
        _dot.Visibility = Visibility.Visible;

        _tipText.Text = $"{nearest.Value:0.0}{Unit}" + (nearest.Target > 0 ? $"  target {nearest.Target:0}{Unit}" : "") + $"\n{nearest.At:HH:mm:ss}";
        _tip.Visibility = Visibility.Visible;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tipX = pt.X + 12 + _tip.DesiredSize.Width > plotW ? pt.X - 12 - _tip.DesiredSize.Width : pt.X + 12;
        Canvas.SetLeft(_tip, Math.Max(0, tipX));
        Canvas.SetTop(_tip, Math.Clamp(pt.Y - _tip.DesiredSize.Height / 2, 0, Math.Max(0, ActualHeight - _tip.DesiredSize.Height)));
    }

    private void HideHover()
    {
        _cross.Visibility = _dot.Visibility = _tip.Visibility = Visibility.Collapsed;
    }
}
