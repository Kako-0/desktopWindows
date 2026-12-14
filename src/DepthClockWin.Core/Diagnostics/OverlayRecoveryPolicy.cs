namespace DepthClockWin.Core.Diagnostics;

/// <summary>
/// NF-11: depois de uma exceção não tratada na thread do overlay, o app recria o relógio uma vez; se
/// o relógio recriado falhar de novo, encerra. Um relógio recriado que roda <see cref="StableAfter"/>
/// sem falhar devolve a tentativa (uma falha isolada dias depois não derruba o app).
/// </summary>
public sealed class OverlayRecoveryPolicy
{
    public static readonly TimeSpan StableAfter = TimeSpan.FromMinutes(10);

    private readonly Func<DateTime> _now;
    private DateTime? _recoveredAt;

    public OverlayRecoveryPolicy(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    /// <summary>
    /// Chamado a cada falha: <c>true</c> = recriar o relógio; <c>false</c> = a recriação anterior não
    /// durou, encerrar.
    /// </summary>
    public bool ShouldRecover()
    {
        var now = _now();
        if (_recoveredAt is { } last && now - last < StableAfter)
        {
            return false;
        }

        _recoveredAt = now;
        return true;
    }
}
