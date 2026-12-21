using System.ComponentModel;
using System.IO;
using PoLink.Windows.Network;

internal static class VideoReviewRegression
{
    public static async Task RunAsync()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "T7.WindowsChecks.exe");
        var credential = new LinkCredential("192.168.68.59", new string('0', 64), new string('0', 64));
        var before = SessionDirectories();
        Environment.SetEnvironmentVariable("PO_LINK_VIDEO_CLIENT", executable);
        Environment.SetEnvironmentVariable("PO_LINK_VIDEO_BRIDGE", executable);
        Environment.SetEnvironmentVariable("PO_LINK_VIDEO_STATS_DIR", null);
        foreach (var exit in new[] { "0", "7", "kill" })
        {
            Environment.SetEnvironmentVariable("PO_LINK_TEST_VIDEO_CHILD", exit);
            var completion = new TaskCompletionSource<VideoLauncher>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = VideoLauncher.Start(credential, 60, completed => completion.SetResult(completed));
            using var process = session.Process;
            if (exit == "kill") process.Kill(entireProcessTree: true);
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
            if (exit != "kill" && process.ExitCode != int.Parse(exit))
                throw new InvalidOperationException("Unexpected child exit code.");
            AssertClean(before);
            Console.WriteLine($"PASS directory cleanup on renderer exit ({exit})");
        }
        Environment.SetEnvironmentVariable("PO_LINK_TEST_VIDEO_CHILD", null);
        var invalid = Path.Combine(Path.GetTempPath(), "po-link-invalid-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            File.WriteAllText(invalid, "not an executable");
            Environment.SetEnvironmentVariable("PO_LINK_VIDEO_CLIENT", invalid);
            try
            {
                VideoLauncher.Start(credential, 30, _ => { });
                throw new InvalidOperationException("Invalid executable unexpectedly started.");
            }
            catch (Win32Exception) { }
            AssertClean(before);
            Console.WriteLine("PASS directory cleanup on renderer start failure");
        }
        finally { File.Delete(invalid); }
    }

    public static void RunChild(string[] args, string mode)
    {
        if (!args.Contains("--sharp-colour") || !args.Contains("--no-clipboard") ||
            !args.Contains("--super-l") || args[Array.IndexOf(args, "--super-l") + 1] != "chord" ||
            !args.Contains("--grab-follows") || args[Array.IndexOf(args, "--grab-follows") + 1] != "focus")
            throw new InvalidOperationException("Missing required launch flags.");
        var directory = args[Array.IndexOf(args, "--config-dir") + 1];
        if (!File.Exists(Path.Combine(directory, "config.toml")))
            throw new InvalidOperationException("Missing session config.");
        if (mode == "kill") Thread.Sleep(TimeSpan.FromSeconds(30));
        else Environment.ExitCode = int.Parse(mode);
    }

    private static HashSet<string> SessionDirectories() =>
        Directory.GetDirectories(Path.GetTempPath(), "po-link-video-*").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void AssertClean(HashSet<string> before)
    {
        if (!before.SetEquals(SessionDirectories())) throw new InvalidOperationException("Session directory leaked or unrelated directory removed.");
    }
}
