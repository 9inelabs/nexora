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
