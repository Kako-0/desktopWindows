using DepthClockWin.Core.Logging;

namespace DepthClockWin.Core.Tests;

public sealed class FileLogTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Format_UmaLinhaComHorarioNivelEComponente()
    {
        var line = FileLog.Format(
            new DateTime(2026, 12, 9, 7, 5, 3, 42), LogLevel.Warn, "Anchor", "linha1\nlinha2",
            new InvalidOperationException("falhou\r\naqui"));

        Assert.Equal("2026-12-09 07:05:03.042 WARN  [Anchor] linha1 linha2 | InvalidOperationException: falhou  aqui", line);
    }

    [Fact]
    public void Write_GravaNoArquivoDoDia()
    {
        var now = new DateTime(2026, 12, 9, 10, 0, 0);
        using (var log = new FileLog(_dir.Path, () => now))
        {
            log.Info("App", "um");
            log.Error("App", "dois");
        }

        var lines = File.ReadAllLines(_dir.File("depthclock-20261209.log"));
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("INFO  [App] um", lines[0]);
        Assert.EndsWith("ERROR [App] dois", lines[1]);
    }

    [Fact]
    public void Prune_MantemSeteDias()
    {
        var today = new DateOnly(2026, 12, 9);
        for (var i = 0; i < 10; i++)
        {
            File.WriteAllText(_dir.File(FileLog.FileNameFor(today.AddDays(-i))), "x");
        }
        File.WriteAllText(_dir.File("depthclock-lixo.log"), "x");

        FileLog.Prune(_dir.Path, today);

        var kept = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(
            [
                "depthclock-20261203.log", "depthclock-20261204.log", "depthclock-20261205.log",
                "depthclock-20261206.log", "depthclock-20261207.log", "depthclock-20261208.log",
                "depthclock-20261209.log", "depthclock-lixo.log",
            ],
            kept);
    }
}
