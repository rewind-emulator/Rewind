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
#include "HwVulkan.h"

#include <chrono>
#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#ifdef __ANDROID__
#include <android/log.h>
#include <android/native_window.h>
#endif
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
        if (callback->context_type == RETRO_HW_CONTEXT_VULKAN) return vulkan.request(*callback);
        return hw.create(*callback);
    }

    // A core may offer this before or after it asks for Vulkan; it is used when the device is made.
    bool setHwRenderContextNegotiationInterface(retro_hw_render_context_negotiation_interface const* ifc) override {
        if (ifc == nullptr || ifc->interface_type != RETRO_HW_RENDER_CONTEXT_NEGOTIATION_INTERFACE_VULKAN) return false;
        vulkan.setNegotiation(ifc);
        return true;
    }

    bool getHwRenderInterface(retro_hw_render_interface const** ifc) override {
        *ifc = vulkan.interface();
        return *ifc != nullptr;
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

    bool onScreen = false; // the last picture went straight to the window
    bool pending = false;  // ... and still has to be drawn on it
    bool captured = false; // a copy of it was asked for

    bool readBack() {
        if (!(vulkan.active() ? vulkan.read(width, height, buffer) : hw.read(width, height, buffer))) return false;
        pitch = static_cast<size_t>(width) * 4;
        frameFormat = RETRO_PIXEL_FORMAT_XRGB8888;
        return true;
    }

    void refresh(void const* data, unsigned width, unsigned height, size_t pitch) override {
        if (data == nullptr) {
            return; // core is asking us to duplicate the previous frame; we already have it
        }

        if (data == RETRO_HW_FRAME_BUFFER_VALID) {
            // The picture is on the GPU: bring it back.
            if (vulkan.active()) {
                // Taken now: the core may reuse the image as soon as this returns.
                this->width = width;
                this->height = height;
                onScreen = vulkan.hasScreen() && vulkan.present(width, height);
                if (!onScreen) readBack();
                return;
            }
            if (hw.hasScreen()) {
                // Drawn onto the window after the core's frame is over: nothing comes back to the CPU.
                this->width = width;
                this->height = height;
                onScreen = pending = true;
                return;
            }
            onScreen = false;
            if (hw.read(width, height, buffer)) {
                this->width = width;
                this->height = height;
                this->pitch = static_cast<size_t>(width) * 4;
                frameFormat = RETRO_PIXEL_FORMAT_XRGB8888;
            }
            return;
        }

        onScreen = false;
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
    HwVulkan vulkan;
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

        // A finger or the mouse on the picture, for consoles with a touch screen.
        if ((device & RETRO_DEVICE_MASK) == RETRO_DEVICE_POINTER) {
            if (port != 0 || index != 0) return 0;
            if (id == RETRO_DEVICE_ID_POINTER_X) return pointerX;
            if (id == RETRO_DEVICE_ID_POINTER_Y) return pointerY;
            return id == RETRO_DEVICE_ID_POINTER_PRESSED || id == RETRO_DEVICE_ID_POINTER_COUNT ? pointerDown : 0;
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

    // The kinds of controller the core offers for the first port: "id\x1fname", separated by \x1e.
    bool setControllerInfo(retro_controller_info const* info) override {
        controllers.clear();
        if (info != nullptr && info[0].types != nullptr) {
            for (unsigned i = 0; i < info[0].num_types; i++) {
                if (info[0].types[i].desc == nullptr) continue;
                controllers += std::to_string(info[0].types[i].id) + '\x1f' + info[0].types[i].desc + '\x1e';
            }
        }
        return true;
    }

    std::string controllers;
    bool buttons[MAX_PORTS][MAX_BUTTONS] = {};
    int16_t sticks[MAX_PORTS][2][2] = {};
    int16_t pointerX = 0, pointerY = 0, pointerDown = 0;
};

class SimpleLogger : public lrcpp::Logger {
public:
    void vprintf(retro_log_level level, char const* format, va_list args) override {
        char message[512];
        vsnprintf(message, sizeof(message), format, args);
#ifdef __ANDROID__
        // Everything but chatter goes to logcat: it is how a phone's problems are found.
        if (level == RETRO_LOG_INFO) __android_log_print(ANDROID_LOG_INFO, "RewindCore", "%s", message);
#endif
        if (level >= RETRO_LOG_WARN) {
            std::lock_guard<std::mutex> lock(_mutex); // cores log from their own threads too
            lastError = message;
#ifdef __ANDROID__
            __android_log_print(ANDROID_LOG_WARN, "RewindCore", "%s", message);
#else
            fprintf(stderr, "[core] %s", message);
#endif
        }
    }

    // A copy that a logging thread cannot change while the caller reads it.
    char const* lastErrorCopy() {
        std::lock_guard<std::mutex> lock(_mutex);
        _copy = lastError;
        return _copy.c_str();
    }

    std::string lastError;

private:
    std::mutex _mutex;
    std::string _copy;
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
        auto found = options.find(variable->key);

        // An option the user has not set gets the default the core declared, as RetroArch answers. Cores count on
        // it: PPSSPP makes a picture of size zero otherwise.
        if (found == options.end()) {
            found = defaults.find(variable->key);
            if (found == defaults.end()) {
                variable->value = nullptr;
                return false;
            }
        }

        variable->value = found->second.c_str();
        return true;
    }

    bool getVariableUpdate(bool* const updated) override {
        *updated = optionsChanged;
        optionsChanged = false;
        return true;
    }

    // Every way a core can declare its options ends up here. Kept as text for the app: options are separated by
    // \x1e; their fields (key, title, help, category, default, choices) by \x1f; choices by \x1d, each being
    // value, \x1c, label.
    bool setCoreOptionsV2Intl(retro_core_options_v2_intl const* intl) override {
        if (intl == nullptr || intl->us == nullptr || intl->us->definitions == nullptr) return false;
        auto const text = [](char const* s) { return std::string(s != nullptr ? s : ""); };
        std::map<std::string, std::string> categories;
        for (auto const* c = intl->us->categories; c != nullptr && c->key != nullptr; c++) categories[c->key] = text(c->desc);

        declared.clear();
        defaults.clear();
        for (auto const* o = intl->us->definitions; o->key != nullptr; o++) {
            bool const grouped = o->category_key != nullptr && categories.count(o->category_key) != 0;
            defaults[o->key] = text(o->default_value != nullptr ? o->default_value : o->values[0].value);
            declared += text(o->key) + '\x1f' + text(grouped && o->desc_categorized ? o->desc_categorized : o->desc) + '\x1f'
                + text(grouped && o->info_categorized ? o->info_categorized : o->info) + '\x1f'
                + (grouped ? categories[o->category_key] : std::string()) + '\x1f'
                + text(o->default_value != nullptr ? o->default_value : o->values[0].value) + '\x1f';
            for (size_t i = 0; i < RETRO_NUM_CORE_OPTION_VALUES_MAX && o->values[i].value != nullptr; i++) {
                declared += text(o->values[i].value) + '\x1c'
                    + text(o->values[i].label != nullptr ? o->values[i].label : o->values[i].value) + '\x1d';
            }
            declared += '\x1e';
        }
        return true;
    }

    std::string declared;
    std::map<std::string, std::string> defaults;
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

// The disc drive of a console that has one: the core hands over how to work it.
class DiscDrive : public lrcpp::DiskControl {
public:
    bool setDiskControlInterface(retro_disk_control_callback const* ifc) override {
        if (ifc == nullptr) calls = {};
        else calls = *ifc;
        return true;
    }

    bool setDiskControlExtInterface(retro_disk_control_ext_callback const* ifc) override {
        if (ifc == nullptr) { calls = {}; return true; }
        // The longer interface begins with the same seven calls.
        calls = *reinterpret_cast<retro_disk_control_callback const*>(ifc);
        return true;
    }

    bool usable() const {
        return calls.set_eject_state && calls.get_image_index && calls.set_image_index && calls.get_num_images;
    }

    // A disc is changed the way a person does it: tray out, other disc, tray in.
    bool insert(unsigned index) {
        if (!usable() || !calls.set_eject_state(true)) return false;
        bool const changed = calls.set_image_index(index);
        return calls.set_eject_state(false) && changed;
    }

    // Puts one more disc image in the core's list. Returns its place, or -1.
    int add(char const* path) {
        if (!usable() || !calls.add_image_index || !calls.replace_image_index || !calls.set_eject_state(true)) return -1;
        int added = -1;
        if (calls.add_image_index()) {
            unsigned const at = calls.get_num_images() - 1;
            retro_game_info info{};
            info.path = path;
            if (calls.replace_image_index(at, &info)) added = static_cast<int>(at);
        }
        calls.set_eject_state(false);
        return added;
    }

    retro_disk_control_callback calls{};
};

struct RewindContext {
    DiscDrive discs;
    bool hasRun = false; // a frame has been run since the game was loaded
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
#ifdef __ANDROID__
    int statRuns = 0;
    double statCore = 0, statShow = 0; // milliseconds
    size_t statAudio = 0;
    std::chrono::steady_clock::time_point statStart = std::chrono::steady_clock::now();
#endif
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

// Cores such as PPSSPP and ARMSX2 log from their own threads at any time. lrcpp finds the session for such a
// call through a "current frontend" that it clears again after each of its calls, so the logger found nothing
// and the app crashed. Making ours current before every call means that is what lrcpp puts back.
RewindContext* enter(void* handle) {
    RewindContext* const ctx = static_cast<RewindContext*>(handle);
    if (ctx != nullptr) lrcpp::Frontend::setCurrent(&ctx->frontend);
    return ctx;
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
    ctx->frontend.setDiskControl(&ctx->discs);

    return enter(ctx);
}

// Every function below starts the same way: turn the raw "handle" (void*)
// that the caller gave us back into a real RewindContext* we can use. This
// is safe as long as the caller only ever passes back a handle that
// Rewind_Create() gave them earlier.
REWIND_API void Rewind_UnloadGame(void* handle);

REWIND_API void Rewind_Destroy(void* handle) {
    RewindContext* ctx = enter(handle);
    if (ctx == nullptr) return;

    Rewind_UnloadGame(handle);
    if (ctx->coreLoaded) ctx->frontend.unset();

    // Unload the core while its logger is still there. Some cores (ARMSX2) log from their static destructors, which
    // run inside dlclose; left to the context's own destructor, the logger is gone by then and the app crashes.
    lrcpp::Frontend::setCurrent(&ctx->frontend);
    ctx->dynlib.unload();

    lrcpp::Frontend::setCurrent(nullptr);
    delete ctx;
}

// Call before Rewind_LoadCore: cores ask for these folders while starting up.
REWIND_API void Rewind_SetDirectories(void* handle, char const* systemDirectory, char const* saveDirectory) {
    RewindContext* ctx = enter(handle);
    ctx->config.systemDirectory = systemDirectory ? systemDirectory : "";
    ctx->config.saveDirectory = saveDirectory ? saveDirectory : "";
}

REWIND_API void Rewind_SetOption(void* handle, char const* key, char const* value) {
    RewindContext* ctx = enter(handle);
    ctx->config.options[key] = value;
    ctx->config.optionsChanged = true;
}

REWIND_API char const* Rewind_GetLastError(void* handle) {
    RewindContext* ctx = enter(handle);
    return ctx->logger.lastErrorCopy();
}

REWIND_API bool Rewind_LoadCore(void* handle, char const* corePath) {
    RewindContext* ctx = enter(handle);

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

#ifdef __ANDROID__
    // Xenia expects the app it lives in to start its Android side. Without that it asks for the console's memory
    // from /dev/ashmem, which Android no longer opens to apps, and the game stays black.
    for (char const* name : { "_ZN2xe9threading17AndroidInitializeEv", "_ZN2xe6memory17AndroidInitializeEv" }) {
        if (void* const start = ctx->dynlib.getSymbol(name)) reinterpret_cast<void (*)()>(start)();
    }
#endif

    if (!ctx->frontend.setCore(&ctx->core)) {
        return false;
    }

    ctx->coreLoaded = true;
    return true;
}

REWIND_API void Rewind_UnloadGame(void* handle) {
    RewindContext* ctx = enter(handle);
    if (!ctx->gameLoaded) return;

    if (ctx->video.hw.active()) {
        ctx->video.hw.makeCurrent();
        // PPSSPP finishes starting in its first frame, and crashes if unloaded half started.
        if (!ctx->hasRun) ctx->frontend.run();
        callIntoCore(ctx, [ctx] { ctx->video.hw.contextDestroy(); });
    }
    else if (ctx->video.vulkan.active()) {
        if (!ctx->hasRun) ctx->frontend.run();
        callIntoCore(ctx, [ctx] { ctx->video.vulkan.contextDestroy(); });
    }

    ctx->frontend.unloadGame();
    ctx->video.hw.destroy();
    ctx->video.vulkan.destroy();
    ctx->gameLoaded = false;
    ctx->video.onScreen = ctx->video.pending = ctx->video.captured = false;
    ctx->hasRun = false;
    ctx->video.buffer.clear();
    ctx->audio.buffer.clear();
    ctx->content.clear();
}

static bool loadFailed(RewindContext* ctx) {
    ctx->video.hw.destroy();
    ctx->video.vulkan.destroy();
    return false;
}

REWIND_API bool Rewind_LoadGame(void* handle, char const* gamePath) {
    RewindContext* ctx = enter(handle);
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

    // Vulkan: the device is made now that the core has said how it wants it.
    if (ctx->video.vulkan.requested()) {
        bool started = false;
        callIntoCore(ctx, [ctx, &started] { started = ctx->video.vulkan.start(); });
        if (!started) {
            ctx->logger.lastError = "Could not start Vulkan";
            ctx->frontend.unloadGame();
            ctx->video.vulkan.destroy();
            return false;
        }
        callIntoCore(ctx, [ctx] { ctx->video.vulkan.contextReset(); });
    }

    ctx->gameLoaded = true;
    return true;
}

REWIND_API bool Rewind_Reset(void* handle) {
    RewindContext* ctx = enter(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && ctx->frontend.reset();
}

// The strings belong to the core and stay valid while it is loaded.
REWIND_API bool Rewind_GetSystemInfo(void* handle, char const** name, char const** version, char const** extensions, bool* needFullPath) {
    RewindContext* ctx = enter(handle);
    retro_system_info info{};
    if (!ctx->coreLoaded || !ctx->frontend.getSystemInfo(&info)) return false;

    *name = info.library_name;
    *version = info.library_version;
    *extensions = info.valid_extensions;
    *needFullPath = info.need_fullpath;
    return true;
}

REWIND_API bool Rewind_GetAvInfo(void* handle, int* width, int* height, double* aspectRatio, double* fps, double* sampleRate) {
    RewindContext* ctx = enter(handle);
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
    RewindContext* ctx = enter(handle);
    unsigned region = 0;
    return ctx->gameLoaded && ctx->frontend.getRegion(&region) ? static_cast<int>(region) : -1;
}

// Whether cores can be offered Vulkan on this machine.
REWIND_API bool Rewind_HasVulkan() {
    return HwVulkan::available();
}

// ---- Save states ----------------------------------------------------------

REWIND_API int Rewind_GetStateSize(void* handle) {
    RewindContext* ctx = enter(handle);
    size_t size = 0;
    if (!ctx->gameLoaded || !ctx->frontend.serializeSize(&size, RETRO_SAVESTATE_CONTEXT_NORMAL)) return 0;
    return static_cast<int>(size);
}

REWIND_API bool Rewind_SaveState(void* handle, uint8_t* buffer, int size) {
    RewindContext* ctx = enter(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && size > 0 && ctx->frontend.serialize(buffer, size, RETRO_SAVESTATE_CONTEXT_NORMAL);
}

REWIND_API bool Rewind_LoadState(void* handle, uint8_t const* buffer, int size) {
    RewindContext* ctx = enter(handle);
    ctx->video.hw.makeCurrent();
    return ctx->gameLoaded && size > 0 && ctx->frontend.unserialize(buffer, size);
}

// ---- Discs ---------------------------------------------------------------

REWIND_API int Rewind_GetDiscCount(void* handle) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && ctx->discs.usable() ? static_cast<int>(ctx->discs.calls.get_num_images()) : 0;
}

REWIND_API int Rewind_GetDisc(void* handle) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && ctx->discs.usable() ? static_cast<int>(ctx->discs.calls.get_image_index()) : -1;
}

REWIND_API bool Rewind_InsertDisc(void* handle, int index) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && index >= 0 && ctx->discs.insert(static_cast<unsigned>(index));
}

// Adds a disc image the core did not know about. Returns its place in the list, or -1.
REWIND_API int Rewind_AddDisc(void* handle, char const* path) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && path != nullptr ? ctx->discs.add(path) : -1;
}

// ---- Core memory (0 = battery save RAM, 1 = real time clock) --------------

REWIND_API int Rewind_GetMemorySize(void* handle, int id) {
    RewindContext* ctx = enter(handle);
    size_t size = 0;
    if (!ctx->gameLoaded || !ctx->frontend.getMemorySize(id, &size)) return 0;
    return static_cast<int>(size);
}

REWIND_API bool Rewind_ReadMemory(void* handle, int id, uint8_t* buffer, int size) {
    RewindContext* ctx = enter(handle);
    void* data = nullptr;
    int const available = Rewind_GetMemorySize(handle, id);
    if (size <= 0 || size > available || !ctx->frontend.getMemoryData(id, &data) || data == nullptr) return false;
    std::memcpy(buffer, data, size);
    return true;
}

REWIND_API bool Rewind_WriteMemory(void* handle, int id, uint8_t const* buffer, int size) {
    RewindContext* ctx = enter(handle);
    void* data = nullptr;
    int const available = Rewind_GetMemorySize(handle, id);
    if (size <= 0 || size > available || !ctx->frontend.getMemoryData(id, &data) || data == nullptr) return false;
    std::memcpy(data, buffer, size);
    return true;
}

// ---- Cheats ---------------------------------------------------------------

REWIND_API bool Rewind_CheatReset(void* handle) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && ctx->frontend.cheatReset();
}

REWIND_API bool Rewind_CheatSet(void* handle, int index, bool enabled, char const* code) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && ctx->frontend.cheatSet(index, enabled, code);
}

// ---- Controllers ----------------------------------------------------------

REWIND_API bool Rewind_SetControllerDevice(void* handle, int port, int device) {
    RewindContext* ctx = enter(handle);
    return ctx->gameLoaded && ctx->frontend.setControllerPortDevice(port, device);
}

REWIND_API bool Rewind_RunFrame(void* handle) {
    RewindContext* ctx = enter(handle);
    ctx->audio.buffer.clear(); // keep only this frame's audio around
    ctx->video.hw.makeCurrent();
    ctx->video.captured = false;
    auto const started = std::chrono::steady_clock::now();
    bool const ran = ctx->frontend.run();
    ctx->video.vulkan.flush();
    auto const drawn = std::chrono::steady_clock::now();
    if (ctx->video.pending) {
        ctx->video.pending = false;
        // Should the window refuse, the picture takes the slow way through memory.
        if (!ctx->video.hw.present(ctx->video.width, ctx->video.height)) ctx->video.readBack();
    }
    ctx->hasRun = true;
#ifdef __ANDROID__
    // Speed, every few seconds: frames run per second against what the game asks for.
    ctx->statRuns++;
    ctx->statCore += std::chrono::duration<double, std::milli>(drawn - started).count();
    ctx->statShow += std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - drawn).count();
    ctx->statAudio += ctx->audio.buffer.size() / 2;
    auto const now = std::chrono::steady_clock::now();
    double const seconds = std::chrono::duration<double>(now - ctx->statStart).count();
    if (seconds >= 5) {
        __android_log_print(ANDROID_LOG_INFO, "RewindStats", "%.1f fps of %.2f, audio %.0f of %.0f Hz, picture %ux%u%s%s, core %.1f ms, screen %.1f ms a frame",
            ctx->statRuns / seconds, ctx->video.avInfo.timing.fps, ctx->statAudio / seconds,
            ctx->video.avInfo.timing.sample_rate, ctx->video.width, ctx->video.height, ctx->video.vulkan.active() ? " (Vulkan)" : ctx->video.hw.active() ? " (GPU)" : "",
            ctx->video.onScreen ? " direct" : "", ctx->statCore / ctx->statRuns, ctx->statShow / ctx->statRuns);
        ctx->statCore = ctx->statShow = 0;
        ctx->statRuns = 0;
        ctx->statAudio = 0;
        ctx->statStart = now;
    }
#endif
    return ran;
}

REWIND_API char const* Rewind_GetControllers(void* handle) {
    return enter(handle)->input.controllers.c_str();
}

// Valid until the next call. Filled once the core is loaded (a few cores add more when the game loads).
REWIND_API char const* Rewind_GetOptions(void* handle) {
    return enter(handle)->config.declared.c_str();
}

REWIND_API bool Rewind_GetVideoFrame(void* handle, uint8_t const** data, int* width, int* height, int* pitch, int* pixelFormat) {
    RewindContext* ctx = enter(handle);
    MemoryVideo const& v = ctx->video;

    if (v.buffer.empty() || (v.onScreen && !v.captured)) {
        return false;
    }

    *data = v.buffer.data();
    *width = static_cast<int>(v.width);
    *height = static_cast<int>(v.height);
    *pitch = static_cast<int>(v.pitch);
    *pixelFormat = static_cast<int>(v.frameFormat);
    return true;
}

// The window GPU cores draw on: an ANativeWindow reference the engine takes over, or null.
REWIND_API void Rewind_SetWindow(void* handle, void* window) {
    RewindContext* ctx = enter(handle);
    // Either may end up drawing this game, so each holds the window (and releases its own reference).
#ifdef __ANDROID__
    if (window != nullptr) ANativeWindow_acquire(static_cast<ANativeWindow*>(window));
#endif
    ctx->video.vulkan.setScreen(window);
    ctx->video.hw.setScreen(window);
    ctx->video.hw.makeCurrent();
    // The last picture again, so that a paused game is not left black.
    if (window != nullptr && ctx->video.onScreen) {
        if (ctx->video.vulkan.active()) ctx->video.vulkan.present(ctx->video.width, ctx->video.height);
        else ctx->video.hw.present(ctx->video.width, ctx->video.height);
    }
}

// True when the last picture went straight to the window.
REWIND_API bool Rewind_GetScreenFrame(void* handle, int* width, int* height) {
    MemoryVideo const& v = enter(handle)->video;
    *width = static_cast<int>(v.width);
    *height = static_cast<int>(v.height);
    return v.onScreen;
}

// Brings the picture on the window back to memory, for a screenshot: Rewind_GetVideoFrame then has it.
REWIND_API bool Rewind_Capture(void* handle) {
    RewindContext* ctx = enter(handle);
    if (!ctx->video.onScreen) return !ctx->video.buffer.empty();
    ctx->video.hw.makeCurrent();
    ctx->video.captured = ctx->video.readBack();
    return ctx->video.captured;
}

REWIND_API bool Rewind_GetAudioFrames(void* handle, int16_t const** data, int* frameCount) {
    RewindContext* ctx = enter(handle);
    MemoryAudio const& a = ctx->audio;

    *data = a.buffer.data();
    *frameCount = static_cast<int>(a.buffer.size() / 2); // stereo
    return true;
}

REWIND_API void Rewind_SetButton(void* handle, int port, int buttonId, bool pressed) {
    RewindContext* ctx = enter(handle);
    if (port < 0 || port >= (int)MemoryInput::MAX_PORTS) return;
    if (buttonId < 0 || buttonId >= (int)MemoryInput::MAX_BUTTONS) return;
    ctx->input.buttons[port][buttonId] = pressed;
}

// stick: 0 = left, 1 = right. x and y run from -32767 to 32767; y grows downwards.
REWIND_API void Rewind_SetAnalog(void* handle, int port, int stick, int x, int y) {
    RewindContext* ctx = enter(handle);
    if (port < 0 || port >= (int)MemoryInput::MAX_PORTS || stick < 0 || stick > 1) return;
    ctx->input.sticks[port][stick][0] = static_cast<int16_t>(x);
    ctx->input.sticks[port][stick][1] = static_cast<int16_t>(y);
}

// x and y run from -32767 to 32767 over the whole picture; y grows downwards.
REWIND_API void Rewind_SetPointer(void* handle, int x, int y, bool pressed) {
    RewindContext* ctx = enter(handle);
    ctx->input.pointerX = static_cast<int16_t>(x);
    ctx->input.pointerY = static_cast<int16_t>(y);
    ctx->input.pointerDown = pressed ? 1 : 0;
}

} // extern "C"
