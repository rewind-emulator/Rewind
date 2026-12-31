namespace Rewind.Core.Services;

/// <summary>
/// Saves are kept in Rewind's data folder, or in a folder the user chooses. While the chosen folder's drive is away
/// they stay in the data folder, and are moved over when it is back.
/// </summary>
public static class SaveHome
{
    private static string Own => Path.Combine(SaveStore.Root, "saves");

    /// <summary>True while saves are on their way from one folder to another: no game starts meanwhile.</summary>
    public static bool Moving { get; private set; }

    /// <summary>
    /// Saves go to the chosen folder from now on, and earlier ones are moved there, off the screen's thread: a
    /// gigabyte of states takes a while.
    /// </summary>
    /// <param name="chosen">The user's folder; null for Rewind's own.</param>
    /// <param name="previous">Where saves went last time.</param>
    /// <returns>Where saves go from now on, and the move.</returns>
    public static (string Saves, Task Moved) Use(string? chosen, string? previous)
    {
        var saves = chosen is not null && Directory.Exists(chosen) ? chosen : Own;
        SaveStore.SavesFolder = saves;
        // A chosen folder that is only away (an unplugged drive) is left alone.
        if (saves == Own && (previous is null || !Directory.Exists(previous))) return (saves, Task.CompletedTask);

        Moving = true;
        _moves = _moves.ContinueWith(_ =>
        {
            Move(Own, saves);
            if (previous is not null) Move(previous, saves);
        }, TaskScheduler.Default);
        var moved = _moves.ContinueWith(t => { if (t == _moves) Moving = false; }, TaskScheduler.Default);
        return (saves, moved);
    }

    private static Task _moves = Task.CompletedTask; // one after the other

    // Only games' folders are taken: the user's folder may hold other things. A file is only gone from the old
    // place once it is whole in the new one; of two different ones the older is kept under saves-moved.
    private static void Move(string from, string to)
    {
        if (!Directory.Exists(from) || string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return;
        var older = Path.Combine(SaveStore.Root, "saves-moved", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            var games = Directory.GetDirectories(from).Where(d => Directory.Exists(Path.Combine(d, "states"))
                || Directory.Exists(Path.Combine(d, "core")) || File.Exists(Path.Combine(d, "battery.srm")));
            foreach (var file in games.SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).ToList())
            {
                var name = Path.GetRelativePath(from, file);
                var target = Path.Combine(to, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    var newer = File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(target);
                    var kept = Path.Combine(older, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                    File.Move(newer ? target : file, kept);
                    if (!newer) continue;
                }
                // Within one drive this only renames. Across drives it copies first; a part left by a stop is redone.
                var part = target + ".part";
                File.Move(file, part, overwrite: true);
                File.Move(part, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the rest next time
    }
}
