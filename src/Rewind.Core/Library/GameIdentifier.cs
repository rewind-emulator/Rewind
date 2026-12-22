using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Rewind.Core.Library;

/// <param name="Title">A title read from inside the game, when the format has a reliable one.</param>
/// <param name="TitleId">Xbox and Xbox 360: the 8 hex digits stored in the game, which pictures are looked up by.</param>
public sealed record Identification(string System, string? Title = null, string? TitleId = null);

/// <summary>
/// Says which console a file belongs to. The content wins; the extension decides when it is unique;
/// the folder name is the last resort.
/// </summary>
public static class GameIdentifier
{
    private static readonly string[] DiscExtensions = { ".iso", ".xiso", ".img", ".mdf", ".cso", ".bin" };
    private static readonly string[] OtherExtensions =
        { ".cue", ".ccd", ".chd", ".m3u", ".rvz", ".wia", ".ciso", ".wad", ".zip", ".7z", ".pbp", ".xex", ".xbe", ".md", ".col", ".int", ".o2", ".vb" };

    public static bool MightBeGame(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension.Length == 0 // Xbox 360 packages have no extension
            || GameSystems.ByExtension(extension) is not null
            || DiscExtensions.Contains(extension) || OtherExtensions.Contains(extension);
    }

    /// <param name="root">The library folder being scanned; folder hints stop there.</param>
    public static Identification? Identify(string path, string root)
    {
        var name = Path.GetFileName(path);
        if (name.Contains("[BIOS]", StringComparison.OrdinalIgnoreCase)) return null;

        var extension = Path.GetExtension(path).ToLowerInvariant();
        var hint = FolderHint(path, root);

        switch (extension)
        {
            case "": return X360Package(path);
            case ".cue": return Cue(path, hint);
            case ".ccd": return Disc(Path.ChangeExtension(path, ".img"), 0, hint);
            case ".m3u": return Playlist(path, root);
            case ".chd": return Chd(path, hint);
            case ".rvz" or ".wia": return Rvz(path);
            case ".wad": return Head(path, 8) is { } w && w[3] == 0x20 && w[4] == 'I' && w[5] == 's' ? new("Wii") : null;
            case ".zip": return Zip(path, hint);
            case ".7z": return hint is "Arcade" or "Neo Geo" ? new(hint) : null;
            case ".pbp": return new(hint == "PlayStation" ? "PlayStation" : "PSP");
            case ".xex": return new("Xbox 360", null, XboxDisc.XexTitleId(ReadAt(path, 0, 0x4000)));
            case ".xbe": return XboxDisc.XbeIdentity(at => ReadAt(path, at, 0x200));
            case ".ciso": return hint is "Wii" or "GameCube" or "PSP" or "PlayStation 2" ? new(hint) : new("GameCube");
            // These extensions are also used by documents and source code, so ask for proof.
            case ".md": return SegaCartridge(path) ?? (hint == "Genesis" ? new("Genesis") : null);
            case ".col": return hint == "ColecoVision" || Head(path, 2) is [0xAA, 0x55] or [0x55, 0xAA] ? new("ColecoVision") : null;
            case ".int": return hint == "Intellivision" ? new(hint) : null;
            case ".o2": return hint == "Odyssey 2" ? new(hint) : null;
            case ".vb": return hint == "Virtual Boy" ? new(hint) : null;
            // ".ngc" is Neo Geo Pocket, but some people use it for GameCube.
            case ".ngc" when new FileInfo(path).Length > 16 * 1024 * 1024: return new("GameCube");
        }

        if (GameSystems.ByExtension(extension) is { } byExtension) return new(byExtension.Name);
        if (!DiscExtensions.Contains(extension)) return null;

        if (extension == ".bin")
        {
            if (name.Contains("bios", StringComparison.OrdinalIgnoreCase)) return null;
            if (new FileInfo(path).Length <= 16 * 1024 * 1024) // a cartridge, or a very small disc
                return SegaCartridge(path) ?? (hint is null ? null : new(hint));
        }

        return Disc(path, 0, hint);
    }

    private static string? FolderHint(string path, string root)
    {
        var stop = Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        for (var folder = Path.GetDirectoryName(Path.GetFullPath(path));
             folder is not null && !string.Equals(folder, stop, StringComparison.OrdinalIgnoreCase);
             folder = Path.GetDirectoryName(folder))
        {
            if (GameSystems.ByFolderName(Path.GetFileName(folder)) is { } system) return system.Name;
        }
        return null;
    }

    // ---- Disc images --------------------------------------------------------

    private static Identification? Disc(string path, long firstSector, string? hint)
    {
        if (!File.Exists(path)) return null;
        using var disc = new DiscImage(path, firstSector);

        if (XboxDisc.Identify(disc) is { } xbox) return xbox;

        // Nintendo discs carry a magic number in their header.
        var header = disc.ReadAt(0, 0x220);
        var skip = header.AsSpan(0, 4).SequenceEqual("WBFS"u8) ? 0x200 : 0;
        if (BigEndian(header, skip + 0x18) == 0x5D1C9EA3) return new("Wii");
        if (BigEndian(header, 0x1C) == 0xC2339F3D) return new("GameCube");

        var boot = disc.Sector(0);
        var start = Encoding.ASCII.GetString(boot, 0, 32);
        if (start.StartsWith("SEGA SEGAKATANA", StringComparison.Ordinal)) return new("Dreamcast");
        if (start.StartsWith("SEGA SEGASATURN", StringComparison.Ordinal)) return new("Saturn");
        if (start.StartsWith("SEGADISCSYSTEM", StringComparison.Ordinal) || start.StartsWith("SEGABOOTDISC", StringComparison.Ordinal)) return new("Sega CD");
        if (boot is [1, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 1, ..]) return new("3DO");

        for (var i = 0; i < 4; i++)
            if (disc.Sector(i).AsSpan().IndexOf("PC Engine CD-ROM SYSTEM"u8) >= 0) return new("PC Engine CD");

        if (disc.IsIso9660)
        {
            if (disc.ReadFile("PS3_GAME") is not null || disc.ReadFile("PS3_DISC.SFB") is not null)
                return new("PlayStation 3", SfoTitle(disc.ReadFile("PS3_GAME/PARAM.SFO")));
            if (disc.ReadFile("PSP_GAME") is not null)
                return new("PSP", SfoTitle(disc.ReadFile("PSP_GAME/PARAM.SFO")));
            if (disc.ReadFile("SYSTEM.CNF") is { } config)
                return new(Encoding.ASCII.GetString(config).Contains("BOOT2", StringComparison.Ordinal) ? "PlayStation 2" : "PlayStation");
            if (disc.ReadFile("PSX.EXE") is not null || disc.SystemId == "PLAYSTATION")
                return new(hint == "PlayStation 2" ? hint : "PlayStation");
            if (disc.SystemId.StartsWith("CD-RTOS", StringComparison.Ordinal)) return new("CD-i");
            if (disc.ReadFile("IPL.TXT") is not null) return new("Neo Geo CD");
        }

        return hint is null ? null : new(hint);
    }

    private static Identification? Cue(string path, string? hint)
    {
        return CueSheet.DataTrack(path) is { } track ? Disc(track.File, track.FirstSector, hint)
             : hint is null ? null : new(hint);
    }

    private static Identification? Playlist(string path, string root)
    {
        var first = CueSheet.References(path).FirstOrDefault(File.Exists);
        return first is null || first.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) ? null : Identify(first, root);
    }

    // CHD is compressed, but its metadata says what kind of disc it holds.
    private static Identification? Chd(string path, string? hint)
    {
        using var file = File.OpenRead(path);
        var header = new byte[124];
        if (file.ReadAtLeast(header, 124, false) < 124 || !header.AsSpan(0, 8).SequenceEqual("MComprHD"u8)) return null;

        var tags = new List<string>();
        if (BigEndian(header, 12) == 5)
        {
            var next = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(48));
            var entry = new byte[16];
            while (next > 0 && next < file.Length - 16 && tags.Count < 100)
            {
                file.Position = next;
                file.ReadExactly(entry);
                tags.Add(Encoding.ASCII.GetString(entry, 0, 4));
                next = BinaryPrimitives.ReadInt64BigEndian(entry.AsSpan(8));
            }
        }

        if (tags.Contains("CHGD") || tags.Contains("CHGT")) return new("Dreamcast");
        if (hint is not null) return new(hint);
        if (tags.Contains("DVD ")) return new("PlayStation 2");
        return tags.Contains("CHT2") || tags.Contains("CHTR") ? new("PlayStation") : null; // a guess: most CD images are
    }

    private static Identification? Rvz(string path)
    {
        var head = Head(path, 0x4C);
        if (head is null || !(head.AsSpan(0, 3).SequenceEqual("RVZ"u8) || head.AsSpan(0, 3).SequenceEqual("WIA"u8))) return null;
        return BigEndian(head, 0x48) switch { 1 => new("GameCube"), 2 => new("Wii"), _ => null };
    }

    // ---- Cartridges, archives, packages -------------------------------------

    private static Identification? SegaCartridge(string path)
    {
        var head = Head(path, 0x110);
        if (head is null) return null;
        var console = Encoding.ASCII.GetString(head, 0x100, 16);
        if (!console.TrimStart().StartsWith("SEGA", StringComparison.Ordinal)) return null;
        return new(console.Contains("32X", StringComparison.Ordinal) ? "32X" : "Genesis");
    }

    private static Identification? Zip(string path, string? hint)
    {
        if (hint is "Arcade" or "Neo Geo") return new(hint); // a ROM set, not one ROM in a wrapper
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries.Take(64))
        {
            var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (GameSystems.ByExtension(extension) is { } system) return new(system.Name);
            if (extension == ".md" && hint == "Genesis") return new(hint);
        }
        return hint is null ? null : new(hint);
    }

    // Xbox 360 "Games on Demand", installed discs and arcade titles.
    private static Identification? X360Package(string path)
    {
        var head = Head(path, 0x512);
        if (head is null) return null;
        var magic = Encoding.ASCII.GetString(head, 0, 4);
        if (magic is not ("LIVE" or "PIRS" or "CON ")) return null;

        var system = BigEndian(head, 0x344) switch
        {
            0x4000 or 0x7000 or 0xD0000 or 0x80000 => "Xbox 360",
            0x5000 => "Xbox",
            _ => null, // saves, updates, downloadable content
        };
        if (system is null) return null;
        var title = Encoding.BigEndianUnicode.GetString(head, 0x411, 0x100).Split('\0')[0].Trim();
        return new(system, title.Length > 0 ? title : null, BigEndian(head, 0x360).ToString("X8"));
    }

    /// <summary>TITLE from a PARAM.SFO (PSP and PS3).</summary>
    public static string? SfoTitle(byte[]? sfo)
    {
        if (sfo is not { Length: > 20 } || !sfo.AsSpan(1, 3).SequenceEqual("PSF"u8)) return null;
        int keys = BinaryPrimitives.ReadInt32LittleEndian(sfo.AsSpan(8)), data = BinaryPrimitives.ReadInt32LittleEndian(sfo.AsSpan(12));
        var count = Math.Min(BinaryPrimitives.ReadInt32LittleEndian(sfo.AsSpan(16)), (sfo.Length - 20) / 16);
        for (var i = 0; i < count; i++)
        {
            var entry = sfo.AsSpan(20 + i * 16, 16);
            var key = keys + BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var value = data + BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            var length = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
            if (key < 0 || key + 6 > sfo.Length || value < 0 || length < 0 || value + length > sfo.Length) continue;
            if (sfo.AsSpan(key, 6).SequenceEqual("TITLE\0"u8))
                return Encoding.UTF8.GetString(sfo, value, length).Split('\0')[0].Trim();
        }
        return null;
    }

    /// <summary>A readable title from a file name: no region, revision or dump tags.</summary>
    public static string TitleFromName(string name)
    {
        var disc = Regex.Match(name, @"\((Disc|Disk|CD) ?[0-9A-Z]+\)", RegexOptions.IgnoreCase);
        var title = Regex.Replace(name, @"\s*(\([^)]*\)|\[[^\]]*\])", "").Replace('_', ' ').Trim();
        if (title.Length == 0) title = name;
        return disc.Success ? $"{title} {disc.Value}" : title;
    }

    private static uint BigEndian(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));

    private static byte[] ReadAt(string path, long offset, int count)
    {
        var buffer = new byte[count];
        using var file = File.OpenRead(path);
        if (offset < 0 || offset >= file.Length) return buffer;
        file.Position = offset;
        file.ReadAtLeast(buffer, count, false);
        return buffer;
    }

    // Null when the file is shorter than asked.
    private static byte[]? Head(string path, int count) => new FileInfo(path).Length >= count ? ReadAt(path, 0, count) : null;
}

/// <summary>Disc descriptions (.cue, .gdi, .m3u) name other files, which must not show up as games of their own.</summary>
internal static class CueSheet
{
    private static readonly Regex Quoted = new("\"([^\"]+)\"");

    public static IEnumerable<string> References(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        foreach (var raw in Lines(path))
        {
            var line = raw.Trim();
            string? name = null;
            if (extension == ".cue" && line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase)) name = FileName(line);
            else if (extension == ".m3u" && line.Length > 0 && !line.StartsWith('#')) name = line;
            else if (extension == ".gdi")
                name = Quoted.Match(line) is { Success: true } q ? q.Groups[1].Value
                     : line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 6 } parts ? parts[4] : null;
            if (name is not null) yield return Path.GetFullPath(Path.Combine(folder, name));
        }
    }

    /// <summary>The file holding the first data track, and where in it that track starts.</summary>
    public static (string File, long FirstSector)? DataTrack(string path)
    {
        string? file = null;
        var data = false;
        foreach (var raw in Lines(path))
        {
            var line = raw.Trim();
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                file = FileName(line) is { } n ? Path.Combine(Path.GetDirectoryName(path)!, n) : null;
            else if (words is ["TRACK", _, var mode]) data = mode.StartsWith("MODE", StringComparison.OrdinalIgnoreCase);
            else if (data && file is not null && words is ["INDEX", "01", var time] && time.Split(':') is [var m, var s, var f]
                     && int.TryParse(m, out var minutes) && int.TryParse(s, out var seconds) && int.TryParse(f, out var frames))
                return (file, (minutes * 60 + seconds) * 75 + frames);
        }
        return null;
    }

    private static string? FileName(string line)
        => Quoted.Match(line) is { Success: true } q ? q.Groups[1].Value
         : line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 3 } parts ? parts[1] : null;

    private static IEnumerable<string> Lines(string path)
        => new FileInfo(path).Length > 256 * 1024 ? Array.Empty<string>() : File.ReadAllLines(path);
}
