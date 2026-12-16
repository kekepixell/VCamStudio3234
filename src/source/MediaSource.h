#pragma once
#include "Common.h"

class VCamStream;

class VCamSource final : public IMFMediaSourceEx, public IMFGetService, public IKsControl
{
public:
    VCamSource();
    HRESULT Init();

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override;
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&ref_); }
    STDMETHODIMP_(ULONG) Release() override { ULONG r = InterlockedDecrement(&ref_); if (!r) delete this; return r; }
    // IMFMediaEventGenerator
    STDMETHODIMP GetEvent(DWORD flags, IMFMediaEvent** ev) override;
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback* cb, IUnknown* state) override;
    STDMETHODIMP EndGetEvent(IMFAsyncResult* res, IMFMediaEvent** ev) override;
    STDMETHODIMP QueueEvent(MediaEventType met, REFGUID ext, HRESULT hr, const PROPVARIANT* val) override;
    // IMFMediaSource
    STDMETHODIMP GetCharacteristics(DWORD* c) override;
    STDMETHODIMP CreatePresentationDescriptor(IMFPresentationDescriptor** ppPD) override;
    STDMETHODIMP Start(IMFPresentationDescriptor* pd, const GUID* fmt, const PROPVARIANT* start) override;
    STDMETHODIMP Stop() override;
    STDMETHODIMP Pause() override;
    STDMETHODIMP Shutdown() override;
    // IMFMediaSourceEx
    STDMETHODIMP GetSourceAttributes(IMFAttributes** ppAttrs) override;
    STDMETHODIMP GetStreamAttributes(DWORD streamId, IMFAttributes** ppAttrs) override;
    STDMETHODIMP SetD3DManager(IUnknown* mgr) override;
    // IMFGetService
    STDMETHODIMP GetService(REFGUID guidService, REFIID riid, LPVOID* ppv) override;
    // IKsControl
    STDMETHODIMP KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG*) override;
    STDMETHODIMP KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG*) override;
    STDMETHODIMP KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG*) override;

private:
    ~VCamSource();

    LONG ref_ = 1;
    CRITICAL_SECTION cs_;
    CPtr<IMFMediaEventQueue> q_;
    CPtr<IMFPresentationDescriptor> pd_;
    CPtr<IMFStreamDescriptor> sd_;
    CPtr<IMFAttributes> attrs_;
    VCamStream* stream_ = nullptr;
    bool shutdown_ = false;
    bool startedOnce_ = false;
};
