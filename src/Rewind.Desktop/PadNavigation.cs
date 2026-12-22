using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop;

/// <summary>
/// What the arrows (and so the D-pad), Escape (the pad's back button) and Page Up / Page Down (the shoulder
/// buttons) do in every screen except the game itself. Shared by Desktop mode and Big Picture, so a controller
/// moves around the same way in both.
/// </summary>
public static class PadNavigation
{
    /// <summary>Returns true when the key was used.</summary>
    public static bool Handle(Control root, MainViewModel vm, KeyEventArgs e)
    {
        // A running game owns the keys; only when it is paused do the menus (the bar) take them.
        if (vm.CurrentPage is PlayerViewModel { IsPaused: false }) return false;

        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            if (KeepsArrow(root, e.Key)) return false;
            MoveFocus(root, e.Key switch
            {
                Key.Up => NavigationDirection.Up,
                Key.Down => NavigationDirection.Down,
                Key.Left => NavigationDirection.Left,
                _ => NavigationDirection.Right,
            });
            return true;
        }

        // Back: out of settings or a game's page, to the library.
        if (e.Key == Key.Escape)
        {
            if (vm.CurrentPage is GameDetailViewModel detail) detail.BackCommand.Execute(null);
            else if (vm.CurrentPage is LibraryViewModel { IsSystemPage: true } system) system.BackCommand.Execute(null);
            else if (vm.CurrentPage is SettingsViewModel or SystemsViewModel) vm.NavigateCommand.Execute(vm.NavItems[0]);
            else return false;
            return true;
        }

        // Shoulder buttons flip between Library, Recent, Favorites and Settings.
        var move = e.Key == Key.PageUp ? -1 : e.Key == Key.PageDown ? 1 : 0;
        if (move == 0 || vm.CurrentPage is PlayerViewModel) return false;
        var current = vm.NavItems.ToList().FindIndex(n => n.IsActive);
        vm.NavigateCommand.Execute(vm.NavItems[(current + move + vm.NavItems.Count) % vm.NavItems.Count]);
        return true;
    }

    /// <summary>
    /// Lists and an open drop-down use the arrows themselves; a slider and a text box use left and right.
    /// Everywhere else the arrows move the focus to the neighbouring control.
    /// </summary>
    private static bool KeepsArrow(Control root, Key key)
    {
        var focused = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement();
        return focused switch
        {
            ListBox or ListBoxItem or ComboBoxItem => true,
            TextBox => key is Key.Left or Key.Right,   // up and down leave a one-line box
            ComboBox combo => combo.IsDropDownOpen,
            Slider => key is Key.Left or Key.Right,
            _ => false,
        };
    }

    /// <summary>Moves the focus to the nearest control in that direction, as seen on the screen.</summary>
    public static void MoveFocus(Control root, NavigationDirection direction)
    {
        var focused = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Control;
        var from = focused is null ? default : Centre(root, focused);
        Control? best = null;
        var bestScore = double.MaxValue;
        foreach (var candidate in root.GetVisualDescendants().OfType<Control>())
        {
            if (candidate == focused || !candidate.Focusable || !candidate.IsEffectivelyVisible || !candidate.IsEffectivelyEnabled) continue;
            if (candidate is ListBox || candidate.Bounds.Width < 2) continue;
            if (focused is null) { best = candidate; break; }

            var to = Centre(root, candidate);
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

    private static Point Centre(Control root, Control c)
        => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), root) ?? default;
}
