#include "HwVulkan.h"

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#else
#include <dlfcn.h>
#endif
#ifdef __ANDROID__
#include <android/native_window.h>
#endif

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <string>

#define GLOBAL_FUNCTIONS(X) X(vkCreateInstance) X(vkEnumerateInstanceExtensionProperties)
#define INSTANCE_FUNCTIONS(X) \
    X(vkDestroyInstance) X(vkEnumeratePhysicalDevices) X(vkGetPhysicalDeviceProperties) \
    X(vkGetPhysicalDeviceQueueFamilyProperties) X(vkGetPhysicalDeviceMemoryProperties) X(vkGetPhysicalDeviceFeatures) \
    X(vkEnumerateDeviceExtensionProperties) X(vkCreateDevice) X(vkGetDeviceProcAddr)
#define DEVICE_FUNCTIONS(X) \
    X(vkDestroyDevice) X(vkGetDeviceQueue) X(vkDeviceWaitIdle) X(vkQueueSubmit) \
    X(vkCreateCommandPool) X(vkDestroyCommandPool) X(vkAllocateCommandBuffers) X(vkBeginCommandBuffer) X(vkEndCommandBuffer) \
    X(vkCreateFence) X(vkDestroyFence) X(vkWaitForFences) X(vkResetFences) X(vkCreateSemaphore) X(vkDestroySemaphore) \
    X(vkCreateImage) X(vkDestroyImage) X(vkGetImageMemoryRequirements) X(vkBindImageMemory) \
    X(vkCreateBuffer) X(vkDestroyBuffer) X(vkGetBufferMemoryRequirements) X(vkBindBufferMemory) \
    X(vkAllocateMemory) X(vkFreeMemory) X(vkMapMemory) \
    X(vkCmdPipelineBarrier) X(vkCmdBlitImage) X(vkCmdCopyImageToBuffer)

#define DECLARE(name) PFN_##name name = nullptr;

struct HwVulkan::Functions {
    PFN_vkGetInstanceProcAddr vkGetInstanceProcAddr = nullptr;
    GLOBAL_FUNCTIONS(DECLARE)
    INSTANCE_FUNCTIONS(DECLARE)
    DEVICE_FUNCTIONS(DECLARE)
    // Only for a window.
    PFN_vkDestroySurfaceKHR vkDestroySurfaceKHR = nullptr;
    PFN_vkGetPhysicalDeviceSurfaceCapabilitiesKHR vkGetPhysicalDeviceSurfaceCapabilitiesKHR = nullptr;
    PFN_vkGetPhysicalDeviceSurfaceFormatsKHR vkGetPhysicalDeviceSurfaceFormatsKHR = nullptr;
    PFN_vkGetPhysicalDeviceSurfacePresentModesKHR vkGetPhysicalDeviceSurfacePresentModesKHR = nullptr;
    PFN_vkCreateSwapchainKHR vkCreateSwapchainKHR = nullptr;
    PFN_vkDestroySwapchainKHR vkDestroySwapchainKHR = nullptr;
    PFN_vkGetSwapchainImagesKHR vkGetSwapchainImagesKHR = nullptr;
    PFN_vkAcquireNextImageKHR vkAcquireNextImageKHR = nullptr;
    PFN_vkQueuePresentKHR vkQueuePresentKHR = nullptr;
#ifdef __ANDROID__
    PFN_vkCreateAndroidSurfaceKHR vkCreateAndroidSurfaceKHR = nullptr;
#endif
};

#undef DECLARE

namespace {

PFN_vkGetInstanceProcAddr loader() {
    static PFN_vkGetInstanceProcAddr const found = []() -> PFN_vkGetInstanceProcAddr {
#ifdef _WIN32
        HMODULE const library = LoadLibraryW(L"vulkan-1.dll");
        return library ? reinterpret_cast<PFN_vkGetInstanceProcAddr>(GetProcAddress(library, "vkGetInstanceProcAddr")) : nullptr;
#else
#ifdef __APPLE__
        char const* const names[] = { "libvulkan.1.dylib", "@loader_path/libvulkan.1.dylib", "@loader_path/libMoltenVK.dylib",
            "libMoltenVK.dylib", "/usr/local/lib/libvulkan.1.dylib", "/opt/homebrew/lib/libvulkan.1.dylib" };
#elif defined(__ANDROID__)
        char const* const names[] = { "libvulkan.so" };
#else
        char const* const names[] = { "libvulkan.so.1", "libvulkan.so" };
#endif
        for (char const* name : names) {
            if (void* const library = dlopen(name, RTLD_NOW | RTLD_LOCAL)) {
                return reinterpret_cast<PFN_vkGetInstanceProcAddr>(dlsym(library, "vkGetInstanceProcAddr"));
            }
        }
        return nullptr;
#endif
    }();
    return found;
}

bool has(std::vector<VkExtensionProperties> const& extensions, char const* name) {
    return std::any_of(extensions.begin(), extensions.end(),
        [name](VkExtensionProperties const& e) { return std::strcmp(e.extensionName, name) == 0; });
}

VkImageSubresourceRange const wholeImage{ VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 };

} // namespace

HwVulkan::~HwVulkan() {
    destroy();
    setScreen(nullptr);
}

bool HwVulkan::available() {
    static bool const found = [] {
        HwVulkan probe;
        return probe.createInstance() && probe.pickDevice();
    }();
    return found;
}

bool HwVulkan::request(retro_hw_render_callback const& callback) {
    if (!available()) return false;
    _callback = callback;
    _requested = true;
    return true;
}

void HwVulkan::setNegotiation(retro_hw_render_context_negotiation_interface const* negotiation) {
    _negotiation = negotiation != nullptr && negotiation->interface_type == RETRO_HW_RENDER_CONTEXT_NEGOTIATION_INTERFACE_VULKAN
        ? reinterpret_cast<retro_hw_render_context_negotiation_interface_vulkan const*>(negotiation) : nullptr;
}

bool HwVulkan::createInstance() {
    PFN_vkGetInstanceProcAddr const get = loader();
    if (get == nullptr) return false;
    _vk = new Functions();
    _vk->vkGetInstanceProcAddr = get;

#define LOAD(name) _vk->name = reinterpret_cast<PFN_##name>(get(VK_NULL_HANDLE, #name)); if (!_vk->name) return false;
    GLOBAL_FUNCTIONS(LOAD)
#undef LOAD

    uint32_t count = 0;
    _vk->vkEnumerateInstanceExtensionProperties(nullptr, &count, nullptr);
    std::vector<VkExtensionProperties> offered(count);
    _vk->vkEnumerateInstanceExtensionProperties(nullptr, &count, offered.data());

    std::vector<char const*> extensions;
    VkInstanceCreateFlags flags = 0;
    // MoltenVK is a "portability" driver: it only shows up when asked for.
    if (has(offered, "VK_KHR_portability_enumeration")) {
        extensions.push_back("VK_KHR_portability_enumeration");
        flags |= 0x00000001; // VK_INSTANCE_CREATE_ENUMERATE_PORTABILITY_BIT_KHR
    }
    if (has(offered, "VK_KHR_get_physical_device_properties2")) extensions.push_back("VK_KHR_get_physical_device_properties2");
#ifdef __ANDROID__
    extensions.push_back(VK_KHR_SURFACE_EXTENSION_NAME);
    extensions.push_back(VK_KHR_ANDROID_SURFACE_EXTENSION_NAME);
#endif

    VkApplicationInfo app{ VK_STRUCTURE_TYPE_APPLICATION_INFO };
    app.pApplicationName = "Rewind";
    app.pEngineName = "Rewind";
    app.apiVersion = VK_MAKE_VERSION(1, 1, 0);
    if (_negotiation != nullptr && _negotiation->get_application_info != nullptr) {
        if (VkApplicationInfo const* wanted = _negotiation->get_application_info()) {
            app = *wanted;
            app.apiVersion = std::max(app.apiVersion, static_cast<uint32_t>(VK_MAKE_VERSION(1, 1, 0)));
        }
    }

    VkInstanceCreateInfo info{ VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO };
    info.flags = flags;
    info.pApplicationInfo = &app;
    info.enabledExtensionCount = static_cast<uint32_t>(extensions.size());
    info.ppEnabledExtensionNames = extensions.data();
    if (_vk->vkCreateInstance(&info, nullptr, &_instance) != VK_SUCCESS) {
        _instance = VK_NULL_HANDLE;
        return false;
    }

#define LOAD(name) _vk->name = reinterpret_cast<PFN_##name>(get(_instance, #name)); if (!_vk->name) return false;
    INSTANCE_FUNCTIONS(LOAD)
#undef LOAD
#define LOAD(name) _vk->name = reinterpret_cast<PFN_##name>(get(_instance, #name));
    LOAD(vkDestroySurfaceKHR)
    LOAD(vkGetPhysicalDeviceSurfaceCapabilitiesKHR)
    LOAD(vkGetPhysicalDeviceSurfaceFormatsKHR)
    LOAD(vkGetPhysicalDeviceSurfacePresentModesKHR)
#ifdef __ANDROID__
    LOAD(vkCreateAndroidSurfaceKHR)
#endif
#undef LOAD
    return true;
}

// The fastest kind of GPU that can draw.
bool HwVulkan::pickDevice() {
    uint32_t count = 0;
    _vk->vkEnumeratePhysicalDevices(_instance, &count, nullptr);
    std::vector<VkPhysicalDevice> devices(count);
    _vk->vkEnumeratePhysicalDevices(_instance, &count, devices.data());

    int best = -1;
    for (VkPhysicalDevice const device : devices) {
        VkPhysicalDeviceProperties properties{};
        _vk->vkGetPhysicalDeviceProperties(device, &properties);
        int const rank = properties.deviceType == VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU ? 3
            : properties.deviceType == VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU ? 2
            : properties.deviceType == VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU ? 1 : 0;

        uint32_t families = 0;
        _vk->vkGetPhysicalDeviceQueueFamilyProperties(device, &families, nullptr);
        std::vector<VkQueueFamilyProperties> list(families);
        _vk->vkGetPhysicalDeviceQueueFamilyProperties(device, &families, list.data());

        for (uint32_t i = 0; i < families; i++) {
            VkQueueFlags const needed = VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_COMPUTE_BIT;
            if ((list[i].queueFlags & needed) == needed && rank > best) {
                best = rank;
                _gpu = device;
                _family = i;
                break;
            }
        }
    }
    return best >= 0;
}

bool HwVulkan::createOwnDevice() {
    uint32_t count = 0;
    _vk->vkEnumerateDeviceExtensionProperties(_gpu, nullptr, &count, nullptr);
    std::vector<VkExtensionProperties> offered(count);
    _vk->vkEnumerateDeviceExtensionProperties(_gpu, nullptr, &count, offered.data());

    std::vector<char const*> extensions;
    if (has(offered, "VK_KHR_portability_subset")) extensions.push_back("VK_KHR_portability_subset");
#ifdef __ANDROID__
    extensions.push_back(VK_KHR_SWAPCHAIN_EXTENSION_NAME);
#endif

    VkPhysicalDeviceFeatures features{};
    _vk->vkGetPhysicalDeviceFeatures(_gpu, &features);
    features.robustBufferAccess = VK_FALSE; // costs speed

    float const priority = 1.0f;
    VkDeviceQueueCreateInfo queue{ VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO };
    queue.queueFamilyIndex = _family;
    queue.queueCount = 1;
    queue.pQueuePriorities = &priority;

    VkDeviceCreateInfo info{ VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO };
    info.queueCreateInfoCount = 1;
    info.pQueueCreateInfos = &queue;
    info.enabledExtensionCount = static_cast<uint32_t>(extensions.size());
    info.ppEnabledExtensionNames = extensions.data();
    info.pEnabledFeatures = &features;
    if (_vk->vkCreateDevice(_gpu, &info, nullptr, &_device) != VK_SUCCESS) {
        _device = VK_NULL_HANDLE;
        return false;
    }
    return true;
}

bool HwVulkan::createDevice() {
    // Some cores need a device made their way (extensions and features only they know about).
    if (_negotiation != nullptr && _negotiation->create_device != nullptr) {
        char const* wanted[] = { "VK_KHR_swapchain" };
#ifdef __ANDROID__
        unsigned const extensions = 1;
#else
        unsigned const extensions = 0;
#endif
        VkPhysicalDeviceFeatures features{};
        retro_vulkan_context made{};
        if (_negotiation->create_device(&made, _instance, _gpu, _surface, _vk->vkGetInstanceProcAddr, wanted, extensions,
                nullptr, 0, &features) && made.device != VK_NULL_HANDLE) {
            _gpu = made.gpu;
            _device = made.device;
            _queue = made.queue;
            _family = made.queue_family_index;
            return true;
        }
    }

    if (!createOwnDevice()) return false;
    _queue = VK_NULL_HANDLE; // fetched once the functions are there
    return true;
}

bool HwVulkan::loadDeviceFunctions() {
#define LOAD(name) _vk->name = reinterpret_cast<PFN_##name>(_vk->vkGetDeviceProcAddr(_device, #name)); if (!_vk->name) return false;
    DEVICE_FUNCTIONS(LOAD)
#undef LOAD
#define LOAD(name) _vk->name = reinterpret_cast<PFN_##name>(_vk->vkGetDeviceProcAddr(_device, #name));
    LOAD(vkCreateSwapchainKHR)
    LOAD(vkDestroySwapchainKHR)
    LOAD(vkGetSwapchainImagesKHR)
    LOAD(vkAcquireNextImageKHR)
    LOAD(vkQueuePresentKHR)
#undef LOAD
    return true;
}

// Our own command buffer and fence.
bool HwVulkan::prepare() {
    VkCommandPoolCreateInfo pool{ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO };
    pool.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
    pool.queueFamilyIndex = _family;
    if (_vk->vkCreateCommandPool(_device, &pool, nullptr, &_pool) != VK_SUCCESS) return false;

    VkCommandBufferAllocateInfo buffers{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO };
    buffers.commandPool = _pool;
    buffers.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
    buffers.commandBufferCount = 1;
    if (_vk->vkAllocateCommandBuffers(_device, &buffers, &_commands) != VK_SUCCESS) return false;

    VkFenceCreateInfo fence{ VK_STRUCTURE_TYPE_FENCE_CREATE_INFO };
    return _vk->vkCreateFence(_device, &fence, nullptr, &_fence) == VK_SUCCESS;
}

bool HwVulkan::start() {
    if (!_requested) return false;
    if (active()) return true;
    if (!createInstance() || !pickDevice()) {
        destroy();
        return false;
    }

#ifdef __ANDROID__
    if (_screen != nullptr) {
        VkAndroidSurfaceCreateInfoKHR surface{ VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR };
        surface.window = static_cast<ANativeWindow*>(_screen);
        if (_vk->vkCreateAndroidSurfaceKHR(_instance, &surface, nullptr, &_surface) != VK_SUCCESS) _surface = VK_NULL_HANDLE;
    }
#endif

    if (!createDevice() || !loadDeviceFunctions()) {
        destroy();
        return false;
    }
    if (_queue == VK_NULL_HANDLE) _vk->vkGetDeviceQueue(_device, _family, 0, &_queue);
    if (!prepare()) {
        destroy();
        return false;
    }

    _interface = {};
    _interface.interface_type = RETRO_HW_RENDER_INTERFACE_VULKAN;
    _interface.interface_version = REWIND_VULKAN_INTERFACE_VERSION;
    _interface.handle = this;
    _interface.instance = _instance;
    _interface.gpu = _gpu;
    _interface.device = _device;
    _interface.get_device_proc_addr = _vk->vkGetDeviceProcAddr;
    _interface.get_instance_proc_addr = _vk->vkGetInstanceProcAddr;
    _interface.queue = _queue;
    _interface.queue_index = _family;
    _interface.set_image = setImage;
    _interface.get_sync_index = syncIndex;
    _interface.get_sync_index_mask = syncIndexMask;
    _interface.set_command_buffers = setCommandBuffers;
    _interface.wait_sync_index = waitSyncIndex;
    _interface.lock_queue = lockQueue;
    _interface.unlock_queue = unlockQueue;
    _interface.set_signal_semaphore = setSignalSemaphore;
    return true;
}

void HwVulkan::destroy() {
    if (_device != VK_NULL_HANDLE && _vk->vkDeviceWaitIdle != nullptr) {
        _vk->vkDeviceWaitIdle(_device);
        dropSwapchain();
        if (_copy) _vk->vkDestroyImage(_device, _copy, nullptr);
        if (_copyMemory) _vk->vkFreeMemory(_device, _copyMemory, nullptr);
        if (_buffer) _vk->vkDestroyBuffer(_device, _buffer, nullptr);
        if (_bufferMemory) _vk->vkFreeMemory(_device, _bufferMemory, nullptr);
        if (_fence) _vk->vkDestroyFence(_device, _fence, nullptr);
        if (_pool) _vk->vkDestroyCommandPool(_device, _pool, nullptr);
        // The core lets go of what it keeps beside the device; the device itself is ours to destroy.
        if (_negotiation != nullptr && _negotiation->destroy_device != nullptr) _negotiation->destroy_device();
        _vk->vkDestroyDevice(_device, nullptr);
    }
    dropSurface();
    if (_instance != VK_NULL_HANDLE && _vk->vkDestroyInstance != nullptr) _vk->vkDestroyInstance(_instance, nullptr);
    delete _vk;

    _vk = nullptr;
    _instance = VK_NULL_HANDLE;
    _gpu = VK_NULL_HANDLE;
    _device = VK_NULL_HANDLE;
    _queue = VK_NULL_HANDLE;
    _pool = VK_NULL_HANDLE;
    _commands = VK_NULL_HANDLE;
    _fence = VK_NULL_HANDLE;
    _copy = VK_NULL_HANDLE;
    _copyMemory = VK_NULL_HANDLE;
    _buffer = VK_NULL_HANDLE;
    _bufferMemory = VK_NULL_HANDLE;
    _mapped = nullptr;
    _copyWidth = _copyHeight = 0;
    _copyFormat = VK_FORMAT_UNDEFINED;
    _hasImage = false;
    _waits.clear();
    _coreCommands.clear();
    _signal = VK_NULL_HANDLE;
    _interface = {};
    _negotiation = nullptr;
    _callback = {};
    _requested = false;
}

// ---- What the core calls ----------------------------------------------------

void HwVulkan::setImage(void* handle, retro_vulkan_image const* image, uint32_t count, VkSemaphore const* semaphores,
    uint32_t queueFamily) {
    HwVulkan* const self = static_cast<HwVulkan*>(handle);
    self->_hasImage = image != nullptr;
    if (image != nullptr) self->_image = *image;
    self->_waits.assign(semaphores, semaphores + (semaphores != nullptr ? count : 0));
    self->_imageFamily = queueFamily;
}

// One frame in flight: every picture is waited for before the next one starts.
uint32_t HwVulkan::syncIndex(void*) { return 0; }
uint32_t HwVulkan::syncIndexMask(void*) { return 1; }

void HwVulkan::setCommandBuffers(void* handle, uint32_t count, VkCommandBuffer const* buffers) {
    static_cast<HwVulkan*>(handle)->_coreCommands.assign(buffers, buffers + count);
}

void HwVulkan::waitSyncIndex(void*) {} // submit() already waited
void HwVulkan::lockQueue(void* handle) { static_cast<HwVulkan*>(handle)->_queueLock.lock(); }
void HwVulkan::unlockQueue(void* handle) { static_cast<HwVulkan*>(handle)->_queueLock.unlock(); }

void HwVulkan::setSignalSemaphore(void* handle, VkSemaphore semaphore) {
    static_cast<HwVulkan*>(handle)->_signal = semaphore;
}

// ---- Submitting -------------------------------------------------------------

// Sends the core's command buffers and (when `record`) ours, and waits until the GPU has done them.
bool HwVulkan::submit(bool record, VkSemaphore wait, VkSemaphore signal) {
    if (record && _vk->vkEndCommandBuffer(_commands) != VK_SUCCESS) return false;

    std::vector<VkCommandBuffer> buffers = _coreCommands;
    if (record) buffers.push_back(_commands);
    std::vector<VkSemaphore> waits = _waits;
    if (wait != VK_NULL_HANDLE) waits.push_back(wait);
    std::vector<VkPipelineStageFlags> const stages(waits.size(), VK_PIPELINE_STAGE_ALL_COMMANDS_BIT);
    std::vector<VkSemaphore> signals;
    if (_signal != VK_NULL_HANDLE) signals.push_back(_signal);
    if (signal != VK_NULL_HANDLE) signals.push_back(signal);

    _coreCommands.clear();
    _waits.clear(); // a semaphore is waited for once
    _signal = VK_NULL_HANDLE;
    if (buffers.empty() && waits.empty() && signals.empty()) return true;

    VkSubmitInfo info{ VK_STRUCTURE_TYPE_SUBMIT_INFO };
    info.waitSemaphoreCount = static_cast<uint32_t>(waits.size());
    info.pWaitSemaphores = waits.data();
    info.pWaitDstStageMask = stages.data();
    info.commandBufferCount = static_cast<uint32_t>(buffers.size());
    info.pCommandBuffers = buffers.data();
    info.signalSemaphoreCount = static_cast<uint32_t>(signals.size());
    info.pSignalSemaphores = signals.data();

    {
        std::lock_guard<std::mutex> lock(_queueLock);
        if (_vk->vkQueueSubmit(_queue, 1, &info, _fence) != VK_SUCCESS) return false;
    }
    bool const done = _vk->vkWaitForFences(_device, 1, &_fence, VK_TRUE, 2000000000ull) == VK_SUCCESS;
    _vk->vkResetFences(_device, 1, &_fence);
    return done;
}

void HwVulkan::flush() {
    if (active() && (!_coreCommands.empty() || _signal != VK_NULL_HANDLE)) submit(false, VK_NULL_HANDLE, VK_NULL_HANDLE);
}

void HwVulkan::barrier(VkImage image, VkImageSubresourceRange const& range, VkImageLayout from, VkImageLayout to,
    uint32_t fromQueue, uint32_t toQueue) {
    VkImageMemoryBarrier info{ VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER };
    info.srcAccessMask = VK_ACCESS_MEMORY_WRITE_BIT;
    info.dstAccessMask = VK_ACCESS_MEMORY_READ_BIT | VK_ACCESS_MEMORY_WRITE_BIT;
    info.oldLayout = from;
    info.newLayout = to;
    info.srcQueueFamilyIndex = fromQueue;
    info.dstQueueFamilyIndex = toQueue;
    info.image = image;
    info.subresourceRange = range;
    _vk->vkCmdPipelineBarrier(_commands, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, 0,
        0, nullptr, 0, nullptr, 1, &info);
}

// Records a scaled copy of the core's picture into `target`, leaving the core's image as it was.
void HwVulkan::blitSource(VkImage target, VkImageLayout targetLayout, unsigned width, unsigned height, unsigned toWidth,
    unsigned toHeight, VkFilter filter) {
    VkImage const source = _image.create_info.image;
    VkImageSubresourceRange range = _image.create_info.subresourceRange;
    range.levelCount = 1;
    range.layerCount = 1;

    bool const moved = _imageFamily != VK_QUEUE_FAMILY_IGNORED && _imageFamily != _family;
    barrier(source, range, _image.image_layout, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
        moved ? _imageFamily : VK_QUEUE_FAMILY_IGNORED, moved ? _family : VK_QUEUE_FAMILY_IGNORED);

    VkImageBlit region{};
    region.srcSubresource = { VK_IMAGE_ASPECT_COLOR_BIT, range.baseMipLevel, range.baseArrayLayer, 1 };
    region.srcOffsets[1] = { static_cast<int32_t>(width), static_cast<int32_t>(height), 1 };
    region.dstSubresource = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 };
    region.dstOffsets[1] = { static_cast<int32_t>(toWidth), static_cast<int32_t>(toHeight), 1 };
    _vk->vkCmdBlitImage(_commands, source, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, target, targetLayout, 1, &region, filter);

    barrier(source, range, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, _image.image_layout,
        moved ? _family : VK_QUEUE_FAMILY_IGNORED, moved ? _imageFamily : VK_QUEUE_FAMILY_IGNORED);
}

// ---- Back to memory ---------------------------------------------------------

uint32_t HwVulkan::memoryType(uint32_t bits, VkMemoryPropertyFlags flags) const {
    VkPhysicalDeviceMemoryProperties properties{};
    _vk->vkGetPhysicalDeviceMemoryProperties(_gpu, &properties);
    for (uint32_t i = 0; i < properties.memoryTypeCount; i++) {
        if ((bits & (1u << i)) != 0 && (properties.memoryTypes[i].propertyFlags & flags) == flags) return i;
    }
    return UINT32_MAX;
}

bool HwVulkan::resizeCopy(unsigned width, unsigned height, VkFormat format) {
    if (_copy && width == _copyWidth && height == _copyHeight && format == _copyFormat) return true;

    if (_copy) _vk->vkDestroyImage(_device, _copy, nullptr);
    if (_copyMemory) _vk->vkFreeMemory(_device, _copyMemory, nullptr);
    if (_buffer) _vk->vkDestroyBuffer(_device, _buffer, nullptr);
    if (_bufferMemory) _vk->vkFreeMemory(_device, _bufferMemory, nullptr);
    _copy = VK_NULL_HANDLE;
    _copyMemory = VK_NULL_HANDLE;
    _buffer = VK_NULL_HANDLE;
    _bufferMemory = VK_NULL_HANDLE;
    _mapped = nullptr;

    VkImageCreateInfo image{ VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO };
    image.imageType = VK_IMAGE_TYPE_2D;
    image.format = format;
    image.extent = { width, height, 1 };
    image.mipLevels = 1;
    image.arrayLayers = 1;
    image.samples = VK_SAMPLE_COUNT_1_BIT;
    image.tiling = VK_IMAGE_TILING_OPTIMAL;
    image.usage = VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT;
    if (_vk->vkCreateImage(_device, &image, nullptr, &_copy) != VK_SUCCESS) return false;

    VkMemoryRequirements needs{};
    _vk->vkGetImageMemoryRequirements(_device, _copy, &needs);
    VkMemoryAllocateInfo memory{ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO };
    memory.allocationSize = needs.size;
    memory.memoryTypeIndex = memoryType(needs.memoryTypeBits, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
    if (memory.memoryTypeIndex == UINT32_MAX) memory.memoryTypeIndex = memoryType(needs.memoryTypeBits, 0);
    if (_vk->vkAllocateMemory(_device, &memory, nullptr, &_copyMemory) != VK_SUCCESS
        || _vk->vkBindImageMemory(_device, _copy, _copyMemory, 0) != VK_SUCCESS) return false;

    VkBufferCreateInfo buffer{ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO };
    buffer.size = static_cast<VkDeviceSize>(width) * height * 4;
    buffer.usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT;
    if (_vk->vkCreateBuffer(_device, &buffer, nullptr, &_buffer) != VK_SUCCESS) return false;

    _vk->vkGetBufferMemoryRequirements(_device, _buffer, &needs);
    VkMemoryPropertyFlags const visible = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
    memory.allocationSize = needs.size;
    // Cached memory is many times faster for the CPU to read.
    memory.memoryTypeIndex = memoryType(needs.memoryTypeBits, visible | VK_MEMORY_PROPERTY_HOST_CACHED_BIT);
    if (memory.memoryTypeIndex == UINT32_MAX) memory.memoryTypeIndex = memoryType(needs.memoryTypeBits, visible);
    if (memory.memoryTypeIndex == UINT32_MAX
        || _vk->vkAllocateMemory(_device, &memory, nullptr, &_bufferMemory) != VK_SUCCESS
        || _vk->vkBindBufferMemory(_device, _buffer, _bufferMemory, 0) != VK_SUCCESS
        || _vk->vkMapMemory(_device, _bufferMemory, 0, VK_WHOLE_SIZE, 0, &_mapped) != VK_SUCCESS) return false;

    _copyWidth = width;
    _copyHeight = height;
    _copyFormat = format;
    return true;
}

bool HwVulkan::read(unsigned width, unsigned height, std::vector<uint8_t>& pixels) {
    if (!active() || !_hasImage || width == 0 || height == 0) return false;

    // Copying between an sRGB and a plain image converts the values; matching the source keeps them as they are.
    VkFormat const source = _image.create_info.format;
    bool const srgb = source == VK_FORMAT_R8G8B8A8_SRGB || source == VK_FORMAT_B8G8R8A8_SRGB
        || source == VK_FORMAT_A8B8G8R8_SRGB_PACK32;
    if (!resizeCopy(width, height, srgb ? VK_FORMAT_B8G8R8A8_SRGB : VK_FORMAT_B8G8R8A8_UNORM)) return false;

    VkCommandBufferBeginInfo begin{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    begin.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    if (_vk->vkBeginCommandBuffer(_commands, &begin) != VK_SUCCESS) return false;

    barrier(_copy, wholeImage, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
    blitSource(_copy, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, width, height, width, height, VK_FILTER_NEAREST);
    barrier(_copy, wholeImage, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);

    VkBufferImageCopy region{};
    region.imageSubresource = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 };
    region.imageExtent = { width, height, 1 };
    _vk->vkCmdCopyImageToBuffer(_commands, _copy, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, _buffer, 1, &region);

    if (!submit(true, VK_NULL_HANDLE, VK_NULL_HANDLE)) return false;
    pixels.resize(static_cast<size_t>(width) * height * 4);
    std::memcpy(pixels.data(), _mapped, pixels.size());
    return true;
}

// ---- Onto a window ----------------------------------------------------------

void HwVulkan::dropSwapchain() {
    if (_device == VK_NULL_HANDLE || _swapchain == VK_NULL_HANDLE) return;
    _vk->vkDeviceWaitIdle(_device);
    if (_acquired) _vk->vkDestroySemaphore(_device, _acquired, nullptr);
    for (VkSemaphore const semaphore : _finished) _vk->vkDestroySemaphore(_device, semaphore, nullptr);
    _vk->vkDestroySwapchainKHR(_device, _swapchain, nullptr);
    _acquired = VK_NULL_HANDLE;
    _finished.clear();
    _swapImages.clear();
    _swapchain = VK_NULL_HANDLE;
}

void HwVulkan::dropSurface() {
    dropSwapchain();
    if (_surface != VK_NULL_HANDLE && _vk->vkDestroySurfaceKHR != nullptr) _vk->vkDestroySurfaceKHR(_instance, _surface, nullptr);
    _surface = VK_NULL_HANDLE;
}

void HwVulkan::setScreen(void* window) {
#ifdef __ANDROID__
    if (_vk != nullptr) dropSurface();
    if (_screen != nullptr) ANativeWindow_release(static_cast<ANativeWindow*>(_screen));
    _screen = window;
#else
    (void)window; // the desktop shows every picture through its own UI
#endif
}

bool HwVulkan::ensureSwapchain() {
#ifdef __ANDROID__
    if (_swapchain != VK_NULL_HANDLE) return true;
    if (_screen == nullptr || _vk->vkCreateSwapchainKHR == nullptr) return false;

    if (_surface == VK_NULL_HANDLE) {
        VkAndroidSurfaceCreateInfoKHR info{ VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR };
        info.window = static_cast<ANativeWindow*>(_screen);
        if (_vk->vkCreateAndroidSurfaceKHR(_instance, &info, nullptr, &_surface) != VK_SUCCESS) return false;
    }

    VkSurfaceCapabilitiesKHR limits{};
    if (_vk->vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_gpu, _surface, &limits) != VK_SUCCESS) return false;
    if ((limits.supportedUsageFlags & VK_IMAGE_USAGE_TRANSFER_DST_BIT) == 0) return false;

    uint32_t count = 0;
    _vk->vkGetPhysicalDeviceSurfaceFormatsKHR(_gpu, _surface, &count, nullptr);
    std::vector<VkSurfaceFormatKHR> formats(count);
    _vk->vkGetPhysicalDeviceSurfaceFormatsKHR(_gpu, _surface, &count, formats.data());
    if (formats.empty()) return false;
    VkSurfaceFormatKHR format = formats[0];
    for (VkSurfaceFormatKHR const& f : formats) {
        if (f.format == VK_FORMAT_R8G8B8A8_UNORM || f.format == VK_FORMAT_B8G8R8A8_UNORM) { format = f; break; }
    }

    // The sound sets the pace, not the display.
    _vk->vkGetPhysicalDeviceSurfacePresentModesKHR(_gpu, _surface, &count, nullptr);
    std::vector<VkPresentModeKHR> modes(count);
    _vk->vkGetPhysicalDeviceSurfacePresentModesKHR(_gpu, _surface, &count, modes.data());
    VkPresentModeKHR mode = VK_PRESENT_MODE_FIFO_KHR;
    for (VkPresentModeKHR const m : modes) {
        if (m == VK_PRESENT_MODE_MAILBOX_KHR) mode = m;
    }

    _extent = limits.currentExtent.width != UINT32_MAX ? limits.currentExtent
        : VkExtent2D{ static_cast<uint32_t>(ANativeWindow_getWidth(static_cast<ANativeWindow*>(_screen))),
                      static_cast<uint32_t>(ANativeWindow_getHeight(static_cast<ANativeWindow*>(_screen))) };

    VkSwapchainCreateInfoKHR info{ VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR };
    info.surface = _surface;
    info.minImageCount = limits.minImageCount + 1;
    if (limits.maxImageCount != 0) info.minImageCount = std::min(info.minImageCount, limits.maxImageCount);
    info.imageFormat = format.format;
    info.imageColorSpace = format.colorSpace;
    info.imageExtent = _extent;
    info.imageArrayLayers = 1;
    info.imageUsage = VK_IMAGE_USAGE_TRANSFER_DST_BIT;
    info.imageSharingMode = VK_SHARING_MODE_EXCLUSIVE;
    // Let the system turn the picture when the phone is on its side.
    info.preTransform = (limits.supportedTransforms & VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR) != 0
        ? VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR : limits.currentTransform;
    info.compositeAlpha = (limits.supportedCompositeAlpha & VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR) != 0
        ? VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR : VK_COMPOSITE_ALPHA_INHERIT_BIT_KHR;
    info.presentMode = mode;
    info.clipped = VK_TRUE;
    if (_vk->vkCreateSwapchainKHR(_device, &info, nullptr, &_swapchain) != VK_SUCCESS) {
        _swapchain = VK_NULL_HANDLE;
        return false;
    }

    _vk->vkGetSwapchainImagesKHR(_device, _swapchain, &count, nullptr);
    _swapImages.resize(count);
    _vk->vkGetSwapchainImagesKHR(_device, _swapchain, &count, _swapImages.data());

    VkSemaphoreCreateInfo semaphore{ VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
    _vk->vkCreateSemaphore(_device, &semaphore, nullptr, &_acquired);
    _finished.resize(count);
    for (VkSemaphore& s : _finished) _vk->vkCreateSemaphore(_device, &semaphore, nullptr, &s);
    return true;
#else
    return false;
#endif
}

bool HwVulkan::present(unsigned width, unsigned height) {
    if (!hasScreen() || !_hasImage || width == 0 || height == 0 || !ensureSwapchain()) return false;

    uint32_t index = 0;
    VkResult const got = _vk->vkAcquireNextImageKHR(_device, _swapchain, 1000000000ull, _acquired, VK_NULL_HANDLE, &index);
    if (got != VK_SUCCESS && got != VK_SUBOPTIMAL_KHR) {
        dropSwapchain(); // made again for the next picture
        return false;
    }

    VkCommandBufferBeginInfo begin{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    begin.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    if (_vk->vkBeginCommandBuffer(_commands, &begin) != VK_SUCCESS) return false;

    VkImage const target = _swapImages[index];
    barrier(target, wholeImage, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL);
    blitSource(target, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, width, height, _extent.width, _extent.height, VK_FILTER_LINEAR);
    barrier(target, wholeImage, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR);

    if (!submit(true, _acquired, _finished[index])) return false;

    VkPresentInfoKHR info{ VK_STRUCTURE_TYPE_PRESENT_INFO_KHR };
    info.waitSemaphoreCount = 1;
    info.pWaitSemaphores = &_finished[index];
    info.swapchainCount = 1;
    info.pSwapchains = &_swapchain;
    info.pImageIndices = &index;
    VkResult shown;
    {
        std::lock_guard<std::mutex> lock(_queueLock);
        shown = _vk->vkQueuePresentKHR(_queue, &info);
    }
    if (shown != VK_SUCCESS && shown != VK_SUBOPTIMAL_KHR) dropSwapchain();
    return shown == VK_SUCCESS || shown == VK_SUBOPTIMAL_KHR;
}
