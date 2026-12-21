// A minimal libretro core that draws with OpenGL, to test hardware rendering without any game.
// Picture: blue, with a red square in the TOP-LEFT quarter. The red level rises every frame.
#include <lrcpp/libretro.h>
#include <cstring>

#define API extern "C" __declspec(dllexport)

typedef void (__stdcall* ClearColor)(float, float, float, float);
typedef void (__stdcall* Clear)(unsigned);
typedef void (__stdcall* Scissor)(int, int, int, int);
typedef void (__stdcall* Capability)(unsigned);
typedef void (__stdcall* BindFramebuffer)(unsigned, unsigned);

static retro_environment_t environment;
static retro_video_refresh_t video;
static retro_hw_render_callback hw;
static retro_input_state_t input;
static unsigned frame;
static bool ready;

static void contextReset() { ready = true; }
static void contextDestroy() { ready = false; }

template <typename F> static F gl(char const* name) { return reinterpret_cast<F>(hw.get_proc_address(name)); }

API void retro_set_environment(retro_environment_t cb) { environment = cb; }
API void retro_set_video_refresh(retro_video_refresh_t cb) { video = cb; }
API void retro_set_audio_sample(retro_audio_sample_t) {}
API void retro_set_audio_sample_batch(retro_audio_sample_batch_t) {}
API void retro_set_input_poll(retro_input_poll_t) {}
API void retro_set_input_state(retro_input_state_t cb) { input = cb; }
API void retro_init() {}
API void retro_deinit() {}
API unsigned retro_api_version() { return RETRO_API_VERSION; }
API void retro_set_controller_port_device(unsigned, unsigned) {}
API void retro_reset() { frame = 0; }

API void retro_get_system_info(retro_system_info* info) {
    std::memset(info, 0, sizeof(*info));
    info->library_name = "Rewind HW test";
    info->library_version = "1";
    info->valid_extensions = "bin";
}

API void retro_get_system_av_info(retro_system_av_info* info) {
    std::memset(info, 0, sizeof(*info));
    info->geometry.base_width = 320;
    info->geometry.base_height = 240;
    info->geometry.max_width = 640;
    info->geometry.max_height = 480;
    info->timing.fps = 60;
    info->timing.sample_rate = 48000;
}

API bool retro_load_game(retro_game_info const*) {
    retro_pixel_format format = RETRO_PIXEL_FORMAT_XRGB8888;
    environment(RETRO_ENVIRONMENT_SET_PIXEL_FORMAT, &format);
    hw = {};
    hw.context_type = RETRO_HW_CONTEXT_OPENGL_CORE;
    hw.version_major = 3;
    hw.version_minor = 3;
    hw.depth = true;
    hw.stencil = true;
    hw.bottom_left_origin = true;
    hw.context_reset = contextReset;
    hw.context_destroy = contextDestroy;
    return environment(RETRO_ENVIRONMENT_SET_HW_RENDER, &hw);
}

API void retro_run() {
    if (!ready) return;
    frame++;
    gl<BindFramebuffer>("glBindFramebuffer")(0x8D40, static_cast<unsigned>(hw.get_current_framebuffer()));
    gl<Capability>("glDisable")(0x0C11); // scissor test
    gl<ClearColor>("glClearColor")(0, 0, 1, 1);
    gl<Clear>("glClear")(0x4000);
    gl<Capability>("glEnable")(0x0C11);
    gl<Scissor>("glScissor")(0, 120, 160, 120); // OpenGL counts from the bottom, so this is the top
    int16_t const stick = input(0, RETRO_DEVICE_ANALOG, RETRO_DEVICE_INDEX_ANALOG_LEFT, RETRO_DEVICE_ID_ANALOG_X);
    gl<ClearColor>("glClearColor")((frame % 256) / 255.0f, stick > 0 ? stick / 32767.0f : 0, 0, 1);
    gl<Clear>("glClear")(0x4000);
    video(RETRO_HW_FRAME_BUFFER_VALID, 320, 240, 0);
}

API size_t retro_serialize_size() { return sizeof(frame); }
API bool retro_serialize(void* data, size_t) { std::memcpy(data, &frame, sizeof(frame)); return true; }
API bool retro_unserialize(void const* data, size_t) { std::memcpy(&frame, data, sizeof(frame)); return true; }
API void retro_cheat_reset() {}
API void retro_cheat_set(unsigned, bool, char const*) {}
API bool retro_load_game_special(unsigned, retro_game_info const*, size_t) { return false; }
API void retro_unload_game() {}
API unsigned retro_get_region() { return RETRO_REGION_NTSC; }
API void* retro_get_memory_data(unsigned) { return nullptr; }
API size_t retro_get_memory_size(unsigned) { return 0; }
