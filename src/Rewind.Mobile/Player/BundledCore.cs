using Rewind.Core.Updates;

namespace Rewind.Mobile.Player;

/// <summary>A libretro core that came inside the app. It is updated when the app is.</summary>
public sealed class BundledCore : CoreComponent
{
    // Cores whose licence forbids selling (Snes9x, Genesis Plus GX, PicoDrive, FBNeo, Opera) are left out.
    // tools\fetch_android_cores.ps1 downloads these; keep the two lists alike.
    private static readonly (string Key, string Name, string License, string[] Systems)[] Known =
    {
        // Nintendo
        ("fceumm", "FCEUmm", "GPL-2.0", new[] { "NES", "Famicom Disk System" }),
        ("bsnes", "bsnes", "GPL-3.0", new[] { "SNES" }),
        ("gambatte", "Gambatte", "GPL-2.0", new[] { "Game Boy", "Game Boy Color" }),
        ("mgba", "mGBA", "MPL-2.0", new[] { "Game Boy Advance" }),
        ("melondsds", "melonDS DS", "GPL-3.0", new[] { "Nintendo DS" }),
        ("mednafen_vb", "Beetle VB", "GPL-2.0", new[] { "Virtual Boy" }),
        ("mupen64plus_next_gles3", "Mupen64Plus-Next", "GPL-2.0", new[] { "Nintendo 64" }),
        ("dolphin", "Dolphin", "GPL-2.0+", new[] { "GameCube", "Wii" }),
        // Xbox needs OpenGL 4 or Vulkan and Xbox 360 needs Vulkan, which the engine does not offer on phones yet.
        ("xemu", "xemu", "GPL-2.0", new[] { "Xbox" }),
        ("xenia_edge", "Xenia Edge", "BSD-3-Clause", new[] { "Xbox 360" }),
        // Sony
        ("rpcs3", "RPCS3", "GPL-2.0", new[] { "PlayStation 3" }),
        ("pcsx_rearmed", "PCSX ReARMed", "GPL-2.0", new[] { "PlayStation" }),
        ("armsx2", "ARMSX2", "GPL-3.0", new[] { "PlayStation 2" }),
        ("ppsspp", "PPSSPP", "GPL-2.0+", new[] { "PSP" }),
        // Sega
        ("gearsystem", "Gearsystem", "GPL-3.0", new[] { "Master System", "Game Gear", "SG-1000" }),
        ("blastem", "BlastEm", "GPL-3.0", new[] { "Genesis" }),
        ("clownmdemu", "ClownMDEmu", "AGPL-3.0", new[] { "Sega CD" }),
        ("yabasanshiro", "YabaSanshiro", "GPL-2.0", new[] { "Saturn" }),
        ("flycast", "Flycast", "GPL-2.0", new[] { "Dreamcast" }),
        // Atari
        ("stella", "Stella", "GPL-2.0", new[] { "Atari 2600" }),
        ("a5200", "a5200", "GPL-2.0", new[] { "Atari 5200" }),
        ("prosystem", "ProSystem", "GPL-2.0", new[] { "Atari 7800" }),
        ("handy", "Handy", "Zlib", new[] { "Atari Lynx" }),
        ("virtualjaguar", "Virtual Jaguar", "GPL-3.0", new[] { "Atari Jaguar" }),
        // Others
        ("mednafen_pce", "Beetle PCE", "GPL-2.0", new[] { "PC Engine", "PC Engine CD" }),
        ("geolith", "Geolith", "BSD-3-Clause", new[] { "Neo Geo" }),
        ("neocd", "NeoCD", "LGPL-3.0", new[] { "Neo Geo CD" }),
        ("mednafen_ngp", "Beetle NeoPop", "GPL-2.0", new[] { "Neo Geo Pocket" }),
        ("mednafen_wswan", "Beetle Cygne", "GPL-2.0", new[] { "WonderSwan" }),
        ("gearcoleco", "Gearcoleco", "GPL-3.0", new[] { "ColecoVision" }),
        ("freeintv", "FreeIntv", "GPL-3.0", new[] { "Intellivision" }),
        ("o2em", "O2EM", "Artistic", new[] { "Odyssey 2" }),
        ("vecx", "vecx", "GPL-3.0", new[] { "Vectrex" }),
        ("same_cdi", "SAME CDi", "GPL-2.0", new[] { "CD-i" }),
    };

    private BundledCore() { }

    private string FilePath => Path.Combine(
        Android.App.Application.Context.ApplicationInfo!.NativeLibraryDir!, $"lib{Key}_libretro_android.so");

    public static IReadOnlyList<Component> Present() => Known
        .Select(k => new BundledCore { Key = k.Key, Name = k.Name, License = k.License, Systems = k.Systems })
        .Where(c => File.Exists(c.FilePath)).ToArray();

    public override string? LibraryPath => FilePath;
    public override InstalledVersion? Installed => new("bundled", "Included with Rewind");

    public override Task<RemoteVersion> LatestAsync(Rewind.Core.Updates.Downloads downloads, CancellationToken cancel = default)
        => Task.FromResult(new RemoteVersion("bundled", "Included with Rewind", "", null));

    public override Task InstallAsync(Rewind.Core.Updates.Downloads downloads, RemoteVersion version,
        IProgress<double>? progress = null, CancellationToken cancel = default) => Task.CompletedTask;
}
