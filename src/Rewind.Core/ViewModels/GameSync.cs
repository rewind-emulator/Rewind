using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.Sync;

namespace Rewind.Core.ViewModels;

/// <summary>
/// One game's sync button. Saves are fetched and sent when the player asks, not before every game; while it
/// runs the game cannot be started.
/// </summary>
public partial class GameSync : ObservableObject
{
    private readonly SyncService _sync;

    public GameSync(GameItem game, SyncService sync)
    {
        Game = game;
        _sync = sync;
        if (sync.BusyWith(game.Id) is { } running) _ = Follow(running);
    }

    public GameItem Game { get; }
    public bool IsAvailable => _sync.IsOn && Game.Id.Length > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(ButtonText))] private bool _isBusy;
    public bool IsIdle => !IsBusy;
    public string ButtonText => L.T(IsBusy ? "Syncing…" : "Sync this game");
    [ObservableProperty] private string _status = "";
    /// <summary>Set when this device and the cloud both have new saves: the player picks one.</summary>
    [ObservableProperty] private ConflictItem? _conflict;

    [RelayCommand]
    private Task SyncAsync() => IsBusy ? Task.CompletedTask : Follow(_sync.SyncGameAsync(Game));

    [RelayCommand] private Task KeepDeviceAsync() => ResolveAsync(true);
    [RelayCommand] private Task KeepCloudAsync() => ResolveAsync(false);

    private Task ResolveAsync(bool keepThisDevice)
    {
        if (Conflict is null || IsBusy) return Task.CompletedTask;
        Conflict = null;
        return Follow(_sync.ResolveAsync(Game, keepThisDevice));
    }

    private async Task Follow(Task<SyncReport> running)
    {
        IsBusy = true;
        Status = "";
        var report = await running;
        IsBusy = false;
        Conflict = report.Result is { Outcome: SyncOutcome.Conflict } result ? ConflictItem.From(Game, result) : null;
        Status = report.Error is not null ? L.F("Sync failed for {0}: {1}", Game.Title, report.Error)
            : Conflict is not null ? L.T("This device and the cloud both have new saves for this game.")
            : L.F("Synced {0:HH:mm} · {1} sent, {2} received", DateTime.Now,
                report.Result?.Outcome == SyncOutcome.Uploaded ? 1 : 0, report.Result?.Outcome == SyncOutcome.Downloaded ? 1 : 0);
    }
}
