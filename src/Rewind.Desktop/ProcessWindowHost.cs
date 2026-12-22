using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Rewind.Desktop;

/// <summary>
/// Shows the window of another program (xemu, Xenia) inside ours, after the same control in XEraBox. A plain
/// Windows child window is made here and the emulator's window is moved into it, without title bar and border.
/// Windows only; elsewhere the emulator keeps its own window.
/// </summary>
public sealed class ProcessWindowHost : NativeControlHost
{
    private IntPtr _host, _game, _originalStyle;
    private int _pid, _waited;
    private DispatcherTimer? _timer;

    private const int IdleMilliseconds = 3000;
    private Point _lastCursor;
    private long _lastMove;
    private bool _idle, _cursorHidden;

    /// <summary>True when the mouse has been still for a while, false when it moves again.</summary>
    public event Action<bool>? IdleChanged;
    /// <summary>The program ended, by itself or because it was asked to.</summary>
    public event Action? Exited;

    /// <summary>Starts looking for the window of this process; it takes a moment to appear.</summary>
    public void Attach(int pid)
    {
        if (!OperatingSystem.IsWindows() || _pid == pid) return;
        _pid = pid;
        _game = IntPtr.Zero;
        _waited = 0;
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Start();
    }

    /// <summary>
    /// Gives the window back to the desktop. Without this, destroying our window would take the emulator's with
    /// it (and unsaved progress), for instance when the view is replaced on the way into Big Picture.
    /// </summary>
    public void Release()
    {
        WakeUp();
        _timer?.Stop();
        if (_game != IntPtr.Zero)
        {
            SetParent(_game, IntPtr.Zero);
            SetWindowLongPtr(_game, -16, _originalStyle);
            MoveWindow(_game, 100, 100, 1280, 720, true);
        }
        _game = IntPtr.Zero;
        _pid = 0;
    }

    /// <summary>Asks the program's window to close, like its X button.</summary>
    public void RequestClose()
    {
        if (_game != IntPtr.Zero) PostMessage(_game, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows()) return base.CreateNativeControlCore(parent);
        // WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN
        _host = CreateWindowEx(0, "STATIC", "", 0x40000000 | 0x10000000 | 0x02000000, 0, 0, 10, 10, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new PlatformHandle(_host, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (!OperatingSystem.IsWindows())
        {
            base.DestroyNativeControlCore(control);
            return;
        }
        Release();
        DestroyWindow(control.Handle);
        _host = IntPtr.Zero;
    }

    private void Tick()
    {
        if (_pid == 0 || _host == IntPtr.Zero) return;

        try
        {
            using var process = Process.GetProcessById(_pid);
            if (process.HasExited) { Ended(); return; }
            if (_game == IntPtr.Zero)
            {
                // Give up after about 25 seconds: the window stays separate then.
                if (++_waited > 400) return;
                process.Refresh();
                if (process.MainWindowHandle == IntPtr.Zero || !IsWindowVisible(process.MainWindowHandle)) return;
                _game = process.MainWindowHandle;
                Adopt();
            }
        }
        catch (ArgumentException) { Ended(); return; }

        if (_game == IntPtr.Zero || !GetClientRect(_host, out var rect)) return;
        MoveWindow(_game, 0, 0, rect.Right, rect.Bottom, true);

        // A click on another program's window does not always give it the keyboard, so it gets it while the
        // pointer is over it.
        if (GetCursorPos(out var cursor) && GetForegroundWindow() is var front && front != IntPtr.Zero
            && GetAncestor(_host, 2) == front && GetFocus() != _game)
        {
            var under = WindowFromPoint(cursor);
            if (under == _game || IsChild(_game, under)) SetFocus(_game);
        }

        WatchMouse();
    }

    private void Adopt()
    {
        _originalStyle = GetWindowLongPtr(_game, -16);
        var style = _originalStyle.ToInt64();
        // caption, size box, minimize, maximize, iconic, popup
        style &= ~(0x00C00000L | 0x00040000L | 0x00020000L | 0x00010000L | 0x20000000L | 0x80000000L);
        style |= 0x40000000L; // WS_CHILD
        SetWindowLongPtr(_game, -16, new IntPtr(style));
        SetParent(_game, _host);
        ShowWindow(_game, 5);
    }

    private void Ended()
    {
        WakeUp();
        _timer?.Stop();
        _game = IntPtr.Zero;
        _pid = 0;
        Exited?.Invoke();
    }

    private void WatchMouse()
    {
        if (!GetCursorPos(out var cursor)) return;
        if (cursor.X != _lastCursor.X || cursor.Y != _lastCursor.Y)
        {
            _lastCursor = cursor;
            _lastMove = Environment.TickCount64;
            if (_idle) WakeUp();
            return;
        }
        if (_idle || Environment.TickCount64 - _lastMove <= IdleMilliseconds) return;
        _idle = true;
        var under = WindowFromPoint(cursor);
        if (!_cursorHidden && (under == _game || IsChild(_game, under)))
        {
            ShowCursor(false); // counted by Windows: every hide is paired with a show
            _cursorHidden = true;
        }
        IdleChanged?.Invoke(true);
    }

    private void WakeUp()
    {
        if (_cursorHidden) { ShowCursor(true); _cursorHidden = false; }
        if (_idle) { _idle = false; IdleChanged?.Invoke(false); }
        _lastMove = Environment.TickCount64;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int ShowCursor(bool show);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
}
