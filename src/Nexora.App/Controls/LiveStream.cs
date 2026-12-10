using LibVLCSharp.Shared;
using Nexora.App.Services;
using Nexora.Core.Config;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// One live stream on the Live Output PC (HQ's YouTube service, an HLS or RTMP feed). It reads the link with yt-dlp
/// when it is a page, opens it with a buffer, and keeps it going: if the pictures stop or the stream drops, it reads
/// the link again and reconnects (after 1, 2, 3, then every 5 seconds), on the same player, so the screens hold the
/// last picture instead of going black. Everything here runs on the UI thread except reading and opening.
/// </summary>
public sealed class LiveStream
{
    private CancellationTokenSource _cts = new();
    private bool _connecting;
    private bool _relink;
    private bool _stopped;
    private int _attempt;
    private DateTime _nextTry;
    private DateTime _openedAt;
    private DateTime _lastAlive;
    private DateTime _lastFrame;
    private long _lastTime;
    private DateTime _goodSince;
    private bool _paused;
    private DateTime _pausedAt;
    private int _buffering;
    private bool _hadPicture;
    private DateTime _lastSnapshot;
    private bool _snapshotBusy;

    public LiveStream(MediaInfo info)
    {
        Info = info;
        Feed = new VlcFeed(mute: true);
        Feed.Player.Buffering += (_, e) => _buffering = (int)Math.Round(e.Cache);
    }

    public MediaInfo Info { get; private set; }
    public VlcFeed Feed { get; }
    public string State { get; private set; } = "Connecting…";
    public bool Ok { get; private set; }
    public string? Problem { get; private set; }
    public int Reconnects { get; private set; }
    public bool Started { get; private set; }

    private LiveLink Source => Info.Stream ?? new LiveLink("");

    public StreamStatus Status => new(Info.File, State, Ok, Feed.Bitmap?.PixelSize.Height ?? 0, Reconnects, Problem);

    /// <summary>Starts pulling it (once).</summary>
    public void Begin()
    {
        if (Started) return;
        Started = true;
        Connect();
    }

    /// <summary>The link or its settings were changed in the bin: pull the new one.</summary>
    public void Change(MediaInfo info)
    {
        var relink = info.Stream != Info.Stream;
        Info = info;
        if (!relink || !Started) return;
        if (_connecting) { _relink = true; return; }
        _attempt = 0;
        _nextTry = default;
        Connect();
    }

    /// <summary>
    /// Pause holds the picture. Carrying on after more than a few seconds jumps back to live, because a church
    /// watching HQ wants what is happening now, not what was paused.
    /// </summary>
    public void SetPaused(bool paused)
    {
        if (paused == _paused) return;
        _paused = paused;
        if (paused)
        {
            _pausedAt = DateTime.UtcNow;
            try { Feed.Pause(); } catch { }
            return;
        }
        _lastAlive = DateTime.UtcNow;
        if (DateTime.UtcNow - _pausedAt > TimeSpan.FromSeconds(8)) Connect();
        else try { Feed.Resume(); } catch { }
    }

    public void Stop()
    {
        _stopped = true;
        _cts.Cancel();
    }

    private void Connect()
    {
        if (_stopped || _connecting) return;
        _connecting = true;
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var src = Source;
        var first = Reconnects == 0 && !_hadPicture;
        Ok = false;
        State = first ? "Connecting…" : $"Reconnecting (try {_attempt + 1})…";
        _ = Task.Run(async () =>
        {
            try
            {
                var (mrl, options, problem) = await PrepareAsync(src, ct);
                if (ct.IsCancellationRequested) return;
                if (problem is not null)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Drop(problem));
                    return;
                }
                Feed.Open(mrl!, options);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _openedAt = DateTime.UtcNow;
                    _lastAlive = _openedAt;
                    _lastTime = 0;
                    if (_paused) try { Feed.Pause(); } catch { }
                });
            }
            catch (Exception ex)
            {
                AppLog.Write("Stream: " + ex.Message);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Drop("The stream could not be opened: " + ex.Message));
            }
            finally
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _connecting = false;
                    if (!_relink) return;
                    _relink = false;
                    _attempt = 0;
                    _nextTry = default;
                    Connect();
                });
            }
        }, ct);
    }

    /// <summary>The address and player options for this stream: a page link is read with yt-dlp first.</summary>
    private async Task<(string? Mrl, List<string> Options, string? Problem)> PrepareAsync(LiveLink src, CancellationToken ct)
    {
        var options = new List<string>
        {
            $":network-caching={Math.Clamp(src.BufferMs, 300, 15000)}",
            ":http-reconnect",
            ":clock-jitter=0",
        };
        if (src.MaxHeight > 0) options.Add($":adaptive-maxheight={src.MaxHeight}");
        var url = src.Url.Trim();
        if (url.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase)) options.Add(":rtsp-tcp");
        if (!StreamLinks.NeedsReading(url)) return (url, options, null);

        Avalonia.Threading.Dispatcher.UIThread.Post(() => State = "Reading the link…");
        var r = await LinkReader.ReadAsync(url, src.MaxHeight, ct);
        if (!r.Ok && !ct.IsCancellationRequested && r.Problem is { } p && !p.Contains("not live yet") && !p.Contains("cannot reach"))
        {
            // Sites change often: a newer yt-dlp usually reads it again. Look for one (at most hourly) and try once more.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => State = "Checking for a newer yt-dlp…");
            if (await LinkReader.UpdateAsync(ifOlderThan: TimeSpan.FromHours(1))) r = await LinkReader.ReadAsync(url, src.MaxHeight, ct);
        }
        if (!r.Ok) return (null, options, r.Problem);
        // The player must look like the browser yt-dlp asked as, or YouTube's servers can refuse it (403).
        if (r.UserAgent is { } ua) options.Add(":http-user-agent=" + ua);
        if (r.Referer is { } referer) options.Add(":http-referrer=" + referer);
        if (r.Audio is { } audio) options.Add(":input-slave=" + audio);
        return (r.Video, options, null);
    }

    private void Drop(string reason)
    {
        if (_stopped) return;
        Ok = false;
        Problem = reason;
        _goodSince = default;
        _attempt++;
        Reconnects++;
        // Quick at first (most drops are a second or two), then every 5 s; after two minutes of trying, every 10 s.
        var wait = reason.Contains("not live yet") ? 15 : _attempt switch { 1 => 1, 2 => 2, 3 => 3, <= 24 => 5, _ => 10 };
        _nextTry = DateTime.UtcNow.AddSeconds(wait);
        AppLog.Write($"Stream {Info.Title}: {reason} Trying again in {wait} s.");
    }

    /// <summary>Called a few times a second: notices a stall or a drop and reconnects; keeps the state words fresh.</summary>
    public void Watch(DateTime now)
    {
        if (_stopped || !Started) return;
        if (_connecting) return;
        if (_nextTry != default)
        {
            var left = (int)Math.Ceiling((_nextTry - now).TotalSeconds);
            if (left <= 0)
            {
                _nextTry = default;
                Connect();
            }
            else State = $"{Problem} Trying again in {left} s.";
            return;
        }

        var player = Feed.Player;
        if (Feed.LastFrameUtc > _lastFrame)
        {
            _lastFrame = Feed.LastFrameUtc;
            _lastAlive = now;
            _hadPicture = true;
        }
        var t = player.Time;
        if (t > 0 && t != _lastTime)
        {
            _lastTime = t;
            _lastAlive = now;
        }
        if (_paused)
        {
            State = "Paused (carries on live)";
            return;
        }

        switch (player.State)
        {
            case VLCState.Error:
                Drop(_hadPicture ? "The stream stopped with an error." : "The link was read, but the player could not open the stream.");
                return;
            case VLCState.Ended or VLCState.Stopped when now - _openedAt > TimeSpan.FromSeconds(2):
                Drop("The stream ended or dropped.");
                return;
        }
        var patience = _hadPicture && now - _openedAt > TimeSpan.FromSeconds(20) ? TimeSpan.FromSeconds(12) : TimeSpan.FromSeconds(35);
        if (now - _lastAlive > patience)
        {
            Drop("No pictures are coming in.");
            return;
        }

        if (Feed.HasSignal && Feed.LastFrameUtc > _openedAt)
        {
            Ok = true;
            Problem = null;
            var h = Feed.Bitmap?.PixelSize.Height ?? 0;
            State = h > 0 ? $"Live · {h}p" : "Live";
            if (_goodSince == default) _goodSince = now;
            if (now - _goodSince > TimeSpan.FromSeconds(30)) _attempt = 0;
            Snapshot(now);
        }
        else if (player.State == VLCState.Playing && _hadPicture && Feed.Bitmap is null)
            State = "Live (sound only)";
        else
        {
            Ok = false;
            State = _buffering is > 0 and < 100 ? $"Buffering {_buffering} %" : _hadPicture ? "Waiting for pictures…" : "Opening…";
        }
    }

    /// <summary>
    /// Every two seconds, a small picture of the stream for the previews on other PCs (they fetch it like a thumbnail),
    /// so the Media operator sees HQ without pulling the stream twice.
    /// </summary>
    private void Snapshot(DateTime now)
    {
        if (_snapshotBusy || now - _lastSnapshot < TimeSpan.FromSeconds(2)) return;
        _lastSnapshot = now;
        _snapshotBusy = true;
        var file = Info.File;
        _ = Task.Run(() =>
        {
            try
            {
                if (Feed.SnapshotJpeg() is not { } jpg) return;
                var path = Path.Combine(AppPaths.VideosDir, SnapshotName(file));
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, jpg);
                File.Move(tmp, path, true);
            }
            catch (Exception) { }
            finally { _snapshotBusy = false; }
        });
    }

    /// <summary>The preview picture's file name in the videos folder (served like a thumbnail).</summary>
    public static string SnapshotName(string file) => file + ".jpg";
}
