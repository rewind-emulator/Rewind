using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Art;
using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.ViewModels;

/// <summary>A game's own page. Today it shows play time; per-game settings will live here too.</summary>
public partial class GameDetailViewModel : ObservableObject
{
    private readonly INavigator _nav;
    private readonly ArtService? _art;
    private readonly IImagePicker? _imagePicker;

    public GameDetailViewModel(GameItem game, INavigator nav, ArtService? art = null, IImagePicker? imagePicker = null)
    {
        Game = game;
        _name = game.Title;
        _nav = nav;
        _art = art;
        _imagePicker = imagePicker;
    }

    public GameItem Game { get; }
    private readonly GameSync? _gameSync;
    public GameSync? Sync
    {
        get => _gameSync;
        // A sync may have brought a place to resume from.
        init
        {
            _gameSync = value;
            if (value is not null) value.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(CanResume)); OnPropertyChanged(nameof(PlayText)); };
        }
    }
    /// <summary>The core that plays this game's console; empty when none does.</summary>
    public string CoreKey { get; init; } = "";
    public bool CanChooseCover => _art is not null && _imagePicker is not null;

    public bool CanResume => SaveStore.HasPlace(Game.Id);
    public string PlayText => L.T(CanResume ? "Resume" : "Play");
    /// <summary>Takes a game whose file is gone off the list.</summary>
    public Action? Remove { get; init; }

    /// <summary>Saves a new name for the game.</summary>
    public Action<string>? Rename { get; init; }
    [ObservableProperty] private string _name;

    [RelayCommand]
    private void SaveName()
    {
        Rename?.Invoke(Name);
        Name = Game.Title;
    }

    [RelayCommand] private void Play() => _nav.Play(Game);
    [RelayCommand] private void PlayFromStart() => _nav.Play(Game, fromStart: true);
    [RelayCommand] private void RemoveFromList() => Remove?.Invoke();
    [RelayCommand] private void Back() => _nav.ExitGame();
    [RelayCommand] private void ToggleFavorite() => Game.IsFavorite = !Game.IsFavorite;
    [RelayCommand] private void ResetCover() => _art?.ResetCover(Game);

    [RelayCommand]
    private async Task ChangeCoverAsync()
    {
        if (_art is null || _imagePicker is null) return;
        if (await _imagePicker.PickImageAsync() is not { } path) return;
        try { _art.SetCover(Game, path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L.F("Could not use that picture: {0}", e.Message); }
    }

    [ObservableProperty] private string? _error;
}
