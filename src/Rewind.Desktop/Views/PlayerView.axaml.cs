using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Rewind.Core.Emulation;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class PlayerView : UserControl
{
    private PlayerViewModel? _vm;
    private ProcessWindowHost? _host;
    private GameBarWindow? _gameBar;
    private TopLevel? _window;
    private WriteableBitmap? _bitmap;
    private int _framePending;

    private bool _mouseAtBottom;

    public PlayerView()
    {
        InitializeComponent();
        _idle.Tick += (_, _) =>
        {
            // Still for a few seconds: the bar and the mouse pointer get out of the picture's way.
            _idle.Stop();
            _mouseAtBottom = false;
            if (_vm is { CanControl: true, IsPaused: false }) Root.Cursor = new Cursor(StandardCursorType.None);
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
        StartRunner();
        UpdateBar();
        AttachEmulator();
        if (_vm?.ShowPauseMenu == true) Dispatcher.UIThread.Post(() => ResumeButton.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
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
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        if (_vm?.Runner is { } runner) runner.FrameReady -= OnFrame;
        // The game is not ended here: switching Big Picture or the layout only replaces the view, and
        // MainViewModel ends the game when the page itself changes.
        base.OnDetachedFromVisualTree(e);
    }

    private WindowState? _stateBeforeFullScreen;

    private void ToggleFullScreen() => SetFullScreen((_window as Window)?.WindowState != WindowState.FullScreen);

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
        if (e.PropertyName == nameof(PlayerViewModel.ShowPauseMenu) && _vm?.ShowPauseMenu == true)
            Dispatcher.UIThread.Post(() => ResumeButton.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }

    // The runner may exist already, or arrive once the saves are synced.
    private void StartRunner()
    {
        if (_vm?.Runner is not { } runner) return;
        runner.FrameReady += OnFrame;
        runner.Start();
        // A paused game sends no frames, so a new view shows the last one.
        if (_vm.LastFrame is { } last) Show(last);
    }

    private void OnGameKeyDown(object? sender, KeyEventArgs e) => Forward(e, true);
    private void OnGameKeyUp(object? sender, KeyEventArgs e) => Forward(e, false);

    private void Forward(KeyEventArgs e, bool pressed)
    {
        // Esc pauses and resumes, and brings the bar up while paused.
        if (e.Key == Key.Escape)
        {
            if (pressed && _vm?.CanControl == true) _vm.TogglePauseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        // The pause menu uses the keys itself.
        if (_vm?.IsPaused == true) return;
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
        if (_bitmap is null || _bitmap.PixelSize != size)
        {
            _bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Screen.Source = _bitmap;
            Message.IsVisible = false;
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
