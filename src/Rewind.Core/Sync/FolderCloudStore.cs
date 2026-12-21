using System.Text.Json;

namespace Rewind.Core.Sync;

/// <summary>
/// Keeps the archives in a folder. Stands in for a real cloud in tests, and also works with a folder that
/// another program keeps in sync (such as Google Drive for desktop).
/// </summary>
public sealed class FolderCloudStore : ICloudStore
{
    private readonly string _folder;

    public FolderCloudStore(string folder) => _folder = folder;

    private string InfoPath(string gameId) => Path.Combine(_folder, gameId + ".json");
    private string ArchivePath(string gameId, string version) => Path.Combine(_folder, $"{gameId}.{version}.zip");

    public async Task<CloudSave?> FindAsync(string gameId, CancellationToken cancel = default)
        => File.Exists(InfoPath(gameId))
            ? JsonSerializer.Deserialize<CloudSave>(await File.ReadAllTextAsync(InfoPath(gameId), cancel))
            : null;

    public Task<byte[]> DownloadAsync(string gameId, CloudSave save, CancellationToken cancel = default)
        => File.ReadAllBytesAsync(ArchivePath(gameId, save.Version), cancel);

    public async Task<bool> UploadAsync(string gameId, byte[] archive, string hash, string device, DateTimeOffset modified,
        string? replaces, CancellationToken cancel = default)
    {
        var current = await FindAsync(gameId, cancel);
        if (current?.Version != replaces) return false;

        Directory.CreateDirectory(_folder);
        var save = new CloudSave(hash, device, modified, Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(ArchivePath(gameId, save.Version), archive, cancel);

        // The description is replaced last, so it never points at a half-written archive.
        var temp = InfoPath(gameId) + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(save), cancel);
        File.Move(temp, InfoPath(gameId), true);

        if (current is not null) File.Delete(ArchivePath(gameId, current.Version));
        return true;
    }
}
