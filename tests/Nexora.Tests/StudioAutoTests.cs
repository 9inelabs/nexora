using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 7: volume and pan automation lanes.</summary>
public class StudioAutoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-auto-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string? A(string k, Dictionary<string, string> d) => d.GetValueOrDefault(k);

    private static void Fill(EngineCore core)
    {
        for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], (ch + 1) / 10f);
    }

    /// <summary>Records channels 1 to 3 (each a steady c / 10) and the main mix, then opens it in Studio.</summary>
    private static (EngineCore Core, Take Take) Record(Desk desk, int blocks = 200)
    {
        desk.Tape.Configure(s => s with { Armed = [1, 2, 3], RecordMain = true });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        var take = desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < blocks; b++)
        {
            Fill(core);
            core.Process(64);
        }
        Thread.Sleep(50);
        desk.StopRecording();
        return (core, take);
    }

    private static List<AutoPoint> Lane(params (long Frame, double Value)[] points) =>
        points.Select(p => new AutoPoint { Frame = p.Frame, Value = p.Value }).ToList();

    [Fact]
    public void A_lane_holds_before_and_after_its_points_and_runs_straight_between()
    {
        var lane = Lane((1000, -10), (2000, 0), (3000, 0));
        Assert.Equal(-10, StudioAuto.At(lane, 0, 5));
        Assert.Equal(-5, StudioAuto.At(lane, 1500, 5), 6);
        Assert.Equal(0, StudioAuto.At(lane, 2500, 5));
        Assert.Equal(0, StudioAuto.At(lane, 99999, 5));
        Assert.Equal(5, StudioAuto.At([], 1500, 5));

        // Points from the screen: seconds, put in order, kept inside the limits; broken ones dropped.
        var parsed = StudioAuto.Parse("1:-3, 0.5:20, x:1, 2:-200", 48000, StudioTrack.MinDb, StudioTrack.MaxDb);
        Assert.Equal([24000L, 48000, 96000], parsed.Select(p => p.Frame));
        Assert.Equal([StudioTrack.MaxDb, -3, StudioTrack.MinDb], parsed.Select(p => p.Value));

        // Riding a fader replaces what the pass goes over, and keeps the rest.
        var ride = Lane((0, 0), (500, -3), (1500, -6), (5000, 0));
        StudioAuto.Write(ride, -1, 400, -12);
        StudioAuto.Write(ride, 400, 1600, -20);
        Assert.Equal([0L, 400, 1600, 5000], ride.Select(p => p.Frame));
        Assert.Equal([0, -12, -20, 0], ride.Select(p => p.Value));

        // Moving a clip takes its stretch of the lanes with it; taking out a stretch closes the gap.
        var t = new StudioTrack { Id = "t1" };
        t.Volume.AddRange(Lane((100, -1), (1000, -2), (2000, -3)));
        StudioAuto.Shift(t, 900, 1100, 1000);
        Assert.Equal([100L, 2000], t.Volume.Select(p => p.Frame));
        Assert.Equal([-1, -2], t.Volume.Select(p => p.Value));
        StudioAuto.CloseGap(t.Volume, 50, 150);
        Assert.Equal([1900L], t.Volume.Select(p => p.Frame));
    }

    [Fact]
    public void Volume_and_pan_lanes_play_in_place_of_the_track_level_and_pan_and_folder_lanes_add_on()
    {
        var s = new StudioSession { SampleRate = 48000 };
        var t = new StudioTrack { Id = "t1", GainDb = -3, Pan = 0.5 };
        s.Tracks.Add(t);
        Assert.Equal(-3, StudioAuto.GainDb(s, t, 0));
        t.Volume.AddRange(Lane((0, -10), (100, -20)));
        t.VolumeOn = false;
        t.PanOn = false;
        Assert.Equal(-3, StudioAuto.GainDb(s, t, 50)); // lane off
        t.VolumeOn = true;
        Assert.Equal(-15, StudioAuto.GainDb(s, t, 50), 6);
        t.PanAuto.AddRange(Lane((0, -1)));
        Assert.Equal(0.5, StudioAuto.Pan(t, 0));
        t.PanOn = true;
        Assert.Equal(-1, StudioAuto.Pan(t, 0));

        var f = s.Folder(StudioGroups.NewFolder(s, "Band", ["t1"]))!;
        f.GainDb = -2;
        Assert.Equal(-17, StudioAuto.GainDb(s, t, 50), 6);
        f.Volume.AddRange(Lane((0, -6)));
        f.VolumeOn = true;
        Assert.Equal(-21, StudioAuto.GainDb(s, t, 50), 6);

        // Saved and read back, lanes come in order and inside the limits.
        t.Volume.Add(new AutoPoint { Frame = 10, Value = 400 });
        Directory.CreateDirectory(_dir);
        s.Save(_dir);
        var back = StudioSession.Load(_dir)!;
        Assert.Equal([0L, 10, 100], back.Track("t1")!.Volume.Select(p => p.Frame));
        Assert.Equal(StudioTrack.MaxDb, back.Track("t1")!.Volume[1].Value);
        Assert.True(back.Track("t1")!.PanOn);
        Assert.True(back.Folders[0].VolumeOn);
    }

    [Fact]
    public void On_the_desk_lanes_are_drawn_switched_and_undone_and_what_plays_follows_them()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        var (_, take) = Record(desk);
        desk.StudioOp("auto.set", k => A(k, new() { ["track"] = "t1", ["lane"] = "volume", ["points"] = "0:-6" }));
        // Dragging a point sends the lane again: still one undo step.
        desk.StudioOp("auto.set", k => A(k, new() { ["track"] = "t1", ["lane"] = "volume", ["points"] = "0:-6,1:-6" }));
        desk.StudioOp("auto.on", k => A(k, new() { ["track"] = "t1", ["lane"] = "volume", ["value"] = "true" }));
        desk.StudioOp("auto.set", k => A(k, new() { ["track"] = "t3", ["lane"] = "pan", ["points"] = "0:-1" }));
        desk.StudioOp("auto.on", k => A(k, new() { ["track"] = "t3", ["lane"] = "pan", ["value"] = "true" }));
        var s = desk.Studio.Session!;
        Assert.Equal(2, s.Track("t1")!.Volume.Count);
        Assert.Equal(0, s.Track("t1")!.GainDb);

        using (var r = new StudioRenderer(desk.Studio.Status.Dir!, take, s))
        {
            var l = new float[256];
            var rr = new float[256];
            r.Render(1000, 256, l, rr);
            r.Render(1256, 256, l, rr);
            // Channel 1 down 6 dB by its lane; channel 3 hard left by its lane, so not in the right side at all.
            Assert.Equal(0.1f * StudioRenderer.Db(-6) + 0.2f, rr[100], 3);
            Assert.True(l[100] > rr[100] + 0.25f);
        }

        // Switch the volume lane off: the track's own level again. Undo puts it back on.
        desk.StudioOp("auto.on", k => A(k, new() { ["track"] = "t1", ["lane"] = "volume", ["value"] = "false" }));
        Assert.Equal("Volume lane off", desk.Studio.Status.UndoLabel);
        Assert.False(desk.Studio.Session!.Track("t1")!.VolumeOn);
        desk.StudioOp("undo", _ => null);
        Assert.True(desk.Studio.Session!.Track("t1")!.VolumeOn);

        // Clear empties the lane; undo brings the points back.
        desk.StudioOp("auto.clear", k => A(k, new() { ["track"] = "t3", ["lane"] = "pan" }));
        Assert.Empty(desk.Studio.Session!.Track("t3")!.PanAuto);
        desk.StudioOp("undo", _ => null);
        Assert.Single(desk.Studio.Session!.Track("t3")!.PanAuto);

        // A folder has a volume lane too (no pan lane).
        desk.StudioOp("folder.new", k => A(k, new() { ["name"] = "Band", ["tracks"] = "t1,t2" }));
        var f = desk.Studio.Session!.Folders.Single().Id;
        desk.StudioOp("auto.set", k => A(k, new() { ["folder"] = f, ["lane"] = "volume", ["points"] = "0:-3" }));
        Assert.Single(desk.Studio.Session!.Folders[0].Volume);
        desk.StudioOp("auto.set", k => A(k, new() { ["folder"] = f, ["lane"] = "pan", ["points"] = "0:1" }));
        Assert.Equal("Volume lane", desk.Studio.Status.UndoLabel);
        Assert.Throws<InvalidOperationException>(() => desk.StudioOp("auto.wobble", _ => null));
    }

    [Fact]
    public void Moving_or_taking_out_audio_takes_the_lanes_with_it()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        Record(desk);
        desk.StudioOp("auto.set", k => A(k, new() { ["track"] = "t1", ["lane"] = "volume", ["points"] = "0.1:-6,0.2:-12" }));
        var c = desk.Studio.Session!.Track("t1")!.Clips[0];
        desk.StudioOp("move", k => A(k, new() { ["clips"] = c.Id, ["delta"] = "1" }));
        var lane = desk.Studio.Session!.Track("t1")!.Volume;
        Assert.Equal([52800L, 57600], lane.Select(p => p.Frame));
    }

    [Fact]
    public void Riding_a_fader_while_Studio_plays_writes_the_lane_and_leaves_the_track_level_alone()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        var (core, _) = Record(desk, blocks: 3000);
        desk.Studio.SetOutput(30);
        // Not playing: an ordinary level change.
        desk.StudioEdit("track.gain", "t1", "-2", write: true);
        Assert.Equal(-2, desk.Studio.Session!.Track("t1")!.GainDb);
        Assert.Empty(desk.Studio.Session!.Track("t1")!.Volume);

        desk.Studio.Play();
        void Run(int blocks)
        {
            for (var b = 0; b < blocks; b++)
            {
                Thread.Sleep(1);
                Fill(core);
                core.Process(64);
            }
        }
        Run(150);
        Assert.True(desk.Studio.Status.Position > 0);
        desk.StudioEdit("track.gain", "t1", "-10", write: true);
        Run(150);
        desk.StudioEdit("track.gain", "t1", "-20", write: true);
        desk.StudioEdit("track.pan", "t2", "-0.5", write: true);
        var s = desk.Studio.Session!;
        var t = s.Track("t1")!;
        Assert.Equal(-2, t.GainDb);
        Assert.True(t.VolumeOn);
        Assert.Contains(t.Volume, p => p.Value == -10);
        Assert.Equal(-20, t.Volume[^1].Value);
        Assert.True(t.Volume[^1].Frame > t.Volume[0].Frame);
        Assert.True(s.Track("t2")!.PanOn);
        Assert.Equal(0, s.Track("t2")!.Pan);
        Assert.Equal(-0.5, s.Track("t2")!.PanAuto[^1].Value);
        desk.Studio.Stop();
        Assert.Equal("Write automation", desk.Studio.Status.UndoLabel);
    }
}
