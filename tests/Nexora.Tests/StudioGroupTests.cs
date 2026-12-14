using Nexora.Audio.Engine;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace Nexora.Tests;

/// <summary>Studio, phase 4: track folders, link sets and the solo rules.</summary>
public class StudioGroupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-studio-groups-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string? A(string k, Dictionary<string, string> d) => d.GetValueOrDefault(k);

    /// <summary>Records channels 1 to 3 (each a steady c / 10) and the main mix, then opens it in Studio.</summary>
    private static Take Record(Desk desk)
    {
        desk.Tape.Configure(s => s with { Armed = [1, 2, 3], RecordMain = true });
        var core = new EngineCore(32, 32, 64, 48000) { Mix = desk.Attach(32, 32, 64, 48000), Tape = desk.Tape, Studio = desk.Studio };
        var take = desk.StartRecording("Sunday", "Test");
        for (var b = 0; b < 200; b++)
        {
            for (var ch = 0; ch < core.Inputs; ch++) Array.Fill(core.In[ch], (ch + 1) / 10f);
            core.Process(64);
        }
        Thread.Sleep(50);
        desk.StopRecording();
        return take;
    }

    private static StudioSession Session(int tracks = 4)
    {
        var s = new StudioSession { SampleRate = 48000, SourceFrames = 480000 };
        for (var n = 1; n <= tracks; n++)
        {
            var t = new StudioTrack { Id = "t" + n, Input = n, Name = "Ch " + n };
            t.Clips.Add(new StudioClip { Id = "c" + n, Source = n, Start = 0, Offset = 0, Length = 480000 });
            s.Tracks.Add(t);
        }
        return s;
    }

    [Fact]
    public void A_folder_keeps_its_tracks_together_and_goes_when_emptied()
    {
        var s = Session();
        var f = StudioGroups.NewFolder(s, "Band", ["t1", "t3"]);
        Assert.NotNull(f);
        Assert.Equal(["t1", "t3", "t2", "t4"], s.Tracks.Select(t => t.Id));
        Assert.Equal("Band", s.Folder(f)!.Name);
        Assert.True(StudioGroups.IntoFolder(s, f!, ["t4"]));
        Assert.Equal(["t1", "t3", "t4", "t2"], s.Tracks.Select(t => t.Id));
        Assert.True(StudioGroups.OutOfFolder(s, ["t1", "t3", "t4"]));
        Assert.Empty(s.Folders);
        Assert.Null(StudioGroups.NewFolder(s, "None", []));

        // Removing a folder leaves its tracks; a saved session with a folder that has gone is mended on load.
        f = StudioGroups.NewFolder(s, "", ["t2"]);
        Assert.Equal("Folder 1", s.Folder(f)!.Name);
        Assert.True(StudioGroups.RemoveFolder(s, f!));
        Assert.All(s.Tracks, t => Assert.Null(t.Folder));
        s.Track("t1")!.Folder = "gone";
        Directory.CreateDirectory(_dir);
        s.Save(_dir);
        Assert.Null(StudioSession.Load(_dir)!.Track("t1")!.Folder);
    }

    [Fact]
    public void Folder_mute_solo_and_level_count_for_every_track_in_it_and_solo_safe_tracks_stay_heard()
    {
        var s = Session();
        var f = s.Folder(StudioGroups.NewFolder(s, "Band", ["t1", "t2"]))!;
        Assert.False(StudioGroups.AnySolo(s));
        f.Mute = true;
        Assert.False(StudioGroups.Heard(s, s.Track("t1")!, false));
        Assert.True(StudioGroups.Heard(s, s.Track("t3")!, false));
        f.Mute = false;
        f.Solo = true;
        Assert.True(StudioGroups.AnySolo(s));
        Assert.True(StudioGroups.Heard(s, s.Track("t2")!, true));
        Assert.False(StudioGroups.Heard(s, s.Track("t3")!, true));
        s.Track("t4")!.SoloSafe = true;
        Assert.True(StudioGroups.Heard(s, s.Track("t4")!, true));
        // A muted solo-safe track is still muted.
        s.Track("t4")!.Mute = true;
        Assert.False(StudioGroups.Heard(s, s.Track("t4")!, true));
        f.GainDb = -6;
        s.Track("t1")!.GainDb = -3;
        Assert.Equal(-9, StudioGroups.GainDb(s, s.Track("t1")!));
        Assert.Equal(0, StudioGroups.GainDb(s, s.Track("t3")!));
    }

    [Fact]
    public void Linked_clips_are_the_ones_lined_up_on_tracks_that_share_edits()
    {
        var s = Session();
        var l = s.Link(StudioGroups.NewLink(s, "Vocals", ["t1", "t2"]))!;
        Assert.Equal("#4FD1C5", l.Colour);
        Assert.Equal(["c1", "c2"], StudioGroups.WithLinkedClips(s, ["c1"], x => x.Edits).Order());
        // A clip that no longer lines up is left alone.
        s.Track("t2")!.Clips[0].Start = 48000;
        Assert.Equal(["c1"], StudioGroups.WithLinkedClips(s, ["c1"], x => x.Edits));
        s.Track("t2")!.Clips[0].Start = 200;
        Assert.Equal(2, StudioGroups.WithLinkedClips(s, ["c1"], x => x.Edits).Count);
        // Off for now, or edits not shared: alone.
        l.On = false;
        Assert.Single(StudioGroups.WithLinkedClips(s, ["c1"], x => x.Edits));
        l.On = true;
        l.Edits = false;
        Assert.Single(StudioGroups.WithLinkedClips(s, ["c1"], x => x.Edits));

        // A track is in one set at a time; a set left with one track goes.
        StudioGroups.NewLink(s, "Band", ["t2", "t3"]);
        Assert.Single(s.Links);
        Assert.Equal("Band", s.Links[0].Name);
        Assert.Null(StudioGroups.NewLink(s, "One", ["t4"]));
        Assert.True(StudioGroups.JoinLink(s, s.Links[0].Id, ["t4", "t1"]));
        Assert.Equal(["t1", "t2", "t3", "t4"], s.Links[0].Tracks);
        Assert.True(StudioGroups.LeaveLinks(s, ["t1", "t2", "t3"]));
        Assert.Empty(s.Links);
    }

    [Fact]
    public void On_the_desk_linked_tracks_share_level_mute_solo_and_edits_and_undo_as_one()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        Record(desk);
        desk.StudioOp("link.new", k => A(k, new() { ["name"] = "Band", ["tracks"] = "t1,t2" }));
        var s = desk.Studio.Session!;
        var link = s.Links.Single();
        Assert.Equal("New link set", desk.Studio.Status.UndoLabel);

        // Level moves both by as much; mute and solo carry.
        desk.StudioEdit("track.gain", "t2", "-2", linked: false);
        desk.StudioEdit("track.gain", "t1", "-6");
        s = desk.Studio.Session!;
        Assert.Equal((-6.0, -8.0), (s.Track("t1")!.GainDb, s.Track("t2")!.GainDb));
        desk.StudioEdit("track.mute", "t1", "true");
        Assert.True(desk.Studio.Session!.Track("t2")!.Mute);
        desk.StudioEdit("track.mute", "t1", "false", linked: false);
        Assert.True(desk.Studio.Session!.Track("t2")!.Mute);
        Assert.False(desk.Studio.Session!.Track("t1")!.Mute);

        // Solo only: every other solo goes off, the linked track joins.
        desk.StudioEdit("track.solo", "t3", "true");
        desk.StudioEdit("track.solo.only", "t1", "");
        s = desk.Studio.Session!;
        Assert.Equal([true, true, false], s.Tracks.Take(3).Select(t => t.Solo));

        // A cut and a trim on one clip happen on the lined-up clip of the linked track, as one undo step.
        desk.StudioOp("split", k => A(k, new() { ["at"] = "0.1", ["clips"] = "c1" }));
        s = desk.Studio.Session!;
        Assert.Equal(2, s.Track("t1")!.Clips.Count);
        Assert.Equal(2, s.Track("t2")!.Clips.Count);
        Assert.Single(s.Track("t3")!.Clips);
        var first = s.Track("t1")!.Clips[0].Id;
        desk.StudioOp("trim.end", k => A(k, new() { ["clip"] = first, ["at"] = "0.05" }));
        s = desk.Studio.Session!;
        Assert.Equal(2400, s.Track("t2")!.Clips[0].Length);
        desk.StudioOp("undo", _ => null);
        Assert.Equal(4800, desk.Studio.Session!.Track("t2")!.Clips[0].Length);
        // With links off for the moment, only the clip picked.
        desk.StudioOp("trim.end", k => A(k, new() { ["clip"] = first, ["at"] = "0.05", ["linked"] = "0" }));
        Assert.Equal(4800, desk.Studio.Session!.Track("t2")!.Clips[0].Length);
        Assert.Equal(2400, desk.Studio.Session!.Track("t1")!.Clips[0].Length);

        // Switch the set off: tracks go their own way.
        desk.StudioOp("link.set", k => A(k, new() { ["link"] = link.Id, ["field"] = "on", ["value"] = "false" }));
        desk.StudioEdit("track.gain", "t1", "0");
        Assert.Equal(-8, desk.Studio.Session!.Track("t2")!.GainDb);
        desk.StudioOp("link.remove", k => A(k, new() { ["link"] = link.Id }));
        Assert.Empty(desk.Studio.Session!.Links);
        Assert.Throws<InvalidOperationException>(() => desk.StudioOp("link.new", k => A(k, new() { ["tracks"] = "t1" })));
    }

    [Fact]
    public void A_folder_on_the_desk_mutes_solos_and_turns_down_what_Studio_plays()
    {
        using var desk = new Desk(_dir, launcher: new InProcessHostLauncher(), network: false);
        var take = Record(desk);
        desk.StudioOp("folder.new", k => A(k, new() { ["name"] = "Band", ["tracks"] = "t1,t2" }));
        var s = desk.Studio.Session!;
        var f = s.Folders.Single();
        Assert.Equal(f.Id, s.Track("t2")!.Folder);
        desk.StudioOp("folder.set", k => A(k, new() { ["folder"] = f.Id, ["field"] = "gain", ["value"] = "-6" }));
        desk.StudioOp("folder.set", k => A(k, new() { ["folder"] = f.Id, ["field"] = "open", ["value"] = "false" }));
        Assert.Equal("Close folder", desk.Studio.Status.UndoLabel);
        s = desk.Studio.Session!;
        Assert.False(s.Folders[0].Open);

        using var r = new StudioRenderer(desk.Studio.Status.Dir!, take, s);
        var l = new float[256];
        var rr = new float[256];
        // Channels 1 and 2 down 6 dB in the folder, channel 3 as it was; main mix muted.
        r.Render(1000, 256, l, rr);
        Assert.Equal((0.1f + 0.2f) * StudioRenderer.Db(-6) + 0.3f, l[200], 3);

        // Solo the folder: only its tracks.
        s.Folders[0].Solo = true;
        r.Session = s;
        r.Render(1256, 256, l, rr);
        r.Render(1512, 256, l, rr);
        Assert.Equal((0.1f + 0.2f) * StudioRenderer.Db(-6), l[100], 3);
        // Channel 3 made solo safe joins in.
        s.Track("t3")!.SoloSafe = true;
        r.Session = s;
        r.Render(1768, 256, l, rr);
        r.Render(2024, 256, l, rr);
        Assert.Equal((0.1f + 0.2f) * StudioRenderer.Db(-6) + 0.3f, l[100], 3);
        // Mute the folder: only channel 3.
        s.Folders[0].Mute = true;
        r.Session = s;
        r.Render(2280, 256, l, rr);
        r.Render(2536, 256, l, rr);
        Assert.Equal(0.3f, l[100], 3);

        // No mute / No solo clear folders too.
        desk.StudioOp("folder.set", k => A(k, new() { ["folder"] = f.Id, ["field"] = "mute", ["value"] = "true" }));
        desk.StudioEdit("mute.clear", "", "");
        Assert.False(desk.Studio.Session!.Folders[0].Mute);
        desk.StudioOp("folder.remove", k => A(k, new() { ["folder"] = f.Id }));
        Assert.Empty(desk.Studio.Session!.Folders);
    }
}
