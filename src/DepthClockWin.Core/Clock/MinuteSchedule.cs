namespace DepthClockWin.Core.Clock;

/// <summary>
/// F1-20: o relógio redesenha na virada de cada minuto. O timer é reagendado a cada disparo para o
/// próximo minuto cheio (não um intervalo fixo de 60 s), então atrasos não se acumulam.
/// </summary>
public static class MinuteSchedule
{
    /// <summary>
    /// Folga somada ao atraso. Timers do Windows podem disparar alguns milissegundos antes do pedido;
    /// sem folga, o redesenho poderia acontecer ainda no minuto anterior.
    /// </summary>
    public static readonly TimeSpan DefaultMargin = TimeSpan.FromMilliseconds(100);

    /// <summary>Tempo até o próximo minuto cheio depois de <paramref name="now"/>, mais <paramref name="margin"/>.</summary>
    public static TimeSpan DelayUntilNextMinute(DateTime now, TimeSpan margin)
    {
        var intoMinute = TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute);
        return TimeSpan.FromMinutes(1) - intoMinute + margin;
    }

    /// <inheritdoc cref="DelayUntilNextMinute(DateTime, TimeSpan)"/>
    public static TimeSpan DelayUntilNextMinute(DateTime now) => DelayUntilNextMinute(now, DefaultMargin);
}
