// HwRender for Linux (EGL, desktop OpenGL) and macOS (CGL): a context of our own without a window. The core
// draws into our framebuffer and the picture is copied back to memory for the UI, as on Windows.
#if !defined(_WIN32) && !defined(__ANDROID__)

#include "HwRender.h"

#ifdef __APPLE__
#define GL_SILENCE_DEPRECATION // OpenGL is deprecated on macOS but still there, up to 4.1
#include <OpenGL/OpenGL.h>
#include <OpenGL/gl3.h>
#else
#define GL_GLEXT_PROTOTYPES
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GL/gl.h>
#include <GL/glext.h>
#endif

#include <algorithm>
#include <cstring>
#include <dlfcn.h>

// The desktop shows every picture through its own UI.
void HwRender::setScreen(void*) {}
void HwRender::dropScreenSurface() {}
bool HwRender::present(unsigned, unsigned) { return false; }

#ifndef __APPLE__
namespace {

// Mesa can work without any display server; otherwise the default display is used.
EGLDisplay display() {
    static EGLDisplay const value = [] {
        EGLDisplay found = EGL_NO_DISPLAY;
        auto const platform = reinterpret_cast<PFNEGLGETPLATFORMDISPLAYEXTPROC>(eglGetProcAddress("eglGetPlatformDisplayEXT"));
        if (platform != nullptr) found = platform(0x31DD /* EGL_PLATFORM_SURFACELESS_MESA */, EGL_DEFAULT_DISPLAY, nullptr);
        if (found != EGL_NO_DISPLAY && eglInitialize(found, nullptr, nullptr)) return found;
        found = eglGetDisplay(EGL_DEFAULT_DISPLAY);
        return found != EGL_NO_DISPLAY && eglInitialize(found, nullptr, nullptr) ? found : EGL_NO_DISPLAY;
    }();
    return value;
}

} // namespace
#endif

bool HwRender::create(retro_hw_render_callback const& request) {
    bool const core = request.context_type == RETRO_HW_CONTEXT_OPENGL_CORE;
    if (!core && request.context_type != RETRO_HW_CONTEXT_OPENGL) return false; // Vulkan is HwVulkan's

    destroy();
    _callback = request;

#ifdef __APPLE__
    // macOS has two choices: the old 2.1, or a core profile (which gives the newest it has).
    CGLPixelFormatAttribute const attributes[] = {
        kCGLPFAOpenGLProfile,
        static_cast<CGLPixelFormatAttribute>(core ? kCGLOGLPVersion_GL4_Core : kCGLOGLPVersion_Legacy),
        kCGLPFAAccelerated,
        kCGLPFAColorSize, static_cast<CGLPixelFormatAttribute>(24),
        static_cast<CGLPixelFormatAttribute>(0)
    };
    CGLPixelFormatObj format = nullptr;
    GLint count = 0;
    if (CGLChoosePixelFormat(attributes, &format, &count) != kCGLNoError || format == nullptr) return false;
    CGLContextObj context = nullptr;
    CGLError const error = CGLCreateContext(format, nullptr, &context);
    CGLReleasePixelFormat(format);
    if (error != kCGLNoError || CGLSetCurrentContext(context) != kCGLNoError) return false;
    _context = context;
#else
    if (display() == EGL_NO_DISPLAY || !eglBindAPI(EGL_OPENGL_API)) return false;

    EGLint const wanted[] = {
        EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT,
        EGL_SURFACE_TYPE, EGL_PBUFFER_BIT,
        EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8,
        EGL_NONE
    };
    EGLConfig config = nullptr;
    EGLint count = 0;
    if (!eglChooseConfig(display(), wanted, &config, 1, &count) || count == 0) return false;

    EGLint const size[] = { EGL_WIDTH, 1, EGL_HEIGHT, 1, EGL_NONE };
    _window = eglCreatePbufferSurface(display(), config, size);

    EGLint const modern[] = {
        EGL_CONTEXT_MAJOR_VERSION, request.version_major ? static_cast<EGLint>(request.version_major) : 3,
        EGL_CONTEXT_MINOR_VERSION, request.version_major ? static_cast<EGLint>(request.version_minor) : 3,
        EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT,
        EGL_NONE
    };
    EGLint const legacy[] = { EGL_NONE };
    _context = eglCreateContext(display(), config, EGL_NO_CONTEXT, core ? modern : legacy);

    if (_context == EGL_NO_CONTEXT || !eglMakeCurrent(display(), _window, _window, _context)) {
        destroy();
        return false;
    }
#endif
    return true;
}

bool HwRender::resize(unsigned width, unsigned height) {
    if (!active()) return false;
    if (_framebuffer != 0 && width <= _width && height <= _height) return true;

    makeCurrent();
    _width = std::max({ width, _width, 1u });
    _height = std::max({ height, _height, 1u });

    // The framebuffer keeps its name when it grows, because the core may remember it.
    if (_framebuffer == 0) {
        glGenFramebuffers(1, &_framebuffer);
        glGenRenderbuffers(1, &_color);
        if (_callback.depth) glGenRenderbuffers(1, &_depth);
    }

    glBindFramebuffer(GL_FRAMEBUFFER, _framebuffer);
    glBindRenderbuffer(GL_RENDERBUFFER, _color);
    glRenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, _width, _height);
    glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, _color);

    if (_callback.depth) {
        glBindRenderbuffer(GL_RENDERBUFFER, _depth);
        glRenderbufferStorage(GL_RENDERBUFFER, _callback.stencil ? GL_DEPTH24_STENCIL8 : GL_DEPTH_COMPONENT24, _width, _height);
        glFramebufferRenderbuffer(GL_FRAMEBUFFER, _callback.stencil ? GL_DEPTH_STENCIL_ATTACHMENT : GL_DEPTH_ATTACHMENT,
            GL_RENDERBUFFER, _depth);
    }

    bool const complete = glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
    glBindRenderbuffer(GL_RENDERBUFFER, 0);
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
    return complete;
}

void HwRender::destroy() {
    if (_context != nullptr) {
        makeCurrent();
        if (_framebuffer != 0) {
            glDeleteFramebuffers(1, &_framebuffer);
            glDeleteRenderbuffers(1, &_color);
            if (_depth != 0) glDeleteRenderbuffers(1, &_depth);
        }
#ifdef __APPLE__
        CGLSetCurrentContext(nullptr);
        CGLDestroyContext(static_cast<CGLContextObj>(_context));
#else
        eglMakeCurrent(display(), EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
        eglDestroyContext(display(), _context);
#endif
    }
#ifndef __APPLE__
    // The display is left alone: the app's own screens may draw with it.
    if (_window != nullptr) eglDestroySurface(display(), _window);
#endif

    _window = _device = _context = nullptr;
    _framebuffer = _color = _depth = _width = _height = 0;
    _callback = {};
}

void HwRender::makeCurrent() {
    if (_context == nullptr) return;
#ifdef __APPLE__
    CGLSetCurrentContext(static_cast<CGLContextObj>(_context));
#else
    eglBindAPI(EGL_OPENGL_API);
    eglMakeCurrent(display(), _window, _window, _context);
#endif
}

retro_proc_address_t HwRender::procAddress(char const* symbol) const {
    void* address = dlsym(RTLD_DEFAULT, symbol);
#ifndef __APPLE__
    if (address == nullptr) return reinterpret_cast<retro_proc_address_t>(eglGetProcAddress(symbol));
#endif
    return reinterpret_cast<retro_proc_address_t>(address);
}

bool HwRender::read(unsigned width, unsigned height, std::vector<uint8_t>& pixels) {
    if (_framebuffer == 0 || width == 0 || height == 0 || width > _width || height > _height) return false;

    glBindFramebuffer(GL_FRAMEBUFFER, _framebuffer);
    // The core may have left state behind that would redirect or distort the copy.
    glBindBuffer(GL_PIXEL_PACK_BUFFER, 0);
    glPixelStorei(GL_PACK_ALIGNMENT, 4);
    glPixelStorei(GL_PACK_ROW_LENGTH, 0);
    glPixelStorei(GL_PACK_SKIP_ROWS, 0);
    glPixelStorei(GL_PACK_SKIP_PIXELS, 0);
    glReadBuffer(GL_COLOR_ATTACHMENT0);

    size_t const pitch = static_cast<size_t>(width) * 4;
    pixels.resize(pitch * height);
    glReadPixels(0, 0, width, height, GL_BGRA, GL_UNSIGNED_BYTE, pixels.data());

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

#endif
