#pragma once

#include "MediaFoundation.h"
#include <chrono>
#include <string>
#include <vector>

inline constexpr DWORD FrameWidth = 1280;
inline constexpr DWORD FrameHeight = 720;
inline constexpr DWORD LumaBytes = FrameWidth * FrameHeight;
inline constexpr DWORD FrameBytes = LumaBytes * 3 / 2;
inline constexpr DWORD FramesPerSecond = 30;
inline constexpr DWORD ProgramClassFamily = 0xb04c8f73;
inline constexpr auto CameraName = L"Fluxelier";

class ProgramFrames
{
    struct Mapping;
    std::wstring name_;
    std::vector<BYTE> publisherSid_;
    HANDLE mapping_ = nullptr;
    Mapping* frames_ = nullptr;
    ULONGLONG retryAt_ = 0;
    bool global_ = false;

    void Connect();
public:
    HRESULT Initialize(REFCLSID clazz, PSID sid, bool global);
    ~ProgramFrames();
    void Read(BYTE* frame);
    void Disconnect();
};

HRESULT CreateProgramSource(REFCLSID clazz, PSID publisherSid, bool global, IMFAttributes* attributes, IMFMediaSource** source);
