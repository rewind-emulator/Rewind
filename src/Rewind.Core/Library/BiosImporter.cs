using System.Text.RegularExpressions;
using Rewind.Core.Services;

namespace Rewind.Core.Library;

/// <summary>
/// Cores for PlayStation, Saturn, Dreamcast and others cannot make proper sound or even boot without the
/// console's own BIOS, which Rewind cannot ship. If the user already has the files next to their games,
/// copy the ones the cores know into the system folder, so nothing has to be set up by hand.
/// </summary>
public static class BiosImporter
{
    private static readonly Regex PlayStation = new(@"^scph\d{4,5}\.bin$", RegexOptions.IgnoreCase);

    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "sega_101.bin", "mpr-17933.bin", "bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin", "bios_E.bin", "bios_U.bin", "bios_J.bin",
        "gba_bios.bin", "lynxboot.img", "disksys.rom", "bios.min", "scummvm.zip",
        "dc_boot.bin", "dc_flash.bin",
    };

    private static readonly string[] FolderNames = { "bios", "system", "firmware" };

    /// <summary>Copies what is missing. Returns the names that were added.</summary>
    public static IReadOnlyList<string> Import(IEnumerable<string> libraryFolders, string? systemFolder = null)
    {
        systemFolder ??= SaveStore.SystemFolder;
        var added = new List<string>();
        foreach (var folder in Places(libraryFolders))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*", new EnumerationOptions
                    { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }

            foreach (var file in files)
            {
                var name = Path.GetFileName(file);

                // PlayStation 2: the PCSX2 core reads a folder of BIOS dumps and works out for itself which is which.
                // They are only taken from a folder named PS2, because ".bin" alone could be anything.
                if (IsPlayStation2Bios(file))
                {
                    var bios = Path.Combine(systemFolder, "pcsx2", "bios", name);
                    if (File.Exists(bios)) continue;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(bios)!);
                        File.Copy(file, bios);
                        added.Add(name);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    continue;
                }

                // The Xbox core looks for three files of fixed names; the disk image holds the saves, so it is
                // copied once and never replaced.
                if (XboxName(file) is { } wanted)
                {
                    var xbox = Path.Combine(systemFolder, "xemu", wanted);
                    if (File.Exists(xbox)) continue;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(xbox)!);
                        File.Copy(file, xbox);
                        added.Add(name);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    continue;
                }

                if (!PlayStation.IsMatch(name) && !Known.Contains(name)) continue;

                // Flycast looks for its files in a folder of their own.
                var target = Path.Combine(systemFolder, name.StartsWith("dc_", StringComparison.OrdinalIgnoreCase) ? "dc" : "", name.ToLowerInvariant());
                if (File.Exists(target)) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                    added.Add(name);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return added;
    }

    private static string? XboxName(string file)
    {
        var name = Path.GetFileName(file).ToLowerInvariant();
        if (name.EndsWith(".qcow2")) return "xbox_hdd.qcow2";
        if (!name.EndsWith(".bin")) return null;
        if (name.StartsWith("mcpx")) return "mcpx_1.0.bin";
        return name.StartsWith("complex") ? "Complex_4627v1.03.bin" : null;
    }

    private static readonly HashSet<string> PlayStation2Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".bin", ".rom", ".rom1", ".rom2", ".erom", ".nvm", ".mec" };

    private static bool IsPlayStation2Bios(string file)
        => string.Equals(Path.GetFileName(Path.GetDirectoryName(file)), "PS2", StringComparison.OrdinalIgnoreCase)
           && PlayStation2Extensions.Contains(Path.GetExtension(file));

    // The library folders, and folders named "BIOS" next to them (D:\Games\ROM and D:\Games\BIOS).
    private static IEnumerable<string> Places(IEnumerable<string> libraryFolders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in libraryFolders.Where(Directory.Exists))
        {
            if (seen.Add(library)) yield return library;
            var parent = Path.GetDirectoryName(Path.GetFullPath(library).TrimEnd(Path.DirectorySeparatorChar));
            if (parent is null) continue;
            IEnumerable<string> siblings;
            try { siblings = Directory.GetDirectories(parent).Where(d => FolderNames.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var sibling in siblings)
                if (seen.Add(sibling)) yield return sibling;
        }
    }
}
