using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Core.Art;

/// <summary>
/// Finds a picture for every game in the library: the user's own, one already downloaded, or one from the
/// databases. Downloads run a few at a time in the background and never stop the app from being used.
/// </summary>
public sealed class ArtService : IDisposable
{
    private readonly ArtStore _store;
    private readonly AppSettings _settings;
    private readonly HttpClient _http;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly SemaphoreSlim _slots = new(3);
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _running = new();
    private readonly Dictionary<string, IReadOnlyList<IArtSource>> _sources = new();
    private IReadOnlyList<GameItem> _items = Array.Empty<GameItem>();

    public ArtService(ArtStore store, AppSettings settings, HttpMessageHandler? handler = null)
    {
        _store = store;
        _settings = settings;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(120); // box art is large for a slow line
        // GitHub refuses requests that say nothing about who is asking.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Rewind");
        var libretro = new LibretroThumbnailsSource(store.IndexFolder);
        _sources["Xbox 360"] = new IArtSource[] { new X360DbSource(), libretro };
        _sources["Xbox"] = new IArtSource[] { new XdbSource(), libretro };
        _sources[""] = new IArtSource[] { libretro };
    }

    public ArtStore Store => _store;

    /// <summary>Shows what is on disk right away, and fetches what is missing.</summary>
    public void Attach(IReadOnlyList<GameItem> games)
    {
        _items = games;
        foreach (var game in games) Refresh(game);
        if (!_settings.DownloadArt) return;
        foreach (var game in games.Where(g => g.Id.Length > 0 && !g.IsMissing).DistinctBy(g => g.Id))
            _ = EnsureAsync(game);
    }

    private void Refresh(GameItem game)
    {
        if (game.Id.Length == 0) return;
        game.CoverPath = _store.Find(game.Id, ArtKind.Cover);
        game.BackgroundPath = _store.Find(game.Id, ArtKind.Background);
        game.HasCustomCover = _store.HasCustom(game.Id, ArtKind.Cover);
    }

    /// <summary>Uses the user's own picture as this game's cover.</summary>
    public void SetCover(GameItem game, string imagePath)
    {
        _store.SetCustom(game.Id, ArtKind.Cover, imagePath);
        RefreshAll(game.Id);
    }

    /// <summary>Goes back to the downloaded cover, fetching one if there is none.</summary>
    public void ResetCover(GameItem game)
    {
        _store.RemoveCustom(game.Id, ArtKind.Cover);
        RefreshAll(game.Id);
        if (_settings.DownloadArt) _ = EnsureAsync(game);
    }

    /// <summary>Looks again for pictures of a game that has a new name.</summary>
    public void Retry(GameItem game)
    {
        _store.ForgetMissing(game.Id);
        if (_settings.DownloadArt) _ = EnsureAsync(game);
    }

    private void RefreshAll(string gameId)
    {
        foreach (var item in _items.Where(g => g.Id == gameId)) Refresh(item);
    }

    public async Task EnsureAsync(GameItem game)
    {
        var id = game.Id;
        var wantCover = _store.Find(id, ArtKind.Cover) is null && !_store.IsMissing(id, ArtKind.Cover);
        var wantBackground = _store.Find(id, ArtKind.Background) is null && !_store.IsMissing(id, ArtKind.Background);
        if (!wantCover && !wantBackground) return;
        lock (_running) if (!_running.Add(id)) return;

        var query = new ArtQuery(game.System, game.Title, game.TitleId);
        var reachable = true;
        try
        {
            await _slots.WaitAsync(_stop.Token);
            try
            {
                foreach (var source in _sources.GetValueOrDefault(game.System) ?? _sources[""])
                {
                    if (!wantCover && !wantBackground) break;
                    ArtLinks? links;
                    try { links = await source.FindAsync(query, _http, _stop.Token); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
                    {
                        Console.WriteLine($"RewindArt: {game.Title} ({game.System}): {e.Message}");
                        reachable = false;
                        continue;
                    }
                    if (links is null) continue;

                    if (wantCover && links.Cover is not null)
                        switch (await TryDownloadAsync(id, ArtKind.Cover, links.Cover)) { case true: wantCover = false; break; case null: reachable = false; break; }
                    if (wantBackground && links.Background is not null)
                        switch (await TryDownloadAsync(id, ArtKind.Background, links.Background)) { case true: wantBackground = false; break; case null: reachable = false; break; }
                }
            }
            finally { _slots.Release(); }

            // Only a definite "not there" is remembered; no connection is tried again next time.
            if (reachable)
            {
                if (wantCover) _store.MarkMissing(id, ArtKind.Cover);
                if (wantBackground) _store.MarkMissing(id, ArtKind.Background);
            }
        }
        catch (OperationCanceledException) { return; }
        finally { lock (_running) _running.Remove(id); }

        Post(() => RefreshAll(id));
    }

    /// <returns>False when there is no such picture; null when it could not be fetched this time.</returns>
    private async Task<bool?> TryDownloadAsync(string id, ArtKind kind, Uri url)
    {
        try
        {
            using var response = await _http.GetAsync(url, _stop.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(_stop.Token);
            // Some names in the libretro lists are links: the file holds only the name of the real picture.
            if (bytes.Length < 400 && System.Text.Encoding.UTF8.GetString(bytes) is var link && link.EndsWith(".png", StringComparison.Ordinal))
                return await TryDownloadAsync(id, kind, new Uri(url, Uri.EscapeDataString(link)));
            if (bytes.Length is < 200 or > 12 * 1024 * 1024 || Extension(bytes) is not { } extension) return false;
            _store.SaveDownloaded(id, kind, bytes, extension);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"RewindArt: {url} failed: {e.Message}");
            return null;
        }
    }

    // By content, not by what the server claims: a "404 page" saved as a picture would show nothing.
    private static string? Extension(byte[] data) => data switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ".jpg",
        [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => ".webp",
        _ => null,
    };

    private void Post(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
    }
}
