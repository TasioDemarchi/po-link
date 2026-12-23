using System.IO;
using System.Text.Json;

namespace PoLink.Windows.Network;

internal sealed record DevicePreferences(string Name = "Dispositivo", int VideoFps = 60, bool ClipboardSync = false)
{
    public bool IsValid => (VideoFps is 30 or 60) && IsValidName(Name);

    public static bool IsValidName(string? name) => name is { Length: >= 1 and <= 48 } &&
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.Any(char.IsControl);
}

internal sealed record ClientPreferences(bool AutoConnect = false, string Overlay = "basic")
{
    public Dictionary<string, DevicePreferences> Devices { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsValid => (Overlay is "hidden" or "basic" or "detailed") &&
        Devices.All(entry => IsFingerprint(entry.Key) && entry.Value.IsValid);

    public DevicePreferences ForDevice(string? fingerprint) =>
        fingerprint is not null && Devices.TryGetValue(fingerprint, out var device) ? device : new DevicePreferences();

    public static bool IsFingerprint(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
}

internal static class ClientPreferencesStore
{
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "po-link", "preferences.v1.json");

    public static ClientPreferences Load(string? path = null, string? legacyFingerprint = null)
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
            var version = root.GetProperty("version").GetInt32();
            var preferences = new ClientPreferences(
                root.GetProperty("auto_connect").GetBoolean(),
                root.GetProperty("overlay").GetString() ?? "");
            if (version == 1)
            {
                var hasName = root.TryGetProperty("device_name", out var name);
                RequireFields(root, hasName
                    ? ["version", "auto_connect", "overlay", "video_fps", "device_name"]
                    : ["version", "auto_connect", "overlay", "video_fps"]);
                var legacy = new DevicePreferences(hasName ? name.GetString() ?? "" : "Omarchy",
                    root.GetProperty("video_fps").GetInt32());
                if (!legacy.IsValid) throw new InvalidDataException("Preferencias inválidas.");
                // Associate the old global values only with the already stored link.
                if (legacyFingerprint is not null)
                    preferences.Devices.Add(legacyFingerprint.ToUpperInvariant(), legacy);
                Save(preferences, path);
            }
            else if (version == 2)
            {
                RequireFields(root, ["version", "auto_connect", "overlay", "devices"]);
                foreach (var entry in root.GetProperty("devices").EnumerateObject())
                {
                    var hasClipboard = entry.Value.TryGetProperty("clipboard_sync", out var clipboard);
                    RequireFields(entry.Value, hasClipboard ? ["name", "video_fps", "clipboard_sync"] : ["name", "video_fps"]);
                    var device = new DevicePreferences(entry.Value.GetProperty("name").GetString() ?? "",
                        entry.Value.GetProperty("video_fps").GetInt32(), hasClipboard && clipboard.GetBoolean());
                    if (!preferences.Devices.TryAdd(entry.Name.ToUpperInvariant(), device))
                        throw new InvalidDataException("Dispositivo duplicado.");
                }
            }
            else throw new InvalidDataException("Versión de preferencias inválida.");

            if (!preferences.IsValid) throw new InvalidDataException("Preferencias inválidas.");
            return preferences;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new InvalidDataException("Preferencias inválidas.", error);
        }
    }

    private static void RequireFields(JsonElement element, string[] fields)
    {
        var names = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (names.Length != fields.Length || !names.ToHashSet().SetEquals(fields))
            throw new InvalidDataException("Preferencias inválidas.");
    }

    public static void Save(ClientPreferences preferences, string? path = null)
    {
        if (!preferences.IsValid) throw new InvalidDataException("Preferencias inválidas.");
        path ??= Path;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2,
            auto_connect = preferences.AutoConnect,
            overlay = preferences.Overlay,
            devices = preferences.Devices.ToDictionary(entry => entry.Key, entry =>
            {
                var values = new Dictionary<string, object> { ["name"] = entry.Value.Name, ["video_fps"] = entry.Value.VideoFps };
                if (entry.Value.ClipboardSync) values["clipboard_sync"] = true;
                return values;
            })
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
