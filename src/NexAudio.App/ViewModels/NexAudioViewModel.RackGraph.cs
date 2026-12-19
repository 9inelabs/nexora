using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed record RackPort(string Id, string Name, Strip? Strip, int Usb = 0)
{
    public override string ToString() => Name;
    public string Role => Strip == null ? "Output" : Strip.LiveInput > 0 ? "Input" :
        Strip.Layout?.Role is "Processor" or "Sum" ? Strip.Layout.Role : "Group";
}

public sealed partial class NexAudioViewModel
{
    private readonly List<RackWireEdit> _wireEdits = [];
    private long _wireRevision;
    private MixState? _draft;
    internal MixState WireMix => _draft ?? _mix;
    [ObservableProperty] private int _wirePage;
    [ObservableProperty] private string _wireName = "";
    [ObservableProperty] private string _wireRole = "Processor";
    [ObservableProperty] private int _wireUsb = 1;
    [ObservableProperty] private bool _wireStereo;
    [ObservableProperty] private bool _wireSnap = true;
    [ObservableProperty] private bool _wireGrid = true;
    [ObservableProperty] private double _wireZoom = 1.1;
    [ObservableProperty] private int _wireBank;
    [ObservableProperty] private string _wireMode = "Audio";
    [ObservableProperty] private string _wireSummary = "";
    [ObservableProperty] private string _wireError = "";
    [ObservableProperty] private bool _wireReviewed;
    [ObservableProperty] private IReadOnlyList<RackPort> _wireSources = [];
    [ObservableProperty] private IReadOnlyList<RackPort> _wireTargets = [];
    [ObservableProperty] private RackPort? _wireSource;
    [ObservableProperty] private RackPort? _wireTarget;
    [ObservableProperty] private double _wireGain;
    [ObservableProperty] private double _wirePan;
    [ObservableProperty] private bool _wireFollowPan = true;
    [ObservableProperty] private int _wireTap;
    public string[] WireRoles { get; } = ["Input","Group","Processor","Sum"];
    public string[] WireModes { get; } = ["Audio","Comp","Gate"];
    public string[] WireBanks { get; } = ["Nodes","USB 01–08","USB 09–16","USB 17–24","USB 25–32"];
    public string[] WireTaps { get; } = MixState.Taps.Select(t => t.Name).ToArray();
    public bool WireOpen => WirePage is 1 or 2;
    public bool MatrixOpen => WirePage == 1;
    public bool CablesOpen => WirePage == 2;
    public bool RackOverview => !LiveEditing && WirePage == 0;
    public bool WireInput => WireRole == "Input";
    public bool WireAudio => WireMode == "Audio";
    public bool WireSend => WireAudio && WireTarget?.Strip != null;
    public bool PanAvailable => WireSend && WireTarget?.Strip?.Stereo == true;
    public bool WireDirty => _wireEdits.Count > 0;
    public bool WireStale => WireDirty && _wireRevision != _mixRev;
    public bool WireEditable => _mixReceived && !LiveLocked && !WireStale && CanMix;
    public string WireCount => WireDirty ? $"{_wireEdits.Count} pending" : "Live patch";
    public bool WireConnected => WireSource != null && WireTarget != null && Linked(WireSource, WireTarget);
    public string WireAction => WireConnected ? WireSend ? "Update send" : "Disconnect" : "Connect";
    public string WireStatus => WireStale ? "Desk changed. Discard this draft and review again." :
        LiveLocked ? "Patch locked" : !_mixReceived ? "Waiting for the desk…" : !CanMix ? "Read only" :
        WireError != "" ? WireError : WireDirty ? "Draft only   ·   Review before applying to live audio" :
        MatrixOpen ? "Click to patch   ·   Right-click to inspect   ·   × occupied" : "Drag a port to connect   ·   Double-click a node to open its rack";
    public string WireDetails => WireSource?.Strip is { } s ?
        $"{s.Rack.Count} FX   ·   {s.Sends.Count} sends   ·   {WireMix.Outputs.Count(o => o.Source.Split(':')[0] == s.Id)} out" : "Add an input to start";
    public bool WireCanOpen => WireSource != null && !WireDirty;
    public string WireHelp => WireAudio ? "Choose a USB destination to add a return. Stereo uses two consecutive outputs."
        : $"Key the {WireMode.ToLowerInvariant()} detector from a USB rack after trim. Enable dynamics on the destination.";
    partial void OnLiveEditingChanged(bool value) => OnPropertyChanged(nameof(RackOverview));
    partial void OnWirePageChanged(int value)
    {
        CancelRemoval();
        foreach (var p in new[] {nameof(RackShowOpen),nameof(RackSnapshotsOpen),nameof(RackCuesOpen),nameof(ConsoleSetup),nameof(WireStatus),nameof(WireOpen),nameof(MatrixOpen),nameof(CablesOpen),nameof(RackOverview)}) OnPropertyChanged(p);
        if (WireOpen) SyncWire();
        ResetConsoleReview();
    }
    partial void OnWireRoleChanged(string value) => OnPropertyChanged(nameof(WireInput));
    partial void OnWireModeChanged(string value)
    {
        WireBank = 0;
        OnPropertyChanged(nameof(WireAudio));
        OnPropertyChanged(nameof(WireHelp));
        SyncWire();
    }
    partial void OnWireSourceChanged(RackPort? value) => InspectWire();
    partial void OnWireTargetChanged(RackPort? value) => InspectWire();
    private void InspectWire()
    {
        var send = WireSource?.Strip?.SendTo(WireTarget?.Id ?? "");
        WireGain = send?.Level ?? (WireTarget?.Strip is { } t && WireSources.Any(s => s.Strip?.SendTo(t.Id) != null) ? -6 : 0);
        WireFollowPan = send?.Pan == null;
        WirePan = send?.Pan ?? 0;
        WireTap = Array.FindIndex(MixState.Taps.ToArray(), t => t.Tap == (send?.Tap ?? SendTap.Post));
        foreach (var p in new[] {nameof(WireSend),nameof(PanAvailable),nameof(WireConnected),nameof(WireAction),
            nameof(WireDetails),nameof(WireCanOpen)}) OnPropertyChanged(p);
    }

    internal bool Linked(RackPort src, RackPort dst) => WireMode switch
    {
        "Comp" => dst.Strip?.Comp.Key == src.Id,
        "Gate" => dst.Strip?.Gate.Key == src.Id,
        _ => dst.Usb > 0 ? WireMix.Outputs[dst.Usb-1].Source.Split(':')[0] == src.Id : src.Strip?.SendTo(dst.Id) != null
    };

    private void WireState()
    {
        if (LiveLocked || WireStale) WireReviewed = false;
        foreach (var p in new[] {nameof(WireDirty),nameof(WireCount),nameof(WireStale),nameof(WireEditable),
            nameof(WireStatus),nameof(WireCanOpen)}) OnPropertyChanged(p);
    }
    partial void OnWireErrorChanged(string value) => OnPropertyChanged(nameof(WireStatus));

    private void SyncWire(string? focus = null)
    {
        if (!WireOpen) return;
        var src = focus ?? WireSource?.Id;
        var dst = WireTarget?.Id;
        var rows = WorkspaceEdit.Ordered(WireMix).Select(s => new RackPort(s.Id, MixState.Label(s), s)).ToArray();
        WireSources = rows;
        WireTargets = WireAudio ? rows.Where(r => r.Strip!.LiveInput == 0)
            .Concat(WireMix.Outputs.Select(o => new RackPort($"out{o.Number}", $"USB {o.Number:00}", null, o.Number))).ToArray() : rows;
        WireSource = rows.FirstOrDefault(r => r.Id == src) ?? rows.FirstOrDefault(r => r.Strip!.LiveInput > 0) ?? rows.FirstOrDefault();
        WireTarget = WireTargets.FirstOrDefault(r => r.Id == dst) ?? WireTargets.FirstOrDefault(r => r != WireSource);
        InspectWire();
        WireState();
    }

    [RelayCommand] private void OpenWire(string page)
    {
        LiveEditing = false;
        ClearLiveReview();
        WirePage = page == "wire" ? 2 : 1;
    }
    [RelayCommand] private void EditWireNode()
    {
        if (WireCanOpen) FocusLive(WireSource!.Id);
        else WireError = "Apply or discard the draft before opening a rack.";
    }
    [RelayCommand] private void AddWireNode() => StageWire(new(WireRole, Usb:WireUsb, Name:WireName, Stereo:WireStereo));
    [RelayCommand] private void RemoveWireNode()
    {
        if (WireSource != null) StageWire(new("Remove",WireSource.Id));
    }
    internal void MoveWireNode(string id, int x, int y) => StageWire(new("Move",id,X:x,Y:y));

    internal void PickWire(string from, string to, bool toggle)
    {
        var source = WireSources.FirstOrDefault(r => r.Id == from);
        var target = WireTargets.FirstOrDefault(r => r.Id == to);
        if (source == null || target == null) { WireError = "Choose an available destination."; return; }
        WireSource = source;
        WireTarget = target;
        if (toggle) ChangeWire(WireConnected ? "cut" : "connect");
    }

    [RelayCommand] private void ChangeWire(string action)
    {
        if (WireSource is not { } source || WireTarget is not { } target) return;
        if (!WireAudio) StageWire(new(WireMode, source.Id, target.Id));
        else if (target.Usb > 0)
        {
            var n = target.Usb;
            if (WireConnected && WireMix.Outputs[n-1].Source == source.Id + ":r") n--;
            StageWire(new(WireConnected ? "Release" : "Return", source.Id, Usb:n));
        }
        else if (action == "cut") StageWire(new("Cut",source.Id,target.Id));
        else if (WireTap >= 0) StageWire(new("Send",source.Id,target.Id, Level:Math.Round(WireGain,1),
            Tap:MixState.Taps[WireTap].Tap, Pan:PanAvailable && !WireFollowPan ? Math.Round(WirePan,2) : null));
    }

    private void StageWire(RackWireEdit edit)
    {
        if (!WireEditable) return;
        WireReviewed = false;
        WireError = "";
        if (!WireDirty) _wireRevision = _mixRev;
        try
        {
            var (mix,changes) = new RackGraph(_wireRevision,[.. _wireEdits,edit]).Preview(_mix);
            _wireEdits.Add(edit);
            _draft = mix;
            WireSummary = string.Join("\n",changes);
            var added = WireRoles.Contains(edit.Action);
            if (added) WireName = "";
            SyncWire(added ? mix.Buses.Last().Id : null);
        }
        catch (InvalidOperationException ex) { WireError = ex.Message; }
    }

    [RelayCommand] private void UndoWire()
    {
        if (!WireDirty || WireStale) return;
        _wireEdits.RemoveAt(_wireEdits.Count - 1);
        if (!WireDirty) { ClearWire(); return; }
        var (mix,changes) = new RackGraph(_wireRevision,[.. _wireEdits]).Preview(_mix);
        _draft = mix;
        WireSummary = string.Join("\n",changes);
        WireReviewed = false;
        WireError = "";
        SyncWire();
    }
    [RelayCommand] private void ClearWire()
    {
        _wireEdits.Clear();
        _draft = null;
        WireReviewed = false;
        WireSummary = WireError = "";
        SyncWire();
    }
    [RelayCommand] private void CloseReview() => WireReviewed = false;
    [RelayCommand] private void ReviewWire() => WireReviewed = WireDirty && WireEditable;
    [RelayCommand] private async Task ApplyWire()
    {
        if (!WireReviewed || !WireEditable || !WireDirty) return;
        var request = new RackGraph(_wireRevision,[.. _wireEdits]);
        WireReviewed = false;
        await Command("live.graph",data:request);
        ClearWire();
    }
}
