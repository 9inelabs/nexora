using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Config;

namespace NexAudio.App.ViewModels;

/// <summary>
/// Studio-only: a PC that edits recordings and never runs the room. The desk tabs are hidden, Studio is the home
/// page and the desk is kept offline (no X32 link, no failsafe heartbeat, no stream), so a laptop in the office can
/// open a recording brought over on a USB stick without touching anything at church.
/// </summary>
public partial class NexAudioViewModel
{
    private static string StudioOnlyFile => Path.Combine(AppPaths.LocalDir, "studio-only.txt");
    private bool? _studioOnly;
    private bool _studioOnlyOfflineSent;

    /// <summary>Kept for this PC, whoever signs in.</summary>
    public bool StudioOnly
    {
        get => _studioOnly ??= File.Exists(StudioOnlyFile);
        set
        {
            if (value == StudioOnly) return;
            if (value && IsRemoteDesk) return;
            if (value && IsRecording)
            {
                Notice = "Stop the recording first. A Studio-only PC does not run the desk.";
                OnPropertyChanged();
                return;
            }
            _studioOnly = value;
            try
            {
                if (value) File.WriteAllText(StudioOnlyFile, "This PC opens NEX-Audio for Studio only.");
                else File.Delete(StudioOnlyFile);
            }
            catch (Exception ex) { AppLog.Write("Studio-only: " + ex.Message); }
            _studioOnlyOfflineSent = false;
            if (value)
            {
                EnsureStudioOnlyOffline();
                Tab = NexAudioTab.Studio;
                Notice = "Studio only. The desk pages are hidden and nothing reaches an X32, the failsafe or the stream from this PC.";
            }
            else
            {
                GoOnlineCommand.Execute(null);
                Notice = "The whole desk is back on this PC.";
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowDeskTabs));
            OnPropertyChanged(nameof(ShowOfflineBanner));
            Studio.StudioOnlyChanged();
        }
    }

    public bool ShowDeskTabs => !StudioOnly;
    /// <summary>The "preparing a show" banner: a Studio-only PC is always offline, so it would only be noise there.</summary>
    public bool ShowOfflineBanner => IsOffline && !StudioOnly;
    public bool CanBeStudioOnly => IsLocalDesk;

    /// <summary>Called with every desk report: a Studio-only PC keeps its desk offline.</summary>
    private void EnsureStudioOnlyOffline()
    {
        if (!StudioOnly || IsRemoteDesk || _studioOnlyOfflineSent || !EngineLinked) return;
        if (DeskStatus.Settings.Offline) { _studioOnlyOfflineSent = true; return; }
        _studioOnlyOfflineSent = true;
        _ = Command("desk.offline", new() { ["on"] = "true" });
        _x32.Disconnect();
    }

    private void StartStudioOnly()
    {
        if (StudioOnly && !IsRemoteDesk) Tab = NexAudioTab.Studio;
    }

    [RelayCommand] private void LeaveStudioOnly() => StudioOnly = false;
}
