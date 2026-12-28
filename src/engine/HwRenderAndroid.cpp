// HwRender for phones: an OpenGL ES 3 context of our own, without a window.
#ifdef __ANDROID__

#include "HwRender.h"

#include <EGL/egl.h>
#include <GLES3/gl3.h>
#include <android/native_window.h>

#include <algorithm>
#include <cstring>
#include <dlfcn.h>
#include <utility>

namespace {

EGLDisplay display() {
    static EGLDisplay const value = [] {
        EGLDisplay const found = eglGetDisplay(EGL_DEFAULT_DISPLAY);
        return found != EGL_NO_DISPLAY && eglInitialize(found, nullptr, nullptr) ? found : EGL_NO_DISPLAY;
    }();
    return value;
}

} // namespace

bool HwRender::create(retro_hw_render_callback const& request) {
    // Only OpenGL ES. A core that also has a desktop or Vulkan renderer is refused those and offers this.
    if (request.context_type != RETRO_HW_CONTEXT_OPENGLES2 && request.context_type != RETRO_HW_CONTEXT_OPENGLES3 &&
        request.context_type != RETRO_HW_CONTEXT_OPENGLES_VERSION) {
        return false;
    }

    destroy();
    _callback = request;
    if (display() == EGL_NO_DISPLAY) return false;

    EGLint const wanted[] = {
        EGL_RENDERABLE_TYPE, 0x0040, // EGL_OPENGL_ES3_BIT
        EGL_SURFACE_TYPE, EGL_PBUFFER_BIT | EGL_WINDOW_BIT,
        EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_ALPHA_SIZE, 8,
        EGL_NONE
    };
    EGLConfig config = nullptr;
    EGLint count = 0;
    if (!eglChooseConfig(display(), wanted, &config, 1, &count) || count == 0) return false;

    _device = config; // kept to make the window surface with

    // The core draws into our own framebuffer, so this surface only has to exist.
    EGLint const size[] = { EGL_WIDTH, 1, EGL_HEIGHT, 1, EGL_NONE };
    _window = eglCreatePbufferSurface(display(), config, size);

    EGLint const version[] = { EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE };
    _context = eglCreateContext(display(), config, EGL_NO_CONTEXT, version);

    if (_window == EGL_NO_SURFACE || _context == EGL_NO_CONTEXT || !eglMakeCurrent(display(), _window, _window, _context)) {
        destroy();
        return false;
    }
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
    dropScreenSurface();
    if (_context != nullptr) {
        makeCurrent();
        if (_framebuffer != 0) {
            glDeleteFramebuffers(1, &_framebuffer);
            glDeleteRenderbuffers(1, &_color);
            if (_depth != 0) glDeleteRenderbuffers(1, &_depth);
        }
        eglMakeCurrent(display(), EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
        eglDestroyContext(display(), _context);
    }
    // The display is left alone: the app's own screens draw with it.
    if (_window != nullptr) eglDestroySurface(display(), _window);

    _window = _device = _context = nullptr;
    _framebuffer = _color = _depth = _width = _height = 0;
    _callback = {};
}

void HwRender::makeCurrent() {
    if (_context == nullptr) return;
    EGLSurface const surface = _screenSurface != nullptr ? _screenSurface : _window;
    eglMakeCurrent(display(), surface, surface, _context);
}

void HwRender::dropScreenSurface() {
    if (_screenSurface == nullptr) return;
    eglMakeCurrent(display(), _window, _window, _context);
    eglDestroySurface(display(), _screenSurface);
    _screenSurface = nullptr;
}

void HwRender::setScreen(void* window) {
    dropScreenSurface();
    if (_screen != nullptr) ANativeWindow_release(static_cast<ANativeWindow*>(_screen));
    _screen = window;
}

bool HwRender::present(unsigned width, unsigned height) {
    if (!hasScreen() || _framebuffer == 0 || width == 0 || height == 0 || width > _width || height > _height) return false;

    if (_screenSurface == nullptr) {
        EGLSurface const made = eglCreateWindowSurface(display(), _device, static_cast<ANativeWindow*>(_screen), nullptr);
        if (made == EGL_NO_SURFACE) return false;
        _screenSurface = made;
        makeCurrent();
        eglSwapInterval(display(), 0); // the sound sets the pace, not the display
    }
    makeCurrent();

    EGLint screenWidth = 0, screenHeight = 0;
    eglQuerySurface(display(), _screenSurface, EGL_WIDTH, &screenWidth);
    eglQuerySurface(display(), _screenSurface, EGL_HEIGHT, &screenHeight);

    // The core expects to find its own state again.
    GLint read = 0, draw = 0;
    glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &read);
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &draw);
    GLboolean const scissor = glIsEnabled(GL_SCISSOR_TEST);
    if (scissor) glDisable(GL_SCISSOR_TEST);

    glBindFramebuffer(GL_READ_FRAMEBUFFER, _framebuffer);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, 0);
    // A window's first row is the bottom one, like OpenGL's: a top-row-first picture is turned over.
    bool const upright = _callback.bottom_left_origin;
    glBlitFramebuffer(0, 0, width, height, 0, upright ? 0 : screenHeight, screenWidth, upright ? screenHeight : 0,
        GL_COLOR_BUFFER_BIT, GL_LINEAR);
    bool const shown = eglSwapBuffers(display(), _screenSurface) == EGL_TRUE;

    glBindFramebuffer(GL_READ_FRAMEBUFFER, read);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, draw);
    if (scissor) glEnable(GL_SCISSOR_TEST);
    return shown;
}

retro_proc_address_t HwRender::procAddress(char const* symbol) const {
    // eglGetProcAddress does not promise the core functions of OpenGL ES.
    static void* const library = dlopen("libGLESv3.so", RTLD_NOW);
    void* address = library != nullptr ? dlsym(library, symbol) : nullptr;
    if (address != nullptr) return reinterpret_cast<retro_proc_address_t>(address);
    return reinterpret_cast<retro_proc_address_t>(eglGetProcAddress(symbol));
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
    glReadPixels(0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pixels.data());

    // OpenGL ES gives RGBA; the rest of Rewind expects XRGB8888, which is BGRA in memory.
    for (size_t i = 0; i < pixels.size(); i += 4) std::swap(pixels[i], pixels[i + 2]);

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
