using Rewind.Core.Input;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Core.Services;

/// <summary>What this kind of device can do. Each app (desktop, mobile) supplies its own.</summary>
public interface IPlatformServices
{
    /// <summary>Everything that can run games here.</summary>
    IReadOnlyList<Component> Components { get; }
    /// <summary>Null where a store updates the app.</summary>
    IAppUpdates? AppUpdates { get; }
    IGamepads? Gamepads { get; }
    ICloudAccount? Cloud { get; }
    /// <summary>False hides games this device cannot run.</summary>
    bool ShowsUnplayableGames { get; }
}
