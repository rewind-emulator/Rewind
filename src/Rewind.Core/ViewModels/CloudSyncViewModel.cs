using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Services;

namespace Rewind.Core.ViewModels;

public partial class ProviderItem : ObservableObject
{
    public ProviderItem(string name, string icon) { Name = name; Icon = icon; }
    public string Name { get; }
    public string Icon { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ButtonText), nameof(StatusText))]
    private bool _isConnected;

    public string ButtonText => IsConnected ? "Disconnect" : "Connect";
    public string StatusText => IsConnected ? "Connected" : "Not connected";
}

public sealed record ConflictItem(string GameTitle, string LocalInfo, string CloudInfo);

public partial class CloudSyncViewModel : ObservableObject
{
    public CloudSyncViewModel(AppSettings settings)
    {
        Settings = settings;
        Providers = new ObservableCollection<ProviderItem>
        {
            new("Google Drive", "G"), new("OneDrive", "O"), new("Dropbox", "D"), new("Folder / WebDAV", "F"),
        };
        Conflicts = new ObservableCollection<ConflictItem>();
        Conflicts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasConflicts));
            OnPropertyChanged(nameof(ConflictText));
        };

        var current = Providers.FirstOrDefault(p => p.Name == settings.ProviderName);
        if (current is not null) current.IsConnected = true;
        UpdateStatus();
    }

    public AppSettings Settings { get; }
    public ObservableCollection<ProviderItem> Providers { get; }
    public ObservableCollection<ConflictItem> Conflicts { get; }

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSync))] private bool _isSyncing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSync))] private bool _isConnected;

    public bool CanSync => IsConnected && !IsSyncing;
    public bool HasConflicts => Conflicts.Count > 0;
    public string ConflictText => Conflicts.Count == 1 ? "1 conflict to review" : $"{Conflicts.Count} conflicts to review";

    private void UpdateStatus()
    {
        var p = Providers.FirstOrDefault(x => x.IsConnected);
        IsConnected = p is not null;
        StatusText = p is null ? "Cloud sync is off" : $"Synced · {p.Name}";
    }

    [RelayCommand]
    private void ToggleProvider(ProviderItem? provider)
    {
        if (provider is null) return;
        var connect = !provider.IsConnected;
        foreach (var p in Providers) p.IsConnected = false;
        provider.IsConnected = connect;
        Settings.ProviderName = connect ? provider.Name : "";
        UpdateStatus();
    }

    [RelayCommand(CanExecute = nameof(CanSync))]
    private async Task SyncNowAsync()
    {
        IsSyncing = true;
        StatusText = "Syncing…";
        await Task.Delay(1400);
        IsSyncing = false;
        UpdateStatus();
    }

    [RelayCommand] private void KeepThis(ConflictItem? c) => Remove(c);
    [RelayCommand] private void KeepCloud(ConflictItem? c) => Remove(c);
    [RelayCommand] private void KeepBoth(ConflictItem? c) => Remove(c);

    private void Remove(ConflictItem? c)
    {
        if (c is not null) Conflicts.Remove(c);
    }

    partial void OnIsSyncingChanged(bool value) => SyncNowCommand.NotifyCanExecuteChanged();
    partial void OnIsConnectedChanged(bool value) => SyncNowCommand.NotifyCanExecuteChanged();
}
