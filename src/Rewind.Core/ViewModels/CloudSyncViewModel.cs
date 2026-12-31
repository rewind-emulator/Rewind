using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.Sync;

namespace Rewind.Core.ViewModels;

public sealed record ConflictItem(GameItem Game, string LocalInfo, string CloudInfo)
{
    public string GameTitle => Game.Title;

    public static ConflictItem From(GameItem game, SyncResult result) => new(game,
        When(result.LocalModified),
        result.Cloud is { } cloud ? $"{cloud.Device}, {When(cloud.Modified)}" : L.T("Unknown"));

    private static string When(DateTimeOffset? time)
        => time is { } t && t != default ? t.ToLocalTime().ToString("d MMM yyyy, HH:mm") : L.T("Unknown");
}

public partial class CloudSyncViewModel : ObservableObject
{
    private readonly SyncService _sync;
    private readonly GameCatalog _catalog;
    private readonly ICloudAccount? _account;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    public CloudSyncViewModel(SyncService sync, GameCatalog catalog, ICloudAccount? account)
    {
        _sync = sync;
        _catalog = catalog;
        _account = account;
        Conflicts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasConflicts));
            OnPropertyChanged(nameof(ConflictText));
        };
        sync.Finished += report =>
        {
            if (_ui is null) Apply(report);
            else _ui.Post(_ => Apply(report), null);
        };
        StatusText = L.T(IsOn ? "Cloud sync is on" : "Cloud sync is off");
    }

    public string ProviderName => _account?.Name ?? "Cloud";
    public bool CanSignIn => _account is { IsAvailable: true, IsSignedIn: false } && !IsSigningIn;
    public bool IsNotSetUp => _account is not { IsAvailable: true };
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSignIn))] private bool _isSigningIn;
    public ObservableCollection<ConflictItem> Conflicts { get; } = new();

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSync))] private bool _isSyncing;

    public bool IsOn => _sync.IsOn;
    public bool CanSync => IsOn && !IsSyncing;
    public bool HasConflicts => Conflicts.Count > 0;
    public string ConflictText => Conflicts.Count == 1 ? L.T("1 conflict to review") : L.F("{0} conflicts to review", Conflicts.Count);

    private void Apply(SyncReport report)
    {
        var (game, result, error) = report;
        if (error is not null)
        {
            StatusText = L.F("Sync failed: {0}", error);
            return;
        }

        var old = Conflicts.FirstOrDefault(c => c.Game.Id == game.Id);
        if (old is not null) Conflicts.Remove(old);
        if (result!.Outcome == SyncOutcome.Conflict) Conflicts.Add(ConflictItem.From(game, result));

        var state = result.Outcome switch
        {
            SyncOutcome.Conflict => SyncState.Conflict,
            SyncOutcome.Nothing => SyncState.None,
            _ => SyncState.Synced,
        };
        // A rescan makes new objects for the same games.
        foreach (var item in _catalog.Games.Append(game).Where(g => g.Id == game.Id)) item.Sync = state;
        StatusText = L.F("Last synced {0:HH:mm}", DateTime.Now);
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (_account is null || !CanSignIn) return;
        IsSigningIn = true;
        StatusText = L.T("Finish signing in in your browser…");
        try
        {
            await _account.SignInAsync();
            AccountChanged(L.T("Signed in"));
            await SyncNowAsync();
        }
        catch (Exception e) { StatusText = L.F("Sign-in failed: {0}", e.Message); }
        finally { IsSigningIn = false; }
    }

    [RelayCommand]
    private void SignOut()
    {
        _account?.SignOut();
        _sync.Forget();
        AccountChanged(L.T("Cloud sync is off"));
    }

    private void AccountChanged(string status)
    {
        Conflicts.Clear();
        foreach (var game in _catalog.Games) game.Sync = SyncState.None;
        StatusText = status;
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(CanSync));
        OnPropertyChanged(nameof(CanSignIn));
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        if (!CanSync) return;
        IsSyncing = true;
        StatusText = L.T("Syncing…");
        var reports = await _sync.SyncAllAsync(_catalog.Games);
        IsSyncing = false;

        var failed = reports.FirstOrDefault(r => r.Error is not null);
        var sent = reports.Count(r => r.Result?.Outcome == SyncOutcome.Uploaded);
        var received = reports.Count(r => r.Result?.Outcome == SyncOutcome.Downloaded);
        StatusText = failed is not null ? L.F("Sync failed for {0}: {1}", failed.Game.Title, failed.Error)
            : L.F("Synced {0:HH:mm} · {1} sent, {2} received", DateTime.Now, sent, received);
    }

    [RelayCommand] private Task KeepThisAsync(ConflictItem? c) => ResolveAsync(c, true);
    [RelayCommand] private Task KeepCloudAsync(ConflictItem? c) => ResolveAsync(c, false);

    private async Task ResolveAsync(ConflictItem? conflict, bool keepThisDevice)
    {
        if (conflict is not null) await _sync.ResolveAsync(conflict.Game, keepThisDevice);
    }
}
