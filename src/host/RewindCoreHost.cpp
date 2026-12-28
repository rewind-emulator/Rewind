// Runs one libretro core in a process of its own and takes its orders from Rewind over a named pipe.
//
// Why a separate process: some cores (xemu) jump with longjmp, which Windows refuses inside a .NET process.
// A plain native process runs them, and a core that crashes no longer takes the app with it.
//
// Arguments: <engine dll> <pipe name> <system folder> <save folder> <core dll> <game> [key=value ...]
// The host is the client of the pipe. Everything is little-endian; text and blocks are i32 length + bytes.
// The commands are numbered as in RemoteSession.cs, which is the other end.
#include <windows.h>
#include <cstdint>
#include <cstring>
#include <string>
#include <vector>

static HANDLE pipe_ = INVALID_HANDLE_VALUE;

static void put(void const* data, size_t size) {
    auto bytes = static_cast<char const*>(data);
    while (size > 0) {
        DWORD done = 0;
        if (!WriteFile(pipe_, bytes, static_cast<DWORD>(size > (1u << 20) ? (1u << 20) : size), &done, nullptr) || done == 0) ExitProcess(1);
        bytes += done; size -= done;
    }
}
static void get(void* data, size_t size) {
    auto bytes = static_cast<char*>(data);
    while (size > 0) {
        DWORD done = 0;
        if (!ReadFile(pipe_, bytes, static_cast<DWORD>(size > (1u << 20) ? (1u << 20) : size), &done, nullptr) || done == 0) ExitProcess(0);
        bytes += done; size -= done;
    }
}
static void putInt(int32_t value) { put(&value, 4); }
static int32_t getInt() { int32_t value = 0; get(&value, 4); return value; }
static void putBlock(void const* data, size_t size) { putInt(static_cast<int32_t>(size)); if (size) put(data, size); }
static void putText(char const* text) { putBlock(text, text ? strlen(text) : 0); }
static std::vector<uint8_t> getBlock() {
    std::vector<uint8_t> block(static_cast<size_t>(getInt()));
    if (!block.empty()) get(block.data(), block.size());
    return block;
}
static std::string getText() { auto block = getBlock(); return std::string(block.begin(), block.end()); }

static HMODULE engine_;
template <typename T> static T function(char const* name) {
    auto found = reinterpret_cast<T>(GetProcAddress(engine_, name));
    if (found == nullptr) ExitProcess(5);
    return found;
}
#define ENGINE(result, name, ...) auto name = function<result (*)(__VA_ARGS__)>("Rewind_" #name)

static void fail(std::string const& text) {
    putInt(0);
    putBlock(text.data(), text.size());
    ExitProcess(6);
}

int wmain(int argc, wchar_t** wide) {
    // The engine takes UTF-8, so the arguments are turned into it.
    std::vector<std::string> argv;
    for (int i = 0; i < argc; ++i) {
        int size = WideCharToMultiByte(CP_UTF8, 0, wide[i], -1, nullptr, 0, nullptr, nullptr);
        std::string text(static_cast<size_t>(size), '\0');
        WideCharToMultiByte(CP_UTF8, 0, wide[i], -1, &text[0], size, nullptr, nullptr);
        text.resize(strlen(text.c_str()));
        argv.push_back(text);
    }
    if (argc < 7) return 2;

    std::wstring name = std::wstring(L"\\\\.\\pipe\\") + wide[2];
    for (int i = 0; i < 100 && pipe_ == INVALID_HANDLE_VALUE; ++i) {
        pipe_ = CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
        if (pipe_ == INVALID_HANDLE_VALUE) Sleep(50);
    }
    if (pipe_ == INVALID_HANDLE_VALUE) return 3;

    engine_ = LoadLibraryW(wide[1]);
    if (engine_ == nullptr) fail("The engine library could not be loaded.");

    ENGINE(void*, Create); ENGINE(void, SetDirectories, void*, char const*, char const*);
    ENGINE(void, SetOption, void*, char const*, char const*); ENGINE(bool, LoadCore, void*, char const*);
    ENGINE(bool, LoadGame, void*, char const*); ENGINE(char const*, GetLastError, void*);
    ENGINE(char const*, GetOptions, void*); ENGINE(char const*, GetControllers, void*);
    ENGINE(bool, GetAvInfo, void*, int*, int*, double*, double*, double*); ENGINE(bool, RunFrame, void*);
    ENGINE(bool, GetVideoFrame, void*, void const**, int*, int*, int*, int*);
    ENGINE(bool, GetAudioFrames, void*, short const**, int*);
    ENGINE(void, SetButton, void*, int, int, bool); ENGINE(void, SetAnalog, void*, int, int, int, int);
    ENGINE(bool, Reset, void*); ENGINE(int, GetStateSize, void*);
    ENGINE(bool, SaveState, void*, void*, int); ENGINE(bool, LoadState, void*, void const*, int);
    ENGINE(bool, SetControllerDevice, void*, int, int); ENGINE(bool, CheatReset, void*);
    ENGINE(bool, CheatSet, void*, int, bool, char const*); ENGINE(int, GetMemorySize, void*, int);
    ENGINE(bool, ReadMemory, void*, int, void*, int); ENGINE(bool, WriteMemory, void*, int, void const*, int);
    ENGINE(int, GetDiscCount, void*); ENGINE(int, GetDisc, void*);
    ENGINE(bool, InsertDisc, void*, int); ENGINE(int, AddDisc, void*, char const*);
    ENGINE(void, UnloadGame, void*); ENGINE(void, Destroy, void*);

    void* session = Create();
    SetDirectories(session, argv[3].c_str(), argv[4].c_str());
    for (int i = 7; i < argc; ++i) {
        auto eq = argv[i].find('=');
        if (eq != std::string::npos) SetOption(session, argv[i].substr(0, eq).c_str(), argv[i].substr(eq + 1).c_str());
    }
    if (!LoadCore(session, argv[5].c_str())) fail(std::string("The core could not be loaded. ") + GetLastError(session));
    if (!LoadGame(session, argv[6].c_str())) fail(std::string("The core could not open this game. ") + GetLastError(session));

    auto putAv = [&] {
        int w = 0, h = 0; double aspect = 0, fps = 0, rate = 0;
        GetAvInfo(session, &w, &h, &aspect, &fps, &rate);
        putInt(w); putInt(h); put(&aspect, 8); put(&fps, 8); put(&rate, 8);
    };
    putInt(1);
    putText(GetOptions(session));
    putText(GetControllers(session));
    putAv();

    for (;;) {
        uint8_t command = 0;
        get(&command, 1);
        switch (command) {
        case 1: { // one frame: four pads in; the picture and the sound out
            uint32_t buttons[4];
            int16_t axes[4][4];
            get(buttons, sizeof buttons);
            get(axes, sizeof axes);
            for (int port = 0; port < 4; ++port) {
                for (int b = 0; b < 16; ++b) SetButton(session, port, b, (buttons[port] >> b) & 1);
                SetAnalog(session, port, 0, axes[port][0], axes[port][1]);
                SetAnalog(session, port, 1, axes[port][2], axes[port][3]);
            }
            RunFrame(session);

            void const* pixels = nullptr; int w = 0, h = 0, pitch = 0, format = 0;
            bool video = GetVideoFrame(session, &pixels, &w, &h, &pitch, &format) && pixels != nullptr;
            putInt(w); putInt(h); putInt(pitch); putInt(format);
            putBlock(pixels, video ? static_cast<size_t>(pitch) * h : 0);

            short const* samples = nullptr; int frames = 0;
            if (!GetAudioFrames(session, &samples, &frames) || samples == nullptr || frames < 0) frames = 0;
            putBlock(samples, static_cast<size_t>(frames) * 4);
            break;
        }
        case 2: // leave; some cores take long to unload, and the app does not wait for them
            UnloadGame(session);
            Destroy(session);
            ExitProcess(0);
        case 3: putInt(Reset(session)); break;
        case 4: {
            int size = GetStateSize(session);
            std::vector<uint8_t> state(size > 0 ? size : 0);
            bool saved = size > 0 && SaveState(session, state.data(), size);
            putBlock(state.data(), saved ? state.size() : 0);
            break;
        }
        case 5: { auto state = getBlock(); putInt(LoadState(session, state.data(), static_cast<int>(state.size()))); break; }
        case 6: { auto key = getText(); auto value = getText(); SetOption(session, key.c_str(), value.c_str()); putInt(1); break; }
        case 7: { int port = getInt(); int device = getInt(); putInt(SetControllerDevice(session, port, device)); break; }
        case 8: putInt(CheatReset(session)); break;
        case 9: { int index = getInt(); int on = getInt(); auto code = getText(); putInt(CheatSet(session, index, on != 0, code.c_str())); break; }
        case 10: {
            int region = getInt();
            int size = GetMemorySize(session, region);
            std::vector<uint8_t> memory(size > 0 ? size : 0);
            bool read = size > 0 && ReadMemory(session, region, memory.data(), size);
            putBlock(memory.data(), read ? memory.size() : 0);
            break;
        }
        case 11: { int region = getInt(); auto memory = getBlock(); putInt(WriteMemory(session, region, memory.data(), static_cast<int>(memory.size()))); break; }
        case 12: putInt(GetDiscCount(session)); putInt(GetDisc(session)); break;
        case 13: putInt(InsertDisc(session, getInt())); break;
        case 14: { auto path = getText(); putInt(AddDisc(session, path.c_str())); break; }
        case 15: putAv(); break;
        default: ExitProcess(4);
        }
    }
}
