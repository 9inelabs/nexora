using Nexora.Audio.Mix;

namespace Nexora.Tests;

/// <summary>Change requests, phase 4: mix buses into Main L/R, and mono / sub fed only from what is assigned to it.</summary>
public class MainAndMonoTests
{
    /// <summary>No channel to the main; channel 1 sends to Mix 1 at 0 dB; the main's left on output 1, Mix 1 on output 2, mono on output 3.</summary>
    private static MixState Rig()
    {
        var s = MixRig.Plain();
        foreach (var c in s.Channels) c.ToMain = false;
        foreach (var f in s.BusesOf(StripKind.Fx)) f.ToMain = false;
        Assert.True(MixParams.Apply(s, "ch1.send.mix1.level", MixRig.J(0.0)));
        s.Outputs[0].Source = "main:l";
        s.Outputs[1].Source = "mix1";
        s.Outputs[2].Source = "mono";
        s.Mono.Fader = 0;
        return s;
    }

    [Fact]
    public void A_mix_bus_can_go_to_the_main_mix_and_keeps_its_own_output()
    {
        var s = Rig();
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.Equal(0f, o[0][^1], 4);               // off: only its own output
        Assert.InRange(o[1][^1], 0.49f, 0.51f);

        Assert.True(MixParams.Apply(s, "mix1.toMain", MixRig.J(true)));
        e.Load(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.True(o[0][^1] > 0.3f, $"main left {o[0][^1]}");   // panned centre into left and right
        Assert.InRange(o[1][^1], 0.49f, 0.51f);                   // its own output is unchanged
        Assert.Single(s.Channels[0].Sends);                       // and its sends were not touched

        // The mix bus's fader sets how much reaches the main.
        Assert.True(MixParams.Apply(s, "mix1.fader", MixRig.J(-20.0)));
        var before = o[0][^1];
        e.Load(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.InRange(o[0][^1], before * 0.09f, before * 0.11f);
    }

    [Fact]
    public void Mix_buses_stay_out_of_the_main_mix_unless_asked()
    {
        var s = MixState.CreateDefault();
        Assert.All(s.BusesOf(StripKind.Mix), b => Assert.False(b.ToMain));
        var back = MixState.FromJson(s.ToJson())!;
        Assert.All(back.BusesOf(StripKind.Mix), b => Assert.False(b.ToMain));
        Assert.False(Routing.GoesToMain(back.BusesOf(StripKind.Mix).First()));
        // A new mix bus starts off the main too, unless the new-bus card says otherwise.
        Assert.False(MixParams.AddBus(s, StripKind.Mix, "Wedge", new NewBusOptions())!.ToMain);
        Assert.True(MixParams.AddBus(s, StripKind.Mix, "Overflow feed", new NewBusOptions(ToMain: true))!.ToMain);
    }

    [Fact]
    public void Matrices_and_the_main_itself_never_go_to_the_main()
    {
        var s = MixState.CreateDefault();
        Assert.True(MixParams.Apply(s, "mtx1.toMain", MixRig.J(true)));
        Assert.False(s.Find("mtx1")!.ToMain);
        Assert.False(Routing.CanMain(s.Main));
        Assert.False(Routing.CanMono(s.Mono));
    }

    [Fact]
    public void A_mix_bus_to_the_main_is_part_of_the_routing_map_and_cannot_loop()
    {
        var s = MixState.CreateDefault();
        Assert.True(MixParams.Apply(s, "mix2.toMain", MixRig.J(true)));
        Assert.Contains(Routing.Edges(s), x => x.From == "mix2" && x.To == "main");
        var order = Routing.Order(s)!.Select(x => x.Id).ToList();
        Assert.True(order.IndexOf("mix2") < order.IndexOf("main"));
        Assert.Contains("main", Routing.Downstream(s, "mix2"));
    }

    [Fact]
    public void Mono_sub_hears_the_whole_main_by_default()
    {
        var s = Rig();
        s.Channels[0].ToMain = true;
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.True(o[2][^1] > 0.3f);
    }

    [Fact]
    public void Mono_sub_can_hear_only_what_is_assigned_each_at_its_own_level()
    {
        var s = Rig();
        s.Channels[0].ToMain = true;   // kick: in the main and in the sub
        s.Channels[1].ToMain = true;   // vocal: in the main only
        Assert.True(MixParams.Apply(s, "mainset.monoFrom", MixRig.J("Assigned")));
        Assert.True(MixParams.Apply(s, "ch1.toMono", MixRig.J(true)));
        Assert.True(MixParams.Apply(s, "ch1.monoLevel", MixRig.J(-6.0)));
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [1] = 0.4f });
        Assert.Equal(0f, o[2][^1], 4);                  // the vocal is not in the sub
        Assert.True(o[0][^1] > 0.2f);                   // but it is in the main

        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        var want = 0.5f * (float)Math.Pow(10, -6 / 20.0);
        Assert.InRange(o[2][^1], want * 0.97f, want * 1.03f);

        // After the fader: muting the kick takes it out of the sub too.
        Assert.True(MixParams.Apply(s, "ch1.mute", MixRig.J(true)));
        e.Load(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.Equal(0f, o[2][^1], 4);
    }

    [Fact]
    public void A_mix_bus_can_feed_mono_sub_too()
    {
        var s = Rig();
        Assert.True(MixParams.Apply(s, "mainset.monoFrom", MixRig.J("Assigned")));
        Assert.True(MixParams.Apply(s, "mix1.toMono", MixRig.J(true)));
        var (e, i, o) = MixRig.Make(s);
        MixRig.Settle(e, i, o, new() { [0] = 0.5f });
        Assert.InRange(o[2][^1], 0.49f, 0.51f);
        Assert.Contains(Routing.Edges(s), x => x.From == "mix1" && x.To == "mono");
        Assert.DoesNotContain(Routing.Edges(s), x => x.From == "main" && x.To == "mono");
    }

    [Fact]
    public void Assigning_to_mono_does_nothing_while_mono_hears_the_main()
    {
        var s = Rig();
        Assert.True(MixParams.Apply(s, "ch1.toMono", MixRig.J(true)));
        Assert.False(Routing.GoesToMono(s, s.Channels[0]));
        Assert.DoesNotContain(Routing.Edges(s), x => x.From == "ch1" && x.To == "mono");
    }

    [Fact]
    public void Main_and_mono_assigns_are_saved_and_recalled()
    {
        var saved = MixState.CreateDefault();
        saved.MainSettings.MonoFrom = MonoSource.Assigned;
        saved.Channels[0].ToMono = true;
        saved.Channels[0].MonoLevel = -4;
        saved.Buses.First(b => b.Id == "mix1").ToMain = true;
        var back = MixState.FromJson(saved.ToJson())!;
        Assert.Equal(MonoSource.Assigned, back.MainSettings.MonoFrom);
        Assert.True(back.Channels[0].ToMono);
        Assert.Equal(-4, back.Channels[0].MonoLevel);
        Assert.True(back.Find("mix1")!.ToMain);
        Assert.True(back.Channels[0].Clone().ToMono);

        var now = MixState.CreateDefault();
        var scene = SceneRecall.Apply(now, saved, RecallScope.All);
        Assert.Equal(MonoSource.Assigned, scene.MainSettings.MonoFrom);
        Assert.True(scene.Channels[0].ToMono);
        Assert.True(scene.Find("mix1")!.ToMain);
        Assert.False(SceneRecall.Apply(now, saved, RecallScope.Levels).Channels[0].ToMono);

        var layout = RoutingRecall.Apply(now, RoutingRecall.Capture(saved));
        Assert.Equal(MonoSource.Assigned, layout.MainSettings.MonoFrom);
        Assert.True(layout.Channels[0].ToMono);
        Assert.True(layout.Find("mix1")!.ToMain);
    }

    [Fact]
    public void A_stereo_pair_shares_its_mono_assign()
    {
        var s = MixState.CreateDefault();
        Assert.True(MixParams.Apply(s, "ch5.linked", MixRig.J(true)));
        Assert.True(MixParams.Apply(s, "ch5.toMono", MixRig.J(true)));
        Assert.True(MixParams.Apply(s, "ch5.monoLevel", MixRig.J(-3.0)));
        Assert.True(s.Channels[5].ToMono);
        Assert.Equal(-3, s.Channels[5].MonoLevel);
    }
}
