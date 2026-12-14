using System.Globalization;
using Nexora.Audio.Studio;

namespace Nexora.Audio.Engine;

/// <summary>Studio, the multitrack editor: the changes the screens ask for.</summary>
public sealed partial class Desk
{
    /// <summary>
    /// Drops a marker. While recording it goes into the recording (where it has got to); otherwise into the open
    /// Studio session, at the given time or where the playhead is.
    /// </summary>
    public void StudioMarker(string name, string kind, double? seconds = null)
    {
        if (_tape.Recording)
        {
            _tape.AddMarker(name, kind);
            return;
        }
        var st = _studio.Status;
        if (st.State == StudioState.Closed) throw new InvalidOperationException("Open a recording in Studio, or start recording, to drop a marker.");
        var rate = st.SampleRate > 0 ? st.SampleRate : 48000;
        _studio.Edit(s =>
        {
            var r = s.SampleRate > 0 ? s.SampleRate : rate;
            var frame = (long)Math.Max(0, (seconds ?? st.Position) * r);
            var label = string.IsNullOrWhiteSpace(name) ? $"Marker {s.Markers.Count + 1}" : Trim(name, 40);
            s.Markers.Add(new StudioMarker { Id = NewId("m", s.Markers.Select(x => x.Id)), Name = label, Frame = frame, Kind = kind ?? "" });
            s.Markers.Sort((a, b) => a.Frame.CompareTo(b.Frame));
            return true;
        });
    }

    /// <summary>
    /// One change to the open Studio session. <paramref name="what"/> names it: track.mute, track.solo, track.gain,
    /// track.pan, track.name, marker.name, marker.kind, marker.move, marker.delete, solo.clear, mute.clear.
    /// </summary>
    public void StudioEdit(string what, string id, string value)
    {
        if (_tape.Recording && what != "marker.name" && what != "marker.kind")
            throw new InvalidOperationException("The desk is recording. Studio only takes markers until the recording stops.");
        _studio.Edit(s =>
        {
            var t = s.Track(id);
            var mk = s.Markers.FirstOrDefault(x => x.Id == id);
            switch (what)
            {
                case "track.mute" when t is not null: t.Mute = Bool(value); return true;
                case "track.solo" when t is not null: t.Solo = Bool(value); return true;
                case "track.gain" when t is not null: t.GainDb = Math.Clamp(Num(value), StudioTrack.MinDb, StudioTrack.MaxDb); return true;
                case "track.pan" when t is not null: t.Pan = Math.Clamp(Num(value), -1, 1); return true;
                case "track.name" when t is not null && value.Trim().Length > 0: t.Name = Trim(value, 40); return true;
                case "marker.name" when mk is not null && value.Trim().Length > 0: mk.Name = Trim(value, 40); return true;
                case "marker.kind" when mk is not null: mk.Kind = value.Trim(); return true;
                case "marker.move" when mk is not null:
                    mk.Frame = (long)Math.Max(0, Num(value) * (s.SampleRate > 0 ? s.SampleRate : 48000));
                    s.Markers.Sort((a, b) => a.Frame.CompareTo(b.Frame));
                    return true;
                case "marker.delete" when mk is not null: s.Markers.Remove(mk); return true;
                case "solo.clear": foreach (var x in s.Tracks) x.Solo = false; return true;
                case "mute.clear": foreach (var x in s.Tracks) x.Mute = false; return true;
                default: return false;
            }
        });
    }

    private static string Trim(string v, int max) => v.Trim()[..Math.Min(max, v.Trim().Length)];
    private static bool Bool(string v) => v is "1" or "true" or "True";
    private static double Num(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : 0;

    private static string NewId(string prefix, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet();
        for (var n = set.Count + 1; ; n++)
            if (!set.Contains(prefix + n)) return prefix + n;
    }
}
