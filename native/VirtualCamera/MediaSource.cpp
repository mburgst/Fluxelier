#include "ProgramFrames.h"
#include <array>
#include <atomic>
#include <condition_variable>
#include <mutex>
#include <new>
#include <thread>

namespace
{
using Clock = std::chrono::steady_clock;
constexpr auto SamplePeriod = std::chrono::nanoseconds(1'000'000'000 / FramesPerSecond);
constexpr LONGLONG SampleDuration = 10'000'000 / FramesPerSecond;
constexpr DWORD StreamId = 0;

template<class Interface>
class MediaEvents : public Interface
{
protected:
    ComPtr<IMFMediaEventQueue> events_;
public:
    STDMETHODIMP GetEvent(DWORD flags, IMFMediaEvent** result) override { return events_->GetEvent(flags, result); }
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback* callback, IUnknown* state) override { return events_->BeginGetEvent(callback, state); }
    STDMETHODIMP EndGetEvent(IMFAsyncResult* result, IMFMediaEvent** event) override { return events_->EndGetEvent(result, event); }
    STDMETHODIMP QueueEvent(MediaEventType type, REFGUID extendedType, HRESULT status, const PROPVARIANT* value) override
    { return events_->QueueEventParamVar(type, extendedType, status, value); }
};

class Stream final : public MediaEvents<IMFMediaStream2>
{
    // Stream references keep its containing source alive. It does not own a separate source reference.
    IMFMediaSource& parent_;
    std::mutex lock_;
    std::condition_variable changed_;
    std::thread worker_;
    bool shutdown_ = false;
    MF_STREAM_STATE state_ = MF_STREAM_STATE_STOPPED;
    unsigned generation_ = 0;
    std::array<ComPtr<IUnknown>, 4> requests_{};
    size_t read_ = 0, count_ = 0;
    ComPtr<IMFStreamDescriptor> descriptor_;
    ProgramFrames frames_;

    void ClearRequests();
    void Work();
    HRESULT MakeSample(IUnknown* token, IMFSample** result);
public:
    explicit Stream(IMFMediaSource& parent) : parent_(parent) {}
    ~Stream() { Close(); }
    HRESULT Initialize(REFCLSID clazz, PSID publisherSid, bool global);
    STDMETHODIMP QueryInterface(REFIID id, void** result) override;
    STDMETHODIMP_(ULONG) AddRef() override { return parent_.AddRef(); }
    STDMETHODIMP_(ULONG) Release() override { return parent_.Release(); }
    STDMETHODIMP GetMediaSource(IMFMediaSource** result) override { return parent_.QueryInterface(IID_PPV_ARGS(result)); }
    STDMETHODIMP GetStreamDescriptor(IMFStreamDescriptor** result) override { return descriptor_.CopyTo(result); }
    STDMETHODIMP RequestSample(IUnknown* token) override;
    STDMETHODIMP SetStreamState(MF_STREAM_STATE value) override;
    STDMETHODIMP GetStreamState(MF_STREAM_STATE* value) override;
    void Close();
};

class Source final : public MediaEvents<IMFMediaSourceEx>, public IMFGetService, public IKsControl,
    public IMFSampleAllocatorControl, private ModuleObject
{
    std::atomic<ULONG> references_{1};
    std::mutex lock_;
    bool shutdown_ = false;
    bool announced_ = false;
    ComPtr<IMFAttributes> attributes_;
    ComPtr<IMFPresentationDescriptor> presentation_;
    Stream stream_{*this};
public:
    ~Source() { Shutdown(); }
    HRESULT Initialize(REFCLSID clazz, PSID publisherSid, bool global, IMFAttributes* attributes);
    STDMETHODIMP QueryInterface(REFIID id, void** result) override;
    STDMETHODIMP_(ULONG) AddRef() override { return ++references_; }
    STDMETHODIMP_(ULONG) Release() override;
    STDMETHODIMP GetCharacteristics(DWORD* value) override;
    STDMETHODIMP CreatePresentationDescriptor(IMFPresentationDescriptor** result) override;
    STDMETHODIMP Start(IMFPresentationDescriptor* presentation, const GUID* timeFormat, const PROPVARIANT* position) override;
    STDMETHODIMP Stop() override;
    STDMETHODIMP Pause() override { return MF_E_INVALID_STATE_TRANSITION; }
    STDMETHODIMP Shutdown() override;
    STDMETHODIMP GetSourceAttributes(IMFAttributes** result) override;
    STDMETHODIMP GetStreamAttributes(DWORD id, IMFAttributes** result) override;
    STDMETHODIMP SetD3DManager(IUnknown*) override { return S_OK; }
    STDMETHODIMP GetService(REFGUID, REFIID, void** result) override
    { if (result) *result = nullptr; return MF_E_UNSUPPORTED_SERVICE; }
    STDMETHODIMP KsProperty(PKSPROPERTY, ULONG, void*, ULONG, ULONG* bytes) noexcept override { return UnsupportedKs(bytes); }
    STDMETHODIMP KsMethod(PKSMETHOD, ULONG, void*, ULONG, ULONG* bytes) noexcept override { return UnsupportedKs(bytes); }
    STDMETHODIMP KsEvent(PKSEVENT, ULONG, void*, ULONG, ULONG* bytes) noexcept override { return UnsupportedKs(bytes); }
    STDMETHODIMP SetDefaultAllocator(DWORD id, IUnknown*) override { return id == StreamId ? S_OK : MF_E_INVALIDSTREAMNUMBER; }
    STDMETHODIMP GetAllocatorUsage(DWORD id, DWORD* inputId, MFSampleAllocatorUsage* usage) override;
private:
    static HRESULT UnsupportedKs(ULONG* bytes)
    { if (bytes) *bytes = 0; return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
};

HRESULT Stream::Initialize(REFCLSID clazz, PSID publisherSid, bool global)
{
    RETURN_IF_FAILED(frames_.Initialize(clazz, publisherSid, global));
    RETURN_IF_FAILED(MFCreateEventQueue(&events_));
    ComPtr<IMFMediaType> type;
    RETURN_IF_FAILED(MFCreateMediaType(&type));
    RETURN_IF_FAILED(type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
    RETURN_IF_FAILED(type->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12));
    RETURN_IF_FAILED(MFSetAttributeSize(type.Get(), MF_MT_FRAME_SIZE, FrameWidth, FrameHeight));
    RETURN_IF_FAILED(MFSetAttributeRatio(type.Get(), MF_MT_FRAME_RATE, FramesPerSecond, 1));
    RETURN_IF_FAILED(MFSetAttributeRatio(type.Get(), MF_MT_FRAME_RATE_RANGE_MIN, FramesPerSecond, 1));
    RETURN_IF_FAILED(MFSetAttributeRatio(type.Get(), MF_MT_FRAME_RATE_RANGE_MAX, FramesPerSecond, 1));
    RETURN_IF_FAILED(MFSetAttributeRatio(type.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_FIXED_SIZE_SAMPLES, TRUE));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_SAMPLE_SIZE, FrameBytes));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_DEFAULT_STRIDE, FrameWidth));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709));
    RETURN_IF_FAILED(type->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235));
    IMFMediaType* types[] = {type.Get()};
    RETURN_IF_FAILED(MFCreateStreamDescriptor(StreamId, ARRAYSIZE(types), types, &descriptor_));
    RETURN_IF_FAILED(descriptor_->SetGUID(StreamCategoryKey, PINNAME_VIDEO_CAPTURE));
    RETURN_IF_FAILED(descriptor_->SetUINT32(StreamIdKey, StreamId));
    RETURN_IF_FAILED(descriptor_->SetUINT32(FrameServerSharedKey, TRUE));
    RETURN_IF_FAILED(descriptor_->SetUINT32(FrameSourceTypesKey, 1)); // Color
    ComPtr<IMFMediaTypeHandler> handler;
    RETURN_IF_FAILED(descriptor_->GetMediaTypeHandler(&handler));
    return handler->SetCurrentMediaType(type.Get());
}

HRESULT Stream::QueryInterface(REFIID id, void** result)
{
    if (!result) return E_POINTER;
    *result = nullptr;
    if (id != IID_IUnknown && id != IID_IMFMediaEventGenerator && id != IID_IMFMediaStream && id != MediaStream2Id)
        return E_NOINTERFACE;
    *result = static_cast<IMFMediaStream2*>(this);
    AddRef();
    return S_OK;
}

HRESULT Stream::RequestSample(IUnknown* token)
{
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    if (state_ != MF_STREAM_STATE_RUNNING) return MF_E_INVALIDREQUEST;
    if (count_ == requests_.size()) return MF_E_NOTACCEPTING;
    requests_[(read_ + count_) % requests_.size()] = token;
    ++count_;
    changed_.notify_one();
    return S_OK;
}

HRESULT Stream::SetStreamState(MF_STREAM_STATE value)
{
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    if (value == state_) return S_OK;
    if (value != MF_STREAM_STATE_RUNNING && value != MF_STREAM_STATE_STOPPED && value != MF_STREAM_STATE_PAUSED)
        return E_INVALIDARG;
    if (value == MF_STREAM_STATE_RUNNING && !worker_.joinable())
    {
        try { worker_ = std::thread([this] { Work(); }); }
        catch (const std::system_error&) { return E_FAIL; }
    }
    state_ = value;
    ++generation_;
    ClearRequests();
    changed_.notify_one();
    return S_OK;
}

HRESULT Stream::GetStreamState(MF_STREAM_STATE* value)
{
    if (!value) return E_POINTER;
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    *value = state_;
    return S_OK;
}

void Stream::ClearRequests()
{
    for (auto& request : requests_) request.Reset();
    count_ = read_ = 0;
}

void Stream::Close()
{
    {
        std::lock_guard guard(lock_);
        if (shutdown_) return;
        shutdown_ = true;
        ClearRequests();
        changed_.notify_one();
    }
    if (worker_.joinable()) worker_.join();
    if (events_) events_->Shutdown();
}

void Stream::Work()
{
    ComApartment apartment;
    auto next = Clock::now();
    unsigned currentGeneration = 0;
    std::unique_lock guard(lock_);
    while (!shutdown_)
    {
        if (currentGeneration != generation_)
        {
            frames_.Disconnect();
            currentGeneration = generation_;
            next = Clock::now();
        }
        if (!count_)
        {
            changed_.wait(guard);
            continue;
        }
        if (Clock::now() < next)
        {
            changed_.wait_until(guard, next);
            continue;
        }
        auto token = std::move(requests_[read_]);
        read_ = (read_ + 1) % requests_.size();
        --count_;
        next = Clock::now() + SamplePeriod;
        guard.unlock();
        ComPtr<IMFSample> sample;
        const auto result = MakeSample(token.Get(), &sample);
        guard.lock();
        if (!shutdown_ && generation_ == currentGeneration)
        {
            if (SUCCEEDED(result)) events_->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, sample.Get());
            else QueueEvent(MEError, GUID_NULL, result, nullptr);
        }
        guard.unlock();
        token.Reset();
        sample.Reset();
        guard.lock();
    }
    frames_.Disconnect();
}

HRESULT Stream::MakeSample(IUnknown* token, IMFSample** result)
{
    ComPtr<IMFSample> sample;
    ComPtr<IMFMediaBuffer> buffer;
    RETURN_IF_FAILED(MFCreateSample(&sample));
    RETURN_IF_FAILED(MFCreate2DMediaBuffer(FrameWidth, FrameHeight, MFVideoFormat_NV12.Data1, FALSE, &buffer));
    BYTE* bytes = nullptr;
    RETURN_IF_FAILED(buffer->Lock(&bytes, nullptr, nullptr));
    frames_.Read(bytes);
    RETURN_IF_FAILED(buffer->Unlock());
    RETURN_IF_FAILED(buffer->SetCurrentLength(FrameBytes));
    RETURN_IF_FAILED(sample->AddBuffer(buffer.Get()));
    RETURN_IF_FAILED(sample->SetSampleTime(MFGetSystemTime()));
    RETURN_IF_FAILED(sample->SetSampleDuration(SampleDuration));
    if (token) RETURN_IF_FAILED(sample->SetUnknown(MFSampleExtension_Token, token));
    return sample.CopyTo(result);
}

HRESULT Source::Initialize(REFCLSID clazz, PSID publisherSid, bool global, IMFAttributes* attributes)
{
    RETURN_IF_FAILED(MFCreateEventQueue(&events_));
    RETURN_IF_FAILED(MFCreateAttributes(&attributes_, 4));
    if (attributes) RETURN_IF_FAILED(attributes->CopyAllItems(attributes_.Get()));
    RETURN_IF_FAILED(attributes_->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID));
    RETURN_IF_FAILED(attributes_->SetString(MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, CameraName));
    RETURN_IF_FAILED(stream_.Initialize(clazz, publisherSid, global));
    ComPtr<IMFStreamDescriptor> descriptor;
    RETURN_IF_FAILED(stream_.GetStreamDescriptor(&descriptor));
    IMFStreamDescriptor* streams[] = {descriptor.Get()};
    RETURN_IF_FAILED(MFCreatePresentationDescriptor(ARRAYSIZE(streams), streams, &presentation_));
    return presentation_->SelectStream(0);
}

HRESULT Source::QueryInterface(REFIID id, void** result)
{
    if (!result) return E_POINTER;
    *result = nullptr;
    if (id == IID_IUnknown || id == IID_IMFMediaSource || id == IID_IMFMediaSourceEx || id == IID_IMFMediaEventGenerator)
        *result = static_cast<IMFMediaSourceEx*>(this);
    else if (id == IID_IMFGetService) *result = static_cast<IMFGetService*>(this);
    else if (id == IID_IKsControl) *result = static_cast<IKsControl*>(this);
    else if (id == SampleAllocatorControlId) *result = static_cast<IMFSampleAllocatorControl*>(this);
    else return E_NOINTERFACE;
    AddRef();
    return S_OK;
}

ULONG Source::Release()
{
    const auto count = --references_;
    if (!count) delete this;
    return count;
}

HRESULT Source::GetCharacteristics(DWORD* value)
{
    if (!value) return E_POINTER;
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    *value = MFMEDIASOURCE_IS_LIVE;
    return S_OK;
}

HRESULT Source::CreatePresentationDescriptor(IMFPresentationDescriptor** result)
{
    std::lock_guard guard(lock_);
    return shutdown_ ? MF_E_SHUTDOWN : presentation_->Clone(result);
}

HRESULT Source::Start(IMFPresentationDescriptor* presentation, const GUID* timeFormat, const PROPVARIANT* position)
{
    if (!presentation || !position) return E_POINTER;
    if (timeFormat && *timeFormat != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT;
    if (position->vt != VT_EMPTY && position->vt != VT_I8) return MF_E_INVALIDREQUEST;
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    ComPtr<IMFStreamDescriptor> descriptor;
    BOOL selected = FALSE;
    RETURN_IF_FAILED(presentation->GetStreamDescriptorByIndex(0, &selected, &descriptor));
    DWORD streamId = 0;
    RETURN_IF_FAILED(descriptor->GetStreamIdentifier(&streamId));
    if (!selected || streamId != StreamId) return MF_E_INVALIDSTREAMNUMBER;
    RETURN_IF_FAILED(events_->QueueEventParamUnk(announced_ ? MEUpdatedStream : MENewStream, GUID_NULL, S_OK, &stream_));
    announced_ = true;
    RETURN_IF_FAILED(stream_.SetStreamState(MF_STREAM_STATE_RUNNING));
    RETURN_IF_FAILED(stream_.QueueEvent(MEStreamStarted, GUID_NULL, S_OK, nullptr));
    PROPVARIANT started{};
    started.vt = VT_I8;
    started.hVal.QuadPart = MFGetSystemTime();
    return QueueEvent(MESourceStarted, GUID_NULL, S_OK, &started);
}

HRESULT Source::Stop()
{
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    RETURN_IF_FAILED(stream_.SetStreamState(MF_STREAM_STATE_STOPPED));
    RETURN_IF_FAILED(stream_.QueueEvent(MEStreamStopped, GUID_NULL, S_OK, nullptr));
    return QueueEvent(MESourceStopped, GUID_NULL, S_OK, nullptr);
}

HRESULT Source::Shutdown()
{
    {
        std::lock_guard guard(lock_);
        if (shutdown_) return S_OK;
        shutdown_ = true;
    }
    stream_.Close();
    if (events_) events_->Shutdown();
    return S_OK;
}

HRESULT Source::GetSourceAttributes(IMFAttributes** result)
{
    std::lock_guard guard(lock_);
    return shutdown_ ? MF_E_SHUTDOWN : attributes_.CopyTo(result);
}

HRESULT Source::GetStreamAttributes(DWORD id, IMFAttributes** result)
{
    if (id != StreamId) return MF_E_INVALIDSTREAMNUMBER;
    std::lock_guard guard(lock_);
    if (shutdown_) return MF_E_SHUTDOWN;
    ComPtr<IMFStreamDescriptor> descriptor;
    RETURN_IF_FAILED(stream_.GetStreamDescriptor(&descriptor));
    return descriptor.CopyTo(result);
}

HRESULT Source::GetAllocatorUsage(DWORD id, DWORD* inputId, MFSampleAllocatorUsage* usage)
{
    if (!inputId || !usage) return E_POINTER;
    if (id != StreamId) return MF_E_INVALIDSTREAMNUMBER;
    *inputId = StreamId;
    *usage = MFSampleAllocatorUsage_UsesCustomAllocator;
    return S_OK;
}
}

HRESULT CreateProgramSource(REFCLSID clazz, PSID publisherSid, bool global, IMFAttributes* attributes, IMFMediaSource** source)
{
    if (!source) return E_POINTER;
    *source = nullptr;
    ComPtr<Source> instance;
    instance.Attach(new (std::nothrow) Source());
    if (!instance) return E_OUTOFMEMORY;
    RETURN_IF_FAILED(instance->Initialize(clazz, publisherSid, global, attributes));
    return instance.CopyTo(source);
}
