using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Library;
using Rewind.Core.Models;

namespace Rewind.Core.Services;

/// <summary>Asks the user for a folder. Each platform head supplies its own.</summary>
public interface IFolderPicker
{
    Task<string?> PickFolderAsync();
}

/// <summary>Asks the user for a picture file. Each platform head supplies its own.</summary>
public interface IImagePicker
{
    Task<string?> PickImageAsync();
}

/// <summary>
/// The game library: the folders the user chose and the games found in them, saved in library.json.
/// Create and use it on the UI thread; only the scan itself runs in the background.
/// </summary>
public sealed partial class GameCatalog : ObservableObject
{
    private sealed record Saved(List<string> Folders, List<LibraryEntry> Games, string? Saves = null, string? SavesAt = null, string? Bios = null);

    private static string FilePath => Path.Combine(SaveStore.Root, "library.json");

    private readonly IFolderPicker? _picker;
    private readonly LibraryWatcher _watcher = new();
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private List<string> _folders = new();
    private List<LibraryEntry> _entries = new();
    private bool _scanAgain;
    private string? _saves, _savesAt, _bios;

    public GameCatalog(IFolderPicker? picker)
    {
        _picker = picker;
        Load();
        SaveStore.TitleOf = id => _entries.FirstOrDefault(e => e.Id == id) is { } game ? game.CustomTitle ?? game.Title : null;
        UseHome();
        Publish();
        _watcher.Changed += () => _ui?.Post(_ => _ = ScanAsync(), null);
        _watcher.Watch(_folders);
        _ = ScanAsync();
    }

    public IReadOnlyList<GameItem> Games { get; private set; } = Array.Empty<GameItem>();
    public IReadOnlyList<string> Folders => _folders;

    /// <summary>The user's own folder for saves; null while Rewind keeps them itself.</summary>
    public string? SavesFolder => _saves;
    /// <summary>A folder of console files (BIOS, firmware) the user pointed to.</summary>
    public string? BiosFolder => _bios;

    [RelayCommand]
    private async Task ChooseSavesFolderAsync()
    {
        if (_picker is not null && await _picker.PickFolderAsync() is { } folder) UseSaves(folder);
    }

    [RelayCommand]
    private void ResetSavesFolder() => UseSaves(null);

    private void UseSaves(string? folder)
    {
        if (SaveHome.Moving) return; // one move at a time
        _saves = folder;
        UseHome();
        Save();
        Changed?.Invoke();
    }

    [RelayCommand]
    private async Task ChooseBiosFolderAsync()
    {
        if (_picker is null || await _picker.PickFolderAsync() is not { } folder) return;
        _bios = folder;
        Save();
        Changed?.Invoke();
        await ScanAsync(); // takes the files from it
    }

    // The new place is noted only once the old one is empty. Carries on on the screen's thread.
    private async Task RememberAsync(string saves, Task<bool> moved)
    {
        if (await moved && saves != _savesAt)
        {
            _savesAt = saves;
            Save();
        }
        Changed?.Invoke();
    }

    // Folders from before were named by the fingerprint alone.
    private void NameSaveFolders()
    {
        foreach (var id in _entries.Select(e => e.Id).Distinct()) SaveStore.FolderFor(SaveStore.SavesFolder, id);
    }

    private void UseHome()
    {
        var (saves, moved) = SaveHome.Use(_saves, _savesAt);
        _ = RememberAsync(saves, moved);
    }

    /// <summary>Raised on the UI thread when the games or folders change.</summary>
    public event Action? Changed;

    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _statusText = "";

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_picker is null || await _picker.PickFolderAsync() is not { } folder) return;
        if (_folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        _folders = _folders.Append(folder).ToList();
        FoldersChanged();
        await ScanAsync();
    }

    [RelayCommand]
    private async Task RemoveFolderAsync(string folder)
    {
        _folders = _folders.Where(f => f != folder).ToList();
        FoldersChanged();
        await ScanAsync();
    }

    private void FoldersChanged()
    {
        _watcher.Watch(_folders);
        Save();
        Changed?.Invoke();
    }

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (IsScanning) { _scanAgain = true; return; }
        IsScanning = true;
        try
        {
            do
            {
                _scanAgain = false;
                StatusText = L.T("Scanning…");
                var folders = _folders.ToList();
                var known = _entries.ToList();
                var apart = new[] { _saves, _bios }.OfType<string>().ToArray(); // no games in these
                var result = await Task.Run(() => LibraryScanner.Scan(folders, known, apart));
                if (_scanAgain) continue; // the folders changed meanwhile
                var bios = await Task.Run(() => BiosImporter.Import(folders, biosFolder: _bios));

                // Favorites and play dates may have changed while the scan ran.
                var current = _entries.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
                var merged = result.Games.Select(e => current.TryGetValue(e.Path, out var now)
                    ? e with { Favorite = now.Favorite, LastPlayed = now.LastPlayed, CustomTitle = now.CustomTitle, Removed = now.Removed } : e).ToList();
                merged = LibraryScanner.DropReplaced(merged);

                var changed = !merged.SequenceEqual(_entries);
                _entries = merged;
                if (changed) { Save(); Publish(); }
                else Changed?.Invoke(); // the list of what was found
                StatusText = result.Notice();
                if (!SaveHome.Moving) NameSaveFolders();
                if (bios.Count > 0) StatusText = L.F("BIOS files found next to your games: {0}.", bios.Count) + " " + StatusText;
            } while (_scanAgain);
        }
        catch (Exception e)
        {
            StatusText = L.F("Scan failed: {0}", e.Message);
        }
        finally { IsScanning = false; }
    }

    /// <summary>Games on the list whose file is gone.</summary>
    public int MissingCount => _entries.Count(e => e.IsMissing && !e.Removed);

    /// <summary>Takes every game whose file is gone off the list. Their saves stay on disk.</summary>
    public void RemoveMissing() => Drop(e => e.IsMissing);

    /// <summary>Takes one missing game off the list.</summary>
    public void RemoveMissing(GameItem game) => Drop(e => e.IsMissing && e.Path == game.RomPath);

    /// <summary>
    /// Takes games off the list. No file or save is deleted: a game whose file is there is remembered as removed,
    /// so that the next scan does not bring it back.
    /// </summary>
    public void Remove(IEnumerable<GameItem> games)
    {
        var paths = games.Select(g => g.RomPath).ToHashSet();
        _entries.RemoveAll(e => paths.Contains(e.Path) && e.IsMissing && !File.Exists(e.Path));
        _entries = _entries.Select(e => paths.Contains(e.Path) ? e with { Removed = true } : e).ToList();
        Save();
        Publish();
    }

    public int RemovedCount => _entries.Count(e => e.Removed);

    public void RestoreRemoved()
    {
        _entries = _entries.Select(e => e with { Removed = false }).ToList();
        Save();
        Publish();
    }

    private void Drop(Predicate<LibraryEntry> gone)
    {
        // A file that has come back since the last scan is not gone after all.
        if (_entries.RemoveAll(e => gone(e) && !File.Exists(e.Path)) == 0) return;
        Save();
        Publish();
    }

    private void Publish()
    {
        var games = _entries.Where(e => !e.Removed).Select(entry =>
        {
            var item = new GameItem(entry.CustomTitle ?? entry.Title, entry.System, GameSystems.Find(entry.System)?.Color ?? "#495057",
                0, entry.LastPlayed?.ToLocalTime(), entry.Favorite, SyncState.None)
            { RomPath = entry.Path, Id = entry.Id, IsMissing = entry.IsMissing, TitleId = entry.TitleId };
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameItem.IsFavorite)) Update(item, x => x with { Favorite = item.IsFavorite });
            };
            return item;
        }).ToList();

        Games = games;
        Changed?.Invoke();
    }

    /// <summary>Gives a game the user's own name; an empty one goes back to the file's.</summary>
    public void Rename(GameItem game, string name)
    {
        var i = _entries.FindIndex(e => e.Path == game.RomPath);
        if (i < 0) return;
        var custom = name.Trim();
        _entries[i] = _entries[i] with { CustomTitle = custom.Length == 0 || custom == _entries[i].Title ? null : custom };
        game.Title = _entries[i].CustomTitle ?? _entries[i].Title;
        Save();
        Changed?.Invoke();
    }

    public void MarkPlayed(GameItem game)
    {
        game.LastPlayed = DateTime.Now;
        Update(game, x => x with { LastPlayed = DateTime.UtcNow });
    }

    private void Update(GameItem game, Func<LibraryEntry, LibraryEntry> change)
    {
        var i = _entries.FindIndex(e => e.Path == game.RomPath);
        if (i < 0) return;
        _entries[i] = change(_entries[i]);
        Save();
    }

    private void Load()
    {
        try
        {
            if (SaveStore.Read(FilePath) is not { } data) return;
            if (JsonSerializer.Deserialize<Saved>(data) is not { } saved) return;
            _folders = saved.Folders;
            (_saves, _savesAt, _bios) = (saved.Saves, saved.SavesAt, saved.Bios);
            // A version that put saves into the games folder by itself: that stays the choice.
            if (_saves is null && _savesAt is not null && Path.GetFileName(_savesAt) == "Saves") _saves = _savesAt;
            // A list saved by an earlier version may name consoles that are no longer played.
            _entries = saved.Games.Where(e => GameSystems.Find(e.System) is not null)
                .Select(e => e with { Title = GameIdentifier.WithoutDumpMarks(e.Title) }).ToList();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            StatusText = L.T("The saved library could not be read; scan your folders again.");
        }
    }

    private void Save()
    {
        try { SaveStore.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(new Saved(_folders, _entries, _saves, _savesAt, _bios))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StatusText = L.F("Could not save the library: {0}", e.Message); }
    }
}
