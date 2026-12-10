using System.Diagnostics;
using static DepthClockWin.IntegrationTests.TestNative;

namespace DepthClockWin.IntegrationTests;

/// <summary>
/// Critério de aceite 5 da Fase 1: depois de matar e reiniciar o explorer.exe, o relógio volta em até 5 s.
/// Mata o shell do usuário; só roda com DEPTHCLOCK_INTEGRATION_EXPLORER=1.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class ExplorerRestartTests(AppFixture app)
{
    [Fact]
    public void C5_ReiniciarExplorer_RelogioVoltaEmAte5s()
    {
        Assert.SkipUnless(app.Enabled, "defina DEPTHCLOCK_INTEGRATION=1 para rodar no Windows real");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DEPTHCLOCK_INTEGRATION_EXPLORER") == "1",
            "defina DEPTHCLOCK_INTEGRATION_EXPLORER=1 para reiniciar o explorer.exe");
        Assert.NotEqual(0, app.FindOverlay());
        var (_, oldDefView) = FindDesktop();

        foreach (var explorer in Process.GetProcessesByName("explorer"))
        {
            explorer.Kill();
            explorer.WaitForExit(5000);
        }

        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });

        // O cronômetro começa quando o novo desktop existe: o tempo do próprio Explorer não conta.
        var newDesktop = Wait.Until(() => FindDesktop().DefView is var dv && dv != 0 && dv != oldDefView, TimeSpan.FromSeconds(30));
        Assert.True(newDesktop, "o Explorer não recriou o desktop em 30 s");
        var watch = Stopwatch.StartNew();

        var back = Wait.Until(() => app.FindOverlay() != 0, TimeSpan.FromSeconds(5));
        watch.Stop();

        Assert.True(back, "o relógio não voltou a ser filho do novo DefView em 5 s");
        Assert.True(watch.Elapsed <= TimeSpan.FromSeconds(5), $"levou {watch.Elapsed.TotalSeconds:F1} s");
    }
}
