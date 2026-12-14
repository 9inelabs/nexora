using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 2: cutting, trimming, moving, fades, crossfades, deleting, strip silence and undo.</summary>
public class StudioEditTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-edit-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Two tracks of 10 s at 48 kHz, one clip each, and a marker at 6 s.</summary>
    private static StudioSession Session()
    {
        var s = new StudioSession { SampleRate = 48000, SourceFrames = 480000 };
        for (var n = 1; n <= 2; n++)
        {
            var t = new StudioTrack { Id = "t" + n, Input = n, Name = "Ch " + n };
            t.Clips.Add(new StudioClip { Id = "c" + n, Source = n, Start = 0, Offset = 0, Length = 480000 });
            s.Tracks.Add(t);
        }
        s.Markers.Add(new StudioMarker { Id = "m1", Name = "Sermon", Frame = 288000 });
        return s;
    }

    [Fact]
    public void Split_cuts_clips_where_asked_and_keeps_the_sound_in_place()
    {
        var s = Session();
        Assert.True(StudioOps.Split(s, 96000, trackIds: ["t1"]));
        var c = s.Track("t1")!.Clips;
        Assert.Equal(2, c.Count);
        Assert.Equal((0L, 0L, 96000L), (c[0].Start, c[0].Offset, c[0].Length));
        Assert.Equal((96000L, 96000L, 384000L), (c[1].Start, c[1].Offset, c[1].Length));
        Assert.Single(s.Track("t2")!.Clips);
        // No tracks named: every track.
        Assert.True(StudioOps.Split(s, 200000));
        Assert.Equal(3, s.Track("t1")!.Clips.Count);
        Assert.Equal(2, s.Track("t2")!.Clips.Count);
        Assert.Equal(s.Tracks.SelectMany(t => t.Clips).Count(), s.Tracks.SelectMany(t => t.Clips).Select(x => x.Id).Distinct().Count());
        Assert.False(StudioOps.Split(s, 0));
    }

    [Fact]
    public void Trimming_moves_an_edge_but_never_past_the_recording()
    {
        var s = Session();
        Assert.True(StudioOps.TrimStart(s, "c1", 48000));
        var c = s.Track("t1")!.Clips[0];
        Assert.Equal((48000L, 48000L, 432000L), (c.Start, c.Offset, c.Length));
        // Back out further than the file goes: stops at the file's start.
        StudioOps.TrimStart(s, "c1", -5000);
        Assert.Equal((0L, 0L), (c.Start, c.Offset));
        StudioOps.TrimEnd(s, "c1", 240000);
        Assert.Equal(240000, c.Length);
        StudioOps.TrimEnd(s, "c1", 999999);
        Assert.Equal(480000, c.Length);
        // Never shorter than the shortest clip.
        StudioOps.TrimEnd(s, "c1", 10);
        Assert.Equal(StudioOps.MinLength, c.Length);
    }

    [Fact]
    public void A_moved_clip_covers_what_it_lands_on()
    {
        var s = Session();
        StudioOps.Split(s, 96000, trackIds: ["t1"]);
        StudioOps.Split(s, 192000, trackIds: ["t1"]);
        var mid = s.Track("t1")!.Clips[1].Id;
        Assert.True(StudioOps.Move(s, [mid], 48000));
        var c = s.Track("t1")!.Clips;
        Assert.Equal([0L, 144000L, 240000L], c.Select(x => x.Start));
        Assert.Equal([96000L, 96000L, 240000L], c.Select(x => x.Length));
        // Earlier than the start is not possible.
        StudioOps.Move(s, [c[0].Id], -100000);
        Assert.Equal(0, s.Track("t1")!.Clips[0].Start);
        // Onto another track.
        Assert.True(StudioOps.Move(s, [mid], 0, "t2"));
        Assert.Contains(s.Track("t2")!.Clips, x => x.Id == mid);
        Assert.DoesNotContain(s.Track("t1")!.Clips, x => x.Id == mid);
        Assert.Equal(3, s.Track("t2")!.Clips.Count); // t2's clip was cut either side of it
    }

    [Fact]
    public void Fades_and_crossfades_stay_inside_the_clips()
    {
        var s = Session();
        Assert.True(StudioOps.SetFades(s, "c1", 4800, 9600));
        var c = s.Track("t1")!.Clips[0];
        Assert.Equal((4800L, 9600L), (c.FadeIn, c.FadeOut));
        StudioOps.SetFades(s, "c1", 999999, null);
        Assert.Equal(480000, c.FadeIn + c.FadeOut);

        var x = Session();
        StudioOps.Split(x, 240000, trackIds: ["t1"]);
        var a = x.Track("t1")!.Clips[0];
        var b = x.Track("t1")!.Clips[1];
        Assert.True(StudioOps.Crossfade(x, a.Id, 9600));
        Assert.Equal(244800, a.End);
        Assert.Equal(235200, b.Start);
        Assert.Equal(9600, a.FadeOut);
        Assert.Equal(9600, b.FadeIn);
        // The sound under the blend is the same part of the recording on both sides.
        Assert.Equal(b.Start - b.Offset, a.Start - a.Offset);
        Assert.True(StudioOps.Crossfade(x, a.Id, 0));
        Assert.Equal(a.End, b.Start);
        Assert.Equal(0, a.FadeOut);
    }

    [Fact]
    public void Deleting_a_stretch_can_close_the_gap_and_moves_the_markers()
    {
        var s = Session();
        Assert.True(StudioOps.DeleteRange(s, 96000, 192000, null, closeGap: true));
        foreach (var t in s.Tracks)
        {
            Assert.Equal(2, t.Clips.Count);
            Assert.Equal(96000, t.Clips[0].End);
            Assert.Equal(96000, t.Clips[1].Start);
            Assert.Equal(192000, t.Clips[1].Offset); // the sound after the gap, moved up
            Assert.True(t.Clips[0].FadeOut > 0 && t.Clips[1].FadeIn > 0);
        }
        Assert.Equal(192000, s.Markers[0].Frame);
        Assert.Equal(384000, s.Length);

        var k = Session();
        Assert.True(StudioOps.DeleteRange(k, 96000, 192000, ["t2"], closeGap: false));
        Assert.Single(k.Track("t1")!.Clips);
        Assert.Equal(192000, k.Track("t2")!.Clips[1].Start);
        Assert.Equal(288000, k.Markers[0].Frame);
    }

    [Fact]
    public void Strip_silence_keeps_only_the_sound_with_a_little_either_side()
    {
        var s = Session();
        // 10 s of overview: sound from 2 s to 4 s and 7 s to 8 s, silence elsewhere.
        var per = Peaks.FramesPerPeak;
        var peaks = new byte[480000 / per + 1];
        for (var k = 0; k < peaks.Length; k++)
        {
            var t = k * per / 48000.0;
            peaks[k] = (byte)(t is >= 2 and < 4 or >= 7 and < 8 ? 200 : 2);
        }
        Assert.True(StudioOps.StripSilence(s, ["t1"], c => c.Source == 1 ? peaks : null, -45, 1.0, 0.1));
        var c = s.Track("t1")!.Clips;
        Assert.Equal(2, c.Count);
        Assert.InRange(c[0].Start / 48000.0, 1.88, 1.92);
        Assert.InRange(c[0].End / 48000.0, 4.08, 4.12);
        Assert.InRange(c[1].Start / 48000.0, 6.88, 6.92);
        Assert.Equal(c[1].Start, c[1].Offset);
        Assert.Single(s.Track("t2")!.Clips);
    }

    [Fact]
    public async Task Edits_undo_and_redo_on_the_desk_and_are_refused_while_recording()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        desk.Tape.Configure(x => x with { Armed = [1, 2], RecordMain = false });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < 300; b++)
        {
            Array.Fill(core.In[0], 0.2f);
            core.Process(64);
        }
        Assert.Throws<InvalidOperationException>(() => desk.StudioOp("split", a => a == "at" ? "0.1" : null));
        await Task.Delay(50);
        desk.StopRecording();

        string? Args(string k, Dictionary<string, string> d) => d.GetValueOrDefault(k);
        desk.StudioOp("split", k => Args(k, new() { ["at"] = "0.2" }));
        Assert.Equal(2, desk.Studio.Session!.Track("t1")!.Clips.Count);
        Assert.Equal("Cut", desk.Studio.Status.UndoLabel);
        // Three level moves in a row are one undo step.
        desk.StudioEdit("track.gain", "t1", "-3");
        desk.StudioEdit("track.gain", "t1", "-6");
        desk.StudioEdit("track.gain", "t1", "-9");
        Assert.Equal("Track level", desk.Studio.Status.UndoLabel);
        desk.StudioOp("undo", _ => null);
        Assert.Equal(0, desk.Studio.Session!.Track("t1")!.GainDb);
        desk.StudioOp("undo", _ => null);
        Assert.Single(desk.Studio.Session!.Track("t1")!.Clips);
        Assert.Equal("Cut", desk.Studio.Status.RedoLabel);
        desk.StudioOp("redo", _ => null);
        Assert.Equal(2, desk.Studio.Session!.Track("t1")!.Clips.Count);
        // The change is saved beside the recording.
        Assert.Equal(2, StudioSession.Load(desk.Studio.Status.Dir!)!.Track("t1")!.Clips.Count);
        // A new change clears what could be redone.
        desk.StudioOp("undo", _ => null);
        desk.StudioOp("delete", k => Args(k, new() { ["clips"] = "c1" }));
        Assert.Null(desk.Studio.Status.RedoLabel);
    }
}
