using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

/// <summary>
/// Waveform overviews for Studio. Each recorded file gets a small companion file with one byte per
/// <see cref="FramesPerPeak"/> frames: the loudest sample in that stretch, square-root scaled so quiet speech
/// still shows. The recorder writes it while recording (so waveforms grow live); files recorded before Studio, or
/// brought in from elsewhere, get theirs built in the background the first time they are opened.
/// </summary>
public static class Peaks
{
    /// <summary>Frames per byte: about 10.7 ms at 48 kHz, so a 2-hour track is about 675 KB.</summary>
    public const int FramesPerPeak = 512;

    /// <summary>The overview of a sound file: beside it, in a hidden ".peaks" folder.</summary>
    public static string PathFor(string wavPath) =>
        Path.Combine(Path.GetDirectoryName(wavPath) ?? "", ".peaks", Path.GetFileName(wavPath) + ".pk");

    public static byte Encode(float peak) => (byte)Math.Round(Math.Sqrt(Math.Clamp(peak, 0f, 1f)) * 255);

    /// <summary>The height to draw, 0 to 1 (the square-root scale the byte is stored in).</summary>
    public static float Height(byte b) => b / 255f;

    /// <summary>Reads what there is of an overview (a file still being recorded grows).</summary>
    public static byte[] Read(string wavPath)
    {
        var f = PathFor(wavPath);
        try
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[fs.Length];
            fs.ReadExactly(b);
            return b;
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>The overview is missing or shorter than the sound file (and the file is not being recorded now).</summary>
    public static bool NeedsBuilding(string wavPath)
    {
        try
        {
            if (!File.Exists(wavPath)) return false;
            var f = PathFor(wavPath);
            if (!File.Exists(f)) return true;
            using var r = new WavReader(wavPath);
            return new FileInfo(f).Length < r.Frames / FramesPerPeak;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Builds (or rebuilds) a file's overview. Runs on a background thread; it can be stopped.</summary>
    public static void Build(string wavPath, CancellationToken stop = default)
    {
        using var r = new WavReader(wavPath);
        var target = PathFor(wavPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        HideFolder(Path.GetDirectoryName(target)!);
        var tmp = target + ".tmp";
        using (var w = new PeakWriter(tmp, r.Channels))
        {
            var buf = new float[FramesPerPeak * 64 * r.Channels];
            int got;
            while ((got = r.Read(buf)) > 0)
            {
                stop.ThrowIfCancellationRequested();
                w.Add(buf.AsSpan(0, got * r.Channels));
            }
        }
        File.Move(tmp, target, true);
    }

    internal static void HideFolder(string dir)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            if (OperatingSystem.IsWindows() && (info.Attributes & FileAttributes.Hidden) == 0) info.Attributes |= FileAttributes.Hidden;
        }
        catch (Exception) { }
    }
}

/// <summary>Writes an overview as sound arrives (the recorder's disk thread, or <see cref="Peaks.Build"/>).</summary>
public sealed class PeakWriter : IDisposable
{
    private readonly FileStream _fs;
    private readonly int _channels;
    private readonly byte[] _out = new byte[256];
    private int _outCount;
    private int _framesIn;
    private float _peak;

    public PeakWriter(string path, int channels)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Peaks.HideFolder(Path.GetDirectoryName(path)!);
        _fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 4096);
        _channels = Math.Max(1, channels);
    }

    /// <summary>Interleaved samples (whole frames).</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        var frames = samples.Length / _channels;
        for (var f = 0; f < frames; f++)
        {
            for (var c = 0; c < _channels; c++)
            {
                var v = samples[f * _channels + c];
                if (v < 0) v = -v;
                if (v > _peak) _peak = v;
            }
            if (++_framesIn == Peaks.FramesPerPeak)
            {
                _out[_outCount++] = Peaks.Encode(_peak);
                _peak = 0;
                _framesIn = 0;
                if (_outCount == _out.Length) Drain();
            }
        }
    }

    /// <summary>Puts what is ready on the disk, so a screen reading the file sees it.</summary>
    public void Flush()
    {
        Drain();
        _fs.Flush();
    }

    private void Drain()
    {
        if (_outCount == 0) return;
        _fs.Write(_out, 0, _outCount);
        _outCount = 0;
    }

    public void Dispose()
    {
        try
        {
            if (_framesIn > 0) _out[_outCount++] = Peaks.Encode(_peak);
            Drain();
        }
        catch (Exception) { }
        _fs.Dispose();
    }
}
