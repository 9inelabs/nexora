using System.IO.Compression;
using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Show;

namespace Nexora.Tests;

/// <summary>Change requests, phase 2: .nexa projects, older .nexshow files, safe saving, unsaved changes, and outside files.</summary>
public class ProjectFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nexaudio-proj-" + Guid.NewGuid().ToString("N"));
    private string Other => _dir + "-other";
    private string Usb => _dir + "-usb";

    public void Dispose()
    {
        foreach (var d in new[] { _dir, Other, Usb })
            try { Directory.Delete(d, true); } catch { }
    }

    private Desk NewDesk(string? dir = null) => new(dir ?? _dir, launcher: new InProcessHostLauncher(), network: false);

    private string Wavs(string name)
    {
        var src = Path.Combine(Usb, name);
        Directory.CreateDirectory(src);
        foreach (var n in new[] { "01 Kick", "02 Snare" })
            using (var w = new WavWriter(Path.Combine(src, n + ".wav"), 48000, 1, RecordFormat.Pcm24))
                w.Write(new float[4800]);
        return src;
    }

    [Fact]
    public void A_project_carries_the_whole_mix_routing_layouts_and_console_settings()
    {
        var file = Path.Combine(_dir, "Sunday.nexa");
        using (var desk = NewDesk())
        {
            Assert.True(desk.Set("ch2.sourceChannel", MixRig.J(1)));
            desk.Change(s => { s.Controls.Add(new ControlGroup { Id = "cg1", Name = "Band" }); s.MainSettings.Layout = MainLayout.Lcr; return true; }, "test");
            desk.SaveRouting(null, "Easter band", "", "Test");
            desk.SaveShow(file, "Sunday", "Test");
            Assert.False(desk.Status.ProjectUnsaved);
        }
        var c = ShowFiles.Inspect(file);
        Assert.Equal(ShowManifest.FormatName, c.Manifest.Format);
        Assert.Equal(ShowManifest.CurrentVersion, c.Manifest.Version);
        Assert.Equal(1, c.Layouts);
        Assert.NotNull(c.Console);

        using var other = NewDesk(Other);
        other.OpenShow(file, takeMix: true, "Test");
        Assert.Equal(1, other.Mix.Channels[1].SourceChannel);
        Assert.Equal("Band", Assert.Single(other.Mix.Controls).Name);
        Assert.Equal(MainLayout.Lcr, other.Mix.MainSettings.Layout);
        Assert.Contains(other.Status.Routings, r => r.Name == "Easter band");
        Assert.Equal(file, other.Settings.ShowFile);
        Assert.Equal(file, other.Settings.RecentProjects[0]);
        Assert.False(other.Status.ProjectUnsaved);
    }

    [Fact]
    public void The_console_settings_in_a_project_come_back_with_its_mix()
    {
        using var desk = NewDesk();
        var file = Path.Combine(_dir, "Failsafe.nexa");
        ShowFiles.Export(_dir, file, "Failsafe", "Test", new ConsoleSettings { DeskScene = 7, ConsoleScene = 3, TimeoutMs = 900 });
        desk.OpenShow(file, takeMix: true, "Test");
        Assert.Equal(7, desk.Settings.DeskScene);
        Assert.Equal(3, desk.Settings.ConsoleScene);
        Assert.Equal(900, desk.Settings.TimeoutMs);
    }

    [Fact]
    public void Changes_mark_the_project_unsaved_until_it_is_saved()
    {
        using var desk = NewDesk();
        Assert.False(desk.SaveProject("Test")); // no project yet: Save as first
        desk.SaveShow(Path.Combine(_dir, "Mid-week"), "", "Test");
        var file = Path.Combine(_dir, "Mid-week.nexa");
        Assert.True(File.Exists(file));
        Assert.False(desk.Status.ProjectUnsaved);

        desk.Set("ch1.fader", MixRig.J(-6.0));
        Assert.True(desk.Status.ProjectUnsaved);
        Assert.True(desk.SaveProject("Test"));
        Assert.False(desk.Status.ProjectUnsaved);

        desk.SaveCue(new Cue { Name = "Welcome" });
        Assert.True(desk.Status.ProjectUnsaved);
    }

    [Fact]
    public void Saving_over_a_project_keeps_the_last_one_as_a_backup_and_leaves_no_half_file()
    {
        using var desk = NewDesk();
        var file = Path.Combine(_dir, "Sunday.nexa");
        desk.Set("ch1.fader", MixRig.J(-3.0));
        desk.SaveShow(file, "Sunday", "Test");
        desk.Set("ch1.fader", MixRig.J(-9.0));
        desk.SaveProject("Test");
        Assert.True(File.Exists(file + ".bak"));
        Assert.False(File.Exists(file + ".tmp"));
        Assert.Equal("Sunday", ShowFiles.Inspect(file + ".bak").Manifest.Name);

        using var other = NewDesk(Other);
        other.OpenShow(file + ".bak", takeMix: true, "Test");
        Assert.Equal(-3.0, other.Mix.Channels[0].Fader);
    }

    [Fact]
    public void An_older_nexshow_file_still_opens_and_saving_makes_a_nexa_beside_it()
    {
        // A version 1 show file, as older NEX-Audio wrote it.
        var old = Path.Combine(_dir, "Christmas.nexshow");
        Directory.CreateDirectory(_dir);
        var mix = MixState.CreateDefault();
        mix.Channels[0].Fader = -12;
        using (var zip = ZipFile.Open(old, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write("""{"format":"nexaudio-show","version":1,"name":"Christmas","savedUtc":"2025-12-20T10:00:00Z","savedBy":"Franklyn","app":"NEX-Audio"}""");
            using (var w = new StreamWriter(zip.CreateEntry("mix.json").Open())) w.Write(mix.ToJson());
        }
        using var desk = NewDesk();
        var c = desk.OpenShow(old, takeMix: true, "Test");
        Assert.Equal(ShowManifest.OldFormatName, c.Manifest.Format);
        Assert.Null(c.Console);
        Assert.Equal(-12.0, desk.Mix.Channels[0].Fader);
        Assert.Null(desk.Settings.ShowFile); // Save asks for a .nexa name, never overwrites the old file
        Assert.False(desk.SaveProject("Test"));
        Assert.Equal(old, desk.Settings.RecentProjects[0]);

        var before = File.ReadAllBytes(old);
        desk.SaveShow(old, "Christmas", "Test");
        Assert.True(File.Exists(Path.Combine(_dir, "Christmas.nexa")));
        Assert.Equal(before, File.ReadAllBytes(old));
    }

    [Fact]
    public void A_project_from_a_newer_NEX_Audio_is_refused_and_nothing_changes()
    {
        using var desk = NewDesk();
        desk.SaveCue(new Cue { Name = "Welcome" });
        var f = Path.Combine(_dir, "future.nexa");
        using (var zip = ZipFile.Open(f, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            w.Write("""{"format":"nexaudio-project","version":9,"name":"Future","savedUtc":"2030-01-01T00:00:00Z","savedBy":"","app":"NEX-Audio","appVersion":"9.0.0"}""");
        var ex = Assert.Throws<InvalidOperationException>(() => desk.OpenShow(f, true, ""));
        Assert.Contains("newer NEX-Audio (9.0.0)", ex.Message);
        Assert.Equal("Welcome", Assert.Single(desk.Status.Show.Cues).Name);
    }

    [Fact]
    public void Damaged_routing_or_console_parts_are_refused()
    {
        using var desk = NewDesk();
        foreach (var (entry, body) in new[] { ("routing/abc.json", "{ nope"), ("console.json", "[1,2"), ("assets.json", "{\"x\":") })
        {
            var f = Path.Combine(_dir, Guid.NewGuid().ToString("n")[..6] + ".nexa");
            Directory.CreateDirectory(_dir);
            using (var zip = ZipFile.Open(f, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                    w.Write("""{"format":"nexaudio-project","version":2,"name":"Bad","savedUtc":"2026-01-01T00:00:00Z","savedBy":"","app":"NEX-Audio"}""");
                using (var w = new StreamWriter(zip.CreateEntry(entry).Open())) w.Write(body);
            }
            var ex = Assert.Throws<InvalidOperationException>(() => desk.OpenShow(f, true, ""));
            Assert.Contains("damaged", ex.Message);
        }
    }

    [Fact]
    public void Recordings_plugins_and_samples_a_project_uses_are_listed_and_checked()
    {
        using var desk = NewDesk();
        desk.Attach(32, 32, 64, 48000);
        var take = desk.Tape.Import(Wavs("reaper"));
        desk.Change(s =>
        {
            s.Channels[2].Rack.Add(new RackItem { Type = "plugin", Plugin = new PluginRef(Path.Combine(_dir, "nope.vst3"), "CID1", "Fancy Comp", "Acme") });
            s.Channels[3].Name = "Snare";
            s.Channels[3].Rack.Add(new RackItem { Type = "plugin", Plugin = new PluginRef(Path.Combine(_dir, "nope.vst3"), "CID1", "Fancy Comp", "Acme") });
            s.Channels[4].Trigger.Layers.Add(new TriggerLayer { Samples = ["MyKit/Big snare.wav", $"{Nexora.Audio.Drums.DrumLibrary.StarterKit}/Snare 1.wav"] });
            return true;
        }, "test");
        desk.SaveShow(Path.Combine(_dir, "Uses.nexa"), "Uses", "Test"); // writes the mix to disk, as the desk does every few seconds
        var assets = ProjectAssets.Find(_dir);
        Assert.Contains(assets, a => a.Kind == AssetKind.Recording && a.Id == take.Id);
        var plugin = Assert.Single(assets, a => a.Kind == AssetKind.Plugin);
        Assert.Equal("Fancy Comp (Acme)", plugin.Name);
        Assert.Contains("Snare", plugin.UsedBy);

        var missing = ProjectAssets.Missing(_dir, assets);
        Assert.Contains(missing, m => m.Asset.Kind == AssetKind.Plugin && m.Problem.Contains("not installed"));
        Assert.Contains(missing, m => m.Asset.Kind == AssetKind.Sample && m.Asset.Id == "MyKit/Big snare.wav");
        Assert.DoesNotContain(missing, m => m.Asset.Id.StartsWith(Nexora.Audio.Drums.DrumLibrary.StarterKit));
        Assert.DoesNotContain(missing, m => m.Asset.Kind == AssetKind.Recording); // it is on this PC
    }

    [Fact]
    public void On_another_PC_missing_recordings_are_reported_then_collected_and_relinked()
    {
        var file = Path.Combine(_dir, "Easter.nexa");
        string takeId;
        using (var desk = NewDesk())
        {
            desk.Attach(32, 32, 64, 48000);
            takeId = desk.Tape.Import(Wavs("reaper")).Id;
            desk.SaveShow(file, "Easter", "Test");
            Assert.Equal(1, desk.CollectRecordings());
        }
        var collected = ProjectAssets.CollectFolder(file);
        Assert.Equal(Path.Combine(_dir, "Easter recordings"), collected);
        var takeDir = Assert.Single(Directory.GetDirectories(collected));
        Assert.True(File.Exists(Path.Combine(takeDir, "01 Kick.wav")));
        Assert.Contains("\"01 Kick.wav\"", File.ReadAllText(Path.Combine(takeDir, "take.json"))); // the copy points at its own files

        using var other = NewDesk(Other);
        other.OpenShow(file, takeMix: false, "Test");
        var m = Assert.Single(other.Status.ProjectMissing);
        Assert.Equal(AssetKind.Recording, m.Asset.Kind);

        Assert.Throws<InvalidOperationException>(() => other.RelinkRecordings(Path.Combine(_dir, "no-such-folder")));
        var found = other.RelinkRecordings(_dir); // finds it one level down, in "Easter recordings"
        Assert.Single(found);
        Assert.Empty(other.Status.ProjectMissing);
        Assert.Contains(other.Tape.Takes(), t => t.Id == takeId);
    }

    [Fact]
    public void Collect_needs_a_saved_project()
    {
        using var desk = NewDesk();
        Assert.Throws<InvalidOperationException>(() => desk.CollectRecordings());
    }

    [Fact]
    public void The_unsaved_state_and_missing_files_reach_the_screen()
    {
        var a = new AssetRef(AssetKind.Plugin, "CID1", "Fancy Comp", @"C:\Program Files\Common Files\VST3\Fancy.vst3", "Kick In");
        var status = Nexora.Audio.Engine.DeskStatus.Empty with { ProjectUnsaved = true, ProjectMissing = [new MissingAsset(a, "not installed")] };
        var back = Assert.IsType<Nexora.Audio.Ipc.DeskStatusMsg>(Nexora.Audio.Ipc.AudioMessage.FromLine(new Nexora.Audio.Ipc.DeskStatusMsg(status).ToLine()));
        Assert.True(back.Desk.ProjectUnsaved);
        Assert.Equal(a, Assert.Single(back.Desk.ProjectMissing).Asset);
    }
}
