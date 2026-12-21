using System.Reflection;

namespace Rewind.Core.Updates;

public sealed record AppRelease(Version Version, GitHubAsset Installer);

/// <summary>Starts the downloaded installer. Each platform head supplies its own.</summary>
public interface IAppInstaller
{
    void Start(string installerPath);
}

/// <summary>Finds new versions of Rewind in its GitHub releases. Adapted from xemu-manager.</summary>
public sealed class AppUpdater
{
    private const string Repo = "rewind-emulator/Rewind";
    private const string InstallerSuffix = "-setup.exe";

    public static string CurrentVersion => (Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    public async Task<AppRelease?> CheckAsync(Downloads downloads, string current, CancellationToken cancel = default)
        => Newest(await GitHub.ListAsync(downloads, Repo, cancel), current);

    // Pre-releases count: that is what beta versions are.
    public static AppRelease? Newest(IEnumerable<GitHubRelease> releases, string current)
    {
        var installed = Parse(current);
        return releases
            .Where(r => !r.Draft)
            .Select(r => (Version: Parse(r.TagName), Installer: r.Assets.FirstOrDefault(a => a.Name.EndsWith(InstallerSuffix, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Installer is not null && x.Version > installed)
            .OrderByDescending(x => x.Version)
            .Select(x => new AppRelease(x.Version, x.Installer!))
            .FirstOrDefault();
    }

    /// <summary>"v0.2.0-beta" is 0.2.0. Something unreadable is 0.0.0.</summary>
    public static Version Parse(string text)
        => Version.TryParse(text.TrimStart('v', 'V').Split('-', '+')[0], out var v)
            ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0))
            : new Version(0, 0, 0);

    /// <returns>The installer, checked against the hash GitHub lists.</returns>
    public async Task<string> DownloadAsync(Downloads downloads, AppRelease release, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("rewind-update-").FullName, Path.GetFileName(release.Installer.Name));
        await downloads.FileAsync(release.Installer.BrowserDownloadUrl, path, progress, cancel);
        try { await Downloads.VerifySha256Async(path, release.Installer.Digest, cancel); }
        catch { File.Delete(path); throw; }
        return path;
    }
}
