using System.Diagnostics;
using Microsoft.Win32;

namespace VCamStudio;

/// <summary>Gestiona VCamHelper.exe: registro del origen COM y cámara virtual activa mientras la app la necesite.</summary>
public sealed class CameraHost : IDisposable
{
    public const string ClsidKeyPath = @"SOFTWARE\Classes\CLSID\{7B3E5A10-8C2D-4F6B-9A41-2D5E6C7F8A90}\InprocServer32";

    Process? proc;
    volatile bool stopping;
    public event Action? Exited;

    public static string BaseDir => AppContext.BaseDirectory;
    public static string HelperPath => Path.Combine(BaseDir, "VCamHelper.exe");
    public static string DllPath => Path.Combine(BaseDir, "VCamSource.dll");

    public bool IsRunning
    {
        get { try { return proc != null && !proc.HasExited; } catch { return false; } }
    }

    public static string? RegisteredDllPath()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = hklm.OpenSubKey(ClsidKeyPath);
            return k?.GetValue(null) as string;
        }
        catch { return null; }
    }

    /// <summary>true si el DLL registrado en Windows es el mismo archivo (o una copia idéntica) que el de esta aplicación.</summary>
    public static bool IsRegistrationCurrent()
    {
        try
        {
            string? reg = RegisteredDllPath();
            if (string.IsNullOrEmpty(reg) || !File.Exists(reg) || !File.Exists(DllPath)) return false;
            var a = new FileInfo(reg); var b = new FileInfo(DllPath);
            return a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
        }
        catch { return false; }
    }

    async Task<(bool ok, string message)> EnsureInstalledAsync()
    {
        if (IsRegistrationCurrent()) return (true, "");
        Log.Write("Registro del DLL ausente o desactualizado: ejecutando VCamHelper install");
        var psi = new ProcessStartInfo(HelperPath, "install")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true
        };
        using var p = Process.Start(psi);
        if (p == null) return (false, "No se pudo ejecutar VCamHelper.exe.");
        p.StandardInput.Close();                                    // por si el helper esperase una tecla
        var outTask = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(40000)) { try { p.Kill(); } catch { } return (false, "La instalación del componente de cámara tardó demasiado."); }
        string output = await outTask;
        Log.Write("VCamHelper install -> código " + p.ExitCode + " " + output.Trim());
        return IsRegistrationCurrent()
            ? (true, "")
            : (false, "No se pudo registrar el componente de cámara: " + output.Trim());
    }

    public async Task<(bool ok, string message)> StartAsync()
    {
        if (IsRunning) return (true, "ya activa");
        if (!File.Exists(HelperPath)) return (false, "Falta VCamHelper.exe junto a la aplicación.");
        if (!File.Exists(DllPath)) return (false, "Falta VCamSource.dll junto a la aplicación.");

        var inst = await EnsureInstalledAsync();
        if (!inst.ok) return inst;

        var psi = new ProcessStartInfo(HelperPath, "serve " + Environment.ProcessId)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        Process? p;
        try { p = Process.Start(psi); }
        catch (Exception ex) { return (false, "No se pudo iniciar VCamHelper.exe: " + ex.Message); }
        if (p == null) return (false, "No se pudo iniciar VCamHelper.exe.");

        stopping = false;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => { if (!stopping) Exited?.Invoke(); };

        string? line;
        try { line = await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
        catch (TimeoutException) { line = null; }
        catch (Exception ex) { line = "STATUS:FAIL " + ex.Message; }
        Log.Write("VCamHelper serve -> " + (line ?? "(sin respuesta)"));

        if (line != null && line.StartsWith("STATUS:OK", StringComparison.Ordinal))
        {
            proc = p;
            return (true, "ok");
        }
        stopping = true;
        try { if (!p.HasExited) p.Kill(); } catch { }
        p.Dispose();
        return (false, line?.Replace("STATUS:FAIL", "").Trim() is { Length: > 0 } m ? "Windows rechazó crear la cámara: " + m
                                                                                      : "La cámara virtual no respondió a tiempo.");
    }

    public void Stop()
    {
        var p = proc; proc = null;
        if (p == null) return;
        stopping = true;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.WriteLine("quit"); p.StandardInput.Flush(); } catch { }
                if (!p.WaitForExit(2500)) p.Kill();
            }
        }
        catch { }
        finally { p.Dispose(); }
    }

    public void Dispose() => Stop();
}
