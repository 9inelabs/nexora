using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

public sealed partial class NexAudioViewModel
{
    private RackRemoval? _removal;
    [ObservableProperty] private bool _removalOpen;
    [ObservableProperty] private bool _removalPassThrough;
    [ObservableProperty] private bool _removalHasReturns;
    [ObservableProperty] private string _removalSummary = "";
    [ObservableProperty] private string _removalDetails = "";

    [RelayCommand] private void ReviewRemoval(string target)
    {
        if (!EngineLinked || !CanMix || !_mixReceived || !RackOverview) { Notice = "Connect with mix access first."; return; }
        if (LiveLocked) { Notice = "Unlock patching before removing racks."; return; }
        if (WireDirty) { Notice = "Apply or discard the Patchbay draft before removing racks."; return; }
        string[] ids = target switch
        {
            "all" => LiveStrips.Select(r => r.Strip.Id).ToArray(),
            "selected" => MarkedIds(),
            _ => [target]
        };
        CancelRemoval();
        RemovalPassThrough = false;
        _removal = new RackRemoval(_mixRev, ids, false);
        RefreshRemoval();
    }

    partial void OnRemovalPassThroughChanged(bool value)
    {
        if (_removal == null) return;
        _removal = _removal with { PassThrough = value };
        RefreshRemoval();
    }

    private void RefreshRemoval()
    {
        if (_removal == null) return;
        try
        {
            (RemovalSummary, RemovalDetails, RemovalHasReturns) = _removal.Preview(_mix, _mixRev);
            RemovalOpen = true;
        }
        catch (InvalidOperationException e) { CancelRemoval(); Notice = e.Message; }
    }

    private void InvalidateRemoval()
    {
        if (_removal == null || _removal.Revision == _mixRev) return;
        CancelRemoval();
        Notice = "The desk changed. Review rack removal again.";
    }

    [RelayCommand] private void CancelRemoval()
    {
        _removal = null;
        RemovalOpen = false;
    }

    [RelayCommand] private async Task ConfirmRemoval()
    {
        InvalidateRemoval();
        if (_removal is not { } edit || !RemovalOpen) return;
        CancelRemoval();
        if (!CanMix || LiveLocked || WireDirty || !RackOverview || !EngineLinked) return;
        ClearLiveReview();
        await Command("live.remove", data:edit);
    }
}
