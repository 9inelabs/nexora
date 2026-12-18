using Nexora.Audio.Mix;

namespace Nexora.Tests;

public class LiveRackTests
{
    [Fact]
    public void Minister_is_independent_of_desk_and_can_split_or_move()
    {
        var s = MixRig.Plain();
        s.Channels[22].Mute = true;
        s.Channels[22].Input = 1;
        LiveRack.Apply(s, new("Minister", [23], 24));
        var id = LiveRack.Racks(s).Single().Id;
        s.Find(id)!.Trim = -6;
        LiveRack.Apply(s, new("", [], 25, Existing: id, Keep: true));
        var (engine, input, output) = MixRig.Make(s);
        MixRig.Settle(engine, input, output, new() { [22] = .4f, [23] = .7f });
        Assert.InRange(output[23][^1], .19f, .21f);
        Assert.Equal(output[23], output[24]);
        Assert.Equal(.4f, output[22][^1], 3);
        LiveRack.Apply(s, new("", [], 23, Existing: id));
        Assert.Equal("off", s.Outputs[23].Source);
        Assert.Equal("off", s.Outputs[24].Source);
        Assert.Equal(id, s.Outputs[22].Source);
    }

    [Fact]
    public void Bgv_sum_survives_save_and_preserves_separate_member_levels()
    {
        var s = MixRig.Plain();
        LiveRack.Apply(s, new("BGV", [1,2,3], 4, Group: true));
        s = MixState.FromJson(s.ToJson())!;
        var (engine, input, output) = MixRig.Make(s);
        Dictionary<int,float> signal = new() { [0] = .1f, [1] = .2f, [2] = .3f };
        MixRig.Settle(engine, input, output, signal);
        Assert.InRange(output[3][^1], .199f, .201f);
        LiveRack.Racks(s).Single(b => b.LiveInput == 3).Mute = true;
        engine.Load(s);
        MixRig.Settle(engine, input, output, signal);
        Assert.InRange(output[3][^1], .099f, .101f);
        Assert.Equal("in:1", s.Outputs[0].Source);
    }

    [Fact]
    public void Group_and_direct_and_stereo_use_separate_returns()
    {
        var s = MixRig.Plain();
        LiveRack.Apply(s, new("BGV", [1,2,3], 7, Group: true, Stereo: true, Direct: true));
        var g = LiveRack.Racks(s).Single(b => b.LiveInput == 0);
        Assert.Equal(g.Id + ":l", s.Outputs[6].Source);
        Assert.Equal(g.Id + ":r", s.Outputs[7].Source);
        Assert.Equal(4, LiveRack.Racks(s).Count());
        Assert.False(Routing.CanSend(g, LiveRack.Racks(s).Last()));
        Assert.Equal(3, LiveRack.Racks(s).Count(b => s.Outputs.Take(3).Any(o => o.Source == b.Id)));
    }

    [Fact]
    public void Conflict_or_invalid_patch_leaves_desk_unchanged()
    {
        var s = MixRig.Plain();
        s.Outputs[3].Source = "main:l";
        var before = s.ToJson();
        foreach (var patch in new LivePatch[] {
            new("BGV", [1,2,3], 4, Group: true, Direct: true),
            new("BGV", [1,2,3], 32, Group: true, Stereo: true),
            new("", [1,1], 2, Group: true), new("", [33], 1), new("", [1,4], 0, Auto: true) })
        {
            Assert.Throws<InvalidOperationException>(() => LiveRack.Apply(s, patch));
            Assert.Equal(before, s.ToJson());
        }
    }

    [Fact]
    public void Full_auto_patch_does_not_consume_monitor_slots()
    {
        var s = MixRig.Plain();
        LiveRack.Apply(s, new("", Enumerable.Range(1,32).ToArray(), 0, Auto: true));
        Assert.Equal(32, LiveRack.Racks(s).Count());
        Assert.Equal("mix7", MixParams.AddBus(s, StripKind.Mix)!.Id);
        var (engine, input, output) = MixRig.Make(s);
        MixRig.Settle(engine, input, output, new() { [31] = .5f });
        Assert.Equal(.5f, output[31][^1], 3);
    }

    private sealed class DoubleGain() : Nexora.Audio.Dsp.Processor(MixRig.Rate, MixRig.Frames)
    {
        protected override void Apply(object settings) { }
        protected override void Process(float[] left, float[]? right, int frames)
        {
            for (int i = 0; i < frames; i++) left[i] *= 2;
        }
    }

    [Fact]
    public void Member_and_group_inserts_are_serial_and_bypass_keeps_the_mix()
    {
        var s = MixRig.Plain();
        LiveRack.Apply(s, new("BGV", [1,2], 4, Group: true));
        var group = LiveRack.Racks(s).Single(b => b.LiveInput == 0);
        var member = LiveRack.Racks(s).Single(b => b.LiveInput == 1);
        member.Rack.Add(new RackItem { Type = "plugin" });
        group.Rack.Add(new RackItem { Type = "plugin" });
        var (engine, input, output) = MixRig.Make(s, _ => new DoubleGain());
        Dictionary<int,float> signal = new() { [0] = .1f, [1] = .2f };
        MixRig.Settle(engine, input, output, signal);
        Assert.Equal(.4f, output[3][^1], 3);
        group.InsertsBypassed = true;
        engine.Load(s);
        MixRig.Settle(engine, input, output, signal);
        Assert.Equal(.2f, output[3][^1], 3);
        Assert.True(MixParams.Apply(s, $"{member.Id}.send.{group.Id}.level", MixRig.J(0.0)));
        engine.Load(s);
        MixRig.Settle(engine, input, output, signal);
        Assert.Equal(.3f, output[3][^1], 3);
    }

    [Fact]
    public void A_review_cannot_silently_replace_a_changed_return()
    {
        var s = MixRig.Plain();
        var request = new LivePatch("Minister", [23], 24);
        var preview = LiveRack.Apply(s.Clone(), request);
        s.Outputs[23].Source = "off";
        Assert.Throws<InvalidOperationException>(() => LiveRack.Apply(s, request, preview));
        Assert.Empty(LiveRack.Racks(s));
    }

    [Fact]
    public void Renaming_and_editing_shared_members_preserves_group_identity_inserts_and_returns()
    {
        var s = MixRig.Plain();
        LiveRack.Apply(s, new("Brass", [5,8], 12, Group: true));
        LiveRack.Apply(s, new("Stream", [8,17], 15, Group: true, Keep: true));
        var first = s.Outputs[11].Source;
        var second = s.Outputs[14].Source;
        Assert.NotEqual(first, second);
        var shared = LiveRack.Racks(s).Single(b => b.LiveInput == 8);
        Assert.Equal(2, shared.Sends.Count);
        var effect = Effects.Default("delay");
        s.Find(first)!.Rack.Add(effect);
        Assert.True(MixParams.Apply(s, $"{first}.name", MixRig.J("Horns / Stage")));
        Assert.True(MixParams.Apply(s, $"{shared.Id}.name", MixRig.J("Tenor sax")));
        Assert.True(MixParams.Apply(s, $"{shared.Id}.send.{first}.level", MixRig.J(-4.0)));
        LiveRack.Apply(s, new("", [8,11], 0, Existing: first, EditMembers: true));
        var back = MixState.FromJson(s.ToJson())!;
        Assert.Equal(first, back.Outputs[11].Source);
        Assert.Equal(second, back.Outputs[14].Source);
        Assert.Equal("Horns / Stage", back.Find(first)!.Name);
        Assert.Equal(effect.Id, back.Find(first)!.Rack.Single().Id);
        Assert.Equal("Tenor sax", back.Find(shared.Id)!.Name);
        Assert.Equal(-4, back.Find(shared.Id)!.SendTo(first)!.Level);
        Assert.NotNull(back.Find(shared.Id)!.SendTo(second));
        Assert.Null(LiveRack.Racks(back).Single(b => b.LiveInput == 5).SendTo(first));
        Assert.NotNull(LiveRack.Racks(back).Single(b => b.LiveInput == 11).SendTo(first));
    }
}
