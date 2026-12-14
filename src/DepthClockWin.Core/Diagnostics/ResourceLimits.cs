namespace DepthClockWin.Core.Diagnostics;

/// <summary>Metas de desempenho e recursos da spec 06. O app só mede e registra no log; nada é cortado.</summary>
public static class ResourceLimits
{
    /// <summary>NF-01: CPU média em repouso (média de 5 min, desktop visível), em % da máquina.</summary>
    public const double IdleCpuPercent = 0.1;

    /// <summary>NF-02: inferência completa (2 modelos + pós-processamento).</summary>
    public static readonly TimeSpan Inference = TimeSpan.FromSeconds(15);

    /// <summary>NF-03: working set em repouso, depois da inferência.</summary>
    public const long IdleWorkingSetBytes = 120L * 1024 * 1024;

    /// <summary>NF-04: pico de memória durante a inferência.</summary>
    public const long PeakWorkingSetBytes = 1536L * 1024 * 1024;

    /// <summary>NF-05: redesenho do minuto (texto + recorte em cache).</summary>
    public static readonly TimeSpan MinuteRedraw = TimeSpan.FromMilliseconds(16);

    /// <summary>NF-06: da inicialização ao relógio visível.</summary>
    public static readonly TimeSpan StartupToClock = TimeSpan.FromSeconds(2);

    /// <summary>NF-07: tempo máximo de uma mensagem na thread do overlay.</summary>
    public static readonly TimeSpan OverlayBlock = TimeSpan.FromMilliseconds(50);

    public static string Megabytes(long bytes) => $"{bytes / (1024.0 * 1024.0):F0} MB";
}
