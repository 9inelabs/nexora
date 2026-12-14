using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 5: recording takes in Studio (punch and loop), take lanes and the best take.</summary>
public class StudioTakeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-takes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string? A(string k, Dictionary<string, string> d) => d.GetValueOrDefault(k);

    private static StudioSession Session()
    {
        var s = new StudioSession { SampleRate = 48000, SourceFrames = 480000 };
        for (var n = 1; n <= 2; n++)
        {
            var t = new StudioTrack { Id = "t" + n, Input = n, Name = "Ch " + n };
            t.Clips.Add(new StudioClip { Id = "c" + n, Source = n, Start = 0, Offset = 0, Length = 480000 });
            s.Tracks.Add(t);
        }
        return s;
    }

    [Fact]
    public void Passes_line_up_with_what_was_heard()
    {
        // Played from 1 s, 10 ms round trip, 3 s recorded: kept from 1 s, starting 10 ms into the file.
        var r = new StudioRecording("studio-takes/01", [], 48000, 480);
        Assert.Equal([(48000L, 480L, 144000L - 480)], StudioTakes.Passes(r, 144000, 48000));
        // Punch from 2 s to 3 s.
        r = r with { PunchIn = 96000, PunchOut = 144000 };
        Assert.Equal([(96000L, 48480L, 48000L)], StudioTakes.Passes(r, 192000, 48000));
        // A loop from 2 s to 4 s, played from 0: three full times round, the fourth too short to keep.
        r = new StudioRecording("x", [], 0, 0, 96000, 192000);
        var p = StudioTakes.Passes(r, 96000 + 3 * 96000 + 20000, 48000);
        Assert.Equal([(96000L, 96000L, 96000L), (96000L, 192000L, 96000L), (96000L, 288000L, 96000L)], p);
        // Half the loop or more on the last time round: kept.
        p = StudioTakes.Passes(r, 96000 + 3 * 96000 + 60000, 48000);
        Assert.Equal(4, p.Count);
        Assert.Equal((96000L, 384000L, 60000L), p[3]);
    }

    [Fact]
    public void Placing_takes_keeps_the_original_and_plays_the_last_take()
    {
        var s = Session();
        var r = new StudioRecording("studio-takes/01", [(1, "studio-takes/01/01 Ch 1.wav", 400000L), (3, "studio-takes/01/03 Ch 3.wav", 400000L)], 0, 0, 96000, 192000);
        Assert.Equal(6, StudioTakes.Place(s, r, n => "Ch " + n));
        var t1 = s.Track("t1")!;
        Assert.Equal(["Original", "Take 1", "Take 2", "Take 3"], t1.Takes.Select(k => k.Name));
        Assert.True(t1.TakesOpen);
        // The track plays the original, then take 3 from 2 s to 4 s, then the original again.
        Assert.Equal(3, t1.Clips.Count);
        Assert.Equal((96000L, 96000L, "studio-takes/01/01 Ch 1.wav"), (t1.Clips[1].Start, t1.Clips[1].Length, t1.Clips[1].File));
        Assert.Equal(288000, t1.Clips[1].Offset);
        Assert.Null(t1.Clips[0].File);
        // Channel 3 had no track: one is made, before the main mix if there is one.
        var t3 = s.Tracks.Single(t => t.Input == 3);
        Assert.Equal("Ch 3", t3.Name);
        Assert.Equal(["Take 1", "Take 2", "Take 3"], t3.Takes.Select(k => k.Name));
        Assert.Single(t3.Clips);
        // Every clip id is its own.
        var ids = s.Tracks.SelectMany(t => t.Clips.Concat(t.Takes.SelectMany(k => k.Clips))).Select(c => c.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());

        // Best take: the first second of the loop from take 1.
        var take1 = t1.Takes[1].Id;
        Assert.True(StudioTakes.Use(s, "t1", take1, 96000, 144000));
        Assert.Equal(4, t1.Clips.Count);
        Assert.Equal((96000L, 48000L, 96000L), (t1.Clips[1].Start, t1.Clips[1].Length, t1.Clips[1].Offset));
        Assert.Equal((144000L, 48000L, 336000L), (t1.Clips[2].Start, t1.Clips[2].Length, t1.Clips[2].Offset));
        // The original whole: back to one clip.
        Assert.True(StudioTakes.Use(s, "t1", t1.Takes[0].Id));
        Assert.Single(t1.Clips);
        Assert.Null(t1.Clips[0].File);
        // Deleting takes down to the original alone leaves no takes.
        foreach (var k in t1.Takes.Skip(1).ToList()) Assert.True(StudioTakes.Delete(s, "t1", k.Id));
        Assert.Empty(t1.Takes);
        Assert.False(t1.TakesOpen);

        // Stopped part way round: the short last time round is kept as a take, but the last whole one plays.
        var s2 = Session();
        StudioTakes.Place(s2, new StudioRecording("x", [(1, "x/01.wav", 96000L + 3 * 96000 + 60000)], 0, 0, 96000, 192000), n => "Ch " + n);
        Assert.Equal(5, s2.Track("t1")!.Takes.Count);
        Assert.Equal(288000, s2.Track("t1")!.Clips.Single(c => c.File is not null).Offset);
    }

    /// <summary>Records channels 1 to 3 (each a steady c / 10) and opens it in Studio.</summary>
    private static EngineCore Record(Desk desk)
    {
        desk.Tape.Configure(s => s with { Armed = [1, 2, 3], RecordMain = false });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < 200; b++)
        {
            for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], (ch + 1) / 10f);
            core.Process(64);
        }
        Thread.Sleep(50);
        desk.StopRecording();
        return core;
    }

    /// <summary>Runs the sound thread for some blocks, with channel 1 at <paramref name="level"/>, letting Studio's own thread keep up.</summary>
    private static void Run(EngineCore core, int blocks, float level)
    {
        for (var b = 0; b < blocks; b++)
        {
            for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], ch == 0 ? level : (ch + 1) / 10f);
            core.Process(64);
            if (b % 8 == 0) Thread.Sleep(1);
        }
    }

    [Fact]
    public void Recording_in_Studio_puts_a_take_on_the_track_where_it_was_played()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        var core = Record(desk);
        desk.Studio.SetOutput(0);
        desk.Studio.Latency = 0;
        // Wait for Studio to have the session.
        Assert.NotNull(desk.Studio.Session);
        // Nothing to record onto: refused.
        Assert.Throws<InvalidOperationException>(() => desk.StudioRecord(k => A(k, new() { ["tracks"] = "" })));
        desk.StudioRecord(k => A(k, new() { ["tracks"] = "t1", ["from"] = "0" }));
        Assert.True(desk.Studio.Status.Recording);
        Assert.Equal([1], desk.Studio.Status.RecordingInputs!);
        Assert.Throws<InvalidOperationException>(() => desk.StudioOp("split", k => A(k, new() { ["at"] = "0.1" })));
        Run(core, 400, 0.9f);
        desk.Studio.Stop();
        var st = desk.Studio.Status;
        Assert.False(st.Recording);
        Assert.Equal("Record take", st.UndoLabel);
        var t1 = desk.Studio.Session!.Track("t1")!;
        Assert.Equal(["Original", "Take 1"], t1.Takes.Select(k => k.Name));
        var clip = t1.Clips.First(c => c.File is not null);
        Assert.Equal(0, clip.Start);
        Assert.True(File.Exists(Path.Combine(st.Dir!, clip.File!)));
        Assert.True(clip.Length > 64 * 300);

        // Studio now plays the take on track 1 (0.9) with channels 2 and 3 as recorded.
        var take = desk.Tape.Find(st.TakeId!)!.Value.Take;
        using var r = new StudioRenderer(st.Dir!, take, desk.Studio.Session!);
        var l = new float[256];
        var rr = new float[256];
        r.Render(5000, 256, l, rr);
        Assert.Equal(0.9f + 0.2f + 0.3f, l[200], 3);

        // Exported to a USB stick and brought in elsewhere, the take comes too.
        var usb = Path.Combine(_dir, "usb");
        var exported = desk.Tape.Export([st.TakeId!], usb).Result.Single();
        Assert.True(File.Exists(Path.Combine(exported, clip.File!)));
        var brought = desk.Tape.Import(exported, "Copy");
        var (bdir, _) = desk.Tape.Find(brought.Id)!.Value;
        Assert.True(File.Exists(Path.Combine(bdir, clip.File!)));

        // Undo takes the take away again.
        desk.StudioOp("undo", _ => null);
        Assert.Empty(desk.Studio.Session!.Track("t1")!.Takes);
    }

    [Fact]
    public void Loop_recording_makes_a_take_each_time_round()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        var core = Record(desk);
        desk.Studio.SetOutput(0);
        desk.Studio.Latency = 0;
        // Too short a loop is refused.
        Assert.Throws<InvalidOperationException>(() => desk.StudioRecord(k => A(k, new() { ["tracks"] = "t2", ["loop"] = "1", ["in"] = "0", ["out"] = "0.1" })));
        desk.StudioRecord(k => A(k, new() { ["tracks"] = "t2", ["loop"] = "1", ["in"] = "0", ["out"] = "0.5" }));
        // 24000 frames a time round: three times round and a little more.
        Run(core, 24000 * 3 / 64 + 40, 0.5f);
        Assert.Equal(4, desk.Studio.Status.Pass);
        desk.Studio.Stop();
        var t2 = desk.Studio.Session!.Track("t2")!;
        Assert.Equal(["Original", "Take 1", "Take 2", "Take 3"], t2.Takes.Select(k => k.Name));
        Assert.Equal([0L, 24000L, 48000L], t2.Takes.Skip(1).Select(k => k.Clips[0].Offset));
        Assert.All(t2.Takes.Skip(1), k => Assert.Equal((0L, 24000L), (k.Clips[0].Start, k.Clips[0].Length)));
        // The last time round plays on the track, the rest of the original after it.
        Assert.Equal("Take 3", t2.Clips[0].Name.Split(" · ")[^1]);
        Assert.Equal(24000, t2.Clips[0].Length);

        // Use take 1 whole, then delete take 2.
        desk.StudioOp("take.use", k => A(k, new() { ["track"] = "t2", ["take"] = t2.Takes[1].Id }));
        Assert.Equal(0, desk.Studio.Session!.Track("t2")!.Clips[0].Offset);
        desk.StudioOp("take.delete", k => A(k, new() { ["track"] = "t2", ["take"] = t2.Takes[2].Id }));
        Assert.Equal(3, desk.Studio.Session!.Track("t2")!.Takes.Count);
        desk.StudioOp("takes.open", k => A(k, new() { ["track"] = "t2", ["value"] = "false" }));
        Assert.False(desk.Studio.Session!.Track("t2")!.TakesOpen);
    }
}
