using static DepthClockWin.IntegrationTests.TestNative;

namespace DepthClockWin.IntegrationTests;

/// <summary>Critérios de aceite automatizados 1 a 4 da Fase 1 (specs/02-fase1-ancoragem.md).</summary>
[Collection(AppCollection.Name)]
public sealed class AnchorTests(AppFixture app)
{
    private static readonly (byte R, byte G, byte B) Probe = (255, 0, 255);

    private nint Overlay()
    {
        Assert.SkipUnless(app.Enabled, "defina DEPTHCLOCK_INTEGRATION=1 para rodar no Windows real");
        var overlay = app.FindOverlay();
        Assert.NotEqual(0, overlay);
        return overlay;
    }

    [Fact]
    public void C1_FilhaDoDefView_AcimaDosIcones()
    {
        var overlay = Overlay();
        var (_, defView) = FindDesktop();

        Assert.Equal(defView, GetParent(overlay));
        Assert.True(IsWindowVisible(overlay));
        Assert.NotEqual(0, FindWindowEx(defView, 0, "SysListView32", null));
        Assert.Equal(overlay, GetWindow(defView, GW_CHILD)); // primeiro filho = topo do z-order
    }

    [Fact]
    public void F1_01_Estilos()
    {
        var overlay = Overlay();
        var style = (long)GetWindowLongPtr(overlay, GWL_STYLE);
        var ex = (long)GetWindowLongPtr(overlay, GWL_EXSTYLE);

        Assert.True((style & WS_CHILD) != 0, "WS_CHILD");
        Assert.Equal(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
            ex & (WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
    }

    [Fact]
    public void C2_UpdateLayeredWindowSemErros()
    {
        Overlay();
        var log = LogLinesSince(app.StartedAt);

        Assert.Contains(log, l => l.Contains("[Overlay] ancorado:", StringComparison.Ordinal));
        Assert.Contains(log, l => l.Contains("primeiro quadro", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains("UpdateLayeredWindow falhou", StringComparison.Ordinal));
    }

    [Fact]
    public void C3_C4_VisivelDepoisDoWinD_EmDoisCiclos_EClickThrough()
    {
        var overlay = Overlay();
        Assert.True(GetWindowRect(overlay, out var rect));
        var sample = new POINT { X = rect.Left + 8, Y = rect.Top + (AppFixture.ProbeBandHeight / 2) };

        try
        {
            for (var cycle = 1; cycle <= 2; cycle++)
            {
                SendWinD(); // mostra o desktop
                Thread.Sleep(1500);
                var pixel = ScreenPixel(sample.X, sample.Y);
                Screenshot.SaveIfEnabled($"winD-ciclo{cycle}.png", rect);
                Assert.True(Near(pixel, Probe), $"ciclo {cycle}: pixel {pixel} em ({sample.X},{sample.Y}) deveria ser magenta");

                if (cycle == 1)
                {
                    var center = new POINT { X = rect.Left + (rect.Width / 2), Y = rect.Top + (rect.Height / 2) };
                    Assert.NotEqual(overlay, WindowFromPoint(center)); // critério 4
                }

                SendWinD(); // restaura as janelas
                Thread.Sleep(1200);
            }
        }
        finally
        {
            Assert.True(IsWindowVisible(overlay));
        }
    }

    [Fact]
    public void C7_ComIconesVisiveis_RelogioAparece_ECliqueVaiParaOsIcones()
    {
        var overlay = Overlay();
        var (_, defView) = FindDesktop();
        var list = FindWindowEx(defView, 0, "SysListView32", null);
        var wasVisible = IsWindowVisible(list);
        Assert.True(GetWindowRect(overlay, out var rect));
        var sample = new POINT { X = rect.Left + 8, Y = rect.Top + (AppFixture.ProbeBandHeight / 2) };

        try
        {
            if (!wasVisible)
            {
                ToggleDesktopIcons(defView);
                Assert.True(Wait.Until(() => IsWindowVisible(list), TimeSpan.FromSeconds(3)), "não foi possível mostrar os ícones");
            }

            SendWinD();
            Thread.Sleep(1500);
            var pixel = ScreenPixel(sample.X, sample.Y);
            Screenshot.SaveIfEnabled("icones-visiveis.png", rect);
            Assert.True(Near(pixel, Probe), $"com ícones visíveis, pixel {pixel} deveria ser magenta");

            var center = new POINT { X = rect.Left + (rect.Width / 2), Y = rect.Top + (rect.Height / 2) };
            Assert.Equal(list, WindowFromPoint(center)); // click-through até a lista de ícones
        }
        finally
        {
            SendWinD();
            Thread.Sleep(1000);
            if (!wasVisible && IsWindowVisible(list))
            {
                ToggleDesktopIcons(defView);
            }
        }
    }

    private static bool Near((byte R, byte G, byte B) a, (byte R, byte G, byte B) b) =>
        Math.Abs(a.R - b.R) < 12 && Math.Abs(a.G - b.G) < 12 && Math.Abs(a.B - b.B) < 12;

    internal static List<string> LogLinesSince(DateTime since)
    {
        Thread.Sleep(500); // o log grava em background
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DepthClockWin", "logs", $"depthclock-{since:yyyyMMdd}.log");
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var cutoff = since.AddSeconds(-1).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        return reader.ReadToEnd().Split('\n')
            .Where(l => l.Length >= 19 && string.CompareOrdinal(l, 0, cutoff, 0, 19) >= 0)
            .ToList();
    }
}
