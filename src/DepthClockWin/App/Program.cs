using DepthClockWin.Core;
using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Diagnostics;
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

    /// <summary>NF-11: primeira exceção não tratada da thread do overlay no ciclo atual do relógio.</summary>
    private static Exception? s_overlayFault;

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
        var autostart = args.Contains(Tray.StartupRegistration.AutostartArgument, StringComparer.OrdinalIgnoreCase);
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

        // NF-10: uma exceção que escapa de uma thread de background encerra o processo; ao menos fica
        // registrada (o log grava em background, então espera a fila esvaziar antes de o processo cair).
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            log.Error("App", $"exceção não tratada{(e.IsTerminating ? "; o processo vai encerrar" : "")}", e.ExceptionObject as Exception);
            if (e.IsTerminating)
            {
                log.Dispose();
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Error("App", "exceção não observada numa Task", e.Exception);
            e.SetObserved();
        };

        // NF-11: exceção no WndProc → registra e sai do loop de mensagens para recriar o relógio.
        NativeWindow.UnhandledException = (window, msg, ex) =>
        {
            log.Error("Overlay", $"exceção no WndProc de {window.GetType().Name} (msg 0x{msg:X})", ex);
            if (s_overlayFault is null)
            {
                s_overlayFault = ex;
                Win32.PostQuitMessage(1);
            }
        };

        // NF-07: mensagem que prendeu a thread do overlay (e, com ela, a fila de entrada do Explorer).
        NativeWindow.SlowMessage = (window, msg, busy) =>
            log.Warn("Overlay", $"{window.GetType().Name} ficou {busy.TotalMilliseconds:F0} ms na mensagem 0x{msg:X} (limite {ResourceLimits.OverlayBlock.TotalMilliseconds:F0} ms)");

        log.Info("App", $"DepthClockWin iniciando; Windows {Environment.OSVersion.Version}; dados em {paths.DataRoot}{(probe ? "; modo probe" : "")}{(dumpLayers ? "; salvando camadas" : "")}");
        if (autostart)
        {
            log.Info("App", $"iniciado com o Windows (F1-42): {LogonTiming()}");
        }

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
        if (openSettings)
        {
            settingsUi.Show();
        }

        var first = true;
        var exitCode = RunOverlay(log, () =>
        {
            var clock = new DesktopClock(controller, log, probe, dumpLayers ? paths.DiagnosticsDirectory : null, settingsUi.Show)
            {
                OpenEditorWhenAnchored = first && openEditor,
            };
            first = false;
            return clock;
        });

        log.Info("App", exitCode == 0 ? "encerrado" : $"encerrado com erro (código {exitCode})");
        return exitCode;
    }

    /// <summary>
    /// NF-06 no logon: quanto o Windows levou para abrir o app, contado do boot e do início do Explorer
    /// (que cria o desktop e abre os programas do <c>Run</c>). O tempo do próprio app vem depois, nas
    /// linhas "relógio pronto" e "efeito pronto".
    /// </summary>
    private static string LogonTiming()
    {
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            var started = self.StartTime;
            var boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            var text = $"processo aberto {(started - boot).TotalSeconds:F1} s depois do boot";

            DateTime? explorer = null;
            foreach (var process in System.Diagnostics.Process.GetProcessesByName("explorer"))
            {
                using (process)
                {
                    try
                    {
                        if (process.SessionId == self.SessionId && (explorer is null || process.StartTime < explorer))
                        {
                            explorer = process.StartTime;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                    }
                }
            }

            return explorer is { } e && e <= started
                ? $"{text}, {(started - e).TotalSeconds:F1} s depois de o Explorer iniciar"
                : text;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "tempos indisponíveis";
        }
    }

    /// <summary>
    /// NF-11: roda o relógio até o usuário sair. Se uma exceção não tratada chegar à thread do overlay,
    /// destrói o relógio inteiro (janelas, bandeja, renderer) e cria outro; se o novo também falhar
    /// logo (<see cref="OverlayRecoveryPolicy"/>), encerra o app.
    /// </summary>
    private static int RunOverlay(ILog log, Func<DesktopClock> createClock)
    {
        var recovery = new OverlayRecoveryPolicy();
        while (true)
        {
            s_overlayFault = null;
            var clock = createClock();
            try
            {
                try
                {
                    clock.Start();
                }
                catch (Exception ex)
                {
                    log.Error("App", "falha ao iniciar o overlay", ex);
                    return 1;
                }

                RunMessageLoop(log);
            }
            finally
            {
                clock.Dispose();
            }

            if (s_overlayFault is null)
            {
                return 0;
            }

            if (!recovery.ShouldRecover())
            {
                log.Error("App", $"nova exceção na thread do overlay menos de {OverlayRecoveryPolicy.StableAfter.TotalMinutes:F0} min depois de recriar o relógio; encerrando");
                return 1;
            }

            log.Warn("App", "recriando o relógio depois de uma exceção na thread do overlay");
        }
    }

    private static void RunMessageLoop(ILog log)
    {
        while (Win32.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            try
            {
                Win32.TranslateMessage(msg);
                Win32.DispatchMessage(msg);
            }
            catch (Exception ex)
            {
                // Os WndProcs não deixam exceções escapar; isto pega o que sobrar no próprio loop.
                log.Error("Overlay", "exceção no loop de mensagens", ex);
                s_overlayFault ??= ex;
                return;
            }
        }
    }
}
