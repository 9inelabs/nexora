using System.Text.Json;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>
/// Macros (one button, several actions), MIDI triggers and the remote settings. A macro runs here, on the
/// Live Output PC, step by step, with the rights of whoever started it: the same checks as pressing each button.
/// </summary>
public sealed partial class LiveServer
{
    private void HandleMacros(Session s, Message msg)
    {
        switch (msg)
        {
            case SaveMacros m: OnSaveMacros(s, m); break;
            case RunMacro m: _ = RunAndReportAsync(s, m.MacroId); break;
            case SaveMidiTriggers m: OnSaveMidiTriggers(s, m); break;
            case SaveRemoteSettings m: OnSaveRemoteSettings(s, m); break;
        }
    }

    /// <summary>Runs a macro for a PC and tells that PC what did not work (all at once, after the last step).</summary>
    private async Task RunAndReportAsync(Session s, string macroId)
    {
        try
        {
            var problems = await RunMacroAsync(s.User!, macroId, s.Hello?.PcName ?? "?");
            if (problems.Count > 0) s.Send(new Notice(string.Join(" ", problems.Distinct()), true));
        }
        catch (Exception ex) { _log.Write("Macro failed: " + ex.Message); }
    }

    private void OnSaveMacros(Session s, SaveMacros m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        var seen = new HashSet<string>();
        var macros = m.Macros.Where(x => x.Id.Length is > 0 and <= 40 && seen.Add(x.Id)).Take(Macro.MaxMacros).Select(x => x.Clamped()).ToList();
        lock (_gate) _store.Macros = macros;
        _log.Write($"{s.User.Name} saved {macros.Count} macro(s)");
        LibraryChanged();
    }

    private void OnSaveMidiTriggers(Session s, SaveMidiTriggers m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        var list = m.Triggers.Where(t => t.Number is >= 0 and <= 127 && t.Channel is >= 0 and <= 16 && t.MacroId.Length > 0)
            .DistinctBy(t => (t.Channel, t.Number, t.Controller)).Take(128).ToList();
        lock (_gate) _store.MidiTriggers = list;
        LibraryChanged();
    }

    private void OnSaveRemoteSettings(Session s, SaveRemoteSettings m)
    {
        if (!s.User!.IsAdmin) { Deny(s); return; }
        var key = m.Settings.TriggerKey.Trim();
        if (key.Length < 8 || key.Length > 64 || !key.All(char.IsLetterOrDigit)) key = NewTriggerKey();
        lock (_gate) _store.Remote = m.Settings with { TriggerKey = key };
        _log.Write($"{s.User.Name} changed the remote settings");
        SendRemoteSettingsToAdmins();
    }

    public static string NewTriggerKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// <summary>The remote settings, with a trigger key made the first time.</summary>
    private RemoteSettings RemoteNow()
    {
        lock (_gate)
        {
            var r = _store.Remote;
            if (r.TriggerKey.Length >= 8) return r;
            r = r with { TriggerKey = NewTriggerKey() };
            _store.Remote = r;
            return r;
        }
    }

    private void SendRemoteSettingsToAdmins()
    {
        var json = Wire.Serialize(new RemoteSettingsInfo(RemoteNow(), Port));
        foreach (var x in _sessions.Values.Where(x => x.User?.IsAdmin == true)) x.SendRaw(json);
    }

    /// <summary>
    /// A session that is not a PC: macros, the web remote and network triggers send their actions through it, so
    /// every action goes through the same checks as a button. Its notices are collected instead of sent.
    /// </summary>
    private Session ActingSession(UserInfo user, string via) => new(null!, via)
    {
        Hello = new Hello(_options.PairingCode(), "remote-" + via, via, ClientKind.Terminal, _options.Version),
        User = user,
    };

    /// <summary>Runs the steps in order. Returns what went wrong (empty when all went well).</summary>
    public async Task<IReadOnlyList<string>> RunMacroAsync(UserInfo user, string macroId, string via)
    {
        Macro? macro;
        lock (_gate) macro = _store.Macros.FirstOrDefault(x => x.Id == macroId || x.Name.Equals(macroId, StringComparison.OrdinalIgnoreCase));
        if (macro is null) return ["There is no macro called " + macroId + "."];
        if (user.IsTrainee) return ["Trainee accounts can practise, but nothing reaches the screens."];
        _log.Write($"{user.Name} ran macro {macro.Name} ({via})");
        var s = ActingSession(user, via);
        foreach (var step in macro.Steps)
        {
            if (step.Kind == MacroStepKind.Wait)
            {
                await Task.Delay(step.Ms);
                continue;
            }
            foreach (var m in MessagesFor(step)) Handle(s, m);
        }
        return s.Notices();
    }

    private IEnumerable<string> ScreensFor(string? screenId)
    {
        lock (_gate) return screenId is { Length: > 0 } id ? [id] : _live.Screens.Select(x => x.Id).ToList();
    }

    /// <summary>The messages a step stands for, as if the buttons were pressed.</summary>
    private IEnumerable<Message> MessagesFor(MacroStep step)
    {
        switch (step.Kind)
        {
            case MacroStepKind.Look:
                yield return new SetLook(string.IsNullOrEmpty(step.Target) || step.Target == Look.NormalId ? null : step.Target);
                break;
            case MacroStepKind.Screen:
                foreach (var id in ScreensFor(step.ScreenId)) yield return new ScreenCommand(id, step.Action);
                break;
            case MacroStepKind.Prop when step.Target is { } prop:
                foreach (var id in ScreensFor(step.ScreenId)) yield return new PropCommand(id, prop, step.On);
                break;
            case MacroStepKind.Message:
                MessageTemplate? t;
                lock (_gate) t = _store.Messages.FirstOrDefault(x => x.Id == step.Target);
                if (t is null) break;
                foreach (var id in ScreensFor(step.ScreenId))
                    yield return new AudienceMessage(id, step.On ? t.Show(new Dictionary<string, string>(), DateTime.UtcNow, 0) : null);
                break;
            case MacroStepKind.PlayMedia:
                MediaInfo? info;
                lock (_gate) info = _store.MediaBin.FirstOrDefault(x => x.File == step.Target);
                if (info is not null)
                    yield return new MediaCommand(new MediaPlay(info, true, DateTime.UtcNow, 0, false, 500, 500, 100, null, false, DateTime.UtcNow.Ticks));
                break;
            case MacroStepKind.Breaker:
                foreach (var id in ScreensFor(step.ScreenId)) yield return new BreakerCommand(id, step.On ? step.Target : null);
                break;
            case MacroStepKind.StopMedia:
                yield return new MediaCommand(null);
                break;
            case MacroStepKind.ServiceNext or MacroStepKind.ServicePrevious:
                ServiceOrder order;
                lock (_gate) order = _store.ServiceOrder;
                var target = order.CurrentId is null && step.Kind == MacroStepKind.ServiceNext
                    ? order.Items.FirstOrDefault(i => i.Kind != ServiceItemKind.Heading)
                    : order.Step(step.Kind == MacroStepKind.ServiceNext ? 1 : -1);
                if (target is not null) yield return new GoToServiceItem(target.Id);
                break;
            case MacroStepKind.StartRecording: yield return new EngineCommand(EngineAction.StartRecording); break;
            case MacroStepKind.StopRecording: yield return new EngineCommand(EngineAction.StopRecording); break;
            case MacroStepKind.StartStream: yield return new EngineCommand(EngineAction.StartStream); break;
            case MacroStepKind.StopStream: yield return new EngineCommand(EngineAction.StopStream); break;
        }
    }
}
