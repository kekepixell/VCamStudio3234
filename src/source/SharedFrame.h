#pragma once
#include "Common.h"
#include "Convert.h"

// Formato de la memoria compartida entre VCamStudio.exe (escritor) y VCamSource.dll (lector).
// Nombre del objeto: Global\VCamStudioFrame
//   [0 .. 4096)                 cabecera
//   [4096 + i*kMaxBuffer ...)   3 buffers BGRA32 (de arriba a abajo) para evitar desgarros
#define VCAM_SHARED_NAME L"Global\\VCamStudioFrame"
static const UINT32 kSharedMagic  = 0x4D414356;            // "VCAM"
static const UINT32 kHeaderSize   = 4096;
static const UINT32 kMaxBuffer    = 2560u * 1440u * 4u;     // 14.745.600 bytes
static const int    kBufferCount  = 3;

#pragma pack(push, 8)
struct SharedHeader {
    UINT32 magic;                 // 0
    UINT32 version;               // 4  (=1)
    UINT32 width;                 // 8
    UINT32 height;                // 12
    UINT32 stride;                // 16
    volatile LONG latest;         // 20 indice del buffer listo (0..2)
    volatile LONGLONG counter;    // 24 contador de fotogramas
    volatile LONGLONG tickMs;     // 32 GetTickCount64 del ultimo fotograma
    volatile LONG active;         // 40 1 = la aplicacion esta emitiendo
};
#pragma pack(pop)

class FrameReader {
public:
    ~FrameReader();
    // true si hay un fotograma reciente (<2 s) y valido
    bool Acquire(const BYTE** pixels, UINT32* w, UINT32* h, UINT32* stride);
private:
    void TryOpen();
    HANDLE map_ = nullptr;
    BYTE* view_ = nullptr;
    ULONGLONG lastTry_ = 0;
};
