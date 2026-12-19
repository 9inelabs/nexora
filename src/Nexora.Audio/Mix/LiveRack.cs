namespace Nexora.Audio.Mix;

/// <summary>USB inputs are one-based. A group owns its output, never one output per member.</summary>
public sealed record LivePatch(string Name, int[] Inputs, int Output, bool Group = false,
    bool Stereo = false, bool Direct = false, bool Auto = false, string Existing = "", bool Keep = false, bool EditMembers = false);

public static class LiveRack
{
    public static IEnumerable<Strip> Racks(MixState mix) => mix.Buses.Where(b => b.LiveInput.HasValue);

    internal static Strip Create(MixState m, int input, string name, bool stereo)
    {
        // Keep the ordinary monitor mix bank independent of rack capacity.
        int n = Enumerable.Range(MixState.MaxMix + 1, 64).FirstOrDefault(i => m.Find($"mix{i}") == null);
        if (n == 0) throw new InvalidOperationException("All 64 live rack slots are in use.");
        var b = MixState.NewBus(StripKind.Mix, n, name);
        b.LiveInput = input;
        b.RackIdentity = Guid.NewGuid().ToString("N");
        b.Stereo = stereo;
        b.Colour = input == 0 ? "#B491F3" : "#62C4F5";
        m.Buses.Add(b);
        return b;
    }

    // Stage the complete change before publishing it. A rejected route never leaves half a group.
    public static string Apply(MixState mix, LivePatch request, string? reviewed = null)
    {
        var next = mix.Clone();
        var summary = Patch(next, request);
        if (reviewed != null && summary != reviewed)
            throw new InvalidOperationException("Routing changed. Review the live patch again.");
        next.Repair();
        mix.Outputs = next.Outputs;
        mix.Buses = next.Buses;
        return summary;
    }

    private static string Patch(MixState m, LivePatch p)
    {
        if (p.Inputs is null || p.Inputs.Any(n => n < 1 || n > MixState.ChannelCount)
            || p.Inputs.Distinct().Count() != p.Inputs.Length)
            throw new InvalidOperationException("Select distinct inputs from USB 01–32.");
        var lines = new List<string>();
        var assigned = new HashSet<int>();
        void Connect(Strip rack, int number, string side = "")
        {
            if (number < 1 || number > m.Outputs.Count)
                throw new InvalidOperationException("Choose an available USB return from 01–32.");
            var output = m.Outputs[number - 1];
            var source = rack.Id + side;
            if (!assigned.Add(number) || (output.Source != "off" && output.Source != $"in:{number}" && output.Source != source))
                throw new InvalidOperationException($"USB {number:00} is occupied ({output.Source}). Free it in Outputs or choose another return.");
            lines.Add($"{rack.Name}{side}  →  USB {number:00}    (was {output.Source})");
            output.Source = source;
        }

        void Return(Strip rack, int number)
        {
            Connect(rack, number, rack.Stereo ? ":l" : "");
            if (rack.Stereo) Connect(rack, number + 1, ":r");
        }

        Strip Member(int input)
        {
            var label = m.Channels[input - 1].Name;
            return Racks(m).FirstOrDefault(b => b.LiveInput == input)
                ?? Create(m, input, label.Length > 0 ? label : $"USB {input:00}", false);
        }

        if (p.EditMembers)
        {
            var target = Racks(m).SingleOrDefault(b => b.Id == p.Existing && b.LiveInput == 0);
            if (target == null || p.Inputs.Length == 0)
                throw new InvalidOperationException("Choose a group and at least one input.");
            foreach (var member in Racks(m).Where(b => b.LiveInput > 0))
                if (!p.Inputs.Contains(member.LiveInput!.Value) && member.Sends.RemoveAll(s => s.Bus == target.Id) > 0)
                    lines.Add($"Remove {member.Name} from {target.Name}");
            foreach (var input in p.Inputs)
            {
                var member = Member(input);
                if (member.SendTo(target.Id) != null) continue;
                member.Sends.Add(new Send { Bus = target.Id, Level = -20 * Math.Log10(p.Inputs.Length), Tap = SendTap.Post });
                lines.Add($"Add USB {input:00}  →  {target.Name}");
            }
            if (lines.Count == 0) throw new InvalidOperationException("The selected members are unchanged.");
            return string.Join("\n", lines);
        }

        if (!string.IsNullOrEmpty(p.Existing))
        {
            var rack = Racks(m).FirstOrDefault(b => b.Id == p.Existing)
                ?? throw new InvalidOperationException("Select an existing live rack.");
            if (!p.Keep)
                foreach (var o in m.Outputs.Where(o => o.Source.Split(':')[0] == rack.Id))
                {
                    lines.Add($"Release USB {o.Number:00}  →  off");
                    o.Source = "off";
                }
            Return(rack, p.Output);
            return string.Join("\n", lines);
        }

        if (p.Inputs.Length == 0 || (!p.Group && !p.Auto && p.Inputs.Length != 1) || (p.Group && p.Auto))
            throw new InvalidOperationException("Choose one input for Custom Patch, or multiple inputs for Auto Patch or a group.");

        var name = p.Name?.Trim() ?? "";
        if (p.Group && name.Length == 0)
        {
            var index = 1;
            do name = $"Group {index++:00}"; while (Racks(m).Any(r => r.Name == name));
        }
        var group = p.Group ? Create(m, 0, name, p.Stereo) : null;
        foreach (var n in p.Inputs)
        {
            var rack = !p.Group && !p.Auto && name.Length > 0
                ? Racks(m).FirstOrDefault(b => b.LiveInput == n) ?? Create(m, n, name, false)
                : Member(n);
            if (group != null)
            {
                // Start conservatively even for fully correlated microphones.
                var level = -20 * Math.Log10(p.Inputs.Length);
                rack.Sends.Add(new Send { Bus = group.Id, Level = level, Tap = SendTap.Post });
                lines.Add(FormattableString.Invariant($"USB {n:00}  →  {group.Name}   {level:0.0} dB"));
                if (p.Direct) Return(rack, n);
                else if (!p.Keep)
                    foreach (var o in m.Outputs.Where(o => o.Source.Split(':')[0] == rack.Id))
                    {
                        lines.Add($"Release {rack.Name}  →  USB {o.Number:00} off");
                        o.Source = "off";
                    }
            }
            else Return(rack, p.Auto ? n : p.Output);
        }
        if (group != null) Return(group, p.Output);
        return string.Join("\n", lines);
    }
}
