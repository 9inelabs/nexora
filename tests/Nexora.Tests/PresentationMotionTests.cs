using System.Diagnostics;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

/// <summary>Presentations motion: transitions, Morph, animations and stepping through them.</summary>
public class PresentationMotionTests
{
    static PresentationMotionTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static SlideObject Text(string id, string name, double x = 0.1, double y = 0.1) =>
        new(id, SlideObjectKind.Text, name, x, y, 0.4, 0.2, Text: "Words " + id);

    private static DeckSlide Animated() => new("s", [Text("a", "title"), Text("b", "point 1"), Text("c", "point 2"), Text("d", "logo")],
        Builds:
        [
            new SlideBuild("d", BuildType.Entrance, BuildEffect.Fade, BuildStart.WithPrevious, Ms: 400), // plays by itself
            new SlideBuild("b", BuildType.Entrance, BuildEffect.Rise),                                    // click 1
            new SlideBuild("a", BuildType.Emphasis, BuildEffect.Pulse, BuildStart.WithPrevious, DelayMs: 100),
            new SlideBuild("c", BuildType.Entrance, BuildEffect.FlyIn, BuildStart.OnClick, Ms: 500),     // click 2
            new SlideBuild("b", BuildType.Exit, BuildEffect.FadeOut, BuildStart.AfterPrevious, DelayMs: 200, Ms: 300),
            new SlideBuild("gone", BuildType.Entrance, BuildEffect.Fade),                                 // object deleted: skipped
        ]);

    [Fact]
    public void Builds_are_placed_on_clicks_with_and_after_the_one_before()
    {
        var plan = SlideMotion.Plan(Animated());
        Assert.Equal(5, plan.Count);
        Assert.Equal([0, 1, 1, 2, 2], plan.Select(p => p.Step));
        Assert.Equal((0.0, 400.0), (plan[0].StartMs, plan[0].EndMs));
        Assert.Equal(100.0, plan[2].StartMs);
        Assert.Equal((700.0, 1000.0), (plan[4].StartMs, plan[4].EndMs)); // after "fly in" ends at 500, plus 200
        Assert.Equal(2, SlideMotion.Steps(Animated()));
        Assert.Equal(1000.0, SlideMotion.StepLength(Animated(), 2));
        Assert.Equal(0, SlideMotion.Steps(new DeckSlide("e", [Text("a", "x")])));
    }

    [Fact]
    public void Objects_that_come_in_later_are_not_there_yet_and_exits_leave()
    {
        var s = Animated();
        var start = SlideMotion.Poses(s, 0, 0);
        Assert.True(start["b"].Gone);       // comes in on click 1
        Assert.True(start["c"].Gone);       // comes in on click 2
        Assert.True(start["d"].Gone);       // its fade has only just begun
        Assert.False(start["a"].Gone);      // never animated in: always there
        var settled = SlideMotion.Poses(s, 0, 1e9);
        Assert.Equal(1, settled["d"].Opacity, 3);
        Assert.True(settled["b"].Gone);

        var half = SlideMotion.Poses(s, 1, 300);
        Assert.InRange(half["b"].Opacity, 0.5, 0.99);
        Assert.True(half["b"].Dy > 0);      // rising into place
        Assert.True(half["a"].Scale > 1);   // pulsing
        Assert.True(half["c"].Gone);

        var end = SlideMotion.Poses(s, 2, 1e9);
        Assert.True(end["b"].Gone);         // faded out after click 2
        Assert.Equal(Pose.Still, end["c"]);
        Assert.Equal(1, end["a"].Scale, 6); // a pulse goes back to its size
    }

    [Fact]
    public void Fly_in_starts_off_the_slide_on_the_side_it_comes_from()
    {
        var o = Text("a", "x", 0.3, 0.3);
        var b = new SlideBuild("a", BuildType.Entrance, BuildEffect.FlyIn, Direction: MotionDirection.Left);
        var p = SlideMotion.Effect(b, o, 0);
        Assert.True(o.X + o.W + p.Dx < 0);
        var r = SlideMotion.Effect(b with { Direction = MotionDirection.Down }, o, 0);
        Assert.True(o.Y + r.Dy > 1);
        Assert.Equal(Pose.Still, SlideMotion.Effect(b, o, 1));
    }

    [Fact]
    public void Motion_paths_can_curve_and_be_dragged_to_a_new_end()
    {
        var arc = SlideMotion.ArcPath(0.4, 0);
        Assert.Equal(17, arc.Count);
        Assert.Equal(0.4, arc[^1].X, 6);
        Assert.True(arc[8].Y < 0); // bows out to the left of the way it goes (up the slide)
        var moved = SlideMotion.EndAt(arc, 0, 0.2);
        Assert.Equal(0, moved[^1].X, 6);
        Assert.Equal(0.2, moved[^1].Y, 6);
        Assert.Equal(0.1, SlideMotion.Along(SlideMotion.LinePath(0.2, 0), 0.5).X, 6);
        var b = new SlideBuild("a", BuildType.Path, BuildEffect.Fade).Clamped();
        Assert.Equal(BuildEffect.Travel, b.Effect);
        Assert.Equal(2, b.Path!.Count);
        var end = SlideMotion.Effect(b, Text("a", "x"), 1);
        Assert.Equal((0.2, 0.0), (Math.Round(end.Dx, 6), Math.Round(end.Dy, 6)));
    }

    [Fact]
    public void Morph_pairs_objects_by_name_and_glides_between_them()
    {
        var from = new DeckSlide("1", [Text("a", "Title", 0.1, 0.1) with { Rotation = 350, Colour = "#000000", FontSize = 40 }, Text("b", "only here")]);
        var to = new DeckSlide("2", [Text("x", "title", 0.5, 0.6) with { Rotation = 10, Colour = "#FFFFFF", FontSize = 80, Text = "New" }, Text("y", "new one")]);
        var pairs = SlideMotion.Matches(from, to);
        Assert.Single(pairs);
        Assert.Equal(("a", "x"), (pairs[0].From.Id, pairs[0].To.Id));
        var mid = SlideMotion.Between(pairs[0].From, pairs[0].To, 0.5);
        Assert.Equal(0.3, mid.X, 6);
        Assert.Equal(0.35, mid.Y, 6);
        Assert.Equal(360, mid.Rotation, 6); // the short way round, through 0
        Assert.Equal(60, mid.FontSize, 6);
        Assert.Equal("#FF808080", mid.Colour);
        Assert.Equal("New", mid.Text);
        Assert.Equal("Words a", SlideMotion.Between(pairs[0].From, pairs[0].To, 0.2).Text);
        Assert.Equal("#FF00FF00", SlideMotion.MixColour("#00FF00", "#00FF00", 0.3));
        Assert.Equal("red", SlideMotion.MixColour("#000000", "red", 0.7));
    }

    [Fact]
    public void Transitions_and_builds_are_kept_sensible()
    {
        Assert.Equal(0, new SlideTransition(SlideTransitionKind.Cut, 900).Clamped().Ms);
        Assert.Equal(5000, new SlideTransition(SlideTransitionKind.Morph, 99999).Clamped().Ms);
        Assert.Equal(100, new SlideTransition(SlideTransitionKind.Fade, 1).Clamped().Ms);
        var bad = new SlideBuild("a", BuildType.Exit, BuildEffect.Rise, DelayMs: -5, Ms: 0).Clamped();
        Assert.Equal((BuildEffect.FadeOut, 0, 50), (bad.Effect, bad.DelayMs, bad.Ms));
        var slide = new DeckSlide("s", [], Builds: Enumerable.Range(0, 300).Select(i => new SlideBuild("a", BuildType.Entrance, BuildEffect.Fade)).ToList()).Clamped();
        Assert.Equal(DeckSlide.MaxBuilds, slide.Builds!.Count);
        Assert.Equal(SlideTransition.Default, new DeckSlide("s", []).Arrival);
    }

    [Fact]
    public void Slides_with_motion_survive_the_trip_as_json()
    {
        var s = Animated() with { Transition = new SlideTransition(SlideTransitionKind.Push, 800, MotionDirection.Up) };
        var deck = new Deck("deck-1", "Motion", [s]);
        var back = (SaveDeck)Wire.Deserialize(Wire.Serialize(new SaveDeck(deck)))!;
        var slide = back.Deck.Slides[0];
        Assert.Equal(SlideTransitionKind.Push, slide.Arrival.Kind);
        Assert.Equal(MotionDirection.Up, slide.Arrival.Direction);
        Assert.Equal(6, slide.Builds!.Count);
        Assert.Equal(BuildStart.AfterPrevious, slide.Builds[4].Start);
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

    [Fact]
    public async Task The_Live_Output_PC_stamps_the_time_so_every_screen_animates_together()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        var admin = f.Client("live");
        await WaitFor(() => admin.Status == ConnectionStatus.Connected);
        Assert.True((await admin.LoginAsync(f.Admin.Id, "1111")).Ok);
        await admin.OpenSectionsAsync([SectionKind.Presentations]);
        var slide = Animated();
        var show = new PresentationShow("deck-1", "Motion", 1920, 1080, slide, 0, 1, Step: 9, Steps: 99,
            StartUtc: new DateTime(2001, 1, 1), Before: new DeckSlide("old", [Text("z", "title")]), FromStep: 5);
        var before = DateTime.UtcNow;
        await admin.SendContentAsync(SectionKind.Presentations, new SlideContent("t", "Motion", "Slide 1", Presentation: show));
        await WaitFor(() => admin.Snapshot.Sources.Any(s => s.Current?.Presentation is not null));
        var got = admin.Snapshot.Sources.First(s => s.Current?.Presentation is not null).Current!.Presentation!;
        Assert.True(got.StartUtc >= before.AddSeconds(-1));
        Assert.Equal((2, 2), (got.Step, got.Steps)); // kept to the clicks the slide really has
        Assert.Equal(-1, got.FromStep);
        Assert.Equal("old", got.Before!.Id);
        await admin.DisposeAsync();
    }
}
