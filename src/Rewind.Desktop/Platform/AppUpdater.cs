using System.Reflection;

using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

public sealed record AppRelease(Version Version, GitHubAsset Installer);

/// <summary>Finds new versions of Rewind in its GitHub releases. Adapted from xemu-manager.</summary>
public sealed class AppUpdater : IAppUpdates
{
    private readonly WindowsAppInstaller _installer;
    private AppRelease? _found;

    public AppUpdater(WindowsAppInstaller installer) => _installer = installer;

    private const string Repo = "rewind-emulator/Rewind";
    private const string InstallerSuffix = "-setup.exe";

    public string CurrentVersion => (Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    public async Task<string?> CheckAsync(Downloads downloads, CancellationToken cancel = default)
    {
        _found = Newest(await GitHub.ListAsync(downloads, Repo, cancel), CurrentVersion);
        return _found?.Version.ToString();
    }

    public async Task InstallAsync(Downloads downloads, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (_found is not null) _installer.Start(await DownloadAsync(downloads, _found, progress, cancel));
    }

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
    private async Task<string> DownloadAsync(Downloads downloads, AppRelease release, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("rewind-update-").FullName, Path.GetFileName(release.Installer.Name));
        await downloads.FileAsync(release.Installer.BrowserDownloadUrl, path, progress, cancel);
        try { await Downloads.VerifySha256Async(path, release.Installer.Digest, cancel); }
        catch { File.Delete(path); throw; }
        return path;
    }
}
