namespace Nexora.Audio.Studio;

/// <summary>
/// Track folders, link sets and the solo rules, as plain changes to a <see cref="StudioSession"/> (the desk wraps each
/// in one undo step).
/// </summary>
public static class StudioGroups
{
    /// <summary>How close two clips' edges must be to count as lined up (10 ms).</summary>
    public static long Tolerance(StudioSession s) => (long)(StudioOps.Rate(s) * 0.01);

    // ---- Hearing ----------------------------------------------------------------------------------

    /// <summary>Is anything soloed (a track or a folder)?</summary>
    public static bool AnySolo(StudioSession s)
    {
        foreach (var t in s.Tracks)
            if (t.Solo) return true;
        foreach (var f in s.Folders)
            if (f.Solo) return true;
        return false;
    }

    /// <summary>
    /// Is the track heard? Not if it or its folder is muted. When anything is soloed, only soloed tracks, tracks in a
    /// soloed folder, and solo-safe tracks are heard.
    /// </summary>
    public static bool Heard(StudioSession s, StudioTrack t, bool anySolo)
    {
        var f = s.Folder(t.Folder);
        if (t.Mute || f is { Mute: true }) return false;
        return !anySolo || t.Solo || t.SoloSafe || f is { Solo: true };
    }

    /// <summary>The track's level with its folder's added, in dB.</summary>
    public static double GainDb(StudioSession s, StudioTrack t) =>
        s.Folder(t.Folder) is { } f ? Math.Max(StudioTrack.MinDb, t.GainDb + f.GainDb) : t.GainDb;

    /// <summary>The folder's own level (0 dB when the track is in none), for a track whose level the mixer sets.</summary>
    public static double FolderDb(StudioSession s, StudioTrack t) => s.Folder(t.Folder)?.GainDb ?? 0;

    // ---- Link sets --------------------------------------------------------------------------------

    public static StudioLink? LinkOf(StudioSession s, string trackId) => s.Links.FirstOrDefault(l => l.Tracks.Contains(trackId));

    /// <summary>The other tracks that share <paramref name="what"/> with the track (none when its set is off).</summary>
    public static List<StudioTrack> Sharing(StudioSession s, string trackId, Func<StudioLink, bool> what)
    {
        if (LinkOf(s, trackId) is not { On: true } l || !what(l)) return [];
        return l.Tracks.Where(id => id != trackId).Select(s.Track).OfType<StudioTrack>().ToList();
    }

    /// <summary>The tracks given, with every track that shares <paramref name="what"/> with them.</summary>
    public static HashSet<string> WithLinkedTracks(StudioSession s, IEnumerable<string> trackIds, Func<StudioLink, bool> what)
    {
        var set = trackIds.ToHashSet();
        foreach (var id in set.ToList())
            foreach (var t in Sharing(s, id, what))
                set.Add(t.Id);
        return set;
    }

    /// <summary>
    /// The clips given, with the clips lined up with them (same start and end, within <see cref="Tolerance"/>) on
    /// the tracks that share <paramref name="what"/>.
    /// </summary>
    public static HashSet<string> WithLinkedClips(StudioSession s, IEnumerable<string> clipIds, Func<StudioLink, bool> what)
    {
        var set = clipIds.ToHashSet();
        var tol = Tolerance(s);
        foreach (var id in set.ToList())
        {
            if (StudioOps.Clip(s, id, out var track) is not { } c || track is null) continue;
            foreach (var other in Sharing(s, track.Id, what))
                foreach (var o in other.Clips)
                    if (Math.Abs(o.Start - c.Start) <= tol && Math.Abs(o.End - c.End) <= tol) set.Add(o.Id);
        }
        return set;
    }

    /// <summary>A new link set of the given tracks (each leaves any set it was in). Returns its id, or null.</summary>
    public static string? NewLink(StudioSession s, string name, IReadOnlyCollection<string> trackIds)
    {
        var ids = s.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.Id).ToList();
        if (ids.Count < 2) return null;
        foreach (var l in s.Links) l.Tracks.RemoveAll(ids.Contains);
        s.Links.RemoveAll(l => l.Tracks.Count < 2);
        var link = new StudioLink
        {
            Id = NewId("l", s.Links.Select(l => l.Id)),
            Name = Name(name, $"Link set {s.Links.Count + 1}"),
            Colour = LinkColours[s.Links.Count % LinkColours.Length],
            Tracks = ids,
        };
        s.Links.Add(link);
        return link.Id;
    }

    /// <summary>Takes tracks out of their link sets (a set left with one track goes).</summary>
    public static bool LeaveLinks(StudioSession s, IReadOnlyCollection<string> trackIds)
    {
        var changed = false;
        foreach (var l in s.Links) changed |= l.Tracks.RemoveAll(trackIds.Contains) > 0;
        changed |= s.Links.RemoveAll(l => l.Tracks.Count < 2) > 0;
        return changed;
    }

    /// <summary>Adds tracks to a link set (they leave any other).</summary>
    public static bool JoinLink(StudioSession s, string linkId, IReadOnlyCollection<string> trackIds)
    {
        if (s.Link(linkId) is not { } link) return false;
        var ids = s.Tracks.Where(t => trackIds.Contains(t.Id) && !link.Tracks.Contains(t.Id)).Select(t => t.Id).ToList();
        if (ids.Count == 0) return false;
        foreach (var l in s.Links.Where(l => l != link)) l.Tracks.RemoveAll(ids.Contains);
        s.Links.RemoveAll(l => l != link && l.Tracks.Count < 2);
        link.Tracks.AddRange(ids);
        link.Tracks.Sort((a, b) => s.Tracks.FindIndex(t => t.Id == a).CompareTo(s.Tracks.FindIndex(t => t.Id == b)));
        return true;
    }

    public static bool RemoveLink(StudioSession s, string linkId) => s.Links.RemoveAll(l => l.Id == linkId) > 0;

    /// <summary>Sets one thing on a link set: name, on, level, mute, solo, edits, picking.</summary>
    public static bool SetLink(StudioSession s, string linkId, string field, string value)
    {
        if (s.Link(linkId) is not { } l) return false;
        var on = value is "1" or "true" or "True";
        switch (field)
        {
            case "name" when value.Trim().Length > 0: l.Name = Name(value, l.Name); return true;
            case "on": l.On = on; return true;
            case "level": l.Level = on; return true;
            case "mute": l.Mute = on; return true;
            case "solo": l.Solo = on; return true;
            case "edits": l.Edits = on; return true;
            case "picking": l.Picking = on; return true;
            default: return false;
        }
    }

    // ---- Folders ----------------------------------------------------------------------------------

    /// <summary>A new folder holding the given tracks (out of any folder they were in). Returns its id, or null.</summary>
    public static string? NewFolder(StudioSession s, string name, IReadOnlyCollection<string> trackIds)
    {
        var tracks = s.Tracks.Where(t => trackIds.Contains(t.Id)).ToList();
        if (tracks.Count == 0) return null;
        var f = new StudioFolder
        {
            Id = NewId("f", s.Folders.Select(x => x.Id)),
            Name = Name(name, $"Folder {s.Folders.Count + 1}"),
            Colour = tracks[0].Colour,
        };
        s.Folders.Add(f);
        foreach (var t in tracks) t.Folder = f.Id;
        DropEmptyFolders(s);
        KeepFoldersTogether(s);
        return f.Id;
    }

    /// <summary>Puts tracks into a folder.</summary>
    public static bool IntoFolder(StudioSession s, string folderId, IReadOnlyCollection<string> trackIds)
    {
        if (s.Folder(folderId) is null) return false;
        var moved = false;
        foreach (var t in s.Tracks.Where(t => trackIds.Contains(t.Id) && t.Folder != folderId))
        {
            t.Folder = folderId;
            moved = true;
        }
        if (!moved) return false;
        DropEmptyFolders(s);
        KeepFoldersTogether(s);
        return true;
    }

    /// <summary>Takes tracks out of their folders (a folder left empty goes).</summary>
    public static bool OutOfFolder(StudioSession s, IReadOnlyCollection<string> trackIds)
    {
        var moved = false;
        foreach (var t in s.Tracks.Where(t => trackIds.Contains(t.Id) && t.Folder is not null))
        {
            t.Folder = null;
            moved = true;
        }
        DropEmptyFolders(s);
        return moved;
    }

    /// <summary>Removes a folder; its tracks stay, loose.</summary>
    public static bool RemoveFolder(StudioSession s, string folderId)
    {
        if (s.Folder(folderId) is not { } f) return false;
        foreach (var t in s.Tracks.Where(t => t.Folder == f.Id)) t.Folder = null;
        s.Folders.Remove(f);
        return true;
    }

    /// <summary>Sets one thing on a folder: name, open, mute, solo, gain (dB), colour.</summary>
    public static bool SetFolder(StudioSession s, string folderId, string field, string value)
    {
        if (s.Folder(folderId) is not { } f) return false;
        var on = value is "1" or "true" or "True";
        switch (field)
        {
            case "name" when value.Trim().Length > 0: f.Name = Name(value, f.Name); return true;
            case "open": f.Open = on; return true;
            case "mute": f.Mute = on; return true;
            case "solo": f.Solo = on; return true;
            case "colour": f.Colour = value.Trim(); return true;
            case "gain":
                if (!double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var db) || !double.IsFinite(db)) return false;
                f.GainDb = Math.Clamp(db, StudioTrack.MinDb, StudioTrack.MaxDb);
                return true;
            default: return false;
        }
    }

    /// <summary>Puts each folder's tracks next to each other, where its first track is.</summary>
    public static void KeepFoldersTogether(StudioSession s)
    {
        var list = new List<StudioTrack>(s.Tracks.Count);
        var placed = new HashSet<string>();
        foreach (var t in s.Tracks)
        {
            if (t.Folder is not { Length: > 0 } f)
            {
                list.Add(t);
                continue;
            }
            if (!placed.Add(f)) continue;
            list.AddRange(s.Tracks.Where(x => x.Folder == f));
        }
        s.Tracks = list;
    }

    private static void DropEmptyFolders(StudioSession s) => s.Folders.RemoveAll(f => s.Tracks.All(t => t.Folder != f.Id));

    // ---- Solo -------------------------------------------------------------------------------------

    /// <summary>Solos only this track (and the tracks that share its solo): every other solo goes off.</summary>
    public static bool SoloOnly(StudioSession s, string trackId, bool linked)
    {
        if (s.Track(trackId) is null) return false;
        var keep = linked ? WithLinkedTracks(s, [trackId], l => l.Solo) : [trackId];
        foreach (var t in s.Tracks) t.Solo = keep.Contains(t.Id);
        foreach (var f in s.Folders) f.Solo = false;
        return true;
    }

    // ---- Bits -------------------------------------------------------------------------------------

    private static readonly string[] LinkColours = ["#4FD1C5", "#F472B6", "#F2D06B", "#6CB4F5", "#9BD66B", "#A78BFA"];

    private static string Name(string v, string fallback)
    {
        var t = (v ?? "").Trim();
        if (t.Length == 0) return fallback;
        return t.Length > 40 ? t[..40] : t;
    }

    private static string NewId(string prefix, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet();
        for (var n = set.Count + 1; ; n++)
            if (!set.Contains(prefix + n)) return prefix + n;
    }
}
