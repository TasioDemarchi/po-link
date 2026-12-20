using System.Windows;
using PoLink.Windows.Preview;

namespace PoLink.Windows;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var preview = new PreviewViewModel();
        try
        {
            preview.ApplyArguments(e.Args);
        }
        catch (ArgumentException exception)
        {
            MessageBox.Show(exception.Message, "po-link · vista visual", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        MainWindow = new MainWindow(preview);
        MainWindow.Show();
    }
}
