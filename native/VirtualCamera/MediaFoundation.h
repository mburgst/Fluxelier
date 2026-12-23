#pragma once

#include <windows.h>
#include <devpropdef.h>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <ks.h>
#include <ksmedia.h>
#include <ksproxy.h>
#include <wrl/client.h>
#include <atomic>

// Windows SDK ABI declarations absent from the bundled build toolchain's headers.
struct IMFMediaStream2 : IMFMediaStream
{
    virtual HRESULT STDMETHODCALLTYPE SetStreamState(MF_STREAM_STATE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetStreamState(MF_STREAM_STATE* value) = 0;
};
inline constexpr GUID MediaStream2Id{0xc5bc37d6, 0x75c7, 0x46a1, {0xa1, 0x32, 0x81, 0xb5, 0xf7, 0x23, 0xc2, 0x0f}};

enum MFSampleAllocatorUsage
{
    MFSampleAllocatorUsage_UsesProvidedAllocator,
    MFSampleAllocatorUsage_UsesCustomAllocator,
    MFSampleAllocatorUsage_DoesNotAllocate
};
struct IMFSampleAllocatorControl : IUnknown
{
    virtual HRESULT STDMETHODCALLTYPE SetDefaultAllocator(DWORD streamId, IUnknown* allocator) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAllocatorUsage(DWORD streamId, DWORD* inputId, MFSampleAllocatorUsage* usage) = 0;
};
inline constexpr GUID SampleAllocatorControlId{0xda62b958, 0x3a38, 0x4a97, {0xbd, 0x27, 0x14, 0x9c, 0x64, 0x0c, 0x07, 0x71}};

enum MFVirtualCameraType { MFVirtualCameraType_SoftwareCameraSource };
enum MFVirtualCameraLifetime { MFVirtualCameraLifetime_Session, MFVirtualCameraLifetime_System };
enum MFVirtualCameraAccess { MFVirtualCameraAccess_CurrentUser, MFVirtualCameraAccess_AllUsers };
struct IMFCameraSyncObject;
struct IMFVirtualCamera : IMFAttributes
{
    virtual HRESULT STDMETHODCALLTYPE AddDeviceSourceInfo(LPCWSTR info) = 0;
    virtual HRESULT STDMETHODCALLTYPE AddProperty(const DEVPROPKEY*, DEVPROPTYPE, const BYTE*, ULONG) = 0;
    virtual HRESULT STDMETHODCALLTYPE AddRegistryEntry(LPCWSTR, LPCWSTR, DWORD, const BYTE*, ULONG) = 0;
    virtual HRESULT STDMETHODCALLTYPE Start(IMFAsyncCallback*) = 0;
    virtual HRESULT STDMETHODCALLTYPE Stop() = 0;
    virtual HRESULT STDMETHODCALLTYPE Remove() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetMediaSource(IMFMediaSource**) = 0;
    virtual HRESULT STDMETHODCALLTYPE SendCameraProperty(REFGUID, ULONG, ULONG, void*, ULONG, void*, ULONG, ULONG*) = 0;
    virtual HRESULT STDMETHODCALLTYPE CreateSyncEvent(REFGUID, ULONG, ULONG, HANDLE, IMFCameraSyncObject**) = 0;
    virtual HRESULT STDMETHODCALLTYPE CreateSyncSemaphore(REFGUID, ULONG, ULONG, HANDLE, LONG, IMFCameraSyncObject**) = 0;
    virtual HRESULT STDMETHODCALLTYPE Shutdown() = 0;
};

using CreateVirtualCamera = HRESULT (WINAPI*)(MFVirtualCameraType, MFVirtualCameraLifetime, MFVirtualCameraAccess,
    LPCWSTR, LPCWSTR, const GUID*, ULONG, IMFVirtualCamera**);

inline constexpr GUID StreamIdKey{0x11bd5120, 0xd124, 0x446b, {0x88, 0xe6, 0x17, 0x06, 0x02, 0x57, 0xff, 0xf9}};
inline constexpr GUID StreamCategoryKey{0x2939e7b8, 0xa62e, 0x4579, {0xb6, 0x74, 0xd4, 0x07, 0x3d, 0xfa, 0xbb, 0xba}};
inline constexpr GUID FrameServerSharedKey{0x1cb378e9, 0xb279, 0x41d4, {0xaf, 0x97, 0x34, 0xa2, 0x43, 0xe6, 0x83, 0x20}};
inline constexpr GUID FrameSourceTypesKey{0x17145fd1, 0x1b2b, 0x423c, {0x80, 0x01, 0x2b, 0x68, 0x33, 0xed, 0x35, 0x88}};

using Microsoft::WRL::ComPtr;

inline std::atomic<long> ModuleObjects;
struct ModuleObject
{
    ModuleObject() { ++ModuleObjects; }
    ~ModuleObject() { --ModuleObjects; }
};

#define RETURN_IF_FAILED(expression) do { const auto result = (expression); if (FAILED(result)) return result; } while (false)

class ComApartment
{
    HRESULT result_ = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
public:
    ~ComApartment() { if (SUCCEEDED(result_)) CoUninitialize(); }
    HRESULT Result() const { return result_; }
};
