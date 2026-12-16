#include "Convert.h"
#include <algorithm>
#include <cstring>

void BgraToNv12Fit(const uint8_t* src, uint32_t sw, uint32_t sh, uint32_t sstride,
                   uint8_t* dst, uint32_t dw, uint32_t dh, ConvScratch& sc)
{
    uint8_t* Yp = dst;
    uint8_t* UVp = dst + (size_t)dw * dh;
    memset(Yp, 16, (size_t)dw * dh);
    memset(UVp, 128, (size_t)dw * dh / 2);

    double scale = std::min((double)dw / sw, (double)dh / sh);
    uint32_t rw = (uint32_t)(sw * scale) & ~1u;
    uint32_t rh = (uint32_t)(sh * scale) & ~1u;
    if (rw < 2 || rh < 2) return;
    if (rw > dw) rw = dw & ~1u;
    if (rh > dh) rh = dh & ~1u;
    uint32_t rx = ((dw - rw) / 2) & ~1u;
    uint32_t ry = ((dh - rh) / 2) & ~1u;
    const bool direct = (rw == sw && rh == sh);

    if (!direct) {
        sc.x0.resize(rw); sc.x1.resize(rw); sc.fx.resize(rw);
        for (uint32_t x = 0; x < rw; x++) {
            double fsx = ((x + 0.5) * sw / rw) - 0.5;
            if (fsx < 0) fsx = 0;
            uint32_t a = (uint32_t)fsx;
            if (a > sw - 1) a = sw - 1;
            sc.x0[x] = a;
            sc.x1[x] = std::min(a + 1, sw - 1);
            sc.fx[x] = (uint32_t)((fsx - a) * 256.0);
        }
    }

    for (uint32_t y = 0; y < rh; y++) {
        const uint8_t* r0; const uint8_t* r1; uint32_t fy = 0;
        if (direct) {
            r0 = r1 = src + (size_t)y * sstride;
        } else {
            double fsy = ((y + 0.5) * sh / rh) - 0.5;
            if (fsy < 0) fsy = 0;
            uint32_t y0 = (uint32_t)fsy;
            if (y0 > sh - 1) y0 = sh - 1;
            uint32_t y1 = std::min(y0 + 1, sh - 1);
            fy = (uint32_t)((fsy - y0) * 256.0);
            r0 = src + (size_t)y0 * sstride;
            r1 = src + (size_t)y1 * sstride;
        }
        uint8_t* yrow = Yp + (size_t)(ry + y) * dw + rx;
        uint8_t* uvrow = (y & 1) == 0 ? UVp + (size_t)((ry + y) / 2) * dw + rx : nullptr;

        for (uint32_t x = 0; x < rw; x++) {
            int B, G, R;
            if (direct) {
                const uint8_t* p = r0 + (size_t)x * 4;
                B = p[0]; G = p[1]; R = p[2];
            } else {
                const uint8_t* a = r0 + (size_t)sc.x0[x] * 4;
                const uint8_t* b = r0 + (size_t)sc.x1[x] * 4;
                const uint8_t* c = r1 + (size_t)sc.x0[x] * 4;
                const uint8_t* d = r1 + (size_t)sc.x1[x] * 4;
                int fx = (int)sc.fx[x], gx = 256 - fx, gy = 256 - (int)fy, ify = (int)fy;
                int ch[3];
                for (int k = 0; k < 3; k++) {
                    int top = a[k] * gx + b[k] * fx;
                    int bot = c[k] * gx + d[k] * fx;
                    ch[k] = (top * gy + bot * ify) >> 16;
                }
                B = ch[0]; G = ch[1]; R = ch[2];
            }
            yrow[x] = (uint8_t)(((66 * R + 129 * G + 25 * B + 128) >> 8) + 16);
            if (uvrow && (x & 1) == 0) {
                uvrow[x]     = (uint8_t)(((-38 * R - 74 * G + 112 * B + 128) >> 8) + 128);
                uvrow[x + 1] = (uint8_t)(((112 * R - 94 * G - 18 * B + 128) >> 8) + 128);
            }
        }
    }
}
