using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed class VideoLauncher
{
    private readonly string directory;
    private readonly string statsPath;
    private string lastOverlay;
    private readonly object cleanupLock = new();
    public Process Process { get; }

    private VideoLauncher(Process process, string directory, string statsPath, string overlay)
    {
        Process = process;
        this.directory = directory;
        this.statsPath = statsPath;
        lastOverlay = overlay;
    }

    public static VideoLauncher Start(LinkCredential credential, int fps, Action<VideoLauncher> onExit, string overlay = "hidden", string deviceName = "Omarchy")
    {
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        if (!DevicePreferences.IsValidName(deviceName)) throw new InvalidDataException("Nombre de dispositivo inválido.");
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
            start.Environment["PO_LINK_DEVICE_NAME"] = deviceName;
            foreach (var argument in new[] { address, "--headless", "--no-clipboard", "--sharp-colour", "--super-l", "chord", "--grab-follows", "focus", "--local-chords", "alt+tab,alt+shift+tab,alt+space,win+shift+s", "--config-dir", directory,
                "--ssh", bridge, "--max-fps", fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--stats-out", stats })
                start.ArgumentList.Add(argument);
            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            var session = new VideoLauncher(process, directory, stats, overlay);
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

    public string ReadOverlay()
    {
        lock (cleanupLock)
        {
            try
            {
                using var stream = new FileStream(statsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var document = JsonDocument.Parse(stream);
                if (document.RootElement.TryGetProperty("overlay", out var value) &&
                    value.ValueKind == JsonValueKind.String &&
                    value.GetString() is "hidden" or "basic" or "detailed")
                    lastOverlay = value.GetString()!;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
            return lastOverlay;
        }
    }

    public void Cleanup()
    {
        lock (cleanupLock)
        {
            ReadOverlay();
            DeleteDirectory(directory);
        }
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
