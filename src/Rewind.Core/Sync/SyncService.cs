using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.Sync;

/// <param name="Result">Null when it failed.</param>
public sealed record SyncReport(GameItem Game, SyncResult? Result, string? Error);

/// <summary>
/// The app's side of save sync. Requests run one after another, so the download before a game always waits
/// for the upload after the previous one, and a game that is running is left alone.
/// </summary>
public sealed class SyncService
{
    private readonly Func<ICloudStore?> _cloud;
    private readonly string _root;
    private readonly string _device;
    private readonly object _lock = new();
    private Task _queue = Task.CompletedTask;
    private string? _playing;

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

    public Task<SyncReport> BeforePlayAsync(GameItem game)
    {
        _playing = game.Id;
        return Enqueue(game, sync => sync.SyncAsync(game.Id));
    }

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
        foreach (var game in games.Where(g => g.Id.Length > 0).DistinctBy(g => g.Id).ToList())
            if (game.Id != _playing)
                reports.Add(await Enqueue(game, sync => sync.SyncAsync(game.Id)));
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

    private Task<SyncReport> Enqueue(GameItem game, Func<SaveSync, Task<SyncResult>> work)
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
                    report = new(game, await work(sync), null);
                }
                catch (Exception e) { report = new(game, null, e.Message); }
                Finished?.Invoke(report);
                return report;
            }, TaskScheduler.Default).Unwrap();
            _queue = task;
            return task;
        }
    }
}
