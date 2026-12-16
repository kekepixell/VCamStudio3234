#pragma once
#include <cstdint>
#include <vector>

struct ConvScratch {
    std::vector<uint32_t> x0, x1, fx;
};

// Convierte BGRA32 (arriba-abajo) -> NV12 ajustando (letterbox) a dw x dh,
// con interpolacion bilineal si hace falta escalar. dst debe tener dw*dh*3/2 bytes.
void BgraToNv12Fit(const uint8_t* src, uint32_t sw, uint32_t sh, uint32_t sstride,
                   uint8_t* dst, uint32_t dw, uint32_t dh, ConvScratch& scratch);
