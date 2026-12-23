#include "ProgramFrames.h"
#include <aclapi.h>
#include <sddl.h>
#include <algorithm>
#include <cstring>

struct ProgramFrames::Mapping
{
    volatile LONG64 requestedAt;
    volatile LONG64 sequence;
    volatile LONG64 publishedAt;
    BYTE pixels[FrameBytes];
};

HRESULT ProgramFrames::Initialize(REFCLSID clazz, PSID sid, bool global)
{
    if (!IsValidSid(sid)) return E_INVALIDARG;
    wchar_t text[40];
    if (!StringFromGUID2(clazz, text, ARRAYSIZE(text))) return E_INVALIDARG;
    try
    {
        // Unlike named pipes, the Windows object manager is case-sensitive for these names.
        for (auto* ch = text; *ch; ++ch) if (*ch >= L'a' && *ch <= L'f') *ch = *ch - L'a' + L'A';
        global_ = global;
        name_ = std::wstring(global ? L"Global\\Fluxelier.VirtualCamera.2." : L"Local\\Fluxelier.VirtualCamera.2.") + text;
        publisherSid_.resize(GetLengthSid(sid));
        std::memcpy(publisherSid_.data(), sid, publisherSid_.size());
        return S_OK;
    }
    catch (const std::bad_alloc&) { return E_OUTOFMEMORY; }
}

ProgramFrames::~ProgramFrames() { Disconnect(); }

void ProgramFrames::Disconnect()
{
    if (frames_) UnmapViewOfFile(frames_);
    if (mapping_) CloseHandle(mapping_);
    frames_ = nullptr;
    mapping_ = nullptr;
    retryAt_ = 0;
}

void ProgramFrames::Connect()
{
    const auto now = GetTickCount64();
    if (now < retryAt_) return;
    retryAt_ = now + 250;
    LPWSTR publisher = nullptr;
    if (!ConvertSidToStringSidW(publisherSid_.data(), &publisher)) return;
    wchar_t sddl[384];
    swprintf(sddl, ARRAYSIZE(sddl), L"D:P(A;;GA;;;SY)(A;;GA;;;LS)(A;;0x00020006;;;%ls)S:(ML;;NW;;;ME)", publisher);
    LocalFree(publisher);
    PSID owner = nullptr;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SDDL_REVISION_1, &descriptor, nullptr)) return;
    SECURITY_ATTRIBUTES security{sizeof(SECURITY_ATTRIBUTES), descriptor, FALSE};
    mapping_ = CreateFileMappingW(INVALID_HANDLE_VALUE, &security, PAGE_READWRITE, 0, sizeof(Mapping), name_.c_str());
    LocalFree(descriptor);
    if (!mapping_) return;

    descriptor = nullptr;
    const DWORD queried = GetSecurityInfo(mapping_, SE_KERNEL_OBJECT, OWNER_SECURITY_INFORMATION,
        &owner, nullptr, nullptr, nullptr, &descriptor);
    const bool expectedOwner = queried == ERROR_SUCCESS && owner && (global_
        ? IsWellKnownSid(owner, WinLocalServiceSid) || IsWellKnownSid(owner, WinLocalSystemSid)
        : EqualSid(owner, publisherSid_.data()));
    LocalFree(descriptor);
    if (expectedOwner) frames_ = static_cast<Mapping*>(MapViewOfFile(mapping_, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(Mapping)));
    if (!frames_)
    {
        CloseHandle(mapping_);
        mapping_ = nullptr;
    }
}

void ProgramFrames::Read(BYTE* frame)
{
    if (!frames_) Connect();
    if (frames_)
    {
        InterlockedExchange64(&frames_->requestedAt, static_cast<LONG64>(GetTickCount64()));
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            const auto sequence = InterlockedCompareExchange64(&frames_->sequence, 0, 0);
            const auto published = InterlockedCompareExchange64(&frames_->publishedAt, 0, 0);
            const auto now = static_cast<LONG64>(GetTickCount64());
            if (sequence > 0 && !(sequence & 1) && published > 0 && published <= now && now - published <= 500)
            {
                std::memcpy(frame, frames_->pixels, FrameBytes);
                if (InterlockedCompareExchange64(&frames_->sequence, 0, 0) == sequence) return;
            }
        }
    }
    std::memset(frame, 16, LumaBytes);
    std::memset(frame + LumaBytes, 128, FrameBytes - LumaBytes);
}

extern "C" __declspec(dllexport) void FluxelierConvertCameraFrame(const BYTE* rgba, BYTE* nv12)
{
    // BT.709 studio range. GL supplies bottom-up RGBA, Windows consumes top-down NV12.
    for (DWORD row = 0; row < FrameHeight; row += 2)
    {
        const auto* top = rgba + (FrameHeight - 1 - row) * FrameWidth * 4;
        const auto* bottom = top - FrameWidth * 4;
        auto* yTop = nv12 + row * FrameWidth;
        auto* yBottom = yTop + FrameWidth;
        auto* chroma = nv12 + LumaBytes + row / 2 * FrameWidth;
        for (DWORD x = 0; x < FrameWidth; x += 2)
        {
            const auto* a = top + x * 4;
            const auto* b = a + 4;
            const auto* c = bottom + x * 4;
            const auto* d = c + 4;
            const auto luma = [](const BYTE* p) { return static_cast<BYTE>(16 + ((47 * p[0] + 157 * p[1] + 16 * p[2] + 128) >> 8)); };
            yTop[x] = luma(a);
            yTop[x + 1] = luma(b);
            yBottom[x] = luma(c);
            yBottom[x + 1] = luma(d);
            const int red = a[0] + b[0] + c[0] + d[0];
            const int green = a[1] + b[1] + c[1] + d[1];
            const int blue = a[2] + b[2] + c[2] + d[2];
            chroma[x] = static_cast<BYTE>(128 + ((-26 * red - 86 * green + 112 * blue + 512) >> 10));
            chroma[x + 1] = static_cast<BYTE>(128 + ((112 * red - 102 * green - 10 * blue + 512) >> 10));
        }
    }
}
