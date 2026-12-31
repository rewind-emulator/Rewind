using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Rewind.Core.Sync;

/// <summary>A snapshot of one game's save folder, read once so that hash and archive always agree.</summary>
internal sealed record SaveBundle(IReadOnlyList<(string Name, byte[] Data, DateTime Written)> Files)
{
    public bool IsEmpty => Files.Count == 0;

    public DateTimeOffset Modified => IsEmpty ? default : new DateTimeOffset(Files.Max(f => f.Written), TimeSpan.Zero);

    public string Hash
    {
        get
        {
            var list = new StringBuilder();
            foreach (var (name, data, _) in Files)
                list.Append(name).Append('\n').Append(Convert.ToHexString(SHA256.HashData(data))).Append('\n');
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(list.ToString())));
        }
    }

    /// <summary>
    /// What stays on its device: writes in progress, versions set aside by a move of the saves folder, and files
    /// PPSSPP makes itself (its copy of the console's own memory, and shaders built for this graphics chip).
    /// </summary>
    public static bool Stays(string name)
        => new[] { ".tmp", ".part", ".older" }.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase))
           || name.StartsWith("core/PSP/NAND/", StringComparison.OrdinalIgnoreCase)
           || name.StartsWith("core/PSP/SYSTEM/CACHE/", StringComparison.OrdinalIgnoreCase);

    /// <param name="everything">Also what stays: to check an archive from before these were left out.</param>
    public static SaveBundle Read(string folder, bool everything = false)
    {
        if (!Directory.Exists(folder)) return new(Array.Empty<(string, byte[], DateTime)>());
        return new(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(path => (Name: Path.GetRelativePath(folder, path).Replace('\\', '/'), Path: path))
            .Where(f => everything || !Stays(f.Name))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => (f.Name, File.ReadAllBytes(f.Path), File.GetLastWriteTimeUtc(f.Path)))
            .ToList());
    }

    public byte[] Pack()
    {
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            foreach (var (name, data, written) in Files)
            {
                var entry = zip.CreateEntry(name);
                entry.LastWriteTime = new DateTimeOffset(written, TimeSpan.Zero);
                using var stream = entry.Open();
                stream.Write(data);
            }
        return memory.ToArray();
    }
}
