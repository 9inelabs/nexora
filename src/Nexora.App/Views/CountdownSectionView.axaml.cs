using Avalonia.Controls;

namespace Nexora.App.Views;

public partial class CountdownSectionView : UserControl
{
    public CountdownSectionView()
    {
        InitializeComponent();
        StageEditorButton.Click += async (_, _) =>
        {
            var editor = new StageEditorWindow();
            if (TopLevel.GetTopLevel(this) is Window owner) await editor.ShowDialog(owner);
            else editor.Show();
        };
    }
}
