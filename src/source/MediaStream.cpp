#include "MediaStream.h"
#include "MediaSource.h"
#include <mmsystem.h>

VCamStream::VCamStream()
{
    InitializeCriticalSection(&cs_);
    stopEvt_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
}

VCamStream::~VCamStream()
{
    Shutdown();
    if (stopEvt_) CloseHandle(stopEvt_);
    DeleteCriticalSection(&cs_);
}

HRESULT VCamStream::Init(VCamSource* source, IMFStreamDescriptor* sd)
{
    HRESULT hr = MFCreateEventQueue(q_.Put());
    if (FAILED(hr)) return hr;
    src_ = source; src_->AddRef();
    *sd_.Put() = sd; sd->AddRef();
    return S_OK;
}

STDMETHODIMP VCamStream::QueryInterface(REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    if (riid == IID_IUnknown || riid == IID_IMFMediaEventGenerator ||
        riid == IID_IMFMediaStream || riid == IID_IMFMediaStream2) {
        *ppv = static_cast<IMFMediaStream2*>(this);
        AddRef();
        return S_OK;
    }
    *ppv = nullptr;
    return E_NOINTERFACE;
}

STDMETHODIMP VCamStream::GetEvent(DWORD flags, IMFMediaEvent** ev)
{
    CPtr<IMFMediaEventQueue> q;
    { AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN; q_.Get()->AddRef(); *q.Put() = q_.Get(); }
    return q->GetEvent(flags, ev);
}
STDMETHODIMP VCamStream::BeginGetEvent(IMFAsyncCallback* cb, IUnknown* state)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->BeginGetEvent(cb, state);
}
STDMETHODIMP VCamStream::EndGetEvent(IMFAsyncResult* res, IMFMediaEvent** ev)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->EndGetEvent(res, ev);
}
STDMETHODIMP VCamStream::QueueEvent(MediaEventType met, REFGUID ext, HRESULT hr, const PROPVARIANT* val)
{
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    return q_->QueueEventParamVar(met, ext, hr, val);
}

STDMETHODIMP VCamStream::GetMediaSource(IMFMediaSource** ppSource)
{
    if (!ppSource) return E_POINTER;
    AutoLock l(cs_); if (shutdown_ || !src_) return MF_E_SHUTDOWN;
    return src_->QueryInterface(IID_PPV_ARGS(ppSource));
}

STDMETHODIMP VCamStream::GetStreamDescriptor(IMFStreamDescriptor** ppSD)
{
    if (!ppSD) return E_POINTER;
    AutoLock l(cs_); if (shutdown_) return MF_E_SHUTDOWN;
    *ppSD = sd_.Get(); (*ppSD)->AddRef();
    return S_OK;
}

STDMETHODIMP VCamStream::RequestSample(IUnknown* token)
{
    AutoLock l(cs_);
    if (shutdown_) return MF_E_SHUTDOWN;
    if (state_ != MF_STREAM_STATE_RUNNING) return MF_E_INVALIDREQUEST;
    if (token) token->AddRef();
    tokens_.push_back(token);
    if (++requests_ <= 3) VLog("VCamStream::RequestSample #%llu", (unsigned long long)requests_);
    return S_OK;
}

STDMETHODIMP VCamStream::SetStreamState(MF_STREAM_STATE state)
{
    AutoLock l(cs_);
    if (shutdown_) return MF_E_SHUTDOWN;
    VLog("VCamStream::SetStreamState %d", (int)state);
    if (state == MF_STREAM_STATE_PAUSED) return MF_E_INVALID_STATE_TRANSITION;
    state_ = state;
    return S_OK;
}

STDMETHODIMP VCamStream::GetStreamState(MF_STREAM_STATE* state)
{
    if (!state) return E_POINTER;
    AutoLock l(cs_);
    *state = state_;
    return S_OK;
}

void VCamStream::Start()
{
    {
        AutoLock l(cs_);
        if (shutdown_ || thread_) return;
        state_ = MF_STREAM_STATE_RUNNING;
        ResetEvent(stopEvt_);
        q_->QueueEventParamVar(MEStreamStarted, GUID_NULL, S_OK, nullptr);
    }
    timeBeginPeriod(1);
    thread_ = CreateThread(nullptr, 0, ThreadProc, this, 0, nullptr);
    VLog("VCamStream::Start (hilo creado)");
}

void VCamStream::Stop()
{
    HANDLE t = nullptr;
    {
        AutoLock l(cs_);
        t = thread_; thread_ = nullptr;
        state_ = MF_STREAM_STATE_STOPPED;
        SetEvent(stopEvt_);
    }
    if (t) {
        WaitForSingleObject(t, 3000);
        CloseHandle(t);
        timeEndPeriod(1);
    }
    AutoLock l(cs_);
    for (IUnknown* k : tokens_) if (k) k->Release();
    tokens_.clear();
    if (!shutdown_) q_->QueueEventParamVar(MEStreamStopped, GUID_NULL, S_OK, nullptr);
    VLog("VCamStream::Stop");
}

void VCamStream::Shutdown()
{
    {
        AutoLock l(cs_);
        if (shutdown_) return;
    }
    Stop();
    VCamSource* s = nullptr;
    {
        AutoLock l(cs_);
        shutdown_ = true;
        if (q_) q_->Shutdown();
        s = src_; src_ = nullptr;
    }
    if (s) s->Release();
}

DWORD WINAPI VCamStream::ThreadProc(LPVOID p)
{
    static_cast<VCamStream*>(p)->Run();
    return 0;
}

void VCamStream::GetCurrentFormat(UINT32* w, UINT32* h, UINT32* fpsNum, UINT32* fpsDen)
{
    *w = 1280; *h = 720; *fpsNum = 30; *fpsDen = 1;
    CPtr<IMFMediaTypeHandler> th;
    CPtr<IMFMediaType> mt;
    if (sd_ && SUCCEEDED(sd_->GetMediaTypeHandler(th.Put())) &&
        SUCCEEDED(th->GetCurrentMediaType(mt.Put()))) {
        UINT32 ww = 0, hh = 0, n = 0, d = 0;
        if (SUCCEEDED(MFGetAttributeSize(mt.Get(), MF_MT_FRAME_SIZE, &ww, &hh)) && ww && hh) { *w = ww & ~1u; *h = hh & ~1u; }
        if (SUCCEEDED(MFGetAttributeRatio(mt.Get(), MF_MT_FRAME_RATE, &n, &d)) && n && d) { *fpsNum = n; *fpsDen = d; }
    }
}

void VCamStream::Run()
{
    LARGE_INTEGER freq, now;
    QueryPerformanceFrequency(&freq);
    QueryPerformanceCounter(&now);
    LONGLONG next = now.QuadPart;
    UINT64 frame = 0;
    for (;;) {
        UINT32 w, h, n, d;
        GetCurrentFormat(&w, &h, &n, &d);
        LONGLONG period = freq.QuadPart * d / n;
        next += period;
        QueryPerformanceCounter(&now);
        LONGLONG waitTicks = next - now.QuadPart;
        DWORD ms = waitTicks > 0 ? (DWORD)(waitTicks * 1000 / freq.QuadPart) : 0;
        if (waitTicks < -period * 5) next = now.QuadPart;   // nos hemos atrasado mucho: resincronizar
        if (WaitForSingleObject(stopEvt_, ms) != WAIT_TIMEOUT) break;
        DeliverOne(frame++, w, h);
    }
}

// Barras de color SMPTE en NV12 + una barra blanca que se desplaza (prueba visual de "en directo")
static void FillBars(BYTE* buf, UINT32 w, UINT32 h, UINT64 frame)
{
    static const BYTE Y[8] = { 235, 210, 170, 145, 106,  81,  41,  16 };
    static const BYTE U[8] = { 128,  16, 166,  54, 202,  90, 240, 128 };
    static const BYTE V[8] = { 128, 146,  16,  34, 222, 240, 110, 128 };
    BYTE* yp = buf;
    BYTE* uv = buf + (size_t)w * h;
    for (UINT32 y = 0; y < h; y++)
        for (UINT32 x = 0; x < w; x++)
            yp[(size_t)y * w + x] = Y[x * 8 / w];
    for (UINT32 y = 0; y < h / 2; y++)
        for (UINT32 x = 0; x < w / 2; x++) {
            UINT32 bar = (x * 2) * 8 / w;
            uv[(size_t)y * w + 2 * x]     = U[bar];
            uv[(size_t)y * w + 2 * x + 1] = V[bar];
        }
    UINT32 pos = (UINT32)((frame * 6) % w) & ~1u;
    for (UINT32 y = h * 2 / 3; y < h; y++)
        for (UINT32 i = 0; i < 24; i++) {
            UINT32 xx = (pos + i) % w;
            yp[(size_t)y * w + xx] = 235;
            if (!(y & 1) && !(xx & 1)) {
                uv[(size_t)(y / 2) * w + xx]     = 128;
                uv[(size_t)(y / 2) * w + xx + 1] = 128;
            }
        }
}

void VCamStream::DeliverOne(UINT64 frameIndex, UINT32 w, UINT32 h)
{
    IUnknown* token = nullptr;
    {
        AutoLock l(cs_);
        if (shutdown_ || state_ != MF_STREAM_STATE_RUNNING || tokens_.empty()) return;
        token = tokens_.front();
        tokens_.pop_front();
    }
    UINT32 n, d, dummyW, dummyH;
    GetCurrentFormat(&dummyW, &dummyH, &n, &d);
    const DWORD size = w * h * 3 / 2;

    CPtr<IMFSample> sample;
    CPtr<IMFMediaBuffer> buffer;
    HRESULT hr = MFCreateSample(sample.Put());
    if (SUCCEEDED(hr)) hr = MFCreateMemoryBuffer(size, buffer.Put());
    if (SUCCEEDED(hr)) {
        BYTE* data = nullptr;
        hr = buffer->Lock(&data, nullptr, nullptr);
        if (SUCCEEDED(hr)) {
            const BYTE* px = nullptr; UINT32 sw = 0, sh = 0, ss = 0;
            if (reader_.Acquire(&px, &sw, &sh, &ss)) {
                BgraToNv12Fit(px, sw, sh, ss, data, w, h, scratch_);
                if (frameIndex % 300 == 0) VLog("VCamStream: fuente %ux%u -> salida %ux%u", sw, sh, w, h);
            } else {
                FillBars(data, w, h, frameIndex);   // sin senal de la aplicacion: barras de color
            }
            buffer->Unlock();
            buffer->SetCurrentLength(size);
            sample->AddBuffer(buffer.Get());
            sample->SetSampleTime(MFGetSystemTime());
            sample->SetSampleDuration(10000000LL * d / n);
            if (token) sample->SetUnknown(MFSampleExtension_Token, token);
        }
    }
    if (SUCCEEDED(hr)) {
        AutoLock l(cs_);
        if (!shutdown_) q_->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, sample.Get());
        if (frameIndex < 3) VLog("VCamStream: muestra %llu entregada (%ux%u)", (unsigned long long)frameIndex, w, h);
    } else {
        VLog("VCamStream: error creando muestra 0x%08lX", (unsigned long)hr);
    }
    if (token) token->Release();
}
