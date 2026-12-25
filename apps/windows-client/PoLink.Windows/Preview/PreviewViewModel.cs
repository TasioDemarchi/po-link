using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using PoLink.Windows.Network;
using System.Net;
using System.Windows.Input;
using System.Windows.Threading;

namespace PoLink.Windows.Preview;

public enum PreviewScreen { Home, Pair, Settings, DeviceSettings, Session }
public enum HomeState { Available, Connecting, Unavailable, Error, Empty }
public enum PairState { Discovery, Manual, Authorization, Waiting, Error, Linked, Empty }
public enum SessionState { Active, Reconnecting, Error }
public enum OverlayMode { Hidden, Basic, Detailed }
public enum SessionLayout { Wide, Vertical }

/// <summary>WPF navigation for the LAN client and the explicit visual preview scenarios.</summary>
public sealed class PreviewViewModel : INotifyPropertyChanged
{
    private readonly DispatcherTimer timer = new();
    private readonly DispatcherTimer connectionTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Action? pendingTransition;
    private bool linked = true;
    private CancellationTokenSource? networkOperation;
    private LinkCredential? credential;
    private VideoLauncher? videoSession;
    private readonly DispatcherTimer videoWindowTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTime videoWindowDeadline;
    public bool VideoWindowReady { get; private set; }
    private ClientPreferences preferences = new();
    private int videoFps = 60;
    private bool clipboardEnabled;
    public bool ClipboardEnabled
    {
        get => clipboardEnabled;
        set
        {
            if (value == clipboardEnabled || !HasLink || CancellationPending) return;
            clipboardEnabled = value;
            SaveDevicePreferences();
            Notify();
        }
    }
    public string ClipboardStatus { get; private set; } = "Pausado";
    internal LinkCredential? ClipboardCredential => IsLive && ClipboardEnabled && !approvalPairAttempt &&
        credential is { CancellationPending: false } && (linked || networkOperation is null) ? credential : null;
    internal void SetClipboardStatus(string status)
    {
        if (ClipboardStatus == status) return;
        ClipboardStatus = status;
        Notify();
    }
    private bool clipboardFilesEnabled;
    public bool ClipboardFilesEnabled
    {
        get => clipboardFilesEnabled;
        set
        {
            if (value == clipboardFilesEnabled || !HasLink || CancellationPending || (value && !ClipboardEnabled)) return;
            if (credential is null || IsPreview) return;
            try
            {
                FileClipboardConsent.Set(credential, value);
                clipboardFilesEnabled = value;
                PreferencesStatus = "";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                if (!value) clipboardFilesEnabled = false;
                PreferencesStatus = "No se pudo guardar el permiso de archivos.";
            }
            Notify();
        }
    }
    public bool CanToggleClipboardFiles => HasLink && ClipboardEnabled && !CancellationPending;
    public string ClipboardFilesStatus { get; private set; } = "Pausado";
    public bool ClipboardFilesTransferring { get; private set; }
    internal LinkCredential? ClipboardFilesCredential => ClipboardFilesEnabled ? ClipboardCredential : null;
    internal Action? CancelFileTransfer { get; set; }
    internal void SetClipboardFilesStatus(string status, bool transferring)
    {
        if (ClipboardFilesStatus == status && ClipboardFilesTransferring == transferring) return;
        ClipboardFilesStatus = status;
        ClipboardFilesTransferring = transferring;
        Notify();
    }
    public bool BackgroundStartup
    {
        get => IsLive && ClipboardStartup.IsEnabled;
        set
        {
            if (IsPreview) return;
            try { ClipboardStartup.SetEnabled(value); PreferencesStatus = ""; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { PreferencesStatus = "No se pudo cambiar el inicio en segundo plano."; }
            Notify();
        }
    }
    public bool Fps30 { get => videoFps == 30; set { if (value) SetVideoFps(30); } }
    public bool Fps60 { get => videoFps == 60; set { if (value) SetVideoFps(60); } }
    public string PreferencesStatus { get; private set; } = "";
    public bool HasPreferencesStatus => PreferencesStatus.Length != 0;
    public bool CanOpenVideo => IsLive && linked && credential is { CancellationPending: false } && videoSession is null && CanProbe;
    public bool VideoOpen => videoSession is not null;
    public string VideoStatus { get; private set; } = "";
    private string? confirmedAddress;
    private bool approvalPairAttempt;
    public string PairFingerprint { get; set; } = "";
    public string PairCode { get; set; } = "";
    public string LinkStatus { get; private set; } = "";
    public bool IsPreview { get; private set; } = true;
    public bool IsLive => !IsPreview;
    public string LanStatus { get; private set; } = "";
    public IReadOnlyList<LanHost> Hosts { get; private set; } = [];
    private LanHost? selectedHost;
    public LanHost? SelectedHost
    {
        get => selectedHost;
        set { selectedHost = value; Notify(); }
    }
    public bool CanProbe => networkOperation is null;
    public bool CanConfirmHost => CanProbe && SelectedHost is not null;
    public bool CanAuthorize => CanProbe && credential is null && SelectedHost?.Address.ToString() == confirmedAddress && confirmedAddress is not null;
    public bool CanStartPair => IsPreview || (credential is null && CanProbe);
    public bool CanBrowseDevices => IsPreview || (CanProbe && !VideoOpen && !CancellationPending &&
        (credential is null || !approvalPairAttempt || linked));
    public string BrowseDevicesLabel => HasLink ? "Dispositivos disponibles" : "Vincular dispositivo";
    public bool CanUseLinkedHost => IsLive && credential is { CancellationPending: false } &&
        CanProbe && SelectedHost?.Address.ToString() == confirmedAddress && confirmedAddress is not null;
    public bool HasLink => IsPreview ? linked : credential is not null;
    public string LinkFingerprint => IsPreview ? FullFingerprint : credential?.HostFingerprint ?? "";
    public bool CanConfigure => IsPreview || (CanProbe && !VideoOpen);
    public bool CanEditDevice => IsPreview ? linked : credential is { CancellationPending: false } && !VideoOpen;
    public bool CanConfigureDevice => CanEditDevice && CanConfigure;
    public bool IsSettingsScreen => Screen is PreviewScreen.Settings or PreviewScreen.DeviceSettings;
    public string SettingsTitle => Screen == PreviewScreen.DeviceSettings ? DeviceName : "Configuración";
    public bool CanManageLink => IsPreview || (credential is { CancellationPending: false } && CanProbe && !VideoOpen);
    public bool CancellationPending => credential?.CancellationPending == true;
    public string ConnectLabel => CancellationPending ? "Reintentar cancelación" : "Conectar";
    public bool CanConnect => IsPreview || (credential is not null && CanProbe && !VideoOpen);
    public bool CanConnectManually => IsLive && credential is not null && CanProbe &&
        Home is HomeState.Unavailable or HomeState.Error;
    public string ManualConnectLabel => CancellationPending ? "Cancelar por IP" : "Conectar por IP";
    public string ManualConnectDescription => CancellationPending ? "Reintentar cancelación por IP manual" : "Conectar por IP manual";
    public string AvailableLabel => IsPreview ? "Disponible" : "Autorizado";
    public string ConnectingLabel => IsPreview ? "Negociando sesión segura en LAN…" : LinkStatus;
    public string LanLabel => IsPreview ? "Solo red local (LAN) · Demo" : "Solo red local (LAN)";
    private bool autoConnect = true;
    private string address = "192.168.1.42";
    private string manualAddress = "";
    private bool showRevoke;

    public PreviewScreen Screen { get; private set; } = PreviewScreen.Home;
    public HomeState Home { get; private set; } = HomeState.Available;
    public PairState Pair { get; private set; } = PairState.Discovery;
    public SessionState Session { get; private set; } = SessionState.Active;
    public OverlayMode Overlay { get; private set; } = OverlayMode.Basic;
    public SessionLayout Layout { get; private set; } = SessionLayout.Wide;
    public SessionLayout InitialSessionLayout { get; private set; } = SessionLayout.Wide;

    private string deviceName = "Omarchy";
    public string DeviceName => deviceName;
    public string DeviceNameInput { get; set; } = "Omarchy";
    public string Fingerprint => "4F:9A:2C:8E";
    public string FullFingerprint => "4F:9A:2C:8E:11:B7";
    public string NetworkDescription => IsPreview ? $"Ethernet · {Address}" : $"{credential?.Address} · TLS 1.3";
    public string IdentityDescription => $"{Address} · Huella {Fingerprint}";
    public string LinkDescription => IsPreview ? (linked ? $"Huella {Fingerprint} · Vinculado" : "Sin dispositivo vinculado") : credential is null ? "Sin vínculo guardado" : $"{credential.Address} · {(CancellationPending ? "Cancelación pendiente" : linked ? "Verificado" : "Pendiente de comprobar")}";
    public string ErrorDescription => IsPreview ? $"Tiempo de espera agotado al iniciar sesión ({Address})." : LinkStatus;
    public string EmptyDescription => IsLive && !string.IsNullOrEmpty(LinkStatus) ? LinkStatus : "Vinculá tu notebook Omarchy en la misma red local (LAN).";
    public string UnavailableDescription => IsPreview ? "Sin respuesta en la red local" : LinkStatus;
    public string RevokeDescription => $"¿Revocar el vínculo con {DeviceName}? Será necesario autorizarlo nuevamente desde el equipo remoto.";
    public string SessionErrorDescription => $"Se perdió la conexión simulada con Omarchy ({Address}). No se envían entradas hasta reconectar.";
    public bool IsLinked => linked;
    public bool OverlayHidden { get => Overlay == OverlayMode.Hidden; set { if (value) SetOverlay(OverlayMode.Hidden); } }
    public bool OverlayBasic { get => Overlay == OverlayMode.Basic; set { if (value) SetOverlay(OverlayMode.Basic); } }
    public bool OverlayDetailed { get => Overlay == OverlayMode.Detailed; set { if (value) SetOverlay(OverlayMode.Detailed); } }
    public bool AutoConnect
    {
        get => autoConnect;
        set
        {
            if (autoConnect == value) return;
            autoConnect = value;
            SavePreferences();
            Notify();
        }
    }
    public string Address { get => address; set { address = value; Notify(); } }
    public string ManualAddress { get => manualAddress; set { manualAddress = value; Notify(); } }
    public bool ShowRevoke { get => showRevoke; private set { showRevoke = value; Notify(); } }
    public string Viewport { get; private set; } = "3440×1440";
    public string ModeDescription => $"{Viewport} · {(Layout == SessionLayout.Vertical ? "Vertical" : "Virtual")} · Demo";
    public string OverlayModeDescription => $"{Viewport} · 60 Hz";
    public string TitleText => Screen switch
    {
        PreviewScreen.Pair => "po-link · Dispositivos disponibles",
        PreviewScreen.Settings => "po-link · Configuración",
        PreviewScreen.DeviceSettings => $"po-link · {DeviceName}",
        PreviewScreen.Session => $"po-link · {DeviceName}",
        _ => "po-link"
    };

    public ICommand Navigate { get; }
    public ICommand Connect { get; }
    public ICommand ConnectManually { get; }
    public ICommand CancelConnection { get; }
    public ICommand PairAction { get; }
    public ICommand ChangeOverlay { get; }
    public ICommand SaveDeviceName { get; }
    public ICommand Revoke { get; }
    public ICommand RetrySession { get; }
    public ICommand Disconnect { get; }
    public ICommand OpenVideo { get; }
    public ICommand CloseVideo { get; }
    public ICommand CancelClipboardFiles { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? ScreenChanged;

    public PreviewViewModel()
    {
        videoWindowTimer.Tick += (_, _) => CheckVideoWindow();
        connectionTimer.Tick += (_, _) => { connectionTimer.Stop(); _ = RunLinkActionAsync(false, monitor: true); };
        timer.Tick += (_, _) => { timer.Stop(); var transition = pendingTransition; pendingTransition = null; transition?.Invoke(); };
        Navigate = new PreviewCommand(parameter => NavigateTo((PreviewScreen)Enum.Parse(typeof(PreviewScreen), parameter?.ToString() ?? "Home", true)));
        Connect = new PreviewCommand(_ => BeginConnection());
        ConnectManually = new PreviewCommand(_ =>
        {
            if (CanConnectManually) _ = RunLinkActionAsync(false, manualTarget: ManualAddress, openVideo: true);
        });
        CancelConnection = new PreviewCommand(_ =>
        {
            if (VideoOpen) StopVideo();
            else NavigateTo(PreviewScreen.Home);
        });
        PairAction = new PreviewCommand(parameter => ChangePair(parameter?.ToString() ?? "Discovery"));
        ChangeOverlay = new PreviewCommand(parameter => SetOverlay(Enum.Parse<OverlayMode>(parameter?.ToString() ?? "Basic", true)));
        SaveDeviceName = new PreviewCommand(_ => RenameDevice());
        Revoke = new PreviewCommand(parameter =>
        {
            if (IsLive && parameter?.ToString() == "Confirm") { _ = RunLinkActionAsync(true); return; }
            if (parameter?.ToString() == "Confirm") { linked = false; ShowRevoke = false; NavigateTo(PreviewScreen.Home); }
            else ShowRevoke = parameter?.ToString() == "Ask";
        });
        RetrySession = new PreviewCommand(_ => { Session = SessionState.Reconnecting; Notify(); Schedule(() => { Session = SessionState.Active; Notify(); }, 1800); });
        Disconnect = new PreviewCommand(_ => NavigateTo(PreviewScreen.Home));
        OpenVideo = new PreviewCommand(parameter => StartVideo(parameter?.ToString() == "30" ? 30 : 60));
        CloseVideo = new PreviewCommand(_ => StopVideo());
        CancelClipboardFiles = new PreviewCommand(_ => CancelFileTransfer?.Invoke());
    }

    private void SetVideoFps(int fps)
    {
        if (!CanEditDevice || videoFps == fps) return;
        videoFps = fps;
        SaveDevicePreferences();
        Notify();
    }

    private void SetOverlay(OverlayMode overlay, bool notify = true)
    {
        if (Overlay == overlay) return;
        Overlay = overlay;
        SavePreferences();
        if (notify) Notify();
    }

    private void RenameDevice()
    {
        if (!CanEditDevice) return;
        var name = DeviceNameInput.Trim();
        if (name.Length == 0) name = new DevicePreferences().Name;
        if (!DevicePreferences.IsValidName(name))
        {
            PreferencesStatus = "Ingresá un nombre válido de hasta 48 caracteres.";
            Notify();
            return;
        }
        deviceName = name;
        DeviceNameInput = name;
        SaveDevicePreferences();
        Notify();
    }

    private void LoadDevicePreferences()
    {
        var device = preferences.ForDevice(credential?.HostFingerprint);
        deviceName = device.Name;
        DeviceNameInput = device.Name;
        videoFps = device.VideoFps;
        clipboardEnabled = device.ClipboardSync;
        clipboardFilesEnabled = credential is { CancellationPending: false } && FileClipboardConsent.Enabled(credential);
    }

    private void SaveDevicePreferences()
    {
        if (IsPreview || credential is not { CancellationPending: false }) return;
        preferences.Devices[credential.HostFingerprint.ToUpperInvariant()] = new DevicePreferences(DeviceName, videoFps, ClipboardEnabled);
        SavePreferences();
    }

    private void SavePreferences()
    {
        if (IsPreview) return;
        try
        {
            preferences = preferences with { AutoConnect = AutoConnect, Overlay = Overlay.ToString().ToLowerInvariant() };
            ClientPreferencesStore.Save(preferences);
            PreferencesStatus = "";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            PreferencesStatus = "No se pudieron guardar las preferencias. Los cambios se mantienen en esta apertura.";
        }
    }

    private void SyncOverlay(VideoLauncher session, bool notify = true)
    {
        if (Enum.TryParse<OverlayMode>(session.ReadOverlay(), true, out var overlay))
            SetOverlay(overlay, notify);
    }

    private void StartVideo(int fps)
    {
        if (!CanOpenVideo || credential is null) return;
        connectionTimer.Stop();
        try
        {
            videoSession = VideoLauncher.Start(credential, fps, session =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (videoSession != session) return;
                    videoWindowTimer.Stop();
                    SyncOverlay(session, notify: false);
                    VideoWindowReady = false;
                    videoSession = null;
                    VideoStatus = session.Process.ExitCode == 0 ? "Sesión cerrada." : "El motor de video terminó con un error. Reintentá la conexión.";
                    LinkStatus = VideoStatus;
                    Home = session.Process.ExitCode == 0 ? HomeState.Unavailable : HomeState.Error;
                    linked = false;
                    session.Process.Dispose();
                    if (credential is not null) connectionTimer.Start();
                    Notify();
                }), Overlay.ToString().ToLowerInvariant(), DeviceName);
            Home = HomeState.Connecting;
            LinkStatus = "Abriendo el escritorio remoto…";
            VideoStatus = $"Escritorio remoto · {fps} FPS objetivo";
            videoWindowDeadline = DateTime.UtcNow.AddSeconds(15);
            videoWindowTimer.Interval = TimeSpan.FromMilliseconds(100);
            videoWindowTimer.Start();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception or UnauthorizedAccessException)
        {
            VideoStatus = "No se pudo abrir el motor de video. Verificá su configuración.";
            LinkStatus = VideoStatus;
            Home = HomeState.Error;
        }
        Notify();
    }

    private void CheckVideoWindow()
    {
        if (videoSession is not { } session) { videoWindowTimer.Stop(); return; }
        if (VideoWindowReady)
        {
            SyncOverlay(session);
            return;
        }
        session.Process.Refresh();
        if (session.Process.MainWindowHandle != IntPtr.Zero)
        {
            videoWindowTimer.Interval = TimeSpan.FromSeconds(1);
            VideoWindowReady = true;
            Notify();
        }
        else if (DateTime.UtcNow >= videoWindowDeadline)
        {
            videoWindowTimer.Stop();
            StopVideo();
        }
    }

    public void StopVideo(bool waitForExit = false)
    {
        videoWindowTimer.Stop();
        if (videoSession is not { } session) return;
        var process = session.Process;
        try
        {
            if (!process.HasExited && !process.CloseMainWindow()) process.Kill(entireProcessTree: true);
            if (waitForExit)
            {
                if (!process.WaitForExit(5000))
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                }
                session.Cleanup();
                SyncOverlay(session, notify: false);
                VideoWindowReady = false;
                videoSession = null;
                process.Dispose();
            }
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { VideoStatus = "No se pudo cerrar el motor de video."; }
    }

    public void EnableLive()
    {
        IsPreview = false;
        linked = false;
        address = "";
        Home = HomeState.Empty;
        try
        {
            credential = LinkCredentialStore.Load();
            if (credential is not null)
            {
                Home = HomeState.Unavailable;
                LinkStatus = CancellationPending ? "Cancelación pendiente. Se reintentará al recuperar la red." : "Vínculo guardado. Listo para conectar.";
                address = credential.Address;
                manualAddress = credential.Address;
            }
        }
        catch (Exception error) when (error is IOException or CryptographicException or System.Text.Json.JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            Home = HomeState.Error;
            LinkStatus = "No se pudo leer el vínculo guardado.";
        }
        try
        {
            preferences = ClientPreferencesStore.Load(legacyFingerprint:
                credential is { CancellationPending: false } ? credential.HostFingerprint : null);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            PreferencesStatus = "No se pudieron leer las preferencias. Se aplicaron valores predeterminados.";
        }
        autoConnect = preferences.AutoConnect;
        Overlay = Enum.Parse<OverlayMode>(preferences.Overlay, true);
        LoadDevicePreferences();
    }

    public void StartLiveConnection(bool allowVideo = true)
    {
        if (IsLive && credential is not null) _ = RunLinkActionAsync(false, openVideo: allowVideo && AutoConnect);
    }

    public bool TryCancelPairing(bool includeUncertain = false)
    {
        var waiting = Pair == PairState.Waiting && networkOperation is not null;
        var uncertain = includeUncertain && approvalPairAttempt && credential is not null && !linked;
        if (!IsLive || Screen != PreviewScreen.Pair || (!waiting && !uncertain))
            return true;
        // Persist cancellation before signalling the in-flight poll. Closing the
        // application or losing the network cannot turn it into a usable link.
        if (credential is { CancellationPending: false } candidate)
        {
            try
            {
                var cancelled = candidate with { CancellationPending = true };
                LinkCredentialStore.Save(cancelled);
                credential = cancelled;
            }
            catch (Exception error) when (IsControlError(error))
            {
                LanStatus = "No se pudo guardar la cancelación. Reintentá.";
                Notify();
                return false;
            }
        }
        networkOperation?.Cancel();
        LanStatus = "Cancelando solicitud…";
        Notify();
        return true;
    }

    public void CancelNetwork()
    {
        connectionTimer.Stop();
        networkOperation?.Cancel();
        networkOperation = null;
    }

    public void ApplyArguments(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (i + 1 >= args.Length) throw new ArgumentException($"Falta un valor para {args[i]}.");
            var value = args[++i].ToLowerInvariant();
            switch (args[i - 1])
            {
                case "--preview": ApplyScenario(value); break;
                case "--overlay" when Enum.TryParse<OverlayMode>(value, true, out var overlay): Overlay = overlay; break;
                default: throw new ArgumentException($"Opción de vista visual desconocida: {args[i - 1]} {value}");
            }
        }
    }

    private void ApplyScenario(string scenario)
    {
        switch (scenario)
        {
            case "home": case "home-available": break;
            case "home-connecting": Home = HomeState.Connecting; break;
            case "home-unavailable": Home = HomeState.Unavailable; break;
            case "home-error": Home = HomeState.Error; break;
            case "home-empty": linked = false; Home = HomeState.Empty; break;
            case "pair": case "pair-discovery": Screen = PreviewScreen.Pair; break;
            case "pair-manual": Screen = PreviewScreen.Pair; Pair = PairState.Manual; break;
            case "pair-waiting": Screen = PreviewScreen.Pair; Pair = PairState.Waiting; break;
            case "pair-error": Screen = PreviewScreen.Pair; Pair = PairState.Error; break;
            case "pair-linked": Screen = PreviewScreen.Pair; Pair = PairState.Linked; break;
            case "pair-empty": Screen = PreviewScreen.Pair; Pair = PairState.Empty; break;
            case "settings": Screen = PreviewScreen.Settings; break;
            case "device-settings": Screen = PreviewScreen.DeviceSettings; break;
            case "settings-revoke": Screen = PreviewScreen.DeviceSettings; showRevoke = true; break;
            case "session": case "session-wide": Screen = PreviewScreen.Session; break;
            case "session-vertical": Screen = PreviewScreen.Session; InitialSessionLayout = Layout = SessionLayout.Vertical; break;
            case "session-reconnecting": Screen = PreviewScreen.Session; Session = SessionState.Reconnecting; break;
            case "session-error": Screen = PreviewScreen.Session; Session = SessionState.Error; break;
            default: throw new ArgumentException($"Escenario visual desconocido: {scenario}");
        }
    }

    public void SetViewport(int width, int height, SessionLayout layout)
    {
        var viewport = $"{width}×{height}";
        if (Viewport == viewport && Layout == layout) return;
        Viewport = viewport;
        Layout = layout;
        Notify();
    }

    private void NavigateTo(PreviewScreen screen)
    {
        if (screen == PreviewScreen.DeviceSettings && !CanConfigureDevice) return;
        if (IsLive && screen == PreviewScreen.Pair && !CanBrowseDevices) return;
        if (IsLive && Screen == PreviewScreen.Pair && Pair == PairState.Waiting && networkOperation is not null)
        {
            TryCancelPairing();
            return;
        }
        timer.Stop();
        pendingTransition = null;
        CancelNetwork();
        if (IsLive && screen == PreviewScreen.Session) return;
        if (screen == PreviewScreen.Home)
        {
            Home = linked ? HomeState.Available : credential is not null ? HomeState.Unavailable : HomeState.Empty;
            if (IsLive && linked) connectionTimer.Start();
            else if (IsLive && CancellationPending)
            {
                LinkStatus = "Cancelación pendiente. Se reintentará al recuperar la red.";
                connectionTimer.Start();
            }
            else if (IsLive && credential is not null && Home == HomeState.Unavailable) LinkStatus = "Conexión pendiente. Seleccioná Conectar para reintentar.";
        }
        if (screen == PreviewScreen.Pair) Pair = PairState.Discovery;
        if (screen == PreviewScreen.DeviceSettings)
        {
            DeviceNameInput = DeviceName;
            ShowRevoke = false;
        }
        if (screen == PreviewScreen.Session) Session = SessionState.Active;
        var changed = Screen != screen;
        Screen = screen;
        Notify();
        if (changed) ScreenChanged?.Invoke(this, EventArgs.Empty);
        if (IsLive && screen == PreviewScreen.Pair) _ = RunLanActionAsync("Discovery");
    }

    private void BeginConnection()
    {
        if (IsLive && credential is not null)
        {
            if (CanConnect) _ = RunLinkActionAsync(false, openVideo: true);
            return;
        }
        if (!linked) { NavigateTo(PreviewScreen.Pair); return; }
        Home = HomeState.Connecting;
        Notify();
        Schedule(() => { InitialSessionLayout = SessionLayout.Wide; NavigateTo(PreviewScreen.Session); }, 1500);
    }

    private void ChangePair(string action)
    {
        timer.Stop();
        pendingTransition = null;
        if (IsLive) { _ = RunLanActionAsync(action); return; }
        switch (action)
        {
            case "Cancel": NavigateTo(PreviewScreen.Home); return;
            case "Finish": linked = true; NavigateTo(PreviewScreen.Home); return;
            case "Search":
                if (!IPAddress.TryParse(Address, out _)) { Pair = PairState.Error; break; }
                goto case "Request";
            case "Request":
                Pair = PairState.Waiting;
                Schedule(() => { Pair = PairState.Linked; Notify(); }, 3000);
                break;
            case "Manual": Pair = PairState.Manual; break;
            default: Pair = PairState.Discovery; break;
        }
        Notify();
    }

    private async Task RunLanActionAsync(string action)
    {
        if (Pair == PairState.Waiting && networkOperation is not null)
        {
            if (action == "Cancel") NavigateTo(PreviewScreen.Home);
            return;
        }
        CancelNetwork();
        if (action == "Cancel")
        {
            if (TryCancelPairing(includeUncertain: true)) NavigateTo(PreviewScreen.Home);
            return;
        }
        if (action == "Finish") { NavigateTo(PreviewScreen.Home); return; }
        if (action == "ConnectLinked")
        {
            if (!CanUseLinkedHost) return;
            var target = confirmedAddress;
            NavigateTo(PreviewScreen.Home);
            await RunLinkActionAsync(false, manualTarget: target, openVideo: true);
            return;
        }
        if (action == "Authorize" && CanAuthorize)
        {
            PairEnrollment? enrollment;
            try { enrollment = PairEnrollmentStore.Load(); }
            catch (Exception error) when (IsControlError(error))
            {
                LanStatus = "No se pudo verificar la inscripción de instalación. Revisá la configuración del vínculo.";
                Notify();
                return;
            }
            if (enrollment is not null)
            {
                await RunPairAsync(enrollment);
                return;
            }
            PairFingerprint = "";
            PairCode = "";
            Pair = PairState.Authorization;
            LanStatus = "Ingresá la huella y el código de autorización que muestra Omarchy localmente.";
            Notify();
            return;
        }
        if (action == "Pair") { await RunPairAsync(); return; }
        if (action == "Manual")
        {
            confirmedAddress = null;
            Pair = PairState.Manual;
            LanStatus = "";
            Notify();
            return;
        }
        if (action == "Request" && SelectedHost is null) return;
        var operation = new CancellationTokenSource();
        networkOperation = operation;
        Pair = action == "Search" ? PairState.Manual : PairState.Discovery;
        LanStatus = action == "Discovery" ? "Buscando equipos en LAN…" : "Comprobando disponibilidad…";
        if (action == "Discovery") { Hosts = []; SelectedHost = null; confirmedAddress = null; }
        Notify();
        try
        {
            if (action == "Discovery")
            {
                var hosts = await LanDiscovery.DiscoverAsync(operation.Token);
                if (networkOperation != operation) return;
                Hosts = hosts;
                SelectedHost = hosts.FirstOrDefault();
                LanStatus = hosts.Count == 0 ? "No se encontraron equipos. Reintentá o ingresá una IP." :
                    "Equipos detectados. Identidad pendiente de verificar.";
            }
            else
            {
                var host = await LanDiscovery.ProbeAsync(action == "Search" ? Address : SelectedHost!.Address.ToString(), operation.Token);
                if (networkOperation != operation) return;
                if (action == "Search") Hosts = [host];
                else if (SelectedHost is { } selection) Hosts = Hosts.Select(item => item == selection ? host : item).ToArray();
                SelectedHost = host;
                Pair = PairState.Discovery;
                confirmedAddress = host.Address.ToString();
                LanStatus = "Host disponible. Identidad pendiente de verificar.";
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or SocketException or OperationCanceledException or System.Net.NetworkInformation.NetworkInformationException)
        {
            if (networkOperation != operation) return;
            LanStatus = error is InvalidDataException ? error.Message :
                "No se pudo comprobar disponibilidad. Verificá la IP y la red local.";
        }
        finally
        {
            if (networkOperation == operation)
            {
                networkOperation = null;
                Notify();
            }
            operation.Dispose();
        }
    }

    private async Task RunPairAsync(PairEnrollment? enrollment = null)
    {
        if (credential is not null || confirmedAddress is null) return;
        var operation = new CancellationTokenSource();
        networkOperation = operation;
        var saved = false;
        LinkCredential? candidate = null;
        approvalPairAttempt = enrollment is not null;
        if (approvalPairAttempt) Pair = PairState.Waiting;
        LanStatus = "Estableciendo canal seguro…";
        Notify();
        try
        {
            var code = enrollment is null ? SecureControl.NormalizePairCode(PairCode) : null;
            candidate = SecureControl.CreateCredential(confirmedAddress, enrollment?.HostFingerprint ?? PairFingerprint);
            // Persist before sending so that loss of the success response can be resolved by authentication.
            LinkCredentialStore.Save(candidate);
            credential = candidate;
            LoadDevicePreferences();
            manualAddress = candidate.Address;
            saved = true;
            if (enrollment is null)
                await SecureControl.PairAsync(candidate, code!, operation.Token);
            else
            {
                await SecureControl.RequestApprovalAsync(candidate, enrollment, operation.Token);
                if (networkOperation == operation)
                {
                    LanStatus = "Solicitud enviada. Autorizá el vínculo en Omarchy.";
                    Notify();
                }
                await SecureControl.WaitForApprovalAsync(candidate, operation.Token);
                operation.Token.ThrowIfCancellationRequested();
            }
            if (networkOperation != operation) return;
            linked = true;
            approvalPairAttempt = false;
            Pair = PairState.Linked;
            LanStatus = "Omarchy verificado y autorizado.";
            LinkStatus = "Vínculo verificado por TLS 1.3.";
        }
        catch (Exception error) when (IsControlError(error))
        {
            var discard = saved && error is SecureControlException or AuthenticationException;
            if (credential is { CancellationPending: true } cancelled)
            {
                discard = false;
                try
                {
                    await SecureControl.ReconcileCancellationAsync(cancelled, CancellationToken.None);
                    discard = true;
                }
                catch (Exception cleanup) when (IsControlError(cleanup)) { }
            }
            else if (enrollment is not null && saved && candidate is not null && !discard)
            {
                // Preserve an uncertain final approval unless a pinned response
                // definitively confirms that the candidate was never committed.
                try
                {
                    await SecureControl.CancelApprovalAsync(candidate, CancellationToken.None);
                    discard = true;
                }
                catch (Exception cleanup) when (IsControlError(cleanup)) { }
            }
            if (discard)
            {
                try { LinkCredentialStore.Delete(); credential = null; LoadDevicePreferences(); }
                catch (Exception cleanup) when (IsControlError(cleanup)) { LinkStatus = "No se pudo retirar la credencial local."; }
            }
            if (networkOperation != operation) return;
            if (enrollment is not null) Pair = PairState.Discovery;
            LanStatus = ControlErrorMessage(error);
            if (credential is not null)
            {
                LinkStatus = CancellationPending ? "Cancelación pendiente. Se reintentará al recuperar la red." :
                    "Resultado incierto. Comprobá el vínculo guardado desde el inicio.";
                LanStatus = LinkStatus;
            }
            if (enrollment is not null && operation.IsCancellationRequested)
                NavigateTo(PreviewScreen.Home);
        }
        finally { PairCode = ""; FinishOperation(operation); }
    }

    private async Task RunLinkActionAsync(bool revoke, bool monitor = false, string? manualTarget = null, bool openVideo = false)
    {
        if (credential is null || networkOperation is not null) return;
        if (CancellationPending)
        {
            await RunPairCancellationAsync(manualTarget);
            return;
        }
        var operation = new CancellationTokenSource();
        networkOperation = operation;
        connectionTimer.Stop();
        if (!monitor)
        {
            linked = false;
            if (!revoke) Home = HomeState.Connecting;
            LinkStatus = revoke ? "Revocando vínculo…" : "Verificando identidad y autorización en LAN…";
        }
        Notify();
        try
        {
            LinkCredential connected;
            if (manualTarget is null)
                connected = await SecureControl.ReconnectAsync(credential, operation.Token);
            else
            {
                connected = credential with { Address = LanDiscovery.ParseLanAddress(manualTarget.Trim()).ToString() };
                await SecureControl.AuthenticateAsync(connected, operation.Token);
            }
            if (networkOperation != operation) return;
            if (connected != credential)
            {
                LinkCredentialStore.Save(connected);
                credential = connected;
                address = connected.Address;
            }
            manualAddress = connected.Address;
            if (revoke) await SecureControl.RevokeAsync(connected, operation.Token);
            if (networkOperation != operation) return;
            if (revoke) { ForgetLink(); LinkStatus = "Vínculo revocado."; NavigateTo(PreviewScreen.Home); }
            else { linked = true; approvalPairAttempt = false; Home = HomeState.Available; LinkStatus = "Control autorizado por TLS 1.3."; connectionTimer.Start(); }
        }
        catch (SecureControlException error) when (error.Unauthorized)
        {
            if (networkOperation != operation) return;
            linked = false;
            try { ForgetLink(); LinkStatus = "Vínculo revocado o no autorizado. Vinculá nuevamente."; NavigateTo(PreviewScreen.Home); }
            catch (Exception cleanup) when (IsControlError(cleanup)) { Home = HomeState.Error; LinkStatus = "No se pudo retirar la credencial local."; }
        }
        catch (Exception error) when (IsControlError(error))
        {
            if (networkOperation != operation) return;
            linked = false;
            Home = error is SocketException or OperationCanceledException or LanUnavailableException ? HomeState.Unavailable : HomeState.Error;
            LinkStatus = ControlErrorMessage(error);
        }
        finally { FinishOperation(operation); }
        if (openVideo && linked && Screen == PreviewScreen.Home && CanOpenVideo)
            StartVideo(videoFps);
    }

    private async Task RunPairCancellationAsync(string? manualTarget)
    {
        if (credential is not { CancellationPending: true } cancelled || networkOperation is not null) return;
        var operation = new CancellationTokenSource();
        networkOperation = operation;
        connectionTimer.Stop();
        linked = false;
        Home = HomeState.Connecting;
        LinkStatus = "Cancelando vínculo pendiente…";
        Notify();
        try
        {
            if (manualTarget is not null)
                cancelled = cancelled with { Address = LanDiscovery.ParseLanAddress(manualTarget.Trim()).ToString() };
            await SecureControl.ReconcileCancellationAsync(cancelled, operation.Token);
            if (networkOperation != operation) return;
            ForgetLink();
            LinkStatus = "Vínculo cancelado.";
            NavigateTo(PreviewScreen.Home);
        }
        catch (Exception error) when (IsControlError(error))
        {
            if (networkOperation != operation) return;
            Home = HomeState.Unavailable;
            LinkStatus = "Cancelación pendiente. Se reintentará al recuperar la red.";
            connectionTimer.Start();
        }
        finally { FinishOperation(operation); }
    }

    private void ForgetLink()
    {
        StopVideo();
        LinkCredentialStore.Delete();
        try { FileClipboardConsent.Clear(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        if (credential is { } old && preferences.Devices.TryGetValue(old.HostFingerprint, out var device) && device.ClipboardSync)
        {
            preferences.Devices[old.HostFingerprint] = device with { ClipboardSync = false };
            SavePreferences();
        }
        credential = null;
        LoadDevicePreferences();
        manualAddress = "";
        linked = false;
        ShowRevoke = false;
    }

    private void FinishOperation(CancellationTokenSource operation)
    {
        if (networkOperation == operation) { networkOperation = null; Notify(); }
        operation.Dispose();
    }

    private static bool IsControlError(Exception error) => error is IOException or InvalidDataException or SocketException or AuthenticationException or CryptographicException or OperationCanceledException or UnauthorizedAccessException or System.Net.NetworkInformation.NetworkInformationException;

    private static string ControlErrorMessage(Exception error) => error switch
    {
        SecureControlException or InvalidDataException => error.Message,
        AuthenticationException => "Identidad TLS incompatible. Verificá la huella local de Omarchy.",
        OperationCanceledException => "Tiempo de espera agotado. Reintentá en LAN.",
        SocketException or LanUnavailableException => "Host sin respuesta en LAN. Verificá la red y reintentá.",
        _ => "No se completó la operación segura. Verificá la red y el host."
    };

    private void Schedule(Action transition, int milliseconds)
    {
        timer.Stop();
        pendingTransition = transition;
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.Start();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private sealed class PreviewCommand(Action<object?> execute) : ICommand
    {
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute(parameter);
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }
}
