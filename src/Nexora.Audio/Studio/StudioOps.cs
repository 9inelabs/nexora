namespace Nexora.Audio.Studio;

/// <summary>
/// Studio's edits on a session: cut, trim, move, fades, crossfades, clip level, delete (with or without closing the
/// gap) and strip silence. None of them touch the recorded files: a clip only says which part of a file plays where,
/// so every edit can be undone and the recording is always there to go back to.
/// Each returns false when nothing changed (so no undo step is kept).
/// </summary>
public static class StudioOps
{
    /// <summary>The shortest a clip can be trimmed to, in frames (about 10 ms at 48 kHz).</summary>
    public const long MinLength = 480;

    /// <summary>A short fade put on a new edge (after a delete or strip silence), so the cut never clicks: 5 ms.</summary>
    public static long EdgeFade(StudioSession s) => (long)(Rate(s) * 0.005);

    public static double Rate(StudioSession s) => s.SampleRate > 0 ? s.SampleRate : 48000;

    /// <summary>How long the recorded files are, in frames: no clip can be stretched past them.</summary>
    public static long SourceEnd(StudioSession s) => s.SourceFrames > 0
        ? s.SourceFrames
        : s.Tracks.SelectMany(t => t.Clips).Select(c => c.Offset + c.Length).DefaultIfEmpty(0).Max();

    public static StudioClip? Clip(StudioSession s, string id, out StudioTrack? track)
    {
        foreach (var t in s.Tracks)
            foreach (var c in t.Clips)
                if (c.Id == id)
                {
                    track = t;
                    return c;
                }
        track = null;
        return null;
    }

    /// <summary>How far into its file a clip can reach, in frames.</summary>
    public static long SourceEnd(StudioSession s, StudioClip c) => c.File is { Length: > 0 } && c.FileFrames > 0 ? c.FileFrames : SourceEnd(s);

    public static string NewClipId(StudioSession s)
    {
        var taken = s.Tracks.SelectMany(t => t.Clips.Concat(t.Takes.SelectMany(k => k.Clips))).Select(c => c.Id).ToHashSet();
        for (var n = taken.Count + 1; ; n++)
            if (!taken.Contains("c" + n)) return "c" + n;
    }

    // ---- Cut ------------------------------------------------------------------------------------

    /// <summary>
    /// Cuts clips in two at a frame. With clip ids, those clips; else with track ids, every clip on those tracks that
    /// crosses the frame; else every clip on every track that crosses it.
    /// </summary>
    public static bool Split(StudioSession s, long at, IReadOnlyCollection<string>? clipIds = null, IReadOnlyCollection<string>? trackIds = null)
    {
        var any = false;
        foreach (var t in s.Tracks)
        {
            if (clipIds is not { Count: > 0 } && trackIds is { Count: > 0 } && !trackIds.Contains(t.Id)) continue;
            for (var i = t.Clips.Count - 1; i >= 0; i--)
            {
                var c = t.Clips[i];
                if (clipIds is { Count: > 0 } && !clipIds.Contains(c.Id)) continue;
                if (at <= c.Start || at >= c.End) continue;
                var right = SplitAt(s, c, at);
                t.Clips.Insert(i + 1, right);
                any = true;
            }
        }
        return any;
    }

    /// <summary>Cuts one clip at a frame inside it; the clip keeps the left part and the new clip (returned) is the right.</summary>
    private static StudioClip SplitAt(StudioSession s, StudioClip c, long at)
    {
        var leftLen = at - c.Start;
        var right = new StudioClip
        {
            Id = NewClipId(s),
            Name = c.Name,
            Source = c.Source,
            File = c.File,
            FileFrames = c.FileFrames,
            Start = at,
            Offset = c.Offset + leftLen,
            Length = c.Length - leftLen,
            GainDb = c.GainDb,
            Mute = c.Mute,
            FadeOut = Math.Min(c.FadeOut, c.Length - leftLen),
        };
        c.Length = leftLen;
        c.FadeOut = 0;
        c.FadeIn = Math.Min(c.FadeIn, c.Length);
        return right;
    }

    // ---- Move -----------------------------------------------------------------------------------

    /// <summary>
    /// Moves clips later (positive) or earlier by a number of frames, and onto another track if one is named (all
    /// the clips go to it). Moved clips cover what they land on: the parts underneath are cut away.
    /// </summary>
    public static bool Move(StudioSession s, IReadOnlyCollection<string> clipIds, long delta, string? toTrack = null)
    {
        var moving = s.Tracks.SelectMany(t => t.Clips.Where(c => clipIds.Contains(c.Id)).Select(c => (Track: t, Clip: c))).ToList();
        if (moving.Count == 0) return false;
        var target = toTrack is { Length: > 0 } ? s.Track(toTrack) : null;
        // Nothing goes before the start.
        var earliest = moving.Min(m => m.Clip.Start);
        delta = Math.Max(delta, -earliest);
        if (delta == 0 && (target is null || moving.All(m => m.Track == target))) return false;
        // A track's volume and pan points under a clip move with it (not when it goes to another track).
        foreach (var (t, c) in moving)
            if (target is null || target == t) StudioAuto.Shift(t, c.Start, c.End, delta);
        foreach (var (t, c) in moving)
        {
            c.Start += delta;
            if (target is not null && t != target)
            {
                t.Clips.Remove(c);
                target.Clips.Add(c);
            }
        }
        foreach (var t in s.Tracks)
        {
            var moved = t.Clips.Where(c => clipIds.Contains(c.Id)).ToList();
            foreach (var c in moved) Cover(s, t, c, clipIds);
            Sort(t);
        }
        return true;
    }

    /// <summary>Cuts away the parts of other clips on the track that lie under <paramref name="top"/>.</summary>
    internal static void Cover(StudioSession s, StudioTrack t, StudioClip top, IReadOnlyCollection<string> keep)
    {
        for (var i = t.Clips.Count - 1; i >= 0; i--)
        {
            var c = t.Clips[i];
            if (c == top || keep.Contains(c.Id) || c.End <= top.Start || c.Start >= top.End) continue;
            if (c.Start >= top.Start && c.End <= top.End)
            {
                t.Clips.RemoveAt(i);
                continue;
            }
            if (c.Start < top.Start && c.End > top.End)
            {
                // The moved clip lands in the middle: keep both ends.
                var right = SplitAt(s, c, top.End);
                c.Length = top.Start - c.Start;
                c.FadeOut = 0;
                t.Clips.Add(right);
                continue;
            }
            if (c.Start < top.Start) TrimEndTo(s, c, top.Start);
            else TrimStartTo(s, c, top.End);
        }
    }

    // ---- Trim -----------------------------------------------------------------------------------

    /// <summary>Moves a clip's start edge to a timeline frame (the sound stays where it was; only the edge moves).</summary>
    public static bool TrimStart(StudioSession s, string clipId, long newStart)
    {
        if (Clip(s, clipId, out var t) is not { } c) return false;
        var before = (c.Start, c.Length);
        TrimStartTo(s, c, newStart);
        if (before == (c.Start, c.Length)) return false;
        Cover(s, t!, c, [c.Id]);
        Sort(t!);
        return true;
    }

    /// <summary>Moves a clip's end edge to a timeline frame.</summary>
    public static bool TrimEnd(StudioSession s, string clipId, long newEnd)
    {
        if (Clip(s, clipId, out var t) is not { } c) return false;
        var before = c.Length;
        TrimEndTo(s, c, newEnd);
        if (before == c.Length) return false;
        Cover(s, t!, c, [c.Id]);
        Sort(t!);
        return true;
    }

    private static void TrimStartTo(StudioSession s, StudioClip c, long newStart)
    {
        // As far back as the file goes, and no closer to the end than the shortest clip.
        newStart = Math.Clamp(newStart, Math.Max(0, c.Start - c.Offset), c.End - MinLength);
        var d = newStart - c.Start;
        c.Start = newStart;
        c.Offset += d;
        c.Length -= d;
        c.FadeIn = Math.Clamp(c.FadeIn - Math.Max(0, d), 0, c.Length);
        c.FadeOut = Math.Min(c.FadeOut, c.Length - c.FadeIn);
    }

    private static void TrimEndTo(StudioSession s, StudioClip c, long newEnd)
    {
        var max = c.Start + (SourceEnd(s, c) - c.Offset);
        newEnd = Math.Clamp(newEnd, c.Start + MinLength, Math.Max(c.Start + MinLength, max));
        var d = newEnd - c.End;
        c.Length += d;
        c.FadeOut = Math.Clamp(c.FadeOut + Math.Min(0, d), 0, c.Length);
        c.FadeIn = Math.Min(c.FadeIn, c.Length - c.FadeOut);
    }

    // ---- Fades and level ------------------------------------------------------------------------

    /// <summary>Sets a clip's fade in and/or out, in frames (null leaves one as it is).</summary>
    public static bool SetFades(StudioSession s, string clipId, long? fadeIn, long? fadeOut)
    {
        if (Clip(s, clipId, out _) is not { } c) return false;
        var before = (c.FadeIn, c.FadeOut);
        if (fadeIn is { } fi) c.FadeIn = Math.Clamp(fi, 0, c.Length);
        if (fadeOut is { } fo) c.FadeOut = Math.Clamp(fo, 0, c.Length - c.FadeIn);
        if (fadeIn is not null) c.FadeOut = Math.Min(c.FadeOut, c.Length - c.FadeIn);
        return before != (c.FadeIn, c.FadeOut);
    }

    public static bool SetGain(StudioSession s, IReadOnlyCollection<string> clipIds, double db)
    {
        db = Math.Clamp(double.IsFinite(db) ? db : 0, StudioTrack.MinDb, StudioTrack.MaxDb);
        var any = false;
        foreach (var c in s.Tracks.SelectMany(t => t.Clips).Where(c => clipIds.Contains(c.Id) && c.GainDb != db))
        {
            c.GainDb = db;
            any = true;
        }
        return any;
    }

    public static bool SetMute(StudioSession s, IReadOnlyCollection<string> clipIds, bool mute)
    {
        var any = false;
        foreach (var c in s.Tracks.SelectMany(t => t.Clips).Where(c => clipIds.Contains(c.Id) && c.Mute != mute))
        {
            c.Mute = mute;
            any = true;
        }
        return any;
    }

    // ---- Crossfade ------------------------------------------------------------------------------

    /// <summary>
    /// Blends the cut between a clip and the next one on its track over <paramref name="length"/> frames: each clip
    /// is stretched half the length into the other (as far as the recording allows) and faded across.
    /// </summary>
    public static bool Crossfade(StudioSession s, string clipId, long length)
    {
        if (Clip(s, clipId, out var t) is not { } a) return false;
        Sort(t!);
        var i = t!.Clips.IndexOf(a);
        if (i < 0 || i + 1 >= t.Clips.Count) return false;
        var b = t.Clips[i + 1];
        // Only where the two meet (or already overlap) — not across a gap.
        if (b.Start > a.End + MinLength) return false;
        length = Math.Max(0, length);
        if (length == 0)
        {
            var had = a.FadeOut > 0 || b.FadeIn > 0;
            var mid = Math.Max(b.Start, Math.Min(a.End, b.Start + (a.End - b.Start) / 2));
            if (a.End > mid) TrimEndTo(s, a, mid);
            if (b.Start < mid) TrimStartTo(s, b, mid);
            a.FadeOut = 0;
            b.FadeIn = 0;
            return had;
        }
        var centre = a.End <= b.Start ? (a.End + b.Start) / 2 : (b.Start + a.End) / 2;
        var half = length / 2;
        // Each side only reaches as far as its file has sound.
        var aMax = a.Start + (SourceEnd(s, a) - a.Offset);
        var bMin = b.Start - b.Offset;
        half = Math.Min(half, Math.Min(aMax - centre, centre - bMin));
        half = Math.Min(half, Math.Min(centre - a.Start - MinLength, b.End - centre - MinLength));
        if (half <= 0) return false;
        TrimEndTo(s, a, centre + half);
        TrimStartTo(s, b, centre - half);
        var overlap = a.End - b.Start;
        a.FadeOut = Math.Min(overlap, a.Length);
        a.FadeIn = Math.Min(a.FadeIn, a.Length - a.FadeOut);
        b.FadeIn = Math.Min(overlap, b.Length);
        b.FadeOut = Math.Min(b.FadeOut, b.Length - b.FadeIn);
        return true;
    }

    // ---- Delete ---------------------------------------------------------------------------------

    public static bool Delete(StudioSession s, IReadOnlyCollection<string> clipIds)
    {
        var any = false;
        foreach (var t in s.Tracks) any |= t.Clips.RemoveAll(c => clipIds.Contains(c.Id)) > 0;
        return any;
    }

    /// <summary>
    /// Takes out a stretch of time [from, to) on some tracks (all when none are named). With
    /// <paramref name="closeGap"/>, everything after it on those tracks moves up to close the gap (and, when it is
    /// every track, the markers after it move too), the way the quiet between two songs is cut out.
    /// </summary>
    public static bool DeleteRange(StudioSession s, long from, long to, IReadOnlyCollection<string>? trackIds, bool closeGap)
    {
        if (to <= from) return false;
        var all = trackIds is not { Count: > 0 };
        var any = false;
        var fade = EdgeFade(s);
        var gap = to - from;
        foreach (var t in s.Tracks)
        {
            if (!all && !trackIds!.Contains(t.Id)) continue;
            Split(s, from, trackIds: [t.Id]);
            Split(s, to, trackIds: [t.Id]);
            var removed = t.Clips.RemoveAll(c => c.Start >= from && c.End <= to);
            any |= removed > 0;
            foreach (var c in t.Clips)
            {
                // Soften the new edges either side of the hole.
                if (c.End == from && removed > 0) c.FadeOut = Math.Max(c.FadeOut, Math.Min(fade, c.Length - c.FadeIn));
                if (c.Start == to && removed > 0) c.FadeIn = Math.Max(c.FadeIn, Math.Min(fade, c.Length - c.FadeOut));
            }
            if (closeGap)
            {
                foreach (var c in t.Clips.Where(c => c.Start >= to))
                {
                    c.Start -= gap;
                    any = true;
                }
                // The takes' clips after the gap move up too, so they still line up with the track; so do its automation points.
                foreach (var c in t.Takes.SelectMany(k => k.Clips).Where(c => c.Start >= to)) c.Start -= gap;
                StudioAuto.CloseGap(t.Volume, from, to);
                StudioAuto.CloseGap(t.PanAuto, from, to);
            }
            Sort(t);
        }
        if (closeGap && all)
        {
            s.Markers.RemoveAll(m => m.Frame >= from && m.Frame < to);
            foreach (var m in s.Markers.Where(m => m.Frame >= to)) m.Frame -= gap;
            foreach (var f in s.Folders) StudioAuto.CloseGap(f.Volume, from, to);
        }
        return any;
    }

    // ---- Strip silence --------------------------------------------------------------------------

    /// <summary>
    /// Cuts the quiet stretches out of clips on some tracks, using the waveform overview: a stretch below
    /// <paramref name="thresholdDb"/> for at least <paramref name="minSilence"/> seconds goes, leaving
    /// <paramref name="pad"/> seconds either side so words and notes are not clipped. The sound left keeps its place.
    /// </summary>
    public static bool StripSilence(StudioSession s, IReadOnlyCollection<string> trackIds, Func<StudioClip, byte[]?> peaksFor,
        double thresholdDb = -45, double minSilence = 1.0, double pad = 0.15)
    {
        var rate = Rate(s);
        var threshold = Math.Pow(10, thresholdDb / 20);
        var minFrames = (long)(minSilence * rate);
        var padFrames = (long)(pad * rate);
        var fade = EdgeFade(s);
        var any = false;
        foreach (var t in s.Tracks.Where(t => trackIds.Contains(t.Id)))
        {
            var result = new List<StudioClip>();
            foreach (var c in t.Clips.ToList())
            {
                var peaks = peaksFor(c);
                if (peaks is null || peaks.Length == 0)
                {
                    result.Add(c);
                    continue;
                }
                // Loud parts of the clip, in clip-relative frames.
                var loud = new List<(long A, long B)>();
                var per = Peaks.FramesPerPeak;
                long? runStart = null;
                var first = c.Offset / per;
                var last = (c.Offset + c.Length + per - 1) / per;
                for (var k = first; k <= last; k++)
                {
                    var on = k < last && k < peaks.Length && Peaks.Height(peaks[k]) * Peaks.Height(peaks[k]) >= threshold;
                    var pos = Math.Clamp(k * per - c.Offset, 0, c.Length);
                    if (on && runStart is null) runStart = pos;
                    if (!on && runStart is { } st)
                    {
                        loud.Add((st, pos));
                        runStart = null;
                    }
                }
                // Pad, then join loud parts whose quiet in between is shorter than the minimum.
                var merged = new List<(long A, long B)>();
                foreach (var (a0, b0) in loud)
                {
                    var a = Math.Max(0, a0 - padFrames);
                    var b = Math.Min(c.Length, b0 + padFrames);
                    if (merged.Count > 0 && a - merged[^1].B < minFrames) merged[^1] = (merged[^1].A, Math.Max(merged[^1].B, b));
                    else merged.Add((a, b));
                }
                if (merged.Count == 1 && merged[0].A == 0 && merged[0].B == c.Length)
                {
                    result.Add(c);
                    continue;
                }
                any = true;
                var firstPiece = true;
                foreach (var (a, b) in merged)
                {
                    if (b - a < MinLength) continue;
                    var piece = new StudioClip
                    {
                        Id = firstPiece ? c.Id : NewClipId(s),
                        Name = c.Name,
                        Source = c.Source,
                        File = c.File,
                        FileFrames = c.FileFrames,
                        Start = c.Start + a,
                        Offset = c.Offset + a,
                        Length = b - a,
                        GainDb = c.GainDb,
                        Mute = c.Mute,
                    };
                    piece.FadeIn = a == 0 ? Math.Min(c.FadeIn, piece.Length) : Math.Min(fade, piece.Length / 2);
                    piece.FadeOut = b == c.Length ? Math.Min(c.FadeOut, piece.Length - piece.FadeIn) : Math.Min(fade, piece.Length / 2);
                    // A new id must not clash with one used for another piece already added.
                    if (!firstPiece) t.Clips.Add(piece);
                    result.Add(piece);
                    firstPiece = false;
                }
            }
            t.Clips.Clear();
            t.Clips.AddRange(result.DistinctBy(c => c.Id));
            Sort(t);
        }
        return any;
    }

    internal static void Sort(StudioTrack t) => t.Clips.Sort((a, b) => a.Start.CompareTo(b.Start));
}
