using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

/// <summary>
/// Studio's own mix: a full copy of NEX-Audio's desk (EQ, dynamics, effects, plug-ins, effect returns, groups, the
/// main mix), fed by the Studio tracks instead of the X32. It starts from the desk as it was when the recording began,
/// and from then on it is Studio's alone: nothing in it ever reaches the live desk.
/// </summary>
public static class StudioMix
{
    /// <summary>The desk's settings saved at the moment the recording started (beside the recording).</summary>
    public const string SnapshotFile = "desk-snapshot.json";

    public static bool HasSnapshot(string dir) => File.Exists(Path.Combine(dir, SnapshotFile));

    public static MixState? Snapshot(string dir)
    {
        try
        {
            var f = Path.Combine(dir, SnapshotFile);
            return File.Exists(f) ? MixState.FromJson(File.ReadAllText(f)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes a desk mix fit for Studio: channel N listens to Studio's track N, nothing is muted or soloed, and the
    /// desk's sends to wedges and the stream are left as they were (they make no sound in Studio). When the recording
    /// was taken after the desk's processing, the channels' processing is switched off so it is not done twice.
    /// </summary>
    public static MixState Prepare(MixState m, RecordTap tap)
    {
        for (var i = 0; i < m.Channels.Count; i++)
        {
            var c = m.Channels[i];
            c.Input = i + 1;
            c.AltInput = 0;
            c.UseAlt = false;
            c.SourceChannel = 0;
            c.Mute = false;
            c.HardMute = false;
            c.Solo = false;
            if (tap == RecordTap.Processed)
            {
                c.Trim = 0;
                c.Hpf.On = false;
                c.Lpf.On = false;
                c.Drive.On = false;
                c.Eq.On = false;
                c.DynEq.On = false;
                c.Gate.On = false;
                c.Comp.On = false;
                c.Trigger.On = false;
                foreach (var r in c.Rack) r.Bypass = true;
            }
        }
        foreach (var s in m.AllStrips())
        {
            s.Solo = false;
            if (s.Kind != StripKind.Channel) s.HardMute = false;
        }
        // Mute groups engaged at that moment would silence whole sections for the whole recording.
        foreach (var g in m.Controls) g.Mute = false;
        m.Tone.On = false;
        return m;
    }

    /// <summary>Studio's track levels and pans follow the mix's channel faders and pans.</summary>
    public static void TracksFromMix(StudioSession s, MixState m)
    {
        foreach (var t in s.Tracks)
        {
            if (t.Input < 1 || t.Input > m.Channels.Count) continue;
            var c = m.Channels[t.Input - 1];
            t.GainDb = c.Fader <= StudioTrack.MinDb ? StudioTrack.MinDb : Math.Clamp(c.Fader, StudioTrack.MinDb, StudioTrack.MaxDb);
            t.Pan = Math.Clamp(c.Pan, -1, 1);
            if (c.Name is { Length: > 0 } n && t.Name.Length == 0) t.Name = n;
        }
    }

    /// <summary>A track's level or pan moved in Studio: the mix's channel follows.</summary>
    public static void TrackToMix(StudioTrack t, MixState m)
    {
        if (t.Input < 1 || t.Input > m.Channels.Count) return;
        var c = m.Channels[t.Input - 1];
        c.Fader = t.GainDb <= StudioTrack.MinDb ? Db.Floor : t.GainDb;
        c.Pan = t.Pan;
    }

    public static MixState? Read(StudioSession s)
    {
        if (s.Mix is not { Length: > 0 } json) return null;
        try { return MixState.FromJson(json); }
        catch (Exception) { return null; }
    }

    public static void Write(StudioSession s, MixState m) => s.Mix = m.ToJson();
}
