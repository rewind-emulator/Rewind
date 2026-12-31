using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Widget;
using Rewind.Core.Services;
using Environment = Android.OS.Environment;

namespace Rewind.Mobile;

/// <summary>
/// The user picks the folder their games are in, anywhere on the phone or the memory card. The scanner and the
/// cores open files by plain path, so Android has to give the app access to all files first.
/// </summary>
public sealed class GamesFolder : IFolderPicker
{
    /// <summary>The folder earlier versions chose by themselves, inside Android/data.</summary>
    public static string OldDefault => Android.App.Application.Context.GetExternalFilesDir("Games")!.AbsolutePath;

    public async Task<string?> PickFolderAsync()
    {
        if (Platform.CurrentActivity is not MainActivity activity || !await AllowFilesAsync(activity)) return null;
        var result = await activity.StartForResultAsync(new Intent(Intent.ActionOpenDocumentTree));
        if (result?.Data is not { } tree) return null;
        var path = ToPath(tree);
        if (path is null || !Directory.Exists(path))
        {
            Toast.MakeText(activity, L.T("Pick a folder in the phone's storage or on the memory card."), ToastLength.Long)!.Show();
            return null;
        }
        return path;
    }

    private static async Task<bool> AllowFilesAsync(MainActivity activity)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            return await Permissions.RequestAsync<Permissions.StorageWrite>() == PermissionStatus.Granted;
        if (Environment.IsExternalStorageManager) return true;

        Toast.MakeText(activity, L.T("Turn on access to files for Rewind, then come back."), ToastLength.Long)!.Show();
        var screen = new Intent(Settings.ActionManageAppAllFilesAccessPermission,
            Android.Net.Uri.Parse($"package:{activity.PackageName}"));
        await activity.OpenAndWaitAsync(screen);
        return Environment.IsExternalStorageManager;
    }

    /// <summary>"primary:Roms" or "1A2B-3C4D:Roms", as the folder chooser names a folder, to its path.</summary>
    private static string? ToPath(Android.Net.Uri tree)
    {
        var id = DocumentsContract.GetTreeDocumentId(tree);
        if (id is null) return null;
        if (id.StartsWith("raw:")) return id[4..];
        if (id == "downloads") return Environment.GetExternalStoragePublicDirectory(Environment.DirectoryDownloads)!.AbsolutePath;
        if (tree.Authority != "com.android.externalstorage.documents") return null;

        var parts = id.Split(':', 2);
        var root = parts[0] switch
        {
            "primary" => Environment.ExternalStorageDirectory!.AbsolutePath,
            "home" => Environment.GetExternalStoragePublicDirectory(Environment.DirectoryDocuments)!.AbsolutePath,
            var card => "/storage/" + card,
        };
        return parts.Length > 1 && parts[1].Length > 0 ? System.IO.Path.Combine(root, parts[1]) : root;
    }
}

/// <summary>Lets the user give a game a picture of their own.</summary>
public sealed class PicturePicker : IImagePicker
{
    public async Task<string?> PickImageAsync()
        => (await FilePicker.Default.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images }))?.FullPath;
}
