using DepthClockWin.Core.Depth;

namespace DepthClockWin.Core.Tests;

public sealed class DepthAnalysisTests
{
    private static FloatMap Map(int w, int h, Func<int, int, float> f)
    {
        var map = new FloatMap(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                map[x, y] = f(x, y);
            }
        }

        return map;
    }

    private static bool InCircle(int x, int y, int cx, int cy, int r) => ((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r;

    [Fact]
    public void SujeitoClaro_VenceEGeraMascaraNoTamanhoPedido()
    {
        var subject = Map(64, 64, (x, y) => InCircle(x, y, 32, 32, 16) ? 1f : 0f);
        var depth = Map(56, 42, (x, _) => x / 55f); // sem primeiro plano

        var result = DepthAnalysis.Analyze(subject, depth, 400, 300, DepthThresholds.Default);

        Assert.Equal(DepthWinner.Subject, result.Winner);
        Assert.Null(result.OffReason);
        Assert.NotNull(result.Mask);
        Assert.Equal((400, 300), (result.Mask.Width, result.Mask.Height));
        Assert.Equal(255, result.Mask[200, 150]);  // centro do disco
        Assert.Equal(0, result.Mask[10, 10]);       // fundo
    }

    [Fact]
    public void ProfundidadeClara_VenceQuandoOSujeitoEhIndeciso()
    {
        var subject = Map(64, 64, (_, _) => 0.5f);
        var depth = Map(56, 42, (x, y) => InCircle(x, y, 28, 21, 10) ? 5f : 1f); // escala arbitrária

        var result = DepthAnalysis.Analyze(subject, depth, 112, 84, DepthThresholds.Default);

        Assert.Equal(DepthWinner.Depth, result.Winner);
        Assert.NotNull(result.Mask);
        Assert.Equal(255, result.Mask[56, 42]);
        Assert.Equal(0, result.Mask[2, 2]);
    }

    [Fact]
    public void NenhumConfiavel_DesligaSemMascara()
    {
        var subject = Map(64, 64, (_, _) => 0.5f);
        var depth = Map(56, 42, (x, _) => x / 55f);

        var result = DepthAnalysis.Analyze(subject, depth, 100, 100, DepthThresholds.Default);

        Assert.Equal(DepthOffReason.LowConfidence, result.OffReason);
        Assert.Null(result.Mask);
    }

    [Fact]
    public void SaidaEmLogits_PassaPelaSigmoide()
    {
        var logits = Map(4, 1, (x, _) => x == 0 ? -10f : 10f);

        var alpha = DepthAnalysis.ToAlpha(logits);

        Assert.True(alpha[0, 0] < 0.001f);
        Assert.True(alpha[1, 0] > 0.999f);
    }

    [Fact]
    public void Feather_SuavizaABorda()
    {
        var step = Map(20, 1, (x, _) => x < 10 ? 0f : 1f);

        var soft = MaskOps.Feather(step, 1);

        Assert.Equal(0f, soft[0, 0], 5);
        Assert.Equal(1f, soft[19, 0], 5);
        Assert.InRange(soft[9, 0], 0.05f, 0.5f);
        Assert.InRange(soft[10, 0], 0.5f, 0.95f);
    }

    [Theory]
    [InlineData(3840, 2160, 3840, 2160)]
    [InlineData(8000, 4500, 4096, 2304)]
    [InlineData(3000, 6000, 2048, 4096)]
    public void TamanhoDaMascara_LimitadoA4096(int w, int h, int ew, int eh) =>
        Assert.Equal((ew, eh), MaskOps.FitWithin(w, h));
}
