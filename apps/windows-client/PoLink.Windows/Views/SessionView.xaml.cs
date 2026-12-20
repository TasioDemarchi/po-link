using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoLink.Windows.Preview;

namespace PoLink.Windows.Views;

public partial class SessionView : UserControl
{
    public SessionView() => InitializeComponent();

    private void OnViewportChanged(object sender, SizeChangedEventArgs e) => ArrangeDesktop();
    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => ArrangeDesktop();

    private void ArrangeDesktop()
    {
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0 || DesktopLayout is null) return;
        var vertical = ActualWidth < 760 || ActualWidth < ActualHeight;
        EditorColumn.Width = vertical ? new GridLength(1, GridUnitType.Star) : new GridLength(7, GridUnitType.Star);
        ColumnGap.Width = new GridLength(vertical ? 0 : 8);
        TerminalColumn.Width = vertical ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
        RowGap.Height = new GridLength(vertical ? 8 : 0);
        TerminalRow.Height = vertical ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(TerminalPanel, vertical ? 0 : 2);
        Grid.SetRow(TerminalPanel, vertical ? 2 : 0);
        WorkspaceLabels.Text = vertical ? "· vertical" : "1 · code     2 · term";
        if (DataContext is PreviewViewModel preview)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            preview.SetViewport((int)Math.Round(ActualWidth * dpi.DpiScaleX), (int)Math.Round(ActualHeight * dpi.DpiScaleY), vertical ? SessionLayout.Vertical : SessionLayout.Wide);
        }
    }
}
