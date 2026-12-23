using Microsoft.Win32;
using System.IO;

namespace PoLink.Windows.Network;

internal static class ClipboardStartup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "po-link";
    private static string Command
    {
        get
        {
            var executable = Environment.ProcessPath ?? throw new IOException("No se encontró el ejecutable.");
            var launcher = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executable)!, "..", "launch.cmd"));
            return File.Exists(launcher)
                ? $"\"{Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe"}\" /d /c \"\"{launcher}\" --background\""
                : $"\"{executable}\" --background";
        }
    }

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (enabled) key.SetValue(Name, Command);
        else if (IsEnabled) key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
