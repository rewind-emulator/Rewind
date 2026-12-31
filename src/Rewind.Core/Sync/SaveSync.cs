using Rewind.Core.Services;
using System.IO.Compression;

namespace Rewind.Core.Sync;

public enum SyncOutcome { Nothing, UpToDate, Uploaded, Downloaded, Conflict }

/// <param name="Cloud">The other side of a conflict.</param>
/// <param name="LocalModified">When this device's side was last written.</param>
public sealed record SyncResult(SyncOutcome Outcome, CloudSave? Cloud = null, DateTimeOffset? LocalModified = null);

/// <summary>
/// Keeps one game's save folder equal on this device and in the cloud. It remembers what both sides looked
/// like after the last sync, which tells which of them changed since. When both did, the user decides.
/// Nothing is overwritten without a backup. Never call it while that game is running.
/// </summary>
public sealed class SaveSync
{
    private const int BackupsKept = 10;

    private readonly string _root;
    private readonly ICloudStore _cloud;
    private readonly string _device;

    /// <param name="root">Rewind's data folder.</param>
    public SaveSync(string root, ICloudStore cloud, string device)
    {
        _root = root;
        _cloud = cloud;
        _device = device;
    }

    private string SaveFolder(string gameId) => SaveStore.FolderFor(SaveStore.SavesUnder(_root), gameId);
    private string MemoryPath(string gameId) => Path.Combine(_root, "sync", gameId + ".hash");
    public string BackupFolder(string gameId) => Path.Combine(_root, "sync", "backups", gameId);

    public async Task<SyncResult> SyncAsync(string gameId, CancellationToken cancel = default)
    {
        var local = SaveBundle.Read(SaveFolder(gameId));
        var cloud = await _cloud.FindAsync(gameId, cancel);

        if (cloud is null)
            return local.IsEmpty ? new(SyncOutcome.Nothing) : await UploadAsync(gameId, local, null, cancel);
        if (local.IsEmpty) return await DownloadAsync(gameId, local, cloud, cancel);

        if (local.Hash == cloud.Hash)
        {
            Remember(gameId, cloud.Hash);
            return new(SyncOutcome.UpToDate);
        }

        var last = File.Exists(MemoryPath(gameId)) ? File.ReadAllText(MemoryPath(gameId)) : null;
        if (last == cloud.Hash) return await UploadAsync(gameId, local, cloud, cancel);
        if (last == local.Hash) return await DownloadAsync(gameId, local, cloud, cancel);
        return new(SyncOutcome.Conflict, cloud, local.Modified);
    }

    /// <summary>Ends a conflict. The side that loses is kept in the backup folder.</summary>
    public async Task<SyncResult> ResolveAsync(string gameId, bool keepThisDevice, CancellationToken cancel = default)
    {
        var local = SaveBundle.Read(SaveFolder(gameId));
        var cloud = await _cloud.FindAsync(gameId, cancel);
        if (cloud is null || local.IsEmpty) return await SyncAsync(gameId, cancel);

        if (!keepThisDevice) return await DownloadAsync(gameId, local, cloud, cancel);

        Backup(gameId, "cloud", await _cloud.DownloadAsync(gameId, cloud, cancel));
        return await UploadAsync(gameId, local, cloud, cancel);
    }

    private async Task<SyncResult> UploadAsync(string gameId, SaveBundle local, CloudSave? replaces, CancellationToken cancel)
    {
        var hash = local.Hash;
        if (await _cloud.UploadAsync(gameId, local.Pack(), hash, _device, local.Modified, replaces?.Version, cancel))
        {
            Remember(gameId, hash);
            return new(SyncOutcome.Uploaded);
        }
        // Another device uploaded in the meantime.
        return new(SyncOutcome.Conflict, await _cloud.FindAsync(gameId, cancel), local.Modified);
    }

    private async Task<SyncResult> DownloadAsync(string gameId, SaveBundle local, CloudSave cloud, CancellationToken cancel)
    {
        var archive = await _cloud.DownloadAsync(gameId, cloud, cancel);
        var folder = SaveFolder(gameId);
        var incoming = folder + ".incoming";
        if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
        Directory.CreateDirectory(incoming);
        try
        {
            // ExtractToDirectory refuses entries that point outside the folder.
            using (var zip = new ZipArchive(new MemoryStream(archive)))
                zip.ExtractToDirectory(incoming);
            if (SaveBundle.Read(incoming).Hash != cloud.Hash)
                throw new InvalidDataException("The save in the cloud is damaged; this device was left unchanged.");

            if (!local.IsEmpty) Backup(gameId, "device", local.Pack());
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.Move(incoming, folder);
        }
        finally
        {
            if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
        }
        Remember(gameId, cloud.Hash);
        return new(SyncOutcome.Downloaded, cloud);
    }

    private void Remember(string gameId, string hash)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MemoryPath(gameId))!);
        File.WriteAllText(MemoryPath(gameId), hash);
    }

    private void Backup(string gameId, string side, byte[] archive)
    {
        var folder = BackupFolder(gameId);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{side}.zip"), archive);
        foreach (var old in Directory.GetFiles(folder, "*.zip").OrderDescending().Skip(BackupsKept))
            File.Delete(old);
    }
}
