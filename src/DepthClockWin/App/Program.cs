using DepthClockWin.Core;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;

namespace DepthClockWin.App;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var paths = AppPaths.Default();
        using var log = new FileLog(paths.LogsDirectory);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.Error("App", "exceção não tratada", e.ExceptionObject as Exception);

        log.Info("App", $"DepthClockWin iniciando; dados em {paths.DataRoot}");

        var settings = new SettingsStore(paths.SettingsFile, log);
        var controller = new AppController(settings, log);
        controller.Start();

        // Fase 1 (spec 02): instância única, ancoragem do overlay, bandeja e loop de mensagens Win32.
        log.Info("App", "encerrando: overlay ainda não implementado (Fase 1)");
        return 0;
    }
}
