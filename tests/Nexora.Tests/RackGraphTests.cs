using Nexora.Audio.Mix;

namespace Nexora.Tests;

public class RackGraphTests
{
    private static RackGraph Plan(params RackWireEdit[] edits) => new(5, edits);

    [Fact]
    public void Parallel_processing_sums_real_audio_without_moving_the_input()
    {
        var mix = MixRig.Plain();
        var plan = Plan(new("Input", Usb:23, Name:"Voice"),new("Processor", Name:"Clean"),
            new("Processor", Name:"Quiet"),new("Sum", Name:"Blend"),
            new("Send","mix17","mix18"),new("Send","mix17","mix19"),
            new("Send","mix18","mix20",Level:-6.02),new("Send","mix19","mix20",Level:-6.02),
            new("Return","mix20",Usb:24),new("Return","mix20",Usb:25));
        var preview = plan.Preview(mix);
        Assert.Empty(LiveRack.Racks(mix));
        Assert.Equal(10,preview.Changes.Length);
        plan.Apply(mix,5);
        mix.Find("mix19")!.Trim = -6.02;
        var (engine,input,output) = MixRig.Make(MixState.FromJson(mix.ToJson())!);
        MixRig.Settle(engine,input,output,new() { [22] = .4f });
        Assert.InRange(output[23][^1],.298f,.302f);
        Assert.Equal(output[23],output[24]);
        Assert.Equal("in:23",mix.Outputs[22].Source);
    }

    [Fact]
    public void Nested_groups_preserve_sends_and_reject_even_muted_feedback()
    {
        var m = MixRig.Plain();
        LiveRack.Apply(m,new("Brass",[1,2],4,Group:true));
        Plan(new("Group",Name:"Band"),new("Send","mix17","mix20"),new("Return","mix20",Usb:6)).Apply(m,5);
        var (engine,input,output) = MixRig.Make(m);
        MixRig.Settle(engine,input,output,new() { [0] = .2f,[1] = .4f });
        Assert.InRange(output[5][^1],.299f,.301f);
        m.Find("mix17")!.SendTo("mix20")!.On = false;
        var before = m.ToJson();
        Assert.Throws<InvalidOperationException>(() => Plan(new("Release","mix17",Usb:4),
            new("Send","mix20","mix17")).Apply(m,5));
        Assert.Equal(before,m.ToJson());
    }

    [Fact]
    public void Stereo_return_is_paired_and_stale_changes_do_not_commit()
    {
        var m = MixRig.Plain();
        m.Outputs[7].Source = "main:r";
        var create = Plan(new("Input",Usb:1),new("Sum",Stereo:true),
            new("Send","mix17","mix18",Pan:-1),new("Move","mix18",X:320,Y:80));
        Assert.Throws<InvalidOperationException>(() => create.Apply(m,6));
        Assert.Empty(LiveRack.Racks(m));
        create.Apply(m,5);
        Assert.Equal(320,m.Clone().Find("mix18")!.Layout!.X);
        Assert.Throws<InvalidOperationException>(() => Plan(new RackWireEdit("Return","mix18",Usb:7)).Apply(m,5));
        Assert.Equal("in:7",m.Outputs[6].Source);
        Plan(new RackWireEdit("Return","mix18",Usb:9)).Apply(m,5);
        var (engine,input,output) = MixRig.Make(m);
        MixRig.Settle(engine,input,output,new() { [0] = .3f });
        Assert.InRange(output[8][^1],.298f,.302f);
        Assert.InRange(Math.Abs(output[9][^1]),0,.001f);
        Plan(new("Release","mix18",Usb:9),new("Cut","mix17","mix18"),new("Remove","mix18")).Apply(m,5);
        Assert.All(m.Outputs.Skip(8).Take(2),o => Assert.Equal("off",o.Source));
        Assert.Null(m.Find("mix18"));
    }

    [Fact]
    public void Detector_can_be_keyed_from_a_later_usb_rack_without_mixing_it_in()
    {
        var m = MixRig.Plain();
        Plan(new("Input",Usb:2),new("Input",Usb:3),new("Gate","mix18","mix17"),
            new("Comp","mix18","mix17"),new("Return","mix17",Usb:4)).Apply(m,5);
        var gate = m.Find("mix17")!.Gate;
        gate.On = true;
        gate.Mode = GateMode.Ducker;
        gate.Threshold = -30;
        gate.Range = 12;
        m = m.Clone();
        Assert.Equal("mix18",m.Find("mix17")!.Comp.Key);
        var (engine,input,output) = MixRig.Make(m);
        MixRig.Settle(engine,input,output,new() { [1] = .3f },400);
        Assert.InRange(output[3][^1],.29f,.31f);
        MixRig.Settle(engine,input,output,new() { [1] = .3f, [2] = .5f },600);
        Assert.InRange(output[3][^1],.06f,.09f);
        Plan(new("Gate","mix18","mix17"),new("Comp","mix18","mix17")).Apply(m,5);
        Assert.Empty(m.Find("mix17")!.Gate.Key);
    }

    [Fact]
    public void Invalid_routes_never_modify_existing_racks()
    {
        var m = MixRig.Plain();
        Plan(new("Input",Usb:7),new("Processor"),new("Send","mix17","mix18")).Apply(m,5);
        var before = m.ToJson();
        foreach (var e in new RackWireEdit[] { new("Input",Usb:7),new("Input",Usb:0),new("Send","mix18","mix17"),
            new("Send","ch1","mix18"),new("Send","mix18","mix18"),new("Send","mix17","mix18",Level:double.NaN),
            new("Return","mix18",Usb:33),new("Remove","mix17"),new("Cut","mix18","mix17") })
            Assert.Throws<InvalidOperationException>(() => Plan(e).Apply(m,5));
        Assert.Equal(before,m.ToJson());
    }

    [Fact]
    public void Routing_edits_survive_transport_and_project_recall()
    {
        var mix = MixRig.Plain();
        var graph = Plan(new("Input", Usb:1), new("Processor",Name:"Tape"), new("Sum"),
            new("Send","mix17","mix18",Level:-3,Tap:SendTap.Post), new("Send","mix18","mix19"),
            new("Comp","mix17","mix19"),new("Move","mix18",X:400,Y:240));
        var payload = System.Text.Json.JsonSerializer.Serialize(graph, MixState.Json);
        System.Text.Json.JsonSerializer.Deserialize<RackGraph>(payload, MixState.Json)!.Apply(mix,5);
        var recalled = MixState.FromJson(mix.ToJson())!;
        Assert.Equal("mix17", recalled.Find("mix19")!.Comp.Key);
        Assert.Equal("Processor", recalled.Find("mix18")!.Layout!.Role);
        Assert.Equal(240, recalled.Find("mix18")!.Layout!.Y);
        Assert.Equal(-3, recalled.Find("mix17")!.SendTo("mix18")!.Level);
    }
}
