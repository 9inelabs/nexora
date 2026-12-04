namespace Nexora.Audio.Mix;

/// <summary>
/// A channel taking its signal from another channel (one kick mic on channel 1 feeding channel 2 as well).
/// The X32's USB card always sends its sockets, not its channels, so this has to happen inside NEX-Audio.
/// </summary>
public static class ChannelSources
{
    /// <summary>The tap points a channel can take another channel's signal from.</summary>
    public static IReadOnlyList<SendTap> Taps { get; } = [SendTap.Input, SendTap.PreEq, SendTap.PostEq, SendTap.Pre, SendTap.Post];

    public static string TapName(SendTap t) => t switch
    {
        SendTap.Input => "its input (after its trim and delay)",
        SendTap.PreEq => "before its EQ",
        SendTap.PostEq => "after its EQ",
        SendTap.Pre => "before its fader",
        _ => "after its fader",
    };

    public static string TapShort(SendTap t) => t switch
    {
        SendTap.Input => "Input",
        SendTap.PreEq => "Pre EQ",
        SendTap.PostEq => "Post EQ",
        SendTap.Pre => "Pre fader",
        _ => "Post fader",
    };

    /// <summary>
    /// Would channel <paramref name="dest"/> taking channel <paramref name="source"/> make a loop
    /// (channel 1 from 2 while 2 is from 1, or a longer ring)? Channel numbers from 1.
    /// </summary>
    public static bool WouldLoop(MixState s, int dest, int source)
    {
        if (source <= 0) return false;
        if (source == dest) return true;
        var seen = new HashSet<int> { dest };
        var at = source;
        while (at > 0 && at <= s.Channels.Count)
        {
            if (!seen.Add(at)) return true;
            at = s.Channels[at - 1].SourceChannel;
        }
        return false;
    }

    /// <summary>Why a source cannot be used, or null when it can.</summary>
    public static string? Problem(MixState s, int dest, int source)
    {
        if (source == 0) return null;
        if (source < 0 || source > s.Channels.Count) return $"There is no channel {source}.";
        if (source == dest) return "A channel cannot take its own signal.";
        if (WouldLoop(s, dest, source)) return $"Not allowed: channel {source} already takes channel {dest}'s signal, so this would loop.";
        return null;
    }

    /// <summary>Channel indexes (from 0) in the order to run them: every source before the channels that take from it.</summary>
    public static int[] Order(IReadOnlyList<Strip> channels)
    {
        var order = new List<int>(channels.Count);
        var state = new byte[channels.Count]; // 0 not yet, 1 visiting, 2 done
        void Visit(int i)
        {
            if (state[i] != 0) return;
            state[i] = 1;
            var src = channels[i].SourceChannel;
            if (src >= 1 && src <= channels.Count && state[src - 1] != 1) Visit(src - 1);
            state[i] = 2;
            order.Add(i);
        }
        for (var i = 0; i < channels.Count; i++) Visit(i);
        return [.. order];
    }

    /// <summary>Clears any source that is out of range or part of a loop (a damaged or hand-edited file).</summary>
    public static void Repair(MixState s)
    {
        foreach (var c in s.Channels)
        {
            if (!Taps.Contains(c.SourceTap)) c.SourceTap = SendTap.Input;
            if (c.SourceChannel < 0 || c.SourceChannel > s.Channels.Count || c.SourceChannel == c.Number) c.SourceChannel = 0;
        }
        foreach (var c in s.Channels)
        {
            if (c.SourceChannel == 0) continue;
            var keep = c.SourceChannel;
            c.SourceChannel = 0;
            if (!WouldLoop(s, c.Number, keep)) c.SourceChannel = keep;
        }
    }

    /// <summary>The channels taking their signal from this one.</summary>
    public static IEnumerable<Strip> TakenBy(MixState s, int source) => s.Channels.Where(c => c.SourceChannel == source);
}

/// <summary>Built-in channel icons: a name saved in the mix, a label, and a simple line drawing (24 by 24 path data).</summary>
public static class ChannelIcons
{
    public sealed record Icon(string Key, string Label, string Path);

    public static IReadOnlyList<Icon> All { get; } =
    [
        new("kick", "Kick", "M12 4a8 8 0 1 0 0 16a8 8 0 1 0 0-16 M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8 M12 11.2a.8.8 0 1 0 0 1.6a.8.8 0 1 0 0-1.6"),
        new("snare", "Snare", "M4 9h16v6H4z M4 9c0-1.7 3.6-3 8-3s8 1.3 8 3 M4 15c0 1.7 3.6 3 8 3s8-1.3 8-3 M7 9v6 M12 9v6 M17 9v6"),
        new("tom", "Tom", "M5 8h14v9H5z M5 8c0-1.4 3.1-2.5 7-2.5s7 1.1 7 2.5 M9 17l-2 3 M15 17l2 3"),
        new("hihat", "Hi-hat", "M3 9h18 M5 8l7-2 7 2 M3 12h18 M12 6v14 M9 20h6"),
        new("overhead", "Overheads", "M4 13a8 4 0 0 1 16 0 M4 13h16 M12 9V4 M8 4h8 M12 13v7"),
        new("bass", "Bass", "M14 3l5 5 M16.5 5.5l-6 6 M10.5 11.5a4 4 0 1 0 2 2 M8 16.5a1 1 0 1 0 0.1 0"),
        new("guitar", "Guitar", "M15 3l6 6 M18 6l-5.5 5.5 M12.5 11.5c-2-2-5.5-1-6.5 1.5-.7 1.6-2.7 1.8-3 3.5-.4 2.5 2.5 5.4 5 5 1.7-.3 1.9-2.3 3.5-3 2.5-1 3.5-4.5 1.5-6.5z M9 15a1 1 0 1 0 .1 0"),
        new("acoustic", "Acoustic", "M15 3l6 6 M18 6l-5.5 5.5 M12.5 11.5c-2-2-5.5-1-6.5 1.5-.7 1.6-2.7 1.8-3 3.5-.4 2.5 2.5 5.4 5 5 1.7-.3 1.9-2.3 3.5-3 2.5-1 3.5-4.5 1.5-6.5z M9 15a1.5 1.5 0 1 0 .1 0"),
        new("keys", "Keys", "M3 7h18v10H3z M7 7v6 M11 7v6 M15 7v6 M19 7v6 M6 7v4 M10 7v4"),
        new("organ", "Organ", "M3 5h18v6H3z M3 11h18v8H3z M7 11v8 M11 11v8 M15 11v8 M6 5v4 M10 5v4 M14 5v4 M18 5v4"),
        new("vocal", "Vocal", "M12 3a3 3 0 0 1 3 3v5a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3 M6 11a6 6 0 0 0 12 0 M12 17v4 M9 21h6"),
        new("choir", "Choir", "M8 5a2 2 0 1 0 0 4a2 2 0 1 0 0-4 M16 5a2 2 0 1 0 0 4a2 2 0 1 0 0-4 M4 18a4 4 0 0 1 8 0 M12 18a4 4 0 0 1 8 0"),
        new("pastor", "Pastor", "M12 3a3 3 0 1 0 0 6a3 3 0 1 0 0-6 M6 21v-4a6 6 0 0 1 12 0v4 M17 8l3-1v5l-3-1"),
        new("headset", "Headset", "M5 13a7 7 0 0 1 14 0 M5 13v3h2v-4H5 M19 13v3h-2v-4h2 M17 16c0 2-2 3-5 3"),
        new("brass", "Brass", "M3 12h10 M13 9l8-4v14l-8-4z M6 12v3 M9 12v3"),
        new("strings", "Strings", "M9 3c-2 2-2 5 0 6-3 1-3 5 0 7 2 1 5 1 6-1 1-2 0-4-1-5 2-1 2-4 0-6s-4-2-5-1z M12 3v18"),
        new("percussion", "Percussion", "M5 12a4 6 0 1 0 8 0a4 6 0 1 0-8 0 M13 12a3 5 0 1 0 6 0a3 5 0 1 0-6 0"),
        new("playback", "Playback", "M4 4h16v16H4z M10 8v8l6-4z"),
        new("laptop", "Laptop", "M5 5h14v10H5z M3 19h18 M5 15l-2 4 M19 15l2 4"),
        new("video", "Video", "M3 7h12v10H3z M15 10l6-3v10l-6-3"),
        new("talkback", "Talkback", "M4 5h16v11H9l-5 4z M8 9h8 M8 12h5"),
        new("ambient", "Room mic", "M12 4a2 2 0 1 0 0 4a2 2 0 1 0 0-4 M12 8v12 M6 6a8 8 0 0 0 0 10 M18 6a8 8 0 0 1 0 10"),
        new("di", "DI box", "M5 6h14v12H5z M8 10h3 M8 14h8 M16 9a1 1 0 1 0 .1 0"),
        new("other", "Other", "M12 4a8 8 0 1 0 0 16a8 8 0 1 0 0-16 M9 12h6 M12 9v6"),
    ];

    public static Icon? Find(string? key) => string.IsNullOrEmpty(key) ? null : All.FirstOrDefault(i => i.Key == key);

    /// <summary>A guess at a channel's icon from its name ("Kick In", "Lead Vox"), for the "Suggest icons" button.</summary>
    public static string Guess(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Length == 0) return "";
        (string[] Words, string Key)[] rules =
        [
            (["kick", "bd", "bass drum"], "kick"),
            (["snare", "sn "], "snare"),
            (["tom", "floor"], "tom"),
            (["hat", "hh"], "hihat"),
            (["oh", "overhead", "ride", "cymbal"], "overhead"),
            (["bass", "bgtr"], "bass"),
            (["acoustic", "ac gtr", "agtr"], "acoustic"),
            (["gtr", "guitar"], "guitar"),
            (["organ", "hammond", "b3"], "organ"),
            (["key", "keys", "keyboard", "piano", "synth", "pno"], "keys"),
            (["choir", "bv", "bvs", "backing"], "choir"),
            (["pastor", "preacher", "minister", "pulpit", "lectern"], "pastor"),
            (["headset", "hs "], "headset"),
            (["vox", "vocal", "voc", "lead", "mc", "mic"], "vocal"),
            (["sax", "trumpet", "horn", "trombone", "brass"], "brass"),
            (["violin", "viola", "cello", "string"], "strings"),
            (["conga", "bongo", "perc", "shaker", "djembe", "talking drum"], "percussion"),
            (["track", "playback", "pb", "click", "mtrack"], "playback"),
            (["laptop", "pc", "computer", "mac"], "laptop"),
            (["video", "vt", "media"], "video"),
            (["talkback", "tb"], "talkback"),
            (["room", "amb", "audience", "crowd"], "ambient"),
            ([" di", "di "], "di"),
        ];
        var tokens = n.Split([' ', '-', '_', '/', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')).ToArray();
        bool Hit(string w)
        {
            w = w.Trim();
            if (w.Contains(' ')) return n.Contains(w);
            // Short words must be a whole word ("oh", "di"); longer ones may start a word ("vocals", "keyboard").
            return w.Length <= 3 ? tokens.Contains(w) : tokens.Any(t => t.StartsWith(w, StringComparison.Ordinal));
        }
        foreach (var (words, key) in rules)
            if (words.Any(Hit)) return key;
        return "";
    }
}
