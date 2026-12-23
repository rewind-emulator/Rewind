using System.Text.Json;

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

/// <summary>A libretro core: Rewind loads it and draws the game itself.</summary>
public abstract class CoreComponent : Component
{
    /// <summary>The library to load, or null when not installed.</summary>
    public abstract string? LibraryPath { get; }
}

/// <summary>A separate emulator program that shows the game in its own window.</summary>
public abstract class ExternalEmulator : Component
{
    /// <summary>Starts the game and returns what to tell the user.</summary>
    public abstract string Launch(string gamePath, bool inWindow);
    /// <summary>The process of the game that is running now, so its window can be shown inside Rewind.</summary>
    public virtual int? RunningProcessId => null;
}

/// <summary>Updating the app itself. Stores do this on phones, so it is optional.</summary>
public interface IAppUpdates
{
    string CurrentVersion { get; }
    /// <returns>The newer version, or null when this one is the latest.</returns>
    Task<string?> CheckAsync(Downloads downloads, CancellationToken cancel = default);
    /// <summary>Downloads the version found by <see cref="CheckAsync"/> and installs it.</summary>
    Task InstallAsync(Downloads downloads, IProgress<double>? progress = null, CancellationToken cancel = default);
}
