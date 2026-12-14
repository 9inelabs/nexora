using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 1: the session layout, markers, waveform overviews and Studio's own playback.</summary>
public class StudioTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private Desk NewDesk() => new(_dir, launcher: new InProcessHostLauncher(), network: false);

    /// <summary>Channel c (from 1) carries a steady level of c / 10, so each track can be told apart in the mix.</summary>
    private static void Fill(EngineCore core)
    {
        for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], (ch + 1) / 10f);
    }

    private static (EngineCore Core, Take Take) Record(Desk desk, int blocks = 200, Action<int>? each = null)
    {
        desk.Tape.Configure(s => s with { Armed = [1, 2, 3], RecordMain = true });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        var take = desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < blocks; b++)
        {
            Fill(core);
            core.Process(64);
            each?.Invoke(b);
        }
        // Let the disk thread catch up with what was handed to it, so the markers land where expected.
        Thread.Sleep(50);
        desk.StopRecording();
        return (core, take);
    }

    [Fact]
    public void Stopping_a_recording_opens_it_in_Studio_with_a_track_per_channel()
    {
        using var desk = NewDesk();
        var (_, take) = Record(desk);
        var st = desk.Studio.Status;
        Assert.Equal(StudioState.Stopped, st.State);
        Assert.Equal(take.Id, st.TakeId);
        var s = desk.Studio.Session!;
        Assert.Equal([1, 2, 3, 0], s.Tracks.Select(t => t.Input));
        // The main mix is there to compare against, quiet to start with.
        Assert.True(s.Tracks.Single(t => t.Input == 0).Mute);
        Assert.All(s.Tracks, t => Assert.Single(t.Clips));
        Assert.All(s.Tracks, t => Assert.Equal(200 * 64, t.Clips[0].Length));
        Assert.True(File.Exists(Path.Combine(st.Dir!, StudioSession.FileName)));
        Assert.True(File.Exists(Path.Combine(st.Dir!, Desk.DeskSnapshotFile)));
    }

    [Fact]
    public void Markers_dropped_while_recording_land_where_the_recording_had_got_to()
    {
        using var desk = NewDesk();
        Record(desk, each: b =>
        {
            if (b == 49) desk.StudioMarker("Worship", "worship");
            if (b == 149) desk.StudioMarker("", "word");
        });
        var s = desk.Studio.Session!;
        Assert.Equal(2, s.Markers.Count);
        Assert.Equal("Worship", s.Markers[0].Name);
        Assert.Equal(50 * 64, s.Markers[0].Frame);
        Assert.Equal("Marker 2", s.Markers[1].Name);
        Assert.Equal("word", s.Markers[1].Kind);
        Assert.Equal(150 * 64, s.Markers[1].Frame);
    }

    [Fact]
    public void The_recorder_writes_waveform_overviews_as_it_goes()
    {
        using var desk = NewDesk();
        var (_, take) = Record(desk, blocks: 800);
        var dir = desk.Studio.Status.Dir!;
        var kick = Path.Combine(dir, take.Tracks.First(t => t.Input == 1).File);
        var peaks = Peaks.Read(kick);
        Assert.Equal(800 * 64 / Peaks.FramesPerPeak, peaks.Length);
        // Channel 1 sits at 0.1, stored square-root scaled.
        Assert.All(peaks, p => Assert.Equal(Peaks.Encode(0.1f), p));
        Assert.False(Peaks.NeedsBuilding(kick));

        // A file that has none (brought in from elsewhere) gets one built.
        File.Delete(Peaks.PathFor(kick));
        Assert.True(Peaks.NeedsBuilding(kick));
        Peaks.Build(kick);
        Assert.Equal(peaks, Peaks.Read(kick));
    }

    [Fact]
    public void Mute_solo_level_and_pan_shape_what_Studio_plays()
    {
        using var desk = NewDesk();
        var (_, take) = Record(desk, blocks: 50);
        var dir = desk.Studio.Status.Dir!;
        var s = StudioSession.Load(dir)!;
        using var r = new StudioRenderer(dir, take, s);
        var l = new float[256];
        var rr = new float[256];

        // Channels 1 to 3 (0.1 + 0.2 + 0.3), panned centre; the main mix starts muted.
        r.Render(1000, 256, l, rr);
        Assert.Equal(0.6f, l[200], 3);
        Assert.Equal(0.6f, rr[200], 3);

        // Solo channel 2: only it plays (after the first block, which glides to the new levels).
        s.Track("t2")!.Solo = true;
        r.Session = s;
        r.Render(1256, 256, l, rr);
        r.Render(1512, 256, l, rr);
        Assert.Equal(0.2f, l[100], 3);

        // Down 6 dB and hard left.
        s.Track("t2")!.GainDb = -6;
        s.Track("t2")!.Pan = -1;
        r.Session = s;
        r.Render(1768, 256, l, rr);
        r.Render(2024, 256, l, rr);
        Assert.Equal(0.2f * StudioRenderer.Db(-6) * MathF.Sqrt(2), l[100], 3);
        Assert.Equal(0f, rr[100], 4);

        // Muting the soloed track leaves nothing.
        s.Track("t2")!.Mute = true;
        r.Session = s;
        r.Render(2280, 256, l, rr);
        r.Render(2536, 256, l, rr);
        Assert.All(l, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void A_clip_plays_its_part_of_the_file_at_its_place_on_the_timeline()
    {
        using var desk = NewDesk();
        var (_, take) = Record(desk, blocks: 50);
        var dir = desk.Studio.Status.Dir!;
        var s = StudioSession.Load(dir)!;
        foreach (var t in s.Tracks) t.Mute = t.Input != 1;
        var c = s.Track("t1")!.Clips[0];
        c.Start = 1000;
        c.Offset = 500;
        c.Length = 1000;
        using var r = new StudioRenderer(dir, take, s);
        var l = new float[3000];
        var rr = new float[3000];
        r.Render(0, 3000, l, rr);
        Assert.Equal(0f, l[999]);
        Assert.Equal(0.1f, l[1000], 4);
        Assert.Equal(0.1f, l[1999], 4);
        Assert.Equal(0f, l[2000]);
    }

    [Fact]
    public void Fades_start_and_end_in_silence()
    {
        var c = new StudioClip { Length = 1000, FadeIn = 100, FadeOut = 200 };
        Assert.True(StudioRenderer.Fade(c, 0) < 0.02f);
        Assert.Equal(1f, StudioRenderer.Fade(c, 500), 4);
        Assert.True(StudioRenderer.Fade(c, 999) < 0.01f);
        Assert.True(StudioRenderer.Fade(c, 50) < StudioRenderer.Fade(c, 90));
    }

    [Fact]
    public void Studio_plays_on_its_own_pair_of_outputs_and_leaves_the_others_alone()
    {
        using var desk = NewDesk();
        var (core, _) = Record(desk, blocks: 2000);
        Assert.Throws<InvalidOperationException>(() => desk.Studio.Play()); // no outputs picked yet
        desk.Studio.SetOutput(30);
        desk.Studio.Play();
        Assert.True(desk.Studio.Playing);
        // Give Studio's own thread a moment to read ahead.
        var waited = 0;
        while (waited++ < 200)
        {
            Thread.Sleep(5);
            Fill(core);
            core.Process(64);
            if (core.Out[30][10] != 0) break;
        }
        Fill(core);
        core.Process(64);
        Assert.Equal(0.6f, core.Out[30][10], 3);
        Assert.Equal(0.6f, core.Out[31][10], 3);
        Assert.True(desk.Studio.Status.Position > 0);

        // Recording stops Studio straight away, and Studio will not play while the desk records.
        desk.StartRecording("Second", "Test");
        Assert.False(desk.Studio.Playing);
        Assert.Throws<InvalidOperationException>(() => desk.Studio.Play());
        Assert.Throws<InvalidOperationException>(() => desk.StudioEdit("track.mute", "t1", "true"));
        desk.StopRecording();
    }

    [Fact]
    public void Changes_are_saved_beside_the_recording_and_read_back()
    {
        using var desk = NewDesk();
        Record(desk, blocks: 50);
        var st = desk.Studio.Status;
        desk.StudioEdit("track.gain", "t1", "-4.5");
        desk.StudioEdit("track.mute", "t2", "true");
        desk.StudioMarker("Sermon", "word", 0.5);
        var id = desk.Studio.Session!.Markers.Single().Id;
        desk.StudioEdit("marker.name", id, "Sermon starts");
        var back = StudioSession.Load(st.Dir!)!;
        Assert.Equal(-4.5, back.Track("t1")!.GainDb);
        Assert.True(back.Track("t2")!.Mute);
        Assert.Equal("Sermon starts", back.Markers.Single().Name);
        Assert.Equal(24000, back.Markers.Single().Frame);
        Assert.True(back.Rev > st.Rev);

        // Opening it again keeps the changes rather than laying it out afresh.
        desk.Studio.Close();
        desk.Studio.Open(st.TakeId!);
        Assert.Equal(-4.5, desk.Studio.Session!.Track("t1")!.GainDb);
    }

    [Fact]
    public async Task An_exported_recording_opens_on_another_PC_with_its_channels_markers_and_levels()
    {
        string exported;
        using (var desk = NewDesk())
        {
            var (_, take) = Record(desk, each: b => { if (b == 99) desk.StudioMarker("Sermon", "word"); });
            desk.StudioEdit("track.gain", "t2", "-6");
            var folders = await desk.Tape.Export([take.Id], Path.Combine(_dir, "usb"));
            exported = Assert.Single(folders);
            Assert.True(File.Exists(Path.Combine(exported, Multitrack.ExportCardFile)));
        }

        var other = Path.Combine(_dir, "office-pc");
        using var office = new Desk(other, launcher: new InProcessHostLauncher(), network: false);
        var imported = office.Tape.Import(exported);
        office.Studio.Open(imported.Id);
        var s = office.Studio.Session!;
        Assert.Equal(imported.Id, s.TakeId);
        Assert.Equal([1, 2, 3, 0], s.Tracks.Select(t => t.Input));
        Assert.Equal(-6, s.Track("t2")!.GainDb);
        var m = Assert.Single(s.Markers);
        Assert.Equal("Sermon", m.Name);
        Assert.Equal(100 * 64, m.Frame);
    }

    [Fact]
    public void Studio_opens_the_same_recording_again_after_a_restart()
    {
        string id;
        using (var desk = NewDesk())
        {
            var (_, take) = Record(desk);
            id = take.Id;
        }
        using (var again = NewDesk())
        {
            Assert.Equal(id, again.Studio.Status.TakeId);
            again.Studio.Close();
        }
        using var third = NewDesk();
        Assert.Equal(StudioState.Closed, third.Studio.Status.State);
    }
}
