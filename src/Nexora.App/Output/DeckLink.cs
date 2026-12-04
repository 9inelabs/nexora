using System.Runtime.InteropServices;
using Nexora.App.Services;

namespace Nexora.App.Output;

/// <summary>
/// Blackmagic DeckLink outputs (SDI or HDMI cards and UltraStudio boxes), through the Desktop Video driver's COM
/// interfaces, called by hand so nothing extra needs installing besides Desktop Video 12 or newer.
/// </summary>
public static unsafe class DeckLink
{
    private static Guid ClsidIterator = new("BA6C6F44-6DA5-4DCE-94AA-EE2D1372A676");
    private static Guid IidIterator = new("50FB36CD-3063-4B73-BDBB-958087F2D8BA");
    private static Guid IidOutput = new("BE2D9020-461E-442F-84B7-E949CB953B9D");
    private static Guid IidFrame = new("3F716FE0-F023-4111-BE5D-EF4414C05B17");

    public const uint FormatBgra = 0x42475241; // 'BGRA'

    /// <summary>The display-mode code for a mode name from <see cref="Nexora.Core.Model.ScreenInfo.DeckLinkModes"/>.</summary>
    public static uint ModeCode(string mode) => mode switch
    {
        "1080p25" => 0x48703235,    // Hp25
        "1080p29.97" => 0x48703239, // Hp29
        "1080p50" => 0x48703530,    // Hp50
        "1080p59.94" => 0x48703539, // Hp59
        "1080p60" => 0x48703630,    // Hp60
        "1080i50" => 0x48693530,    // Hi50
        "1080i59.94" => 0x48693539, // Hi59
        _ => 0x48703330,            // Hp30
    };

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint coInit);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr obj);

    internal static void InitThread() { if (OperatingSystem.IsWindows()) CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */); }
    internal static void EndThread() { if (OperatingSystem.IsWindows()) CoUninitialize(); }

    private static IntPtr Slot(IntPtr obj, int i) => (*(IntPtr**)obj)[i];

    internal static int QueryInterface(IntPtr obj, ref Guid iid, out IntPtr result)
    {
        IntPtr r;
        int hr;
        fixed (Guid* g = &iid) hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(obj, 0))(obj, g, &r);
        result = hr == 0 ? r : IntPtr.Zero;
        return hr;
    }

    internal static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 2))(obj);
    }

    /// <summary>Each DeckLink device as (name, IDeckLink pointer). The caller releases the pointers.</summary>
    private static List<(string Name, IntPtr Device)> Enumerate()
    {
        var list = new List<(string, IntPtr)>();
        if (!OperatingSystem.IsWindows()) return list;
        if (CoCreateInstance(ref ClsidIterator, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, ref IidIterator, out var it) != 0 || it == IntPtr.Zero) return list;
        try
        {
            var seen = new Dictionary<string, int>();
            for (var guard = 0; guard < 32; guard++)
            {
                IntPtr dev;
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(it, 3))(it, &dev) != 0 || dev == IntPtr.Zero) break;
                IntPtr bstr;
                var name = "DeckLink";
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(dev, 4))(dev, &bstr) == 0 && bstr != IntPtr.Zero)
                {
                    name = Marshal.PtrToStringBSTR(bstr);
                    Marshal.FreeBSTR(bstr);
                }
                // Two cards of the same model: number them so each can be picked.
                seen[name] = seen.GetValueOrDefault(name) + 1;
                if (seen[name] > 1) name = $"{name} ({seen[name]})";
                list.Add((name, dev));
            }
        }
        finally { Release(it); }
        return list;
    }

    /// <summary>The names of the DeckLink devices that can play out a picture.</summary>
    public static IReadOnlyList<string> Outputs()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var names = new List<string>();
        try
        {
            InitThread();
            foreach (var (name, dev) in Enumerate())
            {
                if (QueryInterface(dev, ref IidOutput, out var o) == 0) { names.Add(name); Release(o); }
                Release(dev);
            }
        }
        catch (Exception ex) { AppLog.Write("DeckLink: " + ex.Message); }
        finally { EndThread(); }
        return names;
    }

    /// <summary>The IDeckLinkOutput of the device with this name, or zero.</summary>
    internal static IntPtr OpenOutput(string name)
    {
        var found = IntPtr.Zero;
        foreach (var (n, dev) in Enumerate())
        {
            if (found == IntPtr.Zero && n.Equals(name, StringComparison.OrdinalIgnoreCase)) QueryInterface(dev, ref IidOutput, out found);
            Release(dev);
        }
        return found;
    }

    internal static int EnableVideoOutput(IntPtr output, uint mode) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)Slot(output, 7))(output, mode, 0);

    internal static void DisableVideoOutput(IntPtr output) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(output, 8))(output);

    internal static IntPtr CreateFrame(IntPtr output, int w, int h)
    {
        IntPtr frame;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, int, uint, uint, IntPtr*, int>)Slot(output, 10))(output, w, h, w * 4, FormatBgra, 0, &frame);
        return hr == 0 ? frame : IntPtr.Zero;
    }

    internal static IntPtr FrameBytes(IntPtr frame)
    {
        // CreateVideoFrame hands back an IDeckLinkMutableVideoFrame, which starts with IDeckLinkVideoFrame's methods.
        IntPtr bytes;
        return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(frame, 8))(frame, &bytes) == 0 ? bytes : IntPtr.Zero;
    }

    internal static int DisplaySync(IntPtr output, IntPtr frame) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(output, 12))(output, frame);
}

/// <summary>
/// One DeckLink output playing one screen. Frames are handed over from the render loop and shown on the card's own
/// thread; when the card is busy the newest frame wins, so the screens never wait for it.
/// </summary>
public sealed class DeckLinkOut : IDisposable
{
    public const int Width = 1920, Height = 1080;

    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private volatile bool _stop;
    private Frame? _pending;

    public string Device { get; }
    public string Mode { get; }
    public string? Problem { get; private set; }

    public DeckLinkOut(string device, string mode)
    {
        Device = device;
        Mode = mode;
        _thread = new Thread(Run) { IsBackground = true, Name = "DeckLink " + device, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>A 1920×1080 BGRA frame (the caller's reference moves here).</summary>
    public void Push(Frame frame)
    {
        Interlocked.Exchange(ref _pending, frame)?.Release();
        _wake.Set();
    }

    private void Run()
    {
        if (!OperatingSystem.IsWindows()) { Problem = "DeckLink output works on Windows."; return; }
        DeckLink.InitThread();
        var output = IntPtr.Zero;
        IntPtr[] frames = [IntPtr.Zero, IntPtr.Zero];
        try
        {
            output = DeckLink.OpenOutput(Device);
            if (output == IntPtr.Zero) { Problem = $"{Device} was not found. Is Blackmagic Desktop Video installed and the card in this PC?"; return; }
            if (DeckLink.EnableVideoOutput(output, DeckLink.ModeCode(Mode)) != 0) { Problem = $"{Device} cannot send {Mode}. Pick another signal, or close other programs using the card."; return; }
            frames[0] = DeckLink.CreateFrame(output, Width, Height);
            frames[1] = DeckLink.CreateFrame(output, Width, Height);
            if (frames[0] == IntPtr.Zero || frames[1] == IntPtr.Zero) { Problem = $"{Device} would not take a picture."; return; }
            Problem = null;
            var next = 0;
            while (!_stop)
            {
                _wake.WaitOne(500);
                if (Interlocked.Exchange(ref _pending, null) is not { } f) continue;
                try
                {
                    var bytes = DeckLink.FrameBytes(frames[next]);
                    if (bytes != IntPtr.Zero && f.Data.Length >= Width * Height * 4)
                    {
                        Marshal.Copy(f.Data, 0, bytes, Width * Height * 4);
                        if (DeckLink.DisplaySync(output, frames[next]) != 0) Problem = $"{Device} dropped a picture.";
                        next ^= 1;
                    }
                }
                finally { f.Release(); }
            }
        }
        catch (Exception ex)
        {
            Problem = $"{Device}: {ex.Message}";
            AppLog.Write("DeckLink output: " + ex.Message);
        }
        finally
        {
            try
            {
                if (output != IntPtr.Zero) DeckLink.DisableVideoOutput(output);
                foreach (var fr in frames) DeckLink.Release(fr);
                DeckLink.Release(output);
            }
            catch (Exception) { }
            DeckLink.EndThread();
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(1500);
        Interlocked.Exchange(ref _pending, null)?.Release();
    }
}
