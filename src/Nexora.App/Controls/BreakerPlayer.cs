using Avalonia.Threading;
using LibVLCSharp.Shared;
using Nexora.App.Services;
using Nexora.Core.Config;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// Plays breakers in the output windows. One player per breaker show, shared by every window showing it (the
/// audience screen and the Broadcast), so they stay in step and the sound plays once. A transition (stinger) gets a
/// fresh player each time it plays.
/// </summary>
public static class BreakerPlayer
{
    private sealed class Run
    {
        public required VlcFeed Feed;
        public required string Key;
        public required BreakerShow Show;
        public required bool Once;
        public bool Restarting;
    }

    private static readonly Dictionary<VideoFeed, Run> Runs = new();
    private static DispatcherTimer? _timer;
    private static (long Id, DateTime At, string Key)? _lastStinger;

    public static string Key(BreakerShow show) => "breaker:" + show.Id;

    /// <summary>The player for a breaker on screen, started at once.</summary>
    public static VideoFeed Acquire(BreakerShow show) => VideoFeeds.Acquire(Key(show), () => Open(show, Key(show), once: false));

    public static void Release(BreakerShow show) => VideoFeeds.Release(Key(show));

    /// <summary>
    /// The player for one play of a transition. Windows asking within a moment of each other (the audience screen and
    /// the Broadcast, for the same send) share it.
    /// </summary>
    public static (VideoFeed Feed, string Key) AcquireStinger(BreakerShow show)
    {
        var now = DateTime.UtcNow;
        string key;
        if (_lastStinger is { } last && last.Id == show.Id && now - last.At < TimeSpan.FromMilliseconds(400) && VideoFeeds.Peek(last.Key) is not null)
            key = last.Key;
        else
        {
            key = $"stinger:{show.Id}:{now.Ticks}";
            _lastStinger = (show.Id, now, key);
        }
        return (VideoFeeds.Acquire(key, () => Open(show, key, once: true)), key);
    }

    private static VideoFeed Open(BreakerShow show, string key, bool once)
    {
        // Players closed since (their screens moved on) are forgotten.
        foreach (var gone in Runs.Where(r => VideoFeeds.Peek(r.Value.Key) != r.Key).Select(r => r.Key).ToList()) Runs.Remove(gone);
        var file = show.PlayFile;
        if (file.Contains('/') || file.Contains('\\') || file.Contains("..")) return new MissingFeed("This breaker's file name is not allowed.");
        var path = Path.Combine(AppPaths.VideosDir, file);
        if (!File.Exists(path)) return new MissingFeed("The breaker's video is missing on this PC: " + file);
        try
        {
            var b = show.Breaker;
            var options = new List<string>();
            // A whole-video loop is the player's own repeat (no gap). The other endings are watched below.
            if (!once && b.End == BreakerEnd.Loop) options.Add(":input-repeat=65535");
            var feed = show.SeeThrough ? VlcFeed.PackedAlpha(path, options) : new VlcFeed(path, options);
            feed.UseAudioDevice(b.AudioDevice);
            feed.Player.Mute = !b.Sound;
            feed.Volume = b.Volume;
            feed.Play();
            var run = new Run { Feed = feed, Key = key, Show = show, Once = once };
            Runs[feed] = run;
            feed.Ended += () => Dispatcher.UIThread.Post(() => OnEnded(run));
            if (!once && b.End == BreakerEnd.IntroThenLoop)
            {
                _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Watch());
                _timer.Start();
            }
            return feed;
        }
        catch (Exception ex)
        {
            AppLog.Write("Breaker: " + ex.Message);
            return new MissingFeed(ex.Message);
        }
    }

    /// <summary>The end of the video: a breaker that loops part of itself goes back to its loop point; anything else holds its last picture.</summary>
    private static void OnEnded(Run run)
    {
        if (run.Once || run.Show.Breaker.End != BreakerEnd.IntroThenLoop || run.Restarting || VideoFeeds.Peek(run.Key) != run.Feed) return;
        run.Restarting = true;
        var from = (long)(run.Show.Breaker.LoopFrom * 1000);
        _ = Task.Run(() =>
        {
            try
            {
                run.Feed.Player.Stop();
                run.Feed.Player.Play();
                run.Feed.Player.Time = from;
            }
            catch (Exception ex) { AppLog.Write("Breaker loop: " + ex.Message); }
            finally { Dispatcher.UIThread.Post(() => run.Restarting = false); }
        });
    }

    /// <summary>Jumps back to the loop point just before the end, so the loop has no gap.</summary>
    private static void Watch()
    {
        var any = false;
        foreach (var run in Runs.Values)
        {
            if (run.Once || run.Show.Breaker.End != BreakerEnd.IntroThenLoop || run.Restarting || VideoFeeds.Peek(run.Key) != run.Feed) continue;
            any = true;
            var p = run.Feed.Player;
            var length = p.Length > 0 ? p.Length : (long)(run.Show.Media.DurationSeconds * 1000);
            var from = (long)(run.Show.Breaker.LoopFrom * 1000);
            if (length <= 0 || from >= length - 200) continue;
            if (p.IsPlaying && p.Time >= length - 90) p.Time = from;
        }
        if (!any) _timer?.Stop();
    }
}
