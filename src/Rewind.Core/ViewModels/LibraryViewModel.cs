using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.ViewModels;

public enum LibraryFilter { All, Recent, Favorites }

public partial class LibraryViewModel : ObservableObject
{
    public const string AllSystems = "All systems";

    private readonly GameCatalog _catalog;
    public CloudSyncViewModel? CloudSync { get; set; }
    private readonly INavigator _nav;
    private readonly LibraryFilter _filter;

    private readonly Func<GameItem, bool> _shown;

    public LibraryViewModel(GameCatalog catalog, INavigator nav, LibraryFilter filter, string title, string emptyText, Func<GameItem, bool> shown, bool isSystemPage = false)
    {
        IsSystemPage = isSystemPage;
        _catalog = catalog;
        _nav = nav;
        _filter = filter;
        _shown = shown;
        Title = title;
        EmptyText = emptyText;
        catalog.Changed += OnCatalogChanged;
        OnCatalogChanged();
    }

    public string Title { get; }
    /// <summary>One console's games, opened from the Systems page.</summary>
    public bool IsSystemPage { get; }
    public string EmptyText { get; }
    public ObservableCollection<string> Systems { get; } = new();
    public GameCatalog Catalog => _catalog;
    public bool HasNoFolders => !IsSystemPage && _filter == LibraryFilter.All && _catalog.Folders.Count == 0;
    public ObservableCollection<GameItem> Games { get; } = new();

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _selectedSystem = AllSystems;

    [NotifyPropertyChangedFor(nameof(CanResume)), NotifyPropertyChangedFor(nameof(PlayText))]
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))]
    private GameItem? _selectedGame;

    /// <summary>The sync button of the selected game.</summary>
    [ObservableProperty] private GameSync? _selectedSync;

    partial void OnSelectedGameChanged(GameItem? value)
    {
        SelectedSync = value is null ? null : _nav.SyncFor(value);
        // A sync may have brought a place to resume from.
        if (SelectedSync is { } sync) sync.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(CanResume)); OnPropertyChanged(nameof(PlayText)); };
    }

    public bool CanResume => SelectedGame is not null && SaveStore.HasPlace(SelectedGame.Id);
    public string PlayText => L.T(CanResume ? "Resume" : "Play");
    [RelayCommand] private void PlayFromStart() { if (SelectedGame is not null) _nav.Play(SelectedGame, fromStart: true); }

    public bool HasSelection => SelectedGame is not null;
    public bool IsEmpty => Games.Count == 0;
    public string CountText => Games.Count == 1 ? L.T("1 game") : L.F("{0} games", Games.Count);

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedSystemChanged(string value) => Refresh();

    private void OnCatalogChanged()
    {
        // Offer only the systems that are really in the library.
        var wanted = _catalog.Games.Where(_shown).Select(g => g.System).Distinct().Order().Prepend(AllSystems).ToList();
        if (!wanted.SequenceEqual(Systems))
        {
            var selected = SelectedSystem;
            Systems.Clear();
            foreach (var s in wanted) Systems.Add(s);
            SelectedSystem = wanted.Contains(selected) ? selected : AllSystems;
            OnPropertyChanged(nameof(SelectedSystem));
        }
        OnPropertyChanged(nameof(HasNoFolders));
        PicksChanged();
        Refresh();
    }

    public void Refresh()
    {
        var q = _catalog.Games.Where(_shown);

        q = _filter switch
        {
            LibraryFilter.Recent => q.Where(g => g.LastPlayed is not null).OrderByDescending(g => g.LastPlayed).Take(8),
            LibraryFilter.Favorites => q.Where(g => g.IsFavorite),
            _ => q.OrderBy(g => g.Title),
        };
        if (SelectedSystem is not (null or AllSystems)) q = q.Where(g => g.System == SelectedSystem);
        if (!string.IsNullOrWhiteSpace(SearchText))
            q = q.Where(g => g.Title.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase));

        var previous = SelectedGame?.RomPath;
        // Filled again only when it differs: emptying a list sends it back to its top.
        var next = q.ToList();
        if (!next.SequenceEqual(Games))
        {
            Games.Clear();
            foreach (var g in next) Games.Add(g);
        }

        Select(Games.FirstOrDefault(g => g.RomPath == previous) ?? Games.FirstOrDefault());

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
    }

    // ---- Choosing several games, to take them off the list ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PickText))] private bool _picking;
    private bool _asked;

    private List<GameItem> Picked => _catalog.Games.Where(g => g.IsPicked).ToList();
    public string PickText => L.T(Picking ? "Cancel" : "Select");
    public int PickedCount => _catalog.Games.Count(g => g.IsPicked);
    public string RemoveText => L.F(_asked ? "Press again to remove {0}" : "Remove ({0})", PickedCount);

    partial void OnPickingChanged(bool value)
    {
        foreach (var g in _catalog.Games) g.IsPicked = false;
        PicksChanged();
    }

    private void PicksChanged()
    {
        _asked = false;
        OnPropertyChanged(nameof(PickedCount));
        OnPropertyChanged(nameof(RemoveText));
    }

    [RelayCommand] private void TogglePicking() => Picking = !Picking;

    [RelayCommand]
    private void Tap(GameItem? game)
    {
        if (!Picking) { Select(game); return; }
        if (game is null) return;
        game.IsPicked = !game.IsPicked;
        PicksChanged();
        // The last mark taken away ends the choosing.
        if (PickedCount == 0) Picking = false;
    }

    /// <summary>Starts choosing, if need be, and marks these.</summary>
    public void Pick(IEnumerable<GameItem> games)
    {
        var wanted = games.ToList();
        Picking = true;
        foreach (var g in wanted) g.IsPicked = true;
        PicksChanged();
    }

    public void Remove(GameItem game) => _catalog.Remove(new[] { game });

    [RelayCommand]
    private void PickMissing()
    {
        foreach (var g in Games.Where(g => g.IsMissing)) g.IsPicked = true;
        PicksChanged();
    }

    public void RemovePicked()
    {
        var picked = Picked;
        Picking = false;
        if (picked.Count > 0) _catalog.Remove(picked);
    }

    // The desktop asks by wanting a second press.
    [RelayCommand]
    private void ConfirmRemove()
    {
        if (PickedCount == 0) return;
        if (_asked) { RemovePicked(); return; }
        _asked = true;
        OnPropertyChanged(nameof(RemoveText));
    }

    [RelayCommand]
    private void Select(GameItem? game)
    {
        // Game objects are shared between the Library/Recent/Favorites pages, so clear all marks first.
        foreach (var g in _catalog.Games) g.IsSelected = false;
        SelectedGame = game;
        if (game is not null) game.IsSelected = true;
    }

    [RelayCommand]
    private void Play()
    {
        if (SelectedGame is not null) _nav.Play(SelectedGame);
    }

    [RelayCommand] private void Back() => _nav.ExitSystem();

    [RelayCommand] private void ToggleBigPicture() => _nav.ToggleBigPicture();

    [RelayCommand]
    private void ShowDetails()
    {
        if (SelectedGame is not null) _nav.ShowDetails(SelectedGame);
    }

    [RelayCommand]
    private void ToggleFavorite()
    {
        if (SelectedGame is null) return;
        SelectedGame.IsFavorite = !SelectedGame.IsFavorite;
        if (_filter == LibraryFilter.Favorites) Refresh();
    }
}
