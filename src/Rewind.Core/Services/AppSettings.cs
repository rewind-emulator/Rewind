using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rewind.Core.Services;

/// <summary>User settings, saved as JSON in the user's app-data folder on every change.</summary>
public partial class AppSettings : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private bool _loading;

    // Language of the app; empty follows the system's
    [ObservableProperty] private string _language = "";
    partial void OnLanguageChanged(string value) => L.Use(value);
    /// <summary>Whether the first-run screen has been passed.</summary>
    [ObservableProperty] private bool _setupDone;

    // Appearance
    [ObservableProperty] private string _themeName = "Midnight";
    [ObservableProperty] private string _layoutName = "Classic";

    // Video
    [ObservableProperty] private string _scaling = "Fit to window";
    [ObservableProperty] private string _filter = "Sharp pixels";
    [ObservableProperty] private bool _vSync = true;
    [ObservableProperty] private bool _showFps;

    // Audio
    [ObservableProperty] private double _volume = 80;
    [ObservableProperty] private bool _muted;
    [ObservableProperty] private double _latencyMs = 64;

    // On-screen controller (phones)
    [ObservableProperty] private double _touchScale = 1;
    [ObservableProperty] private double _touchOpacity = 0.6;
    [ObservableProperty] private bool _touchHaptics = true;

    // Rewind: on, and how much memory it may take
    [ObservableProperty] private bool _rewind = true;
    [ObservableProperty] private int _rewindMemory = 96;

    // Keeping the place a game was left at, to take it up from there
    [ObservableProperty] private bool _saveOnExit = true;
    partial void OnSaveOnExitChanged(bool value) => SaveStore.KeepsPlace = value;

    // How Xbox and Xbox 360 games run: see the constants
    public const string RunsInCore = "Core inside Rewind", RunsInWindow = "Emulator in its own window",
        RunsEmbedded = "Emulator inside Rewind's window";
    [ObservableProperty] private string _xboxMode = RunsInWindow;
    [ObservableProperty] private string _xbox360Mode = RunsInWindow;
    /// <summary>The earlier form of the choice above, still read from old settings.</summary>
    public bool PlayInsideWindow { get; set; }

    // Updates
    [ObservableProperty] private bool _checkUpdates = true;

    // Library: asking the databases for pictures tells them which games you have
    [ObservableProperty] private bool _downloadArt = true;

    // Big Picture is a mode of the app, not a theme: it works with any layout
    [ObservableProperty] private bool _bigPictureMode;

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rewind", "settings.json");

    public static AppSettings Load()
    {
        var s = new AppSettings { _loading = true };
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (loaded is not null) s.CopyFrom(loaded);
            }
        }
        catch { /* corrupt settings file: fall back to defaults */ }
        s._loading = false;
        L.Use(s.Language);
        s.PropertyChanged += (_, _) => s.Save();
        return s;
    }

    private void CopyFrom(AppSettings o)
    {
        Language = o.Language; SetupDone = o.SetupDone;
        ThemeName = o.ThemeName; LayoutName = o.LayoutName;
        Scaling = o.Scaling; Filter = o.Filter; VSync = o.VSync; ShowFps = o.ShowFps;
        CheckUpdates = o.CheckUpdates; DownloadArt = o.DownloadArt; BigPictureMode = o.BigPictureMode;
        XboxMode = o.XboxMode; Xbox360Mode = o.Xbox360Mode;
        if (o.PlayInsideWindow) XboxMode = Xbox360Mode = RunsEmbedded;
        TouchScale = o.TouchScale; TouchOpacity = o.TouchOpacity; TouchHaptics = o.TouchHaptics;
        Rewind = o.Rewind; RewindMemory = o.RewindMemory; SaveOnExit = o.SaveOnExit;
        Volume = o.Volume; Muted = o.Muted; LatencyMs = o.LatencyMs;
    }

    public void Save()
    {
        if (_loading) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch { /* a failed save must never crash the UI */ }
    }
}
