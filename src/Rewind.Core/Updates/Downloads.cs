using Rewind.Core.Services;
using System.Net;
using System.Security.Cryptography;

namespace Rewind.Core.Updates;

/// <summary>All network access for updates goes through here.</summary>
public sealed class Downloads
{
    private readonly HttpClient _http;

    public Downloads(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Rewind");
        _http.Timeout = TimeSpan.FromMinutes(10);
    }

    public Task<string> TextAsync(string url, CancellationToken cancel = default) => _http.GetStringAsync(url, cancel);

    public async Task FileAsync(string url, string path, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var target = File.Create(path);
        var buffer = new byte[128 * 1024];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancel)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            done += read;
            if (total > 0) progress?.Report((double)done / total.Value);
        }
        if (total is { } expected && done != expected) throw new IOException("The download was cut off.");
    }

    public static async Task VerifySha256Async(string path, string? digest, CancellationToken cancel = default)
    {
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal))
            throw new InvalidDataException("The release does not list a checksum.");
        await using var file = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancel));
        if (!hash.Equals(digest["sha256:".Length..], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download is damaged (checksum mismatch).");
    }

    public static uint Crc32(string path)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in File.ReadAllBytes(path))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
        }
        return ~crc;
    }

    /// <summary>What went wrong, in words for the user.</summary>
    public static string Explain(Exception e) => e switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => L.T("Not found on the server."),
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => L.T("The server refused: too many requests. Try again later."),
        HttpRequestException => L.T("Could not reach the server. Check your internet connection."),
        OperationCanceledException => L.T("The server took too long to answer."),
        InvalidDataException => e.Message,
        UnauthorizedAccessException or IOException => L.F("Could not write the files. Close any running game and try again. ({0})", e.Message),
        _ => e.Message,
    };
}
