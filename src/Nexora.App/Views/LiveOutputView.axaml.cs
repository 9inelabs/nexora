using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Nexora.App.Services;
using Nexora.App.ViewModels;

namespace Nexora.App.Views;

public partial class LiveOutputView : UserControl
{
    public LiveOutputView()
    {
        InitializeComponent();
        AddMediaButton.Click += async (_, _) =>
        {
            if (DataContext is not LiveOutputViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add videos or pictures",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Videos and pictures") { Patterns = MediaLibrary.Extensions.Select(e => "*" + e).ToList() },
                    FilePickerFileTypes.All,
                ],
            });
            var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            await vm.AddMediaAsync(paths);
        };
        AddBreakerButton.Click += async (_, _) =>
        {
            if (DataContext is not LiveOutputViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add breaker videos",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Videos") { Patterns = Nexora.Server.LiveServer.MediaVideo.Where(e => e != ".gif").Select(e => "*" + e).ToList() },
                    FilePickerFileTypes.All,
                ],
            });
            var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            await vm.AddBreakersAsync(paths);
        };
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.EditMacroRequested -= OnEditMacro;
                _vm.EditLayoutRequested -= OnEditLayout;
            }
            _vm = DataContext as LiveOutputViewModel;
            if (_vm is not null)
            {
                _vm.EditMacroRequested += OnEditMacro;
                _vm.EditLayoutRequested += OnEditLayout;
            }
        };
    }

    private LiveOutputViewModel? _vm;

    private async void OnEditLayout(Nexora.Core.Model.LayoutInfo? layout)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        await new LayoutEditorWindow(layout).ShowDialog(owner);
    }

    private async void OnEditMacro(Nexora.Core.Model.Macro macro)
    {
        if (_vm is not { } vm || TopLevel.GetTopLevel(this) is not Window owner) return;
        var editor = new MacroEditorWindow(macro);
        await editor.ShowDialog(owner);
        if (editor.Deleted) await vm.SaveMacroAsync(null, macro.Id);
        else if (editor.Result is { } m) await vm.SaveMacroAsync(m, null);
    }
}
