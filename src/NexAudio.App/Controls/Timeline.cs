using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Nexora.Audio.Studio;

namespace NexAudio.App.Controls;

/// <summary>A clip as Studio's timeline draws it (times in seconds).</summary>
public sealed class TimelineClip
{
    public string TrackId { get; init; } = "";
    public string ClipId { get; init; } = "";
    public string Name { get; init; } = "";
    public double Start { get; init; }
    public double Length { get; set; }
    /// <summary>Where in its file the clip starts, in frames (to find its part of the waveform).</summary>
    public long Offset { get; init; }
    /// <summary>The file's waveform overview: one byte per <see cref="Peaks.FramesPerPeak"/> frames.</summary>
    public byte[] Peaks
    {
        get => _peaks;
        set
        {
            _peaks = value;
            _coarse = null;
        }
    }

    private byte[] _peaks = [];
    private byte[]? _coarse;
    public const int CoarseFactor = 16;

    /// <summary>The overview with 16 bytes folded into one, for drawing a long service zoomed out.</summary>
    public byte[] Coarse
    {
        get
        {
            if (_coarse is not null) return _coarse;
            var p = _peaks;
            var c = new byte[(p.Length + CoarseFactor - 1) / CoarseFactor];
            for (var i = 0; i < p.Length; i++)
                if (p[i] > c[i / CoarseFactor]) c[i / CoarseFactor] = p[i];
            return _coarse = c;
        }
    }
    public double Gain { get; init; } = 1;
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }
    public bool Muted { get; init; }
    /// <summary>Being recorded now: its right edge is open and red.</summary>
    public bool Live { get; init; }
}

public sealed class TimelineLane
{
    public string TrackId { get; init; } = "";
    public Color Colour { get; init; }
    /// <summary>Muted, or left out by a solo: drawn faint.</summary>
    public bool Dim { get; init; }
    public List<TimelineClip> Clips { get; } = [];
}

public sealed class TimelineMarker
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double At { get; init; }
    public Color Colour { get; init; }
}

/// <summary>Everything the timeline draws, rebuilt when the session changes.</summary>
public sealed class TimelineData
{
    public List<TimelineLane> Lanes { get; } = [];
    public List<TimelineMarker> Markers { get; } = [];
    public double Rate { get; init; } = 48000;
    public double Length { get; set; }
    public static TimelineData Empty { get; } = new();
}

public enum TimelinePart
{
    Ruler,
    Lanes,
}

/// <summary>
/// Studio's timeline: the ruler with its markers, or the lanes of clips with their waveforms. The two parts are
/// separate controls sharing the same zoom and scroll, so the track list and the lanes scroll up and down together
/// while the ruler stays put.
/// </summary>
public sealed class Timeline : Control
{
    public static readonly StyledProperty<TimelineData?> DataProperty = AvaloniaProperty.Register<Timeline, TimelineData?>(nameof(Data));
    public static readonly StyledProperty<double> PxPerSecondProperty = AvaloniaProperty.Register<Timeline, double>(nameof(PxPerSecond), 2);
    public static readonly StyledProperty<double> ScrollSecondsProperty = AvaloniaProperty.Register<Timeline, double>(nameof(ScrollSeconds));
    public static readonly StyledProperty<double> PlayheadProperty = AvaloniaProperty.Register<Timeline, double>(nameof(Playhead));
    public static readonly StyledProperty<double> LaneHeightProperty = AvaloniaProperty.Register<Timeline, double>(nameof(LaneHeight), 56);
    public static readonly StyledProperty<TimelinePart> PartProperty = AvaloniaProperty.Register<Timeline, TimelinePart>(nameof(Part));
    public static readonly StyledProperty<bool> IsRecordingProperty = AvaloniaProperty.Register<Timeline, bool>(nameof(IsRecording));
    public static readonly StyledProperty<string?> SelectedClipProperty = AvaloniaProperty.Register<Timeline, string?>(nameof(SelectedClip));
    public static readonly StyledProperty<string?> SelectedTrackProperty = AvaloniaProperty.Register<Timeline, string?>(nameof(SelectedTrack));
    public static readonly StyledProperty<long> RevisionProperty = AvaloniaProperty.Register<Timeline, long>(nameof(Revision));

    static Timeline()
    {
        AffectsRender<Timeline>(DataProperty, PxPerSecondProperty, ScrollSecondsProperty, LaneHeightProperty, IsRecordingProperty,
            SelectedClipProperty, SelectedTrackProperty, RevisionProperty);
        AffectsMeasure<Timeline>(DataProperty, LaneHeightProperty, PartProperty, RevisionProperty);
    }

    public TimelineData? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double PxPerSecond { get => GetValue(PxPerSecondProperty); set => SetValue(PxPerSecondProperty, value); }
    public double ScrollSeconds { get => GetValue(ScrollSecondsProperty); set => SetValue(ScrollSecondsProperty, value); }
    public double Playhead { get => GetValue(PlayheadProperty); set => SetValue(PlayheadProperty, value); }
    public double LaneHeight { get => GetValue(LaneHeightProperty); set => SetValue(LaneHeightProperty, value); }
    public TimelinePart Part { get => GetValue(PartProperty); set => SetValue(PartProperty, value); }
    public bool IsRecording { get => GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }
    public string? SelectedClip { get => GetValue(SelectedClipProperty); set => SetValue(SelectedClipProperty, value); }
    public string? SelectedTrack { get => GetValue(SelectedTrackProperty); set => SetValue(SelectedTrackProperty, value); }
    /// <summary>Goes up when the clips or waveforms change inside the same data, so it draws again.</summary>
    public long Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

    /// <summary>The ruler was clicked or dragged: move the playhead there (seconds).</summary>
    public Action<double>? Seek { get; set; }
    /// <summary>A clip (or an empty spot on a track) was clicked: track id, clip id or null.</summary>
    public Action<string, string?>? Select { get; set; }
    /// <summary>Ctrl + wheel: zoom by a factor, keeping the given time under the pointer.</summary>
    public Action<double, double>? Zoom { get; set; }
    /// <summary>Shift + wheel (or the wheel on the ruler): scroll sideways by seconds.</summary>
    public Action<double>? Scroll { get; set; }
    /// <summary>A marker flag was clicked.</summary>
    public Action<string>? MarkerClicked { get; set; }

    public const double RulerHeight = 40;

    protected override Size MeasureOverride(Size available)
    {
        if (Part == TimelinePart.Ruler) return new Size(0, RulerHeight);
        var lanes = Data?.Lanes.Count ?? 0;
        return new Size(0, Math.Max(lanes * LaneHeight, 0));
    }

    private double X(double seconds) => (seconds - ScrollSeconds) * PxPerSecond;
    private double T(double x) => ScrollSeconds + x / Math.Max(1e-6, PxPerSecond);

    private static readonly IBrush RulerBack = new SolidColorBrush(Color.Parse("#16171A"));
    private static readonly IBrush LaneA = new SolidColorBrush(Color.Parse("#121316"));
    private static readonly IBrush LaneB = new SolidColorBrush(Color.Parse("#141518"));
    private static readonly IBrush LaneSelected = new SolidColorBrush(Color.Parse("#191A1F"));
    private static readonly IPen LaneLine = new Pen(new SolidColorBrush(Color.Parse("#1B1C20")), 1);
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.Parse("#2A2C31")), 1);
    private static readonly IPen TickMinor = new Pen(new SolidColorBrush(Color.Parse("#202226")), 1);
    private static readonly IBrush TickText = new SolidColorBrush(Color.Parse("#8A8D95"));
    private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#E2BE76"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#FF5A5F"));
    private static readonly IBrush FadeShade = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0));
    private static readonly IPen FadeLine = new Pen(new SolidColorBrush(Color.Parse("#F2F2F0")), 1);
    private static readonly IBrush Bright = new SolidColorBrush(Color.Parse("#F2F2F0"));
    private static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#121316"));
    private static readonly Typeface Ui = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private readonly Dictionary<(uint, byte), IBrush> _brushes = [];
    private readonly Dictionary<(uint, byte), IPen> _pens = [];

    private IBrush Brush(Color c, byte alpha)
    {
        var key = (c.ToUInt32(), alpha);
        if (!_brushes.TryGetValue(key, out var b)) _brushes[key] = b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        return b;
    }

    private IPen Outline(Color c, byte alpha, double width)
    {
        var key = (c.ToUInt32() ^ (uint)(width * 10), alpha);
        if (!_pens.TryGetValue(key, out var p)) _pens[key] = p = new Pen(Brush(c, alpha), width);
        return p;
    }

    public override void Render(DrawingContext ctx)
    {
        var b = new Rect(Bounds.Size);
        using var clip = ctx.PushClip(b);
        if (Part == TimelinePart.Ruler) DrawRuler(ctx, b);
        else DrawLanes(ctx, b);
    }

    // ---- The ruler -------------------------------------------------------------------------------

    private static readonly double[] Steps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];

    private void DrawRuler(DrawingContext ctx, Rect b)
    {
        ctx.FillRectangle(RulerBack, b);
        var step = Steps.FirstOrDefault(s => s * PxPerSecond >= 90, 3600);
        var minor = step / (step >= 60 ? 6 : step >= 10 ? 5 : 2);
        var first = Math.Floor(ScrollSeconds / minor) * minor;
        for (var t = first; X(t) < b.Width; t += minor)
        {
            if (t < 0) continue;
            var x = Math.Round(X(t)) + 0.5;
            var major = Math.Abs(t / step - Math.Round(t / step)) < 1e-6;
            ctx.DrawLine(major ? Tick : TickMinor, new Point(x, major ? 0 : 14), new Point(x, major ? b.Height : 20));
            if (major) ctx.DrawText(Text(Clock(t), 10.5, TickText, true), new Point(x + 4, 3));
        }
        ctx.DrawLine(Tick, new Point(0, b.Height - 0.5), new Point(b.Width, b.Height - 0.5));
        // Marker flags along the bottom of the ruler.
        if (Data is not { } d) return;
        foreach (var (m, r, label) in Flags(d))
        {
            if (r.X > b.Width) break;
            if (r.Right < 0) continue;
            ctx.DrawRectangle(Brush(m.Colour, 255), null, new RoundedRect(r, new CornerRadius(0, 6, 6, 0)));
            if (r.Width < 20) continue;
            using (ctx.PushClip(r.Deflate(new Thickness(0, 0, 4, 0)))) ctx.DrawText(label, new Point(r.X + 6, 22));
        }
    }

    /// <summary>
    /// Where each marker's flag goes. A flag that would run into the next one is cut short at it (the full name is
    /// in the marker list), so two markers close together never hide each other.
    /// </summary>
    private List<(TimelineMarker M, Rect R, FormattedText Label)> Flags(TimelineData d)
    {
        var list = new List<(TimelineMarker, Rect, FormattedText)>(d.Markers.Count);
        for (var i = 0; i < d.Markers.Count; i++)
        {
            var m = d.Markers[i];
            var x = X(m.At);
            var label = Text(m.Name, 10, Dark, false);
            var w = label.Width + 12;
            if (i + 1 < d.Markers.Count) w = Math.Max(6, Math.Min(w, X(d.Markers[i + 1].At) - x - 2));
            list.Add((m, new Rect(x, 21, w, 16), label));
        }
        return list;
    }

    // ---- The lanes -------------------------------------------------------------------------------

    private void DrawLanes(DrawingContext ctx, Rect b)
    {
        var d = Data ?? TimelineData.Empty;
        var h = LaneHeight;
        for (var i = 0; i < d.Lanes.Count; i++)
        {
            var lane = d.Lanes[i];
            var y = i * h;
            if (y > b.Height) break;
            var row = new Rect(0, y, b.Width, h);
            ctx.FillRectangle(lane.TrackId == SelectedTrack ? LaneSelected : i % 2 == 0 ? LaneA : LaneB, row);
            ctx.DrawLine(LaneLine, new Point(0, y + h - 0.5), new Point(b.Width, y + h - 0.5));
            foreach (var c in lane.Clips) DrawClip(ctx, b, lane, c, y + 3, h - 6, d.Rate);
        }
        // Markers as faint lines down through every lane.
        foreach (var m in d.Markers)
        {
            var x = Math.Round(X(m.At)) + 0.5;
            if (x < 0 || x > b.Width) continue;
            ctx.DrawLine(Outline(m.Colour, 70, 1), new Point(x, 0), new Point(x, b.Height));
        }
    }

    private void DrawClip(DrawingContext ctx, Rect b, TimelineLane lane, TimelineClip c, double top, double height, double rate)
    {
        var x0 = X(c.Start);
        var x1 = X(c.Start + c.Length);
        if (x1 < 0 || x0 > b.Width || x1 - x0 < 0.5) return;
        var dim = lane.Dim || c.Muted;
        var col = lane.Colour;
        var box = new Rect(x0, top, Math.Max(1, x1 - x0), height);
        var selected = c.ClipId == SelectedClip && SelectedClip is not null;
        var corner = c.Live ? new CornerRadius(7, 0, 0, 7) : new CornerRadius(7);
        ctx.DrawRectangle(Brush(col, (byte)(dim ? 16 : 34)), selected ? Outline(Color.Parse("#E2BE76"), 255, 2) : Outline(col, (byte)(dim ? 50 : 110), 1),
            new RoundedRect(box, corner));
        using (ctx.PushClip(new RoundedRect(box, corner)))
        {
            const double head = 15;
            ctx.FillRectangle(Brush(col, (byte)(dim ? 40 : 75)), new Rect(x0, top, box.Width, head));
            if (box.Width > 36)
                ctx.DrawText(Text(c.Name, 10, dim ? TickText : Bright, true), new Point(Math.Max(x0, 0) + 6, top + 1));
            var waveTop = top + head;
            var waveH = height - head;
            DrawWave(ctx, b, c, x0, waveTop, waveH, rate, Brush(col, (byte)(dim ? 70 : 220)));
            // Fades: the part the fade takes away is shaded, with the curve's line.
            if (c.FadeIn > 0)
            {
                var fx = X(c.Start + c.FadeIn);
                ctx.DrawGeometry(FadeShade, null, Poly(new Point(x0, waveTop), new Point(fx, waveTop), new Point(x0, waveTop + waveH)));
                ctx.DrawLine(FadeLine, new Point(x0, waveTop + waveH), new Point(fx, waveTop));
            }
            if (c.FadeOut > 0)
            {
                var fx = X(c.Start + c.Length - c.FadeOut);
                ctx.DrawGeometry(FadeShade, null, Poly(new Point(fx, waveTop), new Point(x1, waveTop), new Point(x1, waveTop + waveH)));
                ctx.DrawLine(FadeLine, new Point(fx, waveTop), new Point(x1, waveTop + waveH));
            }
        }
        if (c.Live) ctx.FillRectangle(Red, new Rect(x1 - 2, top, 2, height));
    }

    private static StreamGeometry Poly(params Point[] pts)
    {
        var g = new StreamGeometry();
        using var s = g.Open();
        s.BeginFigure(pts[0], true);
        foreach (var p in pts.Skip(1)) s.LineTo(p);
        s.EndFigure(true);
        return g;
    }

    /// <summary>The waveform, mirrored about the middle, one column per pixel (the loudest peak under it).</summary>
    private void DrawWave(DrawingContext ctx, Rect b, TimelineClip c, double x0, double top, double h, double rate, IBrush fill)
    {
        var peaks = c.Peaks;
        if (peaks.Length == 0 || h < 4) return;
        var perPx = rate / Math.Max(1e-6, PxPerSecond) / Peaks.FramesPerPeak;
        // Zoomed far out, a coarser overview (16 peaks to a byte) keeps drawing quick.
        var unit = 1;
        if (perPx > 64)
        {
            peaks = c.Coarse;
            unit = TimelineClip.CoarseFactor;
        }
        var from = Math.Max(0, Math.Floor(Math.Max(x0, 0)));
        var to = Math.Min(b.Width, X(c.Start + c.Length));
        if (to <= from) return;
        var mid = top + h / 2;
        var half = h / 2 * 0.92;
        var scale = Math.Min(1.6, Math.Sqrt(Math.Max(0, c.Gain)));
        var span = perPx / unit;
        var top_ = new List<Point>((int)(to - from) + 2);
        for (var px = from; px <= to; px += 1)
        {
            var t0 = T(px) - c.Start;
            var p0 = (c.Offset + t0 * rate) / Peaks.FramesPerPeak / unit;
            var a = (int)Math.Floor(p0);
            var z = (int)Math.Ceiling(p0 + span);
            byte max = 0;
            for (var k = Math.Max(0, a); k < Math.Min(peaks.Length, Math.Max(a + 1, z)); k++)
                if (peaks[k] > max) max = peaks[k];
            var v = Math.Min(1, Peaks.Height(max) * scale) * half;
            top_.Add(new Point(px, mid - Math.Max(0.5, v)));
        }
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(top_[0], true);
            for (var i = 1; i < top_.Count; i++) s.LineTo(top_[i]);
            for (var i = top_.Count - 1; i >= 0; i--) s.LineTo(new Point(top_[i].X, 2 * mid - top_[i].Y));
            s.EndFigure(true);
        }
        ctx.DrawGeometry(fill, null, g);
    }

    // ---- Pointer ---------------------------------------------------------------------------------

    private bool _dragging;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (Part == TimelinePart.Ruler)
        {
            // A marker flag first, else move the playhead.
            if (Data is { } d && p.Y >= 21)
                foreach (var (m, r, _) in Flags(d))
                {
                    if (p.X >= r.X && p.X <= r.Right)
                    {
                        MarkerClicked?.Invoke(m.Id);
                        e.Handled = true;
                        return;
                    }
                }
            _dragging = true;
            e.Pointer.Capture(this);
            Seek?.Invoke(Math.Max(0, T(p.X)));
            e.Handled = true;
            return;
        }
        var lanes = Data?.Lanes ?? [];
        var i = (int)(p.Y / LaneHeight);
        if (i < 0 || i >= lanes.Count) return;
        var t = T(p.X);
        var hit = lanes[i].Clips.LastOrDefault(c => t >= c.Start && t <= c.Start + c.Length);
        Select?.Invoke(lanes[i].TrackId, hit?.ClipId);
        // A double-click moves the playhead there too.
        if (e.ClickCount >= 2) Seek?.Invoke(Math.Max(0, t));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Seek?.Invoke(Math.Max(0, T(e.GetPosition(this).X)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var dy = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (ctrl)
        {
            Zoom?.Invoke(dy > 0 ? 1.25 : 0.8, T(e.GetPosition(this).X));
            e.Handled = true;
        }
        else if (shift || Part == TimelinePart.Ruler || e.Delta.X != 0)
        {
            Scroll?.Invoke(-dy * 80 / Math.Max(1e-6, PxPerSecond));
            e.Handled = true;
        }
        else base.OnPointerWheelChanged(e);
    }

    // ---- Text ------------------------------------------------------------------------------------

    private static FormattedText Text(string s, double size, IBrush brush, bool bold) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Ui : new Typeface(FontFamily.Default), size, brush);

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }
}

/// <summary>Studio's playhead: a line over the ruler and the lanes, moved many times a second without redrawing them.</summary>
public sealed class PlayheadLine : Control
{
    public static readonly StyledProperty<double> PxPerSecondProperty = AvaloniaProperty.Register<PlayheadLine, double>(nameof(PxPerSecond), 2);
    public static readonly StyledProperty<double> ScrollSecondsProperty = AvaloniaProperty.Register<PlayheadLine, double>(nameof(ScrollSeconds));
    public static readonly StyledProperty<double> PlayheadProperty = AvaloniaProperty.Register<PlayheadLine, double>(nameof(Playhead));
    public static readonly StyledProperty<bool> IsRecordingProperty = AvaloniaProperty.Register<PlayheadLine, bool>(nameof(IsRecording));

    static PlayheadLine() => AffectsRender<PlayheadLine>(PxPerSecondProperty, ScrollSecondsProperty, PlayheadProperty, IsRecordingProperty);

    public PlayheadLine() => IsHitTestVisible = false;

    public double PxPerSecond { get => GetValue(PxPerSecondProperty); set => SetValue(PxPerSecondProperty, value); }
    public double ScrollSeconds { get => GetValue(ScrollSecondsProperty); set => SetValue(ScrollSecondsProperty, value); }
    public double Playhead { get => GetValue(PlayheadProperty); set => SetValue(PlayheadProperty, value); }
    public bool IsRecording { get => GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }

    private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#E2BE76"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#FF5A5F"));

    public override void Render(DrawingContext ctx)
    {
        var x = (Playhead - ScrollSeconds) * PxPerSecond;
        if (x < -1 || x > Bounds.Width + 1) return;
        var brush = IsRecording ? Red : Gold;
        ctx.FillRectangle(brush, new Rect(Math.Round(x) - 1, 0, 2, Bounds.Height));
        // A small cap on the ruler, easy to spot.
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(new Point(Math.Round(x) - 6, 0), true);
            s.LineTo(new Point(Math.Round(x) + 6, 0));
            s.LineTo(new Point(Math.Round(x), 8));
            s.EndFigure(true);
        }
        ctx.DrawGeometry(brush, null, g);
    }
}
