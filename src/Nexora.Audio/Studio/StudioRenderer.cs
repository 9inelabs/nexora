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
    private readonly Dictionary<int, WavReader?> _readers = [];
    private readonly Dictionary<string, (float L, float R)> _lastGain = [];
    private StudioSession _session;
    private float[] _read = [];
    private float[] _track = [];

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

    /// <summary>Files that could not be opened, by name (shown once, not on every block).</summary>
    public List<string> Missing { get; } = [];

    /// <summary>Renders frames [from, from + frames) of the timeline into left and right (overwriting them).</summary>
    public void Render(long from, int frames, float[] left, float[] right)
    {
        Array.Clear(left, 0, frames);
        Array.Clear(right, 0, frames);
        var s = Session;
        var anySolo = false;
        foreach (var t in s.Tracks)
            if (t.Solo) { anySolo = true; break; }
        if (_track.Length < frames * 2) _track = new float[frames * 2];
        foreach (var t in s.Tracks)
        {
            // A muted track, or one left out by a solo, goes quiet straight away (its level ramps back up when it returns).
            var audible = !t.Mute && (!anySolo || t.Solo) && t.GainDb > StudioTrack.MinDb;
            var (gl, gr) = audible ? PanGains(Db(t.GainDb), t.Pan) : (0f, 0f);
            // The first block starts at the level (no glide up from silence).
            if (!_lastGain.TryGetValue(t.Id, out var was)) was = (gl, gr);
            _lastGain[t.Id] = (gl, gr);
            if (!audible && was.L == 0 && was.R == 0) continue;
            Array.Clear(_track, 0, frames * 2);
            var stereo = false;
            foreach (var c in t.Clips)
            {
                if (c.Mute || c.End <= from || c.Start >= from + frames) continue;
                stereo |= ReadClip(c, from, frames);
            }
            // The level glides from the last block's to this one's, so a fader move does not click.
            var step = 1f / frames;
            for (var n = 0; n < frames; n++)
            {
                var k = n * step;
                var l = was.L + (gl - was.L) * k;
                var r = was.R + (gr - was.R) * k;
                if (stereo)
                {
                    left[n] += _track[n * 2] * l;
                    right[n] += _track[n * 2 + 1] * r;
                }
                else
                {
                    var v = _track[n * 2];
                    left[n] += v * l;
                    right[n] += v * r;
                }
            }
        }
    }

    /// <summary>Adds one clip's part of the block into the track buffer (interleaved L R). True if the source is stereo.</summary>
    private bool ReadClip(StudioClip c, long from, int frames)
    {
        var r = Reader(c.Source);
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

    private WavReader? Reader(int source)
    {
        if (_readers.TryGetValue(source, out var r)) return r;
        var tr = _take.Tracks.FirstOrDefault(t => t.Input == source);
        try
        {
            r = tr is null ? null : new WavReader(Multitrack.TrackPath(_dir, tr));
        }
        catch (Exception)
        {
            r = null;
        }
        if (r is null) Missing.Add(tr?.File ?? $"track {source}");
        _readers[source] = r;
        return r;
    }

    public void Dispose()
    {
        foreach (var r in _readers.Values) r?.Dispose();
        _readers.Clear();
    }
}
