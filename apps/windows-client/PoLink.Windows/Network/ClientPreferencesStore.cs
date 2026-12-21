using System.IO;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed record ClientPreferences(bool AutoConnect = false, int VideoFps = 60, string Overlay = "basic")
{
    public bool IsValid => VideoFps is 30 or 60 && Overlay is "hidden" or "basic" or "detailed";
}

internal static class ClientPreferencesStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "preferences.v1.json");

    public static ClientPreferences Load(string? path = null)
    {
        path ??= Path;
        string json;
        try { json = File.ReadAllText(path); }
        catch (FileNotFoundException) { return new ClientPreferences(); }
        catch (DirectoryNotFoundException) { return new ClientPreferences(); }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().Count() != 4 ||
                root.GetProperty("version").GetInt32() != 1)
                throw new InvalidDataException("Versión de preferencias inválida.");

            var preferences = new ClientPreferences(
                root.GetProperty("auto_connect").GetBoolean(),
                root.GetProperty("video_fps").GetInt32(),
                root.GetProperty("overlay").GetString() ?? "");
            if (!preferences.IsValid) throw new InvalidDataException("Preferencias inválidas.");
            return preferences;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new InvalidDataException("Preferencias inválidas.", error);
        }
    }

    public static void Save(ClientPreferences preferences, string? path = null)
    {
        if (!preferences.IsValid) throw new InvalidDataException("Preferencias inválidas.");
        path ??= Path;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1,
            auto_connect = preferences.AutoConnect,
            video_fps = preferences.VideoFps,
            overlay = preferences.Overlay
        });
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
