using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NexAudio.App.ViewModels;

namespace NexAudio.App.Views.NexAudio;

public partial class ScenesPage : UserControl
{
    private static readonly FilePickerFileType SceneType = new("X32 scene") { Patterns = ["*.scn", "*.SCN"] };

    public ScenesPage()
    {
        InitializeComponent();
        X32ImportButton.Click += async (_, _) =>
        {
            if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Bring in an X32 scene", AllowMultiple = false, FileTypeFilter = [SceneType] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.InspectX32Scene(path);
        };
        X32ExportButton.Click += async (_, _) =>
        {
            if (DataContext is not NexAudioViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the desk as an X32 scene",
                SuggestedFileName = vm.X32ExportName,
                DefaultExtension = "scn",
                FileTypeChoices = [SceneType],
                ShowOverwritePrompt = true,
            });
            if (file?.TryGetLocalPath() is { } path) vm.ExportX32Scene(path);
        };
    }
}
