namespace DepthClockWin.Core.Desktop;

/// <summary>
/// F1-04: se o <c>DefView</c> não for encontrado, procura de novo a cada <see cref="Interval"/>
/// por até <see cref="Timeout"/>; depois disso, desiste e registra erro.
/// </summary>
public sealed class AnchorRetryPolicy
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Func<DateTime> _now;
    private DateTime? _startedAt;

    public AnchorRetryPolicy(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

    public bool InProgress => _startedAt is not null;

    /// <summary>Começa (ou recomeça) uma rodada de tentativas.</summary>
    public void Start() => _startedAt = _now();

    /// <summary>Ancoragem conseguida: encerra a rodada.</summary>
    public void Succeeded() => _startedAt = null;

    /// <summary>
    /// Depois de uma tentativa que falhou: <c>true</c> se deve tentar de novo em <see cref="Interval"/>;
    /// <c>false</c> se o prazo acabou (a rodada é encerrada).
    /// </summary>
    public bool ShouldRetry()
    {
        if (_startedAt is not { } started)
        {
            return false;
        }

        if (_now() - started + Interval <= Timeout)
        {
            return true;
        }

        _startedAt = null;
        return false;
    }
}
