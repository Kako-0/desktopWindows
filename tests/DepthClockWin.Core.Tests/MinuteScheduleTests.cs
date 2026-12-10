using DepthClockWin.Core.Clock;

namespace DepthClockWin.Core.Tests;

public sealed class MinuteScheduleTests
{
    [Theory]
    [InlineData(0, 0, 60_000)]
    [InlineData(0, 1, 59_999)]
    [InlineData(30, 0, 30_000)]
    [InlineData(59, 999, 1)]
    public void DelayUntilNextMinute_SemFolga_ChegaNoMinutoCheio(int second, int millisecond, int expectedMs)
    {
        var now = new DateTime(2026, 12, 9, 10, 15, second, millisecond);

        var delay = MinuteSchedule.DelayUntilNextMinute(now, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), delay);
        Assert.Equal(new DateTime(2026, 12, 9, 10, 16, 0), now + delay);
    }

    [Fact]
    public void DelayUntilNextMinute_ComFolgaPadrao_DisparaLogoDepoisDaVirada()
    {
        var now = new DateTime(2026, 12, 9, 23, 59, 45);

        var fireAt = now + MinuteSchedule.DelayUntilNextMinute(now);

        Assert.Equal(new DateTime(2026, 12, 10, 0, 0, 0), fireAt.AddTicks(-(fireAt.Ticks % TimeSpan.TicksPerMinute)));
        Assert.True(fireAt - new DateTime(2026, 12, 10, 0, 0, 0) < TimeSpan.FromSeconds(1)); // F1-20
    }
}
