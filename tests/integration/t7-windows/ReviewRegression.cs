using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;
using PoLink.Windows.Network;
using PoLink.Windows.Preview;

internal static class ReviewRegression
{
    // Exercise the production WPF view model on an STA dispatcher, without a window.
    public static void Run(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await action(); }
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("H2 regression failed.", failure);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task WaitForConnectionAsync(PreviewViewModel vm)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!vm.CanProbe) await Task.Delay(50, timeout.Token);
    }

    // Run only against a freshly prepared, isolated host and with no saved link.
    // The local consent JSON is supplied through stdin, never through process arguments.
    public static async Task RecoverAsync(string host)
    {
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        Check(LinkCredentialStore.Load() is null, "The recovery test requires an empty credential store.");
        using var consent = JsonDocument.Parse(Console.ReadLine() ?? throw new InvalidOperationException("Missing consent."));
        var fingerprint = consent.RootElement.GetProperty("fingerprint").GetString()!;
        var code = consent.RootElement.GetProperty("pair_code").GetString()!;
        var candidate = SecureControl.CreateCredential(host, fingerprint);
        LinkCredentialStore.Save(candidate);

        // Send the pairing request but deliberately never receive or process its response.
        // A restarted client must recover using the candidate persisted before sending.
        using (var wire = new TcpClient(AddressFamily.InterNetwork))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await wire.ConnectAsync(candidate.Address, SecureControl.Port, timeout.Token);
            using var tls = new SslStream(wire.GetStream(), false, (_, certificate, _, errors) =>
                certificate is not null &&
                (errors & (SslPolicyErrors.RemoteCertificateNotAvailable | SslPolicyErrors.RemoteCertificateNameMismatch)) == 0 &&
                CryptographicOperations.FixedTimeEquals(certificate.GetCertHash(HashAlgorithmName.SHA256), Convert.FromHexString(fingerprint)));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "po-link-host", EnabledSslProtocols = SslProtocols.Tls13
            }, timeout.Token);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "pair", client_token = candidate.ClientToken, pair_code = code });
            try { await tls.WriteAsync(payload, timeout.Token); }
            finally { CryptographicOperations.ZeroMemory(payload); }
            await tls.WriteAsync(new byte[] { (byte)'\n' }, timeout.Token);
            await tls.FlushAsync(timeout.Token);
        }

        var restarted = new PreviewViewModel();
        restarted.EnableLive();
        restarted.StartLiveConnection();
        await WaitForConnectionAsync(restarted);
        Check(restarted.Home == HomeState.Available && LinkCredentialStore.Load() == candidate,
            "The persisted candidate did not recover after discarding the pairing response.");
        restarted.CancelNetwork();
        Console.WriteLine("PASS discarded pair response recovered through persisted candidate and automatic authentication");
    }

    // Requires a test link to the actual host; UDP discovery must be unavailable.
    public static async Task ManualAsync(string actual, string previous)
    {
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        var original = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Missing test link.");
        Check(original.Address == actual && previous != actual, "Use a linked isolated host and distinct stale address.");
        var stale = original with { Address = previous };
        PreviewViewModel Open(LinkCredential value)
        {
            LinkCredentialStore.Save(value);
            var vm = new PreviewViewModel();
            vm.EnableLive();
            return vm;
        }
        try
        {
            var hosts = await LanDiscovery.DiscoverAsync(CancellationToken.None);
            Check(!hosts.Any(host => host.Address.ToString() == actual), "UDP discovery must not reach the test host.");
            var vm = Open(stale);
            vm.StartLiveConnection();
            await WaitForConnectionAsync(vm);
            Check(vm.CanConnectManually && LinkCredentialStore.Load() == stale, "Expected a failed stale-address reconnect.");

            vm.ManualAddress = "8.8.8.8";
            vm.ConnectManually.Execute(null);
            await WaitForConnectionAsync(vm);
            Check(vm.Home == HomeState.Error && LinkCredentialStore.Load() == stale, "Public IP changed the saved link.");
            Console.WriteLine("PASS invalid public IP preserves the saved link");

            vm.ManualAddress = previous;
            vm.ConnectManually.Execute(null);
            vm.CancelConnection.Execute(null);
            await Task.Delay(200);
            Check(vm.Home == HomeState.Unavailable && LinkCredentialStore.Load() == stale, "Cancellation changed the saved link.");
            Console.WriteLine("PASS manual cancellation preserves the saved link");

            var wrongPin = stale with { HostFingerprint = new string('0', 64) };
            var wrong = Open(wrongPin);
            wrong.ManualAddress = actual;
            wrong.ConnectManually.Execute(null);
            await WaitForConnectionAsync(wrong);
            Check(wrong.Home == HomeState.Error && LinkCredentialStore.Load() == wrongPin, "Wrong identity changed the saved link.");
            Console.WriteLine("PASS manual wrong pin preserves the saved link");

            var unauthorized = Open(stale with { ClientToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) });
            unauthorized.ManualAddress = actual;
            unauthorized.ConnectManually.Execute(null);
            await WaitForConnectionAsync(unauthorized);
            Check(unauthorized.Home == HomeState.Empty && LinkCredentialStore.Load() is null, "Verified host rejection did not remove the unauthorized link.");
            Console.WriteLine("PASS manual unauthorized token is rejected and removed");

            vm = Open(stale);
            vm.ManualAddress = actual;
            vm.ConnectManually.Execute(null);
            await WaitForConnectionAsync(vm);
            Check(vm.Home == HomeState.Available && LinkCredentialStore.Load() == original, "Manual reconnect did not persist the authenticated address.");
            vm.CancelNetwork();
            var restarted = new PreviewViewModel();
            restarted.EnableLive();
            restarted.StartLiveConnection();
            await WaitForConnectionAsync(restarted);
            Check(restarted.Home == HomeState.Available && LinkCredentialStore.Load() == original, "Manual address did not survive restart.");
            restarted.CancelNetwork();
            Console.WriteLine("PASS manual recovery without UDP, preserved identity/token, authenticated address persisted across restart");
        }
        finally { LinkCredentialStore.Save(original); }
    }
}
