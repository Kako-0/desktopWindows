using Microsoft.Win32;

namespace DepthClockWin.Tray;

/// <summary>F1-42: "Iniciar com o Windows" = valor em <c>HKCU\...\CurrentVersion\Run</c> apontando para o exe atual.</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DepthClockWin";

    public static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>Ligado se o valor existe e aponta para este exe.</summary>
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value
            && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
