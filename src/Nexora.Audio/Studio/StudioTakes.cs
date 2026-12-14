namespace Nexora.Audio.Studio;

/// <summary>
/// What a recording made in Studio was: where its files are and how they line up with the timeline.
/// </summary>
/// <param name="Folder">The folder of its files, relative to the recording's folder.</param>
/// <param name="Files">Per recorded channel: the channel (from 1), its file (relative to the recording's folder) and its length in frames.</param>
/// <param name="Start">Where on the timeline (counted straight on through loops) the first recorded frame was played out.</param>
/// <param name="Latency">The sound card's round trip in frames: a note played in time with the timeline arrives this much later.</param>
/// <param name="LoopFrom">With loop recording, where the loop starts and ends (frames); -1 without.</param>
/// <param name="PunchIn">With punch recording, the stretch to keep (frames); -1 without.</param>
public sealed record StudioRecording(
    string Folder,
    IReadOnlyList<(int Input, string File, long Frames)> Files,
    long Start,
    long Latency,
    long LoopFrom = -1,
    long LoopTo = -1,
    long PunchIn = -1,
    long PunchOut = -1)
{
    public bool Loops => LoopFrom >= 0 && LoopTo > LoopFrom;
    public bool Punches => PunchIn >= 0 && PunchOut > PunchIn;
}

/// <summary>Takes recorded in Studio and the best take put together from them, as plain changes to a session.</summary>
public static class StudioTakes
{
    public const string Original = "Original";

    /// <summary>
    /// The passes in a recorded file: where each goes on the timeline, where it starts in the file, and how long it
    /// is. One pass without a loop (only the punch stretch with punch recording); one per time round with a loop.
    /// </summary>
    public static List<(long At, long Offset, long Length)> Passes(StudioRecording r, long fileFrames, double rate)
    {
        var list = new List<(long, long, long)>();
        // File frame k was played along with the timeline at (unrolled) position Start + k - Latency.
        var first = r.Start;
        var last = r.Start - r.Latency + fileFrames;
        // Keeps the part of [a, b) (unrolled) that was recorded, placed at the timeline frame "at" stands for a.
        void Add(long a, long b, long at)
        {
            var a2 = Math.Max(a, first);
            var b2 = Math.Min(b, last);
            if (b2 - a2 < StudioOps.MinLength) return;
            list.Add((at + (a2 - a), a2 - r.Start + r.Latency, b2 - a2));
        }
        if (r.Loops)
        {
            var len = r.LoopTo - r.LoopFrom;
            // Before the first time round (the run-up) nothing is kept.
            Add(r.LoopFrom, r.LoopTo, r.LoopFrom);
            for (var i = 1; ; i++)
            {
                var a = r.LoopTo + (i - 1) * len;
                if (a >= last) break;
                // A last time round cut short is kept if it is at least a second (or half the loop) long.
                var keep = Math.Min((long)rate, len / 2);
                if (Math.Min(last, a + len) - a < keep) break;
                Add(a, a + len, r.LoopFrom);
            }
            return list;
        }
        if (r.Punches)
        {
            Add(r.PunchIn, r.PunchOut, r.PunchIn);
            return list;
        }
        Add(first, last, first);
        return list;
    }

    /// <summary>
    /// Puts a Studio recording into the session: on each recorded channel's track (a new track if it has none), a take
    /// per pass, and the last pass playing on the track. The first time, what the track held is kept as the take
    /// "Original". Returns how many takes were added.
    /// </summary>
    public static int Place(StudioSession s, StudioRecording r, Func<int, string> channelName)
    {
        var rate = StudioOps.Rate(s);
        var added = 0;
        foreach (var (input, file, frames) in r.Files)
        {
            var passes = Passes(r, frames, rate);
            if (passes.Count == 0) continue;
            var t = s.Tracks.FirstOrDefault(x => x.Input == input);
            if (t is null)
            {
                t = new StudioTrack { Id = NewId("t", s.Tracks.Select(x => x.Id)), Input = input, Name = channelName(input), Channels = 1 };
                var main = s.Tracks.FindIndex(x => x.Input == 0);
                s.Tracks.Insert(main >= 0 ? main : s.Tracks.Count, t);
            }
            if (t.Takes.Count == 0 && t.Clips.Count > 0)
            {
                var orig = new StudioTake { Id = NewId("k", []), Name = Original };
                foreach (var c in t.Clips) orig.Clips.Add(Copy(s, c, c.Start, c.End, orig.Clips));
                t.Takes.Add(orig);
            }
            StudioTake? lastTake = null;
            // Going round a loop, the last time round may be cut short by Stop: the last whole one plays.
            var whole = r.Loops ? r.LoopTo - r.LoopFrom : 0;
            foreach (var (at, offset, length) in passes)
            {
                var n = t.Takes.Count(k => k.Name != Original) + 1;
                var take = new StudioTake { Id = NewId("k", t.Takes.Select(k => k.Id)), Name = $"Take {n}" };
                take.Clips.Add(new StudioClip
                {
                    Id = NewClipId(s, take.Clips), Name = $"{t.Name} · Take {n}", Source = input, File = file, FileFrames = frames,
                    Start = at, Offset = offset, Length = length, FadeIn = StudioOps.EdgeFade(s), FadeOut = StudioOps.EdgeFade(s),
                });
                t.Takes.Add(take);
                if (!r.Loops || length >= whole || lastTake is null) lastTake = take;
                added++;
            }
            if (lastTake is not null) Use(s, t.Id, lastTake.Id);
            t.TakesOpen = true;
        }
        return added;
    }

    /// <summary>
    /// Plays a take (or the part of it between <paramref name="from"/> and <paramref name="to"/>) on its track, over
    /// whatever the track had there: one step of putting the best take together.
    /// </summary>
    public static bool Use(StudioSession s, string trackId, string takeId, long from = long.MinValue, long to = long.MaxValue)
    {
        if (s.Track(trackId) is not { } t || t.Takes.FirstOrDefault(k => k.Id == takeId) is not { } take || to <= from) return false;
        var placed = new List<StudioClip>();
        foreach (var c in take.Clips)
        {
            var a = Math.Max(c.Start, from);
            var b = Math.Min(c.End, to);
            if (b - a < StudioOps.MinLength) continue;
            var copy = Copy(s, c, a, b, placed);
            placed.Add(copy);
        }
        if (placed.Count == 0) return false;
        // A take used whole replaces what the track had over its length (gaps in the take become quiet too).
        if (from == long.MinValue && to == long.MaxValue)
        {
            var a = placed.Min(c => c.Start);
            var b = placed.Max(c => c.End);
            var hole = new StudioClip { Id = "\u0000", Start = a, Length = b - a };
            StudioOps.Cover(s, t, hole, []);
        }
        // Ids are given as each goes in: covering can cut a clip in two, and the new half takes an id too.
        foreach (var c in placed)
        {
            c.Id = NewClipId(s, []);
            t.Clips.Add(c);
            StudioOps.Cover(s, t, c, [c.Id]);
        }
        StudioOps.Sort(t);
        return true;
    }

    public static bool Delete(StudioSession s, string trackId, string takeId)
    {
        if (s.Track(trackId) is not { } t) return false;
        if (t.Takes.RemoveAll(k => k.Id == takeId) == 0) return false;
        // Only the original left: nothing to choose between any more.
        if (t.Takes.Count == 1 && t.Takes[0].Name == Original) t.Takes.Clear();
        if (t.Takes.Count == 0) t.TakesOpen = false;
        return true;
    }

    /// <summary>A copy of the part of a clip between two timeline frames, with a short fade where it was cut.</summary>
    private static StudioClip Copy(StudioSession s, StudioClip c, long a, long b, List<StudioClip> pending)
    {
        var edge = StudioOps.EdgeFade(s);
        var copy = new StudioClip
        {
            Id = NewClipId(s, pending),
            Name = c.Name,
            Source = c.Source,
            File = c.File,
            FileFrames = c.FileFrames,
            Start = a,
            Offset = c.Offset + (a - c.Start),
            Length = b - a,
            GainDb = c.GainDb,
            Mute = c.Mute,
        };
        copy.FadeIn = a == c.Start ? Math.Min(c.FadeIn, copy.Length) : Math.Min(edge, copy.Length / 2);
        copy.FadeOut = b == c.End ? Math.Min(c.FadeOut, copy.Length - copy.FadeIn) : Math.Min(edge, (copy.Length - copy.FadeIn) / 2);
        return copy;
    }

    /// <summary>A clip id not used on any track, in any take, or by the clips about to be added.</summary>
    private static string NewClipId(StudioSession s, List<StudioClip> pending)
    {
        var taken = s.Tracks.SelectMany(t => t.Clips.Concat(t.Takes.SelectMany(k => k.Clips))).Concat(pending).Select(c => c.Id).ToHashSet();
        for (var n = taken.Count + 1; ; n++)
            if (!taken.Contains("c" + n)) return "c" + n;
    }

    private static string NewId(string prefix, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet();
        for (var n = set.Count + 1; ; n++)
            if (!set.Contains(prefix + n)) return prefix + n;
    }
}
