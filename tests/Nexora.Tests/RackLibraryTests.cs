using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using NexAudio.App.ViewModels;
using NexAudio.App.Services;

namespace Nexora.Tests;

public sealed class RackLibraryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rack-library-" + Guid.NewGuid().ToString("N"));
    private readonly Desk _desk;
    private readonly string _id;
    private Strip Target => _desk.Mix.Find(_id)!;
    private RackLibraryEdit Request(string action, int slot = 0) => new(_id,
        Target.Rack.Select(r => r.Id).ToArray(), action, Target.Rack.ElementAtOrDefault(slot)?.Id);

    public RackLibraryTests()
    {
        PluginScanner.Save(Path.Combine(_folder, "plugins.json"), new PluginList
        {
            Plugins = [new("Effect.vst3", "fx-id", "Demo EQ", "Example", "Audio Module Class", "Fx|EQ", "1"),
                new("Piano.vst3", "keys-id", "Keys", "Example", "Audio Module Class", "Instrument|Piano", "1")]
        });
        _desk = new Desk(_folder, network: false);
        _desk.Change(m =>
        {
            LiveRack.Apply(m,new("Horns",[1,2],4, Group:true));
            var s = LiveRack.Racks(m).First(r => r.LiveInput == 1);
            s.Fader = -8;
            s.Rack.Add(Effects.Default("comp"));
            s.Rack[0].Pre = s.Rack[0].Bypass = true;
            return true;
        });
        _id = LiveRack.Racks(_desk.Mix).First(r => r.LiveInput == 1).Id;
    }

    [Fact]
    public async Task Save_and_recall_chain_preserves_patch_and_allows_undo()
    {
        var outputs = _desk.Mix.Outputs.Select(o => o.Source).ToArray();
        var sends = Target.Sends.Select(x => x.Bus).ToArray();
        await _desk.EditRackAsync(Request("append") with { Type = "delay" });
        await _desk.EditRackAsync(Request("saveChain") with { Name = "Front line" });
        var preset = new PresetStore(_folder).List().Single(p => p.Name == "Front line");
        Assert.Equal(new[] {"Compressor","Delay"},preset.Inserts);
        var original = Target.Rack.Select(r => r.Id).ToArray();
        await _desk.EditRackAsync(Request("replace") with { Type = "deesser" });
        Assert.True(Target.Rack[0].Bypass && Target.Rack[0].Pre);
        await _desk.EditRackAsync(Request("recall") with { Preset = preset.Id });
        Assert.Equal("comp",Target.Rack[0].Type);
        Assert.DoesNotContain(Target.Rack, r => original.Contains(r.Id));
        Assert.Equal(-8,Target.Fader);
        Assert.Equal(sends,Target.Sends.Select(x=>x.Bus));
        Assert.Equal(outputs,_desk.Mix.Outputs.Select(o=>o.Source));
        Assert.True(_desk.Undo());
        Assert.Equal("deesser",Target.Rack[0].Type);
    }

    [Fact]
    public async Task Compare_is_per_insert_and_duplicate_keeps_independent_settings()
    {
        await _desk.EditRackAsync(Request("compare"));
        _desk.Change(m => { m.Find(_id)!.Rack[0].Params["ratio"] = 7; return true; });
        await _desk.EditRackAsync(Request("duplicate"));
        Assert.NotEqual(Target.Rack[0].Id,Target.Rack[1].Id);
        await _desk.EditRackAsync(Request("compare"));
        Assert.Equal(3,Target.Rack[0].Params["ratio"]);
        Assert.Equal(7,Target.Rack[1].Params["ratio"]);
        await _desk.EditRackAsync(Request("compare"));
        Assert.Equal(7,Target.Rack[0].Params["ratio"]);
        Assert.True(Target.Rack[0].Bypass && Target.Rack[0].Pre);
    }

    [Fact]
    public async Task Saving_one_insert_does_not_include_neighbours()
    {
        await _desk.EditRackAsync(Request("append") with { Type = "delay" });
        await _desk.EditRackAsync(Request("saveInsert",1) with { Name = "Echo" });
        var preset = new PresetStore(_folder).List().Single(p => p.Name == "Echo" && !p.BuiltIn);
        Assert.Equal("Delay",Assert.Single(preset.Inserts));
        await _desk.EditRackAsync(Request("append") with { Preset = preset.Id });
        Assert.Equal(3,Target.Rack.Count);
        Assert.NotEqual(Target.Rack[1].Id,Target.Rack[2].Id);
    }

    [Fact]
    public async Task Stale_selection_full_chain_and_unknown_plugins_are_rejected_atomically()
    {
        var stale = Request("replace") with { Type = "limiter" };
        await _desk.EditRackAsync(Request("duplicate"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _desk.EditRackAsync(stale));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _desk.EditRackAsync(Request("replace") with
            { Type = "plugin", Path = "missing.vst3", ClassId = "missing" }));
        while (Target.Rack.Count < 8) await _desk.EditRackAsync(Request("duplicate"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _desk.EditRackAsync(Request("append") with { Type = "delay" }));
        Assert.Equal(8,Target.Rack.Count);
        Assert.All(Target.Rack,r=>Assert.Equal("comp",r.Type));
    }

    [Fact]
    public async Task Scanned_effects_keep_state_with_independent_ids_and_instruments_are_excluded()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _desk.EditRackAsync(Request("append") with
            { Type = "plugin", ClassId = "keys-id", Path = "Piano.vst3" }));
        await _desk.EditRackAsync(Request("append") with { Type = "plugin", ClassId = "fx-id", Path = "moved.vst3" });
        Assert.Equal("Effect.vst3", Target.Rack[1].Plugin!.Path);
        _desk.Change(m =>
        {
            var effect = m.Find(_id)!.Rack[1];
            effect.Plugin = effect.Plugin! with { State = "YQ==", ControllerState = "Yg==" };
            return true;
        });
        await _desk.EditRackAsync(Request("compare", 1));
        _desk.Change(m =>
        {
            var effect = m.Find(_id)!.Rack[1];
            effect.Plugin = effect.Plugin! with { State = "Yw==" };
            return true;
        });
        var old = Target.Rack[1].Id;
        await _desk.EditRackAsync(Request("compare", 1));
        Assert.NotEqual(old, Target.Rack[1].Id);
        Assert.Equal("YQ==", Target.Rack[1].Plugin!.State);
        await _desk.EditRackAsync(Request("saveInsert", 1) with { Name = "Demo preset" });
        var preset = new PresetStore(_folder).List().Single(p => p.Name == "Demo preset");
        await _desk.EditRackAsync(Request("append") with { Preset = preset.Id });
        Assert.Equal(Target.Rack[1].Plugin, Target.Rack[2].Plugin);
        Assert.NotEqual(Target.Rack[1].Id, Target.Rack[2].Id);
    }

    [Fact]
    public void Browser_uses_vendor_metadata_and_deduplicates_recent_effects()
    {
        var plugin = _desk.Plugins.First(p => !p.IsInstrument);
        var choice = new AddChoice("plugin", null, plugin.Name, "Plugins", plugin);
        var key = LibraryEntry.From(choice, []).Key;
        var row = LibraryEntry.From(choice, [key]);
        Assert.True(row.Favourite);
        Assert.Equal("EQ", row.Category);
        Assert.Equal("Example",row.Vendor);
        Assert.Null(row.Preview);
        var native = LibraryEntry.From(new AddChoice("reverb","hall","Hall","Space"), []);
        Assert.Equal("hall", native.Preview!.Text["style"]);
        var prefs = new UserPrefs { RecentEffects = [key,key,native.Key] }.Clean();
        Assert.Equal(new[] {key,native.Key},prefs.RecentEffects);
    }

    [Fact]
    public async Task Insert_presets_cannot_overwrite_native_processing_from_the_desk_library()
    {
        await _desk.EditRackAsync(Request("saveInsert") with { Name = "Rack compressor" });
        var preset = new PresetStore(_folder).List().Single(p => p.Name == "Rack compressor");
        _desk.Change(m =>
        {
            m.Channels[0].Eq.Bands[0].Gain = 4;
            m.Channels[0].Comp.Threshold = -29;
            return true;
        });
        var id = _desk.Mix.Channels[0].Id;
        Assert.False(_desk.LoadPreset(id, preset.Id, "eq"));
        Assert.True(_desk.LoadPreset(id, preset.Id, "all"));
        var strip = _desk.Mix.Channels[0];
        Assert.Equal("comp", Assert.Single(strip.Rack).Type);
        Assert.Equal(4, strip.Eq.Bands[0].Gain);
        Assert.Equal(-29, strip.Comp.Threshold);
    }

    [Fact]
    public async Task Failed_chain_capacity_check_keeps_the_previous_chain()
    {
        _desk.Change(m =>
        {
            m.Find(_id)!.Rack = Enumerable.Range(0,8).Select(_ => Effects.Default("comp")).ToList();
            return true;
        });
        await _desk.EditRackAsync(Request("saveChain") with { Name = "Large" });
        var preset = new PresetStore(_folder).List().Single(p => p.Name == "Large");
        _desk.Change(m =>
        {
            m.Find(_id)!.Rack = [Effects.Default("delay")];
            foreach (var strip in m.Channels.Take(8))
                strip.Rack = Enumerable.Range(0,8).Select(_ => Effects.Default("comp")).ToList();
            return true;
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => _desk.EditRackAsync(Request("recall") with { Preset = preset.Id }));
        Assert.Equal("delay", Assert.Single(Target.Rack).Type);
    }

    public void Dispose()
    {
        _desk.Dispose();
        Directory.Delete(_folder, true);
    }
}
