using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Desktop;

namespace DepthClockWin.Core.Tests;

public sealed class DesktopCoverageTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    private static CoverageInputs Visible() =>
        new(UserNotificationState.AcceptsNotifications, null, ForegroundOnTargetMonitor: false, Monitor,
            SessionLocked: false, DisplayOff: false);

    [Fact]
    public void Visivel_NaoCoberto() => Assert.False(DesktopCoverage.IsCovered(Visible()));

    [Theory]
    [InlineData(UserNotificationState.Busy)]
    [InlineData(UserNotificationState.RunningD3DFullScreen)]
    [InlineData(UserNotificationState.PresentationMode)]
    public void EstadoOcupado_ComPrimeiroPlanoNoMonitorAlvo_Coberto(UserNotificationState state) =>
        Assert.True(DesktopCoverage.IsCovered(Visible() with { NotificationState = state, ForegroundOnTargetMonitor = true }));

    [Theory]
    [InlineData(UserNotificationState.Busy)]
    [InlineData(UserNotificationState.RunningD3DFullScreen)]
    public void TelaCheiaEmOutroMonitor_NaoCoberto(UserNotificationState state) =>
        Assert.False(DesktopCoverage.IsCovered(Visible() with { NotificationState = state, ForegroundOnTargetMonitor = false }));

    [Fact]
    public void ModoApresentacao_ValeParaTodosOsMonitores() =>
        Assert.True(DesktopCoverage.IsCovered(Visible() with
        {
            NotificationState = UserNotificationState.PresentationMode, ForegroundOnTargetMonitor = false,
        }));

    [Theory]
    [InlineData(UserNotificationState.QuietTime)]
    [InlineData(UserNotificationState.App)]
    [InlineData(UserNotificationState.NotPresent)]
    public void OutrosEstados_NaoCoberto(UserNotificationState state) =>
        Assert.False(DesktopCoverage.IsCovered(Visible() with { NotificationState = state }));

    [Fact]
    public void JanelaEmPrimeiroPlanoCobreOMonitor_Coberto()
    {
        // Janela maximizada sem borda costuma passar alguns pixels da tela.
        var fg = new PixelRect(-8, -8, 1936, 1096);

        Assert.True(DesktopCoverage.IsCovered(Visible() with { ForegroundWindow = fg }));
    }

    [Fact]
    public void JanelaQueNaoCobreTudo_NaoCoberto()
    {
        var maximized = new PixelRect(0, 0, 1920, 1032); // acima da barra de tarefas
        var otherMonitor = new PixelRect(1920, 0, 1920, 1080);

        Assert.False(DesktopCoverage.IsCovered(Visible() with { ForegroundWindow = maximized }));
        Assert.False(DesktopCoverage.IsCovered(Visible() with { ForegroundWindow = otherMonitor }));
    }

    [Fact]
    public void SessaoBloqueadaOuMonitorDesligado_Coberto() // F1-33
    {
        Assert.True(DesktopCoverage.IsCovered(Visible() with { SessionLocked = true }));
        Assert.True(DesktopCoverage.IsCovered(Visible() with { DisplayOff = true }));
    }
}
