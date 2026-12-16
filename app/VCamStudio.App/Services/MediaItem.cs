using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VCamStudio;

/// <summary>Elemento de la biblioteca: una foto o un vídeo con sus propios ajustes de edición.</summary>
public sealed class MediaItem : EditSettings
{
    string info = "";

    public string FilePath { get; private set; } = "";
    public string Name { get; private set; } = "";
    public bool IsVideo { get; private set; }
    public ImageSource? Thumbnail { get; private set; }
    public string Info { get => info; set => Set(ref info, value); }

    public static MediaItem Create(string path)
    {
        var it = new MediaItem
        {
            FilePath = path,
            Name = Path.GetFileName(path),
            IsVideo = MediaKinds.IsVideo(path)
        };
        if (it.IsVideo)
        {
            it.Info = "Vídeo · " + Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        }
        else
        {
            ImageLoader.ReadInfo(path, out int w, out int h, out double rot);
            it.BaseRotation = rot;
            it.Rotation = rot;
            it.Thumbnail = ImageLoader.LoadThumbnail(path, rot);
            it.Info = $"Foto · {w}×{h}";
        }
        return it;
    }
}

public static class ImageLoader
{
    public const int MaxDimension = 4096;

    /// <summary>Lee tamaño y orientación EXIF sin decodificar toda la imagen.</summary>
    public static void ReadInfo(string path, out int width, out int height, out double exifRotation)
    {
        var dec = BitmapDecoder.Create(new Uri(path, UriKind.Absolute), BitmapCreateOptions.None, BitmapCacheOption.None);
        var frame = dec.Frames[0];
        width = frame.PixelWidth;
        height = frame.PixelHeight;
        exifRotation = 0;
        try
        {
            if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation"))
            {
                ushort o = Convert.ToUInt16(md.GetQuery("System.Photo.Orientation"));
                exifRotation = o switch { 3 => 180, 6 => 90, 8 => -90, _ => 0 };
            }
        }
        catch { /* sin metadatos: sin giro */ }
    }

    public static ImageSource LoadThumbnail(string path, double rotation)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri(path, UriKind.Absolute);
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.DecodePixelWidth = 200;
        bi.EndInit();
        bi.Freeze();
        if (Math.Abs(rotation) < 1) return bi;
        var tb = new TransformedBitmap(bi, new RotateTransform(rotation));
        tb.Freeze();
        return tb;
    }

    /// <summary>Carga la imagen para emitirla (reduce las muy grandes para no gastar memoria).</summary>
    public static BitmapSource Load(string path)
    {
        var uri = new Uri(path, UriKind.Absolute);
        var dec = BitmapDecoder.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.None);
        int w = dec.Frames[0].PixelWidth, h = dec.Frames[0].PixelHeight;

        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = uri;
        bi.CacheOption = BitmapCacheOption.OnLoad;
        if (Math.Max(w, h) > MaxDimension)
        {
            if (w >= h) bi.DecodePixelWidth = MaxDimension; else bi.DecodePixelHeight = MaxDimension;
        }
        bi.EndInit();
        bi.Freeze();
        return bi;
    }
}
