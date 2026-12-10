using DepthClockWin.Core.Clock;

namespace DepthClockWin.Core.Tests;

public sealed class ClockPlacementTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1032); // barra de tarefas embaixo

    [Fact]
    public void Resolve_SemPosicaoSalva_CantoSuperiorEsquerdoCom5PorCento() // F3-22
    {
        var (x, y) = ClockPlacement.Resolve(Monitor, WorkArea, 420, 180, null, null);

        Assert.Equal(96, x); // 5% de 1920
        Assert.Equal(54, y); // 5% de 1080
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080)]
    [InlineData(1920, -200, 2560, 1440)]
    [InlineData(-3840, 0, 3840, 2160)]
    [InlineData(0, 0, 1366, 768)]
    public void ToRelative_IdaEVolta_DaOMesmoPixel(int mx, int my, int mw, int mh) // critério 1
    {
        var monitor = new PixelRect(mx, my, mw, mh);
        for (var dx = 8; dx < mw - 500; dx += 37)
        {
            for (var dy = 8; dy < mh - 300; dy += 53)
            {
                var (rx, ry) = ClockPlacement.ToRelative(monitor, mx + dx, my + dy);
                var json = System.Text.Json.JsonSerializer.Serialize(new[] { rx, ry });
                var back = System.Text.Json.JsonSerializer.Deserialize<double[]>(json)!;

                Assert.Equal((mx + dx, my + dy), ClockPlacement.Resolve(monitor, monitor, 400, 200, back[0], back[1]));
            }
        }
    }

    [Fact]
    public void Resolve_PosicaoRelativa_UsaOMonitor()
    {
        var monitor = new PixelRect(1920, -200, 2560, 1440); // segundo monitor, acima/à direita
        var work = monitor;

        var (x, y) = ClockPlacement.Resolve(monitor, work, 400, 200, 0.25, 0.5);

        Assert.Equal(1920 + 640, x);
        Assert.Equal(-200 + 720, y);
    }

    [Fact]
    public void Resolve_ForaDaAreaDeTrabalho_Encosta()
    {
        var (x, y) = ClockPlacement.Resolve(Monitor, WorkArea, 400, 200, 1.0, 1.0);

        Assert.Equal(1920 - 8 - 400, x);
        Assert.Equal(1032 - 8 - 200, y);

        (x, y) = ClockPlacement.Resolve(Monitor, WorkArea, 400, 200, 0.0, 0.0);
        Assert.Equal((8, 8), (x, y));
    }

    [Fact]
    public void Resolve_CaixaMaiorQueAArea_NaoLanca()
    {
        var (x, y) = ClockPlacement.Resolve(Monitor, WorkArea, 3000, 2000, null, null);

        Assert.Equal((8, 8), (x, y));
    }
}
