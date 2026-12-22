using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rewind.Core.Art;

/// <param name="TitleId">Xbox and Xbox 360 games are known by the ID inside the game, not by name.</param>
public sealed record ArtQuery(string System, string Title, string? TitleId);

/// <summary>Where a game's pictures are. Null from a source means it does not know the game.</summary>
public sealed record ArtLinks(Uri? Cover, Uri? Background);

public interface IArtSource
{
    /// <exception cref="HttpRequestException">The source could not be reached; the game is not marked as missing.</exception>
    Task<ArtLinks?> FindAsync(ArtQuery query, HttpClient http, CancellationToken cancel);
}

/// <summary>The Xbox 360 database of Xenia Manager (github.com/xenia-manager/x360db): box art and a background per title.</summary>
public sealed class X360DbSource : IArtSource
{
    private const string Base = "https://xenia-manager.github.io/x360db/titles";

    public async Task<ArtLinks?> FindAsync(ArtQuery query, HttpClient http, CancellationToken cancel)
    {
        if (query.System != "Xbox 360" || query.TitleId is not { Length: 8 } id) return null;
        var cover = new Uri($"{Base}/{id.ToUpperInvariant()}/artwork/boxart.jpg");
        using var probe = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, cover), cancel);
        if (probe.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        probe.EnsureSuccessStatusCode();
        return new ArtLinks(cover, new Uri($"{Base}/{id.ToUpperInvariant()}/artwork/background.jpg"));
    }
}

/// <summary>The original Xbox database of the xemu project (github.com/xemu-project/xdb): a cover per title.</summary>
public sealed class XdbSource : IArtSource
{
    private const string Base = "https://raw.githubusercontent.com/xemu-project/xdb/main/titles";

    public Task<ArtLinks?> FindAsync(ArtQuery query, HttpClient http, CancellationToken cancel)
        => Task.FromResult(query.System == "Xbox" && UrlFor(query.TitleId) is { } url ? new ArtLinks(url, null) : null);

    /// <summary>A title ID is two letters (the publisher) and a number: 43430007 is "CC" (Capcom), game 007.</summary>
    public static Uri? UrlFor(string? titleId)
    {
        if (titleId is null || !uint.TryParse(titleId, NumberStyles.HexNumber, null, out var id)) return null;
        var first = (char)(id >> 24);
        var second = (char)((id >> 16) & 0xFF);
        return char.IsAsciiLetterOrDigit(first) && char.IsAsciiLetterOrDigit(second)
            ? new Uri($"{Base}/{first}{second}/{id & 0xFFFF:D3}/cover_front_thumbnail.jpg")
            : null;
    }
}

/// <summary>
/// github.com/libretro-thumbnails: box art and screenshots for most consoles, named after the games.
/// The list of names is fetched once per console and kept for a month.
/// </summary>
public sealed class LibretroThumbnailsSource : IArtSource
{
    private static readonly Dictionary<string, string> Repositories = new()
    {
        ["Atari 2600"] = "Atari - 2600", ["Atari 5200"] = "Atari - 5200", ["Atari 7800"] = "Atari - 7800",
        ["Atari Lynx"] = "Atari - Lynx", ["Atari Jaguar"] = "Atari - Jaguar", ["ColecoVision"] = "Coleco - ColecoVision",
        ["Intellivision"] = "Mattel - Intellivision", ["Odyssey 2"] = "Magnavox - Odyssey2", ["Vectrex"] = "GCE - Vectrex",
        ["NES"] = "Nintendo - Nintendo Entertainment System", ["Famicom Disk System"] = "Nintendo - Family Computer Disk System",
        ["SNES"] = "Nintendo - Super Nintendo Entertainment System", ["Game Boy"] = "Nintendo - Game Boy",
        ["Game Boy Color"] = "Nintendo - Game Boy Color", ["Game Boy Advance"] = "Nintendo - Game Boy Advance",
        ["Virtual Boy"] = "Nintendo - Virtual Boy", ["Nintendo 64"] = "Nintendo - Nintendo 64", ["GameCube"] = "Nintendo - GameCube",
        ["Wii"] = "Nintendo - Wii", ["Nintendo DS"] = "Nintendo - Nintendo DS",
        ["Master System"] = "Sega - Master System - Mark III", ["SG-1000"] = "Sega - SG-1000", ["Game Gear"] = "Sega - Game Gear",
        ["Genesis"] = "Sega - Mega Drive - Genesis", ["Sega CD"] = "Sega - Mega-CD - Sega CD", ["32X"] = "Sega - 32X",
        ["Saturn"] = "Sega - Saturn", ["Dreamcast"] = "Sega - Dreamcast",
        ["PC Engine"] = "NEC - PC Engine - TurboGrafx 16", ["PC Engine CD"] = "NEC - PC Engine CD - TurboGrafx-CD",
        ["Neo Geo CD"] = "SNK - Neo Geo CD", ["Neo Geo Pocket"] = "SNK - Neo Geo Pocket", ["CD-i"] = "Philips - CD-i",
        ["3DO"] = "The 3DO Company - 3DO", ["WonderSwan"] = "Bandai - WonderSwan",
        ["PlayStation"] = "Sony - PlayStation", ["PlayStation 2"] = "Sony - PlayStation 2", ["PlayStation 3"] = "Sony - PlayStation 3",
        ["PSP"] = "Sony - PlayStation Portable", ["Xbox"] = "Microsoft - Xbox", ["Xbox 360"] = "Microsoft - Xbox 360",
    };

    private static readonly string[] RegionOrder = { "(USA", "(World", "(Europe", "(Japan" };
    private static readonly TimeSpan IndexAge = TimeSpan.FromDays(30);

    private readonly string _indexFolder;

    public LibretroThumbnailsSource(string indexFolder) => _indexFolder = indexFolder;

    public async Task<ArtLinks?> FindAsync(ArtQuery query, HttpClient http, CancellationToken cancel)
    {
        if (!Repositories.TryGetValue(query.System, out var console)) return null;
        var slug = Regex.Replace(console, @"[ &*/\\:`<>?|]", "_");

        var cover = await Pick(http, slug, "Named_Boxarts", query.Title, cancel);
        var snap = await Pick(http, slug, "Named_Snaps", query.Title, cancel);
        return cover is null && snap is null ? null : new ArtLinks(cover, snap);
    }

    private async Task<Uri?> Pick(HttpClient http, string slug, string folder, string title, CancellationToken cancel)
    {
        var key = Key(title);
        if (key.Length == 0) return null;

        List<string> names;
        try { names = await NamesAsync(http, slug, folder, cancel); }
        catch (HttpRequestException)
        {
            // GitHub allows only 60 listings an hour without a login. Downloads are not limited that way,
            // so guess the file name: most are "<title> (<region>).png".
            foreach (var region in new[] { "USA", "World", "Europe", "Japan" })
            {
                var guess = new Uri($"https://raw.githubusercontent.com/libretro-thumbnails/{slug}/master/{folder}/{Uri.EscapeDataString($"{title} ({region}).png")}");
                using var probe = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, guess), cancel);
                if (probe.IsSuccessStatusCode) return guess;
            }
            return null;
        }

        var matches = names.Where(n => Key(n) == key).ToList();
        if (matches.Count == 0) matches = names.Where(n => Key(n).StartsWith(key, StringComparison.Ordinal)).Take(20).ToList();
        if (matches.Count == 0) return null;

        var best = RegionOrder.Select(r => matches.FirstOrDefault(n => n.Contains(r, StringComparison.Ordinal))).FirstOrDefault(n => n is not null)
                   ?? matches[0];
        return new Uri($"https://raw.githubusercontent.com/libretro-thumbnails/{slug}/master/{folder}/{Uri.EscapeDataString(best + ".png")}");
    }

    /// <summary>"Metal Gear Solid (USA) (Disc 1)", "metal gear solid" and "Metal Gear Solid [!]" are the same game.</summary>
    public static string Key(string name)
    {
        name = Regex.Replace(name, @"\s*(\([^)]*\)|\[[^\]]*\])", "");
        // "Legend of Zelda, The" is how these lists sort articles.
        var article = Regex.Match(name, @"^(.*), (The|A|An)$");
        if (article.Success) name = $"{article.Groups[2].Value} {article.Groups[1].Value}";
        return new string(name.Replace("&", "and").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    private readonly Dictionary<string, Task<List<string>>> _loaded = new();

    // Names without the .png, as a list in a file next to the pictures' folder.
    private Task<List<string>> NamesAsync(HttpClient http, string slug, string folder, CancellationToken cancel)
    {
        lock (_loaded)
        {
            var key = $"{slug}/{folder}";
            if (_loaded.TryGetValue(key, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
            return _loaded[key] = LoadNamesAsync(http, slug, folder, cancel);
        }
    }

    private async Task<List<string>> LoadNamesAsync(HttpClient http, string slug, string folder, CancellationToken cancel)
    {
        var cache = Path.Combine(_indexFolder, $"{slug}.{folder}.txt");
        if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < IndexAge)
            return File.ReadAllLines(cache).ToList();

        // GitHub lists a folder's files in two requests: the repository's root, then the folder.
        var root = await RootAsync(http, slug, cancel);
        var sha = root.GetProperty("tree").EnumerateArray()
            .FirstOrDefault(t => t.GetProperty("path").GetString() == folder);
        if (sha.ValueKind == JsonValueKind.Undefined) return new();

        var tree = await GetJson(http, $"https://api.github.com/repos/libretro-thumbnails/{slug}/git/trees/{sha.GetProperty("sha").GetString()}", cancel);
        var names = tree.GetProperty("tree").EnumerateArray()
            .Select(t => t.GetProperty("path").GetString()!)
            .Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Select(p => p[..^4]).ToList();

        try
        {
            Directory.CreateDirectory(_indexFolder);
            File.WriteAllLines(cache, names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return names;
    }

    // The root is the same for every folder of a console, so it is asked for once.
    private readonly Dictionary<string, Task<JsonElement>> _roots = new();

    private Task<JsonElement> RootAsync(HttpClient http, string slug, CancellationToken cancel)
    {
        lock (_roots)
        {
            if (_roots.TryGetValue(slug, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
            return _roots[slug] = GetJson(http, $"https://api.github.com/repos/libretro-thumbnails/{slug}/git/trees/master", cancel);
        }
    }

    private static async Task<JsonElement> GetJson(HttpClient http, string url, CancellationToken cancel)
    {
        using var response = await http.GetAsync(url, cancel);
        response.EnsureSuccessStatusCode(); // also when GitHub's hourly limit for requests without a login is used up
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return json.RootElement.Clone();
    }
}
