using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Show;

namespace Nexora.Tests;

public sealed class RackShowTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
    public void Dispose() => _dir.Delete(true);
    private Desk Create()
    {
        var desk = new Desk(_dir.FullName,launcher:new InProcessHostLauncher(),network:false);
        desk.Change(m =>
        {
            LiveRack.Apply(m,new("Lead",[23],24));
            LiveRack.Apply(m,new("Keys",[3],3));
            foreach (var r in LiveRack.Racks(m)) r.Rack.Add(Effects.Default("delay"));
            return true;
        });
        return desk;
    }

    [Fact]
    public async Task Preview_and_cue_cannot_expand_scope_or_touch_other_channels()
    {
        using var d = Create();
        d.Change(m => { m.Find("mix17")!.Fader = -12; return true; });
        var a = await d.SaveAsync(null,"Verse","quiet","",true,RecallScope.Fader,0,["mix17"]);
        d.Change(m =>
        {
            m.Find("mix17")!.Fader = -5;
            m.Find("mix17")!.Mute = true;
            m.Find("mix18")!.Fader = -19;
            m.Channels[0].Fader = -23;
            m.Outputs[23].Source = "off";
            return true;
        });
        d.SaveCue(new Cue { Name="First", SnapshotId=a.Id, Scope=RecallScope.All });
        Assert.Equal(1,d.PreviewCue(null)!.Strips);
        Assert.Equal(-5,d.Mix.Find("mix17")!.Fader);
        Assert.True(d.GoCue());
        var result = d.Mix;
        Assert.Equal(-12,result.Find("mix17")!.Fader);
        Assert.True(result.Find("mix17")!.Mute);
        Assert.Equal(-19,result.Find("mix18")!.Fader);
        Assert.Equal(-23,result.Channels[0].Fader);
        Assert.Equal("off",result.Outputs[23].Source);
        Assert.True(d.Undo());
        Assert.Equal(-12,d.Mix.Find("mix17")!.Fader); // Desk undo deliberately preserves live fader levels.
    }

    [Fact]
    public async Task Insert_bypass_and_tempo_follow_safes_and_survive_show_export()
    {
        using var d = Create();
        d.Change(m => { m.Find("mix17")!.InsertsBypassed = true; return true; });
        var a = await d.SaveAsync(null,"Song","","",true,RecallScope.Inserts,0,["mix17","mix18"]);
        d.SaveCue(new Cue { SnapshotId=a.Id,Tempo=105,FollowSeconds=90 });
        d.SaveCue(new Cue { Name="Outro" });
        d.Change(m =>
        {
            m.Find("mix17")!.InsertsBypassed = false;
            m.Find("mix18")!.Safe = RecallScope.Inserts;
            return true;
        });
        var path = Path.Combine(_dir.FullName,"test.nexa");
        d.SaveShow(path,"test","");
        using var other = new Desk(Path.Combine(_dir.FullName,"copy"),launcher:new InProcessHostLauncher(),network:false);
        other.OpenShow(path,true,"");
        Assert.Equal(2,other.Status.Snapshots.Single().RackIds!.Length);
        Assert.True(other.GoCue());
        Assert.True(other.Mix.Find("mix17")!.InsertsBypassed);
        Assert.Equal(105,other.Mix.Find("mix17")!.Rack.Single().P("bpm",0));
        Assert.Equal(0,other.Mix.Find("mix18")!.Rack.Single().P("bpm",0));
        Assert.True(other.Status.FollowRemaining > 0);
        other.HoldCues();
        Assert.Equal(0,other.Status.FollowRemaining);
    }

    [Fact]
    public async Task Reused_slot_blocks_a_stale_snapshot_and_stops_follow()
    {
        using var d = Create();
        var a = await d.SaveAsync(null,"Old","","",true,RecallScope.All,0,["mix17"]);
        d.SaveCue(new Cue { SnapshotId=a.Id,FollowSeconds=3 });
        d.SaveCue(new Cue { Name="Next" });
        d.Change(m => new RackGraph(0,[new("Release","mix17",Usb:24),new("Remove","mix17"),
            new("Input",Usb:23,Name:"Replacement")]).Apply(m,0));
        Assert.Null(d.PreviewCue(null));
        Assert.False(d.GoCue());
        Assert.Null(d.Status.Show.CurrentCueId);
        Assert.Equal(0,d.Status.FollowRemaining);
    }

    [Fact]
    public async Task Follow_fires_once_and_reset_cancels_a_pending_advance()
    {
        using var d = Create();
        d.SaveCue(new Cue { Name="Start",FollowSeconds=1 });
        d.SaveCue(new Cue { Name="Second",Tempo=123 });
        d.SaveCue(new Cue { Name="End" });
        Assert.True(d.GoCue());
        d.ResetCues();
        Assert.Equal(0,d.Status.FollowRemaining);
        Assert.True(d.GoCue());
        for (int i=0;i<60 && d.Status.Show.CurrentIndex==0;i++) await Task.Delay(50);
        Assert.Equal(1,d.Status.Show.CurrentIndex);
        Assert.Equal(123,d.Mix.Find("mix18")!.Rack[0].P("bpm",0));
        Assert.Equal(0,d.Status.FollowRemaining);
    }

    [Fact]
    public void Rack_fade_preserves_routing_keys_and_unrelated_levels()
    {
        var live = MixRig.Plain();
        new RackGraph(1,[new("Input",Usb:1),new("Input",Usb:2),new("Group"),new("Group"),
            new("Send","mix17","mix19",Level:-9),new("Comp","mix18","mix17")]).Apply(live,1);
        var saved = live.Clone();
        live.Channels[0].Fader = -73;
        live.Find("mix17")!.SendTo("mix19")!.Level = -3;
        saved.Find("mix17")!.Comp.Key = "";
        new RackGraph(1,[new RackWireEdit("Send","mix17","mix20")]).Apply(saved,1);
        var result = SceneRecall.Apply(live,saved,RecallScope.All,["mix17"]);
        var half = SceneRecall.Blend(live,result,.5);
        Assert.Equal(-73,half.Channels[0].Fader);
        Assert.Equal(-6,half.Find("mix17")!.SendTo("mix19")!.Level);
        Assert.Null(half.Find("mix17")!.SendTo("mix20"));
        Assert.Equal("mix18",half.Find("mix17")!.Comp.Key);
    }

    [Fact]
    public async Task Updating_a_rack_snapshot_keeps_its_selection_and_ignores_other_delays()
    {
        using var d = Create();
        var a = await d.SaveAsync(null,"Song","","",true,RecallScope.Inserts,0,["mix17"]);
        d.Change(m => RackSnapshot.Tempo(m,124,["mix17"]));
        await d.SaveAsync(a.Id,"Song","","",true,RecallScope.Inserts,0);
        d.Change(m => RackSnapshot.Tempo(m,87));
        Assert.True(d.Recall(a.Id,true));
        Assert.Equal(124,d.Mix.Find("mix17")!.Rack.Single().P("bpm",0));
        Assert.Equal(87,d.Mix.Find("mix18")!.Rack.Single().P("bpm",0));
    }
}
