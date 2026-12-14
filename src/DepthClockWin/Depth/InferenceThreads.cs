using System.ComponentModel;
using System.Diagnostics;

namespace DepthClockWin.Depth;

/// <summary>
/// NF-08: a inferência roda abaixo do normal. A thread que chama o ONNX Runtime já é <c>BelowNormal</c>,
/// mas o trabalho pesado é feito pelo pool de threads nativo do ONNX Runtime, criado junto com a
/// sessão e com prioridade normal; a API não tem opção de prioridade. Por isso o app fotografa as
/// threads do processo antes de criar a sessão e baixa a prioridade das que apareceram depois.
/// </summary>
internal static class InferenceThreads
{
    /// <summary>Ids das threads do processo agora.</summary>
    public static HashSet<int> Snapshot()
    {
        using var process = Process.GetCurrentProcess();
        var ids = new HashSet<int>();
        foreach (ProcessThread thread in process.Threads)
        {
            ids.Add(thread.Id);
            thread.Dispose();
        }

        return ids;
    }

    /// <summary>Baixa para "abaixo do normal" as threads que não estavam em <paramref name="before"/>. Devolve quantas.</summary>
    public static int LowerNew(HashSet<int> before)
    {
        using var process = Process.GetCurrentProcess();
        var lowered = 0;
        foreach (ProcessThread thread in process.Threads)
        {
            using (thread)
            {
                if (before.Contains(thread.Id))
                {
                    continue;
                }

                try
                {
                    thread.PriorityLevel = ThreadPriorityLevel.BelowNormal;
                    lowered++;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // A thread terminou entre a listagem e o ajuste: nada a fazer.
                }
            }
        }

        return lowered;
    }
}
