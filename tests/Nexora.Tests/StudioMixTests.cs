using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 3: Studio's own mix, a copy of the desk fed by the tracks.</summary>
public class StudioMixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-mix-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string? A(string k, Dictionary<string, string> d) => d.GetValueOrDefault(k);

    /// <summary>Records channels 1 and 2 (steady 0.2) with the desk set up: channel 2 at -6 dB and muted, channel 1 panned left.</summary>
    private Desk Recorded()
    {
        var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        desk.Change(m =>
        {
            m.Channels[0].Fader = 0;
            m.Channels[0].Pan = -0.5;
            m.Channels[1].Fader = -6;
            m.Channels[1].Mute = true;
            m.Channels[2].Input = 9; // a channel fed from another card input on the desk
            return true;
        });
        desk.Tape.Configure(x => x with { Armed = [1, 2, 3], RecordMain = false });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < 400; b++)
        {
            Array.Fill(core.In[0], 0.2f);
            Array.Fill(core.In[1], 0.2f);
            Array.Fill(core.In[8], 0.2f);
            core.Process(64);
        }
        Thread.Sleep(50);
        desk.StopRecording();
        return desk;
    }

    [Fact]
    public void Start_from_the_desk_copies_the_mix_as_it_was_but_unmuted_and_fed_by_the_tracks()
    {
        using var desk = Recorded();
        // The desk changes after the recording began: Studio still starts from how it was.
        desk.Change(m =>
        {
            m.Channels[0].Fader = -20;
            return true;
        });
        Assert.False(desk.Studio.Status.HasMix);
        desk.StudioOp("mix.start", k => A(k, new() { ["from"] = "snapshot" }));
        Assert.True(desk.Studio.Status.HasMix);
        var s = desk.Studio.Session!;
        var m = StudioMix.Read(s)!;
        Assert.Equal(0, m.Channels[0].Fader);
        Assert.False(m.Channels[1].Mute);
        Assert.Equal(3, m.Channels[2].Input); // channel 3 now listens to Studio's track 3
        Assert.Equal(-6, s.Track("t2")!.GainDb);
        Assert.Equal(-0.5, s.Track("t1")!.Pan);
        Assert.Equal("Start from the desk", desk.Studio.Status.UndoLabel);
        desk.StudioOp("undo", _ => null);
        Assert.False(desk.Studio.Status.HasMix);
    }

    [Fact]
    public void Levels_move_together_on_the_track_and_on_the_mix()
    {
        using var desk = Recorded();
        desk.StudioOp("mix.start", k => A(k, new() { ["from"] = "snapshot" }));
        desk.StudioEdit("track.gain", "t1", "-9");
        Assert.Equal(-9, StudioMix.Read(desk.Studio.Session!)!.Channels[0].Fader);
        desk.StudioOp("mix.set", k => A(k, new() { ["path"] = "ch1.fader", ["value"] = "-3" }));
        Assert.Equal(-3, desk.Studio.Session!.Track("t1")!.GainDb);
        desk.StudioOp("mix.set", k => A(k, new() { ["path"] = "ch1.eq.on", ["value"] = "false" }));
        Assert.False(StudioMix.Read(desk.Studio.Session!)!.Channels[0].Eq.On);
        desk.StudioOp("mix.rack.add", k => A(k, new() { ["strip"] = "ch1", ["type"] = "comp" }));
        var rack = StudioMix.Read(desk.Studio.Session!)!.Channels[0].Rack;
        Assert.Single(rack);
        desk.StudioOp("mix.rack.remove", k => A(k, new() { ["strip"] = "ch1", ["item"] = rack[0].Id }));
        Assert.Empty(StudioMix.Read(desk.Studio.Session!)!.Channels[0].Rack);
        // Nothing reached the live desk.
        Assert.Empty(desk.Mix.Channels[0].Rack);
        desk.StudioOp("mix.off", _ => null);
        Assert.False(desk.Studio.Status.HasMix);
    }

    [Fact]
    public void Studio_plays_through_its_own_mix()
    {
        using var desk = Recorded();
        desk.StudioOp("mix.start", k => A(k, new() { ["from"] = "snapshot" }));
        var s = desk.Studio.Session!;
        var (dir, take) = desk.Tape.Find(s.TakeId)!.Value;

        double Level(StudioSession session)
        {
            var engine = new MixEngine(32, 32, 1024, 48000);
            engine.Load(StudioMix.Read(session)!);
            using var r = new StudioRenderer(dir, take, session) { Mix = engine };
            var l = new float[1024];
            var rr = new float[1024];
            // Let the faders settle, then measure.
            for (var i = 0; i < 4; i++) r.Render(i * 1024, 1024, l, rr);
            return l.Concat(rr).Max(Math.Abs);
        }

        var all = Level(s);
        Assert.True(all > 0.1, $"level {all}");
        // Mute every track but channel 1, then pull channel 1 down 6 dB on Studio's mix.
        foreach (var t in s.Tracks.Where(t => t.Id != "t1")) t.Mute = true;
        var one = Level(s);
        var m = StudioMix.Read(s)!;
        m.Channels[0].Fader = -6;
        StudioMix.Write(s, m);
        var down = Level(s);
        Assert.InRange(down / one, 0.45, 0.56);
    }

    [Fact]
    public void A_recording_brought_in_from_another_PC_can_start_from_the_desk_too()
    {
        string exported;
        using (var desk = Recorded())
        {
            var folders = desk.Tape.Export([desk.Studio.Status.TakeId!], Path.Combine(_dir, "usb")).GetAwaiter().GetResult();
            exported = folders[0];
        }
        using var office = new Desk(Path.Combine(_dir, "office"), launcher: new InProcessHostLauncher(), network: false);
        var t = office.Tape.Import(exported);
        office.Studio.Open(t.Id);
        office.StudioOp("mix.start", k => A(k, new() { ["from"] = "snapshot" }));
        Assert.Equal(-6, office.Studio.Session!.Track("t2")!.GainDb);
    }
}
