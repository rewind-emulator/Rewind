using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Rewind.Core.Library;

/// <summary>Reads the 2048-byte data sectors of a disc image: plain ISO, raw 2352-byte BIN or CSO.</summary>
internal sealed class DiscImage : IDisposable
{
    public const int SectorSize = 2048;

    private readonly FileStream _file;
    private int _stride = SectorSize, _dataOffset;
    private long _firstSector;
    private uint[]? _csoIndex;
    private int _csoShift;

    /// <param name="firstSector">Where the data track starts inside the file.</param>
    public DiscImage(string path, long firstSector = 0)
    {
        _file = File.OpenRead(path);
        try
        {
            _firstSector = firstSector;
            var head = ReadAt(0, 24);
            if (head.AsSpan(0, 4).SequenceEqual("CISO"u8)) OpenCso(head);
            else if (head[0] == 0 && head.AsSpan(1, 10).IndexOfAnyExcept((byte)0xFF) < 0 && head[11] == 0)
            {
                // The sync pattern may start at the track, not at the start of the file.
                _stride = 2352;
                _dataOffset = ReadAt(_firstSector * 2352, 16) is { } track && track[15] == 2 ? 24 : 16;
            }
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public long Length => _file.Length;

    /// <summary>Bytes at a file position, zero-filled past the end.</summary>
    public byte[] ReadAt(long offset, int count)
    {
        var buffer = new byte[count];
        if (offset < 0 || offset >= _file.Length) return buffer;
        _file.Position = offset;
        _file.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
        return buffer;
    }

    public byte[] Sector(long number)
    {
        if (_csoIndex is null) return ReadAt((_firstSector + number) * _stride + _dataOffset, SectorSize);
        if (number < 0 || number + 1 >= _csoIndex.Length) return new byte[SectorSize];

        var entry = _csoIndex[number];
        var start = (long)(entry & 0x7FFFFFFF) << _csoShift;
        if ((entry & 0x80000000) != 0) return ReadAt(start, SectorSize);

        var length = (int)(((long)(_csoIndex[number + 1] & 0x7FFFFFFF) << _csoShift) - start);
        var sector = new byte[SectorSize];
        using var inflate = new DeflateStream(new MemoryStream(ReadAt(start, Math.Clamp(length, 0, SectorSize * 2))), CompressionMode.Decompress);
        inflate.ReadAtLeast(sector, SectorSize, throwOnEndOfStream: false);
        return sector;
    }

    private void OpenCso(byte[] head)
    {
        var total = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(8));
        var block = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(16));
        _csoShift = head[21];
        if (block != SectorSize || total <= 0 || total / block > 6_000_000) throw new InvalidDataException("Unsupported CSO.");

        var count = (int)Math.Min(total / block + 1, 4096); // identification only needs the first sectors
        var table = ReadAt(24, count * 4);
        _csoIndex = new uint[count];
        for (var i = 0; i < count; i++) _csoIndex[i] = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(i * 4));
    }

    // ---- ISO 9660 ----------------------------------------------------------

    public bool IsIso9660 => Sector(16).AsSpan(1, 5).SequenceEqual("CD001"u8);
    public string SystemId => Encoding.ASCII.GetString(Sector(16), 8, 32).Trim();

    /// <summary>Contents of a file by path such as "PSP_GAME/PARAM.SFO", or null. Directories give an empty array.</summary>
    public byte[]? ReadFile(string path)
    {
        var volume = Sector(16);
        long lba = BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(158));
        long size = BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(166));
        var isDirectory = true;

        foreach (var part in path.Split('/'))
        {
            if (!isDirectory || Find(lba, size, part) is not { } found) return null;
            (lba, size, isDirectory) = found;
        }

        if (isDirectory) return Array.Empty<byte>();
        var content = new byte[Math.Min(size, 64 * 1024)];
        for (var done = 0; done < content.Length; done += SectorSize)
            Sector(lba + done / SectorSize).AsSpan(0, Math.Min(SectorSize, content.Length - done)).CopyTo(content.AsSpan(done));
        return content;
    }

    private (long Lba, long Size, bool IsDirectory)? Find(long lba, long size, string name)
    {
        for (var s = 0; s < Math.Min((size + SectorSize - 1) / SectorSize, 64); s++)
        {
            var data = Sector(lba + s);
            for (var at = 0; at + 34 < SectorSize && data[at] != 0; at += data[at])
            {
                var length = data[at + 32];
                if (at + 33 + length > SectorSize) break;
                var entry = Encoding.ASCII.GetString(data, at + 33, length).Split(';')[0].TrimEnd('.');
                if (entry.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 2)),
                            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 10)),
                            (data[at + 25] & 2) != 0);
            }
        }
        return null;
    }

    public void Dispose() => _file.Dispose();
}

/// <summary>
/// Xbox and Xbox 360 discs (XDVDFS). Adapted from the XisoReader of xemu-manager.
/// </summary>
public static class XboxDisc
{
    private const int SectorSize = DiscImage.SectorSize;
    private static readonly byte[] Magic = "MICROSOFT*XBOX*MEDIA"u8.ToArray();

    // Where the game partition starts in plain XISO and in the XGD1/2/3 full dumps.
    private static readonly long[] Partitions = { 0, 0x18300000, 0xFD90000, 0x2080000 };

    internal static Identification? Identify(DiscImage disc)
    {
        foreach (var partition in Partitions)
        {
            var descriptorAt = partition + 32 * SectorSize;
            if (descriptorAt + SectorSize > disc.Length) continue;
            var descriptor = disc.ReadAt(descriptorAt, SectorSize);
            if (!descriptor.AsSpan(0, Magic.Length).SequenceEqual(Magic)) continue;

            var sector = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(0x14));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(0x18));
            var table = disc.ReadAt(partition + (long)sector * SectorSize, (int)Math.Min(size, 256 * 1024));

            if (FindEntry(table, "default.xex") is { } xex)
                return new("Xbox 360", null, XexTitleId(disc.ReadAt(partition + (long)xex.Sector * SectorSize, (int)Math.Min(xex.Size, 0x4000))));
            if (FindEntry(table, "default.xbe") is not { } xbe) return new("Xbox");

            var at = partition + (long)xbe.Sector * SectorSize;
            return XbeIdentity(offset => disc.ReadAt(at + offset, 0x200)) ?? new("Xbox");
        }
        return null;
    }

    /// <summary>xemu wants the game partition alone, starting at the beginning of the file.</summary>
    public static bool CanXemuRead(string path)
    {
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        if (file.Length < 33 * SectorSize) return false;
        var magic = new byte[Magic.Length];
        file.Position = 32 * SectorSize;
        file.ReadExactly(magic);
        return magic.AsSpan().SequenceEqual(Magic);
    }

    /// <summary>The title stored in an XBE certificate.</summary>
    public static string? XbeTitle(Func<long, byte[]> read) => XbeIdentity(read)?.Title;

    /// <summary>The title and the title ID, both from the XBE certificate.</summary>
    public static Identification? XbeIdentity(Func<long, byte[]> read)
    {
        var header = read(0);
        if (!header.AsSpan(0, 4).SequenceEqual("XBEH"u8)) return null;
        var certificate = (long)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0x118))
                        - BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0x104));
        if (certificate < 0) return null;
        var data = read(certificate);
        var title = Encoding.Unicode.GetString(data, 0x0C, 80).Split('\0')[0].Trim();
        return new("Xbox", title.Length > 0 ? title : null, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)).ToString("X8"));
    }

    /// <summary>
    /// The title ID of a game's default.xex. Its header holds a list of (key, value) pairs; the one with key
    /// 0x00040006 points at the execution info, whose fourth number is the title ID.
    /// </summary>
    public static string? XexTitleId(byte[] header)
    {
        if (header.Length < 0x18 || !header.AsSpan(0, 4).SequenceEqual("XEX2"u8)) return null;
        var count = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x14));
        for (var i = 0; i < count && 0x18 + i * 8 + 8 <= header.Length; i++)
        {
            var key = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x18 + i * 8));
            if (key != 0x00040006) continue;
            var at = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x18 + i * 8 + 4));
            return at + 16 <= header.Length ? BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan((int)at + 12)).ToString("X8") : null;
        }
        return null;
    }

    // A directory table is a binary tree: left(u16) right(u16) sector(u32) size(u32) attributes(u8) length(u8) name.
    private static (uint Sector, uint Size)? FindEntry(byte[] table, string name)
    {
        var offset = 0;
        for (var steps = 0; steps < 1024 && offset + 14 <= table.Length; steps++)
        {
            var entry = table.AsSpan(offset);
            var length = entry[13];
            if (offset + 14 + length > table.Length) break;
            var compare = string.Compare(name, Encoding.ASCII.GetString(entry.Slice(14, length)), StringComparison.OrdinalIgnoreCase);
            if (compare == 0)
                return (BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]));

            var next = BinaryPrimitives.ReadUInt16LittleEndian(compare < 0 ? entry : entry[2..]);
            if (next == 0) break;
            offset = next * 4;
        }
        return null;
    }
}
