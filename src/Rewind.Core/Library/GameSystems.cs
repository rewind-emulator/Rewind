namespace Rewind.Core.Library;

/// <param name="Extensions">Extensions that on their own are enough to name the system.</param>
/// <param name="Folders">Folder names (letters and digits only) that hint at the system when a file cannot tell.</param>
public sealed record GameSystem(string Name, int Generation, string Color, string[] Extensions, string[] Folders);

/// <summary>Every console Rewind can recognise, up to the seventh generation. Recognising is not the same as playing.</summary>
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
        S("ColecoVision", 2, "#5C677D", "", "coleco colecocolecovision"),
        S("Intellivision", 2, "#7F5539", "", "intv mattelintellivision"),
        S("Odyssey 2", 2, "#6D597A", "", "odyssey videopac magnavoxodyssey2"),
        S("Vectrex", 2, "#343A40", ".vec", "gcevectrex"),
        // 3rd
        S("NES", 3, "#E4572E", ".nes .unf .unif", "famicom nintendonintendoentertainmentsystem fc"),
        S("Famicom Disk System", 3, "#C1440E", ".fds", "fds nintendofamilycomputerdisksystem"),
        S("Master System", 3, "#1D4ED8", ".sms", "sms mastersystem segamastersystemmarkiii"),
        S("SG-1000", 3, "#3B5BDB", ".sg", "segasg1000"),
        S("Atari 7800", 3, "#8D5524", ".a78", "atari7800 7800"),
        // 4th
        S("SNES", 4, "#2E86AB", ".sfc .smc .fig .swc", "superfamicom supernintendo sfc nintendosupernintendoentertainmentsystem"),
        S("Genesis", 4, "#7B2CBF", ".gen .smd", "megadrive md segamegadrivegenesis"),
        S("Sega CD", 4, "#5A189A", "", "megacd segamegacdsegacd"),
        S("32X", 4, "#9D4EDD", ".32x", "sega32x"),
        S("PC Engine", 4, "#D9480F", ".pce .sgx", "turbografx16 tg16 necpcengineturbografx16 supergrafx"),
        S("PC Engine CD", 4, "#C92A2A", "", "turbografxcd tgcd pcecd necpcenginecdturbografxcd"),
        S("Neo Geo", 4, "#C9A227", "", "neogeo snkneogeo"),
        S("Neo Geo CD", 4, "#A68A00", "", "neocd snkneogeocd"),
        S("CD-i", 4, "#495057", "", "cdi philipscdi"),
        S("Game Boy", 4, "#76B041", ".gb .sgb", "gb nintendogameboy"),
        S("Game Gear", 4, "#2B8A3E", ".gg", "gg segagamegear"),
        S("Atari Lynx", 4, "#E67700", ".lnx .lyx", "lynx atarilynx"),
        // 5th
        S("PlayStation", 5, "#4C6EF5", "", "ps1 psx psone sonyplaystation"),
        S("Nintendo 64", 5, "#2B9348", ".n64 .z64 .v64", "n64 nintendonintendo64"),
        S("Saturn", 5, "#5F3DC4", "", "segasaturn"),
        S("3DO", 5, "#AE3EC9", "", "panasonic3do the3docompany3do"),
        S("Atari Jaguar", 5, "#C2255C", ".j64 .jag", "jaguar atarijaguar"),
        S("Virtual Boy", 5, "#E03131", "", "vb nintendovirtualboy"),
        S("Game Boy Color", 5, "#37B24D", ".gbc", "gbc nintendogameboycolor"),
        S("Neo Geo Pocket", 5, "#B08968", ".ngp .ngc", "ngp ngpc neogeopocketcolor snkneogeopocket snkneogeopocketcolor"),
        S("WonderSwan", 5, "#1098AD", ".ws .wsc", "wswan wonderswancolor bandaiwonderswan bandaiwonderswancolor"),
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
        // Arcade boards are not a console generation; their sets are only recognisable by folder.
        S("Arcade", 0, "#F59F00", "", "mame fbneo finalburnneo fba cps1 cps2 cps3"),
    };

    public static GameSystem? Find(string name) => All.FirstOrDefault(s => s.Name == name);

    public static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static GameSystem? ByExtension(string extension) => All.FirstOrDefault(s => s.Extensions.Contains(extension));

    public static GameSystem? ByFolderName(string folder)
    {
        var name = Normalize(folder);
        return name.Length == 0 ? null : All.FirstOrDefault(s => s.Folders.Contains(name));
    }
}
