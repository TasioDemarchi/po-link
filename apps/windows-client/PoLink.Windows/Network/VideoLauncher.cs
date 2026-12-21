using System.Diagnostics;
using System.IO;

namespace PoLink.Windows.Network;

internal static class VideoLauncher
{
    public static Process Start(LinkCredential credential, int fps)
    {
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        var renderer = EnginePath("PO_LINK_VIDEO_CLIENT");
        var bridge = EnginePath("PO_LINK_VIDEO_BRIDGE");
        var address = LanDiscovery.ParseLanAddress(credential.Address).ToString();
        var directory = Path.Combine(Path.GetTempPath(), "po-link-video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "config.toml"),
            $"[overrides.\"{address}\"]\nsharp_colour = true\ngpu_decode = true\nshare_clipboard = false\n");
        var start = new ProcessStartInfo(renderer) { UseShellExecute = false };
        start.Environment["PO_LINK_SESSION_MODE"] = "interactive";
        foreach (var argument in new[] { address, "--headless", "--no-clipboard", "--grab-follows", "focus", "--local-chords", "alt+tab,alt+shift+tab,win+shift+s", "--config-dir", directory,
            "--ssh", bridge, "--max-fps", fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--stats-out", Path.Combine(directory, "stats.json") })
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException("No se pudo iniciar el motor de video.");
    }

    private static string EnginePath(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (path is null || !Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new IOException("Motor de video sin configurar.");
        return path;
    }
}
