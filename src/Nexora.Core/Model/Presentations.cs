using System.Text.Json.Serialization;

namespace Nexora.Core.Model;

/// <summary>What an object on a slide is.</summary>
public enum SlideObjectKind
{
    Text,
    Shape,
    Line,
    Picture,
    /// <summary>A video from the media bin, playing muted and looping inside its box.</summary>
    Video,
    Table,
    QrCode,
    /// <summary>The time now, kept up to date on the screen.</summary>
    Clock,
    /// <summary>Minutes and seconds to a time of day ("10:30").</summary>
    Countdown,
    /// <summary>A Bible verse from the library, by its reference; the words are filled in when the slide is made.</summary>
    Verse,
}

public enum ShapeKind { Rectangle, Rounded, Ellipse, Triangle, Diamond, Arrow, Star }

/// <summary>How a picture or video fills its box.</summary>
public enum PictureFit { Fill, Whole, Stretch }

/// <summary>
/// One object on a slide. Place and size are parts of the slide (0 to 1); font sizes, line widths and corners are in
/// slide units, where the slide's shorter side is 1080.
/// </summary>
public sealed record SlideObject(
    string Id,
    SlideObjectKind Kind,
    string Name,
    double X, double Y, double W, double H,
    double Rotation = 0,
    double Opacity = 1,
    bool Locked = false,
    bool Hidden = false,
    // Words
    string Text = "",
    string Font = "Manrope",
    double FontSize = 64,
    string Colour = "#F7F5EF",
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    string Align = "left",
    /// <summary>"top", "middle" or "bottom".</summary>
    string VAlign = "top",
    double LineHeight = 1.15,
    double LetterSpacing = 0,
    /// <summary>Words shrink to stay inside the box.</summary>
    bool AutoFit = true,
    bool Caps = false,
    // Shapes and lines
    ShapeKind Shape = ShapeKind.Rectangle,
    string? Fill = null,
    string? Stroke = null,
    double StrokeWidth = 0,
    double Corner = 0,
    /// <summary>Lines: an arrow head at the end.</summary>
    bool ArrowEnd = false,
    // Pictures and video
    string? File = null,
    PictureFit Fit = PictureFit.Fill,
    // Tables: rows of cells; the first row is the header.
    IReadOnlyList<IReadOnlyList<string>>? Rows = null,
    /// <summary>QR code: the link. Countdown: the time ("10:30"). Verse: the reference ("John 3:16").</summary>
    string Data = "",
    /// <summary>Objects with the same group move and select together.</summary>
    string? Group = null)
{
    public const double MinSize = 0.01;

    [JsonIgnore] public bool HasWords => Kind is SlideObjectKind.Text or SlideObjectKind.Shape or SlideObjectKind.Verse;

    public SlideObject Clamped()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        var w = C(W, MinSize, 4, 0.2);
        var h = C(H, Kind == SlideObjectKind.Line ? 0 : MinSize, 4, 0.1);
        return this with
        {
            // Objects may hang off the edge (like PowerPoint), but not be lost entirely.
            X = C(X, -w + 0.01, 0.99, 0), Y = C(Y, -h + 0.01, 0.99, 0), W = w, H = h,
            Rotation = double.IsFinite(Rotation) ? Rotation % 360 : 0,
            Opacity = C(Opacity, 0, 1, 1),
            Name = Name.Length > 60 ? Name[..60] : Name,
            Text = Text.Length > 4000 ? Text[..4000] : Text,
            FontSize = C(FontSize, 6, 600, 64),
            LineHeight = C(LineHeight, 0.7, 3, 1.15),
            LetterSpacing = C(LetterSpacing, -10, 60, 0),
            Align = Align is "center" or "right" or "justify" ? Align : "left",
            VAlign = VAlign is "middle" or "bottom" ? VAlign : "top",
            StrokeWidth = C(StrokeWidth, 0, 80, 0),
            Corner = C(Corner, 0, 540, 0),
            Data = Data.Length > 600 ? Data[..600] : Data,
            Rows = Rows?.Take(30).Select(r => (IReadOnlyList<string>)r.Take(12).Select(c => c.Length > 400 ? c[..400] : c).ToList()).ToList(),
        };
    }

    /// <summary>A short line for the layers list.</summary>
    [JsonIgnore]
    public string Describe => Kind switch
    {
        SlideObjectKind.Text => Text.Length == 0 ? "Empty text" : FirstLine(Text),
        SlideObjectKind.Verse => Data.Length == 0 ? "Verse" : Data,
        SlideObjectKind.QrCode => Data.Length == 0 ? "QR code" : "QR · " + Data,
        SlideObjectKind.Countdown => "Countdown to " + (Data.Length == 0 ? "?" : Data),
        SlideObjectKind.Picture or SlideObjectKind.Video => File ?? Kind.ToString(),
        SlideObjectKind.Shape => Text.Length > 0 ? FirstLine(Text) : Shape.ToString(),
        _ => Kind.ToString(),
    };

    private static string FirstLine(string t)
    {
        var line = t.Split('\n')[0].Trim();
        return line.Length > 40 ? line[..40] + "…" : line;
    }
}

/// <summary>One slide of a deck.</summary>
public sealed record DeckSlide(
    string Id,
    IReadOnlyList<SlideObject> Objects,
    /// <summary>A colour ("#14161C"), or null for the deck's own.</summary>
    string? Background = null,
    /// <summary>A picture from the media bin behind everything.</summary>
    string? BackgroundFile = null,
    string Notes = "",
    /// <summary>Skipped when presenting.</summary>
    bool Hidden = false,
    /// <summary>The section this slide starts ("Welcome", "Sermon"); empty: it carries on the one before.</summary>
    string Section = "",
    /// <summary>How this slide comes in; null: a short fade.</summary>
    SlideTransition? Transition = null,
    /// <summary>Animations on this slide's objects, in order.</summary>
    IReadOnlyList<SlideBuild>? Builds = null)
{
    public const int MaxObjects = 120;
    public const int MaxBuilds = 120;

    public DeckSlide Clamped() => this with
    {
        Objects = Objects.Take(MaxObjects).Select(o => o.Clamped()).ToList(),
        Notes = Notes.Length > 6000 ? Notes[..6000] : Notes,
        Section = Section.Length > 60 ? Section[..60] : Section,
        Transition = Transition?.Clamped(),
        Builds = Builds is null ? null : Builds.Take(MaxBuilds).Select(b => b.Clamped()).ToList(),
    };

    /// <summary>The way this slide comes in.</summary>
    [JsonIgnore] public SlideTransition Arrival => Transition ?? SlideTransition.Default;

    /// <summary>The animations, never null.</summary>
    [JsonIgnore] public IReadOnlyList<SlideBuild> AllBuilds => Builds ?? [];

    /// <summary>The title of the slide: its first text, for lists and the Stage Monitor.</summary>
    [JsonIgnore]
    public string Title => Objects.Where(o => o.Kind is SlideObjectKind.Text or SlideObjectKind.Verse && !o.Hidden && (o.Text.Trim().Length > 0 || o.Data.Length > 0))
        .OrderByDescending(o => o.FontSize).Select(o => o.Kind == SlideObjectKind.Verse && o.Text.Trim().Length == 0 ? o.Data : o.Text.Trim().Split('\n')[0])
        .FirstOrDefault() ?? "Slide";
}

/// <summary>A deck's colours and fonts. New slides and objects take these; the church can keep its look in one place.</summary>
public sealed record DeckTheme(
    string Background = "#14161C",
    string Text = "#F7F5EF",
    string Accent = "#E9C77E",
    string TitleFont = "Sora",
    string BodyFont = "Manrope",
    /// <summary>Colours offered in the editor, after the three above.</summary>
    IReadOnlyList<string>? Swatches = null)
{
    public static DeckTheme Default { get; } = new();

    public static IReadOnlyList<(string Name, DeckTheme Theme)> BuiltIn { get; } =
    [
        ("Charcoal and gold", new DeckTheme()),
        ("Midnight", new DeckTheme("#0F1626", "#EEF2FA", "#7FB2F0", "Sora", "Manrope")),
        ("Warm paper", new DeckTheme("#F4EFE6", "#2A2520", "#B5782F", "Sora", "Manrope")),
        ("Black and white", new DeckTheme("#000000", "#FFFFFF", "#FFFFFF", "Manrope", "Manrope")),
        ("Forest", new DeckTheme("#14211B", "#EEF4EF", "#8BD3A7", "Sora", "Manrope")),
    ];

    [JsonIgnore]
    public IReadOnlyList<string> AllSwatches =>
        new[] { Background, Text, Accent }.Concat(Swatches ?? ["#FFFFFF", "#000000", "#FF5A5F", "#3DD68C", "#5AA9F0", "#F0B44C"]).Distinct().ToList();
}

/// <summary>A presentation: its slides, its size and its look. Kept on the Live Output PC and copied to every PC.</summary>
public sealed record Deck(
    string Id,
    string Title,
    IReadOnlyList<DeckSlide> Slides,
    DeckTheme? Theme = null,
    /// <summary>The slide's size in slide units (the shorter side is 1080), usually the main screen's shape.</summary>
    double Width = 1920,
    double Height = 1080,
    DateTime Updated = default,
    string? UpdatedBy = null)
{
    public const int MaxSlides = 300;
    public const int MaxDecks = 200;

    [JsonIgnore] public DeckTheme Look => Theme ?? DeckTheme.Default;

    public Deck Clamped()
    {
        var (w, h) = Size(Width, Height);
        return this with
        {
            Title = string.IsNullOrWhiteSpace(Title) ? "Untitled" : Title.Trim().Length > 80 ? Title.Trim()[..80] : Title.Trim(),
            Slides = Slides.Take(MaxSlides).Select(s => s.Clamped()).ToList(),
            Width = w, Height = h,
        };
    }

    /// <summary>A slide size with the shorter side 1080 and a sensible shape.</summary>
    public static (double W, double H) Size(double w, double h)
    {
        if (!double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0) return (1920, 1080);
        var aspect = Math.Clamp(w / h, 0.25, 4);
        return aspect >= 1 ? (Math.Round(1080 * aspect), 1080) : (1080, Math.Round(1080 / aspect));
    }

    /// <summary>The section each slide is in (a slide with no section name carries on the one before).</summary>
    public IReadOnlyList<string> SectionsOfSlides()
    {
        var list = new List<string>(Slides.Count);
        var current = "";
        foreach (var s in Slides)
        {
            if (s.Section.Trim().Length > 0) current = s.Section.Trim();
            list.Add(current);
        }
        return list;
    }

    /// <summary>The next slide to show after <paramref name="index"/> (hidden slides skipped), or -1.</summary>
    public int NextShown(int index, int step = 1)
    {
        for (var i = index + step; i >= 0 && i < Slides.Count; i += step)
            if (!Slides[i].Hidden) return i;
        return -1;
    }

    public static string NewId() => "deck-" + Guid.NewGuid().ToString("N")[..10];

    /// <summary>A new deck with a title slide, in this theme and at this size.</summary>
    public static Deck New(string title, DeckTheme theme, double width = 1920, double height = 1080)
    {
        var (w, h) = Size(width, height);
        return new Deck(NewId(), title, [DeckTemplates.Title(theme, w, h, title)], theme, w, h, DateTime.UtcNow);
    }
}

/// <summary>Ready-made slides to start from.</summary>
public static class DeckTemplates
{
    public static string NewObjectId() => "o" + Guid.NewGuid().ToString("N")[..9];
    public static string NewSlideId() => "s" + Guid.NewGuid().ToString("N")[..9];

    public static IReadOnlyList<string> Names { get; } = ["Blank", "Title", "Title and words", "Big verse", "Two columns", "Picture and words", "Section"];

    public static DeckSlide Make(string name, DeckTheme t, double w, double h) => name switch
    {
        "Title" => Title(t, w, h, "Title"),
        "Title and words" => new DeckSlide(NewSlideId(),
        [
            Words(t, "title", 0.07, 0.1, 0.86, 0.18, "Title", 84, true, t.TitleFont),
            Words(t, "body", 0.07, 0.32, 0.86, 0.58, "Words for this slide", 48, false, t.BodyFont),
        ]),
        "Big verse" => new DeckSlide(NewSlideId(),
        [
            Words(t, "reference", 0.1, 0.18, 0.8, 0.08, "JOHN 3:16", 34, true, t.BodyFont) with { Colour = t.Accent, Align = "center", LetterSpacing = 6 },
            new SlideObject(NewObjectId(), SlideObjectKind.Verse, "verse", 0.1, 0.28, 0.8, 0.5, Data: "John 3:16", Font: t.TitleFont, FontSize: 64, Colour: t.Text, Align: "center", VAlign: "middle"),
        ]),
        "Two columns" => new DeckSlide(NewSlideId(),
        [
            Words(t, "title", 0.07, 0.1, 0.86, 0.16, "Title", 76, true, t.TitleFont),
            Words(t, "left", 0.07, 0.32, 0.41, 0.56, "First column", 44, false, t.BodyFont),
            Words(t, "right", 0.52, 0.32, 0.41, 0.56, "Second column", 44, false, t.BodyFont),
        ]),
        "Picture and words" => new DeckSlide(NewSlideId(),
        [
            new SlideObject(NewObjectId(), SlideObjectKind.Shape, "picture", 0, 0, 0.5, 1, Fill: "#262A33", Text: "Add a picture", Colour: "#8A8D94", FontSize: 36, Align: "center", VAlign: "middle"),
            Words(t, "title", 0.56, 0.24, 0.38, 0.2, "Title", 72, true, t.TitleFont),
            Words(t, "body", 0.56, 0.46, 0.38, 0.32, "Words", 40, false, t.BodyFont),
        ]),
        "Section" => new DeckSlide(NewSlideId(),
        [
            Words(t, "eyebrow", 0.1, 0.36, 0.8, 0.08, "PART ONE", 30, true, t.BodyFont) with { Colour = t.Accent, Align = "center", LetterSpacing = 8 },
            Words(t, "title", 0.1, 0.45, 0.8, 0.2, "Section title", 96, true, t.TitleFont) with { Align = "center" },
        ]),
        _ => new DeckSlide(NewSlideId(), []),
    };

    public static DeckSlide Title(DeckTheme t, double w, double h, string title) => new(NewSlideId(),
    [
        Words(t, "eyebrow", 0.08, 0.3, 0.84, 0.07, "SERIES NAME", 30, true, t.BodyFont) with { Colour = t.Accent, LetterSpacing = 6 },
        Words(t, "title", 0.08, 0.38, 0.84, 0.26, title, 110, true, t.TitleFont),
    ]);

    public static SlideObject Words(DeckTheme t, string name, double x, double y, double w, double h, string text, double size, bool bold, string font) =>
        new(NewObjectId(), SlideObjectKind.Text, name, x, y, w, h, Text: text, Font: font, FontSize: size, Colour: t.Text, Bold: bold);
}

/// <summary>
/// A slide on the screens: the slide itself (with its verse words filled in), the next one for the Stage Monitor and
/// the speaker notes. One slide at a time goes over the network, not the whole deck.
/// </summary>
public sealed record PresentationShow(
    string DeckId,
    string DeckTitle,
    double Width,
    double Height,
    DeckSlide Slide,
    int Index,
    int Count,
    DeckTheme? Theme = null,
    DeckSlide? Next = null,
    string Notes = "",
    /// <summary>How many clicks of this slide's animations have played (0: none, only the ones that start on their own).</summary>
    int Step = 0,
    /// <summary>How many clicks this slide has in all.</summary>
    int Steps = 0,
    /// <summary>False: show the slide at <see cref="Step"/> straight away, with no transition or animation (going back, or a screen joining late).</summary>
    bool Animate = true,
    /// <summary>When this change started, stamped by the Live Output PC, so every screen plays it at the same moment and a redraw picks up where it was.</summary>
    DateTime StartUtc = default,
    /// <summary>The slide on screen before, for the transition (Morph needs both).</summary>
    DeckSlide? Before = null,
    /// <summary>The step that was showing before, when the click only played this slide's next animations.</summary>
    int FromStep = -1)
{
    [JsonIgnore] public DeckTheme Look => Theme ?? DeckTheme.Default;

    /// <summary>A click played animations on the same slide (no transition).</summary>
    [JsonIgnore] public bool IsBuildStep => FromStep >= 0 && FromStep < Step;

    public string Position => $"{Index + 1} of {Count}";
}

/// <summary>Lining objects up in the editor: snap to the slide's edges and centre and to other objects' edges and centres.</summary>
public static class SlideSnap
{
    /// <summary>A line the editor draws while it snaps: vertical (X) or horizontal, at this part of the slide.</summary>
    public readonly record struct Guide(bool Vertical, double At);

    /// <summary>Moves (or, when resizing, sizes) <paramref name="o"/> onto nearby lines; returns the lines it used.</summary>
    public static (SlideObject Object, IReadOnlyList<Guide> Guides) Snap(SlideObject o, IEnumerable<SlideObject> others, bool resize, double reachX = 0.008, double reachY = 0.012)
    {
        var xs = new List<double> { 0, 0.5, 1 };
        var ys = new List<double> { 0, 0.5, 1 };
        foreach (var b in others)
        {
            xs.Add(b.X); xs.Add(b.X + b.W / 2); xs.Add(b.X + b.W);
            ys.Add(b.Y); ys.Add(b.Y + b.H / 2); ys.Add(b.Y + b.H);
        }
        var guides = new List<Guide>();

        static double? Near(double v, List<double> lines, double reach)
        {
            double? best = null;
            foreach (var l in lines)
                if (Math.Abs(l - v) <= reach && (best is null || Math.Abs(l - v) < Math.Abs(best.Value - v))) best = l;
            return best;
        }

        if (resize)
        {
            var r = Near(o.X + o.W, xs, reachX);
            var bt = Near(o.Y + o.H, ys, reachY);
            if (r is { } rr && rr - o.X >= SlideObject.MinSize) { o = o with { W = rr - o.X }; guides.Add(new Guide(true, rr)); }
            if (bt is { } bb && bb - o.Y >= SlideObject.MinSize) { o = o with { H = bb - o.Y }; guides.Add(new Guide(false, bb)); }
            return (o, guides);
        }

        // Moving: whichever of the left edge, centre or right edge is nearest a line lines up.
        (double Pos, double? Line) Pick(double start, double size, List<double> lines, double reach)
        {
            (double, double?) found = (start, null);
            var bestGap = double.MaxValue;
            foreach (var part in new[] { 0, 0.5, 1 })
            {
                var at = start + size * part;
                if (Near(at, lines, reach) is { } l && Math.Abs(l - at) < bestGap)
                {
                    bestGap = Math.Abs(l - at);
                    found = (l - size * part, l);
                }
            }
            return found;
        }
        var (x, lx) = Pick(o.X, o.W, xs, reachX);
        var (y, ly) = Pick(o.Y, o.H, ys, reachY);
        if (lx is { } gx) guides.Add(new Guide(true, gx));
        if (ly is { } gy) guides.Add(new Guide(false, gy));
        return (o with { X = x, Y = y }, guides);
    }

    public enum AlignTo { Left, Centre, Right, Top, Middle, Bottom }

    /// <summary>Lines the objects up with each other (two or more), or with the slide (one).</summary>
    public static IReadOnlyList<SlideObject> Align(IReadOnlyList<SlideObject> objs, AlignTo how)
    {
        if (objs.Count == 0) return objs;
        double l, t, r, b;
        if (objs.Count == 1) (l, t, r, b) = (0, 0, 1, 1);
        else (l, t, r, b) = (objs.Min(o => o.X), objs.Min(o => o.Y), objs.Max(o => o.X + o.W), objs.Max(o => o.Y + o.H));
        return objs.Select(o => how switch
        {
            AlignTo.Left => o with { X = l },
            AlignTo.Centre => o with { X = (l + r) / 2 - o.W / 2 },
            AlignTo.Right => o with { X = r - o.W },
            AlignTo.Top => o with { Y = t },
            AlignTo.Middle => o with { Y = (t + b) / 2 - o.H / 2 },
            _ => o with { Y = b - o.H },
        }).ToList();
    }

    /// <summary>Even gaps between three or more objects, across (or down).</summary>
    public static IReadOnlyList<SlideObject> Distribute(IReadOnlyList<SlideObject> objs, bool across)
    {
        if (objs.Count < 3) return objs;
        var sorted = objs.OrderBy(o => across ? o.X : o.Y).ToList();
        var start = across ? sorted[0].X : sorted[0].Y;
        var end = across ? sorted[^1].X + sorted[^1].W : sorted[^1].Y + sorted[^1].H;
        var total = sorted.Sum(o => across ? o.W : o.H);
        var gap = (end - start - total) / (sorted.Count - 1);
        var pos = start;
        var placed = new Dictionary<string, SlideObject>();
        foreach (var o in sorted)
        {
            placed[o.Id] = across ? o with { X = pos } : o with { Y = pos };
            pos += (across ? o.W : o.H) + gap;
        }
        return objs.Select(o => placed[o.Id]).ToList();
    }
}
