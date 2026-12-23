using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using PoLink.Windows.Network;
using PoLink.Windows.Preview;

// This test drives the real WPF view model on the STA dispatcher against the
// explicitly started Rust TLS fault fixture. No actual renderer is configured.
internal static class CancellationRegression
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task UntilAsync(Func<bool> condition, string message, int seconds = 30)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        while (!condition())
        {
            try { await Task.Delay(50, timeout.Token); }
            catch (OperationCanceledException) { throw new InvalidOperationException(message); }
        }
    }

    public static async Task PrepareAsync(string address, bool cancel, bool cancelAfterReplyFailure = false)
    {
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        Check(LinkCredentialStore.Load() is null, "Expected empty link store.");
        // AutoConnect is explicitly enabled for the cancelled case; an ordinary
        // lost response may reconnect but need not start a renderer in this test.
        ClientPreferencesStore.Save(new ClientPreferences(cancel, "basic"));
        var vm = new PreviewViewModel();
        vm.EnableLive();
        vm.Navigate.Execute("Pair");
        await UntilAsync(() => vm.CanProbe, "Discovery did not settle.");
        vm.PairAction.Execute("Manual");
        vm.Address = address;
        vm.PairAction.Execute("Search");
        await UntilAsync(() => vm.CanAuthorize, "Manual host probe failed.");
        vm.PairAction.Execute("Authorize");
        await UntilAsync(() => LinkCredentialStore.Load() is not null, "Candidate not saved.");
        var candidate = LinkCredentialStore.Load()!;
        // The fixture holds the successful pair_poll response while its real
        // Linux identity store already contains the token digest. An independent
        // pinned authentication detects that exact boundary, not a sleep guess.
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
        {
            while (true)
            {
                try { await SecureControl.AuthenticateAsync(candidate, timeout.Token); break; }
                catch (SecureControlException error) when (error.Unauthorized)
                { await Task.Delay(50, timeout.Token); }
            }
        }
        Check(vm.Pair == PairState.Waiting && !vm.IsLinked, "Final poll response was not held.");
        Console.WriteLine("PASS Linux committed while Windows awaited the final poll");
        if (cancel && !cancelAfterReplyFailure) vm.PairAction.Execute("Cancel");
        await UntilAsync(() => vm.CanProbe, "Pair operation did not settle.");
        if (cancelAfterReplyFailure)
        {
            Check(vm.Pair == PairState.Discovery && !vm.IsLinked, "Expected uncertain result before explicit cancellation.");
            vm.PairAction.Execute("Cancel");
        }
        vm.CancelNetwork();
        Check(LinkCredentialStore.Load() is not null, "Uncertain candidate was discarded prematurely.");

        // Recreate the live view model from DPAPI, with the exact same saved
        // token. While failure is active the fixture still permits ordinary auth.
        var restarted = new PreviewViewModel();
        restarted.EnableLive();
        restarted.StartLiveConnection();
        await UntilAsync(() => restarted.CanProbe, "Restart did not settle.");
        if (cancel)
        {
            if (restarted.IsLinked)
                throw new InvalidOperationException("REPRO P1: cancelled candidate authenticated on restart with AutoConnect enabled.");
            Check(!restarted.CanOpenVideo && !restarted.CanStartPair && !restarted.CanBrowseDevices && restarted.ConnectLabel == "Reintentar cancelación", "Pending cancellation was not retained and isolated.");
            Check(restarted.VideoStatus.Length == 0, "Automatic video was attempted.");
            var pending = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Missing cleanup candidate.");
            await ExpectBlocked(() => SecureControl.AuthenticateAsync(pending, CancellationToken.None));
            await ExpectBlocked(() => SecureControl.WaitForApprovalAsync(pending, CancellationToken.None));
            await ExpectBlocked(() => SecureControl.OpenVideoAsync(pending, 30, CancellationToken.None));
            await ExpectBlocked(() => SecureControl.OpenInteractiveAsync(pending, 60, CancellationToken.None));
            Console.WriteLine("PASS cancelled candidate survives restart only for cleanup; ordinary auth/video/interactive blocked");
        }
        else
        {
            Check(restarted.IsLinked && restarted.Home == HomeState.Available, "Non-cancelled lost reply did not recover.");
            Console.WriteLine("PASS lost successful response without explicit cancellation recovered");
            await SecureControl.RevokeAsync(candidate, CancellationToken.None);
            LinkCredentialStore.Delete();
        }
        restarted.CancelNetwork();
    }

    public static async Task CheckOfflineAsync()
    {
        // This phase is a new OS process, not just a recreated view model. It
        // starts while the fixture still drops the cancellation/revocation.
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        var pending = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Expected durable cancellation.");
        Check(pending.CancellationPending, "Cancellation intent did not survive process exit.");
        var vm = new PreviewViewModel();
        vm.EnableLive();
        Check(vm.AutoConnect, "AutoConnect must be enabled.");
        vm.StartLiveConnection();
        await UntilAsync(() => vm.CanProbe, "Offline cleanup did not settle.");
        Check(!vm.IsLinked && !vm.CanOpenVideo && !vm.CanStartPair && !vm.CanBrowseDevices && vm.VideoStatus.Length == 0,
            "Fresh process exposed cancelled credential while cleanup was unavailable.");
        Check(LinkCredentialStore.Load() == pending, "Unconfirmed cleanup lost cancellation intent.");
        vm.CancelNetwork();
        Console.WriteLine("PASS new Windows process with AutoConnect still cannot use the durable cancelled token");
    }

    public static async Task RecoverAsync()
    {
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        var pending = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Expected pending cancellation.");
        // Construct an unmarked copy solely to check the remote token after cleanup.
        var probe = new LinkCredential(pending.Address, pending.HostFingerprint, pending.ClientToken);
        var vm = new PreviewViewModel();
        vm.EnableLive();
        Check(vm.AutoConnect, "AutoConnect must be enabled for the regression.");
        vm.StartLiveConnection();
        await UntilAsync(() => vm.CanProbe && LinkCredentialStore.Load() is null, "Cancellation did not reconcile after restoring network.");
        Check(vm.Home == HomeState.Empty && !vm.IsLinked && !vm.CanOpenVideo && vm.VideoStatus.Length == 0, "Recovery exposed a cancelled link or attempted video.");
        try
        {
            await SecureControl.AuthenticateAsync(probe, CancellationToken.None);
            throw new InvalidOperationException("Cancelled token remains valid in Linux.");
        }
        catch (SecureControlException error) when (error.Unauthorized) { }
        vm.CancelNetwork();
        Console.WriteLine("PASS restarted client reconciled exact token; Linux rejected revoked token and no video opened");
    }

    public static void VerifyLegacyStorage()
    {
        using var instance = LinkCredentialStore.AcquireInstanceLock();
        Check(LinkCredentialStore.Load() is null, "Expected empty link store.");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "link.v1");
        var legacy = new LinkCredential("192.168.68.59", new string('A', 64), new string('B', 64));
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(new { legacy.Address, legacy.HostFingerprint, legacy.ClientToken });
        try
        {
            File.WriteAllBytes(path, ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser));
            Check(LinkCredentialStore.Load() == legacy, "H2 credential without cancellation field did not load.");
            LinkCredentialStore.Save(legacy with { CancellationPending = true });
            Check(LinkCredentialStore.Load() == legacy with { CancellationPending = true }, "Cancelled state did not survive DPAPI round trip.");
            Console.WriteLine("PASS old H2 three-field DPAPI credential and new cancellation flag round trip");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            LinkCredentialStore.Delete();
        }
    }

    private static async Task ExpectBlocked(Func<Task> operation)
    {
        try { await operation(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Cancelled token unexpectedly passed the client guard.");
    }
}
