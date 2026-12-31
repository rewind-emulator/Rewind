using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Rewind.Core.Input;
using Rewind.Core.Services;

namespace Rewind.Core.Emulation;

/// <summary>A frame already converted to 32-bit BGRA, tightly packed.</summary>
/// <param name="Aspect">The shape it is meant to be shown in, width to height; its pixels need not be square.</param>
public sealed record PixelFrame(byte[] Bgra, int Width, int Height, double Aspect = 0);

/// <summary>
/// Runs one game on its own thread at the console's frame rate. All native calls happen on that thread.
/// Events are raised on the emulation thread; subscribers marshal to the UI themselves.
/// </summary>
public sealed class EmulationRunner : IDisposable
{
    private readonly string _corePath;
    private readonly string _romPath;
    private readonly bool[] _buttons = new bool[20];
    private readonly bool _n64;
    private readonly CancellationTokenSource _cancel = new();
    private readonly SaveStore _saves;
    private readonly string _coreBuild;
    private readonly IGamepads? _gamepads;
    private readonly bool _stickIsDpad;
    private readonly ConcurrentQueue<Action<ICoreSession>> _commands = new();
    private byte[]? _lastBattery;
    private Thread? _thread;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _paused;

    private readonly string _coreKey;
    private readonly IReadOnlyDictionary<string, string> _options;
    private volatile bool _fastForward;
    private readonly Func<int, IAudioOutput>? _createAudio;
    private readonly float _volume;
    private readonly double _latencyMs;

    public EmulationRunner(string corePath, string romPath, string gameId, Func<int, IAudioOutput>? createAudio = null, float volume = 1f, double latencyMs = 64, bool n64 = false, string coreBuild = "",
        IGamepads? gamepads = null, bool stickIsDpad = false, string coreKey = "", IReadOnlyDictionary<string, string>? options = null,
        int rewindMegabytes = 0)
    {
        if (rewindMegabytes > 0) _history = new RewindBuffer(rewindMegabytes * 1048576L);
        _coreKey = coreKey;
        _options = options ?? new Dictionary<string, string>();
        _n64 = n64;
        _createAudio = createAudio;
        _volume = volume;
        _latencyMs = latencyMs;
        _corePath = corePath;
        _romPath = romPath;
        DiscPath = romPath;
        _saves = new SaveStore(gameId);
        _coreBuild = coreBuild;
        _gamepads = gamepads;
        _stickIsDpad = stickIsDpad;
    }

    public event Action<PixelFrame>? FrameReady;
    public event Action<string>? Failed;
    public event Action<string>? Status;

    /// <summary>Completes once the last save has been written.</summary>
    public Task Stopped => _stopped.Task;

    /// <summary>Whether leaving now would save the place, which can take a while.</summary>
    public bool WillSave => WorthKeeping;

    /// <summary>
    /// Makes the save on the way out now, while the game's screen is still there; done when the task is. Saving
    /// after the screen has gone crashed ARMSX2.
    /// </summary>
    public Task SaveBeforeLeaving()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _commands.Enqueue(s =>
        {
            try
            {
                if (WorthKeeping) { Guard(() => SaveWhereLeft(s)); _savedOnLeaving = true; }
            }
            finally { done.TrySetResult(); }
        });
        // Done only once it is on disk, so that "Saving" means what it says.
        return Task.WhenAny(done.Task.ContinueWith(_ => _writing, TaskScheduler.Default).Unwrap(), Stopped);
    }

    /// <summary>
    /// Saves where the game is, as leaving would, but goes on playing: a phone may end an app in the background
    /// without another word.
    /// </summary>
    public void KeepPlace() => _commands.Enqueue(s =>
    {
        if (WorthKeeping) Guard(() => SaveWhereLeft(s));
    });

    // ---- Rewind ----

    // Larger states, or slower ones, would make the game stutter: rewind is then switched off for the game.
    private const int LargestState = 24 * 1048576;
    private const double SlowestCapture = 28, StepMilliseconds = 50;

    private RewindBuffer? _history;
    // A moment is packed away from the game's thread; whoever touches the history next waits for it.
    private Task _packing = Task.CompletedTask;
    private double _packed;
    private bool _travelled;
    private volatile bool _rewindHeld, _scrubbing;
    private int _scrub, _interval = 6, _sinceCapture, _captures;
    private double _cost;

    /// <summary>False when there is nothing to rewind with: switched off, or too heavy for this game.</summary>
    public bool CanRewind => _history is not null;
    public event Action? RewindChanged;

    /// <summary>Goes back through the game for as long as it is true.</summary>
    public bool Rewinding { get => _rewindHeld; set => _rewindHeld = value; }

    /// <summary>The game stands still while true, moved about by <see cref="Scrub"/>.</summary>
    public bool Scrubbing { get => _scrubbing; set => _scrubbing = value; }

    /// <summary>Moves back (negative) or forward through the remembered moments.</summary>
    public void Scrub(int steps) => Interlocked.Add(ref _scrub, steps);

    private void Remember(ICoreSession session)
    {
        if (_history is null || _resumePending || ++_sinceCapture < _interval) return;
        _sinceCapture = 0;
        var clock = Stopwatch.StartNew();
        var history = _history;
        _packing.Wait();
        var state = session.SaveState(history.Spare);
        if (state is null || state.Length > LargestState)
        {
            StopRemembering(state is null ? "this emulator cannot save states" : "this game's states are too large");
            return;
        }
        _packing = Task.Run(() =>
        {
            var packing = Stopwatch.StartNew();
            history.Push(state);
            _packed = packing.Elapsed.TotalMilliseconds;
        });
        var taken = clock.Elapsed.TotalMilliseconds;
        // The first one is slow for reasons of its own.
        if (++_captures == 1) return;
        _cost = _captures == 2 ? taken : _cost * 0.8 + taken * 0.2;
        if (_captures == 10) Console.WriteLine($"RewindHistory: {state.Length / 1024} KB, save {taken:0.0} ms, pack {_packed:0.0} ms aside");
        if (_captures > 10 && _cost > SlowestCapture) { StopRemembering("too slow for this game"); return; }
        // Kept to about a millisecond a frame, on average.
        _interval = Math.Clamp((int)Math.Ceiling(_cost), 6, 28);
    }

    private void StopRemembering(string why)
    {
        _history = null;
        Console.WriteLine($"RewindHistory: off, {why} ({_cost:0.0} ms)");
        Report($"Rewind is off: {why}.");
        RewindChanged?.Invoke();
    }

    // A moment back (or as asked), run for one frame so that it can be seen.
    private void Travel(ICoreSession session, int steps)
    {
        _packing.Wait();
        if (_history?.Move(steps) is not { } state) return;
        _travelled = true;
        _resumePending = false;
        if (!session.LoadState(state)) return;
        session.RunFrame();
        Present(session);
        session.GetAudio(); // unheard
    }

    private bool PadRewinds()
    {
        for (var port = 0; port < IGamepads.Ports; port++)
            if (_gamepads?.Read(port) is { } pad && pad.IsDown(GameButton.Select) && pad.IsDown(GameButton.L2)) return true;
        return false;
    }

    private void Present(ICoreSession session)
    {
        DrawsToScreen = session.TryGetScreenFrame(out var width, out var height);
        if (DrawsToScreen)
        {
            if (_screenSize == (width, height, _aspect)) return;
            _screenSize = (width, height, _aspect);
            ScreenSizeChanged?.Invoke(width, height, _aspect);
        }
        else if (session.GetFrame() is { } frame) FrameReady?.Invoke(ToBgra(frame, _aspect));
    }

    private int _frames;
    private bool _savedOnLeaving, _resumePending;

    // Not after a glance at the title screen, nor before a resume has happened: either would replace the place
    // worth keeping.
    private bool WorthKeeping => SaveOnExit && !_resumePending && _frames > 180;

    public bool IsPaused { get => _paused; set => _paused = value; }

    /// <summary>Runs as fast as the device can; the sound is what of it fits, at its own pitch.</summary>
    public bool FastForward { get => _fastForward; set => _fastForward = value; }

    /// <summary>The kinds of controller the running core offers.</summary>
    public IReadOnlyList<ControllerKind> Controllers { get; private set; } = Array.Empty<ControllerKind>();

    // The shape the core says its picture has; it may change while playing, as when a game turns widescreen on.
    private double _aspect;

    /// <summary>Raised on the emulation thread when the app's window is what needs to know the picture's size.</summary>
    public event Action<int, int, double>? ScreenSizeChanged;
    public bool DrawsToScreen { get; private set; }
    private (int, int, double) _screenSize;
    /// <summary>Called first on the emulation thread, to raise its priority.</summary>
    public Action? ThreadStarted { get; set; }

    public void SetScreen(IntPtr window) => _commands.Enqueue(s => s.SetWindow(window));

    /// <summary>Delivers what is on the window through FrameReady.</summary>
    public void Capture() => _commands.Enqueue(s =>
    {
        if (DrawsToScreen && s.Capture() && s.GetFrame() is { } frame) FrameReady?.Invoke(ToBgra(frame, _aspect));
    });

    /// <summary>Saves where the game is when it is left, to come back to.</summary>
    public bool SaveOnExit { get; set; }
    /// <summary>Starts from where the game was left.</summary>
    public bool ResumeOnStart { get; set; }

    /// <summary>How many discs the core knows of, and which is in the drive.</summary>
    public int DiscCount { get; private set; }
    public int Disc { get; private set; }
    /// <summary>The image in the drive, when it is one the user picked while playing.</summary>
    public string DiscPath { get; private set; }

    public void ChangeDisc(int index) => _commands.Enqueue(s => Insert(s, index, _romPath));

    // Discs added while playing, by path: a core is told of each only once.
    private readonly Dictionary<string, int> _added = new();

    /// <summary>Puts in a disc image of the same game that the core has not seen.</summary>
    public void InsertDiscFile(string path) => _commands.Enqueue(s =>
    {
        if (path == _romPath) { Insert(s, 0, path); return; }
        if (!_added.TryGetValue(path, out var index))
        {
            index = s.AddDisc(path);
            if (index < 0) { Report("This emulator cannot take another disc while running."); return; }
            _added[path] = index;
        }
        Insert(s, index, path);
    });

    private void Insert(ICoreSession session, int index, string path)
    {
        if (!session.InsertDisc(index)) { Report("The disc could not be changed."); return; }
        (Disc, DiscPath) = (index, path);
        DiscCount = session.DiscCount;
        Report("Disc changed.");
    }

    public void SetOption(string key, string value) => _commands.Enqueue(s => s.SetOption(key, value));
    public void SetController(int id) => _commands.Enqueue(s => { s.SetControllerDevice(0, id); _device = id; });
    private int _device;

    // Dolphin's Wii Remote with the Nunchuk puts + and − on R and L, and 1 and 2 on Start and Select. Trade them,
    // so that Start is + here as on a real controller.
    private GameButton OnCore(GameButton button) => _device is not (WiiNunchuk or WiiNunchukPlus) ? button : button switch
    {
        GameButton.Start => GameButton.R,
        GameButton.R => GameButton.Start,
        GameButton.Select => GameButton.L,
        GameButton.L => GameButton.Select,
        _ => button,
    };

    public const int WiiNunchuk = 769, WiiNunchukPlus = 2305;

    /// <summary>Replaces the cheats in force: one code per line.</summary>
    public void SetCheats(string codes) => _commands.Enqueue(s => ApplyCheats(s, codes));

    private static void ApplyCheats(ICoreSession session, string codes)
    {
        session.ResetCheats();
        var index = 0;
        foreach (var code in codes.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            session.SetCheat(index++, true, code);
    }

    public void SetButton(GameButton button, bool pressed) => Volatile.Write(ref _buttons[(int)button], pressed);

    private volatile int _touchAt;
    private volatile bool _touching, _tapped;

    /// <summary>A finger or the mouse on the picture, -32767 to 32767 both ways.</summary>
    public void SetPointer(short x, short y, bool down)
    {
        _touchAt = (ushort)x | y << 16;
        if (down) _tapped = true; // a tap shorter than a frame is still seen
        _touching = down;
    }

    // Requests are queued so that every native call happens on the emulation thread.
    public void Reset() => _commands.Enqueue(s => Report(s.Reset() ? "Game reset" : "This game cannot be reset"));

    public void SaveState(int slot) => _commands.Enqueue(s =>
    {
        if (s.SaveState() is not { } state) { Report("This core cannot save states"); return; }
        SaveStore.Write(_saves.StatePath(slot), state);
        SaveStore.Write(_saves.StateBuildPath(slot), System.Text.Encoding.UTF8.GetBytes(_coreBuild));
        Report($"Saved state to slot {slot}");
    });

    public void LoadState(int slot) => _commands.Enqueue(s =>
    {
        _resumePending = false; // the user chose another place
        if (SaveStore.Read(_saves.StatePath(slot)) is not { } state) { Report($"Slot {slot} is empty"); return; }
        var build = SaveStore.Read(_saves.StateBuildPath(slot)) is { } note ? System.Text.Encoding.UTF8.GetString(note) : _coreBuild;
        var other = build == _coreBuild ? "" : " It was made with a different core build.";
        Report((s.LoadState(state) ? $"Loaded state from slot {slot}." : "That state does not fit this core.") + other);
    });

    // Most cores take a state once they have drawn something. A PS2 has to boot first: PCSX2 and ARMSX2 lose one
    // given to them before the game is running.
    private int ResumeFrame => _coreKey is "armsx2" or "pcsx2" ? 300 : 3;

    // Where-left saves still on their way to disk; a game started right after waits for them.
    private static Task _writing = Task.CompletedTask;

    private void Resume(ICoreSession session)
    {
        _writing.Wait();
        if (SaveStore.Read(_saves.StatePath(SaveStore.AutoSlot)) is not { } state || session.LoadState(state))
        {
            _resumePending = false;
            return;
        }
        if (_frames < ResumeFrame + 600) return; // tried again in a second
        _resumePending = false;
        // Put aside rather than kept in place: leaving must still save where the game is.
        Guard(() => File.Move(_saves.StatePath(SaveStore.AutoSlot), _saves.StatePath(SaveStore.AutoSlot) + ".old", overwrite: true));
        Report("Could not resume: started from the beginning.");
    }

    private void SaveWhereLeft(ICoreSession session)
    {
        var clock = Stopwatch.StartNew();
        if (session.SaveState() is not { } state) { Report("Could not save where you are."); return; }
        var taken = clock.ElapsedMilliseconds;
        // Taking the state needs the emulator; writing tens of megabytes need not hold anyone up.
        _writing = _writing.ContinueWith(_ =>
        {
            Guard(() =>
            {
                SaveStore.Write(_saves.StatePath(SaveStore.AutoSlot), state);
                SaveStore.Write(_saves.StateBuildPath(SaveStore.AutoSlot), System.Text.Encoding.UTF8.GetBytes(_coreBuild));
            });
            Console.WriteLine($"RewindSave: {state.Length / 1048576} MB, taken in {taken} ms, written after {clock.ElapsedMilliseconds} ms");
        }, TaskScheduler.Default);
    }

    private void Report(string message) => Status?.Invoke(message);

    public void Start()
    {
        if (_thread is not null) return; // already running: a new view over the same game
        _thread = new Thread(Run) { IsBackground = true, Name = "Emulation" };
        _thread.Start();
    }

    private void Run()
    {
        var highResolution = OperatingSystem.IsWindows();
        if (highResolution) TimeBeginPeriod(1);
        IAudioOutput? audio = null;
        ThreadStarted?.Invoke();
        try
        {
            // These two only run outside the app's process on Windows (see RemoteSession).
            using ICoreSession session = _coreKey is "xemu" or "xenia_edge" && RemoteSession.Available
                ? new RemoteSession() : new EmulatorSession();
            Directory.CreateDirectory(_saves.CoreFolder);
            session.SetDirectories(SaveStore.SystemFolder, _saves.CoreFolder);
            foreach (var (key, value) in _options)
                if (!key.StartsWith("rewind_") && CoreOption.CanRun(value)) session.SetOption(key, value);
            if (!session.LoadCore(_corePath)) { Failed?.Invoke($"The core could not be loaded. {session.LastError}"); return; }
            if (!session.LoadGame(_romPath)) { Failed?.Invoke($"The core could not open this game. {session.LastError}"); return; }
            LoadBattery(session);
            OptionStore.Remember(_coreKey, session.Options);
            Controllers = ControllerKind.Parse(session.Controllers);
            (DiscCount, Disc) = (session.DiscCount, Math.Max(0, session.Disc));
            // The user's choice; or, so that Wii games accept it, a Wii Remote with the Nunchuk.
            var controller = _options.TryGetValue(OptionStore.Controller, out var chosen) && int.TryParse(chosen, out var id)
                ? id : Controllers.FirstOrDefault(c => c.Name.Contains("Nunchuk", StringComparison.OrdinalIgnoreCase))?.Id;
            if (controller is { } device) { session.SetControllerDevice(0, device); _device = device; }
            if (_options.TryGetValue(OptionStore.Cheats, out var cheats)) ApplyCheats(session, cheats);

            var clock = Stopwatch.StartNew();
            var av = session.GetAvInfo();
            var frameTime = 1000.0 / (av is { Fps: > 0 } ? av.Fps : 60.0);
            var sampleRate = (int)(av?.SampleRate ?? 0);
            audio = OpenAudio(sampleRate);
            var nextBatteryCheck = 5000.0;
            var next = 0.0;
            var silent = 0;
            _resumePending = ResumeOnStart;
            while (!_cancel.IsCancellationRequested)
            {
                while (_commands.TryDequeue(out var command)) Guard(() => command(session));

                if (clock.Elapsed.TotalMilliseconds > nextBatteryCheck)
                {
                    Guard(() => SaveBattery(session));
                    nextBatteryCheck += 5000;
                }

                if (_paused)
                {
                    Thread.Sleep(15);
                    next = clock.Elapsed.TotalMilliseconds;
                    continue;
                }

                var back = _rewindHeld || PadRewinds();
                if (_history is not null && (back || _scrubbing))
                {
                    var asked = Interlocked.Exchange(ref _scrub, 0);
                    Guard(() => Travel(session, back ? -1 : asked));
                    Thread.Sleep((int)StepMilliseconds);
                    next = clock.Elapsed.TotalMilliseconds;
                    continue;
                }
                Interlocked.Exchange(ref _scrub, 0);
                if (_travelled) { _history?.DropAhead(); _travelled = false; }

                SendInput(session);

                session.RunFrame();
                if (++_frames % 30 == 1) _aspect = session.GetAvInfo()?.AspectRatio ?? 0;
                if (_resumePending && _frames >= ResumeFrame && (_frames - ResumeFrame) % 60 == 0) Guard(() => Resume(session));
                Present(session);
                Remember(session);

                // The video clock and the sound card drift apart. Nudge the frame rate by at most 0.5%
                // to keep the audio queue near its target instead of running dry or piling up.
                var pace = 1.0;
                var samples = session.GetAudio();
                if (_fastForward)
                {
                    // Sound that would only pile up and fall behind the picture is left out.
                    if (audio is not null && audio.QueuedFrames < sampleRate * _latencyMs / 1000) audio.Write(samples);
                    next = clock.Elapsed.TotalMilliseconds;
                    continue;
                }
                if (audio is not null)
                {
                    audio.Write(samples);
                    var target = sampleRate * _latencyMs / 1000;
                    pace += Math.Clamp((audio.QueuedFrames - target) / target, -1, 1) * 0.005;
                }

                // One run is not always one video frame: a 30 fps PSP game produces two frames' worth of sound each
                // time. The sound says how much game time went by.
                // Dolphin asks for 120 runs a second and some of them bring no sound: those take no game time of
                // their own. Only a core that stays silent is paced by its frame rate.
                silent = samples.Length > 0 ? 0 : silent + 1;
                var spent = sampleRate > 0 && samples.Length > 0 ? samples.Length / 2 * 1000.0 / sampleRate
                    : sampleRate > 0 && silent <= 8 ? 0 : frameTime;
                next += Math.Min(spent, frameTime * 4) * pace;
                var wait = next - clock.Elapsed.TotalMilliseconds;
                if (wait < -100) next = clock.Elapsed.TotalMilliseconds; // fell far behind: don't race to catch up
                while (next - clock.Elapsed.TotalMilliseconds > 0) Thread.Sleep(1);
            }

            SaveBattery(session);
            if (WorthKeeping && !_savedOnLeaving) Guard(() => SaveWhereLeft(session));
        }
        catch (DllNotFoundException) { Failed?.Invoke(OperatingSystem.IsWindows() ? "RewindCore.dll is missing. Run tools\\build_engine.bat."
            : "The RewindCore library is missing. Run tools/build_engine.sh."); }
        catch (Exception e) { Failed?.Invoke(e.Message); }
        finally
        {
            audio?.Dispose();
            if (highResolution) TimeEndPeriod(1);
            _writing.ContinueWith(_ => _stopped.TrySetResult(), TaskScheduler.Default);
        }
    }

    // The keyboard is player one; controllers are players one to four.
    private void SendInput(ICoreSession session)
    {
        const short Tilted = 16000;
        bool Key(GameButton b) => Volatile.Read(ref _buttons[(int)b]);
        int Keys(GameButton negative, GameButton positive) => (Key(positive) ? short.MaxValue : 0) - (Key(negative) ? short.MaxValue : 0);

        var down = _touching || _tapped;
        _tapped = false;
        var at = _touchAt;
        session.SetPointer((short)at, (short)(at >> 16), down);

        for (var port = 0; port < IGamepads.Ports; port++)
        {
            var pad = _gamepads?.Read(port) ?? default;
            var keyboard = port == 0;

            for (var i = 0; i <= (int)GameButton.R3; i++)
            {
                var button = (GameButton)i;
                var pressed = keyboard && Key(button);
                if (keyboard && _n64)
                {
                    // The core puts N64's A and B on the joypad's B and Y; the arrow keys are the analog stick.
                    pressed = button switch
                    {
                        GameButton.B => Key(GameButton.A),
                        GameButton.Y => Key(GameButton.B),
                        GameButton.A or GameButton.X or GameButton.Up or GameButton.Down or GameButton.Left or GameButton.Right => false,
                        _ => pressed,
                    };
                }

                // Consoles without a stick: the left stick steers like the d-pad.
                pressed |= pad.IsDown(button) || _stickIsDpad && button switch
                {
                    GameButton.Up => pad.LeftY < -Tilted,
                    GameButton.Down => pad.LeftY > Tilted,
                    GameButton.Left => pad.LeftX < -Tilted,
                    GameButton.Right => pad.LeftX > Tilted,
                    _ => false,
                };
                session.SetButton(port, port == 0 ? OnCore(button) : button, pressed);
            }

            var (keyX, keyY) = keyboard && _n64 ? (Keys(GameButton.Left, GameButton.Right), Keys(GameButton.Up, GameButton.Down)) : (0, 0);
            session.SetAnalog(port, 0, keyX != 0 ? keyX : pad.LeftX, keyY != 0 ? keyY : pad.LeftY);

            var (cX, cY) = keyboard
                ? (Keys(GameButton.RightStickLeft, GameButton.RightStickRight), Keys(GameButton.RightStickUp, GameButton.RightStickDown))
                : (0, 0);
            session.SetAnalog(port, 1, cX != 0 ? cX : pad.RightX, cY != 0 ? cY : pad.RightY);
        }
    }

    // Sound is optional: a missing device must not stop the game.
    private IAudioOutput? OpenAudio(int sampleRate)
    {
        if (_createAudio is null || sampleRate <= 0) return null;
        try
        {
            var output = _createAudio(sampleRate);
            output.Volume = _volume;
            return output;
        }
        catch (Exception e)
        {
            Report($"Sound is unavailable: {e.Message}");
            return null;
        }
    }

    // A failed disk write is reported, not allowed to stop the game.
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Report($"Save failed: {e.Message}"); }
    }

    private void LoadBattery(ICoreSession session)
    {
        if (SaveStore.Read(_saves.BatteryPath) is { } data) session.WriteMemory(CoreMemory.SaveRam, data);
        _lastBattery = session.ReadMemory(CoreMemory.SaveRam);
    }

    private void SaveBattery(ICoreSession session)
    {
        if (session.ReadMemory(CoreMemory.SaveRam) is not { } data) return;
        if (_lastBattery is not null && data.AsSpan().SequenceEqual(_lastBattery)) return;
        SaveStore.Write(_saves.BatteryPath, data);
        _lastBattery = data;
    }

    // libretro pixel formats: 0 = 0RGB1555, 1 = XRGB8888, 2 = RGB565
    private static PixelFrame ToBgra(VideoFrame f, double aspect)
    {
        var output = new byte[f.Width * f.Height * 4];
        if (f.PixelFormat == 1)
        {
            // Already in the right order: copy the rows and make them opaque, many pixels at a time.
            var to = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
            for (var y = 0; y < f.Height; y++)
            {
                var from = MemoryMarshal.Cast<byte, uint>(f.Pixels.AsSpan(y * f.Pitch, f.Width * 4));
                var row = to.Slice(y * f.Width, f.Width);
                var x = 0;
                var opaque = new Vector<uint>(0xFF000000u);
                for (; x <= f.Width - Vector<uint>.Count; x += Vector<uint>.Count)
                    Vector.BitwiseOr(new Vector<uint>(from[x..]), opaque).CopyTo(row[x..]);
                for (; x < f.Width; x++) row[x] = from[x] | 0xFF000000u;
            }
            return new PixelFrame(output, f.Width, f.Height, aspect);
        }
        for (var y = 0; y < f.Height; y++)
        {
            var src = y * f.Pitch;
            var dst = y * f.Width * 4;
            for (var x = 0; x < f.Width; x++, dst += 4)
            {
                int r, g, b;
                {
                    var i = src + x * 2;
                    var p = f.Pixels[i] | (f.Pixels[i + 1] << 8);
                    if (f.PixelFormat == 2) { r = (p >> 11) & 31; g = (p >> 5) & 63; b = p & 31; g = (g << 2) | (g >> 4); }
                    else { r = (p >> 10) & 31; g = (p >> 5) & 31; b = p & 31; g = (g << 3) | (g >> 2); }
                    r = (r << 3) | (r >> 2);
                    b = (b << 3) | (b >> 2);
                }
                output[dst] = (byte)b; output[dst + 1] = (byte)g; output[dst + 2] = (byte)r; output[dst + 3] = 255;
            }
        }
        return new PixelFrame(output, f.Width, f.Height, aspect);
    }

    public void Dispose()
    {
        if (_cancel.IsCancellationRequested) return;
        _cancel.Cancel();
        if (_thread is null) _stopped.TrySetResult();
        else _thread.Join(1000);
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] private static extern uint TimeBeginPeriod(uint ms);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] private static extern uint TimeEndPeriod(uint ms);
}
