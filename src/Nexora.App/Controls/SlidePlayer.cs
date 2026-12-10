using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// One slide with every object in its own holder, so animations can move, fade, turn, blur and wipe each object
/// without building the slide again.
/// </summary>
public sealed class SlideStage : Canvas
{
    private sealed class Item
    {
        public required SlideObject O;
        public required Panel Host;
        public Control? Content;
        public required ScaleTransform Scale;
        public required RotateTransform Turn;
        public required TranslateTransform Move;
        public BuildEffect? Mode;
        public int Chars = -1;
        public StackPanel? Lines;
    }

    private readonly DeckTheme _theme;
    private readonly bool _live;
    private readonly Dictionary<string, Item> _items = new();

    public double SW { get; }
    public double SH { get; }
    public DeckSlide Slide { get; }

    /// <summary>The slide's background picture, if it has one (faded separately in a Morph).</summary>
    public Control? BackgroundPicture { get; }

    public SlideStage(DeckSlide slide, DeckTheme theme, double w, double h, bool live, bool paintBackground = true)
    {
        (Slide, _theme, SW, SH, _live) = (slide, theme, w, h, live);
        Width = w;
        Height = h;
        ClipToBounds = true;
        if (paintBackground) Background = DeckRenderer.Brush(slide.Background ?? theme.Background);
        if (slide.BackgroundFile is { } bgFile && MediaImages.Get(bgFile) is { } bmp)
        {
            BackgroundPicture = new Image { Source = bmp, Stretch = Stretch.UniformToFill, Width = w, Height = h };
            Children.Add(BackgroundPicture);
        }
        foreach (var o in slide.Objects)
        {
            if (o.Hidden) continue;
            var scale = new ScaleTransform(1, 1);
            var turn = new RotateTransform(0);
            var move = new TranslateTransform(0, 0);
            var host = new Panel
            {
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = new TransformGroup { Children = { scale, turn, move } },
            };
            var item = new Item { O = o, Host = host, Scale = scale, Turn = turn, Move = move };
            if (!Fill(item, o)) continue;
            _items[o.Id] = item;
            Children.Add(host);
            Apply(item, Pose.Still);
        }
    }

    public IEnumerable<string> Ids => _items.Keys;

    /// <summary>The control that holds one object (for fading whole objects in a transition).</summary>
    public Control? HostOf(string id) => _items.TryGetValue(id, out var i) ? i.Host : null;

    private static bool Reflows(SlideObjectKind k) => k is SlideObjectKind.Text or SlideObjectKind.Verse or SlideObjectKind.Shape or SlideObjectKind.Line or SlideObjectKind.Table;

    private bool Fill(Item item, SlideObject o)
    {
        var c = DeckRenderer.Object(o, _theme, SW, SH, _live);
        if (c is null) return false;
        var (x, y, bw, bh) = DeckRenderer.Box(o, SW, SH);
        if (!Reflows(o.Kind))
        {
            // Pictures, video, QR codes: drawn once at their own size and stretched with the holder, so a Morph never
            // has to rebuild (and restart) a playing video.
            c.Width = bw;
            c.Height = bh;
            c = new Viewbox { Stretch = Stretch.Fill, Child = c };
        }
        item.Content = c;
        item.Mode = null;
        item.Chars = -1;
        item.Lines = null;
        item.Host.Children.Clear();
        item.Host.Children.Add(c);
        item.O = o;
        Position(item.Host, x, y, bw, bh);
        return true;
    }

    private static void Position(Control host, double x, double y, double bw, double bh)
    {
        host.Width = bw;
        host.Height = bh;
        SetLeft(host, x);
        SetTop(host, y);
    }

    /// <summary>Shows an object with a new look part way through a Morph.</summary>
    public void Morph(string id, SlideObject look)
    {
        if (!_items.TryGetValue(id, out var item)) return;
        if (Reflows(look.Kind)) Fill(item, look);
        else
        {
            var (x, y, bw, bh) = DeckRenderer.Box(look, SW, SH);
            Position(item.Host, x, y, bw, bh);
            item.O = look;
        }
        Apply(item, Pose.Still);
    }

    /// <summary>Puts back an object's own look (after a Morph).</summary>
    public void Restore(SlideObject o)
    {
        if (!_items.TryGetValue(o.Id, out var item) || ReferenceEquals(item.O, o)) return;
        if (Reflows(o.Kind)) Fill(item, o);
        else
        {
            // Never rebuild a picture or video here: a playing video would restart (or lose its picture).
            var (x, y, bw, bh) = DeckRenderer.Box(o, SW, SH);
            Position(item.Host, x, y, bw, bh);
            item.O = o;
        }
    }

    public void Apply(IReadOnlyDictionary<string, Pose>? poses)
    {
        foreach (var (id, item) in _items)
            Apply(item, poses is not null && poses.TryGetValue(id, out var p) ? p : Pose.Still);
    }

    private void Apply(Item item, Pose p)
    {
        var o = item.O;
        var host = item.Host;
        host.IsVisible = !p.Gone;
        if (p.Gone) return;
        host.Opacity = o.Opacity * p.Opacity;
        item.Scale.ScaleX = item.Scale.ScaleY = p.Scale;
        item.Turn.Angle = o.Rotation + p.Turn;
        item.Move.X = p.Dx * SW;
        item.Move.Y = p.Dy * SH;
        host.Effect = p.Blur > 0.5 ? new BlurEffect { Radius = p.Blur } : null;

        var words = o.Kind is SlideObjectKind.Text or SlideObjectKind.Verse;
        var text = o.Kind == SlideObjectKind.Verse && o.Text.Trim().Length == 0 ? o.Data : o.Text;
        if (words && p.Partial == BuildEffect.TypeOn)
        {
            var n = (int)Math.Round(text.Length * Math.Clamp(p.Reveal, 0, 1));
            if (item.Mode != BuildEffect.TypeOn || item.Chars != n)
            {
                var (_, _, bw, bh) = DeckRenderer.Box(o, SW, SH);
                // Keep the full text's layout (so lines don't jump) and hide the part not typed yet.
                var shown = DeckRenderer.Words(o, text[..n] + new string(' ', 0), bw, bh);
                Swap(item, shown);
                item.Mode = BuildEffect.TypeOn;
                item.Chars = n;
            }
            host.Clip = null;
            return;
        }
        if (words && p.Partial == BuildEffect.RiseByLine)
        {
            if (item.Mode != BuildEffect.RiseByLine || item.Lines is null)
            {
                var (_, _, bw, bh) = DeckRenderer.Box(o, SW, SH);
                var stack = new StackPanel { Width = bw };
                foreach (var para in text.Split('\n'))
                {
                    var tb = DeckRenderer.TextOf(o, para.Length == 0 ? " " : para);
                    tb.RenderTransform = new TranslateTransform();
                    stack.Children.Add(tb);
                }
                var valign = o.VAlign switch { "middle" => VerticalAlignment.Center, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Top };
                Control holder = o.AutoFit
                    ? new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = stack, VerticalAlignment = valign, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = bw, MaxHeight = bh }
                    : stack.Also(s => s.VerticalAlignment = valign);
                Swap(item, new Panel { Children = { holder } });
                item.Lines = stack;
                item.Mode = BuildEffect.RiseByLine;
            }
            var count = item.Lines.Children.Count;
            var span = count <= 1 ? 1 : Math.Min(1, 2.0 / (count + 1));
            for (var i = 0; i < count; i++)
            {
                var start = count <= 1 ? 0 : i * (1 - span) / (count - 1);
                var lp = Math.Clamp((p.Reveal - start) / span, 0, 1);
                var e = 1 - Math.Pow(1 - lp, 3);
                var line = item.Lines.Children[i];
                line.Opacity = e;
                if (line.RenderTransform is TranslateTransform t) t.Y = (1 - e) * o.FontSize * 0.6;
            }
            host.Clip = null;
            return;
        }
        if (item.Mode is not null) Fill(item, o); // an animation that changed the words has finished

        if (p.Reveal < 1)
        {
            var (_, _, bw, bh) = DeckRenderer.Box(o, SW, SH);
            var r = Math.Clamp(p.Reveal, 0, 1);
            // A little extra round the edges so strokes and shadows outside the box still show.
            var pad = 40.0;
            host.Clip = new RectangleGeometry(p.RevealFrom switch
            {
                MotionDirection.Left => new Rect(-pad, -pad, (bw + pad) * r, bh + 2 * pad),
                MotionDirection.Right => new Rect(bw - (bw + pad) * r, -pad, (bw + pad) * r + pad, bh + 2 * pad),
                MotionDirection.Up => new Rect(-pad, -pad, bw + 2 * pad, (bh + pad) * r),
                _ => new Rect(-pad, bh - (bh + pad) * r, bw + 2 * pad, (bh + pad) * r + pad),
            });
        }
        else host.Clip = null;
    }

    private static void Swap(Item item, Control c)
    {
        item.Host.Children.Clear();
        item.Host.Children.Add(c);
        item.Content = c;
    }
}

/// <summary>
/// A presentation on a screen, playing its transition and animations. Every frame is worked out from the time the
/// Live Output PC sent the slide, so all screens move together and a redraw carries on from the right place.
/// </summary>
public sealed class SlidePlayer : Panel
{
    /// <summary>The clock (the screenshot harness stops it to capture a moment).</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    private readonly PresentationShow _show;
    private readonly SlideStage _new;
    private readonly SlideStage? _old;
    private readonly Panel _slide;
    private readonly IReadOnlyList<(SlideObject From, SlideObject To)> _pairs = [];
    private readonly HashSet<string> _pairedOld = new();
    private readonly double _transitionMs;
    private readonly double _total;
    private readonly int _fromStep;
    private readonly string _bgOld, _bgNew;
    private readonly IReadOnlyDictionary<string, Pose>? _oldPoses;
    private bool _running;
    private bool _finished;

    public SlidePlayer(PresentationShow show, double screenW, double screenH, bool live)
    {
        _show = show;
        var (w, h) = (show.Width, show.Height);
        var slide = show.Slide;
        var arrival = slide.Arrival;
        var change = show.Animate && !show.IsBuildStep && show.Before is not null && arrival.Kind != SlideTransitionKind.Cut;
        _transitionMs = change ? arrival.Ms : 0;
        _fromStep = show.IsBuildStep ? show.FromStep : -1;
        _bgNew = slide.Background ?? show.Look.Background;
        _bgOld = show.Before?.Background ?? show.Look.Background;

        var morph = change && arrival.Kind == SlideTransitionKind.Morph;
        _new = new SlideStage(slide, show.Look, w, h, live, paintBackground: !morph);
        if (change)
        {
            _old = new SlideStage(show.Before!, show.Look, w, h, live: false, paintBackground: !morph);
            _oldPoses = SlideMotion.Poses(show.Before!, SlideMotion.Steps(show.Before!), 1e12);
            _old.Apply(_oldPoses);
        }
        if (morph)
        {
            _pairs = SlideMotion.Matches(show.Before!, slide);
            foreach (var (f, _) in _pairs) _pairedOld.Add(f.Id);
        }

        _slide = new Panel { Width = w, Height = h, ClipToBounds = true };
        if (morph) _slide.Background = DeckRenderer.Brush(_bgOld);
        if (_old is not null) _slide.Children.Add(_old);
        _slide.Children.Add(_new);

        // How long until everything has stopped moving.
        var steps = show.Animate ? StepLengthNow() : 0;
        _total = _transitionMs + steps;

        Width = screenW;
        Height = screenH;
        ClipToBounds = true;
        Background = DeckRenderer.Brush(_bgNew);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Width = screenW, Height = screenH, Child = _slide });

        Render(show.Animate ? ElapsedMs() : 1e12);
    }

    private double StepLengthNow() => SlideMotion.StepLength(_show.Slide, _show.Step);

    private double ElapsedMs()
    {
        if (_show.StartUtc == default) return 1e12;
        var ms = (Now() - _show.StartUtc).TotalMilliseconds;
        // A PC whose clock is out by a lot just shows the end.
        return ms < -2000 || ms > 600_000 ? 1e12 : Math.Max(0, ms);
    }

    /// <summary>Draws the moment <paramref name="ms"/> after the slide was sent.</summary>
    public void Render(double ms)
    {
        var slide = _show.Slide;
        var t = _transitionMs <= 0 ? 1 : Math.Clamp(ms / _transitionMs, 0, 1);
        var e = SlideMotion.Ease(t);

        // Animations on the slide: this click's play after the transition; earlier clicks are done.
        var buildMs = _show.Animate ? ms - _transitionMs : 1e12;
        var poses = SlideMotion.Poses(slide, _show.Step, buildMs);
        _new.Apply(poses);

        if (_old is not null)
        {
            var w = _show.Width;
            var h = _show.Height;
            var arrival = slide.Arrival;
            _old.IsVisible = t < 1;
            _new.RenderTransform = null;
            _new.Clip = null;
            _new.Opacity = 1;
            _old.Opacity = 1;
            _old.RenderTransform = null;
            switch (arrival.Kind)
            {
                case SlideTransitionKind.Fade:
                    _new.Opacity = e;
                    break;
                case SlideTransitionKind.Push:
                {
                    var (dx, dy) = arrival.Direction switch
                    {
                        MotionDirection.Left => (-w, 0.0),
                        MotionDirection.Right => (w, 0.0),
                        MotionDirection.Up => (0.0, -h),
                        _ => (0.0, h),
                    };
                    _new.RenderTransform = new TranslateTransform(dx * (1 - e), dy * (1 - e));
                    _old.RenderTransform = new TranslateTransform(-dx * e, -dy * e);
                    break;
                }
                case SlideTransitionKind.Wipe:
                    _new.Clip = new RectangleGeometry(arrival.Direction switch
                    {
                        MotionDirection.Left => new Rect(0, 0, w * e, h),
                        MotionDirection.Right => new Rect(w * (1 - e), 0, w * e, h),
                        MotionDirection.Up => new Rect(0, 0, w, h * e),
                        _ => new Rect(0, h * (1 - e), w, h * e),
                    });
                    break;
                case SlideTransitionKind.Zoom:
                    _new.RenderTransformOrigin = RelativePoint.Center;
                    _new.RenderTransform = new ScaleTransform(0.82 + 0.18 * e, 0.82 + 0.18 * e);
                    _new.Opacity = e;
                    _old.RenderTransformOrigin = RelativePoint.Center;
                    _old.RenderTransform = new ScaleTransform(1 + 0.08 * e, 1 + 0.08 * e);
                    _old.Opacity = 1 - e;
                    break;
                case SlideTransitionKind.Morph:
                    RenderMorph(e, t >= 1, poses);
                    break;
            }
        }
        _finished = ms >= _total;
    }

    private void RenderMorph(double e, bool done, IReadOnlyDictionary<string, Pose> poses)
    {
        _slide.Background = DeckRenderer.Brush(SlideMotion.MixColour(_bgOld, _bgNew, e));
        if (_new.BackgroundPicture is { } np) np.Opacity = e;
        if (_old!.BackgroundPicture is { } op) op.Opacity = 1 - e;
        _old.Apply(_oldPoses);
        var pairedNew = new HashSet<string>();
        foreach (var (f, to) in _pairs)
        {
            pairedNew.Add(to.Id);
            if (done) _new.Restore(to);
            else _new.Morph(to.Id, SlideMotion.Between(f, to, e));
        }
        foreach (var id in _new.Ids)
        {
            if (pairedNew.Contains(id) || _new.HostOf(id) is not { IsVisible: true } host) continue;
            host.Opacity *= e;
        }
        foreach (var id in _old.Ids)
        {
            if (_old.HostOf(id) is not { } host) continue;
            if (_pairedOld.Contains(id)) host.IsVisible = false;
            else host.Opacity *= 1 - e;
        }
        if (done) _new.Apply(poses);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_finished && !_running) Tick();
    }

    private void Tick()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            _running = false;
            return;
        }
        _running = true;
        top.RequestAnimationFrame(_ =>
        {
            if (TopLevel.GetTopLevel(this) is null) { _running = false; return; }
            Render(ElapsedMs());
            if (_finished) { _running = false; return; }
            Tick();
        });
    }

    /// <summary>The longest a slide's transition and one click of animations can take.</summary>
    public double TotalMs => _total;
}
