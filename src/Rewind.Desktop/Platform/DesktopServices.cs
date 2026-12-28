using Rewind.Core.Input;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

public sealed class DesktopServices : IPlatformServices
{
    // Releases only carry a Windows installer so far.
    public DesktopServices(Action quit)
        => AppUpdates = OperatingSystem.IsWindows() ? new AppUpdater(new WindowsAppInstaller(quit)) : null;

    // The separate emulators (Xbox, Xbox 360) are only set up for Windows builds.
    public IReadOnlyList<Component> Components { get; } = OperatingSystem.IsWindows() ? ComponentCatalog.All
        : ComponentCatalog.All.Where(c => c is not ExternalEmulator).ToList();
    public IAppUpdates? AppUpdates { get; }
    public IGamepads? Gamepads { get; } = new SdlGamepads();
    public ICloudAccount? Cloud { get; } = new GoogleAccount();
    public bool ShowsUnplayableGames => true;
}
