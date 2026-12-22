using Rewind.Core.Emulation;
using Rewind.Core.Input;
using SDL;
using static SDL.SDL3;

namespace Rewind.Desktop.Platform;

/// <summary>
/// Reads controllers through SDL, which already knows the layout of Xbox, PlayStation, Switch and most
/// other pads. SDL is used from one thread of its own; everyone else reads the latest snapshot.
/// </summary>
public sealed unsafe class SdlGamepads : IGamepads
{
    private const short TriggerPressed = 8000;

    private static readonly (SDL_GamepadButton From, GameButton To)[] Buttons =
    {
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, GameButton.B),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, GameButton.A),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, GameButton.Y),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, GameButton.X),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, GameButton.Select),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, GameButton.Start),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, GameButton.Up),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, GameButton.Down),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, GameButton.Left),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, GameButton.Right),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, GameButton.L),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, GameButton.R),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, GameButton.L3),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, GameButton.R3),
    };

    private readonly object _lock = new();
    private readonly PadState[] _states = new PadState[IGamepads.Ports];
    private string[] _names = Array.Empty<string>();
    private readonly CancellationTokenSource _cancel = new();
    private readonly Thread _thread;

    public SdlGamepads()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Gamepads" };
        _thread.Start();
    }

    private string _style = "";

    public string Style { get { lock (_lock) return _style; } }

    // SDL knows the make of a pad; anything it does not recognise is treated like an Xbox pad.
    private static string StyleOf(string type)
        => type.Contains("PS3") || type.Contains("PS4") || type.Contains("PS5") ? "playstation"
         : type.Contains("NINTENDO") ? "nintendo"
         : "xbox";

    public IReadOnlyList<string> Names { get { lock (_lock) return _names; } }
    public event Action? Changed;
    public PadState Read(int port) { lock (_lock) return _states[port]; }

    private void Run()
    {
        try
        {
            // Rewind gives SDL no window, so SDL must not wait for one to have the focus.
            SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1"u8);
            SDL_SetHint("SDL_JOYSTICK_THREAD"u8, "1"u8);
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD)) return;
        }
        catch (DllNotFoundException) { return; } // the keyboard still works

        // A controller keeps its port until it is unplugged, so player two stays player two.
        var pads = new (SDL_JoystickID Id, nint Handle)[IGamepads.Ports];
        while (!_cancel.IsCancellationRequested)
        {
            SDL_UpdateGamepads();
            var changed = Disconnect(pads) | Connect(pads);
            var states = pads.Select(p => p.Handle == 0 ? default : ReadPad((SDL_Gamepad*)p.Handle)).ToArray();
            lock (_lock)
            {
                states.CopyTo(_states, 0);
                if (changed)
                    _names = pads.Where(p => p.Handle != 0)
                        .Select(p => SDL_GetGamepadName((SDL_Gamepad*)p.Handle) ?? "Controller").ToArray();
                if (changed)
                {
                    var first = pads.FirstOrDefault(p => p.Handle != 0);
                    _style = first.Handle == 0 ? "" : StyleOf(SDL_GetGamepadType((SDL_Gamepad*)first.Handle).ToString());
                }
            }
            if (changed) Changed?.Invoke();
            Thread.Sleep(4);
        }

        foreach (var pad in pads)
            if (pad.Handle != 0) SDL_CloseGamepad((SDL_Gamepad*)pad.Handle);
        SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
    }

    private static bool Disconnect((SDL_JoystickID Id, nint Handle)[] pads)
    {
        var changed = false;
        for (var i = 0; i < pads.Length; i++)
        {
            if (pads[i].Handle == 0 || SDL_GamepadConnected((SDL_Gamepad*)pads[i].Handle)) continue;
            SDL_CloseGamepad((SDL_Gamepad*)pads[i].Handle);
            pads[i] = default;
            changed = true;
        }
        return changed;
    }

    private static bool Connect((SDL_JoystickID Id, nint Handle)[] pads)
    {
        int count;
        var ids = SDL_GetGamepads(&count);
        if (ids == null) return false;
        var changed = false;
        for (var n = 0; n < count; n++)
        {
            var id = ids[n];
            if (pads.Any(p => p.Handle != 0 && p.Id == id)) continue;
            var free = Array.FindIndex(pads, p => p.Handle == 0);
            if (free < 0) break;
            var pad = SDL_OpenGamepad(id);
            if (pad == null) continue;
            pads[free] = (id, (nint)pad);
            changed = true;
        }
        SDL_free(ids);
        return changed;
    }

    private static PadState ReadPad(SDL_Gamepad* pad)
    {
        var buttons = 0;
        foreach (var (from, to) in Buttons)
            if (SDL_GetGamepadButton(pad, from)) buttons |= 1 << (int)to;

        short Axis(SDL_GamepadAxis axis) => SDL_GetGamepadAxis(pad, axis);
        if (Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER) > TriggerPressed) buttons |= 1 << (int)GameButton.L2;
        if (Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER) > TriggerPressed) buttons |= 1 << (int)GameButton.R2;

        return new PadState(buttons,
            Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX), Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY),
            Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX), Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY));
    }

    public void Dispose()
    {
        if (_cancel.IsCancellationRequested) return;
        _cancel.Cancel();
        _thread.Join(500);
    }
}
