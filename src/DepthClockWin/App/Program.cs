using DepthClockWin.Core;
using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Depth;
using DepthClockWin.Native;
using DepthClockWin.Overlay;
using DepthClockWin.Settings;

namespace DepthClockWin.App;

internal static class Program
{
    /// <summary>F1-43: instância única por sessão.</summary>
    private const string SingleInstanceMutex = @"Local\DepthClockWin.SingleInstance";

    /// <summary>
    /// Opções de linha de comando:
    /// <c>--probe</c> desenha uma faixa magenta sólida no topo do relógio, para os testes de integração
    /// amostrarem um pixel de cor conhecida (diagnóstico; não usar no dia a dia).
    /// <c>--dump-layers</c> salva as camadas da caixa do relógio (wallpaper, hora, recorte, máscara,
    /// resultado) em <c>%LOCALAPPDATA%\DepthClockWin\diagnostics\</c> a cada recorte novo (diagnóstico).
    /// <c>--edit</c> abre o Modo Edição assim que o relógio estiver ancorado e <c>--open-settings</c> abre a
    /// janela de configurações (diagnóstico e testes de integração; o caminho normal é o menu da bandeja).
    /// <c>--calibrate &lt;pasta&gt;</c> roda o pipeline de profundidade em cada imagem da pasta, grava as
    /// máscaras e um relatório em <c>&lt;pasta&gt;\calibration\</c> e sai (ver spec 03, "Calibração").
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var probe = args.Contains("--probe", StringComparer.OrdinalIgnoreCase);
        var dumpLayers = args.Contains("--dump-layers", StringComparer.OrdinalIgnoreCase);
        var openEditor = args.Contains("--edit", StringComparer.OrdinalIgnoreCase);
        var openSettings = args.Contains("--open-settings", StringComparer.OrdinalIgnoreCase);
        var paths = AppPaths.Default();
        using var log = new FileLog(paths.LogsDirectory);

        var calibrate = Array.FindIndex(args, a => a.Equals("--calibrate", StringComparison.OrdinalIgnoreCase));
        if (calibrate >= 0)
        {
            return calibrate + 1 < args.Length
                ? Calibration.Run(args[calibrate + 1], new DepthPipeline(paths, DepthThresholds.Default), log)
                : 2;
        }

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

        log.Info("App", $"DepthClockWin iniciando; Windows {Environment.OSVersion.Version}; dados em {paths.DataRoot}{(probe ? "; modo probe" : "")}{(dumpLayers ? "; salvando camadas" : "")}");

        var settings = new SettingsStore(paths.SettingsFile, log);
        var pipeline = new DepthPipeline(paths, DepthThresholds.Default);
        if (!pipeline.ModelsPresent)
        {
            log.Warn("Depth", $"modelos ausentes em {paths.ModelsDirectory}; o efeito de profundidade fica desligado (inference-failed)");
        }

        using var depth = new DepthCoordinator(pipeline, new MaskCache(paths.CacheDirectory, log), settings, log)
        {
            KeepDiagnostics = dumpLayers,
        };
        var controller = new AppController(settings, log, depth);
        controller.Start();

        using var settingsUi = new SettingsUi(controller, paths, log); // F3-50: WinUI 3, numa thread própria
        using var clock = new DesktopClock(controller, log, probe, dumpLayers ? paths.DiagnosticsDirectory : null, settingsUi.Show)
        {
            OpenEditorWhenAnchored = openEditor,
        };
        try
        {
            clock.Start();
        }
        catch (Exception ex)
        {
            log.Error("App", "falha ao iniciar o overlay", ex);
            return 1;
        }

        if (openSettings)
        {
            settingsUi.Show();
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
