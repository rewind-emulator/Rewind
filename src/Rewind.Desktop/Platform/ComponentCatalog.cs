using Microsoft.Win32;
using Rewind.Core.Library;

using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

/// <summary>Which program plays which console. One default per console; the user never has to choose.</summary>
public static class ComponentCatalog
{
    private static LibretroCore Core(string key, string name, string license, string note, params string[] systems)
        => new() { Key = key, Name = name, License = license, Note = note, Systems = systems };

    public static readonly IReadOnlyList<Component> All = new Component[]
    {
        // Nintendo
        Core("fceumm", "FCEUmm", "GPL-2.0", "", "NES", "Famicom Disk System"),
        Core("bsnes", "bsnes", "GPL-3.0", "", "SNES"),
        Core("gambatte", "Gambatte", "GPL-2.0", "", "Game Boy", "Game Boy Color"),
        Core("mgba", "mGBA", "MPL-2.0", "", "Game Boy Advance"),
        Core("melondsds", "melonDS DS", "GPL-3.0", "", "Nintendo DS"),
        Core("mednafen_vb", "Beetle VB", "GPL-2.0", "", "Virtual Boy"),
        Core("mupen64plus_next", "Mupen64Plus-Next", "GPL-2.0", "", "Nintendo 64"),
        Core("dolphin", "Dolphin", "GPL-2.0+", "Also needs Dolphin's Sys folder, which Rewind does not fetch yet.", "GameCube", "Wii"),
        Core("azahar", "Azahar", "GPL-3.0", "Encrypted games have to be decrypted first.", "Nintendo 3DS"),
        // Sony
        Core("pcsx_rearmed", "PCSX ReARMed", "GPL-2.0", "Works without a BIOS; a real PlayStation BIOS makes it more accurate.", "PlayStation"),
        Core("pcsx2", "PCSX2", "GPL-3.0", "Needs a PlayStation 2 BIOS. Heavy: wants a fast computer and a graphics card.", "PlayStation 2"),
        Core("ppsspp", "PPSSPP", "GPL-2.0+", "PPSSPP's fonts and other files are downloaded with the first PSP game.", "PSP"),
        Core("vita3k", "Vita3K", "GPL-2.0+", "Needs Sony's PS Vita firmware (PSP2UPDAT.PUP) in a BIOS folder next to your games.", "PlayStation Vita"),
        // Sega
        Core("gearsystem", "Gearsystem", "GPL-3.0", "", "Master System", "Game Gear", "SG-1000"),
        Core("blastem", "BlastEm", "GPL-3.0", "", "Genesis"),
        Core("mednafen_saturn", "Beetle Saturn", "GPL-2.0", "Needs a Saturn BIOS.", "Saturn"),
        Core("flycast", "Flycast", "GPL-2.0", "", "Dreamcast"),
        // Atari
        Core("atari800", "Atari800", "GPL-2.0+", "", "Atari 800"),
        Core("hatari", "Hatari", "GPL-2.0+", "Needs a TOS image named tos.img in a BIOS folder next to your games.", "Atari ST"),
        Core("stella", "Stella", "GPL-2.0", "", "Atari 2600"),
        Core("a5200", "a5200", "GPL-2.0", "", "Atari 5200"),
        Core("prosystem", "ProSystem", "GPL-2.0", "", "Atari 7800"),
        Core("handy", "Handy", "Zlib", "", "Atari Lynx"),
        Core("virtualjaguar", "Virtual Jaguar", "GPL-3.0", "", "Atari Jaguar"),

        // Xbox and Xbox 360 can run either way, as chosen in Settings > Video: these cores inside Rewind,
        // or the emulators below in a window.
        Core("xemu", "xemu core", "GPL-2.0", "Needs your own MCPX, BIOS and hard disk files.", "Xbox"),
        Core("xenia_edge", "Xenia Edge core", "BSD-3-Clause", "", "Xbox 360"),
        new Emulator
        {
            Key = "xemu", Name = "xemu", License = "GPL-2.0", Systems = new[] { "Xbox" },
            Note = "Needs your own MCPX, BIOS and hard disk files (set them up inside xemu).",
            Repo = "xemu-project/xemu", AssetPattern = @"^xemu-[0-9.]+-windows-x86_64\.zip$",
            Executable = "xemu.exe", PortableMarker = "xemu.toml",
            Arguments = (game, inWindow) => inWindow ? new[] { "-dvd_path", game } : new[] { "-dvd_path", game, "-full-screen" },
            Refuse = game => XboxDisc.CanXemuRead(game) ? null
                : "xemu only reads XISO images. Convert this full disc dump or extracted folder first.",
        },
        new Emulator
        {
            Key = "xenia", Name = "Xenia Canary", License = "BSD-3-Clause", Systems = new[] { "Xbox 360" },
            Repo = "xenia-canary/xenia-canary-releases", AssetPattern = @"^xenia_canary_windows.*\.zip$",
            Executable = "xenia_canary.exe", PortableMarker = "portable.txt",
            Arguments = (game, inWindow) => new[] { game, inWindow ? "--fullscreen=false" : "--fullscreen=true" },
            Prepare = PrepareXenia,
        },
    };

    // The same first-run setup Xenia Manager does (github.com/xenia-manager/xenia-manager).
    private static string[] PrepareXenia(string folder)
    {
        foreach (var name in new[] { "config", "content", "patches" })
            Directory.CreateDirectory(Path.Combine(folder, name));

        if (OperatingSystem.IsWindows())
        {
            // Without this value Xenia opens a warning dialog on its first launch.
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Xenia");
            if (key.GetValue("XEFLAGS") is null) key.SetValue("XEFLAGS", 1L, RegistryValueKind.QWord);
        }

        return XeniaProfile.SignInArguments(folder, XeniaProfile.Ensure(folder));
    }
}
