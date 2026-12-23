using Rewind.Core.Emulation;

namespace Rewind.Mobile.Player;

/// <summary>A round button. X and Y are in dp from the middle of the right-hand group.</summary>
public sealed record PadButton(string Label, GameButton Button, float X = 0, float Y = 0, float Radius = 30, string? Color = null);

/// <summary>A console's controller: what is on it and what its buttons are called.</summary>
/// <param name="Left">The buttons above the d-pad, nearest the edge first.</param>
/// <param name="Right">The buttons above the face buttons, nearest the edge first.</param>
/// <param name="Middle">The small buttons at the bottom.</param>
public sealed record PadDesign(PadButton[] Face, PadButton[] Left, PadButton[] Right, PadButton[] Middle,
    bool Stick = false, bool RightStick = false)
{
    private static readonly PadButton[] None = Array.Empty<PadButton>();

    private static PadButton[] SelectStart => new PadButton[]
        { new("SELECT", GameButton.Select), new("START", GameButton.Start) };

    // Two buttons on a slant, as on NES, Game Boy and their relatives.
    private static PadButton[] Pair(string lower, string upper, string? color = null) => new PadButton[]
    {
        new(lower, GameButton.B, -34, 24, 34, color),
        new(upper, GameButton.A, 42, -14, 34, color),
    };

    // Four in a diamond. libretro names them by position: B bottom, A right, Y left, X top.
    private static PadButton[] Diamond(string top, string right, string bottom, string left, string[] colors) => new PadButton[]
    {
        new(top, GameButton.X, 0, -52, 30, colors[0]),
        new(right, GameButton.A, 52, 0, 30, colors[1]),
        new(bottom, GameButton.B, 0, 52, 30, colors[2]),
        new(left, GameButton.Y, -52, 0, 30, colors[3]),
    };

    private static PadButton[] One(string label, GameButton button) => new PadButton[] { new(label, button) };

    public static PadDesign For(string system) => system switch
    {
        "NES" or "Famicom Disk System" => new(Pair("B", "A", "#C0392B"), None, None, SelectStart),
        "Game Boy" or "Game Boy Color" => new(Pair("B", "A", "#8E2C5C"), None, None, SelectStart),
        "Game Boy Advance" => new(Pair("B", "A", "#5B4B8A"), One("L", GameButton.L), One("R", GameButton.R), SelectStart),

        "SNES" => new(Diamond("X", "A", "B", "Y", new[] { "#2D6CDF", "#C0392B", "#D9A21B", "#2E8B57" }),
            One("L", GameButton.L), One("R", GameButton.R), SelectStart),

        "PlayStation" => new(Diamond("△", "○", "✕", "□", new[] { "#2E8B57", "#C0392B", "#2D6CDF", "#B8569A" }),
            new PadButton[] { new("L1", GameButton.L), new("L2", GameButton.L2) },
            new PadButton[] { new("R1", GameButton.R), new("R2", GameButton.R2) }, SelectStart),

        // Six-button pad: A B C below, X Y Z above.
        "Genesis" => new(new PadButton[]
            {
                new("A", GameButton.Y, -54, 34, 28), new("B", GameButton.B, 2, 16, 28), new("C", GameButton.A, 56, -4, 28),
                new("X", GameButton.L, -62, -22, 20), new("Y", GameButton.X, -14, -40, 20), new("Z", GameButton.R, 36, -58, 20),
            }, None, None, new PadButton[] { new("MODE", GameButton.Select), new("START", GameButton.Start) }),

        "Master System" or "SG-1000" => new(Pair("1", "2"), None, None,
            new PadButton[] { new("PAUSE", GameButton.Start) }),
        "Game Gear" => new(Pair("1", "2"), None, None, new PadButton[] { new("START", GameButton.Start) }),

        // One button on the stick; the two switches are on the console.
        "Atari 2600" => new(new PadButton[] { new("FIRE", GameButton.B, 10, 0, 46, "#C0392B") }, None, None,
            new PadButton[] { new("SELECT", GameButton.Select), new("RESET", GameButton.Start) }),
        "Atari 7800" => new(Pair("1", "2"), None, None, new PadButton[]
            { new("SELECT", GameButton.Select), new("PAUSE", GameButton.Start), new("RESET", GameButton.X) }),
        "Atari Lynx" => new(Pair("B", "A"), One("OPT 1", GameButton.L), One("OPT 2", GameButton.R),
            new PadButton[] { new("PAUSE", GameButton.Start) }),

        // The core puts N64's A and B on the joypad's B and Y; the C buttons are the right stick.
        "Nintendo 64" => new(new PadButton[]
            {
                new("A", GameButton.B, -10, 48, 28, "#2D6CDF"), new("B", GameButton.Y, -58, 8, 28, "#2E8B57"),
                new("C▲", GameButton.RightStickUp, 36, -58, 18, "#D9A21B"), new("C▼", GameButton.RightStickDown, 36, -2, 18, "#D9A21B"),
                new("C◀", GameButton.RightStickLeft, 8, -30, 18, "#D9A21B"), new("C▶", GameButton.RightStickRight, 64, -30, 18, "#D9A21B"),
            }, new PadButton[] { new("L", GameButton.L), new("Z", GameButton.L2) }, One("R", GameButton.R),
            new PadButton[] { new("START", GameButton.Start) }, Stick: true),

        "PlayStation 3" => For("PlayStation 2"),
        "Xbox" or "Xbox 360" => new(Diamond("Y", "B", "A", "X", new[] { "#D9A21B", "#C0392B", "#2E8B57", "#2D6CDF" }),
            new PadButton[] { new("LB", GameButton.L), new("LT", GameButton.L2), new("LS", GameButton.L3) },
            new PadButton[] { new("RB", GameButton.R), new("RT", GameButton.R2), new("RS", GameButton.R3) },
            new PadButton[] { new("BACK", GameButton.Select), new("START", GameButton.Start) }, Stick: true, RightStick: true),
        "PlayStation 2" => new(Diamond("△", "○", "✕", "□", new[] { "#2E8B57", "#C0392B", "#2D6CDF", "#B8569A" }),
            new PadButton[] { new("L1", GameButton.L), new("L2", GameButton.L2), new("L3", GameButton.L3) },
            new PadButton[] { new("R1", GameButton.R), new("R2", GameButton.R2), new("R3", GameButton.R3) },
            SelectStart, Stick: true, RightStick: true),
        "PSP" => new(Diamond("△", "○", "✕", "□", new[] { "#2E8B57", "#C0392B", "#2D6CDF", "#B8569A" }),
            One("L", GameButton.L), One("R", GameButton.R), SelectStart, Stick: true),

        "GameCube" or "Wii" => new(Diamond("X", "A", "B", "Y", new[] { "#666666", "#2E8B57", "#C0392B", "#666666" }),
            One("L", GameButton.L2), new PadButton[] { new("R", GameButton.R2), new("Z", GameButton.R) },
            new PadButton[] { new("START", GameButton.Start) }, Stick: true, RightStick: true),
        "Dreamcast" => new(Diamond("Y", "B", "A", "X", new[] { "#2E8B57", "#2D6CDF", "#C0392B", "#D9A21B" }),
            One("L", GameButton.L2), One("R", GameButton.R2), new PadButton[] { new("START", GameButton.Start) }, Stick: true),
        "Saturn" => new(new PadButton[]
            {
                new("A", GameButton.B, -54, 34, 28), new("B", GameButton.A, 2, 16, 28), new("C", GameButton.R, 56, -4, 28),
                new("X", GameButton.Y, -62, -22, 20), new("Y", GameButton.X, -14, -40, 20), new("Z", GameButton.L, 36, -58, 20),
            }, One("L", GameButton.L2), One("R", GameButton.R2), new PadButton[] { new("START", GameButton.Start) }),

        "Sega CD" => For("Genesis"),

        "Virtual Boy" => new(Pair("B", "A", "#C0392B"), One("L", GameButton.L), One("R", GameButton.R), SelectStart),
        "PC Engine" or "PC Engine CD" => new(Pair("II", "I"), None, None,
            new PadButton[] { new("SELECT", GameButton.Select), new("RUN", GameButton.Start) }),
        "Neo Geo" or "Neo Geo CD" => new(new PadButton[]
            {
                new("A", GameButton.B, -56, 30, 28, "#C0392B"), new("B", GameButton.A, -14, -8, 28, "#D9A21B"),
                new("C", GameButton.Y, 34, -26, 28, "#2E8B57"), new("D", GameButton.X, 60, 26, 28, "#2D6CDF"),
            }, None, None, new PadButton[] { new("SELECT", GameButton.Select), new("START", GameButton.Start) }),
        "Neo Geo Pocket" => new(Pair("A", "B"), None, None, new PadButton[] { new("OPTION", GameButton.Start) }),
        "WonderSwan" => new(Pair("B", "A"), None, None, new PadButton[] { new("START", GameButton.Start) }),
        "Atari 5200" => new(Pair("1", "2"), None, None,
            new PadButton[] { new("PAUSE", GameButton.Select), new("START", GameButton.Start) }, Stick: true),
        "Atari Jaguar" => new(new PadButton[]
            {
                new("C", GameButton.Y, -54, 34, 28), new("B", GameButton.B, 2, 16, 28), new("A", GameButton.A, 56, -4, 28),
            }, None, None, new PadButton[] { new("OPTION", GameButton.Select), new("PAUSE", GameButton.Start) }),
        "Vectrex" => new(new PadButton[]
            {
                new("1", GameButton.A, -60, 20, 25), new("2", GameButton.B, -18, 6, 25),
                new("3", GameButton.X, 24, -8, 25), new("4", GameButton.Y, 62, -22, 25),
            }, None, None, None, Stick: true),
        "CD-i" => new(new PadButton[]
            {
                new("1", GameButton.B, -40, 30, 30), new("2", GameButton.A, 40, 30, 30), new("3", GameButton.X, 0, -30, 30),
            }, None, None, None),
        "Odyssey 2" => new(new PadButton[] { new("FIRE", GameButton.B, 10, 0, 46, "#C0392B") }, None, None, SelectStart),

        _ => new(Pair("B", "A"), None, None, SelectStart),
    };
}
