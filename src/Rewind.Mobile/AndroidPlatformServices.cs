using Rewind.Core.Input;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Mobile;

/// <summary>What a phone can do. No cores yet, so every game is listed until there are some to hide them by.</summary>
public sealed class AndroidPlatformServices : IPlatformServices
{
    public IReadOnlyList<Component> Components => Array.Empty<Component>();
    public IAppUpdates? AppUpdates => null; // the store updates the app
    public IGamepads? Gamepads => null;
    public ICloudAccount? Cloud => null;
    public bool ShowsUnplayableGames => true;
}
