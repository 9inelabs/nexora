using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Nexora.App.ViewModels;
using Nexora.Server;

namespace Nexora.App.Views;

public partial class MediaSectionView : UserControl
{
    public MediaSectionView()
    {
        InitializeComponent();
        AddFilesButton.Click += async (_, _) => await PickFilesAsync();
        AddFolderButton.Click += async (_, _) => await PickFolderAsync();
        // The scrub bar moves with the video until it is grabbed; letting go moves the video there.
        ScrubBar.AddHandler(PointerPressedEvent, (_, _) => Vm?.BeginScrub(), RoutingStrategies.Tunnel, handledEventsToo: true);
        ScrubBar.AddHandler(PointerReleasedEvent, (_, _) => Vm?.EndScrub(), RoutingStrategies.Tunnel, handledEventsToo: true);
        ScrubBar.AddHandler(PointerCaptureLostEvent, (_, _) => Vm?.EndScrub(), RoutingStrategies.Bubble, handledEventsToo: true);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private MediaSectionViewModel? Vm => DataContext as MediaSectionViewModel;

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async Task PickFilesAsync()
    {
        if (Vm is not { } vm || Storage is not { } sp) return;
        var patterns = LiveServer.MediaVideo.Concat(LiveServer.MediaPictures).Concat(LiveServer.MediaSound).Concat(Services.SlideImport.Extensions).Select(e => "*" + e).ToArray();
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add videos, pictures, sound, PowerPoint or PDF",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Media") { Patterns = patterns }, FilePickerFileTypes.All],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await vm.AddAnyAsync(paths);
    }

    private async Task PickFolderAsync()
    {
        if (Vm is not { } vm || Storage is not { } sp) return;
        var dirs = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Add a folder of media", AllowMultiple = false });
        if (dirs.Count > 0 && dirs[0].TryGetLocalPath() is { } dir) await vm.AddFolderAsync(dir);
    }

    /// <summary>Files dragged in from Explorer are added like Add files.</summary>
    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is not { } vm) return;
        var items = e.DataTransfer.TryGetFiles() ?? [];
        var paths = items.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        var files = paths.Where(File.Exists).ToList();
        foreach (var dir in paths.Where(Directory.Exists)) await vm.AddFolderAsync(dir);
        if (files.Count > 0) await vm.AddAnyAsync(files);
    }
}
