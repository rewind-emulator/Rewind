namespace Rewind.Core.Library;

/// <param name="Extensions">Extensions that on their own are enough to name the system.</param>
/// <param name="Folders">Folder names (letters and digits only) that hint at the system when a file cannot tell.</param>
public sealed record GameSystem(string Name, int Generation, string Color, string[] Extensions, string[] Folders);

/// <summary>Every console Rewind can recognise, up to the handhelds of the eighth generation. Recognising is not the same as playing.</summary>
public static class GameSystems
{
    private static GameSystem S(string name, int gen, string color, string extensions, string folders) => new(
        name, gen, color,
        extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries),
        folders.Split(' ', StringSplitOptions.RemoveEmptyEntries).Append(Normalize(name)).Distinct().ToArray());

    public static readonly IReadOnlyList<GameSystem> All = new[]
    {
        // 2nd generation
        S("Atari 2600", 2, "#B5651D", ".a26", "atari2600 2600 vcs"),
        S("Atari 5200", 2, "#A0522D", ".a52", "atari5200 5200"),
        S("Atari 800", 2, "#8C5E3C", ".atr .xfd .atx", "atari800 atari800xl atarixl atari8bit atari400"),
        // 3rd
        S("NES", 3, "#E4572E", ".nes .unf .unif", "famicom nintendonintendoentertainmentsystem fc"),
        S("Famicom Disk System", 3, "#C1440E", ".fds", "fds nintendofamilycomputerdisksystem"),
        S("Master System", 3, "#1D4ED8", ".sms", "sms mastersystem segamastersystemmarkiii"),
        S("SG-1000", 3, "#3B5BDB", ".sg", "segasg1000"),
        S("Atari 7800", 3, "#8D5524", ".a78", "atari7800 7800"),
        // 4th
        S("Atari ST", 4, "#6C757D", ".st .msa .stx", "atarist st ste atariste"),
        S("SNES", 4, "#2E86AB", ".sfc .smc .fig .swc", "superfamicom supernintendo sfc nintendosupernintendoentertainmentsystem"),
        S("Genesis", 4, "#7B2CBF", ".gen .smd", "megadrive md segamegadrivegenesis"),
        S("Sega CD", 4, "#5A189A", "", "megacd segamegacdsegacd"),
        S("32X", 4, "#9D4EDD", ".32x", "sega32x"),
        S("Game Boy", 4, "#76B041", ".gb .sgb", "gb nintendogameboy"),
        S("Game Gear", 4, "#2B8A3E", ".gg", "gg segagamegear"),
        S("Atari Lynx", 4, "#E67700", ".lnx .lyx", "lynx atarilynx"),
        // 5th
        S("PlayStation", 5, "#4C6EF5", "", "ps1 psx psone sonyplaystation"),
        S("Nintendo 64", 5, "#2B9348", ".n64 .z64 .v64", "n64 nintendonintendo64"),
        S("Saturn", 5, "#5F3DC4", "", "segasaturn"),
        S("Atari Jaguar", 5, "#C2255C", ".j64 .jag", "jaguar atarijaguar"),
        S("Virtual Boy", 5, "#E03131", "", "vb nintendovirtualboy"),
        S("Game Boy Color", 5, "#37B24D", ".gbc", "gbc nintendogameboycolor"),
        // 6th
        S("PlayStation 2", 6, "#1C3FAA", "", "ps2 sonyplaystation2"),
        S("Dreamcast", 6, "#E8590C", ".gdi .cdi", "dc segadreamcast"),
        S("GameCube", 6, "#6741D9", ".gcm .gcz", "gc ngc nintendogamecube"),
        S("Xbox", 6, "#2F9E44", "", "microsoftxbox ogxbox"),
        S("Game Boy Advance", 6, "#3A86FF", ".gba", "gba nintendogameboyadvance"),
        // 7th
        S("PlayStation 3", 7, "#212529", "", "ps3 sonyplaystation3"),
        S("Xbox 360", 7, "#66A80F", "", "x360 360 microsoftxbox360"),
        S("Wii", 7, "#22B8CF", ".wbfs", "nintendowii"),
        S("Nintendo DS", 7, "#D6336C", ".nds .dsi", "nds ds nintendonintendods"),
        S("PSP", 7, "#1B998B", "", "sonyplaystationportable playstationportable"),
        // 8th
        S("Nintendo 3DS", 8, "#CE1141", ".3ds .cci .cxi .3dsx", "3ds n3ds nintendon3ds"),
        S("PlayStation Vita", 8, "#0070D1", ".vpk", "vita psvita psv sonyplaystationvita"),
    };

    /// <summary>Consoles whose games are also played by touching the picture.</summary>
    public static bool HasTouchScreen(string system) => system is "Nintendo DS" or "Nintendo 3DS" or "PlayStation Vita";

    public static GameSystem? Find(string name) => All.FirstOrDefault(s => s.Name == name);

    public static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static GameSystem? ByExtension(string extension) => All.FirstOrDefault(s => s.Extensions.Contains(extension));

    public static GameSystem? ByFolderName(string folder)
    {
        var name = Normalize(folder);
        return name.Length == 0 ? null : All.FirstOrDefault(s => s.Folders.Contains(name));
    }
}
