using Rewind.Core.Services;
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
    private DrawerItem[] _items = Array.Empty<DrawerItem>();

    public BigPictureShell()
    {
        InitializeComponent();
        Burger.Click += (_, _) => SetMenu(true);
        // A click on the dimmed part beside the drawer closes it.
        MenuLayer.PointerPressed += (_, e) => { if (ReferenceEquals(e.Source, MenuLayer)) SetMenu(false); };

        // Tunnelling: the shelf and the settings lists use Page Up / Page Down to scroll and would swallow them.
        // On the window itself, not on this control: with nothing focused (just after a page change) a key goes
        // to the window and never passes through here.
        AttachedToVisualTree += (_, e) => TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, e) => (e.Root as TopLevel)?.RemoveHandler(KeyDownEvent, OnKey);
        MenuList.Tapped += (_, _) => RunMenuItem();

        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        clock.Tick += (_, _) => Clock.Text = DateTime.Now.ToShortTimeString();
        AttachedToVisualTree += (_, _) => { Clock.Text = DateTime.Now.ToShortTimeString(); clock.Start(); };
        DetachedFromVisualTree += (_, _) => clock.Stop();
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
                MenuList.SelectedIndex = Math.Clamp(MenuList.SelectedIndex + step, 0, _items.Length - 1);
            }
            e.Handled = true;
            return;
        }

        // With nothing focused, left and right go straight to the shelf: the press is never spent on only focusing.
        if (e.Key is Key.Left or Key.Right && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null
            && this.GetVisualDescendants().OfType<BigPictureLibraryView>().FirstOrDefault() is { } shelf)
        {
            shelf.Step(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (PadNavigation.Handle(this, vm, e)) e.Handled = true;
    }
    private void SetMenu(bool open)
    {
        if (open) Fill();
        MenuLayer.IsVisible = open;
        Behind.Effect = open ? new Avalonia.Media.BlurEffect { Radius = 16 } : null;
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

    private const string Rescan = "M10,2 a8,8 0 1 0 8,8 h-2.5 a5.5,5.5 0 1 1 -5.5,-5.5 v3 l5,-4.2 -5,-4.2 Z";
    private const string Screen = "M1,2 H19 V14 H1 Z M3,4 V12 H17 V4 Z M6,16 H14 V18 H6 Z";
    private const string Lower = "M3,14 H17 V17 H3 Z";
    private const string Power = "M9,1 H11 V10 H9 Z M5,4 L6.5,6 A5.5,5.5 0 1 0 13.5,6 L15,4 A8,8 0 1 1 5,4 Z";
    private const string Close = "M3,5 L5,3 10,8 15,3 17,5 12,10 17,15 15,17 10,12 5,17 3,15 8,10 Z";

    // The sections first, as in the bar along the top, then what can be done with the app itself.
    private void Fill()
    {
        if (DataContext is not MainViewModel vm) return;
        var window = TopLevel.GetTopLevel(this) as Window;
        _items = vm.NavItems
            .Select(n => new DrawerItem(n.Title, Avalonia.Media.Geometry.Parse(n.Icon.ToString()!), () => vm.NavigateCommand.Execute(n)))
            .Concat(new[]
            {
                new DrawerItem(L.T("Rescan games"), Avalonia.Media.Geometry.Parse(Rescan), () => vm.Catalog.ScanCommand.Execute(null)),
                new DrawerItem(L.T("Desktop mode"), Avalonia.Media.Geometry.Parse(Screen), vm.ToggleBigPicture),
                new DrawerItem(L.T("Minimize"), Avalonia.Media.Geometry.Parse(Lower), () => { if (window is not null) window.WindowState = WindowState.Minimized; }),
                new DrawerItem(L.T("Exit Rewind"), Avalonia.Media.Geometry.Parse(Power), () => window?.Close()),
                new DrawerItem(L.T("Close menu"), Avalonia.Media.Geometry.Parse(Close), () => { }),
            }).ToArray();
        MenuList.ItemsSource = _items;
    }

    private void RunMenuItem()
    {
        if (MenuList.SelectedItem is not DrawerItem item) return;
        SetMenu(false);
        item.Run();
    }
}

/// <summary>A line of Big Picture's menu.</summary>
public sealed record DrawerItem(string Title, Avalonia.Media.Geometry Icon, Action Run);
