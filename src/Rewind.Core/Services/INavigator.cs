using Rewind.Core.Models;

namespace Rewind.Core.Services;

/// <summary>What view-models may ask the shell to do, without knowing any UI types.</summary>
public interface INavigator
{
    void Play(GameItem game, bool fromStart = false);
    /// <summary>Opens the game's own page: its picture, play time and, later, its settings.</summary>
    void ShowDetails(GameItem game);
    /// <summary>The sync button of one game.</summary>
    ViewModels.GameSync SyncFor(GameItem game);
    void ExitGame();
    /// <summary>Opens the games of one console.</summary>
    void ShowSystem(ViewModels.LibraryViewModel page);
    /// <summary>Back from a console's games to the list of consoles.</summary>
    void ExitSystem();
    /// <summary>Goes in or out of Big Picture, the full-screen mode made for a controller.</summary>
    void ToggleBigPicture();
}
