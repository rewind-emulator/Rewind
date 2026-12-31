using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Input;
using Rewind.Core.Emulation;
using Rewind.Core.Services;

namespace Rewind.Core.ViewModels;

// ---- Appearance ----------------------------------------------------------

public partial class ThemeOption : ObservableObject
{
    public ThemeOption(string name, string back, string card, string accent, string text)
    { Name = name; Back = back; Card = card; Accent = accent; Text = text; }

    public string Name { get; }
    public string Back { get; }
    public string Card { get; }
    public string Accent { get; }
    public string Text { get; }

    [ObservableProperty] private bool _isSelected;
}

public partial class LayoutOption : ObservableObject
{
    public LayoutOption(string name, string description) { Name = name; Description = description; }
    public string Name { get; }
    public string Description { get; }

    [ObservableProperty] private bool _isSelected;
}

public partial class AppearanceViewModel : ObservableObject
{
    public AppearanceViewModel(AppSettings settings)
    {
        Settings = settings;
        Themes = new ObservableCollection<ThemeOption>
        {
            new("Midnight",  "#14161C", "#222632", "#5B8CFF", "#E6E8EE"),
            new("Daylight",  "#F6F7FB", "#E4E8F2", "#2F6BFF", "#1B1F2A"),
            new("Game Boy",  "#9BBC0F", "#8BAC0F", "#0F380F", "#0F380F"),
            new("Synthwave", "#1A0B2E", "#2D1250", "#FF3CAC", "#F4E9FF"),
        };
        Layouts = new ObservableCollection<LayoutOption>
        {
            new("Classic", "Sidebar on the left, content on the right"),
            new("Top bar", "Navigation across the top, more room for games"),
        };
        Sync();
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.ThemeName) or nameof(AppSettings.LayoutName)) Sync();
        };
    }

    public AppSettings Settings { get; }
    public string[] Languages { get; } = L.Languages.Select(l => l.Name).ToArray();
    public string Language
    {
        get => L.Languages.First(l => l.Code == L.Code).Name;
        set { if (value is not null) Settings.Language = L.Languages.First(l => l.Name == value).Code; }
    }
    public ObservableCollection<ThemeOption> Themes { get; }
    public ObservableCollection<LayoutOption> Layouts { get; }

    private void Sync()
    {
        foreach (var t in Themes) t.IsSelected = t.Name == Settings.ThemeName;
        foreach (var l in Layouts) l.IsSelected = l.Name == Settings.LayoutName;
    }

    [RelayCommand] private void SelectTheme(ThemeOption? t) { if (t is not null) Settings.ThemeName = t.Name; }
    [RelayCommand] private void SelectLayout(LayoutOption? l) { if (l is not null) Settings.LayoutName = l.Name; }
}

// ---- Video / Audio -------------------------------------------------------

public partial class VideoSettingsViewModel : ObservableObject
{
    public VideoSettingsViewModel(AppSettings settings) => Settings = settings;
    public AppSettings Settings { get; }
    public string[] ScalingModes { get; } = { "Fit to window", "Integer scale", "Stretch", "Original size" };
    public string[] Filters { get; } = { "Sharp pixels", "Smooth", "CRT scanlines" };
}

/// <summary>How games are run and kept: nothing about how they look or sound.</summary>
public partial class PlayingSettingsViewModel : ObservableObject
{
    public PlayingSettingsViewModel(AppSettings settings) => Settings = settings;
    public AppSettings Settings { get; }
    public int[] RewindMemories { get; } = { 32, 64, 96, 128, 256 };
    /// <summary>Embedding another program's window is only possible on Windows.</summary>
    public string[] RunModes { get; } = OperatingSystem.IsWindows()
        ? new[] { AppSettings.RunsInCore, AppSettings.RunsInWindow, AppSettings.RunsEmbedded }
        : new[] { AppSettings.RunsInCore, AppSettings.RunsInWindow };
}

public partial class AudioSettingsViewModel : ObservableObject
{
    public AudioSettingsViewModel(AppSettings settings) => Settings = settings;
    public AppSettings Settings { get; }
}

// ---- Controls ------------------------------------------------------------

public partial class BindingRow : ObservableObject
{
    public BindingRow(string button, GameButton target, string key) { Button = button; Target = target; _key = key; }
    public string Button { get; }
    public GameButton Target { get; }
    public string[] Keys => ControlsSettingsViewModel.AllKeys;
    [ObservableProperty] private string _key;
}

public partial class ControlsSettingsViewModel : ObservableObject
{
    public static string[] AllKeys { get; } =
    {
        "Up", "Down", "Left", "Right", "Z", "X", "A", "S", "Q", "W", "Enter", "Space", "Right Shift", "Tab",
        "I", "J", "K", "L",
    };

    private readonly IGamepads? _gamepads;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    public ControlsSettingsViewModel(IReadOnlyList<BindingRow> rows, IGamepads? gamepads)
    {
        Rows = rows;
        _gamepads = gamepads;
        if (gamepads is not null) gamepads.Changed += () => _ui?.Post(_ => OnPropertyChanged(nameof(ControllerText)), null);
    }

    public string ControllerText => _gamepads?.Names is { Count: > 0 } names
        ? string.Join("\n", names.Select((name, i) => L.F("Player {0}: {1}", i + 1, name)))
        : L.T("No controller connected. Plug one in; it works without any setup.");

    public IReadOnlyList<BindingRow> Rows { get; }

    public static IReadOnlyList<BindingRow> Defaults() => new BindingRow[]
    {
        new("D-pad up", GameButton.Up, "Up"), new("D-pad down", GameButton.Down, "Down"),
        new("D-pad left", GameButton.Left, "Left"), new("D-pad right", GameButton.Right, "Right"),
        new("A", GameButton.A, "X"), new("B", GameButton.B, "Z"),
        new("X", GameButton.X, "S"), new("Y", GameButton.Y, "A"),
        new("L", GameButton.L, "Q"), new("R", GameButton.R, "W"),
        new("Start", GameButton.Start, "Enter"), new("Select", GameButton.Select, "Right Shift"),
        new("L2 (N64 Z)", GameButton.L2, "Space"), new("R2", GameButton.R2, "Tab"),
        new("Right stick up (C)", GameButton.RightStickUp, "I"), new("Right stick down (C)", GameButton.RightStickDown, "K"),
        new("Right stick left (C)", GameButton.RightStickLeft, "J"), new("Right stick right (C)", GameButton.RightStickRight, "L"),
    };
}

// ---- Game folders --------------------------------------------------------

public sealed partial class FoldersSettingsViewModel : ObservableObject
{
    public FoldersSettingsViewModel(GameCatalog catalog, AppSettings settings)
    {
        Catalog = catalog;
        Settings = settings;
        catalog.Changed += () =>
        {
            OnPropertyChanged(nameof(Folders));
            _asked = false;
            OnPropertyChanged(nameof(RemoveMissingText));
            OnPropertyChanged(nameof(HasMissing));
            OnPropertyChanged(nameof(HasRemoved));
            OnPropertyChanged(nameof(RestoreText));
        };
    }

    public GameCatalog Catalog { get; }
    public AppSettings Settings { get; }
    public IReadOnlyList<string> Folders => Catalog.Folders;

    public bool HasRemoved => Catalog.RemovedCount > 0;
    public string RestoreText => L.F("Restore removed games ({0})", Catalog.RemovedCount);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Restore() => Catalog.RestoreRemoved();

    private bool _asked;
    public bool HasMissing => Catalog.MissingCount > 0;
    public string RemoveMissingText => _asked
        ? L.F("Press again to remove {0} games (saves are kept)", Catalog.MissingCount)
        : L.F("Remove missing games ({0})", Catalog.MissingCount);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void RemoveMissing()
    {
        if (_asked) { Catalog.RemoveMissing(); return; }
        _asked = true;
        OnPropertyChanged(nameof(RemoveMissingText));
    }
}

// ---- Consoles ----

/// <summary>Each console's emulator settings, for all of its games.</summary>
public sealed class ConsolesSettingsViewModel : ObservableObject
{
    private readonly UpdatesViewModel _updates;
    public ConsolesSettingsViewModel(UpdatesViewModel updates) => _updates = updates;
    public IReadOnlyList<Library.ConsoleEntry> Consoles => Library.ConsoleList.Playable(_updates.Components.Select(i => i.Component));
}

// ---- Settings hub --------------------------------------------------------

public partial class SettingsSection : ObservableObject
{
    public SettingsSection(string title, object page) { Title = title; Page = page; }
    public string Title { get; }
    public object Page { get; }
    [ObservableProperty] private bool _isActive;
}

public partial class SettingsViewModel : ObservableObject
{
    public SettingsViewModel(AppSettings settings, CloudSyncViewModel cloud, IReadOnlyList<BindingRow> bindings, GameCatalog catalog, UpdatesViewModel updates, IGamepads? gamepads)
    {
        Sections = new ObservableCollection<SettingsSection>
        {
            new("Game folders", new FoldersSettingsViewModel(catalog, settings)),
            new("Appearance", new AppearanceViewModel(settings)),
            new("Video", new VideoSettingsViewModel(settings)),
            new("Audio", new AudioSettingsViewModel(settings)),
            new("Playing", new PlayingSettingsViewModel(settings)),
            new("Controls", new ControlsSettingsViewModel(bindings, gamepads)),
            new("Consoles", new ConsolesSettingsViewModel(updates)),
            new("Emulators & updates", updates),
            new("Cloud sync", cloud),
        };
        Open(Sections[0]);
    }

    public string Title => "Settings";
    public ObservableCollection<SettingsSection> Sections { get; }

    [ObservableProperty] private SettingsSection? _selectedSection;

    [RelayCommand]
    private void Open(SettingsSection? s)
    {
        if (s is null) return;
        foreach (var x in Sections) x.IsActive = x == s;
        SelectedSection = s;
    }
}
