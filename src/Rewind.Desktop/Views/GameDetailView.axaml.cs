using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class GameDetailView : UserControl
{
    public GameDetailView() => InitializeComponent();

    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GameDetailViewModel page) return;
        SettingsLayer.Child = new GameMenuPanel(page.Game, page.CoreKey, null, () => ShowSettings(false));
        ShowSettings(true);
    }

    private void ShowSettings(bool show)
    {
        SettingsLayer.IsVisible = show;
        Page.Effect = show ? new BlurEffect { Radius = 14 } : null;
    }

    // Back goes up through the settings before it leaves the page.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SettingsLayer.IsVisible)
        {
            if (SettingsLayer.Child is not GameMenuPanel menu || !menu.Back()) ShowSettings(false);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
