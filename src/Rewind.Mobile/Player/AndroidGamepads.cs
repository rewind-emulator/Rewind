using Android.Views;
using Rewind.Core.Emulation;
using Rewind.Core.Input;

namespace Rewind.Mobile.Player;

/// <summary>Player one: the on-screen controller and a real one, together.</summary>
public sealed class AndroidGamepads : IGamepads
{
    private readonly object _lock = new();
    private PadState _touch;
    private int _keys, _hat, _triggers;
    private short _lx, _ly, _rx, _ry;

    public event Action? Changed { add { } remove { } }
    public string Style => "";

    public IReadOnlyList<string> Names => (InputDevice.GetDeviceIds() ?? Array.Empty<int>())
        .Select(id => InputDevice.GetDevice(id))
        .Where(d => d is not null && !d.IsVirtual && (d.Sources & InputSourceType.Gamepad) == InputSourceType.Gamepad)
        .Select(d => d!.Name ?? "Controller").ToList();

    public PadState Read(int port)
    {
        if (port != 0) return default;
        lock (_lock)
            return new PadState(_touch.Buttons | _keys | _hat | _triggers,
                _touch.LeftX != 0 ? _touch.LeftX : _lx, _touch.LeftY != 0 ? _touch.LeftY : _ly,
                _touch.RightX != 0 ? _touch.RightX : _rx, _touch.RightY != 0 ? _touch.RightY : _ry);
    }

    public void Touch(PadState state) { lock (_lock) _touch = state; }

    public void Release()
    {
        lock (_lock) { _touch = default; _keys = _hat = _triggers = 0; _lx = _ly = _rx = _ry = 0; }
    }

    private static int Bit(GameButton button) => 1 << (int)button;

    /// <returns>False when this is not a controller button.</returns>
    public bool Key(Keycode key, bool pressed)
    {
        GameButton? button = key switch
        {
            // By position: the bottom button is libretro's B.
            Keycode.ButtonA => GameButton.B, Keycode.ButtonB => GameButton.A,
            Keycode.ButtonX => GameButton.Y, Keycode.ButtonY => GameButton.X,
            Keycode.ButtonL1 => GameButton.L, Keycode.ButtonR1 => GameButton.R,
            Keycode.ButtonL2 => GameButton.L2, Keycode.ButtonR2 => GameButton.R2,
            Keycode.ButtonThumbl => GameButton.L3, Keycode.ButtonThumbr => GameButton.R3,
            Keycode.ButtonSelect => GameButton.Select, Keycode.ButtonStart => GameButton.Start,
            Keycode.DpadUp => GameButton.Up, Keycode.DpadDown => GameButton.Down,
            Keycode.DpadLeft => GameButton.Left, Keycode.DpadRight => GameButton.Right,
            _ => null,
        };
        if (button is not { } b) return false;
        lock (_lock) _keys = pressed ? _keys | Bit(b) : _keys & ~Bit(b);
        return true;
    }

    public bool Move(MotionEvent e)
    {
        if ((e.Source & InputSourceType.Joystick) != InputSourceType.Joystick) return false;
        static short Value(float v) => Math.Abs(v) < 0.12f ? (short)0 : (short)(Math.Clamp(v, -1, 1) * short.MaxValue);
        float hatX = e.GetAxisValue(Axis.HatX), hatY = e.GetAxisValue(Axis.HatY);
        var left = Math.Max(e.GetAxisValue(Axis.Ltrigger), e.GetAxisValue(Axis.Brake));
        var right = Math.Max(e.GetAxisValue(Axis.Rtrigger), e.GetAxisValue(Axis.Gas));
        lock (_lock)
        {
            _lx = Value(e.GetAxisValue(Axis.X)); _ly = Value(e.GetAxisValue(Axis.Y));
            _rx = Value(e.GetAxisValue(Axis.Z)); _ry = Value(e.GetAxisValue(Axis.Rz));
            _hat = (hatX < -0.5f ? Bit(GameButton.Left) : 0) | (hatX > 0.5f ? Bit(GameButton.Right) : 0)
                 | (hatY < -0.5f ? Bit(GameButton.Up) : 0) | (hatY > 0.5f ? Bit(GameButton.Down) : 0);
            _triggers = (left > 0.3f ? Bit(GameButton.L2) : 0) | (right > 0.3f ? Bit(GameButton.R2) : 0);
        }
        return true;
    }

    public void Dispose() { }
}
