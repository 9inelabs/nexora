using Nexora.Audio.Mix;

namespace Nexora.Tests;

public class RackWorkspaceTests
{
    private static MixState Project()
    {
        var mix = MixState.CreateDefault();
        LiveRack.Apply(mix, new("Horns", [2, 5, 8], 11, Group: true, Stereo: true));
        return mix;
    }

    [Fact]
    public void Moving_multiple_racks_preserves_bus_order_and_patch()
    {
        var mix = Project();
        var before = LiveRack.Racks(mix).Select(r => r.Id).ToArray();
        var outs = mix.Outputs.Select(o => o.Source).ToArray();
        Assert.True(new WorkspaceEdit("order", [before[1], before[2]], before[3]).Apply(mix));
        Assert.Equal(new[] { before[0], before[3], before[1], before[2] }, WorkspaceEdit.Ordered(mix).Select(r => r.Id));
        Assert.Equal(before, LiveRack.Racks(mix).Select(r => r.Id));
        Assert.Equal(outs, mix.Outputs.Select(o => o.Source));
        Assert.All(LiveRack.Racks(mix).Skip(1), r => Assert.NotNull(r.SendTo(before[0])));
    }

    [Fact]
    public void Group_and_rack_preferences_survive_reload_and_keys_are_exclusive()
    {
        var mix = Project();
        var ids = LiveRack.Racks(mix).Take(2).Select(r => r.Id).ToArray();
        foreach (var (field,value) in new[] { ("folder","Brass"), ("icon","brass"), ("colour","#7682FF"), ("favourite","on") })
            Assert.True(new WorkspaceEdit(field, ids, value).Apply(mix));
        foreach (var id in ids) Assert.True(new WorkspaceEdit("key",[id],"3").Apply(mix));
        var back = MixState.FromJson(mix.ToJson())!;
        Assert.All(ids.Select(id => back.Find(id)!), r =>
        {
            Assert.Equal("Brass", r.Layout?.Folder);
            Assert.True(r.Layout?.Favourite);
            Assert.Equal("brass",r.Icon);
            Assert.Equal("#7682FF",r.Colour);
        });
        Assert.Equal(0,back.Find(ids[0])!.Layout!.Key);
        Assert.Equal(3,back.Find(ids[1])!.Layout!.Key);
        Assert.False(new WorkspaceEdit("key",[ids[0]],"9").Apply(back));
        Assert.False(new WorkspaceEdit("folder",[ids[0],"ch1"],"Other").Apply(back));
        Assert.Equal("Brass",back.Find(ids[0])!.Layout!.Folder);
    }

    [Fact]
    public void Comparing_tone_never_restores_a_fader_send_or_insert()
    {
        var mix = Project();
        var s = LiveRack.Racks(mix).Last();
        var compare = new WorkspaceEdit("compare",[s.Id]);
        s.Eq.Bands[0].Gain = -2;
        s.Comp.Threshold = -20;
        Assert.True(compare.Apply(mix));
        s.Eq.Bands[0].Gain = 5;
        s.Comp.Threshold = -13;
        s.Fader = -6;
        s.Sends.Single().Level = -8;
        s.Rack.Add(Effects.Default("delay"));
        var restored = mix.Clone();
        Assert.True(compare.Apply(restored));
        var a = restored.Find(s.Id)!;
        Assert.Equal(-2,a.Eq.Bands[0].Gain);
        Assert.Equal(-20,a.Comp.Threshold);
        Assert.Equal(-6,a.Fader);
        Assert.Equal(-8,a.Sends.Single().Level);
        Assert.Equal("delay",a.Rack.Single().Type);
        Assert.True(compare.Apply(restored));
        Assert.Equal(5,a.Eq.Bands[0].Gain);
        Assert.Equal(-13,a.Comp.Threshold);
    }

    [Fact]
    public void Muting_one_member_only_changes_its_send_and_pan_is_independent()
    {
        var mix = Project();
        LiveRack.Apply(mix,new("Stream",[2,5],14,Group:true,Keep:true));
        var member = LiveRack.Racks(mix).First(r=>r.LiveInput==2);
        var send = member.Sends[0].Bus;
        Assert.True(MixParams.Apply(mix,$"{member.Id}.send.{send}.pan",MixRig.J(-.7)));
        Assert.True(MixParams.Apply(mix,$"{member.Id}.send.{send}.on",MixRig.J(false)));
        Assert.False(member.Mute);
        Assert.False(member.Sends[0].On);
        Assert.Equal(-.7,member.Sends[0].Pan);
        Assert.True(member.Sends[1].On);
        Assert.Null(member.Sends[1].Pan);
    }
}
