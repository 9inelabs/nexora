using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexora.Audio.X32;

namespace NexAudio.App.Controls;

public sealed class ConsoleMatrix : Control
{
    public static readonly StyledProperty<ConsoleReturn[]> RoutesProperty =
        AvaloniaProperty.Register<ConsoleMatrix,ConsoleReturn[]>(nameof(Routes), []);
    public ConsoleReturn[] Routes
    {
        get => GetValue(RoutesProperty);
        set => SetValue(RoutesProperty,value);
    }
    static ConsoleMatrix() => AffectsRender<ConsoleMatrix>(RoutesProperty);
    public override void Render(DrawingContext c)
    {
        const int pad = 22;
        double step = (Math.Min(Bounds.Width,Bounds.Height)-pad-4)/32;
        if (step <= 0) return;
        double end = pad+step*32;
        c.FillRectangle(GraphKit.Back,new Rect(pad,pad,step*32,step*32));
        for (int i=0;i<=32;i++)
        {
            double offset = pad+step*i;
            var pen = i%8 == 0 ? GraphKit.GridStrong : GraphKit.Grid;
            c.DrawLine(pen,new Point(pad,offset),new Point(end,offset));
            c.DrawLine(pen,new Point(offset,pad),new Point(offset,end));
            if (i%4 != 0 && i != 1) continue;
            if (i == 0) continue;
            var label = GraphKit.Text($"{i:00}",10,GraphKit.Bright);
            c.DrawText(label,new Point(offset-step/2-6,2));
            c.DrawText(label,new Point(1,offset-step/2-6));
        }
        foreach (var r in Routes)
        {
            var color = Routes.Count(t => t.Channel == r.Channel) > 1 ? Brushes.Orange : Brushes.MediumSpringGreen;
            c.FillRectangle(color,new Rect(pad+(r.Channel-1)*step,pad+(r.Usb-1)*step,step,step));
        }
    }
}
