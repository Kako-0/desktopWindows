namespace DepthClockWin.Core.Diagnostics;

/// <summary>Leitura do processo num instante: tempo total de CPU (todas as threads) e working set.</summary>
public readonly record struct ResourceSample(DateTime Time, TimeSpan CpuTime, long WorkingSetBytes);

/// <summary>Relatório periódico: CPU média na janela, em % da máquina (todos os núcleos = 100%).</summary>
public sealed record ResourceReport(double CpuPercent, TimeSpan Window, long WorkingSetBytes)
{
    /// <summary>NF-01 e NF-03 valem só em repouso; quem chama decide se o período foi de repouso.</summary>
    public bool OverIdleLimits =>
        CpuPercent > ResourceLimits.IdleCpuPercent || WorkingSetBytes > ResourceLimits.IdleWorkingSetBytes;
}

/// <summary>
/// NF-01/NF-03: recebe uma amostra por minuto e, a cada <see cref="ReportEvery"/>, devolve a CPU média
/// dos últimos <see cref="Window"/> e o working set atual, para o log. Não lê nada sozinho: as
/// amostras vêm de quem chama, o que mantém a conta testável.
/// </summary>
public sealed class ResourceMonitor
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ReportEvery = TimeSpan.FromHours(1);

    private readonly int _processors;
    private readonly Queue<ResourceSample> _samples = new();
    private DateTime? _lastReport;

    public ResourceMonitor(int processors) => _processors = Math.Max(1, processors);

    /// <summary>Guarda a amostra; devolve um relatório quando chega a hora de registrar.</summary>
    public ResourceReport? Add(ResourceSample sample)
    {
        // Relógio voltou (troca de hora, fuso): recomeça a janela.
        if (_samples.Count > 0 && sample.Time < _samples.Last().Time)
        {
            _samples.Clear();
            _lastReport = null;
        }

        _samples.Enqueue(sample);
        while (_samples.Count > 1 && sample.Time - _samples.Peek().Time > Window)
        {
            _samples.Dequeue();
        }

        _lastReport ??= sample.Time;
        if (sample.Time - _lastReport < ReportEvery)
        {
            return null;
        }

        var oldest = _samples.Peek();
        if (sample.Time - oldest.Time < Window / 2)
        {
            return null; // pouca história (acabou de voltar da suspensão): espera a janela encher
        }

        _lastReport = sample.Time;
        return new ResourceReport(CpuPercent(oldest, sample, _processors), sample.Time - oldest.Time, sample.WorkingSetBytes);
    }

    /// <summary>CPU usada entre duas amostras, em % da máquina inteira.</summary>
    public static double CpuPercent(ResourceSample from, ResourceSample to, int processors)
    {
        var wall = (to.Time - from.Time).TotalMilliseconds * Math.Max(1, processors);
        if (wall <= 0)
        {
            return 0;
        }

        var cpu = Math.Max(0, (to.CpuTime - from.CpuTime).TotalMilliseconds);
        return cpu / wall * 100;
    }
}
