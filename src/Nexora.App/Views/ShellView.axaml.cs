using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexora.App.Services;

namespace Nexora.App.Views;

public partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
        DisplayPrefs.Instance.PropertyChanged += OnDisplayChanged;
        DetachedFromVisualTree += (_, _) => DisplayPrefs.Instance.PropertyChanged -= OnDisplayChanged;
        ShowDisplay();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.EditServiceRequested -= OnEditService;
            _vm = DataContext as ViewModels.ShellViewModel;
            if (_vm is not null) _vm.EditServiceRequested += OnEditService;
        };
    }

    private ViewModels.ShellViewModel? _vm;

    private async void OnEditService()
    {
        ServiceButton.Flyout?.Hide();
        if (TopLevel.GetTopLevel(this) is Window owner) await new ServiceOrderWindow().ShowDialog(owner);
    }

    private void OnDisplayChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowDisplay();

    private void ShowDisplay()
    {
        var d = DisplayPrefs.Instance;
        SizeLabel.Text = d.SizeText;
        SizeValue.Text = d.SizeText;
        DensityCompact.Classes.Set("selected", d.Density == "compact");
        DensityNormal.Classes.Set("selected", d.Density == "normal");
        DensityComfortable.Classes.Set("selected", d.Density == "comfortable");
    }

    private void OnSmaller(object? sender, RoutedEventArgs e) => DisplayPrefs.Instance.Smaller();
    private void OnBigger(object? sender, RoutedEventArgs e) => DisplayPrefs.Instance.Bigger();
    private void OnResetSize(object? sender, RoutedEventArgs e) => DisplayPrefs.Instance.ResetSize();
    private void OnDensity(object? sender, RoutedEventArgs e) { if (sender is Button { Tag: string t }) DisplayPrefs.Instance.Density = t; }
    private async void OnShortcuts(object? sender, RoutedEventArgs e)
    {
        SizeButton.Flyout?.Hide();
        if (TopLevel.GetTopLevel(this) is Window owner) await new ShortcutsWindow().ShowDialog(owner);
    }

    private void OnResetPanels(object? sender, RoutedEventArgs e) => DisplayPrefs.Instance.ResetPanels();
}
