using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

/// <summary>What a bounce makes.</summary>
public enum BounceWhat
{
    /// <summary>The main mix, stereo, as Studio plays it.</summary>
    Mix,
    /// <summary>One stereo file per track (as Studio plays it, with only that track on).</summary>
    TrackStems,
    /// <summary>One stereo file per track folder, and one per track not in a folder.</summary>
    FolderStems,
    /// <summary>The main mix cut at the markers: one file from each marker to the next.</summary>
    Markers,
    /// <summary>
    /// For another program: one file per track, all starting at the session's start so they line up, with the
    /// edits, clip levels and fades but no track level, pan or effects (mono tracks stay mono).
    /// </summary>
    Aligned,
}

/// <param name="From">Where to start, in frames.</param>
/// <param name="To">Where to stop, in frames (past the start).</param>
/// <param name="TargetLufs">Bring the mix to this loudness (integrated LUFS), or null to leave it as mixed.</param>
/// <param name="Mp3Kbps">Make MP3 files at this bit rate instead of WAV (0 for WAV). Aligned files stay WAV.</param>
public sealed record BounceOptions(BounceWhat What, long From, long To, RecordFormat Format, double? TargetLufs, string Folder, int Mp3Kbps = 0);

/// <summary>What a bounce made: the files, and the loudness of the (first) mix file as written.</summary>
public sealed record BounceResult(IReadOnlyList<string> Files, double Lufs, double TruePeak);

/// <summary>
/// Renders a session to files, faster than real time, on whatever thread calls it (Studio runs it in the background).
/// It never touches the live desk: it uses its own copy of Studio's mix for each file.
/// </summary>
public static class StudioBounce
{
    /// <summary>The highest a loudness target may push the true peak (dBTP).</summary>
    public const double PeakCeiling = -1;
    private const int Block = 1024;

    /// <summary>Makes a fresh mixer for the session (null for the plain mix), and what to dispose of after.</summary>
    public delegate (MixEngine? Mix, Action Done) MixMaker(StudioSession s);

    public static BounceResult Run(string dir, Take take, StudioSession session, BounceOptions o, MixMaker makeMix,
        Func<string, string> safeName, Action<double>? progress = null, CancellationToken ct = default)
    {
        if (o.To <= o.From) throw new InvalidOperationException("There is nothing to bounce in that stretch.");
        Directory.CreateDirectory(o.Folder);
        var mp3 = o.Mp3Kbps > 0 && o.What != BounceWhat.Aligned;
        if (mp3 && !Mp3Writer.Available)
            throw new InvalidOperationException("The MP3 encoder (libmp3lame) is missing. Reinstall NEX-Audio, or bounce to WAV.");
        var jobs = Jobs(session, o, safeName);
        if (mp3) jobs = jobs.Select(j => j with { File = Path.ChangeExtension(j.File, ".mp3") }).ToList();
        if (jobs.Count == 0) throw new InvalidOperationException("Nothing to bounce: every track is muted or empty there.");
        var total = jobs.Sum(j => (double)(j.To - j.From) * (o.TargetLufs is not null && j.Loudness ? 2 : 1));
        var done = 0.0;
        var files = new List<string>();
        double lufs = double.NegativeInfinity, peak = double.NegativeInfinity;
        foreach (var j in jobs)
        {
            ct.ThrowIfCancellationRequested();
            void Step(long frames)
            {
                done += frames;
                progress?.Invoke(Math.Min(1, done / total));
            }
            var gain = 1.0;
            if (o.TargetLufs is { } target && j.Loudness)
            {
                var (i, tp) = Measure(dir, take, j.Session, j.From, j.To, makeMix, j.Plain, Step, ct);
                if (double.IsFinite(i))
                {
                    var db = target - i;
                    // Never above the ceiling: a quiet, peaky mix ends up a little under the target instead.
                    if (double.IsFinite(tp)) db = Math.Min(db, PeakCeiling - tp);
                    gain = Math.Pow(10, db / 20);
                }
            }
            var path = Path.Combine(o.Folder, j.File);
            var (wl, wp) = Write(dir, take, j.Session, j.From, j.To, makeMix, j.Plain, j.Mono, gain, path, o.Format, mp3 ? o.Mp3Kbps : 0, Step, ct);
            files.Add(path);
            if (files.Count == 1)
            {
                lufs = wl;
                peak = wp;
            }
        }
        progress?.Invoke(1);
        return new BounceResult(files, lufs, peak);
    }

    private sealed record Job(string File, StudioSession Session, long From, long To, bool Loudness, bool Plain, bool Mono);

    /// <summary>The files a bounce makes, each with the session as it should sound for it.</summary>
    private static List<Job> Jobs(StudioSession s, BounceOptions o, Func<string, string> safeName)
    {
        var list = new List<Job>();
        var name = safeName(s.Name.Length > 0 ? s.Name : "Studio");
        var anySolo = StudioGroups.AnySolo(s);
        bool Heard(StudioTrack t) => StudioGroups.Heard(s, t, anySolo) && t.Clips.Any(c => !c.Mute && c.End > o.From && c.Start < o.To);
        // The session with only these tracks on (solos and mutes as they are otherwise).
        StudioSession Only(IEnumerable<string> ids)
        {
            var keep = ids.ToHashSet();
            var c = s.Copy();
            foreach (var t in c.Tracks)
            {
                if (!keep.Contains(t.Id)) t.Mute = true;
                t.Solo = false;
                t.SoloSafe = false;
            }
            foreach (var f in c.Folders) f.Solo = false;
            return c;
        }
        var heard = s.Tracks.Where(Heard).ToList();
        switch (o.What)
        {
            case BounceWhat.Mix:
                list.Add(new Job(name + ".wav", s, o.From, o.To, true, false, false));
                break;
            case BounceWhat.Markers:
            {
                var marks = s.Markers.Where(m => m.Frame >= o.From && m.Frame < o.To).OrderBy(m => m.Frame).ToList();
                if (marks.Count == 0 || marks[0].Frame > o.From)
                    marks.Insert(0, new StudioMarker { Name = "Start", Frame = o.From });
                for (var i = 0; i < marks.Count; i++)
                {
                    var end = i + 1 < marks.Count ? marks[i + 1].Frame : o.To;
                    if (end - marks[i].Frame < StudioOps.MinLength) continue;
                    list.Add(new Job($"{list.Count + 1:00} {safeName(marks[i].Name)}.wav", s, marks[i].Frame, end, true, false, false));
                }
                break;
            }
            case BounceWhat.TrackStems:
                foreach (var t in heard)
                    list.Add(new Job($"{Number(t)} {safeName(t.Name)}.wav", Only([t.Id]), o.From, o.To, false, false, false));
                break;
            case BounceWhat.FolderStems:
            {
                var seen = new HashSet<string>();
                foreach (var t in heard)
                {
                    if (s.Folder(t.Folder) is { } f)
                    {
                        if (!seen.Add(f.Id)) continue;
                        var inside = heard.Where(x => x.Folder == f.Id).Select(x => x.Id);
                        list.Add(new Job($"{list.Count + 1:00} {safeName(f.Name)}.wav", Only(inside), o.From, o.To, false, false, false));
                    }
                    else list.Add(new Job($"{list.Count + 1:00} {safeName(t.Name)}.wav", Only([t.Id]), o.From, o.To, false, false, false));
                }
                break;
            }
            case BounceWhat.Aligned:
                foreach (var t in s.Tracks.Where(t => t.Clips.Count > 0))
                {
                    var c = s.Copy();
                    c.Mix = null;
                    c.Folders.Clear();
                    foreach (var x in c.Tracks)
                    {
                        x.Mute = x.Id != t.Id;
                        x.Solo = false;
                        x.Folder = null;
                        x.GainDb = 0;
                        x.Pan = 0;
                    }
                    list.Add(new Job($"{Number(t)} {safeName(t.Name)}.wav", c, o.From, o.To, false, true, t.Channels <= 1));
                }
                break;
        }
        return list;
    }

    private static string Number(StudioTrack t) => t.Input > 0 ? $"{t.Input:00}" : "00";

    /// <summary>First pass for a loudness target: the stretch's integrated loudness and highest true peak.</summary>
    private static (double Lufs, double TruePeak) Measure(string dir, Take take, StudioSession s, long from, long to, MixMaker makeMix, bool plain,
        Action<long> step, CancellationToken ct)
    {
        var meter = new LoudnessMeter(StudioOps.Rate(s));
        Render(dir, take, s, from, to, makeMix, plain, (l, r, n) => meter.Push(l, r, n), step, ct);
        meter.Update();
        return (meter.Integrated, meter.MaxTruePeakDb);
    }

    private static (double Lufs, double TruePeak) Write(string dir, Take take, StudioSession s, long from, long to, MixMaker makeMix, bool plain, bool mono,
        double gain, string path, RecordFormat format, int mp3Kbps, Action<long> step, CancellationToken ct)
    {
        var meter = new LoudnessMeter(StudioOps.Rate(s));
        var tmp = path + ".part";
        var inter = new float[Block * 2];
        try
        {
            if (mp3Kbps > 0)
            {
                using (var m = new Mp3Writer(tmp, (int)StudioOps.Rate(s), mono ? 1 : 2, mp3Kbps))
                {
                    var g = (float)gain;
                    Render(dir, take, s, from, to, makeMix, plain, (l, r, n) =>
                    {
                        for (var i = 0; i < n; i++)
                        {
                            l[i] *= g;
                            r[i] *= g;
                        }
                        meter.Push(l, r, n);
                        m.Write(l, r, n);
                    }, step, ct);
                }
                File.Move(tmp, path, true);
                meter.Update();
                return (meter.Integrated, meter.MaxTruePeakDb);
            }
            using (var w = new WavWriter(tmp, (int)StudioOps.Rate(s), mono ? 1 : 2, format))
            {
                var g = (float)gain;
                Render(dir, take, s, from, to, makeMix, plain, (l, r, n) =>
                {
                    for (var i = 0; i < n; i++)
                    {
                        l[i] *= g;
                        r[i] *= g;
                    }
                    meter.Push(l, r, n);
                    if (mono)
                    {
                        w.Write(l.AsSpan(0, n));
                        return;
                    }
                    for (var i = 0; i < n; i++)
                    {
                        inter[i * 2] = l[i];
                        inter[i * 2 + 1] = r[i];
                    }
                    w.Write(inter.AsSpan(0, n * 2));
                }, step, ct);
            }
            File.Move(tmp, path, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception) { }
            throw;
        }
        meter.Update();
        return (meter.Integrated, meter.MaxTruePeakDb);
    }

    private static void Render(string dir, Take take, StudioSession s, long from, long to, MixMaker makeMix, bool plain,
        Action<float[], float[], int> sink, Action<long> step, CancellationToken ct)
    {
        var (mix, doneWithMix) = plain || s.Mix is null ? (null, () => { }) : makeMix(s);
        try
        {
            using var r = new StudioRenderer(dir, take, s) { Mix = mix };
            var l = new float[Block];
            var rr = new float[Block];
            for (var at = from; at < to; at += Block)
            {
                ct.ThrowIfCancellationRequested();
                var n = (int)Math.Min(Block, to - at);
                r.Render(at, n, l, rr);
                sink(l, rr, n);
                step(n);
            }
            if (r.Missing.Count > 0) throw new InvalidOperationException("Some files could not be found: " + string.Join(", ", r.Missing.Take(4)));
        }
        finally
        {
            doneWithMix();
        }
    }
}
