using System.Globalization;
using System.Text;
using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;

namespace Nexora.Audio.X32;

/// <summary>How well one part of an X32 scene came across.</summary>
public enum ImportStatus
{
    /// <summary>Came across as it was on the X32.</summary>
    Mapped,
    /// <summary>Came across, but NEX-Audio does it a little differently (the note says how).</summary>
    Different,
    /// <summary>Not brought in: NEX-Audio has nothing that matches it, or it was not used.</summary>
    Skipped,
}

/// <summary>One line of the import report.</summary>
public sealed record ImportItem(string Area, string Item, ImportStatus Status, string Note = "");

/// <summary>The result of reading an X32 scene: the mix it makes and what happened to each part.</summary>
public sealed record X32Import(string SceneName, string Notes, MixState Mix, IReadOnlyList<ImportItem> Report)
{
    public int Count(ImportStatus s) => Report.Count(r => r.Status == s);
}

/// <summary>
/// Reads and writes X32 scene files (.scn): the text files the X32 saves to a USB stick (Scenes > Utility > Export).
/// Each line is one part of the desk, for example <c>/ch/01/config "Kick" 1 RD 1</c> (name, icon, colour, source)
/// or <c>/ch/01/mix ON -oo ON +0 OFF -oo</c> (on, fader, to main, pan, to mono, mono level).
/// Lines NEX-Audio does not know are listed in the report and otherwise left alone; nothing in the file is ever
/// changed, so the original stays as the X32 wrote it.
/// </summary>
public static class X32SceneFile
{
    public const string Extension = ".scn";

    // ---- Reading the text ------------------------------------------------------------------------------

    /// <summary>The lines of a scene file by address, each with its values (quotes taken off names).</summary>
    public sealed class Parsed
    {
        public string Version { get; init; } = "";
        public string Name { get; init; } = "";
        public string Notes { get; init; } = "";
        public Dictionary<string, string[]> Lines { get; } = new(StringComparer.Ordinal);
        public string[]? this[string address] => Lines.GetValueOrDefault(address);
    }

    /// <summary>Reads a scene file's text. Throws with a plain message when it is not an X32 scene at all.</summary>
    public static Parsed Parse(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        string version = "", name = "", notes = "";
        var first = lines.FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        var start = 0;
        if (first.StartsWith('#'))
        {
            // #4.0# "Sunday" "notes" %000000000 1 X32Edit
            var end = first.IndexOf('#', 1);
            if (end > 1) version = first[1..end];
            var head = Tokens(end > 0 ? first[(end + 1)..] : first[1..]);
            if (head.Length > 0) name = head[0];
            if (head.Length > 1) notes = head[1];
            start = Array.IndexOf(lines, lines.First(l => l.Trim().Length > 0)) + 1;
        }
        var p = new Parsed { Version = version, Name = name, Notes = notes };
        for (var i = start; i < lines.Length; i++)
        {
            var l = lines[i].Trim();
            if (l.Length == 0 || l[0] != '/') continue;
            var sp = l.IndexOf(' ');
            var addr = sp < 0 ? l : l[..sp];
            p.Lines[addr] = sp < 0 ? [] : Tokens(l[(sp + 1)..]);
        }
        if (p.Lines.Count == 0 || !p.Lines.Keys.Any(k => k.StartsWith("/ch/", StringComparison.Ordinal) || k.StartsWith("/bus/", StringComparison.Ordinal) || k.StartsWith("/main/", StringComparison.Ordinal)))
            throw new InvalidOperationException("This is not an X32 scene file: it has no channel, bus or main settings in it.");
        return p;
    }

    /// <summary>Splits a line's values on spaces, keeping "quoted names" whole.</summary>
    internal static string[] Tokens(string s)
    {
        var r = new List<string>();
        var i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && s[i] == ' ') i++;
            if (i >= s.Length) break;
            if (s[i] == '"')
            {
                var end = s.IndexOf('"', i + 1);
                if (end < 0) end = s.Length;
                r.Add(s[(i + 1)..end]);
                i = end + 1;
            }
            else
            {
                var end = s.IndexOf(' ', i);
                if (end < 0) end = s.Length;
                r.Add(s[i..end]);
                i = end;
            }
        }
        return [.. r];
    }

    /// <summary>
    /// A number as the X32 writes it: "+3.5", "-oo" or "-inf" for off, and "1k97" or "10k" for kilohertz.
    /// </summary>
    internal static double? Num(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return null;
        t = t.Trim();
        if (t is "-oo" or "-inf" or "-Inf" or "-INF") return Db.Floor;
        if (t.Contains('k', StringComparison.OrdinalIgnoreCase))
        {
            var k = t.IndexOfAny(['k', 'K']);
            var whole = t[..k];
            var frac = t[(k + 1)..];
            if (double.TryParse(whole, NumberStyles.Float, CultureInfo.InvariantCulture, out var w))
            {
                var f = frac.Length > 0 && double.TryParse("0." + frac, NumberStyles.Float, CultureInfo.InvariantCulture, out var fr) ? fr : 0;
                return (w + f) * 1000;
            }
            return null;
        }
        return double.TryParse(t.TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static bool On(string? t) => string.Equals(t, "ON", StringComparison.OrdinalIgnoreCase);
    private static string? At(string[]? v, int i) => v is not null && i < v.Length ? v[i] : null;
    private static double Level(string? t) => Math.Clamp(Num(t) is { } d ? d : Db.Floor, Db.Floor, 10);

    // ---- Colours and other names -----------------------------------------------------------------------

    private static readonly Dictionary<string, string> Colours = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RD"] = "#E5484D", ["GN"] = "#9BD66B", ["YE"] = "#F2D06B", ["BL"] = "#6CB4F5", ["BU"] = "#6CB4F5",
        ["MG"] = "#F472B6", ["CY"] = "#4FD1C5", ["WH"] = "#C9CDD4",
    };

    /// <summary>The NEX-Audio colour for an X32 colour (inverted colours, "RDi", come across as the plain colour).</summary>
    public static string ColourFrom(string? x32)
    {
        if (string.IsNullOrEmpty(x32) || x32.Equals("OFF", StringComparison.OrdinalIgnoreCase) || x32.Equals("OFFi", StringComparison.OrdinalIgnoreCase)) return "";
        var key = x32.EndsWith('i') ? x32[..^1] : x32;
        return Colours.GetValueOrDefault(key, "");
    }

    /// <summary>The nearest X32 colour for a NEX-Audio one.</summary>
    public static string ColourTo(string? hex) => hex?.ToUpperInvariant() switch
    {
        "#E5484D" => "RD",
        "#F59E5B" or "#F2D06B" => "YE",
        "#9BD66B" => "GN",
        "#4FD1C5" => "CY",
        "#6CB4F5" => "BL",
        "#A78BFA" or "#F472B6" => "MG",
        _ => "WH",
    };

    private static (FilterShape Shape, bool Exact)? Shape(string? t) => t?.ToUpperInvariant() switch
    {
        "LCUT" => (FilterShape.HighPass, true),
        "LSHV" => (FilterShape.LowShelf, true),
        "PEQ" => (FilterShape.Peak, true),
        "VEQ" => (FilterShape.Peak, false),
        "HSHV" => (FilterShape.HighShelf, true),
        "HCUT" => (FilterShape.LowPass, true),
        _ => null,
    };

    private static string ShapeTo(FilterShape s) => s switch
    {
        FilterShape.HighPass or FilterShape.HighPass1 => "LCut",
        FilterShape.LowShelf => "LShv",
        FilterShape.HighShelf => "HShv",
        FilterShape.LowPass or FilterShape.LowPass1 => "HCut",
        _ => "PEQ",
    };

    private static SendTap? Tap(string? t) => t?.ToUpperInvariant() switch
    {
        "IN" => SendTap.Input,
        "PREEQ" => SendTap.PreEq,
        "POSTEQ" => SendTap.PostEq,
        "PRE" => SendTap.Pre,
        "POST" => SendTap.Post,
        "GRP" => SendTap.Post,
        _ => null,
    };

    private static string TapTo(SendTap t) => t switch
    {
        SendTap.Input => "IN",
        SendTap.PreEq => "PREEQ",
        SendTap.PostEq => "POSTEQ",
        SendTap.Pre => "PRE",
        _ => "POST",
    };

    /// <summary>NEX-Audio's nearest built-in effect for an X32 effect, or null when there is none.</summary>
    public static (string Type, string? Style, bool Exact)? EffectFor(string? x32) => x32?.ToUpperInvariant() switch
    {
        "HALL" => ("reverb", "hall", true),
        "AMBI" => ("reverb", "ambience", true),
        "ROOM" or "VRM" => ("reverb", "room", true),
        "CHAM" => ("reverb", "chamber", true),
        "PLAT" or "RPLT" or "VREV" => ("reverb", "plate", true),
        "GATE" or "RVRS" => ("reverb", "plate", false),
        "DLY" or "3TAP" or "4TAP" => ("delay", null, x32.Equals("DLY", StringComparison.OrdinalIgnoreCase)),
        "CRS" => ("chorus", null, true),
        "D/RV" or "CR/R" or "D/CR" => (x32.StartsWith("CR", StringComparison.OrdinalIgnoreCase) ? "chorus" : "delay", null, false),
        "GEQ" or "GEQ2" or "TEQ" or "TEQ2" => ("eq31", null, x32.StartsWith("GEQ", StringComparison.OrdinalIgnoreCase)),
        "DES" or "DES2" => ("deesser", null, true),
        "ENH" or "ENH2" or "EXC" or "EXC2" => ("enhancer", null, false),
        "PIT" or "PIT2" => ("pitchshift", null, true),
        "LIM" => ("limiter", null, true),
        "CMB" or "CMB2" => ("multiband", null, false),
        "ULC" or "ULC2" or "FAC" or "FAC1M" or "FAC2" or "LEC" or "LEC2" => ("comp", null, false),
        _ => null,
    };

    private static string EffectTo(RackItem r) => r.Type switch
    {
        "reverb" => (r.Text.GetValueOrDefault("style") ?? "hall") switch
        {
            "room" => "ROOM",
            "plate" => "PLAT",
            "chamber" => "CHAM",
            "ambience" => "AMBI",
            _ => "HALL",
        },
        "delay" => "DLY",
        "chorus" => "CRS",
        "eq31" => "GEQ",
        "deesser" => "DES",
        "enhancer" => "ENH",
        "pitchshift" => "PIT",
        "limiter" => "LIM",
        _ => "HALL",
    };

    // ---- Import ----------------------------------------------------------------------------------------

    /// <summary>
    /// Makes the mix the scene describes, starting from <paramref name="current"/> (so NEX-Audio's own settings, such
    /// as the stream mix, outputs and solo, stay as they are), and reports what came across.
    /// </summary>
    public static X32Import Import(Parsed f, MixState current)
    {
        var m = current.Clone();
        var report = new List<ImportItem>();
        void R(string area, string item, ImportStatus st, string note = "") => report.Add(new ImportItem(area, item, st, note));

        // Links: stereo channel pairs and bus pairs.
        var chLink = f["/config/chlink"] ?? [];
        var busLink = f["/config/buslink"] ?? [];
        bool BusPaired(int bus) => On(At(busLink, (bus - 1) / 2));

        // Which X32 buses feed an effect (send effects, usually FX 1 to 4 from buses 13 to 16).
        var fxFromBus = new Dictionary<int, int>();
        var fxSlots = new Dictionary<int, (string Type, string L, string R)>();
        for (var n = 1; n <= 8; n++)
        {
            if (f[$"/fx/{n}"] is not [var type, ..]) continue;
            var src = f[$"/fx/{n}/source"] ?? [];
            fxSlots[n] = (type, At(src, 0) ?? "", At(src, 1) ?? "");
            foreach (var s in src)
                if (s.StartsWith("MIX", StringComparison.OrdinalIgnoreCase) && int.TryParse(s[3..], out var b) && b is >= 1 and <= 16 && !fxFromBus.ContainsKey(b))
                    fxFromBus[b] = n;
        }

        // ---- Channels
        var bands4 = new[] { 0, 2, 3, 5 };
        var insertSlots = new HashSet<int>();
        for (var n = 1; n <= 32; n++)
        {
            var ch = m.Channels.FirstOrDefault(c => c.Number == n);
            if (ch is null) continue;
            var p = $"/ch/{n:00}";
            var label = $"Ch {n}";
            if (f[$"{p}/config"] is { } cfg)
            {
                ch.Name = (At(cfg, 0) ?? "").Trim();
                if (ch.Name.Length > 0) label = $"Ch {n} {ch.Name}";
                ch.Colour = ColourFrom(At(cfg, 2));
                ch.Icon = ch.Name.Length > 0 ? ChannelIcons.Guess(ch.Name) : "";
                var source = (int)(Num(At(cfg, 3)) ?? n);
                ch.SourceChannel = 0;
                if (source is >= 1 and <= 32)
                {
                    ch.Input = source;
                    R("Channels", $"{label}: input", ImportStatus.Mapped, source == n ? "" : $"takes X32 input {source}");
                }
                else if (source == 0)
                {
                    ch.Input = n;
                    R("Channels", $"{label}: input", ImportStatus.Different, "Off on the X32; NEX-Audio keeps its own card input");
                }
                else
                {
                    ch.Input = n;
                    R("Channels", $"{label}: input", ImportStatus.Skipped, $"the X32 source ({SourceName(source)}) is not a local input; NEX-Audio keeps card input {n}");
                }
            }
            ch.Linked = n % 2 == 1 && On(At(chLink, (n - 1) / 2));
            if (f[$"{p}/delay"] is { } dl) ch.DelayMs = On(At(dl, 0)) ? Math.Clamp(Num(At(dl, 1)) ?? 0, 0, MixParams.MaxDelayMs) : 0;
            if (f[$"{p}/preamp"] is { } pre)
            {
                ch.Trim = Math.Clamp(Num(At(pre, 0)) ?? 0, -24, 24);
                ch.Invert = On(At(pre, 1));
                ch.Hpf.On = On(At(pre, 2));
                var slope = (int)(Num(At(pre, 3)) ?? 12);
                ch.Hpf.Slope = slope >= 18 ? 24 : 12;
                ch.Hpf.Freq = Math.Clamp(Num(At(pre, 4)) ?? 80, 20, 600);
                if (slope == 18 && ch.Hpf.On) R("Channels", $"{label}: low cut", ImportStatus.Different, "18 dB slope became 24 dB");
            }
            ReadGate(f, p, ch, label, R);
            ReadDyn(f, p, ch, label, R, m);
            ReadEq(f, p, ch, bands4, label, R);
            ReadMix(f, p, ch);
            if (ReadInsert(f, p, ch, label, fxSlots, R) is { } used) insertSlots.Add(used);
        }

        // Preamp gain and +48 V: the X32's local inputs feed the channels that take them.
        for (var h = 0; h < 32; h++)
        {
            if (f[$"/headamp/{h:000}"] is not { } ha) continue;
            foreach (var ch in m.Channels.Where(c => c.Input == h + 1))
            {
                ch.Preamp = Math.Clamp(Num(At(ha, 0)) ?? 0, -12, 60);
                ch.Phantom = On(At(ha, 1));
            }
        }
        if (Enumerable.Range(0, 32).Any(h => f[$"/headamp/{h:000}"] is not null)) R("Channels", "Preamp gain and +48 V", ImportStatus.Mapped);
        R("Channels", "Names, colours, fader, mute, pan, low cut, EQ, gate and compressor", ImportStatus.Mapped, "icons are chosen from the names");

        // ---- Buses: the X32's 16 buses become monitor mixes, or the sends of an effect that one feeds.
        m.Buses.RemoveAll(b => b.Kind is StripKind.Mix or StripKind.Fx or StripKind.Matrix);
        foreach (var c in m.AllStrips()) c.Sends.Clear();
        var busIds = new Dictionary<int, string>();
        for (var b = 1; b <= 16; b++)
        {
            if (b % 2 == 0 && BusPaired(b - 1)) continue;
            var p = $"/bus/{b:00}";
            if (f[$"{p}/config"] is null && f[$"{p}/mix"] is null) continue;
            if (fxFromBus.ContainsKey(b)) continue;
            var name = (At(f[$"{p}/config"], 0) ?? "").Trim();
            var used = name.Length > 0 || Enumerable.Range(1, 32).Any(n => f[$"/ch/{n:00}/mix/{b:00}"] is { } s && On(At(s, 0)) && Level(At(s, 1)) > Db.Floor);
            if (!used)
            {
                R("Buses", $"Bus {b}", ImportStatus.Skipped, "not named and nothing is sent to it");
                continue;
            }
            var bus = MixState.NewBus(StripKind.Mix, b, name);
            bus.Colour = ColourFrom(At(f[$"{p}/config"], 2));
            bus.Stereo = b % 2 == 1 && BusPaired(b);
            if (f[$"{p}/mix"] is { } mx)
            {
                bus.Mute = !On(At(mx, 0));
                bus.Fader = Level(At(mx, 1));
                bus.ToMain = On(At(mx, 2));
                bus.Pan = Math.Clamp((Num(At(mx, 3)) ?? 0) / 100, -1, 1);
                bus.ToMono = On(At(mx, 4));
                bus.MonoLevel = Level(At(mx, 5));
            }
            var bl = $"Bus {b}{(bus.Stereo ? $"–{b + 1}" : "")}{(name.Length > 0 ? " " + name : "")}";
            ReadGate(f, p, bus, bl, R, quiet: true);
            ReadDyn(f, p, bus, bl, R, m, quiet: true);
            ReadEq(f, p, bus, [0, 1, 2, 4, 6, 7], bl, R);
            m.Buses.Add(bus);
            busIds[b] = bus.Id;
            if (bus.Stereo) busIds[b + 1] = bus.Id;
            R("Buses", bl, ImportStatus.Mapped, bus.ToMain ? "a monitor mix, also to the main mix" : "a monitor mix");
        }

        // ---- Effects: a slot fed from a bus becomes an effect bus; a slot used as an insert goes into that strip.
        var fxIds = new Dictionary<int, string>();
        var fxNumber = 0;
        foreach (var (slot, fx) in fxSlots.OrderBy(x => x.Key))
        {
            var label = $"FX {slot} ({fx.Type})";
            var feed = fxFromBus.Where(x => x.Value == slot).Select(x => x.Key).ToList();
            if (feed.Count == 0)
            {
                if (!insertSlots.Contains(slot))
                    R("Effects", label, ImportStatus.Skipped, "not fed from a bus and not used as an insert");
                continue;
            }
            if (EffectFor(fx.Type) is not { } e)
            {
                R("Effects", label, ImportStatus.Skipped, "NEX-Audio has no effect like this one; its bus sends were left out");
                continue;
            }
            if (++fxNumber > MixState.MaxFx) break;
            var rtn = $"/fxrtn/{slot * 2 - 1:00}";
            var name = (At(f[$"{rtn}/config"], 0) ?? "").Trim();
            var fxBus = MixState.NewBus(StripKind.Fx, fxNumber, name.Length > 0 ? name : (At(f[$"/bus/{feed[0]:00}/config"], 0) ?? "").Trim(), Effects.Default(e.Type, e.Style));
            fxBus.Colour = ColourFrom(At(f[$"{rtn}/config"], 2));
            if (f[$"{rtn}/mix"] is { } mx)
            {
                fxBus.Mute = !On(At(mx, 0));
                fxBus.Fader = Level(At(mx, 1));
                fxBus.ToMain = On(At(mx, 2));
            }
            m.Buses.Add(fxBus);
            foreach (var b in feed) fxIds[b] = fxBus.Id;
            R("Effects", label, e.Exact ? ImportStatus.Mapped : ImportStatus.Different,
                $"became \"{MixState.Label(fxBus)}\" ({Effects.NameOf(fxBus.Rack[0])}), fed by bus {string.Join(" and ", feed)}; its settings start from NEX-Audio's own" +
                (Level(At(f[$"/bus/{feed[0]:00}/mix"], 1)) is var master && Math.Abs(master) > 0.05 ? $"; the bus fader ({master:+0.#;-0.#} dB) was not copied" : ""));
        }

        // ---- Sends from channels (and from buses to matrices)
        foreach (var ch in m.Channels)
        {
            var p = $"/ch/{ch.Number:00}";
            for (var b = 1; b <= 16; b++)
            {
                if (f[$"{p}/mix/{b:00}"] is not { } s) continue;
                var target = busIds.GetValueOrDefault(b) ?? fxIds.GetValueOrDefault(b);
                if (target is null || ch.Sends.Any(x => x.Bus == target)) continue;
                var bus = m.Find(target)!;
                // On a linked pair the odd bus's send carries the pan and tap point for both.
                var odd = b % 2 == 1 ? s : f[$"{p}/mix/{b - 1:00}"] ?? s;
                var send = new Send { Bus = target, On = On(At(s, 0)), Level = Level(At(s, 1)), Tap = Tap(At(odd, 3)) ?? MixState.DefaultTap(bus) };
                if (bus.Stereo && Num(At(odd, 2)) is { } pan && Math.Abs(pan) > 0.5) send.Pan = Math.Clamp(pan / 100, -1, 1);
                if (send.On || send.Level > Db.Floor) ch.Sends.Add(send);
            }
        }
        if (m.Channels.Any(c => c.Sends.Count > 0)) R("Sends", "Channel sends to buses and effects", ImportStatus.Mapped, "level, on and tap point (IN, PRE EQ, POST EQ, PRE, POST)");
        if (Enumerable.Range(1, 32).Any(n => Enumerable.Range(1, 16).Any(b => At(f[$"/ch/{n:00}/mix/{b:00}"], 3) is { } t && t.Equals("GRP", StringComparison.OrdinalIgnoreCase))))
            R("Sends", "Sends taken from the subgroup (GRP)", ImportStatus.Different, "taken after the fader instead");

        // ---- Matrices
        for (var x = 1; x <= 6; x++)
        {
            var p = $"/mtx/{x:00}";
            var name = (At(f[$"{p}/config"], 0) ?? "").Trim();
            var feeds = new List<(Strip From, string[] V)>();
            foreach (var (from, addr) in m.BusesOf(StripKind.Mix).Select(b => (b, $"/bus/{b.Number:00}/mix/{x:00}"))
                         .Append((m.Main, $"/main/st/mix/{x:00}")).Append((m.Mono, $"/main/m/mix/{x:00}")).ToList())
                if (f[addr] is { } v && On(At(v, 0)) && Level(At(v, 1)) > Db.Floor) feeds.Add((from, v));
            if (name.Length == 0 && feeds.Count == 0) continue;
            var mtx = MixState.NewBus(StripKind.Matrix, x, name);
            mtx.Colour = ColourFrom(At(f[$"{p}/config"], 2));
            if (f[$"{p}/mix"] is { } mx)
            {
                mtx.Mute = !On(At(mx, 0));
                mtx.Fader = Level(At(mx, 1));
            }
            m.Buses.Add(mtx);
            foreach (var (from, v) in feeds)
                from.Sends.Add(new Send { Bus = mtx.Id, On = true, Level = Level(At(v, 1)), Tap = Tap(At(v, 3)) ?? SendTap.Post });
            R("Matrices", $"Matrix {x}{(name.Length > 0 ? " " + name : "")}", ImportStatus.Mapped, feeds.Count > 0 ? $"fed by {string.Join(", ", feeds.Select(q => MixState.Label(q.From)))}" : "");
        }

        // ---- Main and mono / centre
        if (f["/main/st/mix"] is { } main)
        {
            m.Main.Mute = !On(At(main, 0));
            m.Main.Fader = Level(At(main, 1));
            m.Main.Pan = Math.Clamp((Num(At(main, 2)) ?? 0) / 100, -1, 1);
            ReadEq(f, "/main/st", m.Main, [0, 1, 2, 4, 6, 7], "Main", R);
            ReadDyn(f, "/main/st", m.Main, "Main", R, m, quiet: true);
            R("Main", "Main L/R fader, mute, EQ and compressor", ImportStatus.Mapped);
        }
        var monoMode = At(f["/config/mono"], 0) ?? "LR+M";
        if (f["/main/m/mix"] is { } mono)
        {
            var target = monoMode.Equals("LCR", StringComparison.OrdinalIgnoreCase) ? m.Centre : m.Mono;
            target.Mute = !On(At(mono, 0));
            target.Fader = Level(At(mono, 1));
        }
        if (monoMode.Equals("LCR", StringComparison.OrdinalIgnoreCase))
        {
            m.MainSettings.Layout = MainLayout.Lcr;
            R("Main", "LCR mode", ImportStatus.Different, "NEX-Audio's centre is fed by panning across left, centre and right, not by each strip's M/C level");
        }
        else
        {
            m.MainSettings.Layout = MainLayout.Lr;
            m.MainSettings.MonoFrom = MonoSource.Assigned;
            R("Main", "Mono / centre (M/C) assign", ImportStatus.Mapped, "mono / sub hears only what is assigned, each at its own level, like the X32");
        }

        // ---- Subgroups: the X32 has none, so NEX-Audio's stay but empty.
        foreach (var c in m.Channels) c.Groups.Clear();
        if (m.BusesOf(StripKind.Group).Any()) R("Buses", "NEX-Audio subgroups", ImportStatus.Different, "kept, but no channels go through them (the X32 has no subgroups)");

        // ---- DCAs and mute groups
        m.Controls.Clear();
        var groups = new Dictionary<string, (string Dca, string Mute)>();
        foreach (var s in m.AllStrips())
        {
            var p = s.Kind switch
            {
                StripKind.Channel => $"/ch/{s.Number:00}",
                StripKind.Mix => $"/bus/{s.Number:00}",
                StripKind.Matrix => $"/mtx/{s.Number:00}",
                StripKind.Main => "/main/st",
                _ => null,
            };
            if (p is not null && f[$"{p}/grp"] is { } g) groups[s.Id] = (At(g, 0) ?? "", At(g, 1) ?? "");
        }
        for (var d = 1; d <= 8; d++)
        {
            var members = groups.Where(x => Bit(x.Value.Dca, d)).Select(x => x.Key).ToList();
            var cfg = f[$"/dca/{d}/config"];
            var name = (At(cfg, 0) ?? "").Trim();
            if (members.Count == 0 && name.Length == 0) continue;
            var dca = f[$"/dca/{d}"];
            m.Controls.Add(new ControlGroup
            {
                Id = $"cg{d}", Name = name.Length > 0 ? name : $"DCA {d}", Colour = ColourFrom(At(cfg, 2)), Mode = ControlMode.Vca,
                Fader = dca is null ? 0 : Level(At(dca, 1)), Mute = dca is not null && !On(At(dca, 0)), Members = members,
            });
            R("Groups", $"DCA {d}{(name.Length > 0 ? " " + name : "")}", ImportStatus.Mapped, $"{members.Count} member{(members.Count == 1 ? "" : "s")}");
        }
        var mutes = f["/config/mute"] ?? [];
        for (var g = 1; g <= 6; g++)
        {
            var members = groups.Where(x => Bit(x.Value.Mute, g)).Select(x => x.Key).ToList();
            if (members.Count == 0) continue;
            m.Controls.Add(new ControlGroup { Id = $"cg{8 + g}", Name = $"Mute group {g}", Mode = ControlMode.Mute, Mute = On(At(mutes, g - 1)), Members = members });
            R("Groups", $"Mute group {g}", ImportStatus.Mapped, $"{members.Count} member{(members.Count == 1 ? "" : "s")}{(On(At(mutes, g - 1)) ? ", muted" : "")}");
        }

        // ---- What NEX-Audio leaves out
        var aux = Enumerable.Range(1, 8).Where(a => f[$"/auxin/{a:00}/mix"] is { } v && On(At(v, 0)) && Level(At(v, 1)) > Db.Floor).ToList();
        if (aux.Count > 0) R("Other", $"Aux inputs {string.Join(", ", aux)}", ImportStatus.Skipped, "NEX-Audio has 32 channels and no aux inputs; patch the source to a spare channel instead");
        if (f.Lines.Keys.Any(k => k.StartsWith("/config/routing", StringComparison.Ordinal) || k.StartsWith("/outputs/", StringComparison.Ordinal)))
            R("Other", "X32 input and output routing", ImportStatus.Skipped, "stays on the X32; NEX-Audio's own outputs are kept");
        if (f.Lines.Keys.Any(k => k.EndsWith("/automix", StringComparison.Ordinal) && On(At(f[k], 0))))
            R("Other", "Automix", ImportStatus.Skipped, "NEX-Audio has no automixer");

        // A last tidy so every value is in range, as if the mix had been opened from a file.
        var tidy = MixState.FromJson(m.ToJson()) ?? m;
        return new X32Import(f.Name, f.Notes, tidy, report);
    }

    /// <summary>A bit of an X32 group mask such as "%00000101" (the rightmost digit is group 1).</summary>
    internal static bool Bit(string mask, int n)
    {
        var bits = mask.TrimStart('%');
        var i = bits.Length - n;
        return i >= 0 && i < bits.Length && bits[i] == '1';
    }

    private static string SourceName(int s) => s switch
    {
        <= 0 => "off",
        <= 32 => $"In {s}",
        <= 38 => $"Aux {s - 32}",
        39 => "USB L",
        40 => "USB R",
        <= 48 => $"FX return {s - 40}",
        _ => $"Bus {s - 48}",
    };

    private static void ReadGate(Parsed f, string p, Strip s, string label, Action<string, string, ImportStatus, string> r, bool quiet = false)
    {
        if (f[$"{p}/gate"] is not { } g) return;
        s.Gate.On = On(At(g, 0));
        var mode = (At(g, 1) ?? "GATE").ToUpperInvariant();
        s.Gate.Mode = mode == "DUCK" ? GateMode.Ducker : GateMode.Gate;
        s.Gate.Threshold = Math.Clamp(Num(At(g, 2)) ?? -50, -80, 0);
        s.Gate.Range = Math.Clamp(Num(At(g, 3)) ?? 40, 0, 80);
        s.Gate.Attack = Math.Clamp(Num(At(g, 4)) ?? 0.5, 0.05, 50);
        s.Gate.Hold = Math.Clamp(Num(At(g, 5)) ?? 40, 0, 500);
        s.Gate.Release = Math.Clamp(Num(At(g, 6)) ?? 150, 5, 4000);
        s.Gate.Key = KeyFrom(At(g, 7), s);
        s.Gate.KeyFilter = f[$"{p}/gate/filter"] is { } kf && On(At(kf, 0)) ? Math.Clamp(Num(At(kf, 2)) ?? 0, 20, 20000) : 0;
        if (s.Gate.On && mode.StartsWith("EXP", StringComparison.Ordinal) && !quiet)
            r("Channels", $"{label}: gate", ImportStatus.Different, $"the X32 expander ({mode}) became a gate with the same threshold and range");
    }

    private static void ReadDyn(Parsed f, string p, Strip s, string label, Action<string, string, ImportStatus, string> r, MixState m, bool quiet = false)
    {
        if (f[$"{p}/dyn"] is not { } d) return;
        var mode = (At(d, 1) ?? "COMP").ToUpperInvariant();
        s.Comp.On = On(At(d, 0)) && mode == "COMP";
        s.Comp.Detect = (At(d, 2) ?? "").ToUpperInvariant() switch { "PEAK" => CompDetect.Peak, "RMS" => CompDetect.Rms, _ => CompDetect.Auto };
        s.Comp.Threshold = Math.Clamp(Num(At(d, 4)) ?? -18, -60, 0);
        s.Comp.Ratio = Math.Clamp(Num(At(d, 5)) ?? 3, 1, 100);
        s.Comp.Knee = Math.Clamp((Num(At(d, 6)) ?? 2) * 2, 0, 12);
        s.Comp.Makeup = Math.Clamp(Num(At(d, 7)) ?? 0, -12, 24);
        s.Comp.Attack = Math.Clamp(Num(At(d, 8)) ?? 10, 0.05, 200);
        s.Comp.Release = Math.Clamp(Num(At(d, 10)) ?? 120, 5, 4000);
        if (s.Kind == StripKind.Channel)
            s.Order = (At(d, 11) ?? "POST").Equals("PRE", StringComparison.OrdinalIgnoreCase) ? ProcessOrder.DynamicsFirst : ProcessOrder.EqFirst;
        s.Comp.Key = KeyFrom(At(d, 12), s);
        s.Comp.Mix = Math.Clamp(Num(At(d, 13)) ?? 100, 0, 100);
        s.Comp.AutoMakeup = On(At(d, 14));
        s.Comp.KeyFilter = f[$"{p}/dyn/filter"] is { } kf && On(At(kf, 0)) ? Math.Clamp(Num(At(kf, 2)) ?? 0, 20, 20000) : 0;
        if (On(At(d, 0)) && mode == "EXP" && !quiet)
            r("Channels", $"{label}: dynamics", ImportStatus.Skipped, "the X32 expander on the dynamics page has no match; the compressor is off");
    }

    /// <summary>The channel a gate or compressor listens to (X32: 0 is itself, 1 to 32 a channel).</summary>
    private static string KeyFrom(string? t, Strip s) =>
        Num(t) is { } k && k is >= 1 and <= 32 && (int)k != (s.Kind == StripKind.Channel ? s.Number : 0) ? $"ch{(int)k}" : "";

    private static void ReadEq(Parsed f, string p, Strip s, int[] slots, string label, Action<string, string, ImportStatus, string> r)
    {
        if (f[$"{p}/eq"] is { } on) s.Eq.On = On(At(on, 0));
        var any = false;
        var vari = false;
        for (var i = 0; i < slots.Length && slots[i] < s.Eq.Bands.Count; i++)
        {
            if (f[$"{p}/eq/{i + 1}"] is not { } b) continue;
            if (!any)
            {
                // Bands the X32 does not have stay flat.
                foreach (var x in s.Eq.Bands) x.Gain = 0;
                any = true;
            }
            var band = s.Eq.Bands[slots[i]];
            if (Shape(At(b, 0)) is { } sh)
            {
                band.Shape = sh.Shape;
                vari |= !sh.Exact;
            }
            band.On = true;
            band.Freq = Math.Clamp(Num(At(b, 1)) ?? band.Freq, 20, 20000);
            band.Gain = Math.Clamp(Num(At(b, 2)) ?? 0, -15, 15);
            band.Q = Math.Clamp(Num(At(b, 3)) ?? band.Q, 0.3, 10);
        }
        if (vari) r("Channels", $"{label}: EQ", ImportStatus.Different, "the X32's vintage EQ (VEQ) band became a normal bell");
    }

    private static void ReadMix(Parsed f, string p, Strip s)
    {
        if (f[$"{p}/mix"] is not { } mx) return;
        s.Mute = !On(At(mx, 0));
        s.Fader = Level(At(mx, 1));
        s.ToMain = On(At(mx, 2));
        s.Pan = Math.Clamp((Num(At(mx, 3)) ?? 0) / 100, -1, 1);
        s.ToMono = On(At(mx, 4));
        s.MonoLevel = Level(At(mx, 5));
    }

    private static int? ReadInsert(Parsed f, string p, Strip s, string label, Dictionary<int, (string Type, string L, string R)> slots, Action<string, string, ImportStatus, string> r)
    {
        s.Rack.RemoveAll(x => x.Type != "plugin");
        if (f[$"{p}/insert"] is not { } ins || !On(At(ins, 0))) return null;
        var sel = At(ins, 2) ?? "";
        if (!sel.StartsWith("FX", StringComparison.OrdinalIgnoreCase) || sel.Length < 3 || !int.TryParse(sel[2..3], out var slot)) return null;
        if (!slots.TryGetValue(slot, out var fx) || EffectFor(fx.Type) is not { } e)
        {
            r("Effects", $"{label}: insert FX {slot}", ImportStatus.Skipped, "NEX-Audio has no effect like it");
            return slot;
        }
        var item = Effects.Default(e.Type, e.Style);
        item.Pre = (At(ins, 1) ?? "").Equals("PRE", StringComparison.OrdinalIgnoreCase);
        s.Rack.Add(item);
        r("Effects", $"{label}: insert FX {slot} ({fx.Type})", e.Exact ? ImportStatus.Mapped : ImportStatus.Different, $"became {Effects.NameOf(item)} in the channel's rack, with NEX-Audio's own settings");
        return slot;
    }

    // ---- Export ----------------------------------------------------------------------------------------

    /// <summary>
    /// Writes the mix as an X32 scene: names, colours, inputs, low cut, EQ, gate, compressor, faders, mutes, pans,
    /// sends to buses 1 to 16, bus and matrix masters, the main, DCAs and mute groups. Effect buses are written as
    /// FX 1 to 4 fed from buses 13 to 16 when those buses are free. NEX-Audio's own effects, plugins and the stream
    /// mix have no place in an X32 scene and are left out.
    /// </summary>
    public static (string Text, IReadOnlyList<ImportItem> Report) Export(MixState s, string name, string notes = "")
    {
        var sb = new StringBuilder();
        var report = new List<ImportItem>();
        var ci = CultureInfo.InvariantCulture;
        string Q(string t)
        {
            var v = t.Replace("\"", "'").Trim();
            return "\"" + (v.Length > 12 ? v[..12] : v) + "\"";
        }
        string F(double v, string fmt = "0.0") => v <= Db.Floor + 0.05 ? "-oo" : v.ToString("+" + fmt + ";-" + fmt + ";" + fmt, ci);
        string Hz(double v) => v >= 1000 ? (v / 1000).ToString("0.00", ci).Replace('.', 'k') : v.ToString("0.0", ci);
        string B(bool on) => on ? "ON" : "OFF";
        void L(string line) => sb.Append(line).Append('\n');

        L($"#4.0# {Q(name)} {Q(notes)} %000000000 1 NEX-Audio");

        // Which NEX-Audio bus each X32 bus (1 to 16) carries: mix buses keep their numbers (a stereo one takes the pair).
        var x32Bus = new Dictionary<int, string>();
        foreach (var b in s.BusesOf(StripKind.Mix).Where(b => b.Number is >= 1 and <= 16))
        {
            x32Bus[b.Number] = b.Id;
            if (b.Stereo && b.Number % 2 == 1 && b.Number < 16) x32Bus[b.Number + 1] = b.Id;
        }
        var fxOut = new List<(Strip Bus, int X32Bus, int Slot)>();
        var slotN = 0;
        foreach (var fx in s.BusesOf(StripKind.Fx))
        {
            var free = Enumerable.Range(13, 4).FirstOrDefault(b => !x32Bus.ContainsKey(b));
            if (++slotN > 4 || free == 0)
            {
                report.Add(new ImportItem("Effects", MixState.Label(fx), ImportStatus.Skipped, "the X32 has no free bus (13 to 16) or effect slot (1 to 4) left for it"));
                continue;
            }
            x32Bus[free] = fx.Id;
            fxOut.Add((fx, free, slotN));
            report.Add(new ImportItem("Effects", MixState.Label(fx), ImportStatus.Different, $"FX {slotN} fed from bus {free}; the X32 uses its own effect with its own settings"));
        }

        var links = Enumerable.Range(0, 16).Select(i => s.Channels.ElementAtOrDefault(i * 2) is { Linked: true }).ToList();
        L("/config/chlink " + string.Join(' ', links.Select(B)));
        L("/config/buslink " + string.Join(' ', Enumerable.Range(0, 8).Select(i => B(s.BusesOf(StripKind.Mix).Any(b => b.Number == i * 2 + 1 && b.Stereo)))));
        // Mute groups keep their X32 number when they came from one (cg9 to cg14); others take the free places.
        var muteGroups = new ControlGroup?[6];
        foreach (var g in s.Controls.Where(g => g.Mode == ControlMode.Mute))
        {
            var at = int.TryParse(g.Id[2..], out var id) && id is >= 9 and <= 14 && muteGroups[id - 9] is null ? id - 9 : Array.IndexOf(muteGroups, null);
            if (at >= 0) muteGroups[at] = g;
            else report.Add(new ImportItem("Groups", ControlRules.Label(g), ImportStatus.Skipped, "the X32 has 6 mute groups"));
        }
        L("/config/mute " + string.Join(' ', Enumerable.Range(0, 6).Select(i => B(muteGroups.ElementAtOrDefault(i)?.Mute ?? false))));
        L($"/config/mono {(s.IsLcr ? "LCR" : "LR+M")} ON");

        var dcas = s.Controls.Where(g => g.Mode == ControlMode.Vca).Take(8).ToList();
        string Grp(Strip x)
        {
            var d = new char[8];
            var mg = new char[6];
            for (var i = 0; i < 8; i++) d[7 - i] = dcas.ElementAtOrDefault(i)?.Members.Contains(x.Id) == true ? '1' : '0';
            for (var i = 0; i < 6; i++) mg[5 - i] = muteGroups.ElementAtOrDefault(i)?.Members.Contains(x.Id) == true ? '1' : '0';
            return $"%{new string(d)} %{new string(mg)}";
        }
        void Eq(string p, Strip x, int[] slots)
        {
            L($"{p}/eq {B(x.Eq.On)}");
            for (var i = 0; i < slots.Length; i++)
            {
                var b = x.Eq.Bands.ElementAtOrDefault(slots[i]) ?? new EqBand();
                L($"{p}/eq/{i + 1} {ShapeTo(b.Shape)} {Hz(b.Freq)} {(b.On ? b.Gain : 0).ToString("+0.00;-0.00;+0.00", ci)} {b.Q.ToString("0.0", ci)}");
            }
        }
        void Dyn(string p, Strip x)
        {
            var c = x.Comp;
            var key = c.Key.StartsWith("ch", StringComparison.Ordinal) && int.TryParse(c.Key[2..], out var k) ? k : 0;
            L($"{p}/dyn {B(c.On)} COMP {(c.Detect == CompDetect.Peak ? "PEAK" : "RMS")} LOG {c.Threshold.ToString("0.0", ci)} {c.Ratio.ToString("0.0", ci)} {Math.Round(c.Knee / 2).ToString("0", ci)} " +
              $"{c.Makeup.ToString("0.00", ci)} {c.Attack.ToString("0", ci)} 10.0 {c.Release.ToString("0", ci)} {(x.Order == ProcessOrder.DynamicsFirst ? "PRE" : "POST")} {key} {c.Mix.ToString("0", ci)} {B(c.AutoMakeup)}");
        }
        void Sends(string p, Strip x, IEnumerable<(int Bus, Send? Send, bool Odd)> rows)
        {
            foreach (var (bus, send, odd) in rows)
            {
                var on = send is { On: true };
                var level = send?.Level ?? Db.Floor;
                L(odd ? $"{p}/mix/{bus:00} {B(on)} {F(level)} {((send?.Pan ?? 0) * 100).ToString("+0;-0;+0", ci)} {TapTo(send?.Tap ?? SendTap.Post)} 0" : $"{p}/mix/{bus:00} {B(on)} {F(level)}");
            }
        }

        foreach (var c in s.Channels.Where(c => c.Number is >= 1 and <= 32))
        {
            var p = $"/ch/{c.Number:00}";
            L($"{p}/config {Q(c.Name)} 1 {ColourTo(c.Colour)} {(c.Input is >= 1 and <= 32 ? c.Input : c.Number)}");
            L($"{p}/delay {B(c.DelayMs > 0)} {Math.Max(0.3, c.DelayMs).ToString("0.0", ci)}");
            L($"{p}/preamp {c.Trim.ToString("+0.0;-0.0;+0.0", ci)} {B(c.Invert)} {B(c.Hpf.On)} {c.Hpf.Slope} {c.Hpf.Freq.ToString("0", ci)}");
            var key = c.Gate.Key.StartsWith("ch", StringComparison.Ordinal) && int.TryParse(c.Gate.Key[2..], out var gk) ? gk : 0;
            L($"{p}/gate {B(c.Gate.On)} {(c.Gate.Mode == GateMode.Ducker ? "DUCK" : "GATE")} {c.Gate.Threshold.ToString("0.0", ci)} {c.Gate.Range.ToString("0.0", ci)} " +
              $"{c.Gate.Attack.ToString("0", ci)} {c.Gate.Hold.ToString("0", ci)} {c.Gate.Release.ToString("0", ci)} {key}");
            Dyn(p, c);
            L($"{p}/insert OFF POST OFF");
            Eq(p, c, [0, 2, 3, 5]);
            L($"{p}/mix {B(!c.Mute)} {F(c.Fader)} {B(c.ToMain)} {(c.Pan * 100).ToString("+0;-0;+0", ci)} {B(c.ToMono)} {F(c.MonoLevel)}");
            Sends(p, c, Enumerable.Range(1, 16).Select(b => (b, x32Bus.TryGetValue(b, out var id) ? c.SendTo(id) : null, b % 2 == 1)));
            L($"{p}/grp {Grp(c)}");
            if (c.Rack.Count > 0) report.Add(new ImportItem("Channels", $"Ch {c.Number} {c.Name}".Trim(), ImportStatus.Skipped, $"its rack ({string.Join(", ", c.Rack.Select(Effects.NameOf))}) stays in NEX-Audio"));
            if (c.SourceChannel > 0) report.Add(new ImportItem("Channels", $"Ch {c.Number} {c.Name}".Trim(), ImportStatus.Different, $"takes channel {c.SourceChannel} in NEX-Audio; the X32 gets its own input"));
        }
        foreach (var c in s.Channels.Where(c => c.Preamp is not null && c.Input is >= 1 and <= 32).GroupBy(c => c.Input).Select(g => g.First()))
            L($"/headamp/{c.Input - 1:000} {c.Preamp!.Value.ToString("+0.0;-0.0;+0.0", ci)} {B(c.Phantom)}");

        foreach (var b in s.BusesOf(StripKind.Mix).Where(b => b.Number is >= 1 and <= 16))
        {
            var p = $"/bus/{b.Number:00}";
            L($"{p}/config {Q(b.Name)} 1 {ColourTo(b.Colour)}");
            Dyn(p, b);
            Eq(p, b, [0, 1, 2, 4, 6, 7]);
            L($"{p}/mix {B(!b.Mute)} {F(b.Fader)} {B(b.ToMain)} {(b.Pan * 100).ToString("+0;-0;+0", ci)} {B(b.ToMono)} {F(b.MonoLevel)}");
            Sends(p, b, Enumerable.Range(1, 6).Select(x => (x, b.SendTo($"mtx{x}"), x % 2 == 1)));
            L($"{p}/grp {Grp(b)}");
        }
        foreach (var (fx, bus, slot) in fxOut)
        {
            L($"/bus/{bus:00}/config {Q(MixState.Label(fx))} 1 {ColourTo(fx.Colour)}");
            L($"/bus/{bus:00}/mix ON +0.0 OFF +0 OFF -oo");
            L($"/fx/{slot} {(fx.Rack.FirstOrDefault() is { } r && r.Type != "plugin" ? EffectTo(r) : "HALL")}");
            L($"/fx/{slot}/source MIX{bus:00} MIX{bus:00}");
            var rtn = $"/fxrtn/{slot * 2 - 1:00}";
            L($"{rtn}/config {Q(MixState.Label(fx))} 1 {ColourTo(fx.Colour)}");
            L($"{rtn}/mix {B(!fx.Mute)} {F(fx.Fader)} {B(fx.ToMain)} +0 OFF -oo");
        }
        foreach (var x in s.BusesOf(StripKind.Matrix).Where(x => x.Number is >= 1 and <= 6))
        {
            L($"/mtx/{x.Number:00}/config {Q(x.Name)} 1 {ColourTo(x.Colour)}");
            L($"/mtx/{x.Number:00}/mix {B(!x.Mute)} {F(x.Fader)}");
        }
        L($"/main/st/config \"\" 1 WH");
        Dyn("/main/st", s.Main);
        Eq("/main/st", s.Main, [0, 1, 2, 4, 6, 7]);
        L($"/main/st/mix {B(!s.Main.Mute)} {F(s.Main.Fader)} {(s.Main.Pan * 100).ToString("+0;-0;+0", ci)}");
        Sends("/main/st", s.Main, Enumerable.Range(1, 6).Select(x => (x, s.Main.SendTo($"mtx{x}"), x % 2 == 1)));
        var m = s.IsLcr ? s.Centre : s.Mono;
        L($"/main/m/mix {B(!m.Mute)} {F(m.Fader)}");
        Sends("/main/m", s.Mono, Enumerable.Range(1, 6).Select(x => (x, s.Mono.SendTo($"mtx{x}"), x % 2 == 1)));
        for (var d = 1; d <= 8; d++)
        {
            var g = dcas.ElementAtOrDefault(d - 1);
            L($"/dca/{d} {B(!(g?.Mute ?? false))} {F(g?.Fader ?? 0)}");
            L($"/dca/{d}/config {Q(g?.Name ?? "")} 1 {ColourTo(g?.Colour)}");
        }
        if (s.Controls.Count(g => g.Mode == ControlMode.Vca) > 8) report.Add(new ImportItem("Groups", "Control groups after the 8th", ImportStatus.Skipped, "the X32 has 8 DCAs"));
        if (s.Controls.Any(g => g.Mode == ControlMode.Linked)) report.Add(new ImportItem("Groups", "Linked-fader groups", ImportStatus.Skipped, "the X32 has no linked faders"));
        if (s.BusesOf(StripKind.Group).Any()) report.Add(new ImportItem("Buses", "Subgroups", ImportStatus.Skipped, "the X32 has no subgroups; channels go to the main mix directly"));
        report.Insert(0, new ImportItem("Scene", "Names, colours, inputs, low cut, EQ, gate, compressor, faders, mutes, pans, sends, buses, matrices, main, DCAs and mute groups", ImportStatus.Mapped));
        return (sb.ToString(), report);
    }
}
