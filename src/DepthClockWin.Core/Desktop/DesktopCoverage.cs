using DepthClockWin.Core.Clock;

namespace DepthClockWin.Core.Desktop;

/// <summary><c>QUERY_USER_NOTIFICATION_STATE</c> (shellapi.h).</summary>
public enum UserNotificationState
{
    NotPresent = 1,
    Busy = 2,
    RunningD3DFullScreen = 3,
    PresentationMode = 4,
    AcceptsNotifications = 5,
    QuietTime = 6,
    App = 7,
}

/// <summary>Tudo o que decide se o desktop do monitor alvo está coberto, num instante.</summary>
/// <param name="ForegroundWindow">Retângulo da janela em primeiro plano; <c>null</c> se não houver ou se for o próprio shell.</param>
/// <param name="ForegroundOnTargetMonitor">A janela em primeiro plano (que não é do shell) está no monitor alvo.</param>
public readonly record struct CoverageInputs(
    UserNotificationState? NotificationState,
    PixelRect? ForegroundWindow,
    bool ForegroundOnTargetMonitor,
    PixelRect Monitor,
    bool SessionLocked,
    bool DisplayOff);

/// <summary>F1-30/F1-33: quando o desktop está coberto, o redesenho é pulado.</summary>
public static class DesktopCoverage
{
    /// <remarks>
    /// <c>SHQueryUserNotificationState</c> é global: <c>Busy</c>/<c>RunningD3DFullScreen</c> não dizem
    /// em qual monitor está a tela cheia. Como esses estados seguem a janela em primeiro plano, eles só
    /// contam quando ela está no monitor alvo — senão uma tela cheia no outro monitor congelaria o
    /// relógio. O modo apresentação é uma escolha do usuário e vale para todos os monitores.
    /// </remarks>
    public static bool IsCovered(in CoverageInputs inputs) =>
        inputs.SessionLocked
        || inputs.DisplayOff
        || inputs.NotificationState is UserNotificationState.PresentationMode
        || (inputs.ForegroundOnTargetMonitor
            && inputs.NotificationState is UserNotificationState.Busy or UserNotificationState.RunningD3DFullScreen)
        || (inputs.ForegroundWindow is { } fg && fg.Contains(inputs.Monitor));
}
