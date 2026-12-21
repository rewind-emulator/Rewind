using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Services;
using Rewind.Core.Updates;

namespace Rewind.Core.ViewModels;

/// <summary>One row of the "Emulators and updates" page.</summary>
public partial class ComponentItem : ObservableObject
{
    private readonly Downloads _downloads;
    private RemoteVersion? _latest;

    public ComponentItem(Component component, Downloads downloads)
    {
        Component = component;
        _downloads = downloads;
        Refresh();
    }

    public Component Component { get; }
    public string Name => Component.Name;
    public string Details => $"{string.Join(", ", Component.Systems)} · {Component.License}";
    public string Note => Component.Note;
    public bool HasNote => Component.Note.Length > 0;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _actionText = "";
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private bool _canRestore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAct))] private bool _isBusy;
    [ObservableProperty] private double _progress;

    public bool CanAct => !IsBusy;

    public void Refresh(string? message = null)
    {
        var installed = Component.Installed;
        var update = installed is not null && _latest is not null && installed.Id != _latest.Id;
        Status = message ?? (installed is null ? "Not installed"
            : update ? $"{installed.Label} · {(installed.Id.Length == 0 ? "latest" : "new")}: {_latest!.Label}"
            : _latest is not null ? $"{installed.Label} · up to date" : installed.Label);
        ActionText = installed is null ? "Download" : update ? "Update" : "Reinstall";
        CanRemove = !IsBusy && Component.CanRemove;
        CanRestore = !IsBusy && Component.CanRestore;
    }

    public async Task CheckAsync()
    {
        if (Component.Installed is null || IsBusy) return;
        try { _latest = await Component.LatestAsync(_downloads); Refresh(); }
        catch (Exception e) { Refresh(Downloads.Explain(e)); }
    }

    [RelayCommand]
    public async Task InstallAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Progress = 0;
        Refresh("Downloading…");
        string? failure = null;
        try
        {
            _latest = await Component.LatestAsync(_downloads);
            await Component.InstallAsync(_downloads, _latest, new Progress<double>(p => Progress = p * 100));
        }
        catch (Exception e) { failure = Downloads.Explain(e); }
        IsBusy = false;
        Refresh(failure);
    }

    [RelayCommand] private void Remove() => Try(Component.Remove);
    [RelayCommand] private void Restore() => Try(Component.Restore);

    private void Try(Action action)
    {
        string? failure = null;
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failure = Downloads.Explain(e); }
        Refresh(failure);
    }
}

public partial class UpdatesViewModel : ObservableObject
{
    private readonly Downloads _downloads;
    private readonly AppUpdater _updater = new();
    private readonly IAppInstaller? _installer;
    private AppRelease? _release;

    public UpdatesViewModel(AppSettings settings, Downloads downloads, IAppInstaller? installer)
    {
        Settings = settings;
        _downloads = downloads;
        _installer = installer;
        Components = ComponentCatalog.All.Select(c => new ComponentItem(c, downloads)).ToList();
        AppStatus = $"Rewind {AppUpdater.CurrentVersion}";
    }

    public AppSettings Settings { get; }
    public IReadOnlyList<ComponentItem> Components { get; }

    [ObservableProperty] private string _appStatus = "";
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private bool _isBusy;

    public ComponentItem ItemFor(Component component) => Components.First(c => c.Component == component);

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            _release = await _updater.CheckAsync(_downloads, AppUpdater.CurrentVersion);
            UpdateAvailable = _release is not null && _installer is not null;
            AppStatus = _release is null ? $"Rewind {AppUpdater.CurrentVersion} · up to date"
                : $"Rewind {_release.Version} is available (you have {AppUpdater.CurrentVersion})";
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            AppStatus = $"Rewind {AppUpdater.CurrentVersion} · no published releases found";
        }
        catch (Exception e) { AppStatus = Downloads.Explain(e); }

        foreach (var item in Components) await item.CheckAsync();
        IsBusy = false;
    }

    [RelayCommand]
    private async Task UpdateAppAsync()
    {
        if (_release is null || _installer is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var version = _release.Version;
            var progress = new Progress<double>(p => AppStatus = $"Downloading Rewind {version}… {p:P0}");
            _installer.Start(await _updater.DownloadAsync(_downloads, _release, progress));
        }
        catch (Exception e) { AppStatus = Downloads.Explain(e); }
        IsBusy = false;
    }
}
