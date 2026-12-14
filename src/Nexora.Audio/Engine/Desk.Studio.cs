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
        }, "Add marker");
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
        }, EditLabel(what), what is "track.gain" or "track.pan" ? what + ":" + id : null);
    }

    private static string EditLabel(string what) => what switch
    {
        "track.mute" => "Mute",
        "track.solo" => "Solo",
        "track.gain" => "Track level",
        "track.pan" => "Pan",
        "track.name" => "Rename track",
        "marker.name" => "Rename marker",
        "marker.move" => "Move marker",
        "marker.delete" => "Remove marker",
        "solo.clear" => "Solos off",
        "mute.clear" => "Mutes off",
        _ => "Change",
    };

    /// <summary>
    /// A clip edit from the Studio screen. <paramref name="op"/>: split, move, trim.start, trim.end, fades, gain,
    /// mute, crossfade, delete, delete.range, strip.silence, undo, redo. Times are in seconds; clips and tracks are
    /// comma-separated ids.
    /// </summary>
    public void StudioOp(string op, Func<string, string?> arg)
    {
        if (_tape.Recording) throw new InvalidOperationException("The desk is recording. Studio edits again when the recording stops.");
        if (op == "undo")
        {
            if (!_studio.Undo()) throw new InvalidOperationException("Nothing to undo.");
            return;
        }
        if (op == "redo")
        {
            if (!_studio.Redo()) throw new InvalidOperationException("Nothing to redo.");
            return;
        }
        var clips = Ids(arg("clips"));
        var tracks = Ids(arg("tracks"));
        var rate = _studio.Session?.SampleRate is > 0 and var sr ? sr : 48000;
        long F(string name) => (long)Math.Round(Num(arg(name) ?? "0") * rate);
        var n = clips.Count;
        string Many(string one) => n > 1 ? $"{one} {n} clips" : one;
        switch (op)
        {
            case "split":
                _studio.Edit(s => StudioOps.Split(s, F("at"), clips, tracks), "Cut");
                break;
            case "move":
                _studio.Edit(s => StudioOps.Move(s, clips, F("delta"), arg("to")), Many("Move"));
                break;
            case "trim.start":
                _studio.Edit(s => StudioOps.TrimStart(s, arg("clip") ?? "", F("at")), "Trim");
                break;
            case "trim.end":
                _studio.Edit(s => StudioOps.TrimEnd(s, arg("clip") ?? "", F("at")), "Trim");
                break;
            case "fades":
                _studio.Edit(s => StudioOps.SetFades(s, arg("clip") ?? "",
                    arg("in") is { Length: > 0 } ? F("in") : null, arg("out") is { Length: > 0 } ? F("out") : null), "Fade", "fade:" + arg("clip"));
                break;
            case "gain":
                _studio.Edit(s => StudioOps.SetGain(s, clips, Num(arg("db") ?? "0")), "Clip level", "clipgain:" + arg("clips"));
                break;
            case "mute":
                _studio.Edit(s => StudioOps.SetMute(s, clips, Bool(arg("on") ?? "")), Bool(arg("on") ?? "") ? Many("Mute") : Many("Unmute"));
                break;
            case "crossfade":
                _studio.Edit(s => StudioOps.Crossfade(s, arg("clip") ?? "", F("length")), "Crossfade");
                break;
            case "delete":
                _studio.Edit(s => StudioOps.Delete(s, clips), Many("Delete"));
                break;
            case "delete.range":
                var close = Bool(arg("close") ?? "");
                _studio.Edit(s => StudioOps.DeleteRange(s, F("from"), F("to"), tracks, close), close ? "Delete and close gap" : "Delete part");
                break;
            case "strip.silence":
                var dir = _studio.Status.Dir ?? "";
                var take = _studio.Status.TakeId is { } tid ? _tape.Find(tid)?.Take : null;
                byte[]? PeaksFor(int source)
                {
                    var tr = take?.Tracks.FirstOrDefault(t => t.Input == source);
                    if (tr is null) return null;
                    var wav = Nexora.Audio.Record.Multitrack.TrackPath(dir, tr);
                    if (Peaks.NeedsBuilding(wav)) Peaks.Build(wav, CancellationToken.None);
                    return Peaks.Read(wav);
                }
                _studio.Edit(s => StudioOps.StripSilence(s, tracks, PeaksFor,
                    arg("threshold") is { Length: > 0 } th ? Num(th) : -45,
                    arg("min") is { Length: > 0 } mn ? Num(mn) : 1.0,
                    arg("pad") is { Length: > 0 } pd ? Num(pd) : 0.15), "Strip silence");
                break;
            default:
                throw new InvalidOperationException("Studio does not know the edit \"" + op + "\".");
        }
    }

    private static HashSet<string> Ids(string? v) =>
        (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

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
