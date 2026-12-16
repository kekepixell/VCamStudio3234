#pragma once
#include "Common.h"
#include <deque>
#include "SharedFrame.h"

class VCamSource;

class VCamStream final : public IMFMediaStream2
{
public:
    VCamStream();
    HRESULT Init(VCamSource* source, IMFStreamDescriptor* sd);
    void Start();
    void Stop();
    void Shutdown();

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override;
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&ref_); }
    STDMETHODIMP_(ULONG) Release() override { ULONG r = InterlockedDecrement(&ref_); if (!r) delete this; return r; }
    // IMFMediaEventGenerator
    STDMETHODIMP GetEvent(DWORD flags, IMFMediaEvent** ev) override;
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback* cb, IUnknown* state) override;
    STDMETHODIMP EndGetEvent(IMFAsyncResult* res, IMFMediaEvent** ev) override;
    STDMETHODIMP QueueEvent(MediaEventType met, REFGUID ext, HRESULT hr, const PROPVARIANT* val) override;
    // IMFMediaStream
    STDMETHODIMP GetMediaSource(IMFMediaSource** ppSource) override;
    STDMETHODIMP GetStreamDescriptor(IMFStreamDescriptor** ppSD) override;
    STDMETHODIMP RequestSample(IUnknown* token) override;
    // IMFMediaStream2
    STDMETHODIMP SetStreamState(MF_STREAM_STATE state) override;
    STDMETHODIMP GetStreamState(MF_STREAM_STATE* state) override;

private:
    ~VCamStream();
    static DWORD WINAPI ThreadProc(LPVOID p);
    void Run();
    void DeliverOne(UINT64 frameIndex, UINT32 w, UINT32 h);
    void GetCurrentFormat(UINT32* w, UINT32* h, UINT32* fpsNum, UINT32* fpsDen);

    LONG ref_ = 1;
    CRITICAL_SECTION cs_;
    CPtr<IMFMediaEventQueue> q_;
    CPtr<IMFStreamDescriptor> sd_;
    VCamSource* src_ = nullptr;         // referencia fuerte, se libera en Shutdown()
    std::deque<IUnknown*> tokens_;
    MF_STREAM_STATE state_ = MF_STREAM_STATE_STOPPED;
    HANDLE thread_ = nullptr;
    HANDLE stopEvt_ = nullptr;
    bool shutdown_ = false;
    UINT64 requests_ = 0;
    FrameReader reader_;
    ConvScratch scratch_;
};
