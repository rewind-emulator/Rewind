using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Emulation;
using Rewind.Core.Models;
using Rewind.Core.Library;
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
    private bool _closed;
    private readonly Func<int, double, IAudioOutput>? _createAudio;

    public PlayerViewModel(GameItem game, INavigator nav, IReadOnlyList<BindingRow> bindings,
        AppSettings settings, Func<int, double, IAudioOutput>? createAudio, UpdatesViewModel updates)
    {
        _settings = settings;
        _createAudio = createAudio;
        _updates = updates;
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

    private void StartExternal(Emulator emulator)
    {
        try
        {
            if (emulator.Key == "xemu" && !XboxDisc.CanXemuRead(Game.RomPath!))
            {
                ScreenMessage = "xemu only reads XISO images. Convert this full disc dump or extracted folder first.";
                return;
            }
            emulator.Launch(Game.RomPath!);
            ScreenMessage = $"Running in {emulator.Name}. It has its own window and settings.";
        }
        catch (Exception e) { ScreenMessage = $"{emulator.Name} could not start: {e.Message}"; }
    }

    private void Start()
    {
        if (Game.RomPath is null || Game.IsMissing)
        {
            ScreenMessage = "The game file was not found.";
            return;
        }
        var component = ComponentCatalog.ForSystem(Game.System);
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
        if (component is Emulator emulator)
        {
            StartExternal(emulator);
            return;
        }
        var core = ((LibretroCore)component).DllPath!;
        var latency = _settings.LatencyMs;

        Runner = new EmulationRunner(core, Game.RomPath, Game.Id,
            _createAudio is null ? null : rate => _createAudio(rate, latency),
            _settings.Muted ? 0f : (float)(_settings.Volume / 100), latency, Game.System == "Nintendo 64");
        Runner.Failed += message => OnUi(() => ScreenMessage = message);
        Runner.Status += message => OnUi(() => StatusMessage = message);
        StatusMessage = Game.System == "Nintendo 64"
            ? "Arrows: stick · X: A · Z: B · Space: Z trigger · I J K L: C buttons"
            : "Keys are set in Settings > Controls.";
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
