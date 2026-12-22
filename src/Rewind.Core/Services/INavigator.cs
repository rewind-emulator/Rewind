using Rewind.Core.Models;

namespace Rewind.Core.Services;

/// <summary>What view-models may ask the shell to do, without knowing any UI types.</summary>
public interface INavigator
{
    void Play(GameItem game);
    /// <summary>Opens the game's own page: its picture, play time and, later, its settings.</summary>
    void ShowDetails(GameItem game);
    void ExitGame();
    /// <summary>Goes in or out of Big Picture, the full-screen mode made for a controller.</summary>
    void ToggleBigPicture();
}
