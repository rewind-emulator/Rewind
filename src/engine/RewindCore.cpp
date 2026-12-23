// RewindCore — the thin bridge between lrcpp (C++) and anything else (C#, Python, ...).
//
// Design: this file implements the four lrcpp Components we actually need
// (Video, Audio, Input, Logger), but instead of drawing to a window like the
// SDL2 example does, each one just stores its latest data in memory. Then a
// small set of plain C functions (the "Facade") exposes that memory to
// whoever loaded this DLL.
//
// Nothing outside this file needs to know lrcpp, Frontend, or Components
// exist. That's the whole point.

#include <lrcpp/Frontend.h>
#include <lrcpp/Components.h>
#include "DynLib.h"
#include "HwRender.h"

#include <cstdint>
#include <cstring>
#include <vector>
#include <string>
#include <fstream>
#include <filesystem>
#include <map>

// ---------------------------------------------------------------------------
// Components: minimal, memory-only implementations
// ---------------------------------------------------------------------------

namespace {

class MemoryVideo : public lrcpp::Video {
public:
    bool setPixelFormat(retro_pixel_format format) override {
        pixelFormat = format;
        return true; // we accept whatever format the core wants to use
    }

    // The core calls this right after loading a game to say "here is the
    // real resolution/aspect ratio/frame rate for THIS game" (it can differ
    // from game to game, even on the same core). We must answer "true" here
    // or lrcpp's Frontend::loadGame() will treat the whole load as failed -
    // this tripped us up during testing before this override existed.
    bool setSystemAvInfo(retro_system_av_info const* info) override {
        avInfo = *info; // frame rate and audio sample rate come from here
        growFramebuffer();
        return true;
    }

    bool setGeometry(retro_game_geometry const* geometry) override {
        avInfo.geometry = *geometry;
        growFramebuffer();
        return true;
    }

    // ---- Cores that draw with the GPU ----

    bool setHwRender(retro_hw_render_callback* callback) override {
        return hw.create(*callback);
    }

    bool getPreferredHwRender(unsigned* preferred) override {
#ifdef __ANDROID__
        *preferred = RETRO_HW_CONTEXT_OPENGLES3;
#else
        *preferred = RETRO_HW_CONTEXT_OPENGL_CORE;
#endif
        return true;
    }

    uintptr_t getCurrentFramebuffer() override {
        return hw.framebuffer();
    }

    retro_proc_address_t getProcAddress(char const* symbol) override {
        return hw.procAddress(symbol);
    }

    void growFramebuffer() {
        if (hw.active() && hw.framebuffer() != 0) {
            hw.resize(avInfo.geometry.max_width, avInfo.geometry.max_height);
        }
    }

    void refresh(void const* data, unsigned width, unsigned height, size_t pitch) override {
        if (data == nullptr) {
            return; // core is asking us to duplicate the previous frame; we already have it
        }

        if (data == RETRO_HW_FRAME_BUFFER_VALID) {
            // The picture is on the GPU: bring it back.
            if (hw.read(width, height, buffer)) {
                this->width = width;
                this->height = height;
                this->pitch = static_cast<size_t>(width) * 4;
                frameFormat = RETRO_PIXEL_FORMAT_XRGB8888;
            }
            return;
        }

        frameFormat = pixelFormat;

        this->width = width;
        this->height = height;
        this->pitch = pitch;

        size_t const size = pitch * height;
        buffer.resize(size);
        std::memcpy(buffer.data(), data, size);
    }

    std::vector<uint8_t> buffer;
    retro_system_av_info avInfo{};
    unsigned width = 0;
    unsigned height = 0;
    size_t pitch = 0;
    retro_pixel_format pixelFormat = RETRO_PIXEL_FORMAT_0RGB1555; // what software frames use
    retro_pixel_format frameFormat = RETRO_PIXEL_FORMAT_0RGB1555; // what `buffer` holds
    HwRender hw;
};

class MemoryAudio : public lrcpp::Audio {
public:
    size_t sampleBatch(int16_t const* data, size_t frames) override {
        size_t const oldSize = buffer.size();
        buffer.resize(oldSize + frames * 2); // stereo: 2 int16_t per frame
        std::memcpy(buffer.data() + oldSize, data, frames * 2 * sizeof(int16_t));
        return frames;
    }

    void sample(int16_t left, int16_t right) override {
        buffer.push_back(left);
        buffer.push_back(right);
    }

    std::vector<int16_t> buffer;
};

class MemoryInput : public lrcpp::Input {
public:
    static unsigned const MAX_PORTS = 4;
    static unsigned const MAX_BUTTONS = 16; // RETRO_DEVICE_ID_JOYPAD_* goes up to 15

    int16_t state(unsigned port, unsigned device, unsigned index, unsigned id) override {
        if (port >= MAX_PORTS) {
            return 0;
        }

        if (device == RETRO_DEVICE_ANALOG) {
            // index: left or right stick; id: X or Y
            return index < 2 && id < 2 ? sticks[port][index][id] : 0;
        }

        if (device != RETRO_DEVICE_JOYPAD || id >= MAX_BUTTONS) {
            return 0;
        }

        return buttons[port][id] ? 1 : 0;
    }

    void poll() override {
        // Nothing to do: buttons[] is updated directly by Rewind_SetButton,
        // there is no external device to poll here.
    }

    bool buttons[MAX_PORTS][MAX_BUTTONS] = {};
    int16_t sticks[MAX_PORTS][2][2] = {};
};

class SimpleLogger : public lrcpp::Logger {
public:
    void vprintf(retro_log_level level, char const* format, va_list args) override {
        char message[512];
        vsnprintf(message, sizeof(message), format, args);
        if (level >= RETRO_LOG_WARN) {
            lastError = message;
            fprintf(stderr, "[core] %s", message);
        }
    }

    std::string lastError;
};

// Answers the core's questions about folders and options.
class SessionConfig : public lrcpp::Config {
public:
    bool getSystemDirectory(char const** directory) override {
        return answer(systemDirectory, directory); // BIOS files live here
    }

    bool getSaveDirectory(char const** directory) override {
        return answer(saveDirectory, directory);
    }

    bool getVariable(retro_variable* variable) override {
        auto const found = options.find(variable->key);

        if (found == options.end()) {
            variable->value = nullptr; // not set by us: the core uses its own default
            return false;
        }

        variable->value = found->second.c_str();
        return true;
    }

    bool getVariableUpdate(bool* const updated) override {
        *updated = optionsChanged;
        optionsChanged = false;
        return true;
    }

    std::string systemDirectory;
    std::string saveDirectory;
    std::map<std::string, std::string> options;
    bool optionsChanged = false;

private:
    static bool answer(std::string const& value, char const** out) {
        if (value.empty()) return false;
        *out = value.c_str();
        return true;
    }
};

// ---------------------------------------------------------------------------
// Everything one loaded game needs, bundled together behind one opaque handle
// ---------------------------------------------------------------------------

struct RewindContext {
    DynLib dynlib;
    lrcpp::Core core{};
    lrcpp::Frontend frontend;

    MemoryVideo video;
    MemoryAudio audio;
    MemoryInput input;
    SimpleLogger logger;
    SessionConfig config;
    std::vector<uint8_t> content; // ROM bytes, for cores that do not open files themselves

    bool coreLoaded = false;
    bool gameLoaded = false;
};

// The core .dll only exposes plain C functions like "retro_init", "retro_run",
// etc. dynlib.getSymbol(name) is basically Windows' GetProcAddress: give it a
// function's name as a string, get back its address as a generic pointer.
//
// The macro below does that once per function lrcpp::Core needs, and casts
// the generic pointer to the *exact* function pointer type that field expects
// (decltype(core.member) means "whatever type that field already is").
// Writing this by hand 24 times would be repetitive and error-prone, so a
// macro generates all 24 short blocks from one line each below.
bool loadCoreFunctions(DynLib& dynlib, lrcpp::Core& core) {
#define LOAD_CORE_FUNC(member, name) \
    core.member = reinterpret_cast<decltype(core.member)>(dynlib.getSymbol("retro_" #name)); \
    if (core.member == nullptr) { \
        return false; /* the core .dll doesn't have this function - it's not a valid libretro core */ \
    }

    LOAD_CORE_FUNC(init, init)
    LOAD_CORE_FUNC(deinit, deinit)
    LOAD_CORE_FUNC(apiVersion, api_version)
    LOAD_CORE_FUNC(getSystemInfo, get_system_info)
    LOAD_CORE_FUNC(getSystemAvInfo, get_system_av_info)
    LOAD_CORE_FUNC(setEnvironment, set_environment)
    LOAD_CORE_FUNC(setVideoRefresh, set_video_refresh)
    LOAD_CORE_FUNC(setAudioSample, set_audio_sample)
    LOAD_CORE_FUNC(setAudioSampleBatch, set_audio_sample_batch)
    LOAD_CORE_FUNC(setInputPoll, set_input_poll)
    LOAD_CORE_FUNC(setInputState, set_input_state)
    LOAD_CORE_FUNC(setControllerPortDevice, set_controller_port_device)
    LOAD_CORE_FUNC(reset, reset)
    LOAD_CORE_FUNC(run, run)
    LOAD_CORE_FUNC(serializeSize, serialize_size)
    LOAD_CORE_FUNC(serialize, serialize)
    LOAD_CORE_FUNC(unserialize, unserialize)
    LOAD_CORE_FUNC(cheatReset, cheat_reset)
    LOAD_CORE_FUNC(cheatSet, cheat_set)
    LOAD_CORE_FUNC(loadGame, load_game)
    LOAD_CORE_FUNC(loadGameSpecial, load_game_special)
    LOAD_CORE_FUNC(unloadGame, unload_game)
    LOAD_CORE_FUNC(getRegion, get_region)
    LOAD_CORE_FUNC(getMemoryData, get_memory_data)
    LOAD_CORE_FUNC(getMemorySize, get_memory_size)

#undef LOAD_CORE_FUNC
    return true;
}

} // anonymous namespace

// ---------------------------------------------------------------------------
// The Facade: plain C functions, callable from C#, Python, or anything else
// lrcpp only knows which session is running while it is inside one of its own calls; our direct calls
// into the core (context reset and destroy) need the same, or the core's callbacks would find nothing.
template <typename F> static void callIntoCore(RewindContext* ctx, F call) {
    lrcpp::Frontend* const previous = lrcpp::Frontend::getCurrent();
    lrcpp::Frontend::setCurrent(&ctx->frontend);
    call();
    lrcpp::Frontend::setCurrent(previous);
}

// ---------------------------------------------------------------------------

// extern "C" turns off C++'s "name mangling" (C++ normally renames functions
// internally to support overloading, which makes them impossible to find by
// a plain string name from another language). Without this block, C# would
// not be able to find any of the functions below by name.
extern "C" {

// __declspec(dllexport) is the Windows way of saying "make this function
// visible from outside this .dll" - without it, the function would be
// compiled in but hidden, and C# could not see it at all.
#ifdef _WIN32
#define REWIND_API __declspec(dllexport)
#else // Android and the rest: the same thing in GCC/Clang's words
#define REWIND_API __attribute__((visibility("default")))
#endif

// Creates one "game session" and returns an opaque handle (just a raw
// address) to it. The caller (C#) doesn't know or care what's behind that
// address - it just passes it back into every other function below so we
// know *which* session it's talking about. This matters because lrcpp lets
// you run several cores at once, each with its own Frontend.
REWIND_API void* Rewind_Create() {
    RewindContext* ctx = new RewindContext();

    ctx->frontend.setLogger(&ctx->logger);
    ctx->frontend.setConfig(&ctx->config);
    ctx->frontend.setVideo(&ctx->video);
    ctx->frontend.setAudio(&ctx->audio);
    ctx->frontend.setInput(&ctx->input);

    return ctx;
}

// Every function below starts the same way: turn the raw "handle" (void*)
// that the caller gave us back into a real RewindContext* we can use. This
// is safe as long as the caller only ever passes back a handle that
// Rewind_Create() gave them earlier.
REWIND_API void Rewind_UnloadGame(void* handle);

REWIND_API void Rewind_Destroy(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (ctx == nullptr) return;

    Rewind_UnloadGame(handle);
    if (ctx->coreLoaded) ctx->frontend.unset();

    delete ctx;
}

// Call before Rewind_LoadCore: cores ask for these folders while starting up.
REWIND_API void Rewind_SetDirectories(void* handle, char const* systemDirectory, char const* saveDirectory) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->config.systemDirectory = systemDirectory ? systemDirectory : "";
    ctx->config.saveDirectory = saveDirectory ? saveDirectory : "";
}

REWIND_API void Rewind_SetOption(void* handle, char const* key, char const* value) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->config.options[key] = value;
    ctx->config.optionsChanged = true;
}

REWIND_API char const* Rewind_GetLastError(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    return ctx->logger.lastError.c_str();
}

REWIND_API bool Rewind_LoadCore(void* handle, char const* corePath) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);

    if (ctx->coreLoaded) {
        ctx->logger.lastError = "A core is already loaded in this session";
        return false;
    }

    if (!ctx->dynlib.load(corePath)) {
        ctx->logger.lastError = std::string("Could not load the core file: ") + ctx->dynlib.error();
        return false;
    }

    if (!loadCoreFunctions(ctx->dynlib, ctx->core)) {
        ctx->logger.lastError = "Not a libretro core";
        ctx->dynlib.unload();
        return false;
    }

    if (!ctx->frontend.setCore(&ctx->core)) {
        return false;
    }

    ctx->coreLoaded = true;
    return true;
}

REWIND_API void Rewind_UnloadGame(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (!ctx->gameLoaded) return;

    if (ctx->video.hw.active()) {
        ctx->video.hw.makeCurrent();
        callIntoCore(ctx, [ctx] { ctx->video.hw.contextDestroy(); });
    }

    ctx->frontend.unloadGame();
    ctx->video.hw.destroy();
    ctx->gameLoaded = false;
    ctx->video.buffer.clear();
    ctx->audio.buffer.clear();
    ctx->content.clear();
}

static bool loadFailed(RewindContext* ctx) {
    ctx->video.hw.destroy();
    return false;
}

REWIND_API bool Rewind_LoadGame(void* handle, char const* gamePath) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (!ctx->coreLoaded) return false;
    Rewind_UnloadGame(handle);

    retro_system_info info{};
    if (!ctx->frontend.getSystemInfo(&info)) return false;

    if (info.need_fullpath) {
        if (!ctx->frontend.loadGame(gamePath)) return loadFailed(ctx);
    }
    else {
        std::ifstream file(std::filesystem::u8path(gamePath), std::ios::binary);

        if (!file) {
            ctx->logger.lastError = "Could not read the game file";
            return false;
        }

        ctx->content.assign(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>());

        if (!ctx->frontend.loadGame(gamePath, ctx->content.data(), ctx->content.size())) return loadFailed(ctx);
    }

    // A core that asked for the GPU gets its framebuffer now that the picture size is known.
    if (ctx->video.hw.active()) {
        retro_game_geometry const& size = ctx->video.avInfo.geometry;

        if (!ctx->video.hw.resize(size.max_width, size.max_height)) {
            ctx->logger.lastError = "Could not create the framebuffer";
            ctx->frontend.unloadGame();
            ctx->video.hw.destroy();
            return false;
        }

        callIntoCore(ctx, [ctx] { ctx->video.hw.contextReset(); });
    }

    ctx->gameLoaded = true;
    return true;
}

REWIND_API bool Rewind_Reset(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && ctx->frontend.reset();
}

// The strings belong to the core and stay valid while it is loaded.
REWIND_API bool Rewind_GetSystemInfo(void* handle, char const** name, char const** version, char const** extensions, bool* needFullPath) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    retro_system_info info{};
    if (!ctx->coreLoaded || !ctx->frontend.getSystemInfo(&info)) return false;

    *name = info.library_name;
    *version = info.library_version;
    *extensions = info.valid_extensions;
    *needFullPath = info.need_fullpath;
    return true;
}

REWIND_API bool Rewind_GetAvInfo(void* handle, int* width, int* height, double* aspectRatio, double* fps, double* sampleRate) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (!ctx->gameLoaded) return false;

    retro_system_av_info const& av = ctx->video.avInfo;
    *width = static_cast<int>(av.geometry.base_width);
    *height = static_cast<int>(av.geometry.base_height);
    *aspectRatio = av.geometry.aspect_ratio > 0.0f ? av.geometry.aspect_ratio
        : static_cast<double>(av.geometry.base_width) / av.geometry.base_height;
    *fps = av.timing.fps;
    *sampleRate = av.timing.sample_rate;
    return true;
}

// 0 = NTSC, 1 = PAL, -1 = no game
REWIND_API int Rewind_GetRegion(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    unsigned region = 0;
    return ctx->gameLoaded && ctx->frontend.getRegion(&region) ? static_cast<int>(region) : -1;
}

// ---- Save states ----------------------------------------------------------

REWIND_API int Rewind_GetStateSize(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    size_t size = 0;
    if (!ctx->gameLoaded || !ctx->frontend.serializeSize(&size, RETRO_SAVESTATE_CONTEXT_NORMAL)) return 0;
    return static_cast<int>(size);
}

REWIND_API bool Rewind_SaveState(void* handle, uint8_t* buffer, int size) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && size > 0 && ctx->frontend.serialize(buffer, size, RETRO_SAVESTATE_CONTEXT_NORMAL);
}

REWIND_API bool Rewind_LoadState(void* handle, uint8_t const* buffer, int size) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && size > 0 && ctx->frontend.unserialize(buffer, size);
}

// ---- Core memory (0 = battery save RAM, 1 = real time clock) --------------

REWIND_API int Rewind_GetMemorySize(void* handle, int id) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    size_t size = 0;
    if (!ctx->gameLoaded || !ctx->frontend.getMemorySize(id, &size)) return 0;
    return static_cast<int>(size);
}

REWIND_API bool Rewind_ReadMemory(void* handle, int id, uint8_t* buffer, int size) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    void* data = nullptr;
    int const available = Rewind_GetMemorySize(handle, id);
    if (size <= 0 || size > available || !ctx->frontend.getMemoryData(id, &data) || data == nullptr) return false;
    std::memcpy(buffer, data, size);
    return true;
}

REWIND_API bool Rewind_WriteMemory(void* handle, int id, uint8_t const* buffer, int size) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    void* data = nullptr;
    int const available = Rewind_GetMemorySize(handle, id);
    if (size <= 0 || size > available || !ctx->frontend.getMemoryData(id, &data) || data == nullptr) return false;
    std::memcpy(data, buffer, size);
    return true;
}

// ---- Cheats ---------------------------------------------------------------

REWIND_API bool Rewind_CheatReset(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    return ctx->gameLoaded && ctx->frontend.cheatReset();
}

REWIND_API bool Rewind_CheatSet(void* handle, int index, bool enabled, char const* code) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    return ctx->gameLoaded && ctx->frontend.cheatSet(index, enabled, code);
}

// ---- Controllers ----------------------------------------------------------

REWIND_API bool Rewind_SetControllerDevice(void* handle, int port, int device) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    return ctx->gameLoaded && ctx->frontend.setControllerPortDevice(port, device);
}

REWIND_API bool Rewind_RunFrame(void* handle) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    ctx->audio.buffer.clear(); // keep only this frame's audio around
    ctx->video.hw.makeCurrent();
    return ctx->frontend.run();
}

REWIND_API bool Rewind_GetVideoFrame(void* handle, uint8_t const** data, int* width, int* height, int* pitch, int* pixelFormat) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    MemoryVideo const& v = ctx->video;

    if (v.buffer.empty()) {
        return false;
    }

    *data = v.buffer.data();
    *width = static_cast<int>(v.width);
    *height = static_cast<int>(v.height);
    *pitch = static_cast<int>(v.pitch);
    *pixelFormat = static_cast<int>(v.frameFormat);
    return true;
}

REWIND_API bool Rewind_GetAudioFrames(void* handle, int16_t const** data, int* frameCount) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    MemoryAudio const& a = ctx->audio;

    *data = a.buffer.data();
    *frameCount = static_cast<int>(a.buffer.size() / 2); // stereo
    return true;
}

REWIND_API void Rewind_SetButton(void* handle, int port, int buttonId, bool pressed) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (port < 0 || port >= (int)MemoryInput::MAX_PORTS) return;
    if (buttonId < 0 || buttonId >= (int)MemoryInput::MAX_BUTTONS) return;
    ctx->input.buttons[port][buttonId] = pressed;
}

// stick: 0 = left, 1 = right. x and y run from -32767 to 32767; y grows downwards.
REWIND_API void Rewind_SetAnalog(void* handle, int port, int stick, int x, int y) {
    RewindContext* ctx = static_cast<RewindContext*>(handle);
    if (port < 0 || port >= (int)MemoryInput::MAX_PORTS || stick < 0 || stick > 1) return;
    ctx->input.sticks[port][stick][0] = static_cast<int16_t>(x);
    ctx->input.sticks[port][stick][1] = static_cast<int16_t>(y);
}

} // extern "C"
