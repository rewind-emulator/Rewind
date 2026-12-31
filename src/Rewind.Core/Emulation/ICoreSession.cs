namespace Rewind.Core.Emulation;

/// <summary>What playing a game needs from a core, whether it runs in the app's own process or in a host.</summary>
public interface ICoreSession : IDisposable
{
    string LastError { get; }
    string Options { get; }
    string Controllers { get; }
    void SetDirectories(string system, string save);
    void SetOption(string key, string value);
    bool LoadCore(string corePath);
    bool LoadGame(string gamePath);
    bool Reset();
    bool RunFrame();
    AvInfo? GetAvInfo();
    void SetWindow(IntPtr window);
    bool TryGetScreenFrame(out int width, out int height);
    bool Capture();
    VideoFrame? GetFrame();
    short[] GetAudio();
    void SetButton(int port, GameButton button, bool pressed);
    void SetAnalog(int port, int stick, int x, int y);
    /// <summary>A touch on the picture: -32767 to 32767 both ways.</summary>
    void SetPointer(int x, int y, bool pressed);
    bool SetControllerDevice(int port, int device);
    int DiscCount { get; }
    int Disc { get; }
    bool InsertDisc(int index);
    int AddDisc(string path);
    /// <param name="reuse">Filled and returned when it is the right size, so nothing new is made.</param>
    byte[]? SaveState(byte[]? reuse = null);
    bool LoadState(byte[] state);
    byte[]? ReadMemory(CoreMemory region);
    bool WriteMemory(CoreMemory region, byte[] data);
    bool ResetCheats();
    bool SetCheat(int index, bool enabled, string code);
}
