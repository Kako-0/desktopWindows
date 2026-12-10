using DepthClockWin.Core.Desktop;

namespace DepthClockWin.Core.Tests;

public sealed class AnchorRetryPolicyTests
{
    private DateTime _now = new(2026, 12, 9, 12, 0, 0);

    [Fact]
    public void TentaACada2sPorAte30s() // F1-04
    {
        var policy = new AnchorRetryPolicy(() => _now);
        policy.Start();

        var attempts = 1; // a primeira tentativa acontece no Start
        while (policy.ShouldRetry())
        {
            _now += AnchorRetryPolicy.Interval;
            attempts++;
        }

        Assert.Equal(16, attempts); // t = 0, 2, ..., 30 s
        Assert.False(policy.InProgress);
    }

    [Fact]
    public void Sucesso_EncerraARodada()
    {
        var policy = new AnchorRetryPolicy(() => _now);
        policy.Start();
        policy.Succeeded();

        Assert.False(policy.InProgress);
        Assert.False(policy.ShouldRetry());
    }

    [Fact]
    public void Recomecar_ZeraOPrazo()
    {
        var policy = new AnchorRetryPolicy(() => _now);
        policy.Start();
        _now += TimeSpan.FromSeconds(29);
        policy.Start();

        Assert.True(policy.ShouldRetry());
    }
}
