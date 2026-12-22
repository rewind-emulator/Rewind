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
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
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

        // Shoulder buttons (and Page Up / Page Down) flip between Library, Recent, Favorites and Settings.
        var move = e.Key == Key.PageUp ? -1 : e.Key == Key.PageDown ? 1 : 0;
        if (move == 0) return;
        var current = vm.NavItems.ToList().FindIndex(n => n.IsActive);
        vm.NavigateCommand.Execute(vm.NavItems[(current + move + vm.NavItems.Count) % vm.NavItems.Count]);
        e.Handled = true;
    }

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
