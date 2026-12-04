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
    private void OnResetPanels(object? sender, RoutedEventArgs e) => DisplayPrefs.Instance.ResetPanels();
}
