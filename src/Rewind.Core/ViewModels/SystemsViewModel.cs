using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Library;
using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.ViewModels;

/// <summary>One console that has games in the library.</summary>
public sealed record SystemTile(string Name, int Count, string Color)
{
    public string CountText => Count == 1 ? L.T("1 game") : L.F("{0} games", Count);
}

/// <summary>The consoles of the library; choosing one opens the library with only its games.</summary>
public partial class SystemsViewModel : ObservableObject
{
    private readonly GameCatalog _catalog;
    private readonly INavigator _nav;
    private readonly Func<GameItem, bool> _shown;
    private readonly Dictionary<string, LibraryViewModel> _pages = new();

    public SystemsViewModel(GameCatalog catalog, INavigator nav, Func<GameItem, bool> shown)
    {
        _catalog = catalog;
        _nav = nav;
        _shown = shown;
        catalog.Changed += Refresh;
        Refresh();
    }

    public ObservableCollection<SystemTile> Systems { get; } = new();
    public bool IsEmpty => Systems.Count == 0;

    public void Refresh()
    {
        var wanted = _catalog.Games.Where(_shown)
            .GroupBy(g => g.System)
            .OrderBy(g => g.Key)
            .Select(g => new SystemTile(g.Key, g.Count(), GameSystems.Find(g.Key)?.Color ?? "#444C5C"))
            .ToList();
        if (wanted.SequenceEqual(Systems)) return;
        Systems.Clear();
        foreach (var tile in wanted) Systems.Add(tile);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void Open(SystemTile? tile)
    {
        if (tile is null) return;
        var name = tile.Name;
        // One page per console, kept: each listens to the catalogue for as long as the app runs.
        if (!_pages.TryGetValue(name, out var page))
            _pages[name] = page = new LibraryViewModel(_catalog, _nav, LibraryFilter.All, name, "No games for this console.",
                g => g.System == name && _shown(g), isSystemPage: true);
        page.Refresh();
        _nav.ShowSystem(page);
    }
}
