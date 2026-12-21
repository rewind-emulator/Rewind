namespace Rewind.Core.Services;

/// <summary>Where one game's saves live on disk. Cloud sync will work on this folder.</summary>
public sealed class SaveStore
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rewind");

    public static string SystemFolder => Path.Combine(Root, "system");

    private readonly string _name;

    /// <param name="gameId">The content fingerprint from the library.</param>
    public SaveStore(string gameId) => _name = gameId;

    public string SaveFolder => Path.Combine(Root, "saves");
    public string BatteryPath => Path.Combine(SaveFolder, _name + ".srm");
    public string StatePath(int slot) => Path.Combine(Root, "states", $"{_name}.slot{slot}.state");

    public static byte[]? Read(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;

    /// <summary>Writes to a temporary file first, so a crash never leaves a half-written save.</summary>
    public static void Write(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}
