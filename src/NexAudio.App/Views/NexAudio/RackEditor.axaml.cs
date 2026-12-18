using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using NexAudio.App.ViewModels;

namespace NexAudio.App.Views.NexAudio;

public partial class RackEditor : UserControl
{
    private (string Strip, string Slot, Point Start)? _drag;
    public RackEditor() => InitializeComponent();

    private void BeginMove(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: RackSlotView { ItemId: { } slot } } grip ||
            DataContext is not NexAudioViewModel { SelectedId: { } strip } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _drag = (strip, slot, e.GetPosition(this));
        e.Pointer.Capture(grip);
        e.Handled = true;
    }

    private void FinishMove(object? sender, PointerReleasedEventArgs e)
    {
        var drag = _drag;
        _drag = null;
        e.Pointer.Capture(null);
        if (drag is not { } source || DataContext is not NexAudioViewModel vm || source.Strip != vm.SelectedId ||
            ((Vector)(e.GetPosition(this) - source.Start)).Length < 5) return;
        var hit = this.InputHitTest(e.GetPosition(this)) as Visual;
        var target = hit?.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<RackSlotView>().FirstOrDefault();
        var index = vm.SelectedStrip?.Rack.FindIndex(r => r.Id == source.Slot) ?? -1;
        if (target == null || index < 0 || index == target.Index) return;
        vm.RackCommand("rack.move", source.Strip, source.Slot, target.Index - index);
    }
}
