using System.IO;
using System.Windows;
using PoLink.Windows.Network;
using PoLink.Windows.Preview;

namespace PoLink.Windows;

public partial class App : Application
{
    private FileStream? instanceLock;
    private ClipboardSync? clipboard;
    private FileClipboardSync? clipboardFiles;
    private System.Windows.Forms.NotifyIcon? tray;
    private System.Drawing.Icon? trayIcon;
    private EventWaitHandle? activation;
    private RegisteredWaitHandle? activationWait;
    private static string ActivationName => @"Local\po-link-activate-" + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var background = e.Args is ["--background"];
        var live = e.Args.Length == 0 || background;
        if (live)
        {
            try
            {
                instanceLock = LinkCredentialStore.AcquireInstanceLock();
                VideoLauncher.CleanupAbandonedDirectories();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (!background && EventWaitHandle.TryOpenExisting(ActivationName, out var existing))
                {
                    using (existing) existing.Set();
                    Shutdown();
                    return;
                }
                if (background) { Shutdown(3); return; }
                MessageBox.Show("No se pudo reservar el acceso exclusivo a po-link. Cerrá otra instancia si está abierta y reintentá.",
                    "po-link", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(3);
                return;
            }
        }
        var preview = new PreviewViewModel();
        try
        {
            if (live) preview.EnableLive();
            else preview.ApplyArguments(e.Args);
        }
        catch (ArgumentException exception)
        {
            MessageBox.Show(exception.Message, "po-link · vista visual", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        var window = new MainWindow(preview);
        MainWindow = window;
        if (live)
        {
            var clipboardRounds = new ClipboardRoundCoordinator();
            clipboard = new ClipboardSync(() => preview.ClipboardCredential, preview.SetClipboardStatus, clipboardRounds);
            clipboardFiles = new FileClipboardSync(() => preview.ClipboardFilesCredential, preview.SetClipboardFilesStatus, clipboardRounds);
            preview.CancelFileTransfer = clipboardFiles.Cancel;
            trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            tray = new System.Windows.Forms.NotifyIcon { Icon = trayIcon, Text = "po-link", Visible = true };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            var open = menu.Items.Add("Abrir po-link");
            var toggle = menu.Items.Add("Portapapeles compartido");
            var files = menu.Items.Add("Copia de archivos");
            var filesCancel = menu.Items.Add("Cancelar transferencia");
            var exit = menu.Items.Add("Salir");
            open.Click += (_, _) => window.ShowFromTray();
            toggle.Click += (_, _) => preview.ClipboardEnabled = !preview.ClipboardEnabled;
            files.Click += (_, _) => preview.ClipboardFilesEnabled = !preview.ClipboardFilesEnabled;
            filesCancel.Click += (_, _) => clipboardFiles.Cancel();
            exit.Click += (_, _) => window.ExitFromTray();
            tray.DoubleClick += (_, _) => window.ShowFromTray();
            tray.ContextMenuStrip = menu;
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationName);
            activationWait = ThreadPool.RegisterWaitForSingleObject(activation,
                (_, _) => Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, false);
            void UpdateTray()
            {
                toggle.Text = preview.ClipboardEnabled ? "Pausar portapapeles" : "Activar portapapeles";
                toggle.Enabled = preview.HasLink && !preview.CancellationPending;
                files.Text = preview.ClipboardFilesEnabled ? "Pausar copia de archivos" : "Activar copia de archivos";
                files.Enabled = preview.CanToggleClipboardFiles;
                filesCancel.Visible = preview.ClipboardFilesTransferring;
                var status = preview.ClipboardFilesEnabled && preview.ClipboardEnabled ? preview.ClipboardFilesStatus : preview.ClipboardStatus;
                tray.Text = $"po-link · {status}";
                clipboard.Refresh();
                clipboardFiles.Refresh();
            }
            preview.PropertyChanged += (_, _) => UpdateTray();
            UpdateTray();
        }
        // Initialize the window handle before hiding; the dispatcher owns the
        // clipboard and tray even when no visible window or renderer exists.
        if (background) { window.ShowActivated = false; window.Show(); window.HideToTray(); window.ShowActivated = true; }
        else window.Show();
        preview.StartLiveConnection(allowVideo: !background);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        activationWait?.Unregister(null);
        activation?.Dispose();
        clipboardFiles?.Dispose();
        clipboard?.Dispose();
        if (tray is not null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
        }
        trayIcon?.Dispose();
        base.OnExit(e);
        instanceLock?.Dispose();
    }
}
