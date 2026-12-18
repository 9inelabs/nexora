using Nexora.Audio.Dsp;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed partial class LiveInputChoice(int number) : ObservableObject
{
    public int Number { get; } = number;
    public string Label => $"{Number:00}";
    [ObservableProperty] private bool _included;
}

public sealed record LiveStrip(StripView Strip, SliderParam Level, string Input, string Destination, string Chain, bool Bypassed, bool Group);

public sealed partial class NexAudioViewModel
{
    public Controls.MeterSet LiveMeters { get; } = new(0);
    [ObservableProperty] private bool _liveCompact;
    partial void OnLiveNameChanged(string value) => ClearLiveReview();
    partial void OnLiveOutputChanged(int value) => ClearLiveReview();
    partial void OnLiveGroupModeChanged(int value) => ClearLiveReview();
    partial void OnLiveStereoChanged(bool value) => ClearLiveReview();
    partial void OnLiveLockedChanged(bool value) => ClearLiveReview();
    partial void OnSelectedIdChanged(string? value)
    {
        if (OnLiveRack && ActiveLive?.Strip.Id != value) LiveEditing = false;
    }

    public bool OnLiveRack => Tab == NexAudioTab.LiveRack;
    public LiveInputChoice[] RackUsbInputs { get; } = Enumerable.Range(1, 32).Select(n => new LiveInputChoice(n)).ToArray();
    public int[] LiveOutputs { get; } = Enumerable.Range(1, 32).ToArray();
    public string[] RackPatchModes { get; } = ["Custom Patch", "Auto Patch", "Rack Group", "Move return", "Add return", "Edit members"];
    public string[] LiveGroupModes { get; } = ["Group only", "Group + direct", "Send to group"];
    [ObservableProperty] private IReadOnlyList<LiveStrip> _liveStrips = [];
    [ObservableProperty] private IReadOnlyList<SliderParam> _liveMembers = [];
    [ObservableProperty] private LiveStrip? _activeLive;
    [ObservableProperty] private bool _liveEditing;
    [ObservableProperty] private bool _liveLocked;
    [ObservableProperty] private string _liveName = "";
    [ObservableProperty] private int _liveOutput = 1;
    [ObservableProperty] private int _rackPatchMode;
    [ObservableProperty] private int _liveGroupMode;
    [ObservableProperty] private bool _liveStereo;
    [ObservableProperty] private string _livePreview = "";
    [ObservableProperty] private string _liveError = "";
    [ObservableProperty] private bool _liveReviewed;
    public bool CreatingGroup => RackPatchMode == 2;
    public bool ChoosingInputs => RackPatchMode < 3 || RackPatchMode == 5;
    public bool ChoosingOutput => RackPatchMode is not (1 or 5);
    public bool CanNameRack => RackPatchMode is 0 or 2;
    public string PatchHint => RackPatchMode switch
    {
        1 => "Selected inputs return to matching USB numbers.",
        2 => "Existing input racks are shared. Group only releases their rack returns. Raw USB pass-throughs stay unchanged.",
        3 => "Move the selected rack. Previous returns switch off.",
        5 => "Edit USB members. Other groups and existing return assignments stay unchanged.",
        4 => "Split the selected rack to another return.",
        _ => "Choose one USB input and an independent return. An existing rack keeps its inserts."
    };

    partial void OnRackPatchModeChanged(int value)
    {
        if (value == 5)
            foreach (var input in RackUsbInputs)
                input.Included = ActiveLive is { Group: true } g && LiveRack.Racks(_mix)
                    .Any(b => b.LiveInput == input.Number && b.SendTo(g.Strip.Id) != null);
        foreach (var property in new[] { nameof(CreatingGroup), nameof(ChoosingInputs), nameof(ChoosingOutput), nameof(CanNameRack), nameof(PatchHint) })
            OnPropertyChanged(property);
        ClearLiveReview();
    }

    private void ClearLiveReview()
    {
        LiveReviewed = false;
        LivePreview = LiveError = "";
    }

    private void RefreshLive()
    {
        var rows = new List<LiveStrip>();
        foreach (var b in LiveRack.Racks(_mix))
        {
            var strip = BusStrips.FirstOrDefault(v => v.Id == b.Id);
            if (strip == null) continue;
            var to = _mix.Outputs.Where(o => o.Source.Split(':')[0] == b.Id).Select(o => $"USB {o.Number:00}")
                .Concat(b.Sends.Where(s => s.On && s.Level > Db.Floor).Select(s => _mix.Find(s.Bus)?.Name));
            var level = new SliderParam($"{b.Id}.fader", "Return", Db.Floor, 10, "dB", m => m.Find(b.Id)?.Fader, Queue);
            level.Refresh(_mix);
            rows.Add(new(strip, level, b.LiveInput == 0 ? b.Stereo ? "GROUP L/R" : "GROUP" : $"USB {b.LiveInput:00}",
                string.Join("  ·  ", to.DefaultIfEmpty("No return")), string.Join("   ›   ", b.Rack.Select(r => Effects.NameOf(r)).DefaultIfEmpty("No inserts")), b.InsertsBypassed, b.LiveInput == 0));
        }
        LiveStrips = rows;
        ActiveLive = rows.FirstOrDefault(r => r.Strip.Id == SelectedId);
        if (ActiveLive == null) LiveEditing = false;
        LiveMembers = ActiveLive is { } active ? _mix.Buses.Where(b => b.SendTo(active.Strip.Id) != null).Select(b =>
        {
            var param = new SliderParam($"{b.Id}.send.{active.Strip.Id}.level", NameOf(b), Db.Floor, 10, "dB",
                m => m.Find(b.Id)?.SendTo(active.Strip.Id)?.Level, Queue);
            param.Refresh(_mix);
            return param;
        }).ToArray() : [];
    }

    [RelayCommand]
    private void FocusLive(string id)
    {
        if (_mix.Find(id)?.LiveInput == null) return;
        SelectStrip(id, false);
        SelectRackSlot(0);
        RefreshLive();
        LiveEditing = true;
        ClearLiveReview();
    }

    [RelayCommand] private void LiveOverview() { LiveEditing = false; ClearLiveReview(); }
    [RelayCommand] private void LiveEditMembers()
    {
        if (RackPatchMode == 5) OnRackPatchModeChanged(5);
        else RackPatchMode = 5;
        LiveEditing = false;
    }
    [RelayCommand] private void LiveRename()
    {
        if (ActiveLive == null || ActiveLive.Strip.Id != SelectedId || string.IsNullOrWhiteSpace(SelectedName)) return;
        Rename();
        RefreshLive();
        ClearLiveReview();
    }
    [RelayCommand] private void LiveReturn() { RackPatchMode = 3; LiveEditing = false; ClearLiveReview(); }
    [RelayCommand] private void LiveSelectAll(string state)
    {
        foreach (var c in RackUsbInputs) c.Included = state == "all";
        ClearLiveReview();
    }

    private LivePatch LiveRequest() => new(LiveName, ChoosingInputs ? RackUsbInputs.Where(c => c.Included).Select(c => c.Number).ToArray() : [],
        LiveOutput, CreatingGroup, CreatingGroup && LiveStereo, CreatingGroup && LiveGroupMode == 1, RackPatchMode == 1,
        RackPatchMode < 3 ? "" : ActiveLive?.Strip.Id ?? "", RackPatchMode == 4 || CreatingGroup && LiveGroupMode == 2, RackPatchMode == 5);

    [RelayCommand]
    private void ReviewLive()
    {
        ClearLiveReview();
        try
        {
            if (!_mixReceived || LiveLocked) throw new InvalidOperationException("Connect to the desk and unlock patching first.");
            if (!ChoosingInputs && ActiveLive == null) throw new InvalidOperationException("Open a rack and choose Change return.");
            LivePreview = LiveRack.Apply(_mix.Clone(), LiveRequest());
            LiveReviewed = true;
        }
        catch (InvalidOperationException e) { LiveError = e.Message; }
    }

    [RelayCommand]
    private async Task ApplyLive()
    {
        if (LiveLocked || !LiveReviewed) return;
        var reviewed = LivePreview;
        ReviewLive();
        if (!LiveReviewed || LivePreview != reviewed)
        {
            LiveError = "Patch changed. Check the preview again.";
            return;
        }
        var request = LiveRequest();
        ClearLiveReview();
        await Command("live.patch", new() { ["review"] = reviewed }, request);
    }

    [RelayCommand]
    private Task LiveBypass(string mode) => Command("live.bypass", new()
    {
        ["id"] = mode == "rack" ? ActiveLive?.Strip.Id ?? "" : "all",
        ["on"] = (mode == "rack" ? ActiveLive?.Bypassed != true : mode == "all").ToString()
    });
}
