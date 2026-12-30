// Copies finished frames for VPX Studio's recorder, as a Vulkan layer that is loaded only into the Visual Pinball that
// VPX Studio starts. The recorder listens on the socket named by VPXSTUDIO_RECORD and asks for frames; until it does,
// nothing is copied. A frame that finds no free slot is left out, so that the game does not wait for the recorder.
// It also tells the recorder when the player presses the key that starts and stops a recording.
#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <stdbool.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>
#include "nv12.h"

#define SLOTS 4
#define MAX_IMAGES 16
#define EXPORT __attribute__((visibility("default")))

#define MAX_WIDTH 4096 // what the H.264 encoders of graphics cards take

// Recorder -> game: how to record, and the key to look out for by its number on a USB keyboard. fps 0 stops.
// PRESS as fps is a press of the key that the recorder has seen itself; nothing else changes with it.
#define PRESS 0xffffffffu
typedef struct { uint32_t fps, maxHeight, key; } Order;
// Game -> recorder: a frame, followed by its bytes, or a press of the key. That one has a size if the game can be recorded.
// STATE has in its width what is known about the keyboard, for the recorder's log.
enum { FRAME = 0x31585056, KEY_PRESS = 0x32585056, STATE = 0x33585056 };
enum { KEYBOARD_FOUND = 1, EVENTS_FOLLOWED = 2, HAS_KEYBOARD = 4, KEYS_ARRIVE = 8 };
typedef struct { uint32_t kind, width, height, bytes; uint64_t time, skipped; } Header;

typedef struct { VkInstance instance; PFN_vkGetInstanceProcAddr next; } Instance;

#define DEVICE_FUNCTIONS(X) X(DestroyDevice) X(GetDeviceQueue) X(CreateSwapchainKHR) X(DestroySwapchainKHR) \
    X(GetSwapchainImagesKHR) X(QueuePresentKHR) X(QueueSubmit) X(DeviceWaitIdle) X(CreateImage) X(DestroyImage) X(CreateImageView) \
    X(DestroyImageView) X(CreateBuffer) X(DestroyBuffer) X(AllocateMemory) X(FreeMemory) X(BindImageMemory) X(BindBufferMemory) \
    X(MapMemory) X(InvalidateMappedMemoryRanges) X(GetImageMemoryRequirements) X(GetBufferMemoryRequirements) X(CreateSampler) \
    X(DestroySampler) X(CreateShaderModule) X(DestroyShaderModule) X(CreateDescriptorSetLayout) X(DestroyDescriptorSetLayout) \
    X(CreatePipelineLayout) X(DestroyPipelineLayout) X(CreateComputePipelines) X(DestroyPipeline) X(CreateDescriptorPool) \
    X(DestroyDescriptorPool) X(AllocateDescriptorSets) X(UpdateDescriptorSets) X(CreateCommandPool) X(DestroyCommandPool) \
    X(AllocateCommandBuffers) X(BeginCommandBuffer) X(EndCommandBuffer) X(CmdPipelineBarrier) X(CmdBlitImage) \
    X(CmdBindPipeline) X(CmdBindDescriptorSets) X(CmdPushConstants) X(CmdDispatch) X(CreateFence) X(DestroyFence) \
    X(ResetFences) X(WaitForFences) X(CreateSemaphore) X(DestroySemaphore)

typedef struct {
    VkImage image; VkImageView view; VkDeviceMemory imageMemory, bufferMemory;
    VkBuffer buffer; void* bytes; VkCommandBuffer commands; VkFence fence; VkDescriptorSet set;
    uint64_t time, skipped;
    int state; // 0 free, 1 with the graphics card or the sender
} Slot;

typedef struct {
    VkDevice device; VkPhysicalDevice physical; PFN_vkGetDeviceProcAddr next; PFN_vkSetDeviceLoaderData setLoaderData;
    VkPhysicalDeviceMemoryProperties memory;
    VkQueueFamilyProperties families[16]; uint32_t familyCount;
    struct { VkQueue queue; uint32_t family; } queues[32]; uint32_t queueCount;
#define X(n) PFN_vk##n n;
    DEVICE_FUNCTIONS(X)
#undef X
    // The swapchain that is recorded: the largest one.
    VkSwapchainKHR swapchain; int kind; VkFormat format; VkExtent2D extent; VkImage images[MAX_IMAGES]; uint32_t imageCount;
    VkSemaphore done[MAX_IMAGES];
    // What recording needs, made at its first frame.
    int ready, failed; uint32_t width, height, family;
    VkSampler sampler; VkDescriptorSetLayout setLayout; VkPipelineLayout layout; VkPipeline pipeline;
    VkDescriptorPool pool; VkCommandPool commandPool;
    Slot slots[SLOTS]; unsigned int nextSlot;
    uint64_t due, skipped;
} Device;

static Instance instances[4];
static Device* devices[4];
static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t filled = PTHREAD_COND_INITIALIZER;
static int queued[SLOTS], queuedCount, sending;
static Device* recorded;
static int connection = -1;
static volatile uint32_t fps, maxHeight = 1440, key;
static int pressed, wasDown, canRecord, isStateNew;
static volatile uint32_t state;
static void Press(void);

#define KEY(handle) (*(void**)(handle))

static uint64_t Now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return (uint64_t)t.tv_sec * 1000000000u + (uint64_t)t.tv_nsec; }

static Device* DeviceOf(void* handle)
{
    for (int i = 0; i < 4; i++) if (devices[i] && KEY(devices[i]->device) == KEY(handle)) return devices[i];
    return NULL;
}

static Instance* InstanceOf(void* handle)
{
    for (int i = 0; i < 4; i++) if (instances[i].instance && KEY(instances[i].instance) == KEY(handle)) return &instances[i];
    return NULL;
}

static int SendAll(const void* bytes, size_t length)
{
    const char* at = bytes;
    while (length > 0) {
        ssize_t sent = send(connection, at, length, MSG_NOSIGNAL);
        if (sent < 0 && errno == EINTR) continue;
        if (sent <= 0) return 0;
        at += sent; length -= (size_t)sent;
    }
    return 1;
}

// Half a frame may have been sent, so nothing that follows would be understood.
static void GiveUp(void)
{
    fps = 0;
    key = 0;
    shutdown(connection, SHUT_RDWR);
}

static void* Listen(void* unused)
{
    (void)unused;
    Order order;
    while (recv(connection, &order, sizeof order, MSG_WAITALL) == (ssize_t)sizeof order) {
        if (order.fps == PRESS) { Press(); continue; }
        if (order.maxHeight >= 240) maxHeight = order.maxHeight;
        key = order.key;
        fps = order.fps > 240 ? 240 : order.fps;
    }
    fps = 0;
    key = 0;
    return NULL;
}

static void* Send(void* unused)
{
    (void)unused;
    pthread_mutex_lock(&lock);
    for (;;) {
        while (queuedCount == 0 && !pressed && !isStateNew) pthread_cond_wait(&filled, &lock);
        if (pressed || isStateNew) {
            Header h = { .kind = KEY_PRESS, .width = canRecord ? 1 : 0, .time = Now() };
            if (isStateNew) { h.kind = STATE; h.width = state; isStateNew = 0; } else pressed = 0;
            pthread_mutex_unlock(&lock);
            if (!SendAll(&h, sizeof h)) GiveUp();
            pthread_mutex_lock(&lock);
            continue;
        }
        int index = queued[0];
        memmove(queued, queued + 1, sizeof(int) * (size_t)--queuedCount);
        Device* d = recorded;
        sending = 1;
        pthread_mutex_unlock(&lock);
        Slot* s = &d->slots[index];
        if (d->WaitForFences(d->device, 1, &s->fence, VK_TRUE, 2000000000u) == VK_SUCCESS) {
            VkMappedMemoryRange range = { VK_STRUCTURE_TYPE_MAPPED_MEMORY_RANGE, NULL, s->bufferMemory, 0, VK_WHOLE_SIZE };
            d->InvalidateMappedMemoryRanges(d->device, 1, &range);
            Header h = { FRAME, d->width, d->height, d->width * d->height * 3 / 2, s->time, s->skipped };
            if (!SendAll(&h, sizeof h) || !SendAll(s->bytes, h.bytes)) GiveUp();
        }
        pthread_mutex_lock(&lock);
        s->state = 0;
        sending = 0;
        pthread_cond_broadcast(&filled);
    }
    return NULL;
}

static void Connect(void)
{
    const char* path = getenv("VPXSTUDIO_RECORD");
    struct sockaddr_un address = { .sun_family = AF_UNIX };
    if (!path || strlen(path) >= sizeof address.sun_path) return;
    strcpy(address.sun_path, path);
    int s = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
    if (s < 0) return;
    if (connect(s, (struct sockaddr*)&address, sizeof address) != 0) { close(s); return; }
    int size = 4 << 20;
    setsockopt(s, SOL_SOCKET, SO_SNDBUF, &size, sizeof size);
    // A recorder that hangs is given up on, or closing the table would wait for it.
    struct timeval most = { .tv_sec = 1 };
    setsockopt(s, SOL_SOCKET, SO_SNDTIMEO, &most, sizeof most);
    connection = s;
    pthread_t thread;
    if (pthread_create(&thread, NULL, Listen, NULL) == 0) pthread_detach(thread);
    if (pthread_create(&thread, NULL, Send, NULL) == 0) pthread_detach(thread);
}

static int MemoryFor(Device* d, VkMemoryRequirements need, VkMemoryPropertyFlags want, VkMemoryPropertyFlags like, VkDeviceMemory* memory)
{
    for (int pass = 0; pass < 2; pass++) {
        VkMemoryPropertyFlags flags = pass == 0 ? want | like : want;
        for (uint32_t i = 0; i < d->memory.memoryTypeCount; i++) {
            if (!(need.memoryTypeBits & 1u << i) || (d->memory.memoryTypes[i].propertyFlags & flags) != flags) continue;
            VkMemoryAllocateInfo info = { VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, NULL, need.size, i };
            if (d->AllocateMemory(d->device, &info, NULL, memory) == VK_SUCCESS) return 1;
        }
    }
    return 0;
}

static int IsSrgb(VkFormat f) { return f == VK_FORMAT_B8G8R8A8_SRGB || f == VK_FORMAT_R8G8B8A8_SRGB; }

// What the numbers in a swapchain's images mean, as the shader counts it, or -1 for one that can't be recorded.
static int KindOf(VkFormat f, VkColorSpaceKHR space)
{
    int isTen = f == VK_FORMAT_A2B10G10R10_UNORM_PACK32 || f == VK_FORMAT_A2R10G10B10_UNORM_PACK32;
    if (space == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR) return isTen || IsSrgb(f) || f == VK_FORMAT_B8G8R8A8_UNORM || f == VK_FORMAT_R8G8B8A8_UNORM ? 0 : -1;
    if (space == VK_COLOR_SPACE_HDR10_ST2084_EXT) return isTen ? 1 : -1;
    return space == VK_COLOR_SPACE_EXTENDED_SRGB_LINEAR_EXT && f == VK_FORMAT_R16G16B16A16_SFLOAT ? 2 : -1;
}

// Waits until no slot is in use. Called with the lock held.
static void Drain(void) { while (queuedCount > 0 || sending) pthread_cond_wait(&filled, &lock); }

static void Unmake(Device* d)
{
    for (int i = 0; i < SLOTS; i++) {
        Slot* s = &d->slots[i];
        d->DestroyFence(d->device, s->fence, NULL);
        d->DestroyBuffer(d->device, s->buffer, NULL);
        d->FreeMemory(d->device, s->bufferMemory, NULL);
        d->DestroyImageView(d->device, s->view, NULL);
        d->DestroyImage(d->device, s->image, NULL);
        d->FreeMemory(d->device, s->imageMemory, NULL);
        memset(s, 0, sizeof *s);
    }
    d->DestroyPipeline(d->device, d->pipeline, NULL);
    d->DestroyPipelineLayout(d->device, d->layout, NULL);
    d->DestroyDescriptorPool(d->device, d->pool, NULL);
    d->DestroyDescriptorSetLayout(d->device, d->setLayout, NULL);
    d->DestroySampler(d->device, d->sampler, NULL);
    d->DestroyCommandPool(d->device, d->commandPool, NULL);
    d->pipeline = VK_NULL_HANDLE; d->layout = VK_NULL_HANDLE; d->pool = VK_NULL_HANDLE;
    d->setLayout = VK_NULL_HANDLE; d->sampler = VK_NULL_HANDLE; d->commandPool = VK_NULL_HANDLE;
    d->ready = 0;
}

#define TRY(call) if ((call) != VK_SUCCESS) return 0
static int Make(Device* d, uint32_t family)
{
    d->family = family;
    uint32_t h = d->extent.height > maxHeight ? maxHeight : d->extent.height;
    d->height = h & ~1u;
    d->width = (uint32_t)((uint64_t)d->extent.width * h / d->extent.height) & ~3u;
    if (d->width > MAX_WIDTH) {
        d->height = (uint32_t)((uint64_t)d->height * MAX_WIDTH / d->width) & ~1u;
        d->width = MAX_WIDTH;
    }
    VkSamplerCreateInfo sampler = { .sType = VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO };
    TRY(d->CreateSampler(d->device, &sampler, NULL, &d->sampler));
    VkDescriptorSetLayoutBinding bindings[] = {
        { 0, VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, 1, VK_SHADER_STAGE_COMPUTE_BIT, NULL },
        { 1, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1, VK_SHADER_STAGE_COMPUTE_BIT, NULL } };
    VkDescriptorSetLayoutCreateInfo setLayout = { VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, NULL, 0, 2, bindings };
    TRY(d->CreateDescriptorSetLayout(d->device, &setLayout, NULL, &d->setLayout));
    VkPushConstantRange push = { VK_SHADER_STAGE_COMPUTE_BIT, 0, 12 };
    VkPipelineLayoutCreateInfo layout = { VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, NULL, 0, 1, &d->setLayout, 1, &push };
    TRY(d->CreatePipelineLayout(d->device, &layout, NULL, &d->layout));
    VkShaderModuleCreateInfo code = { VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, NULL, 0, sizeof nv12, nv12 };
    VkShaderModule module;
    TRY(d->CreateShaderModule(d->device, &code, NULL, &module));
    VkComputePipelineCreateInfo pipeline = { .sType = VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO, .layout = d->layout,
        .stage = { VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, NULL, 0, VK_SHADER_STAGE_COMPUTE_BIT, module, "main", NULL } };
    VkResult made = d->CreateComputePipelines(d->device, VK_NULL_HANDLE, 1, &pipeline, NULL, &d->pipeline);
    d->DestroyShaderModule(d->device, module, NULL);
    TRY(made);
    VkDescriptorPoolSize sizes[] = { { VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, SLOTS }, { VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, SLOTS } };
    VkDescriptorPoolCreateInfo pool = { VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, NULL, 0, SLOTS, 2, sizes };
    TRY(d->CreateDescriptorPool(d->device, &pool, NULL, &d->pool));
    VkCommandPoolCreateInfo commands = { VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, NULL, VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT, family };
    TRY(d->CreateCommandPool(d->device, &commands, NULL, &d->commandPool));

    // A copy of an sRGB swapchain stays sRGB so that the copy changes no value, and is read as plain numbers.
    VkFormat plain = VK_FORMAT_B8G8R8A8_UNORM, own = IsSrgb(d->format) ? VK_FORMAT_B8G8R8A8_SRGB : plain;
    if (!IsSrgb(d->format) && d->format != VK_FORMAT_R8G8B8A8_UNORM) plain = own = d->format;
    for (int i = 0; i < SLOTS; i++) {
        Slot* s = &d->slots[i];
        VkMemoryRequirements need;
        VkImageCreateInfo image = { .sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO, .flags = VK_IMAGE_CREATE_MUTABLE_FORMAT_BIT, .imageType = VK_IMAGE_TYPE_2D,
            .format = own, .extent = { d->width, d->height, 1 }, .mipLevels = 1, .arrayLayers = 1, .samples = VK_SAMPLE_COUNT_1_BIT,
            .usage = VK_IMAGE_USAGE_TRANSFER_DST_BIT | VK_IMAGE_USAGE_SAMPLED_BIT };
        TRY(d->CreateImage(d->device, &image, NULL, &s->image));
        d->GetImageMemoryRequirements(d->device, s->image, &need);
        if (!MemoryFor(d, need, 0, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, &s->imageMemory)) return 0;
        TRY(d->BindImageMemory(d->device, s->image, s->imageMemory, 0));
        VkImageViewCreateInfo view = { .sType = VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, .image = s->image, .viewType = VK_IMAGE_VIEW_TYPE_2D,
            .format = plain, .subresourceRange = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 } };
        TRY(d->CreateImageView(d->device, &view, NULL, &s->view));
        VkBufferCreateInfo buffer = { .sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO, .size = (VkDeviceSize)d->width * d->height * 3 / 2,
            .usage = VK_BUFFER_USAGE_STORAGE_BUFFER_BIT };
        TRY(d->CreateBuffer(d->device, &buffer, NULL, &s->buffer));
        d->GetBufferMemoryRequirements(d->device, s->buffer, &need);
        if (!MemoryFor(d, need, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT, VK_MEMORY_PROPERTY_HOST_CACHED_BIT, &s->bufferMemory)) return 0;
        TRY(d->BindBufferMemory(d->device, s->buffer, s->bufferMemory, 0));
        TRY(d->MapMemory(d->device, s->bufferMemory, 0, VK_WHOLE_SIZE, 0, &s->bytes));
        VkFenceCreateInfo fence = { .sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO };
        TRY(d->CreateFence(d->device, &fence, NULL, &s->fence));
        VkCommandBufferAllocateInfo allocate = { VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, NULL, d->commandPool, VK_COMMAND_BUFFER_LEVEL_PRIMARY, 1 };
        TRY(d->AllocateCommandBuffers(d->device, &allocate, &s->commands));
        TRY(d->setLoaderData(d->device, s->commands));
        VkDescriptorSetAllocateInfo set = { VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, NULL, d->pool, 1, &d->setLayout };
        TRY(d->AllocateDescriptorSets(d->device, &set, &s->set));
        VkDescriptorImageInfo picture = { d->sampler, s->view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL };
        VkDescriptorBufferInfo planes = { s->buffer, 0, VK_WHOLE_SIZE };
        VkWriteDescriptorSet writes[] = {
            { .sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, .dstSet = s->set, .dstBinding = 0, .descriptorCount = 1, .descriptorType = VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, .pImageInfo = &picture },
            { .sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, .dstSet = s->set, .dstBinding = 1, .descriptorCount = 1, .descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, .pBufferInfo = &planes } };
        d->UpdateDescriptorSets(d->device, 2, writes, 0, NULL);
    }
    d->ready = 1;
    return 1;
}

static VkImageMemoryBarrier Turn(VkImage image, VkImageLayout from, VkImageLayout to, VkAccessFlags before, VkAccessFlags after)
{
    return (VkImageMemoryBarrier) { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, NULL, before, after, from, to, VK_QUEUE_FAMILY_IGNORED, VK_QUEUE_FAMILY_IGNORED,
        image, { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 } };
}

static int Write(Device* d, Slot* s, VkImage source)
{
    VkCommandBufferBeginInfo begin = { .sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, .flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT };
    TRY(d->BeginCommandBuffer(s->commands, &begin));
    VkImageMemoryBarrier first[] = {
        Turn(source, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, 0, VK_ACCESS_TRANSFER_READ_BIT),
        Turn(s->image, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, VK_ACCESS_TRANSFER_WRITE_BIT) };
    d->CmdPipelineBarrier(s->commands, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0, NULL, 0, NULL, 2, first);
    VkImageBlit area = { { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }, { { 0, 0, 0 }, { (int32_t)d->extent.width, (int32_t)d->extent.height, 1 } },
        { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }, { { 0, 0, 0 }, { (int32_t)d->width, (int32_t)d->height, 1 } } };
    d->CmdBlitImage(s->commands, source, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, s->image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &area, VK_FILTER_LINEAR);
    VkImageMemoryBarrier second[] = {
        Turn(source, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR, 0, 0),
        Turn(s->image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL, VK_ACCESS_TRANSFER_WRITE_BIT, VK_ACCESS_SHADER_READ_BIT) };
    d->CmdPipelineBarrier(s->commands, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, 0, 0, NULL, 0, NULL, 2, second);
    uint32_t size[] = { d->width, d->height, (uint32_t)d->kind };
    d->CmdBindPipeline(s->commands, VK_PIPELINE_BIND_POINT_COMPUTE, d->pipeline);
    d->CmdBindDescriptorSets(s->commands, VK_PIPELINE_BIND_POINT_COMPUTE, d->layout, 0, 1, &s->set, 0, NULL);
    d->CmdPushConstants(s->commands, d->layout, VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof size, size);
    d->CmdDispatch(s->commands, (d->width / 4 + 15) / 16, (d->height / 2 + 15) / 16, 1);
    VkMemoryBarrier host = { VK_STRUCTURE_TYPE_MEMORY_BARRIER, NULL, VK_ACCESS_SHADER_WRITE_BIT, VK_ACCESS_HOST_READ_BIT };
    d->CmdPipelineBarrier(s->commands, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_PIPELINE_STAGE_HOST_BIT, 0, 1, &host, 0, NULL, 0, NULL);
    return d->EndCommandBuffer(s->commands) == VK_SUCCESS;
}

static void Press(void)
{
    static uint64_t last;
    pthread_mutex_lock(&lock);
    // One press is noticed in two ways.
    uint64_t now = Now();
    if (now - last > 250000000u) {
        last = now;
        pressed = 1;
        pthread_cond_broadcast(&filled);
    }
    pthread_mutex_unlock(&lock);
}

static void Tell(uint32_t more, uint32_t less)
{
    uint32_t now = (state & ~less) | more;
    if (now == state) return;
    pthread_mutex_lock(&lock);
    state = now;
    isStateNew = 1;
    pthread_cond_broadcast(&filled);
    pthread_mutex_unlock(&lock);
}

// The start of SDL's keyboard event.
typedef struct { uint32_t type, reserved; uint64_t time; uint32_t window, which, scancode, key; uint16_t mod, raw; bool down, repeat; } KeyEvent;

static bool Watch(void* unused, void* event)
{
    (void)unused;
    const KeyEvent* e = event;
    if (e->type == 0x300 && !e->repeat) {
        Tell(KEYS_ARRIVE, 0);
        if (key != 0 && e->scancode == key) Press();
    }
    return true;
}

// Follows the keyboard through the library that Visual Pinball itself reads it with, so it only counts while the game has the
// keyboard. Its events tell of every press. What is held down is looked at as well, in case the events are kept from us.
static void LookAtKey(void)
{
    static const bool* (*held)(int*);
    static void* (*focus)(void);
    static int tries;
    if (key == 0) return;
    if (!held) {
        if (tries++ % 100 != 0) return;
        void* library = dlopen("libSDL3.so.0", RTLD_LAZY | RTLD_NOLOAD);
        if (!library) return;
        bool (*watch)(bool (*)(void*, void*), void*);
        *(void**)&held = dlsym(library, "SDL_GetKeyboardState");
        *(void**)&focus = dlsym(library, "SDL_GetKeyboardFocus");
        *(void**)&watch = dlsym(library, "SDL_AddEventWatch");
        if (!held) return;
        Tell(KEYBOARD_FOUND | (watch && watch(Watch, NULL) ? EVENTS_FOLLOWED : 0), 0);
    }
    int count = 0;
    const bool* keys = held(&count);
    int isDown = keys && key < (uint32_t)count && keys[key];
    if (isDown && !wasDown) Press();
    wasDown = isDown;
    if (focus) { if (focus()) Tell(HAS_KEYBOARD, 0); else Tell(0, HAS_KEYBOARD); }
}

static VKAPI_ATTR VkResult VKAPI_CALL QueuePresentKHR(VkQueue queue, const VkPresentInfoKHR* info)
{
    Device* d = DeviceOf(queue);
    LookAtKey();
    uint32_t rate = fps;
    if (rate == 0 || info->swapchainCount != 1 || info->pSwapchains[0] != d->swapchain || d->failed || info->waitSemaphoreCount > 8) return d->QueuePresentKHR(queue, info);
    uint64_t now = Now(), step = 1000000000u / rate;
    // A little early is on time: the game's frames do not fall on the recording's.
    if (now + step / 8 < d->due) return d->QueuePresentKHR(queue, info);
    uint32_t family = UINT32_MAX;
    for (uint32_t i = 0; i < d->queueCount; i++) if (d->queues[i].queue == queue) family = d->queues[i].family;
    if (family >= d->familyCount || !(d->families[family].queueFlags & VK_QUEUE_COMPUTE_BIT) || !(d->families[family].queueFlags & VK_QUEUE_GRAPHICS_BIT)) return d->QueuePresentKHR(queue, info);

    pthread_mutex_lock(&lock);
    if (!d->ready && !Make(d, family)) { Unmake(d); d->failed = 1; canRecord = 0; pthread_mutex_unlock(&lock); return d->QueuePresentKHR(queue, info); }
    Slot* s = &d->slots[d->nextSlot];
    int isFree = s->state == 0 && family == d->family;
    if (isFree) s->state = 1; else d->skipped++;
    pthread_mutex_unlock(&lock);
    d->due = d->due + step > now ? d->due + step : now + step;
    if (!isFree) return d->QueuePresentKHR(queue, info);

    uint32_t image = info->pImageIndices[0];
    VkPipelineStageFlags stages[8];
    for (int i = 0; i < 8; i++) stages[i] = VK_PIPELINE_STAGE_TRANSFER_BIT;
    VkSubmitInfo submit = { VK_STRUCTURE_TYPE_SUBMIT_INFO, NULL, info->waitSemaphoreCount, info->pWaitSemaphores, stages, 1, &s->commands, 1, &d->done[image] };
    d->ResetFences(d->device, 1, &s->fence);
    if (!Write(d, s, d->images[image]) || d->QueueSubmit(queue, 1, &submit, s->fence) != VK_SUCCESS) {
        pthread_mutex_lock(&lock); s->state = 0; d->failed = 1; pthread_mutex_unlock(&lock);
        return d->QueuePresentKHR(queue, info);
    }
    pthread_mutex_lock(&lock);
    s->time = now; s->skipped = d->skipped;
    recorded = d;
    queued[queuedCount++] = (int)d->nextSlot;
    d->nextSlot = (d->nextSlot + 1) % SLOTS;
    pthread_cond_broadcast(&filled);
    pthread_mutex_unlock(&lock);
    VkPresentInfoKHR present = *info;
    present.waitSemaphoreCount = 1; present.pWaitSemaphores = &d->done[image];
    return d->QueuePresentKHR(queue, &present);
}

static void Forget(Device* d)
{
    pthread_mutex_lock(&lock);
    Drain();
    if (d->swapchain) {
        d->DeviceWaitIdle(d->device);
        if (d->ready) Unmake(d);
        for (uint32_t i = 0; i < d->imageCount; i++) d->DestroySemaphore(d->device, d->done[i], NULL);
    }
    d->swapchain = VK_NULL_HANDLE; d->imageCount = 0; d->nextSlot = 0; d->failed = 0; canRecord = 0;
    pthread_mutex_unlock(&lock);
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateSwapchainKHR(VkDevice device, const VkSwapchainCreateInfoKHR* info, const VkAllocationCallbacks* a, VkSwapchainKHR* swapchain)
{
    Device* d = DeviceOf(device);
    VkSwapchainCreateInfoKHR with = *info;
    int kind = KindOf(info->imageFormat, info->imageColorSpace), can = kind >= 0;
    if (can) with.imageUsage |= VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
    VkResult result = d->CreateSwapchainKHR(device, &with, a, swapchain);
    uint64_t size = (uint64_t)info->imageExtent.width * info->imageExtent.height;
    if (result != VK_SUCCESS || !can) return result;
    if (d->swapchain && d->swapchain != info->oldSwapchain && size < (uint64_t)d->extent.width * d->extent.height) return result;
    Forget(d);
    uint32_t count = MAX_IMAGES;
    if (d->GetSwapchainImagesKHR(device, *swapchain, &count, d->images) != VK_SUCCESS) return result;
    VkSemaphoreCreateInfo semaphore = { .sType = VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
    for (uint32_t i = 0; i < count; i++) if (d->CreateSemaphore(device, &semaphore, NULL, &d->done[i]) != VK_SUCCESS) return result;
    d->imageCount = count; d->format = info->imageFormat; d->kind = kind; d->extent = info->imageExtent; d->swapchain = *swapchain;
    canRecord = 1;
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroySwapchainKHR(VkDevice device, VkSwapchainKHR swapchain, const VkAllocationCallbacks* a)
{
    Device* d = DeviceOf(device);
    if (swapchain && swapchain == d->swapchain) Forget(d);
    d->DestroySwapchainKHR(device, swapchain, a);
}

static void Remember(Device* d, VkQueue queue, uint32_t family)
{
    pthread_mutex_lock(&lock);
    uint32_t i = 0;
    while (i < d->queueCount && d->queues[i].queue != queue) i++;
    if (i < 32) { d->queues[i].queue = queue; d->queues[i].family = family; if (i == d->queueCount) d->queueCount++; }
    pthread_mutex_unlock(&lock);
}

static VKAPI_ATTR void VKAPI_CALL GetDeviceQueue(VkDevice device, uint32_t family, uint32_t index, VkQueue* queue)
{
    Device* d = DeviceOf(device);
    d->GetDeviceQueue(device, family, index, queue);
    if (*queue) Remember(d, *queue, family);
}

static VKAPI_ATTR void VKAPI_CALL GetDeviceQueue2(VkDevice device, const VkDeviceQueueInfo2* info, VkQueue* queue)
{
    Device* d = DeviceOf(device);
    ((PFN_vkGetDeviceQueue2)d->next(device, "vkGetDeviceQueue2"))(device, info, queue);
    if (*queue) Remember(d, *queue, info->queueFamilyIndex);
}

static VKAPI_ATTR void VKAPI_CALL DestroyDevice(VkDevice device, const VkAllocationCallbacks* a)
{
    if (!device) return;
    Device* d = DeviceOf(device);
    Forget(d);
    for (int i = 0; i < 4; i++) if (devices[i] == d) devices[i] = NULL;
    d->DestroyDevice(device, a);
    free(d);
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateInstance(const VkInstanceCreateInfo* info, const VkAllocationCallbacks* a, VkInstance* instance)
{
    VkLayerInstanceCreateInfo* link = (VkLayerInstanceCreateInfo*)info->pNext;
    while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) link = (VkLayerInstanceCreateInfo*)link->pNext;
    if (!link) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr next = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    VkResult result = ((PFN_vkCreateInstance)next(NULL, "vkCreateInstance"))(info, a, instance);
    if (result != VK_SUCCESS) return result;
    for (int i = 0; i < 4; i++) if (!instances[i].instance) { instances[i] = (Instance) { *instance, next }; break; }
    return result;
}

static VKAPI_ATTR void VKAPI_CALL DestroyInstance(VkInstance instance, const VkAllocationCallbacks* a)
{
    Instance* i = instance ? InstanceOf(instance) : NULL;
    if (!i) return;
    PFN_vkDestroyInstance destroy = (PFN_vkDestroyInstance)i->next(instance, "vkDestroyInstance");
    i->instance = NULL;
    destroy(instance, a);
}

static VKAPI_ATTR VkResult VKAPI_CALL CreateDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo* info, const VkAllocationCallbacks* a, VkDevice* device)
{
    Instance* owner = InstanceOf(physical);
    VkLayerDeviceCreateInfo* link = NULL, *data = NULL;
    for (VkLayerDeviceCreateInfo* at = (VkLayerDeviceCreateInfo*)info->pNext; at; at = (VkLayerDeviceCreateInfo*)at->pNext) {
        if (at->sType != VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO) continue;
        if (at->function == VK_LAYER_LINK_INFO) link = at;
        if (at->function == VK_LOADER_DATA_CALLBACK) data = at;
    }
    if (!link || !data || !owner) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr nextInstance = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr next = link->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    VkResult result = ((PFN_vkCreateDevice)nextInstance(owner->instance, "vkCreateDevice"))(physical, info, a, device);
    if (result != VK_SUCCESS) return result;
    Device* d = calloc(1, sizeof *d);
    int place = 0;
    while (place < 4 && devices[place]) place++;
    if (!d || place == 4) { free(d); ((PFN_vkDestroyDevice)next(*device, "vkDestroyDevice"))(*device, a); return VK_ERROR_OUT_OF_HOST_MEMORY; }
    d->device = *device; d->physical = physical; d->next = next; d->setLoaderData = data->u.pfnSetDeviceLoaderData;
#define X(n) d->n = (PFN_vk##n)next(*device, "vk" #n);
    DEVICE_FUNCTIONS(X)
#undef X
    ((PFN_vkGetPhysicalDeviceMemoryProperties)owner->next(owner->instance, "vkGetPhysicalDeviceMemoryProperties"))(physical, &d->memory);
    d->familyCount = 16;
    ((PFN_vkGetPhysicalDeviceQueueFamilyProperties)owner->next(owner->instance, "vkGetPhysicalDeviceQueueFamilyProperties"))(physical, &d->familyCount, d->families);
    devices[place] = d;
    static pthread_once_t once = PTHREAD_ONCE_INIT;
    pthread_once(&once, Connect);
    return result;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL GetDeviceProc(VkDevice device, const char* name)
{
#define OURS(n) if (strcmp(name, "vk" #n) == 0) return (PFN_vkVoidFunction)n;
    if (strcmp(name, "vkGetDeviceProcAddr") == 0) return (PFN_vkVoidFunction)GetDeviceProc;
    OURS(DestroyDevice) OURS(GetDeviceQueue) OURS(GetDeviceQueue2)
    Device* d = DeviceOf(device);
    PFN_vkVoidFunction next = d->next(device, name);
    if (!next) return NULL;
    OURS(CreateSwapchainKHR) OURS(DestroySwapchainKHR) OURS(QueuePresentKHR)
    return next;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL GetInstanceProc(VkInstance instance, const char* name)
{
    if (strcmp(name, "vkGetInstanceProcAddr") == 0) return (PFN_vkVoidFunction)GetInstanceProc;
    if (strcmp(name, "vkGetDeviceProcAddr") == 0) return (PFN_vkVoidFunction)GetDeviceProc;
    OURS(CreateInstance) OURS(DestroyInstance) OURS(CreateDevice) OURS(DestroyDevice) OURS(GetDeviceQueue) OURS(GetDeviceQueue2)
    OURS(CreateSwapchainKHR) OURS(DestroySwapchainKHR) OURS(QueuePresentKHR)
    Instance* i = instance ? InstanceOf(instance) : NULL;
    return i ? i->next(instance, name) : NULL;
}

EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* v)
{
    if (v->loaderLayerInterfaceVersion < 2) return VK_ERROR_INITIALIZATION_FAILED;
    v->loaderLayerInterfaceVersion = 2;
    v->pfnGetInstanceProcAddr = GetInstanceProc;
    v->pfnGetDeviceProcAddr = GetDeviceProc;
    v->pfnGetPhysicalDeviceProcAddr = NULL;
    return VK_SUCCESS;
}
