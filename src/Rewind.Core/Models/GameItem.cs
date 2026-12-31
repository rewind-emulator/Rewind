using Rewind.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rewind.Core.Models;

public enum SyncState { None, Synced, Uploading, Conflict }

public partial class GameItem : ObservableObject
{
    public GameItem(string title, string system, string coverColor, int playMinutes, DateTime? lastPlayed, bool favorite, SyncState sync)
    {
        _title = title;
        System = system;
        CoverColor = coverColor;
        PlayMinutes = playMinutes;
        LastPlayed = lastPlayed;
        _isFavorite = favorite;
        _sync = sync;
    }

    /// <summary>The name shown; the user may change it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Initial))] private string _title;
    public string? RomPath { get; init; }
    public string Id { get; init; } = "";
    /// <summary>The ID stored inside an Xbox or Xbox 360 game, which is how its pictures are found.</summary>
    public string? TitleId { get; init; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCover))] private string? _coverPath;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBackground))] private string? _backgroundPath;
    [ObservableProperty] private bool _hasCustomCover;
    public bool HasCover => CoverPath is not null;
    public bool HasBackground => BackgroundPath is not null;
    public bool IsMissing { get; init; }
    public string LocationText => IsMissing ? L.F("File not found: {0}", RomPath) : RomPath ?? "";
    public string System { get; }
    public string CoverColor { get; }
    public string Initial => Title.Length > 0 ? Title[..1] : "?";
    public int PlayMinutes { get; set; }
    public DateTime? LastPlayed { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(FavoriteText))]
    private bool _isFavorite;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSyncBadge), nameof(IsSynced), nameof(IsUploading), nameof(IsConflict), nameof(SyncText))]
    private SyncState _sync;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Marked while choosing several games at once.</summary>
    [ObservableProperty]
    private bool _isPicked;

    public bool HasSyncBadge => Sync != SyncState.None;
    public bool IsSynced => Sync == SyncState.Synced;
    public bool IsUploading => Sync == SyncState.Uploading;
    public bool IsConflict => Sync == SyncState.Conflict;

    public string FavoriteText => L.T(IsFavorite ? "Remove from favorites" : "Add to favorites");

    public string SyncText => Sync switch
    {
        SyncState.Synced => L.T("Saves are in sync"),
        SyncState.Uploading => L.T("Uploading saves…"),
        SyncState.Conflict => L.T("Saves differ between devices"),
        _ => L.T("Not synced"),
    };

    public string PlayTimeText
    {
        get
        {
            if (PlayMinutes <= 0) return L.T("Never played");
            var h = PlayMinutes / 60;
            var m = PlayMinutes % 60;
            return h > 0 ? L.F("{0}h {1}m played", h, m) : L.F("{0}m played", m);
        }
    }

    public string LastPlayedText
    {
        get
        {
            if (LastPlayed is not { } d) return L.T("Never");
            var days = (DateTime.Now.Date - d.Date).Days;
            return days switch { <= 0 => L.T("Today"), 1 => L.T("Yesterday"), _ => L.F("{0} days ago", days) };
        }
    }
}
