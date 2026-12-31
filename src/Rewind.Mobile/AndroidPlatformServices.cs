using Rewind.Core.Input;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;
using Rewind.Mobile.Player;

namespace Rewind.Mobile;

/// <summary>What a phone can do. Games whose core is not in the app are still listed.</summary>
public sealed class AndroidPlatformServices : IPlatformServices
{
    public AndroidGamepads Pads { get; } = new();
    public IReadOnlyList<Component> Components { get; } = BundledCore.Present();
    public IAppUpdates? AppUpdates => null; // the store updates the app
    public IGamepads? Gamepads => Pads;
    public ICloudAccount? Cloud { get; } = new AndroidGoogleAccount();
    public string? DeviceName => Android.OS.Build.Model;
    public bool ShowsUnplayableGames => true;
}
