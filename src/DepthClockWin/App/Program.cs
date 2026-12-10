using DepthClockWin.Core;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Native;
using DepthClockWin.Overlay;

namespace DepthClockWin.App;

internal static class Program
{
    /// <summary>F1-43: instância única por sessão.</summary>
    private const string SingleInstanceMutex = @"Local\DepthClockWin.SingleInstance";

    /// <summary>
    /// Opções de linha de comando:
    /// <c>--probe</c> desenha uma faixa magenta sólida no topo do relógio, para os testes de integração
    /// amostrarem um pixel de cor conhecida (diagnóstico; não usar no dia a dia).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var probe = args.Contains("--probe", StringComparer.OrdinalIgnoreCase);
        var paths = AppPaths.Default();
        using var log = new FileLog(paths.LogsDirectory);

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutex, out var createdNew);
        if (!createdNew)
        {
            log.Info("App", "outra instância já está em execução; saindo");
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.Error("App", "exceção não tratada", e.ExceptionObject as Exception);
        NativeWindow.UnhandledException = (window, msg, ex) =>
            log.Error("Overlay", $"exceção no WndProc de {window.GetType().Name} (msg 0x{msg:X})", ex);

        log.Info("App", $"DepthClockWin iniciando; Windows {Environment.OSVersion.Version}; dados em {paths.DataRoot}{(probe ? "; modo probe" : "")}");

        var settings = new SettingsStore(paths.SettingsFile, log);
        var controller = new AppController(settings, log);
        controller.Start();

        using var clock = new DesktopClock(controller, log, probe);
        try
        {
            clock.Start();
        }
        catch (Exception ex)
        {
            log.Error("App", "falha ao iniciar o overlay", ex);
            return 1;
        }

        RunMessageLoop();
        log.Info("App", "encerrado");
        return 0;
    }

    private static void RunMessageLoop()
    {
        while (Win32.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            Win32.TranslateMessage(msg);
            Win32.DispatchMessage(msg);
        }
    }
}
