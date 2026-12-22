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
        // Left and right move the selection by exactly one card, and never leave the shelf.
        Shelf.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            var step = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
            if (step != 0 && Shelf.ItemCount > 0)
                Shelf.SelectedIndex = Math.Clamp(Shelf.SelectedIndex + step, 0, Shelf.ItemCount - 1);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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

    /// <summary>The shelf shows the game the library has selected; with none, the first.</summary>
    private void SyncSelection()
    {
        if (Shelf.SelectedItem is not null || Shelf.ItemCount == 0) return;
        var chosen = (DataContext as LibraryViewModel)?.SelectedGame;
        var index = chosen is null ? -1 : Shelf.Items.OfType<GameItem>().ToList().IndexOf(chosen);
        Shelf.SelectedIndex = Math.Max(index, 0);
    }

    /// <summary>
    /// Moves the selection by whole cards, even when the shelf does not have the focus yet. The press is never
    /// spent on only focusing: it moves, and the shelf takes the focus on the way.
    /// </summary>
    public void Step(int step)
    {
        SyncSelection();
        if (step != 0 && Shelf.ItemCount > 0)
            Shelf.SelectedIndex = Math.Clamp(Shelf.SelectedIndex + step, 0, Shelf.ItemCount - 1);
        Shelf.Focus();
    }
}