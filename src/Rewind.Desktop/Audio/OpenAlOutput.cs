using Rewind.Core.Emulation;
using Silk.NET.OpenAL;

namespace Rewind.Desktop.Audio;

/// <summary>Streams emulator audio through OpenAL Soft (Windows, macOS, Linux).</summary>
public sealed unsafe class OpenAlOutput : IAudioOutput
{
    private const int MaxBuffers = 64;

    // One device and context for all outputs: the current context belongs to the whole process, so a game that
    // closes late (still writing its save) must not take it away from the game that has started meanwhile.
    private static readonly object Shared = new();
    private static ALContext _alc = null!;
    private static Device* _device;
    private static Context* _context;
    private static int _users;

    private readonly AL _al;
    private readonly uint _source;
    private readonly int _sampleRate;
    private readonly int _prefillFrames;
    private readonly Stack<uint> _free = new();
    private readonly Queue<(uint Buffer, int Frames)> _queued = new();
    private int _created;
    private int _queuedFrames;

    public OpenAlOutput(int sampleRate, double latencyMs)
    {
        _sampleRate = sampleRate;
        _prefillFrames = (int)(sampleRate * latencyMs / 1000);

        _al = AL.GetApi(true); // true: use the bundled OpenAL Soft
        lock (Shared)
        {
            if (_users == 0)
            {
                _alc = ALContext.GetApi(true);
                _device = _alc.OpenDevice("");
                if (_device == null) throw new InvalidOperationException("No audio device.");
                _context = _alc.CreateContext(_device, null);
                _alc.MakeContextCurrent(_context);
            }
            _users++;
            _source = _al.GenSource();
        }
    }

    /// <summary>Times the device ran dry and had to be restarted.</summary>
    public int Underruns { get; private set; }

    public int QueuedFrames
    {
        get { Reclaim(); return _queuedFrames; }
    }

    public float Volume { set => _al.SetSourceProperty(_source, SourceFloat.Gain, Math.Clamp(value, 0f, 1f)); }

    public void Write(short[] samples)
    {
        if (samples.Length == 0) return;
        Reclaim();

        // A source that ran dry is "stopped", and OpenAL counts whatever is queued on a stopped source as already
        // played: it would be thrown away before there was enough to start again. Rewound, it waits.
        _al.GetSourceProperty(_source, GetSourceInteger.SourceState, out var before);
        if (before == (int)SourceState.Stopped)
        {
            Underruns++;
            _al.SourceRewind(_source);
        }

        uint buffer;
        if (_free.Count > 0) buffer = _free.Pop();
        else if (_created < MaxBuffers) { buffer = _al.GenBuffer(); _created++; }
        else return; // far ahead of the speakers: drop this chunk

        fixed (short* data = samples)
            _al.BufferData(buffer, BufferFormat.Stereo16, data, samples.Length * sizeof(short), _sampleRate);
        _al.SourceQueueBuffers(_source, 1, &buffer);
        _queued.Enqueue((buffer, samples.Length / 2));
        _queuedFrames += samples.Length / 2;

        _al.GetSourceProperty(_source, GetSourceInteger.SourceState, out var state);
        if (state != (int)SourceState.Playing && _queuedFrames >= _prefillFrames)
            _al.SourcePlay(_source);
    }

    private void Reclaim()
    {
        _al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out var processed);
        while (processed-- > 0 && _queued.Count > 0)
        {
            var (_, frames) = _queued.Dequeue();
            uint buffer;
            _al.SourceUnqueueBuffers(_source, 1, &buffer);
            _free.Push(buffer);
            _queuedFrames -= frames;
        }
    }

    public void Dispose()
    {
        _al.SourceStop(_source);
        _al.DeleteSource(_source);
        foreach (var (buffer, _) in _queued) _al.DeleteBuffer(buffer);
        foreach (var buffer in _free) _al.DeleteBuffer(buffer);
        lock (Shared)
        {
            if (--_users > 0) return;
            _alc.MakeContextCurrent(null);
            _alc.DestroyContext(_context);
            _alc.CloseDevice(_device);
        }
    }
}
