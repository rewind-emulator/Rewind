using System.Text.Json;
using Rewind.Core.Services;

namespace Rewind.Core.Art;

public enum ArtKind { Cover, Background }

/// <summary>
/// Pictures of games, kept on disk as art/&lt;game id&gt;/cover.jpg and background.jpg. A picture the user chose
/// is saved next to it with "custom" in its name and always wins, so a later download never replaces it.
/// </summary>
public sealed class ArtStore
{
    private static readonly TimeSpan MissAge = TimeSpan.FromDays(14);

    private readonly string _folder;
    private readonly object _lock = new();
    private Dictionary<string, DateTime>? _misses;

    public ArtStore(string? root = null) => _folder = Path.Combine(root ?? SaveStore.Root, "art");

    public string IndexFolder => Path.Combine(_folder, "index");
    private string GameFolder(string gameId) => Path.Combine(_folder, gameId);
    private static string Prefix(ArtKind kind) => kind == ArtKind.Cover ? "cover" : "background";
    private static bool IsCustom(string path) => Path.GetFileName(path).Contains(".custom-", StringComparison.Ordinal);

    private IEnumerable<string> Files(string gameId, ArtKind kind)
    {
        var folder = GameFolder(gameId);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, Prefix(kind) + ".*").Where(f => !f.EndsWith(".part", StringComparison.Ordinal))
            : Enumerable.Empty<string>();
    }

    /// <returns>The picture to show: the user's own if there is one, else the downloaded one, else null.</returns>
    public string? Find(string gameId, ArtKind kind)
    {
        var files = Files(gameId, kind).ToList();
        return files.FirstOrDefault(IsCustom) ?? files.FirstOrDefault();
    }

    public bool HasCustom(string gameId, ArtKind kind) => Files(gameId, kind).Any(IsCustom);

    /// <summary>Saves a downloaded picture, unless the game already has one.</summary>
    public string? SaveDownloaded(string gameId, ArtKind kind, byte[] data, string extension)
    {
        if (Find(gameId, kind) is not null) return null;
        var folder = GameFolder(gameId);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Prefix(kind)}{extension}");
        // Written under another name first, so a half-written file is never shown.
        File.WriteAllBytes(path + ".part", data);
        File.Move(path + ".part", path, overwrite: true);
        return path;
    }

    /// <summary>Uses a picture the user chose. It is copied, so moving the original does no harm.</summary>
    public void SetCustom(string gameId, ArtKind kind, string imagePath)
    {
        RemoveCustom(gameId, kind);
        var folder = GameFolder(gameId);
        Directory.CreateDirectory(folder);
        // A new name each time, so the screen does not keep showing the old picture.
        File.Copy(imagePath, Path.Combine(folder, $"{Prefix(kind)}.custom-{DateTime.UtcNow.Ticks}{Path.GetExtension(imagePath).ToLowerInvariant()}"));
    }

    public void RemoveCustom(string gameId, ArtKind kind)
    {
        foreach (var file in Files(gameId, kind).Where(IsCustom).ToList()) File.Delete(file);
    }

    // ---- Games no source has a picture for: do not ask again for a while ----

    private string MissesPath => Path.Combine(_folder, "misses3.json");

    public bool IsMissing(string gameId, ArtKind kind)
    {
        lock (_lock)
            return Misses().TryGetValue(Key(gameId, kind), out var when) && DateTime.UtcNow - when < MissAge;
    }

    public void MarkMissing(string gameId, ArtKind kind)
    {
        lock (_lock)
        {
            Misses()[Key(gameId, kind)] = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(_folder);
                SaveStore.Write(MissesPath, JsonSerializer.SerializeToUtf8Bytes(_misses));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public void ForgetMissing(string gameId)
    {
        lock (_lock)
        {
            Misses().Remove(Key(gameId, ArtKind.Cover));
            Misses().Remove(Key(gameId, ArtKind.Background));
        }
    }

    private static string Key(string gameId, ArtKind kind) => $"{gameId}:{kind}";

    private Dictionary<string, DateTime> Misses()
    {
        if (_misses is not null) return _misses;
        try { _misses = SaveStore.Read(MissesPath) is { } data ? JsonSerializer.Deserialize<Dictionary<string, DateTime>>(data) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return _misses ??= new();
    }
}
