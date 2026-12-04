using System.ComponentModel;
using System.Text.Json;
using Avalonia.Threading;
using Nexora.Core.Config;

namespace Nexora.App.Services;

/// <summary>
/// How big NEXORA is drawn on this PC, how tightly its panels are packed, and the panel widths people dragged.
/// Kept per PC in local/display.json, the same sizes as NEX-Audio so both apps behave alike.
/// </summary>
public sealed class DisplayPrefs : INotifyPropertyChanged
{
    public static readonly double[] Sizes = [0.7, 0.8, 0.9, 1, 1.15, 1.3];
    public static readonly string[] Densities = ["compact", "normal", "comfortable"];
    public const double DefaultSize = 0.9;

    public static DisplayPrefs Instance { get; } = Load();

    private double _size = DefaultSize;
    private string _density = "normal";
    private DispatcherTimer? _saveTimer;

    /// <summary>How big everything is drawn: 0.7 to 1.3 (0.9 usual).</summary>
    public double Size
    {
        get => _size;
        set
        {
            var v = Sizes.MinBy(x => Math.Abs(x - value));
            if (v == _size) return;
            _size = v;
            Changed(nameof(Size));
            Changed(nameof(SizeText));
        }
    }

    public string SizeText => $"{Size * 100:0} %";

    /// <summary>"compact", "normal" or "comfortable": the room around things (padding, gaps, header heights).</summary>
    public string Density
    {
        get => _density;
        set
        {
            var v = Densities.Contains(value) ? value : "normal";
            if (v == _density) return;
            _density = v;
            Changed(nameof(Density));
        }
    }

    /// <summary>Panel widths by name ("scripture:0" → 380). Missing means the layout's own width.</summary>
    public Dictionary<string, double> Panels { get; private set; } = [];
    /// <summary>Panels folded away by name.</summary>
    public HashSet<string> Folded { get; private set; } = [];

    public void Bigger() => Size = Sizes.FirstOrDefault(s => s > Size + 0.001, Sizes[^1]);
    public void Smaller() => Size = Sizes.LastOrDefault(s => s < Size - 0.001, Sizes[0]);
    public void ResetSize() => Size = DefaultSize;

    public double? PanelWidth(string key) => Panels.TryGetValue(key, out var w) ? w : null;

    public void SetPanelWidth(string key, double width)
    {
        Panels[key] = Math.Round(width);
        SaveSoon();
    }

    public bool IsFolded(string key) => Folded.Contains(key);

    public void SetFolded(string key, bool folded)
    {
        if (folded ? Folded.Add(key) : Folded.Remove(key)) SaveSoon();
    }

    /// <summary>Forgets every dragged width and fold (Settings › Display › Reset panels).</summary>
    public void ResetPanels()
    {
        Panels.Clear();
        Folded.Clear();
        Changed(nameof(Panels));
        SaveSoon();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        SaveSoon();
    }

    // ---------- File ----------

    private sealed record FileForm(double Size, string? Density, Dictionary<string, double>? Panels, List<string>? Folded);

    private static string FilePath => Path.Combine(AppPaths.LocalDir, "display.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static DisplayPrefs Load()
    {
        var p = new DisplayPrefs();
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<FileForm>(File.ReadAllText(FilePath), Json) is { } f)
            {
                p._size = Sizes.MinBy(x => Math.Abs(x - (f.Size > 0 ? f.Size : DefaultSize)));
                p._density = Densities.Contains(f.Density) ? f.Density! : "normal";
                p.Panels = f.Panels?.Where(kv => kv.Value is > 40 and < 4000).ToDictionary() ?? [];
                p.Folded = f.Folded?.ToHashSet() ?? [];
            }
        }
        catch (Exception) { }
        return p;
    }

    private void SaveSoon()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Save(); return; }
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) =>
        {
            _saveTimer!.Stop();
            Save();
        });
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(new FileForm(Size, Density, Panels, Folded.ToList()), Json);
            File.WriteAllText(FilePath + ".tmp", json);
            File.Move(FilePath + ".tmp", FilePath, true);
        }
        catch (Exception ex) { AppLog.Write("Display settings: " + ex.Message); }
    }
}
