using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    private TopLevel? _window;
    private WriteableBitmap? _bitmap;
    private int _framePending;

    public PlayerView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Tunnel so arrows and Enter reach the game before focus navigation or buttons eat them.
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyDownEvent, OnGameKeyDown, RoutingStrategies.Tunnel);
        _window?.AddHandler(KeyUpEvent, OnGameKeyUp, RoutingStrategies.Tunnel);

        _vm = DataContext as PlayerViewModel;
        if (_vm?.Runner is { } runner)
        {
            runner.FrameReady += OnFrame;
            runner.Start();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.RemoveHandler(KeyDownEvent, OnGameKeyDown);
        _window?.RemoveHandler(KeyUpEvent, OnGameKeyUp);
        if (_vm?.Runner is { } runner) runner.FrameReady -= OnFrame;
        _vm?.Dispose(); // also covers a shell swap while playing
        base.OnDetachedFromVisualTree(e);
    }

    private void OnGameKeyDown(object? sender, KeyEventArgs e) => Forward(e, true);
    private void OnGameKeyUp(object? sender, KeyEventArgs e) => Forward(e, false);

    private void Forward(KeyEventArgs e, bool pressed)
    {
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
