using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>Studio, phase 4: track folders, link sets and the solo rules.</summary>
public sealed partial class StudioScreen
{
    /// <summary>A folder's own lane and heading row are named with this in front of the folder's id.</summary>
    public const string FolderLane = "f:";

    private StudioFolder? FolderOf(string? laneId) =>
        laneId is { } id && id.StartsWith(FolderLane, StringComparison.Ordinal) ? _session?.Folder(id[FolderLane.Length..]) : null;

    /// <summary>Lane ids as tracks: a folder's lane stands for every track in it.</summary>
    private List<string> RealTracks(IEnumerable<string>? ids)
    {
        var list = new List<string>();
        if (ids is null || _session is not { } s) return list;
        foreach (var id in ids)
        {
            if (FolderOf(id) is { } f) list.AddRange(s.Tracks.Where(t => t.Folder == f.Id).Select(t => t.Id));
            else list.Add(id);
        }
        return list.Distinct().ToList();
    }

    // ---- Links on or off for the moment ----------------------------------------------------------------

    /// <summary>Off: every track goes its own way for now (the sets stay as they are). L on the keyboard.</summary>
    [ObservableProperty] private bool _linksOn = true;

    public string LinksTip => LinksOn
        ? "Link sets are working: linked tracks share what their set ticks. Click (or L) to work on one track on its own."
        : "Link sets are off for now: each track goes its own way. Click (or L) to turn them back on.";

    partial void OnLinksOnChanged(bool value) => OnPropertyChanged(nameof(LinksTip));

    [RelayCommand] private void ToggleLinks() => LinksOn = !LinksOn;

    // ---- Picking tracks (Ctrl + click in the track list) ---------------------------------------------

    private readonly HashSet<string> _trackSet = [];

    internal void PickTrack(string id, bool add)
    {
        if (!add)
        {
            _trackSet.Clear();
            Select(id, null);
            return;
        }
        if (SelectedTrack is { } cur && _trackSet.Count == 0 && cur != id) _trackSet.Add(cur);
        if (!_trackSet.Remove(id)) _trackSet.Add(id);
        SelectedTrack = id;
        RaiseSelection();
    }

    /// <summary>The tracks a folder or link set is made from: the tracks picked, else those of the picked clips or stretch.</summary>
    private List<string> GroupTracks()
    {
        var ids = _trackSet.Count > 0 ? _trackSet.ToList() : EditTracks();
        return RealTracks(ids);
    }

    public string GroupTargetText
    {
        get
        {
            var n = GroupTracks().Count;
            return n == 0 ? "Ctrl + click tracks in the list to pick them." : n == 1 ? "1 track picked." : $"{n} tracks picked.";
        }
    }

    // ---- Folders --------------------------------------------------------------------------------------

    [RelayCommand]
    private void NewFolder()
    {
        var tracks = GroupTracks();
        if (!CanEdit || tracks.Count == 0) return;
        Op("folder.new", ("tracks", Join(tracks)));
        _trackSet.Clear();
    }

    [RelayCommand]
    private void LeaveFolder()
    {
        var tracks = GroupTracks();
        if (!CanEdit || tracks.Count == 0) return;
        Op("folder.out", ("tracks", Join(tracks)));
    }

    internal void ToggleFolder(StudioTrackRow row)
    {
        if (!row.IsFolder || !CanEdit) return;
        Op("folder.set", ("folder", row.Id[FolderLane.Length..]), ("field", "open"), ("value", row.Open ? "false" : "true"));
    }

    private StudioFolder? Folder => FolderOf(SelectedTrack);
    public bool HasFolder => Folder is not null && CanEdit;
    public string FolderTitle => Folder?.Name ?? "";
    public string FolderSubText => Folder is { } f && _session is { } s
        ? string.Join(", ", s.Tracks.Where(t => t.Folder == f.Id).Select(t => t.Name))
        : "";

    private double _folderGain;

    public double FolderGain
    {
        get => _folderGain;
        set
        {
            if (Math.Abs(value - _folderGain) < 0.01 || Folder is not { } f) return;
            _folderGain = Math.Round(value, 1);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FolderGainText));
            Op("folder.set", ("folder", f.Id), ("field", "gain"), ("value", S(_folderGain)));
        }
    }

    public string FolderGainText => _folderGain <= StudioTrack.MinDb ? "−∞" : $"{_folderGain:+0.0;−0.0;0.0} dB";

    public string FolderName
    {
        get => Folder?.Name ?? "";
        set
        {
            if (Folder is not { } f || value.Trim().Length == 0 || value.Trim() == f.Name) return;
            Op("folder.set", ("folder", f.Id), ("field", "name"), ("value", value.Trim()));
        }
    }

    [RelayCommand]
    private void ResetFolderGain()
    {
        _folderGain = 99;
        FolderGain = 0;
    }

    [RelayCommand]
    private void RemoveFolder()
    {
        if (Folder is { } f) Op("folder.remove", ("folder", f.Id));
    }

    // ---- The selected track's groups ------------------------------------------------------------------

    public bool TrackSoloSafe
    {
        get => Track?.SoloSafe == true;
        set
        {
            if (Track is not { } t || t.SoloSafe == value) return;
            Send("studio.edit", new() { ["what"] = "track.solosafe", ["id"] = t.Id, ["value"] = value ? "true" : "false" });
        }
    }

    [RelayCommand]
    private void SoloOnly()
    {
        if (Track is { } t) Send("studio.edit", new() { ["what"] = "track.solo.only", ["id"] = t.Id, ["linked"] = LinksOn ? "1" : "0" });
    }

    public string TrackGroupsText
    {
        get
        {
            if (Track is not { } t || _session is not { } s) return "";
            var parts = new List<string>();
            if (s.Folder(t.Folder) is { } f) parts.Add("In folder " + f.Name);
            if (StudioGroups.LinkOf(s, t.Id) is { } l) parts.Add("In link set " + l.Name + (l.On ? "" : " (off)"));
            return parts.Count == 0 ? "Not in a folder or link set." : string.Join(" · ", parts) + ".";
        }
    }

    // ---- Link sets ------------------------------------------------------------------------------------

    public ObservableCollection<StudioLinkRow> LinkSets { get; } = [];
    public bool HasLinkSets => LinkSets.Count > 0;

    [RelayCommand]
    private void NewLink()
    {
        var tracks = GroupTracks();
        if (!CanEdit || tracks.Count < 2) return;
        Op("link.new", ("tracks", Join(tracks)));
        _trackSet.Clear();
    }

    [RelayCommand]
    private void LeaveLink()
    {
        var tracks = GroupTracks();
        if (!CanEdit || tracks.Count == 0) return;
        Op("link.out", ("tracks", Join(tracks)));
    }

    internal void LinkAddPicked(StudioLinkRow row)
    {
        var tracks = GroupTracks();
        if (tracks.Count > 0) Op("link.add", ("link", row.Id), ("tracks", Join(tracks)));
    }

    internal void LinkSet(StudioLinkRow row, string field, string value) => Op("link.set", ("link", row.Id), ("field", field), ("value", value));
    internal void LinkRemove(StudioLinkRow row) => Op("link.remove", ("link", row.Id));

    private void BuildGroups(StudioSession s)
    {
        _trackSet.RemoveWhere(id => s.Track(id) is null && FolderOf(id) is null);
        var rows = s.Links.Select(l => new StudioLinkRow(l, string.Join(", ", l.Tracks.Select(id => s.Track(id)?.Name ?? "?")), this)).ToList();
        Sync(LinkSets, rows);
        OnPropertyChanged(nameof(HasLinkSets));
    }

    private void RaiseGroups()
    {
        _folderGain = Folder?.GainDb ?? 0;
        foreach (var p in new[]
                 {
                     nameof(HasFolder), nameof(FolderTitle), nameof(FolderSubText), nameof(FolderGain), nameof(FolderGainText), nameof(FolderName),
                     nameof(TrackSoloSafe), nameof(TrackGroupsText), nameof(GroupTargetText),
                 })
            OnPropertyChanged(p);
        RaiseAuto();
    }

    /// <summary>A picked clip brings the clips lined up with it on tracks whose link set shares picking.</summary>
    private HashSet<string> LinkedPick(string clip) =>
        LinksOn && _session is { } s ? StudioGroups.WithLinkedClips(s, [clip], l => l.Picking) : [clip];
}

/// <summary>A link set in the list beside the timeline, with what it shares.</summary>
public sealed partial class StudioLinkRow : ObservableObject
{
    private readonly StudioScreen _s;
    private readonly bool _ready;

    public StudioLinkRow(StudioLink l, string tracks, StudioScreen s)
    {
        _s = s;
        Id = l.Id;
        _name = l.Name;
        Tracks = tracks;
        Colour = Color.TryParse(l.Colour, out var c) ? new SolidColorBrush(c) : Brushes.Gray;
        _on = l.On;
        _level = l.Level;
        _mute = l.Mute;
        _solo = l.Solo;
        _edits = l.Edits;
        _picking = l.Picking;
        _ready = true;
    }

    public string Id { get; }
    public string Tracks { get; }
    public IBrush Colour { get; }
    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _on;
    [ObservableProperty] private bool _level;
    [ObservableProperty] private bool _mute;
    [ObservableProperty] private bool _solo;
    [ObservableProperty] private bool _edits;
    [ObservableProperty] private bool _picking;

    private void Set(string field, bool v)
    {
        if (_ready) _s.LinkSet(this, field, v ? "true" : "false");
    }

    partial void OnNameChanged(string value)
    {
        if (_ready && value.Trim().Length > 0) _s.LinkSet(this, "name", value.Trim());
    }

    partial void OnOnChanged(bool value) => Set("on", value);
    partial void OnLevelChanged(bool value) => Set("level", value);
    partial void OnMuteChanged(bool value) => Set("mute", value);
    partial void OnSoloChanged(bool value) => Set("solo", value);
    partial void OnEditsChanged(bool value) => Set("edits", value);
    partial void OnPickingChanged(bool value) => Set("picking", value);

    [RelayCommand] private void AddPicked() => _s.LinkAddPicked(this);
    [RelayCommand] private void Remove() => _s.LinkRemove(this);
}
