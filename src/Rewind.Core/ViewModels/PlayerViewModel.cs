using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rewind.Core.Emulation;
using Rewind.Core.Input;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.Sync;
using Rewind.Core.Updates;

namespace Rewind.Core.ViewModels;

/// <summary>A disc that can be put in while playing.</summary>
public sealed record DiscChoice(string Label, bool Inserted, Action Insert);

public partial class PlayerViewModel : ObservableObject, IDisposable
{
    /// <summary>The games of the library, among which the other discs of this one are.</summary>
    public Func<IReadOnlyList<GameItem>> Library { get; init; } = Array.Empty<GameItem>;

    private static string WithoutDisc(string title) => System.Text.RegularExpressions.Regex.Replace(title,
        @"\s*\((Disc|Disk|CD) ?[0-9A-Z]+\)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The core's own list where it has several discs, as from a playlist; otherwise the other discs of this game
    /// found in the library. Empty when there is only the one.
    /// </summary>
    public IReadOnlyList<DiscChoice> Discs
    {
        get
        {
            if (Runner is not { } runner) return Array.Empty<DiscChoice>();
            var name = WithoutDisc(Game.Title);
            var files = Library().Where(g => g.System == Game.System && !g.IsMissing && g.RomPath is not null
                    && g.Title != name && WithoutDisc(g.Title).Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(g => g.Title).ToList();
            if (files.Count > 1 && runner.DiscCount > 0)
                return files.Select(g => new DiscChoice(g.Title, g.RomPath == runner.DiscPath, () => runner.InsertDiscFile(g.RomPath!))).ToList();
            return runner.DiscCount > 1
                ? Enumerable.Range(0, runner.DiscCount).Select(i => new DiscChoice(L.F("Disc {0}", i + 1), i == runner.Disc, () => runner.ChangeDisc(i))).ToList()
                : Array.Empty<DiscChoice>();
        }
    }

    private readonly INavigator _nav;
    private readonly IReadOnlyList<BindingRow> _bindings;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    private readonly AppSettings _settings;
    private readonly UpdatesViewModel _updates;
    private readonly IGamepads? _gamepads;
    private readonly SyncService? _sync;

    private static readonly HashSet<string> StickSystems = new()
        { "Nintendo 64", "GameCube", "Wii", "PlayStation", "PlayStation 2", "PSP", "Dreamcast", "Saturn", "PlayStation 3", "Xbox", "Xbox 360",
          "Nintendo 3DS", "PlayStation Vita" };
    private bool _closed;
    private readonly Func<int, double, IAudioOutput>? _createAudio;

    public PlayerViewModel(GameItem game, INavigator nav, IReadOnlyList<BindingRow> bindings,
        AppSettings settings, Func<int, double, IAudioOutput>? createAudio, UpdatesViewModel updates,
        IGamepads? gamepads = null, SyncService? sync = null)
    {
        _settings = settings;
        _createAudio = createAudio;
        _updates = updates;
        _gamepads = gamepads;
        _sync = sync;
        Game = game;
        _nav = nav;
        _bindings = bindings;
        Start();
    }

    public GameItem Game { get; }
    /// <summary>Asked to begin again, not from where the game was left.</summary>
    public bool FromStart { get; init; }
    public AppSettings Settings => _settings;
    /// <summary>The key of the core running the game; empty before it starts.</summary>
    public string CoreKey => _playing?.Key ?? "";
    private CoreComponent? _playing;
    public string Title => Game.Title;
    public string SystemName => Game.System;
    /// <summary>Appears after the saves are synced; the view starts it.</summary>
    public EmulationRunner? Runner { get; private set; }
    /// <summary>The newest picture of the game, kept for a view that replaces the current one.</summary>
    public PixelFrame? LastFrame { get; set; }

    /// <summary>Set while the user has to choose between two saves before playing.</summary>
    [ObservableProperty] private ConflictItem? _conflict;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PauseText)), NotifyPropertyChangedFor(nameof(ShowPauseMenu))]
    private bool _isPaused;

    /// <summary>The menu that comes up over a paused game: it works with a controller as well as the mouse.</summary>
    public bool ShowPauseMenu => IsPaused && CanControl;

    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _screenMessage = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SlotText))] private int _slot = 1;
    public string SlotText => L.F("Slot {0}", Slot);

    public string PauseText => L.T(IsPaused ? "Resume" : "Pause");
    public int[] Slots { get; } = { 1, 2, 3, 4, 5 };
    public bool CanControl => Runner is not null;

    /// <summary>Set while a standalone emulator's window is shown inside ours.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmbedded))] private int? _embeddedProcessId;
    public bool IsEmbedded => EmbeddedProcessId is not null;
    /// <summary>The page has been left: the game must end, not just move to another view.</summary>
    public bool IsClosed => _closed;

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
        try
        {
            var inWindow = OperatingSystem.IsWindows() && AppSettings.RunsEmbedded
                == (Game.System == "Xbox" ? _settings.XboxMode : _settings.Xbox360Mode);
            ScreenMessage = emulator.Launch(Game.RomPath!, inWindow);
            if (inWindow) EmbeddedProcessId = emulator.RunningProcessId;
        }
        catch (Exception e) { ScreenMessage = L.F("{0} could not start: {1}", emulator.Name, e.Message); }
    }

    private static string MissingXboxFiles() => string.Join(", ", new[] { "mcpx_1.0.bin", "Complex_4627v1.03.bin", "xbox_hdd.qcow2" }
        .Where(name => !File.Exists(Path.Combine(SaveStore.SystemFolder, "xemu", name))));

    private void Start()
    {
        if (Game.RomPath is null || Game.IsMissing)
        {
            ScreenMessage = L.T("The game file was not found.");
            return;
        }
        if (SaveHome.Moving)
        {
            ScreenMessage = L.T("Your saves are being moved. Try again in a moment.");
            return;
        }
        // A console with both a core and an emulator of its own is run as the user chose.
        var mode = Game.System switch { "Xbox" => _settings.XboxMode, "Xbox 360" => _settings.Xbox360Mode, _ => null };
        var component = _updates.Components.Select(i => i.Component).Where(c => c.Systems.Contains(Game.System))
            .OrderBy(c => mode is null || (c is CoreComponent) == (mode == AppSettings.RunsInCore) ? 0 : 1)
            .FirstOrDefault();
        if (component is null)
        {
            ScreenMessage = L.F("{0} games cannot be played yet.", Game.System);
            return;
        }
        if (component.Installed is null)
        {
            Download = _updates.ItemFor(component);
            ScreenMessage = L.F("{0} is needed to play {1} games.", component.Name, Game.System);
            // A core is small: fetch it now and start the game, no extra click. A whole emulator waits for the button.
            if (component is CoreComponent) _ = DownloadAndPlayAsync();
            return;
        }
        if (component is ExternalEmulator emulator)
        {
            StartExternal(emulator);
            return;
        }
        var core = (CoreComponent)component;
        if (core.Key == "xemu" && MissingXboxFiles() is { Length: > 0 } missing)
        {
            ScreenMessage = L.F("The Xbox core needs these files: {0}. Put them in a folder named BIOS next to your games and scan again, or choose another way to run Xbox games in Settings > Video.", missing);
            return;
        }
        if (_sync is { IsOn: true }) _ = SyncThenRunAsync(core);
        else Run(core);
    }

    private CoreComponent? _core;

    private async Task SyncThenRunAsync(CoreComponent core)
    {
        _core = core;
        ScreenMessage = L.T("Syncing saves…");
        Continue(await _sync!.BeforePlayAsync(Game));
    }

    private void Continue(SyncReport report)
    {
        if (_closed || _core is null) return;
        if (report.Result is { Outcome: SyncOutcome.Conflict } result)
        {
            Conflict = ConflictItem.From(Game, result);
            ScreenMessage = L.T("This device and the cloud both have new saves for this game.");
            return;
        }
        Conflict = null;
        Run(_core);
        if (report.Error is not null) StatusMessage = L.F("Sync failed, playing with this device's saves. {0}", report.Error);
    }

    [RelayCommand] private async Task KeepDeviceAsync() => await ResolveAsync(true);
    [RelayCommand] private async Task KeepCloudAsync() => await ResolveAsync(false);

    private async Task ResolveAsync(bool keepThisDevice)
    {
        if (Conflict is null) return;
        Conflict = null;
        ScreenMessage = L.T("Syncing saves…");
        Continue(await _sync!.ResolveAsync(Game, keepThisDevice));
    }

    // Nothing is overwritten: the choice comes up again after the game.
    [RelayCommand]
    private void PlayWithoutSync()
    {
        if (Conflict is null || _core is null) return;
        Conflict = null;
        Run(_core);
    }

    private void Run(CoreComponent component)
    {
        _playing = component;
        ScreenMessage = "";
        var core = component.LibraryPath!;
        var latency = _settings.LatencyMs;

        Runner = new EmulationRunner(core, Game.RomPath!, Game.Id,
            _createAudio is null ? null : rate => _createAudio(rate, latency),
            _settings.Muted ? 0f : (float)(_settings.Volume / 100), latency, Game.System == "Nintendo 64",
            $"{component.Key} {component.Installed!.Id}".Trim(),
            _gamepads, !StickSystems.Contains(Game.System), component.Key, OptionStore.Merged(component.Key, Game.Id),
            _settings.Rewind && !HeavySystems.Contains(Game.System) ? _settings.RewindMemory : 0) { IsPaused = IsPaused };
        Runner.RewindChanged += () => OnUi(() => OnPropertyChanged(nameof(CanRewind)));
        Runner.Failed += message => OnUi(() => ScreenMessage = message);
        Runner.Status += message => OnUi(() => StatusMessage = message);
        StatusMessage = Game.System == "Nintendo 64"
            ? L.T("Arrows: stick · X: A · Z: B · Space: Z trigger · I J K L: C buttons")
            : L.T("Keys are set in Settings > Controls.");
        if (_gamepads?.Names is { Count: > 0 } names) StatusMessage = L.F("Controller: {0}", string.Join(", ", names));
        if (component.Key == "ppsspp" && !PspAssets.Present)
        {
            StatusMessage = L.T("PSP fonts are still downloading: start the game again if text is missing.");
            _ = PspAssets.EnsureAsync();
        }
        OnPropertyChanged(nameof(CanControl));
        OnPropertyChanged(nameof(ShowPauseMenu));
        OnPropertyChanged(nameof(Runner));
        OnPropertyChanged(nameof(CanRewind));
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
    [RelayCommand] private void NextSlot() => Slot = Slot % Slots.Length + 1;
    [RelayCommand] private void PreviousSlot() => Slot = (Slot + Slots.Length - 2) % Slots.Length + 1;
    [RelayCommand] private void Resume() => IsPaused = false;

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
        if (Runner is null) return;
        Runner.IsPaused = value;
        // A button let go over the menu is never heard of.
        if (value) Runner.Rewinding = Runner.Scrubbing = false;
    }

    // Their states are tens of megabytes: taking one every moment would stop the game.
    private static readonly string[] HeavySystems =
        { "PlayStation 2", "PlayStation 3", "PSP", "Dreamcast", "GameCube", "Wii", "Xbox", "Xbox 360", "Nintendo 3DS", "PlayStation Vita" };

    public bool CanRewind => Runner is { CanRewind: true };

    /// <summary>Set while the place is being saved on the way out: nothing else is to be done meanwhile.</summary>
    [ObservableProperty] private bool _isSaving;

    [RelayCommand]
    private async Task BackAsync()
    {
        if (IsSaving) return;
        if (Runner is { WillSave: true } runner)
        {
            IsSaving = true;
            await runner.SaveBeforeLeaving();
            IsSaving = false;
            if (_closed) return; // left some other way meanwhile
        }
        _nav.ExitGame();
    }
    [RelayCommand] private void TogglePause() => IsPaused = !IsPaused;

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        Runner?.Dispose();
        if (_sync is { IsOn: true } && _core is not null)
            _ = _sync.AfterPlayAsync(Game, Runner?.Stopped ?? Task.CompletedTask);
    }
}
