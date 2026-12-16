using System.Windows;
using System.Windows.Threading;

namespace VCamStudio;

public partial class App : Application
{
    Mutex? singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        singleInstance = new Mutex(true, @"Global\VCamStudio.SingleInstance", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("VCam Studio ya está abierto.", "VCam Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("EXCEPCION NO CONTROLADA: " + a.ExceptionObject);
        base.OnStartup(e);
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("EXCEPCION: " + e.Exception);
        MessageBox.Show("Ocurrió un error inesperado:\n\n" + e.Exception.Message +
                        "\n\nDetalles en " + Log.Dir + "\\app.log", "VCam Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
