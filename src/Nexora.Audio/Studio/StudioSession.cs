using System.Text.Json;
using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

/// <summary>
/// A Studio session: how a recording is laid out on the timeline. The recorded files are never changed;
/// the session only says which part of which file plays where, how loud, and where the markers are.
/// It is saved as studio.json beside the recording, so it travels with it.
/// </summary>
public sealed class StudioSession
{
    public const string FileName = "studio.json";

    public int Version { get; set; } = 1;
    public string TakeId { get; set; } = "";
    public string Name { get; set; } = "";
    public int SampleRate { get; set; }
    /// <summary>Goes up with every change, so the screens know to read it again.</summary>
    public long Rev { get; set; }
    public List<StudioTrack> Tracks { get; set; } = [];
    public List<StudioMarker> Markers { get; set; } = [];
    /// <summary>How long the recorded files are, in frames (how far a clip can be stretched).</summary>
    public long SourceFrames { get; set; }
    /// <summary>
    /// Studio's own mix (a whole desk mix, as JSON), or null to play the tracks plainly with their levels and pans.
    /// See <see cref="StudioMix"/>.
    /// </summary>
    public string? Mix { get; set; }
    /// <summary>Track folders: tracks kept together under one heading, with one mute, solo and level for them all.</summary>
    public List<StudioFolder> Folders { get; set; } = [];
    /// <summary>Link sets: tracks that share what is ticked (level, mute, solo, edits, picking).</summary>
    public List<StudioLink> Links { get; set; } = [];

    /// <summary>Where the last clip ends, in frames.</summary>
    public long Length => Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty(0).Max();

    public StudioTrack? Track(string id) => Tracks.FirstOrDefault(t => t.Id == id);
    public StudioFolder? Folder(string? id) => id is { Length: > 0 } ? Folders.FirstOrDefault(f => f.Id == id) : null;
    public StudioLink? Link(string? id) => id is { Length: > 0 } ? Links.FirstOrDefault(l => l.Id == id) : null;

    /// <summary>
    /// A first layout for a recording: a track per recorded channel (and the main mix, kept quiet: it is the room's
    /// own mix, there to compare against), each with one clip the length of the recording.
    /// </summary>
    public static StudioSession FromTake(Take take, string dir, IReadOnlyList<ChannelLook>? looks = null)
    {
        var s = new StudioSession { TakeId = take.Id, Name = take.Name, SampleRate = take.SampleRate, Rev = 1 };
        var n = 0;
        foreach (var tr in take.Tracks.OrderBy(t => t.Input == 0 ? int.MaxValue : t.Input))
        {
            long frames = take.Frames;
            var channels = tr.Channels;
            try
            {
                using var r = new WavReader(Multitrack.TrackPath(dir, tr));
                frames = r.Frames;
                channels = r.Channels;
            }
            catch (Exception) { }
            var look = tr.Input > 0 ? looks?.FirstOrDefault(l => l.Input == tr.Input) : null;
            var t = new StudioTrack
            {
                Id = "t" + (++n), Input = tr.Input, Name = tr.Name, Channels = channels,
                Colour = look?.Colour is { Length: > 0 } c ? c : tr.Input == 0 ? "#E2BE76" : "",
                Icon = look?.Icon ?? "",
                Mute = tr.Input == 0,
            };
            s.SourceFrames = Math.Max(s.SourceFrames, frames);
            if (frames > 0) t.Clips.Add(new StudioClip { Id = "c" + n, Source = tr.Input, Start = 0, Offset = 0, Length = frames, Name = tr.Name });
            s.Tracks.Add(t);
        }
        var m = 0;
        foreach (var mk in take.Markers.OrderBy(x => x.Frame))
            s.Markers.Add(new StudioMarker { Id = "m" + (++m), Name = mk.Name, Frame = mk.Frame, Kind = mk.Kind });
        return s;
    }

    // ---- Files -------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new(MixState.Json) { WriteIndented = true };

    public static StudioSession? Load(string dir)
    {
        try
        {
            var f = Path.Combine(dir, FileName);
            if (!File.Exists(f)) return null;
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var s = JsonSerializer.Deserialize<StudioSession>(fs, Json);
            s?.Mend();
            return s;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Writes studio.json, all at once (a reader never sees half a file).</summary>
    public void Save(string dir)
    {
        var tmp = Path.Combine(dir, FileName + ".tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, Path.Combine(dir, FileName), true);
    }

    public StudioSession Copy() => JsonSerializer.Deserialize<StudioSession>(JsonSerializer.Serialize(this, Json), Json)!;

    /// <summary>Puts right anything a hand-edited or older file got wrong, so playback can trust it.</summary>
    private void Mend()
    {
        Tracks ??= [];
        Markers ??= [];
        Folders ??= [];
        Links ??= [];
        if (SourceFrames <= 0) SourceFrames = Tracks.SelectMany(t => t.Clips ?? []).Select(c => c.Offset + c.Length).DefaultIfEmpty(0).Max();
        foreach (var t in Tracks)
        {
            t.Clips ??= [];
            t.Takes ??= [];
            t.Volume = StudioAuto.Mend(t.Volume, StudioTrack.MinDb, StudioTrack.MaxDb);
            t.PanAuto = StudioAuto.Mend(t.PanAuto, -1, 1);
            foreach (var k in t.Takes)
            {
                k.Name ??= "";
                k.Clips ??= [];
                k.Clips.RemoveAll(c => c.Length <= 0);
            }
            t.Name ??= "";
            t.Colour ??= "";
            t.Icon ??= "";
            t.GainDb = Math.Clamp(double.IsFinite(t.GainDb) ? t.GainDb : 0, StudioTrack.MinDb, StudioTrack.MaxDb);
            t.Pan = Math.Clamp(double.IsFinite(t.Pan) ? t.Pan : 0, -1, 1);
            t.Clips.RemoveAll(c => c.Length <= 0);
            foreach (var c in t.Clips)
            {
                c.Start = Math.Max(0, c.Start);
                c.Offset = Math.Max(0, c.Offset);
                c.FadeIn = Math.Clamp(c.FadeIn, 0, c.Length);
                c.FadeOut = Math.Clamp(c.FadeOut, 0, c.Length - c.FadeIn);
                c.GainDb = Math.Clamp(double.IsFinite(c.GainDb) ? c.GainDb : 0, StudioTrack.MinDb, StudioTrack.MaxDb);
                c.Name ??= "";
            }
        }
        foreach (var f in Folders)
        {
            f.Name ??= "";
            f.Colour ??= "";
            f.GainDb = Math.Clamp(double.IsFinite(f.GainDb) ? f.GainDb : 0, StudioTrack.MinDb, StudioTrack.MaxDb);
            f.Volume = StudioAuto.Mend(f.Volume, StudioTrack.MinDb, StudioTrack.MaxDb);
        }
        foreach (var t in Tracks)
            if (t.Folder is { Length: > 0 } && Folder(t.Folder) is null) t.Folder = null;
        foreach (var l in Links)
        {
            l.Name ??= "";
            l.Colour ??= "";
            l.Tracks ??= [];
            l.Tracks.RemoveAll(id => Track(id) is null);
        }
        Links.RemoveAll(l => l.Tracks.Count == 0);
        StudioGroups.KeepFoldersTogether(this);
        foreach (var m in Markers)
        {
            m.Name ??= "";
            m.Kind ??= "";
            m.Frame = Math.Max(0, m.Frame);
        }
    }
}

/// <summary>The colour and icon a channel had on the desk, for its Studio track.</summary>
public sealed record ChannelLook(int Input, string Colour, string Icon);

public sealed class StudioTrack
{
    public const double MinDb = -60, MaxDb = 12;

    public string Id { get; set; } = "";
    /// <summary>The desk channel it was recorded from (from 1), or 0 for the main mix.</summary>
    public int Input { get; set; }
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "";
    public string Icon { get; set; } = "";
    public int Channels { get; set; } = 1;
    /// <summary>The track's level in Studio, in dB (at or below <see cref="MinDb"/> is silent).</summary>
    public double GainDb { get; set; }
    /// <summary>-1 left to 1 right.</summary>
    public double Pan { get; set; }
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    /// <summary>Stays heard when other tracks are soloed (a room mic, the click of the main mix).</summary>
    public bool SoloSafe { get; set; }
    /// <summary>The folder it sits in, if any.</summary>
    public string? Folder { get; set; }
    public List<StudioClip> Clips { get; set; } = [];
    /// <summary>
    /// Takes recorded onto this track in Studio (and "Original", what the track held before the first). The clips on
    /// the track itself are what plays: the best take, put together from parts of the takes.
    /// </summary>
    public List<StudioTake> Takes { get; set; } = [];
    /// <summary>The takes are shown in lanes under the track.</summary>
    public bool TakesOpen { get; set; }
    /// <summary>Volume automation (dB at points in time); played in place of <see cref="GainDb"/> when on and not empty.</summary>
    public List<AutoPoint> Volume { get; set; } = [];
    /// <summary>Pan automation (-1 left to 1 right); played in place of <see cref="Pan"/> when on and not empty.</summary>
    public List<AutoPoint> PanAuto { get; set; } = [];
    public bool VolumeOn { get; set; } = true;
    public bool PanOn { get; set; } = true;
}

/// <summary>A point on an automation lane: a value at a frame. Between points the value moves in a straight line.</summary>
public sealed class AutoPoint
{
    public long Frame { get; set; }
    public double Value { get; set; }
}

/// <summary>One pass recorded onto a track in Studio, kept so its parts can be used in the best take.</summary>
public sealed class StudioTake
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<StudioClip> Clips { get; set; } = [];
}

/// <summary>A piece of a recorded file placed on the timeline.</summary>
public sealed class StudioClip
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The recording's track it plays: the channel number (0 = the main mix).</summary>
    public int Source { get; set; }
    /// <summary>Where it starts on the timeline, in frames.</summary>
    public long Start { get; set; }
    /// <summary>Where in the file it starts, in frames.</summary>
    public long Offset { get; set; }
    public long Length { get; set; }
    public double GainDb { get; set; }
    public long FadeIn { get; set; }
    public long FadeOut { get; set; }
    public bool Mute { get; set; }
    /// <summary>
    /// A file recorded in Studio (relative to the recording's folder), played instead of the recording's own track
    /// <see cref="Source"/>. Null for the recording's own files.
    /// </summary>
    public string? File { get; set; }
    /// <summary>How long <see cref="File"/> is, in frames (how far the clip can be stretched).</summary>
    public long FileFrames { get; set; }

    public long End => Start + Length;
}

public sealed class StudioMarker
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long Frame { get; set; }
    /// <summary>worship, word, prayer, offering, or empty for a plain marker.</summary>
    public string Kind { get; set; } = "";
}

/// <summary>A track folder: tracks kept together under one heading, which can be closed to a single lane.</summary>
public sealed class StudioFolder
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "";
    /// <summary>Open shows every track in it; closed shows one lane for them all.</summary>
    public bool Open { get; set; } = true;
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    /// <summary>Added to the level of every track in it, in dB.</summary>
    public double GainDb { get; set; }
    /// <summary>Volume automation for the folder (dB), played in place of <see cref="GainDb"/> when on and not empty.</summary>
    public List<AutoPoint> Volume { get; set; } = [];
    public bool VolumeOn { get; set; } = true;
}

/// <summary>A link set: tracks that share the ticked things.</summary>
public sealed class StudioLink
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "";
    public List<string> Tracks { get; set; } = [];
    /// <summary>Off for now: each track goes its own way until it is turned back on.</summary>
    public bool On { get; set; } = true;
    /// <summary>A track's level moves the others' by as much.</summary>
    public bool Level { get; set; } = true;
    public bool Mute { get; set; } = true;
    public bool Solo { get; set; } = true;
    /// <summary>Cuts, moves, trims, fades and deletes on a clip happen to the clips lined up with it on the others.</summary>
    public bool Edits { get; set; } = true;
    /// <summary>Picking a clip picks the clips lined up with it on the others.</summary>
    public bool Picking { get; set; } = true;
}
