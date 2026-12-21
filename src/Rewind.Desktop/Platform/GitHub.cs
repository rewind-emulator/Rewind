using System.Text.Json;

using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

public sealed record GitHubAsset(string Name, string BrowserDownloadUrl, long Size, string? Digest = null);
public sealed record GitHubRelease(string TagName, IReadOnlyList<GitHubAsset> Assets, bool Draft = false);

internal static class GitHub
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static async Task<GitHubRelease> LatestAsync(Downloads downloads, string repo, CancellationToken cancel)
        => JsonSerializer.Deserialize<GitHubRelease>(await downloads.TextAsync($"https://api.github.com/repos/{repo}/releases/latest", cancel), Json)
           ?? throw new InvalidDataException("Unreadable release information.");

    public static async Task<List<GitHubRelease>> ListAsync(Downloads downloads, string repo, CancellationToken cancel)
        => JsonSerializer.Deserialize<List<GitHubRelease>>(await downloads.TextAsync($"https://api.github.com/repos/{repo}/releases?per_page=20", cancel), Json)
           ?? new();
}
