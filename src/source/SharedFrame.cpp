#include "SharedFrame.h"

FrameReader::~FrameReader()
{
    if (view_) UnmapViewOfFile(view_);
    if (map_) CloseHandle(map_);
}

void FrameReader::TryOpen()
{
    map_ = OpenFileMappingW(FILE_MAP_READ, FALSE, VCAM_SHARED_NAME);
    if (!map_) return;
    view_ = (BYTE*)MapViewOfFile(map_, FILE_MAP_READ, 0, 0, 0);
    if (!view_) { CloseHandle(map_); map_ = nullptr; return; }
    VLog("FrameReader: memoria compartida abierta");
}

bool FrameReader::Acquire(const BYTE** pixels, UINT32* w, UINT32* h, UINT32* stride)
{
    if (!view_) {
        ULONGLONG now = GetTickCount64();
        if (now - lastTry_ < 500) return false;
        lastTry_ = now;
        TryOpen();
        if (!view_) return false;
    }
    const SharedHeader* hd = reinterpret_cast<const SharedHeader*>(view_);
    if (hd->magic != kSharedMagic || hd->version != 1 || !hd->active) return false;
    LONGLONG age = (LONGLONG)GetTickCount64() - hd->tickMs;
    if (age > 2000 || age < -2000) return false;
    LONG idx = hd->latest;
    if (idx < 0 || idx >= kBufferCount) return false;
    UINT32 ww = hd->width, hh = hd->height, st = hd->stride;
    if (ww < 16 || hh < 16 || st < ww * 4 || (UINT64)st * hh > kMaxBuffer) return false;
    *pixels = view_ + kHeaderSize + (size_t)idx * kMaxBuffer;
    *w = ww; *h = hh; *stride = st;
    return true;
}

