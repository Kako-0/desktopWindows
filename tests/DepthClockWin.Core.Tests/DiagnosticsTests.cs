using DepthClockWin.Core.Diagnostics;

namespace DepthClockWin.Core.Tests;

public sealed class ResourceMonitorTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 8, 0, 0);

    [Fact]
    public void CpuPercent_NormalizadoPelosNucleos() // NF-01: % da máquina, como no Gerenciador de Tarefas
    {
        var a = new ResourceSample(T0, TimeSpan.Zero, 0);
        var b = new ResourceSample(T0.AddMinutes(5), TimeSpan.FromMilliseconds(2400), 0);

        // 2,4 s de CPU em 5 min de 8 núcleos = 2400 / (300000 × 8) = 0,1%
        Assert.Equal(0.1, ResourceMonitor.CpuPercent(a, b, 8), 6);
    }

    [Fact]
    public void CpuPercent_SemTempoDecorrido_Zero() =>
        Assert.Equal(0, ResourceMonitor.CpuPercent(new(T0, TimeSpan.Zero, 0), new(T0, TimeSpan.FromSeconds(1), 0), 4));

    [Fact]
    public void Relatorio_UmaVezPorHora_ComAMediaDosUltimos5Min()
    {
        var monitor = new ResourceMonitor(processors: 1);
        var reports = new List<ResourceReport>();
        var cpu = TimeSpan.Zero;
        for (var minute = 0; minute <= 120; minute++)
        {
            // 1 s de CPU por minuto nos primeiros 55 min, depois 0,06 s por minuto.
            cpu += minute < 56 ? TimeSpan.FromSeconds(1) : TimeSpan.FromMilliseconds(60);
            if (monitor.Add(new ResourceSample(T0.AddMinutes(minute), cpu, 100 * 1024 * 1024)) is { } report)
            {
                reports.Add(report);
            }
        }

        Assert.Equal(2, reports.Count); // minutos 60 e 120
        Assert.Equal(ResourceMonitor.Window, reports[0].Window);
        Assert.Equal(0.1, reports[0].CpuPercent, 6); // 60 ms / 60 s: só a janela conta, não a hora toda
        Assert.False(reports[0].OverIdleLimits);
    }

    [Fact]
    public void Relatorio_AcimaDosLimitesDeRepouso()
    {
        Assert.True(new ResourceReport(0.2, ResourceMonitor.Window, 10).OverIdleLimits);
        Assert.True(new ResourceReport(0.01, ResourceMonitor.Window, ResourceLimits.IdleWorkingSetBytes + 1).OverIdleLimits);
    }

    [Fact]
    public void RelogioVoltando_RecomecaAJanela()
    {
        var monitor = new ResourceMonitor(1);
        for (var minute = 0; minute < 59; minute++)
        {
            Assert.Null(monitor.Add(new ResourceSample(T0.AddMinutes(minute), TimeSpan.Zero, 0)));
        }

        // O relógio voltou 2 h: nada de relatório com intervalo negativo; a contagem recomeça.
        Assert.Null(monitor.Add(new ResourceSample(T0.AddHours(-1), TimeSpan.Zero, 0)));
        Assert.Null(monitor.Add(new ResourceSample(T0.AddHours(-1).AddMinutes(1), TimeSpan.Zero, 0)));
    }

    [Fact]
    public void VoltaDaSuspensao_EsperaAJanelaEncher()
    {
        var monitor = new ResourceMonitor(1);
        monitor.Add(new ResourceSample(T0, TimeSpan.Zero, 0));

        // Uma única amostra 3 h depois: a anterior saiu da janela e não há história suficiente.
        Assert.Null(monitor.Add(new ResourceSample(T0.AddHours(3), TimeSpan.FromSeconds(5), 0)));
        Assert.Null(monitor.Add(new ResourceSample(T0.AddHours(3).AddMinutes(1), TimeSpan.FromSeconds(5), 0)));
        Assert.NotNull(monitor.Add(new ResourceSample(T0.AddHours(3).AddMinutes(3), TimeSpan.FromSeconds(5), 0)));
    }
}

public sealed class OverlayRecoveryPolicyTests
{
    private DateTime _now = new(2026, 12, 11, 8, 0, 0);

    [Fact]
    public void PrimeiraFalha_Recria_SegundaLogoDepois_Encerra() // NF-11
    {
        var policy = new OverlayRecoveryPolicy(() => _now);

        Assert.True(policy.ShouldRecover());
        _now += TimeSpan.FromSeconds(30);
        Assert.False(policy.ShouldRecover());
    }

    [Fact]
    public void RelogioRecriadoEstavel_DevolveATentativa()
    {
        var policy = new OverlayRecoveryPolicy(() => _now);
        Assert.True(policy.ShouldRecover());

        _now += OverlayRecoveryPolicy.StableAfter;
        Assert.True(policy.ShouldRecover());
    }
}

public sealed class BelowNormalTaskSchedulerTests
{
    [Fact]
    public void ParallelFor_RodaSoNasThreadsDoScheduler() // NF-08: nada no ThreadPool nem na thread que chamou
    {
        var scheduler = new Threading.BelowNormalTaskScheduler(3);
        var caller = Environment.CurrentManagedThreadId;
        var threads = new System.Collections.Concurrent.ConcurrentDictionary<int, (string? Name, ThreadPriority Priority)>();

        Parallel.For(0, 200, scheduler.ParallelOptions, _ =>
        {
            var t = Thread.CurrentThread;
            threads[t.ManagedThreadId] = (t.Name, t.Priority);
            Thread.SpinWait(1000);
        });

        Assert.DoesNotContain(caller, threads.Keys);
        Assert.All(threads.Values, t => Assert.StartsWith("DepthClockWin.Parallel", t.Name));
        Assert.InRange(threads.Count, 1, 3);
    }
}

public sealed class TranscodedWallpaperTests // F2-06
{
    private const string Original = @"J:\backup_pc\win\Saved Pictures\mountains_4k.jpg";

    private static byte[] Cache(string path, int padding = 40)
    {
        var header = new byte[Depth.TranscodedWallpaper.PathOffset];
        BitConverter.GetBytes(1956982).CopyTo(header, 4); // tamanho do original
        BitConverter.GetBytes(3840).CopyTo(header, 8);
        BitConverter.GetBytes(2160).CopyTo(header, 12);
        return [.. header, .. System.Text.Encoding.Unicode.GetBytes(path), .. new byte[padding]];
    }

    [Fact]
    public void LeOCaminhoDoOriginal() =>
        Assert.Equal(Original, Depth.TranscodedWallpaper.SourcePath(Cache(Original)));

    [Fact]
    public void CasaSemDiferenciarMaiusculas() =>
        Assert.True(Depth.TranscodedWallpaper.Matches(Cache(Original), Original.ToUpperInvariant()));

    [Fact]
    public void OutroWallpaper_NaoCasa() =>
        Assert.False(Depth.TranscodedWallpaper.Matches(Cache(Original), @"C:\Wallpapers\outro.jpg"));

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[] { 1, 2, 3 })]
    public void ValorInvalido_NaoCasa(byte[]? cache)
    {
        Assert.Null(Depth.TranscodedWallpaper.SourcePath(cache));
        Assert.False(Depth.TranscodedWallpaper.Matches(cache, Original));
    }

    [Fact]
    public void CaminhoVazio_NaoCasa() =>
        Assert.False(Depth.TranscodedWallpaper.Matches(Cache(""), ""));
}
