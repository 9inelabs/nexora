using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>Looks, props and audience messages: the Live Output operator's own layers.</summary>
public sealed partial class LiveServer
{
    private long _messageId;

    private static string Cut(string? s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..max] : t;

    private void OnProp(Session s, PropCommand m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            if (_store.Props.FirstOrDefault(p => p.Id == m.PropId) is not { } prop) return;
            _live.SetProp(m.ScreenId, prop, m.On);
            Persist();
            _log.Write($"{s.User.Name}: prop {prop.Name} {(m.On ? "on" : "off")} on {_live.Screen(m.ScreenId)?.Name}");
        }
        BroadcastSnapshot();
    }

    private void OnAudienceMessage(Session s, AudienceMessage m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            var show = m.Show;
            if (show is not null)
            {
                var text = Cut(show.Text, 300);
                if (text.Length == 0) return;
                // The server keeps the time: a PC with a wrong clock cannot make a message hide early or never.
                var minutes = _store.Messages.FirstOrDefault(t => t.Id == show.TemplateId)?.ShowMinutes ?? 0;
                show = show with { Text = text, UntilUtc = minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes) : null, Id = ++_messageId };
            }
            _live.SetMessage(m.ScreenId, show);
            Persist();
            _log.Write($"{s.User.Name}: message {(show is null ? "off" : $"\"{show.Text}\"")} on {_live.Screen(m.ScreenId)?.Name}");
        }
        BroadcastSnapshot();
    }

    private void OnSaveProps(Session s, SaveProps m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        var props = m.Props.Take(100)
            .Where(p => p.File.Length > 0 && !p.File.Contains('/') && !p.File.Contains('\\') && !p.File.Contains(".."))
            .Select(p => p with
            {
                Id = string.IsNullOrWhiteSpace(p.Id) ? "prop-" + Guid.NewGuid().ToString("N")[..10] : Cut(p.Id, 40),
                Name = Cut(p.Name, 80) is { Length: > 0 } n ? n : "Prop",
                SizePercent = Math.Clamp(p.SizePercent, 3, 100),
                Opacity = Math.Clamp(p.Opacity, 5, 100),
            })
            .ToList();
        lock (_gate)
        {
            _store.Props = props;
            _live.UpdateProps(props);
            Persist();
        }
        LibraryChanged();
        BroadcastSnapshot();
    }

    private void OnSaveMessages(Session s, SaveMessages m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        _store.Messages = m.Messages.Take(100)
            .Where(t => !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => t with
            {
                Id = string.IsNullOrWhiteSpace(t.Id) ? "msg-" + Guid.NewGuid().ToString("N")[..10] : Cut(t.Id, 40),
                Name = Cut(t.Name, 80) is { Length: > 0 } n ? n : Cut(t.Text, 40),
                Text = Cut(t.Text, 300),
                ShowMinutes = Math.Clamp(t.ShowMinutes, 0, 240),
            })
            .ToList();
        LibraryChanged();
    }

    private void OnSaveLooks(Session s, SaveLooks m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        var looks = m.Looks.Where(l => l.Id != Look.NormalId).Take(30)
            .Select(l => l with
            {
                Id = string.IsNullOrWhiteSpace(l.Id) ? "look-" + Guid.NewGuid().ToString("N")[..10] : Cut(l.Id, 40),
                Name = Cut(l.Name, 60) is { Length: > 0 } n ? n : "Look",
                Screens = l.Screens.Select(x => x with { Hidden = x.Hidden.Where(Look.Switchable.Contains).Distinct().ToList() }).ToList(),
            })
            .ToList();
        lock (_gate)
        {
            _store.Looks = looks;
            // The Look on screen follows its edits; a deleted one goes back to Normal.
            if (_live.Look.Id != Look.NormalId) _live.SetLook(looks.FirstOrDefault(l => l.Id == _live.Look.Id));
            Persist();
        }
        LibraryChanged();
        BroadcastSnapshot();
    }

    private void OnSetLook(Session s, SetLook m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            var look = m.LookId is null or Look.NormalId ? Look.Normal : _store.Looks.FirstOrDefault(l => l.Id == m.LookId);
            if (look is null) return;
            _live.SetLook(look);
            Persist();
            _log.Write($"{s.User.Name}: Look {look.Name}");
        }
        BroadcastSnapshot();
    }
}
