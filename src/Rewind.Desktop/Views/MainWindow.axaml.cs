using Avalonia.Controls;
using Avalonia.Input;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        // Desktop mode: the controller moves around the menus like it does in Big Picture (which handles its own keys).
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_vm is { Settings.BigPictureMode: false } vm && Host.Content is Control shell && PadNavigation.Handle(shell, vm, e))
                e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    public void Show(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        ApplyShell();
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.LayoutName) or nameof(AppSettings.BigPictureMode)) ApplyShell();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // F11 goes in and out of Big Picture.
        if (e.Key != Key.F11 || _vm is null) return;
        // With a game shown inside, F11 only makes it bigger: swapping the shell would pull its window out.
        if (_vm.CurrentPage is Rewind.Core.ViewModels.PlayerViewModel { IsEmbedded: true })
            WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
        else
            _vm.ToggleBigPicture();
        e.Handled = true;
    }

    /// <summary>
    /// Big Picture is a mode, so it comes first; otherwise a layout theme is just a different shell over the
    /// same view-models.
    /// </summary>
    private void ApplyShell()
    {
        if (_vm is null) return;
        var bigPicture = _vm.Settings.BigPictureMode;
        Host.Content = bigPicture ? new BigPictureShell() : _vm.Settings.LayoutName == "Top bar" ? new TopBarShell() : new ClassicShell();
        // Big Picture is for the sofa: the whole screen, nothing else on it.
        WindowState = bigPicture ? WindowState.FullScreen : WindowState.Normal;
    }
}
