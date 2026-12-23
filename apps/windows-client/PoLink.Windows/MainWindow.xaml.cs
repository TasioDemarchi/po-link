using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
using PoLink.Windows.Preview;

namespace PoLink.Windows;

public partial class MainWindow : Window
{
    private readonly PreviewViewModel preview;
    private bool hiddenToTray;
    private bool exitRequested;
    public MainWindow(PreviewViewModel preview)
    {
        this.preview = preview;
        InitializeComponent();
        DataContext = preview;
        Closing += (_, e) =>
        {
            if (!preview.TryCancelPairing()) { e.Cancel = true; return; }
            if (!exitRequested && preview.IsLive && (preview.ClipboardEnabled || preview.BackgroundStartup))
            {
                e.Cancel = true;
                HideToTray();
            }
        };
        Closed += (_, _) => { preview.StopVideo(waitForExit: true); preview.CancelNetwork(); };
        SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(RespectMonitorWorkArea);
        preview.ScreenChanged += (_, _) => SizeForScreen();
        preview.PropertyChanged += (_, _) =>
        {
            if (!preview.IsLive || hiddenToTray) return;
            if (preview.VideoWindowReady && IsVisible) Hide();
            else if (!preview.VideoWindowReady && !IsVisible && IsLoaded)
            {
                Show();
                Activate();
            }
        };
        SizeForScreen();
    }

    internal void HideToTray()
    {
        hiddenToTray = true;
        Hide();
    }

    internal void ShowFromTray()
    {
        hiddenToTray = false;
        if (preview.VideoWindowReady) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void ExitFromTray()
    {
        exitRequested = true;
        Close();
        exitRequested = false;
    }

    private void SizeForScreen()
    {
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        var workArea = SystemParameters.WorkArea;
        MinWidth = preview.Screen == PreviewScreen.Session ? 440 : 480;
        MinHeight = preview.Screen == PreviewScreen.Home ? 340 : 420;
        (double width, double height) = preview.Screen switch
        {
            PreviewScreen.Home => (560, 380),
            PreviewScreen.Pair => (560, 420),
            PreviewScreen.Settings => (560, 420),
            PreviewScreen.DeviceSettings => (560, preview.ShowRevoke ? 580 : 520),
            PreviewScreen.Session when preview.InitialSessionLayout == SessionLayout.Vertical => (540, 1024),
            _ => (1440, 720)
        };
        Width = Math.Min(width, workArea.Width);
        Height = Math.Min(height, workArea.Height);
        if (IsLoaded)
        {
            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = workArea.Top + (workArea.Height - Height) / 2;
        }
    }

    private void OnOptionsClicked(object sender, RoutedEventArgs e)
    {
        var menu = OptionsButton.ContextMenu;
        menu.DataContext = preview;
        Closed += (_, _) => preview.CancelNetwork();
        menu.PlacementTarget = OptionsButton;
        foreach (var item in menu.Items.OfType<System.Windows.Controls.MenuItem>())
            if (item.CommandParameter is string mode && Enum.TryParse<OverlayMode>(mode, out var overlay))
                item.IsChecked = overlay == preview.Overlay;
        menu.IsOpen = true;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (preview.Screen == PreviewScreen.Session) preview.Disconnect.Execute(null);
        else SystemCommands.CloseWindow(this);
    }
    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (MaximizeGlyph is null) return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Data = Geometry.Parse(maximized ? "M 3,1 L 9,1 L 9,7 M 1,3 L 7,3 L 7,9 L 1,9 Z" : "M 1.5,1.5 L 8.5,1.5 L 8.5,8.5 L 1.5,8.5 Z");
        MaximizeButton.ToolTip = maximized ? "Restaurar" : "Maximizar";
        AutomationProperties.SetName(MaximizeButton, maximized ? "Restaurar" : "Maximizar");
    }

    // WindowChrome draws the caption itself. Keep the maximized client inside
    // the current monitor's work area, including a taskbar on any edge.
    private static IntPtr RespectMonitorWorkArea(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int GetMinMaxInfo = 0x0024;
        if (message != GetMinMaxInfo) return IntPtr.Zero;

        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;

        var bounds = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        bounds.MaxPosition = new NativePoint(info.Work.Left - info.Monitor.Left, info.Work.Top - info.Monitor.Top);
        bounds.MaxSize = new NativePoint(info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        Marshal.StructureToPtr(bounds, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
}
