using Rewind.Core.Models;

namespace Rewind.Core.Services;

/// <summary>What view-models may ask the shell to do, without knowing any UI types.</summary>
public interface INavigator
{
    void Play(GameItem game);
    void ExitGame();
}
