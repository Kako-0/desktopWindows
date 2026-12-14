using Microsoft.Win32;

namespace DepthClockWin.Tray;

/// <summary>
/// F1-42: "Iniciar com o Windows" = valor em <c>HKCU\...\CurrentVersion\Run</c> apontando para o exe atual,
/// com <c>--autostart</c> para o log separar a inicialização no logon (NF-06).
/// </summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DepthClockWin";

    public const string AutostartArgument = "--autostart";

    private static string ExePath => $"\"{Environment.ProcessPath}\"";

    public static string Command => $"{ExePath} {AutostartArgument}";

    /// <summary>Ligado se o valor existe e aponta para este exe (com ou sem o argumento, que é de versões novas).</summary>
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value
            && (string.Equals(value, Command, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, ExePath, StringComparison.OrdinalIgnoreCase));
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
