// SPDX-License-Identifier: MIT
#include "SpoutDX.h"
#include <cstring>
#include <memory>

namespace {
constexpr unsigned MaxWidth = 1920;
constexpr unsigned MaxHeight = 1080;
constexpr unsigned MaxPixels = MaxWidth * MaxHeight;
constexpr size_t NameCapacity = 256;

struct Endpoint {
    spoutDX spout;
    char name[NameCapacity]{};
    ID3D11Texture2D* staging = nullptr;
    HANDLE senderHandle = nullptr;
    bool pending = false;
    bool readyForCopy = false;
    bool sender = false;

    void resetStaging() {
        if (staging) staging->Release();
        staging = nullptr;
        pending = false;
    }

    ~Endpoint() {
        resetStaging();
        if (sender) spout.ReleaseSender();
        else spout.ReleaseReceiver();
        spout.CloseDirectX11();
    }
};

bool validSize(unsigned width, unsigned height) {
    return width > 0 && height > 0 && width <= MaxWidth && height <= MaxWidth &&
        static_cast<unsigned long long>(width) * height <= MaxPixels;
}

bool rgba(DXGI_FORMAT format) {
    return format == DXGI_FORMAT_R8G8B8A8_UNORM || format == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
}

bool bgrx(DXGI_FORMAT format) {
    return format == DXGI_FORMAT_B8G8R8X8_UNORM || format == DXGI_FORMAT_B8G8R8X8_UNORM_SRGB;
}

bool supported(DXGI_FORMAT format) {
    return rgba(format) || bgrx(format) || format == DXGI_FORMAT_B8G8R8A8_UNORM || format == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
}

void copyPixels(unsigned char* destination, const D3D11_MAPPED_SUBRESOURCE& mapped,
    const D3D11_TEXTURE2D_DESC& desc, bool opaque) {
    for (unsigned y = 0; y < desc.Height; ++y) {
        auto* output = destination + static_cast<size_t>(y) * desc.Width * 4;
        const auto* input = static_cast<const unsigned char*>(mapped.pData) + static_cast<size_t>(y) * mapped.RowPitch;
        if (rgba(desc.Format)) std::memcpy(output, input, desc.Width * 4);
        else {
            for (unsigned x = 0; x < desc.Width; ++x, input += 4, output += 4) {
                output[0] = input[2];
                output[1] = input[1];
                output[2] = input[0];
                output[3] = opaque ? 255 : input[3];
            }
        }
    }
}
}

#define EXPORT extern "C" __declspec(dllexport)

EXPORT int flux_spout_list(char* names, int capacity) noexcept {
    if (!names || capacity < 1 || capacity > 256) return -1;
    try {
        spoutDX registry;
        auto senderNames = registry.GetSenderList();
        int count = 0;
        for (const auto& name : senderNames) {
            if (count == capacity) break;
            if (name.empty() || name.size() >= NameCapacity) continue;
            std::memcpy(names + count * NameCapacity, name.c_str(), name.size() + 1);
            ++count;
        }
        return count;
    } catch (...) { return -1; }
}

EXPORT Endpoint* flux_spout_open(const char* name, int send) noexcept {
    if (!name || !*name || std::strlen(name) >= NameCapacity) return nullptr;
    try {
        auto endpoint = std::make_unique<Endpoint>();
        std::strcpy(endpoint->name, name);
        endpoint->sender = send != 0;
        if (!endpoint->spout.OpenDirectX11()) return nullptr;
        if (endpoint->sender) {
            if (endpoint->spout.GetSenderIndex(name) >= 0) return nullptr;
            endpoint->spout.SetSenderName(name);
            endpoint->spout.SetSenderFormat(DXGI_FORMAT_R8G8B8A8_UNORM);
        } else {
            endpoint->spout.SetReceiverName(name);
            endpoint->spout.SetAdapterAuto(true);
        }
        return endpoint.release();
    } catch (...) { return nullptr; }
}

EXPORT void flux_spout_close(Endpoint* endpoint) noexcept { delete endpoint; }

EXPORT int flux_spout_send(Endpoint* endpoint, const unsigned char* pixels, unsigned width, unsigned height) noexcept {
    if (!endpoint || !endpoint->sender || !pixels || !validSize(width, height)) return -1;
    try {
        if (!endpoint->spout.SendImage(pixels, width, height)) return 0;
        // Spout resolves races between senders by renaming the later one. Keep the requested identity exact.
        return std::strcmp(endpoint->spout.GetName(), endpoint->name) == 0 ? 1 : -1;
    } catch (...) { return -1; }
}

// 1 is a frame, 2 reports the required buffer size, 0 means no new frame, and negative values end this attempt.
EXPORT int flux_spout_receive(Endpoint* endpoint, unsigned char* pixels, size_t capacity,
    unsigned* width, unsigned* height) noexcept {
    if (!endpoint || endpoint->sender || !width || !height) return -1;
    try {
        DWORD format = 0;
        HANDLE shared = nullptr;
        if (!endpoint->spout.GetSenderInfo(endpoint->name, *width, *height, shared, format) || !shared) return -2;
        if (!validSize(*width, *height) ||
            (!supported(static_cast<DXGI_FORMAT>(format)) && format != 21 && format != 22)) return -3;
        if (!endpoint->spout.ReceiveTexture() || !endpoint->spout.IsConnected() ||
            std::strcmp(endpoint->spout.GetSenderName(), endpoint->name) != 0) return -4;
        auto* texture = endpoint->spout.GetSenderTexture();
        auto* context = endpoint->spout.GetDX11Context();
        auto* device = endpoint->spout.GetDX11Device();
        if (!texture || !context || !device) return -4;
        D3D11_TEXTURE2D_DESC desc{};
        texture->GetDesc(&desc);
        *width = desc.Width;
        *height = desc.Height;
        if (!validSize(*width, *height) || !supported(desc.Format)) return -3;

        const auto currentHandle = endpoint->spout.GetSenderHandle();
        const bool changed = endpoint->spout.IsUpdated();
        if (changed || endpoint->senderHandle != currentHandle) {
            endpoint->resetStaging();
            endpoint->senderHandle = currentHandle;
        }
        endpoint->readyForCopy |= endpoint->spout.IsFrameNew();
        if (!pixels || capacity < static_cast<size_t>(desc.Width) * desc.Height * 4) return 2;
        if (!endpoint->staging) {
            auto stagingDesc = desc;
            stagingDesc.Usage = D3D11_USAGE_STAGING;
            stagingDesc.BindFlags = stagingDesc.MiscFlags = 0;
            stagingDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            if (FAILED(device->CreateTexture2D(&stagingDesc, nullptr, &endpoint->staging))) return -4;
        }
        bool copied = false;
        if (endpoint->pending) {
            D3D11_MAPPED_SUBRESOURCE mapped{};
            auto result = context->Map(endpoint->staging, 0, D3D11_MAP_READ, D3D11_MAP_FLAG_DO_NOT_WAIT, &mapped);
            if (result == DXGI_ERROR_WAS_STILL_DRAWING) return 0;
            if (FAILED(result)) return -4;
            copyPixels(pixels, mapped, desc, bgrx(desc.Format) || format == 22);
            context->Unmap(endpoint->staging, 0);
            endpoint->pending = false;
            copied = true;
        }
        if (endpoint->readyForCopy) {
            context->CopyResource(endpoint->staging, texture);
            context->Flush();
            endpoint->pending = true;
            endpoint->readyForCopy = false;
        }
        return copied ? 1 : 0;
    } catch (...) { return -1; }
}
