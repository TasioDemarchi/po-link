using System.Windows.Controls;
using PoLink.Windows.Preview;
namespace PoLink.Windows.Views;
public partial class PairView : UserControl
{
    public PairView() => InitializeComponent();

    private void OnPairCodeChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is PreviewViewModel model && sender is PasswordBox input)
            model.PairCode = input.Password;
    }

    private void OnPairCodeVisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (sender is PasswordBox input && !input.IsVisible) input.Clear();
    }

    private void OnAuthorizeClick(object sender, System.Windows.RoutedEventArgs e)
    {
        // The command captures the code synchronously before starting its asynchronous request.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(PairCodeInput.Clear));
    }
}
