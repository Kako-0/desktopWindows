using System.Collections.Concurrent;

namespace DepthClockWin.Core.Threading;

/// <summary>
/// NF-08: scheduler com threads próprias em prioridade abaixo do normal, para o trabalho paralelo do
/// pós-processamento da máscara. O <c>Parallel.For</c> padrão usa o ThreadPool do .NET, cujas
/// threads têm prioridade normal. As threads nascem no primeiro uso e ficam bloqueadas sem custo de
/// CPU quando não há trabalho.
/// </summary>
public sealed class BelowNormalTaskScheduler : TaskScheduler
{
    /// <summary>Metade dos núcleos, como o pool do ONNX Runtime (a outra metade fica para o desktop).</summary>
    public static BelowNormalTaskScheduler Shared { get; } = new(Math.Max(1, Environment.ProcessorCount / 2));

    private readonly BlockingCollection<Task> _queue = new();
    private readonly int _threads;
    private readonly Lock _gate = new();
    private bool _started;

    [ThreadStatic]
    private static bool t_isWorker;

    public BelowNormalTaskScheduler(int threads) => _threads = Math.Max(1, threads);

    public override int MaximumConcurrencyLevel => _threads;

    /// <summary>Opções para <c>Parallel.For</c>: roda nas threads deste scheduler (e na thread que chamou).</summary>
    public ParallelOptions ParallelOptions => new() { TaskScheduler = this, MaxDegreeOfParallelism = _threads };

    protected override void QueueTask(Task task)
    {
        EnsureStarted();
        _queue.Add(task);
    }

    // Só executa direto se já estiver numa thread do scheduler: senão herdaria a prioridade de quem chamou.
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) =>
        t_isWorker && !taskWasPreviouslyQueued && TryExecuteTask(task);

    protected override IEnumerable<Task> GetScheduledTasks() => _queue.ToArray();

    private void EnsureStarted()
    {
        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            for (var i = 0; i < _threads; i++)
            {
                new Thread(Work)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = $"DepthClockWin.Parallel{i}",
                }.Start();
            }
        }
    }

    private void Work()
    {
        t_isWorker = true;
        foreach (var task in _queue.GetConsumingEnumerable())
        {
            TryExecuteTask(task);
        }
    }
}
