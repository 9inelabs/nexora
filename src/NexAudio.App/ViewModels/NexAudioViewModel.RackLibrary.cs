using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Engine;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed record RackCategory(string Name, int Count, bool Current);

public sealed record LibraryEntry(string Key, string Name, string Vendor, string Category, string Format,
    string Description, AddChoice? Choice, PresetInfo? Preset, bool Favourite)
{
    public string Star => Favourite ? "★" : "☆";
    public int Size => Preset?.Inserts.Length ?? 1;
    public bool IsPreset => Preset != null;
    public string Detail => Choice?.Plugin is { } p ? $"{p.Version}   ·   {p.SubCategories}" : Category;
    public Choice[] Defaults => Choice is { Plugin: null } a && Effects.Get(a.Type) is { } effect
        ? effect.Params.Take(5).Select(p => new Choice(p.Format(Preview!.P(p.Key, p.Default)), p.Label)).ToArray() : [];
    public string Location => Choice?.Plugin?.Path ?? "";
    public RackItem? Preview { get; } = Choice is { Plugin: null } a ? Effects.Default(a.Type, a.Style) : null;

    public static LibraryEntry From(AddChoice choice, IReadOnlyCollection<string> stars)
    {
        var plugin = choice.Plugin;
        var key = plugin != null ? $"vst3/{plugin.ClassId}/{plugin.Path}" : $"desk/{choice.Type}/{choice.Style}";
        var category = plugin?.SubCategories.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(c => !c.Equals("Fx", StringComparison.OrdinalIgnoreCase)) ?? choice.Group;
        return new(key, plugin?.Name ?? choice.Label, plugin?.Vendor ?? "NEX-Audio", category,
            plugin == null ? "Native" : "VST3", plugin != null
                ? "Open the vendor editor from the insert chain after loading. The host reports latency and late blocks there."
                : Effects.Get(choice.Type)?.Description ?? "", choice, null, stars.Contains(key));
    }
}

public sealed partial class NexAudioViewModel
{
    public string LibraryScanText => DeskStatus.ScanNote ?? (DeskStatus.Plugins.Count == 0
        ? "Use Scan VST3 to find installed effects." : $"{DeskStatus.Plugins.Count(p => !p.IsInstrument)} VST3 effects");
    public bool ShowingLibrary => InlinePage == 3;
    [ObservableProperty] private string _librarySearch = "";
    [ObservableProperty] private string _libraryCategory = "All plug-ins";
    [ObservableProperty] private IReadOnlyList<RackCategory> _libraryCategories = [];
    [ObservableProperty] private IReadOnlyList<LibraryEntry> _libraryResults = [];
    [ObservableProperty] private LibraryEntry? _librarySelection;
    [ObservableProperty] private string _rackPresetName = "";
    [ObservableProperty] private string _libraryMessage = "";
    [ObservableProperty] private string _reviewAction = "";
    private RackLibraryEdit? _reviewedEdit;
    public bool ReviewingLibrary => ReviewAction.Length > 0;
    public string InsertCompareLabel => SelectedEffect?.Alternate?.PlayingB == true ? "B → A" : "A → B";
    public string AppendLabel => CanAppend ? $"＋  Add to {ActiveLive?.Strip.Name}" : "Not enough free slots";
    public string ReplaceLabel => $"Replace {SelectedRackView?.Name}";
    public bool CanAppend => LibrarySelection is { } e && e.Size + Rack.Count <= 8;
    public bool CanReplace => SelectedRackView != null && LibrarySelection?.Size == 1;
    public bool NoLibraryResults => LibraryResults.Count == 0;
    partial void OnLibrarySearchChanged(string value) => RefreshLibrary();
    partial void OnLibraryCategoryChanged(string value) => RefreshLibrary();
    partial void OnLibrarySelectionChanged(LibraryEntry? value) => ResetLibraryReview();
    partial void OnReviewActionChanged(string value) => OnPropertyChanged(nameof(ReviewingLibrary));
    partial void OnSelectedRackViewChanged(RackItemView? value) => ResetLibraryReview();
    partial void OnSelectedEffectChanged(RackItem? value) => OnPropertyChanged(nameof(InsertCompareLabel));

    [RelayCommand]
    private void ResetLibraryReview()
    {
        _reviewedEdit = null;
        ReviewAction = LibraryMessage = "";
        OnPropertyChanged(nameof(CanAppend));
        OnPropertyChanged(nameof(CanReplace));
        OnPropertyChanged(nameof(ReplaceLabel));
        OnPropertyChanged(nameof(AppendLabel));
    }

    private void RefreshLibrary()
    {
        if (!ShowingLibrary) return;
        var keep = LibrarySelection?.Key;
        var entries = AddChoices.Select(a => LibraryEntry.From(a, _prefs.FavouriteEffects)).ToList();
        foreach (var preset in DeskStatus.Presets.Where(p => p.Inserts.Length > 0))
        {
            var key = "preset/" + preset.Id;
            entries.Add(new(key, preset.Name, preset.Folder, "Presets", preset.Inserts.Length == 1 ? "Insert" : "Chain",
                string.Join("   →   ", preset.Inserts), null, preset, _prefs.FavouriteEffects.Contains(key)));
        }
        var words = LibrarySearch.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = entries.Where(e => words.All(w => $"{e.Name} {e.Vendor} {e.Format} {e.Category} {e.Detail}"
            .Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        bool InCategory(LibraryEntry e, string name) => name switch
        {
            "All plug-ins" => !e.IsPreset,
            "Favourites" => e.Favourite,
            "Recent" => _prefs.RecentEffects.Contains(e.Key),
            "VST3" or "Native" => e.Format == name,
            _ => e.Category == name
        };
        string[] sections = ["All plug-ins", "Favourites", "Recent", "Presets", "VST3", "Native"];
        var categories = sections.Concat(entries.Select(e => e.Category).Distinct().Order()).Distinct().ToList();
        if (!categories.Contains(LibraryCategory)) { LibraryCategory = sections[0]; return; }
        LibraryCategories = categories.Select(c => new RackCategory(c, matches.Count(e => InCategory(e,c)), c == LibraryCategory)).ToList();
        var filtered = matches.Where(e => InCategory(e, LibraryCategory));
        LibraryResults = (LibraryCategory == "Recent" ? filtered.OrderBy(e => _prefs.RecentEffects.IndexOf(e.Key))
            : filtered.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();
        LibrarySelection = LibraryResults.FirstOrDefault(e => e.Key == keep) ?? LibraryResults.FirstOrDefault();
        OnPropertyChanged(nameof(NoLibraryResults));
        ResetLibraryReview();
    }

    [RelayCommand] private void OpenRackPresets()
    {
        LibrarySearch = "";
        LibraryCategory = "Presets";
        InlinePage = 3;
    }

    [RelayCommand] private void PickCategory(string name) => LibraryCategory = name;
    [RelayCommand] private void StarEffect()
    {
        if (LibrarySelection is not { } entry) return;
        var stars = _prefs.FavouriteEffects.ToList();
        if (!stars.Remove(entry.Key)) stars.Add(entry.Key);
        SavePrefs(_prefs with { FavouriteEffects = stars });
        RefreshLibrary();
    }

    [RelayCommand]
    private async Task LibraryAction(string action)
    {
        if (!LiveEditing || ActiveLive?.Strip.Id != SelectedId || SelectedStrip is not { LiveInput: not null } target || !CanMix) return;
        var entry = LibrarySelection;
        var choice = entry?.Choice;
        var slot = SelectedRackView;
        var edit = new RackLibraryEdit(target.Id, target.Rack.Select(r => r.Id).ToArray(), action, slot?.Id,
            choice?.Type, choice?.Style, choice?.Plugin?.Path, choice?.Plugin?.ClassId, entry?.Preset?.Id, RackPresetName.Trim());
        if (action is "saveChain" or "saveInsert" or "duplicate" or "compare")
        {
            edit = edit with { Preset = null };
            if (action.StartsWith("save") && string.IsNullOrWhiteSpace(edit.Name))
            {
                LibraryMessage = "Enter a preset name first.";
                return;
            }
        }
        else if (action == "confirm")
        {
            if (_reviewedEdit is not { } reviewed || reviewed.StripId != target.Id) return;
            edit = reviewed;
        }
        else if (entry == null) return;
        else if (action is "replace" or "recall")
        {
            _reviewedEdit = edit;
            ReviewAction = action == "replace" ? $"Replace {slot?.Name} with {entry.Name}?"
                : $"Replace all {Rack.Count} inserts with {entry.Name}?";
            return;
        }
        ResetLibraryReview();
        Flush();
        if (edit.Action is "append" or "replace" or "recall" && entry != null)
        {
            SavePrefs(_prefs with { RecentEffects = [entry.Key, .. _prefs.RecentEffects] });
            SelectedSlot = edit.Action switch { "append" => Math.Min(Rack.Count,7), "recall" => 0, _ => SelectedSlot };
            InlinePage = 1;
        }
        if (edit.Action.StartsWith("save"))
        {
            RackPresetName = LibrarySearch = "";
            LibraryCategory = "Presets";
        }
        await Command("live.library", data: edit);
    }
}
