using System.IO;
using System.Security;
using Microsoft.Win32;

namespace SimpleIPScan.App;

/// <summary>Whether Windows starts the app, in the tray, when the user signs in.</summary>
public static class StartWithWindows
{
    /// <summary>Tells the app not to open its window.</summary>
    public const string Argument = "--tray";

    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SimpleIPScan";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
                return key?.GetValue(ValueName) is string;
            }
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    /// <returns>What went wrong, or null.</returns>
    public static string? Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (enabled)
            {
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {Argument}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return $"Starting with Windows could not be changed. {e.Message}";
        }
    }
}
