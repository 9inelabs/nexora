using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>Multi-view layouts: two or more terminals on one screen, each in its own box.</summary>
public sealed partial class LiveServer
{
    private void OnLayout(Session s, LayoutCommand m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            if (_live.Screen(m.ScreenId) is not { } screen) return;
            if (screen.Kind == ScreenKind.Stage)
            {
                s.Send(new Notice("Layouts are for the audience screens and Broadcast, not the Stage Monitor.", true));
                return;
            }
            var layout = m.Layout?.Clamped();
            // A box can only hold a terminal the Live Output PC knows; one terminal fills one box.
            if (layout is not null)
            {
                var used = new HashSet<string>();
                layout = layout with
                {
                    Slots = layout.Slots.Select(x =>
                        x.SourceKey is { } key && _live.Source(key) is not null && used.Add(key) ? x : x with { SourceKey = null }).ToList(),
                };
            }
            _live.SetLayout(m.ScreenId, layout);
            Persist();
            _log.Write($"{s.User.Name}: layout {layout?.Layout.Name ?? "off"} on {screen.Name}");
        }
        BroadcastSnapshot();
    }
}
