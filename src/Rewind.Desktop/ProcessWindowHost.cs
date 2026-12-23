using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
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
    private IntPtr _host, _game, _originalStyle, _originalExStyle;
    private int _pid, _waited, _ticks;
    private DispatcherTimer? _timer;
    private bool _emulatorFullScreen;

    private const int IdleMilliseconds = 3000;
    private Point _lastCursor;
    private long _lastMove;
    private bool _idle, _cursorHidden;

    /// <summary>True when the mouse has been still for a while, false when it moves again.</summary>
    public event Action<bool>? IdleChanged;
    /// <summary>The program ended, by itself or because it was asked to.</summary>
    public event Action? Exited;
    /// <summary>
    /// The emulator went into (true) or out of its own full screen. It cannot do that as a child of our window,
    /// so ours has to do it for the picture to grow.
    /// </summary>
    public event Action<bool>? FullScreenRequested;

    /// <summary>Starts looking for the window of this process; it takes a moment to appear.</summary>
    public void Attach(int pid)
    {
        if (!OperatingSystem.IsWindows() || _pid == pid) return;
        _pid = pid;
        _game = IntPtr.Zero;
        _waited = 0;
        _emulatorFullScreen = false;
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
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
            SetWindowLongPtr(_game, -20, _originalExStyle);
            SetWindowPos(_game, IntPtr.Zero, 100, 100, 1280, 720, NoZOrder | NoActivate | FrameChanged);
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

        // The program closed its window, or made a new one (a change of video mode): look for it again.
        if (_game != IntPtr.Zero && !IsWindow(_game)) { _game = IntPtr.Zero; _waited = 0; }

        // Asking about the process is not needed every frame, a few times a second is enough.
        if (++_ticks % 8 == 0 && HasExited()) { Ended(); return; }

        if (_game == IntPtr.Zero)
        {
            // Give up after about 25 seconds: the window stays separate then.
            if (++_waited > 1600 || _waited % 6 != 1) return;
            _game = FindGameWindow();
            if (_game == IntPtr.Zero) return;
            _originalStyle = GetWindowLongPtr(_game, -16);
            _originalExStyle = GetWindowLongPtr(_game, -20);
            Embed();
        }
        else
        {
            var framed = GetParent(_game) != _host || NeedsEmbedding(GetWindowLongPtr(_game, -16).ToInt64());
            // Full screen: the emulator sizes its window to the whole monitor. Leaving it: it puts its frame back.
            if (!_emulatorFullScreen && CoversMonitor(_game) && !CoversMonitor(_host))
            {
                _emulatorFullScreen = true;
                FullScreenRequested?.Invoke(true);
            }
            else if (_emulatorFullScreen && framed)
            {
                _emulatorFullScreen = false;
                FullScreenRequested?.Invoke(false);
            }
            // Xenia also gives its window the frame back after starting.
            if (framed) Embed();
        }

        // Our child window follows the layout at once (it can lag behind when made smaller), and the game follows it.
        var scale = (VisualRoot as TopLevel)?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)Math.Round(Bounds.Width * scale));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height * scale));
        if (Bounds.Width > 1 && GetWindowRect(_host, out var hostRect)
            && (hostRect.Right - hostRect.Left != width || hostRect.Bottom - hostRect.Top != height))
            SetWindowPos(_host, IntPtr.Zero, 0, 0, width, height, NoZOrder | NoActivate | NoMove);

        // Only touched when its place or size is wrong: moving it every tick makes it flicker and makes the
        // video output rebuild itself over and over.
        if (GetWindowRect(_host, out var want) && GetWindowRect(_game, out var have)
            && (want.Left != have.Left || want.Top != have.Top || want.Right != have.Right || want.Bottom != have.Bottom))
            SetWindowPos(_game, IntPtr.Zero, 0, 0, want.Right - want.Left, want.Bottom - want.Top, NoZOrder | NoActivate);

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

    private static bool CoversMonitor(IntPtr window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(window, out var r) && GetMonitorInfo(MonitorFromWindow(window, 2), ref info) // 2: nearest
               && r.Right - r.Left >= info.Monitor.Right - info.Monitor.Left
               && r.Bottom - r.Top >= info.Monitor.Bottom - info.Monitor.Top;
    }

    private bool HasExited()
    {
        try
        {
            using var process = Process.GetProcessById(_pid);
            return process.HasExited;
        }
        catch (ArgumentException) { return true; }
    }

    // The biggest visible window of the process that has no owner. Process.MainWindowHandle can name a helper one.
    private IntPtr FindGameWindow()
    {
        var best = IntPtr.Zero;
        long bestArea = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != (uint)_pid || !IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero) return true; // 4: owner
            if (GetWindowRect(window, out var r) && (long)(r.Right - r.Left) * (r.Bottom - r.Top) is var area && area > bestArea)
                (best, bestArea) = (window, area);
            return true;
        }, IntPtr.Zero);
        return best;
    }

    // caption, size box, system menu, popup
    private const long FrameStyle = 0x00C00000L | 0x00040000L | 0x00080000L | 0x80000000L;
    private const long ChildStyle = 0x40000000L;
    private const uint NoMove = 0x0002, NoZOrder = 0x0004, NoActivate = 0x0010, FrameChanged = 0x0020, ShowIt = 0x0040;

    private static bool NeedsEmbedding(long style) => (style & ChildStyle) == 0 || (style & FrameStyle) != 0;

    // Makes the window a bare child of ours: no title bar, border, menu or taskbar button.
    private void Embed()
    {
        SetParent(_game, _host);

        var style = GetWindowLongPtr(_game, -16).ToInt64();
        style &= ~(FrameStyle | 0x00020000L | 0x00010000L | 0x20000000L); // and minimize, maximize, iconic
        style |= ChildStyle | 0x10000000L | 0x04000000L;                  // child, visible, clip siblings
        SetWindowLongPtr(_game, -16, new IntPtr(style));

        // taskbar button, edges, dialog frame, always on top
        var extra = GetWindowLongPtr(_game, -20).ToInt64() & ~(0x00040000L | 0x00000100L | 0x00000200L | 0x00000001L | 0x00020000L | 0x00000008L);
        SetWindowLongPtr(_game, -20, new IntPtr(extra));

        // Without FrameChanged the old frame stays until the window is next changed.
        if (GetWindowRect(_host, out var area))
            SetWindowPos(_game, IntPtr.Zero, 0, 0, area.Right - area.Left, area.Bottom - area.Top, NoZOrder | NoActivate | FrameChanged | ShowIt);
    }

    /// <summary>Where the game is on the screen, in pixels.</summary>
    public bool TryGetScreenRect(out PixelRect rect)
    {
        rect = default;
        if (_game == IntPtr.Zero || !GetWindowRect(_host, out var r)) return false;
        rect = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return true;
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

    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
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
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
}
