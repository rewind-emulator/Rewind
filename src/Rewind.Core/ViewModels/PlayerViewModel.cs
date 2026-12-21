using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Emulation;
using Rewind.Core.Input;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.Updates;

namespace Rewind.Core.ViewModels;

public partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly INavigator _nav;
    private readonly IReadOnlyList<BindingRow> _bindings;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    private readonly AppSettings _settings;
    private readonly UpdatesViewModel _updates;
    private readonly IGamepads? _gamepads;

    private static readonly HashSet<string> StickSystems = new()
        { "Nintendo 64", "GameCube", "Wii", "PlayStation", "PlayStation 2", "PSP", "Dreamcast", "Saturn" };
    private bool _closed;
    private readonly Func<int, double, IAudioOutput>? _createAudio;

    public PlayerViewModel(GameItem game, INavigator nav, IReadOnlyList<BindingRow> bindings,
        AppSettings settings, Func<int, double, IAudioOutput>? createAudio, UpdatesViewModel updates,
        IGamepads? gamepads = null)
    {
        _settings = settings;
        _createAudio = createAudio;
        _updates = updates;
        _gamepads = gamepads;
        Game = game;
        _nav = nav;
        _bindings = bindings;
        Start();
    }

    public GameItem Game { get; }
    public string Title => Game.Title;
    public string SystemName => Game.System;
    public EmulationRunner? Runner { get; private set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PauseText))]
    private bool _isPaused;

    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _screenMessage = "";

    [ObservableProperty] private int _slot = 1;

    public string PauseText => IsPaused ? "Resume" : "Pause";
    public int[] Slots { get; } = { 1, 2, 3, 4, 5 };
    public bool CanControl => Runner is not null;

    /// <summary>Set when the program for this console still has to be downloaded.</summary>
    [ObservableProperty] private ComponentItem? _download;

    [RelayCommand]
    private async Task DownloadAndPlayAsync()
    {
        if (Download is not { } item) return;
        await item.InstallAsync();
        // Start over, unless the user left the page meanwhile.
        if (!_closed && item.Component.Installed is not null) _nav.Play(Game);
    }

    private void StartExternal(ExternalEmulator emulator)
    {
        try { ScreenMessage = emulator.Launch(Game.RomPath!); }
        catch (Exception e) { ScreenMessage = $"{emulator.Name} could not start: {e.Message}"; }
    }

    private void Start()
    {
        if (Game.RomPath is null || Game.IsMissing)
        {
            ScreenMessage = "The game file was not found.";
            return;
        }
        var component = _updates.Components.Select(i => i.Component).FirstOrDefault(c => c.Systems.Contains(Game.System));
        if (component is null)
        {
            ScreenMessage = $"{Game.System} games cannot be played yet.";
            return;
        }
        if (component.Installed is null)
        {
            Download = _updates.ItemFor(component);
            ScreenMessage = $"{component.Name} is needed to play {Game.System} games.";
            return;
        }
        if (component is ExternalEmulator emulator)
        {
            StartExternal(emulator);
            return;
        }
        var core = ((CoreComponent)component).LibraryPath!;
        var latency = _settings.LatencyMs;

        Runner = new EmulationRunner(core, Game.RomPath, Game.Id,
            _createAudio is null ? null : rate => _createAudio(rate, latency),
            _settings.Muted ? 0f : (float)(_settings.Volume / 100), latency, Game.System == "Nintendo 64",
            $"{component.Key} {component.Installed.Id}".Trim(),
            _gamepads, !StickSystems.Contains(Game.System));
        Runner.Failed += message => OnUi(() => ScreenMessage = message);
        Runner.Status += message => OnUi(() => StatusMessage = message);
        StatusMessage = Game.System == "Nintendo 64"
            ? "Arrows: stick · X: A · Z: B · Space: Z trigger · I J K L: C buttons"
            : "Keys are set in Settings > Controls.";
        if (_gamepads?.Names is { Count: > 0 } names) StatusMessage = "Controller: " + string.Join(", ", names);
    }

    // Runner events arrive on the emulation thread.
    private void OnUi(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }

    [RelayCommand] private void SaveState() => Runner?.SaveState(Slot);
    [RelayCommand] private void LoadState() => Runner?.LoadState(Slot);
    [RelayCommand] private void Reset() => Runner?.Reset();

    /// <summary>Returns true when the key is bound to a joypad button.</summary>
    public bool HandleKey(string key, bool pressed)
    {
        var handled = false;
        foreach (var row in _bindings)
        {
            if (row.Key != key) continue;
            Runner?.SetButton(row.Target, pressed);
            handled = true;
        }
        return handled;
    }

    partial void OnIsPausedChanged(bool value)
    {
        if (Runner is not null) Runner.IsPaused = value;
    }

    [RelayCommand] private void Back() => _nav.ExitGame();
    [RelayCommand] private void TogglePause() => IsPaused = !IsPaused;

    public void Dispose()
    {
        _closed = true;
        Runner?.Dispose();
    }
}
