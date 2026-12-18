using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexAudio.App.Services;
using Nexora.Audio.Engine;
using Nexora.Audio.Ipc;
using Nexora.Audio.Mix;
using Nexora.Audio.Remote;
using Nexora.Audio.Show;
using Nexora.Core.Net;

namespace NexAudio.App.ViewModels;

/// <summary>The Remote page: the X32 as a surface, a MIDI fader box, tablets and phones, and NEXORA's triggers.</summary>
public sealed partial class NexAudioViewModel
{
    private const string NoPort = "";
    private bool _applyingSurfaces;
    private long _seenSelectSeq;
    private string _surfaceKey = "";

    [ObservableProperty] private bool _x32SurfaceOn;
    public ObservableCollection<Choice> MidiInChoices { get; } = [];
    public ObservableCollection<Choice> MidiOutChoices { get; } = [];
    [ObservableProperty] private Choice? _midiIn;
    [ObservableProperty] private Choice? _midiOut;
    [ObservableProperty] private bool _remoteOn;
    [ObservableProperty] private string _remotePort = RemoteSettings.DefaultPort.ToString();
    [ObservableProperty] private string _remotePin = "";
    [ObservableProperty] private string _firewallText = "";
    public ObservableCollection<RemoteMixRow> RemoteMixRows { get; } = [];

    public string X32SurfaceText => !DeskStatus.X32Connected
        ? "Link the X32 first (Setup > X32 link)."
        : X32SurfaceOn
            ? $"{DeskStatus.X32Name ?? "The X32"} is a control surface: faders, mutes, pans, SELECT and SOLO work NEX-Audio, and its motor faders follow."
            : "Off. The X32 only follows NEX-Audio (the shadow mix).";

    public string MidiStateText => DeskStatus.MidiText
        ?? (DeskStatus.MidiInputs.Count == 0 ? "No MIDI fader box is plugged in. Plug it in by USB, then press Look again." : "Pick the fader box below.");
    public bool MidiConnected => DeskStatus.MidiConnected;

    public string RemoteAddressText => DeskStatus.RemoteRunning
        ? string.Join("   ", (DeskStatus.Addresses.Count > 0 ? DeskStatus.Addresses : ["this-pc"]).Select(a => $"http://{a}:{DeskStatus.Settings.Remote.Port}"))
        : "";
    public bool RemoteRunning => DeskStatus.RemoteRunning;
    public string RemoteStateText => DeskStatus.RemoteError
        ?? (DeskStatus.RemoteRunning ? "On. Open this address on a phone or tablet on the church Wi-Fi:" : RemoteOn ? "Starting…" : "Off. Nobody can reach the desk from a phone or tablet.");
    public string RemoteClientsText => DeskStatus.RemoteClients.Count == 0
        ? "No phones or tablets on the remote just now."
        : string.Join("\n", DeskStatus.RemoteClients.Select(c => c.Role switch
        {
            RemoteRole.Administrator => $"{c.Address} · {c.User} (administrator)",
            RemoteRole.Engineer => $"{c.Address} · {(c.User.Length > 0 ? c.User : "the engineer")}",
            RemoteRole.Musician => $"{c.Address} · {(c.Mix is { } m && _mix.Find(m) is { } s ? NameOf(s) : "a mix")}",
            _ => $"{c.Address} · choosing",
        }));
    public bool RemoteHasMixes => RemoteMixRows.Count > 0;

    // ---- People and tablets on the remote --------------------------------------------------------------

    public ObservableCollection<RemoteUserRow> RemoteUsers { get; } = [];
    public ObservableCollection<RemoteDeviceRow> RemoteDevices { get; } = [];
    public ObservableCollection<RemoteBlockedRow> RemoteBlocked { get; } = [];
    [ObservableProperty] private RemoteUserForm? _remoteUserForm;
    private string _remoteUsersKey = "", _remoteDevicesKey = "";

    public bool HasRemoteUsers => RemoteUsers.Count > 0;
    public bool HasRemoteDevices => RemoteDevices.Count > 0;
    public bool HasRemoteBlocked => RemoteBlocked.Count > 0;

    private void BuildRemotePeople(DeskStatus d)
    {
        var r = d.Settings.Remote;
        var key = System.Text.Json.JsonSerializer.Serialize(r.Users, MixState.Json) + string.Join(",", _mix.BusesOf(StripKind.Mix).Select(m => m.Id + NameOf(m)));
        if (key != _remoteUsersKey)
        {
            _remoteUsersKey = key;
            RemoteUsers.Clear();
            foreach (var u in r.Users) RemoteUsers.Add(new RemoteUserRow(u, this));
        }
        var dkey = string.Join(";", d.RemoteClients.Select(c => c.Device + c.DeviceName + c.User + c.Role + c.Mix + c.Address)) + "#" + string.Join(",", r.Blocked);
        if (dkey != _remoteDevicesKey)
        {
            _remoteDevicesKey = dkey;
            RemoteDevices.Clear();
            foreach (var c in d.RemoteClients) RemoteDevices.Add(new RemoteDeviceRow(c, this));
            RemoteBlocked.Clear();
            foreach (var b in r.Blocked) RemoteBlocked.Add(new RemoteBlockedRow(b, this));
        }
        OnPropertyChanged(nameof(HasRemoteUsers));
        OnPropertyChanged(nameof(HasRemoteDevices));
        OnPropertyChanged(nameof(HasRemoteBlocked));
    }

    internal string RemoteMixName(string id) => _mix.Find(id) is { } m ? NameOf(m) : id;
    internal IEnumerable<(string Id, string Name)> RemoteMixChoices() =>
        _mix.BusesOf(StripKind.Mix).Where(m => m.LiveInput is null).OrderBy(m => m.Number).Select(m => (m.Id, $"Mix {m.Number} {NameOf(m)}"));

    [RelayCommand]
    private void AddRemoteUser() => RemoteUserForm = new RemoteUserForm(null, this);

    internal void EditRemoteUser(RemoteUser u) => RemoteUserForm = new RemoteUserForm(u, this);

    internal bool SaveRemoteUser(RemoteUser u)
    {
        if (!CanMix) return false;
        var r = DeskStatus.Settings.Remote;
        if (u.Pin.Length is > 0 and < 4 || u.Pin.Length == 0)
        {
            Notice = "Each person needs a PIN of 4 to 8 digits.";
            return false;
        }
        if (u.Pin == r.Pin || r.Users.Any(x => x.Id != u.Id && x.Pin == u.Pin))
        {
            Notice = "Someone already has that PIN. Pick another one, so the remote knows who is signing in.";
            return false;
        }
        var list = r.Users.Where(x => x.Id != u.Id).ToList();
        var at = r.Users.FindIndex(x => x.Id == u.Id);
        list.Insert(at < 0 ? list.Count : at, u);
        SendRemote(r with { Users = list });
        RemoteUserForm = null;
        return true;
    }

    internal void DeleteRemoteUser(string id)
    {
        var r = DeskStatus.Settings.Remote;
        SendRemote(r with { Users = r.Users.Where(x => x.Id != id).ToList() });
    }

    internal void SignOutRemote(string device, bool block) =>
        _ = Command("remote.signout", new() { ["device"] = device, ["block"] = block ? "true" : "false" });

    internal void UnblockRemote(string device) => _ = Command("remote.unblock", new() { ["device"] = device });

    private void SendRemote(RemoteSettings r)
    {
        if (!CanMix) return;
        _ = Command("surface.set", null, DeskStatus.Settings with { Remote = r });
    }

    private void ApplySurfaces(DeskStatus d)
    {
        _applyingSurfaces = true;
        var s = d.Settings;
        X32SurfaceOn = s.X32Surface;
        var key = string.Join("|", d.MidiInputs) + "#" + string.Join("|", d.MidiOutputs);
        if (key != _surfaceKey)
        {
            _surfaceKey = key;
            MidiInChoices.Clear();
            MidiOutChoices.Clear();
            MidiInChoices.Add(new(NoPort, "No fader box"));
            MidiOutChoices.Add(new(NoPort, "Nothing (no motor faders or lights)"));
            foreach (var p in d.MidiInputs) MidiInChoices.Add(new(p, p));
            foreach (var p in d.MidiOutputs) MidiOutChoices.Add(new(p, p));
            // A box set up before but not plugged in now still shows, so the setting is not lost.
            if (s.MidiIn is { } i && !d.MidiInputs.Contains(i)) MidiInChoices.Add(new(i, i + " (not plugged in)"));
            if (s.MidiOut is { } o && !d.MidiOutputs.Contains(o)) MidiOutChoices.Add(new(o, o + " (not plugged in)"));
        }
        MidiIn = MidiInChoices.FirstOrDefault(c => c.Value == (s.MidiIn ?? NoPort));
        MidiOut = MidiOutChoices.FirstOrDefault(c => c.Value == (s.MidiOut ?? NoPort));
        RemoteOn = s.Remote.On;
        if (!_editingRemote)
        {
            RemotePort = s.Remote.Port.ToString();
            RemotePin = s.Remote.Pin;
        }
        BuildRemoteMixes(s.Remote);
        BuildRemotePeople(d);
        ApplyTriggers(d);
        _applyingSurfaces = false;

        // A press of SELECT on the X32 or the fader box: the screen follows.
        if (d.SurfaceSelectSeq != _seenSelectSeq)
        {
            var first = _seenSelectSeq == 0;
            _seenSelectSeq = d.SurfaceSelectSeq;
            if (!first && d.SurfaceSelected is { } sel && sel != SelectedId && _mix.Find(sel) is not null) SelectStrip(sel, false);
        }
        foreach (var p in new[]
                 {
                     nameof(X32SurfaceText), nameof(MidiStateText), nameof(MidiConnected), nameof(RemoteAddressText), nameof(RemoteRunning),
                     nameof(RemoteStateText), nameof(RemoteClientsText), nameof(RemoteHasMixes), nameof(TriggerNote), nameof(HasTriggers),
                 })
            OnPropertyChanged(p);
    }

    private void BuildRemoteMixes(RemoteSettings r)
    {
        var mixes = _mix.BusesOf(StripKind.Mix).Where(m => m.LiveInput is null).OrderBy(m => m.Number).ToList();
        if (RemoteMixRows.Select(x => x.Id + x.Name).SequenceEqual(mixes.Select(m => m.Id + NameOf(m))))
        {
            foreach (var row in RemoteMixRows) row.Set(r.Mixes.Contains(row.Id));
            return;
        }
        RemoteMixRows.Clear();
        foreach (var m in mixes) RemoteMixRows.Add(new RemoteMixRow(m.Id, $"Mix {m.Number}", NameOf(m), r.Mixes.Contains(m.Id), this));
    }

    private bool _editingRemote;

    internal void SaveSurfaces()
    {
        if (_applyingSurfaces || _applyingDesk || !CanMix) return;
        var r = DeskStatus.Settings.Remote with
        {
            On = RemoteOn,
            Port = int.TryParse(RemotePort, out var port) ? port : RemoteSettings.DefaultPort,
            Pin = RemotePin ?? "",
            Mixes = RemoteMixRows.Where(x => x.IsOn).Select(x => x.Id).ToList(),
            Laptops = LaptopsOn,
            LaptopPin = _editingLaptops ? DeskStatus.Settings.Remote.LaptopPin : LaptopPin ?? "",
            LaptopPort = int.TryParse(LaptopPort, out var lp) ? lp : LaptopLink.DefaultPort,
        };
        var s = DeskStatus.Settings with
        {
            X32Surface = X32SurfaceOn,
            MidiIn = MidiIn is { Value.Length: > 0 } i ? i.Value : null,
            MidiOut = MidiOut is { Value.Length: > 0 } o ? o.Value : null,
            Remote = r,
        };
        _ = Command("surface.set", null, s);
    }

    partial void OnX32SurfaceOnChanged(bool value) => SaveSurfaces();
    partial void OnMidiInChanged(Choice? value) => SaveSurfaces();
    partial void OnMidiOutChanged(Choice? value) => SaveSurfaces();
    partial void OnRemoteOnChanged(bool value) => SaveSurfaces();
    partial void OnRemotePinChanged(string value) => _editingRemote = true;
    partial void OnRemotePortChanged(string value) => _editingRemote = true;

    [RelayCommand]
    private void SaveRemote()
    {
        var pin = new string((RemotePin ?? "").Where(char.IsDigit).ToArray());
        if (pin.Length is > 0 and < 4)
        {
            Notice = "The remote's PIN needs 4 to 8 digits (or leave it empty: then only musicians' mixes are on the remote).";
            return;
        }
        RemotePin = pin;
        _editingRemote = false;
        SaveSurfaces();
    }

    [RelayCommand]
    private void RefreshMidi() => _ = Command("midi.refresh");

    [RelayCommand]
    private async Task AllowRemoteFirewall()
    {
        var port = DeskStatus.Settings.Remote.Port;
        FirewallText = "Asking Windows…";
        var (_, msg) = await Task.Run(() => Firewall.AllowRemote(port));
        FirewallText = msg;
    }

    /// <summary>The screen selected a strip: the X32's SELECT light and the fader box follow.</summary>
    private void TellSurfaces(string id) => _ = Command("surface.select", new() { ["strip"] = id });

    // ---- Triggers from NEXORA ---------------------------------------------------------------------

    public ObservableCollection<TriggerRow> TriggerRows { get; } = [];
    public TriggerForm TriggerEdit => _triggerEdit ??= new TriggerForm(this);
    private TriggerForm? _triggerEdit;
    private string _triggerKey = "";
    [ObservableProperty] private bool _followNexora;
    private bool _applyingTriggers;

    public bool HasTriggers => TriggerRows.Count > 0;
    public string TriggerNote => DeskStatus.TriggerNote
        ?? (Live.IsConnected ? "Linked to the Live Output PC. Nothing has fired yet." : "Not linked to the Live Output PC just now, so nothing can fire.");

    private void ApplyTriggers(DeskStatus d)
    {
        _applyingTriggers = true;
        FollowNexora = d.Show.FollowNexora;
        _applyingTriggers = false;
        var key = System.Text.Json.JsonSerializer.Serialize(d.Show.Triggers, ShowState.Json) + string.Join(",", d.Snapshots.Select(x => x.Id + x.Name))
                  + string.Join(",", d.Show.Cues.Select(c => c.Id + c.Name)) + string.Join(",", d.Show.Macros.Select(c => c.Id + c.Name));
        if (key == _triggerKey) return;
        _triggerKey = key;
        TriggerRows.Clear();
        foreach (var t in d.Show.Triggers) TriggerRows.Add(new TriggerRow(t, this));
        TriggerEdit.Refresh();
    }

    partial void OnFollowNexoraChanged(bool value)
    {
        if (_applyingTriggers || !CanMix) return;
        _ = Command("trigger.follow", new() { ["on"] = value ? "true" : "false" });
    }

    internal string TriggerText(ShowTrigger t)
    {
        var when = t.When switch
        {
            TriggerWhen.SongStarts => t.Match.Length > 0 ? $"When a song with \"{t.Match}\" in its title goes up" : "When any song goes up",
            TriggerWhen.SectionLive => $"When {SectionName(t.Match)} goes up",
            _ => "When the screen is cleared (black, logo or nothing up)",
        };
        var what = t.Action switch
        {
            TriggerAction.Snapshot => $"recall the snapshot {SnapshotName(t.Target)}",
            TriggerAction.Cue => $"go to the cue {Show.Cues.FirstOrDefault(c => c.Id == t.Target)?.Name ?? "(deleted)"}",
            TriggerAction.NextCue => "go to the next cue",
            _ => $"run the macro {MacroName(t.Target)}",
        };
        return $"{when}, {what}.";
    }

    internal static string SectionName(string? s) => s switch
    {
        "Scripture" => "Scripture",
        "Announcements" => "an announcement",
        "LowerThirds" => "a lower third",
        "Countdown" => "the countdown",
        "Media" => "a video or picture",
        "MinisterTimer" => "the minister timer",
        _ => "anything",
    };

    internal void SaveTrigger(ShowTrigger t) => _ = Command("trigger.save", null, t);
    internal void DeleteTrigger(string id) => _ = Command("trigger.delete", new() { ["id"] = id });

    // ---- Watching the screens -----------------------------------------------------------------------

    private NexoraClient? _watched;
    private readonly LiveWatch _liveWatch = new();

    /// <summary>Once a second: makes sure NEX-Audio is listening to the Live Output PC's screens.</summary>
    private void WatchNexora()
    {
        // On a laptop, the sound PC follows the screens itself; the laptop passing them on too would fire triggers twice.
        var c = IsRemoteDesk ? null : Live.Client;
        if (ReferenceEquals(c, _watched)) return;
        if (_watched is not null) _watched.SnapshotChanged -= OnNexoraSnapshot;
        _watched = c;
        _liveWatch.Reset();
        if (c is not null) c.SnapshotChanged += OnNexoraSnapshot;
    }

    private void OnNexoraSnapshot()
    {
        if (_watched?.Snapshot is not { } snap) return;
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var e in _liveWatch.Next(snap))
                _ = Command("live", new() { ["when"] = e.When.ToString(), ["name"] = e.Name });
        });
    }
}

/// <summary>One mix that musicians may open on their phones.</summary>
public sealed partial class RemoteMixRow(string id, string number, string name, bool on, NexAudioViewModel owner) : ObservableObject
{
    private bool _setting;
    public string Id { get; } = id;
    public string Number { get; } = number;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isOn = on;

    internal void Set(bool on)
    {
        _setting = true;
        IsOn = on;
        _setting = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_setting) owner.SaveSurfaces();
    }
}

public sealed class TriggerRow(ShowTrigger t, NexAudioViewModel owner)
{
    public ShowTrigger Trigger { get; } = t;
    public string Text { get; } = owner.TriggerText(t);
    public bool On
    {
        get => Trigger.On;
        set
        {
            Trigger.On = value;
            owner.SaveTrigger(Trigger);
        }
    }
    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => owner.DeleteTrigger(t.Id));
}

/// <summary>The form for a new trigger.</summary>
public sealed partial class TriggerForm : ObservableObject
{
    private readonly NexAudioViewModel _owner;

    public TriggerForm(NexAudioViewModel owner)
    {
        _owner = owner;
        _when = WhenChoices[0];
        _action = ActionChoices[0];
        _section = SectionChoices[0];
    }

    public IReadOnlyList<Choice> WhenChoices { get; } =
    [
        new(nameof(TriggerWhen.SongStarts), "A song goes up"),
        new(nameof(TriggerWhen.SectionLive), "Another section goes up"),
        new(nameof(TriggerWhen.ScreenClear), "The screen is cleared"),
    ];
    public IReadOnlyList<Choice> SectionChoices { get; } =
    [
        new("Scripture", "Scripture"), new("Announcements", "Announcements"), new("LowerThirds", "Lower thirds"),
        new("Countdown", "Countdown"), new("Media", "Video or picture"), new("MinisterTimer", "Minister timer"),
    ];
    public IReadOnlyList<Choice> ActionChoices { get; } =
    [
        new(nameof(TriggerAction.Snapshot), "Recall a snapshot"),
        new(nameof(TriggerAction.Cue), "Go to a cue"),
        new(nameof(TriggerAction.NextCue), "Go to the next cue"),
        new(nameof(TriggerAction.Macro), "Run a macro"),
    ];
    public ObservableCollection<Choice> Targets { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSong), nameof(IsSection))]
    private Choice _when;
    [ObservableProperty] private Choice _section;
    [ObservableProperty] private string _song = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTarget))]
    private Choice _action;
    [ObservableProperty] private Choice? _target;

    public bool IsSong => When.Value == nameof(TriggerWhen.SongStarts);
    public bool IsSection => When.Value == nameof(TriggerWhen.SectionLive);
    public bool HasTarget => Action.Value != nameof(TriggerAction.NextCue);

    partial void OnActionChanged(Choice value) => Refresh();

    public void Refresh()
    {
        var d = _owner.DeskStatus;
        var keep = Target?.Value;
        Targets.Clear();
        IEnumerable<Choice> list = Action.Value switch
        {
            nameof(TriggerAction.Snapshot) => d.Snapshots.Select(s => new Choice(s.Id, s.Name)),
            nameof(TriggerAction.Cue) => d.Show.Cues.Select((c, i) => new Choice(c.Id, $"{i + 1}. {c.Name}")),
            nameof(TriggerAction.Macro) => d.Show.Macros.Select(m => new Choice(m.Id, m.Name)),
            _ => [],
        };
        foreach (var c in list) Targets.Add(c);
        Target = Targets.FirstOrDefault(t => t.Value == keep) ?? Targets.FirstOrDefault();
    }

    [RelayCommand]
    private void Add()
    {
        if (HasTarget && Target is null)
        {
            _owner.Notice = "Pick what it should do first (save a snapshot, cue or macro if there are none yet).";
            return;
        }
        var t = new ShowTrigger
        {
            When = Enum.Parse<TriggerWhen>(When.Value),
            Match = IsSong ? Song.Trim() : IsSection ? Section.Value : "",
            Action = Enum.Parse<TriggerAction>(Action.Value),
            Target = HasTarget ? Target?.Value : null,
        };
        _owner.SaveTrigger(t);
        Song = "";
    }
}

/// <summary>One person with their own PIN on the remote.</summary>
public sealed class RemoteUserRow(RemoteUser u, NexAudioViewModel owner)
{
    public RemoteUser User { get; } = u;
    public string Name => u.Name;
    public string RoleText => u.Role switch
    {
        RemoteRole.Administrator => "Administrator",
        RemoteRole.Engineer => "Engineer",
        _ => "Musician",
    };
    public string Detail => u.Role switch
    {
        RemoteRole.Administrator => "Everything on the tablet, and can sign other tablets out",
        RemoteRole.Engineer => RemoteUserForm.PermissionText(u.Permissions),
        _ => u.Mixes.Count == 0 ? "Any mix that is on the remote" : string.Join(", ", u.Mixes.Select(owner.RemoteMixName)),
    };
    public string Pin => new('•', u.Pin.Length);
    public IRelayCommand EditCommand { get; } = new RelayCommand(() => owner.EditRemoteUser(u));
    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => owner.DeleteRemoteUser(u.Id));
}

/// <summary>The card for adding or changing a person.</summary>
public sealed partial class RemoteUserForm : ObservableObject
{
    private readonly NexAudioViewModel _owner;
    private readonly string _id;

    public RemoteUserForm(RemoteUser? u, NexAudioViewModel owner)
    {
        _owner = owner;
        _id = u?.Id ?? Guid.NewGuid().ToString("n")[..8];
        IsNew = u is null;
        _name = u?.Name ?? "";
        _pin = u?.Pin ?? "";
        _role = RoleChoices.First(c => c.Value == (u?.Role ?? RemoteRole.Engineer).ToString());
        var perms = u?.Permissions ?? RemotePermission.All;
        Permissions = Enum.GetValues<RemotePermission>().Where(p => p is not (RemotePermission.None or RemotePermission.All))
            .Select(p => new RemotePermissionRow(p, perms.HasFlag(p))).ToList();
        Mixes = owner.RemoteMixChoices().Select(m => new RemotePermissionRow(m.Id, m.Name, u?.Mixes.Contains(m.Id) == true)).ToList();
    }

    public bool IsNew { get; }
    public string Title => IsNew ? "Add a person" : $"Change {Name}";
    public IReadOnlyList<Choice> RoleChoices { get; } =
    [
        new(nameof(RemoteRole.Engineer), "Engineer: what you tick below"),
        new(nameof(RemoteRole.Administrator), "Administrator: everything, and the tablets"),
        new(nameof(RemoteRole.Musician), "Musician: their own monitor mix"),
    ];
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _pin;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEngineer), nameof(IsMusician))]
    private Choice _role;
    public bool IsEngineer => Role.Value == nameof(RemoteRole.Engineer);
    public bool IsMusician => Role.Value == nameof(RemoteRole.Musician);
    public IReadOnlyList<RemotePermissionRow> Permissions { get; }
    public IReadOnlyList<RemotePermissionRow> Mixes { get; }

    public static string PermissionText(RemotePermission p) =>
        p == RemotePermission.All ? "The whole desk (routing and recalls ask to confirm)"
        : p == RemotePermission.None ? "Can look but not change anything"
        : string.Join(", ", Enum.GetValues<RemotePermission>().Where(x => x is not (RemotePermission.None or RemotePermission.All) && p.HasFlag(x)).Select(RemotePermissionRow.Label));

    [RelayCommand]
    private void Save()
    {
        var pin = new string((Pin ?? "").Where(char.IsDigit).Take(8).ToArray());
        var perms = Permissions.Where(x => x.IsOn).Aggregate(RemotePermission.None, (a, x) => a | x.Permission);
        _owner.SaveRemoteUser(new RemoteUser
        {
            Id = _id,
            Name = (Name ?? "").Trim() is { Length: > 0 } n ? n : "Someone",
            Role = Enum.Parse<RemoteRole>(Role.Value),
            Pin = pin,
            Permissions = perms,
            Mixes = Mixes.Where(x => x.IsOn).Select(x => x.Key).ToList(),
        });
    }

    [RelayCommand]
    private void Cancel() => _owner.RemoteUserForm = null;
}

public sealed partial class RemotePermissionRow : ObservableObject
{
    public RemotePermissionRow(RemotePermission p, bool on)
    {
        Permission = p;
        Key = p.ToString();
        Text = Label(p);
        Hint = p switch
        {
            RemotePermission.Faders => "Faders, mutes, pans, solos",
            RemotePermission.Processing => "Trim, filters, EQ, gate, compressor",
            RemotePermission.Effects => "Bypass and settings of built-in effects",
            RemotePermission.Sends => "Sends to mixes, effects and matrices",
            RemotePermission.Routing => "Main, mono, subgroups, sources (asks to confirm)",
            RemotePermission.Scenes => "Recall scenes, snapshots, cues (asks to confirm)",
            RemotePermission.Recording => "Start and stop the recorder",
            RemotePermission.Triggers => "Drum triggers on or off, level, blend",
            _ => "",
        };
        _isOn = on;
    }

    public RemotePermissionRow(string key, string text, bool on)
    {
        Key = key;
        Text = text;
        Hint = "";
        _isOn = on;
    }

    public RemotePermission Permission { get; }
    public string Key { get; }
    public string Text { get; }
    public string Hint { get; }
    [ObservableProperty] private bool _isOn;

    public static string Label(RemotePermission p) => p switch
    {
        RemotePermission.Faders => "Faders",
        RemotePermission.Processing => "EQ and dynamics",
        RemotePermission.Effects => "Effects",
        RemotePermission.Sends => "Sends",
        RemotePermission.Routing => "Routing",
        RemotePermission.Scenes => "Scenes and cues",
        RemotePermission.Recording => "Recording",
        RemotePermission.Triggers => "Drum triggers",
        _ => p.ToString(),
    };
}

/// <summary>A tablet or phone on the remote just now.</summary>
public sealed class RemoteDeviceRow(RemoteClient c, NexAudioViewModel owner)
{
    public string Name => c.DeviceName.Length > 0 ? c.DeviceName : c.Address;
    public string Detail => c.Role switch
    {
        RemoteRole.Administrator => $"{c.User} · administrator · {c.Address}",
        RemoteRole.Engineer => $"{(c.User.Length > 0 ? c.User : "Shared PIN")} · engineer · {c.Address}",
        RemoteRole.Musician => $"{(c.User.Length > 0 ? c.User + " · " : "")}{(c.Mix is { } m ? owner.RemoteMixName(m) : "choosing a mix")} · {c.Address}",
        _ => $"Not signed in · {c.Address}",
    };
    public bool CanAct => c.Device.Length > 0;
    public IRelayCommand SignOutCommand { get; } = new RelayCommand(() => owner.SignOutRemote(c.Device, false));
    public IRelayCommand BlockCommand { get; } = new RelayCommand(() => owner.SignOutRemote(c.Device, true));
}

public sealed class RemoteBlockedRow(string device, NexAudioViewModel owner)
{
    public string Device => device;
    public IRelayCommand UnblockCommand { get; } = new RelayCommand(() => owner.UnblockRemote(device));
}
