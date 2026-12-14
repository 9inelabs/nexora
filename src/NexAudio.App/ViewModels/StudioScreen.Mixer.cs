using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Mix;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>
/// Studio, phase 3: Studio's own mixer, in a drawer under the timeline. It is a copy of the desk (taken when the
/// recording began), fed by the Studio tracks; nothing on it reaches the live desk.
/// </summary>
public sealed partial class StudioScreen
{
    [ObservableProperty] private bool _mixerOpen;

    public bool HasMix => _st.HasMix;
    public bool PlainMix => _st.State != Nexora.Audio.Studio.StudioState.Closed && !_st.HasMix;
    public bool CanStartFromSnapshot => _st.Dir is { } d && StudioMix.HasSnapshot(d);
    public string MixStateText => HasMix
        ? "Studio's own mix, copied from the desk. Changes here never reach the live desk."
        : CanStartFromSnapshot
            ? "Plain mix: each track's level and pan only. Start from the desk to hear the recording with the desk's EQ, dynamics, effects and returns, as it was when recording began."
            : "Plain mix: each track's level and pan only. This recording has no saved desk settings, so Studio can start from the desk as it is now.";

    public ObservableCollection<StudioStripRow> MixStrips { get; } = [];
    public ObservableCollection<StudioStripRow> MixReturns { get; } = [];
    public ObservableCollection<AddChoice> EffectChoices => _vm.AddChoices;

    [RelayCommand] private void ToggleMixer() => MixerOpen = !MixerOpen;
    [RelayCommand] private void StartFromSnapshot() => Op("mix.start", ("from", "snapshot"));
    [RelayCommand] private void StartFromDeskNow() => Op("mix.start", ("from", "desk"));
    [RelayCommand] private void PlainMixOn() => Op("mix.off");

    /// <summary>Reads the mix out of the session and brings the strips up to date (in place, so a fader being dragged stays put).</summary>
    private void BuildMixer(StudioSession s)
    {
        var m = StudioMix.Read(s);
        if (m is null)
        {
            MixStrips.Clear();
            MixReturns.Clear();
            RaiseMixer();
            return;
        }
        var fx = m.Buses.Where(b => b.Kind == StripKind.Fx).ToList();
        var rows = new List<(string Id, Strip Strip, StudioTrack? Track)>();
        foreach (var t in s.Tracks.Where(t => t.Input >= 1 && t.Input <= m.Channels.Count))
            rows.Add((m.Channels[t.Input - 1].Id, m.Channels[t.Input - 1], t));
        SyncStrips(MixStrips, rows, fx, m);
        SyncStrips(MixReturns, fx.Select(b => (b.Id, b, (StudioTrack?)null)).Append((m.Main.Id, m.Main, null)).ToList(), [], m);
        RaiseMixer();
    }

    private void SyncStrips(ObservableCollection<StudioStripRow> list, List<(string Id, Strip Strip, StudioTrack? Track)> rows, List<Strip> fx, MixState m)
    {
        if (list.Select(r => r.Id).SequenceEqual(rows.Select(r => r.Id)))
        {
            for (var i = 0; i < rows.Count; i++) list[i].Update(rows[i].Strip, rows[i].Track, fx);
            return;
        }
        list.Clear();
        foreach (var (id, strip, track) in rows)
        {
            var colour = track is not null ? TrackColour(track.Colour, track.Input) : TrackColour(strip.Colour, strip.Kind == StripKind.Main ? 0 : 99);
            var row = new StudioStripRow(this, id, new SolidColorBrush(colour));
            row.Update(strip, track, fx);
            list.Add(row);
        }
    }

    private void RaiseMixer()
    {
        foreach (var p in new[] { nameof(HasMix), nameof(PlainMix), nameof(CanStartFromSnapshot), nameof(MixStateText) }) OnPropertyChanged(p);
    }

    /// <summary>Meters: each track's level while Studio plays.</summary>
    private void ApplyMixLevels()
    {
        if (_session is null) return;
        var levels = _st.Levels;
        foreach (var row in MixStrips)
        {
            var i = row.TrackIndex(_session);
            row.Level = levels is not null && i >= 0 && i < levels.Length ? levels[i] : 0;
        }
    }

    internal void MixSet(string path, object value)
    {
        var json = value switch
        {
            bool b => b ? "true" : "false",
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            _ => "\"" + value + "\"",
        };
        Op("mix.set", ("path", path), ("value", json));
    }

    internal void AddEffect(string strip, AddChoice c)
    {
        var args = new Dictionary<string, string> { ["op"] = "mix.rack.add", ["strip"] = strip, ["type"] = c.Type };
        if (c.Style is { } st) args["style"] = st;
        object? data = c.Plugin is { } p ? new PluginRef(p.Path, p.ClassId, p.Name, p.Vendor) : null;
        _ = _vm.Command("studio.op", args, data);
    }

    internal void RemoveEffect(string strip, string item) => Op("mix.rack.remove", ("strip", strip), ("item", item));
}

/// <summary>One strip on Studio's mixer: a track's channel, an effect return, or the main mix.</summary>
public sealed partial class StudioStripRow : ObservableObject
{
    private readonly StudioScreen _s;
    private bool _updating;
    private string? _trackId;

    public StudioStripRow(StudioScreen s, string id, IBrush colour)
    {
        _s = s;
        Id = id;
        Colour = colour;
    }

    public string Id { get; }
    public IBrush Colour { get; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _sub = "";
    [ObservableProperty] private double _fader;
    [ObservableProperty] private double _pan;
    [ObservableProperty] private bool _mute;
    [ObservableProperty] private bool _hpf;
    [ObservableProperty] private bool _eq;
    [ObservableProperty] private bool _gate;
    [ObservableProperty] private bool _comp;
    [ObservableProperty] private double _level;
    [ObservableProperty] private AddChoice? _addChoice;
    public bool IsChannel { get; private set; }
    public ObservableCollection<AddChoice> Choices => _s.EffectChoices;
    public bool HasPan { get; private set; }
    public ObservableCollection<StudioRackRow> Rack { get; } = [];
    public ObservableCollection<StudioSendRow> Sends { get; } = [];

    public string FaderText => Fader <= -60 ? "−∞" : $"{Fader:+0.0;−0.0;0.0}";
    /// <summary>The meter's height, 0 to 1, on a dB scale from −60.</summary>
    public double LevelHeight => Level <= 0.001 ? 0 : Math.Clamp((20 * Math.Log10(Level) + 60) / 66, 0, 1) * 100;
    partial void OnLevelChanged(double value) => OnPropertyChanged(nameof(LevelHeight));

    internal int TrackIndex(StudioSession s) => _trackId is null ? -1 : s.Tracks.FindIndex(t => t.Id == _trackId);

    internal void Update(Strip st, StudioTrack? t, List<Strip> fx)
    {
        _updating = true;
        try
        {
            _trackId = t?.Id;
            IsChannel = st.Kind == StripKind.Channel;
            HasPan = st.Kind != StripKind.Main;
            Name = t?.Name is { Length: > 0 } tn ? tn : st.Name is { Length: > 0 } n ? n : st.Kind == StripKind.Main ? "Main" : st.Id;
            Sub = st.Kind switch
            {
                StripKind.Channel => $"Ch {st.Number}",
                StripKind.Fx => "Effect return",
                StripKind.Main => "Main mix",
                _ => "",
            };
            Fader = Math.Max(-60, st.Fader);
            Pan = Math.Round(st.Pan * 100);
            Mute = st.Mute;
            Hpf = st.Hpf.On;
            Eq = st.Eq.On;
            Gate = st.Gate.On;
            Comp = st.Comp.On;
            if (!Rack.Select(r => (r.ItemId, r.Bypass)).SequenceEqual(st.Rack.Select(r => (r.Id, r.Bypass))))
            {
                Rack.Clear();
                foreach (var r in st.Rack) Rack.Add(new StudioRackRow(this, r.Id, Effects.NameOf(r), r.Bypass));
            }
            var sends = IsChannel ? fx.Select(b => (b.Id, b.Name, st.SendTo(b.Id))).ToList() : [];
            if (!Sends.Select(x => x.Bus).SequenceEqual(sends.Select(x => x.Id)))
            {
                Sends.Clear();
                foreach (var (bus, name, send) in sends) Sends.Add(new StudioSendRow(this, bus, name));
            }
            for (var i = 0; i < sends.Count; i++) Sends[i].Set(sends[i].Item3?.On == false ? -90 : sends[i].Item3?.Level ?? -90);
            OnPropertyChanged(nameof(IsChannel));
            OnPropertyChanged(nameof(HasPan));
            OnPropertyChanged(nameof(FaderText));
        }
        finally
        {
            _updating = false;
        }
    }

    partial void OnFaderChanged(double value)
    {
        OnPropertyChanged(nameof(FaderText));
        if (!_updating) _s.MixSet($"{Id}.fader", value <= -60 ? -90 : Math.Round(value, 1));
    }

    partial void OnPanChanged(double value)
    {
        if (!_updating) _s.MixSet($"{Id}.pan", Math.Round(value) / 100);
    }

    partial void OnMuteChanged(bool value)
    {
        if (!_updating) _s.MixSet($"{Id}.mute", value);
    }

    partial void OnHpfChanged(bool value)
    {
        if (!_updating) _s.MixSet($"{Id}.hpf.on", value);
    }

    partial void OnEqChanged(bool value)
    {
        if (!_updating) _s.MixSet($"{Id}.eq.on", value);
    }

    partial void OnGateChanged(bool value)
    {
        if (!_updating) _s.MixSet($"{Id}.gate.on", value);
    }

    partial void OnCompChanged(bool value)
    {
        if (!_updating) _s.MixSet($"{Id}.comp.on", value);
    }

    partial void OnAddChoiceChanged(AddChoice? value)
    {
        if (value is null || _updating) return;
        _s.AddEffect(Id, value);
        AddChoice = null;
    }

    [RelayCommand]
    private void ResetFader()
    {
        Fader = 0;
    }

    internal void SetBypass(string item, bool bypass) => _s.MixSet($"{Id}.rack.{item}.bypass", bypass);
    internal void Remove(string item) => _s.RemoveEffect(Id, item);
    internal void SendLevel(string bus, double db) => _s.MixSet($"{Id}.send.{bus}.level", db <= -60 ? -90 : Math.Round(db, 1));
    internal void SendOn(string bus, bool on) => _s.MixSet($"{Id}.send.{bus}.on", on);
    internal bool Updating => _updating;
}

/// <summary>An effect or plug-in on a Studio strip.</summary>
public sealed partial class StudioRackRow(StudioStripRow strip, string itemId, string name, bool bypass) : ObservableObject
{
    public string ItemId { get; } = itemId;
    public string Name { get; } = name;
    public bool Bypass { get; } = bypass;
    public bool On => !Bypass;

    [RelayCommand] private void Toggle() => strip.SetBypass(ItemId, !Bypass);
    [RelayCommand] private void Remove() => strip.Remove(ItemId);
}

/// <summary>A channel's send to one effect return on Studio's mixer.</summary>
public sealed partial class StudioSendRow(StudioStripRow strip, string bus, string name) : ObservableObject
{
    private bool _setting;
    public string Bus { get; } = bus;
    public string Name { get; } = name.Length > 0 ? name : bus;
    [ObservableProperty] private double _level = -90;

    public string LevelText => Level <= -60 ? "off" : $"{Level:+0;−0;0} dB";

    internal void Set(double db)
    {
        _setting = true;
        Level = Math.Max(-60, db);
        _setting = false;
    }

    partial void OnLevelChanged(double value)
    {
        OnPropertyChanged(nameof(LevelText));
        if (_setting || strip.Updating) return;
        if (value > -60) strip.SendOn(Bus, true);
        strip.SendLevel(Bus, value);
    }
}
