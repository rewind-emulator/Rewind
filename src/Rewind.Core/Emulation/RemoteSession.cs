using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace Rewind.Core.Emulation;

/// <summary>
/// A core run by RewindCoreHost.exe, a process of its own (see src/host). Some cores jump with longjmp, which
/// Windows refuses inside a .NET process. The command numbers are those of the host.
/// Not thread safe: create, use and dispose it on one thread.
/// </summary>
public sealed class RemoteSession : ICoreSession
{
    private static string Beside(string name) => Path.Combine(AppContext.BaseDirectory, name);
    private static string Host => Beside("RewindCoreHost.exe");

    public static bool Available => OperatingSystem.IsWindows() && File.Exists(Host);

    private NamedPipeServerStream? _pipe;
    private Process? _process;
    private BinaryReader? _in;
    private readonly List<string> _options = new();
    private readonly uint[] _buttons = new uint[4];
    private readonly short[,] _axes = new short[4, 4];
    private string _system = "", _save = "", _core = "";
    private VideoFrame? _frame;
    private short[] _audio = Array.Empty<short>();
    private AvInfo? _av;
    private bool _dead;

    public string LastError { get; private set; } = "";
    public string Options { get; private set; } = "";
    public string Controllers { get; private set; } = "";

    public void SetDirectories(string system, string save)
    {
        Directory.CreateDirectory(system);
        Directory.CreateDirectory(save);
        (_system, _save) = (system, save);
    }

    public void SetOption(string key, string value)
    {
        if (_pipe is null) _options.Add($"{key}={value}");
        else Call(6, w => { Block(w, Encoding.UTF8.GetBytes(key)); Block(w, Encoding.UTF8.GetBytes(value)); }, r => r.ReadInt32());
    }

    // The host loads both at once: the core is only noted here.
    public bool LoadCore(string corePath)
    {
        _core = corePath;
        return File.Exists(corePath);
    }

    public bool LoadGame(string gamePath)
    {
        var name = "rewind-" + Guid.NewGuid().ToString("N");
        _pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var start = new ProcessStartInfo(Host) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var argument in new[] { Beside("RewindCore.dll"), name, _system, _save, _core, gamePath }.Concat(_options))
            start.ArgumentList.Add(argument);
        try
        {
            _process = Process.Start(start)!;
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _pipe.WaitForConnectionAsync(wait.Token).GetAwaiter().GetResult();
            _in = new BinaryReader(_pipe, Encoding.UTF8, leaveOpen: true);
            // Loading may take long: xemu opens its whole hard disk image.
            if (_in.ReadInt32() != 1) { LastError = Text(_in); return false; }
            Options = Text(_in);
            Controllers = Text(_in);
            _av = Av(_in);
            return true;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            LastError = Gone() ?? e.Message;
            return false;
        }
    }

    private string? Gone() => _process is { HasExited: true } p ? $"The core stopped (exit code {p.ExitCode})." : null;

    // One command and its answer. Once the host is gone, everything answers "nothing".
    private T? Call<T>(byte command, Action<BinaryWriter>? send, Func<BinaryReader, T> receive)
    {
        if (_dead || _in is null) return default;
        try
        {
            var message = new MemoryStream();
            using (var writer = new BinaryWriter(message, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(command);
                send?.Invoke(writer);
            }
            _pipe!.Write(message.GetBuffer(), 0, (int)message.Length);
            _pipe.Flush();
            return receive(_in);
        }
        catch (IOException)
        {
            _dead = true;
            LastError = Gone() ?? "The core stopped answering.";
            return default;
        }
    }

    private static void Block(BinaryWriter writer, byte[] data) { writer.Write(data.Length); writer.Write(data); }
    private static byte[] Block(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        var data = reader.ReadBytes(length);
        return data.Length == length ? data : throw new EndOfStreamException();
    }
    private static string Text(BinaryReader reader) => Encoding.UTF8.GetString(Block(reader));
    private static AvInfo Av(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());

    public bool RunFrame()
    {
        _frame = null;
        _audio = Array.Empty<short>();
        var ran = Call(1, w =>
        {
            foreach (var buttons in _buttons) w.Write(buttons);
            foreach (var axis in _axes) w.Write(axis);
        }, r =>
        {
            int width = r.ReadInt32(), height = r.ReadInt32(), pitch = r.ReadInt32(), format = r.ReadInt32();
            var pixels = Block(r);
            if (pixels.Length > 0) _frame = new VideoFrame(pixels, width, height, pitch, format);
            var sound = Block(r);
            _audio = new short[sound.Length / 2];
            Buffer.BlockCopy(sound, 0, _audio, 0, sound.Length);
            return true;
        });
        // Say so once, where it can be seen: a game that stops must not just freeze.
        if (!ran) throw new InvalidOperationException(LastError);
        return true;
    }

    public AvInfo? GetAvInfo() => Call(15, null, Av) ?? _av;
    public VideoFrame? GetFrame() => _frame;
    public short[] GetAudio() => _audio;

    // Pictures come back through the pipe, never straight to a window.
    public void SetWindow(IntPtr window) { }
    public bool TryGetScreenFrame(out int width, out int height) { width = height = 0; return false; }
    public bool Capture() => false;

    public void SetButton(int port, GameButton button, bool pressed)
    {
        if (port is < 0 or > 3 || (int)button > 15) return;
        var bit = 1u << (int)button;
        _buttons[port] = pressed ? _buttons[port] | bit : _buttons[port] & ~bit;
    }

    public void SetAnalog(int port, int stick, int x, int y)
    {
        if (port is < 0 or > 3 || stick is < 0 or > 1) return;
        (_axes[port, stick * 2], _axes[port, stick * 2 + 1]) = ((short)x, (short)y);
    }

    public void SetPointer(int x, int y, bool pressed) { } // only Xbox games run this way

    private bool Ask(byte command, Action<BinaryWriter>? send = null) => Call(command, send, r => r.ReadInt32()) != 0;

    public bool Reset() => Ask(3);
    public bool SetControllerDevice(int port, int device) => Ask(7, w => { w.Write(port); w.Write(device); });
    public bool ResetCheats() => Ask(8);
    public bool SetCheat(int index, bool enabled, string code)
        => Ask(9, w => { w.Write(index); w.Write(enabled ? 1 : 0); Block(w, Encoding.UTF8.GetBytes(code)); });

    public byte[]? SaveState(byte[]? reuse = null) => Call(4, null, Block) is { Length: > 0 } state ? state : null;
    public bool LoadState(byte[] state) => Ask(5, w => Block(w, state));
    public byte[]? ReadMemory(CoreMemory region) => Call(10, w => w.Write((int)region), Block) is { Length: > 0 } memory ? memory : null;
    public bool WriteMemory(CoreMemory region, byte[] data) => Ask(11, w => { w.Write((int)region); Block(w, data); });

    public int DiscCount => Call(12, null, r => (Count: r.ReadInt32(), r.ReadInt32())).Count;
    public int Disc => Call(12, null, r => (r.ReadInt32(), Current: r.ReadInt32())).Current;
    public bool InsertDisc(int index) => Ask(13, w => w.Write(index));
    public int AddDisc(string path) => Call(14, w => Block(w, Encoding.UTF8.GetBytes(path)), r => r.ReadInt32());

    public void Dispose()
    {
        if (!_dead && _pipe is { IsConnected: true })
        {
            try { _pipe.WriteByte(2); _pipe.Flush(); }
            catch (IOException) { }
        }
        // Only our own host: given a moment to close its files, then ended.
        if (_process is { HasExited: false } && !_process.WaitForExit(5000)) _process.Kill(true);
        _pipe?.Dispose();
        _process?.Dispose();
        (_pipe, _process, _in, _dead) = (null, null, null, true);
    }
}
