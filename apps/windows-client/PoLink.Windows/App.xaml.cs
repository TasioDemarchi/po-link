using System.IO;
using System.Windows;
using PoLink.Windows.Network;
using PoLink.Windows.Preview;

namespace PoLink.Windows;

public partial class App : Application
{
    private FileStream? instanceLock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 0)
        {
            try
            {
                instanceLock = LinkCredentialStore.AcquireInstanceLock();
                VideoLauncher.CleanupAbandonedDirectories();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show("No se pudo reservar el acceso exclusivo a po-link. Cerrá otra instancia si está abierta y reintentá.",
                    "po-link", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(3);
                return;
            }
        }
        var preview = new PreviewViewModel();
        try
        {
            if (e.Args.Length == 0) preview.EnableLive();
            else preview.ApplyArguments(e.Args);
        }
        catch (ArgumentException exception)
        {
            MessageBox.Show(exception.Message, "po-link · vista visual", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        MainWindow = new MainWindow(preview);
        MainWindow.Show();
        preview.StartLiveConnection();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        instanceLock?.Dispose();
    }
}
