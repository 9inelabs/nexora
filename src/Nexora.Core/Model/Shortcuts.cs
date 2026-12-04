namespace Nexora.Core.Model;

/// <summary>A key on this PC that does something. <see cref="Gesture"/> is written like "Ctrl+Shift+S" or "F9".</summary>
public sealed record Shortcut(string Gesture, string Action);

/// <summary>What a shortcut can do, and which keys NEXORA already uses.</summary>
public static class ShortcutActions
{
    public const string MacroPrefix = "macro:";
    public const string ServiceNext = "service:next";
    public const string ServiceBack = "service:back";
    public const string ScreenPrefix = "screen:";

    /// <summary>The actions that are always there (macros are added from the library).</summary>
    public static readonly (string Action, string Name)[] Fixed =
    [
        (ServiceNext, "Service order: next"),
        (ServiceBack, "Service order: back"),
        (ScreenPrefix + "ClearAll", "Clear everything (every screen)"),
        (ScreenPrefix + "ClearText", "Clear the words (every screen)"),
        (ScreenPrefix + "ClearMedia", "Clear media (every screen)"),
        (ScreenPrefix + "Logo", "Logo (every screen)"),
        (ScreenPrefix + "Black", "Black (every screen)"),
        (ScreenPrefix + "Normal", "Back to normal (every screen)"),
    ];

    /// <summary>Keys the sections already use: arrows to move through verses and lines, Space, Enter, Escape, Ctrl+1–9, Ctrl+Page Up/Down.</summary>
    public static bool IsReserved(string gesture)
    {
        var g = gesture.Replace(" ", "");
        string[] plain = ["Left", "Right", "Up", "Down", "Space", "Enter", "Return", "Escape", "Back", "Delete", "Tab", "PageUp", "PageDown", "Home", "End"];
        if (plain.Contains(g, StringComparer.OrdinalIgnoreCase)) return true;
        if (g.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase))
        {
            var rest = g[5..];
            if (rest is "PageUp" or "PageDown" or "OemPlus" or "OemMinus" or "Add" or "Subtract" or "C" or "V" or "X" or "Z" or "A" or "Y") return true;
            if (rest.Length == 2 && rest[0] == 'D' && char.IsDigit(rest[1])) return true;
            if (rest.Length == 1 && char.IsDigit(rest[0])) return true;
        }
        // Plain letters and digits would fire while typing a search.
        if (g.Length == 1 || (g.Length == 2 && g[0] == 'D' && char.IsDigit(g[1]))) return true;
        return false;
    }

    public static string Name(string action, IReadOnlyList<Macro> macros) =>
        action.StartsWith(MacroPrefix, StringComparison.Ordinal)
            ? "Macro: " + (macros.FirstOrDefault(m => m.Id == action[MacroPrefix.Length..])?.Name ?? "(deleted)")
            : Fixed.FirstOrDefault(f => f.Action == action).Name ?? action;

    /// <summary>Keeps one shortcut per key, and only known kinds of action.</summary>
    public static List<Shortcut> Clean(IEnumerable<Shortcut> list) =>
        list.Where(s => s.Gesture.Length is > 0 and <= 40 && !IsReserved(s.Gesture)
                        && (s.Action.StartsWith(MacroPrefix, StringComparison.Ordinal) || Fixed.Any(f => f.Action == s.Action)))
            .DistinctBy(s => s.Gesture.ToLowerInvariant()).Take(100).ToList();
}

/// <summary>A short MIDI message from a pad or keyboard.</summary>
public readonly record struct MidiEvent(int Channel, int Number, int Value, bool Controller)
{
    /// <summary>
    /// Reads Windows' packed short message (status in the low byte). Only a note pressed (note on with velocity)
    /// and a controller pushed above zero count, so releasing a pad does not run its macro twice.
    /// </summary>
    public static MidiEvent? Parse(uint packed)
    {
        var status = (int)(packed & 0xFF);
        var data1 = (int)((packed >> 8) & 0x7F);
        var data2 = (int)((packed >> 16) & 0x7F);
        var kind = status & 0xF0;
        var channel = (status & 0x0F) + 1;
        return kind switch
        {
            0x90 when data2 > 0 => new MidiEvent(channel, data1, data2, false),
            0xB0 when data2 > 0 => new MidiEvent(channel, data1, data2, true),
            _ => null,
        };
    }
}
