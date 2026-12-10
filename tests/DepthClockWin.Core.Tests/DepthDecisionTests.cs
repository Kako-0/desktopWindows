using DepthClockWin.Core.Depth;

namespace DepthClockWin.Core.Tests;

public sealed class DepthDecisionTests
{
    private static readonly DepthThresholds T = DepthThresholds.Default;

    [Theory]
    [InlineData(0.8, 0.3, DepthWinner.Subject)]
    [InlineData(0.3, 0.8, DepthWinner.Depth)]
    [InlineData(0.5, 0.5, DepthWinner.Subject)]
    public void Vencedor_EhOMaisConfiante(double cs, double cd, DepthWinner expected) =>
        Assert.Equal(expected, DepthDecision.ChooseWinner(cs, cd));

    [Fact]
    public void ConfiancaAbaixoDoMinimo_Desliga()
    {
        Assert.Equal(DepthOffReason.LowConfidence, DepthDecision.EvaluateConfidence(0.49, T));
        Assert.Null(DepthDecision.EvaluateConfidence(0.5, T));
    }

    [Theory]
    [InlineData(0.019, DepthOffReason.MaskTooSmall)]
    [InlineData(0.601, DepthOffReason.MaskTooLarge)]
    [InlineData(0.02, null)]
    [InlineData(0.60, null)]
    [InlineData(0.30, null)]
    public void Cobertura(double coverage, DepthOffReason? expected) =>
        Assert.Equal(expected, DepthDecision.EvaluatePlacement(coverage, minTimeOcclusion: null, T));

    [Fact]
    public void SemPositionAdvisor_RegraDeLegibilidadeIgnorada() =>
        Assert.Null(DepthDecision.EvaluatePlacement(0.3, minTimeOcclusion: null, T));

    [Fact]
    public void TodasAsPosicoesOcultas_Desliga()
    {
        Assert.Equal(DepthOffReason.NoReadablePosition, DepthDecision.EvaluatePlacement(0.3, 0.46, T));
        Assert.Null(DepthDecision.EvaluatePlacement(0.3, 0.45, T));
    }

    [Fact]
    public void LimiaresSaoCalibraveis()
    {
        var strict = T with { MinConfidence = 0.9, MaxCoverage = 0.3 };
        Assert.Equal(DepthOffReason.LowConfidence, DepthDecision.EvaluateConfidence(0.8, strict));
        Assert.Equal(DepthOffReason.MaskTooLarge, DepthDecision.EvaluatePlacement(0.4, null, strict));
    }

    [Fact]
    public void TodoMotivoTemCodigoEFrase()
    {
        foreach (var reason in Enum.GetValues<DepthOffReason>())
        {
            Assert.Matches("^[a-z-]+$", reason.Code());
            Assert.EndsWith(".", reason.Describe());
        }

        Assert.False(DepthOffReason.WallpaperUnreadable.ShowsNotice());
        Assert.True(DepthOffReason.LowConfidence.ShowsNotice());
    }
}
