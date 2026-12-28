// Vulkan for cores that draw with it. The instance and device are ours (or made the way the core asks), the
// core renders into images of its own and hands one over each frame. Without a window the picture is copied back
// to memory, as with OpenGL; on Android it can go straight onto the window through a swapchain.
//
// The Vulkan library is loaded at run time, so the engine starts on machines that have none.
// On macOS this needs MoltenVK (libvulkan or libMoltenVK) beside the app or installed.
#pragma once

#include <lrcpp/libretro.h>

#include <cstdint>
#include <mutex>
#include <vector>

#include "LibretroVulkan.h"

class HwVulkan {
public:
    HwVulkan() = default;
    HwVulkan(HwVulkan const&) = delete;
    HwVulkan& operator=(HwVulkan const&) = delete;
    ~HwVulkan();

    // Whether this machine has a usable Vulkan driver.
    static bool available();

    // Answers RETRO_ENVIRONMENT_SET_HW_RENDER. The device is made later, by start().
    bool request(retro_hw_render_callback const& callback);
    void setNegotiation(retro_hw_render_context_negotiation_interface const* negotiation);
    // Makes the instance and device. Call after the game has loaded, before context_reset.
    bool start();
    void destroy();

    bool requested() const { return _requested; }
    bool active() const { return _device != VK_NULL_HANDLE; }
    retro_hw_render_interface const* interface() const {
        return active() ? reinterpret_cast<retro_hw_render_interface const*>(&_interface) : nullptr;
    }

    void contextReset() const { if (_callback.context_reset) _callback.context_reset(); }
    void contextDestroy() const { if (_callback.context_destroy) _callback.context_destroy(); }

    // Takes over a reference to an ANativeWindow (null: none). Android only.
    void setScreen(void* window);
    bool hasScreen() const { return _screen != nullptr && active(); }

    // Draws the core's current picture onto the window. False when there is none to draw on.
    bool present(unsigned width, unsigned height);
    // Copies the picture into `pixels` as XRGB8888, top row first.
    bool read(unsigned width, unsigned height, std::vector<uint8_t>& pixels);
    // Submits whatever the core handed over that no picture used (a duplicated frame, say).
    void flush();

private:
    struct Functions;

    bool createInstance();
    bool createDevice();
    bool pickDevice();
    bool createOwnDevice();
    bool loadDeviceFunctions();
    bool prepare();
    bool resizeCopy(unsigned width, unsigned height, VkFormat format);
    bool ensureSwapchain();
    void dropSwapchain();
    void dropSurface();
    uint32_t memoryType(uint32_t bits, VkMemoryPropertyFlags flags) const;
    void barrier(VkImage image, VkImageSubresourceRange const& range, VkImageLayout from, VkImageLayout to,
        uint32_t fromQueue = VK_QUEUE_FAMILY_IGNORED, uint32_t toQueue = VK_QUEUE_FAMILY_IGNORED);
    void blitSource(VkImage target, VkImageLayout targetLayout, unsigned width, unsigned height, unsigned toWidth,
        unsigned toHeight, VkFilter filter);
    bool submit(bool record, VkSemaphore wait, VkSemaphore signal);

    static void setImage(void* handle, retro_vulkan_image const* image, uint32_t count, VkSemaphore const* semaphores,
        uint32_t queueFamily);
    static uint32_t syncIndex(void* handle);
    static uint32_t syncIndexMask(void* handle);
    static void setCommandBuffers(void* handle, uint32_t count, VkCommandBuffer const* buffers);
    static void waitSyncIndex(void* handle);
    static void lockQueue(void* handle);
    static void unlockQueue(void* handle);
    static void setSignalSemaphore(void* handle, VkSemaphore semaphore);

    bool _requested = false;
    retro_hw_render_callback _callback{};
    retro_hw_render_context_negotiation_interface_vulkan const* _negotiation = nullptr;
    retro_hw_render_interface_vulkan _interface{};

    Functions* _vk = nullptr;
    VkInstance _instance = VK_NULL_HANDLE;
    VkPhysicalDevice _gpu = VK_NULL_HANDLE;
    VkDevice _device = VK_NULL_HANDLE;
    VkQueue _queue = VK_NULL_HANDLE;
    uint32_t _family = 0;
    std::mutex _queueLock; // the core may submit from its own threads

    VkCommandPool _pool = VK_NULL_HANDLE;
    VkCommandBuffer _commands = VK_NULL_HANDLE;
    VkFence _fence = VK_NULL_HANDLE;

    // What the core handed over.
    retro_vulkan_image _image{};
    bool _hasImage = false;
    uint32_t _imageFamily = VK_QUEUE_FAMILY_IGNORED;
    std::vector<VkSemaphore> _waits;
    std::vector<VkCommandBuffer> _coreCommands;
    VkSemaphore _signal = VK_NULL_HANDLE;

    // The copy back to memory: an image in our own format, then a buffer the CPU can read.
    VkImage _copy = VK_NULL_HANDLE;
    VkDeviceMemory _copyMemory = VK_NULL_HANDLE;
    VkBuffer _buffer = VK_NULL_HANDLE;
    VkDeviceMemory _bufferMemory = VK_NULL_HANDLE;
    void* _mapped = nullptr;
    unsigned _copyWidth = 0;
    unsigned _copyHeight = 0;
    VkFormat _copyFormat = VK_FORMAT_UNDEFINED;

    // The window (Android).
    void* _screen = nullptr; // ANativeWindow
    VkSurfaceKHR _surface = VK_NULL_HANDLE;
    VkSwapchainKHR _swapchain = VK_NULL_HANDLE;
    VkExtent2D _extent{};
    std::vector<VkImage> _swapImages;
    VkSemaphore _acquired = VK_NULL_HANDLE;
    std::vector<VkSemaphore> _finished; // one per swapchain image
};
