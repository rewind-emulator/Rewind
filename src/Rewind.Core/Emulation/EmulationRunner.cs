using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Rewind.Core.Input;
using Rewind.Core.Services;

namespace Rewind.Core.Emulation;

/// <summary>A frame already converted to 32-bit BGRA, tightly packed.</summary>
public sealed record PixelFrame(byte[] Bgra, int Width, int Height);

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
    private readonly ConcurrentQueue<Action<EmulatorSession>> _commands = new();
    private byte[]? _lastBattery;
    private Thread? _thread;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _paused;

    private readonly Func<int, IAudioOutput>? _createAudio;
    private readonly float _volume;
    private readonly double _latencyMs;

    public EmulationRunner(string corePath, string romPath, string gameId, Func<int, IAudioOutput>? createAudio = null, float volume = 1f, double latencyMs = 64, bool n64 = false, string coreBuild = "",
        IGamepads? gamepads = null, bool stickIsDpad = false)
    {
        _n64 = n64;
        _createAudio = createAudio;
        _volume = volume;
        _latencyMs = latencyMs;
        _corePath = corePath;
        _romPath = romPath;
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

    public bool IsPaused { get => _paused; set => _paused = value; }

    public void SetButton(GameButton button, bool pressed) => Volatile.Write(ref _buttons[(int)button], pressed);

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
        if (SaveStore.Read(_saves.StatePath(slot)) is not { } state) { Report($"Slot {slot} is empty"); return; }
        var build = SaveStore.Read(_saves.StateBuildPath(slot)) is { } note ? System.Text.Encoding.UTF8.GetString(note) : _coreBuild;
        var other = build == _coreBuild ? "" : " It was made with a different core build.";
        Report((s.LoadState(state) ? $"Loaded state from slot {slot}." : "That state does not fit this core.") + other);
    });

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
        try
        {
            using var session = new EmulatorSession();
            Directory.CreateDirectory(_saves.CoreFolder);
            session.SetDirectories(SaveStore.SystemFolder, _saves.CoreFolder);
            if (!session.LoadCore(_corePath)) { Failed?.Invoke($"The core could not be loaded. {session.LastError}"); return; }
            if (!session.LoadGame(_romPath)) { Failed?.Invoke($"The core could not open this game. {session.LastError}"); return; }
            LoadBattery(session);

            var clock = Stopwatch.StartNew();
            var av = session.GetAvInfo();
            var frameTime = 1000.0 / (av is { Fps: > 0 } ? av.Fps : 60.0);
            var sampleRate = (int)(av?.SampleRate ?? 0);
            audio = OpenAudio(sampleRate);
            var nextBatteryCheck = 5000.0;
            var next = 0.0;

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

                SendInput(session);

                session.RunFrame();
                if (session.GetFrame() is { } frame) FrameReady?.Invoke(ToBgra(frame));

                // The video clock and the sound card drift apart. Nudge the frame rate by at most 0.5%
                // to keep the audio queue near its target instead of running dry or piling up.
                var pace = 1.0;
                if (audio is not null)
                {
                    audio.Write(session.GetAudio());
                    var target = sampleRate * _latencyMs / 1000;
                    pace += Math.Clamp((audio.QueuedFrames - target) / target, -1, 1) * 0.005;
                }

                next += frameTime * pace;
                var wait = next - clock.Elapsed.TotalMilliseconds;
                if (wait < -100) next = clock.Elapsed.TotalMilliseconds; // fell far behind: don't race to catch up
                while (next - clock.Elapsed.TotalMilliseconds > 0) Thread.Sleep(1);
            }

            SaveBattery(session);
        }
        catch (DllNotFoundException) { Failed?.Invoke("RewindCore.dll is missing. Run tools\\build_engine.bat."); }
        catch (Exception e) { Failed?.Invoke(e.Message); }
        finally
        {
            audio?.Dispose();
            if (highResolution) TimeEndPeriod(1);
            _stopped.TrySetResult();
        }
    }

    // The keyboard is player one; controllers are players one to four.
    private void SendInput(EmulatorSession session)
    {
        const short Tilted = 16000;
        bool Key(GameButton b) => Volatile.Read(ref _buttons[(int)b]);
        int Keys(GameButton negative, GameButton positive) => (Key(positive) ? short.MaxValue : 0) - (Key(negative) ? short.MaxValue : 0);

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
                session.SetButton(port, button, pressed);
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

    private void LoadBattery(EmulatorSession session)
    {
        if (SaveStore.Read(_saves.BatteryPath) is { } data) session.WriteMemory(CoreMemory.SaveRam, data);
        _lastBattery = session.ReadMemory(CoreMemory.SaveRam);
    }

    private void SaveBattery(EmulatorSession session)
    {
        if (session.ReadMemory(CoreMemory.SaveRam) is not { } data) return;
        if (_lastBattery is not null && data.AsSpan().SequenceEqual(_lastBattery)) return;
        SaveStore.Write(_saves.BatteryPath, data);
        _lastBattery = data;
    }

    // libretro pixel formats: 0 = 0RGB1555, 1 = XRGB8888, 2 = RGB565
    private static PixelFrame ToBgra(VideoFrame f)
    {
        var output = new byte[f.Width * f.Height * 4];
        for (var y = 0; y < f.Height; y++)
        {
            var src = y * f.Pitch;
            var dst = y * f.Width * 4;
            for (var x = 0; x < f.Width; x++, dst += 4)
            {
                int r, g, b;
                if (f.PixelFormat == 1)
                {
                    var i = src + x * 4;
                    b = f.Pixels[i]; g = f.Pixels[i + 1]; r = f.Pixels[i + 2];
                }
                else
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
        return new PixelFrame(output, f.Width, f.Height);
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
