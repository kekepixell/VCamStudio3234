namespace VCamStudio;

public static class MediaKinds
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".webp",
          ".heic", ".heif", ".avif", ".ico", ".jxr", ".wdp" };

    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".asf", ".avi", ".mkv", ".webm", ".mpg", ".mpeg", ".mpe",
          ".3gp", ".3g2", ".ts", ".mts", ".m2ts" };

    public static bool IsImage(string path) => Images.Contains(Path.GetExtension(path));
    public static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path));
    public static bool IsSupported(string path) => IsImage(path) || IsVideo(path);

    public const string DialogFilter =
        "Fotos y vídeos|*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.avif;*.ico;*.jxr;" +
        "*.mp4;*.m4v;*.mov;*.wmv;*.asf;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.3gp;*.ts;*.mts;*.m2ts" +
        "|Fotos|*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.avif;*.ico;*.jxr" +
        "|Vídeos|*.mp4;*.m4v;*.mov;*.wmv;*.asf;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.3gp;*.ts;*.mts;*.m2ts" +
        "|Todos los archivos|*.*";
}
