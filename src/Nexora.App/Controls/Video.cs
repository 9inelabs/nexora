using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Nexora.App.Services;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// A live picture (a video file, a capture card, an NDI stream). Frames arrive on a background thread,
/// are copied once, and every <see cref="VideoView"/> showing the feed draws the same bitmap, so the
/// audience screen, the Broadcast picture and the recording all share one decoder.
/// </summary>
public abstract class VideoFeed : IDisposable
{
    private readonly object _gate = new();
    private byte[]? _back;
    private int _bw, _bh;
    private bool _dirty;
    private int _posted;

    public WriteableBitmap? Bitmap { get; private set; }
    public DateTime LastFrameUtc { get; private set; }
    public string? Problem { get; protected set; }
    public bool HasSignal => DateTime.UtcNow - LastFrameUtc < TimeSpan.FromSeconds(2);

    /// <summary>The frames carry see-through parts (premultiplied BGRA), so what is underneath shows through.</summary>
    public bool SeeThrough { get; protected set; }

    /// <summary>Raised on the UI thread after a new frame was copied into <see cref="Bitmap"/>.</summary>
    public event Action? Updated;

    /// <summary>Called from the decoder's thread with one BGRA (or BGRX) frame.</summary>
    protected unsafe void Publish(IntPtr data, int width, int height, int stride)
    {
        if (width <= 0 || height <= 0 || data == IntPtr.Zero) return;
        lock (_gate)
        {
            var size = width * height * 4;
            if (_back is null || _back.Length != size) _back = new byte[size];
            fixed (byte* dst = _back)
            {
                if (stride == width * 4) Buffer.MemoryCopy((void*)data, dst, size, size);
                else
                    for (var y = 0; y < height; y++)
                        Buffer.MemoryCopy((byte*)data + (long)y * stride, dst + (long)y * width * 4, width * 4, width * 4);
            }
            _bw = width;
            _bh = height;
            _dirty = true;
        }
        LastFrameUtc = DateTime.UtcNow;
        if (Interlocked.Exchange(ref _posted, 1) == 0) Dispatcher.UIThread.Post(Flush, DispatcherPriority.Render);
    }

    private unsafe void Flush()
    {
        Interlocked.Exchange(ref _posted, 0);
        lock (_gate)
        {
            if (!_dirty || _back is null) return;
            _dirty = false;
            if (Bitmap is null || Bitmap.PixelSize.Width != _bw || Bitmap.PixelSize.Height != _bh)
                Bitmap = new WriteableBitmap(new PixelSize(_bw, _bh), new Vector(96, 96), PixelFormat.Bgra8888, SeeThrough ? AlphaFormat.Premul : AlphaFormat.Opaque);
            using var fb = Bitmap.Lock();
            fixed (byte* src = _back)
            {
                var row = _bw * 4;
                if (fb.RowBytes == row) Buffer.MemoryCopy(src, (void*)fb.Address, (long)row * _bh, (long)row * _bh);
                else
                    for (var y = 0; y < _bh; y++)
                        Buffer.MemoryCopy(src + (long)y * row, (byte*)fb.Address + (long)y * fb.RowBytes, row, row);
            }
        }
        Updated?.Invoke();
    }

    /// <summary>A small JPEG of the latest picture (for previews on other PCs), or null before the first frame.</summary>
    public byte[]? SnapshotJpeg(int width = 480, int quality = 72)
    {
        byte[] copy;
        int w, h;
        lock (_gate)
        {
            if (_back is null || _bw <= 0) return null;
            copy = (byte[])_back.Clone();
            w = _bw;
            h = _bh;
        }
        try
        {
            var info = new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque);
            using var src = new SkiaSharp.SKBitmap(info);
            Marshal.Copy(copy, 0, src.GetPixels(), Math.Min(copy.Length, info.BytesSize));
            var tw = Math.Min(width, w);
            var th = Math.Max(2, (int)Math.Round((double)h * tw / w));
            using var small = tw == w ? null : src.Resize(new SkiaSharp.SKImageInfo(tw, th, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque), SkiaSharp.SKFilterQuality.Medium);
            using var img = SkiaSharp.SKImage.FromBitmap(small ?? src);
            using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, quality);
            return data?.ToArray();
        }
        catch (Exception) { return null; }
    }

    public abstract void Dispose();
}

/// <summary>Shared, reference-counted feeds: the same key gives the same decoder.</summary>
public static class VideoFeeds
{
    private sealed class Entry(VideoFeed feed)
    {
        public VideoFeed Feed { get; } = feed;
        public int Count;
        public IDisposable? Release;
    }

    private static readonly Dictionary<string, Entry> All = new();

    public static VideoFeed Acquire(string key, Func<VideoFeed> create)
    {
        if (!All.TryGetValue(key, out var e))
        {
            e = new Entry(create());
            All[key] = e;
        }
        e.Count++;
        e.Release?.Dispose();
        e.Release = null;
        return e.Feed;
    }

    /// <summary>Lets go of a feed. It closes a few seconds later, so a screen rebuild does not restart a video.</summary>
    public static void Release(string key)
    {
        if (!All.TryGetValue(key, out var e)) return;
        e.Count--;
        if (e.Count > 0) return;
        e.Release = DispatcherTimer.RunOnce(() =>
        {
            if (e.Count > 0 || !All.TryGetValue(key, out var cur) || cur != e) return;
            All.Remove(key);
            try { e.Feed.Dispose(); } catch (Exception ex) { AppLog.Write("Video close: " + ex.Message); }
        }, TimeSpan.FromSeconds(3));
    }

    public static VideoFeed? Peek(string key) => All.TryGetValue(key, out var e) ? e.Feed : null;
}

/// <summary>Draws a feed, filling the area (cropping) or fitting inside it.</summary>
public sealed class VideoView : Control
{
    public static readonly StyledProperty<VideoFeed?> FeedProperty = AvaloniaProperty.Register<VideoView, VideoFeed?>(nameof(Feed));

    private VideoFeed? _feed;

    public bool Fill { get; set; } = true;

    /// <summary>Draw no black behind the picture: a see-through video shows what is underneath.</summary>
    public bool SeeThrough { get; set; }

    /// <summary>Draw nothing (not black) until a frame arrives, so what is underneath shows.</summary>
    public bool ClearWhenEmpty { get; set; }

    public VideoFeed? Feed
    {
        get => GetValue(FeedProperty);
        set => SetValue(FeedProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FeedProperty) return;
        if (_feed is not null) _feed.Updated -= InvalidateVisual;
        _feed = change.GetNewValue<VideoFeed?>();
        if (_feed is not null && this.IsAttachedToVisualTree()) _feed.Updated += InvalidateVisual;
        _faded = false;
        Opacity = 1;
        InvalidateVisual();
    }

    /// <summary>
    /// When the picture stops (a cable or the network drops), hold the last frame for this long, then fade
    /// to whatever is underneath. Zero keeps the last frame for ever.
    /// </summary>
    public TimeSpan HoldOnLoss { get; set; } = TimeSpan.FromSeconds(4);

    private DispatcherTimer? _watch;
    private bool _faded;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_feed is not null) { _feed.Updated -= InvalidateVisual; _feed.Updated += InvalidateVisual; }
        Transitions ??= [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(800) }];
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Watch());
        _watch.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_feed is not null) _feed.Updated -= InvalidateVisual;
        _watch?.Stop();
        _watch = null;
    }

    private void Watch()
    {
        if (_feed is null || HoldOnLoss <= TimeSpan.Zero || _feed.Bitmap is null) return;
        var lost = DateTime.UtcNow - _feed.LastFrameUtc > TimeSpan.FromSeconds(2) + HoldOnLoss;
        if (lost == _faded) return;
        _faded = lost;
        Opacity = lost ? 0 : 1;
    }

    public override void Render(DrawingContext context)
    {
        var bmp = _feed?.Bitmap;
        var bounds = new Rect(Bounds.Size);
        if (bmp is null && (ClearWhenEmpty || SeeThrough)) return;
        if (!SeeThrough) context.FillRectangle(Brushes.Black, bounds);
        if (bmp is null) return;
        var src = new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height);
        var scale = Fill
            ? Math.Max(bounds.Width / src.Width, bounds.Height / src.Height)
            : Math.Min(bounds.Width / src.Width, bounds.Height / src.Height);
        var w = src.Width * scale;
        var h = src.Height * scale;
        var dest = new Rect((bounds.Width - w) / 2, (bounds.Height - h) / 2, w, h);
        using (context.PushClip(bounds))
            context.DrawImage(bmp, src, dest);
    }
}

/// <summary>Video through LibVLC: files, capture cards (DirectShow on Windows) and network streams.</summary>
public sealed class VlcFeed : VideoFeed
{
    private static LibVLC? _vlc;
    private static readonly object Init = new();
    private static string? _initProblem;

    private readonly MediaPlayer _player;
    private Media? _media;
    private readonly MediaPlayer.LibVLCVideoFormatCb _format;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanup;
    private readonly MediaPlayer.LibVLCVideoLockCb _lock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _display;
    private IntPtr _buffer;
    private int _w, _h;
    private uint _srcW, _srcH;
    private bool _disposed;

    /// <summary>LibVLC, started once. Null (with <see cref="InitProblem"/>) when it cannot load on this PC.</summary>
    public static LibVLC? Vlc
    {
        get
        {
            lock (Init)
            {
                if (_vlc is not null || _initProblem is not null) return _vlc;
                try
                {
                    LibVLCSharp.Shared.Core.Initialize();
                    _vlc = new LibVLC("--no-video-title-show", "--no-osd", "--quiet", "--no-snapshot-preview", "--aout=" + (OperatingSystem.IsWindows() ? "mmdevice" : "any"));
                }
                catch (Exception ex)
                {
                    _initProblem = "Video playback is not available: " + ex.Message;
                    AppLog.Write(_initProblem);
                }
                return _vlc;
            }
        }
    }

    public static string? InitProblem => _initProblem;

    public MediaPlayer Player => _player;

    /// <param name="mrl">A file path, or a URL such as dshow:// for a capture card.</param>
    /// <param name="options">LibVLC media options (":dshow-vdev=Camera 1", ":input-repeat=65535").</param>
    public VlcFeed(string mrl, IEnumerable<string>? options = null, bool mute = false, int maxWidth = 1920, int maxHeight = 1080)
        : this(MakeMedia(mrl, options), mute, maxWidth, maxHeight) { }

    /// <summary>
    /// A packed see-through video (picture on the left, mask on the right, as NEXORA makes them): each frame is put
    /// back together into one see-through picture as it arrives.
    /// </summary>
    public static VlcFeed PackedAlpha(string mrl, IEnumerable<string>? options = null, bool mute = false)
    {
        var feed = new VlcFeed(MakeMedia(mrl, options), mute, 3840, 1080, packed: true);
        return feed;
    }

    private readonly bool _packed;
    private IntPtr _unpacked;
    private int _unpackedSize;

    /// <summary>A player with nothing open yet (a stream whose address is still being read): see <see cref="Open"/>.</summary>
    public VlcFeed(bool mute = false, int maxWidth = 1920, int maxHeight = 1080) : this(null, mute, maxWidth, maxHeight) { }

    private static Media MakeMedia(string mrl, IEnumerable<string>? options)
    {
        var vlc = Vlc ?? throw new InvalidOperationException(_initProblem ?? "Video playback is not available.");
        var media = mrl.Contains("://") ? new Media(vlc, mrl, FromType.FromLocation) : new Media(vlc, mrl, FromType.FromPath);
        foreach (var o in options ?? []) media.AddOption(o);
        return media;
    }

    private VlcFeed(Media? media, bool mute, int maxWidth, int maxHeight, bool packed = false)
    {
        var vlc = Vlc ?? throw new InvalidOperationException(_initProblem ?? "Video playback is not available.");
        _packed = packed;
        SeeThrough = packed;
        _media = media;
        _player = media is null ? new MediaPlayer(vlc) : new MediaPlayer(media);
        _player.EnableHardwareDecoding = true;
        if (mute) _player.Mute = true;

        _format = (ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines) =>
        {
            // Ask for 32-bit BGRA at the source size, no larger than full HD.
            Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
            // LibVLC sometimes asks again for the same picture a few lines taller (1280x738 for 720p), which would
            // stretch it: keep the size it gave first unless the picture really changed (a stream switching quality).
            if (_srcW == width && _srcH > 0 && Math.Abs((double)height - _srcH) / _srcH < 0.04) height = _srcH;
            else { _srcW = width; _srcH = height; }
            double w = width, h = height;
            var s = Math.Min(1, Math.Min(maxWidth / Math.Max(1, w), maxHeight / Math.Max(1, h)));
            width = (uint)Math.Max(2, Math.Round(w * s / 2) * 2);
            height = (uint)Math.Max(2, Math.Round(h * s / 2) * 2);
            _w = (int)width;
            _h = (int)height;
            pitches = width * 4;
            lines = height;
            if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
            _buffer = Marshal.AllocHGlobal((int)(pitches * lines));
            return 1;
        };
        _cleanup = (ref IntPtr opaque) =>
        {
            if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            if (_unpacked != IntPtr.Zero) Marshal.FreeHGlobal(_unpacked);
            _unpacked = IntPtr.Zero;
            _unpackedSize = 0;
        };
        _lock = (IntPtr opaque, IntPtr planes) =>
        {
            Marshal.WriteIntPtr(planes, _buffer);
            return IntPtr.Zero;
        };
        _display = (IntPtr opaque, IntPtr picture) =>
        {
            if (_disposed) return;
            if (_packed) PublishUnpacked();
            else Publish(_buffer, _w, _h, _w * 4);
        };
        _player.SetVideoFormatCallbacks(_format, _cleanup);
        _player.SetVideoCallbacks(_lock, null, _display);
        _player.EncounteredError += (_, _) => Problem = "This video could not be played.";
        _player.EndReached += (_, _) => Ended?.Invoke();
    }

    /// <summary>Puts a packed frame (picture | mask) back together as one premultiplied see-through picture.</summary>
    private unsafe void PublishUnpacked()
    {
        var w = _w / 2;
        var h = _h;
        if (w <= 0 || h <= 0 || _buffer == IntPtr.Zero) return;
        var size = w * h * 4;
        if (_unpackedSize != size)
        {
            if (_unpacked != IntPtr.Zero) Marshal.FreeHGlobal(_unpacked);
            _unpacked = Marshal.AllocHGlobal(size);
            _unpackedSize = size;
        }
        Nexora.Core.Model.SeeThrough.Unpack(new ReadOnlySpan<byte>((byte*)_buffer, _w * 4 * h), _w * 4, new Span<byte>((byte*)_unpacked, size), w, h);
        Publish(_unpacked, w, h, w * 4);
    }

    /// <summary>The file reached its end (raised on LibVLC's thread: never call the player from it).</summary>
    public event Action? Ended;

    public void Play() => _player.Play();

    private MediaAdjust? _adjust;

    /// <summary>Brightness, contrast and saturation from the media inspector, through VLC's adjust filter.</summary>
    public void SetAdjust(MediaAdjust? a)
    {
        var colour = a is { HasColour: true } ? a : null;
        if (colour == _adjust) return;
        _adjust = colour;
        try
        {
            if (colour is null) { _player.SetAdjustInt(VideoAdjustOption.Enable, 0); return; }
            var (b, c, s) = colour.Vlc();
            _player.SetAdjustInt(VideoAdjustOption.Enable, 1);
            _player.SetAdjustFloat(VideoAdjustOption.Brightness, b);
            _player.SetAdjustFloat(VideoAdjustOption.Contrast, c);
            _player.SetAdjustFloat(VideoAdjustOption.Saturation, s);
        }
        catch (Exception ex) { AppLog.Write("Video colour: " + ex.Message); }
    }

    /// <summary>
    /// Opens another address on the same player and plays it (a stream reconnecting). The screens keep this feed and
    /// its last picture, so nothing flashes. May block while LibVLC stops the old one: never on the UI thread.
    /// </summary>
    public void Open(string mrl, IEnumerable<string>? options = null)
    {
        if (_disposed) return;
        var media = MakeMedia(mrl, options);
        var old = _media;
        try { _player.Stop(); } catch { }
        _player.Media = media;
        _media = media;
        Problem = null;
        old?.Dispose();
        _player.Play();
    }

    public void Pause() => _player.SetPause(true);

    public void Resume() => _player.SetPause(false);

    /// <summary>Seconds into the video.</summary>
    public double Time => Math.Max(0, _player.Time / 1000.0);

    public void Seek(double seconds)
    {
        if (_player.IsSeekable) _player.Time = (long)(seconds * 1000);
    }

    public int Volume
    {
        get => _player.Volume;
        set => _player.Volume = Math.Clamp(value, 0, 125);
    }

    /// <summary>Plays the sound through a named output (as listed by <see cref="AudioOutputs"/>).</summary>
    public void UseAudioDevice(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return;
        try
        {
            var dev = _player.AudioOutputDeviceEnum.FirstOrDefault(d => d.Description == description);
            if (dev.DeviceIdentifier is { } id) _player.SetOutputDevice(id);
        }
        catch (Exception ex) { AppLog.Write("Audio device: " + ex.Message); }
    }

    public static IReadOnlyList<string> AudioOutputs()
    {
        try
        {
            if (Vlc is not { } vlc) return [];
            using var mp = new MediaPlayer(vlc);
            return mp.AudioOutputDeviceEnum.Select(d => d.Description).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().ToList();
        }
        catch { return []; }
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var p = _player;
        var m = _media;
        // Stopping LibVLC can take a moment: never on the UI thread.
        Task.Run(() =>
        {
            try { p.Stop(); } catch { }
            p.Dispose();
            m?.Dispose();
        });
    }
}

/// <summary>
/// Keeps each playing video in step with the Live Output PC's clock: started, paused, moved and
/// looped from the <see cref="MediaPlay"/> state alone, so every output window shows the same frame.
/// There is one decoder per file, and it stays open across play, pause, restart and loop. The file the operator
/// has picked is opened ahead of time (<see cref="Preload"/>), paused on its first frame, so Play is instant.
/// </summary>
public static class MediaSync
{
    private sealed class Track
    {
        public required VlcFeed Feed;
        public required string File;
        public MediaPlay? Play;
        public long Id;
        public bool Started;
        public bool Restarting;
        /// <summary>For a live stream: what pulls it and reconnects it.</summary>
        public LiveStream? Live;
        /// <summary>Screens showing it now (a preload alone holds none).</summary>
        public int Holders;
    }

    private static readonly Dictionary<string, Track> Tracks = new();
    private static readonly Dictionary<VideoFeed, LiveStream> Streams = new();
    private static DispatcherTimer? _timer;
    private static string? _preloaded;

    public static string Key(string file) => "media:" + file;
    public static string Key(MediaPlay p) => Key(p.Media.File);

    /// <summary>The preloaded file, once its first frame (or, for sound, its start) is ready.</summary>
    public static string? Ready =>
        _preloaded is { } f && Tracks.TryGetValue(f, out var t) && t.Started
        && (t.Live is { } ls ? ls.Ok : t.Feed.Bitmap is not null || t.Feed.Player.IsPlaying || IsSound(f)) ? f : null;

    /// <summary>The live stream open now: the one on the screens, else the picked one.</summary>
    public static StreamStatus? StreamNow
    {
        get
        {
            var live = Tracks.Values.Where(t => t.Live is not null).ToList();
            var t = live.FirstOrDefault(x => x.Holders > 0) ?? live.FirstOrDefault(x => x.File == _preloaded);
            return t?.Live?.Status;
        }
    }

    private static string PathOf(string file) => Path.Combine(Nexora.Core.Config.AppPaths.VideosDir, file);

    private static bool IsSound(string file) => Nexora.Server.LiveServer.MediaKindOf(file) == MediaKind.Audio;

    private static VideoFeed Open(string file, MediaInfo? info = null)
    {
        if (info is { IsStream: true })
        {
            if (info.Stream is null) return new MissingFeed("This stream has no link.");
            try
            {
                var ls = new LiveStream(info);
                Streams[ls.Feed] = ls;
                return ls.Feed;
            }
            catch (Exception ex) { return new MissingFeed(ex.Message); }
        }
        var path = PathOf(file);
        if (!File.Exists(path)) return new MissingFeed("The video file is missing on this PC: " + file);
        try { return new VlcFeed(path); }
        catch (Exception ex) { return new MissingFeed(ex.Message); }
    }

    /// <summary>
    /// Opens this file now and holds it, silent and paused on its first frame, until it is played or another file is
    /// picked. Pictures are decoded into the picture cache instead.
    /// </summary>
    public static void Preload(string? file, MediaInfo? stream = null)
    {
        if (file == _preloaded)
        {
            if (stream is not null && file is not null && Tracks.TryGetValue(file, out var same)) same.Live?.Change(stream);
            return;
        }
        if (_preloaded is { } old) VideoFeeds.Release(Key(old));
        _preloaded = null;
        if (file is null || file.Contains('/') || file.Contains('\\') || file.Contains("..")) return;
        if (stream is { IsStream: true })
        {
            _preloaded = file;
            var sf = VideoFeeds.Acquire(Key(file), () => Open(file, stream));
            if (sf is VlcFeed sv) Start(Ensure(file, sv, stream), null);
            return;
        }
        var kind = Nexora.Server.LiveServer.MediaKindOf(file);
        if (kind == MediaKind.Image)
        {
            if (File.Exists(PathOf(file))) _ = Task.Run(() => Thumbs.Get(PathOf(file)));
            return;
        }
        _preloaded = file;
        var feed = VideoFeeds.Acquire(Key(file), () => Open(file));
        if (feed is VlcFeed v) Start(Ensure(file, v), null);
    }

    /// <summary>The decoder for this play (shared by every window), started at the right place.</summary>
    public static VideoFeed Acquire(MediaPlay p)
    {
        var feed = VideoFeeds.Acquire(Key(p), () => Open(p.Media.File, p.Media));
        if (feed is VlcFeed v)
        {
            var t = Ensure(p.Media.File, v, p.Media);
            t.Holders++;
            Apply(t, p);
        }
        return feed;
    }

    public static void Release(MediaPlay p)
    {
        if (Tracks.TryGetValue(p.Media.File, out var t) && VideoFeeds.Peek(Key(p)) == t.Feed) t.Holders = Math.Max(0, t.Holders - 1);
        VideoFeeds.Release(Key(p));
    }

    private static Track Ensure(string file, VlcFeed feed, MediaInfo? info = null)
    {
        if (Tracks.TryGetValue(file, out var t) && t.Feed == feed)
        {
            if (info is { IsStream: true }) t.Live?.Change(info);
            return t;
        }
        t = new Track { Feed = feed, File = file, Live = Streams.GetValueOrDefault(feed) };
        Tracks[file] = t;
        var track = t;
        feed.Ended += () => Dispatcher.UIThread.Post(() =>
        {
            // A loop goes round at once; anything else holds its last frame until the layer is taken off.
            if (track.Live is null && track.Play is { Playing: true, Loop: true }) Restart(track);
        });
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Check());
        _timer.Start();
        return t;
    }

    private static void Start(Track t, MediaPlay? p)
    {
        if (t.Started) return;
        t.Started = true;
        if (t.Live is { } ls)
        {
            t.Feed.UseAudioDevice(p?.AudioDevice);
            t.Feed.Player.Mute = p is not { Playing: true, Muted: false };
            ls.Begin();
            return;
        }
        try
        {
            t.Feed.UseAudioDevice(p?.AudioDevice);
            t.Feed.Player.Mute = p is not { Playing: true, Muted: false };
            t.Feed.Play();
            if (p is not null && p.Position(DateTime.UtcNow) > 0.3) t.Feed.Seek(p.Position(DateTime.UtcNow));
        }
        catch (Exception ex) { AppLog.Write("Video: " + ex.Message); }
    }

    private static void Apply(Track t, MediaPlay p)
    {
        var fresh = t.Id != p.Id;
        var deviceChanged = t.Play?.AudioDevice != p.AudioDevice;
        t.Play = p;
        t.Id = p.Id;
        try
        {
            t.Feed.Volume = p.Volume;
            if (!t.Started)
            {
                Start(t, p);
                return;
            }
            if (deviceChanged) t.Feed.UseAudioDevice(p.AudioDevice);
            t.Feed.Player.Mute = !p.Playing || p.Muted;
            if (t.Live is { } ls)
            {
                // Live: no places to go to; pause holds the picture, play carries on (from live after a long pause).
                ls.SetPaused(!p.Playing);
                return;
            }
            var want = p.Position(DateTime.UtcNow);
            // A new play of an open file (Play after Cue, Restart, the same file again): go to its place now.
            if (fresh && Math.Abs(t.Feed.Time - want) > 0.3) t.Feed.Seek(want);
            if (p.Playing)
            {
                if (t.Feed.Player.State is VLCState.Ended or VLCState.Stopped) Restart(t);
                else t.Feed.Resume();
            }
        }
        catch (Exception ex) { AppLog.Write("Video: " + ex.Message); }
    }

    /// <summary>An ended player cannot resume; it is stopped and played again (off the UI thread: LibVLC may block).</summary>
    private static void Restart(Track t)
    {
        if (t.Restarting) return;
        t.Restarting = true;
        var feed = t.Feed;
        Task.Run(() =>
        {
            try
            {
                feed.Player.Stop();
                feed.Player.Play();
            }
            catch (Exception ex) { AppLog.Write("Video restart: " + ex.Message); }
            finally { t.Restarting = false; }
        });
    }

    private static void Check()
    {
        var now = DateTime.UtcNow;
        foreach (var (file, t) in Tracks.ToList())
        {
            if (VideoFeeds.Peek(Key(file)) != t.Feed)
            {
                Tracks.Remove(file);
                if (t.Live is { } gone)
                {
                    gone.Stop();
                    Streams.Remove(t.Feed);
                }
                continue;
            }
            if (t.Live is { } ls)
            {
                // A stream not on any screen but still picked keeps running silently, so it is live when played.
                if (t.Holders == 0 && t.Play is not null)
                {
                    t.Play = null;
                    t.Id = 0;
                    t.Feed.Player.Mute = true;
                    ls.SetPaused(false);
                }
                ls.Watch(now);
                continue;
            }
            if (t.Restarting || !t.Started) continue;
            try
            {
                var player = t.Feed.Player;
                if (t.Holders == 0 && t.Play is not null)
                {
                    // Taken off every screen but still picked: back to the start, silent and paused, ready again.
                    t.Play = null;
                    t.Id = 0;
                    player.Mute = true;
                    if (player.State is VLCState.Ended or VLCState.Stopped) { Restart(t); continue; }
                }
                if (t.Play is not { } p)
                {
                    // Preloaded: once the first frame is in, hold it there, silently.
                    if (player.IsPlaying && (t.Feed.Bitmap is not null || IsSound(file) || t.Feed.Time > 0.2))
                    {
                        t.Feed.Pause();
                        if (t.Feed.Time > 0.1) t.Feed.Seek(0);
                    }
                    continue;
                }
                var want = p.Position(now);
                var at = t.Feed.Time;
                if (!p.Playing)
                {
                    // Cued or paused: hold the frame at the chosen place, silently.
                    if (player.IsPlaying && at + 0.05 >= want) t.Feed.Pause();
                    else if (!player.IsPlaying && Math.Abs(at - want) > 0.5) t.Feed.Seek(want);
                    continue;
                }
                if (player.State is VLCState.Ended or VLCState.Stopped)
                {
                    if (p.Loop || p.Media.DurationSeconds <= 0 || want < p.Media.DurationSeconds - 0.5) Restart(t);
                    continue;
                }
                if (!player.IsPlaying) t.Feed.Resume();
                if (p.Media.DurationSeconds > 0 && want < p.Media.DurationSeconds - 1 && Math.Abs(at - want) > 0.75) t.Feed.Seek(want);
            }
            catch (Exception ex) { AppLog.Write("Video sync: " + ex.Message); }
        }
        if (Tracks.Count == 0) _timer?.Stop();
    }
}

/// <summary>A feed that never shows a picture, with the reason.</summary>
/// <summary>Video backgrounds behind Scripture and Lyrics: silent, looping for ever, one decoder per file.</summary>
public static class BackgroundLoops
{
    private static string Key(string file) => "loop:" + file;

    public static string? PathOf(string? file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Contains('/') || file.Contains('\\') || file.Contains("..")) return null;
        foreach (var dir in new[] { Nexora.Core.Config.AppPaths.BuiltInBackgroundsDir, Nexora.Core.Config.AppPaths.MediaDir, Nexora.Core.Config.AppPaths.VideosDir })
        {
            var p = Path.Combine(dir, file);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static VideoFeed Acquire(string file) => VideoFeeds.Acquire(Key(file), () =>
    {
        if (PathOf(file) is not { } path) return new MissingFeed("The background video is missing on this PC: " + file);
        try
        {
            var feed = new VlcFeed(path, [":input-repeat=65535", ":no-audio"], mute: true);
            feed.Play();
            return feed;
        }
        catch (Exception ex) { return new MissingFeed(ex.Message); }
    });

    public static void Release(string file) => VideoFeeds.Release(Key(file));
}

public sealed class MissingFeed : VideoFeed
{
    public MissingFeed(string problem) => Problem = problem;

    public override void Dispose() { }
}

/// <summary>Opens the picture a <see cref="CameraFeed"/> names: an NDI stream, a capture card or a test file.</summary>
public static class CameraFeeds
{
    public static string Key(CameraFeed c) => $"cam:{c.Kind}:{c.Source}";

    public static VideoFeed Acquire(CameraFeed c) => VideoFeeds.Acquire(Key(c), () => Open(c.Kind, c.Source));

    public static void Release(CameraFeed c) => VideoFeeds.Release(Key(c));

    public static VideoFeed Open(CameraSourceKind kind, string source)
    {
        try
        {
            switch (kind)
            {
                case CameraSourceKind.Ndi:
                    return new NdiFeed(source);
                case CameraSourceKind.Device:
                {
                    // DirectShow on Windows; video4linux elsewhere (for testing).
                    var f = OperatingSystem.IsWindows()
                        ? new VlcFeed("dshow://", [$":dshow-vdev={source}", ":dshow-adev=none", ":live-caching=150", ":dshow-fps=30"], mute: true)
                        : new VlcFeed("v4l2://" + source, [":live-caching=150"], mute: true);
                    f.Play();
                    return f;
                }
                default:
                {
                    var path = File.Exists(source) ? source : Path.Combine(Nexora.Core.Config.AppPaths.VideosDir, source);
                    if (!File.Exists(path)) return new MissingFeed("File not found: " + source);
                    var f = new VlcFeed(path, [":input-repeat=65535"], mute: true);
                    f.Play();
                    return f;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Camera: " + ex.Message);
            return new MissingFeed(ex.Message);
        }
    }

    /// <summary>Capture cards and webcams on this PC (DirectShow names on Windows).</summary>
    public static IReadOnlyList<string> Devices()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return DirectShow.VideoDevices();
            return Directory.Exists("/dev") ? Directory.GetFiles("/dev", "video*").OrderBy(x => x).ToList() : [];
        }
        catch (Exception ex)
        {
            AppLog.Write("Devices: " + ex.Message);
            return [];
        }
    }
}
