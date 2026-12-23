using Rewind.Core.Services;

namespace Rewind.Mobile;

/// <summary>
/// The folder games are read from: Android/data/(the app)/files/Games. The scanner works on plain paths,
/// which Android gives only here, so games picked elsewhere are copied in.
/// </summary>
public sealed class GamesFolder : IFolderPicker
{
    public static string Path => Android.App.Application.Context.GetExternalFilesDir("Games")!.AbsolutePath;
    public Task<string?> PickFolderAsync() => Task.FromResult<string?>(Path);

    /// <returns>How many files were copied.</returns>
    public static async Task<int> ImportAsync()
    {
        var picked = await FilePicker.Default.PickMultipleAsync();
        var count = 0;
        foreach (var file in picked ?? Enumerable.Empty<FileResult?>())
        {
            if (file is null) continue;
            var target = System.IO.Path.Combine(Path, System.IO.Path.GetFileName(file.FileName));
            // Copied under another name first, so a half-copied game is never listed.
            await using (var from = await file.OpenReadAsync())
            await using (var to = File.Create(target + ".part"))
                await from.CopyToAsync(to);
            File.Move(target + ".part", target, true);
            count++;
        }
        return count;
    }
}

/// <summary>Lets the user give a game a picture of their own.</summary>
public sealed class PicturePicker : IImagePicker
{
    public async Task<string?> PickImageAsync()
        => (await FilePicker.Default.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images }))?.FullPath;
}
