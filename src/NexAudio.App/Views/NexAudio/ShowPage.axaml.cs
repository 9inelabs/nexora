using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NexAudio.App.ViewModels;

namespace NexAudio.App.Views.NexAudio;

public partial class ShowPage : UserControl
{
    private static readonly FilePickerFileType ProjectType = new("NEX-Audio project") { Patterns = ["*.nexa"] };
    private static readonly FilePickerFileType AnyType = new("NEX-Audio project or older show") { Patterns = ["*.nexa", "*.nexshow"] };
    private NexAudioViewModel? _vm;

    public ShowPage()
    {
        InitializeComponent();
        SaveShowButton.Click += async (_, _) => await SaveAs();
        OpenShowButton.Click += async (_, _) =>
        {
            if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a project", AllowMultiple = false, FileTypeFilter = [AnyType] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.InspectShow(path);
        };
        RelinkButton.Click += async (_, _) =>
        {
            if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var dirs = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Where are the recordings? (a USB stick, or the project's recordings folder)" });
            if (dirs.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.RelinkFrom(path);
        };
        // Ctrl+S before the project has a file asks for one here.
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.SaveAsRequested -= OnSaveAs;
            _vm = DataContext as NexAudioViewModel;
            if (_vm is not null) _vm.SaveAsRequested += OnSaveAs;
        };
    }

    private void OnSaveAs() => _ = SaveAs();

    private async Task SaveAs()
    {
        if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the project",
            SuggestedFileName = vm.HasProjectFile ? vm.ProjectTitle : vm.ShowNameText == "Untitled show" ? $"Service {DateTime.Now:yyyy-MM-dd}" : vm.ShowNameText,
            DefaultExtension = "nexa",
            FileTypeChoices = [ProjectType],
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is { } path) vm.SaveShowTo(path);
    }
}
