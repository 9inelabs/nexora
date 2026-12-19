using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;
using Nexora.Audio.X32;

namespace NexAudio.App.ViewModels;

/// <summary>X32 scene files (.scn): bring one in with a report and a preview first, or save the desk as one.</summary>
public sealed partial class NexAudioViewModel
{
    [ObservableProperty] private X32ImportView? _x32Import;

    /// <summary>Reads an X32 scene and shows what would come across and what would change, before anything does.</summary>
    public void InspectX32Scene(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            var parsed = X32SceneFile.Parse(text);
            var result = X32SceneFile.Import(parsed, _mix);
            var (changes, _, strips) = RecallDiff.Compare(_mix, result.Mix, result.Mix);
            X32Import = new X32ImportView(this, path, result, changes, strips);
        }
        catch (InvalidOperationException ex)
        {
            Notice = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "That file could not be read: " + ex.Message;
        }
    }

    internal async Task ApplyX32Import(X32ImportView v)
    {
        X32Import = null;
        await Command("x32.apply", new() { ["file"] = v.File, ["name"] = v.SceneName, ["by"] = Live.User?.Name ?? "" }, v.Result.Mix);
        if (Notice.Length == 0)
            Notice = $"Brought in the X32 scene \"{v.SceneName}\". The desk as it was is saved in Show > Backups (\"before X32 scene\").";
    }

    /// <summary>The name a saved X32 scene starts with: the current scene, the project, or the date.</summary>
    internal string X32ExportName => CurrentSceneText is { Length: > 0 } c && !c.StartsWith("No scene", StringComparison.Ordinal)
        ? c.Replace("Current scene: ", "", StringComparison.Ordinal)
        : HasProjectFile ? ProjectTitle : $"NEX-Audio {DateTime.Now:yyyy-MM-dd}";

    /// <summary>Writes the desk as an X32 scene file, and says what had to be left out.</summary>
    internal void ExportX32Scene(string path)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var (text, report) = X32SceneFile.Export(_mix, name, "Saved by NEX-Audio");
            File.WriteAllText(path, text);
            var left = report.Where(r => r.Status != ImportStatus.Mapped).Select(r => r.Item).Distinct().ToList();
            Notice = $"Saved \"{Path.GetFileName(path)}\" for the X32." +
                     (left.Count == 0 ? "" : $" Not in it, or different on the X32: {string.Join(", ", left.Take(6))}{(left.Count > 6 ? $" and {left.Count - 6} more" : "")}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "The X32 scene could not be saved: " + ex.Message;
        }
    }
}

/// <summary>One line of the import report as shown.</summary>
public sealed record X32ReportRow(string Area, string Item, string Note)
{
    public string Title => $"{Area} · {Item}";
    public bool HasNote => Note.Length > 0;
}

/// <summary>The card shown before an X32 scene is brought in.</summary>
public sealed partial class X32ImportView(NexAudioViewModel owner, string file, X32Import result, IReadOnlyList<RecallChange> changes, int strips) : ObservableObject
{
    private const int MaxChanges = 60;

    public string File { get; } = file;
    public X32Import Result { get; } = result;
    public string SceneName => Result.SceneName.Length > 0 ? Result.SceneName : Path.GetFileNameWithoutExtension(File);
    public string Title => $"Bring in the X32 scene \"{SceneName}\"";
    public string FileText => Path.GetFileName(File) + (Result.Notes.Length > 0 ? $" · {Result.Notes}" : "");

    public string Summary =>
        $"{Result.Count(ImportStatus.Mapped)} came across as on the X32, {Result.Count(ImportStatus.Different)} a little differently, {Result.Count(ImportStatus.Skipped)} left out.";

    public IReadOnlyList<X32ReportRow> Different { get; } = Rows(result, ImportStatus.Different);
    public IReadOnlyList<X32ReportRow> Skipped { get; } = Rows(result, ImportStatus.Skipped);
    public IReadOnlyList<X32ReportRow> Mapped { get; } = Rows(result, ImportStatus.Mapped);
    public bool HasDifferent => Different.Count > 0;
    public bool HasSkipped => Skipped.Count > 0;

    public IReadOnlyList<string> Changes { get; } = changes.Take(MaxChanges).Select(c => $"{c.Strip} · {c.What}: {c.From} → {c.To}").ToList();
    public string ChangesText => changes.Count == 0
        ? "Nothing on the desk would change."
        : $"{changes.Count}{(changes.Count >= 400 ? "+" : "")} change{(changes.Count == 1 ? "" : "s")} on {strips} strip{(strips == 1 ? "" : "s")}" +
          (changes.Count > MaxChanges ? $" (the first {MaxChanges} are listed)" : "") + ":";

    private static List<X32ReportRow> Rows(X32Import r, ImportStatus s) => r.Report.Where(x => x.Status == s).Select(x => new X32ReportRow(x.Area, x.Item, x.Note)).ToList();

    [RelayCommand] private Task Apply() => owner.ApplyX32Import(this);
    [RelayCommand] private void Cancel() => owner.X32Import = null;
}
