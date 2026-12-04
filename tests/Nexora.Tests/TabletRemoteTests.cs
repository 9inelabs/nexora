using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Nexora.Audio.Engine;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Remote;

namespace Nexora.Tests;

/// <summary>Change requests, phase 7: the tablet remote with roles, per-person permissions, confirmations and devices.</summary>
public class TabletRemoteTests
{
    private static Desk NewDesk() =>
        new(Path.Combine(Path.GetTempPath(), "nx-tablet-" + Guid.NewGuid().ToString("n")), launcher: new InProcessHostLauncher(), network: false);

    private static readonly RemoteUser Ada = new() { Id = "ada", Name = "Ada", Role = RemoteRole.Administrator, Pin = "1111" };
    private static readonly RemoteUser Tunde = new() { Id = "tunde", Name = "Tunde", Role = RemoteRole.Engineer, Pin = "2222", Permissions = RemotePermission.Faders };
    private static RemoteUser Kemi(string mix) => new() { Id = "kemi", Name = "Kemi", Role = RemoteRole.Musician, Pin = "3333", Mixes = [mix] };

    // ---- What each person may change ------------------------------------------------------------------

    [Fact]
    public void An_engineer_gets_only_what_is_ticked_and_routing_asks_to_confirm()
    {
        var s = MixState.CreateDefault();
        var mix = MixParams.AddBus(s, StripKind.Mix, "Drums")!;
        var settings = new RemoteSettings { Mixes = [mix.Id] };
        var faders = new RemoteWho(RemoteRole.Engineer, null, RemotePermission.Faders);
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(faders, "ch1.fader", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(faders, "ch1.eq.0.gain", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(faders, $"ch1.send.{mix.Id}.level", s, settings));

        var all = new RemoteWho(RemoteRole.Engineer, null, RemotePermission.All);
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(all, "ch1.eq.0.gain", s, settings));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(all, "ch1.comp.ratio", s, settings));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(all, $"ch1.send.{mix.Id}.level", s, settings));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(all, "ch1.monoLevel", s, settings));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(all, "ch1.trigger.on", s, settings));
        // Moving sound somewhere else asks first.
        Assert.Equal(RemoteVerdict.Confirm, RemoteAccess.Check(all, "ch1.toMain", s, settings));
        Assert.Equal(RemoteVerdict.Confirm, RemoteAccess.Check(all, "ch2.sourceChannel", s, settings));
        Assert.Equal(RemoteVerdict.Confirm, RemoteAccess.Check(all, "ch1.input", s, settings));
        // Never from a tablet: names, sidechain keys, drum samples, phantom power, hard mutes.
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(all, "ch1.name", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(all, "ch1.comp.key", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(all, "ch1.trigger.layers", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(all, "ch1.phantom", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(all, "ch1.hardMute", s, settings));
    }

    [Fact]
    public void Built_in_effects_can_be_set_from_a_tablet_but_plugins_stay_on_the_PC()
    {
        var s = MixState.CreateDefault();
        var fx = new RackItem { Type = "reverb" };
        var plug = new RackItem { Type = "plugin", Plugin = new PluginRef("x.vst3", "id", "Rider", "Someone") };
        s.Channels[0].Rack.AddRange([fx, plug]);
        var who = new RemoteWho(RemoteRole.Engineer, null, RemotePermission.Effects);
        var settings = new RemoteSettings();
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(who, $"ch1.rack.{fx.Id}.bypass", s, settings));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(who, $"ch1.rack.{fx.Id}.p.mix", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(who, $"ch1.rack.{plug.Id}.bypass", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(who, $"ch1.rack.{fx.Id}.plugin", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(who, "ch1.rack.nothere.bypass", s, settings));
    }

    [Fact]
    public void A_musician_with_a_PIN_gets_only_their_own_mixes()
    {
        var s = MixState.CreateDefault();
        var drums = MixParams.AddBus(s, StripKind.Mix, "Drums")!;
        var keys = MixParams.AddBus(s, StripKind.Mix, "Keys")!;
        var settings = new RemoteSettings { Mixes = [drums.Id, keys.Id], Users = [Kemi(keys.Id)] };
        var kemi = RemoteWho.Of(settings.Users[0], keys.Id);
        Assert.Equal([keys.Id], settings.MixesFor(kemi));
        Assert.Equal(RemoteVerdict.Yes, RemoteAccess.Check(kemi, $"ch1.send.{keys.Id}.level", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(kemi with { Mix = drums.Id }, $"ch1.send.{drums.Id}.level", s, settings));
        Assert.Equal(RemoteVerdict.No, RemoteAccess.Check(kemi, "ch1.fader", s, settings));
        // Anyone without a PIN still picks from every mix on the remote.
        Assert.Equal(2, settings.MixesFor(new RemoteWho(RemoteRole.Musician)).Count);
    }

    [Fact]
    public void Each_PIN_belongs_to_one_person()
    {
        var r = new RemoteSettings
        {
            Pin = "9999",
            Users =
            [
                Ada, Tunde with { Pin = "1111" }, new RemoteUser { Name = "Shared", Pin = "9999" }, new RemoteUser { Name = "  ", Pin = "12", Role = RemoteRole.None },
            ],
        }.Clean();
        Assert.Equal("1111", r.Users[0].Pin);
        Assert.Equal("", r.Users[1].Pin); // Ada already has 1111
        Assert.Equal("", r.Users[2].Pin); // the shared engineer PIN
        Assert.Equal("Someone", r.Users[3].Name);
        Assert.Equal(RemoteRole.Musician, r.Users[3].Role);
        Assert.Equal("Ada", r.UserWithPin("1111")?.Name);
        Assert.Null(r.UserWithPin(""));
        Assert.True(r.AnyPin);
        Assert.Equal(RemotePermission.All, Ada.Allowed);
        Assert.Equal(RemotePermission.None, Kemi("mix1").Allowed);
    }

    // ---- Over the network -----------------------------------------------------------------------------

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static async Task<JsonObject> Next(ClientWebSocket ws, string type, Func<JsonObject, bool>? match = null)
    {
        var buf = new byte[512 * 1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("closed");
                ms.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);
            var o = JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray()))!.AsObject();
            if ((string?)o["t"] == type && (match is null || match(o))) return o;
        }
    }

    private static Task Send(ClientWebSocket ws, JsonObject o) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<ClientWebSocket> Open(int port, string device, string? pin = null)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        await Next(ws, "hello");
        await Send(ws, new JsonObject { ["t"] = "hi", ["device"] = device, ["name"] = "Tablet " + device });
        await Next(ws, "hello");
        if (pin is not null) await Send(ws, new JsonObject { ["t"] = "pin", ["pin"] = pin });
        return ws;
    }

    private static void Until(Func<bool> ok)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (!ok() && DateTime.UtcNow < end) Thread.Sleep(20);
        Assert.True(ok());
    }

    [Fact]
    public async Task People_sign_in_with_their_own_PIN_and_get_their_own_permissions()
    {
        using var desk = NewDesk();
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Users = [Ada, Tunde] });
        var port = FreePort();
        await using var server = new RemoteServer(desk);
        Assert.True(await server.StartAsync(port));

        using var tunde = await Open(port, "tab1", "2222");
        var hello = await Next(tunde, "hello");
        Assert.Equal("engineer", (string?)hello["role"]);
        Assert.Equal("Tunde", (string?)hello["user"]);
        Assert.Equal(["faders"], hello["perms"]!.AsArray().Select(x => (string)x!));
        await Send(tunde, new JsonObject { ["t"] = "set", ["path"] = "ch1.fader", ["value"] = -3.0 });
        Until(() => desk.Mix.Channels[0].Fader == -3.0);
        await Send(tunde, new JsonObject { ["t"] = "set", ["path"] = "ch1.eq.0.gain", ["value"] = 6.0 });
        Assert.Equal("The remote cannot change that.", (string?)(await Next(tunde, "error"))["text"]);
        // No scenes permission: a recall is ignored, and the state carries no scenes.
        var state = await Next(tunde, "state");
        Assert.Null(state["scenes"]);

        using var ada = await Open(port, "tab2", "1111");
        Assert.Equal("administrator", (string?)(await Next(ada, "hello"))["role"]);
        Assert.Contains(server.Clients, c => c.User == "Ada" && c.Device == "tab2" && c.DeviceName == "Tablet tab2");

        // The channel page: everything about one strip, and its sends.
        await Send(ada, new JsonObject { ["t"] = "focus", ["strip"] = "ch1" });
        var detail = (await Next(ada, "state", o => o["detail"] is not null))["detail"]!;
        Assert.Equal("ch1", (string?)detail["id"]);
        Assert.NotNull(detail["eq"]?["bands"]);
        Assert.NotNull(detail["sendList"]);
        Assert.NotNull((await Next(ada, "state", o => o["devices"] is not null))["devices"]);

        // Permissions changed on the PC apply straight away.
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Users = [Ada, Tunde with { Permissions = RemotePermission.Faders | RemotePermission.Processing }] });
        var again = await Next(tunde, "hello", h => h["perms"]!.AsArray().Count == 2);
        Assert.Contains("processing", again["perms"]!.AsArray().Select(x => (string)x!));
        await Send(tunde, new JsonObject { ["t"] = "set", ["path"] = "ch1.eq.0.gain", ["value"] = 6.0 });
        Until(() => desk.Mix.Channels[0].Eq.Bands[0].Gain == 6.0);
    }

    [Fact]
    public async Task Routing_and_recalls_wait_for_a_yes_and_others_see_who_is_moving_what()
    {
        using var desk = NewDesk();
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Users = [Ada, Tunde] });
        var port = FreePort();
        await using var server = new RemoteServer(desk);
        Assert.True(await server.StartAsync(port));
        using var ada = await Open(port, "tab2", "1111");
        await Next(ada, "hello");
        using var tunde = await Open(port, "tab1", "2222");
        await Next(tunde, "hello");

        // Taking a channel off the main mix: asked first, done only after the yes.
        await Send(ada, new JsonObject { ["t"] = "set", ["path"] = "ch1.toMain", ["value"] = false });
        var ask = await Next(ada, "confirm");
        Assert.Contains("Take", (string?)ask["text"]);
        Assert.Contains("off the main mix", (string?)ask["text"]);
        Thread.Sleep(200);
        Assert.True(desk.Mix.Channels[0].ToMain);
        await Send(ada, ask["then"]!.AsObject());
        Until(() => !desk.Mix.Channels[0].ToMain);

        // A scene recall, the same way.
        var saved = await desk.SaveAsync(null, "Sunday", "", "Test", false, RecallScope.All, 0);
        desk.Set("ch2.fader", System.Text.Json.JsonSerializer.SerializeToElement(-20.0));
        await Send(ada, new JsonObject { ["t"] = "recall", ["id"] = saved.Id, ["snapshot"] = false });
        ask = await Next(ada, "confirm");
        Assert.Contains("Sunday", (string?)ask["text"]);
        Assert.Equal(-20.0, desk.Mix.Channels[1].Fader);
        await Send(ada, ask["then"]!.AsObject());
        Until(() => desk.Mix.Channels[1].Fader != -20.0);

        // Ada moves a fader: Tunde's tablet is told who is moving it.
        await Send(ada, new JsonObject { ["t"] = "set", ["path"] = "ch3.fader", ["value"] = -6.0 });
        var touch = await Next(tunde, "touch", o => (string?)o["path"] == "ch3.fader");
        Assert.Equal("ch3.fader", (string?)touch["path"]);
        Assert.Equal("Ada", (string?)touch["by"]);
    }

    [Fact]
    public async Task A_tablet_that_drops_off_the_WiFi_comes_back_as_itself_and_changes_nothing()
    {
        using var desk = NewDesk();
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Users = [Ada, Tunde] });
        var port = FreePort();
        await using var server = new RemoteServer(desk);
        Assert.True(await server.StartAsync(port));

        var tunde = await Open(port, "tab1", "2222");
        await Next(tunde, "hello");
        await Send(tunde, new JsonObject { ["t"] = "set", ["path"] = "ch1.fader", ["value"] = -4.0 });
        Until(() => desk.Mix.Channels[0].Fader == -4.0);
        var rev = desk.Rev;
        tunde.Abort();
        tunde.Dispose();
        Until(() => server.Clients.All(c => c.Device != "tab1"));
        Thread.Sleep(300);
        // The link dropped mid-move: the desk is just as it was.
        Assert.Equal(-4.0, desk.Mix.Channels[0].Fader);
        Assert.Equal(rev, desk.Rev);

        // Back on the Wi-Fi: no PIN needed, same person.
        using var back = await Open(port, "tab1");
        var state = await Next(back, "state");
        Assert.Equal("engineer", (string?)state["role"]);
        Assert.Contains(server.Clients, c => c.Device == "tab1" && c.User == "Tunde");

        // Another browser with no id: has to sign in.
        using var other = await Open(port, "tab9");
        Assert.DoesNotContain(server.Clients, c => c.Device == "tab9" && c.Role != RemoteRole.None);
    }

    [Fact]
    public async Task The_administrator_or_the_PC_can_sign_a_tablet_out_and_block_it()
    {
        using var desk = NewDesk();
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Users = [Ada, Tunde] });
        var port = FreePort();
        await using var server = new RemoteServer(desk);
        Assert.True(await server.StartAsync(port));
        using var ada = await Open(port, "tab2", "1111");
        await Next(ada, "hello");
        using var tunde = await Open(port, "tab1", "2222");
        await Next(tunde, "hello");

        // Tunde (an engineer) cannot sign anyone out.
        await Send(tunde, new JsonObject { ["t"] = "signout", ["device"] = "tab2", ["confirm"] = true });
        Thread.Sleep(200);
        Assert.Contains(server.Clients, c => c.Device == "tab2" && c.Role == RemoteRole.Administrator);

        // Ada signs Tunde's tablet out: asked first, then it is back at the PIN.
        await Send(ada, new JsonObject { ["t"] = "signout", ["device"] = "tab1" });
        var ask = await Next(ada, "confirm");
        await Send(ada, ask["then"]!.AsObject());
        Assert.Equal("none", (string?)(await Next(tunde, "hello"))["role"]);
        // It is forgotten: coming back needs the PIN.
        using var again = await Open(port, "tab1");
        Thread.Sleep(200);
        Assert.DoesNotContain(server.Clients, c => c.Device == "tab1" && c.Role != RemoteRole.None);

        // Blocked from the PC: refused, and kept in the settings until unblocked.
        await server.SignOutAsync("tab1", block: true);
        Assert.Contains("tab1", desk.Settings.Remote.Blocked);
        using var blocked = new ClientWebSocket();
        await blocked.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        await Next(blocked, "hello");
        await Send(blocked, new JsonObject { ["t"] = "hi", ["device"] = "tab1" });
        Assert.Contains("taken off the remote", (string?)(await Next(blocked, "blocked"))["text"]);
        desk.UnblockRemote("tab1");
        Assert.DoesNotContain("tab1", desk.Settings.Remote.Blocked);
    }

    [Fact]
    public async Task A_musician_with_one_mix_goes_straight_to_it_and_the_page_installs_like_an_app()
    {
        using var desk = NewDesk();
        Assert.True(desk.Change(m => MixParams.AddBus(m, StripKind.Mix, "Keys wedge") is not null));
        var mixId = desk.Mix.BusesOf(StripKind.Mix).Single(b => b.Name == "Keys wedge").Id;
        desk.ConfigureSurfaces(false, null, null, new RemoteSettings { Mixes = [mixId], Users = [Kemi(mixId)] });
        var port = FreePort();
        await using var server = new RemoteServer(desk);
        Assert.True(await server.StartAsync(port));

        using var kemi = await Open(port, "phone1", "3333");
        var hello = await Next(kemi, "hello");
        Assert.Equal("musician", (string?)hello["role"]);
        Assert.Equal(mixId, (string?)hello["mix"]);
        var state = await Next(kemi, "state");
        Assert.Equal("Keys wedge", (string?)state["mixName"]);
        await Send(kemi, new JsonObject { ["t"] = "set", ["path"] = "ch1.fader", ["value"] = 0.0 });
        Assert.Equal("The remote cannot change that.", (string?)(await Next(kemi, "error"))["text"]);

        using var http = new HttpClient();
        var page = await http.GetStringAsync($"http://127.0.0.1:{port}/");
        Assert.Contains("manifest.webmanifest", page);
        var manifest = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/manifest.webmanifest"))!;
        Assert.Equal("standalone", (string?)manifest["display"]);
        Assert.Contains("<svg", await http.GetStringAsync($"http://127.0.0.1:{port}/icon.svg"));
    }
}
