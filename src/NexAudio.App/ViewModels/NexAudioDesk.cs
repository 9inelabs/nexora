using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;

namespace NexAudio.App.ViewModels;

// ---- Settings shown as sliders, switches and lists ------------------------------------------

/// <summary>Something on a NEX-Audio page that edits one mix setting by its path.</summary>
public abstract partial class MixParam : ObservableObject
{
    protected MixParam(string path, string label, Action<string, object> send)
    {
        Path = path;
        Label = label;
        Send = send;
    }

    public string Path { get; protected set; }
    public string Label { get; }
    protected Action<string, object> Send { get; }
    protected bool Refreshing;

    /// <summary>Reads the value from the mix again (after a change from elsewhere).</summary>
    public abstract void Refresh(MixState mix);
}

/// <summary>A number with a slider (straight or logarithmic, like frequencies).</summary>
public sealed partial class SliderParam : MixParam
{
    private readonly Func<MixState, double?> _get;

    public SliderParam(string path, string label, double min, double max, string unit, Func<MixState, double?> get, Action<string, object> send, bool log = false, double step = 0, double? def = null)
        : base(path, label, send)
    {
        _get = get;
        _default = def;
        Min = min;
        Max = max;
        Unit = unit;
        IsLog = log && min > 0;
        Step = step;
    }

    public SliderParam(ParamInfo p, string path, Func<MixState, double?> get, Action<string, object> send)
        : this(path, p.Label, p.Min, p.Max, p.Unit, get, send, p.Log, p.Step)
    {
        _info = p;
    }

    private readonly ParamInfo? _info;
    private readonly double? _default;
    public double Min { get; }
    public double Max { get; }
    public string Unit { get; }
    public bool IsLog { get; }
    public double Step { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(Position))]
    private double _value;

    /// <summary>Where the slider sits, 0 to 1000.</summary>
    public double Position
    {
        get => IsLog ? 1000 * Math.Log(Math.Clamp(Value, Min, Max) / Min) / Math.Log(Max / Min) : 1000 * (Math.Clamp(Value, Min, Max) - Min) / (Max - Min);
        set
        {
            var t = Math.Clamp(value / 1000, 0, 1);
            var v = IsLog ? Min * Math.Pow(Max / Min, t) : Min + t * (Max - Min);
            v = Step > 0 ? Math.Round(v / Step) * Step : Unit is "Hz" ? Math.Round(v, v < 100 ? 1 : 0) : Math.Round(v, 2);
            Value = Math.Clamp(v, Min, Max);
        }
    }

    public string Text => _info?.Format(Value) ?? Unit switch
    {
        "dB" => Value <= Db.Floor ? "-∞" : $"{Value:+0.0;-0.0;0.0} dB",
        "Hz" => Value >= 1000 ? $"{Value / 1000:0.##} kHz" : $"{Value:0} Hz",
        "ms" => $"{Value:0.#} ms",
        "%" => $"{Value:0}%",
        "dB down" => $"{Value:0} dB",
        ":1" => $"{Value:0.#}:1",
        "" => $"{Value:0.##}",
        _ => $"{Value:0.##} {Unit}",
    };

    partial void OnValueChanged(double value)
    {
        if (!Refreshing) Send(Path, value);
    }

    public override void Refresh(MixState mix)
    {
        Refreshing = true;
        Value = _get(mix) ?? Min;
        Refreshing = false;
    }

    [RelayCommand]
    private void Reset()
    {
        if (_info is not null) Value = _info.Default;
        else if (_default is { } d) Value = d;
        else if (Unit == "dB" && Min < 0 && Max > 0) Value = 0;
    }
}

public sealed partial class ToggleParam : MixParam
{
    private readonly Func<MixState, bool> _get;

    public ToggleParam(string path, string label, Func<MixState, bool> get, Action<string, object> send) : base(path, label, send) => _get = get;

    [ObservableProperty] private bool _value;

    partial void OnValueChanged(bool value)
    {
        if (!Refreshing) Send(Path, value);
    }

    public override void Refresh(MixState mix)
    {
        Refreshing = true;
        Value = _get(mix);
        Refreshing = false;
    }
}

public sealed record Choice(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class ChoiceParam : MixParam
{
    private readonly Func<MixState, string?> _get;

    public ChoiceParam(string path, string label, IReadOnlyList<Choice> options, Func<MixState, string?> get, Action<string, object> send, bool asNumber = false, bool asInt = false)
        : base(path, label, send)
    {
        _get = get;
        Options = options;
        _asNumber = asNumber;
        _asInt = asInt;
    }

    private readonly bool _asNumber, _asInt;
    public IReadOnlyList<Choice> Options { get; }
    [ObservableProperty] private Choice? _selected;

    partial void OnSelectedChanged(Choice? value)
    {
        if (Refreshing || value is null) return;
        if (_asInt && int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) Send(Path, i);
        else if (_asNumber && double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) Send(Path, n);
        else Send(Path, value.Value);
    }

    public override void Refresh(MixState mix)
    {
        Refreshing = true;
        var v = _get(mix);
        Selected = Options.FirstOrDefault(o => string.Equals(o.Value, v, StringComparison.OrdinalIgnoreCase)) ?? Options.FirstOrDefault();
        Refreshing = false;
    }
}

/// <summary>A titled group of settings on the channel page.</summary>
public sealed partial class ParamSection(string title, string? note = null) : ObservableObject
{
    public string Title { get; } = title;
    public string? Note { get; } = note;
    public bool HasNote => !string.IsNullOrEmpty(Note);
    public ObservableCollection<MixParam> Items { get; } = [];
    /// <summary>The on/off switch shown in the section's header (EQ on, gate on…), if any.</summary>
    public ToggleParam? Switch { get; init; }
    public bool HasSwitch => Switch is not null;
}

// ---- Mixer strips ----------------------------------------------------------------------------

public sealed partial class StripView : ObservableObject
{
    private readonly NexAudioViewModel _owner;

    public StripView(NexAudioViewModel owner, Strip s, int meterIndex, int meterIndexR)
    {
        _owner = owner;
        Id = s.Id;
        Kind = s.Kind;
        MeterIndex = meterIndex;
        MeterIndexR = meterIndexR;
        Update(s);
    }

    public string Id { get; }
    public StripKind Kind { get; }
    public int MeterIndex { get; }
    public int MeterIndexR { get; }
    public bool IsChannel => Kind == StripKind.Channel;
    public bool HasGate => Kind is not StripKind.Stream;
    /// <summary>The centre of a left-centre-right main is one speaker feed, so it has nothing to pan.</summary>
    public bool HasPan => Kind is not StripKind.Centre;
    public bool CanSolo => Kind is not (StripKind.Main or StripKind.Stream or StripKind.Centre);

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private IBrush? _colour;
    /// <summary>The strip's icon (a kick drum, a mic), or null.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasIcon))] private Geometry? _icon;
    public bool HasIcon => Icon is not null;
    /// <summary>"from ch 1" when the channel takes another channel's signal.</summary>
    [ObservableProperty] private string _sourceText = "";
    /// <summary>Playing a recording instead of its microphone (virtual soundcheck).</summary>
    [ObservableProperty] private bool _playingBack;
    [ObservableProperty] private bool _mute;
    /// <summary>Completely silent, direct out too; only the hard mute button brings it back.</summary>
    [ObservableProperty] private bool _hardMute;
    /// <summary>A mute group or a control group's mute is silencing this strip.</summary>
    [ObservableProperty] private bool _groupMuted;
    [ObservableProperty] private bool _solo;
    [ObservableProperty] private bool _soloSafe;
    /// <summary>"L" or "R" on a linked stereo pair.</summary>
    [ObservableProperty] private string _pairText = "";
    /// <summary>The control groups this strip is in.</summary>
    [ObservableProperty] private IReadOnlyList<GroupChip> _chips = [];
    /// <summary>Where the fader really is after its VCA masters ("→ -6.0"), when they move it.</summary>
    [ObservableProperty] private string _vcaText = "";
    [ObservableProperty] private double _pan;
    [ObservableProperty] private bool _stereo;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _eqOn;
    [ObservableProperty] private bool _dynOn;
    [ObservableProperty] private bool _gateOn;
    [ObservableProperty] private bool _compOn;
    [ObservableProperty] private bool _hpfOn;
    [ObservableProperty] private string _gainText = "";
    [ObservableProperty] private string _fxText = "";
    /// <summary>The scribble strip: the strip's colour with its name on it.</summary>
    [ObservableProperty] private IBrush _scribble = Brushes.Gray;
    [ObservableProperty] private IBrush _scribbleText = Brushes.White;
    /// <summary>The colour of the bus the faders show, for the send label.</summary>
    [ObservableProperty] private IBrush? _layerTone;
    [ObservableProperty] private bool _onLayer;
    /// <summary>The strip's background: tinted in the bus colour while the faders show sends.</summary>
    [ObservableProperty] private IBrush _card = DefaultCard;
    private static IBrush DefaultCard => Contrast.On ? Contrast.StripCard : NormalCard;
    private static readonly IBrush NormalCard = new SolidColorBrush(Color.Parse("#1F2125"));
    [ObservableProperty] private bool _rackOn;
    [ObservableProperty] private bool _faderEnabled = true;
    [ObservableProperty] private string _layerNote = "";
    /// <summary>The strip's filters and EQ, for the small curve at the top of the strip.</summary>
    [ObservableProperty] private FilterSettings? _filters;
    /// <summary>The strip's drum trigger is on, and how bright its hit light is right now (0 to 1).</summary>
    [ObservableProperty] private bool _triggerOn;
    [ObservableProperty] private double _triggerFlash;
    [ObservableProperty] private double _gateGr;
    [ObservableProperty] private double _compGr;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FaderText))] private double _fader;
    private bool _refreshing;
    private string? _iconKey;

    public string FaderText => Fader <= Db.Floor ? "-∞" : $"{Fader:+0.0;-0.0;0.0}";
    /// <summary>The pan as a knob position, 0 (left) to 1000 (right).</summary>
    public double PanPosition
    {
        get => (Pan + 1) * 500;
        set => Pan = Math.Round(Math.Clamp(value / 500 - 1, -1, 1), 2);
    }

    public string PanText => Math.Abs(Pan) < 0.01 ? "C" : Pan < 0 ? $"L{-Pan * 100:0}" : $"R{Pan * 100:0}";

    public void Update(Strip s)
    {
        _refreshing = true;
        Name = _owner.NameOf(s);
        Number = s.Kind switch
        {
            StripKind.Channel => s.Number.ToString(CultureInfo.InvariantCulture),
            StripKind.Main => "L R",
            StripKind.Centre => "C",
            StripKind.Mono => "M",
            StripKind.Stream => "STREAM",
            _ => $"{MixState.KindLabel(s.Kind).ToUpperInvariant()} {s.Number}",
        };
        Colour = s.Colour is { Length: > 0 } c && Color.TryParse(c, out var col) ? new SolidColorBrush(col) : null;
        if (s.Icon != _iconKey)
        {
            _iconKey = s.Icon;
            Icon = ChannelIcons.Find(s.Icon) is { } ic ? Geometry.Parse(ic.Path) : null;
        }
        SourceText = s.Kind == StripKind.Channel && s.SourceChannel > 0 ? $"← {s.SourceChannel}" : "";
        var sc = _owner.StripColour(s);
        Scribble = new SolidColorBrush(sc);
        // Dark writing on light colours, white on dark ones, so the name always reads.
        ScribbleText = 0.299 * sc.R + 0.587 * sc.G + 0.114 * sc.B > 140 ? new SolidColorBrush(Color.Parse("#121316")) : Brushes.White;
        GateOn = s.Kind != StripKind.Stream && s.Gate.On;
        TriggerOn = s.Kind == StripKind.Channel && s.Trigger.On;
        CompOn = s.Comp.On;
        HpfOn = s.Hpf.On;
        GainText = s.Preamp is { } pre ? $"{pre:+0;-0;0} dB" : Math.Abs(s.Trim) > 0.05 ? $"trim {s.Trim:+0.#;-0.#}" : s.Kind == StripKind.Channel ? "desk" : "";
        var fx = s.Rack.Count(r => !r.Bypass);
        FxText = fx <= 1 ? "FX" : $"FX{fx}";
        Mute = s.Mute;
        HardMute = s.HardMute;
        var ctl = ControlRules.Effects(_owner.Mix).GetValueOrDefault(s.Id);
        GroupMuted = ctl.Muted && !s.Mute && !s.HardMute;
        Solo = s.Solo;
        SoloSafe = s.SoloSafe;
        PairText = ControlRules.Partner(_owner.Mix, s) is { } partner ? partner.Number > s.Number ? "L" : "R" : "";
        if (PairText.Length > 0) Number += $" · {PairText}";
        Chips = _owner.ChipsFor(s);
        var eff = ControlRules.Effective(s, ctl);
        VcaText = (ctl.Offset != 0 || ctl.Silent) && Math.Abs(eff - s.Fader) > 0.05 ? eff <= Db.Floor ? "→ -∞" : $"→ {eff:+0.0;-0.0;0.0}" : "";
        Pan = s.Pan;
        Stereo = s.Stereo;
        EqOn = !s.Eq.IsFlat || s.Hpf.On;
        DynOn = s.Gate.On || s.Comp.On;
        RackOn = s.Rack.Any(r => !r.Bypass);
        var f = FilterSettings.From(s);
        if (Filters is null || !SameFilters(Filters, f)) Filters = f;
        var layer = _owner.LayerBus;
        // The main mix, mono and stream never feed a mix or effect, so they keep their own faders.
        if (s.Kind is StripKind.Main or StripKind.Mono or StripKind.Stream or StripKind.Centre) layer = null;
        OnLayer = layer is not null && s.Id != layer.Id;
        LayerTone = layer is null ? null : new SolidColorBrush(NexAudioViewModel.ColourOf(layer));
        if (layer is not null && OnLayer)
        {
            var lc = NexAudioViewModel.ColourOf(layer);
            Card = new SolidColorBrush(Color.FromArgb(0x24, lc.R, lc.G, lc.B));
        }
        else Card = DefaultCard;
        if (layer is null || s.Id == layer.Id)
        {
            Fader = s.Fader;
            FaderEnabled = true;
            LayerNote = "";
        }
        else
        {
            var can = Routing.CanSend(s, layer);
            var send = s.SendTo(layer.Id);
            Fader = can && send is { On: true } ? send.Level : Db.Floor;
            FaderEnabled = can;
            LayerNote = can ? MixState.TapShort(send?.Tap ?? MixState.DefaultTap(layer)) : "—";
        }
        OnPropertyChanged(nameof(PanText));
        OnPropertyChanged(nameof(PanPosition));
        _refreshing = false;
    }

    partial void OnFaderChanged(double value)
    {
        if (_refreshing) return;
        var layer = _owner.LayerBus;
        if (layer is null || layer.Id == Id) _owner.Queue($"{Id}.fader", value);
        else
        {
            _owner.Queue($"{Id}.send.{layer.Id}.level", value);
            _owner.Queue($"{Id}.send.{layer.Id}.on", true);
        }
    }

    partial void OnPanChanged(double value)
    {
        OnPropertyChanged(nameof(PanText));
        OnPropertyChanged(nameof(PanPosition));
        if (!_refreshing) _owner.Queue($"{Id}.pan", Math.Round(value, 2));
    }

    [RelayCommand] private void ToggleMute() => _owner.Queue($"{Id}.mute", !Mute);
    [RelayCommand] private void ToggleHardMute() => _owner.Queue($"{Id}.hardMute", !HardMute);
    public bool CanHardMute => Kind is not StripKind.Stream;
    public string MuteLabel => HardMute ? "HARD" : "MUTE";
    partial void OnHardMuteChanged(bool value) => OnPropertyChanged(nameof(MuteLabel));
    [RelayCommand] private void ToggleSolo() => _owner.Queue($"{Id}.solo", !Solo);
    [RelayCommand] private void Select() => _owner.SelectStrip(Id, true);
    [RelayCommand] private void CentrePan() => Pan = 0;
    [RelayCommand] private void OpenSection(string section) => _owner.OpenStripSection(Id, section);

    private static bool SameFilters(FilterSettings a, FilterSettings b) =>
        System.Text.Json.JsonSerializer.Serialize(a, MixState.Json) == System.Text.Json.JsonSerializer.Serialize(b, MixState.Json);
}

public sealed record LayerChoice(string? BusId, string Label)
{
    public override string ToString() => Label;
}

// ---- Racks ---------------------------------------------------------------------------------------

public sealed partial class RackItemView : ObservableObject
{
    private readonly NexAudioViewModel _owner;

    public RackItemView(NexAudioViewModel owner, string stripId, RackItem item, int index, int count)
    {
        _owner = owner;
        StripId = stripId;
        Id = item.Id;
        Type = item.Type;
        Name = Effects.NameOf(item);
        SlotIndex = index;
        IsPlugin = item.Type == "plugin";
        Vendor = item.Plugin?.Vendor ?? "";
        PluginPath = item.Plugin?.Path ?? "";
        Description = Effects.Get(item.Type)?.Description ?? (IsPlugin ? "A VST3 plugin, running in its own safe space." : "");
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        Bypass = new ToggleParam($"{stripId}.rack.{item.Id}.bypass", "Bypass", m => Find(m)?.Bypass ?? false, owner.Queue);
        Pre = new ToggleParam($"{stripId}.rack.{item.Id}.pre", "Before EQ and dynamics", m => Find(m)?.Pre ?? false, owner.Queue);
        if (Effects.Get(item.Type) is { } info)
        {
            foreach (var c in info.Choices)
            {
                // "Listens to": itself or any other channel.
                var options = c.Key == "key"
                    ? owner.Mix.Channels.Where(ch => ch.Id != stripId).Select(ch => new Choice(ch.Id, $"{ch.Number} · {owner.NameOf(ch)}")).Prepend(new Choice("", "Itself")).ToList()
                    : c.Options.Select(o => new Choice(o, Label(o))).ToList();
                Params.Add(new ChoiceParam($"{stripId}.rack.{item.Id}.t.{c.Key}", c.Label, options, m => Find(m)?.T(c.Key, c.Default), owner.Queue));
            }
            foreach (var p in info.Params)
                Params.Add(new SliderParam(p, $"{stripId}.rack.{item.Id}.p.{p.Key}", m => Find(m)?.P(p.Key, p.Default), owner.Queue));
        }
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>A choice as it reads on screen.</summary>
    private static string Label(string o) => o switch
    {
        "Fet" => "FET",
        "Rms" => "Average",
        "Peak" => "Peaks",
        "Limit" => "Fast limit",
        "Iron" => "Iron (transformer)",
        _ => Cap(o),
    };

    // ---- Tap tempo (delays) -----------------------------------------------------------------

    private readonly List<DateTime> _taps = [];

    public int SlotIndex { get; }
    public string SlotNumber => $"{SlotIndex + 1:00}";
    public Avalonia.Media.IBrush GraphTint => Controls.EqCurve.RackColour(Type switch
    {
        "gate" => 3, "comp" or "limiter" => 1, "deesser" => 0, "delay" => 7, _ => 4
    });
    // Rack parameters are mutated in place. Snapshot the display data so the graph repaints.
    [ObservableProperty] private RackItem? _preview;
    internal void RefreshPreview() => Preview = Find(_owner.Mix)?.Clone();
    [RelayCommand] private void SwitchInsert() => Bypass.Value = !Bypass.Value;
    [RelayCommand] private void EditInsert()
    {
        _owner.SelectRackSlot(SlotIndex);
        _owner.InlinePage = 1;
    }
    public bool CanTap => Type == "delay";

    /// <summary>Sets the delay's tempo from the gap between taps (two taps at least, a pause over 2 seconds starts again).</summary>
    [RelayCommand]
    private void Tap()
    {
        var now = DateTime.UtcNow;
        if (_taps.Count > 0 && (now - _taps[^1]).TotalSeconds > 2) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 6) _taps.RemoveAt(0);
        if (_taps.Count < 2) return;
        var bpm = Effects.TempoFrom(_taps);
        if (bpm is { } b) _owner.Queue($"{StripId}.rack.{Id}.p.bpm", b);
    }


    private RackItem? Find(MixState m) => m.Find(StripId)?.Rack.FirstOrDefault(r => r.Id == Id);

    public string StripId { get; }
    public string Id { get; }
    public string Type { get; }
    public string Name { get; }
    public string Vendor { get; }
    public string PluginPath { get; }
    [ObservableProperty] private bool _editorAvailable;
    public string Description { get; }
    public bool IsPlugin { get; }
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }
    public ToggleParam Bypass { get; }
    /// <summary>An insert at the top of the strip (before the EQ and dynamics) instead of after them.</summary>
    public ToggleParam Pre { get; }
    public ObservableCollection<MixParam> Params { get; } = [];
    public IEnumerable<SliderParam> Knobs => Type == "eq31" ? [] : Params.OfType<SliderParam>();
    public IEnumerable<ChoiceParam> Choices => Params.OfType<ChoiceParam>();
    public bool IsGraphicEq => Type == "eq31";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _expanded = true;

    public void Refresh(MixState m)
    {
        Bypass.Refresh(m);
        Pre.Refresh(m);
        foreach (var p in Params) p.Refresh(m);
    }

    [RelayCommand] private void Remove() => _owner.RackCommand("rack.remove", StripId, Id);
    [RelayCommand] private void MoveUp() => _owner.RackCommand("rack.move", StripId, Id, -1);
    [RelayCommand] private void MoveDown() => _owner.RackCommand("rack.move", StripId, Id, +1);
    [RelayCommand] private void OpenEditor() => _owner.RackCommand("plugin.editor", StripId, Id);
    [RelayCommand] private void Retry() => _owner.RackCommand("plugin.retry", StripId, Id);
}

public sealed record AddChoice(string Type, string? Style, string Label, string Group, Nexora.Audio.Plugins.PluginInfo? Plugin = null)
{
    public override string ToString() => Label;
}

// ---- Outputs ---------------------------------------------------------------------------------------

public sealed partial class OutputRow : ObservableObject
{
    public OutputRow(NexAudioViewModel owner, int number, IReadOnlyList<Choice> sources)
    {
        Number = number;
        var p = $"out.{number}";
        OutputPatch? O(MixState m) => number - 1 < m.Outputs.Count ? m.Outputs[number - 1] : null;
        Source = new ChoiceParam($"{p}.source", "Plays", sources, m => O(m)?.Source, owner.Queue);
        Level = new SliderParam($"{p}.level", "Level", -40, 10, "dB", m => O(m)?.Level, owner.Queue);
        Delay = new SliderParam($"{p}.delayMs", "Delay", 0, MixParams.MaxDelayMs, "ms", m => O(m)?.DelayMs, owner.Queue, step: 0.1);
        Mute = new ToggleParam($"{p}.mute", "Mute", m => O(m)?.Mute ?? false, owner.Queue);
        Limit = new ToggleParam($"{p}.limit", "Limiter", m => O(m)?.Limit ?? false, owner.Queue);
        HpfOn = new ToggleParam($"{p}.hpf.on", "Low cut", m => O(m)?.Hpf.On ?? false, owner.Queue);
        HpfFreq = new SliderParam($"{p}.hpf.freq", "Low cut", 20, 300, "Hz", m => O(m)?.Hpf.Freq, owner.Queue, log: true);
        _owner = owner;
    }

    private readonly NexAudioViewModel _owner;
    public int Number { get; }
    public string NumberText => Number.ToString(CultureInfo.InvariantCulture);
    public ChoiceParam Source { get; }
    public SliderParam Level { get; }
    public SliderParam Delay { get; }
    public ToggleParam Mute { get; }
    public ToggleParam Limit { get; }
    public ToggleParam HpfOn { get; }
    public SliderParam HpfFreq { get; }
    [ObservableProperty] private string _name = "";
    private bool _refreshing;

    partial void OnNameChanged(string value)
    {
        if (!_refreshing) _owner.Queue($"out.{Number}.name", value.Trim());
    }

    public void Refresh(MixState m)
    {
        foreach (var p in new MixParam[] { Source, Level, Delay, Mute, Limit, HpfOn, HpfFreq }) p.Refresh(m);
        _refreshing = true;
        Name = Number - 1 < m.Outputs.Count ? m.Outputs[Number - 1].Name : "";
        _refreshing = false;
    }
}

// ---- Scenes ---------------------------------------------------------------------------------------

public sealed class SceneRow(SavedMixInfo info, bool snapshot, bool current, NexAudioViewModel owner)
{
    public string Id => info.Id;
    public string Name => info.Name;
    public bool IsSnapshot => snapshot;
    public bool RackOnly => info.RackIds != null;
    public string RackCount => $"{info.RackIds?.Length} racks";
    public string Notes => info.Notes;
    public string ScopeLabel => RecallScopes.Text(info.Scope);
    public string FadeLabel => info.FadeSeconds > 0 ? $"{info.FadeSeconds:0.#} s" : "Instant";
    public IRelayCommand CueCommand { get; } = new RelayCommand(() => owner.CueEdit.FromSnapshot(info));
    public bool IsCurrent => current;
    public string Detail
    {
        get
        {
            var when = info.SavedUtc.ToLocalTime().ToString("ddd d MMM, h:mm tt", CultureInfo.CurrentCulture);
            var by = string.IsNullOrEmpty(info.SavedBy) ? "" : $" by {info.SavedBy}";
            var scope = info.Scope == RecallScope.All ? "" : " · " + NexAudioViewModel.ScopeText(info.Scope);
            var fade = info.FadeSeconds > 0 ? $" · {info.FadeSeconds:0.#} s fade" : "";
            return (RackOnly ? $"Live Rack · {RackCount} · " : "") + $"Saved {when}{by}{scope}{fade}";
        }
    }
    public IRelayCommand RecallCommand { get; } = new RelayCommand(() => owner.RecallScene(info.Id, snapshot));
    public IRelayCommand PreviewCommand { get; } = new RelayCommand(() => owner.PreviewScene(info.Id, snapshot));
    public IRelayCommand UpdateCommand { get; } = new RelayCommand(() => owner.UpdateScene(info, snapshot));
    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => owner.DeleteScene(info.Id, snapshot));
}
