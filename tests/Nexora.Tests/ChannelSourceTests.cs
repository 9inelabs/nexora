using Nexora.Audio.Mix;

namespace Nexora.Tests;

/// <summary>Change requests, phase 1: one channel taking its signal from another, loops, and channel icons.</summary>
public class ChannelSourceTests
{
    /// <summary>Channel 1 and 2 direct outs on outputs 1 and 2, taken straight from their inputs.</summary>
    private static MixState KickRig()
    {
        var s = MixRig.Plain();
        foreach (var c in s.Channels) c.ToMain = false;
        s.Outputs[0].Source = "ch:1";
        s.Outputs[1].Source = "ch:2";
        s.Channels[0].DirectTap = SendTap.Input;
        s.Channels[1].DirectTap = SendTap.Input;
        return s;
    }

    [Fact]
    public void The_kick_on_channel_1_reaches_channel_2_when_channel_2_takes_channel_1()
    {
        // The church case: one kick mic in socket 1, nothing in socket 2, channel 2 set to take channel 1.
        var s = KickRig();
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.Equal(0f, o[1][^1], 4); // before: channel 2 hears its own empty socket

        Assert.True(MixParams.Apply(s, "ch2.sourceChannel", MixRig.J(1)));
        e.Load(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.InRange(o[1][^1], 0.49f, 0.51f); // channel 2 now has the kick
        Assert.InRange(o[0][^1], 0.49f, 0.51f); // and channel 1 still has it too
    }

    [Fact]
    public void Channel_2_shows_signal_on_its_meter_when_it_takes_channel_1()
    {
        var s = KickRig();
        s.Channels[1].SourceChannel = 1;
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        var m = e.TakeMeters(); // channels come first, in order
        Assert.InRange(m[0].In, 0.45f, 0.55f);
        Assert.InRange(m[1].In, 0.45f, 0.55f);
        Assert.Equal(0f, m[2].In);
    }

    [Theory]
    [InlineData(SendTap.Input, false)]
    [InlineData(SendTap.PostEq, false)]
    [InlineData(SendTap.Pre, false)]
    [InlineData(SendTap.Post, false)]
    [InlineData(SendTap.Pre, true)]
    [InlineData(SendTap.Post, true)]
    public void Channel_2_takes_channel_1_from_the_chosen_tap_point(SendTap tap, bool channel1Muted)
    {
        var s = KickRig();
        var ch1 = s.Channels[0];
        ch1.Eq.Bands[0].Gain = 12;
        ch1.Fader = -20;
        ch1.Mute = channel1Muted;
        s.Channels[1].SourceChannel = 1;
        s.Channels[1].SourceTap = tap;
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.25f }, 400);
        var shelf = 0.25f * (float)Math.Pow(10, 12 / 20.0);
        var want = tap switch
        {
            SendTap.Input => 0.25f,
            SendTap.Post when channel1Muted => 0f,
            SendTap.Post => shelf * 0.1f,
            _ => shelf,
        };
        Assert.InRange(o[1][^1], want * 0.95f - 1e-4f, want * 1.05f + 1e-4f);
    }

    [Fact]
    public void Channel_2_keeps_its_own_trim_and_processing()
    {
        var s = KickRig();
        s.Channels[1].SourceChannel = 1;
        s.Channels[1].Trim = -6;
        s.Channels[1].DirectTap = SendTap.Pre;
        s.Channels[1].Eq.Bands[0].Gain = 6;
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.4f }, 400);
        var want = 0.4f * (float)Math.Pow(10, -6 / 20.0) * (float)Math.Pow(10, 6 / 20.0);
        Assert.InRange(o[1][^1], want * 0.95f, want * 1.05f);
        Assert.InRange(o[0][^1], 0.39f, 0.41f); // channel 1 untouched
    }

    [Fact]
    public void A_higher_channel_can_feed_a_lower_one_and_chains_work()
    {
        var s = MixRig.Plain();
        foreach (var c in s.Channels) c.ToMain = false;
        // Socket 9 into channel 9; channel 3 takes channel 9; channel 1 takes channel 3.
        s.Channels[8].Input = 9;
        Assert.True(MixParams.Apply(s, "ch3.sourceChannel", MixRig.J(9)));
        Assert.True(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(3)));
        s.Outputs[0].Source = "ch:1";
        s.Channels[0].DirectTap = SendTap.Input;
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [8] = 0.3f });
        Assert.InRange(o[0][^1], 0.29f, 0.31f);
    }

    [Fact]
    public void Loops_and_bad_sources_are_refused()
    {
        var s = MixRig.Plain();
        Assert.False(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(1)));   // itself
        Assert.False(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(33)));  // no such channel
        Assert.False(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(-1)));
        Assert.True(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(2)));
        Assert.False(MixParams.Apply(s, "ch2.sourceChannel", MixRig.J(1)));   // 1 from 2 from 1
        Assert.True(MixParams.Apply(s, "ch2.sourceChannel", MixRig.J(3)));
        Assert.False(MixParams.Apply(s, "ch3.sourceChannel", MixRig.J(1)));   // 1 from 2 from 3 from 1
        Assert.NotNull(ChannelSources.Problem(s, 3, 1));
        Assert.False(MixParams.Apply(s, "ch2.sourceTap", MixRig.J("Pfl")));   // not a source tap point
        Assert.False(MixParams.Apply(s, "mix1.sourceChannel", MixRig.J(1)));  // buses have no source
        // Clearing the source always works.
        Assert.True(MixParams.Apply(s, "ch1.sourceChannel", MixRig.J(0)));
        Assert.Equal(0, s.Channels[0].SourceChannel);
    }

    [Fact]
    public void A_damaged_file_with_a_loop_opens_without_the_loop()
    {
        var s = MixState.CreateDefault();
        s.Channels[0].SourceChannel = 2;
        s.Channels[1].SourceChannel = 1;
        s.Channels[4].SourceChannel = 5;
        var back = MixState.FromJson(s.ToJson())!;
        Assert.False(ChannelSources.WouldLoop(back, 1, back.Channels[0].SourceChannel) && back.Channels[0].SourceChannel != 0);
        Assert.True(back.Channels[0].SourceChannel == 0 || back.Channels[1].SourceChannel == 0);
        Assert.Equal(0, back.Channels[4].SourceChannel);
        // The engine copes even if a loop were loaded straight in.
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f }, 4);
    }

    [Fact]
    public void Sources_icons_and_tap_points_are_kept_when_saved_and_reopened()
    {
        var s = MixState.CreateDefault();
        Assert.True(MixParams.Apply(s, "ch2.sourceChannel", MixRig.J(1)));
        Assert.True(MixParams.Apply(s, "ch2.sourceTap", MixRig.J("Pre")));
        Assert.True(MixParams.Apply(s, "ch1.icon", MixRig.J("kick")));
        Assert.True(MixParams.Apply(s, "ch2.icon", MixRig.J("kick")));
        Assert.False(MixParams.Apply(s, "ch3.icon", MixRig.J("no-such-icon")));
        var back = MixState.FromJson(s.ToJson())!;
        Assert.Equal(1, back.Channels[1].SourceChannel);
        Assert.Equal(SendTap.Pre, back.Channels[1].SourceTap);
        Assert.Equal("kick", back.Channels[0].Icon);
        Assert.Equal("kick", back.Channels[1].Icon);
        var copy = back.Channels[1].Clone();
        Assert.Equal(1, copy.SourceChannel);
        Assert.Equal("kick", copy.Icon);
    }

    [Fact]
    public void A_stereo_pair_does_not_copy_its_source_to_the_other_side()
    {
        var s = MixState.CreateDefault();
        Assert.True(MixParams.Apply(s, "ch3.linked", MixRig.J(true)));
        Assert.True(MixParams.Apply(s, "ch3.sourceChannel", MixRig.J(1)));
        Assert.Equal(0, s.Channels[3].SourceChannel);
        Assert.True(MixParams.Apply(s, "ch3.icon", MixRig.J("keys")));
        Assert.Equal("", s.Channels[3].Icon);
    }

    [Fact]
    public void Setting_a_source_from_the_screen_can_be_undone()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nexaudio-src-" + Guid.NewGuid().ToString("n")[..6]);
        using var desk = new Nexora.Audio.Engine.Desk(dir, network: false);
        Assert.True(desk.Set("ch2.sourceChannel", MixRig.J(1)));
        Assert.False(desk.Set("ch1.sourceChannel", MixRig.J(2))); // the loop is refused at the desk too
        Assert.Equal(1, desk.Mix.Channels[1].SourceChannel);
        Assert.True(desk.Undo());
        Assert.Equal(0, desk.Mix.Channels[1].SourceChannel);
    }

    [Theory]
    [InlineData("Kick In", "kick")]
    [InlineData("Snare Top", "snare")]
    [InlineData("Tom 2", "tom")]
    [InlineData("OH L", "overhead")]
    [InlineData("Bass DI", "bass")]
    [InlineData("Lead Vox", "vocal")]
    [InlineData("Vocals 3", "vocal")]
    [InlineData("Keys L", "keys")]
    [InlineData("Piano", "keys")]
    [InlineData("Pastor HS", "pastor")]
    [InlineData("Choir 1", "choir")]
    [InlineData("Ac Gtr", "acoustic")]
    [InlineData("Elec Gtr", "guitar")]
    [InlineData("Playback L", "playback")]
    [InlineData("", "")]
    [InlineData("Xyz", "")]
    public void Icons_are_suggested_from_channel_names(string name, string icon)
    {
        Assert.Equal(icon, ChannelIcons.Guess(name));
        if (icon.Length > 0) Assert.NotNull(ChannelIcons.Find(icon));
    }
}

public class ChannelSourceRecallTests
{
    [Fact]
    public void A_scene_and_a_routing_layout_bring_back_the_source_and_icon()
    {
        var saved = MixState.CreateDefault();
        saved.Channels[1].SourceChannel = 1;
        saved.Channels[1].SourceTap = SendTap.Pre;
        saved.Channels[1].Icon = "kick";
        var now = MixState.CreateDefault();

        var scene = SceneRecall.Apply(now, saved, RecallScope.All);
        Assert.Equal(1, scene.Channels[1].SourceChannel);
        Assert.Equal(SendTap.Pre, scene.Channels[1].SourceTap);
        Assert.Equal("kick", scene.Channels[1].Icon);

        var levelsOnly = SceneRecall.Apply(now, saved, RecallScope.Levels);
        Assert.Equal(0, levelsOnly.Channels[1].SourceChannel);

        var layout = RoutingRecall.Apply(now, RoutingRecall.Capture(saved));
        Assert.Equal(1, layout.Channels[1].SourceChannel);
        Assert.Equal("kick", layout.Channels[1].Icon);
    }
}
