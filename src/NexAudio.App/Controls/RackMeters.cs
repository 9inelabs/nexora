using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NexAudio.App.Controls;

/// <summary>Reduction is a positive dB amount. The scale reads from heavy compression to unity.</summary>
public sealed class RackMeters : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<RackMeters,double>(nameof(Value));
    public static readonly StyledProperty<double> RightProperty = AvaloniaProperty.Register<RackMeters,double>(nameof(Right), -60);
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty,value); }
    public double Right { get => GetValue(RightProperty); set => SetValue(RightProperty,value); }
    public bool Needle { get; set; }
    public bool Stereo { get; set; }
    static RackMeters() => AffectsRender<RackMeters>(ValueProperty, RightProperty);
    private static readonly IBrush Scale = Brush.Parse("#CDD2D9"), Red = Brush.Parse("#FF7169"),
        Signal = Brush.Parse("#46ECB3"), Black = Brush.Parse("#06090B"), Amber = Brush.Parse("#F6C16D");

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 10 || h < 10) return;
        using var clip = ctx.PushClip(new Rect(Bounds.Size));
        void Label(string value, Point p, double size = 10)
        {
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Scale);
            ctx.DrawText(text, new Point(p.X - text.Width/2, p.Y - text.Height/2));
        }
        if (Needle)
        {
            ctx.FillRectangle(Black, new Rect(Bounds.Size), 5);
            var r = Math.Min(w * .62, h * 1.42);
            var y = h * .08 + r;
            Point At(double db, double distance)
            {
                var angle = (.5 - db / 24) * 1.54;
                return new Point(w/2 + Math.Sin(angle)*distance, y - Math.Cos(angle)*distance);
            }
            var normal = new Pen(Scale, 3);
            var hot = new Pen(Red, 3);
            for (int i = 0; i < 96; i++)
                ctx.DrawLine(i < 12 ? hot : normal, At(i/4d,r), At((i+1)/4d,r));
            for (int db = 0; db <= 24; db++)
            {
                ctx.DrawLine(new Pen(Scale), At(db,r-2), At(db,r-(db%3 == 0 ? 11 : 6)));
                if (db%6 == 0 || (db==3 && r>110)) Label((-db).ToString(), At(db,r-19));
            }
            var tip = At(Math.Clamp(Value,0,24),r+4);
            ctx.DrawLine(new Pen(Brushes.Black,4), new Point(w/2,y), tip);
            ctx.DrawLine(new Pen(Brushes.White,1.6), new Point(w/2,y), tip);
            Label($"{-Value:0.0} dB",new Point(w/2,h*.81),13);
            return;
        }
        var width = Math.Min(11, (w-6)/5);
        var x = w/2 + 8;
        double Y(double db) => 7 + (h-14)*Math.Clamp(-db/60,0,1);
        for (int i = 0; i <= 60; i+=2)
        {
            var y = Y(-i);
            var left = x - (Stereo ? width+2 : width/2);
            ctx.DrawLine(new Pen(Scale,.6),new Point(left-5,y),new Point(left-2,y));
            if (i%10==0) Label((-i).ToString(),new Point(left-16,y));
        }
        void Bar(double start,double db)
        {
            ctx.FillRectangle(Black,new Rect(start,5,width,h-10),2);
            foreach (var (bottom,top,brush) in new[] {(-60,-12,Signal),(-12,-3,Amber),(-3,0,Red)})
                if (db > bottom)
                {
                    var y = Y(Math.Min(db,top));
                    ctx.FillRectangle(brush,new Rect(start,y,width,Y(bottom)-y));
                }
        }
        Bar(x-(Stereo ? width+2 : width/2), Value);
        if (Stereo) Bar(x+2,Right);
    }
}
