using Nexora.Audio.Mix;

namespace Nexora.Audio.X32;

public record ConsoleReturn(int Usb, int Channel);
public record ConsoleRouteRow(string Source, string Rack, string Card, string Destination, string Previous);
public record ConsoleRoutes(X32Info Device, Dictionary<string, int> Values)
{
    public int this[string key] => Values[key];
    public bool Matches(ConsoleRoutes other) => Device == other.Device && Values.Count == other.Values.Count &&
        Values.All(p => other.Values.TryGetValue(p.Key, out var v) && v == p.Value);
}

public record ConsolePatch(ConsoleRoutes Before, ConsoleRoutes After, ConsoleRouteRow[] Rows)
{
    // Prepare unused User In slots before changing a bank. On recovery, detach the bank first.
    public IEnumerable<string> Changes => X32Routing.Writable.Where(k => Before[k] != After[k]);
    public ConsolePatch Recovery(ConsoleRoutes current)
    {
        X32Routing.Validate(Before);
        X32Routing.Validate(After);
        if (Before.Device != current.Device || After.Device != current.Device ||
            current.Values.Any(p => Before[p.Key] != p.Value &&
                (!X32Routing.Writable.Contains(p.Key) || After[p.Key] != p.Value)))
            throw new InvalidOperationException("Console or routing changed outside this patch. Compare the backup before manual recovery.");
        return new(current, Before, Rows);
    }
}

/// <summary>Firmware 4 OSC routing enums. A channel source indexes an input slot, not a card socket.</summary>
public static class X32Routing
{
    public const string Switch = "/config/routing/routswitch";
    public static string Bank(string kind, int b) => $"/config/routing/{kind}/{8*b+1}-{8*b+8}";
    public static string User(int n) => $"/config/userrout/in/{n:00}";
    public static string Source(int n) => $"/ch/{n:00}/config/source";
    public static string Aux(int n) => $"/auxin/{n:00}/config/source";
    public static readonly string[] Writable = [.. Enumerable.Range(1,32).Select(User),
        .. Enumerable.Range(0,4).Select(i => Bank("IN",i))];
    private static readonly string[] External = [
        .. Enumerable.Range(0,4).Select(i => Bank("CARD",i)),
        .. Enumerable.Range(0,6).Select(i => Bank("AES50A",i)),
        .. Enumerable.Range(0,6).Select(i => Bank("AES50B",i)),
        .. Enumerable.Range(0,4).Select(i => $"/config/routing/OUT/{i*4+1}-{i*4+4}")];
    public static readonly string[] Keys = [Switch, "/config/routing/IN/AUX", "/config/routing/PLAY/AUX",
        .. Enumerable.Range(0,4).Select(i => Bank("PLAY",i)),
        .. External,
        .. Enumerable.Range(1,32).Select(Source), .. Enumerable.Range(1,8).Select(Aux), .. Writable];

    public static void Validate(ConsoleRoutes state)
    {
        if (!state.Device.Model.StartsWith("X32",StringComparison.OrdinalIgnoreCase) ||
            !state.Device.Firmware.StartsWith("4."))
            throw new InvalidOperationException("This workflow requires an X32 running firmware 4.x.");
        foreach (var k in Keys)
        {
            int max = k == Switch ? 1 : k.EndsWith("/AUX") ? 15 : k.Contains("/userrout/") ? 168 :
                k.EndsWith("/source") ? 64 : External.Contains(k) ? 35 : 23;
            if (!state.Values.TryGetValue(k,out int value) || value < 0 || value > max)
                throw new InvalidOperationException($"Missing or invalid console value at {k}.");
        }
    }

    public static string Label(int v) => v switch
    {
        0 => "Off", <=32 => $"Local {v:00}", <=80 => $"A{v-32:00}", <=128 => $"B{v-80:00}",
        <=160 => $"Card {v-128:00}", _ => $"Aux/TB {v-160}"
    };

    public static int Slot(ConsoleRoutes state, int n)
    {
        var bank = state[Bank("IN",(n-1)/8)];
        var offset = (n-1)%8+1;
        return bank < 20 ? bank*8+offset : state[User((bank-20)*8+offset)];
    }

    // Trace every contributing Live Rack branch, including external keys on its dynamics.
    public static int[] Feeds(MixState mix, Strip end)
    {
        HashSet<string> seen = [];
        HashSet<int> feeds = [];
        void Visit(Strip s)
        {
            if (!seen.Add(s.Id)) return;
            if (s.LiveInput > 0) feeds.Add(s.LiveInput.Value);
            foreach (var r in LiveRack.Racks(mix))
                if (r.SendTo(s.Id) != null || s.Comp.Key == r.Id || s.Gate.Key == r.Id) Visit(r);
        }
        Visit(end);
        return feeds.Order().ToArray();
    }

    public static ConsolePatch Plan(ConsoleRoutes state, MixState mix, ConsoleReturn[] selected)
    {
        Validate(state);
        if (state[Switch] != 0) throw new InvalidOperationException("Switch the X32 to REC routing and read again.");
        if (selected.Length == 0 || selected.Any(p => p.Channel is <1 or >32 || p.Usb is <1 or >32) ||
            selected.DistinctBy(p => p.Channel).Count() != selected.Length ||
            selected.DistinctBy(p => p.Usb).Count() != selected.Length)
            throw new InvalidOperationException("Choose unique USB returns and destination channels from 01 to 32.");
        var after = new ConsoleRoutes(state.Device,new(state.Values));
        List<ConsoleRouteRow> rows = [];
        var banks = Enumerable.Range(0,4).ToArray();
        foreach (var p in selected)
        {
            var path = mix.Outputs[p.Usb-1].Source;
            if (mix.Find(path.Split(':')[0]) is not { LiveInput: not null } rack)
                throw new InvalidOperationException($"USB {p.Usb:00} needs a Live Rack return. Assign it in Patchbay first.");
            var feeds = Feeds(mix,rack);
            if (feeds.Length == 0) throw new InvalidOperationException($"{rack.Name} has no USB input.");
            string Physical(int n)
            {
                int a = state[Bank("CARD",(n-1)/8)];
                if (a >= 16) throw new InvalidOperationException($"USB {n:00} needs a physical Local or AES50 source in X32 Routing → Card.");
                return Label(a*8+(n-1)%8+1);
            }
            int slot = state[Source(p.Channel)];
            if (slot is <1 or >32) throw new InvalidOperationException($"CH {p.Channel:00} is not assigned to an input slot.");
            int old = Slot(state,slot);
            rows.Add(new(string.Join(", ",feeds.Select(Physical)),rack.Name,$"Card {p.Usb:00}",$"CH {p.Channel:00}",Label(old)));
            if (old == 128+p.Usb) continue;
            if (Enumerable.Range(1,32).Any(i => i != p.Channel && state[Source(i)] == slot) ||
                Enumerable.Range(1,8).Any(i => state[Aux(i)] == slot))
                throw new InvalidOperationException($"Input {slot:00} is shared. Resolve the duplicate source on the console.");
            int b = (slot-1)/8;
            string key = Bank("IN",b);
            int user = after[key] >= 20 ? after[key]-20 : b;
            // Avoid shared User In banks, including the inactive playback layer and aux remaps.
            if (External.Any(k => state[k] == 32+user) || banks.Any(i => (i != b && after[Bank("IN",i)] == 20+user) || state[Bank("PLAY",i)] == 20+user)
                || user == 0 && (state["/config/routing/IN/AUX"] >= 13 || state["/config/routing/PLAY/AUX"] >= 13))
                throw new InvalidOperationException($"User In bank {user+1} is shared with another destination. Free it or patch manually.");
            if (after[key] < 20)
            {
                for (int j=1;j<=8;j++) after.Values[User(user*8+j)] = Slot(state,b*8+j);
                after.Values[key] = 20+user;
            }
            after.Values[User(user*8+(slot-1)%8+1)] = 128+p.Usb;
        }
        foreach (var p in selected)
        {
            bool Duplicate(int slot) => slot is >=1 and <=32 && Slot(after,slot) == 128+p.Usb;
            if (Enumerable.Range(1,32).Any(i => i != p.Channel && Duplicate(after[Source(i)])) ||
                Enumerable.Range(1,8).Any(i => Duplicate(after[Aux(i)])))
                throw new InvalidOperationException($"Card {p.Usb:00} also feeds another strip. Resolve the duplicate return on the console.");
        }
        return new(state,after,rows.ToArray());
    }
}
