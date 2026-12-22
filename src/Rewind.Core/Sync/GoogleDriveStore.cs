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

    private sealed record DriveFile(string Id, string? HeadRevisionId, Dictionary<string, string>? AppProperties);
    private sealed record FileList(List<DriveFile>? Files);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CloudSave?> FindAsync(string gameId, CancellationToken cancel = default)
        => (await ListAsync(gameId, cancel)).FirstOrDefault() is { } file ? ToSave(file) : null;

    public async Task<byte[]> DownloadAsync(string gameId, CloudSave save, CancellationToken cancel = default)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Api}/{FileId(save.Version)}?alt=media"), cancel);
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
        var start = current is null
            ? new HttpRequestMessage(HttpMethod.Post, $"{UploadApi}?uploadType=resumable&fields=id")
            : new HttpRequestMessage(HttpMethod.Patch, $"{UploadApi}/{current.Id}?uploadType=resumable&fields=id");
        start.Content = new StringContent(JsonSerializer.Serialize(metadata), Encoding.UTF8, "application/json");
        Uri session;
        using (var response = await SendAsync(start, cancel))
            session = response.Headers.Location ?? throw new InvalidDataException("Google Drive did not accept the upload.");

        var content = new ByteArrayContent(archive);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        DriveFile created;
        using (var response = await SendAsync(new HttpRequestMessage(HttpMethod.Put, session) { Content = content }, cancel))
            created = JsonSerializer.Deserialize<DriveFile>(await response.Content.ReadAsStringAsync(cancel), Json)!;

        // Two devices can create the same game's file at once. The older one wins; the other sees a conflict.
        if (current is null && (await ListAsync(gameId, cancel)).FirstOrDefault() is { } first && first.Id != created.Id)
        {
            using var removed = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"{Api}/{created.Id}"), cancel);
            return false;
        }
        return true;
    }

    /// <summary>Oldest first.</summary>
    private async Task<List<DriveFile>> ListAsync(string gameId, CancellationToken cancel)
    {
        var query = Uri.EscapeDataString($"name = '{gameId}.zip'");
        var url = $"{Api}?spaces=appDataFolder&q={query}&orderBy=createdTime&fields=files(id,headRevisionId,appProperties)";
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), cancel);
        return JsonSerializer.Deserialize<FileList>(await response.Content.ReadAsStringAsync(cancel), Json)?.Files ?? new();
    }

    private static CloudSave ToSave(DriveFile file)
    {
        var p = file.AppProperties ?? new();
        _ = DateTimeOffset.TryParse(p.GetValueOrDefault("modified"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var modified);
        return new CloudSave(p.GetValueOrDefault("hash", ""), p.GetValueOrDefault("device", "Unknown"), modified,
            $"{file.Id}:{file.HeadRevisionId}");
    }

    private static string FileId(string version) => version[..version.IndexOf(':')];

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _accessToken(cancel));
        var response = await _http.SendAsync(request, cancel);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException($"Google Drive answered {(int)status} {status}.", null, status);
    }
}
