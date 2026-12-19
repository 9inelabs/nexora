using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Engine;
using Nexora.Audio.X32;
using Nexora.Core.Config;

namespace NexAudio.App.ViewModels;

public sealed partial class RackReturnChoice(int number) : ObservableObject
{
    public int Number { get; } = number;
    public string Label => $"{Number:00}";
    [ObservableProperty] private bool _included;
    [ObservableProperty] private int _channel = number;
    [ObservableProperty] private string _rack = "";
    public int[] Channels { get; } = Enumerable.Range(1,32).ToArray();
}

public sealed partial class NexAudioViewModel
{
    public bool ConsoleSetup => WirePage == 3;
    public RackReturnChoice[] ConsoleChoices { get; } = Enumerable.Range(1,32).Select(i => new RackReturnChoice(i)).ToArray();
    public RackReturnChoice[] ConsoleSelected => ConsoleChoices.Where(r => r.Included).ToArray();
    public string ConsoleCount => $"{ConsoleSelected.Length} / 32";
    [ObservableProperty] private int _consoleStep;
    [ObservableProperty] private bool _consoleWorking;
    [ObservableProperty] private bool _consoleMuted;
    [ObservableProperty] private bool _consoleReviewed;
    [ObservableProperty] private string _consoleNote = "Link the console over Ethernet and check the USB driver.";
    [ObservableProperty] private string _consoleIdentity = "No routing scan";
    [ObservableProperty] private string _consoleDetails = "";
    [ObservableProperty] private string _consoleAction = "Apply to X32";
    [ObservableProperty] private ConsoleRouteRow[] _consoleRows = [];
    [ObservableProperty] private string[] _routeBackups = [];
    [ObservableProperty] private string? _selectedBackup;
    private ConsolePatch? _consolePlan;
    private bool _restoring;
    private long _reviewRevision;
    private string? _reviewDriver;
    private bool _choicesReady;
    private static string RouteDirectory => Path.Combine(AppPaths.BackupsDir,"X32");
    public bool DeviceStep => ConsoleStep == 0;
    public bool InputStep => ConsoleStep == 1;
    public bool RouteStep => ConsoleStep == 2;
    public bool VerifyStep => ConsoleStep == 3;
    public string ConsoleHeading => new[] { "01    Device and USB signal", "02    Map card returns", "03    Review X32 routing", "04    Verify and recover" }[ConsoleStep];
    public string ConsoleDriver => Status.Driver ?? "No audio device";
    public string ConsoleIO => $"{Status.Inputs} in  /  {Status.Outputs} out";
    public ConsoleReturn[] ConsoleMatrix => ConsoleSelected.Select(r => new ConsoleReturn(r.Number,r.Channel)).ToArray();
    partial void OnX32AddressChanged(string value)
    {
        ConsoleIdentity = "No routing scan";
        ResetConsoleReview();
    }
    partial void OnConsoleStepChanged(int value)
    {
        foreach (var name in new[]{nameof(DeviceStep),nameof(InputStep),nameof(RouteStep),nameof(VerifyStep),nameof(ConsoleHeading)})
            OnPropertyChanged(name);
    }

    private void ResetConsoleReview()
    {
        ConsoleReviewed = ConsoleMuted = false;
        _consolePlan = null;
        ConsoleRows = [];
        ConsoleDetails = "";
    }

    [RelayCommand] private void SetupConsole()
    {
        LiveEditing = false;
        ClearLiveReview();
        WirePage = 3;
        ConsoleStep = 0;
        if (!_choicesReady)
        {
            foreach (var choice in ConsoleChoices)
                choice.PropertyChanged += (_,change) =>
                {
                    ResetConsoleReview();
                    OnPropertyChanged(nameof(ConsoleMatrix));
                    if (change.PropertyName != nameof(RackReturnChoice.Included)) return;
                    OnPropertyChanged(nameof(ConsoleSelected));
                    OnPropertyChanged(nameof(ConsoleCount));
                };
            _choicesReady = true;
        }
        MapConsole("auto");
        LoadRouteBackups();
    }

    private void LoadRouteBackups()
    {
        try
        {
            RouteBackups = Directory.Exists(RouteDirectory) ? Directory.GetFiles(RouteDirectory,"routing-*.json")
                .OrderDescending().Select(f => Path.GetFileName(f)).ToArray() : [];
            SelectedBackup = RouteBackups.FirstOrDefault();
        }
        catch (Exception e) { ConsoleNote = e.Message; }
    }

    [RelayCommand] private void MapConsole(string mode)
    {
        ResetConsoleReview();
        foreach (var r in ConsoleChoices)
        {
            var path = _mix.Outputs[r.Number-1].Source;
            var strip = _mix.Find(path.Split(':')[0]);
            r.Rack = strip?.LiveInput != null ? strip.Name : "Unassigned";
            if (mode == "refresh") continue;
            r.Channel = r.Number;
            r.Included = mode == "auto" && strip?.LiveInput != null;
        }
    }

    [RelayCommand] private void ConsolePage(string step)
    {
        ResetConsoleReview();
        ConsoleStep = int.Parse(step);
        if (InputStep) MapConsole("refresh");
        if (VerifyStep) LoadRouteBackups();
    }

    private bool ConsoleAllowed(ConsolePatch patch) => ConsoleSetup && !LiveLocked && CanMix && !IsRemoteDesk &&
        ConsoleMuted && _consolePlan == patch && _x32.Address == patch.Before.Device.Address &&
        (_restoring || (_mixReceived && !WireDirty && EngineLinked && IsRunning && Status.Driver == _reviewDriver &&
            !string.IsNullOrWhiteSpace(Status.Driver) && Status.Driver != SimulatedDevice.DeviceName &&
            Status.Inputs >= 32 && Status.Outputs >= 32 && _mixRev == _reviewRevision));

    [RelayCommand] private async Task ConsoleOperation(string action)
    {
        if (ConsoleWorking) return;
        ConsoleWorking = true;
        try
        {
            if (!X32Connected || _x32.Address is not {} address || X32Busy || X32Address.Trim() != address)
                throw new InvalidOperationException("Link the X32 on the Device page first.");
            using var link = new X32PatchLink(address);
            if (action == "apply")
            {
                if (_consolePlan is not {} patch || !ConsoleReviewed || !ConsoleAllowed(patch))
                    throw new InvalidOperationException("Check lock, local mix access and driver. A new patch needs live 32×32 USB, no pending rack edits and a current review.");
                ConsoleNote = "Checking routing, saving backup and verifying changes…";
                await link.Commit(patch,RouteDirectory,() => ConsoleAllowed(patch),_restoring);
                ConsoleNote = _restoring ? "Previous console routing restored and verified." : "Console readback matches. Check the audio in headphones before unmuting.";
                ConsoleStep = 3;
                ConsoleReviewed = ConsoleMuted = false;
                _consolePlan = null;
                return;
            }
            if (action == "save" && _consolePlan is {} reviewed)
            {
                ConsoleNote = $"Saved {Path.GetFileName(X32PatchLink.Save(reviewed,RouteDirectory))}";
                return;
            }
            ResetConsoleReview();
            ConsoleNote = "Reading console routing over OSC…";
            var snapshot = await link.Scan();
            if (!ConsoleSetup || _x32.Address != address) return;
            ConsoleIdentity = $"{snapshot.Device.Name}   ·   {snapshot.Device.Model}   ·   {snapshot.Device.Firmware}   ·   {address}";
            if (action == "scan")
            {
                ConsoleNote = "Console routing read. Select the USB returns and check their destinations.";
                return;
            }
            _restoring = action == "restore";
            _reviewRevision = _mixRev;
            _reviewDriver = Status.Driver;
            ConsoleStep = action == "verify" ? 3 : 2;
            if (_restoring)
            {
                if (SelectedBackup == null || !RouteBackups.Contains(SelectedBackup))
                    throw new InvalidOperationException("Choose a routing backup.");
                var saved = JsonSerializer.Deserialize<ConsolePatch>(File.ReadAllText(Path.Combine(RouteDirectory,SelectedBackup)))
                    ?? throw new InvalidDataException("Invalid backup.");
                _consolePlan = saved.Recovery(snapshot);
            }
            else
                _consolePlan = X32Routing.Plan(snapshot,_mix,ConsoleMatrix);
            var plan = _consolePlan;
            ConsoleRows = plan.Rows;
            ConsoleAction = _restoring ? "Restore routing" : "Apply to X32";
            ConsoleDetails = string.Join("\n",plan.Changes.Select(k => $"{k}     {plan.Before[k]}  →  {plan.After[k]}"));
            ConsoleReviewed = plan.Changes.Any() && action != "verify";
            ConsoleNote = !plan.Changes.Any() ? "Console routing matches. Check the audio path before unmuting." :
                action == "verify" ? "Mapping differs. Review the patch before applying." :
                _restoring ? "Recovery preview. Check the original destinations and exact changes." :
                $"{plan.Changes.Count()} changes. User In slots in the listed banks will be replaced. Check the details.";
        }
        catch (Exception e)
        {
            ResetConsoleReview();
            ConsoleNote = e.Message;
        }
        finally
        {
            ConsoleWorking = false;
            if (action is "apply" or "save") LoadRouteBackups();
        }
    }
}
