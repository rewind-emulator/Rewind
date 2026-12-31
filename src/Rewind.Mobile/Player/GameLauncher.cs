using Rewind.Core.Services;
using Android.Content;
using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Player;

/// <summary>Joins the pages to the game screen, which is an Android screen of its own.</summary>
public static class GameLauncher
{
    private static MainViewModel? _main;

    public static AndroidGamepads Pads { get; private set; } = null!;
    public static MainViewModel? Main => _main;
    public static PlayerViewModel? Current => _main?.CurrentPage as PlayerViewModel;

    /// <summary>A game was left.</summary>
    public static event Action? Closed;

    public static void Use(MainViewModel main, AndroidGamepads pads) => (_main, Pads) = (main, pads);

    public static Rewind.Core.Updates.CoreComponent? CoreFor(string system)
        => _main?.Updates.Components.Select(i => i.Component).OfType<Rewind.Core.Updates.CoreComponent>()
            .FirstOrDefault(c => c.Systems.Contains(system));

    /// <returns>Null when the game started, otherwise why it did not.</returns>
    public static string? Play(GameItem game, bool resume = false)
    {
        if (_main is null) return L.T("The app is not ready.");
        _main.Play(game);
        if (Current is not { CanControl: true } player)
        {
            var problem = Current?.ScreenMessage ?? L.T("The game could not start.");
            _main.ExitGame();
            return problem;
        }
        if (player.Runner is { } runner) (runner.ResumeOnStart, runner.SaveOnExit) = (resume && _main.Settings.SaveOnExit, _main.Settings.SaveOnExit);
        var activity = Platform.CurrentActivity!;
        activity.StartActivity(new Intent(activity, typeof(PlayerActivity)));
        return null;
    }

    public static void Close()
    {
        if (Current is null) return;
        _main!.ExitGame(); // ends the emulation and writes the last save
        Pads.Release();
        Closed?.Invoke();
    }

    public static async Task ChangeCoverAsync(GameItem game)
    {
        if (_main is null) return;
        await new GameDetailViewModel(game, _main, _main.Art, new PicturePicker()).ChangeCoverCommand.ExecuteAsync(null);
    }
}
