using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Ipc;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed record RackInsert(string Id, int Index, string Name, RackItem Item)
{
    public string Number => $"{Index+1:00}";
    public string Target => $"{Id}/{Index}";
}

public sealed partial class LiveStrip : ObservableObject
{
    public required IRelayCommand RemoveCommand { get; init; }
    public required ToggleParam RecallProtection { get; init; }
    public StripView Strip { get; }
    public SliderParam Level { get; }
    public string Input { get; }
    [ObservableProperty] private double _leftDb = -60;
    [ObservableProperty] private double _rightDb = -60;
    public string FirstSlot => $"{Strip.Id}/add";
    [ObservableProperty] private string _destination;
    public string Chain { get; }
    public bool Bypassed { get; }
    public bool Group => Usb == 0;
    public int Usb { get; }
    public int Key { get; }
    public string Folder { get; }
    public bool Favourite { get; }
    public string Star => Favourite ? "★" : "☆";
    public string Members { get; }
    public IReadOnlyList<RackInsert> Inserts { get; }
    [ObservableProperty] private bool _marked;
    [ObservableProperty] private bool _clipped;
    [ObservableProperty] private double _inputDb = -60;
    [ObservableProperty] private double _outputDb = -60;
    public LiveStrip(StripView view, SliderParam level, Strip b, string destination, string members)
    {
        Strip = view;
        Level = level;
        Usb = b.LiveInput ?? 0;
        Input = Group ? (b.Layout?.Role is "Processor" or "Sum" ? b.Layout.Role.ToUpperInvariant() : "GROUP") + (b.Stereo ? " L/R" : "") : $"USB {Usb:00}";
        _destination = destination;
        Members = members;
        Favourite = b.Layout?.Favourite == true;
        Folder = b.Layout?.Folder ?? "";
        Key = b.Layout?.Key ?? 0;
        Bypassed = b.InsertsBypassed;
        Inserts = b.Rack.Select((r,i) => new RackInsert(b.Id,i,Effects.NameOf(r),r)).ToArray();
        Chain = string.Join("  ›  ", Inserts.Select(r => r.Name).DefaultIfEmpty("No inserts"));
    }
}

public sealed record GroupFeed(LiveStrip Row, SendView Send, SliderParam Pan, bool Stereo)
{
    public IRelayCommand ToggleMuteCommand { get; } = new RelayCommand(() => Send.On.Value = !Send.On.Value);
    public void Refresh(MixState mix) { Send.Refresh(mix); Pan.Refresh(mix); }
}

public sealed partial class NexAudioViewModel
{
    // Inline controls share the same parameters and bypass state as the full insert editor.
    public bool HasInsertSpace => Rack.Count < 8;
    public RackItemView? InlineDelay => Rack.FirstOrDefault(x => x.Type == "delay");
    public RackItemView? InlineDeEsser => Rack.FirstOrDefault(x => x.Type == "deesser");

    [RelayCommand]
    private Task AddInlineEffect(string type)
    {
        if (ActiveLive == null || ActiveLive.Strip.Id != SelectedId || type is not ("deesser" or "delay")
            || Rack.Any(r => r.Type == type) || !HasInsertSpace) return Task.CompletedTask;
        return Command("rack.add", new() { ["strip"] = ActiveLive.Strip.Id, ["type"] = type });
    }

    public bool RackWindowOpen { get; set; }
    private bool RackVisible => OnLiveRack || RackWindowOpen;
    [ObservableProperty] private bool _rackNavigator = true;
    [ObservableProperty] private bool _rackInspector;
    [ObservableProperty] private double _rackWidth = 173;
    [ObservableProperty] private string _rackSearch = "";
    [ObservableProperty] private string _rackFolder = "";
    [ObservableProperty] private bool _starsOnly;
    [ObservableProperty] private string _folderFilter = "";
    [ObservableProperty] private string _groupFilter = "";
    [ObservableProperty] private IReadOnlyList<LiveStrip> _shownRacks = [];
    [ObservableProperty] private IReadOnlyList<GroupFeed> _groupFeeds = [];
    [ObservableProperty] private IReadOnlyList<string> _rackFolders = [];
    [ObservableProperty] private IReadOnlyList<LiveStrip> _quickRacks = [];
    [ObservableProperty] private string _rackSelection = "";
    [ObservableProperty] private string _compareText = "A → B";
    [ObservableProperty] private int _inlinePage;
    public bool ShowingTone => InlinePage == 0;
    public bool ShowingInserts => InlinePage == 1;
    public bool ShowingGroup => InlinePage == 2;
    public bool HasRacks => LiveStrips.Count > 0;
    public bool NoMatch => HasRacks && ShownRacks.Count == 0;
    public bool HasSelectionForLayout => LiveStrips.Any(r => r.Marked);
    public string FilterName => GroupFilter.Length > 0 ? _mix.Find(GroupFilter)?.Name ?? "" :
        FolderFilter.Length > 0 ? FolderFilter : "All racks";
    public string[] RackColours { get; } = ["#67C9FA","#2DDAAB","#B69AF9","#FB8D9E","#EBC06B","#FD985B","#94D873"];
    public IReadOnlyList<ChannelIcons.Icon> RackIcons => ChannelIcons.All;
    public int[] RackKeys { get; } = [0,1,2,3,4,5,6,7,8];
    partial void OnInlinePageChanged(int value)
    {
        OnPropertyChanged(nameof(ShowingLibrary));
        ResetLibraryReview();
        RefreshLibrary();
        OnPropertyChanged(nameof(ShowingTone));
        OnPropertyChanged(nameof(ShowingInserts));
        OnPropertyChanged(nameof(ShowingGroup));
    }
    partial void OnRackSearchChanged(string value) => FilterRacks();
    partial void OnStarsOnlyChanged(bool value) => FilterRacks();
    partial void OnFolderFilterChanged(string value) => FilterRacks();
    partial void OnGroupFilterChanged(string value) => FilterRacks();

    private void FilterRacks()
    {
        var query = RackSearch.Trim();
        ShownRacks = LiveStrips.Where(r => (!StarsOnly || r.Favourite)
            && (FolderFilter.Length == 0 || r.Folder == FolderFilter)
            && (GroupFilter.Length == 0 || r.Strip.Id == GroupFilter || _mix.Find(r.Strip.Id)?.SendTo(GroupFilter) != null)
            && $"{r.Input} {r.Strip.Name} {r.Folder} {r.Chain}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        OnPropertyChanged(nameof(FilterName));
        OnPropertyChanged(nameof(HasRacks));
        OnPropertyChanged(nameof(NoMatch));
    }

    private void SelectionChanged()
    {
        RackSelection = $"{LiveStrips.Count(r => r.Marked)} selected";
        OnPropertyChanged(nameof(HasSelectionForLayout));
    }

    private void SyncWorkspace()
    {
        ResetLibraryReview();
        if (ActiveLive != null) foreach (var insert in Rack) insert.RefreshPreview();
        foreach (var row in LiveStrips)
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LiveStrip.Marked)) SelectionChanged(); };
        RackFolders = LiveStrips.Select(r => r.Folder).Where(f => f.Length > 0).Distinct().Order().ToList();
        QuickRacks = LiveStrips.Where(r => r.Key > 0).OrderBy(r => r.Key).ToList();
        if (!RackFolders.Contains(FolderFilter)) FolderFilter = "";
        if (_mix.Find(GroupFilter)?.LiveInput != 0) GroupFilter = "";
        CompareText = SelectedStrip?.Comparison?.PlayingB == true ? "B → A" : "A → B";
        SelectionChanged();
        FilterRacks();
        if (!HasRacks) RackInspector = true;
        GroupFeeds = ActiveLive is { Group: true } && SelectedStrip is { } bus
            ? LiveStrips.Where(r => _mix.Find(r.Strip.Id)?.SendTo(bus.Id) != null).Select(row =>
            {
                var id = row.Strip.Id;
                var send = new SendView(id, bus, row.Strip.Name, Queue);
                var pan = new SliderParam($"{id}.send.{bus.Id}.pan", "Pan", -1, 1, "",
                    m => m.Find(id)?.SendTo(bus.Id)?.Pan ?? m.Find(id)?.Pan, Queue, step: .01, def: 0);
                var feed = new GroupFeed(row, send, pan, bus.Stereo);
                feed.Refresh(_mix);
                return feed;
            }).ToList() : [];
        if (ShowingGroup && ActiveLive?.Group != true) InlinePage = 0;
    }

    private void RackPeaks(MixMetersMsg m)
    {
        foreach (var row in LiveStrips)
        {
            var index = row.Strip.MeterIndex;
            if (index < 0 || index >= m.In.Length || index >= m.L.Length || index >= m.R.Length) continue;
            var peak = Math.Max(m.L[index], m.R[index]);
            row.InputDb = 20 * Math.Log10(Math.Max(.001, m.In[index]));
            row.LeftDb = 20 * Math.Log10(Math.Max(.001, m.L[index]));
            row.RightDb = 20 * Math.Log10(Math.Max(.001, m.R[index]));
            row.OutputDb = 20 * Math.Log10(Math.Max(.001, peak));
            row.Clipped |= peak >= 1 || m.In[index] >= 1;
        }
    }

    [RelayCommand] private void ResetRackPeaks()
    {
        foreach (var row in LiveStrips) row.Clipped = false;
    }

    [RelayCommand] private void RackSection(string value) => InlinePage = int.Parse(value);
    [RelayCommand] private void RackFolderView(string value)
    {
        StarsOnly = false;
        GroupFilter = RackSearch = "";
        FolderFilter = value;
    }
    [RelayCommand] private void ExpandGroup(string id)
    {
        var collapse = GroupFilter == id;
        RackFolderView("");
        GroupFilter = collapse ? "" : id;
    }
    [RelayCommand] private void MarkRacks(string mode)
    {
        foreach (var r in LiveStrips) r.Marked = mode == "visible" && ShownRacks.Contains(r);
    }
    [RelayCommand] private void MakeGroup()
    {
        if (LiveLocked) return;
        RackPatchMode = 2;
        LiveName = "";
        LiveGroupMode = 2;
        foreach (var c in RackUsbInputs) c.Included = LiveStrips.Any(r => r.Marked && r.Usb == c.Number);
        RackInspector = true;
    }
    [RelayCommand] private void OpenRackInsert(string target)
    {
        var parts = target.Split('/');
        FocusLive(parts[0]);
        if (parts[1] == "add") { InlinePage = 3; return; }
        SelectRackSlot(int.Parse(parts[1]));
        InlinePage = 1;
    }

    private Task Workspace(string action, string value, params string[] ids)
    {
        if (ids.Length == 0) return Task.CompletedTask;
        Flush();
        return Command("live.workspace", data: new WorkspaceEdit(action, ids, value));
    }
    private string[] MarkedIds() => LiveStrips.Where(r => r.Marked).Select(r => r.Strip.Id).ToArray();
    [RelayCommand] private Task StarRack(string id) => Workspace("favourite", _mix.Find(id)?.Layout?.Favourite == true ? "off" : "on", id);
    [RelayCommand] private Task FileRacks() => Workspace("folder", RackFolder, MarkedIds());
    [RelayCommand] private Task ColourRacks(string value) => Workspace("colour", value, MarkedIds());
    [RelayCommand] private Task IconRacks(string value) => Workspace("icon", value, MarkedIds());
    [RelayCommand] private Task BindRackKey(int key) => ActiveLive is { } a ? Workspace("key", key.ToString(), a.Strip.Id) : Task.CompletedTask;
    [RelayCommand] private Task CompareRack() => ActiveLive is { } a ? Workspace("compare", "", a.Strip.Id) : Task.CompletedTask;

    internal void DropRack(LiveStrip source, LiveStrip target, bool add)
    {
        if (source == target || LiveLocked) return;
        var ids = source.Marked ? MarkedIds() : [source.Strip.Id];
        if (!add || !target.Group || source.Group)
        {
            if (!ids.Contains(target.Strip.Id)) _ = Workspace("order", target.Strip.Id, ids);
            return;
        }
        FocusLive(target.Strip.Id);
        LiveEditMembers();
        foreach (var r in LiveStrips.Where(r => r.Usb > 0 && ids.Contains(r.Strip.Id))) RackUsbInputs[r.Usb - 1].Included = true;
        ReviewLive();
    }
}
