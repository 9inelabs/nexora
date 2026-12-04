using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

/// <summary>
/// Routing > Effects rack: every effect bus as one card (its effect, its return and everything that feeds it, with the
/// send levels), the inserts on channels and buses, and how much the PC can still take before an effect is added.
/// </summary>
public sealed partial class NexAudioViewModel
{
    public bool OnRtEffects => RoutingPage == RoutingSection.Effects;
    public ObservableCollection<FxRackCard> FxRack { get; } = [];
    public ObservableCollection<InsertRow> Inserts { get; } = [];
    public bool HasInserts => Inserts.Count > 0;
    public bool CanAddEffect => RoomFor(StripKind.Fx) > 0;
    [ObservableProperty] private string _effectCountText = "";

    partial void OnRoutingPageChanged(RoutingSection value)
    {
        OnPropertyChanged(nameof(OnRtEffects));
        if (value == RoutingSection.Effects) BuildFxRack();
    }

    /// <summary>The number of effects and what the PC is doing now: shown on the rack and before an effect is added.</summary>
    public string EffectBudgetText
    {
        get
        {
            var strips = _mix.AllStrips().ToList();
            var returns = _mix.BusesOf(StripKind.Fx).Count();
            var inserts = strips.Where(x => x.Kind != StripKind.Fx).Sum(x => x.Rack.Count);
            var plugins = strips.Sum(x => x.Rack.Count(r => r.Type == "plugin"));
            var load = !IsRunning
                ? "Start the sound to see how busy the PC is."
                : $"The PC is at {Status.LoadAverage * 100:0}% ({Status.LoadPeak * 100:0}% at its busiest). " +
                  (Status.LoadPeak >= 0.85 ? "That is very close to the limit: do not add another effect before the service."
                   : Status.LoadPeak >= 0.7 ? "There is room, but a reverb or plugin more may be the last."
                   : "Plenty of room for another effect.");
            return $"{returns} of {MixState.MaxFx} effect returns, {inserts} insert{(inserts == 1 ? "" : "s")} on channels and buses" +
                   (plugins > 0 ? $" ({plugins} plugin{(plugins == 1 ? "" : "s")})" : "") + $". {load}";
        }
    }

    private void BuildFxRack()
    {
        FxRack.Clear();
        foreach (var fx in _mix.BusesOf(StripKind.Fx)) FxRack.Add(new FxRackCard(this, fx));
        Inserts.Clear();
        foreach (var s in _mix.AllStrips().Where(x => x.Kind != StripKind.Fx && x.Rack.Count > 0))
            Inserts.Add(new InsertRow(s.Id, s.Kind == StripKind.Channel ? $"{s.Number} {NameOf(s)}" : NameOf(s), new SolidColorBrush(StripColour(s)),
                string.Join(" → ", s.Rack.Select(r => Effects.NameOf(r) + (r.Bypass ? " (bypassed)" : "") + (r.Pre ? " (before EQ)" : ""))), this));
        OnPropertyChanged(nameof(HasInserts));
        OnPropertyChanged(nameof(CanAddEffect));
        EffectCountText = EffectBudgetText;
    }

    /// <summary>The rack's own changes (a send level, a return fader) are sent without rebuilding the cards under the finger.</summary>
    private void RefreshFxRack()
    {
        if (!OnRouting || !OnRtEffects) return;
        if (FxRack.Count != _mix.BusesOf(StripKind.Fx).Count() || FxRack.Any(c => _mix.Find(c.Id) is null)) { BuildFxRack(); return; }
        foreach (var c in FxRack) if (_mix.Find(c.Id) is { } b) c.Update(b);
        EffectCountText = EffectBudgetText;
    }

    internal void OpenStrip(string id)
    {
        SelectStrip(id, true);
        Tab = NexAudioTab.Channel;
    }

    /// <summary>Add effect: the new-bus card on the Mixer, set to an effect.</summary>
    [RelayCommand]
    private void NewEffectBus()
    {
        Tab = NexAudioTab.Mixer;
        NewBus.Reset();
        NewBus.Kind = BusKindChoice.All.First(k => k.Kind == StripKind.Fx);
        NewBus.IsOpen = true;
    }

    internal IEnumerable<Strip> Feeders(Strip fx) =>
        _mix.AllStrips().Where(x => Routing.CanSend(x, fx) && x.SendTo(fx.Id) is { On: true } snd && snd.Level > Db.Floor);

    internal IReadOnlyList<Choice> AddableTo(Strip fx) =>
        _mix.AllStrips().Where(x => Routing.CanSend(x, fx) && !(x.SendTo(fx.Id) is { On: true } snd && snd.Level > Db.Floor) && !Routing.WouldLoop(_mix, x.Id, fx.Id))
            .Select(x => new Choice(x.Id, x.Kind == StripKind.Channel ? $"{x.Number}  {NameOf(x)}" : NameOf(x))).ToList();
}

/// <summary>One effect bus on the rack.</summary>
public sealed partial class FxRackCard : ObservableObject
{
    private readonly NexAudioViewModel _owner;
    private bool _updating;

    public FxRackCard(NexAudioViewModel owner, Strip fx)
    {
        _owner = owner;
        Id = fx.Id;
        Update(fx);
    }

    public string Id { get; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private IBrush _colour = Brushes.Gray;
    [ObservableProperty] private string _effectText = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private double _returnLevel;
    [ObservableProperty] private string _returnText = "";
    [ObservableProperty] private bool _mute;
    [ObservableProperty] private bool _toMain;
    [ObservableProperty] private string _feedCountText = "";
    [ObservableProperty] private Choice? _addFeed;
    public ObservableCollection<FxFeedRow> Feeds { get; } = [];
    public ObservableCollection<Choice> Addable { get; } = [];
    public bool NoFeeds => Feeds.Count == 0;

    internal void Update(Strip fx)
    {
        _updating = true;
        Name = _owner.NameOf(fx);
        Colour = new SolidColorBrush(_owner.StripColour(fx));
        EffectText = fx.Rack.Count == 0 ? "No effect yet" : string.Join(" → ", fx.Rack.Select(r => Effects.NameOf(r) + (r.Bypass ? " (bypassed)" : "")));
        Detail = $"{(fx.Stereo ? "Stereo" : "Mono")} · sends taken {MixState.TapShort(MixState.DefaultTap(fx)).ToLowerInvariant()}";
        ReturnLevel = Math.Max(-60, fx.Fader);
        ReturnText = fx.Fader <= Db.Floor ? "-∞" : fx.Fader.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        Mute = fx.Mute;
        ToMain = fx.ToMain;
        var feeders = _owner.Feeders(fx).ToList();
        if (feeders.Count != Feeds.Count || feeders.Where((x, i) => Feeds[i].Id != x.Id).Any())
        {
            Feeds.Clear();
            foreach (var f in feeders) Feeds.Add(new FxFeedRow(_owner, f, fx.Id));
            Addable.Clear();
            foreach (var c in _owner.AddableTo(fx)) Addable.Add(c);
            OnPropertyChanged(nameof(NoFeeds));
        }
        else
            for (var i = 0; i < feeders.Count; i++) Feeds[i].Update(feeders[i], fx.Id);
        FeedCountText = feeders.Count switch { 0 => "Nothing feeds it yet", 1 => "Fed by 1", var n => $"Fed by {n}" };
        _updating = false;
    }

    partial void OnReturnLevelChanged(double value)
    {
        if (_updating) return;
        var db = value <= -59.5 ? Db.Floor : Math.Round(value, 1);
        ReturnText = db <= Db.Floor ? "-∞" : db.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        _owner.Queue($"{Id}.fader", db);
    }

    partial void OnAddFeedChanged(Choice? value)
    {
        if (_updating || value is null) return;
        // A new send starts at -10 dB, switched on, from the bus's usual tap point.
        _owner.Queue($"{value.Value}.send.{Id}.on", true);
        _owner.Queue($"{value.Value}.send.{Id}.level", -10.0);
        AddFeed = null;
    }

    [RelayCommand] private void ToggleMute() => _owner.Queue($"{Id}.mute", !Mute);
    [RelayCommand] private void ToggleMain() => _owner.Queue($"{Id}.toMain", !ToMain);
    [RelayCommand] private void Open() => _owner.OpenStrip(Id);
}

/// <summary>A channel or bus feeding an effect, with its send level.</summary>
public sealed partial class FxFeedRow : ObservableObject
{
    private readonly NexAudioViewModel _owner;
    private string _bus = "";
    private bool _updating;

    public FxFeedRow(NexAudioViewModel owner, Strip from, string bus)
    {
        _owner = owner;
        Id = from.Id;
        Update(from, bus);
    }

    public string Id { get; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private IBrush _colour = Brushes.Gray;
    [ObservableProperty] private double _level;
    [ObservableProperty] private string _levelText = "";
    [ObservableProperty] private string _tapText = "";

    internal void Update(Strip from, string bus)
    {
        _updating = true;
        _bus = bus;
        Name = from.Kind == StripKind.Channel ? $"{from.Number}  {_owner.NameOf(from)}" : _owner.NameOf(from);
        Colour = new SolidColorBrush(_owner.StripColour(from));
        var send = from.SendTo(bus);
        Level = Math.Max(-60, send?.Level ?? Db.Floor);
        LevelText = Text(send?.Level ?? Db.Floor);
        TapText = send is null ? "" : MixState.TapShort(send.Tap);
        _updating = false;
    }

    private static string Text(double db) => db <= Db.Floor ? "-∞" : db.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    partial void OnLevelChanged(double value)
    {
        if (_updating) return;
        var db = value <= -59.5 ? Db.Floor : Math.Round(value, 1);
        LevelText = Text(db);
        _owner.Queue($"{Id}.send.{_bus}.level", db);
    }

    /// <summary>Takes it off this effect (the level is kept, so switching it back on returns to it).</summary>
    [RelayCommand] private void Remove() => _owner.Queue($"{Id}.send.{_bus}.on", false);
    [RelayCommand] private void Open() => _owner.OpenStrip(Id);
}

/// <summary>A channel or bus with effects or plugins inserted in it.</summary>
public sealed partial class InsertRow(string id, string name, IBrush colour, string chain, NexAudioViewModel owner)
{
    public string Name { get; } = name;
    public IBrush Colour { get; } = colour;
    public string Chain { get; } = chain;
    [RelayCommand] private void Open() => owner.OpenStrip(id);
}
