using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Art;
using Rewind.Core.Emulation;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Core.ViewModels;

public partial class NavItem : ObservableObject
{
    public NavItem(string title, string icon, object page) { Title = title; Icon = icon; Page = page; }
    public string Title { get; }
    public string Icon { get; }   // SVG path data, drawn by the view
    public object Page { get; }
    [ObservableProperty] private bool _isActive;
}

public partial class MainViewModel : ObservableObject, INavigator
{
    private NavItem _activeNav;
    private LibraryViewModel? _systemPage; // the console whose games are open under "Systems"
    private readonly GameCatalog _catalog;
    public GameCatalog Catalog => _catalog;
    private readonly IReadOnlyList<BindingRow> _bindings = ControlsSettingsViewModel.Defaults();

    private readonly Func<int, double, IAudioOutput>? _createAudio;
    private readonly IPlatformServices _platform;
    private readonly SyncService _sync;
    private readonly IImagePicker? _imagePicker;

    public MainViewModel(AppSettings settings, IPlatformServices platform, Func<int, double, IAudioOutput>? createAudio = null, IFolderPicker? folderPicker = null,
        IImagePicker? imagePicker = null)
    {
        _createAudio = createAudio;
        _platform = platform;
        _imagePicker = imagePicker;
        Updates = new UpdatesViewModel(settings, new Downloads(), platform);
        Settings = settings;
        _catalog = new GameCatalog(folderPicker);
        // Someone who already has a games folder has been through the first run.
        if (_catalog.Folders.Count > 0) settings.SetupDone = true;
        Art = new ArtService(new ArtStore(), settings);
        _catalog.Changed += () => Art.Attach(_catalog.Games);
        // PSP games draw their text with files of PPSSPP's: fetched as soon as there is such a game.
        void FetchForPsp()
        {
            if (_catalog.Games.Any(g => g.System == "PSP")) _ = Rewind.Core.Updates.PspAssets.EnsureAsync();
        }
        _catalog.Changed += FetchForPsp;
        FetchForPsp();
        Art.Attach(_catalog.Games);
        var account = platform.Cloud;
        _sync = new SyncService(() => account is { IsSignedIn: true } ? account.Store : null, device: platform.DeviceName);
        CloudSync = new CloudSyncViewModel(_sync, _catalog, account);
        var catalog = _catalog;
        var playable = platform.Components.SelectMany(c => c.Systems).ToHashSet();
        Func<GameItem, bool> shown = platform.ShowsUnplayableGames ? _ => true : g => playable.Contains(g.System);
        NavItems = new ObservableCollection<NavItem>
        {
            new("Library",   "M3,3H11V11H3Z M13,3H21V11H13Z M3,13H11V21H3Z M13,13H21V21H13Z",
                new LibraryViewModel(catalog, this, LibraryFilter.All, "Library", "No games to show.", shown)),
            new("Systems",   "M2,8H22V17H2Z M6,10H8V12H10V14H8V16H6V14H4V12H6Z",
                new SystemsViewModel(catalog, this, shown)),
            new("Recent",    "F0 M12,2A10,10 0 1 0 12,22A10,10 0 1 0 12,2Z M11,6H13V11.6L16.6,13.7L15.6,15.4L11,12.7Z",
                new LibraryViewModel(catalog, this, LibraryFilter.Recent, "Recent", "Games you play show up here.", shown)),
            new("Favorites", "M12,2L15,9L22,9.5L16.5,14L18.5,21L12,17L5.5,21L7.5,14L2,9.5L9,9Z",
                new LibraryViewModel(catalog, this, LibraryFilter.Favorites, "Favorites", "Star a game to keep it here.", shown)),
            new("Settings",  "M4,6H20V8H4Z M4,11H20V13H4Z M4,16H20V18H4Z",
                new SettingsViewModel(settings, CloudSync, _bindings, catalog, Updates, platform.Gamepads)),
        };
        _activeNav = NavItems[0];
        Navigate(_activeNav);
        if (settings.CheckUpdates) _ = Updates.CheckAsync();
        foreach (var item in NavItems)
            if (item.Page is LibraryViewModel library) library.CloudSync = CloudSync;
    }

    public AppSettings Settings { get; }
    public UpdatesViewModel Updates { get; }
    public CloudSyncViewModel CloudSync { get; }
    public ArtService Art { get; }
    public ObservableCollection<NavItem> NavItems { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsPlaying))] private object? _currentPage;

    /// <summary>While a game runs, it gets the whole window: the menus step aside.</summary>
    public bool IsPlaying => CurrentPage is PlayerViewModel;

    // Leaving the player page stops the emulation thread.
    partial void OnCurrentPageChanged(object? oldValue, object? newValue) => (oldValue as IDisposable)?.Dispose();

    [RelayCommand]
    private void Navigate(NavItem? item)
    {
        if (item is null) return;
        _activeNav = item;
        _systemPage = null;
        foreach (var n in NavItems) n.IsActive = n == item;
        if (item.Page is LibraryViewModel lib) lib.Refresh();
        CurrentPage = item.Page;
    }

    public void Play(GameItem game, bool fromStart = false)
    {
        _catalog.MarkPlayed(game);
        CurrentPage = new PlayerViewModel(game, this, _bindings, Settings, _createAudio, Updates, _platform.Gamepads, _sync) { Library = () => _catalog.Games, FromStart = fromStart };
    }

    public GameSync SyncFor(GameItem game) => new(game, _sync);

    public void ShowDetails(GameItem game) => CurrentPage = new GameDetailViewModel(game, this, Art, _imagePicker)
    {
        Sync = SyncFor(game),
        CoreKey = Updates.Components.Select(i => i.Component).OfType<Rewind.Core.Updates.CoreComponent>()
            .FirstOrDefault(c => c.Systems.Contains(game.System))?.Key ?? "",
        Remove = () => { _catalog.RemoveMissing(game); ExitGame(); },
        Rename = name => { _catalog.Rename(game, name); Art.Retry(game); },
    };

    public void ExitGame()
    {
        // A game started from a console's page goes back there, not to the list of consoles.
        if (_systemPage is { } page) { page.Refresh(); CurrentPage = page; }
        else Navigate(_activeNav);
    }

    public void ShowSystem(LibraryViewModel page)
    {
        page.CloudSync = CloudSync;
        _systemPage = page;
        CurrentPage = page;
    }

    public void ExitSystem() => Navigate(_activeNav);

    [RelayCommand]
    public void ToggleBigPicture() => Settings.BigPictureMode = !Settings.BigPictureMode;

    /// <summary>Whether a save is still being sent or fetched.</summary>
    public bool IsSending => !_sync.Pending.IsCompleted;

    /// <summary>Ends a running game; done when every save waiting to be sent has been.</summary>
    public Task FinishSyncAsync()
    {
        (CurrentPage as IDisposable)?.Dispose();
        return _sync.Pending;
    }

    /// <summary>Called when the app closes: ends a running game and lets its saves reach the sync folder.</summary>
    public void Shutdown()
    {
        (CurrentPage as IDisposable)?.Dispose();
        _sync.Pending.Wait(TimeSpan.FromSeconds(10));
    }
}
