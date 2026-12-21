using System.IO.Compression;
using System.Text.Json;
using Rewind.Core.Services;

namespace Rewind.Core.Updates;

/// <param name="Id">Changes whenever the content changes; this is what "update available" compares.</param>
public sealed record RemoteVersion(string Id, string Label, string Url, string? Digest);
public sealed record InstalledVersion(string Id, string Label);

/// <summary>Something Rewind can download, update and run games with: a libretro core or a whole emulator.</summary>
public abstract class Component
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string License { get; init; }
    public required string[] Systems { get; init; }
    public string Note { get; init; } = "";

    /// <summary>Null when not installed.</summary>
    public abstract InstalledVersion? Installed { get; }
    public virtual bool CanRemove => false;
    public virtual bool CanRestore => false;

    public abstract Task<RemoteVersion> LatestAsync(Downloads downloads, CancellationToken cancel = default);
    public abstract Task InstallAsync(Downloads downloads, RemoteVersion version, IProgress<double>? progress = null, CancellationToken cancel = default);
    public virtual void Remove() { }
    public virtual void Restore() { }

    protected static InstalledVersion? ReadVersion(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<InstalledVersion>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    protected static void WriteVersion(string path, RemoteVersion version)
        => File.WriteAllText(path, JsonSerializer.Serialize(new InstalledVersion(version.Id, version.Label)));
}

/// <summary>A core from the libretro build server. It is loaded into Rewind.</summary>
public sealed class LibretroCore : Component
{
    private const string Server = "https://buildbot.libretro.com/nightly/windows/x86_64/latest/";

    private string FileName => $"{Key}_libretro.dll";
    public static string UserFolder => Path.Combine(SaveStore.Root, "cores");
    private string UserPath => Path.Combine(UserFolder, FileName);
    private string VersionPath => Path.Combine(UserFolder, Key + ".version.json");
    private string BundledPath => Path.Combine(AppContext.BaseDirectory, "cores", FileName);

    /// <summary>A downloaded core wins over the one shipped with Rewind.</summary>
    public string? DllPath => File.Exists(UserPath) ? UserPath : File.Exists(BundledPath) ? BundledPath : null;

    public override InstalledVersion? Installed
        => File.Exists(UserPath) ? ReadVersion(VersionPath) ?? new("", "Added by hand")
         : File.Exists(BundledPath) ? new("", "Included with Rewind") : null;

    public override bool CanRemove => File.Exists(UserPath);
    public override bool CanRestore => File.Exists(UserPath + ".previous");

    public override async Task<RemoteVersion> LatestAsync(Downloads downloads, CancellationToken cancel = default)
    {
        // One line per file: "<date> <crc32> <name>"
        var zip = FileName + ".zip";
        foreach (var line in (await downloads.TextAsync(Server + ".index-extended", cancel)).Split('\n'))
            if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } parts && parts[2].Trim() == zip)
                return new(parts[1], $"Build of {parts[0]}", Server + zip, "crc32:" + parts[1]);
        throw new InvalidDataException($"{Name} is not on the server.");
    }

    public override async Task InstallAsync(Downloads downloads, RemoteVersion version, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(UserFolder);
        var temp = Directory.CreateTempSubdirectory("rewind-core-").FullName;
        try
        {
            var zip = Path.Combine(temp, "core.zip");
            await downloads.FileAsync(version.Url, zip, progress, cancel);
            using (var archive = ZipFile.OpenRead(zip))
                (archive.GetEntry(FileName) ?? throw new InvalidDataException("The archive does not contain the core."))
                    .ExtractToFile(Path.Combine(temp, FileName));

            // The index is named after the zip, but its checksum is that of the core inside.
            if (version.Digest != $"crc32:{Downloads.Crc32(Path.Combine(temp, FileName)):x8}")
                throw new InvalidDataException("The download is damaged (checksum mismatch).");

            // Keep the old build: save states often only open with the build that made them.
            if (File.Exists(UserPath))
            {
                File.Copy(UserPath, UserPath + ".previous", true);
                if (File.Exists(VersionPath)) File.Copy(VersionPath, VersionPath + ".previous", true);
                else File.Delete(VersionPath + ".previous");
            }
            File.Move(Path.Combine(temp, FileName), UserPath, true);
            WriteVersion(VersionPath, version);
        }
        finally { Directory.Delete(temp, true); }
    }

    public override void Restore()
    {
        if (!CanRestore) return;
        File.Move(UserPath + ".previous", UserPath, true);
        if (File.Exists(VersionPath + ".previous")) File.Move(VersionPath + ".previous", VersionPath, true);
        else File.Delete(VersionPath);
    }

    public override void Remove()
    {
        if (!Directory.Exists(UserFolder)) return;
        foreach (var path in new[] { UserPath, UserPath + ".previous", VersionPath, VersionPath + ".previous" })
            File.Delete(path);
    }
}
