using System.IO.Compression;
using Rewind.Core.Services;

namespace Rewind.Core.Updates;

/// <summary>
/// PPSSPP's fonts and other files of its own. Without them the text of many PSP games is simply not drawn. They
/// come from the libretro server the cores come from, once.
/// </summary>
public static class PspAssets
{
    private const string Url = "https://buildbot.libretro.com/assets/system/PPSSPP.zip";

    private static readonly object Gate = new();
    private static Task? _fetching;

    private static string Folder => Path.Combine(SaveStore.SystemFolder, "PPSSPP");

    public static bool Present => File.Exists(Path.Combine(Folder, "ppge_atlas.zim"));

    /// <summary>Fetches them unless they are there or on their way. A failure is tried again the next time.</summary>
    public static Task EnsureAsync()
    {
        lock (Gate)
        {
            if (Present) return Task.CompletedTask;
            if (_fetching is null || _fetching.IsCompleted) _fetching = Task.Run(FetchAsync);
            return _fetching;
        }
    }

    private static async Task FetchAsync()
    {
        var zip = Path.Combine(SaveStore.SystemFolder, "PPSSPP.zip.part");
        var unpacked = Folder + ".part";
        try
        {
            Directory.CreateDirectory(SaveStore.SystemFolder);
            await new Downloads().FileAsync(Url, zip);
            if (Directory.Exists(unpacked)) Directory.Delete(unpacked, recursive: true);
            ZipFile.ExtractToDirectory(zip, unpacked); // refuses names that would land outside
            // All or nothing: a folder that is there is a complete one.
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            var inner = Path.Combine(unpacked, "PPSSPP");
            Directory.Move(Directory.Exists(inner) ? inner : unpacked, Folder);
            if (Directory.Exists(unpacked)) Directory.Delete(unpacked, recursive: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            or OperationCanceledException or InvalidDataException)
        {
            Console.WriteLine($"RewindPsp: the fonts could not be fetched. {e.Message}");
        }
        finally
        {
            try { File.Delete(zip); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
