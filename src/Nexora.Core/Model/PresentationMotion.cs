namespace Nexora.Core.Model;

/// <summary>How a slide comes onto the screen after the one before.</summary>
public enum SlideTransitionKind { Cut, Fade, Push, Wipe, Zoom, Morph }

public enum MotionDirection { Left, Right, Up, Down }

/// <summary>
/// The way into a slide. Morph glides every object that has the same name on both slides to its new place, size,
/// turn and colour; objects only on the new slide fade in and objects only on the old one fade out.
/// </summary>
public sealed record SlideTransition(SlideTransitionKind Kind = SlideTransitionKind.Fade, int Ms = 600, MotionDirection Direction = MotionDirection.Left)
{
    public const int MaxMs = 5000;

    public static SlideTransition Default { get; } = new(SlideTransitionKind.Fade, 300);

    public SlideTransition Clamped() => this with { Ms = Kind == SlideTransitionKind.Cut ? 0 : Math.Clamp(Ms, 100, MaxMs) };

    public static string Name(SlideTransitionKind k) => k.ToString();
}

/// <summary>Entrance (comes in), emphasis (moves where it is), exit (goes) or a motion path (travels and stays).</summary>
public enum BuildType { Entrance, Emphasis, Exit, Path }

public enum BuildEffect
{
    // Entrance
    Fade, Rise, RiseByLine, TypeOn, ZoomIn, BlurIn, WipeIn, FlyIn,
    // Emphasis
    Pulse, Grow, Shake, Spin,
    // Exit
    FadeOut, Sink, ZoomOut, WipeOut, FlyOut,
    // Path
    Travel,
}

public enum BuildStart { OnClick, WithPrevious, AfterPrevious }

/// <summary>One point of a motion path: how far the object has moved from its place, in parts of the slide.</summary>
public readonly record struct PathPoint(double X, double Y);

/// <summary>One animation on one object.</summary>
public sealed record SlideBuild(
    string ObjectId,
    BuildType Type,
    BuildEffect Effect,
    BuildStart Start = BuildStart.OnClick,
    int DelayMs = 0,
    int Ms = 600,
    /// <summary>Fly in and out, and wipes: which way.</summary>
    MotionDirection Direction = MotionDirection.Left,
    /// <summary>Motion paths: the way it travels, from (0, 0).</summary>
    IReadOnlyList<PathPoint>? Path = null)
{
    public SlideBuild Clamped() => this with
    {
        DelayMs = Math.Clamp(DelayMs, 0, 20000),
        Ms = Math.Clamp(Ms, 50, 20000),
        Effect = SlideMotion.EffectsFor(Type).Contains(Effect) ? Effect : SlideMotion.EffectsFor(Type)[0],
        Path = Type == BuildType.Path ? (Path is { Count: >= 2 } p ? p.Take(64).Select(x => new PathPoint(Math.Clamp(x.X, -3, 3), Math.Clamp(x.Y, -3, 3))).ToList() : SlideMotion.LinePath(0.2, 0)) : null,
    };
}

/// <summary>Where an object is, part way through its animations: multiplied and added onto its own place.</summary>
public readonly record struct Pose(double Opacity, double Dx, double Dy, double Scale, double Turn, double Blur, double Reveal, MotionDirection RevealFrom, BuildEffect? Partial)
{
    public static Pose Still { get; } = new(1, 0, 0, 1, 0, 0, 1, MotionDirection.Left, null);
    public bool Gone => Opacity <= 0.001;
}

/// <summary>A build placed on its slide's timeline: which click it belongs to, and when it starts and ends after that click.</summary>
public readonly record struct TimedBuild(SlideBuild Build, int Step, double StartMs, double EndMs);

/// <summary>
/// Animation timing and maths. The same answers on every PC: the screens work out each frame from the time the slide
/// was sent, so a screen that redraws part way through carries on from the right place.
/// </summary>
public static class SlideMotion
{
    public static IReadOnlyList<BuildEffect> EffectsFor(BuildType t) => t switch
    {
        BuildType.Entrance => [BuildEffect.Fade, BuildEffect.Rise, BuildEffect.RiseByLine, BuildEffect.TypeOn, BuildEffect.ZoomIn, BuildEffect.BlurIn, BuildEffect.WipeIn, BuildEffect.FlyIn],
        BuildType.Emphasis => [BuildEffect.Pulse, BuildEffect.Grow, BuildEffect.Shake, BuildEffect.Spin],
        BuildType.Exit => [BuildEffect.FadeOut, BuildEffect.Sink, BuildEffect.ZoomOut, BuildEffect.WipeOut, BuildEffect.FlyOut],
        _ => [BuildEffect.Travel],
    };

    public static string Name(BuildEffect e) => e switch
    {
        BuildEffect.Fade => "Fade",
        BuildEffect.Rise => "Rise in",
        BuildEffect.RiseByLine => "Rise by line",
        BuildEffect.TypeOn => "Type on",
        BuildEffect.ZoomIn => "Zoom in",
        BuildEffect.BlurIn => "Blur in",
        BuildEffect.WipeIn => "Wipe in",
        BuildEffect.FlyIn => "Fly in",
        BuildEffect.Pulse => "Pulse",
        BuildEffect.Grow => "Grow",
        BuildEffect.Shake => "Shake",
        BuildEffect.Spin => "Spin",
        BuildEffect.FadeOut => "Fade out",
        BuildEffect.Sink => "Sink out",
        BuildEffect.ZoomOut => "Zoom out",
        BuildEffect.WipeOut => "Wipe out",
        BuildEffect.FlyOut => "Fly out",
        _ => "Motion path",
    };

    public static string StartName(BuildStart s) => s switch
    {
        BuildStart.OnClick => "On click",
        BuildStart.WithPrevious => "With previous",
        _ => "After previous",
    };

    // ---------- Paths ----------

    public static IReadOnlyList<PathPoint> LinePath(double dx, double dy) => [new(0, 0), new(dx, dy)];

    /// <summary>A curve to (dx, dy) that bows out by <paramref name="bow"/> (parts of the slide) to the left of the way it goes.</summary>
    public static IReadOnlyList<PathPoint> ArcPath(double dx, double dy, double bow = 0.12)
    {
        var len = Math.Sqrt(dx * dx + dy * dy);
        var (nx, ny) = len < 1e-9 ? (0.0, -1.0) : (dy / len, -dx / len);
        var cx = dx / 2 + nx * bow * 2;
        var cy = dy / 2 + ny * bow * 2;
        var pts = new List<PathPoint>();
        for (var i = 0; i <= 16; i++)
        {
            var t = i / 16.0;
            var a = (1 - t) * (1 - t);
            var b = 2 * (1 - t) * t;
            var c = t * t;
            pts.Add(new PathPoint(b * cx + c * dx, b * cy + c * dy));
        }
        return pts;
    }

    /// <summary>The same path, turned and stretched so it ends at (dx, dy) (dragging the end of a path in the editor).</summary>
    public static IReadOnlyList<PathPoint> EndAt(IReadOnlyList<PathPoint> path, double dx, double dy)
    {
        if (path.Count < 2) return LinePath(dx, dy);
        var end = path[^1];
        var from = Math.Sqrt(end.X * end.X + end.Y * end.Y);
        if (from < 1e-9) return LinePath(dx, dy);
        var to = Math.Sqrt(dx * dx + dy * dy);
        var k = to / from;
        var turn = Math.Atan2(dy, dx) - Math.Atan2(end.Y, end.X);
        var (cos, sin) = (Math.Cos(turn), Math.Sin(turn));
        return path.Select(p => new PathPoint(k * (p.X * cos - p.Y * sin), k * (p.X * sin + p.Y * cos))).ToList();
    }

    public static PathPoint Along(IReadOnlyList<PathPoint>? path, double p)
    {
        if (path is not { Count: >= 2 }) return new PathPoint(0, 0);
        var lengths = new double[path.Count - 1];
        double total = 0;
        for (var i = 0; i < lengths.Length; i++)
        {
            var dx = path[i + 1].X - path[i].X;
            var dy = path[i + 1].Y - path[i].Y;
            lengths[i] = Math.Sqrt(dx * dx + dy * dy);
            total += lengths[i];
        }
        if (total < 1e-12) return path[^1];
        var want = Math.Clamp(p, 0, 1) * total;
        for (var i = 0; i < lengths.Length; i++)
        {
            if (want <= lengths[i] || i == lengths.Length - 1)
            {
                var f = lengths[i] < 1e-12 ? 1 : Math.Clamp(want / lengths[i], 0, 1);
                return new PathPoint(path[i].X + (path[i + 1].X - path[i].X) * f, path[i].Y + (path[i + 1].Y - path[i].Y) * f);
            }
            want -= lengths[i];
        }
        return path[^1];
    }

    // ---------- Timing ----------

    /// <summary>
    /// Places the slide's builds on its clicks. Builds before the first "On click" play by themselves when the slide comes
    /// up (step 0); each "On click" starts the next step, and the builds "with" or "after" it join that step.
    /// </summary>
    public static IReadOnlyList<TimedBuild> Plan(DeckSlide slide)
    {
        var list = new List<TimedBuild>();
        var builds = slide.Builds ?? [];
        var ids = slide.Objects.Select(o => o.Id).ToHashSet();
        var step = 0;
        double prevStart = 0, prevEnd = 0;
        var first = true;
        foreach (var raw in builds)
        {
            if (!ids.Contains(raw.ObjectId)) continue;
            var b = raw.Clamped();
            double start;
            if (b.Start == BuildStart.OnClick)
            {
                step++;
                start = b.DelayMs;
            }
            else if (b.Start == BuildStart.WithPrevious && !first) start = prevStart + b.DelayMs;
            else if (b.Start == BuildStart.AfterPrevious && !first) start = prevEnd + b.DelayMs;
            else start = b.DelayMs;
            var end = start + b.Ms;
            list.Add(new TimedBuild(b, step, start, end));
            prevStart = start;
            prevEnd = end;
            first = false;
        }
        return list;
    }

    /// <summary>How many clicks the slide takes before the next slide.</summary>
    public static int Steps(DeckSlide slide) => Plan(slide).Select(t => t.Step).DefaultIfEmpty(0).Max();

    /// <summary>How long step <paramref name="step"/> takes to play out, in milliseconds.</summary>
    public static double StepLength(DeckSlide slide, int step) =>
        Plan(slide).Where(t => t.Step == step).Select(t => t.EndMs).DefaultIfEmpty(0).Max();

    /// <summary>A gentle ease in and out.</summary>
    public static double Ease(double p)
    {
        p = Math.Clamp(p, 0, 1);
        return p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
    }

    private static double EaseOut(double p) => 1 - Math.Pow(1 - Math.Clamp(p, 0, 1), 3);

    /// <summary>One build's effect at progress <paramref name="p"/> (0 to 1).</summary>
    public static Pose Effect(SlideBuild b, SlideObject o, double p)
    {
        var e = EaseOut(p);
        var still = Pose.Still;
        (double X, double Y) Off(MotionDirection d, double amount) => d switch
        {
            MotionDirection.Left => (-(o.X + o.W) * amount - 0.02 * amount, 0),
            MotionDirection.Right => ((1 - o.X) * amount + 0.02 * amount, 0),
            MotionDirection.Up => (0, -(o.Y + o.H) * amount - 0.02 * amount),
            _ => (0, (1 - o.Y) * amount + 0.02 * amount),
        };
        switch (b.Effect)
        {
            case BuildEffect.Fade: return still with { Opacity = e };
            case BuildEffect.Rise: return still with { Opacity = e, Dy = (1 - e) * 0.05 };
            case BuildEffect.RiseByLine: return still with { Reveal = p, Partial = BuildEffect.RiseByLine, Opacity = p > 0 ? 1 : 0 };
            case BuildEffect.TypeOn: return still with { Reveal = p, Partial = BuildEffect.TypeOn, Opacity = p > 0 ? 1 : 0 };
            case BuildEffect.ZoomIn: return still with { Opacity = e, Scale = 0.55 + 0.45 * e };
            case BuildEffect.BlurIn: return still with { Opacity = e, Blur = (1 - e) * 28 };
            case BuildEffect.WipeIn: return still with { Reveal = Ease(p), RevealFrom = b.Direction, Opacity = p > 0 ? 1 : 0 };
            case BuildEffect.FlyIn:
            {
                var (x, y) = Off(b.Direction, 1 - e);
                return still with { Dx = x, Dy = y };
            }
            case BuildEffect.Pulse: return still with { Scale = 1 + 0.08 * Math.Sin(Math.PI * Math.Clamp(p, 0, 1)) };
            case BuildEffect.Grow: return still with { Scale = 1 + 0.15 * Ease(p) };
            case BuildEffect.Shake: return still with { Dx = 0.012 * Math.Sin(Math.Clamp(p, 0, 1) * 8 * Math.PI) * (1 - Math.Clamp(p, 0, 1)) };
            case BuildEffect.Spin: return still with { Turn = 360 * Ease(p) % 360 };
            case BuildEffect.FadeOut: return still with { Opacity = 1 - e };
            case BuildEffect.Sink: return still with { Opacity = 1 - e, Dy = 0.05 * e };
            case BuildEffect.ZoomOut: return still with { Opacity = 1 - e, Scale = 1 - 0.45 * e };
            case BuildEffect.WipeOut: return still with { Reveal = 1 - Ease(p), RevealFrom = b.Direction, Opacity = p < 1 ? 1 : 0 };
            case BuildEffect.FlyOut:
            {
                var (x, y) = Off(b.Direction, Ease(p));
                return still with { Dx = x, Dy = y, Opacity = p < 1 ? 1 : 0 };
            }
            default:
            {
                var at = Along(b.Path, Ease(p));
                return still with { Dx = at.X, Dy = at.Y };
            }
        }
    }

    private static Pose Combine(Pose a, Pose b) => new(
        a.Opacity * b.Opacity, a.Dx + b.Dx, a.Dy + b.Dy, a.Scale * b.Scale, a.Turn + b.Turn, Math.Max(a.Blur, b.Blur),
        b.Partial is not null || b.Reveal < 1 ? b.Reveal : a.Reveal,
        b.Reveal < 1 ? b.RevealFrom : a.RevealFrom,
        b.Partial ?? a.Partial);

    /// <summary>
    /// Every object's pose with <paramref name="step"/> clicks done, <paramref name="ms"/> milliseconds into that click's
    /// builds (use a large number for "finished"). Builds of later clicks have not started: objects that come in
    /// later are not there yet.
    /// </summary>
    public static Dictionary<string, Pose> Poses(DeckSlide slide, int step, double ms)
    {
        var poses = slide.Objects.ToDictionary(o => o.Id, _ => Pose.Still);
        var objects = slide.Objects.ToDictionary(o => o.Id);
        foreach (var t in Plan(slide))
        {
            var o = objects[t.Build.ObjectId];
            double p;
            if (t.Step < step) p = 1;
            else if (t.Step == step) p = t.Build.Ms <= 0 ? 1 : Math.Clamp((ms - t.StartMs) / t.Build.Ms, 0, 1);
            else
            {
                // Not reached yet: only an entrance changes anything (it is not on the slide yet).
                if (t.Build.Type != BuildType.Entrance) continue;
                poses[o.Id] = poses[o.Id] with { Opacity = 0 };
                continue;
            }
            // An entrance that has not started keeps the object off the slide; one already done leaves it alone.
            if (t.Build.Type == BuildType.Entrance && p >= 1) continue;
            poses[o.Id] = Combine(poses[o.Id], Effect(t.Build, o, p));
        }
        return poses;
    }

    // ---------- Morph ----------

    /// <summary>Pairs objects on two slides by name (and kind): these glide in a Morph.</summary>
    public static IReadOnlyList<(SlideObject From, SlideObject To)> Matches(DeckSlide from, DeckSlide to)
    {
        var used = new HashSet<string>();
        var list = new List<(SlideObject, SlideObject)>();
        foreach (var t in to.Objects)
        {
            if (t.Name.Trim().Length == 0) continue;
            var f = from.Objects.FirstOrDefault(o => !used.Contains(o.Id) && o.Kind == t.Kind && string.Equals(o.Name.Trim(), t.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (f is null) continue;
            used.Add(f.Id);
            list.Add((f, t));
        }
        return list;
    }

    /// <summary>An object part way between two looks (0: <paramref name="a"/>, 1: <paramref name="b"/>).</summary>
    public static SlideObject Between(SlideObject a, SlideObject b, double t)
    {
        double L(double x, double y) => x + (y - x) * t;
        // Turn the short way round.
        var turn = b.Rotation - a.Rotation;
        while (turn > 180) turn -= 360;
        while (turn < -180) turn += 360;
        return b with
        {
            X = L(a.X, b.X), Y = L(a.Y, b.Y), W = L(a.W, b.W), H = L(a.H, b.H),
            Rotation = a.Rotation + turn * t, Opacity = L(a.Opacity, b.Opacity),
            FontSize = L(a.FontSize, b.FontSize), LineHeight = L(a.LineHeight, b.LineHeight), LetterSpacing = L(a.LetterSpacing, b.LetterSpacing),
            Corner = L(a.Corner, b.Corner), StrokeWidth = L(a.StrokeWidth, b.StrokeWidth),
            Colour = MixColour(a.Colour, b.Colour, t),
            Fill = a.Fill is { } af && b.Fill is { } bf ? MixColour(af, bf, t) : b.Fill,
            Stroke = a.Stroke is { } st && b.Stroke is { } bs ? MixColour(st, bs, t) : b.Stroke,
            // Words change half way.
            Text = t < 0.5 ? a.Text : b.Text,
        };
    }

    /// <summary>Blends two "#RRGGBB" (or "#AARRGGBB") colours.</summary>
    public static string MixColour(string a, string b, double t)
    {
        if (!TryArgb(a, out var ca) || !TryArgb(b, out var cb)) return t < 0.5 ? a : b;
        int M(int x, int y) => (int)Math.Round(x + (y - x) * Math.Clamp(t, 0, 1));
        return $"#{M(ca.A, cb.A):X2}{M(ca.R, cb.R):X2}{M(ca.G, cb.G):X2}{M(ca.B, cb.B):X2}";
    }

    private static bool TryArgb(string hex, out (int A, int R, int G, int B) c)
    {
        c = default;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 6) h = "FF" + h;
        if (h.Length != 8 || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v)) return false;
        c = ((int)(v >> 24) & 255, (int)(v >> 16) & 255, (int)(v >> 8) & 255, (int)v & 255);
        return true;
    }
}
