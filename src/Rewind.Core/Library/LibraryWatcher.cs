namespace Rewind.Core.Library;

/// <summary>
/// Raises <see cref="Changed"/> (on a background thread) when something changes in the library folders,
/// or a folder appears or disappears. Adapted from xemu-manager.
/// </summary>
public sealed class LibraryWatcher : IDisposable
{
    // One copy or delete causes many events, so wait until things are quiet.
    private static readonly TimeSpan QuietTime = TimeSpan.FromSeconds(1.5);
    // For what no file event reports, such as a drive being plugged in.
    private static readonly TimeSpan DriveCheck = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _quiet;
    private readonly Timer _drives;
    private List<string> _folders = new();
    private HashSet<string> _available = new();

    public event Action? Changed;

    public LibraryWatcher()
    {
        _quiet = new Timer(_ => Changed?.Invoke());
        _drives = new Timer(_ => CheckDrives(), null, DriveCheck, DriveCheck);
    }

    public void Watch(IEnumerable<string> folders)
    {
        lock (_lock)
        {
            _folders = folders.ToList();
            Restart();
        }
    }

    private void CheckDrives()
    {
        lock (_lock)
        {
            if (_available.SetEquals(_folders.Where(Directory.Exists))) return;
            Restart();
        }
        Schedule();
    }

    private void Restart()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
        _available = _folders.Where(Directory.Exists).ToHashSet();

        foreach (var folder in _available)
        {
            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                };
                // Saving a game is no change to the library.
                var saves = Services.SaveStore.SavesFolder + Path.DirectorySeparatorChar;
                void Seen(object _, FileSystemEventArgs e)
                {
                    if (!e.FullPath.StartsWith(saves, StringComparison.OrdinalIgnoreCase)) Schedule();
                }
                watcher.Created += Seen;
                watcher.Deleted += Seen;
                watcher.Changed += Seen;
                watcher.Renamed += (s, e) => Seen(s, e);
                watcher.Error += (_, _) => Schedule();
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // A folder we cannot watch still gets scanned with the Rescan button.
            }
        }
    }

    // Restarts the countdown; Changed fires once, after the last event.
    private void Schedule() => _quiet.Change(QuietTime, Timeout.InfiniteTimeSpan);

    public void Dispose()
    {
        _drives.Dispose();
        _quiet.Dispose();
        lock (_lock)
        {
            foreach (var watcher in _watchers) watcher.Dispose();
            _watchers.Clear();
        }
    }
}
