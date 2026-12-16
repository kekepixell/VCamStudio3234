using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VCamStudio;

/// <summary>
/// Motor de composición: dibuja el elemento actual (foto o vídeo) con su encuadre, recorte y ajustes
/// en un fotograma de la resolución de salida. Ese MISMO fotograma se muestra en la vista previa
/// y se envía a la cámara virtual.
/// </summary>
public sealed class StageEngine : IDisposable
{
    readonly DispatcherTimer timer;
    readonly DrawingVisual visual = new();
    RenderTargetBitmap? rtb;
    byte[] buf = Array.Empty<byte>();

    BitmapSource? image;
    MediaPlayer? player;
    bool playing = true;
    int errors;

    long statFrames;
    readonly Stopwatch statClock = Stopwatch.StartNew();

    public int OutW { get; private set; } = 1280;
    public int OutH { get; private set; } = 720;
    public int Fps { get; private set; } = 30;
    public WriteableBitmap? Preview { get; private set; }
    public MediaItem? Current { get; private set; }
    public SharedFrameWriter? Writer { get; set; }

    public event Action? PreviewChanged;
    public event Action? VideoEnded;
    public event Action<MediaItem, int, int, TimeSpan>? VideoOpened;
    public event Action<string>? MediaError;
    public event Action<double>? StatsUpdated;

    BitmapScalingMode quality = BitmapScalingMode.HighQuality;
    public BitmapScalingMode Quality
    {
        get => quality;
        set { quality = value; RenderOptions.SetBitmapScalingMode(visual, value); }
    }

    public bool IsVideoLoaded => player != null;
    public bool IsPlaying => playing;

    public TimeSpan Position
    {
        get { try { return player?.Position ?? TimeSpan.Zero; } catch { return TimeSpan.Zero; } }
    }
    public TimeSpan Duration
    {
        get
        {
            try { return player != null && player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan : TimeSpan.Zero; }
            catch { return TimeSpan.Zero; }
        }
    }

    public StageEngine()
    {
        timer = new DispatcherTimer(DispatcherPriority.Render);
        timer.Tick += Tick;
        RenderOptions.SetBitmapScalingMode(visual, quality);
    }

    public void Start() => timer.Start();

    public void SetOutput(int w, int h, int fps)
    {
        w = Math.Max(16, w & ~1);
        h = Math.Max(16, h & ~1);
        if ((long)w * h * 4 > SharedFrameWriter.MaxBuffer) return;
        Fps = Math.Clamp(fps, 1, 120);
        timer.Interval = TimeSpan.FromMilliseconds(1000.0 / Fps);
        if (w != OutW || h != OutH || rtb == null)
        {
            OutW = w; OutH = h;
            rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            buf = new byte[w * h * 4];
            Preview = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            PreviewChanged?.Invoke();
        }
    }

    // ---------- Carga y reproducción ----------
    public void Load(MediaItem? item)
    {
        DisposePlayer();
        image = null;
        Current = item;
        playing = true;
        if (item == null) return;

        try
        {
            if (item.IsVideo)
            {
                var p = new MediaPlayer { ScrubbingEnabled = true, Volume = 0, IsMuted = true };
                p.MediaOpened += (_, _) =>
                {
                    if (!ReferenceEquals(player, p)) return;
                    VideoOpened?.Invoke(item, p.NaturalVideoWidth, p.NaturalVideoHeight, Duration);
                };
                p.MediaEnded += (_, _) =>
                {
                    if (!ReferenceEquals(player, p)) return;
                    if (item.VideoLoop) { p.Position = TimeSpan.Zero; p.Play(); }
                    else VideoEnded?.Invoke();
                };
                p.MediaFailed += (_, e) =>
                {
                    if (!ReferenceEquals(player, p)) return;
                    Log.Write("Vídeo no compatible: " + item.FilePath + " -> " + e.ErrorException?.Message);
                    MediaError?.Invoke("No se pudo reproducir «" + item.Name + "»: " + (e.ErrorException?.Message ?? "formato no compatible") +
                                       ". Prueba con MP4 (H.264).");
                };
                player = p;
                p.Open(new Uri(item.FilePath, UriKind.Absolute));
                p.Play();
            }
            else
            {
                image = ImageLoader.Load(item.FilePath);
            }
        }
        catch (Exception ex)
        {
            Log.Write("Error cargando " + item.FilePath + ": " + ex);
            MediaError?.Invoke("No se pudo abrir «" + item.Name + "»: " + ex.Message);
        }
    }

    public void TogglePlay()
    {
        if (player == null) return;
        playing = !playing;
        if (playing) player.Play(); else player.Pause();
    }

    public void Restart()
    {
        if (player == null) return;
        player.Position = TimeSpan.Zero;
        playing = true;
        player.Play();
    }

    public void SeekFraction(double fraction)
    {
        if (player == null) return;
        var d = Duration;
        if (d <= TimeSpan.Zero) return;
        player.Position = TimeSpan.FromTicks((long)(d.Ticks * Math.Clamp(fraction, 0, 1)));
    }

    void DisposePlayer()
    {
        var p = player; player = null;
        if (p == null) return;
        try { p.Stop(); p.Close(); } catch { }
    }

    // ---------- Dibujo ----------
    void Tick(object? sender, EventArgs e)
    {
        if (rtb == null || Preview == null) return;
        try
        {
            using (var dc = visual.RenderOpen()) Draw(dc);
            rtb.Render(visual);
            rtb.CopyPixels(buf, OutW * 4, 0);
            var cur = Current;
            PixelAdjust.Apply(buf, buf.Length, cur?.Brightness ?? 0, cur?.Contrast ?? 0);
            Preview.WritePixels(new Int32Rect(0, 0, OutW, OutH), buf, OutW * 4, 0);
            Writer?.Write(buf, OutW, OutH);

            statFrames++;
            if (statClock.ElapsedMilliseconds >= 1000)
            {
                StatsUpdated?.Invoke(statFrames * 1000.0 / statClock.ElapsedMilliseconds);
                statFrames = 0; statClock.Restart();
            }
        }
        catch (Exception ex)
        {
            if (errors++ < 5) Log.Write("Error en el fotograma: " + ex);
        }
    }

    void Draw(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, OutW, OutH));
        var it = Current;
        if (it == null) { DrawIdle(dc); return; }

        double sw, sh;
        if (it.IsVideo)
        {
            if (player == null) return;
            sw = player.NaturalVideoWidth; sh = player.NaturalVideoHeight;
        }
        else
        {
            if (image == null) return;
            sw = image.PixelWidth; sh = image.PixelHeight;
        }
        if (sw < 2 || sh < 2) return;

        // Zona visible tras el recorte (en píxeles de la fuente)
        double cl = sw * it.CropLeft / 100, ct = sh * it.CropTop / 100;
        double cw = sw - cl - sw * it.CropRight / 100;
        double ch = sh - ct - sh * it.CropBottom / 100;
        if (cw < 8 || ch < 8) return;

        // Escala base según el modo; con giros de 90° se intercambian las medidas
        double rm = ((it.Rotation % 180) + 180) % 180;
        bool swapped = Math.Abs(rm - 90) < 0.5;
        double rw = swapped ? ch : cw, rh = swapped ? cw : ch;
        double bx, by;
        switch (it.ModeIndex)
        {
            case 1:  bx = by = Math.Max(OutW / rw, OutH / rh); break;                          // Rellenar
            case 2:  if (swapped) { bx = OutH / cw; by = OutW / ch; } else { bx = OutW / cw; by = OutH / ch; } break; // Estirar
            default: bx = by = Math.Min(OutW / rw, OutH / rh); break;                          // Ajustar
        }
        double z = it.ZoomPercent / 100.0;
        bx *= z; by *= z;

        dc.PushTransform(new TranslateTransform(OutW / 2.0 + it.OffsetX / 100.0 * OutW, OutH / 2.0 + it.OffsetY / 100.0 * OutH));
        dc.PushTransform(new ScaleTransform(it.FlipH ? -1 : 1, it.FlipV ? -1 : 1));   // espejo en espacio de salida
        dc.PushTransform(new RotateTransform(it.Rotation));
        dc.PushTransform(new ScaleTransform(bx, by));
        dc.PushClip(new RectangleGeometry(new Rect(-cw / 2, -ch / 2, cw, ch)));

        var r = new Rect(-cw / 2 - cl, -ch / 2 - ct, sw, sh);
        if (it.IsVideo && player != null) dc.DrawVideo(player, r);
        else if (image != null) dc.DrawImage(image, r);

        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
    }

    void DrawIdle(DrawingContext dc)
    {
        var bg = new LinearGradientBrush(Color.FromRgb(0x14, 0x17, 0x22), Color.FromRgb(0x0B, 0x0D, 0x12), 90);
        dc.DrawRectangle(bg, null, new Rect(0, 0, OutW, OutH));
        double fs = Math.Max(14, OutH / 22.0);
        var tf = new Typeface("Segoe UI");
        var t1 = new FormattedText("VCam Studio", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, fs * 1.8,
                                   new SolidColorBrush(Color.FromRgb(0xE8, 0xEA, 0xF0)), 1.0);
        var t2 = new FormattedText("Añade una foto o un vídeo para empezar", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, fs,
                                   new SolidColorBrush(Color.FromRgb(0x8B, 0x93, 0xA7)), 1.0);
        dc.DrawText(t1, new Point((OutW - t1.Width) / 2, OutH / 2 - t1.Height - 4));
        dc.DrawText(t2, new Point((OutW - t2.Width) / 2, OutH / 2 + 6));
    }

    public void Dispose()
    {
        timer.Stop();
        DisposePlayer();
        Writer = null;
    }
}
