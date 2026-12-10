using System.Diagnostics;
using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

/// <summary>Breakers: a video that covers a screen until the Live Output operator sends the next thing there.</summary>
public class BreakerTests
{
    static BreakerTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static readonly ScreenInfo Main = new("main", "Main Audience Screen", ScreenKind.Audience, 0, true, 0);
    private static readonly ScreenInfo Stage = new("stage", "Stage Monitor", ScreenKind.Stage, 0, false, 1);
    private static readonly ScreenInfo Stream = new("stream", "Broadcast", ScreenKind.Broadcast, 0, true, 2);

    private static readonly MediaInfo Intro = new("Intro.mov", "Intro", MediaKind.Video, 8, 1920, 1080, "prores", null, "Intro.thumb.jpg");
    private static readonly MediaInfo Swipe = Intro with { File = "Swipe.mov", Title = "Swipe", AlphaFile = "Swipe.alpha.mp4" };
    private static readonly BreakerInfo IntroBreaker = new("b1", "Sermon intro", "Intro.mov");
    private static readonly BreakerInfo SwipeBreaker = new("b2", "Swipe", "Swipe.mov");

    private static BreakerShow Show(BreakerInfo b, MediaInfo m, long id = 1) => new(b, m, DateTime.UtcNow, id);

    private static (LiveState live, string scripture, string lyrics) Setup()
    {
        var live = new LiveState();
        live.SetScreens([Main, Stage, Stream]);
        var s = live.RegisterSource("pc1", "TERMINAL-01", SectionKind.Scripture, "Daniel").Key;
        var l = live.RegisterSource("pc2", "TERMINAL-02", SectionKind.Lyrics, "Esther").Key;
        return (live, s, l);
    }

    [Fact]
    public void A_breaker_stays_up_while_terminals_change_and_comes_down_on_the_next_send()
    {
        var (live, s, l) = Setup();
        live.Pin(l, "main");
        live.SetContent(l, new SlideContent("Amazing grace"));
        live.SetBreaker("main", Show(IntroBreaker, Intro));
        Assert.Equal("Sermon intro", live.Frame("main").Breaker!.Breaker.Name);

        // The lyrics operator carries on: the words change underneath, the breaker stays.
        live.SetContent(l, new SlideContent("How sweet the sound"));
        Assert.NotNull(live.Frame("main").Breaker);
        Assert.Equal("How sweet the sound", live.Frame("main").Items.Single().Content.Text);

        // The Live Output operator sends Scripture: the breaker comes down.
        live.SetContent(s, new SlideContent("John 3:16"));
        live.Pin(s, "main");
        Assert.Null(live.Frame("main").Breaker);
    }

    [Fact]
    public void Take_logo_black_and_clear_all_are_sends_too()
    {
        var (live, s, _) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        foreach (Action send in new Action[]
                 {
                     () => live.Take(s, "main"),
                     () => live.ToggleMaster("main", MasterMode.Logo),
                     () => live.ClearAll("main"),
                 })
        {
            live.SetBreaker("main", Show(IntroBreaker, Intro, DateTime.UtcNow.Ticks));
            Assert.NotNull(live.Frame("main").Breaker);
            send();
            Assert.Null(live.Frame("main").Breaker);
        }
    }

    [Fact]
    public void A_breaker_covers_the_logo_and_works_screen_by_screen()
    {
        var (live, _, _) = Setup();
        live.ToggleMaster("main", MasterMode.Black);
        live.SetBreaker("main", Show(IntroBreaker, Intro));
        Assert.Equal(MasterMode.None, live.Frame("main").Master);
        Assert.Null(live.Frame("stream").Breaker);

        // Never on the Stage Monitor: the people on the platform need their words.
        live.SetBreaker("stage", Show(IntroBreaker, Intro));
        Assert.Null(live.Frame("stage").Breaker);
    }

    [Fact]
    public void Every_send_moves_the_cut_so_a_transition_plays()
    {
        var (live, s, _) = Setup();
        live.SetContent(s, new SlideContent("John 3:16"));
        var cut = live.Frame("main").Cut;
        live.Pin(s, "main");
        Assert.True(live.Frame("main").Cut > cut);
        cut = live.Frame("main").Cut;
        // A pinned terminal following along is not a send.
        live.SetContent(s, new SlideContent("John 3:17"));
        Assert.Equal(cut, live.Frame("main").Cut);
        live.SetBreaker("main", Show(IntroBreaker, Intro));
        Assert.True(live.Frame("main").Cut > cut);
    }

    [Fact]
    public void Deleted_breakers_and_missing_videos_come_off_the_screens()
    {
        var (live, _, _) = Setup();
        live.SetBreaker("main", Show(IntroBreaker, Intro));
        live.SetStinger("stream", Show(SwipeBreaker, Swipe));

        var renamed = IntroBreaker with { Name = "Welcome" };
        live.UpdateBreakers([renamed, SwipeBreaker], [Intro, Swipe]);
        Assert.Equal("Welcome", live.Frame("main").Breaker!.Breaker.Name);
        Assert.NotNull(live.Frame("stream").Stinger);

        live.UpdateBreakers([renamed], [Intro, Swipe]);
        Assert.Null(live.Frame("stream").Stinger);
        live.UpdateBreakers([renamed], []);
        Assert.Null(live.Frame("main").Breaker);
    }

    [Fact]
    public void Breakers_and_transitions_survive_a_restart()
    {
        var (live, _, _) = Setup();
        live.SetBreaker("main", Show(IntroBreaker, Intro, 7));
        live.SetStinger("main", Show(SwipeBreaker, Swipe, 8));
        var saved = live.Export();
        var back = new LiveState();
        back.SetScreens([Main, Stage, Stream]);
        back.Import(System.Text.Json.JsonSerializer.Deserialize<LiveState.Saved>(System.Text.Json.JsonSerializer.Serialize(saved, Wire.Options), Wire.Options)!);
        Assert.Equal(7, back.Frame("main").Breaker!.Id);
        Assert.Equal("Swipe.alpha.mp4", back.Frame("main").Stinger!.PlayFile);
        Assert.Equal(live.Frame("main").Cut, back.Frame("main").Cut);
    }

    [Fact]
    public void Settings_are_kept_sensible()
    {
        var b = new BreakerInfo("x", "  ", "a.mp4", "red", BreakerEnd.IntroThenLoop, -3, true, 900, " ", -5, 99999, double.NaN).Clamped();
        Assert.Equal("Breaker", b.Name);
        Assert.Equal(BreakerInfo.DefaultColour, b.Colour);
        Assert.Equal(0, b.LoopFrom);
        Assert.Equal(125, b.Volume);
        Assert.Null(b.AudioDevice);
        Assert.Equal(0, b.FadeInMs);
        Assert.Equal(5000, b.FadeOutMs);
        Assert.Equal(0, b.CoverAt);
        Assert.Equal(4, b.CoverSeconds(8));          // halfway by default
        Assert.Equal(1.2, (b with { CoverAt = 1.2 }).CoverSeconds(8));
        Assert.Equal(8, (b with { CoverAt = 20 }).CoverSeconds(8));
    }

    [Theory]
    [InlineData("yuva444p12le", false, true)]   // ProRes 4444
    [InlineData("argb", false, true)]           // QuickTime Animation
    [InlineData("rgba", false, true)]           // PNG in a .mov
    [InlineData("yuv420p", true, true)]         // WebM VP9 with alpha_mode=1
    [InlineData("yuv420p", false, false)]
    [InlineData("yuv422p10le", false, false)]   // ProRes 422
    [InlineData(null, false, false)]
    public void See_through_videos_are_recognised(string? pixFmt, bool alphaTag, bool expected) =>
        Assert.Equal(expected, Nexora.Core.Model.SeeThrough.HasAlpha(pixFmt, alphaTag));

    [Fact]
    public void A_packed_frame_becomes_one_see_through_picture()
    {
        // 2 pixels wide: a red pixel fully solid and a blue pixel half see-through, then their mask (white, grey).
        byte[] packed =
        [
            0, 0, 255, 255,   255, 0, 0, 255,     // picture: red, blue (BGRA)
            255, 255, 255, 255, 128, 128, 128, 255, // mask: solid, half
        ];
        var output = new byte[8];
        SeeThrough.Unpack(packed, packed.Length, output, 2, 1);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, output[..4]);
        Assert.Equal(128, output[7]);
        Assert.Equal(128, output[4]); // blue premultiplied by half
        Assert.Equal(0, output[6]);
    }

    [Fact]
    public void The_packing_keeps_the_mask_for_webm()
    {
        var args = SeeThrough.PackArgs("in.webm", "out.mp4", "vp9");
        Assert.Equal("libvpx-vp9", args[args.IndexOf("-c:v") + 1]);
        Assert.Contains(args, a => a.Contains("alphaextract") && a.Contains("hstack"));
        Assert.Equal("out.mp4", args[^1]);
        Assert.DoesNotContain("libvpx-vp9", SeeThrough.PackArgs("in.mov", "out.mp4", "prores"));
    }

    [Fact]
    public void A_macro_step_can_put_a_breaker_up_or_take_it_down()
    {
        Assert.True(MacroText.HasTarget(MacroStepKind.Breaker));
        Assert.True(MacroText.HasScreen(MacroStepKind.Breaker));
        Assert.Equal("Breaker Intro · every screen", MacroText.Describe(new MacroStep(MacroStepKind.Breaker, "b1"), (_, _) => "Intro", _ => "every screen"));
        Assert.StartsWith("Take the breaker down", MacroText.Describe(new MacroStep(MacroStepKind.Breaker, "b1", On: false), (_, _) => "Intro", _ => "every screen"));
    }

    [Fact]
    public void New_messages_round_trip_on_the_wire()
    {
        Message[] all = [new BreakerCommand("main", "b1"), new BreakerCommand("main", null), new StingerCommand("main", "b2"), new SaveBreakers([IntroBreaker, SwipeBreaker])];
        foreach (var m in all)
        {
            var back = Wire.Deserialize(Wire.Serialize(m));
            Assert.Equal(m.GetType(), back!.GetType());
        }
    }

    // ---------- Through the server ----------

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

    private static string TempVideo(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "nexora-brk-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Enumerable.Repeat((byte)7, 4000).ToArray());
        return path;
    }

    [Fact]
    public async Task The_operator_adds_a_breaker_puts_it_up_on_two_screens_and_a_send_takes_it_down()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        await using var mary = await SignedIn(f, "media", f.Mary, "4444");

        var video = await admin.AddMediaAsync(TempVideo("Sermon intro.mp4"), "Breakers");
        await admin.SendAsync(new SaveBreakers([new BreakerInfo("", "Sermon intro", video.File)]));
        await WaitFor(() => admin.Library?.Breakers is { Count: 1 });
        var breaker = admin.Library!.Breakers![0];
        Assert.StartsWith("brk-", breaker.Id);

        // Media role alone cannot put breakers up.
        await mary.SendAsync(new BreakerCommand("main", breaker.Id));
        var screens = admin.Snapshot.Screens.Where(s => s.Kind != ScreenKind.Stage).Select(s => s.Id).ToList();
        Assert.NotEmpty(screens);
        await Task.Delay(200);
        Assert.All(screens, id => Assert.Null(admin.Snapshot.FrameFor(id)?.Breaker));

        foreach (var id in screens) await admin.SendAsync(new BreakerCommand(id, breaker.Id));
        await WaitFor(() => screens.All(id => admin.Snapshot.FrameFor(id)?.Breaker is not null));
        // One show across the screens: one player, one sound.
        Assert.Single(screens.Select(id => admin.Snapshot.FrameFor(id)!.Breaker!.Id).Distinct());

        // Its video cannot be deleted from the bin while the breaker exists.
        await admin.SendAsync(new SaveMediaBin([], [], [video.File]));
        await Task.Delay(200);
        Assert.Contains(admin.Library!.MediaBin!, m => m.File == video.File);

        // Playing a video is a send: the breaker comes down where the video goes.
        var clip = await mary.AddMediaAsync(TempVideo("Welcome.mp4"), null);
        await mary.SendAsync(new MediaCommand(new MediaPlay(clip, true, DateTime.UtcNow, 0, false, 0, 0, 100, null, false, 9)));
        await WaitFor(() => admin.Snapshot.FrameFor(screens[0])?.Breaker is null);

        // Deleting the breaker takes it off wherever it still is.
        await admin.SendAsync(new BreakerCommand(screens[0], breaker.Id));
        await WaitFor(() => admin.Snapshot.FrameFor(screens[0])?.Breaker is not null);
        await admin.SendAsync(new SaveBreakers([]));
        await WaitFor(() => admin.Snapshot.FrameFor(screens[0])?.Breaker is null);
    }

    [Fact]
    public async Task Only_a_see_through_breaker_can_be_a_transition()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        await using var admin = await SignedIn(f, "live", f.Admin, "1111");
        var video = await admin.AddMediaAsync(TempVideo("Solid.mp4"), null);
        await admin.SendAsync(new SaveBreakers([new BreakerInfo("solid", "Solid", video.File)]));
        await WaitFor(() => admin.Library?.Breakers is { Count: 1 });
        var main = admin.Snapshot.Screens.First(s => s.Kind == ScreenKind.Audience).Id;
        var notices = new List<string>();
        admin.NoticeReceived += n => notices.Add(n.Text);
        await admin.SendAsync(new StingerCommand(main, "solid"));
        await WaitFor(() => notices.Any(n => n.Contains("see-through")));
        Assert.Null(admin.Snapshot.FrameFor(main)?.Stinger);
    }
}
