#include "ProgramFrames.h"
#include <sddl.h>
#include <algorithm>
#include <memory>
#include <mutex>
#include <new>
#include <cwchar>

namespace
{
struct FreeLocal { void operator()(void* value) const { if (value) LocalFree(value); } };
using LocalSid = std::unique_ptr<void, FreeLocal>;

HRESULT PublisherSid(REFCLSID clazz, LocalSid& sid)
{
    wchar_t id[40], key[100], text[192];
    if (!StringFromGUID2(clazz, id, ARRAYSIZE(id))) return E_INVALIDARG;
    swprintf(key, ARRAYSIZE(key), L"SOFTWARE\\Classes\\CLSID\\%ls", id);
    DWORD size = sizeof(text);
    const auto status = RegGetValueW(HKEY_LOCAL_MACHINE, key, L"FluxelierPublisherSid", RRF_RT_REG_SZ,
        nullptr, text, &size);
    if (status != ERROR_SUCCESS) return HRESULT_FROM_WIN32(status);
    PSID value = nullptr;
    if (!ConvertStringSidToSidW(text, &value)) return HRESULT_FROM_WIN32(GetLastError());
    sid.reset(value);
    return S_OK;
}

class Activation final : public IMFActivate, private ModuleObject
{
    std::atomic<ULONG> references_{1};
    const CLSID clazz_;
    std::mutex lock_;
    ComPtr<IMFAttributes> attributes_;
    ComPtr<IMFMediaSource> source_;
public:
    explicit Activation(REFCLSID clazz) : clazz_(clazz) {}
    HRESULT Initialize() { return MFCreateAttributes(&attributes_, 4); }
    STDMETHODIMP QueryInterface(REFIID id, void** result) override
    {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (id != IID_IUnknown && id != IID_IMFActivate && id != IID_IMFAttributes) return E_NOINTERFACE;
        *result = static_cast<IMFActivate*>(this);
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ++references_; }
    STDMETHODIMP_(ULONG) Release() override
    {
        const auto count = --references_;
        if (!count) delete this;
        return count;
    }
    STDMETHODIMP ActivateObject(REFIID id, void** result) override
    {
        if (!result) return E_POINTER;
        *result = nullptr;
        std::lock_guard guard(lock_);
        if (!source_)
        {
            LocalSid sid;
            RETURN_IF_FAILED(PublisherSid(clazz_, sid));
            RETURN_IF_FAILED(CreateProgramSource(clazz_, sid.get(), true, attributes_.Get(), &source_));
        }
        return source_->QueryInterface(id, result);
    }
    STDMETHODIMP ShutdownObject() override
    {
        ComPtr<IMFMediaSource> source;
        { std::lock_guard guard(lock_); source.Swap(source_); }
        return source ? source->Shutdown() : S_OK;
    }
    STDMETHODIMP DetachObject() override
    {
        std::lock_guard guard(lock_);
        source_.Reset();
        return S_OK;
    }

#define ATTRIBUTE(method, args, call) STDMETHODIMP method args override { return attributes_->method call; }
    ATTRIBUTE(GetItem, (REFGUID key, PROPVARIANT* value), (key, value))
    ATTRIBUTE(GetItemType, (REFGUID key, MF_ATTRIBUTE_TYPE* type), (key, type))
    ATTRIBUTE(CompareItem, (REFGUID key, REFPROPVARIANT value, BOOL* result), (key, value, result))
    ATTRIBUTE(Compare, (IMFAttributes* other, MF_ATTRIBUTES_MATCH_TYPE type, BOOL* result), (other, type, result))
    ATTRIBUTE(GetUINT32, (REFGUID key, UINT32* value), (key, value))
    ATTRIBUTE(GetUINT64, (REFGUID key, UINT64* value), (key, value))
    ATTRIBUTE(GetDouble, (REFGUID key, double* value), (key, value))
    ATTRIBUTE(GetGUID, (REFGUID key, GUID* value), (key, value))
    ATTRIBUTE(GetStringLength, (REFGUID key, UINT32* size), (key, size))
    ATTRIBUTE(GetString, (REFGUID key, LPWSTR text, UINT32 size, UINT32* length), (key, text, size, length))
    ATTRIBUTE(GetAllocatedString, (REFGUID key, LPWSTR* text, UINT32* length), (key, text, length))
    ATTRIBUTE(GetBlobSize, (REFGUID key, UINT32* length), (key, length))
    ATTRIBUTE(GetBlob, (REFGUID key, UINT8* data, UINT32 size, UINT32* length), (key, data, size, length))
    ATTRIBUTE(GetAllocatedBlob, (REFGUID key, UINT8** data, UINT32* length), (key, data, length))
    ATTRIBUTE(GetUnknown, (REFGUID key, REFIID id, void** result), (key, id, result))
    ATTRIBUTE(SetItem, (REFGUID key, REFPROPVARIANT value), (key, value))
    ATTRIBUTE(DeleteItem, (REFGUID key), (key))
    ATTRIBUTE(DeleteAllItems, (), ())
    ATTRIBUTE(SetUINT32, (REFGUID key, UINT32 value), (key, value))
    ATTRIBUTE(SetUINT64, (REFGUID key, UINT64 value), (key, value))
    ATTRIBUTE(SetDouble, (REFGUID key, double value), (key, value))
    ATTRIBUTE(SetGUID, (REFGUID key, REFGUID value), (key, value))
    ATTRIBUTE(SetString, (REFGUID key, LPCWSTR value), (key, value))
    ATTRIBUTE(SetBlob, (REFGUID key, const UINT8* data, UINT32 length), (key, data, length))
    ATTRIBUTE(SetUnknown, (REFGUID key, IUnknown* value), (key, value))
    ATTRIBUTE(LockStore, (), ())
    ATTRIBUTE(UnlockStore, (), ())
    ATTRIBUTE(GetCount, (UINT32* count), (count))
    ATTRIBUTE(GetItemByIndex, (UINT32 index, GUID* key, PROPVARIANT* value), (index, key, value))
    ATTRIBUTE(CopyAllItems, (IMFAttributes* target), (target))
#undef ATTRIBUTE
};

class CameraFactory final : public IClassFactory, private ModuleObject
{
    std::atomic<ULONG> references_{1};
    const CLSID clazz_;
public:
    explicit CameraFactory(REFCLSID clazz) : clazz_(clazz) {}
    STDMETHODIMP QueryInterface(REFIID id, void** result) override
    {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (id != IID_IUnknown && id != IID_IClassFactory) return E_NOINTERFACE;
        *result = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ++references_; }
    STDMETHODIMP_(ULONG) Release() override
    {
        const auto count = --references_;
        if (!count) delete this;
        return count;
    }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID id, void** result) override
    {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        ComPtr<Activation> activation;
        activation.Attach(new (std::nothrow) Activation(clazz_));
        if (!activation) return E_OUTOFMEMORY;
        RETURN_IF_FAILED(activation->Initialize());
        return activation->QueryInterface(id, result);
    }
    STDMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) ++ModuleObjects;
        else --ModuleObjects;
        return S_OK;
    }
};

struct RunningCamera
{
    ComApartment apartment;
    HMODULE sensorGroup = nullptr;
    ComPtr<IMFVirtualCamera> camera;
    bool mediaFoundation = false;
    ~RunningCamera()
    {
        if (camera)
        {
            camera->Remove();
            camera->Shutdown();
            camera.Reset();
        }
        if (sensorGroup) FreeLibrary(sensorGroup);
        if (mediaFoundation) MFShutdown();
    }

    HRESULT Start(REFCLSID clazz)
    {
        RETURN_IF_FAILED(apartment.Result());
        RETURN_IF_FAILED(MFStartup(MF_VERSION));
        mediaFoundation = true;
        sensorGroup = LoadLibraryExW(L"mfsensorgroup.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!sensorGroup) return HRESULT_FROM_WIN32(GetLastError());
        const auto create = reinterpret_cast<CreateVirtualCamera>(GetProcAddress(sensorGroup, "MFCreateVirtualCamera"));
        if (!create) return HRESULT_FROM_WIN32(GetLastError());
        wchar_t source[40];
        if (!StringFromGUID2(clazz, source, ARRAYSIZE(source))) return E_INVALIDARG;
        RETURN_IF_FAILED(create(MFVirtualCameraType_SoftwareCameraSource, MFVirtualCameraLifetime_Session,
            MFVirtualCameraAccess_CurrentUser, CameraName, source, nullptr, 0, &camera));
        return camera->Start(nullptr);
    }
};
}

STDAPI DllGetClassObject(REFCLSID clazz, REFIID id, void** result)
{
    if (!result) return E_POINTER;
    *result = nullptr;
    if (clazz.Data1 != ProgramClassFamily) return CLASS_E_CLASSNOTAVAILABLE;
    ComPtr<CameraFactory> factory;
    factory.Attach(new (std::nothrow) CameraFactory(clazz));
    return factory ? factory->QueryInterface(id, result) : E_OUTOFMEMORY;
}

STDAPI DllCanUnloadNow()
{
    return ModuleObjects == 0 ? S_OK : S_FALSE;
}

extern "C" __declspec(dllexport) HRESULT FluxelierStartCamera(const GUID* clazz, wchar_t* symbolicLink, UINT32 capacity,
    RunningCamera** result)
{
    if (!clazz || !symbolicLink || !result) return E_POINTER;
    *result = nullptr;
    std::unique_ptr<RunningCamera> camera(new (std::nothrow) RunningCamera());
    if (!camera) return E_OUTOFMEMORY;
    RETURN_IF_FAILED(camera->Start(*clazz));
    RETURN_IF_FAILED(camera->camera->GetString(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, symbolicLink, capacity, nullptr));
    *result = camera.release();
    return S_OK;
}

extern "C" __declspec(dllexport) void FluxelierStopCamera(RunningCamera* camera) { delete camera; }

static HRESULT FindDevice(LPCWSTR symbolicLink, IMFActivate** result)
{
    *result = nullptr;
    ComPtr<IMFAttributes> attributes;
    RETURN_IF_FAILED(MFCreateAttributes(&attributes, 1));
    RETURN_IF_FAILED(attributes->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID));
    IMFActivate** devices = nullptr;
    UINT32 count = 0;
    RETURN_IF_FAILED(MFEnumDeviceSources(attributes.Get(), &devices, &count));
    for (UINT32 i = 0; i < count; ++i)
    {
        wchar_t link[2048];
        if (!*result && SUCCEEDED(devices[i]->GetString(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK,
            link, ARRAYSIZE(link), nullptr)) && _wcsicmp(link, symbolicLink) == 0)
        {
            *result = devices[i];
            (*result)->AddRef();
        }
        devices[i]->Release();
    }
    CoTaskMemFree(devices);
    return *result ? S_OK : HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
}

extern "C" __declspec(dllexport) HRESULT FluxelierReadTestFrame(const GUID* clazz, LPCWSTR publisher, LPCWSTR symbolicLink,
    BYTE* bytes, DWORD size)
{
    if (!clazz || !publisher || !bytes || size != FrameBytes) return E_INVALIDARG;
    ComApartment apartment;
    RETURN_IF_FAILED(apartment.Result());
    RETURN_IF_FAILED(MFStartup(MF_VERSION));
    struct ShutdownMf { ~ShutdownMf() { MFShutdown(); } } shutdownMf;
    ComPtr<IMFMediaSource> source;
    ComPtr<IMFActivate> device;
    if (symbolicLink)
    {
        RETURN_IF_FAILED(FindDevice(symbolicLink, &device));
        RETURN_IF_FAILED(device->ActivateObject(IID_PPV_ARGS(&source)));
    }
    else
    {
        PSID converted = nullptr;
        if (!ConvertStringSidToSidW(publisher, &converted)) return HRESULT_FROM_WIN32(GetLastError());
        LocalSid sid(converted);
        RETURN_IF_FAILED(CreateProgramSource(*clazz, sid.get(), false, nullptr, &source));
    }
    struct ShutdownSource { IMFMediaSource* source; ~ShutdownSource() { source->Shutdown(); } } shutdown{source.Get()};
    ComPtr<IMFSourceReader> reader;
    RETURN_IF_FAILED(MFCreateSourceReaderFromMediaSource(source.Get(), nullptr, &reader));
    int captured = 0;
    for (int attempt = 0; attempt < 10; ++attempt)
    {
        ComPtr<IMFSample> sample;
        DWORD flags = 0;
        RETURN_IF_FAILED(reader->ReadSample(MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, nullptr, &flags, nullptr, &sample));
        if (!sample || ++captured < 5) continue;
        ComPtr<IMFMediaBuffer> buffer;
        RETURN_IF_FAILED(sample->ConvertToContiguousBuffer(&buffer));
        BYTE* data = nullptr;
        DWORD length = 0;
        RETURN_IF_FAILED(buffer->Lock(&data, nullptr, &length));
        if (length == size) std::copy_n(data, length, bytes);
        buffer->Unlock();
        return length == size ? S_OK : E_UNEXPECTED;
    }
    return E_FAIL;
}
