using System.Security.Authentication;
using System.Security.Cryptography;
using PoLink.Windows.Network;

internal static class ApprovalRegression
{
    public static async Task CheckAsync(string address)
    {
        var enrollment = PairEnrollmentStore.Load() ?? throw new InvalidOperationException("Missing secure test enrollment.");
        var candidate = SecureControl.CreateCredential(address, enrollment.HostFingerprint);
        var wrongEnrollment = enrollment with { EnrollmentToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
        await ExpectDenied(() => SecureControl.RequestApprovalAsync(candidate, wrongEnrollment, CancellationToken.None), "pairing_denied");
        Console.WriteLine("PASS unknown enrollment token rejected");
        var wrongPin = candidate with { HostFingerprint = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
        try
        {
            await SecureControl.RequestApprovalAsync(wrongPin, enrollment with { HostFingerprint = wrongPin.HostFingerprint }, CancellationToken.None);
            throw new InvalidOperationException("Wrong pin accepted.");
        }
        catch (AuthenticationException) { Console.WriteLine("PASS wrong TLS identity rejected before sending enrollment"); }
        await ExpectDenied(() => SecureControl.AuthenticateAsync(candidate with { ClientToken = enrollment.EnrollmentToken }, CancellationToken.None), "unauthorized");
        Console.WriteLine("PASS enrollment alone grants no access");
        await ExpectDenied(() => SecureControl.RequestApprovalAsync(candidate with { ClientToken = enrollment.EnrollmentToken }, enrollment, CancellationToken.None), "pairing_denied");
        Console.WriteLine("PASS enrollment cannot be reused as the session token");
        await ExpectDenied(() => SecureControl.WaitForApprovalAsync(candidate, CancellationToken.None), "pairing_denied");
        Console.WriteLine("PASS polling without a request cannot create a link");
    }

    public static async Task CheckPendingAsync()
    {
        // Read the saved pending token while the real UI is waiting; never modify it.
        var pending = LinkCredentialStore.Load() ?? throw new InvalidOperationException("Missing pending token.");
        var enrollment = PairEnrollmentStore.Load() ?? throw new InvalidOperationException("Missing enrollment.");
        await ExpectDenied(() => SecureControl.AuthenticateAsync(pending, CancellationToken.None), "unauthorized");
        var other = SecureControl.CreateCredential(pending.Address, pending.HostFingerprint);
        await ExpectDenied(() => SecureControl.RequestApprovalAsync(other, enrollment, CancellationToken.None), "pair_busy");
        await ExpectDenied(() => SecureControl.WaitForApprovalAsync(other, CancellationToken.None), "pairing_denied");
        await SecureControl.CancelApprovalAsync(other, CancellationToken.None);
        // An unknown cancellation cannot remove the exact pending request.
        await SecureControl.RequestApprovalAsync(pending, enrollment, CancellationToken.None);
        Console.WriteLine("PASS pending request cannot authenticate; competing token cannot replace, poll or cancel it");
    }

    private static async Task ExpectDenied(Func<Task> operation, string code)
    {
        try { await operation(); }
        catch (SecureControlException error) when (error.Code == code) { return; }
        throw new InvalidOperationException("Unauthorized enrollment operation succeeded.");
    }
}
