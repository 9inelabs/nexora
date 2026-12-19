namespace Nexora.Audio.Mix;

/// <summary>Rack snapshots can change processing and levels, never graph topology.</summary>
public static class RackSnapshot
{
    public const RecallScope Allowed = RecallScope.Eq | RecallScope.Dynamics | RecallScope.Inserts | RecallScope.Levels;

    public static bool Matches(Strip? live, Strip? saved) =>
        live?.LiveInput != null && live.LiveInput == saved?.LiveInput && live.RackIdentity == saved.RackIdentity;

    public static bool Tempo(MixState mix, double bpm, string[]? ids = null)
    {
        if (!double.IsFinite(bpm) || bpm is < 30 or > 220)
            throw new InvalidOperationException("Choose a tempo between 30 and 220 BPM.");
        bool changed = false;
        foreach (var s in LiveRack.Racks(mix))
        {
            if (ids != null && !ids.Contains(s.Id) || !RecallScopes.For(s, RecallScope.Inserts).HasFlag(RecallScope.Inserts)) continue;
            foreach (var item in s.Rack.Where(r => r.Type == "delay"))
            {
                if (item.P("bpm",0) == bpm) continue;
                item.Params["bpm"] = bpm;
                changed = true;
            }
        }
        return changed;
    }
}
