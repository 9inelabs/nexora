using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

/// <summary>
/// Turns a Studio session into stereo sound, a block at a time, reading the recorded files from the disk.
/// It runs on Studio's own thread (never the desk's sound thread), so however heavy a session is, the live desk
/// cannot stutter because of it. The same code will bounce a session to a file.
/// </summary>
public sealed class StudioRenderer : IDisposable
{
    private readonly string _dir;
    private readonly Take _take;
    private readonly Dictionary<string, WavReader?> _readers = [];
    private readonly Dictionary<string, (float L, float R)> _lastGain = [];
    private StudioSession _session;
    private float[] _read = [];
    private float[] _track = [];
    private float[][] _inputs = [];
    private float[][] _outputs = [];
    private MixEngine? _mix;

    public StudioRenderer(string dir, Take take, StudioSession session)
    {
        _dir = dir;
        _take = take;
        _session = session;
    }

    /// <summary>A newer copy of the session (a fader moved, a clip was cut). Takes effect from the next block.</summary>
    public StudioSession Session
    {
        get => Volatile.Read(ref _session);
        set => Volatile.Write(ref _session, value);
    }

    /// <summary>
    /// Studio's mixer (a copy of the desk's), or null to mix the tracks plainly. When set, every track except the
    /// main mix plays into its channel of this mixer, and what comes out of its main mix is heard.
    /// </summary>
    public MixEngine? Mix
    {
        get => Volatile.Read(ref _mix);
        set => Volatile.Write(ref _mix, value);
    }

    /// <summary>
    /// Each track's level (by its place in the session), the loudest of the last blocks falling slowly, for the Studio
    /// mixer's meters. Written by the rendering thread, read by the screen's updates.
    /// </summary>
    public float[] Levels { get; private set; } = [];

    private void Level(int i, float peak)
    {
        var l = Levels;
        if (i < l.Length) l[i] = Math.Max(peak, l[i] * 0.85f);
    }

    /// <summary>Files that could not be opened, by name (shown once, not on every block).</summary>
    public List<string> Missing { get; } = [];

    /// <summary>Renders frames [from, from + frames) of the timeline into left and right (overwriting them).</summary>
    public void Render(long from, int frames, float[] left, float[] right)
    {
        Array.Clear(left, 0, frames);
        Array.Clear(right, 0, frames);
        var s = Session;
        var mix = Mix;
        if (mix is not null && frames > mix.MaxFrames) mix = null;
        var anySolo = StudioGroups.AnySolo(s);
        if (_track.Length < frames * 2) _track = new float[frames * 2];
        if (mix is not null)
        {
            PrepareMix(mix, s, frames);
            PanLanesToMix(mix, s, from + frames);
        }
        if (Levels.Length != s.Tracks.Count) Levels = new float[s.Tracks.Count];
        var ti = -1;
        foreach (var t in s.Tracks)
        {
            ti++;
            // A muted track, or one left out by a solo, goes quiet straight away (its level ramps back up when it returns).
            // A folder's mute, solo and level count for every track in it.
            // Levels and pans as they are at the end of this block (automation lanes included); the block glides there.
            var end = from + frames;
            var gainDb = StudioAuto.GainDb(s, t, end);
            var audible = StudioGroups.Heard(s, t, anySolo) && gainDb > StudioTrack.MinDb;
            // Through the mixer, a channel's fader and pan are the mixer's (they follow the track's level and pan);
            // only the folder's level is added here.
            var viaMix = mix is not null && t.Input >= 1 && t.Input <= _inputs.Length;
            // Through the mixer the channel fader is the track's level: only the folder and the volume lane's difference are added here.
            var mixDb = StudioAuto.FolderDb(s, t, end) +
                        (StudioAuto.Uses(t.Volume, t.VolumeOn) ? Math.Max(StudioTrack.MinDb, StudioAuto.At(t.Volume, end, t.GainDb)) - t.GainDb : 0);
            var (gl, gr) = !audible ? (0f, 0f)
                : viaMix ? (gainDb <= StudioTrack.MinDb ? (0f, 0f) : (Db(mixDb), Db(mixDb)))
                : PanGains(Db(gainDb), StudioAuto.Pan(t, end));
            // The first block starts at the level (no glide up from silence).
            if (!_lastGain.TryGetValue(t.Id, out var was)) was = (gl, gr);
            _lastGain[t.Id] = (gl, gr);
            if (!audible && was.L == 0 && was.R == 0)
            {
                Level(ti, 0);
                continue;
            }
            Array.Clear(_track, 0, frames * 2);
            var stereo = false;
            foreach (var c in t.Clips)
            {
                if (c.Mute || c.End <= from || c.Start >= from + frames) continue;
                stereo |= ReadClip(c, from, frames);
            }
            // The level glides from the last block's to this one's, so a fader move does not click.
            var step = 1f / frames;
            var peak = 0f;
            if (viaMix)
            {
                var into = _inputs[t.Input - 1];
                for (var n = 0; n < frames; n++)
                {
                    var g = was.L + (gl - was.L) * n * step;
                    var v = (stereo ? (_track[n * 2] + _track[n * 2 + 1]) * 0.5f : _track[n * 2]) * g;
                    into[n] += v;
                    var a = Math.Abs(v);
                    if (a > peak) peak = a;
                }
                Level(ti, peak);
                continue;
            }
            for (var n = 0; n < frames; n++)
            {
                var k = n * step;
                var l = was.L + (gl - was.L) * k;
                var r = was.R + (gr - was.R) * k;
                float vl, vr;
                if (stereo)
                {
                    vl = _track[n * 2] * l;
                    vr = _track[n * 2 + 1] * r;
                }
                else
                {
                    var v = _track[n * 2];
                    vl = v * l;
                    vr = v * r;
                }
                left[n] += vl;
                right[n] += vr;
                var a = Math.Max(Math.Abs(vl), Math.Abs(vr));
                if (a > peak) peak = a;
            }
            Level(ti, peak);
        }
        if (mix is null) return;
        mix.Process(_inputs, _outputs, frames);
        if (mix.MainOut is { } main)
            for (var n = 0; n < frames; n++)
            {
                left[n] += main.L[n];
                right[n] += main.R[n];
            }
    }

    // Pan lanes through Studio's mixer: the mixer's channel pans are set from them as the play position moves.
    private string? _panJson;
    private MixState? _panBase;
    private readonly Dictionary<int, double> _panSent = [];
    private readonly Dictionary<int, double> _panOwn = [];

    /// <summary>
    /// The mixer pans its channels itself, so a track's pan lane is played by moving that channel's pan as the
    /// lane changes (only when it has moved enough to hear). Without pan lanes the mixer is left as the desk copy set it.
    /// </summary>
    private void PanLanesToMix(MixEngine mix, StudioSession s, long frame)
    {
        if (s.Mix is not { Length: > 0 } json) return;
        var changed = !ReferenceEquals(json, _panJson);
        if (changed)
        {
            _panJson = json;
            _panBase = MixState.FromJson(json);
            _panSent.Clear();
            _panOwn.Clear();
        }
        if (_panBase is not { } m) return;
        Dictionary<int, double>? want = null;
        foreach (var t in s.Tracks)
        {
            if (t.Input < 1 || t.Input > m.Channels.Count || !StudioAuto.Uses(t.PanAuto, t.PanOn)) continue;
            (want ??= [])[t.Input - 1] = StudioAuto.Pan(t, frame);
        }
        if (want is null)
        {
            if (_panSent.Count == 0) return;
            // Lanes switched off: back to the mixer's own pans.
            foreach (var (i, _) in _panSent) m.Channels[i].Pan = _panOwn[i];
            _panSent.Clear();
            mix.Load(m);
            return;
        }
        var stale = changed || want.Count != _panSent.Count ||
                    want.Any(w => !_panSent.TryGetValue(w.Key, out var was) || Math.Abs(was - w.Value) > 0.005);
        if (!stale) return;
        // Channels whose lane went off go back to their own pan; the rest take the lane's.
        foreach (var (i, _) in _panSent)
            if (!want.ContainsKey(i)) m.Channels[i].Pan = _panOwn[i];
        foreach (var (i, pan) in want)
        {
            _panOwn.TryAdd(i, m.Channels[i].Pan);
            m.Channels[i].Pan = pan;
        }
        mix.Load(m);
        _panSent.Clear();
        foreach (var w in want) _panSent[w.Key] = w.Value;
    }

    private void PrepareMix(MixEngine mix, StudioSession s, int frames)
    {
        var count = Math.Max(MixState.ChannelCount, s.Tracks.Select(t => t.Input).DefaultIfEmpty(0).Max());
        if (_inputs.Length != count || _inputs[0].Length < mix.MaxFrames)
            _inputs = Enumerable.Range(0, count).Select(_ => new float[mix.MaxFrames]).ToArray();
        if (_outputs.Length != MixState.OutputCount || _outputs[0].Length < mix.MaxFrames)
            _outputs = Enumerable.Range(0, MixState.OutputCount).Select(_ => new float[mix.MaxFrames]).ToArray();
        foreach (var a in _inputs) Array.Clear(a, 0, frames);
    }

    /// <summary>Adds one clip's part of the block into the track buffer (interleaved L R). True if the source is stereo.</summary>
    private bool ReadClip(StudioClip c, long from, int frames)
    {
        var r = Reader(c);
        if (r is null) return false;
        var first = Math.Max(from, c.Start);
        var last = Math.Min(from + frames, c.End);
        var count = (int)(last - first);
        if (count <= 0) return r.Channels > 1;
        var src = c.Offset + (first - c.Start);
        if (src >= r.Frames) return r.Channels > 1;
        if (r.Position != src) r.Seek(src);
        var ch = r.Channels;
        if (_read.Length < count * ch) _read = new float[count * ch];
        var got = r.Read(_read.AsSpan(0, count * ch));
        var gain = Db(c.GainDb);
        var at = (int)(first - from);
        for (var i = 0; i < got; i++)
        {
            var pos = first + i - c.Start;
            var g = gain * Fade(c, pos);
            var o = (at + i) * 2;
            if (ch == 1)
            {
                var v = _read[i] * g;
                _track[o] += v;
                _track[o + 1] += v;
            }
            else
            {
                _track[o] += _read[i * ch] * g;
                _track[o + 1] += _read[i * ch + 1] * g;
            }
        }
        return ch > 1;
    }

    /// <summary>The fade's level at a frame inside the clip: a gentle (equal-power) curve in and out.</summary>
    public static float Fade(StudioClip c, long pos)
    {
        var g = 1.0;
        if (c.FadeIn > 0 && pos < c.FadeIn) g *= Math.Sin(Math.PI / 2 * (pos + 0.5) / c.FadeIn);
        if (c.FadeOut > 0 && pos >= c.Length - c.FadeOut) g *= Math.Sin(Math.PI / 2 * (c.Length - pos - 0.5) / c.FadeOut);
        return (float)Math.Max(0, g);
    }

    /// <summary>Constant-power pan: the middle plays at the track's level, and a sound keeps its loudness as it moves across.</summary>
    public static (float L, float R) PanGains(float gain, double pan)
    {
        var a = (Math.Clamp(pan, -1, 1) + 1) * Math.PI / 4;
        return ((float)(gain * Math.Cos(a) * Math.Sqrt(2)), (float)(gain * Math.Sin(a) * Math.Sqrt(2)));
    }

    public static float Db(double db) => db <= StudioTrack.MinDb ? 0f : (float)Math.Pow(10, db / 20);

    private WavReader? Reader(StudioClip c)
    {
        // A take recorded in Studio has its own file; otherwise the recording's track for the clip's channel.
        var key = c.File is { Length: > 0 } f ? f : "#" + c.Source;
        if (_readers.TryGetValue(key, out var r)) return r;
        var tr = c.File is { Length: > 0 } ? null : _take.Tracks.FirstOrDefault(t => t.Input == c.Source);
        try
        {
            r = c.File is { Length: > 0 } file ? new WavReader(Path.Combine(_dir, file))
                : tr is null ? null : new WavReader(Multitrack.TrackPath(_dir, tr));
        }
        catch (Exception)
        {
            r = null;
        }
        if (r is null) Missing.Add(c.File ?? tr?.File ?? $"track {c.Source}");
        _readers[key] = r;
        return r;
    }

    public void Dispose()
    {
        foreach (var r in _readers.Values) r?.Dispose();
        _readers.Clear();
    }
}
