using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Show;

namespace Nexora.Tests;

public class RackRemovalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stereo_group_removal_releases_only_its_returns(bool pass)
    {
        var mix = MixRig.Plain();
        new RackGraph(0,[new("Input",Usb:1),new("Group",Stereo:true),new("Send","mix17","mix18"),
            new("Return","mix18",Usb:4),new("Return","mix17",Usb:8)]).Apply(mix,0);
        var strip = mix.Find("mix17")!;
        strip.Comp.Key = strip.Gate.Key = "mix18";
        var edit = new RackRemoval(1,["mix18"],pass);
        var before = mix.ToJson();
        var preview = edit.Preview(mix,1);
        Assert.Contains("USB return 05",preview.Details);
        Assert.Equal(before,mix.ToJson());
        edit.Apply(mix,1);
        Assert.Null(mix.Find("mix18"));
        Assert.Empty(strip.Sends);
        Assert.Empty(strip.Comp.Key);
        Assert.Empty(strip.Gate.Key);
        Assert.StartsWith("mix17",mix.Outputs[7].Source);
        Assert.Equal(pass ? "in:4" : "off",mix.Outputs[3].Source);
        Assert.Equal(pass ? "in:5" : "off",mix.Outputs[4].Source);
        var (engine,input,output) = MixRig.Make(mix);
        MixRig.Settle(engine,input,output,new() { [0] = .2f, [3] = .4f });
        Assert.Equal(pass ? .4f : 0f,output[3][^1],3);
    }

    [Fact]
    public void Invalid_or_stale_selection_never_partially_removes_racks()
    {
        var mix = MixRig.Plain();
        LiveRack.Apply(mix,new("Voice",[23],24));
        var before = mix.ToJson();
        foreach (var edit in new RackRemoval[] { new(1,["mix17"],true), new(2,[],false),
            new(2,["mix17","mix1"],true), new(2,["mix17","mix17"],false), new(2,["mix17","missing"],false) })
            Assert.Throws<InvalidOperationException>(() => edit.Apply(mix,2));
        Assert.Equal(before,mix.ToJson());
    }

    [Fact]
    public void Full_bank_restores_from_one_undo_or_a_saved_show()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var desk = new Desk(dir.FullName,launcher:new InProcessHostLauncher(),network:false);
            desk.Change(m => { LiveRack.Apply(m,new("",Enumerable.Range(1,32).ToArray(),0,Auto:true)); return true; });
            var path = Path.Combine(dir.FullName,"bank.nexa");
            desk.SaveShow(path,"Bank","test");
            var ids = LiveRack.Racks(desk.Mix).Select(r => r.Id).ToArray();
            Assert.Equal(32,ids.Length);
            void RemoveAll()
            {
                var edit = new RackRemoval(desk.Rev,ids,false);
                desk.Change(m => edit.Apply(m,desk.Rev), "remove Live Rack strips");
                Assert.Empty(LiveRack.Racks(desk.Mix));
                Assert.All(desk.Mix.Outputs.Take(32),o => Assert.Equal("off",o.Source));
            }
            RemoveAll();
            Assert.True(desk.Undo());
            Assert.Equal(32,LiveRack.Racks(desk.Mix).Count());
            RemoveAll();
            desk.OpenShow(path,true,"test");
            Assert.Equal(ids,LiveRack.Racks(desk.Mix).Select(r => r.Id));
            Assert.All(desk.Mix.Outputs.Take(32),o => Assert.StartsWith(ids[o.Number-1],o.Source));
        }
        finally { dir.Delete(true); }
    }
}
