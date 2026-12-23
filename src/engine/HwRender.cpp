#include "HwRender.h"

#ifdef _WIN32

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <GL/gl.h>

#include <algorithm>
#include <cstring>

namespace {

// Windows' gl.h stops at OpenGL 1.1; these are the few newer things we use.
constexpr GLenum FRAMEBUFFER = 0x8D40;
constexpr GLenum RENDERBUFFER = 0x8D41;
constexpr GLenum COLOR_ATTACHMENT0 = 0x8CE0;
constexpr GLenum DEPTH_ATTACHMENT = 0x8D00;
constexpr GLenum DEPTH_STENCIL_ATTACHMENT = 0x821A;
constexpr GLenum DEPTH_COMPONENT24 = 0x81A6;
constexpr GLenum DEPTH24_STENCIL8 = 0x88F0;
constexpr GLenum FRAMEBUFFER_COMPLETE = 0x8CD5;
constexpr GLenum PIXEL_PACK_BUFFER = 0x88EB;
constexpr GLenum BGRA = 0x80E1;

using GenObjects = void (APIENTRY*)(GLsizei, GLuint*);
using DeleteObjects = void (APIENTRY*)(GLsizei, GLuint const*);
using BindObject = void (APIENTRY*)(GLenum, GLuint);
using RenderbufferStorage = void (APIENTRY*)(GLenum, GLenum, GLsizei, GLsizei);
using FramebufferRenderbuffer = void (APIENTRY*)(GLenum, GLenum, GLenum, GLuint);
using CheckFramebufferStatus = GLenum (APIENTRY*)(GLenum);
using CreateContextAttribs = HGLRC (WINAPI*)(HDC, HGLRC, int const*);

retro_proc_address_t lookup(char const* symbol) {
    auto address = reinterpret_cast<intptr_t>(wglGetProcAddress(symbol));

    // wglGetProcAddress knows nothing about OpenGL 1.1, and reports failure in several ways.
    if (address >= -1 && address <= 3) {
        static HMODULE const library = LoadLibraryW(L"opengl32.dll");
        address = reinterpret_cast<intptr_t>(GetProcAddress(library, symbol));
    }

    return reinterpret_cast<retro_proc_address_t>(address);
}

template <typename F> F gl(char const* symbol) {
    return reinterpret_cast<F>(lookup(symbol));
}

} // namespace

bool HwRender::create(retro_hw_render_callback const& request) {
    bool const core = request.context_type == RETRO_HW_CONTEXT_OPENGL_CORE;
    if (!core && request.context_type != RETRO_HW_CONTEXT_OPENGL) return false; // no GLES, Vulkan or D3D yet

    destroy();
    _callback = request;

    static wchar_t const* const className = L"RewindHwRender";
    WNDCLASSW windowClass{};
    windowClass.style = CS_OWNDC;
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = className;
    RegisterClassW(&windowClass); // fails harmlessly when already registered

    HWND const window = CreateWindowExW(0, className, L"", WS_POPUP, 0, 0, 1, 1, nullptr, nullptr, windowClass.hInstance, nullptr);
    if (window == nullptr) return false;
    _window = window;

    HDC const device = GetDC(window);
    _device = device;

    PIXELFORMATDESCRIPTOR format{};
    format.nSize = sizeof(format);
    format.nVersion = 1;
    format.dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL;
    format.iPixelType = PFD_TYPE_RGBA;
    format.cColorBits = 32;

    HGLRC context = nullptr;

    if (SetPixelFormat(device, ChoosePixelFormat(device, &format), &format)) {
        context = wglCreateContext(device);
    }

    if (context != nullptr && core) {
        // A temporary context is needed to reach the function that creates a modern one.
        wglMakeCurrent(device, context);
        auto const create = reinterpret_cast<CreateContextAttribs>(wglGetProcAddress("wglCreateContextAttribsARB"));
        int const attributes[] = {
            0x2091, request.version_major ? static_cast<int>(request.version_major) : 3,
            0x2092, request.version_major ? static_cast<int>(request.version_minor) : 3,
            0x9126, 0x0001, // core profile
            0
        };
        HGLRC const modern = create ? create(device, nullptr, attributes) : nullptr;
        wglMakeCurrent(nullptr, nullptr);
        wglDeleteContext(context);
        context = modern;
    }

    if (context == nullptr || !wglMakeCurrent(device, context)) {
        if (context) wglDeleteContext(context);
        destroy();
        return false;
    }

    _context = context;
    return true;
}

bool HwRender::resize(unsigned width, unsigned height) {
    if (!active()) return false;
    if (_framebuffer != 0 && width <= _width && height <= _height) return true;

    makeCurrent();
    auto const genFramebuffers = gl<GenObjects>("glGenFramebuffers");
    auto const genRenderbuffers = gl<GenObjects>("glGenRenderbuffers");
    auto const bindFramebuffer = gl<BindObject>("glBindFramebuffer");
    auto const bindRenderbuffer = gl<BindObject>("glBindRenderbuffer");
    auto const storage = gl<RenderbufferStorage>("glRenderbufferStorage");
    auto const attach = gl<FramebufferRenderbuffer>("glFramebufferRenderbuffer");
    auto const status = gl<CheckFramebufferStatus>("glCheckFramebufferStatus");
    if (!genFramebuffers || !genRenderbuffers || !bindFramebuffer || !bindRenderbuffer || !storage || !attach || !status) return false;

    _width = std::max({ width, _width, 1u });
    _height = std::max({ height, _height, 1u });

    // The framebuffer keeps its name when it grows, because the core may remember it.
    if (_framebuffer == 0) {
        genFramebuffers(1, &_framebuffer);
        genRenderbuffers(1, &_color);
        if (_callback.depth) genRenderbuffers(1, &_depth);
    }

    bindFramebuffer(FRAMEBUFFER, _framebuffer);
    bindRenderbuffer(RENDERBUFFER, _color);
    storage(RENDERBUFFER, GL_RGBA8, _width, _height);
    attach(FRAMEBUFFER, COLOR_ATTACHMENT0, RENDERBUFFER, _color);

    if (_callback.depth) {
        bindRenderbuffer(RENDERBUFFER, _depth);
        storage(RENDERBUFFER, _callback.stencil ? DEPTH24_STENCIL8 : DEPTH_COMPONENT24, _width, _height);
        attach(FRAMEBUFFER, _callback.stencil ? DEPTH_STENCIL_ATTACHMENT : DEPTH_ATTACHMENT, RENDERBUFFER, _depth);
    }

    bool const complete = status(FRAMEBUFFER) == FRAMEBUFFER_COMPLETE;
    bindRenderbuffer(RENDERBUFFER, 0);
    bindFramebuffer(FRAMEBUFFER, 0);
    return complete;
}

void HwRender::destroy() {
    if (_context != nullptr) {
        makeCurrent();
        if (_framebuffer != 0) {
            auto const deleteFramebuffers = gl<DeleteObjects>("glDeleteFramebuffers");
            auto const deleteRenderbuffers = gl<DeleteObjects>("glDeleteRenderbuffers");
            if (deleteFramebuffers) deleteFramebuffers(1, &_framebuffer);
            if (deleteRenderbuffers) {
                deleteRenderbuffers(1, &_color);
                if (_depth != 0) deleteRenderbuffers(1, &_depth);
            }
        }
        wglMakeCurrent(nullptr, nullptr);
        wglDeleteContext(static_cast<HGLRC>(_context));
    }

    if (_window != nullptr) {
        if (_device != nullptr) ReleaseDC(static_cast<HWND>(_window), static_cast<HDC>(_device));
        DestroyWindow(static_cast<HWND>(_window));
    }

    _window = _device = _context = nullptr;
    _framebuffer = _color = _depth = _width = _height = 0;
    _callback = {};
}

void HwRender::makeCurrent() {
    if (_context != nullptr) wglMakeCurrent(static_cast<HDC>(_device), static_cast<HGLRC>(_context));
}

retro_proc_address_t HwRender::procAddress(char const* symbol) const {
    return lookup(symbol);
}

bool HwRender::read(unsigned width, unsigned height, std::vector<uint8_t>& pixels) {
    if (_framebuffer == 0 || width == 0 || height == 0 || width > _width || height > _height) return false;

    auto const bindFramebuffer = gl<BindObject>("glBindFramebuffer");
    auto const bindBuffer = gl<BindObject>("glBindBuffer");

    bindFramebuffer(FRAMEBUFFER, _framebuffer);
    // The core may have left state behind that would redirect or distort the copy.
    bindBuffer(PIXEL_PACK_BUFFER, 0);
    glPixelStorei(GL_PACK_ALIGNMENT, 4);
    glPixelStorei(GL_PACK_ROW_LENGTH, 0);
    glPixelStorei(GL_PACK_SKIP_ROWS, 0);
    glPixelStorei(GL_PACK_SKIP_PIXELS, 0);
    glReadBuffer(COLOR_ATTACHMENT0);

    size_t const pitch = static_cast<size_t>(width) * 4;
    pixels.resize(pitch * height);
    glReadPixels(0, 0, width, height, BGRA, GL_UNSIGNED_BYTE, pixels.data());

    // OpenGL's first row is the bottom one.
    if (_callback.bottom_left_origin) {
        _row.resize(pitch);
        for (unsigned y = 0; y < height / 2; y++) {
            uint8_t* const top = pixels.data() + y * pitch;
            uint8_t* const bottom = pixels.data() + (height - 1 - y) * pitch;
            std::memcpy(_row.data(), top, pitch);
            std::memcpy(top, bottom, pitch);
            std::memcpy(bottom, _row.data(), pitch);
        }
    }

    return true;
}

#elif !defined(__ANDROID__) // HwRenderAndroid.cpp; Linux and macOS come later.

bool HwRender::create(retro_hw_render_callback const&) { return false; }
bool HwRender::resize(unsigned, unsigned) { return false; }
void HwRender::destroy() {}
void HwRender::makeCurrent() {}
retro_proc_address_t HwRender::procAddress(char const*) const { return nullptr; }
bool HwRender::read(unsigned, unsigned, std::vector<uint8_t>&) { return false; }

#endif
