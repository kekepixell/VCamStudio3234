namespace VCamStudio;

public static class Log
{
    public const string Dir = @"C:\ProgramData\VCamStudio";
    static readonly object gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(Path.Combine(Dir, "app.log"), $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch { /* el registro nunca debe romper la aplicación */ }
    }
}
