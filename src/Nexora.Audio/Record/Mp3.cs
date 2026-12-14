using System.Runtime.InteropServices;

namespace Nexora.Audio.Record;

/// <summary>
/// Writes MP3 files with the LAME encoder (libmp3lame, LGPL), which ships beside NEX-Audio as its own library
/// (libmp3lame.64.dll on Windows) and is loaded only when an MP3 is made. Constant bit rate, joint stereo, with
/// the LAME tag at the front so players know the exact length and skip the encoder's padding.
/// </summary>
public sealed unsafe class Mp3Writer : IDisposable
{
    // ---- The library ------------------------------------------------------------------------------

    private static readonly object Gate = new();
    private static bool _tried;
    private static Api? _api;

    private sealed class Api
    {
        public delegate* unmanaged[Cdecl]<IntPtr> Init;
        public delegate* unmanaged[Cdecl]<IntPtr, int, int> SetInRate, SetOutRate, SetChannels, SetMode, SetBitRate, SetQuality, SetVbr, SetId3Auto;
        public delegate* unmanaged[Cdecl]<IntPtr, int> InitParams, Close;
        public delegate* unmanaged[Cdecl]<IntPtr, float*, float*, int, byte*, int, int> EncodeFloat;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, int, int> Flush;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint, nuint> TagFrame;
    }

    /// <summary>The names the encoder library goes by: beside the program first, then the system's (Linux, macOS).</summary>
    private static IEnumerable<string> Candidates()
    {
        var here = AppContext.BaseDirectory;
        if (OperatingSystem.IsWindows())
        {
            var name = Environment.Is64BitProcess ? "libmp3lame.64.dll" : "libmp3lame.32.dll";
            yield return Path.Combine(here, name);
            yield return name;
            yield return "libmp3lame.dll";
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(here, "libmp3lame.dylib");
            yield return "libmp3lame.0.dylib";
            yield return "libmp3lame.dylib";
        }
        else
        {
            yield return Path.Combine(here, "libmp3lame.so.0");
            yield return "libmp3lame.so.0";
            yield return "libmp3lame.so";
        }
    }

    private static Api? Load()
    {
        lock (Gate)
        {
            if (_tried) return _api;
            _tried = true;
            foreach (var c in Candidates())
            {
                if (!NativeLibrary.TryLoad(c, out var lib)) continue;
                try
                {
                    IntPtr F(string n) => NativeLibrary.GetExport(lib, n);
                    _api = new Api
                    {
                        Init = (delegate* unmanaged[Cdecl]<IntPtr>)F("lame_init"),
                        SetInRate = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_in_samplerate"),
                        SetOutRate = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_out_samplerate"),
                        SetChannels = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_num_channels"),
                        SetMode = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_mode"),
                        SetBitRate = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_brate"),
                        SetQuality = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_quality"),
                        SetVbr = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_VBR"),
                        SetId3Auto = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)F("lame_set_write_id3tag_automatic"),
                        InitParams = (delegate* unmanaged[Cdecl]<IntPtr, int>)F("lame_init_params"),
                        Close = (delegate* unmanaged[Cdecl]<IntPtr, int>)F("lame_close"),
                        EncodeFloat = (delegate* unmanaged[Cdecl]<IntPtr, float*, float*, int, byte*, int, int>)F("lame_encode_buffer_ieee_float"),
                        Flush = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, int>)F("lame_encode_flush"),
                        TagFrame = (delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint, nuint>)F("lame_get_lametag_frame"),
                    };
                    return _api;
                }
                catch (EntryPointNotFoundException)
                {
                    NativeLibrary.Free(lib);
                }
            }
            return null;
        }
    }

    /// <summary>True when the encoder library is there (it ships with NEX-Audio on Windows).</summary>
    public static bool Available => Load() is not null;

    /// <summary>Bit rates offered (kbit/s).</summary>
    public static readonly int[] BitRates = [128, 192, 256, 320];

    // ---- One file ---------------------------------------------------------------------------------

    private readonly Api _lame;
    private readonly IntPtr _gf;
    private readonly FileStream _out;
    private readonly int _channels;
    private byte[] _buf = new byte[16384];
    private bool _done;

    public Mp3Writer(string path, int sampleRate, int channels, int kbps)
    {
        _lame = Load() ?? throw new InvalidOperationException("The MP3 encoder (libmp3lame) is missing. Reinstall NEX-Audio, or bounce to WAV.");
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));
        _channels = channels;
        _gf = _lame.Init();
        if (_gf == IntPtr.Zero) throw new InvalidOperationException("The MP3 encoder could not start.");
        _lame.SetInRate(_gf, sampleRate);
        _lame.SetOutRate(_gf, sampleRate);
        _lame.SetChannels(_gf, channels);
        _lame.SetMode(_gf, channels == 1 ? 3 : 1); // mono, or joint stereo
        _lame.SetVbr(_gf, 0); // constant bit rate
        _lame.SetBitRate(_gf, Math.Clamp(kbps, 32, 320));
        _lame.SetQuality(_gf, 2); // near the best; still many times faster than real time
        _lame.SetId3Auto(_gf, 0);
        if (_lame.InitParams(_gf) < 0)
        {
            _lame.Close(_gf);
            throw new InvalidOperationException($"The MP3 encoder does not take {sampleRate} Hz at {kbps} kbit/s.");
        }
        _out = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
    }

    /// <summary>Encodes n frames (left and right; for a mono file only the left is used). Values are −1 to 1.</summary>
    public void Write(float[] left, float[] right, int n)
    {
        if (n <= 0) return;
        var need = (int)(1.25 * n) + 7200;
        if (_buf.Length < need) _buf = new byte[need];
        int got;
        fixed (float* l = left)
        fixed (float* r = _channels == 1 ? left : right)
        fixed (byte* b = _buf)
            got = _lame.EncodeFloat(_gf, l, r, n, b, _buf.Length);
        if (got < 0) throw new InvalidOperationException("The MP3 encoder stopped (error " + got + ").");
        _out.Write(_buf, 0, got);
    }

    /// <summary>Writes what the encoder still holds, then the LAME tag over the first frame.</summary>
    public void Finish()
    {
        if (_done) return;
        _done = true;
        int got;
        fixed (byte* b = _buf) got = _lame.Flush(_gf, b, _buf.Length);
        if (got > 0) _out.Write(_buf, 0, got);
        var tag = new byte[2880];
        nuint size;
        fixed (byte* t = tag) size = _lame.TagFrame(_gf, t, (nuint)tag.Length);
        if (size > 0 && size <= (nuint)tag.Length)
        {
            _out.Position = 0;
            _out.Write(tag, 0, (int)size);
        }
        _out.Flush();
    }

    public void Dispose()
    {
        try { Finish(); }
        finally
        {
            _out.Dispose();
            _lame.Close(_gf);
        }
    }
}
