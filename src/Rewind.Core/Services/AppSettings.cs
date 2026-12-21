using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rewind.Core.Services;

/// <summary>User settings, saved as JSON in the user's app-data folder on every change.</summary>
public partial class AppSettings : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private bool _loading;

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

    // Updates
    [ObservableProperty] private bool _checkUpdates = true;

    // Cloud sync
    [ObservableProperty] private string _providerName = "";
    [ObservableProperty] private bool _syncBattery = true;
    [ObservableProperty] private bool _syncStates = true;
    [ObservableProperty] private bool _syncSettings;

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
        s.PropertyChanged += (_, _) => s.Save();
        return s;
    }

    private void CopyFrom(AppSettings o)
    {
        ThemeName = o.ThemeName; LayoutName = o.LayoutName;
        Scaling = o.Scaling; Filter = o.Filter; VSync = o.VSync; ShowFps = o.ShowFps;
        CheckUpdates = o.CheckUpdates;
        Volume = o.Volume; Muted = o.Muted; LatencyMs = o.LatencyMs;
        ProviderName = o.ProviderName; SyncBattery = o.SyncBattery; SyncStates = o.SyncStates; SyncSettings = o.SyncSettings;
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
