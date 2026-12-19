namespace Nexora.Audio.Mix;

/// <summary>Overview removal is one reviewed, undoable desk change, including all attached routes.</summary>
public sealed record RackRemoval(long Revision, string[] Ids, bool PassThrough)
{
    private Strip[] Targets(MixState mix, long revision)
    {
        if (Revision != revision)
            throw new InvalidOperationException("The desk changed. Review rack removal again.");
        var targets = LiveRack.Racks(mix).Where(r => Ids != null && Ids.Contains(r.Id)).ToArray();
        if (targets.Length == 0 || targets.Length != Ids?.Length)
            throw new InvalidOperationException("Select existing Live Rack strips only.");
        return targets;
    }

    private bool Releases(OutputPatch output) => Ids.Contains(output.Source.Split(':')[0]);

    public (string Summary, string Details, bool HasReturns) Preview(MixState mix, long revision)
    {
        static string Count(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
        var targets = Targets(mix, revision);
        var outputs = mix.Outputs.Where(Releases).ToArray();
        var lines = new List<string>();
        foreach (var rack in targets)
        {
            string source = rack.LiveInput > 0 ? $"USB {rack.LiveInput:00}" : rack.Id;
            lines.Add($"{source}   ·   {MixState.Label(rack)}   ·   {Count(rack.Rack.Count,"insert")}");
            foreach (var output in outputs.Where(o => o.Source.Split(':')[0] == rack.Id))
                lines.Add($"     USB return {output.Number:00}  ←  " +
                    (PassThrough ? $"raw input {output.Number:00}" : "Off (silent)"));
        }
        foreach (var strip in mix.AllStrips())
        {
            bool removed = Ids.Contains(strip.Id);
            foreach (var send in strip.Sends.Where(s => removed || Ids.Contains(s.Bus)))
                lines.Add($"Disconnect   {MixState.Label(strip)} → {mix.Find(send.Bus)?.Name ?? send.Bus}");
            if (removed) continue;
            if (Ids.Contains(strip.Comp.Key)) lines.Add($"{strip.Name}   ·   Compressor key → self");
            if (Ids.Contains(strip.Gate.Key)) lines.Add($"{strip.Name}   ·   Gate key → self");
        }
        return ($"{Count(targets.Length,"rack")}   ·   {Count(targets.Sum(r => r.Rack.Count),"insert")}   ·   {Count(outputs.Length,"USB return")}",
            string.Join("\n", lines), outputs.Length != 0);
    }

    public bool Apply(MixState mix, long revision)
    {
        var targets = Targets(mix, revision);
        foreach (var output in mix.Outputs.Where(Releases))
            output.Source = PassThrough ? $"in:{output.Number}" : "off";
        foreach (var rack in targets) MixParams.RemoveBus(mix, rack.Id);
        foreach (var strip in mix.AllStrips())
        {
            if (Ids.Contains(strip.Comp.Key)) strip.Comp.Key = "";
            if (Ids.Contains(strip.Gate.Key)) strip.Gate.Key = "";
        }
        return true;
    }
}
