namespace VCamStudio;

/// <summary>Brillo y contraste sobre un búfer BGRA (tabla de consulta, no toca el canal alfa).</summary>
public static unsafe class PixelAdjust
{
    static readonly byte[] lut = new byte[256];
    static double lastB = double.NaN, lastC = double.NaN;

    public static void BuildLut(double brightness, double contrast)
    {
        double factor = contrast >= 0 ? 1 + contrast / 50.0 : 1 + contrast / 100.0;   // 0 .. 3
        double shift = brightness * 1.28;                                             // +-128
        for (int i = 0; i < 256; i++)
        {
            double v = (i - 128) * factor + 128 + shift;
            lut[i] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }
        lastB = brightness; lastC = contrast;
    }

    public static byte Map(int v) => lut[v];

    public static void Apply(byte[] data, int length, double brightness, double contrast)
    {
        if (brightness == 0 && contrast == 0) return;
        if (brightness != lastB || contrast != lastC) BuildLut(brightness, contrast);
        fixed (byte* p0 = data)
        fixed (byte* l = lut)
        {
            byte* p = p0;
            byte* end = p0 + (length & ~3);
            while (p < end)
            {
                p[0] = l[p[0]];
                p[1] = l[p[1]];
                p[2] = l[p[2]];
                p += 4;
            }
        }
    }
}
