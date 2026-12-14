using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DepthClockWin.App;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Desktop;
using DepthClockWin.Core.Diagnostics;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Depth;
using DepthClockWin.Editor;
using DepthClockWin.Native;
using DepthClockWin.Tray;

namespace DepthClockWin.Overlay;

/// <summary>
/// Tudo o que roda na thread do overlay (spec 01): ancoragem, janela do relógio, render, timer do
/// minuto, detecção de desktop coberto e bandeja. Reage às mensagens da janela oculta do host e ao
/// <see cref="AppController.FrameChanged"/>. Nada aqui pode bloquear por mais de 50 ms (NF-07).
/// </summary>
internal sealed class DesktopClock : IDisposable
{
    private const string Component = "Overlay";

    private const nuint TimerMinute = 1;
    private const nuint TimerAnchorRetry = 2;
    private const nuint TimerStalePoll = 3;
    private const nuint TimerWallpaperRecheck = 4;
    private const uint StalePollMs = 2000;

    // O Explorer avisa da troca de wallpaper antes de terminar de aplicá-la; confere de novo depois.
    private const uint WallpaperRecheckMs = 3000;

    private const uint WmAppFrame = Win32.WM_APP + 1;
    private const uint WmAppReanchor = Win32.WM_APP + 2;
    private const uint WmAppNotice = Win32.WM_APP + 3;

    /// <summary>Abre o Modo Edição como o item do menu (usado pelos testes de integração).</summary>
    public const uint WmAppOpenEditor = Win32.WM_APP + 4;

    private static DesktopClock? s_instance;
    private static bool s_startupReportedInProcess;
    private static bool s_effectReportedInProcess;

    private readonly AppController _controller;
    private readonly ILog _log;
    private readonly bool _probe;
    private readonly string? _dumpLayersDirectory;
    private readonly Action? _openSettings;
    private readonly DesktopAnchor _anchor = new();
    private readonly AnchorRetryPolicy _retry = new();
    private readonly FullscreenDetector _detector = new();
    private readonly ConcurrentQueue<(string Title, string Text)> _notices = new();
    private readonly ResourceMonitor _resources = new(Environment.ProcessorCount);

    private MessageWindow? _host;
    private ClockOverlayWindow? _overlay;
    private ClockRenderer? _renderer;
    private TrayIcon? _tray;
    private uint _taskbarCreated;
    private nint _foregroundHook;
    private nint _shellHook;
    private nint _powerNotification;
    private bool _sessionNotification;

    private bool _anchored;
    private bool _stale;
    private bool _stopping;
    private bool _retryLogged;
    private bool _firstFramePresented;
    private PixelRect? _placed;
    private Cutout? _lastCutout;
    private IReadOnlyList<DisplayMonitor>? _monitors;
    private EditorWindow? _editor;

    /// <param name="dumpLayersDirectory"><c>--dump-layers</c>: pasta onde salvar as camadas a cada recorte novo.</param>
    /// <param name="openSettings">Abre a janela de configurações (F3-50).</param>
    public DesktopClock(AppController controller, ILog log, bool probe, string? dumpLayersDirectory = null, Action? openSettings = null)
    {
        _dumpLayersDirectory = dumpLayersDirectory;
        _openSettings = openSettings;
        _controller = controller;
        _log = log;
        _probe = probe;
    }

    /// <summary><c>--edit</c>: abre o Modo Edição na primeira ancoragem.</summary>
    public bool OpenEditorWhenAnchored { get; set; }

    public unsafe void Start()
    {
        s_instance = this;
        _host = new MessageWindow(HandleHostMessage);
        _host.Create();
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");

        _sessionNotification = Win32.WTSRegisterSessionNotification(_host.Handle, Win32.NOTIFY_FOR_THIS_SESSION);
        _powerNotification = Win32.RegisterPowerSettingNotification(_host.Handle, Win32.GUID_CONSOLE_DISPLAY_STATE, 0);
        _foregroundHook = Win32.SetWinEventHook(
            Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, 0, &OnWinEvent, 0, 0,
            Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        if (!_sessionNotification || _powerNotification == 0 || _foregroundHook == 0)
        {
            _log.Warn(Component, $"notificações parciais: sessão={_sessionNotification}, monitor={_powerNotification != 0}, foreground={_foregroundHook != 0}");
        }

        _tray = new TrayIcon(_host.Handle, BuildMenu);
        if (!_tray.Add())
        {
            _log.Warn(Component, "não foi possível adicionar o ícone na bandeja; tenta de novo quando o Explorer avisar");
        }

        _renderer = new ClockRenderer();
        _controller.FrameChanged += OnFrameChanged;
        _controller.NotificationRequested += OnNotificationRequested;

        BeginAnchoring("inicialização");
        ScheduleMinute();
    }

    private void OnFrameChanged(ClockFrameState frame) => PostToHost(WmAppFrame);

    private void OnNotificationRequested(string title, string text)
    {
        _notices.Enqueue((title, text));
        PostToHost(WmAppNotice);
    }

    /// <summary>Sai do app: destrói as janelas (F1-07) e encerra o loop de mensagens.</summary>
    public void Exit()
    {
        _log.Info(Component, "saindo a pedido do usuário");
        Dispose();
        Win32.PostQuitMessage(0);
    }

    // ---------------- Mensagens do host ----------------

    private nint? HandleHostMessage(uint msg, nint wParam, nint lParam)
    {
        if (_tray?.HandleCallback(msg, wParam, lParam) == true)
        {
            return 0;
        }

        if (msg == _taskbarCreated && msg != 0)
        {
            _log.Info(Component, "Explorer reiniciou (TaskbarCreated)");
            _editor?.Cancel("Explorer reiniciou"); // F3-09
            _tray?.Add();
            BeginAnchoring("Explorer reiniciou");
            _controller.RefreshWallpaper("Explorer reiniciou");
            return 0;
        }

        switch (msg)
        {
            case Win32.WM_TIMER:
                OnTimer((nuint)wParam);
                return 0;

            case WmAppFrame:
                ReportEffectReady();
                _tray?.SetDetail(_controller.Frame.Depth.TrayText); // F2-42
                _editor?.UpdateDepth(_controller.Frame.Depth, _controller.Frame.WallpaperHash);
                Redraw("estado novo");
                return 0;

            case WmAppNotice:
                while (_notices.TryDequeue(out var notice))
                {
                    if (_tray?.ShowNotification(notice.Title, notice.Text) != true)
                    {
                        _log.Warn(Component, "não foi possível mostrar o aviso na bandeja");
                    }
                }

                return 0;

            case WmAppReanchor:
                BeginAnchoring("janela do relógio destruída");
                return 0;

            case WmAppOpenEditor:
                OpenEditor();
                return 0;

            case Win32.WM_SETTINGCHANGE when wParam == Win32.SPI_SETDESKWALLPAPER: // F2-02
                _controller.RefreshWallpaper("wallpaper mudou");
                Win32.SetTimer(_host!.Handle, TimerWallpaperRecheck, WallpaperRecheckMs, 0);
                return 0;

            case Win32.WM_TIMECHANGE:
            case Win32.WM_SETTINGCHANGE: // inclui troca de fuso e da área de trabalho
                TimeZoneInfo.ClearCachedData();
                ScheduleMinute();
                Redraw(msg == Win32.WM_TIMECHANGE ? "hora do sistema mudou" : "configuração do sistema mudou");
                return 0;

            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DPICHANGED:
                _log.Info(Component, $"monitores mudaram (msg 0x{msg:X})");
                _monitors = null; // F3-41: o monitor escolhido pode ter saído ou voltado
                _editor?.Cancel("monitores mudaram");
                CheckAnchor();
                _controller.RefreshWallpaper("monitores mudaram");
                Redraw("monitores mudaram");
                return 0;

            case Win32.WM_POWERBROADCAST:
                OnPowerBroadcast(wParam, lParam);
                return 1;

            case Win32.WM_WTSSESSION_CHANGE:
                OnSessionChange((int)wParam);
                return 0;

            case Win32.WM_CLOSE:
                Exit();
                return 0;

            default:
                return null;
        }
    }

    private void OnTimer(nuint id)
    {
        switch (id)
        {
            case TimerMinute:
                ScheduleMinute();
                CheckAnchor();
                Redraw("minuto");
                _controller.RefreshWallpaper("verificação periódica"); // F2-02: reserva, a cada 60 s
                SampleResources();
                break;
            case TimerWallpaperRecheck:
                Win32.KillTimer(_host!.Handle, TimerWallpaperRecheck);
                _controller.RefreshWallpaper("wallpaper mudou (confirmação)");
                break;
            case TimerAnchorRetry:
                TryAnchorOnce();
                break;
            case TimerStalePoll:
                Redraw("verificação de desktop coberto");
                break;
        }
    }

    private unsafe void OnPowerBroadcast(nint wParam, nint lParam)
    {
        switch ((int)wParam)
        {
            case Win32.PBT_APMRESUMEAUTOMATIC:
            case Win32.PBT_APMRESUMESUSPEND:
                _log.Info(Component, "voltou da suspensão");
                TimeZoneInfo.ClearCachedData();
                ScheduleMinute();
                CheckAnchor();
                _controller.RefreshWallpaper("volta da suspensão");
                Redraw("volta da suspensão");
                break;

            case Win32.PBT_POWERSETTINGCHANGE when lParam != 0:
                var setting = (POWERBROADCAST_SETTING*)lParam;
                if (setting->PowerSetting == Win32.GUID_CONSOLE_DISPLAY_STATE)
                {
                    var off = setting->Data == 0; // 0 = desligado, 1 = ligado, 2 = esmaecido
                    if (off != _detector.DisplayOff)
                    {
                        _detector.DisplayOff = off;
                        _log.Info(Component, off ? "monitor desligado" : "monitor ligado");
                        RedrawIfStale("monitor ligado");
                    }
                }

                break;
        }
    }

    private void OnSessionChange(int reason)
    {
        if (reason is Win32.WTS_CONSOLE_DISCONNECT or Win32.WTS_REMOTE_DISCONNECT)
        {
            // NF-12: troca rápida de usuário (ou fim da conexão remota). O desktop não está à vista.
            _detector.SessionDisconnected = true;
            _log.Info(Component, "sessão desconectada (troca de usuário ou conexão remota)");
            _editor?.Cancel("sessão desconectada");
        }
        else if (reason is Win32.WTS_CONSOLE_CONNECT or Win32.WTS_REMOTE_CONNECT)
        {
            // De volta: monitores, DPI e o Explorer podem ter mudado enquanto a sessão estava fora.
            _detector.SessionDisconnected = false;
            _log.Info(Component, "sessão conectada de novo");
            _monitors = null;
            CheckAnchor();
            _controller.RefreshWallpaper("sessão conectada");
            Redraw("sessão conectada");
        }
        else if (reason == Win32.WTS_SESSION_LOCK)
        {
            _detector.SessionLocked = true;
            _log.Info(Component, "sessão bloqueada");
            _editor?.Cancel("sessão bloqueada"); // F3-09
        }
        else if (reason == Win32.WTS_SESSION_UNLOCK)
        {
            _detector.SessionLocked = false;
            _log.Info(Component, "sessão desbloqueada");
            RedrawIfStale("sessão desbloqueada");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            s_instance?.RedrawIfStale("janela em primeiro plano mudou"); // F1-32
        }
        catch (Exception ex)
        {
            s_instance?._log.Error(Component, "erro no evento de primeiro plano", ex);
        }
    }

    // ---------------- Ancoragem ----------------

    private void BeginAnchoring(string reason)
    {
        if (_stopping)
        {
            return;
        }

        _log.Info(Component, $"ancorando ({reason})");
        _retry.Start();
        _retryLogged = false;
        TryAnchorOnce();
    }

    private void TryAnchorOnce()
    {
        Win32.KillTimer(_host!.Handle, TimerAnchorRetry);
        if (_stopping)
        {
            return;
        }

        try
        {
            if (_overlay is not { IsAlive: true })
            {
                _overlay = new ClockOverlayWindow();
                _overlay.Destroyed += OnOverlayDestroyed;
                _overlay.DpiChanged += () => Redraw("DPI mudou");
                _overlay.Create();
            }

            var (layout, rect, monitor) = ComputePlacement();
            if (_anchor.TryAnchor(_overlay.Handle, rect))
            {
                _anchored = true;
                _placed = rect;
                _retry.Succeeded();
                _log.Info(Component,
                    $"ancorado: relógio {Win32.Hex(_overlay.Handle)} filho do DefView {Win32.Hex(_anchor.DefView)}; " +
                    $"rect {rect.X},{rect.Y} {rect.Width}x{rect.Height}; dpi {monitor.Dpi}; acima dos ícones={_anchor.IsOnTop(_overlay.Handle)}");
                HookShell();
                _tray?.SetStatus("no desktop");
                Redraw("ancorado", layout);
                if (OpenEditorWhenAnchored)
                {
                    OpenEditorWhenAnchored = false;
                    OpenEditor();
                }

                return;
            }
        }
        catch (Exception ex)
        {
            _log.Error(Component, "erro ao ancorar", ex);
        }

        _anchored = false;
        if (_retry.ShouldRetry())
        {
            if (!_retryLogged)
            {
                _log.Warn(Component, "SHELLDLL_DefView não encontrado; tentando de novo a cada 2 s por até 30 s");
                _retryLogged = true;
            }

            _tray?.SetStatus("procurando o desktop…");
            Win32.SetTimer(_host.Handle, TimerAnchorRetry, (uint)AnchorRetryPolicy.Interval.TotalMilliseconds, 0);
        }
        else if (_retryLogged) // fim da rodada; as tentativas de cada minuto depois disso não repetem o erro
        {
            _log.Error(Component, "não foi possível se ancorar ao desktop: SHELLDLL_DefView não encontrado");
            _tray?.SetStatus("Não foi possível se ancorar ao desktop");
            _retryLogged = false;
        }
    }

    // A lista de ícones é trazida para cima do relógio quando o Explorer a mostra (ícones ligados).
    // Escuta "mostrar"/"reordenar" só no processo do Explorer e recoloca o relógio no topo na hora.
    private unsafe void HookShell()
    {
        if (_shellHook != 0)
        {
            Win32.UnhookWinEvent(_shellHook);
        }

        Win32.GetWindowThreadProcessId(_anchor.DefView, out var explorerPid);
        _shellHook = Win32.SetWinEventHook(
            Win32.EVENT_OBJECT_SHOW, Win32.EVENT_OBJECT_REORDER, 0, &OnShellEvent, explorerPid, 0, Win32.WINEVENT_OUTOFCONTEXT);
        if (_shellHook == 0)
        {
            _log.Warn(Component, "não foi possível escutar o Explorer; o topo do z-order só é conferido a cada minuto");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnShellEvent(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            s_instance?.KeepOnTop();
        }
        catch (Exception ex)
        {
            s_instance?._log.Error(Component, "erro no evento do Explorer", ex);
        }
    }

    private void KeepOnTop()
    {
        if (_anchored && _overlay is { IsAlive: true } overlay && !_anchor.IsOnTop(overlay.Handle))
        {
            _anchor.BringToTop(overlay.Handle);
        }
    }

    /// <summary>F1-05: verificação do minuto — o DefView mudou de handle ou de pai?</summary>
    private void CheckAnchor()
    {
        if (_stopping || _retry.InProgress)
        {
            return;
        }

        if (!_anchored)
        {
            TryAnchorOnce(); // desistiu antes (F1-04): uma tentativa por minuto, sem nova rodada
            return;
        }

        var handle = _overlay?.Handle ?? 0;
        if (!_anchor.IsStillValid(handle))
        {
            _log.Warn(Component, "a ancoragem deixou de valer (DefView mudou de handle ou de pai)");
            BeginAnchoring("DefView mudou");
        }
        else if (!_anchor.IsOnTop(handle))
        {
            _log.Warn(Component, "outro filho do DefView ficou acima do relógio; recolocando no topo");
            _anchor.BringToTop(handle);
        }
    }

    private void OnOverlayDestroyed()
    {
        _anchored = false;
        _anchor.Reset();
        _placed = null;
        _editor?.Cancel("o Explorer destruiu a janela do relógio"); // F3-09
        if (!_stopping)
        {
            _log.Warn(Component, "a janela do relógio foi destruída pelo sistema (Explorer reiniciou?)");
            PostToHost(WmAppReanchor); // fora do WM_NCDESTROY
        }
    }

    // ---------------- Render ----------------

    private void RedrawIfStale(string reason)
    {
        if (_stale)
        {
            Redraw(reason);
        }
    }

    private void Redraw(string reason, ClockLayout? precomputed = null)
    {
        // F3-03: com o editor aberto a janela ancorada fica oculta; redesenha quando ele fechar.
        if (_stopping || _editor is not null || !_anchored || _overlay is not { IsAlive: true } overlay || _renderer is null)
        {
            return;
        }

        try
        {
            var (layout, rect, monitor) = ComputePlacement();
            layout = precomputed ?? layout;

            // F2-51: o recorte é pedido mesmo com o desktop coberto (roda em background e fica pronto para
            // quando o desktop aparecer).
            var cutout = CurrentCutout(rect, monitor);

            // F1-30/F1-31: desktop coberto → pula e marca o quadro como desatualizado. Exceção: o primeiro
            // quadro é desenhado mesmo assim, para a janela não ficar vazia nem pagar a inicialização do
            // Direct2D no momento em que o desktop aparece.
            var (covered, why) = _detector.Check(monitor);
            if (covered && _firstFramePresented)
            {
                if (!_stale || reason == "minuto")
                {
                    _log.Info(Component, $"redesenho pulado: desktop coberto ({reason}; {why})");
                }

                _stale = true;
                ArmStalePoll();
                return;
            }

            if (_placed != rect)
            {
                _anchor.Move(overlay.Handle, rect);
                _placed = rect;
            }

            var watch = Stopwatch.StartNew();
            var now = DateTime.Now;
            var tone = ToneOf(_controller.Frame.TextColor);
            if (!_renderer.Render(layout, now, CultureInfo.CurrentCulture, _probe, cutout, ClockLayers.All, tone))
            {
                _log.Warn(Component, "Direct2D pediu para recriar o alvo; redesenhando");
                _renderer.Render(layout, now, CultureInfo.CurrentCulture, _probe, cutout, ClockLayers.All, tone);
            }

            if (!overlay.Present(_renderer.SurfaceDc, layout.Width, layout.Height, out var error))
            {
                _log.Error(Component, $"UpdateLayeredWindow falhou: erro {error}");
                return;
            }

            watch.Stop();
            if (covered)
            {
                // Primeiro quadro desenhado por baixo de uma janela: continua desatualizado (F1-32 redesenha).
                _log.Info(Component, $"primeiro quadro desenhado com o desktop coberto ({why})");
                _stale = true;
                ArmStalePoll();
            }
            else
            {
                if (_stale)
                {
                    _log.Info(Component, $"desktop visível de novo; quadro atualizado ({reason})");
                }

                _stale = false;
                Win32.KillTimer(_host!.Handle, TimerStalePoll);
            }

            // O primeiro quadro inclui a inicialização do Direct2D e das fontes; não entra no orçamento.
            if (!_firstFramePresented)
            {
                _firstFramePresented = true;
                _log.Info(Component, $"primeiro quadro desenhado em {watch.Elapsed.TotalMilliseconds:F0} ms");
                ReportStartup(covered ? "desenhado por baixo da janela em primeiro plano" : "visível na tela");
                return;
            }

            // NF-05 vale para o redesenho com o recorte em cache; o quadro que cria o bitmap do recorte fica de fora.
            var cutoutChanged = !ReferenceEquals(cutout, _lastCutout);
            _lastCutout = cutout;
            if (cutoutChanged && cutout is not null && _dumpLayersDirectory is not null)
            {
                DumpLayers(layout, now, cutout);
            }

            if (watch.Elapsed > ResourceLimits.MinuteRedraw && !cutoutChanged) // NF-05
            {
                _log.Warn(Component, $"redesenho levou {watch.Elapsed.TotalMilliseconds:F1} ms ({reason})");
            }
        }
        catch (Exception ex)
        {
            _log.Error(Component, $"erro ao redesenhar ({reason})", ex);
        }
    }

    /// <summary>
    /// F2-51: o recorte pronto serve se foi feito para este wallpaper, monitor e caixa; senão, pede um novo
    /// (em background) e desenha sem recorte até ele chegar.
    /// </summary>
    private Cutout? CurrentCutout(PixelRect rect, MonitorInfo monitor)
    {
        var frame = _controller.Frame;
        if (frame.Depth is not { Status: DepthStatus.Active, Hash: { } hash, Fill: { } fill })
        {
            return null;
        }

        var key = new CutoutKey(hash, monitor.Rect.Width, monitor.Rect.Height,
            new PixelRect(rect.X - monitor.Rect.X, rect.Y - monitor.Rect.Y, rect.Width, rect.Height));
        if (frame.Cutout?.Key == key)
        {
            return frame.Cutout;
        }

        if (fill.MonitorWidth == key.MonitorWidth && fill.MonitorHeight == key.MonitorHeight)
        {
            _controller.RequestCutout(key);
        }

        return null;
    }

    /// <summary>
    /// <c>--dump-layers</c>: redesenha cada camada em separado e grava PNGs em background. Ao final o
    /// quadro completo fica de novo na superfície (o que já está na tela não muda).
    /// </summary>
    private void DumpLayers(ClockLayout layout, DateTime now, Cutout cutout)
    {
        var culture = CultureInfo.CurrentCulture;
        _renderer!.Render(layout, now, culture, false, cutout, ClockLayers.Time);
        var time = _renderer.CopySurface();
        _renderer.Render(layout, now, culture, false, cutout, ClockLayers.Time | ClockLayers.Date);
        var noCutout = _renderer.CopySurface();
        _renderer.Render(layout, now, culture, false, cutout, ClockLayers.All);
        var final = _renderer.CopySurface();

        var folder = Path.Combine(_dumpLayersDirectory!, $"layers-{now:yyyyMMdd-HHmmss}");
        var log = _log;
        _ = Task.Run(() =>
        {
            try
            {
                LayerDump.Write(folder, layout, cutout, time, noCutout, final);
                log.Info(Component, $"camadas salvas em {folder}");
            }
            catch (Exception ex)
            {
                log.Error(Component, "não foi possível salvar as camadas", ex);
            }
        });
    }

    private static TimeSpan SinceProcessStart()
    {
        using var process = Process.GetCurrentProcess();
        return DateTime.Now - process.StartTime;
    }

    /// <summary>
    /// NF-06: relógio pronto = primeiro quadro desenhado (com o desktop visível ou não; o tempo esperando o
    /// desktop aparecer não é do app). Registra uma vez por processo.
    /// </summary>
    private void ReportStartup(string how)
    {
        if (s_startupReportedInProcess)
        {
            return;
        }

        s_startupReportedInProcess = true;
        LogAgainstStartupLimit($"relógio pronto {SinceProcessStart().TotalMilliseconds:F0} ms após o início do processo ({how}) (NF-06)");
    }

    /// <summary>NF-06: efeito pronto = recorte da caixa do relógio disponível para o overlay.</summary>
    private void ReportEffectReady()
    {
        var frame = _controller.Frame;
        if (s_effectReportedInProcess || frame.Cutout is null)
        {
            return;
        }

        s_effectReportedInProcess = true;
        var text = $"efeito de profundidade pronto {SinceProcessStart().TotalMilliseconds:F0} ms após o início do processo";
        if (frame.Depth.FromCache)
        {
            LogAgainstStartupLimit($"{text} (máscara do cache) (NF-06)");
        }
        else
        {
            _log.Info(Component, $"{text} (máscara calculada agora; o NF-06 só vale com cache hit)");
        }
    }

    private void LogAgainstStartupLimit(string text)
    {
        // Só a primeira vez no processo conta: um relógio recriado (NF-11) não é inicialização.
        if (SinceProcessStart() > ResourceLimits.StartupToClock)
        {
            _log.Warn(Component, $"{text}; meta < {ResourceLimits.StartupToClock.TotalSeconds:F0} s");
        }
        else
        {
            _log.Info(Component, text);
        }
    }

    /// <summary>
    /// NF-01/NF-03: uma amostra por minuto (tempo de CPU e working set, leituras baratas); uma vez por
    /// hora registra a média de CPU dos últimos 5 min. Fora do repouso (desktop coberto, inferência ou
    /// Modo Edição) o relatório sai sem aviso, porque as metas só valem em repouso.
    /// </summary>
    private void SampleResources()
    {
        var report = _resources.Add(new ResourceSample(DateTime.Now, Environment.CpuUsage.TotalTime, Environment.WorkingSet));
        if (report is null)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        var idle = !_stale && _editor is null && _controller.Frame.Depth.Status != DepthStatus.Processing;
        var text = $"recursos: CPU {report.CpuPercent:F3}% (média de {report.Window.TotalMinutes:F0} min), " +
            $"working set {ResourceLimits.Megabytes(report.WorkingSetBytes)}, pico {ResourceLimits.Megabytes(process.PeakWorkingSet64)}, " +
            $"{process.Threads.Count} threads, {process.HandleCount} handles{(idle ? "" : " (fora do repouso)")}";
        if (idle && report.OverIdleLimits)
        {
            _log.Warn(Component, $"{text}; acima da meta de repouso (CPU < {ResourceLimits.IdleCpuPercent}%, working set < {ResourceLimits.Megabytes(ResourceLimits.IdleWorkingSetBytes)})");
        }
        else
        {
            _log.Info(Component, text);
        }
    }

    // Estados como QUNS_BUSY não avisam quando acabam: enquanto o quadro estiver desatualizado, consulta
    // de novo a cada 2 s. Bloqueio e monitor desligado avisam por mensagem; nesses casos não consulta.
    private void ArmStalePoll()
    {
        if (_detector.CoveredByEvent)
        {
            Win32.KillTimer(_host!.Handle, TimerStalePoll);
        }
        else
        {
            Win32.SetTimer(_host!.Handle, TimerStalePoll, StalePollMs, 0);
        }
    }

    private void ScheduleMinute()
    {
        if (_stopping || _host is null)
        {
            return;
        }

        var delay = MinuteSchedule.DelayUntilNextMinute(DateTime.Now);
        Win32.SetTimer(_host.Handle, TimerMinute, (uint)Math.Ceiling(delay.TotalMilliseconds), 0);
    }

    private (ClockLayout Layout, PixelRect Rect, MonitorInfo Monitor) ComputePlacement()
    {
        var frame = _controller.Frame;
        var monitor = TargetMonitor().Info;
        var layout = ClockLayout.Compute(ClockPresets.Get(frame.PresetId), frame.Scale, monitor.Dpi);
        var (x, y) = ClockPlacement.Resolve(
            monitor.Rect, monitor.WorkArea, layout.Width, layout.Height,
            frame.HasSavedPosition ? frame.X : null, frame.HasSavedPosition ? frame.Y : null);
        return (layout, new PixelRect(x, y, layout.Width, layout.Height), monitor);
    }

    // ---------------- Bandeja ----------------

    // ---------------- Monitor alvo ----------------

    /// <summary>
    /// F3-41: o monitor escolhido, se conectado; senão o principal (sem apagar a escolha). A lista é
    /// refeita quando os monitores mudam; a geometria (área de trabalho, DPI) é lida de novo a cada vez.
    /// </summary>
    private DisplayMonitor TargetMonitor()
    {
        _monitors ??= DisplayMonitors.Enumerate();
        var target = DisplayMonitors.ResolveTarget(_monitors, _controller.Frame.MonitorDevicePath);
        var fresh = MonitorInfo.From(target.Info.Handle);
        if (fresh.Rect.Width > 0 && fresh.Rect.Height > 0)
        {
            return target with { Info = fresh };
        }

        _monitors = DisplayMonitors.Enumerate(); // handle velho: os monitores mudaram sem aviso
        return DisplayMonitors.ResolveTarget(_monitors, _controller.Frame.MonitorDevicePath);
    }

    /// <summary>F3-33: na v1, "Automática" equivale a "Clara".</summary>
    private static TextTone ToneOf(TextColorMode mode) => mode == TextColorMode.Dark ? TextTone.Dark : TextTone.Light;

    // ---------------- Modo Edição ----------------

    /// <summary>F3-01/F3-02: abre o editor no monitor alvo, com a posição e a escala atuais.</summary>
    private void OpenEditor()
    {
        if (_editor is not null || _stopping)
        {
            return;
        }

        try
        {
            var frame = _controller.Frame;
            var (_, rect, monitor) = ComputePlacement();
            var context = new EditorContext(
                monitor, ClockPresets.Get(frame.PresetId), frame.Scale, rect.X, rect.Y,
                frame.WallpaperHash, frame.Depth, ToneOf(frame.TextColor));
            var editor = new EditorWindow(context, _log);
            editor.Closed += OnEditorClosed;
            _editor = editor;
            if (_overlay is { IsAlive: true } overlay)
            {
                Win32.ShowWindow(overlay.Handle, Win32.SW_HIDE); // F3-03
            }

            editor.Open();
        }
        catch (Exception ex)
        {
            _log.Error(Component, "não foi possível abrir o Modo Edição", ex);
            var failed = _editor;
            _editor = null;
            failed?.Destroy();
            ShowOverlay("falha ao abrir o editor");
        }
    }

    private void OnEditorClosed(EditorResult result)
    {
        var hash = _editor?.WallpaperHash;
        _editor = null;
        if (result.Saved && hash is not null)
        {
            // F3-20: posição relativa ao monitor + escala, na entrada do hash atual, source = user.
            _controller.SavePosition(hash, result.RelativeX, result.RelativeY, result.Scale);
        }

        _log.Info(Component, $"Modo Edição encerrado ({result.Reason})");
        ShowOverlay("Modo Edição encerrado");
    }

    private void ShowOverlay(string reason)
    {
        if (_overlay is { IsAlive: true } overlay)
        {
            Win32.ShowWindow(overlay.Handle, Win32.SW_SHOWNA);
        }

        Redraw(reason);
    }

    // ---------------- Bandeja ----------------

    /// <summary>Menu completo da Fase 3 (spec 04, "Menu da bandeja").</summary>
    private IReadOnlyList<TrayMenuItem?> BuildMenu()
    {
        var settings = _controller.Settings;
        var startup = _controller.StartWithWindows;

        var currentPreset = _controller.CurrentPresetId;
        var presets = ClockPresets.All
            .Select(p => (TrayMenuItem?)new TrayMenuItem(p.Id, () => _controller.SetPreset(p.Id), Checked: p.Id == currentPreset))
            .ToList();

        TrayMenuItem Color(string text, TextColorMode mode) =>
            new(text, () => _controller.SetTextColor(mode), Checked: settings.TextColor == mode);

        _monitors = DisplayMonitors.Enumerate();
        var target = DisplayMonitors.ResolveTarget(_monitors, settings.MonitorDevicePath);
        var monitors = _monitors
            .Select(m => (TrayMenuItem?)new TrayMenuItem(m.Label,
                () => _controller.SetMonitor(m.IsPrimary && settings.MonitorDevicePath is null ? null : m.DevicePath),
                Checked: ReferenceEquals(m, target)))
            .ToList();
        if (settings.MonitorDevicePath is not null && !target.Matches(settings.MonitorDevicePath))
        {
            monitors.Add(null);
            monitors.Add(new TrayMenuItem("Monitor escolhido desconectado; usando o principal", () => { }, Enabled: false));
        }

        return
        [
            new TrayMenuItem("Editar posição", OpenEditor, Enabled: _anchored && _editor is null),
            TrayMenuItem.Submenu("Estilo", presets),
            TrayMenuItem.Submenu("Cor do texto",
            [
                Color("Automática", TextColorMode.Auto),
                Color("Clara", TextColorMode.Light),
                Color("Escura", TextColorMode.Dark),
            ]),
            TrayMenuItem.Submenu("Monitor", monitors),
            null,
            new TrayMenuItem("Configurações…", () => _openSettings?.Invoke(), Enabled: _openSettings is not null),
            new TrayMenuItem("Iniciar com o Windows", () => _controller.SetStartWithWindows(!startup), Checked: startup),
            null,
            new TrayMenuItem("Sair", Exit),
        ];
    }

    private void PostToHost(uint msg)
    {
        if (_host is { Handle: not 0 } host)
        {
            Win32.PostMessage(host.Handle, msg, 0, 0);
        }
    }

    public void Dispose()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        _controller.FrameChanged -= OnFrameChanged;
        _controller.NotificationRequested -= OnNotificationRequested;
        _editor?.Cancel("saindo");
        if (_host is { Handle: not 0 } host)
        {
            Win32.KillTimer(host.Handle, TimerMinute);
            Win32.KillTimer(host.Handle, TimerAnchorRetry);
            Win32.KillTimer(host.Handle, TimerStalePoll);
            Win32.KillTimer(host.Handle, TimerWallpaperRecheck);
            if (_sessionNotification)
            {
                Win32.WTSUnRegisterSessionNotification(host.Handle);
            }
        }

        if (_foregroundHook != 0)
        {
            Win32.UnhookWinEvent(_foregroundHook);
            _foregroundHook = 0;
        }

        if (_shellHook != 0)
        {
            Win32.UnhookWinEvent(_shellHook);
            _shellHook = 0;
        }

        if (_powerNotification != 0)
        {
            Win32.UnregisterPowerSettingNotification(_powerNotification);
            _powerNotification = 0;
        }

        _overlay?.Destroy();
        _tray?.Dispose();
        _renderer?.Dispose();
        _host?.Destroy();
        s_instance = null;
    }
}

/// <summary>Handle, retângulo, área de trabalho e DPI efetivo de um monitor.</summary>
internal readonly record struct MonitorInfo(nint Handle, PixelRect Rect, PixelRect WorkArea, uint Dpi)
{
    public static MonitorInfo Primary() => From(Win32.MonitorFromPoint(default, Win32.MONITOR_DEFAULTTOPRIMARY));

    public static MonitorInfo From(nint monitor)
    {
        var info = new MONITORINFO { CbSize = Win32.SizeOf<MONITORINFO>() };
        Win32.GetMonitorInfo(monitor, ref info);
        var dpi = Win32.GetDpiForMonitor(monitor, Win32.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0
            ? dpiX
            : (uint)ClockLayout.BaseDpi;
        return new MonitorInfo(monitor, Win32.ToPixelRect(info.RcMonitor), Win32.ToPixelRect(info.RcWork), dpi);
    }
}
