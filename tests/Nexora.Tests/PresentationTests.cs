using System.Diagnostics;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

/// <summary>Presentations: decks, slides, objects, lining things up, saving and presenting.</summary>
public class PresentationTests
{
    static PresentationTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static SlideObject Box(string id, double x, double y, double w, double h) => new(id, SlideObjectKind.Shape, id, x, y, w, h);

    [Fact]
    public void A_new_deck_takes_the_screen_shape_with_the_short_side_1080()
    {
        var wide = Deck.New("Week 3", DeckTheme.Default, 3840, 2160);
        Assert.Equal((1920.0, 1080.0), (wide.Width, wide.Height));
        var square = Deck.New("LED", DeckTheme.Default, 1536, 1536);
        Assert.Equal((1080.0, 1080.0), (square.Width, square.Height));
        var tall = Deck.New("Tall", DeckTheme.Default, 1080, 1920);
        Assert.Equal((1080.0, 1920.0), (tall.Width, tall.Height));
        Assert.Equal((1920.0, 1080.0), Deck.Size(double.NaN, 0));
        Assert.Single(wide.Slides);
        Assert.Equal("Week 3", wide.Slides[0].Title);
        Assert.StartsWith("deck-", wide.Id);
    }

    [Fact]
    public void Every_template_makes_a_slide_in_the_deck_colours()
    {
        var theme = DeckTheme.BuiltIn[2].Theme;
        foreach (var name in DeckTemplates.Names)
        {
            var s = DeckTemplates.Make(name, theme, 1920, 1080);
            Assert.Equal(s.Objects.Count, s.Objects.Select(o => o.Id).Distinct().Count());
            Assert.All(s.Objects.Where(o => o.Kind == SlideObjectKind.Text), o => Assert.Contains(o.Colour, new[] { theme.Text, theme.Accent }));
            Assert.All(s.Objects, o => Assert.Equal(o, o.Clamped() with { Rows = o.Rows }));
        }
        Assert.Empty(DeckTemplates.Make("Blank", theme, 1920, 1080).Objects);
    }

    [Fact]
    public void Objects_are_kept_sensible()
    {
        var o = new SlideObject("a", SlideObjectKind.Text, new string('n', 90), 9, -9, 0, double.NaN, Rotation: 725, Opacity: 3,
            Text: new string('x', 5000), FontSize: 2000, Align: "sideways", VAlign: "under", Rows: Enumerable.Repeat((IReadOnlyList<string>)Enumerable.Repeat("c", 20).ToList(), 50).ToList()).Clamped();
        Assert.Equal(60, o.Name.Length);
        Assert.Equal(4000, o.Text.Length);
        Assert.Equal(600, o.FontSize);
        Assert.Equal("left", o.Align);
        Assert.Equal("top", o.VAlign);
        Assert.Equal(1, o.Opacity);
        Assert.Equal(5, o.Rotation);
        Assert.Equal(SlideObject.MinSize, o.W);
        Assert.True(o.X < 1);
        Assert.True(o.Y > -o.H);
        Assert.Equal(30, o.Rows!.Count);
        Assert.Equal(12, o.Rows[0].Count);
        // A line may be flat.
        Assert.Equal(0, new SlideObject("l", SlideObjectKind.Line, "l", 0.1, 0.5, 0.5, 0).Clamped().H);
    }

    [Fact]
    public void Hidden_slides_are_skipped_and_sections_carry_on()
    {
        var t = DeckTheme.Default;
        var slides = new[]
        {
            DeckTemplates.Make("Title", t, 1920, 1080) with { Section = "Welcome" },
            DeckTemplates.Make("Blank", t, 1920, 1080),
            DeckTemplates.Make("Blank", t, 1920, 1080) with { Hidden = true },
            DeckTemplates.Make("Blank", t, 1920, 1080) with { Section = "Sermon" },
        };
        var deck = new Deck("deck-1", "Week 3", slides);
        Assert.Equal(1, deck.NextShown(0));
        Assert.Equal(3, deck.NextShown(1));
        Assert.Equal(-1, deck.NextShown(3));
        Assert.Equal(1, deck.NextShown(3, -1));
        Assert.Equal(0, deck.NextShown(-1));
        Assert.Equal(["Welcome", "Welcome", "Welcome", "Sermon"], deck.SectionsOfSlides());
    }

    [Fact]
    public void A_dragged_object_snaps_to_the_centre_and_to_other_objects()
    {
        // Its centre is a hair off the slide's centre: it lines up and the guide shows.
        var (moved, guides) = SlideSnap.Snap(Box("a", 0.396, 0.2, 0.2, 0.1), [], false);
        Assert.Equal(0.4, moved.X, 6);
        Assert.Contains(guides, g => g.Vertical && Math.Abs(g.At - 0.5) < 1e-9);

        // Its left edge meets another object's right edge.
        var other = Box("b", 0.1, 0.1, 0.2, 0.2);
        var (next, g2) = SlideSnap.Snap(Box("a", 0.305, 0.65, 0.1, 0.1), [other], false);
        Assert.Equal(0.3, next.X, 6);
        Assert.Equal(0.65, next.Y, 6); // nothing near on the other axis: left alone
        Assert.Single(g2);

        // Far from everything: left exactly where it was dropped.
        var (free, none) = SlideSnap.Snap(Box("a", 0.137, 0.233, 0.05, 0.05), [], false);
        Assert.Equal((0.137, 0.233), (free.X, free.Y));
        Assert.Empty(none);

        // Sizing: the right edge reaches the slide's edge.
        var (sized, _) = SlideSnap.Snap(Box("a", 0.5, 0.5, 0.495, 0.2), [], true);
        Assert.Equal(1, sized.X + sized.W, 6);
    }

    [Fact]
    public void Objects_line_up_and_spread_evenly()
    {
        var a = Box("a", 0.1, 0.1, 0.1, 0.1);
        var b = Box("b", 0.4, 0.3, 0.2, 0.1);
        var c = Box("c", 0.8, 0.2, 0.1, 0.3);
        var left = SlideSnap.Align([a, b, c], SlideSnap.AlignTo.Left);
        Assert.All(left, o => Assert.Equal(0.1, o.X, 6));
        var bottom = SlideSnap.Align([a, b, c], SlideSnap.AlignTo.Bottom);
        Assert.All(bottom, o => Assert.Equal(0.5, o.Y + o.H, 6));
        // One object lines up with the slide.
        Assert.Equal(0.45, SlideSnap.Align([a], SlideSnap.AlignTo.Centre)[0].X, 6);
        var spread = SlideSnap.Distribute([c, a, b], true);
        var byId = spread.ToDictionary(o => o.Id);
        var gap1 = byId["b"].X - (byId["a"].X + byId["a"].W);
        var gap2 = byId["c"].X - (byId["b"].X + byId["b"].W);
        Assert.Equal(gap1, gap2, 6);
        Assert.Equal(0.1, byId["a"].X, 6);
        Assert.Equal(0.8, byId["c"].X, 6);
        Assert.Equal(["c", "a", "b"], spread.Select(o => o.Id)); // the order given is kept
    }

    [Fact]
    public void The_slide_title_is_its_biggest_words()
    {
        var s = new DeckSlide("s", [
            new("a", SlideObjectKind.Text, "small", 0, 0, 1, 0.1, Text: "WEEK 3", FontSize: 30),
            new("b", SlideObjectKind.Text, "big", 0, 0.2, 1, 0.3, Text: "Nothing can separate us\nfrom His love", FontSize: 96),
            new("c", SlideObjectKind.Text, "hidden", 0, 0.2, 1, 0.3, Text: "Secret", FontSize: 200, Hidden: true),
        ]);
        Assert.Equal("Nothing can separate us", s.Title);
        Assert.Equal("Slide", new DeckSlide("e", []).Title);
    }

    private static async Task WaitFor(Func<bool> condition, int ms = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("Condition not met in time");
            await Task.Delay(10);
        }
    }

    private static async Task<NexoraClient> SignedIn(ServerFixture f, string pc, UserInfo user, string pin)
    {
        var c = f.Client(pc);
        await WaitFor(() => c.Status == ConnectionStatus.Connected);
        var r = await c.LoginAsync(user.Id, pin);
        Assert.True(r.Ok, r.Error);
        return c;
    }

    [Fact]
    public async Task Decks_are_saved_for_every_PC_and_only_by_people_allowed()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        await using var daniel = await SignedIn(f, "pc1", f.Daniel, "2222");

        var deck = Deck.New("  Grace That Holds  ", DeckTheme.Default) with { Id = "bad id" };
        await admin.SendAsync(new SaveDeck(deck));
        await WaitFor(() => daniel.Library?.Decks is { Count: 1 });
        var saved = daniel.Library!.Decks![0];
        Assert.StartsWith("deck-", saved.Id);
        Assert.Equal("Grace That Holds", saved.Title);
        Assert.Equal("Admin", saved.UpdatedBy);

        // A second save of the same deck replaces it and comes first.
        await admin.SendAsync(new SaveDeck(saved with { Title = "Week 3" }));
        await WaitFor(() => daniel.Library?.Decks is [{ Title: "Week 3" }]);

        // Daniel runs Scripture and Lyrics only: he cannot change or delete decks.
        await daniel.SendAsync(new DeleteDeck(saved.Id));
        await daniel.SendAsync(new SaveDeck(Deck.New("Mine", DeckTheme.Default)));
        await Task.Delay(300);
        Assert.Single(admin.Library!.Decks!);

        await admin.SendAsync(new DeleteDeck(saved.Id));
        await WaitFor(() => admin.Library?.Decks is { Count: 0 });
    }

    [Fact]
    public async Task A_slide_goes_to_the_screens_one_at_a_time_with_the_next_and_the_notes()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        await admin.OpenSectionsAsync([SectionKind.Presentations]);
        var deck = Deck.New("Week 3", DeckTheme.Default);
        var slide = deck.Slides[0] with { Notes = new string('n', 7000) };
        var show = new PresentationShow(deck.Id, deck.Title, 5000, 100, slide, 0, 2, deck.Look, DeckTemplates.Make("Section", deck.Look, 1920, 1080), slide.Notes);
        await admin.SendContentAsync(SectionKind.Presentations, new SlideContent(slide.Title, deck.Title, "Slide 1", Next: "Section title", Presentation: show));
        await WaitFor(() => admin.Snapshot.Sources.Any(s => s.Current?.Presentation is not null));
        var got = admin.Snapshot.Sources.First(s => s.Current?.Presentation is not null).Current!.Presentation!;
        Assert.Equal(6000, got.Notes.Length);
        Assert.Equal((4320.0, 1080.0), (got.Width, got.Height)); // kept to a sensible shape
        Assert.Equal("Section title", got.Next!.Title);
        Assert.Equal("1 of 2", got.Position);
    }
}
