using Avalonia.Controls;

namespace Nexora.App.Views;

/// <summary>The listening panel (Scripture's right panel, or its own window).</summary>
public partial class ListeningPanel : UserControl
{
    public ListeningPanel()
    {
        InitializeComponent();
        PopButton.Click += (_, _) => PopRequested?.Invoke();
    }

    /// <summary>Show the "Listening" heading (in its own window; in the panel the tab already says it).</summary>
    public bool ShowTitle
    {
        get => TitleText.IsVisible;
        set { TitleText.IsVisible = value; TitleIcon.IsVisible = value; }
    }

    /// <summary>The pop-out button: open in its own window, or bring it back.</summary>
    public event Action? PopRequested;
}
