using Microsoft.Win32;

namespace PinTop.Services;

/// <summary>Per-user startup entry. Needs no administrator rights.</summary>
internal static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "PinTop";

    private static string Command => $"\"{Environment.ProcessPath}\" --minimized";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string value && value.Equals(Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (IsRegistryError(e)) { return false; }
        }
    }

    public static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception e) when (IsRegistryError(e)) { return false; }
    }

    /// <summary>Removes the entry if it starts this copy; another copy's entry is left alone.</summary>
    public static void Remove() { if (IsEnabled) Set(false); }

    private static bool IsRegistryError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
