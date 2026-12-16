#pragma once
#define WIN32_LEAN_AND_MEAN
#ifndef NOMINMAX
#define NOMINMAX
#endif
#define _CRT_SECURE_NO_WARNINGS
#include <windows.h>
#include <unknwn.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfobjects.h>
#include <mferror.h>
#include <ks.h>
#include <ksmedia.h>
#include <ksproxy.h>
#include <cstdio>
#include <cstdarg>
#include <new>

// CLSID de la fuente de cámara virtual de VCam Studio
// {7B3E5A10-8C2D-4F6B-9A41-2D5E6C7F8A90}
static const GUID CLSID_VCamSource =
    { 0x7b3e5a10, 0x8c2d, 0x4f6b, { 0x9a, 0x41, 0x2d, 0x5e, 0x6c, 0x7f, 0x8a, 0x90 } };
#define VCAM_CLSID_STRING L"{7B3E5A10-8C2D-4F6B-9A41-2D5E6C7F8A90}"
#define VCAM_NAME L"VCam Studio"

extern LONG g_dllRefs;

// Registro en C:\ProgramData\VCamStudio\vcam.log (lo crea el instalador con permisos abiertos)
inline void VLog(const char* fmt, ...)
{
    char buf[1024];
    va_list a; va_start(a, fmt);
    _vsnprintf(buf, sizeof(buf) - 1, fmt, a);
    buf[sizeof(buf) - 1] = 0;
    va_end(a);
    OutputDebugStringA("[VCam] "); OutputDebugStringA(buf); OutputDebugStringA("\n");
    FILE* f = fopen("C:\\ProgramData\\VCamStudio\\vcam.log", "a");
    if (f) {
        SYSTEMTIME t; GetLocalTime(&t);
        fprintf(f, "%02d:%02d:%02d.%03d [pid %lu] %s\n", t.wHour, t.wMinute, t.wSecond,
                t.wMilliseconds, GetCurrentProcessId(), buf);
        fclose(f);
    }
}

template <class T> class CPtr {
    T* p = nullptr;
public:
    CPtr() = default;
    ~CPtr() { Reset(); }
    CPtr(const CPtr&) = delete;
    CPtr& operator=(const CPtr&) = delete;
    void Reset() { if (p) { p->Release(); p = nullptr; } }
    T** Put() { Reset(); return &p; }
    T* Get() const { return p; }
    T* operator->() const { return p; }
    explicit operator bool() const { return p != nullptr; }
};

struct AutoLock {
    CRITICAL_SECTION& cs;
    explicit AutoLock(CRITICAL_SECTION& c) : cs(c) { EnterCriticalSection(&cs); }
    ~AutoLock() { LeaveCriticalSection(&cs); }
};
