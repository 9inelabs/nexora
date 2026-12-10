using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>Breakers: videos the Live Output operator puts up instead of fading to black, and screen transitions.</summary>
public sealed partial class LiveServer
{
    private long _breakerShowId = DateTime.UtcNow.Ticks;

    /// <summary>A show of a breaker from the library, with its video's details from the media bin (null when either is gone).</summary>
    private BreakerShow? _lastShow;

    /// <remarks>
    /// The same breaker put up on several screens within a moment (All screens, or a macro) is one show, so the
    /// screens share one player: the picture stays in step and the sound plays once.
    /// </remarks>
    private BreakerShow? ShowOf(string? breakerId)
    {
        if (breakerId is null || _store.Breakers.FirstOrDefault(b => b.Id == breakerId) is not { } info) return null;
        if (_store.MediaBin.FirstOrDefault(m => m.File == info.File && m.Kind == MediaKind.Video) is not { } media) return null;
        if (_lastShow is { } last && last.Breaker == info && last.Media == media && DateTime.UtcNow - last.StartedUtc < TimeSpan.FromSeconds(2)) return last;
        return _lastShow = new BreakerShow(info, media, DateTime.UtcNow, ++_breakerShowId);
    }

    private void OnBreaker(Session s, BreakerCommand m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            if (_live.Screen(m.ScreenId) is not { } screen) return;
            BreakerShow? show = null;
            if (m.BreakerId is not null)
            {
                show = ShowOf(m.BreakerId);
                if (show is null)
                {
                    s.Send(new Notice("That breaker's video is no longer in the media bin.", true));
                    return;
                }
                if (screen.Kind == ScreenKind.Stage) return;
            }
            _live.SetBreaker(m.ScreenId, show);
            Persist();
            _log.Write($"{s.User.Name}: breaker {show?.Breaker.Name ?? "off"} on {screen.Name}");
        }
        BroadcastSnapshot();
    }

    private void OnStinger(Session s, StingerCommand m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            if (_live.Screen(m.ScreenId) is not { Kind: not ScreenKind.Stage } screen) return;
            var show = ShowOf(m.BreakerId);
            if (m.BreakerId is not null && show is not { SeeThrough: true })
            {
                s.Send(new Notice("Only a breaker with see-through parts can be a transition.", true));
                return;
            }
            _live.SetStinger(m.ScreenId, show);
            Persist();
            _log.Write($"{s.User.Name}: transition {show?.Breaker.Name ?? "off"} on {screen.Name}");
        }
        BroadcastSnapshot();
    }

    private void OnSaveBreakers(Session s, SaveBreakers m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            var videos = _store.MediaBin.Where(x => x.Kind == MediaKind.Video).Select(x => x.File).ToHashSet();
            var breakers = m.Breakers.Take(BreakerInfo.MaxBreakers)
                .Where(b => videos.Contains(b.File))
                .Select(b => b.Clamped() with { Id = string.IsNullOrWhiteSpace(b.Id) ? "brk-" + Guid.NewGuid().ToString("N")[..10] : Cut(b.Id, 40) })
                .DistinctBy(b => b.Id)
                .ToList();
            _store.Breakers = breakers;
            _live.UpdateBreakers(breakers, _store.MediaBin);
            Persist();
        }
        LibraryChanged();
        BroadcastSnapshot();
    }

    /// <summary>After the media bin changed: breakers on screen follow their videos, and come down if a video went.</summary>
    private void RefreshBreakers()
    {
        _live.UpdateBreakers(_store.Breakers, _store.MediaBin);
    }
}
