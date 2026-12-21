using System.Diagnostics;
using System.IO;

namespace PoLink.Windows.Network;

internal sealed class VideoLauncher
{
    private readonly string directory;
    private readonly object cleanupLock = new();
    public Process Process { get; }

    private VideoLauncher(Process process, string directory)
    {
        Process = process;
        this.directory = directory;
    }

    public static VideoLauncher Start(LinkCredential credential, int fps, Action<VideoLauncher> onExit, string overlay = "hidden")
    {
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        VideoProcessJob.Ensure();
        var renderer = EnginePath("PO_LINK_VIDEO_CLIENT");
        var bridge = EnginePath("PO_LINK_VIDEO_BRIDGE");
        var address = LanDiscovery.ParseLanAddress(credential.Address).ToString();
        var name = "po-link-video-" + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(Path.GetTempPath(), name);
        var statsDirectory = Environment.GetEnvironmentVariable("PO_LINK_VIDEO_STATS_DIR");
        if (statsDirectory is not null && (!Path.IsPathFullyQualified(statsDirectory) || !Directory.Exists(statsDirectory)))
            throw new IOException("Directorio de estadísticas sin configurar.");
        var stats = statsDirectory is null ? Path.Combine(directory, "stats.json") : Path.Combine(statsDirectory, name + ".json");
        Process? process = null;
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "config.toml"),
                $"[overrides.\"{address}\"]\nsharp_colour = true\ngpu_decode = true\nshare_clipboard = false\nscale = 1.25\n");
            var start = new ProcessStartInfo(renderer) { UseShellExecute = false };
            start.Environment["PO_LINK_SESSION_MODE"] = "interactive";
            start.Environment["PO_LINK_OVERLAY"] = overlay;
            foreach (var argument in new[] { address, "--headless", "--no-clipboard", "--sharp-colour", "--super-l", "chord", "--grab-follows", "focus", "--local-chords", "alt+tab,alt+shift+tab,alt+space,win+shift+s", "--config-dir", directory,
                "--ssh", bridge, "--max-fps", fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--stats-out", stats })
                start.ArgumentList.Add(argument);
            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            var session = new VideoLauncher(process, directory);
            process.Exited += (_, _) =>
            {
                session.Cleanup();
                onExit(session);
            };
            if (!process.Start()) throw new IOException("No se pudo iniciar el motor de video.");
            return session;
        }
        catch
        {
            process?.Dispose();
            DeleteDirectory(directory);
            throw;
        }
    }

    public void Cleanup()
    {
        lock (cleanupLock) DeleteDirectory(directory);
    }

    public static void CleanupAbandonedDirectories()
    {
        const string prefix = "po-link-video-";
        foreach (var path in Directory.EnumerateDirectories(Path.GetTempPath(), prefix + "*"))
        {
            var name = Path.GetFileName(path);
            if (Guid.TryParseExact(name[prefix.Length..], "N", out _) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                DeleteDirectory(path);
        }
    }

    private static void DeleteDirectory(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("No se pudo eliminar el directorio temporal de video: {0}", error.GetType().Name);
        }
    }

    private static string EnginePath(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (path is null || !Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new IOException("Motor de video sin configurar.");
        return path;
    }
}
