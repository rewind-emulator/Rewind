using Rewind.Core.Services;

namespace Rewind.Core.Library;

/// <summary>Which consoles' own files Rewind has, after looking through the user's folders.</summary>
public static class BiosStatus
{
    /// <param name="Found">Rewind has the console's files.</param>
    /// <param name="Source">The file in the user's folders it has just seen; null when Rewind only kept a copy from before.</param>
    public sealed record Row(string Console, string Files, bool Found, string? Source);

    public static IReadOnlyList<Row> Read(string? systemFolder = null)
    {
        var system = systemFolder ?? SaveStore.SystemFolder;
        bool Has(string path) => File.Exists(Path.Combine(system, path));
        string[] Matching(string folder, string pattern)
        {
            var at = Path.Combine(system, folder);
            return Directory.Exists(at) ? Directory.GetFiles(at, pattern).Select(f => Path.GetRelativePath(system, f)).ToArray() : Array.Empty<string>();
        }
        Row One(string console, string files, bool found, IEnumerable<string> wanted)
        {
            var source = wanted.Select(w => BiosImporter.Seen.GetValueOrDefault(w)).FirstOrDefault(s => s is not null);
            return new(console, files, found, source);
        }

        var ps1 = Matching("", "scph*.bin");
        var ps2 = Matching(Path.Combine("pcsx2", "bios"), "*.bin");
        var cd = Matching("", "bios_cd_*.bin");
        var xbox = new[] { "mcpx_1.0.bin", "Complex_4627v1.03.bin", "xbox_hdd.qcow2" }.Select(f => Path.Combine("xemu", f)).ToArray();
        var saturn = new[] { "sega_101.bin", "mpr-17933.bin" };
        var dc = Path.Combine("dc", "dc_boot.bin");
        var vita = Path.Combine("vita3k", "firmware.pup");

        return new[]
        {
            One("PlayStation", "scph….bin", ps1.Length > 0, ps1),
            One("PlayStation 2", "*.bin (4 MB)", ps2.Length > 0, ps2),
            One("Xbox", "mcpx, complex, .qcow2", xbox.All(Has), xbox),
            One("Saturn", "sega_101.bin, mpr-17933.bin", saturn.Any(Has), saturn),
            One("Sega CD", "bios_CD_U.bin …", cd.Length > 0, cd),
            One("Dreamcast", "dc_boot.bin", Has(dc), new[] { dc }),
            One("Famicom Disk System", "disksys.rom", Has("disksys.rom"), new[] { "disksys.rom" }),
            One("Atari ST", "tos.img", Has("tos.img"), new[] { "tos.img" }),
            One("PlayStation Vita", "PSP2UPDAT.PUP", Has(vita), new[] { vita }),
        };
    }
}
