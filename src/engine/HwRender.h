// OpenGL for cores that draw with the GPU. The context is our own and invisible: the core renders into
// an offscreen framebuffer. On Android it is then drawn straight onto a window the app gives; without one
// (and on Windows) the picture is copied back to memory, and the UI shows it like any other frame.
//
// WGL on Windows (HwRender.cpp), EGL on Android (HwRenderAndroid.cpp), EGL on Linux and CGL on macOS
// (HwRenderUnix.cpp). Everything runs on the emulation thread.
#pragma once

#include <lrcpp/libretro.h>

#include <cstdint>
#include <vector>

class HwRender {
public:
    HwRender() = default;
    HwRender(HwRender const&) = delete;
    HwRender& operator=(HwRender const&) = delete;
    ~HwRender() {
        destroy();
        setScreen(nullptr);
    }

    // Answers RETRO_ENVIRONMENT_SET_HW_RENDER. False when we cannot give the core what it asks for.
    bool create(retro_hw_render_callback const& request);
    // Creates or grows the framebuffer the core draws into.
    bool resize(unsigned width, unsigned height);
    void destroy();

    bool active() const { return _context != nullptr; }
    void makeCurrent();

    uintptr_t framebuffer() const { return _framebuffer; }
    retro_proc_address_t procAddress(char const* symbol) const;

    void contextReset() const { if (_callback.context_reset) _callback.context_reset(); }
    void contextDestroy() const { if (_callback.context_destroy) _callback.context_destroy(); }

    // Copies the picture into `pixels` as XRGB8888, top row first.
    bool read(unsigned width, unsigned height, std::vector<uint8_t>& pixels);

    // Takes over a reference to an ANativeWindow (null: none). Outlives the context.
    void setScreen(void* window);
    bool hasScreen() const { return _screen != nullptr && active(); }
    // Draws the picture onto the window. False when there is none to draw on.
    bool present(unsigned width, unsigned height);

private:
    void dropScreenSurface();

    void* _screen = nullptr;        // ANativeWindow
    void* _screenSurface = nullptr; // EGLSurface on it
    retro_hw_render_callback _callback{};
    void* _window = nullptr;  // HWND of a hidden window
    void* _device = nullptr;  // HDC
    void* _context = nullptr; // HGLRC
    unsigned _framebuffer = 0;
    unsigned _color = 0;
    unsigned _depth = 0;
    unsigned _width = 0;
    unsigned _height = 0;
    std::vector<uint8_t> _row;
};
