using System.Text.Json;
using Nexora.Core.Config;
using Nexora.Core.Model;

namespace Nexora.App.Services;

/// <summary>The keyboard shortcuts set on this PC (each PC keeps its own, like its display size).</summary>
public sealed class Shortcuts
{
    public static Shortcuts Instance { get; } = Load();

    public IReadOnlyList<Shortcut> List { get; private set; } = [];

    public event Action? Changed;

    private static string FilePath => Path.Combine(AppPaths.LocalDir, "shortcuts.json");

    private static Shortcuts Load()
    {
        var s = new Shortcuts();
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<List<Shortcut>>(File.ReadAllText(FilePath)) is { } list)
                s.List = ShortcutActions.Clean(list);
        }
        catch (Exception) { }
        return s;
    }

    public void Set(IEnumerable<Shortcut> list)
    {
        List = ShortcutActions.Clean(list);
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(List, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { AppLog.Write("Shortcuts: " + ex.Message); }
        Changed?.Invoke();
    }

    public string? ActionFor(string gesture) =>
        List.FirstOrDefault(s => s.Gesture.Equals(gesture, StringComparison.OrdinalIgnoreCase))?.Action;
}
