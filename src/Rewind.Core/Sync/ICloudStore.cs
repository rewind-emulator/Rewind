namespace Rewind.Core.Sync;

/// <summary>What the cloud holds for one game.</summary>
/// <param name="Hash">Fingerprint of the save files inside, not of the archive.</param>
/// <param name="Version">Changes with every upload; used to notice that another device got there first.</param>
public sealed record CloudSave(string Hash, string Device, DateTimeOffset Modified, string Version)
{
    /// <summary>The game whatever its file format is (see <see cref="GameKey"/>); empty on saves not marked yet.</summary>
    public string Game { get; init; } = "";
    /// <summary>Position by age among all saves, oldest first.</summary>
    public int Order { get; init; }
}

/// <summary>A place that keeps one archive per game. Google Drive and the like implement this.</summary>
public interface ICloudStore
{
    Task<CloudSave?> FindAsync(string gameId, CancellationToken cancel = default);

    /// <summary>Every game's save by one request, so that unchanged games need none; null if it cannot.</summary>
    Task<IReadOnlyDictionary<string, CloudSave>?> FindAllAsync(CancellationToken cancel = default)
        => Task.FromResult<IReadOnlyDictionary<string, CloudSave>?>(null);

    /// <summary>Marks a save with the game it belongs to, without sending it again.</summary>
    Task TagAsync(CloudSave save, string game, CancellationToken cancel = default) => Task.CompletedTask;

    Task<byte[]> DownloadAsync(string gameId, CloudSave save, CancellationToken cancel = default);

    /// <param name="replaces">The version this upload is based on; null when the cloud had nothing.</param>
    /// <returns>False, leaving the cloud alone, when it has changed since then.</returns>
    Task<bool> UploadAsync(string gameId, byte[] archive, string hash, string device, DateTimeOffset modified,
        string? replaces, CancellationToken cancel = default);
}
