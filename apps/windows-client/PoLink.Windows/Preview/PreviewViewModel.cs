using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using PoLink.Windows.Network;
using System.Net;
using System.Windows.Input;
using System.Windows.Threading;

namespace PoLink.Windows.Preview;

public enum PreviewScreen { Home, Pair, Settings, Session }
public enum HomeState { Available, Connecting, Unavailable, Error, Empty }
public enum PairState { Discovery, Manual, Waiting, Error, Linked, Empty }
public enum SessionState { Active, Reconnecting, Error }
public enum OverlayMode { Hidden, Basic, Detailed }
public enum SessionLayout { Wide, Vertical }

/// <summary>In-memory visual scenarios. This type has no host, protocol or persistence dependency.</summary>
public sealed class PreviewViewModel : INotifyPropertyChanged
{
    private readonly DispatcherTimer timer = new();
    private Action? pendingTransition;
    private bool linked = true;
    private CancellationTokenSource? networkOperation;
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
    public string LanLabel => IsPreview ? "Solo red local (LAN) · Demo" : "Solo red local (LAN)";
    private bool autoConnect = true;
    private string address = "192.168.1.42";
    private bool showRevoke;

    public PreviewScreen Screen { get; private set; } = PreviewScreen.Home;
    public HomeState Home { get; private set; } = HomeState.Available;
    public PairState Pair { get; private set; } = PairState.Discovery;
    public SessionState Session { get; private set; } = SessionState.Active;
    public OverlayMode Overlay { get; private set; } = OverlayMode.Basic;
    public SessionLayout Layout { get; private set; } = SessionLayout.Wide;
    public SessionLayout InitialSessionLayout { get; private set; } = SessionLayout.Wide;

    public string DeviceName => "Omarchy";
    public string Fingerprint => "4F:9A:2C:8E";
    public string FullFingerprint => "4F:9A:2C:8E:11:B7";
    public string NetworkDescription => $"Ethernet · {Address}";
    public string IdentityDescription => $"{Address} · Huella {Fingerprint}";
    public string LinkDescription => linked ? $"Huella {Fingerprint} · Vinculado" : "Sin dispositivo vinculado";
    public string ErrorDescription => $"Tiempo de espera agotado al iniciar sesión ({Address}).";
    public string SessionErrorDescription => $"Se perdió la conexión simulada con Omarchy ({Address}). No se envían entradas hasta reconectar.";
    public bool IsLinked => linked;
    public bool OverlayHidden => Overlay == OverlayMode.Hidden;
    public bool OverlayBasic => Overlay == OverlayMode.Basic;
    public bool OverlayDetailed => Overlay == OverlayMode.Detailed;
    public bool AutoConnect { get => autoConnect; set { autoConnect = value; Notify(); } }
    public string Address { get => address; set { address = value; Notify(); } }
    public bool ShowRevoke { get => showRevoke; private set { showRevoke = value; Notify(); } }
    public string Viewport { get; private set; } = "3440×1440";
    public string ModeDescription => $"{Viewport} · {(Layout == SessionLayout.Vertical ? "Vertical" : "Virtual")} · Demo";
    public string OverlayModeDescription => $"{Viewport} · 60 Hz";
    public string TitleText => Screen switch
    {
        PreviewScreen.Pair => "po-link · Vincular dispositivo",
        PreviewScreen.Settings => "po-link · Configuración",
        PreviewScreen.Session => "po-link · Omarchy",
        _ => "po-link"
    };

    public ICommand Navigate { get; }
    public ICommand Connect { get; }
    public ICommand CancelConnection { get; }
    public ICommand PairAction { get; }
    public ICommand ChangeOverlay { get; }
    public ICommand Revoke { get; }
    public ICommand RetrySession { get; }
    public ICommand Disconnect { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? ScreenChanged;

    public PreviewViewModel()
    {
        timer.Tick += (_, _) => { timer.Stop(); var transition = pendingTransition; pendingTransition = null; transition?.Invoke(); };
        Navigate = new PreviewCommand(parameter => NavigateTo((PreviewScreen)Enum.Parse(typeof(PreviewScreen), parameter?.ToString() ?? "Home", true)));
        Connect = new PreviewCommand(_ => BeginConnection());
        CancelConnection = new PreviewCommand(_ => NavigateTo(PreviewScreen.Home));
        PairAction = new PreviewCommand(parameter => ChangePair(parameter?.ToString() ?? "Discovery"));
        ChangeOverlay = new PreviewCommand(parameter => { Overlay = Enum.Parse<OverlayMode>(parameter?.ToString() ?? "Basic", true); Notify(); });
        Revoke = new PreviewCommand(parameter =>
        {
            if (parameter?.ToString() == "Confirm") { linked = false; ShowRevoke = false; NavigateTo(PreviewScreen.Home); }
            else ShowRevoke = parameter?.ToString() == "Ask";
        });
        RetrySession = new PreviewCommand(_ => { Session = SessionState.Reconnecting; Notify(); Schedule(() => { Session = SessionState.Active; Notify(); }, 1800); });
        Disconnect = new PreviewCommand(_ => NavigateTo(PreviewScreen.Home));
    }

    public void EnableLive()
    {
        IsPreview = false;
        linked = false;
        address = "";
        Home = HomeState.Empty;
    }

    public void CancelNetwork()
    {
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
            case "settings-revoke": Screen = PreviewScreen.Settings; showRevoke = true; break;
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
        timer.Stop();
        pendingTransition = null;
        CancelNetwork();
        if (IsLive && screen is PreviewScreen.Settings or PreviewScreen.Session) return;
        if (screen == PreviewScreen.Home) Home = linked ? HomeState.Available : HomeState.Empty;
        if (screen == PreviewScreen.Pair) Pair = PairState.Discovery;
        if (screen == PreviewScreen.Settings) ShowRevoke = false;
        if (screen == PreviewScreen.Session) Session = SessionState.Active;
        var changed = Screen != screen;
        Screen = screen;
        Notify();
        if (changed) ScreenChanged?.Invoke(this, EventArgs.Empty);
        if (IsLive && screen == PreviewScreen.Pair) _ = RunLanActionAsync("Discovery");
    }

    private void BeginConnection()
    {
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
        CancelNetwork();
        if (action == "Cancel") { NavigateTo(PreviewScreen.Home); return; }
        if (action == "Manual")
        {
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
        if (action == "Discovery") { Hosts = []; SelectedHost = null; }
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
                Hosts = [host];
                SelectedHost = host;
                Pair = PairState.Discovery;
                LanStatus = "Host disponible. Identidad pendiente de verificar. Vinculación aún no disponible.";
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
