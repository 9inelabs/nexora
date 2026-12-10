using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Controls;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// The Live Output control screen. Across the top, one compact chip per screen (small live picture, type, status);
/// pick one to work on, or "All screens" to work on every screen at once. On the left, one row per terminal with a
/// dot per screen to put it on or take it off in one click. In the middle, Preview and Live side by side with Go live
/// and Clear, and a clear bar that is always there. Tools (media, cameras, recording, service) sit on the right.
/// Screen setup lives in Settings.
/// </summary>
public sealed partial class LiveOutputViewModel : ViewModelBase, IKeyHandler
{
    private readonly DispatcherTimer _clock;

    public LiveOutputViewModel()
    {
        Live.PropertyChanged += OnLive;
        if (S.Output is { } o) o.Changed += OnOutputChanged;
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            OnPropertyChanged(nameof(Clock));
            OnPropertyChanged(nameof(OutputStatus));
        });
        _clock.Start();
        Sync();
        LoadMacros();
        InitExtras();
    }

    public ObservableCollection<ScreenTab> Screens { get; } = [];
    public ObservableCollection<SourceCard> Sources { get; } = [];
    public ObservableCollection<LiveItemChip> OnAir { get; } = [];

    [ObservableProperty] private ScreenTab? _selectedScreen;
    [ObservableProperty] private SourceCard? _previewSource;
    [ObservableProperty] private ScreenFrame? _programFrame;
    [ObservableProperty] private ScreenKind _programKind;
    [ObservableProperty] private string _programInfo = "";
    [ObservableProperty] private ScreenFrame? _previewFrame;
    [ObservableProperty] private string _previewInfo = "Click a terminal to preview what it is sending.";
    [ObservableProperty] private bool _logoActive;
    [ObservableProperty] private bool _blackActive;
    [ObservableProperty] private bool _programIsLive;
    [ObservableProperty] private bool _allScreens;

    /// <summary>The screens a button works on: the picked one, or every screen when "All screens" is on.</summary>
    private IReadOnlyList<ScreenTab> Targets => AllScreens ? Screens.ToList() : SelectedScreen is { } s ? [s] : [];

    public string TargetText => AllScreens ? "All screens" : SelectedScreen?.Name ?? "";
    public bool HasOnAir => OnAir.Count > 0;

    partial void OnAllScreensChanged(bool value)
    {
        foreach (var t in Screens) t.IsTarget = value || t == SelectedScreen;
        OnPropertyChanged(nameof(TargetText));
    }

    public Branding Branding => Live.Branding;
    public string Clock => DateTime.Now.ToString("hh:mm tt");
    public bool HasSources => Sources.Count > 0;
    public bool NoSources => Sources.Count == 0;
    public bool CanTake => (PendingLayout is not null || PreviewSource?.HasContent == true) && SelectedScreen is not null;
    public bool CanClear => ProgramFrame is { Items.Count: > 0 } or { Props.Count: > 0 } or { Message: not null } or { Breaker: not null } || Screens.Any(s => s.IsLive && (AllScreens || s == SelectedScreen));

    public string ConnectedText
    {
        get
        {
            var n = Live.Snapshot.Clients.Count(c => c.Kind == ClientKind.Terminal && c.PcId != S.Config.PcId);
            return n == 1 ? "1 terminal connected" : $"{n} terminals connected";
        }
    }

    public bool IsLocal => S.IsLiveOutputPc;
    public string OutputStatus => S.Output switch
    {
        null => "Output windows run on the Live Output PC",
        { IsRunning: true } o => o.Restarts > 0 ? $"Output running · restarted {o.Restarts}×" : "Output running",
        { LastError: { } err } => "Output not running · " + err,
        _ => "Starting output…",
    };
    public bool OutputOk => S.Output?.IsRunning == true;

    // ---------- Commands ----------

    [RelayCommand]
    private void SelectScreen(ScreenTab tab)
    {
        SelectedScreen = tab;
        Sync();
    }

    /// <summary>Pin live, or take down, on the screen being worked on (or on every screen).</summary>
    [RelayCommand]
    private async Task Primary(SourceCard card)
    {
        if (SelectedScreen is null || Live.Client is not { } c) return;
        var action = card.State == RouteState.Live ? RouteAction.TakeDown : RouteAction.Pin;
        foreach (var t in Targets)
        {
            var now = card.Info?.RouteOn(t.Id) ?? RouteState.NotRouted;
            if (action == RouteAction.TakeDown ? now == RouteState.Live : now != RouteState.Live) await c.RouteAsync(card.Key, t.Id, action);
        }
    }

    /// <summary>One screen dot on a terminal's row: on that screen, or off it.</summary>
    [RelayCommand]
    private async Task ToggleRoute(RouteDot dot)
    {
        if (Live.Client is not { } c) return;
        await c.RouteAsync(dot.SourceKey, dot.ScreenId, dot.IsLive ? RouteAction.TakeDown : RouteAction.Pin);
    }

    /// <summary>Takes one thing off the air (a chip under Live).</summary>
    [RelayCommand]
    private async Task TakeOff(LiveItemChip chip)
    {
        if (Live.Client is not { } c) return;
        foreach (var t in Targets)
        {
            if (chip.Breaker is not null) await c.SendAsync(new BreakerCommand(t.Id, null));
            else if (chip.Layout is not null) await c.SendAsync(new LayoutCommand(t.Id, null));
            else if (chip.Prop is { } prop) await c.SendAsync(new PropCommand(t.Id, prop.Id, false));
            else if (chip.Message is not null) await c.ScreenAsync(t.Id, ScreenAction.ClearMessages);
            else await c.RouteAsync(chip.SourceKey, t.Id, RouteAction.TakeDown);
        }
    }

    [RelayCommand]
    private async Task Unroute(SourceCard card)
    {
        if (SelectedScreen is null || Live.Client is not { } c) return;
        foreach (var t in Targets) await c.RouteAsync(card.Key, t.Id, RouteAction.Unroute);
    }

    [RelayCommand]
    private async Task Forget(SourceCard card)
    {
        if (Live.Client is not { } c || SelectedScreen is null) return;
        await c.RouteAsync(card.Key, SelectedScreen.Id, RouteAction.Forget);
    }

    [RelayCommand]
    private void Preview(SourceCard card)
    {
        PreviewSource = card;
        foreach (var s in Sources) s.IsPreviewed = s == card;
        PendingLayout = null;
        UpdatePreview();
    }

    [RelayCommand]
    private async Task Take()
    {
        // A layout prepared in Preview goes live.
        if (PendingLayout is not null) { await TakeLayout(); return; }
        if (PreviewSource is null || SelectedScreen is null || Live.Client is not { } c) return;
        foreach (var t in Targets) await c.RouteAsync(PreviewSource.Key, t.Id, RouteAction.Take);
    }

    [RelayCommand] private Task Logo() => Master(MasterMode.Logo);
    [RelayCommand] private Task Black() => Master(MasterMode.Black);
    [RelayCommand] private Task ClearText() => Screen(ScreenAction.ClearText);
    [RelayCommand] private Task ClearAll() => Screen(ScreenAction.ClearAll);
    [RelayCommand] private Task ClearMedia() => Screen(ScreenAction.ClearMedia);
    [RelayCommand] private Task ClearCameraLayer() => Screen(ScreenAction.ClearCamera);
    [RelayCommand] private Task ClearOverlays() => Screen(ScreenAction.ClearOverlays);

    /// <summary>Logo and Black: on every target if the one being looked at is off, else off everywhere (so all screens stay in step).</summary>
    private async Task Master(MasterMode mode)
    {
        if (SelectedScreen is null || Live.Client is not { } c) return;
        var on = Live.Snapshot.FrameFor(SelectedScreen.Id)?.Master == mode;
        foreach (var t in Targets)
        {
            var now = Live.Snapshot.FrameFor(t.Id)?.Master;
            if (on) { if (now == mode) await c.ScreenAsync(t.Id, ScreenAction.Normal); }
            else if (now != mode) await c.ScreenAsync(t.Id, mode == MasterMode.Logo ? ScreenAction.Logo : ScreenAction.Black);
        }
    }

    [RelayCommand]
    private void RestartOutput() => S.Output?.Restart();

    private async Task Screen(ScreenAction a)
    {
        if (SelectedScreen is null || Live.Client is not { } c) return;
        foreach (var t in Targets) await c.ScreenAsync(t.Id, a);
    }

    /// <summary>F1–F8: pin / take down terminal 1–8 on the selected screen (or all). Tab: next screen. A: all screens.</summary>
    public bool HandleKey(Key key, KeyModifiers mods)
    {
        // Shift+1..9: the layouts in the order of their buttons (1 = full screen).
        if (mods == KeyModifiers.Shift && key is >= Key.D1 and <= Key.D9)
        {
            var i = key - Key.D1;
            if (i < LayoutRows.Count) _ = ApplyLayout(LayoutRows[i]);
            return true;
        }
        if (key is >= Key.F1 and <= Key.F8)
        {
            var i = key - Key.F1;
            if (i < Sources.Count) _ = Primary(Sources[i]);
            return true;
        }
        if (key == Key.A && mods == KeyModifiers.None)
        {
            AllScreens = !AllScreens;
            return true;
        }
        if (key == Key.Tab && mods == KeyModifiers.None && Screens.Count > 1)
        {
            var i = SelectedScreen is null ? 0 : (Screens.IndexOf(SelectedScreen) + 1) % Screens.Count;
            SelectScreen(Screens[i]);
            return true;
        }
        return false;
    }

    // ---------- Sync from the live snapshot ----------

    private void OnLive(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Live.Snapshot)) Sync();
        if (e.PropertyName is nameof(Live.Library))
        {
            OnPropertyChanged(nameof(StreamText));
            if (_extrasReady) LoadMediaBin();
            LoadLooksLibrary();
            LoadMacros();
            LoadBreakers();
            LoadLayouts();
        }
        if (e.PropertyName is nameof(Live.Engine)) SyncExtras(fromSnapshot: false);
        if (e.PropertyName is nameof(Live.Info))
        {
            OnPropertyChanged(nameof(Branding));
        }
    }

    private void OnOutputChanged() => Dispatcher.UIThread.Post(() =>
    {
        OnPropertyChanged(nameof(OutputStatus));
        OnPropertyChanged(nameof(OutputOk));
    });

    private void Sync()
    {
        var snap = Live.Snapshot;

        // Screens
        var selectedId = SelectedScreen?.Id;
        if (!Screens.Select(s => s.Id).SequenceEqual(snap.Screens.Select(s => s.Id)))
        {
            Screens.Clear();
            foreach (var s in snap.Screens) Screens.Add(new ScreenTab(s.Id));
        }
        foreach (var tab in Screens)
        {
            var info = snap.Screens.First(s => s.Id == tab.Id);
            var frame = snap.FrameFor(tab.Id);
            tab.Update(info, frame);
        }
        SelectedScreen = Screens.FirstOrDefault(s => s.Id == selectedId) ?? Screens.FirstOrDefault();
        foreach (var t in Screens)
        {
            t.IsSelected = t == SelectedScreen;
            t.IsTarget = AllScreens || t.IsSelected;
        }
        OnPropertyChanged(nameof(TargetText));

        // Terminals (sources)
        var screenId = SelectedScreen?.Id ?? "";
        if (!Sources.Select(s => s.Key).SequenceEqual(snap.Sources.Select(s => s.Key)))
        {
            Sources.Clear();
            foreach (var s in snap.Sources) Sources.Add(new SourceCard(s.Key));
        }
        for (var i = 0; i < Sources.Count; i++)
        {
            var info = snap.Sources.First(s => s.Key == Sources[i].Key);
            Sources[i].Update(info, screenId, i, snap.Screens);
        }
        PreviewSource = Sources.FirstOrDefault(s => s.Key == PreviewSource?.Key);
        foreach (var s in Sources) s.IsPreviewed = s == PreviewSource;
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(NoSources));
        OnPropertyChanged(nameof(ConnectedText));

        // Program
        if (SelectedScreen is not null)
        {
            var frame = snap.FrameFor(SelectedScreen.Id);
            ProgramFrame = frame;
            ProgramKind = SelectedScreen.Kind;
            LogoActive = frame?.Master == MasterMode.Logo;
            BlackActive = frame?.Master == MasterMode.Black;
            ProgramIsLive = frame is { Master: MasterMode.None } && (frame.Items.Count > 0 || frame.Layout is not null || frame.Props is { Count: > 0 } || frame.Message is not null || frame.Breaker is not null);
            ProgramInfo = frame switch
            {
                { Master: MasterMode.Black } => "Black on screen",
                { Master: MasterMode.Logo } => "Logo on screen",
                { Items.Count: 0 } => Branding.LogoWhenIdle ? "Nothing live · showing the logo screen" : "Nothing live",
                _ => "",
            };
            OnAir.Clear();
            if (frame is { Master: MasterMode.None })
            {
                if (frame.Breaker is { } brk) OnAir.Add(new LiveItemChip(brk));
                if (frame.Layout is { } lay) OnAir.Add(new LiveItemChip(lay));
                foreach (var i in frame.Items) OnAir.Add(new LiveItemChip(i));
                foreach (var p in frame.Props ?? []) OnAir.Add(new LiveItemChip(p));
                if (frame.Message is { } m) OnAir.Add(new LiveItemChip(m));
            }
            OnPropertyChanged(nameof(HasOnAir));
        }
        OnPropertyChanged(nameof(CanClear));

        UpdatePreview();
        SyncExtras();
        SyncLooks();
        SyncBreakers();
        SyncLayouts();
    }

    private void UpdatePreview()
    {
        OnPropertyChanged(nameof(CanTake));
        TakeCommand.NotifyCanExecuteChanged();
        if (PendingLayout is { } pending)
        {
            PreviewFrame = new ScreenFrame("preview", MasterMode.None, [], Layout: FillForPreview(pending));
            PreviewInfo = $"Layout ready · {pending.Layout.Name} · press GO LIVE to take it";
            return;
        }
        if (PreviewSource?.Info is not { } src)
        {
            PreviewFrame = null;
            PreviewInfo = Sources.Count == 0 ? "No terminals yet." : "Click Preview on a terminal to see what it is sending.";
            return;
        }
        var def = Sections.Get(src.Section);
        PreviewFrame = src.Current is null
            ? new ScreenFrame("preview", MasterMode.None, [])
            : new ScreenFrame("preview", MasterMode.None, [new LayerItem(def.Layer, src.Key, src.Label, src.Section, src.Current, true, 0)]);
        PreviewInfo = src.Current is null ? $"{src.Label} · nothing sent yet" : $"{src.Label} · {src.Current.Label ?? src.Current.Text}";
    }

    public override void OnLeave()
    {
        Live.PropertyChanged -= OnLive;
        if (S.Output is { } o) o.Changed -= OnOutputChanged;
        _clock.Stop();
        LeaveExtras();
    }
}

/// <summary>A screen chip across the top: name, type, status and a small live picture.</summary>
public sealed partial class ScreenTab(string id) : ObservableObject
{
    public string Id => id;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _sub = "";
    [ObservableProperty] private ScreenKind _kind;
    [ObservableProperty] private bool _isLive;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isTarget;
    [ObservableProperty] private ScreenFrame? _frame;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isCovered;
    public string Icon => Kind == ScreenKind.Stage ? "stage" : Kind == ScreenKind.Broadcast ? "broadcast" : "monitor";
    public string KindText => Kind switch { ScreenKind.Stage => "Stage", ScreenKind.Broadcast => "Stream", _ => "Audience" };
    public bool IsIdle => !IsLive && !IsCovered;

    /// <summary>A short name for the dots on each terminal's row ("Main", "Stage", "Broadcast").</summary>
    public static string Short(string name)
    {
        var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
        return first.Length > 9 ? first[..9] : first;
    }

    public void Update(ScreenInfo info, ScreenFrame? frame)
    {
        Name = info.Name;
        Kind = info.Kind;
        Frame = frame;
        Sub = $"{(info.Kind == ScreenKind.Stage ? "Stage look" : "Full themes")} · {(info.Display == 0 ? "window" : $"display {info.Display}")}";
        IsLive = frame is { Master: MasterMode.None } && (frame.Items.Count > 0 || frame.Props is { Count: > 0 } || frame.Message is not null || frame.Breaker is not null);
        IsCovered = frame?.Master is MasterMode.Logo or MasterMode.Black;
        Status = frame switch
        {
            { Master: MasterMode.Black } => "Black",
            { Master: MasterMode.Logo } => "Logo",
            { Breaker: { } b } => "Breaker · " + b.Breaker.Name,
            { Items.Count: > 0 } f => "Live · " + f.Items.Count switch { 1 => f.Items[0].SourceLabel.Split(" · ")[0], var n => n + " things" },
            { Message: not null } => "Live · Message",
            { Props.Count: > 0 } => "Live · Prop",
            _ => "Ready",
        };
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(IsIdle));
    }
}

/// <summary>One screen's dot on a terminal's row: live there, held back (standby), or not on it.</summary>
public sealed class RouteDot(string sourceKey, string screenId, string label, string screenName, RouteState state)
{
    public string SourceKey => sourceKey;
    public string ScreenId => screenId;
    public string Label => label;
    public bool IsLive => state == RouteState.Live;
    public bool IsStandby => state == RouteState.Standby;
    public string Tip => state switch
    {
        RouteState.Live => $"On {screenName}: click to take it down",
        RouteState.Standby => $"Taken down from {screenName}: click to bring it back",
        _ => $"Not on {screenName}: click to put it live there",
    };
}

/// <summary>One thing on the air on the screen being looked at, with a button to take it off.</summary>
public sealed class LiveItemChip
{
    public LiveItemChip(LayerItem item)
    {
        SourceKey = item.SourceKey;
        Label = item.SourceLabel.Split(" · ")[0];
        What = item.Content.Label ?? item.Content.Text;
        Icon = Icons.ForSection(item.Section);
        How = item.Follows ? "Pinned" : "Taken";
    }

    public LiveItemChip(PropInfo prop)
    {
        Prop = prop;
        SourceKey = "";
        Label = prop.Name;
        What = "Prop · " + PropInfo.PlaceText(prop.Place);
        Icon = "image";
        How = "Prop";
    }

    public LiveItemChip(BreakerShow breaker)
    {
        Breaker = breaker;
        SourceKey = "";
        Label = breaker.Breaker.Name;
        What = "Breaker: stays up until the next send";
        Icon = "film";
        How = "Breaker";
    }

    public LiveItemChip(ScreenLayout layout)
    {
        Layout = layout;
        SourceKey = "";
        Label = layout.Layout.Name;
        var n = layout.Slots.Count(x => x.SourceKey is not null);
        What = $"Layout: {n} terminal{(n == 1 ? "" : "s")} side by side";
        Icon = "grid";
        How = "Layout";
    }

    public LiveItemChip(MessageShow message)
    {
        Message = message;
        SourceKey = "";
        Label = message.TextAt(DateTime.UtcNow) is var t && t.Length > 28 ? t[..28] + "…" : message.TextAt(DateTime.UtcNow);
        What = message.Text;
        Icon = "send";
        How = "Message";
    }

    public string SourceKey { get; }
    public PropInfo? Prop { get; }
    public MessageShow? Message { get; }
    public BreakerShow? Breaker { get; }
    public ScreenLayout? Layout { get; }
    public string Label { get; }
    public string What { get; }
    public string Icon { get; }
    public string How { get; }
}

/// <summary>A terminal's row: what it is sending, which screens it is on, and its pin button.</summary>
public sealed partial class SourceCard(string key) : ObservableObject
{
    public string Key => key;
    public SourceInfo? Info { get; private set; }

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _sub = "";
    [ObservableProperty] private string _current = "";
    [ObservableProperty] private string _icon = "square";
    [ObservableProperty] private bool _online;
    [ObservableProperty] private RouteState _state;
    [ObservableProperty] private bool _isPreviewed;
    [ObservableProperty] private string _shortcut = "";
    [ObservableProperty] private bool _hasContent;
    [ObservableProperty] private IReadOnlyList<RouteDot> _dots = [];

    public bool IsLive => State == RouteState.Live;
    public bool IsStandby => State == RouteState.Standby;
    public bool IsNotRouted => State == RouteState.NotRouted;
    public bool IsOffline => !Online;
    public string PrimaryLabel => State switch
    {
        RouteState.Live => "Take down",
        RouteState.Standby => "Bring back",
        _ => "Pin live",
    };
    public string PrimaryIcon => State == RouteState.Live ? "takedown" : "pin";
    public string StateText => State switch
    {
        RouteState.Live => "Pinned",
        RouteState.Standby => "Standby",
        _ => Online ? "Ready" : "Offline",
    };

    partial void OnStateChanged(RouteState value)
    {
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsStandby));
        OnPropertyChanged(nameof(IsNotRouted));
        OnPropertyChanged(nameof(PrimaryLabel));
        OnPropertyChanged(nameof(PrimaryIcon));
        OnPropertyChanged(nameof(StateText));
    }

    partial void OnOnlineChanged(bool value)
    {
        OnPropertyChanged(nameof(IsOffline));
        OnPropertyChanged(nameof(StateText));
    }

    public void Update(SourceInfo info, string screenId, int index, IReadOnlyList<ScreenInfo> screens)
    {
        Info = info;
        Title = Sections.Get(info.Section).Title;
        Sub = $"{info.UserName ?? "—"} · {info.PcName}";
        Current = info.Current is null ? "Nothing sent yet" : info.Current.Label ?? info.Current.Text;
        HasContent = info.Current is not null;
        Icon = Icons.ForSection(info.Section);
        Online = info.Online;
        State = info.RouteOn(screenId);
        Shortcut = index < 8 ? $"F{index + 1}" : "";
        var dots = screens.Select(s => new RouteDot(info.Key, s.Id, ScreenTab.Short(s.Name), s.Name, info.RouteOn(s.Id))).ToList();
        if (Dots.Count != dots.Count || Dots.Zip(dots).Any(p => p.First.IsLive != p.Second.IsLive || p.First.IsStandby != p.Second.IsStandby || p.First.Label != p.Second.Label))
            Dots = dots;
    }
}
