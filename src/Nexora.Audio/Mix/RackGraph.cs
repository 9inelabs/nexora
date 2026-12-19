namespace Nexora.Audio.Mix;

/// <summary>USB numbers are one-based. Only a live rack ID can identify a node.</summary>
public sealed record RackWireEdit(string Action, string From = "", string To = "", int Usb = 0,
    string Name = "", bool Stereo = false, double Level = 0, SendTap Tap = SendTap.Post,
    double? Pan = null, int X = 0, int Y = 0);

/// <summary>The same staged graph drives both editors. Replay the edits under the desk lock,
/// never accept a client-supplied mix or partially commit a multi-step patch.</summary>
public sealed record RackGraph(long Revision, RackWireEdit[] Edits)
{
    public (MixState Mix, string[] Changes) Preview(MixState current)
    {
        if (Edits is not { Length: > 0 and <= 256 })
            throw new InvalidOperationException("Review between 1 and 256 changes at a time.");
        var next = current.Clone();
        var changes = Edits.Select(e => Edit(next, e)).ToArray();
        if (Routing.Order(next) == null) throw new InvalidOperationException("The patch creates a feedback loop.");
        return (next, changes);
    }

    public bool Apply(MixState current, long revision)
    {
        if (Revision != revision) throw new InvalidOperationException("Desk changed. Refresh and review the routing again.");
        var next = Preview(current).Mix;
        current.Buses = next.Buses;
        current.Outputs = next.Outputs;
        current.Controls = next.Controls;
        current.Tone = next.Tone;
        return true;
    }

    private static string Edit(MixState mix, RackWireEdit e)
    {
        Strip Node(string id) => mix.Find(id) is { LiveInput: not null } s ? s :
            throw new InvalidOperationException("Choose a Live Rack node.");
        if (e.Action is "Input" or "Group" or "Processor" or "Sum")
        {
            int input = e.Action == "Input" ? e.Usb : 0;
            if (e.Action == "Input" && (input is < 1 or > 32 || LiveRack.Racks(mix).Any(s => s.LiveInput == input)))
                throw new InvalidOperationException("Choose an unused USB input from 01–32.");
            var label = (e.Name ?? "").Trim();
            if (label.Length > 24) throw new InvalidOperationException("Use a name up to 24 characters.");
            if (label.Length == 0)
            {
                if (input > 0) label = $"USB {input:00}";
                else
                {
                    int n = 1;
                    do label = $"{e.Action} {n++:00}"; while (LiveRack.Racks(mix).Any(s => s.Name == label));
                }
            }
            var node = LiveRack.Create(mix, input, label, input == 0 && e.Stereo);
            node.Layout = new RackLayout(Role: e.Action);
            if (e.Action == "Processor") node.Colour = "#5BC5FF";
            return $"Add {e.Action} · {label}" + (input > 0 ? $" (USB {input:00})" : node.Stereo ? " L/R" : " mono");
        }

        var from = Node(e.From);
        if (e.Action == "Move")
        {
            if (e.X is < 0 or > 24000 || e.Y is < 0 or > 24000) throw new InvalidOperationException("Outside the wire canvas.");
            from.Layout = (from.Layout ?? new RackLayout()) with { X = e.X, Y = e.Y };
            return $"Reposition {from.Name}";
        }
        if (e.Action == "Remove")
        {
            if (from.Sends.Count != 0 || from.ToMain || from.ToMono || mix.AllStrips().Any(s =>
                s.SendTo(from.Id) != null || s.Comp.Key == from.Id || s.Gate.Key == from.Id)
                || mix.Outputs.Any(o => o.Source.Split(':')[0] == from.Id))
                throw new InvalidOperationException("Disconnect this node's sends, keys and returns before removing it.");
            MixParams.RemoveBus(mix, from.Id);
            return $"Remove {from.Name} and its {from.Rack.Count} inserts";
        }
        if (e.Action is "Return" or "Release")
        {
            int width = from.Stereo ? 2 : 1;
            if (e.Usb < 1 || e.Usb + width - 1 > mix.Outputs.Count)
                throw new InvalidOperationException("Choose a valid return. Stereo needs two consecutive USB outputs.");
            for (int i = 0; i < width; i++)
            {
                var output = mix.Outputs[e.Usb - 1 + i];
                var path = from.Id + (!from.Stereo ? "" : i == 0 ? ":l" : ":r");
                if (e.Action == "Release")
                {
                    if (output.Source != path) throw new InvalidOperationException("Select the first output of the assigned return.");
                    output.Source = "off";
                }
                else
                {
                    if (output.Source != "off" && output.Source != $"in:{output.Number}")
                        throw new InvalidOperationException($"USB {output.Number:00} is occupied by {output.Source}. Release it first.");
                    output.Source = path;
                }
            }
            return $"{e.Action} · {from.Name} → USB {e.Usb:00}" + (from.Stereo ? $" / {e.Usb+1:00}" : "");
        }
        var to = Node(e.To);
        if (e.Action is "Comp" or "Gate")
        {
            if (from.LiveInput is not > 0 || from == to)
                throw new InvalidOperationException("Use a different USB input rack to key the detector.");
            var key = e.Action == "Comp" ? to.Comp.Key : to.Gate.Key;
            var replacement = key == from.Id ? "" : from.Id;
            if (e.Action == "Comp") to.Comp.Key = replacement;
            else to.Gate.Key = replacement;
            return $"{to.Name} · {e.Action} key: {mix.Find(key)?.Name ?? "self"} → {(replacement == "" ? "self" : from.Name)}";
        }
        if (e.Action == "Cut")
        {
            if (from.Sends.RemoveAll(s => s.Bus == to.Id) == 0) throw new InvalidOperationException("This connection no longer exists.");
            return $"Disconnect {from.Name} → {to.Name}";
        }
        if (e.Action != "Send" || to.LiveInput != 0) throw new InvalidOperationException("Send into a processor, group or sum.");
        if (Routing.WhyNot(mix, from, to, false) is { } reason) throw new InvalidOperationException(reason);
        if (!double.IsFinite(e.Level) || e.Level < -90 || e.Level > 10 || !Enum.IsDefined(e.Tap) ||
            e.Pan is { } pan && (!double.IsFinite(pan) || Math.Abs(pan) > 1 || !to.Stereo))
            throw new InvalidOperationException("Invalid send gain, tap or pan.");
        var send = from.SendTo(to.Id);
        if (send == null) from.Sends.Add(send = new Send { Bus = to.Id });
        send.Level = e.Level;
        send.Tap = e.Tap;
        send.Pan = e.Pan;
        send.On = true;
        return $"{from.Name} → {to.Name}   {e.Level:0.0} dB   {MixState.TapShort(e.Tap)}" +
            (e.Pan is { } p ? $"   pan {p:0.00}" : "");
    }
}
