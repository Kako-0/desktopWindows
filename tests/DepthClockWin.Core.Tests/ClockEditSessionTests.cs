using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;

namespace DepthClockWin.Core.Tests;

public sealed class ClockEditSessionTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1032); // barra de tarefas embaixo

    // Caixa de 400×200 na escala 1, proporcional à escala.
    private static (int, int) Box(double scale) => ((int)Math.Round(400 * scale), (int)Math.Round(200 * scale));

    private static ClockEditSession New(int x = 100, int y = 100, double scale = 1.0) =>
        new(Monitor, WorkArea, Box, x, y, scale);

    [Fact]
    public void MoveBy_SetasMovemUmPixel() // F3-04
    {
        var session = New();

        Assert.True(session.MoveBy(1, 0));
        Assert.True(session.MoveBy(0, -ClockEditSession.LargeStep));
        Assert.Equal((101, 90), (session.X, session.Y));
        Assert.True(session.Changed);
    }

    [Fact]
    public void MoveTo_NaoSaiDaAreaDeTrabalho() // F3-06, critério 4
    {
        var session = New();

        session.MoveTo(-500, -500);
        Assert.Equal((8, 8), (session.X, session.Y));

        session.MoveTo(5000, 5000);
        Assert.Equal((1920 - 8 - 400, 1032 - 8 - 200), (session.X, session.Y)); // não cobre a barra de tarefas
        Assert.False(session.MoveBy(1, 1));
    }

    [Fact]
    public void ScaleBy_PassosDe5PorCento_MantemOCentro()
    {
        var session = New(x: 500, y: 400);

        Assert.True(session.ScaleBy(2));
        Assert.Equal(1.10, session.Scale, 6);
        Assert.Equal((440, 220), (session.Width, session.Height));
        Assert.Equal((480, 390), (session.X, session.Y)); // centro (700, 500) mantido
    }

    [Fact]
    public void ScaleBy_LimitadaEntre50E300PorCento() // F3-05
    {
        var session = New(x: 8, y: 8);
        for (var i = 0; i < 100; i++)
        {
            session.ScaleBy(-1);
        }

        Assert.Equal(0.5, session.Scale);
        Assert.False(session.ScaleBy(-1));

        for (var i = 0; i < 100; i++)
        {
            session.ScaleBy(1);
        }

        Assert.Equal(3.0, session.Scale);
        Assert.Equal((1200, 600), (session.Width, session.Height));
        Assert.True(WorkArea.Contains(session.Box));
    }

    [Fact]
    public void ScaleBy_SemAcumularErro()
    {
        var session = New();
        for (var i = 0; i < 7; i++)
        {
            session.ScaleBy(1);
        }

        for (var i = 0; i < 7; i++)
        {
            session.ScaleBy(-1);
        }

        Assert.Equal(1.0, session.Scale);
    }

    [Fact]
    public void ScaleTo_VoltaPara100PorCento_MantendoOCentroELimites() // F3-04, F3-05
    {
        var session = New(x: 500, y: 300, scale: 1.5);
        var center = (session.X + (session.Width / 2), session.Y + (session.Height / 2));

        Assert.True(session.ScaleTo(1.0));
        Assert.Equal((400, 200), (session.Width, session.Height));
        Assert.Equal(center, (session.X + (session.Width / 2), session.Y + (session.Height / 2)));
        Assert.False(session.ScaleTo(1.0));

        session.ScaleTo(10);
        Assert.Equal(ClockEditSession.MaxScale, session.Scale);
        Assert.False(session.CanScaleUp);
        Assert.True(session.CanScaleDown);

        session.ScaleTo(0);
        Assert.Equal(ClockEditSession.MinScale, session.Scale);
        Assert.False(session.CanScaleDown);
    }

    [Fact]
    public void ResizeFromCorner_CantoOpostoFicaFixo()
    {
        var session = New(x: 500, y: 300);
        var anchor = session.AnchorFor(BoxCorner.TopLeft);
        Assert.Equal((900, 500), anchor);

        // Puxa a alça de cima/esquerda para fora: 600×300 → escala 1,5.
        Assert.True(session.ResizeFromCorner(BoxCorner.TopLeft, anchor, 300, 200));
        Assert.Equal(1.5, session.Scale);
        Assert.Equal(new PixelRect(300, 200, 600, 300), session.Box);

        // Vale o eixo que pede a caixa maior.
        anchor = session.AnchorFor(BoxCorner.BottomRight);
        Assert.Equal((300, 200), anchor);
        Assert.True(session.ResizeFromCorner(BoxCorner.BottomRight, anchor, 300 + 480, 200 + 10));
        Assert.Equal(1.2, session.Scale);
        Assert.Equal(new PixelRect(300, 200, 480, 240), session.Box);
    }

    [Fact]
    public void ResizeFromCorner_LimitesDeEscalaEAreaDeTrabalho() // F3-05, F3-06
    {
        var session = New(x: 100, y: 100);

        var anchor = session.AnchorFor(BoxCorner.BottomRight);
        session.ResizeFromCorner(BoxCorner.BottomRight, anchor, anchor.X + 1, anchor.Y + 1);
        Assert.Equal(ClockEditSession.MinScale, session.Scale);

        anchor = session.AnchorFor(BoxCorner.TopLeft);
        session.ResizeFromCorner(BoxCorner.TopLeft, anchor, -5000, -5000);
        Assert.Equal(ClockEditSession.MaxScale, session.Scale);
        Assert.Equal((8, 8), (session.X, session.Y)); // não sai da área de trabalho
    }

    [Fact]
    public void Construtor_EscalaForaDosLimites_EhAjustada()
    {
        Assert.Equal(3.0, New(scale: 9).Scale);
        Assert.Equal(0.5, New(scale: 0.1).Scale);
        Assert.Equal(1.0, New(scale: double.NaN).Scale);
    }

    [Fact]
    public void RelativePosition_RelativaAoMonitor() // F3-20
    {
        var monitor = new PixelRect(1920, 0, 2560, 1440);
        var session = new ClockEditSession(monitor, monitor, Box, 1920 + 256, 144, 1.0);

        Assert.Equal((0.1, 0.1), session.RelativePosition);
    }
}

public sealed class OcclusionTests
{
    [Fact]
    public void MeanInBox_MediaDoAlfaNaCaixa() // F3-08
    {
        var plane = new byte[10 * 10];
        for (var y = 0; y < 10; y++)
        {
            for (var x = 5; x < 10; x++)
            {
                plane[(y * 10) + x] = 255;
            }
        }

        Assert.Equal(0.5, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(0, 0, 10, 10)), 6);
        Assert.Equal(1.0, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(5, 2, 5, 3)), 6);
        Assert.Equal(0.0, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(0, 0, 5, 10)), 6);
    }

    [Fact]
    public void MeanInBox_ParteForaDoPlanoContaComoZero()
    {
        var plane = Enumerable.Repeat((byte)255, 100).ToArray();

        Assert.Equal(0.25, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(5, 5, 10, 10)), 6);
        Assert.Equal(0.0, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(20, 20, 4, 4)), 6);
        Assert.Equal(0.0, MaskOps.MeanInBox(plane, 10, 10, new PixelRect(0, 0, 0, 4)), 6);
    }
}
