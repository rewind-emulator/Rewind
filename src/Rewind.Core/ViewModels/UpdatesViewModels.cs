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
        Status = message ?? (installed is null ? L.T("Not installed")
            : update ? $"{installed.Label} · {L.T(installed.Id.Length == 0 ? "latest" : "new")}: {_latest!.Label}"
            : _latest is not null ? L.F("{0} · up to date", installed.Label) : installed.Label);
        ActionText = L.T(installed is null ? "Download" : update ? "Update" : "Reinstall");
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
        Refresh(L.T("Downloading…"));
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
    private readonly IAppUpdates? _updater;
    private string? _newer;

    public UpdatesViewModel(AppSettings settings, Downloads downloads, IPlatformServices platform)
    {
        Settings = settings;
        _downloads = downloads;
        _updater = platform.AppUpdates;
        Components = platform.Components.Select(c => new ComponentItem(c, downloads)).ToList();
        AppStatus = _updater is null ? "" : $"Rewind {_updater.CurrentVersion}";
    }

    public bool HasAppUpdates => _updater is not null;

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
        if (_updater is not null)
        {
            try
            {
                _newer = await _updater.CheckAsync(_downloads);
                UpdateAvailable = _newer is not null;
                AppStatus = _newer is null ? L.F("Rewind {0} · up to date", _updater.CurrentVersion)
                    : L.F("Rewind {0} is available (you have {1})", _newer, _updater.CurrentVersion);
            }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                AppStatus = L.F("Rewind {0} · no published releases found", _updater.CurrentVersion);
            }
            catch (Exception e) { AppStatus = Downloads.Explain(e); }
        }

        foreach (var item in Components) await item.CheckAsync();
        IsBusy = false;
    }

    [RelayCommand]
    private async Task UpdateAppAsync()
    {
        if (_updater is null || _newer is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var version = _newer;
            var progress = new Progress<double>(p => AppStatus = L.F("Downloading Rewind {0}… {1:P0}", version, p));
            await _updater.InstallAsync(_downloads, progress);
        }
        catch (Exception e) { AppStatus = Downloads.Explain(e); }
        IsBusy = false;
    }
}
