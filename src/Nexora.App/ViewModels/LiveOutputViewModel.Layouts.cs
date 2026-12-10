using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// Multi-view layouts on the Live Output page: a strip of layout buttons under Live (one click puts two or more
/// terminals on the screen, the boxes gliding into place), and a Layouts tab to choose the terminal in each box and
/// how fast the boxes move.
/// </summary>
public sealed partial class LiveOutputViewModel
{
    public ObservableCollection<LayoutRow> LayoutRows { get; } = [];
    public ObservableCollection<LayoutBoxRow> LayoutBoxes { get; } = [];

    public bool TabLayouts => ExtrasTab == 9;

    [ObservableProperty] private string _layoutNow = "One picture on this screen.";
    [ObservableProperty] private bool _layoutIsUp;
    [ObservableProperty] private double _layoutSpeed = ScreenLayout.DefaultMs;

    public string LayoutSpeedText => LayoutSpeed < 20 ? "Cut (no movement)" : $"{LayoutSpeed / 1000:0.00} s";

    private bool _syncingLayouts;
    private ScreenLayout? _layoutSeen;

    private void LoadLayouts()
    {
        if (LayoutRows.Count > 0) return;
        LayoutRows.Add(new LayoutRow(LayoutInfo.Full));
        foreach (var l in LayoutInfo.BuiltIn) LayoutRows.Add(new LayoutRow(l));
    }

    /// <summary>The layout on the screen being worked on, and the terminal in each of its boxes.</summary>
    private void SyncLayouts()
    {
        LoadLayouts();
        var frame = SelectedScreen is { } s ? Live.Snapshot.FrameFor(s.Id) : null;
        var layout = frame?.Layout;
        foreach (var r in LayoutRows) r.IsOn = layout is null ? r.Info.Id == LayoutInfo.FullId : r.Info.Id == layout.Layout.Id;
        LayoutIsUp = layout is not null;
        LayoutNow = SelectedScreen?.Kind == ScreenKind.Stage
            ? "Layouts are for the audience screens and Broadcast, not the Stage Monitor."
            : layout is null ? "One picture on this screen. Pick a layout to put terminals side by side."
            : $"{layout.Layout.Name} is up. Each box follows its terminal live.";

        _syncingLayouts = true;
        if (layout is not null && Math.Abs(LayoutSpeed - layout.TransitionMs) > 1 && !ScreenLayout.Same(layout, _layoutSeen)) LayoutSpeed = layout.TransitionMs;
        _layoutSeen = layout;
        var choices = SourceChoices();
        var boxes = layout?.Slots ?? [];
        if (LayoutBoxes.Count != boxes.Count || LayoutBoxes.Zip(boxes).Any(p => p.First.BoxId != p.Second.BoxId))
        {
            LayoutBoxes.Clear();
            var n = 0;
            foreach (var slot in boxes) LayoutBoxes.Add(new LayoutBoxRow(this, slot.BoxId, $"Box {(char)('A' + n++)}"));
        }
        for (var i = 0; i < LayoutBoxes.Count; i++)
        {
            var row = LayoutBoxes[i];
            var slot = boxes[i];
            row.SetChoices(choices.Select(c => c.Name).ToList(), choices.FindIndex(c => c.Key == slot.SourceKey) is var at && at >= 0 ? at : 0);
            row.Showing = slot.Item is { } item ? item.Content.Label ?? item.Content.Text : slot.SourceKey is null ? "Empty" : "Nothing sent yet";
        }
        _syncingLayouts = false;
    }

    /// <summary>"Empty", then every terminal the Live Output PC knows.</summary>
    private List<(string? Key, string Name)> SourceChoices()
    {
        var list = new List<(string? Key, string Name)> { (null, "Empty") };
        foreach (var src in Live.Snapshot.Sources)
            list.Add((src.Key, $"{Sections.Get(src.Section).Title} · {src.PcName}{(src.Online ? "" : " (offline)")}"));
        return list;
    }

    partial void OnLayoutSpeedChanged(double value)
    {
        OnPropertyChanged(nameof(LayoutSpeedText));
        if (_syncingLayouts) return;
        // A new speed applies to the next move; the layout on screen keeps its boxes.
        _ = ResendLayouts(l => l with { TransitionMs = (int)value });
    }

    /// <summary>Click a layout: the screen(s) change to it, keeping the terminals already in boxes in the same order.</summary>
    [RelayCommand]
    private async Task ApplyLayout(LayoutRow row)
    {
        if (Live.Client is not { } c) return;
        var screens = Targets.Where(t => t.Kind != ScreenKind.Stage).ToList();
        if (screens.Count == 0) { Live.RaiseToast("Layouts go on the audience screens and the Broadcast, not the Stage Monitor.", true); return; }
        foreach (var t in screens)
        {
            if (row.Info.Id == LayoutInfo.FullId) { await c.SendAsync(new LayoutCommand(t.Id, null)); continue; }
            var frame = Live.Snapshot.FrameFor(t.Id);
            var keys = DefaultFill(frame, row.Info.Boxes.Count);
            var slots = row.Info.Boxes.Select((b, i) => new LayoutSlot(b.Id, i < keys.Count ? keys[i] : null)).ToList();
            await c.SendAsync(new LayoutCommand(t.Id, new ScreenLayout(row.Info, slots, (int)LayoutSpeed)));
        }
    }

    /// <summary>
    /// Which terminals go in the boxes, in order: the ones already in a layout keep their order; otherwise what the
    /// screen shows now comes first (a video, then a camera, then the words), then the terminal being previewed,
    /// then the rest of what is on the screen.
    /// </summary>
    private List<string> DefaultFill(ScreenFrame? frame, int count)
    {
        var keys = new List<string>();
        void Add(string? key)
        {
            if (key is not null && !keys.Contains(key) && keys.Count < count) keys.Add(key);
        }
        if (frame?.Layout is { } now)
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
        _ = ResendLayouts(l =>
        {
            var old = l.SourceOf(row.BoxId);
            return l with
            {
                Slots = l.Slots.Select(s =>
                    s.BoxId == row.BoxId ? s with { SourceKey = key, Item = null }
                    : key is not null && s.SourceKey == key ? s with { SourceKey = old, Item = null }
                    : s with { Item = null }).ToList(),
            };
        });
    }

    [RelayCommand]
    private async Task SwapBoxes()
    {
        await ResendLayouts(l =>
        {
            if (l.Slots.Count < 2) return l;
            var keys = l.Slots.Select(s => s.SourceKey).ToList();
            (keys[0], keys[1]) = (keys[1], keys[0]);
            return l with { Slots = l.Slots.Select((s, i) => new LayoutSlot(s.BoxId, keys[i])).ToList() };
        });
    }

    [RelayCommand]
    private async Task LayoutOff()
    {
        if (Live.Client is not { } c) return;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage)) await c.SendAsync(new LayoutCommand(t.Id, null));
    }

    /// <summary>Sends each target screen's layout again with a change (screens without a layout are left alone).</summary>
    private async Task ResendLayouts(Func<ScreenLayout, ScreenLayout> change)
    {
        if (Live.Client is not { } c) return;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage))
        {
            if (Live.Snapshot.FrameFor(t.Id)?.Layout is not { } now) continue;
            var next = change(now with { Slots = now.Slots.Select(s => s with { Item = null }).ToList() });
            await c.SendAsync(new LayoutCommand(t.Id, next));
        }
    }
}

/// <summary>A layout button: its name and a small drawing of its boxes.</summary>
public sealed partial class LayoutRow(LayoutInfo info) : ObservableObject
{
    public LayoutInfo Info => info;
    public string Name => info.Name;
    [ObservableProperty] private bool _isOn;
}

/// <summary>One box of the layout on screen, with the terminal in it.</summary>
public sealed partial class LayoutBoxRow(LiveOutputViewModel owner, string boxId, string letter) : ObservableObject
{
    public string BoxId => boxId;
    public string Letter => letter;
    public ObservableCollection<string> Choices { get; } = [];
    [ObservableProperty] private int _selectedIndex;
    [ObservableProperty] private string _showing = "";
    private bool _setting;

    public void SetChoices(IReadOnlyList<string> names, int index)
    {
        _setting = true;
        if (!Choices.SequenceEqual(names))
        {
            Choices.Clear();
            foreach (var n in names) Choices.Add(n);
        }
        SelectedIndex = index;
        _setting = false;
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (_setting || value < 0) return;
        owner.BoxChanged(this, value);
    }
}
