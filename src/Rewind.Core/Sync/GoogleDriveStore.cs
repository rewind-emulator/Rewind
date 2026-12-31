using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Rewind.Core.Sync;

/// <summary>
/// One file per game in the app's own hidden folder of the user's Google Drive. Rewind cannot see the rest
/// of the Drive, and the user needs no folder of their own.
/// </summary>
public sealed class GoogleDriveStore : ICloudStore
{
    private const string Api = "https://www.googleapis.com/drive/v3/files";
    private const string UploadApi = "https://www.googleapis.com/upload/drive/v3/files";

    private readonly Func<CancellationToken, Task<string>> _accessToken;
    private readonly HttpClient _http;

    public GoogleDriveStore(Func<CancellationToken, Task<string>> accessToken, HttpMessageHandler? handler = null)
    {
        _accessToken = accessToken;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(5);
    }

    private sealed record DriveFile(string Id, string? HeadRevisionId, Dictionary<string, string>? AppProperties, string? Name = null);
    private sealed record FileList(List<DriveFile>? Files, string? NextPageToken = null);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CloudSave?> FindAsync(string gameId, CancellationToken cancel = default)
        => (await ListAsync(gameId, cancel)).FirstOrDefault() is { } file ? ToSave(file) : null;

    public async Task<IReadOnlyDictionary<string, CloudSave>?> FindAllAsync(CancellationToken cancel = default)
    {
        var all = new Dictionary<string, CloudSave>();
        var page = "";
        do
        {
            var url = $"{Api}?spaces=appDataFolder&orderBy=createdTime&pageSize=1000&fields=nextPageToken,files(id,name,headRevisionId,appProperties)"
                + (page.Length > 0 ? $"&pageToken={Uri.EscapeDataString(page)}" : "");
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancel);
            var list = JsonSerializer.Deserialize<FileList>(await response.Content.ReadAsStringAsync(cancel), Json);
            foreach (var file in list?.Files ?? new())
                if (file.Name is { } name && name.EndsWith(".zip", StringComparison.Ordinal))
                    all.TryAdd(name[..^4], ToSave(file) with { Order = all.Count }); // the oldest wins, as in FindAsync
            page = list?.NextPageToken ?? "";
        }
        while (page.Length > 0);
        return all;
    }

    public async Task TagAsync(CloudSave save, string game, CancellationToken cancel = default)
    {
        var metadata = JsonSerializer.Serialize(new { appProperties = new Dictionary<string, string> { ["game"] = game } });
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch, $"{Api}/{FileId(save.Version)}")
        {
            Content = new StringContent(metadata, Encoding.UTF8, "application/json"),
        }, cancel);
    }

    public async Task<byte[]> DownloadAsync(string gameId, CloudSave save, CancellationToken cancel = default)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/{FileId(save.Version)}?alt=media"), cancel);
        return await response.Content.ReadAsByteArrayAsync(cancel);
    }

    public async Task<bool> UploadAsync(string gameId, byte[] archive, string hash, string device, DateTimeOffset modified,
        string? replaces, CancellationToken cancel = default)
    {
        var current = (await ListAsync(gameId, cancel)).FirstOrDefault();
        if ((current is null ? null : ToSave(current).Version) != replaces) return false;

        var properties = new Dictionary<string, string>
        {
            ["hash"] = hash,
            ["device"] = device.Length > 40 ? device[..40] : device,
            ["modified"] = modified.ToString("O", CultureInfo.InvariantCulture),
        };
        object metadata = current is null
            ? new { name = gameId + ".zip", parents = new[] { "appDataFolder" }, appProperties = properties }
            : new { appProperties = properties };

        // Resumable upload: Google takes simple ones only up to 5 MB, and save states can be larger.
        Func<HttpRequestMessage> start = () => new HttpRequestMessage(current is null ? HttpMethod.Post : HttpMethod.Patch,
            $"{UploadApi}{(current is null ? "" : "/" + current.Id)}?uploadType=resumable&fields=id")
        {
            Content = new StringContent(JsonSerializer.Serialize(metadata), Encoding.UTF8, "application/json"),
        };
        Uri session;
        using (var response = await SendAsync(start, cancel))
            session = response.Headers.Location ?? throw new InvalidDataException("Google Drive did not accept the upload.");

        DriveFile created;
        using (var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Put, session)
               { Content = new ByteArrayContent(archive) { Headers = { ContentType = new MediaTypeHeaderValue("application/zip") } } }, cancel))
            created = JsonSerializer.Deserialize<DriveFile>(await response.Content.ReadAsStringAsync(cancel), Json)!;

        // Two devices can create the same game's file at once. The older one wins; the other sees a conflict.
        if (current is null && (await ListAsync(gameId, cancel)).FirstOrDefault() is { } first && first.Id != created.Id)
        {
            using var removed = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"{Api}/{created.Id}"), cancel);
            return false;
        }
        return true;
    }

    /// <summary>Oldest first.</summary>
    private async Task<List<DriveFile>> ListAsync(string gameId, CancellationToken cancel)
    {
        var query = Uri.EscapeDataString($"name = '{gameId}.zip'");
        var url = $"{Api}?spaces=appDataFolder&q={query}&orderBy=createdTime&fields=files(id,headRevisionId,appProperties)";
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancel);
        return JsonSerializer.Deserialize<FileList>(await response.Content.ReadAsStringAsync(cancel), Json)?.Files ?? new();
    }

    private static CloudSave ToSave(DriveFile file)
    {
        var p = file.AppProperties ?? new();
        _ = DateTimeOffset.TryParse(p.GetValueOrDefault("modified"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var modified);
        return new CloudSave(p.GetValueOrDefault("hash", ""), p.GetValueOrDefault("device", "Unknown"), modified,
            $"{file.Id}:{file.HeadRevisionId}") { Game = p.GetValueOrDefault("game", "") };
    }

    private static string FileId(string version) => version[..version.IndexOf(':')];

    // Mobile networks and VPNs drop connections ("Socket closed"): such a request is made again.
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            var message = request();
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _accessToken(cancel));
            try
            {
                var response = await _http.SendAsync(message, cancel);
                if (response.IsSuccessStatusCode) return response;
                var status = response.StatusCode;
                response.Dispose();
                if (attempt >= Attempts || ((int)status < 500 && status != System.Net.HttpStatusCode.TooManyRequests))
                    throw new HttpRequestException($"Google Drive answered {(int)status} {status}.", null, status);
            }
            // Android reports a broken connection with its own kinds of exception, so any but an answer counts.
            catch (Exception e) when (attempt < Attempts && !cancel.IsCancellationRequested
                && e is not HttpRequestException { StatusCode: not null }) { }
            await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancel);
        }
    }

    private const int Attempts = 4;
}
