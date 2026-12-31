using Rewind.Core.Services;
using System.Security.Cryptography;

namespace Rewind.Core.Library;

/// <summary>A game as remembered between runs.</summary>
public sealed record LibraryEntry
{
    public required string Path { get; init; }
    public required string System { get; init; }
    public required string Title { get; init; }
    /// <summary>The name the user gave the game, shown instead of the one read from the file.</summary>
    public string? CustomTitle { get; init; }
    /// <summary>Identifies the content, so saves follow the game across renames and devices.</summary>
    public required string Id { get; init; }
    public long Size { get; init; }
    public long ModifiedAt { get; init; }
    public DateTime AddedAt { get; init; }
    public bool IsMissing { get; init; }
    /// <summary>Taken off the list by the user; the file is left alone and scans do not bring it back.</summary>
    public bool Removed { get; init; }
    public bool Favorite { get; init; }
    public DateTime? LastPlayed { get; init; }
    /// <summary>Xbox and Xbox 360: found inside the game.</summary>
    public string? TitleId { get; init; }
    /// <summary>Entries saved by an older version lack things newer ones read, so they are read again once.</summary>
    public int Schema { get; init; }
}

/// <param name="Unrecognized">Disc images whose console could not be told.</param>
/// <param name="Damaged">Files that could not be read.</param>
/// <param name="Archives">How many .7z and .rar files were passed over; they are not opened.</param>
public sealed record ScanResult(List<LibraryEntry> Games, List<string> Unrecognized, List<string> Damaged, int Archives)
{
    /// <summary>What was left out and why, naming the files; empty when nothing was.</summary>
    public string Notice()
    {
        static string Names(List<string> paths) => string.Join(", ", paths.Take(3).Select(Path.GetFileName))
            + (paths.Count > 3 ? " " + L.F("and {0} more", paths.Count - 3) : "");
        var parts = new List<string>();
        if (Damaged.Count > 0) parts.Add(L.F("Damaged or incomplete: {0}.", Names(Damaged)));
        if (Unrecognized.Count > 0) parts.Add(L.F("Console unknown (put in a folder named after it): {0}.", Names(Unrecognized)));
        if (Archives > 0) parts.Add(L.F(".7z or .rar files skipped: {0}. Extract them to play.", Archives));
        return string.Join(" ", parts);
    }
}

/// <summary>Walks the library folders. Only new or changed files are opened.</summary>
public static class LibraryScanner
{
    private const int CurrentSchema = 1;
    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = true };

    public static ScanResult Scan(IReadOnlyList<string> folders, IReadOnlyList<LibraryEntry> known, IReadOnlyList<string>? apart = null)
    {
        var cached = known.GroupBy(g => g.Path, StringComparer.OrdinalIgnoreCase)
                          .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, LibraryEntry>(StringComparer.OrdinalIgnoreCase);
        var unrecognized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var damaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var archives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in folders.Where(Directory.Exists))
        foreach (var (path, game) in Candidates(root, apart ?? Array.Empty<string>()))
        {
            if (found.ContainsKey(path)) continue;
            cached.TryGetValue(path, out var old);
            try
            {
                var file = new FileInfo(path);
                if (old is { Schema: >= CurrentSchema } && old.Size == file.Length && old.ModifiedAt == file.LastWriteTimeUtc.Ticks)
                {
                    found[path] = old with { IsMissing = false };
                    continue;
                }

                var identified = game ?? GameIdentifier.Identify(path, root);
                if (identified is null)
                {
                    if (System.IO.Path.GetExtension(path).ToLowerInvariant() is ".7z" or ".rar") archives.Add(path);
                    if (System.IO.Path.GetExtension(path).ToLowerInvariant() is ".iso" or ".chd" or ".cue" or ".rvz" or ".cso")
                        unrecognized.Add(path);
                    continue;
                }

                var name = game is null ? System.IO.Path.GetFileNameWithoutExtension(path) : GameFolderName(path);
                found[path] = new LibraryEntry
                {
                    Path = path,
                    System = identified.System,
                    Title = identified.Title ?? GameIdentifier.TitleFromName(name),
                    Id = Fingerprint(ContentFile(path)),
                    Size = file.Length,
                    ModifiedAt = file.LastWriteTimeUtc.Ticks,
                    AddedAt = old?.AddedAt ?? DateTime.UtcNow,
                    Favorite = old?.Favorite ?? false,
                    LastPlayed = old?.LastPlayed,
                    CustomTitle = old?.CustomTitle,
                    Removed = old?.Removed ?? false,
                    TitleId = identified.TitleId,
                    Schema = CurrentSchema,
                };
            }
            catch (Exception e) when (IsBroken(e))
            {
                // A broken or locked file is skipped. If we knew it already, keep what we knew.
                if (old is not null) found[path] = old with { IsMissing = false };
                else damaged.Add(path);
            }
        }

        // Games that are gone stay as "missing", unless they moved or their folder was removed.
        var fresh = found.Values.Where(g => !cached.ContainsKey(g.Path)).ToList();
        foreach (var old in cached.Values)
        {
            if (found.ContainsKey(old.Path) || File.Exists(old.Path) || !folders.Any(f => IsInside(old.Path, f))) continue;

            if (fresh.FirstOrDefault(g => g.Id == old.Id) is { } moved)
            {
                fresh.Remove(moved);
                found[moved.Path] = moved with { AddedAt = old.AddedAt, Favorite = old.Favorite, LastPlayed = old.LastPlayed, CustomTitle = old.CustomTitle, Removed = old.Removed };
            }
            else found[old.Path] = old with { IsMissing = true };
        }

        return new ScanResult(found.Values.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList(), unrecognized.Order().ToList(),
            damaged.Order().ToList(), archives.Count);
    }

    /// <summary>A missing game whose content is also somewhere else is not missing: the old place is forgotten.</summary>
    public static List<LibraryEntry> DropReplaced(List<LibraryEntry> games)
    {
        foreach (var gone in games.Where(g => g.IsMissing).ToList())
        {
            var i = games.FindIndex(g => !g.IsMissing && g.Id == gone.Id);
            if (i < 0) continue;
            var here = games[i];
            games[i] = here with
            {
                Favorite = here.Favorite || gone.Favorite, CustomTitle = here.CustomTitle ?? gone.CustomTitle,
                LastPlayed = here.LastPlayed > gone.LastPlayed ? here.LastPlayed : gone.LastPlayed ?? here.LastPlayed,
            };
            games.Remove(gone);
        }
        return games;
    }

    /// <summary>
    /// Every file worth looking at. A game that is a folder (extracted PS3, Xbox, PSP) is returned once,
    /// with its identity, and its insides are not scanned.
    /// </summary>
    private static IEnumerable<(string Path, Identification? Game)> Candidates(string root, IReadOnlyList<string> apart)
    {
        var pending = new Stack<string>();
        pending.Push(System.IO.Path.GetFullPath(root));

        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            string[] files, subfolders;
            try
            {
                files = Directory.GetFiles(folder, "*", Everything);
                subfolders = Directory.GetDirectories(folder, "*", Everything);
            }
            catch (Exception e) when (IsBroken(e)) { continue; } // e.g. the drive was unplugged

            if (FolderGame(folder) is { } whole) { yield return whole; continue; }

            foreach (var sub in subfolders)
                if (!apart.Contains(sub, StringComparer.OrdinalIgnoreCase) && (File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) pending.Push(sub); // links could loop

            var parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sheet in files.Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".cue" or ".gdi" or ".m3u"))
            {
                try { parts.UnionWith(CueSheet.References(sheet)); }
                catch (Exception e) when (IsBroken(e)) { }
            }
            foreach (var ccd in files.Where(f => f.EndsWith(".ccd", StringComparison.OrdinalIgnoreCase)))
                parts.Add(System.IO.Path.ChangeExtension(ccd, ".img"));

            foreach (var file in files)
                if (!parts.Contains(file) && GameIdentifier.MightBeGame(file)) yield return (file, null);
        }
    }

    private static (string, Identification?)? FolderGame(string folder)
    {
        try
        {
            string At(params string[] parts) => System.IO.Path.Combine(parts.Prepend(folder).ToArray());
            string? Title(string sfo) => File.Exists(sfo) && new FileInfo(sfo).Length < 64 * 1024
                ? GameIdentifier.SfoTitle(File.ReadAllBytes(sfo)) : null;

            var ps3 = At("PS3_GAME", "USRDIR", "EBOOT.BIN");
            if (File.Exists(ps3)) return (ps3, new("PlayStation 3", Title(At("PS3_GAME", "PARAM.SFO"))));
            // Digital PS3 titles: <ID>\PARAM.SFO next to <ID>\USRDIR\EBOOT.BIN
            var digital = At("USRDIR", "EBOOT.BIN");
            if (File.Exists(digital) && File.Exists(At("PARAM.SFO"))) return (digital, new("PlayStation 3", Title(At("PARAM.SFO"))));
            var psp = At("EBOOT.PBP");
            if (File.Exists(psp)) return (psp, new("PSP"));
            var x360 = At("default.xex");
            if (File.Exists(x360))
            {
                using var xex = File.OpenRead(x360);
                var head = new byte[0x4000];
                var read = xex.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
                return (x360, new("Xbox 360", null, XboxDisc.XexTitleId(head[..read])));
            }
            var xbox = At("default.xbe");
            if (File.Exists(xbox)) return (xbox, GameIdentifier.Identify(xbox, folder));
        }
        catch (Exception e) when (IsBroken(e)) { }
        return null;
    }

    // For folder games the name of the game's folder says more than "EBOOT".
    private static string GameFolderName(string path)
    {
        var folder = System.IO.Path.GetDirectoryName(path)!;
        while (System.IO.Path.GetFileName(folder).ToUpperInvariant() is "USRDIR" or "PS3_GAME")
            folder = System.IO.Path.GetDirectoryName(folder)!;
        return System.IO.Path.GetFileName(folder);
    }

    // A sheet is a few lines of text; the game is in the file it points to.
    private static string ContentFile(string path, int depth = 0)
    {
        if (depth > 3 || System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".cue" or ".gdi" or ".m3u" or ".ccd")) return path;
        var target = path.EndsWith(".ccd", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.ChangeExtension(path, ".img")
            : path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) && CueSheet.DataTrack(path) is { } track ? track.File
            : CueSheet.References(path).Where(File.Exists).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        return target is not null && File.Exists(target) ? ContentFile(target, depth + 1) : path;
    }

    /// <summary>
    /// SHA-256 over the size and three 1 MB samples (the whole file when small). Reading whole
    /// multi-gigabyte discs would make scanning take hours.
    /// </summary>
    private static string Fingerprint(string path)
    {
        const int Chunk = 1024 * 1024;
        using var file = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(file.Length));

        var buffer = new byte[Chunk];
        var offsets = file.Length <= 3 * Chunk
            ? Enumerable.Range(0, (int)(file.Length / Chunk) + 1).Select(i => (long)i * Chunk)
            : new[] { 0, file.Length / 2, file.Length - Chunk };

        foreach (var offset in offsets)
        {
            file.Position = offset;
            var read = file.ReadAtLeast(buffer, Chunk, throwOnEndOfStream: false);
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset(), 0, 16).ToLowerInvariant();
    }

    private static bool IsInside(string path, string folder)
        => path.StartsWith(System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static bool IsBroken(Exception e)
        => e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException;
}
