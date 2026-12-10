using System.Diagnostics;
using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

/// <summary>Multi-view layouts: two or more terminals on one screen, each in its own box.</summary>
public class LayoutTests
{
    static LayoutTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static readonly ScreenInfo Main = new("main", "Main Audience Screen", ScreenKind.Audience, 0, true, 0);
    private static readonly ScreenInfo Stage = new("stage", "Stage Monitor", ScreenKind.Stage, 0, false, 1);
    private static readonly ScreenInfo Stream = new("stream", "Broadcast", ScreenKind.Broadcast, 0, true, 2);

    private static readonly LayoutInfo Side = LayoutInfo.Find("side")!;

    private static (LiveState live, string camera, string scripture, string lyrics) Setup()
    {
        var live = new LiveState();
        live.SetScreens([Main, Stage, Stream]);
        var cam = live.RegisterSource("sw", "SWITCHER", SectionKind.Camera, "Paul").Key;
        var s = live.RegisterSource("pc1", "TERMINAL-01", SectionKind.Scripture, "Daniel").Key;
        var l = live.RegisterSource("pc2", "TERMINAL-02", SectionKind.Lyrics, "Esther").Key;
        live.SetContent(cam, new SlideContent("Camera 1", Camera: new CameraFeed("Camera 1", CameraSourceKind.Ndi, "CAM1")));
        live.Pin(cam, "main");
        return (live, cam, s, l);
    }

    private static ScreenLayout SideBySide(string? a, string? b, int ms = 550) => new(Side, [new("a", a), new("b", b)], ms);

    [Fact]
    public void Every_built_in_layout_is_sound()
    {
        foreach (var l in LayoutInfo.BuiltIn)
        {
            Assert.InRange(l.Boxes.Count, 2, LayoutInfo.MaxBoxes);
            Assert.Equal(l.Boxes.Count, l.Boxes.Select(b => b.Id).Distinct().Count());
            foreach (var b in l.Boxes)
            {
                Assert.InRange(b.X + b.W, 0.05, 1.0001);
                Assert.InRange(b.Y + b.H, 0.05, 1.0001);
            }
        }
        Assert.Equal(LayoutInfo.BuiltIn.Count + 1, LayoutInfo.BuiltIn.Select(l => l.Id).Append(LayoutInfo.FullId).Distinct().Count());
    }

    [Fact]
    public void Gaps_are_the_same_between_boxes_and_round_the_edge()
    {
        var (ax, _, aw, _) = LayoutInfo.Place(Side.Boxes[0], 24, 1920, 1080);
        var (bx, by, bw, bh) = LayoutInfo.Place(Side.Boxes[1], 24, 1920, 1080);
        Assert.Equal(24, ax, 3);
        Assert.Equal(24, by, 3);
        Assert.Equal(24, bx - (ax + aw), 3);
        Assert.Equal(1920 - 24, bx + bw, 3);
        Assert.Equal(1080 - 24, by + bh, 3);
        // No gap: exactly the fractions.
        Assert.Equal((960.0, 0.0, 960.0, 1080.0), LayoutInfo.Place(Side.Boxes[1], 0, 1920, 1080));
    }

    [Fact]
    public void Side_by_side_stacks_on_a_square_wall()
    {
        var square = Side.BoxesFor(1.0);
        Assert.Equal((0.0, 0.0, 1.0, 0.5), (square[0].X, square[0].Y, square[0].W, square[0].H));
        Assert.Equal((0.0, 0.5, 1.0, 0.5), (square[1].X, square[1].Y, square[1].W, square[1].H));
        Assert.Same(Side.Boxes, Side.BoxesFor(16 / 9.0));
        // Picture in picture stays as it is.
        var pip = LayoutInfo.Find("pip")!;
        Assert.Same(pip.Boxes, pip.BoxesFor(1.0));
    }

    [Fact]
    public void Each_box_follows_its_terminal_live()
    {
        var (live, cam, s, _) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        live.SetLayout("main", SideBySide(cam, s));
        var layout = live.Frame("main").Layout!;
        Assert.Equal("Camera 1", layout.Slots[0].Item!.Content.Text);
        Assert.Equal(Layer.Scripture, layout.Slots[1].Item!.Layer);

        // The Scripture operator moves on: the box changes, the layout stays. Scripture was never pinned here.
        live.SetContent(s, new SlideContent("John 3:17"));
        layout = live.Frame("main").Layout!;
        Assert.Equal("John 3:17", layout.Slots[1].Item!.Content.Text);
        Assert.DoesNotContain(live.Frame("main").Items, i => i.SourceKey == s);
    }

    [Fact]
    public void Not_on_the_stage_monitor_but_on_broadcast()
    {
        var (live, cam, s, _) = Setup();
        live.SetLayout("stage", SideBySide(cam, s));
        Assert.Null(live.Frame("stage").Layout);
        live.SetLayout("stream", SideBySide(cam, s));
        Assert.NotNull(live.Frame("stream").Layout);
        Assert.Null(live.Frame("main").Layout);
    }

    [Fact]
    public void Putting_a_layout_up_is_a_send_and_full_screen_takes_it_down()
    {
        var (live, cam, s, _) = Setup();
        live.SetBreaker("main", new BreakerShow(new BreakerInfo("b", "Intro", "Intro.mov"), new MediaInfo("Intro.mov", "Intro", MediaKind.Video, 8, 1920, 1080, "h264", null, null), DateTime.UtcNow, 1));
        var cut = live.Frame("main").Cut;
        live.SetLayout("main", SideBySide(cam, s));
        Assert.Null(live.Frame("main").Breaker);
        Assert.True(live.Frame("main").Cut > cut);

        // A new speed alone is not a send.
        cut = live.Frame("main").Cut;
        live.SetLayout("main", SideBySide(cam, s, 900));
        Assert.Equal(cut, live.Frame("main").Cut);
        Assert.Equal(900, live.Frame("main").Layout!.TransitionMs);

        live.SetLayout("main", new ScreenLayout(LayoutInfo.Full, [new("a", cam)]));
        Assert.Null(live.Frame("main").Layout);
    }

    [Fact]
    public void Sending_a_terminal_that_is_not_in_the_layout_takes_the_layout_down()
    {
        var (live, cam, s, l) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        live.SetContent(l, new SlideContent("Amazing grace"));
        live.SetLayout("main", SideBySide(cam, s));

        // Pinning one of the boxes' terminals keeps the layout.
        live.Pin(s, "main");
        Assert.NotNull(live.Frame("main").Layout);

        // Taking the lyrics (not in a box) shows the lyrics: the layout comes down.
        live.Take(l, "main");
        Assert.Null(live.Frame("main").Layout);
        Assert.Contains(live.Frame("main").Items, i => i.SourceKey == l);
    }

    [Fact]
    public void Logo_and_black_cover_the_layout_and_it_comes_back_clear_all_ends_it()
    {
        var (live, cam, s, _) = Setup();
        live.SetLayout("main", SideBySide(cam, s));
        live.ToggleMaster("main", MasterMode.Black);
        Assert.NotNull(live.Frame("main").Layout);
        live.ToggleMaster("main", MasterMode.Black);
        Assert.NotNull(live.Frame("main").Layout);
        live.ClearAll("main");
        Assert.Null(live.Frame("main").Layout);
    }

    [Fact]
    public void A_look_that_hides_a_layer_empties_its_box()
    {
        var (live, cam, s, _) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        live.SetLayout("main", SideBySide(cam, s));
        live.SetLook(new Look("cam", "Cameras only", [new LookScreen("main", [Layer.Scripture])]));
        Assert.Null(live.Frame("main").Layout!.Slots[1].Item);
        Assert.NotNull(live.FullFrame("main").Layout!.Slots[1].Item);
    }

    [Fact]
    public void A_layout_survives_a_restart_and_crosses_the_wire()
    {
        var (live, cam, s, _) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        live.SetLayout("stream", SideBySide(cam, s, 700));
        var json = System.Text.Json.JsonSerializer.Serialize(live.Export(), Wire.Options);
        var back = new LiveState();
        back.SetScreens([Main, Stage, Stream]);
        back.Import(System.Text.Json.JsonSerializer.Deserialize<LiveState.Saved>(json, Wire.Options)!);
        var layout = back.Frame("stream").Layout!;
        Assert.Equal("side", layout.Layout.Id);
        Assert.Equal(700, layout.TransitionMs);
        Assert.Equal("John 3:16", layout.Slots[1].Item!.Content.Text);

        var m = (LayoutCommand)Wire.Deserialize(Wire.Serialize(new LayoutCommand("main", SideBySide(cam, s))))!;
        Assert.Equal(s, m.Layout!.SourceOf("b"));
    }

    [Fact]
    public void Clamping_fills_missing_boxes_and_drops_unknown_ones()
    {
        var layout = new ScreenLayout(LayoutInfo.Find("three")!, [new("c", "x"), new("zz", "y")], 99_999).Clamped();
        Assert.Equal(["a", "b", "c"], layout.Slots.Select(x => x.BoxId));
        Assert.Equal("x", layout.SourceOf("c"));
        Assert.Null(layout.SourceOf("a"));
        Assert.Equal(3000, layout.TransitionMs);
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
    public async Task The_operator_puts_a_layout_up_and_only_live_output_may()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");
        await admin.SendAsync(new CameraCommand(new CameraFeed("Camera 1", CameraSourceKind.Ndi, "CAM1")));
        await WaitFor(() => admin.Snapshot.Sources.Any(x => x.Section == SectionKind.Camera));
        var cam = admin.Snapshot.Sources.First(x => x.Section == SectionKind.Camera).Key;
        var main = admin.Snapshot.Screens.First(x => x.Kind == ScreenKind.Audience).Id;

        await mary.SendAsync(new LayoutCommand(main, SideBySide(cam, null)));
        await Task.Delay(200);
        Assert.Null(admin.Snapshot.FrameFor(main)?.Layout);

        // An unknown terminal and the same terminal twice are left empty.
        await admin.SendAsync(new LayoutCommand(main, new ScreenLayout(LayoutInfo.Find("three")!, [new("a", cam), new("b", cam), new("c", "nope")])));
        await WaitFor(() => admin.Snapshot.FrameFor(main)?.Layout is not null);
        var layout = admin.Snapshot.FrameFor(main)!.Layout!;
        Assert.Equal([cam, null, null], layout.Slots.Select(x => x.SourceKey));
        Assert.Equal("Camera 1", layout.Slots[0].Item!.Content.Text);

        await admin.SendAsync(new LayoutCommand(main, null));
        await WaitFor(() => admin.Snapshot.FrameFor(main)?.Layout is null);
    }

    [Fact]
    public void Boxes_snap_to_edges_and_each_other()
    {
        var other = new LayoutBox("a", 0, 0, 0.5, 1);
        // Dragged close to the other box's right edge: it lines up.
        var moved = LayoutBox.Snap(new LayoutBox("b", 0.508, 0.003, 0.4, 0.4), [other], resize: false);
        Assert.Equal(0.5, moved.X, 6);
        Assert.Equal(0, moved.Y, 6);
        // Resized to near the right edge of the screen: it reaches it.
        var sized = LayoutBox.Snap(new LayoutBox("b", 0.5, 0, 0.493, 0.5), [other], resize: true);
        Assert.Equal(1, sized.X + sized.W, 6);
        // Far from any line: 1 % steps.
        var free = LayoutBox.Snap(new LayoutBox("b", 0.2234, 0.3366, 0.2, 0.2), [], resize: false);
        Assert.Equal((0.22, 0.34), (Math.Round(free.X, 6), Math.Round(free.Y, 6)));
    }

    [Fact]
    public void Editing_a_church_layout_moves_the_screens_showing_it_without_a_send()
    {
        var (live, cam, s, _) = Setup();
        var mine = new LayoutInfo("lay-1", "Sermon", [new("a", 0, 0, 0.7, 1), new("b", 0.7, 0, 0.3, 1)], Turns: false);
        live.SetLayout("main", new ScreenLayout(mine, [new("a", cam, null, BoxFit.Whole), new("b", s)]));
        var cut = live.Frame("main").Cut;
        live.UpdateLayouts([mine with { Boxes = [new("a", 0, 0, 0.6, 1), new("b", 0.6, 0, 0.4, 1)], Border = 4 }]);
        var layout = live.Frame("main").Layout!;
        Assert.Equal(0.6, layout.Layout.Boxes[0].W);
        Assert.Equal(4, layout.Layout.Border);
        Assert.Equal(BoxFit.Whole, layout.Slots[0].Fit);
        Assert.Equal(cut, live.Frame("main").Cut);
    }

    [Fact]
    public void Changing_how_a_camera_sits_is_a_change()
    {
        var (live, cam, s, _) = Setup();
        live.SetLayout("main", SideBySide(cam, s));
        var whole = SideBySide(cam, s) with { Slots = [new("a", cam, null, BoxFit.Whole), new("b", s)] };
        Assert.False(ScreenLayout.Same(live.LayoutOn("main"), whole));
        live.SetLayout("main", whole);
        Assert.Equal(BoxFit.Whole, live.Frame("main").Layout!.Slots[0].Fit);
    }

    [Fact]
    public async Task The_church_saves_its_own_layouts()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        var drawn = new LayoutInfo("", "  Sermon with notes  ", [new("x", 0, 0, 0.7, 1), new("y", 0.7, 0, 0.3, 1)], 30, 12, "#000000", Turns: true, Border: 3, BorderColour: "nope", Enter: LayoutEnter.Scale);
        await admin.SendAsync(new SaveLayouts([drawn, drawn with { Id = "side", Boxes = [] }]));
        await WaitFor(() => admin.Library?.Layouts is { Count: 1 });
        var saved = admin.Library!.Layouts![0];
        Assert.StartsWith("lay-", saved.Id);
        Assert.True(saved.IsCustom);
        Assert.Equal("Sermon with notes", saved.Name);
        Assert.Equal(["a", "b"], saved.Boxes.Select(b => b.Id));
        Assert.False(saved.Turns);
        Assert.Equal(LayoutInfo.DefaultBorderColour, saved.BorderColour);
        Assert.Equal(LayoutEnter.Scale, saved.Enter);
        Assert.Same(saved, LayoutInfo.Find(saved.Id, admin.Library.Layouts));
    }
}
