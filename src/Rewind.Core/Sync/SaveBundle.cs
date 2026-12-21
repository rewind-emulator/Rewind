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

    public static SaveBundle Read(string folder)
    {
        if (!Directory.Exists(folder)) return new(Array.Empty<(string, byte[], DateTime)>());
        return new(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) // a write in progress
            .Select(path => (Name: Path.GetRelativePath(folder, path).Replace('\\', '/'), Path: path))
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
