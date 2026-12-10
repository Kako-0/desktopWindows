using System.Diagnostics;

namespace DepthClockWin.IntegrationTests;

/// <summary>Sobe o DepthClockWin real com <c>--probe</c> e encerra com WM_CLOSE (saída limpa, F1-07).</summary>
public sealed class AppFixture : IDisposable
{
    public const string OverlayClass = "DepthClockWin.Overlay";
    public const string HostClass = "DepthClockWin.Host";
    public const string EditorClass = "DepthClockWin.Editor";
    public const uint WmAppOpenEditor = 0x8000 + 4; // DesktopClock.WmAppOpenEditor
    public const int ProbeBandHeight = 24; // ClockRenderer.ProbeBandHeight

    private readonly Process? _process;

    public AppFixture()
    {
        Enabled = Environment.GetEnvironmentVariable("DEPTHCLOCK_INTEGRATION") == "1";
        if (!Enabled)
        {
            return;
        }

        // Mesmo modo de DPI do app: coordenadas físicas em GetWindowRect/GetPixel.
        TestNative.SetProcessDpiAwarenessContext(-4);

        if (Process.GetProcessesByName("DepthClockWin").Length > 0)
        {
            throw new InvalidOperationException("O DepthClockWin já está rodando; feche-o antes dos testes de integração.");
        }

        StartedAt = DateTime.Now;
        _process = Process.Start(new ProcessStartInfo(ExePath(), "--probe") { UseShellExecute = false })
            ?? throw new InvalidOperationException("não foi possível iniciar o DepthClockWin");

        if (!Wait.Until(() => FindOverlay() != 0, TimeSpan.FromSeconds(10)))
        {
            throw new InvalidOperationException("o relógio não apareceu como filho do DefView em 10 s");
        }

        Thread.Sleep(500); // primeiro quadro
    }

    public bool Enabled { get; }

    public int ProcessId => _process!.Id;

    public DateTime StartedAt { get; }

    /// <summary>Janela do relógio filha do DefView atual; 0 se não houver.</summary>
    public nint FindOverlay()
    {
        var (_, defView) = TestNative.FindDesktop();
        return defView == 0 ? 0 : TestNative.FindOwnedWindow(defView, OverlayClass, _process!.Id);
    }

    /// <summary>Janela oculta do host (recebe broadcasts, timers e o callback da bandeja).</summary>
    public nint FindHost() => TestNative.FindOwnedWindow(0, HostClass, _process!.Id);

    /// <summary>Janela do Modo Edição (top-level); 0 se fechada.</summary>
    public nint FindEditor() => TestNative.FindOwnedWindow(0, EditorClass, _process!.Id);

    public static string ExePath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("DEPTHCLOCK_EXE");
        if (!string.IsNullOrEmpty(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DepthClockWin.sln")))
            {
                var bin = Path.Combine(dir.FullName, "src", "DepthClockWin", "bin");
                var exe = Directory.EnumerateFiles(bin, "DepthClockWin.exe", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (exe is not null)
                {
                    return exe;
                }
            }
        }

        throw new FileNotFoundException("DepthClockWin.exe não encontrado; defina DEPTHCLOCK_EXE");
    }

    public void Dispose()
    {
        if (_process is null)
        {
            return;
        }

        if (!_process.HasExited)
        {
            var host = TestNative.FindOwnedWindow(0, HostClass, _process.Id);
            if (host != 0)
            {
                TestNative.PostMessage(host, TestNative.WM_CLOSE, 0, 0);
            }

            if (!_process.WaitForExit(5000))
            {
                _process.Kill();
            }
        }

        _process.Dispose();
    }
}

[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<AppFixture>
{
    public const string Name = "DepthClockWin real";
}

internal static class Wait
{
    public static bool Until(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return condition();
    }
}
