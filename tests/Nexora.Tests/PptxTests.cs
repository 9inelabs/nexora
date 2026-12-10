using Nexora.Core.Model;
using Nexora.Core.Slides;

namespace Nexora.Tests;

/// <summary>PowerPoint files in and out.</summary>
public class PptxTests
{
    private static string Sample => Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.pptx");

    [Fact]
    public void A_PowerPoint_file_comes_in_as_editable_slides()
    {
        var import = PptxReader.Read(Sample);
        var d = import.Deck;
        Assert.Equal("sample", d.Title);
        Assert.Equal((1920.0, 1080.0), (d.Width, d.Height));
        Assert.Equal(5, d.Slides.Count);

        // Title slide: placeholders take their place and size from the layout.
        var s1 = d.Slides[0];
        var title = s1.Objects.First(o => o.Text == "Grace That Holds");
        Assert.Equal(SlideObjectKind.Text, title.Kind);
        Assert.InRange(title.FontSize, 80, 100);           // 44 pt is 88 on a 1080-high slide
        Assert.Equal("center", title.Align);
        Assert.InRange(title.X, 0.05, 0.2);
        Assert.Contains(s1.Objects, o => o.Text == "Week 3 · Romans 8");
        Assert.Equal("Welcome everyone.\nMention the reading plan.", s1.Notes);

        // Bullets keep their dots; the push "up" comes from the bottom.
        var body = d.Slides[1].Objects.First(o => o.Text.Contains("Week 1"));
        Assert.Equal(3, body.Text.Split('\n').Length);
        Assert.StartsWith("•", body.Text);
        Assert.Equal(SlideTransitionKind.Push, d.Slides[1].Arrival.Kind);
        Assert.Equal(MotionDirection.Down, d.Slides[1].Arrival.Direction);

        // Shapes, text box, line, picture, table, background.
        var s3 = d.Slides[2];
        Assert.Equal("#14161C", s3.Background);
        var card = s3.Objects.First(o => o.Name == "card");
        Assert.Equal((SlideObjectKind.Shape, ShapeKind.Rounded, "#E9C77E"), (card.Kind, card.Shape, card.Fill));
        Assert.Equal("Held, not holding on", card.Text);
        Assert.True(card.Bold);
        Assert.Equal("#14161C", card.Colour);
        var promise = s3.Objects.First(o => o.Name == "promise");
        Assert.Equal((SlideObjectKind.Text, "Georgia", true), (promise.Kind, promise.Font, promise.Italic));
        Assert.Equal(80, promise.FontSize, 1);
        Assert.Equal(ShapeKind.Ellipse, s3.Objects.First(o => o.Name == "sun").Shape);
        var rule = s3.Objects.First(o => o.Name == "rule");
        Assert.Equal((SlideObjectKind.Line, "#E9C77E"), (rule.Kind, rule.Stroke));
        Assert.Equal(6, rule.StrokeWidth, 1);
        var pic = s3.Objects.First(o => o.Kind == SlideObjectKind.Picture);
        Assert.Contains(import.Media, m => m.Name == pic.File && m.Bytes.Length > 1000);
        var table = s3.Objects.First(o => o.Kind == SlideObjectKind.Table);
        Assert.Equal(["Day", "Read"], table.Rows![0]);
        Assert.Equal("Romans 8:28-39", table.Rows[2][1]);
        Assert.Equal("Point 2.", s3.Notes);

        // Animations: fly in from the left on a click, grow with it after 250 ms, then a motion path.
        var builds = s3.Builds!;
        Assert.Equal(3, builds.Count);
        Assert.Equal((BuildType.Entrance, BuildEffect.FlyIn, MotionDirection.Left, BuildStart.OnClick), (builds[0].Type, builds[0].Effect, builds[0].Direction, builds[0].Start));
        Assert.Equal(promise.Id, builds[0].ObjectId);
        Assert.Equal((BuildEffect.Grow, BuildStart.WithPrevious, 250, 2000), (builds[1].Effect, builds[1].Start, builds[1].DelayMs, builds[1].Ms));
        Assert.Equal(BuildType.Path, builds[2].Type);
        Assert.Equal(-0.25, builds[2].Path![^1].X, 6);
        Assert.Equal(2, SlideMotion.Steps(s3));
        Assert.Equal(SlideTransitionKind.Wipe, s3.Arrival.Kind);

        // Morph, and a hidden slide.
        Assert.Equal((SlideTransitionKind.Morph, 1500), (d.Slides[3].Arrival.Kind, d.Slides[3].Arrival.Ms));
        Assert.Single(SlideMotion.Matches(s3, d.Slides[3]));
        Assert.True(d.Slides[4].Hidden);
    }

    private static PptxPicture? NoMedia(string _) => null;

    private static Deck Sample2()
    {
        var t = DeckTheme.Default;
        var title = new SlideObject("t1", SlideObjectKind.Text, "title", 0.1, 0.1, 0.8, 0.2, Text: "Grace & \"truth\" <here>", FontSize: 96, Bold: true, Colour: "#F7F5EF", Align: "center", Font: "Sora");
        var shape = new SlideObject("s1", SlideObjectKind.Shape, "card", 0.1, 0.4, 0.3, 0.3, Rotation: 15, Shape: ShapeKind.Rounded, Fill: "#80E9C77E", Text: "In a box", FontSize: 40);
        var line = new SlideObject("l1", SlideObjectKind.Line, "rule", 0.1, 0.8, 0.5, 0, Stroke: "#E9C77E", StrokeWidth: 8, ArrowEnd: true);
        var table = new SlideObject("tb", SlideObjectKind.Table, "plan", 0.5, 0.4, 0.4, 0.3, Rows: [["Day", "Read"], ["Mon", "Romans 8"]], FontSize: 30);
        var clock = new SlideObject("c1", SlideObjectKind.Clock, "clock", 0.8, 0.05, 0.15, 0.1);
        var qr = new SlideObject("q1", SlideObjectKind.QrCode, "qr", 0.8, 0.7, 0.1, 0.18, Data: "https://example.org");
        var s1 = new DeckSlide("a", [title, shape, line, table, clock, qr], Notes: "Line one\nLine two", Section: "Welcome",
            Builds: [new SlideBuild("t1", BuildType.Entrance, BuildEffect.Rise, BuildStart.WithPrevious), new SlideBuild("s1", BuildType.Emphasis, BuildEffect.Spin),
                new SlideBuild("l1", BuildType.Path, BuildEffect.Travel, BuildStart.AfterPrevious, 100, 900, Path: SlideMotion.LinePath(0.1, -0.2)),
                new SlideBuild("tb", BuildType.Exit, BuildEffect.FlyOut, Direction: MotionDirection.Right)]);
        var s2 = new DeckSlide("b", [title with { Id = "t2", Y = 0.6, Colour = "#7FB2F0" }], Background: "#0F1626", Hidden: true, Section: "Sermon",
            Transition: new SlideTransition(SlideTransitionKind.Morph, 1200));
        var s3 = new DeckSlide("c", [], Transition: new SlideTransition(SlideTransitionKind.Push, 700, MotionDirection.Left));
        return new Deck("deck-x", "Round trip", [s1, s2, s3], t);
    }

    [Fact]
    public void A_deck_goes_out_as_PowerPoint_and_comes_back_the_same()
    {
        using var ms = new MemoryStream();
        var notes = PptxWriter.Write(Sample2(), ms, NoMedia, o => o.Kind == SlideObjectKind.QrCode ? new PptxPicture([137, 80, 78, 71, 13, 10, 26, 10, 0, 0], "png", 100, 100) : null,
            new DateTime(2026, 12, 13, 10, 30, 0));
        Assert.Contains(notes, n => n.Contains("live clocks"));
        ms.Position = 0;
        var back = PptxReader.Read(ms, "Round trip").Deck;
        Assert.Equal(3, back.Slides.Count);
        var s1 = back.Slides[0];
        var title = s1.Objects.First(o => o.Name == "title");
        Assert.Equal("Grace & \"truth\" <here>", title.Text);
        Assert.Equal(96, title.FontSize, 1);
        Assert.Equal(("center", true, "Sora", "#F7F5EF"), (title.Align, title.Bold, title.Font, title.Colour));
        var card = s1.Objects.First(o => o.Name == "card");
        Assert.Equal((ShapeKind.Rounded, "#80E9C77E", 15.0), (card.Shape, card.Fill, Math.Round(card.Rotation)));
        Assert.Equal(0.3, card.W, 3);
        var line = s1.Objects.First(o => o.Name == "rule");
        Assert.True(line.ArrowEnd);
        Assert.Equal(8, line.StrokeWidth, 1);
        Assert.Equal(["Mon", "Romans 8"], s1.Objects.First(o => o.Kind == SlideObjectKind.Table).Rows![1]);
        Assert.Equal("10:30", s1.Objects.First(o => o.Name == "clock").Text);
        Assert.Contains(s1.Objects, o => o.Kind == SlideObjectKind.Picture && o.Name == "qr");
        Assert.Equal("Line one\nLine two", s1.Notes);
        Assert.Equal("Welcome", s1.Section);
        Assert.Equal("Sermon", back.Slides[1].Section);

        Assert.Equal([BuildEffect.Rise, BuildEffect.Spin, BuildEffect.Travel, BuildEffect.FlyOut], s1.Builds!.Select(b => b.Effect));
        Assert.Equal([BuildStart.WithPrevious, BuildStart.OnClick, BuildStart.AfterPrevious, BuildStart.OnClick], s1.Builds!.Select(b => b.Start));
        Assert.Equal(MotionDirection.Right, s1.Builds![3].Direction);
        Assert.Equal(-0.2, s1.Builds[2].Path![^1].Y, 6);
        Assert.Equal(100, s1.Builds[2].DelayMs);

        var s2 = back.Slides[1];
        Assert.True(s2.Hidden);
        Assert.Equal("#0F1626", s2.Background);
        Assert.Equal((SlideTransitionKind.Morph, 1200), (s2.Arrival.Kind, s2.Arrival.Ms));
        Assert.Equal("title", s2.Objects[0].Name); // "!!" marker for Morph taken off again
        Assert.Equal((SlideTransitionKind.Push, MotionDirection.Left), (back.Slides[2].Arrival.Kind, back.Slides[2].Arrival.Direction));
    }

    [Fact]
    public void A_file_that_is_not_PowerPoint_says_so()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "hello");
        Assert.ThrowsAny<Exception>(() => PptxReader.Read(path));
        File.Delete(path);
    }

    [Fact]
    public void Motion_paths_read_lines_and_curves()
    {
        var p = PptxReader.ParsePath("M 0.1 0.1 C 0.2 0.1 0.3 0.2 0.35 0.4 L 0.5 0.5 E");
        Assert.Equal((0.0, 0.0), (p[0].X, p[0].Y));
        Assert.Equal(0.4, p[^1].X, 6);
        Assert.Equal(0.4, p[^1].Y, 6);
        Assert.Equal(2, PptxReader.ParsePath("").Count);
    }
}
