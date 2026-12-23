using Rewind.Core.Services;

namespace Rewind.Mobile;

/// <summary>
/// The folder games are read from for now: Android/data/(the app)/files/Games. Choosing any folder needs
/// Android's storage framework, which the scanner does not speak yet.
/// </summary>
public sealed class GamesFolder : IFolderPicker
{
    public static string Path => Android.App.Application.Context.GetExternalFilesDir("Games")!.AbsolutePath;
    public Task<string?> PickFolderAsync() => Task.FromResult<string?>(Path);
}
