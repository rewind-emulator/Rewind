using Rewind.Core.Emulation;

namespace Rewind.Core.Input;

/// <summary>
/// One controller at one moment, already in libretro's layout. That layout goes by position, so A on Xbox,
/// Cross on PlayStation and B on Nintendo (all the bottom button) are the same <see cref="GameButton.B"/>.
/// </summary>
/// <param name="Buttons">One bit per <see cref="GameButton"/> up to R3.</param>
public readonly record struct PadState(int Buttons, short LeftX, short LeftY, short RightX, short RightY)
{
    public bool IsDown(GameButton button) => (Buttons & (1 << (int)button)) != 0;
}

/// <summary>The controllers plugged into this device. Each platform supplies its own.</summary>
public interface IGamepads : IDisposable
{
    public const int Ports = 4;

    /// <summary>Names of the connected controllers, player one first.</summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>
    /// What the first controller looks like: "xbox", "playstation" or "nintendo" (empty when none is plugged in).
    /// Menus use it to show the right button pictures.
    /// </summary>
    string Style => "";

    /// <summary>A controller was plugged in or removed. Raised on a background thread.</summary>
    event Action? Changed;

    /// <summary>Everything released when no controller has this port.</summary>
    PadState Read(int port);
}
