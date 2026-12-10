using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>A small drawing of a layout's boxes, for its button.</summary>
public sealed class LayoutGlyph : Control
{
    public static readonly StyledProperty<LayoutInfo?> LayoutProperty = AvaloniaProperty.Register<LayoutGlyph, LayoutInfo?>(nameof(Layout));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<LayoutGlyph, IBrush?>(nameof(Fill));

    static LayoutGlyph() => AffectsRender<LayoutGlyph>(LayoutProperty, FillProperty);

    public LayoutInfo? Layout { get => GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Layout is not { } layout) return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        var fill = Fill ?? Brushes.Gray;
        context.DrawRectangle(null, new Pen(fill, 1) { }, new Rect(0.5, 0.5, w - 1, h - 1), 2, 2);
        foreach (var b in layout.Boxes)
        {
            var (x, y, bw, bh) = LayoutInfo.Place(b, 2, w, h);
            context.DrawRectangle(fill, null, new Rect(x, y, bw, bh), 1.5, 1.5);
        }
    }
}
