#include "MediaSource.h"
#include "MediaStream.h"
#include <vector>

static HRESULT MakeNV12Type(UINT32 w, UINT32 h, UINT32 fps, IMFMediaType** out)
{
    CPtr<IMFMediaType> t;
    HRESULT hr = MFCreateMediaType(t.Put());
    if (FAILED(hr)) return hr;
    t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
    t->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
    MFSetAttributeSize(t.Get(), MF_MT_FRAME_SIZE, w, h);
    MFSetAttributeRatio(t.Get(), MF_MT_FRAME_RATE, fps, 1);
    MFSetAttributeRatio(t.Get(), MF_MT_FRAME_RATE_RANGE_MAX, fps, 1);
    MFSetAttributeRatio(t.Get(), MF_MT_FRAME_RATE_RANGE_MIN, fps, 1);
    MFSetAttributeRatio(t.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
    t->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    t->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE);
    t->SetUINT32(MF_MT_DEFAULT_STRIDE, w);
    t->SetUINT32(MF_MT_SAMPLE_SIZE, w * h * 3 / 2);
    t->SetUINT32(MF_MT_AVG_BITRATE, w * h * 3 / 2 * 8 * fps);
    *out = t.Get();
    (*out)->AddRef();
    return S_OK;
}

VCamSource::VCamSource()
{
    InitializeCriticalSection(&cs_);
    InterlockedIncrement(&g_dllRefs);
}

VCamSource::~VCamSource()
{
    if (stream_) { stream_->Shutdown(); stream_->Release(); stream_ = nullptr; }
    DeleteCriticalSection(&cs_);
    InterlockedDecrement(&g_dllRefs);
}

HRESULT VCamSource::Init()
{
    HRESULT hr = MFCreateEventQueue(q_.Put());
    if (FAILED(hr)) return hr;

    // Formatos que se ofrecen a las aplicaciones. El primero es el predeterminado (1280x720 a 30 fps).
    static const UINT32 sizes[][2] = { {1280, 720}, {1920, 1080}, {640, 360}, {640, 480},
                                       {960, 540}, {800, 600}, {2560, 1440} };
    static const UINT32 rates[] = { 30, 60, 24, 15 };
    std::vector<IMFMediaType*> types;
    for (auto& sz : sizes)
        for (UINT32 fps : rates) {
            IMFMediaType* t = nullptr;
            if (SUCCEEDED(MakeNV12Type(sz[0], sz[1], fps, &t))) types.push_back(t);
        }

    hr = types.empty() ? E_FAIL : MFCreateStreamDescriptor(0, (DWORD)types.size(), types.data(), sd_.Put());
    if (SUCCEEDED(hr)) {
        CPtr<IMFMediaTypeHandler> h;
        hr = sd_->GetMediaTypeHandler(h.Put());
        if (SUCCEEDED(hr)) hr = h->SetCurrentMediaType(types[0]);
    }
    for (IMFMediaType* t : types) t->Release();
    if (FAILED(hr)) { VLog("VCamSource::Init fallo 0x%08lX", (unsigned long)hr); return hr; }

    sd_->SetGUID(MF_DEVICESTREAM_STREAM_CATEGORY, PINNAME_VIDEO_CAPTURE);
    sd_->SetUINT32(MF_DEVICESTREAM_STREAM_ID, 0);
    sd_->SetUINT32(MF_DEVICESTREAM_FRAMESERVER_SHARED, 1);
    sd_->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, MFFrameSourceTypes_Color);

    IMFStreamDescriptor* arr[1] = { sd_.Get() };
    hr = MFCreatePresentationDescriptor(1, arr, pd_.Put());
    if (SUCCEEDED(hr)) { pd_->SelectStream(0); hr = MFCreateAttributes(attrs_.Put(), 2); }
    if (SUCCEEDED(hr)) {
        stream_ = new VCamStream();
        hr = stream_->Init(this, sd_.Get());
    }
    VLog("VCamSource::Init -> 0x%08lX", (unsigned long)hr);
    return hr;
}

STDMETHODIMP VCamSource::QueryInterface(REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (riid == IID_IUnknown || riid == IID_IMFMediaEventGenerator ||
        riid == IID_IMFMediaSource || riid == IID_IMFMediaSourceEx)
        *ppv = static_cast<IMFMediaSourceEx*>(this);
    else if (riid == IID_IMFGetService)
        *ppv = static_cast<IMFGetService*>(this);
    else if (riid == __uuidof(IKsControl))
        *ppv = static_cast<IKsControl*>(this);
    else {
        return E_NOINTERFACE;
    }
    AddRef();
    return S_OK;
}

// ---- IMFMediaEventGenerator ----
STDMETHODIMP VCamSource::GetEvent(DWORD flags, IMFMediaEvent** ev)
{
    CPtr<IMFMediaEventQueue> q;
    { AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN; q_.Get()->AddRef(); *q.Put() = q_.Get(); }
    return q->GetEvent(flags, ev);
}
STDMETHODIMP VCamSource::BeginGetEvent(IMFAsyncCallback* cb, IUnknown* state)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->BeginGetEvent(cb, state);
}
STDMETHODIMP VCamSource::EndGetEvent(IMFAsyncResult* res, IMFMediaEvent** ev)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->EndGetEvent(res, ev);
}
STDMETHODIMP VCamSource::QueueEvent(MediaEventType met, REFGUID ext, HRESULT hr, const PROPVARIANT* val)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->QueueEventParamVar(met, ext, hr, val);
}

// ---- IMFMediaSource ----
STDMETHODIMP VCamSource::GetCharacteristics(DWORD* c)
{
    if (!c) return E_POINTER;
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    *c = MFMEDIASOURCE_IS_LIVE;
    return S_OK;
}

STDMETHODIMP VCamSource::CreatePresentationDescriptor(IMFPresentationDescriptor** ppPD)
{
    if (!ppPD) return E_POINTER;
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return pd_->Clone(ppPD);
}

STDMETHODIMP VCamSource::Start(IMFPresentationDescriptor* ppd, const GUID* fmt, const PROPVARIANT* start)
{
    VLog("VCamSource::Start");
    if (!ppd) return E_POINTER;
    AutoLock l(cs_);
    if (shutdown_) return MF_E_SHUTDOWN;
    if (fmt && *fmt != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT;

    // Aplicar el tipo de medio elegido por el consumidor
    {
        BOOL sel = FALSE;
        CPtr<IMFStreamDescriptor> csd;
        if (SUCCEEDED(ppd->GetStreamDescriptorByIndex(0, &sel, csd.Put()))) {
            CPtr<IMFMediaTypeHandler> ch, oh;
            CPtr<IMFMediaType> mt;
            if (SUCCEEDED(csd->GetMediaTypeHandler(ch.Put())) &&
                SUCCEEDED(ch->GetCurrentMediaType(mt.Put())) &&
                SUCCEEDED(sd_->GetMediaTypeHandler(oh.Put()))) {
                HRESULT hr2 = oh->SetCurrentMediaType(mt.Get());
                UINT32 w = 0, h = 0; MFGetAttributeSize(mt.Get(), MF_MT_FRAME_SIZE, &w, &h);
                VLog("  tipo pedido %ux%u -> SetCurrentMediaType 0x%08lX", w, h, (unsigned long)hr2);
            }
        }
    }

    HRESULT hr = q_->QueueEventParamUnk(startedOnce_ ? MEUpdatedStream : MENewStream,
                                        GUID_NULL, S_OK, static_cast<IMFMediaStream*>(stream_));
    if (FAILED(hr)) return hr;
    startedOnce_ = true;
    stream_->Start();
    PROPVARIANT empty; PropVariantInit(&empty);
    return q_->QueueEventParamVar(MESourceStarted, GUID_NULL, S_OK, start ? start : &empty);
}

STDMETHODIMP VCamSource::Stop()
{
    VLog("VCamSource::Stop");
    AutoLock l(cs_);
    if (shutdown_) return MF_E_SHUTDOWN;
    stream_->Stop();
    return q_->QueueEventParamVar(MESourceStopped, GUID_NULL, S_OK, nullptr);
}

STDMETHODIMP VCamSource::Pause()
{
    return MF_E_INVALID_STATE_TRANSITION;
}

STDMETHODIMP VCamSource::Shutdown()
{
    VLog("VCamSource::Shutdown");
    AutoLock l(cs_);
    if (shutdown_) return S_OK;
    shutdown_ = true;
    if (stream_) { stream_->Shutdown(); stream_->Release(); stream_ = nullptr; }
    if (q_) q_->Shutdown();
    return S_OK;
}

// ---- IMFMediaSourceEx ----
STDMETHODIMP VCamSource::GetSourceAttributes(IMFAttributes** ppAttrs)
{
    if (!ppAttrs) return E_POINTER;
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    *ppAttrs = attrs_.Get(); (*ppAttrs)->AddRef();
    return S_OK;
}

STDMETHODIMP VCamSource::GetStreamAttributes(DWORD streamId, IMFAttributes** ppAttrs)
{
    if (!ppAttrs) return E_POINTER;
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    if (streamId != 0) return MF_E_INVALIDSTREAMNUMBER;
    return sd_->QueryInterface(IID_PPV_ARGS(ppAttrs));
}

STDMETHODIMP VCamSource::SetD3DManager(IUnknown*) { return S_OK; }

// ---- IMFGetService ----
STDMETHODIMP VCamSource::GetService(REFGUID, REFIID, LPVOID* ppv)
{
    if (ppv) *ppv = nullptr;
    return MF_E_UNSUPPORTED_SERVICE;
}

// ---- IKsControl (sin controles de cámara: se informa "propiedad no encontrada") ----
STDMETHODIMP VCamSource::KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
STDMETHODIMP VCamSource::KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG*)     { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
STDMETHODIMP VCamSource::KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG*)       { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
