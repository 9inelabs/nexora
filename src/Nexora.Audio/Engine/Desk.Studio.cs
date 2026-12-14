using System.Globalization;
using Nexora.Audio.Mix;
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
    /// track.pan, track.name, track.solo.only, track.solosafe, marker.name, marker.kind, marker.move, marker.delete,
    /// solo.clear, mute.clear. A track's mute, solo and level carry to the tracks in its link set that share them,
    /// unless <paramref name="linked"/> is false.
    /// </summary>
    public void StudioEdit(string what, string id, string value, bool linked = true, bool write = false)
    {
        if (_tape.Recording && what != "marker.name" && what != "marker.kind")
            throw new InvalidOperationException("The desk is recording. Studio only takes markers until the recording stops.");
        if (_studio.IsRecording && what is not ("marker.name" or "marker.kind" or "track.mute" or "track.solo" or "track.gain" or "track.pan"))
            throw new InvalidOperationException("Studio is recording takes. Stop first, then change that.");
        _studio.Edit(s =>
        {
            var t = s.Track(id);
            var mk = s.Markers.FirstOrDefault(x => x.Id == id);
            switch (what)
            {
                case "track.mute" when t is not null:
                    t.Mute = Bool(value);
                    if (linked) foreach (var o in StudioGroups.Sharing(s, t.Id, l => l.Mute)) o.Mute = t.Mute;
                    return true;
                case "track.solo" when t is not null:
                    t.Solo = Bool(value);
                    if (linked) foreach (var o in StudioGroups.Sharing(s, t.Id, l => l.Solo)) o.Solo = t.Solo;
                    return true;
                case "track.solo.only" when t is not null: return StudioGroups.SoloOnly(s, t.Id, linked);
                case "track.solosafe" when t is not null: t.SoloSafe = Bool(value); return true;
                case "track.gain" when t is not null && write && WriteAuto(s, t, false, Math.Clamp(Num(value), StudioTrack.MinDb, StudioTrack.MaxDb)):
                    return true;
                case "track.pan" when t is not null && write && WriteAuto(s, t, true, Math.Clamp(Num(value), -1, 1)):
                    return true;
                case "track.gain" when t is not null:
                {
                    var was = t.GainDb;
                    t.GainDb = Math.Clamp(Num(value), StudioTrack.MinDb, StudioTrack.MaxDb);
                    MirrorToMix(s, t);
                    // Linked levels move by as much (in dB), each within its own limits.
                    if (linked)
                        foreach (var o in StudioGroups.Sharing(s, t.Id, l => l.Level))
                        {
                            o.GainDb = Math.Clamp(o.GainDb + t.GainDb - was, StudioTrack.MinDb, StudioTrack.MaxDb);
                            MirrorToMix(s, o);
                        }
                    return true;
                }
                case "track.pan" when t is not null:
                    t.Pan = Math.Clamp(Num(value), -1, 1);
                    MirrorToMix(s, t);
                    return true;
                case "track.name" when t is not null && value.Trim().Length > 0: t.Name = Trim(value, 40); return true;
                case "marker.name" when mk is not null && value.Trim().Length > 0: mk.Name = Trim(value, 40); return true;
                case "marker.kind" when mk is not null: mk.Kind = value.Trim(); return true;
                case "marker.move" when mk is not null:
                    mk.Frame = (long)Math.Max(0, Num(value) * (s.SampleRate > 0 ? s.SampleRate : 48000));
                    s.Markers.Sort((a, b) => a.Frame.CompareTo(b.Frame));
                    return true;
                case "marker.delete" when mk is not null: s.Markers.Remove(mk); return true;
                case "solo.clear":
                    foreach (var x in s.Tracks) x.Solo = false;
                    foreach (var f in s.Folders) f.Solo = false;
                    return true;
                case "mute.clear":
                    foreach (var x in s.Tracks) x.Mute = false;
                    foreach (var f in s.Folders) f.Mute = false;
                    return true;
                default: return false;
            }
        }, write ? "Write automation" : EditLabel(what), what is "track.gain" or "track.pan" ? (write ? "write:" : "") + what + ":" + id : null);
    }

    private static string EditLabel(string what) => what switch
    {
        "track.mute" => "Mute",
        "track.solo" => "Solo",
        "track.solo.only" => "Solo only this",
        "track.solosafe" => "Solo safe",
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
    public void StudioOp(string op, Func<string, string?> arg, PluginRef? plugin = null)
    {
        if (_tape.Recording) throw new InvalidOperationException("The desk is recording. Studio edits again when the recording stops.");
        if (_studio.IsRecording) throw new InvalidOperationException("Studio is recording takes. Stop first, then edit.");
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
        if (op.StartsWith("mix.", StringComparison.Ordinal))
        {
            StudioMixOp(op, arg, plugin);
            return;
        }
        if (op.StartsWith("auto.", StringComparison.Ordinal))
        {
            StudioAutoOp(op, arg);
            return;
        }
        if (op.StartsWith("take", StringComparison.Ordinal))
        {
            var track = arg("track") ?? "";
            var takeId = arg("take") ?? "";
            var r = _studio.Session?.SampleRate is > 0 and var tr ? tr : 48000;
            switch (op)
            {
                case "take.use":
                    var part = arg("from") is { Length: > 0 } && arg("to") is { Length: > 0 };
                    long from = part ? (long)Math.Round(Num(arg("from")!) * r) : long.MinValue, to = part ? (long)Math.Round(Num(arg("to")!) * r) : long.MaxValue;
                    _studio.Edit(s => StudioTakes.Use(s, track, takeId, from, to), part ? "Use part of take" : "Use take");
                    break;
                case "take.delete":
                    _studio.Edit(s => StudioTakes.Delete(s, track, takeId), "Delete take");
                    break;
                case "takes.open":
                    _studio.Edit(s =>
                    {
                        if (s.Track(track) is not { } t || t.Takes.Count == 0) return false;
                        t.TakesOpen = Bool(arg("value") ?? "");
                        return true;
                    }, Bool(arg("value") ?? "") ? "Show takes" : "Hide takes");
                    break;
                default:
                    throw new InvalidOperationException("Studio does not know the edit \"" + op + "\".");
            }
            return;
        }
        if (op.StartsWith("folder.", StringComparison.Ordinal) || op.StartsWith("link.", StringComparison.Ordinal))
        {
            StudioGroupOp(op, arg);
            return;
        }
        // Edits carry to the clips lined up on the tracks of the same link set, unless linked=0 (links off for now).
        var linked = arg("linked") != "0";
        var session = _studio.Session;
        HashSet<string> Linked(HashSet<string> ids) =>
            linked && session is not null && ids.Count > 0 ? StudioGroups.WithLinkedClips(session, ids, l => l.Edits) : ids;
        var picked = Ids(arg("clips"));
        // A clip moved onto another track goes on its own.
        var clips = op == "move" && arg("to") is { Length: > 0 } ? picked : Linked(picked);
        var tracks = Ids(arg("tracks"));
        if (linked && session is not null && tracks.Count > 0 && op is "split" or "delete.range")
            tracks = StudioGroups.WithLinkedTracks(session, tracks, l => l.Edits);
        string One() => arg("clip") ?? "";
        IEnumerable<string> Each() => Linked(One().Length > 0 ? [One()] : []);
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
            {
                var each = Each().ToList();
                _studio.Edit(s => each.Aggregate(false, (any, id) => StudioOps.TrimStart(s, id, F("at")) | any), "Trim");
                break;
            }
            case "trim.end":
            {
                var each = Each().ToList();
                _studio.Edit(s => each.Aggregate(false, (any, id) => StudioOps.TrimEnd(s, id, F("at")) | any), "Trim");
                break;
            }
            case "fades":
            {
                var each = Each().ToList();
                long? fin = arg("in") is { Length: > 0 } ? F("in") : null, fout = arg("out") is { Length: > 0 } ? F("out") : null;
                _studio.Edit(s => each.Aggregate(false, (any, id) => StudioOps.SetFades(s, id, fin, fout) | any), "Fade", "fade:" + arg("clip"));
                break;
            }
            case "gain":
                _studio.Edit(s => StudioOps.SetGain(s, clips, Num(arg("db") ?? "0")), "Clip level", "clipgain:" + arg("clips"));
                break;
            case "mute":
                _studio.Edit(s => StudioOps.SetMute(s, clips, Bool(arg("on") ?? "")), Bool(arg("on") ?? "") ? Many("Mute") : Many("Unmute"));
                break;
            case "crossfade":
            {
                var each = Each().ToList();
                _studio.Edit(s => each.Aggregate(false, (any, id) => StudioOps.Crossfade(s, id, F("length")) | any), "Crossfade");
                break;
            }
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
                byte[]? PeaksFor(StudioClip c)
                {
                    var tr = take?.Tracks.FirstOrDefault(t => t.Input == c.Source);
                    if (tr is null && c.File is not { Length: > 0 }) return null;
                    var wav = c.File is { Length: > 0 } f ? Path.Combine(dir, f) : Nexora.Audio.Record.Multitrack.TrackPath(dir, tr!);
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

    /// <summary>
    /// Track folders and link sets. folder.new (name, tracks), folder.set (folder, field, value), folder.add (folder,
    /// tracks), folder.out (tracks), folder.remove (folder); link.new (name, tracks), link.set (link, field, value),
    /// link.add (link, tracks), link.out (tracks), link.remove (link).
    /// </summary>
    private void StudioGroupOp(string op, Func<string, string?> arg)
    {
        var tracks = Ids(arg("tracks"));
        var folder = arg("folder") ?? "";
        var link = arg("link") ?? "";
        var field = arg("field") ?? "";
        var value = arg("value") ?? "";
        var done = op switch
        {
            "folder.new" => _studio.Edit(s => StudioGroups.NewFolder(s, arg("name") ?? "", tracks) is not null, "New folder"),
            "folder.set" => _studio.Edit(s => StudioGroups.SetFolder(s, folder, field, value), FolderLabel(field, value),
                field is "gain" or "name" ? "folder:" + field + ":" + folder : null),
            "folder.add" => _studio.Edit(s => StudioGroups.IntoFolder(s, folder, tracks), "Into folder"),
            "folder.out" => _studio.Edit(s => StudioGroups.OutOfFolder(s, tracks), "Out of folder"),
            "folder.remove" => _studio.Edit(s => StudioGroups.RemoveFolder(s, folder), "Remove folder"),
            "link.new" => _studio.Edit(s => StudioGroups.NewLink(s, arg("name") ?? "", tracks) is not null, "New link set"),
            "link.set" => _studio.Edit(s => StudioGroups.SetLink(s, link, field, value), "Link set", field == "name" ? "link:name:" + link : null),
            "link.add" => _studio.Edit(s => StudioGroups.JoinLink(s, link, tracks), "Into link set"),
            "link.out" => _studio.Edit(s => StudioGroups.LeaveLinks(s, tracks), "Out of link set"),
            "link.remove" => _studio.Edit(s => StudioGroups.RemoveLink(s, link), "Remove link set"),
            _ => throw new InvalidOperationException("Studio does not know the edit \"" + op + "\"."),
        };
        if (!done && op is "folder.new") throw new InvalidOperationException("Pick the tracks to put in the folder first.");
        if (!done && op is "link.new") throw new InvalidOperationException("Pick two or more tracks to link.");
    }

    private static string FolderLabel(string field, string value) => field switch
    {
        "open" => Bool(value) ? "Open folder" : "Close folder",
        "mute" => "Folder mute",
        "solo" => "Folder solo",
        "gain" => "Folder level",
        "name" => "Rename folder",
        _ => "Folder",
    };

    /// <summary>
    /// Records takes in Studio onto the given tracks (comma-separated ids): from "from" seconds, or a run-up before the
    /// picked stretch when "punch" or "loop" is set (with "in" and "out" in seconds).
    /// </summary>
    public void StudioRecord(Func<string, string?> arg)
    {
        var s = _studio.Session ?? throw new InvalidOperationException("Open a recording in Studio first.");
        var rate = s.SampleRate > 0 ? s.SampleRate : _rate > 0 ? _rate : 48000;
        var ids = Ids(arg("tracks"));
        var inputs = s.Tracks.Where(t => ids.Contains(t.Id) && t.Input > 0).Select(t => t.Input).ToList();
        long F(string name) => (long)Math.Round(Num(arg(name) ?? "0") * rate);
        var hasStretch = arg("in") is { Length: > 0 } && arg("out") is { Length: > 0 };
        var loop = hasStretch && Bool(arg("loop") ?? "");
        var punch = hasStretch && !loop && Bool(arg("punch") ?? "");
        MixState m;
        lock (_gate) m = _mix;
        string Name(int n) => n - 1 < m.Channels.Count && m.Channels[n - 1].Name.Length > 0 ? m.Channels[n - 1].Name
            : s.Tracks.FirstOrDefault(t => t.Input == n)?.Name ?? $"Ch {n}";
        _studio.Record(inputs, F("from"), Name, _tape.Settings.Format,
            punch ? F("in") : -1, punch ? F("out") : -1, loop ? F("in") : -1, loop ? F("out") : -1);
    }

    /// <summary>
    /// Volume and pan automation. auto.set (track or folder, lane volume|pan, points "seconds:value,…"), auto.on
    /// (track or folder, lane, value), auto.clear (track or folder, lane).
    /// </summary>
    private void StudioAutoOp(string op, Func<string, string?> arg)
    {
        var id = arg("track") ?? arg("folder") ?? "";
        var pan = arg("lane") == "pan";
        var rate = _studio.Session?.SampleRate is > 0 and var r ? r : 48000;
        List<AutoPoint>? Lane(StudioSession s) =>
            s.Track(id) is { } t ? (pan ? t.PanAuto : t.Volume) : !pan && s.Folder(id) is { } f ? f.Volume : null;
        var name = pan ? "Pan lane" : "Volume lane";
        switch (op)
        {
            case "auto.set":
            {
                var points = StudioAuto.Parse(arg("points"), rate, pan ? -1 : StudioTrack.MinDb, pan ? 1 : StudioTrack.MaxDb);
                _studio.Edit(s =>
                {
                    if (Lane(s) is not { } lane) return false;
                    lane.Clear();
                    lane.AddRange(points);
                    return true;
                }, name, "auto:" + id + (pan ? ":pan" : ":vol"));
                break;
            }
            case "auto.clear":
                _studio.Edit(s =>
                {
                    if (Lane(s) is not { Count: > 0 } lane) return false;
                    lane.Clear();
                    return true;
                }, "Clear " + name.ToLowerInvariant());
                break;
            case "auto.on":
            {
                var on = Bool(arg("value") ?? "");
                _studio.Edit(s =>
                {
                    if (s.Track(id) is { } t)
                    {
                        if (pan) t.PanOn = on;
                        else t.VolumeOn = on;
                        return true;
                    }
                    if (!pan && s.Folder(id) is { } f)
                    {
                        f.VolumeOn = on;
                        return true;
                    }
                    return false;
                }, on ? name + " on" : name + " off");
                break;
            }
            default:
                throw new InvalidOperationException("Studio does not know the edit \"" + op + "\".");
        }
    }

    // Where each lane's write pass has got to (track id + lane), so riding a fader replaces what it passes over.
    private readonly Dictionary<string, long> _autoWritten = [];

    /// <summary>
    /// Riding a track's level or pan while Studio plays, with writing on: the move goes into the lane at the play
    /// position instead of the track's level or pan.
    /// </summary>
    private bool WriteAuto(StudioSession s, StudioTrack t, bool pan, double value)
    {
        var st = _studio.Status;
        if (st.State != StudioState.Playing || st.Recording) return false;
        var rate = s.SampleRate > 0 ? s.SampleRate : 48000;
        var now = (long)Math.Round(st.Position * rate);
        var key = t.Id + (pan ? ":pan" : ":vol");
        lock (_autoWritten)
        {
            var since = _autoWritten.TryGetValue(key, out var w) && w <= now && now - w < rate * 2 ? w : -1;
            var lane = pan ? t.PanAuto : t.Volume;
            // The first move of a pass also keeps the value just before it, so the lane does not ramp from far back.
            if (since < 0 && lane.Count > 0 && now > 0)
                StudioAuto.Write(lane, -1, Math.Max(0, now - 1), StudioAuto.At(lane, now, pan ? t.Pan : t.GainDb));
            StudioAuto.Write(lane, since, now, value);
            if (pan) t.PanOn = true;
            else t.VolumeOn = true;
            _autoWritten[key] = now;
        }
        return true;
    }

    /// <summary>
    /// Bounces the open session: what (mix, tracks, folders, markers, aligned), from and to in seconds (empty for the
    /// whole session), format (pcm24, float32, or mp3-128/192/256/320), target (LUFS, empty to leave it as mixed), folder (empty for a new
    /// folder under Bounces beside the recordings).
    /// </summary>
    public void StudioBounce(Func<string, string?> arg)
    {
        if (_tape.Recording) throw new InvalidOperationException("The desk is recording. Bounce when the recording stops.");
        var s = _studio.Session ?? throw new InvalidOperationException("Open a recording in Studio first.");
        var rate = s.SampleRate > 0 ? s.SampleRate : 48000;
        var what = arg("what") switch
        {
            "tracks" => BounceWhat.TrackStems,
            "folders" => BounceWhat.FolderStems,
            "markers" => BounceWhat.Markers,
            "aligned" => BounceWhat.Aligned,
            _ => BounceWhat.Mix,
        };
        var whole = arg("from") is not { Length: > 0 } || arg("to") is not { Length: > 0 };
        var from = whole ? 0 : (long)Math.Round(Math.Max(0, Num(arg("from")!)) * rate);
        var to = whole ? s.Length : Math.Min(s.Length, (long)Math.Round(Num(arg("to")!) * rate));
        double? target = arg("target") is { Length: > 0 } t ? Math.Clamp(Num(t), -40, -5) : null;
        var folder = arg("folder") is { Length: > 0 } f ? f
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_tape.Folder).TrimEnd(Path.DirectorySeparatorChar)) ?? _dir, "Bounces",
                Nexora.Audio.Record.Multitrack.SafeName($"{(s.Name.Length > 0 ? s.Name : "Studio")} {DateTime.Now:yyyy-MM-dd HH.mm.ss}"));
        var f0 = arg("format") ?? "";
        var format = f0 == "float32" ? Nexora.Audio.Record.RecordFormat.Float32 : Nexora.Audio.Record.RecordFormat.Pcm24;
        // MP3 as "mp3-192" (kbit/s); aligned files for another program stay WAV.
        var kbps = f0.StartsWith("mp3", StringComparison.Ordinal)
            ? int.TryParse(f0.AsSpan(Math.Min(f0.Length, 4)), out var k) && Nexora.Audio.Record.Mp3Writer.BitRates.Contains(k) ? k : 192
            : 0;
        if (kbps > 0 && what != BounceWhat.Aligned && !Nexora.Audio.Record.Mp3Writer.Available)
            throw new InvalidOperationException("The MP3 encoder (libmp3lame) is missing. Reinstall NEX-Audio, or bounce to WAV.");
        _studio.Bounce(new BounceOptions(what, from, to, format, target, folder, kbps));
    }

    /// <summary>With Studio's own mix, a track's level and pan are its mix channel's fader and pan.</summary>
    private static void MirrorToMix(StudioSession s, StudioTrack t)
    {
        if (StudioMix.Read(s) is not { } m) return;
        StudioMix.TrackToMix(t, m);
        StudioMix.Write(s, m);
    }

    /// <summary>
    /// Studio's own mix. <paramref name="op"/>: mix.start (from "snapshot", the desk as it was when recording began,
    /// or "desk", the desk now), mix.off (back to the plain mix), mix.set (a path and a JSON value, as the desk's own
    /// settings), mix.rack.add (strip, type, style), mix.rack.remove (strip, item).
    /// </summary>
    private void StudioMixOp(string op, Func<string, string?> arg, PluginRef? plugin)
    {
        switch (op)
        {
            case "mix.start":
            {
                var st = _studio.Status;
                var dir = st.Dir ?? throw new InvalidOperationException("Open a recording in Studio first.");
                var take = st.TakeId is { } id ? _tape.Find(id)?.Take : null;
                var fromDesk = arg("from") == "desk";
                var m = fromDesk ? Mix : StudioMix.Snapshot(dir)
                    ?? throw new InvalidOperationException("This recording has no saved desk settings (it was brought in, or made before Studio). Start from the desk as it is now instead.");
                StudioMix.Prepare(m, take?.Tap ?? Nexora.Audio.Record.RecordTap.Input);
                _studio.Edit(s =>
                {
                    StudioMix.Write(s, m);
                    StudioMix.TracksFromMix(s, m);
                    return true;
                }, fromDesk ? "Start from the desk now" : "Start from the desk");
                break;
            }
            case "mix.off":
                _studio.Edit(s =>
                {
                    if (s.Mix is null) return false;
                    s.Mix = null;
                    return true;
                }, "Plain mix");
                break;
            case "mix.set":
            {
                var path = arg("path") ?? "";
                var raw = arg("value") ?? "null";
                object? value;
                try { value = System.Text.Json.Nodes.JsonNode.Parse(raw); }
                catch (System.Text.Json.JsonException) { value = raw; }
                _studio.Edit(s =>
                {
                    if (StudioMix.Read(s) is not { } m || !MixParams.Apply(m, path, value)) return false;
                    StudioMix.Write(s, m);
                    // A channel fader or pan moved on Studio's mixer: the track shows it.
                    StudioMix.TracksFromMix(s, m);
                    return true;
                }, "Studio mix", "mix:" + path);
                break;
            }
            case "mix.rack.add":
            {
                var type = arg("type") ?? "";
                RackItem item;
                if (type == "plugin")
                    item = new RackItem { Type = "plugin", Plugin = plugin ?? throw new InvalidOperationException("Pick a plugin.") };
                else if (Effects.Get(type) is null) throw new InvalidOperationException("That effect is not known.");
                else item = Effects.Default(type, arg("style"));
                string? why = null;
                _studio.Edit(s =>
                {
                    if (StudioMix.Read(s) is not { } m) return false;
                    if (m.Find(arg("strip") ?? "") is { } st && Effects.WhyNot(m, st, item.Type) is { } w)
                    {
                        why = w;
                        return false;
                    }
                    if (!MixParams.AddRackItem(m, arg("strip") ?? "", item)) return false;
                    StudioMix.Write(s, m);
                    return true;
                }, "Add effect");
                if (why is not null) throw new InvalidOperationException(why);
                break;
            }
            case "mix.rack.remove":
                _studio.Edit(s =>
                {
                    if (StudioMix.Read(s) is not { } m || !MixParams.RemoveRackItem(m, arg("strip") ?? "", arg("item") ?? "")) return false;
                    StudioMix.Write(s, m);
                    return true;
                }, "Remove effect");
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
