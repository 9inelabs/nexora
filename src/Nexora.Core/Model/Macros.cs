using Nexora.Core.Protocol;

namespace Nexora.Core.Model;

/// <summary>What one step of a macro does.</summary>
public enum MacroStepKind
{
    /// <summary>Switch to a Look (<see cref="MacroStep.Target"/> is its id; empty for Normal).</summary>
    Look,
    /// <summary>A screen action: clear a layer, logo, black, back to normal (<see cref="MacroStep.Action"/>).</summary>
    Screen,
    /// <summary>Put a prop up or take it down.</summary>
    Prop,
    /// <summary>Show an audience message (template id; the words as written, without blanks).</summary>
    Message,
    /// <summary>Play a file from the media bin.</summary>
    PlayMedia,
    StopMedia,
    ServiceNext,
    ServicePrevious,
    StartRecording,
    StopRecording,
    StartStream,
    StopStream,
    /// <summary>Wait before the next step (<see cref="MacroStep.Ms"/>).</summary>
    Wait,
    /// <summary>Put a breaker up (<see cref="MacroStep.Target"/> is its id) or take the breaker down.</summary>
    Breaker,
}

/// <summary>One step. <see cref="ScreenId"/> null means every screen.</summary>
public sealed record MacroStep(MacroStepKind Kind, string? Target = null, string? ScreenId = null, bool On = true, ScreenAction Action = ScreenAction.ClearAll, int Ms = 0)
{
    public MacroStep Clamped() => this with
    {
        Target = Target is { Length: > 120 } t ? t[..120] : Target,
        ScreenId = ScreenId is { Length: > 64 } s ? s[..64] : ScreenId,
        Ms = Math.Clamp(Ms, 0, 60_000),
    };
}

/// <summary>
/// A macro: one button (or key, MIDI note, network call) that runs several actions in order, for example
/// "Sermon": Look Sermon, clear the lyrics, put the logo prop up, start recording.
/// </summary>
public sealed record Macro(string Id, string Name, IReadOnlyList<MacroStep> Steps, string Colour = "#E9C77E")
{
    public const int MaxSteps = 20;
    public const int MaxMacros = 60;

    public Macro Clamped() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Macro" : Name.Trim().Length > 40 ? Name.Trim()[..40] : Name.Trim(),
        Steps = Steps.Take(MaxSteps).Select(s => s.Clamped()).ToList(),
        Colour = System.Text.RegularExpressions.Regex.IsMatch(Colour ?? "", "^#[0-9A-Fa-f]{6}$") ? Colour! : "#E9C77E",
    };

    /// <summary>How long the waits in the macro add up to.</summary>
    public int TotalWaitMs => Steps.Where(s => s.Kind == MacroStepKind.Wait).Sum(s => s.Ms);
}

/// <summary>A MIDI note or controller that runs a macro (from a MIDI pad, keyboard or Stream Deck MIDI plug-in).</summary>
public sealed record MidiTrigger(string Id, int Channel, int Number, bool Controller, string MacroId)
{
    /// <summary>Channel 0 means any channel.</summary>
    public bool Matches(int channel, int number, bool controller) =>
        Number == number && Controller == controller && (Channel == 0 || Channel == channel);

    public string Text => $"{(Controller ? "Controller" : "Note")} {Number}{(Channel > 0 ? $" · channel {Channel}" : "")}";
}

/// <summary>
/// The phone and tablet remote, and network triggers (Bitfocus Companion, Stream Deck, another program).
/// The key goes in a trigger's address; anyone on the church network with it can run macros, so it can be changed.
/// </summary>
public sealed record RemoteSettings(bool Enabled = true, string TriggerKey = "")
{
    public static RemoteSettings Default => new();
}

/// <summary>Plain words for macro steps, the same on every PC and on the phone remote.</summary>
public static class MacroText
{
    public static readonly MacroStepKind[] Kinds = Enum.GetValues<MacroStepKind>();
    public static readonly ScreenAction[] Actions =
        [ScreenAction.ClearAll, ScreenAction.ClearText, ScreenAction.ClearMedia, ScreenAction.ClearCamera, ScreenAction.ClearOverlays,
         ScreenAction.ClearProps, ScreenAction.ClearMessages, ScreenAction.Logo, ScreenAction.Black, ScreenAction.Normal];

    public static string KindName(MacroStepKind k) => k switch
    {
        MacroStepKind.Look => "Switch Look",
        MacroStepKind.Screen => "Screen: clear, logo or black",
        MacroStepKind.Prop => "Prop up or down",
        MacroStepKind.Message => "Audience message",
        MacroStepKind.PlayMedia => "Play a video or picture",
        MacroStepKind.StopMedia => "Stop media",
        MacroStepKind.ServiceNext => "Service order: next",
        MacroStepKind.ServicePrevious => "Service order: back",
        MacroStepKind.StartRecording => "Start recording",
        MacroStepKind.StopRecording => "Stop recording",
        MacroStepKind.StartStream => "Start streaming",
        MacroStepKind.StopStream => "Stop streaming",
        MacroStepKind.Wait => "Wait",
        MacroStepKind.Breaker => "Breaker up or down",
        _ => k.ToString(),
    };

    public static string ActionName(ScreenAction a) => a switch
    {
        ScreenAction.ClearAll => "Clear everything",
        ScreenAction.ClearText => "Clear the words",
        ScreenAction.ClearMedia => "Clear media",
        ScreenAction.ClearCamera => "Clear the camera",
        ScreenAction.ClearOverlays => "Clear lower thirds and timers",
        ScreenAction.ClearProps => "Take all props down",
        ScreenAction.ClearMessages => "Take messages off",
        ScreenAction.Logo => "Show the logo",
        ScreenAction.Black => "Go to black",
        ScreenAction.Normal => "Back to normal",
        _ => a.ToString(),
    };

    /// <summary>Whether a step of this kind names a screen (or all screens).</summary>
    public static bool HasScreen(MacroStepKind k) => k is MacroStepKind.Screen or MacroStepKind.Prop or MacroStepKind.Message or MacroStepKind.Breaker;

    /// <summary>Whether a step of this kind has a thing to pick (a Look, prop, message or file).</summary>
    public static bool HasTarget(MacroStepKind k) => k is MacroStepKind.Look or MacroStepKind.Prop or MacroStepKind.Message or MacroStepKind.PlayMedia or MacroStepKind.Breaker;

    /// <summary>One line for a step. <paramref name="name"/> turns an id into a name; <paramref name="screen"/> a screen id.</summary>
    public static string Describe(MacroStep s, Func<MacroStepKind, string?, string> name, Func<string?, string> screen)
    {
        var where = HasScreen(s.Kind) ? " · " + screen(s.ScreenId) : "";
        return s.Kind switch
        {
            MacroStepKind.Look => "Look: " + name(s.Kind, s.Target),
            MacroStepKind.Screen => ActionName(s.Action) + where,
            MacroStepKind.Prop => (s.On ? "Put up " : "Take down ") + name(s.Kind, s.Target) + where,
            MacroStepKind.Message => (s.On ? "Show message " : "Take off message ") + name(s.Kind, s.Target) + where,
            MacroStepKind.PlayMedia => "Play " + name(s.Kind, s.Target),
            MacroStepKind.Breaker => (s.On ? "Breaker " + name(s.Kind, s.Target) : "Take the breaker down") + where,
            MacroStepKind.Wait => $"Wait {s.Ms / 1000.0:0.#} s",
            _ => KindName(s.Kind),
        };
    }
}
