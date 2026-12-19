using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using NexAudio.App.ViewModels;

namespace NexAudio.App.Views.NexAudio;

public partial class LiveRackPage : UserControl
{
    private LiveStrip? _drag;
    private Point _start;
    private WindowState? _restore;
    public LiveRackPage() => InitializeComponent();

    private void StartMove(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: LiveStrip row } handle || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _start = e.GetPosition(this);
        _drag = row;
        e.Pointer.Capture(handle);
        e.Handled = true;
    }

    private void FinishMove(object? sender, PointerReleasedEventArgs e)
    {
        var source = _drag;
        _drag = null;
        e.Pointer.Capture(null);
        if (source == null || DataContext is not NexAudioViewModel vm || ((Vector)(e.GetPosition(this) - _start)).Length < 5) return;
        var hit = this.InputHitTest(e.GetPosition(this)) as Visual;
        if (hit == null) return;
        var parents = hit.GetSelfAndVisualAncestors().OfType<Control>().ToArray();
        if (parents.FirstOrDefault(c => c.DataContext is LiveStrip)?.DataContext is LiveStrip row)
            vm.DropRack(source, row, parents.Any(c => c.Classes.Contains("membership")));
    }

    private void FullScreen(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window w) return;
        if (w.WindowState == WindowState.FullScreen) w.WindowState = _restore ?? WindowState.Normal;
        else { _restore = w.WindowState; w.WindowState = WindowState.FullScreen; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && DataContext is NexAudioViewModel { RemovalOpen: true } vm)
        {
            vm.CancelRemovalCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.FullScreen } w)
        {
            w.WindowState = _restore ?? WindowState.Normal;
            e.Handled = true;
        }
    }
}
