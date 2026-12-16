namespace VCamStudio;

/// <summary>Ajustes de edición de un elemento (encuadre, recorte, imagen). Todo en unidades de interfaz (porcentajes / grados).</summary>
public class EditSettings : Observable
{
    double zoom = 100, offX, offY, rot, cl, ct, cr, cb, bright, contrast;
    bool flipH, flipV, videoLoop = true;
    int mode;

    /// <summary>Giro inicial (por ejemplo, orientación EXIF de una foto del móvil).</summary>
    public double BaseRotation { get; set; }

    public double ZoomPercent { get => zoom;     set => Set(ref zoom,     Math.Clamp(value, 10, 500)); }
    public double OffsetX     { get => offX;     set => Set(ref offX,     Math.Clamp(value, -100, 100)); }
    public double OffsetY     { get => offY;     set => Set(ref offY,     Math.Clamp(value, -100, 100)); }
    public double Rotation    { get => rot;      set => Set(ref rot,      Math.Clamp(value, -180, 180)); }
    public bool FlipH         { get => flipH;    set => Set(ref flipH,    value); }
    public bool FlipV         { get => flipV;    set => Set(ref flipV,    value); }
    /// <summary>0 = Ajustar (completo), 1 = Rellenar, 2 = Estirar</summary>
    public int ModeIndex      { get => mode;     set => Set(ref mode,     Math.Clamp(value, 0, 2)); }

    public double CropLeft    { get => cl;       set => Set(ref cl,       Math.Clamp(value, 0, 90)); }
    public double CropTop     { get => ct;       set => Set(ref ct,       Math.Clamp(value, 0, 90)); }
    public double CropRight   { get => cr;       set => Set(ref cr,       Math.Clamp(value, 0, 90)); }
    public double CropBottom  { get => cb;       set => Set(ref cb,       Math.Clamp(value, 0, 90)); }

    public double Brightness  { get => bright;   set => Set(ref bright,   Math.Clamp(value, -100, 100)); }
    public double Contrast    { get => contrast; set => Set(ref contrast, Math.Clamp(value, -100, 100)); }

    public bool VideoLoop     { get => videoLoop; set => Set(ref videoLoop, value); }

    public void ResetFraming()
    {
        ZoomPercent = 100; OffsetX = 0; OffsetY = 0; Rotation = BaseRotation;
        FlipH = false; FlipV = false; ModeIndex = 0;
    }
    public void ResetCrop() { CropLeft = 0; CropTop = 0; CropRight = 0; CropBottom = 0; }
    public void ResetImage() { Brightness = 0; Contrast = 0; }

    public void Rotate90(int direction)
    {
        double r = Rotation + 90 * Math.Sign(direction);
        while (r > 180) r -= 360;
        while (r < -180) r += 360;
        Rotation = r;
    }
}

public sealed class AppSettings : Observable
{
    bool auto, loopList = true;
    double photoSeconds = 5;
    public bool AutoAdvance     { get => auto;          set => Set(ref auto, value); }
    public bool LoopPlaylist    { get => loopList;      set => Set(ref loopList, value); }
    public double PhotoSeconds  { get => photoSeconds;  set => Set(ref photoSeconds, Math.Clamp(value, 1, 120)); }
}
