using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class BigPictureShell : UserControl
{
    private static readonly string[] MenuItems = { "Settings", "Rescan games", "Desktop mode", "Close menu" };

    public BigPictureShell()
    {
        InitializeComponent();
        MenuList.ItemsSource = MenuItems;

        // Tunnelling: the shelf and the settings lists use Page Up / Page Down to scroll and would swallow them.
        // On the window itself, not on this control: with nothing focused (just after a page change) a key goes
        // to the window and never passes through here.
        AttachedToVisualTree += (_, e) => TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, e) => (e.Root as TopLevel)?.RemoveHandler(KeyDownEvent, OnKey);
        MenuList.Tapped += (_, _) => RunMenuItem();
    }

    private bool IsMenuOpen => MenuLayer.IsVisible;

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.IsPlaying) return;

        if (e.Key == Key.F1) { SetMenu(!IsMenuOpen); e.Handled = true; return; }

        if (IsMenuOpen)
        {
            // The menu owns the pad until it closes.
            if (e.Key == Key.Escape) SetMenu(false);
            else if (e.Key == Key.Enter) RunMenuItem();
            else if (e.Key is Key.Up or Key.Down)
            {
                var step = e.Key == Key.Up ? -1 : 1;
                MenuList.SelectedIndex = Math.Clamp(MenuList.SelectedIndex + step, 0, MenuItems.Length - 1);
            }
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right && !KeepsArrow(e.Key))
        {
            var direction = e.Key switch
            {
                Key.Up => NavigationDirection.Up,
                Key.Down => NavigationDirection.Down,
                Key.Left => NavigationDirection.Left,
                _ => NavigationDirection.Right,
            };
            var shelf = this.GetVisualDescendants().OfType<BigPictureLibraryView>().FirstOrDefault();
            var nothingFocused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null;
            if (shelf is not null && nothingFocused && direction is NavigationDirection.Left or NavigationDirection.Right)
                shelf.Step(direction == NavigationDirection.Left ? -1 : 1);
            else MoveFocus(direction);
            e.Handled = true;
            return;
        }

        // Back: out of settings or a game's page, to the library.
        if (e.Key == Key.Escape)
        {
            if (vm.CurrentPage is GameDetailViewModel detail) detail.BackCommand.Execute(null);
            else if (vm.CurrentPage is SettingsViewModel) vm.NavigateCommand.Execute(vm.NavItems[0]);
            else return;
            e.Handled = true;
            return;
        }

        // Shoulder buttons (and Page Up / Page Down) flip between Library, Recent, Favorites and Settings.
        var move = e.Key == Key.PageUp ? -1 : e.Key == Key.PageDown ? 1 : 0;
        if (move == 0) return;
        var current = vm.NavItems.ToList().FindIndex(n => n.IsActive);
        vm.NavigateCommand.Execute(vm.NavItems[(current + move + vm.NavItems.Count) % vm.NavItems.Count]);
        e.Handled = true;
    }

    /// <summary>
    /// Lists, text boxes and an open drop-down use the arrows themselves; a slider uses left and right.
    /// Everywhere else the arrows (and the D-pad) move the focus to the neighbouring control.
    /// </summary>
    private bool KeepsArrow(Key key)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        return focused switch
        {
            ListBox or ListBoxItem or TextBox or ComboBoxItem => true,
            ComboBox combo => combo.IsDropDownOpen,
            Slider => key is Key.Left or Key.Right,
            _ => false,
        };
    }

    /// <summary>Moves the focus to the nearest control in that direction, as seen on the screen.</summary>
    private void MoveFocus(NavigationDirection direction)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var from = focused is null ? default : Centre(focused);
        Control? best = null;
        var bestScore = double.MaxValue;
        foreach (var candidate in this.GetVisualDescendants().OfType<Control>())
        {
            if (candidate == focused || !candidate.Focusable || !candidate.IsEffectivelyVisible || !candidate.IsEffectivelyEnabled) continue;
            if (candidate is ListBox || candidate.Bounds.Width < 2) continue;
            if (focused is null) { best = candidate; break; }

            var to = Centre(candidate);
            double along, across;
            switch (direction)
            {
                case NavigationDirection.Down: along = to.Y - from.Y; across = to.X - from.X; break;
                case NavigationDirection.Up: along = from.Y - to.Y; across = to.X - from.X; break;
                case NavigationDirection.Right: along = to.X - from.X; across = to.Y - from.Y; break;
                default: along = from.X - to.X; across = to.Y - from.Y; break;
            }
            if (along < 4) continue;                                  // not in that direction
            var score = along + 3 * Math.Abs(across);                 // straight ahead beats diagonal
            if (score < bestScore) { bestScore = score; best = candidate; }
        }
        best?.Focus(NavigationMethod.Directional);
        best?.BringIntoView();
    }

    private Point Centre(Control c)
        => (c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), this)) ?? default;

    private void SetMenu(bool open)
    {
        MenuLayer.IsVisible = open;
        if (open)
        {
            MenuList.SelectedIndex = 0;
            Dispatcher.UIThread.Post(() => MenuList.Focus(), DispatcherPriority.Loaded);
            return;
        }
        // Back to what was underneath: the shelf if there is one.
        Dispatcher.UIThread.Post(() =>
        {
            var shelf = this.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.Name == "Shelf");
            (shelf as Control ?? this).Focus();
        }, DispatcherPriority.Loaded);
    }

    private void RunMenuItem()
    {
        if (DataContext is not MainViewModel vm) return;
        var item = MenuList.SelectedIndex is >= 0 and < 4 ? MenuItems[MenuList.SelectedIndex] : "Close menu";
        SetMenu(false);
        switch (item)
        {
            case "Settings":
                if (vm.NavItems.FirstOrDefault(n => n.Page is SettingsViewModel) is { } settings) vm.NavigateCommand.Execute(settings);
                break;
            case "Rescan games":
                if (vm.NavItems.Select(n => n.Page).OfType<LibraryViewModel>().FirstOrDefault() is { } library) library.Catalog.ScanCommand.Execute(null);
                break;
            case "Desktop mode":
                vm.ToggleBigPicture();
                break;
        }
    }
}
