using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// Multi-view layouts on the Live Output page: a strip of layout buttons under Live (one click puts two or more
/// terminals on the screen, the boxes gliding into place), and a Layouts tab to choose the terminal in each box,
/// how cameras sit in their box and how fast the boxes move, to prepare a layout in Preview first, and to make
/// the church's own layouts.
/// </summary>
public sealed partial class LiveOutputViewModel
{
    public ObservableCollection<LayoutRow> LayoutRows { get; } = [];
    public ObservableCollection<LayoutBoxRow> LayoutBoxes { get; } = [];

    public static IReadOnlyList<string> BoxFitChoices { get; } = ["Auto", "Fill the box", "Whole picture"];

    public bool TabLayouts => ExtrasTab == 9;

    [ObservableProperty] private string _layoutNow = "One picture on this screen.";
    [ObservableProperty] private bool _layoutIsUp;
    [ObservableProperty] private double _layoutSpeed = ScreenLayout.DefaultMs;

    /// <summary>Clicking a layout prepares it in Preview; GO LIVE takes it.</summary>
    [ObservableProperty] private bool _layoutPreviewFirst;

    /// <summary>A layout prepared in Preview, waiting for GO LIVE (null: none).</summary>
    [ObservableProperty] private ScreenLayout? _pendingLayout;

    public string LayoutSpeedText => LayoutSpeed < 20 ? "Cut (no movement)" : $"{LayoutSpeed / 1000:0.00} s";
    public bool HasPendingLayout => PendingLayout is not null;
    public string BoxesTitle => PendingLayout is not null ? "BOXES · IN PREVIEW" : "BOXES · LIVE";

    /// <summary>Asks the view to open the layout editor (null: a new layout).</summary>
    public event Action<LayoutInfo?>? EditLayoutRequested;

    private bool _syncingLayouts;
    private ScreenLayout? _layoutSeen;

    /// <summary>Full screen, the built-in layouts, then the church's own, each with its Shift+number.</summary>
    private void LoadLayouts()
    {
        var all = new List<LayoutInfo> { LayoutInfo.Full };
        all.AddRange(LayoutInfo.BuiltIn);
        all.AddRange(Live.Library?.Layouts ?? []);
        if (LayoutRows.Count == all.Count && LayoutRows.Zip(all).All(p => LayoutInfo.Same(p.First.Info, p.Second))) return;
        LayoutRows.Clear();
        for (var i = 0; i < all.Count; i++) LayoutRows.Add(new LayoutRow(all[i], i < 9 ? $"Shift+{i + 1}" : ""));
        SyncLayouts();
    }

    /// <summary>The layout on the screen being worked on (or the one in Preview), and the terminal in each box.</summary>
    private void SyncLayouts()
    {
        if (LayoutRows.Count == 0) { LoadLayouts(); return; }
        var frame = SelectedScreen is { } s ? Live.Snapshot.FrameFor(s.Id) : null;
        var live = frame?.Layout;
        foreach (var r in LayoutRows)
        {
            r.IsOn = live is null ? r.Info.Id == LayoutInfo.FullId : r.Info.Id == live.Layout.Id;
            r.IsPending = PendingLayout?.Layout.Id == r.Info.Id;
        }
        LayoutIsUp = live is not null;
        LayoutNow = SelectedScreen?.Kind == ScreenKind.Stage
            ? "Layouts are for the audience screens and Broadcast, not the Stage Monitor."
            : PendingLayout is { } p ? $"{p.Layout.Name} is ready in Preview. Choose the boxes, then press GO LIVE."
            : live is null ? "One picture on this screen. Pick a layout to put terminals side by side."
            : $"{live.Layout.Name} is up. Each box follows its terminal live.";

        _syncingLayouts = true;
        if (live is not null && PendingLayout is null && Math.Abs(LayoutSpeed - live.TransitionMs) > 1 && !ScreenLayout.Same(live, _layoutSeen)) LayoutSpeed = live.TransitionMs;
        _layoutSeen = live;
        var shown = PendingLayout ?? live;
        var choices = SourceChoices();
        var boxes = shown?.Slots ?? [];
        if (LayoutBoxes.Count != boxes.Count || LayoutBoxes.Zip(boxes).Any(x => x.First.BoxId != x.Second.BoxId))
        {
            LayoutBoxes.Clear();
            var n = 0;
            foreach (var slot in boxes) LayoutBoxes.Add(new LayoutBoxRow(this, slot.BoxId, $"Box {(char)('A' + n++)}"));
        }
        for (var i = 0; i < LayoutBoxes.Count; i++)
        {
            var row = LayoutBoxes[i];
            var slot = boxes[i];
            row.Set(choices.Select(c => c.Name).ToList(), choices.FindIndex(c => c.Key == slot.SourceKey) is var at && at >= 0 ? at : 0, (int)slot.Fit);
            var item = slot.Item ?? ItemFor(slot.SourceKey);
            row.Showing = item is not null ? item.Content.Label ?? item.Content.Text : slot.SourceKey is null ? "Empty" : "Nothing sent yet";
            row.IsPicture = item?.Content is { Camera: not null } or { Media.Media.Kind: MediaKind.Video or MediaKind.Stream };
        }
        _syncingLayouts = false;
        OnPropertyChanged(nameof(HasPendingLayout));
        OnPropertyChanged(nameof(BoxesTitle));
        OnPropertyChanged(nameof(CanTake));
    }

    /// <summary>"Empty", then every terminal the Live Output PC knows.</summary>
    private List<(string? Key, string Name)> SourceChoices()
    {
        var list = new List<(string? Key, string Name)> { (null, "Empty") };
        foreach (var src in Live.Snapshot.Sources)
            list.Add((src.Key, $"{Sections.Get(src.Section).Title} · {src.PcName}{(src.Online ? "" : " (offline)")}"));
        return list;
    }

    /// <summary>What a terminal shows now, as a box would show it.</summary>
    private LayerItem? ItemFor(string? key)
    {
        if (key is null || Live.Snapshot.Sources.FirstOrDefault(x => x.Key == key) is not { Current: { } content } src) return null;
        return new LayerItem(Sections.Get(src.Section).Layer, key, src.Label, src.Section, content, true, 0);
    }

    /// <summary>A layout in Preview, its boxes showing what their terminals send now.</summary>
    private ScreenLayout FillForPreview(ScreenLayout layout) =>
        layout with { TransitionMs = 0, Slots = layout.Slots.Select(s => s with { Item = ItemFor(s.SourceKey) }).ToList() };

    partial void OnLayoutSpeedChanged(double value)
    {
        OnPropertyChanged(nameof(LayoutSpeedText));
        if (_syncingLayouts) return;
        // A new speed applies to the next move; the layout on screen keeps its boxes.
        _ = ChangeLayouts(l => l with { TransitionMs = (int)value });
    }

    partial void OnPendingLayoutChanged(ScreenLayout? value)
    {
        UpdatePreview();
        SyncLayouts();
    }

    partial void OnLayoutPreviewFirstChanged(bool value)
    {
        if (!value) PendingLayout = null;
    }

    /// <summary>
    /// Click a layout: the screen(s) change to it, keeping the terminals already in boxes in the same order. With
    /// "Prepare in Preview" on, it waits in Preview for GO LIVE instead.
    /// </summary>
    [RelayCommand]
    private async Task ApplyLayout(LayoutRow row)
    {
        if (Live.Client is not { } c) return;
        var screens = Targets.Where(t => t.Kind != ScreenKind.Stage).ToList();
        if (screens.Count == 0) { Live.RaiseToast("Layouts go on the audience screens and the Broadcast, not the Stage Monitor.", true); return; }
        if (LayoutPreviewFirst && row.Info.Id != LayoutInfo.FullId)
        {
            var frame = Live.Snapshot.FrameFor(screens[0].Id);
            PendingLayout = Build(row.Info, PendingLayout ?? frame?.Layout, frame);
            return;
        }
        PendingLayout = null;
        foreach (var t in screens)
        {
            if (row.Info.Id == LayoutInfo.FullId) { await c.SendAsync(new LayoutCommand(t.Id, null)); continue; }
            var frame = Live.Snapshot.FrameFor(t.Id);
            await c.SendAsync(new LayoutCommand(t.Id, Build(row.Info, frame?.Layout, frame)));
        }
    }

    /// <summary>A layout with its boxes filled: terminals already in boxes keep their order (and how they sit).</summary>
    private ScreenLayout Build(LayoutInfo info, ScreenLayout? now, ScreenFrame? frame)
    {
        var keys = DefaultFill(now, frame, info.Boxes.Count);
        var slots = info.Boxes.Select((b, i) =>
        {
            var key = i < keys.Count ? keys[i] : null;
            var fit = now?.Slots.FirstOrDefault(s => s.SourceKey == key && key is not null)?.Fit ?? BoxFit.Auto;
            return new LayoutSlot(b.Id, key, null, fit);
        }).ToList();
        return new ScreenLayout(info, slots, (int)LayoutSpeed);
    }

    /// <summary>GO LIVE with a layout prepared in Preview: it goes on the target screens.</summary>
    private async Task TakeLayout()
    {
        if (PendingLayout is not { } pending || Live.Client is not { } c) return;
        var layout = pending with { TransitionMs = (int)LayoutSpeed, Slots = pending.Slots.Select(s => s with { Item = null }).ToList() };
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage)) await c.SendAsync(new LayoutCommand(t.Id, layout));
        PendingLayout = null;
    }

    [RelayCommand]
    private void CancelPendingLayout() => PendingLayout = null;

    /// <summary>
    /// Which terminals go in the boxes, in order: the ones already in a layout keep their order; otherwise what the
    /// screen shows now comes first (a video, then a camera, then the words), then the terminal being previewed,
    /// then the rest of what is on the screen.
    /// </summary>
    private List<string> DefaultFill(ScreenLayout? now, ScreenFrame? frame, int count)
    {
        var keys = new List<string>();
        void Add(string? key)
        {
            if (key is not null && !keys.Contains(key) && keys.Count < count) keys.Add(key);
        }
        if (now is not null)
            foreach (var s in now.Slots) Add(s.SourceKey);
        var items = frame?.Items ?? [];
        Add(items.LastOrDefault(i => i.Content.Media is { Media.Kind: not MediaKind.Audio })?.SourceKey);
        Add(items.LastOrDefault(i => i.Layer == Layer.Camera)?.SourceKey);
        Add(items.LastOrDefault(i => i.Layer is Layer.Scripture or Layer.Lyrics)?.SourceKey);
        Add(PreviewSource?.Key);
        foreach (var i in items.Where(i => i.Layer is not Layer.Overlays)) Add(i.SourceKey);
        // Then terminals that have something to show.
        foreach (var src in Live.Snapshot.Sources.Where(x => x.Current is not null && x.Online && Sections.Get(x.Section).Layer is not Layer.Overlays)) Add(src.Key);
        return keys;
    }

    /// <summary>A box got a new terminal: if that terminal was in another box, the two swap.</summary>
    internal void BoxChanged(LayoutBoxRow row, int index)
    {
        if (_syncingLayouts) return;
        var choices = SourceChoices();
        var key = index > 0 && index < choices.Count ? choices[index].Key : null;
        _ = ChangeLayouts(l =>
        {
            var old = l.Slots.FirstOrDefault(s => s.BoxId == row.BoxId);
            return l with
            {
                Slots = l.Slots.Select(s =>
                    s.BoxId == row.BoxId ? s with { SourceKey = key, Item = null }
                    : key is not null && s.SourceKey == key ? s with { SourceKey = old?.SourceKey, Fit = old?.Fit ?? BoxFit.Auto, Item = null }
                    : s with { Item = null }).ToList(),
            };
        });
    }

    /// <summary>How a camera or video sits in a box changed.</summary>
    internal void BoxFitChanged(LayoutBoxRow row, int index)
    {
        if (_syncingLayouts || index < 0) return;
        var fit = (BoxFit)Math.Clamp(index, 0, 2);
        _ = ChangeLayouts(l => l with { Slots = l.Slots.Select(s => s.BoxId == row.BoxId ? s with { Fit = fit, Item = null } : s with { Item = null }).ToList() });
    }

    [RelayCommand]
    private async Task SwapBoxes()
    {
        await ChangeLayouts(l =>
        {
            if (l.Slots.Count < 2) return l;
            var slots = l.Slots.Select(s => s with { Item = null }).ToList();
            (slots[0], slots[1]) = (slots[1] with { BoxId = slots[0].BoxId }, slots[0] with { BoxId = slots[1].BoxId });
            return l with { Slots = slots };
        });
    }

    [RelayCommand]
    private async Task LayoutOff()
    {
        PendingLayout = null;
        if (Live.Client is not { } c) return;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage)) await c.SendAsync(new LayoutCommand(t.Id, null));
    }

    /// <summary>
    /// Changes the layout in Preview if one is waiting there; otherwise sends each target screen's layout again with
    /// the change (screens without a layout are left alone).
    /// </summary>
    private async Task ChangeLayouts(Func<ScreenLayout, ScreenLayout> change)
    {
        if (PendingLayout is { } pending)
        {
            PendingLayout = change(pending);
            return;
        }
        if (Live.Client is not { } c) return;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage))
        {
            if (Live.Snapshot.FrameFor(t.Id)?.Layout is not { } now) continue;
            var next = change(now with { Slots = now.Slots.Select(s => s with { Item = null }).ToList() });
            await c.SendAsync(new LayoutCommand(t.Id, next));
        }
    }

    // ---------- The church's own layouts ----------

    [RelayCommand] private void NewLayout() => EditLayoutRequested?.Invoke(null);

    [RelayCommand]
    private void EditLayout(LayoutRow row)
    {
        if (row.Info.IsCustom) EditLayoutRequested?.Invoke(row.Info);
    }
}

/// <summary>A layout button: its name, a small drawing of its boxes and its shortcut.</summary>
public sealed partial class LayoutRow(LayoutInfo info, string shortcut = "") : ObservableObject
{
    public LayoutInfo Info => info;
    public string Name => info.Name;
    public string Shortcut => shortcut;
    public string Tip => shortcut.Length > 0 ? $"{info.Name} ({shortcut})" : info.Name;
    public bool IsCustom => info.IsCustom;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isPending;
}

/// <summary>One box of the layout on screen (or in Preview), with the terminal in it.</summary>
public sealed partial class LayoutBoxRow(LiveOutputViewModel owner, string boxId, string letter) : ObservableObject
{
    public string BoxId => boxId;
    public string Letter => letter;
    public ObservableCollection<string> Choices { get; } = [];
    [ObservableProperty] private int _selectedIndex;
    [ObservableProperty] private int _fitIndex;
    [ObservableProperty] private string _showing = "";
    [ObservableProperty] private bool _isPicture;
    private bool _setting;

    public void Set(IReadOnlyList<string> names, int index, int fit)
    {
        _setting = true;
        if (!Choices.SequenceEqual(names))
        {
            Choices.Clear();
            foreach (var n in names) Choices.Add(n);
        }
        SelectedIndex = index;
        FitIndex = fit;
        _setting = false;
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (_setting || value < 0) return;
        owner.BoxChanged(this, value);
    }

    partial void OnFitIndexChanged(int value)
    {
        if (_setting || value < 0) return;
        owner.BoxFitChanged(this, value);
    }
}
