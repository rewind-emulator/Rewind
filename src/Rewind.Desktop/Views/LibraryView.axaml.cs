using Rewind.Core.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

/// <summary>Choosing games the way Windows and phones do: hold, Ctrl or Shift click, right click, and keys.</summary>
public partial class LibraryView : UserControl
{
    private readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private IPointer? _pointer;
    private Point _from;
    private GameItem? _pressed, _anchor;

    public LibraryView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            var moved = e.GetPosition(this) - _from;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) > 10) _hold.Stop();
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => _hold.Stop(), RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, _) => _hold.Stop(), RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, Menu);
        AddHandler(KeyDownEvent, Key_Down);
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            if (Model is not { } model || _pressed is not { } game) return;
            _pointer?.Capture(null); // so that letting go is not also a click
            model.Pick(new[] { game });
            _anchor = game;
        };
    }

    private LibraryViewModel? Model => DataContext as LibraryViewModel;

    private static (Button?, GameItem?) Card(object? source)
    {
        var button = (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true);
        return (button, button?.CommandParameter as GameItem);
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        var (_, game) = Card(e.Source);
        if (game is null || Model is not { } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor is not null)
        {
            var (a, b) = (model.Games.IndexOf(_anchor), model.Games.IndexOf(game));
            if (a >= 0 && b >= 0) model.Pick(model.Games.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1));
            e.Handled = true;
            return;
        }
        _anchor = game;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { model.Picking = true; return; } // the click marks it
        if (model.Picking) return;
        (_pressed, _pointer, _from) = (game, e.Pointer, e.GetPosition(this));
        _hold.Start();
    }

    private void Menu(object? sender, ContextRequestedEventArgs e)
    {
        var (button, game) = Card(e.Source);
        if (button is null || game is null || Model is not { } model) return;
        _hold.Stop();
        e.Handled = true;
        model.SelectCommand.Execute(game);

        var menu = new MenuFlyout();
        void Add(string text, Action act)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        if (!game.IsMissing) Add(model.PlayText, () => model.PlayCommand.Execute(null));
        if (model.SelectedSync is { IsAvailable: true, IsIdle: true } sync) Add(sync.ButtonText, () => sync.SyncCommand.Execute(null));
        Add(L.T("Details"), () => model.ShowDetailsCommand.Execute(null));
        Add(game.FavoriteText, () => model.ToggleFavoriteCommand.Execute(null));
        menu.Items.Add(new Separator());
        Add(L.T("Select"), () => { model.Pick(new[] { game }); _anchor = game; });
        Add(L.T("Remove from the list"), () => model.Remove(game));
        menu.ShowAt(button, showAtPointer: true);
    }

    private void Key_Down(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox || Model is not { } model) return;
        if (e.Key == Key.Escape && model.Picking) model.Picking = false;
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control)) model.Pick(model.Games);
        else if (e.Key == Key.Delete && model.Picking) model.ConfirmRemoveCommand.Execute(null);
        // Not choosing yet: Delete marks the selected game, and asks on the next press.
        else if (e.Key == Key.Delete && model.SelectedGame is { } game) model.Pick(new[] { game });
        else return;
        e.Handled = true;
    }
}
