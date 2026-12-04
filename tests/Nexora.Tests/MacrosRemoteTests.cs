using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Nexora.Core.Model;
using Nexora.Core.Net;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

public class MacrosRemoteTests
{
    static MacrosRemoteTests() => NexoraClient.RetryDelay = TimeSpan.FromMilliseconds(300);

    private static async Task WaitFor(Func<bool> condition, int ms = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("Condition not met in time");
            await Task.Delay(10);
        }
    }

    [Fact]
    public void A_macro_is_kept_sane_and_described_in_words()
    {
        var m = new Macro("m1", "  ", [.. Enumerable.Range(0, 30).Select(_ => new MacroStep(MacroStepKind.Wait, Ms: 120_000))], "red").Clamped();
        Assert.Equal("Macro", m.Name);
        Assert.Equal(Macro.MaxSteps, m.Steps.Count);
        Assert.Equal(60_000, m.Steps[0].Ms);
        Assert.Equal("#E9C77E", m.Colour);
        Assert.Equal(20 * 60_000, m.TotalWaitMs);

        string Name(MacroStepKind k, string? id) => id == "logo" ? "Church logo" : "?";
        string Screen(string? id) => id is null ? "every screen" : "Main";
        Assert.Equal("Put up Church logo · every screen", MacroText.Describe(new MacroStep(MacroStepKind.Prop, "logo"), Name, Screen));
        Assert.Equal("Go to black · Main", MacroText.Describe(new MacroStep(MacroStepKind.Screen, ScreenId: "main", Action: ScreenAction.Black), Name, Screen));
        Assert.Equal("Wait 1.5 s", MacroText.Describe(new MacroStep(MacroStepKind.Wait, Ms: 1500), Name, Screen));
        Assert.All(MacroText.Kinds, k => Assert.False(string.IsNullOrEmpty(MacroText.KindName(k))));
    }

    [Fact]
    public void Midi_presses_are_read_and_matched()
    {
        // Note on, channel 2, note 36, velocity 100.
        var e = MidiEvent.Parse(0x91 | (36u << 8) | (100u << 16))!.Value;
        Assert.Equal((2, 36, false), (e.Channel, e.Number, e.Controller));
        Assert.Null(MidiEvent.Parse(0x91 | (36u << 8)));          // note on with velocity 0 is a release
        Assert.Null(MidiEvent.Parse(0x81 | (36u << 8) | (64u << 16))); // note off
        var cc = MidiEvent.Parse(0xB0 | (7u << 8) | (127u << 16))!.Value;
        Assert.True(cc.Controller);
        Assert.True(new MidiTrigger("t", 0, 36, false, "m").Matches(2, 36, false));
        Assert.False(new MidiTrigger("t", 1, 36, false, "m").Matches(2, 36, false));
        Assert.False(new MidiTrigger("t", 0, 36, true, "m").Matches(2, 36, false));
    }

    [Fact]
    public void Shortcuts_keep_clear_of_the_keys_the_sections_use()
    {
        Assert.True(ShortcutActions.IsReserved("Right"));
        Assert.True(ShortcutActions.IsReserved("Space"));
        Assert.True(ShortcutActions.IsReserved("Ctrl+D3"));
        Assert.True(ShortcutActions.IsReserved("Ctrl+PageDown"));
        Assert.True(ShortcutActions.IsReserved("S"));
        Assert.False(ShortcutActions.IsReserved("F9"));
        Assert.False(ShortcutActions.IsReserved("Ctrl+Shift+S"));
        var clean = ShortcutActions.Clean([
            new("F9", "macro:m1"), new("f9", ShortcutActions.ServiceNext), new("Space", ShortcutActions.ServiceNext),
            new("F10", "format:c"), new("F11", "screen:Black"),
        ]);
        Assert.Equal(["F9", "F11"], clean.Select(s => s.Gesture));
        Assert.Equal("Macro: Sermon", ShortcutActions.Name("macro:m1", [new Macro("m1", "Sermon", [])]));
    }

    [Fact]
    public void Screens_saved_before_outputs_still_load()
    {
        var old = JsonSerializer.Deserialize<ScreenInfo>("""{"id":"main","name":"Main","kind":"Audience","display":1,"oneTextSource":true,"order":0}""", Wire.Options)!;
        Assert.False(old.NdiOut);
        Assert.Null(old.DeckLink);
        Assert.False(old.SendsOut);
        Assert.Equal("1080p30", old.DeckLinkMode);
        Assert.Equal(25, (old with { DeckLink = "DeckLink Mini Monitor", DeckLinkMode = "1080i50" }).OutFps);
        Assert.Equal(30, (old with { NdiOut = true }).OutFps);
    }

    [Fact]
    public async Task A_macro_runs_its_steps_in_order_with_the_rights_of_who_pressed()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        var a = f.Client("pc1");
        var d = f.Client("pc2");
        await WaitFor(() => a.Status == ConnectionStatus.Connected && d.Status == ConnectionStatus.Connected);
        Assert.True((await a.LoginAsync(f.Admin.Id, "1111")).Ok);
        Assert.True((await d.LoginAsync(f.Daniel.Id, "2222")).Ok);
        await WaitFor(() => a.Snapshot.Screens.Count > 0);
        var main = a.Snapshot.Screens[0].Id;

        await a.SendAsync(new SaveLooks([new Look("sermon", "Sermon", [])]));
        var macro = new Macro("m1", "Sermon", [
            new MacroStep(MacroStepKind.Look, "sermon"),
            new MacroStep(MacroStepKind.Wait, Ms: 150),
            new MacroStep(MacroStepKind.Screen, ScreenId: main, Action: ScreenAction.Logo),
        ]);
        await a.SendAsync(new SaveMacros([macro, macro with { Name = "Duplicate id" }]));
        await WaitFor(() => d.Library?.Macros?.Count == 1);

        // Daniel may not change the screens: nothing happens, and he is told.
        var told = false;
        d.NoticeReceived += n => told |= n.IsError;
        await d.SendAsync(new RunMacro("m1"));
        await WaitFor(() => told);
        Assert.NotEqual("sermon", a.Snapshot.Look);

        await a.SendAsync(new RunMacro("Sermon")); // by name works too
        await WaitFor(() => a.Snapshot.Look == "sermon");
        await WaitFor(() => a.Snapshot.FrameFor(main)?.Master == MasterMode.Logo);
    }

    [Fact]
    public async Task The_phone_remote_and_trigger_links_work_and_check_who_is_asking()
    {
        await using var f = new ServerFixture();
        await f.Server.StartAsync();
        var a = f.Client("pc1");
        RemoteSettingsInfo? info = null;
        a.MessageReceived += m => { if (m is RemoteSettingsInfo r) info = r; };
        await WaitFor(() => a.Status == ConnectionStatus.Connected);
        Assert.True((await a.LoginAsync(f.Admin.Id, "1111")).Ok);
        await WaitFor(() => info is not null && a.Snapshot.Screens.Count > 0);
        Assert.True(info!.Settings.TriggerKey.Length >= 8);
        var main = a.Snapshot.Screens[0].Id;

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{f.Port}") };
        var page = await http.GetStringAsync("/remote");
        Assert.Contains("NEXORA", page);

        // Only people who may run Live Output are offered, and a wrong PIN is refused.
        var users = await http.GetFromJsonAsync<JsonElement>("/api/remote/users");
        Assert.Equal(["Admin"], users.EnumerateArray().Select(u => u.GetProperty("name").GetString()));
        var bad = await (await http.PostAsJsonAsync("/api/remote/login", new { userId = f.Admin.Id, pin = "9999" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(bad.GetProperty("ok").GetBoolean());
        var trainee = await (await http.PostAsJsonAsync("/api/remote/login", new { userId = f.Trainee.Id, pin = "3333" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(trainee.GetProperty("ok").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/remote/state")).StatusCode);

        var ok = await (await http.PostAsJsonAsync("/api/remote/login", new { userId = f.Admin.Id, pin = "1111" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(ok.GetProperty("ok").GetBoolean());
        http.DefaultRequestHeaders.Authorization = new("Bearer", ok.GetProperty("token").GetString());
        var state = await http.GetFromJsonAsync<JsonElement>("/api/remote/state");
        Assert.Equal("Admin", state.GetProperty("user").GetString());

        var r = await (await http.PostAsJsonAsync("/api/remote/do", new { action = "screen", id = "Black", screenId = main })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(r.GetProperty("ok").GetBoolean());
        await WaitFor(() => a.Snapshot.FrameFor(main)?.Master == MasterMode.Black);

        // Trigger links: a wrong key is refused; the right one clears.
        http.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/trigger/wrongkey123/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/trigger/{info.Settings.TriggerKey}/logo")).StatusCode);
        await WaitFor(() => a.Snapshot.FrameFor(main)?.Master == MasterMode.Logo);

        // A new key stops the old links; switching the remote off stops everything.
        var oldKey = info.Settings.TriggerKey;
        await a.SendAsync(new SaveRemoteSettings(info.Settings with { TriggerKey = "" }));
        await WaitFor(() => info.Settings.TriggerKey != oldKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync($"/api/trigger/{oldKey}/clear", null)).StatusCode);
        await a.SendAsync(new SaveRemoteSettings(info.Settings with { Enabled = false }));
        await WaitFor(() => !info.Settings.Enabled);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/remote")).StatusCode);
    }
}
