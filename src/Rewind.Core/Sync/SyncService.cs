using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.Sync;

/// <summary>A game's save on this device, and whether the cloud has had it in this state.</summary>
public sealed record LocalSave(GameItem Game, bool Sent, DateTimeOffset Modified, long Size);

/// <param name="Result">Null when it failed.</param>
public sealed record SyncReport(GameItem Game, SyncResult? Result, string? Error);

/// <summary>
/// The app's side of save sync. Requests run one after another, and a game that is running is left alone.
/// </summary>
public sealed class SyncService
{
    private readonly Func<ICloudStore?> _cloud;
    private readonly string _root;
    private readonly string _device;
    private readonly object _lock = new();
    private Task _queue = Task.CompletedTask;
    private string? _playing;
    private readonly Dictionary<string, Task> _running = new();

    public SyncService(Func<ICloudStore?> cloud, string? root = null, string? device = null)
    {
        _cloud = cloud;
        _root = root ?? SaveStore.Root;
        _device = device ?? Environment.MachineName;
    }

    public bool IsOn => _cloud() is not null;

    /// <summary>Completes when everything asked for so far is done.</summary>
    public Task Pending { get { lock (_lock) return _queue; } }

    /// <summary>Raised on a background thread after each game.</summary>
    public event Action<SyncReport>? Finished;

    /// <summary>Raised while every game is synced: how many are done, and of how many.</summary>
    public event Action<int, int, string>? Progress;

    /// <summary>The games that have a save here. Reads the saves, so not for the screen's thread.</summary>
    public IReadOnlyList<LocalSave> LocalSaves(IEnumerable<GameItem> games)
    {
        var found = new List<LocalSave>();
        foreach (var game in games.Where(g => g.Id.Length > 0).DistinctBy(g => g.Id).ToList())
        {
            try
            {
                var bundle = SaveBundle.Read(SaveStore.FolderFor(SaveStore.SavesUnder(_root), game.Id));
                if (bundle.IsEmpty) continue;
                var memory = Path.Combine(_root, "sync");
                var sent = Directory.Exists(memory) && Directory.GetFiles(memory, game.Id + "*.hash").Any(f => File.ReadAllText(f) == bundle.Hash);
                found.Add(new(game, sent, bundle.Modified, bundle.Files.Sum(f => (long)f.Data.Length)));
            }
            catch (IOException) { } // being written this moment
            catch (UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>The game is being played: syncing every game passes it by.</summary>
    public void Playing(GameItem? game) => _playing = game?.Id;

    /// <summary>The sync of this game that is under way or waiting its turn; null when there is none.</summary>
    public Task<SyncReport>? BusyWith(string gameId)
    {
        lock (_lock) return _running.GetValueOrDefault(gameId) is Task<SyncReport> { IsCompleted: false } task ? task : null;
    }

    public Task<SyncReport> SyncGameAsync(GameItem game) => Enqueue(game, sync => sync.SyncAsync(game.Id));

    /// <param name="stopped">Completes when the emulator has written its last save.</param>
    public Task<SyncReport> AfterPlayAsync(GameItem game, Task stopped)
    {
        var report = Enqueue(game, async sync =>
        {
            // A core that hangs must not block every later sync, and half-written saves must not be sent.
            await stopped.WaitAsync(TimeSpan.FromSeconds(8));
            return await sync.SyncAsync(game.Id);
        });
        _playing = null;
        return report;
    }

    public Task<SyncReport> ResolveAsync(GameItem game, bool keepThisDevice)
        => Enqueue(game, sync => sync.ResolveAsync(game.Id, keepThisDevice));

    /// <summary>Every game in the library except the one being played.</summary>
    public async Task<IReadOnlyList<SyncReport>> SyncAllAsync(IEnumerable<GameItem> games)
    {
        var reports = new List<SyncReport>();
        var list = games.Where(g => g.Id.Length > 0).DistinctBy(g => g.Id).ToList();
        IReadOnlyDictionary<string, CloudSave>? held = null;
        try { if (_cloud() is { } cloud) held = await cloud.FindAllAsync(); }
        catch (Exception) { } // each game then asks for itself, and reports what went wrong
        for (var i = 0; i < list.Count; i++)
        {
            var game = list[i];
            Progress?.Invoke(i, list.Count, game.Title);
            if (game.Id != _playing)
                reports.Add(await Enqueue(game, async sync =>
                    (held is null ? null : sync.Settled(game.Id, held.GetValueOrDefault(GameKey.CloudId(game.Id, GameKey.Of(game), held))))
                    ?? await sync.SyncAsync(game.Id), held));
        }
        Progress?.Invoke(list.Count, list.Count, "");
        return reports;
    }

    /// <summary>
    /// Call after signing out. What was remembered belongs to that account; kept, it could make another
    /// account's save look like the newer one.
    /// </summary>
    public void Forget()
    {
        var folder = Path.Combine(_root, "sync");
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.GetFiles(folder, "*.hash")) File.Delete(file);
    }

    private Task<SyncReport> Enqueue(GameItem game, Func<SaveSync, Task<SyncResult>> work,
        IReadOnlyDictionary<string, CloudSave>? known = null)
    {
        var cloud = _cloud();
        lock (_lock)
        {
            var task = _queue.ContinueWith(async _ =>
            {
                SyncReport report;
                try
                {
                    if (cloud is null) throw new InvalidOperationException("Cloud sync is off.");
                    new SaveStore(game.Id, _root); // moves saves of earlier versions into the game's folder
                    var sync = new SaveSync(_root, cloud, _device);
                    var key = GameKey.Of(game);
                    var held = known ?? await cloud.FindAllAsync();
                    if (held is not null) sync.Use(game.Id, GameKey.CloudId(game.Id, key, held));
                    var result = await work(sync);
                    // Mark this device's own save, so that the same game in another format is found.
                    if (key.Length > 0 && result.Outcome != SyncOutcome.Nothing
                        && (result.Outcome == SyncOutcome.Uploaded || held?.GetValueOrDefault(game.Id) is { Game: "" }))
                    {
                        if ((held?.GetValueOrDefault(game.Id) ?? await cloud.FindAsync(game.Id)) is { } mine && mine.Game != key)
                            await cloud.TagAsync(mine, key);
                    }
                    report = new(game, result, null);
                }
                catch (Exception e) { report = new(game, null, e.Message); }
                Finished?.Invoke(report);
                return report;
            }, TaskScheduler.Default).Unwrap();
            _queue = task;
            _running[game.Id] = task;
            return task;
        }
    }
}
