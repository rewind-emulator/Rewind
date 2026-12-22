using Rewind.Core.Input;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

public sealed class DesktopServices : IPlatformServices
{
    public DesktopServices(Action quit) => AppUpdates = new AppUpdater(new WindowsAppInstaller(quit));

    public IReadOnlyList<Component> Components => ComponentCatalog.All;
    public IAppUpdates? AppUpdates { get; }
    public IGamepads? Gamepads { get; } = new SdlGamepads();
    public ICloudAccount? Cloud { get; } = new GoogleAccount();
    public bool ShowsUnplayableGames => true;
}
