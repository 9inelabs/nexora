using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexora.App.Controls;

/// <summary>
/// Draws its content bigger or smaller (the Size setting) while still filling all the room it is given:
/// at 90 % the content is laid out in 1/0.9 of the space and then drawn at 90 %, so nothing is left empty. When the
/// window is too small for everything at the chosen size, it is drawn just small enough to fit, so nothing overlaps.
/// </summary>
public sealed class ScaleBox : Decorator
{
    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<ScaleBox, double>(nameof(Scale), 1);

    static ScaleBox() => AffectsMeasure<ScaleBox>(ScaleProperty, FitHeightProperty, FitWidthProperty);

    public double Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    /// <summary>The least height (at 100 %) the content needs; a size that would need more than the window has is drawn smaller.</summary>
    public static readonly StyledProperty<double> FitHeightProperty = AvaloniaProperty.Register<ScaleBox, double>(nameof(FitHeight));
    public double FitHeight { get => GetValue(FitHeightProperty); set => SetValue(FitHeightProperty, value); }

    /// <summary>The least width (at 100 %) the content needs, the same way as <see cref="FitHeight"/>.</summary>
    public static readonly StyledProperty<double> FitWidthProperty = AvaloniaProperty.Register<ScaleBox, double>(nameof(FitWidth));
    public double FitWidth { get => GetValue(FitWidthProperty); set => SetValue(FitWidthProperty, value); }

    private double _applied = double.NaN;

    private double S => Scale is > 0.3 and < 4 ? Scale : 1;

    /// <summary>The size really drawn: smaller than <see cref="Scale"/> when the window is too small for everything at that size.</summary>
    public double Effective { get; private set; } = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null) return default;
        var s = S;
        // Never bigger than the window can hold: the screen needs FitHeight points of height to show its panels.
        if (double.IsFinite(availableSize.Height) && availableSize.Height > 0 && FitHeight > 0)
            s = Math.Max(0.5, Math.Min(s, availableSize.Height / FitHeight));
        if (double.IsFinite(availableSize.Width) && availableSize.Width > 0 && FitWidth > 0)
            s = Math.Max(0.5, Math.Min(s, availableSize.Width / FitWidth));
        Effective = s;
        Child.Measure(new Size(availableSize.Width / s, availableSize.Height / s));
        return new Size(Math.Min(Child.DesiredSize.Width * s, availableSize.Width), Math.Min(Child.DesiredSize.Height * s, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is null) return finalSize;
        var s = Effective;
        if (_applied != s || Child.RenderTransform is null != (s == 1))
        {
            _applied = s;
            Child.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
            Child.RenderTransform = s == 1 ? null : new ScaleTransform(s, s);
        }
        Child.Arrange(new Rect(0, 0, finalSize.Width / s, finalSize.Height / s));
        return finalSize;
    }
}
