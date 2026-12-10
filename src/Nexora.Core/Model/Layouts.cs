namespace Nexora.Core.Model;

/// <summary>
/// One box of a multi-view layout, in fractions of the screen (0 to 1): left, top, width and height.
/// </summary>
public sealed record LayoutBox(string Id, double X, double Y, double W, double H)
{
    public LayoutBox Clamped()
    {
        static double C(double v, double min, double max) => Math.Clamp(double.IsFinite(v) ? v : min, min, max);
        var x = C(X, 0, 0.95);
        var y = C(Y, 0, 0.95);
        return this with { X = x, Y = y, W = C(W, 0.05, 1 - x), H = C(H, 0.05, 1 - y) };
    }

    /// <summary>The same box turned on its side (left becomes top), for square and tall screens.</summary>
    public LayoutBox Turned() => this with { X = Y, Y = X, W = H, H = W };
}

/// <summary>
/// A multi-view layout: two or more terminals on one screen, each in its own box. Boxes glide to their new place
/// when the layout changes, and the words in a box are laid out again for its size.
/// </summary>
public sealed record LayoutInfo(
    string Id,
    string Name,
    IReadOnlyList<LayoutBox> Boxes,
    /// <summary>Space between the boxes and round the edge, in canvas units (the short side is 1080).</summary>
    double Gap = 24,
    /// <summary>How round the boxes' corners are, in canvas units.</summary>
    double Corner = 18,
    /// <summary>What shows between the boxes.</summary>
    string Background = LayoutInfo.DefaultBackground,
    /// <summary>On a square or tall screen, side-by-side boxes stack instead.</summary>
    bool Turns = true)
{
    public const int MaxBoxes = 6;

    /// <summary>A charcoal a little lighter than the black in the boxes, so each box reads as a box.</summary>
    public const string DefaultBackground = "#17181C";

    public const string FullId = "full";

    public static LayoutInfo Full { get; } = new(FullId, "Full screen", [new("a", 0, 0, 1, 1)], 0, 0, Turns: false);

    /// <summary>The layouts every church starts with.</summary>
    public static IReadOnlyList<LayoutInfo> BuiltIn { get; } =
    [
        new("side", "Side by side", [new("a", 0, 0, 0.5, 1), new("b", 0.5, 0, 0.5, 1)]),
        new("twothirds", "Two-thirds", [new("a", 0, 0, 0.64, 1), new("b", 0.64, 0, 0.36, 1)]),
        new("pip", "Corner picture", [new("a", 0, 0, 1, 1), new("b", 0.655, 0.06, 0.3, 0.3)], 0, 18, Turns: false),
        new("strip", "Words strip", [new("a", 0, 0, 1, 0.7), new("b", 0, 0.7, 1, 0.3)]),
        new("mainpair", "Main and two", [new("a", 0, 0, 0.64, 1), new("b", 0.64, 0, 0.36, 0.5), new("c", 0.64, 0.5, 0.36, 0.5)]),
        new("three", "Three up", [new("a", 0, 0, 1 / 3.0, 1), new("b", 1 / 3.0, 0, 1 / 3.0, 1), new("c", 2 / 3.0, 0, 1 / 3.0, 1)]),
        new("quad", "Four up", [new("a", 0, 0, 0.5, 0.5), new("b", 0.5, 0, 0.5, 0.5), new("c", 0, 0.5, 0.5, 0.5), new("d", 0.5, 0.5, 0.5, 0.5)], Turns: false),
    ];

    public static bool Same(LayoutInfo a, LayoutInfo b) =>
        a.Id == b.Id && a.Name == b.Name && a.Gap == b.Gap && a.Corner == b.Corner && a.Background == b.Background && a.Turns == b.Turns
        && a.Boxes.SequenceEqual(b.Boxes);

    public static LayoutInfo? Find(string? id) => id is null ? null : id == FullId ? Full : BuiltIn.FirstOrDefault(l => l.Id == id);

    /// <summary>The boxes for a screen of this shape (width over height).</summary>
    public IReadOnlyList<LayoutBox> BoxesFor(double aspect) =>
        Turns && aspect < 1.25 ? Boxes.Select(b => b.Turned()).ToList() : Boxes;

    public LayoutInfo Clamped() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Layout" : Name.Trim().Length > 40 ? Name.Trim()[..40] : Name.Trim(),
        Boxes = Boxes.Take(MaxBoxes).Select(b => b.Clamped()).ToList(),
        Gap = Math.Clamp(double.IsFinite(Gap) ? Gap : 24, 0, 120),
        Corner = Math.Clamp(double.IsFinite(Corner) ? Corner : 18, 0, 120),
        Background = System.Text.RegularExpressions.Regex.IsMatch(Background ?? "", "^#[0-9A-Fa-f]{6}$") ? Background! : DefaultBackground,
    };

    /// <summary>
    /// Where a box sits on a canvas of this size, in canvas units: inset by half the gap on every side (and the
    /// layout by half the gap round the edge), so every gap is the same.
    /// </summary>
    public static (double X, double Y, double W, double H) Place(LayoutBox b, double gap, double canvasW, double canvasH)
    {
        var half = Math.Max(0, gap) / 2;
        var areaW = canvasW - 2 * half;
        var areaH = canvasH - 2 * half;
        var x = half + b.X * areaW + half;
        var y = half + b.Y * areaH + half;
        var w = b.W * areaW - 2 * half;
        var h = b.H * areaH - 2 * half;
        return (x, y, Math.Max(8, w), Math.Max(8, h));
    }
}

/// <summary>Which terminal fills a box of a screen's layout (null: the box is empty).</summary>
public sealed record LayoutSlot(
    string BoxId,
    string? SourceKey,
    /// <summary>In a screen's frame: what that terminal shows now (filled in by the Live Output PC, never sent in a command).</summary>
    LayerItem? Item = null);

/// <summary>A layout put up on a screen: the layout, which terminal fills each box, and how long the move takes.</summary>
public sealed record ScreenLayout(LayoutInfo Layout, IReadOnlyList<LayoutSlot> Slots, int TransitionMs = ScreenLayout.DefaultMs)
{
    public const int DefaultMs = 550;

    /// <summary>The terminal in a box (null: empty).</summary>
    public string? SourceOf(string boxId) => Slots.FirstOrDefault(s => s.BoxId == boxId)?.SourceKey;

    public bool Has(string sourceKey) => Slots.Any(s => s.SourceKey == sourceKey);

    /// <summary>The same layout with the same terminals in the same boxes (what they show aside).</summary>
    public static bool Same(ScreenLayout? a, ScreenLayout? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return a.TransitionMs == b.TransitionMs && LayoutInfo.Same(a.Layout, b.Layout)
            && a.Slots.Select(s => (s.BoxId, s.SourceKey)).SequenceEqual(b.Slots.Select(s => (s.BoxId, s.SourceKey)));
    }

    /// <summary>Every box of the layout with one slot each (missing ones empty, unknown ones dropped), and the speed kept sensible.</summary>
    public ScreenLayout Clamped()
    {
        var layout = Layout.Clamped();
        var slots = layout.Boxes.Select(b => new LayoutSlot(b.Id, Slots.FirstOrDefault(s => s.BoxId == b.Id)?.SourceKey)).ToList();
        return new ScreenLayout(layout, slots, Math.Clamp(TransitionMs, 0, 3000));
    }
}
