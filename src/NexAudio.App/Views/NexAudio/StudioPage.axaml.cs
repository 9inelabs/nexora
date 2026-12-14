using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NexAudio.App.Controls;
using NexAudio.App.ViewModels;

namespace NexAudio.App.Views.NexAudio;

public partial class StudioPage : UserControl
{
    public StudioPage()
    {
        InitializeComponent();
        foreach (var t in new[] { Ruler, Lanes })
        {
            t.Seek = s => Screen?.SeekTo(s);
            t.Select = (track, clip) => Screen?.Select(track, clip);
            t.Zoom = (factor, anchor) => Screen?.ZoomAt(factor, anchor);
            t.Scroll = s => Screen?.ScrollBy(s);
            t.MarkerClicked = id => Screen?.MarkerClicked(id);
            t.PickClip = (track, clip, add) => Screen?.PickClip(track, clip, add);
            t.MoveClips = (delta, to) => Screen?.MoveClips(delta, to);
            t.TrimClip = (clip, start, at) => Screen?.TrimClip(clip, start, at);
            t.FadeClip = (clip, fadeIn, seconds) => Screen?.FadeClip(clip, fadeIn, seconds);
            t.PickRange = (from, to, tracks) => Screen?.PickRange(from, to, tracks);
            t.AutoChanged = (lane, which, points) => Screen?.AutoChanged(lane, which, points);
        }
        RulerHost.SizeChanged += (_, e) => { if (Screen is { } s) s.ViewWidth = e.NewSize.Width; };
        DataContextChanged += (_, _) => { if (Screen is { } s && RulerHost.Bounds.Width > 0) s.ViewWidth = RulerHost.Bounds.Width; };
        BringInButton.Click += async (_, _) =>
        {
            if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var picked = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "A recording exported from NEX-Audio, or a folder of WAV files",
                AllowMultiple = false,
            });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } f) vm.ImportTake(f);
        };
        // Keys work anywhere on the page, except while typing in a box.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is { } top) top.AddHandler(KeyDownEvent, OnWindowKey, RoutingStrategies.Bubble);
        };
        DetachedFromVisualTree += (_, e) =>
        {
            if (e.Root is TopLevel top) top.RemoveHandler(KeyDownEvent, OnWindowKey);
        };
    }

    private StudioScreen? Screen => (DataContext as NexAudioViewModel)?.Studio;

    private void OnWindowKey(object? sender, KeyEventArgs e)
    {
        if (!IsEffectivelyVisible || e.Handled) return;
        OnKey(sender, e);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Screen is not { } s || !IsEffectivelyVisible) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        var ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if ((e.KeyModifiers & KeyModifiers.Alt) != 0) return;
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when shift: s.RedoCommand.Execute(null); break;
                case Key.Z: s.UndoCommand.Execute(null); break;
                case Key.Y: s.RedoCommand.Execute(null); break;
                case Key.A: s.SelectAllCommand.Execute(null); break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Space: s.PlayStopCommand.Execute(null); break;
            case Key.Home: s.ToStartCommand.Execute(null); break;
            case Key.M when s.IsOpen: s.MarkerCommand.Execute(""); break;
            case Key.OemPlus or Key.Add: s.ZoomInCommand.Execute(null); break;
            case Key.OemMinus or Key.Subtract: s.ZoomOutCommand.Execute(null); break;
            case Key.Left: s.BackCommand.Execute(null); break;
            case Key.Right: s.ForwardCommand.Execute(null); break;
            case Key.S when s.CanEdit: s.CutCommand.Execute(null); break;
            case Key.R when s.CanEdit: s.RangeTool = !s.RangeTool; break;
            case Key.X when s.CanEdit: s.MixerOpen = !s.MixerOpen; break;
            case Key.G when s.CanEdit: s.NewFolderCommand.Execute(null); break;
            case Key.L when s.CanEdit: s.ToggleLinksCommand.Execute(null); break;
            case Key.V when s.CanEdit: s.ShowVolumeCommand.Execute(null); break;
            case Key.P when s.CanEdit: s.ShowPanCommand.Execute(null); break;
            case Key.Delete or Key.Back when shift: s.CloseGapCommand.Execute(null); break;
            case Key.Delete or Key.Back: s.DeleteCommand.Execute(null); break;
            case Key.Escape: s.ClearSelectionCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    private void TrackTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not StudioTrackRow row || Screen is not { } sc) return;
        // Ctrl + click picks more than one track (for a folder or a link set).
        sc.PickTrack(row.Id, (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0);
    }

    private void MarkerNameLostFocus(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is StudioMarkerRow m) m.Commit();
    }

    private void MarkerNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (sender as Control)?.DataContext is not StudioMarkerRow m) return;
        m.Commit();
        Focus();
        e.Handled = true;
    }
}
