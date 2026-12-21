namespace Rewind.Core.Emulation;

/// <summary>Where the sound goes. Each platform head supplies its own. Used from the emulation thread only.</summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>Stereo frames written but not yet played.</summary>
    int QueuedFrames { get; }

    /// <summary>0 (silent) to 1.</summary>
    float Volume { set; }

    /// <summary>Interleaved stereo samples.</summary>
    void Write(short[] samples);
}
