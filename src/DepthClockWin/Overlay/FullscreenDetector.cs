using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Desktop;
using DepthClockWin.Native;

namespace DepthClockWin.Overlay;

/// <summary>
/// F1-30/F1-33: diz se o desktop do monitor alvo está coberto. Bloqueio de sessão, sessão
/// desconectada (troca rápida de usuário, NF-12) e monitor desligado chegam por mensagem e são
/// guardados aqui; o resto é consultado na hora.
/// </summary>
internal sealed class FullscreenDetector
{
    // Janelas do shell que cobrem a tela mas são o próprio desktop/barra de tarefas.
    private static readonly HashSet<string> ShellClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    public bool SessionLocked { get; set; }

    /// <summary>NF-12: a sessão saiu do console (outro usuário entrou) ou da conexão remota.</summary>
    public bool SessionDisconnected { get; set; }

    public bool DisplayOff { get; set; }

    /// <summary>Coberto só por eventos (não muda sem mensagem): não adianta consultar de novo.</summary>
    public bool CoveredByEvent => SessionLocked || SessionDisconnected || DisplayOff;

    /// <summary>Consulta o estado agora. <c>Why</c> descreve o que foi visto, para o log.</summary>
    public (bool Covered, string Why) Check(MonitorInfo monitor)
    {
        var state = QueryNotificationState();
        var (fg, fgClass, fgRect) = Foreground();
        var isApp = fgClass is not null && !ShellClasses.Contains(fgClass);
        var onTarget = isApp && Win32.MonitorFromWindow(fg, Win32.MONITOR_DEFAULTTONULL) == monitor.Handle;
        var covered = DesktopCoverage.IsCovered(new CoverageInputs(
            state, isApp ? fgRect : null, onTarget, monitor.Rect, SessionLocked || SessionDisconnected, DisplayOff));

        var why = $"notificação={state?.ToString() ?? "?"}, primeiro plano={fgClass ?? "nenhuma"}" +
            (fgRect is { } r ? $" [{r.X},{r.Y} {r.Width}x{r.Height}]" : "") +
            (onTarget ? " no monitor alvo" : "") +
            (SessionLocked ? ", sessão bloqueada" : "") + (SessionDisconnected ? ", sessão desconectada" : "") + (DisplayOff ? ", monitor desligado" : "");
        return (covered, why);
    }

    private static UserNotificationState? QueryNotificationState() =>
        Win32.SHQueryUserNotificationState(out var state) == 0 ? (UserNotificationState)state : null;

    private static (nint Handle, string? Class, PixelRect? Rect) Foreground()
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == 0)
        {
            return (0, null, null);
        }

        var cls = Win32.GetClassName(fg);
        return Win32.GetWindowRect(fg, out var rect) ? (fg, cls, Win32.ToPixelRect(rect)) : (fg, cls, null);
    }
}
