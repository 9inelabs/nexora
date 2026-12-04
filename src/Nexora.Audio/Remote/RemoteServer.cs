using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Nexora.Audio.Mix;

namespace Nexora.Audio.Remote;

/// <summary>What the remote needs from the desk.</summary>
public interface IRemoteDesk
{
    MixState MixNow();
    /// <summary>Goes up on every change to the mix.</summary>
    long Rev { get; }
    RemoteSettings Remote { get; }
    /// <summary>Each strip's level after its fader, 0 to 1.</summary>
    IReadOnlyDictionary<string, float> Peaks { get; }
    bool Set(string path, JsonElement value);
    /// <summary>The name of the next cue, or null.</summary>
    string? NextCueName { get; }
    bool GoCue(string? id = null);

    // What the engineer's tablet adds (with a default for a desk that has none of it).
    bool BackCue() => false;
    /// <summary>The show's cues in order, with the one that is live now.</summary>
    IReadOnlyList<RemoteCue> Cues => [];
    IReadOnlyList<Mix.SavedMixInfo> SceneList => [];
    IReadOnlyList<Mix.SavedMixInfo> SnapshotList => [];
    bool RecallFromRemote(string id, bool snapshot) => false;
    Nexora.Audio.Record.TapeStatus TapeNow => Nexora.Audio.Record.TapeStatus.Empty;
    /// <summary>Starts (true) or stops the multitrack recorder.</summary>
    bool Record(bool on, string by) => false;
    /// <summary>Keeps a tablet or phone off the remote from now on (saved with the remote's settings).</summary>
    void Block(string device) { }
    /// <summary>Something the engineer at the PC should see in the desk's log.</summary>
    void RemoteNote(string text) { }
}

/// <summary>One cue of the show, as the tablet lists it.</summary>
public sealed record RemoteCue(string Id, string Name, string Notes, bool Current);

/// <summary>A tablet or phone on the remote just now.</summary>
public sealed record RemoteClient(string Address, RemoteRole Role, string? Mix, DateTime SinceUtc, string Device = "", string DeviceName = "", string User = "");

/// <summary>
/// The tablet and phone remote: a small web page served by the sound engine on the church network
/// (http://this-pc:7410). Musicians open it on their phones and turn up what they need in their own
/// wedge or in-ear mix; the engineer, with the PIN, gets every fader, mute and send while walking the room.
/// </summary>
public sealed class RemoteServer : IAsyncDisposable
{
    private readonly IRemoteDesk _desk;
    private readonly Action<string> _log;
    private readonly RemoteAccess.PinGuard _pins = new();
    private readonly Dictionary<int, Session> _sessions = [];
    /// <summary>
    /// Tablets signed in on this run of NEX-Audio, by the id each browser keeps: one that drops off the Wi-Fi
    /// comes back signed in as the same person, without the PIN. Signing out or the administrator forgets it.
    /// </summary>
    private readonly Dictionary<string, (RemoteWho Who, string Pin)> _trusted = [];
    private WebApplication? _web;
    private CancellationTokenSource? _cts;
    private int _next;

    public RemoteServer(IRemoteDesk desk, Action<string>? log = null)
    {
        _desk = desk;
        _log = log ?? (_ => { });
    }

    public int Port { get; private set; }
    public bool Running => _web is not null;
    public string? Error { get; private set; }

    public IReadOnlyList<RemoteClient> Clients
    {
        get
        {
            lock (_sessions)
                return _sessions.Values.Select(s => new RemoteClient(s.Address, s.Role, s.Mix, s.Since, s.Device, s.DeviceName, s.Who.Name)).ToList();
        }
    }

    /// <summary>
    /// Signs a tablet or phone out and forgets it, so it needs the PIN again. With <paramref name="block"/>, it
    /// is kept off the remote altogether (saved, until unblocked on the PC).
    /// </summary>
    public async Task<bool> SignOutAsync(string device, bool block)
    {
        if (string.IsNullOrWhiteSpace(device)) return false;
        Session[] hit;
        lock (_sessions)
        {
            _trusted.Remove(device);
            hit = _sessions.Values.Where(x => x.Device == device).ToArray();
        }
        if (block) _desk.Block(device);
        foreach (var x in hit)
        {
            x.Who = RemoteWho.Nobody;
            x.SentRev = -1;
            try
            {
                await x.SendAsync(block
                    ? new JsonObject { ["t"] = "blocked", ["text"] = "This tablet was taken off the remote at the sound PC." }
                    : new JsonObject { ["t"] = "error", ["text"] = "You were signed out at the sound PC." });
                if (block) await x.CloseAsync();
                else await x.SendAsync(Welcome(x));
            }
            catch (Exception) { x.Abort(); }
        }
        return hit.Length > 0 || block;
    }

    /// <summary>Starts listening on every network card. False (and <see cref="Error"/>) if the port is taken.</summary>
    public async Task<bool> StartAsync(int port)
    {
        await StopAsync();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Any, port);
            k.Limits.MaxRequestBodySize = 64 * 1024;
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(5) });
        app.Run(HandleAsync);
        try
        {
            await app.StartAsync();
        }
        catch (Exception ex)
        {
            await app.DisposeAsync();
            Error = $"Network port {port} is already in use on this PC, so the remote cannot start. Pick another port. ({ex.Message})";
            _log("Remote: " + Error);
            return false;
        }
        _web = app;
        Port = port;
        Error = null;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => PushLoop(_cts.Token));
        _log($"Remote: listening on port {port}.");
        return true;
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        _cts = null;
        Session[] all;
        lock (_sessions) all = [.. _sessions.Values];
        foreach (var s in all) s.Abort();
        if (_web is { } w)
        {
            _web = null;
            try { using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1)); await w.StopAsync(stop.Token); } catch { }
            await w.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task HandleAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (path == "/ws" && ctx.WebSockets.IsWebSocketRequest)
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var s = new Session(ws, ctx.Connection.RemoteIpAddress?.ToString() ?? "?");
            lock (_sessions) _sessions[s.Id = ++_next] = s;
            try
            {
                await s.SendAsync(Welcome(s));
                await ReceiveLoop(s);
            }
            catch (Exception) { }
            finally
            {
                lock (_sessions) _sessions.Remove(s.Id);
            }
            return;
        }
        if (path is "/" or "/index.html")
        {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-store";
            await ctx.Response.WriteAsync(RemotePage.Html);
            return;
        }
        if (path == "/manifest.webmanifest")
        {
            ctx.Response.ContentType = "application/manifest+json";
            await ctx.Response.WriteAsync(RemotePage.Manifest);
            return;
        }
        if (path == "/icon.svg")
        {
            ctx.Response.ContentType = "image/svg+xml";
            ctx.Response.Headers.CacheControl = "max-age=86400";
            await ctx.Response.WriteAsync(RemotePage.Icon);
            return;
        }
        ctx.Response.StatusCode = 404;
    }

    private async Task ReceiveLoop(Session s)
    {
        var buffer = new byte[16 * 1024];
        while (s.Ws.State == WebSocketState.Open)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await s.Ws.ReceiveAsync(buffer, CancellationToken.None);
                if (r.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, r.Count);
                if (ms.Length > 64 * 1024) return;
            } while (!r.EndOfMessage);
            JsonNode? msg;
            try { msg = JsonNode.Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length)); }
            catch (JsonException) { continue; }
            if (msg is JsonObject o) await Handle(s, o);
        }
    }

    /// <summary>One message from a tablet or phone.</summary>
    private async Task Handle(Session s, JsonObject m)
    {
        var settings = _desk.Remote;
        if (s.Device.Length > 0 && settings.Blocked.Contains(s.Device))
        {
            await s.SendAsync(new JsonObject { ["t"] = "blocked", ["text"] = "This tablet was taken off the remote at the sound PC." });
            await s.CloseAsync();
            return;
        }
        switch ((string?)m["t"])
        {
            case "hi":
            {
                // The page's own id (kept in the browser), so a tablet that drops off the Wi-Fi comes back as itself.
                var device = Clean((string?)m["device"], 40);
                s.DeviceName = Clean((string?)m["name"], 60);
                if (device.Length == 0) break;
                s.Device = device;
                if (settings.Blocked.Contains(device))
                {
                    await s.SendAsync(new JsonObject { ["t"] = "blocked", ["text"] = "This tablet was taken off the remote at the sound PC." });
                    await s.CloseAsync();
                    return;
                }
                RemoteWho? back = null;
                lock (_sessions)
                    if (_trusted.TryGetValue(device, out var t) && StillValid(t.Who, t.Pin, settings)) back = t.Who;
                    else _trusted.Remove(device);
                if (back is not null) s.Who = back;
                break;
            }
            case "pin":
            {
                var typed = (string?)m["pin"] ?? "";
                if (!_pins.Blocked(s.Address, DateTime.UtcNow) && settings.UserWithPin(typed) is { } user)
                {
                    _pins.Check(s.Address, typed, typed, DateTime.UtcNow);
                    s.Who = RemoteWho.Of(user);
                    if (user.Role == RemoteRole.Musician && settings.MixesFor(s.Who) is [var only]) s.Who = s.Who with { Mix = only };
                    Trust(s, user.Pin);
                    Log($"{user.Name} signed in on the remote ({RoleName(user.Role)}) from {Where(s)}.");
                }
                else if (_pins.Check(s.Address, typed, settings.Pin, DateTime.UtcNow))
                {
                    s.Who = RemoteWho.SharedEngineer;
                    Trust(s, settings.Pin);
                    Log($"The engineer's remote signed in from {Where(s)}.");
                }
                else
                {
                    await s.SendAsync(new JsonObject
                    {
                        ["t"] = "error",
                        ["text"] = _pins.Blocked(s.Address, DateTime.UtcNow) ? "Too many wrong PINs. Wait a minute and try again." : "That PIN is not right.",
                    });
                    return;
                }
                break;
            }
            case "pick":
            {
                var id = (string?)m["mix"];
                // Anyone may pick a mix on the remote; a musician signed in by name only their own.
                var who = s.Who.Role == RemoteRole.Musician && s.Who.UserId is not null ? s.Who : new RemoteWho(RemoteRole.Musician);
                if (id is null || !settings.MixesFor(who).Contains(id)) return;
                s.Who = who with { Mix = id };
                if (who.UserId is not null) Trust(s, settings.Users.FirstOrDefault(u => u.Id == who.UserId)?.Pin ?? "");
                break;
            }
            case "leave":
                lock (_sessions) _trusted.Remove(s.Device);
                s.Who = RemoteWho.Nobody;
                break;
            case "focus":
            {
                // The strip on the tablet's channel page and the mix on its sends page: they come with the state.
                s.Focus = Clean((string?)m["strip"], 20) is { Length: > 0 } f ? f : null;
                s.FocusBus = Clean((string?)m["bus"], 20) is { Length: > 0 } b ? b : null;
                s.SentRev = -1;
                return;
            }
            case "set":
            {
                var path = (string?)m["path"];
                if (path is null || m["value"] is not { } v) return;
                var mix = _desk.MixNow();
                var value = JsonSerializer.SerializeToElement(v);
                var verdict = RemoteAccess.Check(s.Who, path, mix, settings);
                if (verdict == RemoteVerdict.No)
                {
                    await s.SendAsync(new JsonObject { ["t"] = "error", ["text"] = "The remote cannot change that." });
                    return;
                }
                if (verdict == RemoteVerdict.Confirm && m["confirm"]?.GetValue<bool>() != true)
                {
                    await AskAsync(s, RemoteAccess.Describe(path, mix, value), m);
                    return;
                }
                if (!_desk.Set(path, value))
                {
                    await s.SendAsync(new JsonObject { ["t"] = "error", ["text"] = "That could not be changed." });
                    return;
                }
                if (verdict == RemoteVerdict.Confirm) Log($"{WhoName(s)} changed routing from the remote: {RemoteAccess.Describe(path, mix, value).TrimEnd('?')}.");
                await TouchedAsync(s, path);
                return;
            }
            case "go":
            case "back":
            {
                if (!s.Who.Can(RemotePermission.Scenes)) return;
                var back = (string?)m["t"] == "back";
                var id = back ? null : (string?)m["id"];
                var cues = _desk.Cues;
                var name = back ? cues.TakeWhile(c => !c.Current).LastOrDefault()?.Name : id is null ? _desk.NextCueName : cues.FirstOrDefault(c => c.Id == id)?.Name;
                if (name is null)
                {
                    await s.SendAsync(new JsonObject { ["t"] = "error", ["text"] = back ? "There is no cue before this one." : "There is no next cue." });
                    return;
                }
                if (m["confirm"]?.GetValue<bool>() != true)
                {
                    await AskAsync(s, $"Go to the cue \"{name}\"? The desk changes straight away.", m);
                    return;
                }
                var ok = back ? _desk.BackCue() : _desk.GoCue(id);
                if (ok) Log($"{WhoName(s)} went to the cue \"{name}\" from the remote.");
                s.SentRev = -1;
                return;
            }
            case "recall":
            {
                if (!s.Who.Can(RemotePermission.Scenes)) return;
                var id = (string?)m["id"] ?? "";
                var snapshot = m["snapshot"]?.GetValue<bool>() == true;
                var item = (snapshot ? _desk.SnapshotList : _desk.SceneList).FirstOrDefault(x => x.Id == id);
                if (item is null) return;
                if (m["confirm"]?.GetValue<bool>() != true)
                {
                    await AskAsync(s, $"Recall the {(snapshot ? "snapshot" : "scene")} \"{item.Name}\"? The desk changes straight away.", m);
                    return;
                }
                if (_desk.RecallFromRemote(id, snapshot)) Log($"{WhoName(s)} recalled the {(snapshot ? "snapshot" : "scene")} \"{item.Name}\" from the remote.");
                return;
            }
            case "record":
            {
                if (!s.Who.Can(RemotePermission.Recording)) return;
                var on = m["on"]?.GetValue<bool>() == true;
                var tape = _desk.TapeNow;
                if (!on && tape.State == Nexora.Audio.Record.TapeState.Recording && m["confirm"]?.GetValue<bool>() != true)
                {
                    await AskAsync(s, $"Stop recording \"{tape.TakeName}\"?", m);
                    return;
                }
                try
                {
                    if (_desk.Record(on, WhoName(s))) Log($"{WhoName(s)} {(on ? "started" : "stopped")} the recording from the remote.");
                }
                catch (InvalidOperationException ex)
                {
                    await s.SendAsync(new JsonObject { ["t"] = "error", ["text"] = ex.Message });
                }
                return;
            }
            case "signout":
            {
                // The administrator signs another tablet out (and can block it).
                if (s.Who.Role != RemoteRole.Administrator) return;
                var device = (string?)m["device"] ?? "";
                if (device == s.Device) return;
                var block = m["block"]?.GetValue<bool>() == true;
                if (m["confirm"]?.GetValue<bool>() != true)
                {
                    await AskAsync(s, block ? "Block that tablet? It cannot come back until it is unblocked on the sound PC." : "Sign that tablet out? It needs a PIN to come back.", m);
                    return;
                }
                await SignOutAsync(device, block);
                Log($"{WhoName(s)} {(block ? "blocked" : "signed out")} a tablet from the remote.");
                return;
            }
            default:
                return;
        }
        s.SentRev = -1;
        await s.SendAsync(Welcome(s));
    }

    private static string Clean(string? text, int max) =>
        new string((text ?? "").Where(c => !char.IsControl(c)).Take(max).ToArray()).Trim();

    private static string RoleName(RemoteRole r) => r switch
    {
        RemoteRole.Administrator => "administrator",
        RemoteRole.Engineer => "engineer",
        RemoteRole.Musician => "musician",
        _ => "not signed in",
    };

    private static string WhoName(Session s) => s.Who.Name.Length > 0 ? s.Who.Name : "The engineer";

    private static string Where(Session s) => s.DeviceName.Length > 0 ? $"{s.DeviceName} ({s.Address})" : s.Address;

    private void Log(string text)
    {
        _log("Remote: " + text);
        try { _desk.RemoteNote(text); } catch (Exception) { }
    }

    private void Trust(Session s, string pin)
    {
        if (s.Device.Length == 0) return;
        lock (_sessions) _trusted[s.Device] = (s.Who, pin);
    }

    /// <summary>A tablet coming back: still the same person, with the same PIN and role as when it signed in.</summary>
    private static bool StillValid(RemoteWho who, string pin, RemoteSettings settings)
    {
        if (who.UserId is null) return who.IsDesk && settings.Pin.Length >= 4 && settings.Pin == pin;
        return settings.Users.FirstOrDefault(u => u.Id == who.UserId) is { } u && u.Pin == pin && u.Role == who.Role
               && (u.Role != RemoteRole.Musician || who.Mix is null || settings.MixesFor(who).Contains(who.Mix));
    }

    /// <summary>Asks the tablet to confirm; it sends the same message back with "confirm" if the person says yes.</summary>
    private static Task AskAsync(Session s, string text, JsonObject original)
    {
        var again = (JsonObject)original.DeepClone();
        again["confirm"] = true;
        return s.SendAsync(new JsonObject { ["t"] = "confirm", ["text"] = text, ["then"] = again });
    }

    /// <summary>Tells every other tablet who is moving this control, so two people do not fight over it.</summary>
    private async Task TouchedAsync(Session from, string path)
    {
        Session[] others;
        lock (_sessions) others = _sessions.Values.Where(x => x != from && x.Who.Role != RemoteRole.None).ToArray();
        var msg = new JsonObject { ["t"] = "touch", ["path"] = path, ["by"] = from.Who.Name.Length > 0 ? from.Who.Name : from.DeviceName.Length > 0 ? from.DeviceName : "Another tablet" };
        foreach (var o in others)
            try { await o.SendAsync(msg); }
            catch (Exception) { o.Abort(); }
    }

    private JsonObject Welcome(Session s)
    {
        var mix = _desk.MixNow();
        var settings = _desk.Remote;
        var choices = new JsonArray();
        var who = s.Who.Role == RemoteRole.Musician && s.Who.UserId is not null ? s.Who : null;
        foreach (var m in RemoteAccess.MusicianMixes(mix, settings, who)) choices.Add(new JsonObject { ["id"] = m.Id, ["name"] = MixState.Label(m) });
        var perms = new JsonArray();
        foreach (var p in Enum.GetValues<RemotePermission>().Where(p => p is not (RemotePermission.None or RemotePermission.All) && s.Who.Can(p)))
            perms.Add(p.ToString().ToLowerInvariant());
        return new JsonObject
        {
            ["t"] = "hello",
            ["role"] = s.Role.ToString().ToLowerInvariant(),
            ["user"] = s.Who.Name,
            ["mix"] = s.Who.Mix,
            ["perms"] = perms,
            ["mixes"] = choices,
            ["engineer"] = settings.AnyPin,
        };
    }

    /// <summary>The whole picture for one remote: its strips, their levels and (for a musician) their sends.</summary>
    public static JsonObject State(RemoteRole role, string? mixId, MixState mix, string? nextCue) =>
        State(role == RemoteRole.Musician ? new RemoteWho(role, mixId) : role is RemoteRole.Engineer ? RemoteWho.SharedEngineer
            : new RemoteWho(role, null, role == RemoteRole.Administrator ? RemotePermission.All : RemotePermission.None), mix, nextCue, null, null, null);

    /// <summary>
    /// The whole picture for one remote. A musician gets the strips that can feed their mix with their sends; the
    /// engineer every strip with its fader, routing and (for the mix on the sends page) its send, plus everything about
    /// the strip open on the channel page, the scenes, the cues and the recorder.
    /// </summary>
    internal static JsonObject State(RemoteWho who, MixState mix, string? nextCue, string? focus, string? focusBus, IRemoteDesk? desk)
    {
        var role = who.Role;
        var strips = new JsonArray();
        var bus = who.Mix is null ? null : mix.Find(who.Mix);
        var sendsTo = who.IsDesk && focusBus is not null && mix.Find(focusBus) is { Kind: StripKind.Mix or StripKind.Fx or StripKind.Matrix } fb ? fb : null;
        foreach (var st in RemoteAccess.Strips(role, who.Mix, mix))
        {
            var o = new JsonObject
            {
                ["id"] = st.Id,
                ["name"] = MixState.Label(st),
                ["kind"] = st.Kind.ToString().ToLowerInvariant(),
                ["colour"] = st.Colour,
                ["icon"] = Mix.ChannelIcons.Find(st.Icon)?.Path,
            };
            if (role == RemoteRole.Musician && bus is not null)
            {
                var send = st.SendTo(bus.Id);
                o["level"] = send?.Level ?? Dsp.Db.Floor;
                o["on"] = send?.On ?? false;
            }
            else
            {
                o["level"] = st.Fader;
                o["on"] = !st.Mute;
                o["solo"] = st.Solo;
                o["pan"] = st.Pan;
                o["hard"] = st.HardMute;
                if (who.IsDesk)
                {
                    o["number"] = st.Kind == StripKind.Channel ? mix.Channels.IndexOf(st) + 1 : st.Number;
                    o["toMain"] = st.ToMain;
                    o["toMono"] = st.ToMono;
                    o["groups"] = new JsonArray(st.Groups.Select(g => (JsonNode)JsonValue.Create(g)!).ToArray());
                    o["canGroup"] = st.Kind is StripKind.Channel or StripKind.Fx;
                    if (sendsTo is not null && Routing.CanSend(st, sendsTo))
                    {
                        var send = st.SendTo(sendsTo.Id);
                        o["send"] = send?.Level ?? Dsp.Db.Floor;
                        o["sendOn"] = send?.On ?? false;
                    }
                }
            }
            strips.Add(o);
        }
        var state = new JsonObject { ["t"] = "state", ["role"] = role.ToString().ToLowerInvariant(), ["strips"] = strips };
        if (bus is not null)
        {
            state["mix"] = bus.Id;
            state["mixName"] = MixState.Label(bus);
            state["master"] = bus.Fader;
        }
        if (who.IsDesk)
        {
            state["next"] = nextCue;
            state["sendsTo"] = sendsTo?.Id;
            state["mono"] = mix.MainSettings.MonoFrom == MonoSource.Assigned;
            var buses = new JsonArray();
            foreach (var b in mix.Buses.Where(b => b.Kind is StripKind.Mix or StripKind.Fx or StripKind.Matrix or StripKind.Group))
                buses.Add(new JsonObject { ["id"] = b.Id, ["name"] = MixState.Label(b), ["kind"] = b.Kind.ToString().ToLowerInvariant(), ["colour"] = b.Colour });
            state["buses"] = buses;
            if (focus is not null && mix.Find(focus) is { } f) state["detail"] = Detail(f, mix);
            if (desk is not null && who.Can(RemotePermission.Scenes))
            {
                state["scenes"] = Saved(desk.SceneList);
                state["snapshots"] = Saved(desk.SnapshotList);
                var cues = new JsonArray();
                foreach (var c in desk.Cues) cues.Add(new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["notes"] = c.Notes, ["current"] = c.Current });
                state["cues"] = cues;
            }
        }
        return state;
    }

    private static JsonArray Saved(IEnumerable<Mix.SavedMixInfo> list)
    {
        var a = new JsonArray();
        foreach (var x in list) a.Add(new JsonObject { ["id"] = x.Id, ["name"] = x.Name, ["notes"] = x.Notes });
        return a;
    }

    /// <summary>One strip in full for the channel page: its settings as the desk keeps them, its sends and where it can go.</summary>
    private static JsonObject Detail(Strip st, MixState mix)
    {
        var o = JsonSerializer.SerializeToNode(st, MixState.Json)!.AsObject();
        // Drum samples stay on the PC.
        if (o["trigger"] is JsonObject t)
        {
            t.Remove("layers");
            t["ready"] = st.Trigger.Layers.Any(l => l.Samples.Count > 0);
        }
        o["label"] = MixState.Label(st);
        o["number"] = st.Kind == StripKind.Channel ? mix.Channels.IndexOf(st) + 1 : st.Number;
        var sends = new JsonArray();
        foreach (var b in mix.Buses.Where(b => b.Kind is StripKind.Mix or StripKind.Fx or StripKind.Matrix && Routing.CanSend(st, b)))
        {
            var send = st.SendTo(b.Id);
            sends.Add(new JsonObject
            {
                ["bus"] = b.Id, ["name"] = MixState.Label(b), ["kind"] = b.Kind.ToString().ToLowerInvariant(), ["colour"] = b.Colour,
                ["level"] = send?.Level ?? Dsp.Db.Floor, ["on"] = send?.On ?? false,
            });
        }
        o["sendList"] = sends;
        var groups = new JsonArray();
        foreach (var g in mix.BusesOf(StripKind.Group).Where(g => Routing.CanGroup(st, g)))
            groups.Add(new JsonObject { ["id"] = g.Id, ["name"] = MixState.Label(g), ["on"] = st.Groups.Contains(g.Id) });
        o["groupList"] = groups;
        // Each insert with the controls of its settings (built-in effects only; plugins open on the PC).
        var inserts = new JsonArray();
        foreach (var r in st.Rack)
        {
            var info = r.Type == "plugin" ? null : Effects.Get(r.Type);
            var ps = new JsonArray();
            foreach (var p in info?.Params ?? [])
                ps.Add(new JsonObject
                {
                    ["key"] = p.Key, ["label"] = p.Label, ["min"] = p.Min, ["max"] = p.Max, ["unit"] = p.Unit, ["log"] = p.Log,
                    ["step"] = p.Step, ["value"] = r.P(p.Key, p.Default),
                });
            inserts.Add(new JsonObject { ["id"] = r.Id, ["name"] = Effects.NameOf(r), ["bypass"] = r.Bypass, ["plugin"] = r.Type == "plugin", ["params"] = ps });
        }
        o["inserts"] = inserts;
        o.Remove("rack");
        return o;
    }

    /// <summary>The scenes, snapshots and cues as they stand: the state goes again when this changes.</summary>
    private static string ShowKey(IRemoteDesk d) =>
        string.Join(",", d.SceneList.Select(x => x.Id + x.Name)) + "|" + string.Join(",", d.SnapshotList.Select(x => x.Id + x.Name)) + "|"
        + string.Join(",", d.Cues.Select(c => c.Id + c.Name + (c.Current ? "*" : "")));

    private static JsonObject Tape(Nexora.Audio.Record.TapeStatus t) => new()
    {
        ["state"] = t.State.ToString().ToLowerInvariant(),
        ["name"] = t.TakeName,
        ["pos"] = Math.Round(t.Position, 1),
        ["left"] = Math.Round(t.MinutesLeft),
        ["playback"] = t.Playback,
        ["ready"] = t.Ready,
    };

    private async Task PushLoop(CancellationToken ct)
    {
        var tick = 0;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(100, ct); }
            catch (OperationCanceledException) { return; }
            Session[] all;
            lock (_sessions) all = [.. _sessions.Values];
            if (all.Length == 0) continue;
            tick++;
            var rev = _desk.Rev;
            MixState? mix = null;
            var peaks = _desk.Peaks;
            var settings = _desk.Remote;
            string? showKey = null;
            JsonObject? tape = null;
            foreach (var s in all.Where(x => x.Role != RemoteRole.None))
            {
                try
                {
                    // The engineer took this mix off the remote, or changed the person's PIN or role, or switched the PIN off: back to the start.
                    var gone = s.Role == RemoteRole.Musician && (s.Mix is null ? s.Who.UserId is null : !settings.MixesFor(s.Who).Contains(s.Mix))
                               || s.Who.UserId is { } uid && settings.Users.FirstOrDefault(u => u.Id == uid) is not { } usr
                               || s.Who.UserId is null && s.Who.IsDesk && settings.Pin.Length < 4;
                    if (!gone && s.Who.UserId is { } id2 && settings.Users.FirstOrDefault(u => u.Id == id2) is { } now
                        && (now.Role != s.Who.Role || now.Allowed != s.Who.Allowed || now.Name != s.Who.Name))
                    {
                        // Permissions changed on the PC: they apply straight away.
                        s.Who = RemoteWho.Of(now, s.Who.Role == RemoteRole.Musician ? s.Who.Mix : null);
                        s.SentRev = -1;
                        await s.SendAsync(Welcome(s));
                    }
                    if (gone)
                    {
                        lock (_sessions) _trusted.Remove(s.Device);
                        s.Who = RemoteWho.Nobody;
                        await s.SendAsync(Welcome(s));
                        continue;
                    }
                    if (s.Role == RemoteRole.Musician && s.Mix is null) continue;
                    var key = s.Who.Can(RemotePermission.Scenes) ? showKey ??= ShowKey(_desk) : "";
                    // The state when it changed (and every few seconds anyway), the meters ten times a second.
                    if (s.SentRev != rev || s.ShowKey != key || tick % 30 == 0)
                    {
                        mix ??= _desk.MixNow();
                        s.Order = RemoteAccess.Strips(s.Role, s.Mix, mix).Select(x => x.Id).ToArray();
                        s.SentRev = rev;
                        s.ShowKey = key;
                        var st = State(s.Who, mix, _desk.NextCueName, s.Focus, s.FocusBus, _desk);
                        if (s.Who.Role == RemoteRole.Administrator) st["devices"] = Devices(s);
                        await s.SendAsync(st);
                    }
                    var meters = new JsonArray();
                    foreach (var id in s.Order) meters.Add(Math.Round(peaks.GetValueOrDefault(id), 3));
                    if (s.Mix is { } mixId) meters.Add(Math.Round(peaks.GetValueOrDefault(mixId), 3));
                    var msg = new JsonObject { ["t"] = "meters", ["v"] = meters };
                    if (s.Who.IsDesk) msg["tape"] = (tape ??= Tape(_desk.TapeNow)).DeepClone();
                    await s.SendAsync(msg);
                }
                catch (Exception) { s.Abort(); }
            }
        }
    }

    /// <summary>The tablets and phones on the remote, for the administrator's list.</summary>
    private JsonArray Devices(Session me)
    {
        var a = new JsonArray();
        lock (_sessions)
            foreach (var x in _sessions.Values.OrderBy(x => x.Since))
                a.Add(new JsonObject
                {
                    ["device"] = x.Device,
                    ["name"] = x.DeviceName.Length > 0 ? x.DeviceName : x.Address,
                    ["user"] = x.Who.Name,
                    ["role"] = RoleName(x.Who.Role),
                    ["me"] = x == me,
                });
        return a;
    }

    private sealed class Session(WebSocket ws, string address)
    {
        private readonly SemaphoreSlim _write = new(1, 1);
        public int Id;
        public WebSocket Ws { get; } = ws;
        public string Address { get; } = address;
        public DateTime Since { get; } = DateTime.UtcNow;
        public RemoteWho Who = RemoteWho.Nobody;
        public RemoteRole Role => Who.Role;
        public string? Mix => Who.Mix;
        public string Device = "";
        public string DeviceName = "";
        public string? Focus;
        public string? FocusBus;
        public string ShowKey = "";
        public long SentRev = -1;
        public string[] Order = [];

        public async Task SendAsync(JsonObject msg)
        {
            var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
            if (!await _write.WaitAsync(1000)) return;
            try
            {
                if (Ws.State == WebSocketState.Open) await Ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            finally { _write.Release(); }
        }

        /// <summary>Closes the link properly, so the last message arrives before it goes.</summary>
        public async Task CloseAsync()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                if (Ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await Ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Taken off the remote", cts.Token);
            }
            catch (Exception) { Abort(); }
        }

        public void Abort()
        {
            try { Ws.Abort(); } catch { }
        }
    }
}
