using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

public class LooksTests
{
    private static readonly ScreenInfo Main = new("main", "Main Audience Screen", ScreenKind.Audience, 0, true, 0);
    private static readonly ScreenInfo Stream = new("stream", "Stream", ScreenKind.Broadcast, 0, true, 1);

    private static (LiveState live, string lyrics) Setup()
    {
        var live = new LiveState();
        live.SetScreens([Main, Stream]);
        var l = live.RegisterSource("pc1", "TERMINAL-01", SectionKind.Lyrics, "Esther").Key;
        live.Pin(l, "main");
        live.Pin(l, "stream");
        live.SetContent(l, new SlideContent("Amazing grace"));
        return (live, l);
    }

    private static readonly PropInfo Logo = new("p1", "Logo", "logo.png", PropPlace.TopRight, 15);

    [Fact]
    public void A_look_hides_layers_on_one_screen_only_and_sets_the_text_look()
    {
        var (live, _) = Setup();
        live.SetLook(new Look("worship", "Worship", [new LookScreen("stream", [Layer.Lyrics], TextLook.Full)]));
        Assert.Single(live.Frame("main").Items);
        Assert.Empty(live.Frame("stream").Items);
        Assert.Equal(TextLook.Full, live.Frame("stream").Text);
        Assert.Equal(TextLook.Normal, live.Frame("main").Text);
        Assert.Equal("worship", live.Snapshot([]).Look);

        live.SetLook(null); // back to Normal: the lyrics come back on the stream
        Assert.Single(live.Frame("stream").Items);
        Assert.Null(live.Snapshot([]).Look);
    }

    [Fact]
    public void Props_and_messages_have_their_own_clears_and_clear_all_takes_everything()
    {
        var (live, _) = Setup();
        live.SetProp("main", Logo, true);
        live.SetMessage("main", new MessageShow("m1", "Parent of child 12", MessagePlace.Bottom, null, 1));
        Assert.Single(live.Frame("main").Props!);
        Assert.NotNull(live.Frame("main").Message);

        live.ClearProps("main");
        Assert.Null(live.Frame("main").Props);
        Assert.NotNull(live.Frame("main").Message);
        Assert.Single(live.Frame("main").Items);

        live.SetProp("main", Logo, true);
        live.ClearAll("main");
        Assert.Null(live.Frame("main").Props);
        Assert.Null(live.Frame("main").Message);
        Assert.Empty(live.Frame("main").Items);
    }

    [Fact]
    public void A_look_can_hide_props_and_messages()
    {
        var (live, _) = Setup();
        live.SetProp("stream", Logo, true);
        live.SetMessage("stream", new MessageShow("m1", "Hello", MessagePlace.Top, null, 1));
        live.SetLook(new Look("clean", "Clean stream", [new LookScreen("stream", [Layer.Props, Layer.Messages])]));
        Assert.Null(live.Frame("stream").Props);
        Assert.Null(live.Frame("stream").Message);
        Assert.NotNull(live.FullFrame("stream").Props);
    }

    [Fact]
    public void Editing_or_deleting_a_prop_in_the_library_updates_the_screens()
    {
        var (live, _) = Setup();
        live.SetProp("main", Logo, true);
        live.UpdateProps([Logo with { Place = PropPlace.BottomLeft }]);
        Assert.Equal(PropPlace.BottomLeft, live.Frame("main").Props![0].Place);
        live.UpdateProps([]);
        Assert.Null(live.Frame("main").Props);
    }

    [Fact]
    public void A_message_with_a_time_limit_hides_by_itself()
    {
        var (live, _) = Setup();
        var now = DateTime.UtcNow;
        live.SetMessage("main", new MessageShow("m1", "Back in {left}", MessagePlace.Bottom, now.AddMinutes(2), 1));
        live.Tick(now.AddMinutes(1));
        Assert.NotNull(live.Frame("main").Message);
        live.Tick(now.AddMinutes(2).AddSeconds(1));
        Assert.Null(live.Frame("main").Message);
    }

    [Fact]
    public void Message_templates_fill_their_blanks_and_keep_clock_and_left_running()
    {
        var t = new MessageTemplate("m1", "Nursery", "Parent of child {Number}, please come to {Room}. ({clock}, {left})", 5);
        Assert.Equal(["Number", "Room"], t.Fields);
        var now = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
        var show = t.Show(new Dictionary<string, string> { ["number"] = "12", ["Room"] = "the nursery" }, now, 7);
        Assert.Equal("Parent of child 12, please come to the nursery. ({clock}, {left})", show.Text);
        Assert.Equal(now.AddMinutes(5), show.UntilUtc);
        Assert.True(show.Ticks);
        Assert.EndsWith("4:30)", show.TextAt(now.AddSeconds(30)));
    }

    [Fact]
    public void Looks_props_and_the_message_survive_a_restart()
    {
        var (live, _) = Setup();
        var look = new Look("sermon", "Sermon", [new LookScreen("stream", [Layer.Lyrics])]);
        live.SetLook(look);
        live.SetProp("main", Logo, true);
        live.SetMessage("main", new MessageShow("m1", "Welcome", MessagePlace.Bottom, null, 1));
        var saved = live.Export();

        var back = new LiveState();
        back.SetScreens([Main, Stream]);
        back.Import(System.Text.Json.JsonSerializer.Deserialize<LiveState.Saved>(System.Text.Json.JsonSerializer.Serialize(saved, Wire.Options), Wire.Options)!);
        Assert.Equal("sermon", back.Look.Id);
        Assert.Single(back.Frame("main").Props!);
        Assert.Equal("Welcome", back.Frame("main").Message!.Text);
    }

    [Fact]
    public void New_messages_round_trip_on_the_wire()
    {
        Message[] all =
        [
            new PropCommand("main", "p1", true),
            new AudienceMessage("main", new MessageShow("m1", "Hi", MessagePlace.Top, null, 3)),
            new SaveProps([Logo]),
            new SaveMessages([new MessageTemplate("m1", "Nursery", "Child {Number}")]),
            new SaveLooks([new Look("l1", "Worship", [new LookScreen("stream", [Layer.Lyrics], TextLook.LowerThird)])]),
            new SetLook("l1"),
            new ScreenCommand("main", ScreenAction.ClearProps),
        ];
        foreach (var m in all)
        {
            var back = Wire.Deserialize(Wire.Serialize(m));
            Assert.NotNull(back);
            Assert.Equal(m.GetType(), back!.GetType());
        }
    }
}
