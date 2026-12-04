using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>Looks, props and audience messages on the Live Output page.</summary>
public sealed partial class LiveOutputViewModel
{
    public ObservableCollection<LookChip> LookChips { get; } = [];
    public ObservableCollection<PropRow> PropRows { get; } = [];
    public ObservableCollection<MessageRow> MessageRows { get; } = [];
    public ObservableCollection<MessageField> MessageFields { get; } = [];
    public ObservableCollection<LookScreenEdit> LookScreens { get; } = [];

    public static IReadOnlyList<string> PropPlaces { get; } = Enum.GetValues<PropPlace>().Select(PropInfo.PlaceText).ToList();
    public static IReadOnlyList<string> MessagePlaces { get; } = ["Along the bottom", "Along the top", "Scrolling ticker"];
    public static IReadOnlyList<string> TextLooks { get; } = ["As the screen normally does", "Lower third", "Full screen"];

    [ObservableProperty] private string _lookName = "Normal";
    [ObservableProperty] private string _messageNow = "No message on this screen.";

    // ---------- Looks ----------

    private void LoadLooksLibrary()
    {
        var active = Live.Snapshot.Look ?? Look.NormalId;
        LookChips.Clear();
        LookChips.Add(new LookChip(Look.Normal, active == Look.NormalId));
        foreach (var l in Live.Looks) LookChips.Add(new LookChip(l, l.Id == active));
        LoadProps();
        LoadMessages();
    }

    private void SyncLooks()
    {
        var active = Live.Snapshot.Look ?? Look.NormalId;
        if (LookChips.Count != Live.Looks.Count + 1) LoadLooksLibrary();
        foreach (var c in LookChips) c.IsActive = c.Look.Id == active;
        LookName = LookChips.FirstOrDefault(c => c.IsActive)?.Look.Name ?? "Normal";
        var frame = SelectedScreen is { } s ? Live.Snapshot.FrameFor(s.Id) : null;
        foreach (var r in PropRows) r.IsOn = frame?.Props?.Any(p => p.Id == r.Prop.Id) == true;
        MessageNow = frame?.Message is { } m ? "On screen: " + m.TextAt(DateTime.UtcNow) : "No message on this screen.";
    }

    [RelayCommand]
    private Task UseLook(LookChip chip) => Live.Client is { } c ? c.SendAsync(new SetLook(chip.Look.Id)) : Task.CompletedTask;

    /// <summary>The Look being edited (null: none).</summary>
    [ObservableProperty] private Look? _editingLook;
    [ObservableProperty] private string _lookEditName = "";

    public bool IsEditingLook => EditingLook is not null;
    partial void OnEditingLookChanged(Look? value) => OnPropertyChanged(nameof(IsEditingLook));

    [RelayCommand]
    private void EditLook(LookChip? chip)
    {
        LookScreens.Clear();
        if (chip is null || chip.Look.Id == Look.NormalId)
        {
            EditingLook = null;
            return;
        }
        EditingLook = chip.Look;
        LookEditName = chip.Look.Name;
        foreach (var screen in Live.Snapshot.Screens) LookScreens.Add(new LookScreenEdit(screen, chip.Look.For(screen.Id)));
    }

    [RelayCommand]
    private void NewLook()
    {
        // A useful start: lyrics and Scripture as a lower third on the stream, everything else as it is.
        var screens = Live.Snapshot.Screens
            .Select(s => new LookScreen(s.Id, [], s.Kind == ScreenKind.Broadcast ? TextLook.LowerThird : TextLook.Normal)).ToList();
        EditLook(new LookChip(new Look("", $"Look {Live.Looks.Count + 1}", screens), false));
    }

    [RelayCommand]
    private async Task SaveLook()
    {
        if (EditingLook is not { } editing || Live.Client is not { } c) return;
        var look = new Look(editing.Id, LookEditName.Trim().Length > 0 ? LookEditName.Trim() : "Look", LookScreens.Select(x => x.ToLookScreen()).ToList());
        var list = Live.Looks.ToList();
        var i = list.FindIndex(l => l.Id == look.Id && look.Id.Length > 0);
        if (i >= 0) list[i] = look;
        else list.Add(look);
        await c.SendAsync(new SaveLooks(list));
        EditingLook = null;
        LookScreens.Clear();
    }

    [RelayCommand]
    private async Task DeleteLook()
    {
        if (EditingLook is not { } editing || Live.Client is not { } c) return;
        if (editing.Id.Length > 0) await c.SendAsync(new SaveLooks(Live.Looks.Where(l => l.Id != editing.Id).ToList()));
        EditingLook = null;
        LookScreens.Clear();
    }

    [RelayCommand]
    private void CancelLook()
    {
        EditingLook = null;
        LookScreens.Clear();
    }

    // ---------- Props ----------

    [ObservableProperty] private PropInfo? _editingProp;
    [ObservableProperty] private string _propName = "";
    [ObservableProperty] private int _propPictureIndex = -1;
    [ObservableProperty] private int _propPlaceIndex;
    [ObservableProperty] private double _propSize = 18;
    [ObservableProperty] private double _propOpacity = 100;
    [ObservableProperty] private string? _propProblem;

    public IReadOnlyList<MediaInfo> PropPictures { get; private set; } = [];
    public IReadOnlyList<string> PropPictureNames { get; private set; } = [];
    public bool IsEditingProp => EditingProp is not null;
    public bool NoProps => PropRows.Count == 0;
    partial void OnEditingPropChanged(PropInfo? value) => OnPropertyChanged(nameof(IsEditingProp));

    private void LoadProps()
    {
        PropRows.Clear();
        foreach (var p in Live.Props) PropRows.Add(new PropRow(p));
        PropPictures = (Live.Library?.MediaBin ?? []).Where(m => m.Kind == MediaKind.Image).ToList();
        PropPictureNames = PropPictures.Select(m => m.Title).ToList();
        OnPropertyChanged(nameof(PropPictures));
        OnPropertyChanged(nameof(PropPictureNames));
        OnPropertyChanged(nameof(NoProps));
    }

    [RelayCommand]
    private async Task ToggleProp(PropRow row)
    {
        if (Live.Client is not { } c) return;
        foreach (var t in Targets) await c.SendAsync(new PropCommand(t.Id, row.Prop.Id, !row.IsOn));
    }

    [RelayCommand]
    private void NewProp()
    {
        EditingProp = new PropInfo("", "", "");
        PropName = "";
        PropPictureIndex = PropPictures.Count > 0 ? 0 : -1;
        PropPlaceIndex = 0;
        PropSize = 18;
        PropOpacity = 100;
        PropProblem = PropPictures.Count == 0 ? "Add a picture (a PNG logo works best) to the media bin first." : null;
    }

    [RelayCommand]
    private void EditProp(PropRow row)
    {
        EditingProp = row.Prop;
        PropName = row.Prop.Name;
        PropPictureIndex = PropPictures.ToList().FindIndex(m => m.File == row.Prop.File);
        PropPlaceIndex = (int)row.Prop.Place;
        PropSize = row.Prop.SizePercent;
        PropOpacity = row.Prop.Opacity;
        PropProblem = null;
    }

    [RelayCommand]
    private async Task SaveProp()
    {
        if (EditingProp is not { } editing || Live.Client is not { } c) return;
        if (PropPictureIndex < 0 || PropPictureIndex >= PropPictures.Count) { PropProblem = "Pick a picture."; return; }
        var pic = PropPictures[PropPictureIndex];
        var prop = new PropInfo(editing.Id, PropName.Trim().Length > 0 ? PropName.Trim() : pic.Title, pic.File,
            (PropPlace)Math.Clamp(PropPlaceIndex, 0, PropPlaces.Count - 1), (int)Math.Round(PropSize), (int)Math.Round(PropOpacity));
        var list = Live.Props.ToList();
        var i = list.FindIndex(p => p.Id == prop.Id && prop.Id.Length > 0);
        if (i >= 0) list[i] = prop;
        else list.Add(prop);
        await c.SendAsync(new SaveProps(list));
        EditingProp = null;
    }

    [RelayCommand]
    private async Task DeleteProp()
    {
        if (EditingProp is not { } editing || Live.Client is not { } c) return;
        if (editing.Id.Length > 0) await c.SendAsync(new SaveProps(Live.Props.Where(p => p.Id != editing.Id).ToList()));
        EditingProp = null;
    }

    [RelayCommand] private void CancelProp() => EditingProp = null;

    [RelayCommand] private Task ClearProps() => Screen(ScreenAction.ClearProps);

    // ---------- Messages ----------

    [ObservableProperty] private MessageRow? _selectedMessage;
    [ObservableProperty] private MessageTemplate? _editingMessage;
    [ObservableProperty] private string _messageName = "";
    [ObservableProperty] private string _messageText = "";
    [ObservableProperty] private decimal _messageMinutes;
    [ObservableProperty] private int _messagePlaceIndex;

    public bool IsEditingMessage => EditingMessage is not null;
    public bool NoMessages => MessageRows.Count == 0;
    public bool HasSelectedMessage => SelectedMessage is not null;
    partial void OnEditingMessageChanged(MessageTemplate? value) => OnPropertyChanged(nameof(IsEditingMessage));

    private void LoadMessages()
    {
        var selected = SelectedMessage?.Template.Id;
        MessageRows.Clear();
        foreach (var m in Live.MessageTemplates) MessageRows.Add(new MessageRow(m));
        SelectedMessage = MessageRows.FirstOrDefault(r => r.Template.Id == selected);
        OnPropertyChanged(nameof(NoMessages));
    }

    partial void OnSelectedMessageChanged(MessageRow? value)
    {
        foreach (var r in MessageRows) r.IsSelected = r == value;
        MessageFields.Clear();
        foreach (var f in value?.Template.Fields ?? []) MessageFields.Add(new MessageField(f));
        OnPropertyChanged(nameof(HasSelectedMessage));
    }

    [RelayCommand] private void PickMessage(MessageRow row) => SelectedMessage = row;

    [RelayCommand]
    private async Task ShowMessage()
    {
        if (SelectedMessage is not { } row || Live.Client is not { } c) return;
        var values = MessageFields.ToDictionary(f => f.Name, f => f.Value, StringComparer.OrdinalIgnoreCase);
        var show = row.Template.Show(values, DateTime.UtcNow, 0);
        foreach (var t in Targets) await c.SendAsync(new AudienceMessage(t.Id, show));
    }

    [RelayCommand] private Task ClearMessage() => Screen(ScreenAction.ClearMessages);

    [RelayCommand]
    private void NewMessage()
    {
        EditingMessage = new MessageTemplate("", "", "");
        MessageName = "";
        MessageText = "";
        MessageMinutes = 0;
        MessagePlaceIndex = 0;
    }

    [RelayCommand]
    private void EditMessage(MessageRow row)
    {
        EditingMessage = row.Template;
        MessageName = row.Template.Name;
        MessageText = row.Template.Text;
        MessageMinutes = row.Template.ShowMinutes;
        MessagePlaceIndex = (int)row.Template.Place;
    }

    [RelayCommand]
    private async Task SaveMessage()
    {
        if (EditingMessage is not { } editing || Live.Client is not { } c || MessageText.Trim().Length == 0) return;
        var t = new MessageTemplate(editing.Id, MessageName.Trim(), MessageText.Trim(), (int)Math.Clamp(MessageMinutes, 0, 240), (MessagePlace)Math.Clamp(MessagePlaceIndex, 0, 2));
        var list = Live.MessageTemplates.ToList();
        var i = list.FindIndex(m => m.Id == t.Id && t.Id.Length > 0);
        if (i >= 0) list[i] = t;
        else list.Add(t);
        await c.SendAsync(new SaveMessages(list));
        EditingMessage = null;
    }

    [RelayCommand]
    private async Task DeleteMessage()
    {
        if (EditingMessage is not { } editing || Live.Client is not { } c) return;
        if (editing.Id.Length > 0) await c.SendAsync(new SaveMessages(Live.MessageTemplates.Where(m => m.Id != editing.Id).ToList()));
        EditingMessage = null;
    }

    [RelayCommand] private void CancelMessage() => EditingMessage = null;
}

public sealed partial class LookChip(Look look, bool active) : ObservableObject
{
    public Look Look => look;
    public string Name => look.Name;
    public bool CanEdit => look.Id != Look.NormalId;
    [ObservableProperty] private bool _isActive = active;
}

public sealed partial class PropRow : ObservableObject
{
    private readonly PropInfo prop;

    public PropRow(PropInfo prop)
    {
        this.prop = prop;
        _ = LoadThumbAsync();
    }

    private async Task LoadThumbAsync()
    {
        try
        {
            if (await MediaThumbs.EnsureAsync(prop.File) is not { } path) return;
            await using var fs = File.OpenRead(path);
            var bmp = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(fs, 160);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Thumb = bmp);
        }
        catch (Exception) { }
    }

    public PropInfo Prop => prop;
    public string Name => prop.Name;
    public string Where => $"{PropInfo.PlaceText(prop.Place)} · {(prop.Place == PropPlace.Full ? "full" : prop.SizePercent + " %")}";
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _thumb;
    [ObservableProperty] private bool _isOn;
}

public sealed partial class MessageRow(MessageTemplate template) : ObservableObject
{
    public MessageTemplate Template => template;
    public string Name => template.Name;
    public string Text => template.Text;
    public string Details => (template.ShowMinutes > 0 ? $"hides after {template.ShowMinutes} min" : "until cleared") + template.Place switch { MessagePlace.Top => " · top", MessagePlace.Ticker => " · ticker", _ => "" };
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class MessageField(string name) : ObservableObject
{
    public string Name => name;
    [ObservableProperty] private string _value = "";
}

/// <summary>One screen's row in the Look editor: a switch per layer and how words are drawn.</summary>
public sealed partial class LookScreenEdit : ObservableObject
{
    public LookScreenEdit(ScreenInfo screen, LookScreen look)
    {
        ScreenId = screen.Id;
        ScreenName = screen.Name;
        Layers = Look.Switchable.Select(l => new LayerToggle(l, look.Shows(l))).ToList();
        _textIndex = (int)look.Text;
    }

    public string ScreenId { get; }
    public string ScreenName { get; }
    public IReadOnlyList<LayerToggle> Layers { get; }
    [ObservableProperty] private int _textIndex;

    public LookScreen ToLookScreen() => new(ScreenId, Layers.Where(l => !l.On).Select(l => l.Layer).ToList(), (TextLook)Math.Clamp(TextIndex, 0, 2));
}

public sealed partial class LayerToggle(Layer layer, bool on) : ObservableObject
{
    public Layer Layer => layer;
    public string Name => Look.LayerName(layer);
    [ObservableProperty] private bool _on = on;
}
