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
        // Alt+Enter makes any screen full, a running game included.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || !e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
            ToggleFullScreen();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // The mouse's side button goes back, as the phone's back does.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
            var target = FocusManager?.GetFocusedElement() as InputElement ?? this;
            target.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape, Source = target });
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private WindowState _windowed = WindowState.Normal;

    public void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen) WindowState = _windowed;
        else (_windowed, WindowState) = (WindowState, WindowState.FullScreen);
    }

    // Closing the window in the middle of a game keeps its place first.
    private bool _placeKept;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_placeKept || e.Cancel || _vm?.CurrentPage is not PlayerViewModel { Runner: { } runner }) return;
        e.Cancel = true;
        _placeKept = true;
        await Task.WhenAny(runner.SaveBeforeLeaving(), Task.Delay(15000));
        Close();
    }

    public void Show(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        ApplyShell();
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.LayoutName) or nameof(AppSettings.BigPictureMode) or nameof(AppSettings.Language)
                or nameof(AppSettings.SetupDone)) ApplyShell();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // F11 goes in and out of Big Picture.
        if (e.Key != Key.F11 || _vm is null) return;
        // During a game F11 is full screen: swapping the shell would pull the game's window out.
        if (_vm.CurrentPage is PlayerViewModel) ToggleFullScreen();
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
        FlowDirection = L.RightToLeft ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;
        if (!_vm.Settings.SetupDone)
        {
            Host.Content = new SetupView(_vm);
            return;
        }
        Host.Content = bigPicture ? new BigPictureShell() : _vm.Settings.LayoutName == "Top bar" ? new TopBarShell() : new ClassicShell();
        // Big Picture is for the sofa: the whole screen, nothing else on it.
        WindowState = bigPicture ? WindowState.FullScreen : WindowState.Normal;
    }
}
