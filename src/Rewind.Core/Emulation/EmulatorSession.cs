using System.Runtime.InteropServices;
using Rewind.Core.Interop;

namespace Rewind.Core.Emulation;

/// <summary>Joypad buttons, numbered as RETRO_DEVICE_ID_JOYPAD_* in libretro.</summary>
public enum GameButton
{
    B = 0, Y = 1, Select = 2, Start = 3,
    Up = 4, Down = 5, Left = 6, Right = 7,
    A = 8, X = 9, L = 10, R = 11, L2 = 12, R2 = 13, L3 = 14, R3 = 15,

    // Not joypad buttons: keys bound to these push the right stick (the C buttons on N64).
    RightStickUp = 16, RightStickDown = 17, RightStickLeft = 18, RightStickRight = 19,
}

public enum CoreMemory { SaveRam = 0, RealTimeClock = 1 }

public sealed record VideoFrame(byte[] Pixels, int Width, int Height, int Pitch, int PixelFormat);
public sealed record CoreInfo(string Name, string Version, string Extensions, bool NeedsFullPath);
public sealed record AvInfo(int Width, int Height, double AspectRatio, double Fps, double SampleRate);

/// <summary>
/// Safe wrapper over one native emulation session. Not thread safe: create, use and dispose it on one thread.
/// </summary>
public sealed class EmulatorSession : ICoreSession
{
    private IntPtr _handle;

    public EmulatorSession() => _handle = NativeMethods.Rewind_Create();

    public string LastError => Text(NativeMethods.Rewind_GetLastError(Handle));

    /// <summary>The settings the core declared, and the controllers it offers (see CoreOption and ControllerKind).</summary>
    public string Options => Text(NativeMethods.Rewind_GetOptions(Handle));
    public string Controllers => Text(NativeMethods.Rewind_GetControllers(Handle));

    /// <summary>Call before LoadCore. The system folder holds BIOS files.</summary>
    public void SetDirectories(string system, string save)
    {
        Directory.CreateDirectory(system);
        Directory.CreateDirectory(save);
        NativeMethods.Rewind_SetDirectories(Handle, system, save);
    }

    public void SetOption(string key, string value) => NativeMethods.Rewind_SetOption(Handle, key, value);

    public bool LoadCore(string corePath) => NativeMethods.Rewind_LoadCore(Handle, corePath);
    public bool LoadGame(string gamePath) => NativeMethods.Rewind_LoadGame(Handle, gamePath);
    public void UnloadGame() => NativeMethods.Rewind_UnloadGame(Handle);
    public bool Reset() => NativeMethods.Rewind_Reset(Handle);
    public bool RunFrame() => NativeMethods.Rewind_RunFrame(Handle);

    public CoreInfo? GetCoreInfo()
    {
        if (!NativeMethods.Rewind_GetSystemInfo(Handle, out var name, out var version, out var extensions, out var fullPath))
            return null;
        return new CoreInfo(Text(name), Text(version), Text(extensions), fullPath);
    }

    public AvInfo? GetAvInfo()
        => NativeMethods.Rewind_GetAvInfo(Handle, out var w, out var h, out var aspect, out var fps, out var rate)
            ? new AvInfo(w, h, aspect, fps, rate)
            : null;

    /// <summary>0 = NTSC, 1 = PAL, -1 = no game loaded.</summary>
    public int Region => NativeMethods.Rewind_GetRegion(Handle);

    /// <summary>A window for GPU cores to draw on (Android): an ANativeWindow the engine takes over, or zero.</summary>
    public void SetWindow(IntPtr window) => NativeMethods.Rewind_SetWindow(Handle, window);
    /// <summary>True when the last picture went straight to the window, and GetFrame has nothing.</summary>
    public bool TryGetScreenFrame(out int width, out int height) => NativeMethods.Rewind_GetScreenFrame(Handle, out width, out height);
    /// <summary>Makes GetFrame give a copy of what is on the window.</summary>
    public bool Capture() => NativeMethods.Rewind_Capture(Handle);

    public VideoFrame? GetFrame()
    {
        if (!NativeMethods.Rewind_GetVideoFrame(Handle, out var data, out var w, out var h, out var pitch, out var fmt))
            return null;
        var pixels = new byte[pitch * h];
        Marshal.Copy(data, pixels, 0, pixels.Length);
        return new VideoFrame(pixels, w, h, pitch, fmt);
    }

    /// <summary>Interleaved stereo samples produced by the last RunFrame.</summary>
    public short[] GetAudio()
    {
        if (!NativeMethods.Rewind_GetAudioFrames(Handle, out var data, out var frames) || frames <= 0)
            return Array.Empty<short>();
        var samples = new short[frames * 2];
        Marshal.Copy(data, samples, 0, samples.Length);
        return samples;
    }

    public void SetButton(int port, GameButton button, bool pressed)
        => NativeMethods.Rewind_SetButton(Handle, port, (int)button, pressed);

    /// <summary>stick 0 = left, 1 = right. Values run from -32767 to 32767; y grows downwards.</summary>
    public void SetAnalog(int port, int stick, int x, int y) => NativeMethods.Rewind_SetAnalog(Handle, port, stick, x, y);
    public void SetPointer(int x, int y, bool pressed) => NativeMethods.Rewind_SetPointer(Handle, x, y, pressed);

    public bool SetControllerDevice(int port, int device) => NativeMethods.Rewind_SetControllerDevice(Handle, port, device);

    /// <summary>How many discs the core has in its list; nothing for a console without a drive.</summary>
    public int DiscCount => NativeMethods.Rewind_GetDiscCount(Handle);
    public int Disc => NativeMethods.Rewind_GetDisc(Handle);
    public bool InsertDisc(int index) => NativeMethods.Rewind_InsertDisc(Handle, index);
    public int AddDisc(string path) => NativeMethods.Rewind_AddDisc(Handle, path);

    public byte[]? SaveState(byte[]? reuse = null)
    {
        var size = NativeMethods.Rewind_GetStateSize(Handle);
        if (size <= 0) return null;
        var buffer = reuse?.Length == size ? reuse : new byte[size];
        return NativeMethods.Rewind_SaveState(Handle, buffer, size) ? buffer : null;
    }

    public bool LoadState(byte[] state) => NativeMethods.Rewind_LoadState(Handle, state, state.Length);

    /// <summary>Copy of a memory region, or null when the game has none.</summary>
    public byte[]? ReadMemory(CoreMemory region)
    {
        var size = NativeMethods.Rewind_GetMemorySize(Handle, (int)region);
        if (size <= 0) return null;
        var buffer = new byte[size];
        return NativeMethods.Rewind_ReadMemory(Handle, (int)region, buffer, size) ? buffer : null;
    }

    public bool WriteMemory(CoreMemory region, byte[] data)
        => NativeMethods.Rewind_WriteMemory(Handle, (int)region, data, data.Length);

    public bool ResetCheats() => NativeMethods.Rewind_CheatReset(Handle);
    public bool SetCheat(int index, bool enabled, string code) => NativeMethods.Rewind_CheatSet(Handle, index, enabled, code);

    private static string Text(IntPtr pointer) => Marshal.PtrToStringUTF8(pointer) ?? "";

    private IntPtr Handle => _handle != IntPtr.Zero ? _handle : throw new ObjectDisposedException(nameof(EmulatorSession));

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        NativeMethods.Rewind_Destroy(_handle);
        _handle = IntPtr.Zero;
    }
}
