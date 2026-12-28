// The libretro Vulkan interface: the structures a Vulkan core and its frontend exchange. This is the binary
// interface published with libretro (libretro_vulkan.h in libretro-common), declared here for the parts
// Rewind uses. Order and types must not change.
#pragma once

#include <lrcpp/libretro.h>

#ifndef VK_NO_PROTOTYPES
#define VK_NO_PROTOTYPES // every function is fetched at run time
#endif
#ifdef __ANDROID__
#define VK_USE_PLATFORM_ANDROID_KHR
#endif
#include <vulkan/vulkan.h>

struct retro_vulkan_image {
    VkImageView image_view;
    VkImageLayout image_layout;
    VkImageViewCreateInfo create_info;
};

struct retro_vulkan_context {
    VkPhysicalDevice gpu;
    VkDevice device;
    VkQueue queue;
    uint32_t queue_family_index;
    VkQueue presentation_queue;
    uint32_t presentation_queue_family_index;
};

typedef void (*retro_vulkan_set_image_t)(void* handle, retro_vulkan_image const* image, uint32_t num_semaphores,
    VkSemaphore const* semaphores, uint32_t src_queue_family);
typedef uint32_t (*retro_vulkan_get_sync_index_t)(void* handle);
typedef uint32_t (*retro_vulkan_get_sync_index_mask_t)(void* handle);
typedef void (*retro_vulkan_set_command_buffers_t)(void* handle, uint32_t num_cmd, VkCommandBuffer const* cmd);
typedef void (*retro_vulkan_wait_sync_index_t)(void* handle);
typedef void (*retro_vulkan_lock_queue_t)(void* handle);
typedef void (*retro_vulkan_unlock_queue_t)(void* handle);
typedef void (*retro_vulkan_set_signal_semaphore_t)(void* handle, VkSemaphore semaphore);

struct retro_hw_render_interface_vulkan {
    enum retro_hw_render_interface_type interface_type;
    unsigned interface_version;
    void* handle;
    VkInstance instance;
    VkPhysicalDevice gpu;
    VkDevice device;
    PFN_vkGetDeviceProcAddr get_device_proc_addr;
    PFN_vkGetInstanceProcAddr get_instance_proc_addr;
    VkQueue queue;
    unsigned queue_index;
    retro_vulkan_set_image_t set_image;
    retro_vulkan_get_sync_index_t get_sync_index;
    retro_vulkan_get_sync_index_mask_t get_sync_index_mask;
    retro_vulkan_set_command_buffers_t set_command_buffers;
    retro_vulkan_wait_sync_index_t wait_sync_index;
    retro_vulkan_lock_queue_t lock_queue;
    retro_vulkan_unlock_queue_t unlock_queue;
    retro_vulkan_set_signal_semaphore_t set_signal_semaphore;
};

#define REWIND_VULKAN_INTERFACE_VERSION 5

typedef VkApplicationInfo const* (*retro_vulkan_get_application_info_t)(void);
typedef bool (*retro_vulkan_create_device_t)(retro_vulkan_context* context, VkInstance instance, VkPhysicalDevice gpu,
    VkSurfaceKHR surface, PFN_vkGetInstanceProcAddr get_instance_proc_addr, char const** required_device_extensions,
    unsigned num_required_device_extensions, char const** required_device_layers, unsigned num_required_device_layers,
    VkPhysicalDeviceFeatures const* required_features);
typedef void (*retro_vulkan_destroy_device_t)(void);
typedef VkInstance (*retro_vulkan_create_instance_wrapper_t)(void* opaque, VkInstanceCreateInfo const* create_info);
typedef VkInstance (*retro_vulkan_create_instance_t)(PFN_vkGetInstanceProcAddr get_instance_proc_addr,
    VkApplicationInfo const* app, retro_vulkan_create_instance_wrapper_t create_instance_wrapper, void* opaque);
typedef VkDevice (*retro_vulkan_create_device_wrapper_t)(VkPhysicalDevice gpu, void* opaque,
    VkDeviceCreateInfo const* create_info);
typedef bool (*retro_vulkan_create_device2_t)(retro_vulkan_context* context, VkInstance instance, VkPhysicalDevice gpu,
    VkSurfaceKHR surface, PFN_vkGetInstanceProcAddr get_instance_proc_addr,
    retro_vulkan_create_device_wrapper_t create_device_wrapper, void* opaque);

struct retro_hw_render_context_negotiation_interface_vulkan {
    enum retro_hw_render_context_negotiation_interface_type interface_type;
    unsigned interface_version;
    retro_vulkan_get_application_info_t get_application_info;
    retro_vulkan_create_device_t create_device;
    retro_vulkan_destroy_device_t destroy_device;
    // Version 2 and later.
    retro_vulkan_create_instance_t create_instance;
    retro_vulkan_create_device2_t create_device2;
};
