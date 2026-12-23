using Android.Media;
using Rewind.Core.Emulation;

namespace Rewind.Mobile.Player;

public sealed class AndroidAudioOutput : IAudioOutput
{
    private readonly AudioTrack _track;
    private long _written;

    public AndroidAudioOutput(int sampleRate, double latencyMs)
    {
        var smallest = AudioTrack.GetMinBufferSize(sampleRate, ChannelOut.Stereo, Encoding.Pcm16bit);
        var wanted = (int)(sampleRate * latencyMs / 1000) * 4 * 2; // 4 bytes a frame, twice the target
        _track = new AudioTrack.Builder()
            .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Game)!.Build()!)!
            .SetAudioFormat(new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!.SetSampleRate(sampleRate)!.SetChannelMask(ChannelOut.Stereo)!.Build()!)!
            .SetTransferMode(AudioTrackMode.Stream)!
            .SetBufferSizeInBytes(Math.Max(smallest, wanted))!
            .Build()!;
        _track.Play();
    }

    // The play position is a 32-bit counter that wraps; only the difference matters.
    public int QueuedFrames => Math.Max(0, unchecked((int)_written - _track.PlaybackHeadPosition));

    public float Volume { set => _track.SetVolume(value); }

    public void Write(short[] samples)
    {
        var accepted = _track.Write(samples, 0, samples.Length, WriteMode.NonBlocking);
        if (accepted > 0) _written += accepted / 2;
    }

    public void Dispose()
    {
        _track.Stop();
        _track.Release();
        _track.Dispose();
    }
}
