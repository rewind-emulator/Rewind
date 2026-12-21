using Rewind.Core.Services;
using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

public sealed class DesktopServices : IPlatformServices
{
    public DesktopServices(Action quit) => AppUpdates = new AppUpdater(new WindowsAppInstaller(quit));

    public IReadOnlyList<Component> Components => ComponentCatalog.All;
    public IAppUpdates? AppUpdates { get; }
    public bool ShowsUnplayableGames => true;
}
