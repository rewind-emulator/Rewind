namespace Rewind.Core.Services;

/// <summary>Where one game's saves live on disk.</summary>
public sealed class SaveStore
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rewind");

    public static string SystemFolder => Path.Combine(Root, "system");

    private static string? _saves;
    /// <summary>Where the games' saves are: in the user's games folder once one is chosen (see SaveHome).</summary>
    public static string SavesFolder { get => _saves ?? Path.Combine(Root, "saves"); set => _saves = value; }
    /// <summary>The saves of a data folder: the user's choice for Rewind's own.</summary>
    public static string SavesUnder(string root) => root == Root ? SavesFolder : Path.Combine(root, "saves");

    /// <summary>What a game is called, for the name of its saves folder.</summary>
    public static Func<string, string?> TitleOf { get; set; } = _ => null;

    // The end of a saves folder's name, by which it is found again however the game is renamed.
    private static string Tag(string gameId) => $"[{gameId[..Math.Min(8, gameId.Length)]}]";

    /// <summary>
    /// A game's folder, "Title [1a2b3c4d]". The digits are from the game file's content, so a renamed or moved game
    /// keeps its saves. A folder named by the whole fingerprint, as before, is renamed when first met.
    /// </summary>
    public static string FolderFor(string saves, string gameId)
    {
        var plain = Path.Combine(saves, gameId);
        var tag = Tag(gameId);
        if (Directory.Exists(saves) && Directory.EnumerateDirectories(saves).FirstOrDefault(d => d.EndsWith(tag, StringComparison.Ordinal)) is { } found)
            return found;
        if (TitleOf(gameId) is not { } title) return plain;
        // Shared storage and Windows refuse these in a name.
        var clean = string.Concat(title.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? ' ' : c)).Trim().TrimEnd('.');
        var named = Path.Combine(saves, $"{(clean.Length > 80 ? clean[..80].TrimEnd() : clean)} {tag}");
        if (!Directory.Exists(plain)) return named;
        try { Directory.Move(plain, named); return named; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return plain; }
    }

    /// <summary>The name a folder moved here should take: that of the same game's folder, if there is one.</summary>
    public static string SameGameIn(string saves, string name)
    {
        var tag = name.EndsWith(']') && name.LastIndexOf('[') is var at and >= 0 ? name[at..] : Tag(name);
        var found = Directory.Exists(saves)
            ? Directory.EnumerateDirectories(saves).FirstOrDefault(d => d.EndsWith(tag, StringComparison.Ordinal) || Tag(Path.GetFileName(d)) == tag)
            : null;
        return found is null ? name : Path.GetFileName(found);
    }

    private readonly string _root;
    private readonly string _id;

    /// <param name="gameId">The content fingerprint from the library.</param>
    public SaveStore(string gameId, string? root = null)
    {
        _id = gameId;
        _root = root ?? Root;
        MoveOldLayout();
    }

    /// <summary>Everything this game has saved. Cloud sync copies this folder.</summary>
    public string Folder => FolderFor(SavesUnder(_root), _id);
    /// <summary>Where the core writes files of its own, such as memory cards.</summary>
    public string CoreFolder => Path.Combine(Folder, "core");
    public string BatteryPath => Path.Combine(Folder, "battery.srm");
    /// <summary>The state saved by itself on leaving; the numbered slots start at one.</summary>
    public const int AutoSlot = 0;
    /// <summary>True when the game was left somewhere it can be taken up again.</summary>
    public static bool HasPlace(string gameId) => KeepsPlace && File.Exists(new SaveStore(gameId).StatePath(AutoSlot));
    /// <summary>The user's setting. Off, nothing is offered to be taken up again.</summary>
    public static bool KeepsPlace { get; set; } = true;

    public string StatePath(int slot) => Path.Combine(Folder, "states", $"slot{slot}.state");
    /// <summary>Notes which core build made a state.</summary>
    public string StateBuildPath(int slot) => StatePath(slot) + ".core";

    // Earlier versions kept all games together in saves\ and states\.
    private void MoveOldLayout()
    {
        Move(Path.Combine(SavesUnder(_root), _id + ".srm"), BatteryPath);
        for (var slot = 1; slot <= 5; slot++)
            Move(Path.Combine(_root, "states", $"{_id}.slot{slot}.state"), StatePath(slot));

        static void Move(string from, string to)
        {
            if (!File.Exists(from) || File.Exists(to)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
        }
    }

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
