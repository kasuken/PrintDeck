using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace PrintDeck.Controls;

/// <summary>
/// The print, drawn as it is built: a column of thin stripes that fills from the bottom,
/// one stripe per slice of the model's layers, in the colour of the loaded filament.
/// </summary>
public sealed class LayerColumn : Grid
{
    private readonly StackPanel _stack = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly List<Rectangle> _stripes = [];
    private Storyboard? _pulse;
    private int _lastFilled = -1;

    public LayerColumn()
    {
        Children.Add(_stack);
        SizeChanged += (_, _) => Rebuild();
        Unloaded += (_, _) => _pulse?.Stop();
        ActualThemeChanged += (_, _) => { _lastFilled = -1; Update(); };
    }

    public static readonly DependencyProperty LayerProperty =
        DependencyProperty.Register(nameof(Layer), typeof(int), typeof(LayerColumn), new PropertyMetadata(0, (d, _) => ((LayerColumn)d).Update()));

    public static readonly DependencyProperty TotalLayersProperty =
        DependencyProperty.Register(nameof(TotalLayers), typeof(int), typeof(LayerColumn), new PropertyMetadata(0, (d, _) => ((LayerColumn)d).Update()));

    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(LayerColumn), new PropertyMetadata(null, (d, _) => { var c = (LayerColumn)d; c._lastFilled = -1; c.Update(); }));

    public static readonly DependencyProperty EmptyFillProperty =
        DependencyProperty.Register(nameof(EmptyFill), typeof(Brush), typeof(LayerColumn), new PropertyMetadata(null, (d, _) => { var c = (LayerColumn)d; c._lastFilled = -1; c.Update(); }));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(LayerColumn), new PropertyMetadata(false, (d, _) => { var c = (LayerColumn)d; c._lastFilled = -1; c.Update(); }));

    public int Layer { get => (int)GetValue(LayerProperty); set => SetValue(LayerProperty, value); }
    public int TotalLayers { get => (int)GetValue(TotalLayersProperty); set => SetValue(TotalLayersProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? EmptyFill { get => (Brush?)GetValue(EmptyFillProperty); set => SetValue(EmptyFillProperty, value); }

    /// <summary>When printing, the stripe being built breathes gently (unless the user turned animations off).</summary>
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    private void Rebuild()
    {
        // Stripes are 3 px with 2 px gaps: dense enough to read as layers, sparse enough to count progress.
        var count = Math.Clamp((int)((ActualHeight + 2) / 5), 10, 160);
        if (count == _stripes.Count) return;
        _stack.Children.Clear();
        _stripes.Clear();
        for (var i = 0; i < count; i++)
        {
            var r = new Rectangle { Height = 3, RadiusX = 1.5, RadiusY = 1.5, HorizontalAlignment = HorizontalAlignment.Stretch };
            _stripes.Add(r);
            _stack.Children.Insert(0, r); // index 0 is the bottom stripe
        }
        _lastFilled = -1;
        Update();
    }

    private void Update()
    {
        if (_stripes.Count == 0) return;
        var fraction = TotalLayers > 0 ? Math.Clamp((double)Layer / TotalLayers, 0, 1) : 0;
        var filled = (int)Math.Round(fraction * _stripes.Count);
        if (filled == _lastFilled) return;
        _lastFilled = filled;

        var empty = EmptyFill;
        var fill = Fill ?? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        for (var i = 0; i < _stripes.Count; i++)
        {
            _stripes[i].Fill = i < filled ? fill : empty;
            _stripes[i].Opacity = 1;
        }

        _pulse?.Stop();
        _pulse = null;
        var current = Math.Min(filled, _stripes.Count - 1);
        if (IsActive && filled < _stripes.Count && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            _stripes[current].Fill = fill;
            var anim = new DoubleAnimation
            {
                From = 0.25, To = 0.9, Duration = TimeSpan.FromSeconds(1.4),
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Storyboard.SetTarget(anim, _stripes[current]);
            Storyboard.SetTargetProperty(anim, "Opacity");
            _pulse = new Storyboard();
            _pulse.Children.Add(anim);
            _pulse.Begin();
        }
    }
}
