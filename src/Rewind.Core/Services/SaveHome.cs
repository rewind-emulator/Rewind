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
    /// <returns>
    /// Where saves go from now on, and the move: true once nothing is left behind in the previous place. Until then
    /// the caller keeps remembering it, so a move cut short is taken up again at the next start.
    /// </returns>
    public static (string Saves, Task<bool> Moved) Use(string? chosen, string? previous)
    {
        var saves = chosen is not null && Directory.Exists(chosen) ? chosen : Own;
        SaveStore.SavesFolder = saves;
        Moving = true;
        var moved = _moves.ContinueWith(_ =>
        {
            Move(Own, saves);
            return previous is null || Move(previous, saves);
        }, TaskScheduler.Default);
        _moves = moved;
        moved.ContinueWith(t => { if (t == _moves) Moving = false; }, TaskScheduler.Default);
        return (saves, moved);
    }

    private static Task _moves = Task.CompletedTask; // one after the other

    // Only games' folders are taken: the user's folder may hold other things. A file is only gone from the old
    // place once it is whole in the new one; of two different ones the older stays beside the newer, as ".older".
    // False when something is still there: a drive away, or a file that could not be moved.
    private static bool Move(string from, string to)
    {
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return true;
        if (!Directory.Exists(from)) return false;
        var folders = new Dictionary<string, string>(); // a game's folder here may be named differently there
        try
        {
            var games = Directory.GetDirectories(from).Where(d => Directory.Exists(Path.Combine(d, "states"))
                || Directory.Exists(Path.Combine(d, "core")) || File.Exists(Path.Combine(d, "battery.srm")));
            foreach (var file in games.SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).ToList())
            {
                var name = Path.GetRelativePath(from, file);
                var game = name[..name.IndexOf(Path.DirectorySeparatorChar)];
                if (!folders.TryGetValue(game, out var there)) folders[game] = there = SaveStore.SameGameIn(to, game);
                var target = Path.Combine(to, there + name[game.Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    var written = File.GetLastWriteTimeUtc(file);
                    var other = File.GetLastWriteTimeUtc(target);
                    // Copied last time, and stopped before the old one was deleted.
                    if (written == other && new FileInfo(file).Length == new FileInfo(target).Length) { File.Delete(file); continue; }
                    // Only the last one set aside is kept, so they do not pile up.
                    File.Copy(written > other ? target : file, target + ".older", overwrite: true);
                    if (written <= other) { File.Delete(file); continue; }
                    File.Delete(target);
                }
                // Copy, then name, then delete: stopped anywhere, one whole file is left.
                var part = target + ".part";
                File.Copy(file, part, overwrite: true);
                File.Move(part, target);
                File.Delete(file);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
