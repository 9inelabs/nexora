using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;
using Nexora.Audio.X32;

namespace Nexora.Tests;

/// <summary>Change requests, phase 5: reading and writing X32 scene files (.scn).</summary>
public class X32SceneFileTests
{
    /// <summary>A small scene in the X32's own text format: a kick pair, a pastor mic, two wedges, a reverb and a DCA.</summary>
    internal const string Sunday = """
        #4.0# "Sunday 9am" "main service" %000000000 1 X32Edit
        /config/chlink ON OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF OFF
        /config/buslink OFF ON OFF OFF OFF OFF OFF OFF
        /config/mute OFF ON OFF OFF OFF OFF
        /config/mono LR+M ON
        /ch/01/config "Kick In" 1 RD 1
        /ch/01/delay OFF 0.3
        /ch/01/preamp +2.5 OFF ON 24 101
        /ch/01/gate ON GATE -42.0 30.0 2 50 200 0
        /ch/01/gate/filter OFF 3.0 990.9
        /ch/01/dyn ON COMP PEAK LOG -20.0 4.0 2 3.00 10 10.0 120 POST 0 100 OFF
        /ch/01/dyn/filter OFF 3.0 990.9
        /ch/01/insert OFF POST OFF
        /ch/01/eq ON
        /ch/01/eq/1 LShv 60.2 +4.00 0.7
        /ch/01/eq/2 PEQ 401.3 -5.50 2.0
        /ch/01/eq/3 VEQ 2k99 +2.00 1.5
        /ch/01/eq/4 HCut 10k02 +0.00 0.7
        /ch/01/mix ON -3.0 ON -10 ON -6.0
        /ch/01/mix/01 ON -10.0 +0 PRE 0
        /ch/01/mix/02 ON -10.0
        /ch/01/mix/03 ON -20.0 -50 POST 0
        /ch/01/mix/04 OFF -oo
        /ch/01/mix/13 ON -15.0 +0 POST 0
        /ch/01/grp %00000001 %000010
        /ch/02/config "Kick Sub" 1 RDi 1
        /ch/02/mix ON -5.0 ON +10 OFF -oo
        /ch/02/grp %00000001 %000000
        /ch/20/config "Pastor" 1 GN 20
        /ch/20/delay ON 12.5
        /ch/20/gate ON EXP3 -55.0 20.0 5 40 150 0
        /ch/20/dyn ON COMP RMS LOG -18.0 3.0 2 0.00 15 10.0 200 PRE 0 100 ON
        /ch/20/insert ON POST FX5L
        /ch/20/mix ON +0.0 ON +0 ON -3.0
        /ch/20/mix/13 ON -8.0 +0 POST 0
        /ch/20/grp %00000000 %000000
        /ch/21/config "Laptop" 1 CY 37
        /ch/21/mix OFF -oo ON +0 OFF -oo
        /headamp/000 +28.0 OFF
        /headamp/019 +40.0 ON
        /bus/01/config "Drummer" 1 YE
        /bus/01/mix ON +0.0 OFF +0 OFF -oo
        /bus/03/config "Band IEM" 1 BL
        /bus/03/mix ON -2.0 ON +0 OFF -oo
        /bus/03/mix/01 ON -6.0 +0 POST 0
        /bus/05/config "" 1 OFF
        /bus/05/mix ON +0.0 OFF +0 OFF -oo
        /bus/13/config "Rev Send" 1 MG
        /bus/13/mix ON -4.0 OFF +0 OFF -oo
        /fx/1 HALL
        /fx/1/source MIX13 MIX13
        /fx/5 DES2
        /fx/5/source INS INS
        /fx/7 FLNG
        /fx/7/source INS INS
        /fxrtn/01/config "Hall" 1 MG
        /fxrtn/01/mix ON -8.0 ON +0 OFF -oo
        /mtx/01/config "Lobby" 1 WH
        /mtx/01/mix ON -5.0
        /main/st/config "" 1 WH
        /main/st/mix ON -1.0 +0
        /main/st/mix/01 ON -3.0 +0 POST 0
        /main/m/mix ON -4.0
        /dca/1 ON -2.0
        /dca/1/config "Drums" 1 RD
        /auxin/05/mix ON -5.0 ON +0 OFF -oo
        /ch/01/automix OFF -12.0
        """;

    private static X32Import Import(string text = Sunday) => X32SceneFile.Import(X32SceneFile.Parse(text), MixState.CreateDefault());

    [Fact]
    public void The_header_gives_the_scene_name_and_notes()
    {
        var f = X32SceneFile.Parse(Sunday);
        Assert.Equal("4.0", f.Version);
        Assert.Equal("Sunday 9am", f.Name);
        Assert.Equal("main service", f.Notes);
        Assert.Equal(["Kick In", "1", "RD", "1"], f["/ch/01/config"]!);
    }

    [Fact]
    public void A_file_that_is_not_a_scene_is_refused_with_a_plain_message()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => X32SceneFile.Parse("hello\nworld"));
        Assert.Contains("not an X32 scene", ex.Message);
    }

    [Theory]
    [InlineData("+3.5", 3.5)]
    [InlineData("-oo", Db.Floor)]
    [InlineData("-inf", Db.Floor)]
    [InlineData("1k97", 1970)]
    [InlineData("10k02", 10020)]
    [InlineData("3k", 3000)]
    [InlineData("990.9", 990.9)]
    public void Numbers_are_read_the_way_the_X32_writes_them(string text, double value) =>
        Assert.Equal(value, X32SceneFile.Num(text)!.Value, 3);

    [Fact]
    public void Channel_names_colours_inputs_and_processing_come_across()
    {
        var m = Import().Mix;
        var kick = m.Channels[0];
        Assert.Equal("Kick In", kick.Name);
        Assert.Equal("#E5484D", kick.Colour);
        Assert.NotEqual("", kick.Icon);
        Assert.Equal(1, kick.Input);
        Assert.True(kick.Linked);
        Assert.Equal(2.5, kick.Trim);
        Assert.True(kick.Hpf.On);
        Assert.Equal(24, kick.Hpf.Slope);
        Assert.Equal(101, kick.Hpf.Freq);
        Assert.Equal(28, kick.Preamp);
        Assert.True(kick.Gate.On);
        Assert.Equal(-42, kick.Gate.Threshold);
        Assert.True(kick.Comp.On);
        Assert.Equal(4, kick.Comp.Ratio);
        Assert.Equal(CompDetect.Peak, kick.Comp.Detect);
        Assert.Equal(3, kick.Comp.Makeup);
        Assert.Equal(4, kick.Eq.Bands[0].Gain);
        Assert.Equal(FilterShape.LowShelf, kick.Eq.Bands[0].Shape);
        Assert.Equal(-5.5, kick.Eq.Bands[2].Gain);
        Assert.Equal(2990, kick.Eq.Bands[3].Freq, 1);
        Assert.Equal(FilterShape.LowPass, kick.Eq.Bands[5].Shape);
        Assert.Equal(0, kick.Eq.Bands[1].Gain);
        Assert.Equal(-3, kick.Fader);
        Assert.False(kick.Mute);
        Assert.Equal(-0.1, kick.Pan, 3);
        Assert.True(kick.ToMono);
        Assert.Equal(-6, kick.MonoLevel);
    }

    [Fact]
    public void Channel_two_taking_input_one_on_the_X32_reads_card_input_one()
    {
        var m = Import().Mix;
        Assert.Equal(1, m.Channels[1].Input);
        Assert.Equal("#E5484D", m.Channels[1].Colour);
    }

    [Fact]
    public void A_source_that_is_not_a_local_input_keeps_the_channel_on_its_own_card_input_and_says_so()
    {
        var r = Import();
        Assert.Equal(21, r.Mix.Channels[20].Input);
        Assert.Contains(r.Report, x => x.Status == ImportStatus.Skipped && x.Item.Contains("Laptop") && x.Note.Contains("Aux 5"));
        Assert.True(r.Mix.Channels[20].Mute);
    }

    [Fact]
    public void The_pastor_gets_delay_phantom_dynamics_before_eq_and_an_expander_noted_as_a_gate()
    {
        var r = Import();
        var p = r.Mix.Channels[19];
        Assert.Equal(12.5, p.DelayMs);
        Assert.Equal(40, p.Preamp);
        Assert.True(p.Phantom);
        Assert.Equal(ProcessOrder.DynamicsFirst, p.Order);
        Assert.True(p.Comp.AutoMakeup);
        Assert.Equal(GateMode.Gate, p.Gate.Mode);
        Assert.Contains(r.Report, x => x.Status == ImportStatus.Different && x.Item.Contains("Pastor") && x.Note.Contains("EXP3"));
        Assert.Contains(p.Rack, x => x.Type == "deesser");
    }

    [Fact]
    public void Buses_become_monitor_mixes_and_a_linked_pair_becomes_one_stereo_bus()
    {
        var m = Import().Mix;
        var mixes = m.BusesOf(StripKind.Mix).ToList();
        Assert.Equal(["mix1", "mix3"], mixes.Select(b => b.Id));
        Assert.False(mixes[0].Stereo);
        Assert.True(mixes[1].Stereo);
        Assert.Equal("Band IEM", mixes[1].Name);
        Assert.True(mixes[1].ToMain);
        var kick = m.Channels[0];
        Assert.Equal(SendTap.Pre, kick.SendTo("mix1")!.Tap);
        Assert.Equal(-10, kick.SendTo("mix1")!.Level);
        Assert.Equal(-20, kick.SendTo("mix3")!.Level);
        Assert.Equal(-0.5, kick.SendTo("mix3")!.Pan);
    }

    [Fact]
    public void An_effect_fed_from_a_bus_becomes_an_effect_bus_with_the_same_sends()
    {
        var r = Import();
        var fx = Assert.Single(r.Mix.BusesOf(StripKind.Fx));
        Assert.Equal("Hall", fx.Name);
        Assert.Equal("reverb", fx.Rack[0].Type);
        Assert.Equal("hall", fx.Rack[0].Text["style"]);
        Assert.Equal(-8, fx.Fader);
        Assert.Equal(-15, r.Mix.Channels[0].SendTo(fx.Id)!.Level);
        Assert.Equal(-8, r.Mix.Channels[19].SendTo(fx.Id)!.Level);
        Assert.DoesNotContain(r.Mix.BusesOf(StripKind.Mix), b => b.Number == 13);
        Assert.Contains(r.Report, x => x.Area == "Effects" && x.Note.Contains("-4 dB"));
        Assert.Contains(r.Report, x => x.Status == ImportStatus.Skipped && x.Item.StartsWith("FX 7"));
    }

    [Fact]
    public void Matrices_main_mono_dcas_and_mute_groups_come_across()
    {
        var m = Import().Mix;
        var lobby = Assert.Single(m.BusesOf(StripKind.Matrix));
        Assert.Equal("Lobby", lobby.Name);
        Assert.Equal(-3, m.Main.SendTo(lobby.Id)!.Level);
        Assert.Equal(-6, m.BusesOf(StripKind.Mix).First(b => b.Number == 3).SendTo(lobby.Id)!.Level);
        Assert.Equal(-1, m.Main.Fader);
        Assert.Equal(-4, m.Mono.Fader);
        Assert.Equal(MonoSource.Assigned, m.MainSettings.MonoFrom);
        var dca = Assert.Single(m.Controls, g => g.Mode == ControlMode.Vca);
        Assert.Equal("Drums", dca.Name);
        Assert.Equal(-2, dca.Fader);
        Assert.Equal(["ch1", "ch2"], dca.Members);
        var mg = Assert.Single(m.Controls, g => g.Mode == ControlMode.Mute);
        Assert.Equal(["ch1"], mg.Members);
        Assert.True(mg.Mute);
    }

    [Fact]
    public void Things_NEX_Audio_cannot_do_are_listed_not_hidden()
    {
        var r = Import();
        Assert.Contains(r.Report, x => x.Status == ImportStatus.Skipped && x.Item.StartsWith("Aux inputs"));
        Assert.Contains(r.Report, x => x.Status == ImportStatus.Skipped && x.Item == "Bus 5");
        Assert.True(r.Count(ImportStatus.Mapped) > 5);
    }

    [Fact]
    public void The_stream_mix_and_outputs_of_this_desk_are_kept()
    {
        var now = MixState.CreateDefault();
        now.Outputs[4].Source = "mix2";
        now.Stream.Fader = -7;
        var m = X32SceneFile.Import(X32SceneFile.Parse(Sunday), now).Mix;
        Assert.Equal("mix2", m.Outputs[4].Source);
        Assert.Equal(-7, m.Stream.Fader);
    }

    [Fact]
    public void An_exported_scene_reads_back_the_same()
    {
        var first = Import().Mix;
        var (text, report) = X32SceneFile.Export(first, "Round trip");
        Assert.StartsWith("#4.0# \"Round trip\"", text);
        Assert.Contains("/ch/01/config \"Kick In\" 1 RD 1", text);
        Assert.Contains(report, x => x.Area == "Effects");
        var again = X32SceneFile.Import(X32SceneFile.Parse(text), MixState.CreateDefault()).Mix;
        foreach (var (a, b) in first.Channels.Zip(again.Channels))
        {
            Assert.Equal(a.Name, b.Name);
            if (a.Colour.Length > 0) Assert.Equal(a.Colour, b.Colour);
            Assert.Equal(a.Input, b.Input);
            Assert.Equal(a.Fader, b.Fader, 1);
            Assert.Equal(a.Mute, b.Mute);
            Assert.Equal(a.Pan, b.Pan, 2);
            Assert.Equal(a.ToMono, b.ToMono);
            Assert.Equal(a.Hpf.On, b.Hpf.On);
            Assert.Equal(a.Gate.On, b.Gate.On);
            Assert.Equal(a.Comp.On, b.Comp.On);
            Assert.Equal(a.Comp.Threshold, b.Comp.Threshold, 1);
            Assert.Equal(a.Linked, b.Linked);
            Assert.Equal(a.Sends.Count, b.Sends.Count);
        }
        Assert.Equal(first.BusesOf(StripKind.Mix).Select(b => (b.Id, b.Name, b.Stereo)), again.BusesOf(StripKind.Mix).Select(b => (b.Id, b.Name, b.Stereo)));
        Assert.Equal(first.Controls.Select(g => (g.Mode, g.Name, string.Join(",", g.Members))), again.Controls.Select(g => (g.Mode, g.Name, string.Join(",", g.Members))));
        Assert.Equal("reverb", again.BusesOf(StripKind.Fx).Single().Rack[0].Type);
    }

    [Theory]
    [InlineData("%00000001", 1, true)]
    [InlineData("%00000001", 2, false)]
    [InlineData("%10000000", 8, true)]
    [InlineData("%000010", 2, true)]
    public void Group_masks_count_from_the_right(string mask, int n, bool set) => Assert.Equal(set, X32SceneFile.Bit(mask, n));
}

/// <summary>Bringing an X32 scene into the running desk: a backup first, and the file kept as it was.</summary>
public class X32SceneDeskTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-scn-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
        try { Directory.Delete(_dir + "-usb", true); } catch { }
    }

    [Fact]
    public void Applying_a_scene_backs_up_first_keeps_the_file_and_takes_the_mix()
    {
        Directory.CreateDirectory(_dir + "-usb");
        var scn = Path.Combine(_dir + "-usb", "Sunday.scn");
        File.WriteAllText(scn, X32SceneFileTests.Sunday);
        using var desk = new Nexora.Audio.Engine.Desk(_dir, launcher: new Nexora.Audio.Plugins.InProcessHostLauncher(), network: false);
        var result = X32SceneFile.Import(X32SceneFile.Parse(File.ReadAllText(scn)), desk.Mix);

        var backup = desk.ApplyX32Scene(result.Mix, scn, result.SceneName, "Test");

        Assert.NotNull(backup);
        Assert.True(File.Exists(backup));
        Assert.Contains("before X32 scene", Path.GetFileName(backup));
        var kept = Assert.Single(Directory.GetFiles(desk.X32ScenesDir));
        Assert.Equal(X32SceneFileTests.Sunday, File.ReadAllText(kept));
        Assert.Equal("Kick In", desk.Mix.Channels[0].Name);
        Assert.Equal("Hall", Assert.Single(desk.Mix.BusesOf(StripKind.Fx)).Name);
        Assert.Equal(X32SceneFileTests.Sunday, File.ReadAllText(scn));
    }
}
