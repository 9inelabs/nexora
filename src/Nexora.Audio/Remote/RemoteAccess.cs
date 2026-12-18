using Nexora.Audio.Mix;

namespace Nexora.Audio.Remote;

/// <summary>Who is holding the tablet or phone.</summary>
public enum RemoteRole
{
    /// <summary>Not signed in yet: can only pick a monitor mix or type the PIN.</summary>
    None,
    /// <summary>A musician on their own monitor mix: only what goes into that mix, and its overall level.</summary>
    Musician,
    /// <summary>The engineer with a tablet: what their permissions allow (by default the whole service mix).</summary>
    Engineer,
    /// <summary>Everything an engineer can do, and can also see the tablets and phones on the remote and sign them out.</summary>
    Administrator,
}

/// <summary>What one person on the remote may touch. Set per person on the sound PC (Remote tab).</summary>
[Flags]
public enum RemotePermission
{
    None = 0,
    /// <summary>Faders, mutes, pans and solos.</summary>
    Faders = 1,
    /// <summary>Trim, polarity, delay, filters, EQ, gate, compressor, dynamic EQ and drive.</summary>
    Processing = 2,
    /// <summary>Bypass and settings of the built-in effects on inserts and effect returns.</summary>
    Effects = 4,
    /// <summary>Sends to mixes, effects and matrices (sends on faders).</summary>
    Sends = 8,
    /// <summary>Main and mono assign, subgroups, a channel's source. Each change asks to confirm.</summary>
    Routing = 16,
    /// <summary>Scenes, snapshots and show cues. Each recall asks to confirm.</summary>
    Scenes = 32,
    /// <summary>Start and stop the multitrack recorder. Stopping asks to confirm.</summary>
    Recording = 64,
    /// <summary>Drum triggers: on or off, level, blend and sensitivity (loading samples stays on the PC).</summary>
    Triggers = 128,
    All = Faders | Processing | Effects | Sends | Routing | Scenes | Recording | Triggers,
}

/// <summary>One person who may sign in on a tablet or phone with their own PIN.</summary>
public sealed record RemoteUser
{
    public string Id { get; init; } = Guid.NewGuid().ToString("n")[..8];
    public string Name { get; init; } = "";
    public RemoteRole Role { get; init; } = RemoteRole.Engineer;
    /// <summary>4 to 8 digits, different for each person.</summary>
    public string Pin { get; init; } = "";
    /// <summary>For engineers. Administrators always have everything; musicians only their mix.</summary>
    public RemotePermission Permissions { get; init; } = RemotePermission.All;
    /// <summary>For musicians: the mixes they may open (empty: any mix that is on the remote).</summary>
    public List<string> Mixes { get; init; } = [];

    public RemotePermission Allowed => Role switch
    {
        RemoteRole.Administrator => RemotePermission.All,
        RemoteRole.Engineer => Permissions,
        _ => RemotePermission.None,
    };
}

/// <summary>What the remote decides about one change.</summary>
public enum RemoteVerdict
{
    /// <summary>Refused, whatever the page sends.</summary>
    No,
    /// <summary>Done straight away.</summary>
    Yes,
    /// <summary>Done only once the person has confirmed it on the tablet.</summary>
    Confirm,
}

/// <summary>Who one remote is, once signed in.</summary>
public sealed record RemoteWho(RemoteRole Role, string? Mix = null, RemotePermission Allowed = RemotePermission.None, string Name = "", string? UserId = null)
{
    public static readonly RemoteWho Nobody = new(RemoteRole.None);
    public bool IsDesk => Role is RemoteRole.Engineer or RemoteRole.Administrator;
    public bool Can(RemotePermission p) => IsDesk && (Allowed & p) == p;

    /// <summary>The older shared engineer PIN: faders, mutes, pans, solos, sends and cues, as before.</summary>
    public static RemoteWho SharedEngineer => new(RemoteRole.Engineer, null, RemotePermission.Faders | RemotePermission.Sends | RemotePermission.Scenes, "Engineer");

    public static RemoteWho Of(RemoteUser u, string? mix = null) => u.Role == RemoteRole.Musician
        ? new(RemoteRole.Musician, mix, RemotePermission.None, u.Name, u.Id)
        : new(u.Role, null, u.Allowed, u.Name, u.Id);
}

/// <summary>The tablet and phone remote's settings (Remote tab).</summary>
public sealed record RemoteSettings
{
    public const int DefaultPort = 7410;
    public bool On { get; init; }
    public int Port { get; init; } = DefaultPort;
    /// <summary>4 to 8 digits for the engineer's full remote. Empty: no full remote, only musicians' mixes.</summary>
    public string Pin { get; init; } = "";
    /// <summary>The mixes musicians may change from their phones ("mix1", "mix4").</summary>
    public List<string> Mixes { get; init; } = [];

    /// <summary>The admin remote: NEX-Audio on another laptop runs the whole desk (off unless switched on, and only with its own PIN).</summary>
    public bool Laptops { get; init; }
    public int LaptopPort { get; init; } = LaptopLink.DefaultPort;
    /// <summary>4 to 8 digits a laptop must know. Empty: no laptop can connect.</summary>
    public string LaptopPin { get; init; } = "";

    /// <summary>People with their own PIN, role and permissions.</summary>
    public List<RemoteUser> Users { get; init; } = [];
    /// <summary>Tablets and phones the administrator blocked (by the id each browser keeps).</summary>
    public List<string> Blocked { get; init; } = [];

    private static string CleanPin(string? pin) => new string((pin ?? "").Where(char.IsDigit).Take(8).ToArray()) is { Length: >= 4 } p ? p : "";

    /// <summary>The laptop port, never the same as the phones' port.</summary>
    private static int CleanLaptopPort(int laptop, int phones)
    {
        var p = laptop is >= 1024 and <= 65535 ? laptop : LaptopLink.DefaultPort;
        return p != phones ? p : phones == LaptopLink.DefaultPort ? LaptopLink.DefaultPort + 1 : LaptopLink.DefaultPort;
    }

    public RemoteSettings Clean() => this with
    {
        Port = Port is >= 1024 and <= 65535 ? Port : DefaultPort,
        LaptopPort = CleanLaptopPort(LaptopPort, Port is >= 1024 and <= 65535 ? Port : DefaultPort),
        LaptopPin = CleanPin(LaptopPin),
        Pin = CleanPin(Pin),
        Mixes = (Mixes ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().Take(MixState.MaxMix).ToList(),
        Users = CleanUsers(Users, CleanPin(Pin)),
        Blocked = (Blocked ?? []).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct().Take(200).ToList(),
    };

    /// <summary>Named people, each PIN used once (and never the shared engineer PIN), at most 40.</summary>
    private static List<RemoteUser> CleanUsers(List<RemoteUser>? users, string shared)
    {
        var seen = new HashSet<string>();
        if (shared.Length > 0) seen.Add(shared);
        var list = new List<RemoteUser>();
        foreach (var u in users ?? [])
        {
            if (u is null || list.Count >= 40) continue;
            var pin = CleanPin(u.Pin);
            if (pin.Length > 0 && !seen.Add(pin)) pin = "";
            list.Add(u with
            {
                Id = string.IsNullOrWhiteSpace(u.Id) ? Guid.NewGuid().ToString("n")[..8] : u.Id,
                Name = (u.Name ?? "").Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 40)] : "Someone",
                Role = u.Role == RemoteRole.None ? RemoteRole.Musician : u.Role,
                Pin = pin,
                Permissions = u.Permissions & RemotePermission.All,
                Mixes = (u.Mixes ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList(),
            });
        }
        return list;
    }

    /// <summary>The person with this PIN, if any.</summary>
    public RemoteUser? UserWithPin(string typed) => typed.Length >= 4 ? Users.FirstOrDefault(u => u.Pin == typed) : null;

    /// <summary>True when anyone can sign in with a PIN (the shared engineer PIN or a person's own).</summary>
    public bool AnyPin => Pin.Length >= 4 || Users.Any(u => u.Pin.Length >= 4);

    /// <summary>The mixes a musician may open: theirs if set, otherwise every mix on the remote.</summary>
    public IReadOnlyList<string> MixesFor(RemoteWho who) =>
        who.UserId is { } id && Users.FirstOrDefault(u => u.Id == id) is { Mixes.Count: > 0 } u ? Mixes.Intersect(u.Mixes).ToList() : Mixes;
}

/// <summary>What a remote may change. Everything else is refused, whatever the page sends.</summary>
public static class RemoteAccess
{
    /// <summary>The paths each permission opens, by the strip field they start with.</summary>
    private static readonly Dictionary<string, RemotePermission> Fields = new()
    {
        ["fader"] = RemotePermission.Faders, ["mute"] = RemotePermission.Faders, ["pan"] = RemotePermission.Faders, ["solo"] = RemotePermission.Faders,
        ["trim"] = RemotePermission.Processing, ["invert"] = RemotePermission.Processing, ["delayMs"] = RemotePermission.Processing,
        ["hpf"] = RemotePermission.Processing, ["lpf"] = RemotePermission.Processing, ["eq"] = RemotePermission.Processing,
        ["gate"] = RemotePermission.Processing, ["comp"] = RemotePermission.Processing, ["dynEq"] = RemotePermission.Processing,
        ["drive"] = RemotePermission.Processing, ["order"] = RemotePermission.Processing,
        ["rack"] = RemotePermission.Effects,
        ["send"] = RemotePermission.Sends,
        ["toMain"] = RemotePermission.Routing, ["toMono"] = RemotePermission.Routing, ["monoLevel"] = RemotePermission.Routing,
        ["toCentre"] = RemotePermission.Routing, ["group"] = RemotePermission.Routing,
        ["input"] = RemotePermission.Routing, ["sourceChannel"] = RemotePermission.Routing, ["sourceTap"] = RemotePermission.Routing,
        ["trigger"] = RemotePermission.Triggers,
    };

    /// <summary>Settings inside processing that the tablet never changes (sidechain keys, plugin state).</summary>
    private static readonly HashSet<string> NeverInside = ["key", "plugin", "layers", "samples"];

    /// <summary>Changes that move sound somewhere else: each asks to confirm (levels such as the mono level do not).</summary>
    private static readonly HashSet<string> Weighty = ["toMain", "toMono", "toCentre", "group", "input", "sourceChannel", "sourceTap"];

    /// <summary>The drum trigger settings a tablet may change.</summary>
    private static readonly HashSet<string> TriggerFields = ["on", "level", "blend", "threshold", "dynamics", "pitch"];

    /// <summary>The older yes/no check, kept for musicians' phones and existing callers.</summary>
    public static bool MayChange(RemoteRole role, string? mixId, string path, MixState s, RemoteSettings settings) =>
        Check(role switch
        {
            RemoteRole.Engineer => RemoteWho.SharedEngineer,
            RemoteRole.Administrator => new RemoteWho(RemoteRole.Administrator, null, RemotePermission.All),
            RemoteRole.Musician => new RemoteWho(RemoteRole.Musician, mixId),
            _ => RemoteWho.Nobody,
        }, path, s, settings) == RemoteVerdict.Yes;

    /// <summary>What happens if this remote changes this setting.</summary>
    public static RemoteVerdict Check(RemoteWho who, string path, MixState s, RemoteSettings settings)
    {
        var seg = path.Split('.');
        if (seg.Length < 2 || s.Find(seg[0]) is not { } strip) return RemoteVerdict.No;
        if (who.Role == RemoteRole.Musician)
        {
            var mixId = who.Mix;
            if (mixId is null || !settings.MixesFor(who).Contains(mixId) || s.Find(mixId) is not { Kind: StripKind.Mix, LiveInput: null } mix) return RemoteVerdict.No;
            // Their mix's overall level.
            if (seg.Length == 2) return strip.Id == mix.Id && seg[1] == "fader" ? RemoteVerdict.Yes : RemoteVerdict.No;
            // How much of each channel, effect or group is in it.
            return seg.Length == 4 && seg[1] == "send" && seg[2] == mix.Id && seg[3] is "level" or "on" && Routing.CanSend(strip, mix)
                ? RemoteVerdict.Yes : RemoteVerdict.No;
        }
        if (!who.IsDesk || !Fields.TryGetValue(seg[1], out var need) || !who.Can(need)) return RemoteVerdict.No;
        if (seg.Skip(2).Any(x => NeverInside.Contains(x))) return RemoteVerdict.No;
        switch (seg[1])
        {
            case "fader" or "mute" or "pan" or "solo" or "trim" or "invert" or "delayMs" or "order" or "monoLevel"
                or "toMain" or "toMono" or "toCentre" or "input" or "sourceChannel" or "sourceTap":
                if (seg.Length != 2) return RemoteVerdict.No;
                break;
            case "send":
                if (seg.Length != 4 || seg[3] is not ("level" or "on") || s.Find(seg[2]) is null) return RemoteVerdict.No;
                break;
            case "group":
                if (seg.Length != 3) return RemoteVerdict.No;
                break;
            case "rack":
                // Bypass, or a setting of a built-in effect. Plugins keep their own windows on the PC.
                if (strip.Rack.FirstOrDefault(r => seg.Length > 2 && r.Id == seg[2]) is not { } item || item.Type == "plugin") return RemoteVerdict.No;
                if (!(seg.Length == 4 && seg[3] == "bypass" || seg.Length == 5 && seg[3] == "p")) return RemoteVerdict.No;
                break;
            case "trigger":
                if (strip.Kind != StripKind.Channel || seg.Length != 3 || !TriggerFields.Contains(seg[2])) return RemoteVerdict.No;
                break;
            default:
                if (seg.Length < 3) return RemoteVerdict.No;
                break;
        }
        return Weighty.Contains(seg[1]) ? RemoteVerdict.Confirm : RemoteVerdict.Yes;
    }

    /// <summary>The plain words a tablet shows before a change that needs confirming.</summary>
    public static string Describe(string path, MixState s, System.Text.Json.JsonElement value)
    {
        var seg = path.Split('.');
        var strip = s.Find(seg[0]);
        var name = strip is null ? seg[0] : MixState.Label(strip);
        var on = value.ValueKind == System.Text.Json.JsonValueKind.True;
        return seg.Length < 2 ? path : seg[1] switch
        {
            "toMain" => on ? $"Send {name} to the main mix?" : $"Take {name} off the main mix?",
            "toMono" => on ? $"Send {name} to mono / sub?" : $"Take {name} off mono / sub?",
            "toCentre" => on ? $"Send {name} to the centre?" : $"Take {name} off the centre?",
            "group" when seg.Length == 3 => $"{(on ? "Put" : "Take")} {name} {(on ? "in" : "out of")} {(s.Find(seg[2]) is { } g ? MixState.Label(g) : "that subgroup")}?",
            "input" => $"Change where {name} comes from (card input {value})?",
            "sourceChannel" => value.TryGetInt32(out var c) && c > 0 ? $"Make {name} take its sound from channel {c}?" : $"Put {name} back on its own input?",
            "sourceTap" => $"Change where {name} picks up its source channel?",
            _ => $"Change {name}?",
        };
    }

    /// <summary>The mixes a musician can choose from.</summary>
    public static IEnumerable<Strip> MusicianMixes(MixState s, RemoteSettings settings, RemoteWho? who = null) =>
        s.BusesOf(StripKind.Mix).Where(m => m.LiveInput is null && (who is null ? settings.Mixes : settings.MixesFor(who)).Contains(m.Id)).OrderBy(m => m.Number);

    /// <summary>The strips a remote shows: for a musician, the ones that can feed their mix; for the engineer, every strip.</summary>
    public static IEnumerable<Strip> Strips(RemoteRole role, string? mixId, MixState s)
    {
        if (role is RemoteRole.Engineer or RemoteRole.Administrator) return s.AllStrips().Where(x => x.Kind is not (StripKind.Centre or StripKind.Mono) || x.Kind == StripKind.Centre && s.IsLcr);
        if (mixId is null || s.Find(mixId) is not { } mix) return [];
        return s.Channels.Concat(s.BusesOf(StripKind.Fx)).Concat(s.BusesOf(StripKind.Group)).Where(x => Routing.CanSend(x, mix));
    }

    /// <summary>
    /// Five wrong PINs from one address and it must wait a minute. A phone on the church Wi-Fi cannot
    /// simply try every PIN.
    /// </summary>
    public sealed class PinGuard
    {
        private readonly Dictionary<string, (int Misses, DateTime Until)> _seen = [];

        public bool Blocked(string who, DateTime now)
        {
            lock (_seen) return _seen.TryGetValue(who, out var s) && s.Until > now;
        }

        public bool Check(string who, string typed, string pin, DateTime now)
        {
            lock (_seen)
            {
                if (_seen.TryGetValue(who, out var s) && s.Until > now) return false;
                if (pin.Length >= 4 && typed == pin)
                {
                    _seen.Remove(who);
                    return true;
                }
                var misses = s.Misses + 1;
                _seen[who] = misses >= 5 ? (0, now.AddMinutes(1)) : (misses, DateTime.MinValue);
                return false;
            }
        }
    }
}
