using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed partial class NexAudioViewModel
{
    public bool RackShowOpen => WirePage is 4 or 5;
    public bool RackSnapshotsOpen => WirePage == 4;
    public bool RackCuesOpen => WirePage == 5;
    public SceneRow[] RackMoments => SnapshotRows.Where(s => s.RackOnly).ToArray();
    public bool NoMoments => !SnapshotRows.Any(s => s.RackOnly);
    private long _followReadAt;
    public string FollowText => Following
        ? $"AUTO GO   {Math.Max(0,DeskStatus.FollowRemaining - (Environment.TickCount64-_followReadAt)/1000d):0.0} s"
        : "MANUAL GO";
    public bool Following => DeskStatus.FollowRemaining > 0;
    [ObservableProperty] private string _momentName = "";
    [ObservableProperty] private string _momentNotes = "";
    [ObservableProperty] private double _momentFade;
    [ObservableProperty] private bool _momentEq = true;
    [ObservableProperty] private bool _momentDynamics = true;
    [ObservableProperty] private bool _momentInserts = true;
    [ObservableProperty] private bool _momentFaders = true;
    [ObservableProperty] private bool _momentMutes;
    [ObservableProperty] private bool _momentSends;
    [ObservableProperty] private double _rackTempo = 120;
    private readonly List<DateTime> _showTaps = [];

    [RelayCommand] private void RackShow(string tab)
    {
        LiveEditing = false;
        ClearLiveReview();
        WirePage = tab == "cues" ? 5 : 4;
    }

    [RelayCommand] private void SelectMomentRacks(string mode)
    {
        foreach (var r in LiveStrips) r.Marked = mode == "all";
    }

    [RelayCommand] private async Task StoreMoment()
    {
        var ids = MarkedIds();
        var scope = (MomentEq ? RecallScope.Eq : 0) | (MomentDynamics ? RecallScope.Dynamics : 0) |
            (MomentInserts ? RecallScope.Inserts : 0) | (MomentFaders ? RecallScope.Fader : 0) |
            (MomentMutes ? RecallScope.Mute : 0) | (MomentSends ? RecallScope.Sends : 0);
        if (ids.Length == 0 || scope == 0) { Notice = "Select racks and at least one recall section."; return; }
        if (!CanMix || !_mixReceived) { Notice = "Connect with mix access first."; return; }
        await Command("scene.save",new()
        {
            ["name"] = MomentName.Trim().Length > 0 ? MomentName.Trim() : $"Rack snapshot {RackMoments.Length+1:00}",
            ["notes"] = MomentNotes.Trim(), ["snapshot"] = "true", ["by"] = Live.User?.Name ?? "",
            ["racks"] = string.Join(',',ids), ["scope"] = scope.ToString(),
            ["fade"] = MomentFade.ToString(CultureInfo.InvariantCulture)
        });
        MomentName = MomentNotes = "";
    }

    [RelayCommand] private Task HoldCues() => Command("cue.hold");

    [RelayCommand] private Task ApplyRackTempo()
    {
        var ids = MarkedIds();
        if (!LiveStrips.Any(r => (ids.Length == 0 || r.Marked) && r.Inserts.Any(i => i.Item.Type == "delay")))
        {
            Notice = "No built-in delays in the target racks.";
            return Task.CompletedTask;
        }
        var args = new Dictionary<string,string> { ["bpm"] = RackTempo.ToString(CultureInfo.InvariantCulture) };
        if (ids.Length > 0) args["racks"] = string.Join(',',ids);
        return Command("live.tempo",args);
    }

    [RelayCommand] private async Task TapRackTempo()
    {
        var now = DateTime.UtcNow;
        if (_showTaps.Count > 0 && (now - _showTaps[^1]).TotalSeconds > 2) _showTaps.Clear();
        _showTaps.Add(now);
        if (_showTaps.Count > 6) _showTaps.RemoveAt(0);
        if (Effects.TempoFrom(_showTaps) is not {} bpm) return;
        RackTempo = bpm;
        await ApplyRackTempo();
    }
}
