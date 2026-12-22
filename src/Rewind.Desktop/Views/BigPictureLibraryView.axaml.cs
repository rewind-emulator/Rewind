using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class BigPictureLibraryView : UserControl
{
    public BigPictureLibraryView()
    {
        InitializeComponent();
        Shelf.SelectionChanged += (_, _) =>
        {
            if (DataContext is LibraryViewModel vm && Shelf.SelectedItem is GameItem game) vm.SelectCommand.Execute(game);
            if (Shelf.SelectedItem is not null) Shelf.ScrollIntoView(Shelf.SelectedItem);
        };
        Shelf.KeyDown += (_, e) =>
        {
            if (DataContext is not LibraryViewModel vm || vm.SelectedGame is null) return;
            switch (e.Key)
            {
                case Key.Enter: vm.PlayCommand.Execute(null); break;
                case Key.F: vm.ToggleFavoriteCommand.Execute(null); break;
                case Key.I: vm.ShowDetailsCommand.Execute(null); break;
                default: return;
            }
            e.Handled = true;
        };
        AttachedToVisualTree += (_, _) =>
        {
            // Start on the shelf, so a pad or the arrow keys work straight away.
            Dispatcher.UIThread.Post(() =>
            {
                if (Shelf.SelectedItem is null && Shelf.ItemCount > 0) Shelf.SelectedIndex = 0;
                Shelf.Focus();
            }, DispatcherPriority.Loaded);
        };
    }
}
