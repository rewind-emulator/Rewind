using Rewind.Core.Library;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Rewind.Core.Emulation;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class PlayerView : UserControl
{
    private PlayerViewModel? _vm;
    private ProcessWindowHost? _host;
    private GameBarWindow? _gameBar;
    private TopLevel? _window;
    private WriteableBitmap? _bitmap;
    private double _aspect;
    private int _framePending;

    private bool _mouseAtBottom;
    private GameMenuPanel? _menu;
    private string _scaling = "Fit to window";

    public PlayerView()
    {
        InitializeComponent();
        // Consoles with a touch screen are touched with the mouse.
        Screen.PointerPressed += (_, e) => Touch(e, e.GetCurrentPoint(Screen).Properties.IsLeftButtonPressed);
        Screen.PointerMoved += (_, e) => { if (e.Pointer.Captured == Screen) Touch(e, true); };
        Screen.PointerReleased += (_, e) => Touch(e, false);
        // Held, not clicked. The pointer does not move meanwhile, so the bar must not take itself away.
        RewindButton.AddHandler(PointerPressedEvent, (_, _) => { _idle.Stop(); Rewind(true); }, RoutingStrategies.Tunnel);
        RewindButton.AddHandler(PointerReleasedEvent, (_, _) => { Rewind(false); _idle.Start(); },
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        RewindButton.PointerCaptureLost += (_, _) => Rewind(false);
        _idle.Tick += (_, _) =>
        {
            // Still for a few seconds: the bar and the mouse pointer get out of the picture's way.
            _idle.Stop();
            _mouseAtBottom = false;
            if (_vm is { CanControl: true, IsPaused: false } && !HasTouchScreen) Root.Cursor = new Cursor(StandardCursorType.None);
            UpdateBar();
        };
        // Also hear moves over the bar's own buttons, which may mark the event as handled.
        Root.AddHandler(PointerMovedEvent, (_, e) =>
        {
            _mouseAtBottom = true; // any movement brings the bar up
            Root.Cursor = Cursor.Default;
            _idle.Stop();
            _idle.Start();
            UpdateBar();
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        Root.PointerExited += (_, _) =>
        {
            _idle.Stop();
            _mouseAtBottom = false;
            Root.Cursor = Cursor.Default;
            UpdateBar();
        };
    }

    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(5) };

    // Out of the way while playing; always there when no game is running, so the user can get back.
    private void UpdateBar() => Bar.IsVisible = _mouseAtBottom || _vm?.Runner is null || _vm.Conflict is not null;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Tunnel so arrows and Enter reach the game before focus navigation or buttons eat them.
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyDownEvent, OnGameKeyDown, RoutingStrategies.Tunnel);
        _window?.AddHandler(KeyUpEvent, OnGameKeyUp, RoutingStrategies.Tunnel);

        _vm = DataContext as PlayerViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
        Root.SizeChanged += OnRootSizeChanged;
        StartRunner();
        UpdateBar();
        AttachEmulator();
        if (_vm?.ShowPauseMenu == true) ShowMenu();
        Soften();
        Root.DoubleTapped += OnScreenDoubleTapped;
        if (_window is not null) _window.PropertyChanged += OnWindowChanged;
        NameFullScreenButton();
    }

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty) NameFullScreenButton();
    }

    private void NameFullScreenButton() => FullScreenButton.Content =
        (_window as Window)?.WindowState == WindowState.FullScreen ? L.T("🗗 Exit full screen") : L.T("⛶ Full screen");

    private bool HasTouchScreen => _vm is { } vm && GameSystems.HasTouchScreen(vm.SystemName);

    private void Touch(PointerEventArgs e, bool down)
    {
        if (!HasTouchScreen || _vm!.IsPaused || _vm.Runner is not { } runner || Screen.Bounds.Width <= 0) return;
        var at = e.GetPosition(Screen);
        static short Across(double part) => (short)((Math.Clamp(part, 0, 1) * 2 - 1) * short.MaxValue);
        runner.SetPointer(Across(at.X / Screen.Bounds.Width), Across(at.Y / Screen.Bounds.Height), down);
    }

    // On the picture only: a double click on the bar or the menu is theirs.
    private void OnScreenDoubleTapped(object? sender, TappedEventArgs e)
    {
        // On a touch screen a double tap is the game's own.
        if (!ReferenceEquals(e.Source, Screen) && !ReferenceEquals(e.Source, Root) || HasTouchScreen && ReferenceEquals(e.Source, Screen)) return;
        ToggleFullScreen();
        e.Handled = true;
    }

    // Made each time the game is paused, so that it starts from its first page with the game as it now is.
    private void ShowMenu()
    {
        if (_vm is null) return;
        _menu = new GameMenuPanel(_vm.Game, _vm.CoreKey, _vm);
        _menu.PictureChanged += ApplyPicture;
        MenuHost.Child = _menu;
    }

    // The paused picture goes soft behind the menu.
    private void Soften() => Screen.Effect = _vm?.ShowPauseMenu == true ? new BlurEffect { Radius = 18 } : null;

    private void OnRootSizeChanged(object? sender, SizeChangedEventArgs e) => Fit();

    // The game's own choice, or else the app's.
    private void ApplyPicture()
    {
        if (_vm is null) return;
        var own = OptionStore.Merged(_vm.CoreKey, _vm.Game.Id);
        _scaling = own.GetValueOrDefault(OptionStore.Scaling, _vm.Settings.Scaling);
        var smooth = own.GetValueOrDefault(OptionStore.Filter, _vm.Settings.Filter) == "Smooth";
        RenderOptions.SetBitmapInterpolationMode(Screen, smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
        Fit();
    }

    // The picture is given its size outright: its shape is the core's, whatever the shape of its pixels.
    private void Fit()
    {
        Screen.Stretch = Stretch.Fill;
        if (_scaling == "Stretch" || _bitmap is null || Root.Bounds.Width <= 0)
        {
            Screen.Width = Screen.Height = double.NaN;
            return;
        }
        double height = _bitmap.PixelSize.Height, width = _aspect > 0 ? height * _aspect : _bitmap.PixelSize.Width;
        var room = Math.Min(Root.Bounds.Width / width, Root.Bounds.Height / height);
        var times = _scaling == "Original size" ? 1 : _scaling == "Integer scale" ? Math.Max(1, Math.Floor(room)) : room;
        (Screen.Width, Screen.Height) = (width * times, height * times);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // Leaving the game closes the emulator; only swapping the shell gives its window back for a moment.
        if (_vm?.IsClosed == true) _host?.RequestClose();
        if (_window is Window window) window.Closing -= OnWindowClosing;
        if (_vm?.IsClosed == true) SetFullScreen(false);
        _gameBar?.End();
        _gameBar = null;
        _host?.Release();
        _window?.RemoveHandler(KeyDownEvent, OnGameKeyDown);
        _window?.RemoveHandler(KeyUpEvent, OnGameKeyUp);
        _idle.Stop();
        Root.SizeChanged -= OnRootSizeChanged;
        Root.DoubleTapped -= OnScreenDoubleTapped;
        if (_window is not null) _window.PropertyChanged -= OnWindowChanged;
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        if (_vm?.Runner is { } runner) runner.FrameReady -= OnFrame;
        // The game is not ended here: switching Big Picture or the layout only replaces the view, and
        // MainViewModel ends the game when the page itself changes.
        base.OnDetachedFromVisualTree(e);
    }

    private WindowState? _stateBeforeFullScreen;

    private void OnFullScreen(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    public void ToggleFullScreen() => SetFullScreen((_window as Window)?.WindowState != WindowState.FullScreen);

    private void SetFullScreen(bool full)
    {
        if (_window is not Window window) return;
        if (full && window.WindowState != WindowState.FullScreen)
        {
            _stateBeforeFullScreen = window.WindowState;
            window.WindowState = WindowState.FullScreen;
        }
        else if (!full && _stateBeforeFullScreen is { } before)
        {
            window.WindowState = before;
            _stateBeforeFullScreen = null;
        }
    }

    // Closing Rewind closes the game too. Without this the emulator goes on running with no window to reach it by.
    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        _host?.RequestClose();
        _host?.Release();
    }

    private void AttachEmulator()
    {
        // After the layout pass, so the window it goes into exists.
        if (_vm?.EmbeddedProcessId is not { } pid) return;
        // Made only when needed: a game of our own has no use for a second window.
        if (_host is null)
        {
            _host = new ProcessWindowHost();
            _host.IdleChanged += idle => { if (_gameBar is not null) _gameBar.Wanted = !idle; };
            _host.Exited += () => _vm?.BackCommand.Execute(null);
            _host.FullScreenRequested += SetFullScreen;
            HostSlot.Child = _host;
            if (TopLevel.GetTopLevel(this) is Window window) window.Closing += OnWindowClosing;
        }
        var host = _host;
        if (_gameBar is null && TopLevel.GetTopLevel(this) is Window owner)
            _gameBar = new GameBarWindow(owner, host, _vm.Title, ToggleFullScreen, host.RequestClose);
        Dispatcher.UIThread.Post(() => host.Attach(pid), DispatcherPriority.Loaded);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.EmbeddedProcessId)) AttachEmulator();
        if (e.PropertyName == nameof(PlayerViewModel.Runner)) StartRunner();
        if (e.PropertyName is nameof(PlayerViewModel.Runner) or nameof(PlayerViewModel.Conflict) or nameof(PlayerViewModel.IsPaused)) UpdateBar();
        // Paused: start on "Resume" so the D-pad is not spent only on focusing.
        if (e.PropertyName == nameof(PlayerViewModel.ShowPauseMenu))
        {
            Soften();
            if (_vm?.ShowPauseMenu == true) ShowMenu();
        }
    }

    // The runner may exist already, or arrive once the saves are synced.
    private void StartRunner()
    {
        if (_vm?.Runner is not { } runner) return;
        runner.FrameReady += OnFrame;
        // As on the phone: a game is taken up where it was left, and remembers where that is on the way out.
        (runner.SaveOnExit, runner.ResumeOnStart) = (_vm!.Settings.SaveOnExit, _vm.Settings.SaveOnExit && !_vm.FromStart);
        ApplyPicture();
        runner.Start();
        // A paused game sends no frames, so a new view shows the last one.
        if (_vm.LastFrame is { } last) Show(last);
    }

    private void Rewind(bool held)
    {
        if (_vm is { IsPaused: false, Runner: { } runner }) runner.Rewinding = held;
    }

    private void OnGameKeyDown(object? sender, KeyEventArgs e) => Forward(e, true);
    private void OnGameKeyUp(object? sender, KeyEventArgs e) => Forward(e, false);

    private void Forward(KeyEventArgs e, bool pressed)
    {
        // Nothing is to be done while the place is being saved.
        if (_vm?.IsSaving == true) { e.Handled = true; return; }
        // Esc pauses and resumes, and brings the bar up while paused.
        if (e.Key == Key.Escape)
        {
            // Inside the menu it goes one page back first.
            if (pressed && _vm?.CanControl == true && !(_vm.IsPaused && _menu?.Back() == true)) _vm.TogglePauseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        // The pause menu uses the keys itself.
        if (_vm?.IsPaused == true) return;
        if (e.Key == Key.Back && _vm?.CanRewind == true)
        {
            Rewind(pressed);
            e.Handled = true;
            return;
        }
        var name = e.Key switch
        {
            Key.Enter => "Enter",
            Key.RightShift => "Right Shift",
            _ => e.Key.ToString(),
        };
        if (_vm?.HandleKey(name, pressed) == true) e.Handled = true;
    }

    // Called on the emulation thread. If the UI is still busy with the last frame, drop this one.
    private void OnFrame(PixelFrame frame)
    {
        if (_vm is { } vm) vm.LastFrame = frame;
        if (Interlocked.Exchange(ref _framePending, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Show(frame);
            Interlocked.Exchange(ref _framePending, 0);
        }, DispatcherPriority.Render);
    }

    private void Show(PixelFrame frame)
    {
        var size = new PixelSize(frame.Width, frame.Height);
        if (_bitmap is null || _bitmap.PixelSize != size || Math.Abs(_aspect - frame.Aspect) > 0.001)
        {
            if (_bitmap is null || _bitmap.PixelSize != size)
                _bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            _aspect = frame.Aspect;
            Screen.Source = _bitmap;
            Message.IsVisible = false;
            Fit();
        }

        using (var locked = _bitmap.Lock())
        {
            var row = frame.Width * 4;
            for (var y = 0; y < frame.Height; y++)
                Marshal.Copy(frame.Bgra, y * row, locked.Address + y * locked.RowBytes, row);
        }
        Screen.InvalidateVisual();
    }
}
