using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Model;

namespace Nexora.App.Output;

/// <summary>
/// Sends screens out as NDI sources and through DeckLink cards, as set per screen in Settings › Screens.
/// Each screen with an output is drawn 25 or 30 times a second; sending happens on its own thread, and a frame
/// that is not taken in time is replaced by the newest one, so the screens themselves never slow down.
/// </summary>
public sealed class ScreenOutputs : IDisposable
{
    private readonly Dictionary<string, ScreenOutput> _outs = new();
    private DispatcherTimer? _timer;
    private int _timerFps;
    private Func<string, ScreenView?> _viewFor = _ => null;

    /// <summary>Starts, changes or stops the outputs to match the screens.</summary>
    public void Apply(IReadOnlyList<ScreenInfo> screens, Func<string, ScreenView?> viewFor)
    {
        _viewFor = viewFor;
        foreach (var id in _outs.Keys.Where(id => screens.All(s => s.Id != id || !s.SendsOut)).ToList())
        {
            _outs[id].Dispose();
            _outs.Remove(id);
        }
        foreach (var s in screens.Where(s => s.SendsOut))
        {
            if (_outs.TryGetValue(s.Id, out var o) && o.Matches(s)) continue;
            o?.Dispose();
            _outs[s.Id] = new ScreenOutput(s);
        }
        var fps = _outs.Count == 0 ? 0 : _outs.Values.Max(o => o.Fps);
        if (fps == _timerFps) return;
        _timer?.Stop();
        _timer = null;
        _timerFps = fps;
        if (fps <= 0) return;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(1000.0 / fps), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();
    }

    private void Tick()
    {
        foreach (var (id, o) in _outs)
        {
            try { o.Capture(_viewFor(id)?.Canvas); }
            catch (Exception ex) { o.Fail(ex.Message); }
        }
    }

    /// <summary>What is wrong with any output, in plain words (null when all is well).</summary>
    public string? Problem => _outs.Values.Select(o => o.Problem).FirstOrDefault(p => p is not null);

    public void Dispose()
    {
        _timer?.Stop();
        foreach (var o in _outs.Values) o.Dispose();
        _outs.Clear();
    }
}

/// <summary>One screen's NDI source and/or DeckLink output.</summary>
internal sealed class ScreenOutput : IDisposable
{
    private readonly ScreenInfo _screen;
    private readonly int _ndiW, _ndiH;
    private readonly double _cw, _ch;
    private readonly LatestFrameWorker? _ndi;
    private readonly DeckLinkOut? _deck;
    private RenderTargetBitmap? _rtbNdi;
    private RenderTargetBitmap? _rtbDeck;
    private string? _failed;
    private DateTime _lastLog = DateTime.MinValue;

    public int Fps => _screen.OutFps;

    public ScreenOutput(ScreenInfo screen)
    {
        _screen = screen;
        (_cw, _ch) = screen.Canvas();
        // NDI goes out at the screen's own pixel size (as the LED processor wants it), at most 4K.
        _ndiW = Math.Clamp(screen.PixelWidth > 0 ? screen.PixelWidth : 1920, 16, 3840);
        _ndiH = Math.Clamp(screen.PixelHeight > 0 ? screen.PixelHeight : 1080, 16, 2160);
        if (screen.NdiOut)
        {
            var sender = new Ndi.Sender("NEXORA " + screen.Name);
            if (!sender.Ok) _failed = Ndi.Available ? $"The NDI source for {screen.Name} could not start." : "NDI output needs the NDI runtime on this PC.";
            _ndi = new LatestFrameWorker("NDI " + screen.Name, f => sender.Send(f.Ptr, _ndiW, _ndiH, _ndiW * 4, Fps), sender);
        }
        if (!string.IsNullOrEmpty(screen.DeckLink)) _deck = new DeckLinkOut(screen.DeckLink, screen.DeckLinkMode);
        AppLog.Write($"Screen output for {screen.Name}: {(screen.NdiOut ? "NDI " : "")}{(_deck is not null ? $"DeckLink {screen.DeckLink} {screen.DeckLinkMode}" : "")}");
    }

    public bool Matches(ScreenInfo s) =>
        s.NdiOut == _screen.NdiOut && s.DeckLink == _screen.DeckLink && s.DeckLinkMode == _screen.DeckLinkMode
        && s.Name == _screen.Name && s.PixelWidth == _screen.PixelWidth && s.PixelHeight == _screen.PixelHeight;

    public string? Problem => _failed ?? _deck?.Problem;

    public void Fail(string message)
    {
        if (DateTime.UtcNow - _lastLog < TimeSpan.FromSeconds(30)) return;
        _lastLog = DateTime.UtcNow;
        AppLog.Write($"Screen output for {_screen.Name}: {message}");
    }

    public void Capture(Control? canvas)
    {
        if (canvas is null) return;
        if (_ndi is not null && !_ndi.Busy)
        {
            var frame = Frame.Rent(_ndiW * _ndiH * 4);
            Draw(canvas, ref _rtbNdi, frame, _ndiW, _ndiH, _ndiW, _ndiH);
            _ndi.Push(frame);
        }
        if (_deck is not null)
        {
            // The card always takes 1920×1080: fit the screen's shape inside, black around it.
            var scale = Math.Min(DeckLinkOut.Width / _cw, DeckLinkOut.Height / _ch);
            int fw = Math.Min(DeckLinkOut.Width, (int)Math.Round(_cw * scale)), fh = Math.Min(DeckLinkOut.Height, (int)Math.Round(_ch * scale));
            var frame = Frame.Rent(DeckLinkOut.Width * DeckLinkOut.Height * 4);
            Draw(canvas, ref _rtbDeck, frame, fw, fh, DeckLinkOut.Width, DeckLinkOut.Height);
            _deck.Push(frame);
        }
    }

    /// <summary>Draws the canvas at w×h into the middle of a frameW×frameH frame.</summary>
    private void Draw(Control canvas, ref RenderTargetBitmap? rtb, Frame frame, int w, int h, int frameW, int frameH)
    {
        if (rtb is null || rtb.PixelSize.Width != w || rtb.PixelSize.Height != h)
        {
            rtb?.Dispose();
            rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96.0 * w / _cw, 96.0 * h / _ch));
        }
        rtb.Render(canvas);
        if (w != frameW || h != frameH) Array.Clear(frame.Data);
        var x = (frameW - w) / 2;
        var y = (frameH - h) / 2;
        unsafe
        {
            fixed (byte* p = frame.Data)
                rtb.CopyPixels(new PixelRect(0, 0, w, h), (IntPtr)(p + ((long)y * frameW + x) * 4), frame.Data.Length - (y * frameW + x) * 4, frameW * 4);
        }
    }

    public void Dispose()
    {
        _ndi?.Dispose();
        _deck?.Dispose();
        _rtbNdi?.Dispose();
        _rtbDeck?.Dispose();
    }
}

/// <summary>Hands the newest frame to a sender on its own thread; older frames waiting are dropped.</summary>
internal sealed class LatestFrameWorker : IDisposable
{
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Action<PinnedFrame> _send;
    private readonly IDisposable? _owned;
    private volatile bool _stop;
    private volatile bool _busy;
    private Frame? _pending;

    public LatestFrameWorker(string name, Action<PinnedFrame> send, IDisposable? owned)
    {
        _send = send;
        _owned = owned;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>True while a frame is still being sent: drawing another now would be wasted.</summary>
    public bool Busy => _busy;

    public void Push(Frame frame)
    {
        Interlocked.Exchange(ref _pending, frame)?.Release();
        _wake.Set();
    }

    private void Run()
    {
        while (!_stop)
        {
            _wake.WaitOne(500);
            if (Interlocked.Exchange(ref _pending, null) is not { } f) continue;
            _busy = true;
            try
            {
                unsafe
                {
                    fixed (byte* p = f.Data) _send(new PinnedFrame((IntPtr)p));
                }
            }
            catch (Exception ex) { AppLog.Write($"{_thread.Name}: {ex.Message}"); }
            finally
            {
                f.Release();
                _busy = false;
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(1500);
        Interlocked.Exchange(ref _pending, null)?.Release();
        _owned?.Dispose();
    }
}

internal readonly record struct PinnedFrame(IntPtr Ptr);
