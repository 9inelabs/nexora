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

    /// <summary>A copy with other edges (while an edge or fade is being dragged), sharing the waveform.</summary>
    public TimelineClip With(double start, double length, long offset, double fadeIn, double fadeOut) => new()
    {
        TrackId = TrackId, ClipId = ClipId, Name = Name, Start = start, Length = length, Offset = offset, _peaks = _peaks, _coarse = _coarse,
        Gain = Gain, FadeIn = fadeIn, FadeOut = fadeOut, Muted = Muted, Live = Live,
    };
}

public sealed class TimelineLane
{
    public string TrackId { get; init; } = "";
    public Color Colour { get; init; }
    /// <summary>Muted, or left out by a solo: drawn faint.</summary>
    public bool Dim { get; init; }
    /// <summary>A folder's lane: shows its tracks' clips together; clicking picks the folder, nothing is dragged.</summary>
    public bool Summary { get; init; }
    public List<TimelineClip> Clips { get; } = [];
    /// <summary>The volume lane (seconds, 0 to 1 up the lane), or null where a lane cannot have one (a take).</summary>
    public List<Point>? Volume { get; init; }
    /// <summary>The pan lane (seconds, 0 left to 1 right), or null where there is none (a folder, a take).</summary>
    public List<Point>? Pan { get; init; }
    /// <summary>Where the lane line sits with no points: the track's own level and pan (0 to 1).</summary>
    public double VolumeRest { get; init; }
    public double PanRest { get; init; } = 0.5;
    public bool VolumeOn { get; init; } = true;
    public bool PanOn { get; init; } = true;
}

/// <summary>Which automation lane the timeline shows and edits.</summary>
public enum AutoLane
{
    None,
    Volume,
    Pan,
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
    /// <summary>How long the recorded files are (seconds): no clip edge goes past them.</summary>
    public double SourceLength { get; init; } = double.MaxValue;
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
    public static readonly StyledProperty<bool> EditableProperty = AvaloniaProperty.Register<Timeline, bool>(nameof(Editable));
    public static readonly StyledProperty<IReadOnlyCollection<string>?> SelectedClipsProperty =
        AvaloniaProperty.Register<Timeline, IReadOnlyCollection<string>?>(nameof(SelectedClips));
    public static readonly StyledProperty<double> RangeFromProperty = AvaloniaProperty.Register<Timeline, double>(nameof(RangeFrom), double.NaN);
    public static readonly StyledProperty<double> RangeToProperty = AvaloniaProperty.Register<Timeline, double>(nameof(RangeTo), double.NaN);
    public static readonly StyledProperty<IReadOnlyCollection<string>?> RangeTracksProperty =
        AvaloniaProperty.Register<Timeline, IReadOnlyCollection<string>?>(nameof(RangeTracks));
    public static readonly StyledProperty<bool> RangeToolProperty = AvaloniaProperty.Register<Timeline, bool>(nameof(RangeTool));
    public static readonly StyledProperty<bool> SnapProperty = AvaloniaProperty.Register<Timeline, bool>(nameof(Snap), true);
    public static readonly StyledProperty<AutoLane> AutoProperty = AvaloniaProperty.Register<Timeline, AutoLane>(nameof(Auto));

    static Timeline()
    {
        AffectsRender<Timeline>(DataProperty, PxPerSecondProperty, ScrollSecondsProperty, LaneHeightProperty, IsRecordingProperty,
            SelectedClipProperty, SelectedTrackProperty, RevisionProperty, SelectedClipsProperty, RangeFromProperty, RangeToProperty, RangeTracksProperty,
            EditableProperty, AutoProperty);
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

    /// <summary>Clips can be moved, trimmed and faded with the pointer (not while recording).</summary>
    public bool Editable { get => GetValue(EditableProperty); set => SetValue(EditableProperty, value); }
    public IReadOnlyCollection<string>? SelectedClips { get => GetValue(SelectedClipsProperty); set => SetValue(SelectedClipsProperty, value); }
    /// <summary>A stretch of time picked with the range tool (seconds; NaN for none), on <see cref="RangeTracks"/>.</summary>
    public double RangeFrom { get => GetValue(RangeFromProperty); set => SetValue(RangeFromProperty, value); }
    public double RangeTo { get => GetValue(RangeToProperty); set => SetValue(RangeToProperty, value); }
    public IReadOnlyCollection<string>? RangeTracks { get => GetValue(RangeTracksProperty); set => SetValue(RangeTracksProperty, value); }
    /// <summary>A drag picks a stretch of time (as Shift + drag always does) instead of moving clips.</summary>
    public bool RangeTool { get => GetValue(RangeToolProperty); set => SetValue(RangeToolProperty, value); }
    /// <summary>Edges and moves snap to markers, other clips' edges and the playhead (hold Alt to place freely).</summary>
    public bool Snap { get => GetValue(SnapProperty); set => SetValue(SnapProperty, value); }

    /// <summary>The volume or pan lane shown over the clips (clicking and dragging then draws it), or none.</summary>
    public AutoLane Auto { get => GetValue(AutoProperty); set => SetValue(AutoProperty, value); }
    /// <summary>A lane's points were drawn: lane id, which lane, every point (seconds, 0 to 1).</summary>
    public Action<string, AutoLane, IReadOnlyList<Point>>? AutoChanged { get; set; }

    /// <summary>A clip was clicked (track, clip, add to the selection with Ctrl).</summary>
    public Action<string, string, bool>? PickClip { get; set; }
    /// <summary>The selected clips were dragged: by seconds, and onto another track (or null).</summary>
    public Action<double, string?>? MoveClips { get; set; }
    /// <summary>A clip's edge was dragged: clip, true for the start, the new time.</summary>
    public Action<string, bool, double>? TrimClip { get; set; }
    /// <summary>A clip's fade handle was dragged: clip, true for the fade in, its length in seconds.</summary>
    public Action<string, bool, double>? FadeClip { get; set; }
    /// <summary>A stretch was picked: from, to (seconds) and the tracks it covers.</summary>
    public Action<double, double, IReadOnlyList<string>>? PickRange { get; set; }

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
        var moving = _drag == DragKind.Move && _moved;
        for (var i = 0; i < d.Lanes.Count; i++)
        {
            var lane = d.Lanes[i];
            var y = i * h;
            if (y > b.Height) break;
            var row = new Rect(0, y, b.Width, h);
            ctx.FillRectangle(lane.TrackId == SelectedTrack ? LaneSelected : i % 2 == 0 ? LaneA : LaneB, row);
            ctx.DrawLine(LaneLine, new Point(0, y + h - 0.5), new Point(b.Width, y + h - 0.5));
            foreach (var c in lane.Clips)
            {
                if (moving && IsSelected(c)) continue;
                DrawClip(ctx, b, lane, Previewed(c), y + 3, h - 6, d.Rate);
            }
        }
        if (Auto != AutoLane.None)
            for (var i = 0; i < d.Lanes.Count; i++)
                DrawAuto(ctx, b, d.Lanes[i], i * h, h);
        // Clips being moved, on top, where they would land.
        if (moving)
            for (var i = 0; i < d.Lanes.Count; i++)
                foreach (var c in d.Lanes[i].Summary ? [] : d.Lanes[i].Clips.Where(IsSelected))
                {
                    var to = Math.Clamp(i + LaneShift, 0, d.Lanes.Count - 1);
                    DrawClip(ctx, b, d.Lanes[to], c.With(Math.Max(0, c.Start + MoveDelta), c.Length, c.Offset, c.FadeIn, c.FadeOut), to * h + 3, h - 6, d.Rate);
                }
        // The picked stretch.
        var (rf, rt, tracks) = _drag == DragKind.Range ? (Math.Min(_anchorT, _curT), Math.Max(_anchorT, _curT), RangeLanes(d)) : (RangeFrom, RangeTo, RangeTracks);
        if (!double.IsNaN(rf) && rt > rf)
        {
            var x0 = X(rf);
            var x1 = X(rt);
            for (var i = 0; i < d.Lanes.Count; i++)
            {
                if (tracks is { Count: > 0 } && !tracks.Contains(d.Lanes[i].TrackId)) continue;
                var r = new Rect(x0, i * h, Math.Max(1, x1 - x0), h);
                ctx.FillRectangle(RangeFill, r);
                ctx.DrawLine(RangeEdge, new Point(x0, r.Top), new Point(x0, r.Bottom));
                ctx.DrawLine(RangeEdge, new Point(x1, r.Top), new Point(x1, r.Bottom));
            }
        }
        // Markers as faint lines down through every lane.
        foreach (var m in d.Markers)
        {
            var x = Math.Round(X(m.At)) + 0.5;
            if (x < 0 || x > b.Width) continue;
            ctx.DrawLine(Outline(m.Colour, 70, 1), new Point(x, 0), new Point(x, b.Height));
        }
        // Where a drag snapped to.
        if (_drag != DragKind.None && !double.IsNaN(_snapAt))
        {
            var x = Math.Round(X(_snapAt)) + 0.5;
            ctx.DrawLine(SnapLine, new Point(x, 0), new Point(x, b.Height));
        }
    }

    // ---- Automation lanes ------------------------------------------------------------------------

    private static readonly IBrush AutoShade = new SolidColorBrush(Color.FromArgb(150, 0x12, 0x13, 0x16));
    private static readonly IBrush AutoFill = new SolidColorBrush(Color.FromArgb(30, 0xE2, 0xBE, 0x76));
    private static readonly IPen AutoLine = new Pen(new SolidColorBrush(Color.Parse("#E2BE76")), 2);
    private static readonly IPen AutoLineOff = new Pen(new SolidColorBrush(Color.Parse("#6C6F77")), 1.5, new DashStyle([4, 3], 0));
    private static readonly IPen AutoRest = new Pen(new SolidColorBrush(Color.FromArgb(150, 0xE2, 0xBE, 0x76)), 1, new DashStyle([4, 4], 0));
    private static readonly IPen AutoMid = new Pen(new SolidColorBrush(Color.FromArgb(40, 0xF2, 0xF2, 0xF0)), 1);
    private const double AutoPad = 6, PointReach = 7;

    private List<Point>? AutoOf(TimelineLane l) => Auto switch
    {
        AutoLane.Volume => l.Volume,
        AutoLane.Pan => l.Pan,
        _ => null,
    };

    private (double Level, bool On) AutoState(TimelineLane l) => Auto == AutoLane.Pan ? (l.PanRest, l.PanOn) : (l.VolumeRest, l.VolumeOn);

    private double AutoY(double v, double top, double h) => top + AutoPad + (1 - Math.Clamp(v, 0, 1)) * (h - 2 * AutoPad);
    private double AutoV(double y, double top, double h) => Math.Clamp(1 - (y - top - AutoPad) / Math.Max(1, h - 2 * AutoPad), 0, 1);

    /// <summary>What a value on the lane means: dB for volume, left or right for pan.</summary>
    public static string AutoText(AutoLane lane, double v)
    {
        if (lane == AutoLane.Pan)
        {
            var pan = Math.Round((v * 2 - 1) * 100);
            return Math.Abs(pan) < 0.5 ? "Centre" : pan < 0 ? $"{-pan:0} L" : $"{pan:0} R";
        }
        var db = v * 72 - 60;
        return db <= -59.95 ? "−∞" : $"{db:+0.0;−0.0;0.0} dB";
    }

    private void DrawAuto(DrawingContext ctx, Rect b, TimelineLane lane, double top, double h)
    {
        var row = new Rect(0, top, b.Width, h);
        var pts = _autoLane == lane.TrackId && _autoPoints is { } live ? live : AutoOf(lane);
        if (pts is null)
        {
            ctx.FillRectangle(AutoShade, row);
            return;
        }
        ctx.FillRectangle(AutoShade, row);
        if (Auto == AutoLane.Pan)
        {
            var mid = Math.Round(AutoY(0.5, top, h)) + 0.5;
            ctx.DrawLine(AutoMid, new Point(0, mid), new Point(b.Width, mid));
            // Which way is which: right at the top, left at the bottom.
            ctx.DrawText(Text("R", 9, TickText, true), new Point(b.Width - 12, top + 2));
            ctx.DrawText(Text("L", 9, TickText, true), new Point(b.Width - 12, top + h - 14));
        }
        var (rest, on) = AutoState(lane);
        if (pts.Count == 0)
        {
            var y = AutoY(rest, top, h);
            ctx.DrawLine(AutoRest, new Point(0, y), new Point(b.Width, y));
            if (lane.TrackId == SelectedTrack && Editable)
                ctx.DrawText(Text("Click to add a point · " + AutoText(Auto, rest), 10, TickText, true), new Point(8, Math.Max(top + 2, y - 15)));
            return;
        }
        var line = new List<Point>(pts.Count + 2) { new(0, AutoY(pts[0].Y, top, h)) };
        line.AddRange(pts.Select(p => new Point(X(p.X), AutoY(p.Y, top, h))));
        line.Add(new Point(b.Width, AutoY(pts[^1].Y, top, h)));
        if (line[0].X > line[1].X) line[0] = line[0].WithX(Math.Min(0, line[1].X));
        if (line[^1].X < line[^2].X) line[^1] = line[^1].WithX(line[^2].X);
        // A light fill under the line for volume, so the shape of the ride reads at a glance.
        if (on && Auto == AutoLane.Volume)
        {
            var area = new List<Point>(line) { new(line[^1].X, top + h), new(line[0].X, top + h) };
            ctx.DrawGeometry(AutoFill, null, Poly(area.ToArray()));
        }
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            s.BeginFigure(line[0], false);
            foreach (var p in line.Skip(1)) s.LineTo(p);
            s.EndFigure(false);
        }
        ctx.DrawGeometry(null, on ? AutoLine : AutoLineOff, g);
        for (var i = 0; i < pts.Count; i++)
        {
            var x = X(pts[i].X);
            if (x < -PointReach || x > b.Width + PointReach) continue;
            var y = AutoY(pts[i].Y, top, h);
            var held = _autoLane == lane.TrackId && i == _autoIndex;
            ctx.DrawEllipse(held ? Gold : on ? Bright : TickText, new Pen(Dark, 1.5), new Point(x, y), held ? 5 : 4, held ? 5 : 4);
            if (held)
            {
                var label = Text(Clock(pts[i].X) + "  " + AutoText(Auto, pts[i].Y), 10, Dark, true);
                var lx = Math.Min(Math.Max(0, x + 8), b.Width - label.Width - 10);
                var ly = y - 22 < top ? y + 8 : y - 22;
                ctx.DrawRectangle(Gold, null, new RoundedRect(new Rect(lx, ly, label.Width + 10, 16), new CornerRadius(4)));
                ctx.DrawText(label, new Point(lx + 5, ly + 1));
            }
        }
        if (!on) ctx.DrawText(Text("Lane off", 10, TickText, true), new Point(8, top + 3));
    }

    // The lane being drawn on: its id, its points as they are being changed, the point held.
    private string? _autoLane;
    private List<Point>? _autoPoints;
    private int _autoIndex = -1;
    private bool _autoChanged;
    private double _autoTop;

    /// <summary>A press on a lane while automation shows: grab a point, add one, or take one away (right-click or Alt).</summary>
    private bool AutoPressed(PointerPressedEventArgs e, Point p)
    {
        if (Auto == AutoLane.None || !Editable || Data is not { } d) return false;
        var i = (int)Math.Floor(p.Y / LaneHeight);
        if (i < 0 || i >= d.Lanes.Count) return false;
        var lane = d.Lanes[i];
        if (AutoOf(lane) is not { } pts)
        {
            Select?.Invoke(lane.TrackId, null);
            e.Handled = true;
            return true;
        }
        var top = i * LaneHeight;
        var h = LaneHeight;
        var props = e.GetCurrentPoint(this).Properties;
        var remove = props.IsRightButtonPressed || (e.KeyModifiers & KeyModifiers.Alt) != 0;
        var near = -1;
        var best = PointReach;
        for (var k = 0; k < pts.Count; k++)
        {
            var dist = Math.Sqrt(Math.Pow(X(pts[k].X) - p.X, 2) + Math.Pow(AutoY(pts[k].Y, top, h) - p.Y, 2));
            if (dist <= best)
            {
                best = dist;
                near = k;
            }
        }
        if (lane.TrackId != SelectedTrack) Select?.Invoke(lane.TrackId, null);
        var list = new List<Point>(pts);
        if (remove)
        {
            if (near >= 0)
            {
                list.RemoveAt(near);
                AutoChanged?.Invoke(lane.TrackId, Auto, list);
            }
            e.Handled = true;
            return true;
        }
        if (!props.IsLeftButtonPressed) return false;
        if (near < 0)
        {
            // A new point on the line where clicked (on an empty lane, where clicked up and down).
            var t = Math.Max(0, T(p.X));
            var v = AutoV(p.Y, top, h);
            near = list.FindIndex(q => q.X > t);
            if (near < 0) near = list.Count;
            list.Insert(near, new Point(t, v));
            _autoChanged = true;
        }
        else _autoChanged = false;
        _autoLane = lane.TrackId;
        _autoPoints = list;
        _autoIndex = near;
        _autoTop = top;
        _pressAt = p;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
        return true;
    }

    private void AutoMoved(Point p)
    {
        if (_autoPoints is not { } list || _autoIndex < 0 || _autoIndex >= list.Count) return;
        if (!_autoChanged && Math.Abs(p.X - _pressAt.X) < 3 && Math.Abs(p.Y - _pressAt.Y) < 3) return;
        // A point stays between its neighbours in time.
        var lo = _autoIndex > 0 ? list[_autoIndex - 1].X : 0;
        var hi = _autoIndex < list.Count - 1 ? list[_autoIndex + 1].X : double.MaxValue;
        list[_autoIndex] = new Point(Math.Clamp(T(p.X), lo, hi), AutoV(p.Y, _autoTop, LaneHeight));
        _autoChanged = true;
        InvalidateVisual();
    }

    private void AutoReleased()
    {
        var lane = _autoLane;
        var list = _autoPoints;
        var changed = _autoChanged;
        _autoLane = null;
        _autoPoints = null;
        _autoIndex = -1;
        _autoChanged = false;
        if (lane is not null && list is not null && changed) AutoChanged?.Invoke(lane, Auto, list);
        InvalidateVisual();
    }

    private static readonly IBrush RangeFill = new SolidColorBrush(Color.FromArgb(46, 0xE2, 0xBE, 0x76));
    private static readonly IPen RangeEdge = new Pen(new SolidColorBrush(Color.FromArgb(200, 0xE2, 0xBE, 0x76)), 1);
    private static readonly IPen SnapLine = new Pen(new SolidColorBrush(Color.Parse("#E2BE76")), 1, new DashStyle([3, 3], 0));
    private static readonly IBrush Handle = new SolidColorBrush(Color.Parse("#F2F2F0"));

    private bool IsSelected(TimelineClip c) =>
        (SelectedClips is { } set && set.Contains(c.ClipId)) || (SelectedClip is not null && c.ClipId == SelectedClip);

    private void DrawClip(DrawingContext ctx, Rect b, TimelineLane lane, TimelineClip c, double top, double height, double rate)
    {
        var x0 = X(c.Start);
        var x1 = X(c.Start + c.Length);
        if (x1 < 0 || x0 > b.Width || x1 - x0 < 0.5) return;
        var dim = lane.Dim || c.Muted;
        var col = lane.Colour;
        var box = new Rect(x0, top, Math.Max(1, x1 - x0), height);
        var selected = IsSelected(c);
        var corner = c.Live ? new CornerRadius(7, 0, 0, 7) : new CornerRadius(7);
        ctx.DrawRectangle(Brush(col, (byte)(dim ? 16 : selected ? 52 : 34)), selected ? Outline(Color.Parse("#E2BE76"), 255, 2) : Outline(col, (byte)(dim ? 50 : 110), 1),
            new RoundedRect(box, corner));
        using (ctx.PushClip(new RoundedRect(box, corner)))
        {
            const double head = 15;
            ctx.FillRectangle(Brush(col, (byte)(dim ? 40 : 75)), new Rect(x0, top, box.Width, head));
            if (box.Width > 36)
                ctx.DrawText(Text(c.Muted ? c.Name + "  (muted)" : c.Name, 10, dim ? TickText : Bright, true), new Point(Math.Max(x0, 0) + 6, top + 1));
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
        // Fade handles on a selected clip, at the top corners (or where the fades reach).
        if (selected && Editable && !lane.Summary && box.Width >= 24)
        {
            var (hi, ho) = FadeHandles(c);
            ctx.FillRectangle(Handle, new Rect(hi - 3.5, top + 1, 7, 7));
            ctx.FillRectangle(Handle, new Rect(ho - 3.5, top + 1, 7, 7));
        }
    }

    /// <summary>The x of a clip's fade-in and fade-out handles.</summary>
    private (double In, double Out) FadeHandles(TimelineClip c)
    {
        var x0 = X(c.Start);
        var x1 = X(c.Start + c.Length);
        return (Math.Min(x1 - 4, x0 + Math.Max(4, c.FadeIn * PxPerSecond)), Math.Max(x0 + 4, x1 - Math.Max(4, c.FadeOut * PxPerSecond)));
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

    private enum DragKind
    {
        None,
        Seek,
        Move,
        TrimStart,
        TrimEnd,
        FadeIn,
        FadeOut,
        Range,
    }

    private DragKind _drag;
    private bool _moved;
    private Point _pressAt;
    private TimelineClip? _dragClip;
    private int _dragLane, _curLane;
    private double _anchorT, _curT, _snapAt = double.NaN;
    private List<double> _snapPoints = [];

    private double MoveDelta => _drag == DragKind.Move ? _curT - _anchorT : 0;

    /// <summary>Lanes moved while dragging: only when every selected clip is on the one track.</summary>
    private int LaneShift
    {
        get
        {
            if (_drag != DragKind.Move || Data is not { } d) return 0;
            var lanes = d.Lanes.Select((l, i) => (l, i)).Where(x => !x.l.Summary && x.l.Clips.Any(IsSelected)).Select(x => x.i).Distinct().ToList();
            return lanes.Count == 1 ? _curLane - _dragLane : 0;
        }
    }

    /// <summary>The clip as it would be after the edge or fade being dragged now.</summary>
    private TimelineClip Previewed(TimelineClip c)
    {
        if (!_moved || _dragClip is null || c.ClipId != _dragClip.ClipId) return c;
        var rate = Data?.Rate ?? 48000;
        var min = 0.01;
        switch (_drag)
        {
            case DragKind.TrimStart:
            {
                var earliest = c.Start - c.Offset / rate;
                var ns = Math.Clamp(_curT, Math.Max(0, earliest), c.Start + c.Length - min);
                var d = ns - c.Start;
                var len = c.Length - d;
                return c.With(ns, len, c.Offset + (long)(d * rate), Math.Clamp(c.FadeIn - Math.Max(0, d), 0, len), Math.Min(c.FadeOut, len));
            }
            case DragKind.TrimEnd:
            {
                var max = c.Start + ((Data?.SourceLength ?? double.MaxValue) - c.Offset / rate);
                var ne = Math.Clamp(_curT, c.Start + min, Math.Max(c.Start + min, max));
                var len = ne - c.Start;
                return c.With(c.Start, len, c.Offset, Math.Min(c.FadeIn, len), Math.Clamp(c.FadeOut, 0, len));
            }
            case DragKind.FadeIn:
                return c.With(c.Start, c.Length, c.Offset, Math.Clamp(_curT - c.Start, 0, c.Length - c.FadeOut), c.FadeOut);
            case DragKind.FadeOut:
                return c.With(c.Start, c.Length, c.Offset, c.FadeIn, Math.Clamp(c.Start + c.Length - _curT, 0, c.Length - c.FadeIn));
            default:
                return c;
        }
    }

    private List<string> RangeLanes(TimelineData d)
    {
        var a = Math.Clamp(Math.Min(_dragLane, _curLane), 0, Math.Max(0, d.Lanes.Count - 1));
        var z = Math.Clamp(Math.Max(_dragLane, _curLane), 0, Math.Max(0, d.Lanes.Count - 1));
        return d.Lanes.Skip(a).Take(z - a + 1).Select(l => l.TrackId).ToList();
    }

    /// <summary>What part of a clip is under the pointer.</summary>
    private DragKind Zone(Point p, out int lane, out TimelineClip? clip)
    {
        clip = null;
        var lanes = Data?.Lanes ?? [];
        lane = (int)Math.Floor(p.Y / LaneHeight);
        if (lane < 0 || lane >= lanes.Count) return DragKind.None;
        var t = T(p.X);
        clip = lanes[lane].Clips.LastOrDefault(c => t >= c.Start && t <= c.Start + c.Length);
        if (clip is null || !Editable || clip.Live) return DragKind.None;
        var x0 = X(clip.Start);
        var x1 = X(clip.Start + clip.Length);
        var y = p.Y - lane * LaneHeight - 3;
        if (x1 - x0 >= 24 && y <= 13 && IsSelected(clip))
        {
            var (hi, ho) = FadeHandles(clip);
            if (Math.Abs(p.X - hi) <= 7) return DragKind.FadeIn;
            if (Math.Abs(p.X - ho) <= 7) return DragKind.FadeOut;
        }
        if (x1 - x0 >= 18)
        {
            if (p.X - x0 <= 6) return DragKind.TrimStart;
            if (x1 - p.X <= 6) return DragKind.TrimEnd;
        }
        return DragKind.Move;
    }

    private static readonly Cursor TrimCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor MoveCursor = new(StandardCursorType.Hand);
    private static readonly Cursor RangeCursor = new(StandardCursorType.Ibeam);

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
            _drag = DragKind.Seek;
            e.Pointer.Capture(this);
            Seek?.Invoke(Math.Max(0, T(p.X)));
            e.Handled = true;
            return;
        }
        if (AutoPressed(e, p)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var lanes = Data?.Lanes ?? [];
        var zone = Zone(p, out var i, out var hit);
        if (i < 0 || i >= lanes.Count) return;
        var t = T(p.X);
        var ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        // A double-click moves the playhead there.
        if (e.ClickCount >= 2)
        {
            Seek?.Invoke(Math.Max(0, t));
            e.Handled = true;
            return;
        }
        _pressAt = p;
        _moved = false;
        _dragLane = _curLane = i;
        _anchorT = _curT = t;
        _snapAt = double.NaN;
        _dragClip = hit;
        if (lanes[i].Summary && !(Editable && (RangeTool || shift)))
        {
            Select?.Invoke(lanes[i].TrackId, null);
            _drag = DragKind.None;
        }
        else if (Editable && (RangeTool || shift))
            _drag = DragKind.Range;
        else if (hit is not null && zone != DragKind.None)
        {
            if (!IsSelected(hit) || ctrl) PickClip?.Invoke(lanes[i].TrackId, hit.ClipId, ctrl);
            _drag = ctrl ? DragKind.None : zone;
            if (_drag is DragKind.TrimStart) _anchorT = hit.Start;
            if (_drag is DragKind.TrimEnd) _anchorT = hit.Start + hit.Length;
        }
        else
        {
            if (hit is not null) PickClip?.Invoke(lanes[i].TrackId, hit.ClipId, ctrl);
            else Select?.Invoke(lanes[i].TrackId, null);
            _drag = DragKind.None;
        }
        if (_drag != DragKind.None)
        {
            _snapPoints = SnapPoints();
            e.Pointer.Capture(this);
        }
        e.Handled = true;
    }

    /// <summary>Times a drag can snap to: the start, markers, the playhead and the edges of clips not being dragged.</summary>
    private List<double> SnapPoints()
    {
        var list = new List<double> { 0, Playhead };
        if (Data is not { } d) return list;
        list.AddRange(d.Markers.Select(m => m.At));
        foreach (var l in d.Lanes)
            foreach (var c in l.Clips)
            {
                if (_drag == DragKind.Move ? IsSelected(c) : c.ClipId == _dragClip?.ClipId) continue;
                list.Add(c.Start);
                list.Add(c.Start + c.Length);
            }
        if (!double.IsNaN(RangeFrom)) list.AddRange([RangeFrom, RangeTo]);
        return list;
    }

    private double SnapTime(double t, bool free)
    {
        _snapAt = double.NaN;
        if (free || !Snap) return t;
        var reach = 8 / Math.Max(1e-6, PxPerSecond);
        var best = double.NaN;
        foreach (var s in _snapPoints)
            if (Math.Abs(s - t) <= reach && (double.IsNaN(best) || Math.Abs(s - t) < Math.Abs(best - t)))
                best = s;
        if (double.IsNaN(best)) return t;
        _snapAt = best;
        return best;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag == DragKind.Seek)
        {
            Seek?.Invoke(Math.Max(0, T(p.X)));
            return;
        }
        if (Part != TimelinePart.Lanes) return;
        if (_autoLane is not null)
        {
            AutoMoved(p);
            return;
        }
        if (_drag == DragKind.None)
        {
            if (Auto != AutoLane.None && Editable)
            {
                Cursor = Cursor.Default;
                return;
            }
            var z = Editable && RangeTool ? DragKind.Range : Zone(p, out _, out _);
            Cursor = z switch
            {
                DragKind.TrimStart or DragKind.TrimEnd or DragKind.FadeIn or DragKind.FadeOut => TrimCursor,
                DragKind.Move => MoveCursor,
                DragKind.Range => RangeCursor,
                _ => Cursor.Default,
            };
            return;
        }
        if (!_moved && Math.Abs(p.X - _pressAt.X) < 4 && Math.Abs(p.Y - _pressAt.Y) < 4) return;
        _moved = true;
        var free = (e.KeyModifiers & KeyModifiers.Alt) != 0;
        var lanes = Data?.Lanes.Count ?? 0;
        _curLane = Math.Clamp((int)Math.Floor(p.Y / LaneHeight), 0, Math.Max(0, lanes - 1));
        var t = Math.Max(0, T(p.X));
        switch (_drag)
        {
            case DragKind.Move when _dragClip is not null:
            {
                // Snap the dragged clip's start, or else its end, to whatever is near.
                var delta = t - _anchorT;
                var start = SnapTime(_dragClip.Start + delta, free);
                if (!double.IsNaN(_snapAt)) delta = start - _dragClip.Start;
                else
                {
                    var end = SnapTime(_dragClip.Start + _dragClip.Length + delta, free);
                    if (!double.IsNaN(_snapAt)) delta = end - _dragClip.Start - _dragClip.Length;
                }
                _curT = _anchorT + Math.Max(delta, -EarliestSelected());
                break;
            }
            case DragKind.Range:
                _curT = SnapTime(t, free);
                break;
            default:
                _curT = SnapTime(t, free);
                break;
        }
        InvalidateVisual();
    }

    private double EarliestSelected() =>
        Data?.Lanes.SelectMany(l => l.Clips).Where(IsSelected).Select(c => c.Start).DefaultIfEmpty(0).Min() ?? 0;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_autoLane is not null)
        {
            e.Pointer.Capture(null);
            AutoReleased();
            return;
        }
        var drag = _drag;
        _drag = DragKind.None;
        _snapAt = double.NaN;
        if (drag == DragKind.Seek || drag == DragKind.None) return;
        e.Pointer.Capture(null);
        if (!_moved)
        {
            // A plain click: with the range tool it moves the playhead and clears the stretch.
            if (drag != DragKind.Range && _dragClip is { } only && Data?.Lanes.ElementAtOrDefault(_dragLane) is { } ol)
                PickClip?.Invoke(ol.TrackId, only.ClipId, false);
            if (drag == DragKind.Range)
            {
                PickRange?.Invoke(double.NaN, double.NaN, []);
                if (Data?.Lanes.ElementAtOrDefault(_dragLane) is { } l) Select?.Invoke(l.TrackId, null);
                Seek?.Invoke(Math.Max(0, _anchorT));
            }
            InvalidateVisual();
            return;
        }
        var c = _dragClip;
        switch (drag)
        {
            case DragKind.Move:
                var shift = LaneShift;
                var to = shift != 0 && Data is { } d ? d.Lanes[Math.Clamp(_dragLane + shift, 0, d.Lanes.Count - 1)].TrackId : null;
                if (Math.Abs(MoveDeltaOf()) > 1e-9 || to is not null) MoveClips?.Invoke(MoveDeltaOf(), to);
                break;
            case DragKind.TrimStart when c is not null:
                var ps = Previewed(c, drag);
                TrimClip?.Invoke(c.ClipId, true, ps.Start);
                break;
            case DragKind.TrimEnd when c is not null:
                var pe = Previewed(c, drag);
                TrimClip?.Invoke(c.ClipId, false, pe.Start + pe.Length);
                break;
            case DragKind.FadeIn when c is not null:
                FadeClip?.Invoke(c.ClipId, true, Previewed(c, drag).FadeIn);
                break;
            case DragKind.FadeOut when c is not null:
                FadeClip?.Invoke(c.ClipId, false, Previewed(c, drag).FadeOut);
                break;
            case DragKind.Range when Data is { } rd:
                _drag = DragKind.Range;
                var tracks = RangeLanes(rd);
                _drag = DragKind.None;
                PickRange?.Invoke(Math.Min(_anchorT, _curT), Math.Max(_anchorT, _curT), tracks);
                break;
        }
        _moved = false;
        InvalidateVisual();
    }

    private double MoveDeltaOf() => _curT - _anchorT;

    private TimelineClip Previewed(TimelineClip c, DragKind kind)
    {
        var was = _drag;
        _drag = kind;
        var r = Previewed(c);
        _drag = was;
        return r;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_autoLane is not null) AutoReleased();
        if (_drag is DragKind.Seek or DragKind.None) return;
        _drag = DragKind.None;
        _moved = false;
        _snapAt = double.NaN;
        InvalidateVisual();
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
