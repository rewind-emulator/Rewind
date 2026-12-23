using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Rewind.Core.Services;

using Rewind.Core.Updates;

namespace Rewind.Desktop.Platform;

/// <summary>A standalone emulator that Rewind downloads from its official GitHub releases and starts.</summary>
public sealed class Emulator : ExternalEmulator
{
    public required string Repo { get; init; }
    public required string AssetPattern { get; init; }
    public required string Executable { get; init; }
    /// <summary>An empty file with this name next to the program keeps its settings in that folder.</summary>
    public required string PortableMarker { get; init; }
    /// <summary>The command line for a game. The flag says it will be shown inside our window: it must then not ask for full screen.</summary>
    public required Func<string, bool, string[]> Arguments { get; init; }
    /// <summary>Anything the program needs before it can start without asking questions. Runs before every launch with the
    /// program folder, and returns extra arguments.</summary>
    public Func<string, string[]>? Prepare { get; init; }

    /// <summary>Why this file cannot be started, or null when it can.</summary>
    public Func<string, string?>? Refuse { get; init; }

    private static Process? _running;

    public override int? RunningProcessId => _running is { HasExited: false } ? _running.Id : null;

    public string Folder => Path.Combine(SaveStore.Root, "emulators", Key);
    private string ExecutablePath => Path.Combine(Folder, Executable);
    private string VersionPath => Path.Combine(Folder, "rewind.version.json");

    public override InstalledVersion? Installed
        => File.Exists(ExecutablePath) ? ReadVersion(VersionPath) ?? new("", "Added by hand") : null;

    // No Remove: the folder holds the user's settings, disk image and saves.

    public override async Task<RemoteVersion> LatestAsync(Downloads downloads, CancellationToken cancel = default)
    {
        var release = await GitHub.LatestAsync(downloads, Repo, cancel);
        var asset = release.Assets.FirstOrDefault(a => Regex.IsMatch(a.Name, AssetPattern, RegexOptions.IgnoreCase))
                    ?? throw new InvalidDataException($"The latest {Name} release has no Windows download.");
        return new(release.TagName, release.TagName, asset.BrowserDownloadUrl, asset.Digest);
    }

    public override async Task InstallAsync(Downloads downloads, RemoteVersion version, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var temp = Directory.CreateTempSubdirectory("rewind-emulator-").FullName;
        try
        {
            var zip = Path.Combine(temp, "emulator.zip");
            await downloads.FileAsync(version.Url, zip, progress, cancel);
            await Downloads.VerifySha256Async(zip, version.Digest, cancel);

            Directory.CreateDirectory(Folder);
            // Files of the new version replace the old ones; the user's own files stay.
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, Folder, overwriteFiles: true), cancel);
            var marker = Path.Combine(Folder, PortableMarker);
            if (!File.Exists(marker)) File.WriteAllText(marker, "");
            WriteVersion(VersionPath, version);
        }
        finally { Directory.Delete(temp, true); }
    }

    public override string Launch(string gamePath, bool inWindow)
    {
        if (Refuse?.Invoke(gamePath) is { } reason) return reason;
        if (_running is { HasExited: false }) throw new InvalidOperationException("A game is already running. Close it first.");
        var extra = Prepare?.Invoke(Folder) ?? Array.Empty<string>();
        var start = new ProcessStartInfo(ExecutablePath) { WorkingDirectory = Folder, UseShellExecute = false };
        foreach (var argument in Arguments(gamePath, inWindow).Concat(extra)) start.ArgumentList.Add(argument);
        _running = Process.Start(start);
        return $"Running in {Name}. It has its own window and settings.";
    }
}
