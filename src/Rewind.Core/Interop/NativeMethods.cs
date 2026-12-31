using System.Runtime.InteropServices;

namespace Rewind.Core.Interop;

// One declaration per export of src/engine/RewindCore.cpp. Strings cross as UTF-8.
// Nothing outside Rewind.Core should touch this class; use EmulatorSession.
internal static class NativeMethods
{
    private const string Lib = "RewindCore";
    private const CallingConvention Call = CallingConvention.Cdecl;
    private const UnmanagedType Utf8 = UnmanagedType.LPUTF8Str;
    private const UnmanagedType Bool = UnmanagedType.I1;

    // Session
    [DllImport(Lib, CallingConvention = Call)] public static extern IntPtr Rewind_Create();
    [DllImport(Lib, CallingConvention = Call)] public static extern void Rewind_Destroy(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern void Rewind_SetDirectories(IntPtr handle, [MarshalAs(Utf8)] string system, [MarshalAs(Utf8)] string save);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern void Rewind_SetOption(IntPtr handle, [MarshalAs(Utf8)] string key, [MarshalAs(Utf8)] string value);

    [DllImport(Lib, CallingConvention = Call)] public static extern IntPtr Rewind_GetLastError(IntPtr handle);
    [DllImport(Lib, CallingConvention = Call)] public static extern IntPtr Rewind_GetOptions(IntPtr handle);
    [DllImport(Lib, CallingConvention = Call)] public static extern void Rewind_SetWindow(IntPtr handle, IntPtr window);
    [DllImport(Lib, CallingConvention = Call)] public static extern int Rewind_GetDiscCount(IntPtr handle);
    [DllImport(Lib, CallingConvention = Call)] public static extern int Rewind_GetDisc(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool Rewind_InsertDisc(IntPtr handle, int index);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern int Rewind_AddDisc(IntPtr handle, [MarshalAs(Utf8)] string path);
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_GetScreenFrame(IntPtr handle, out int width, out int height);
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_Capture(IntPtr handle);
    [DllImport(Lib, CallingConvention = Call)] public static extern IntPtr Rewind_GetControllers(IntPtr handle);
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_HasVulkan();

    // Core and game
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_LoadCore(IntPtr handle, [MarshalAs(Utf8)] string corePath);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_LoadGame(IntPtr handle, [MarshalAs(Utf8)] string gamePath);

    [DllImport(Lib, CallingConvention = Call)] public static extern void Rewind_UnloadGame(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_Reset(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_RunFrame(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_GetSystemInfo(IntPtr handle, out IntPtr name, out IntPtr version, out IntPtr extensions, [MarshalAs(Bool)] out bool needFullPath);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_GetAvInfo(IntPtr handle, out int width, out int height, out double aspectRatio, out double fps, out double sampleRate);

    [DllImport(Lib, CallingConvention = Call)] public static extern int Rewind_GetRegion(IntPtr handle);

    // Video, audio, input
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_GetVideoFrame(IntPtr handle, out IntPtr data, out int width, out int height, out int pitch, out int pixelFormat);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_GetAudioFrames(IntPtr handle, out IntPtr data, out int frameCount);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern void Rewind_SetButton(IntPtr handle, int port, int buttonId, [MarshalAs(Bool)] bool pressed);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern void Rewind_SetAnalog(IntPtr handle, int port, int stick, int x, int y);

    [DllImport(Lib, CallingConvention = Call)]
    public static extern void Rewind_SetPointer(IntPtr handle, int x, int y, [MarshalAs(Bool)] bool pressed);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_SetControllerDevice(IntPtr handle, int port, int device);

    // Save states
    [DllImport(Lib, CallingConvention = Call)] public static extern int Rewind_GetStateSize(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_SaveState(IntPtr handle, [Out] byte[] buffer, int size);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_LoadState(IntPtr handle, byte[] buffer, int size);

    // Core memory (battery saves)
    [DllImport(Lib, CallingConvention = Call)] public static extern int Rewind_GetMemorySize(IntPtr handle, int id);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_ReadMemory(IntPtr handle, int id, [Out] byte[] buffer, int size);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_WriteMemory(IntPtr handle, int id, byte[] buffer, int size);

    // Cheats
    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_CheatReset(IntPtr handle);

    [DllImport(Lib, CallingConvention = Call)]
    [return: MarshalAs(Bool)]
    public static extern bool Rewind_CheatSet(IntPtr handle, int index, [MarshalAs(Bool)] bool enabled, [MarshalAs(Utf8)] string code);
}
