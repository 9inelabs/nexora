using System.Runtime.InteropServices;
using Nexora.Core.Model;

namespace Nexora.App.Services;

/// <summary>
/// Listens to every MIDI input on this PC (pads, keyboards, a Stream Deck MIDI plug-in) through Windows' own
/// MIDI service. A pressed pad runs the macro it is tied to; in Learn mode the next pad is reported instead.
/// </summary>
public sealed class MidiIn : IDisposable
{
    public static MidiIn Instance { get; } = new();

    private readonly List<IntPtr> _open = [];
    private readonly MidiProc _proc;
    private readonly object _gate = new();
    private Action<MidiEvent>? _learn;
    private DateTime _lastFire = DateTime.MinValue;
    private (int, int, bool) _lastKey;

    /// <summary>Raised on the UI thread for each pad press that is not being learned.</summary>
    public event Action<MidiEvent>? Pressed;

    public IReadOnlyList<string> Devices { get; private set; } = [];

    private MidiIn() => _proc = OnMidi;

    /// <summary>Opens every MIDI input (again). Safe to call more than once.</summary>
    public void Start()
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (_gate)
        {
            StopLocked();
            var names = new List<string>();
            try
            {
                var n = midiInGetNumDevs();
                for (uint i = 0; i < n && i < 16; i++)
                {
                    var caps = new MIDIINCAPS();
                    if (midiInGetDevCaps((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<MIDIINCAPS>()) != 0) continue;
                    if (midiInOpen(out var h, i, _proc, IntPtr.Zero, CALLBACK_FUNCTION) != 0) continue;
                    midiInStart(h);
                    _open.Add(h);
                    names.Add(caps.szPname);
                }
            }
            catch (Exception ex) { AppLog.Write("MIDI: " + ex.Message); }
            Devices = names;
        }
    }

    public void Stop() { lock (_gate) StopLocked(); }

    private void StopLocked()
    {
        foreach (var h in _open)
        {
            try { midiInStop(h); midiInReset(h); midiInClose(h); } catch (Exception) { }
        }
        _open.Clear();
        Devices = [];
    }

    /// <summary>The next pad pressed goes to <paramref name="learned"/> (once) instead of running a macro.</summary>
    public void Learn(Action<MidiEvent>? learned) => _learn = learned;

    private void OnMidi(IntPtr h, uint msg, IntPtr instance, IntPtr p1, IntPtr p2)
    {
        if (msg != MIM_DATA || MidiEvent.Parse((uint)(p1.ToInt64() & 0xFFFFFFFF)) is not { } e) return;
        // Some pads send the same press twice (note and controller echo); ignore a repeat within 120 ms.
        var key = (e.Channel, e.Number, e.Controller);
        var now = DateTime.UtcNow;
        if (key == _lastKey && (now - _lastFire).TotalMilliseconds < 120) return;
        _lastKey = key;
        _lastFire = now;
        AppServices.OnUi(() =>
        {
            if (_learn is { } learn)
            {
                _learn = null;
                learn(e);
            }
            else Pressed?.Invoke(e);
        });
    }

    public void Dispose() => Stop();

    // ---------------- winmm ----------------

    private const uint CALLBACK_FUNCTION = 0x30000;
    private const uint MIM_DATA = 0x3C3;

    private delegate void MidiProc(IntPtr hMidiIn, uint wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MIDIINCAPS
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] private static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiInGetDevCapsW")] private static extern uint midiInGetDevCaps(UIntPtr id, ref MIDIINCAPS caps, uint size);
    [DllImport("winmm.dll")] private static extern uint midiInOpen(out IntPtr h, uint id, MidiProc proc, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint midiInStart(IntPtr h);
    [DllImport("winmm.dll")] private static extern uint midiInStop(IntPtr h);
    [DllImport("winmm.dll")] private static extern uint midiInReset(IntPtr h);
    [DllImport("winmm.dll")] private static extern uint midiInClose(IntPtr h);
}
