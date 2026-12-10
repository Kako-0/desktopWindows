using DepthClockWin.Core.Clock;

namespace DepthClockWin.Core.Tests;

public sealed class ClockLayoutTests
{
    private static readonly ClockPreset Preset = ClockPresets.IosBold with
    {
        ContentWidth = 400, TimeLineHeight = 120, DateLineHeight = 30, Gap = 4, Padding = 12,
        TimeFontSize = 100, DateFontSize = 20,
    };

    [Fact]
    public void Compute_A96Dpi_MedidasIguaisAosDips()
    {
        var layout = ClockLayout.Compute(Preset, scale: 1.0, dpi: 96);

        Assert.Equal(424, layout.Width);
        Assert.Equal(12 + 120 + 4 + 30 + 12, layout.Height);
        Assert.Equal(new PixelRect(12, 12, 400, 120), layout.TimeBox);
        Assert.Equal(new PixelRect(12, 136, 400, 30), layout.DateBox);
        Assert.Equal(100f, layout.TimeFontSizePx);
    }

    [Fact]
    public void Compute_A150PorCento_MultiplicaPor1Meio() // F1-13, critério 11
    {
        var layout = ClockLayout.Compute(Preset, scale: 1.0, dpi: 144);

        Assert.Equal(636, layout.Width);
        Assert.Equal(new PixelRect(18, 18, 600, 180), layout.TimeBox);
        Assert.Equal(new PixelRect(18, 204, 600, 45), layout.DateBox);
        Assert.Equal(150f, layout.TimeFontSizePx);
        Assert.Equal(30f, layout.DateFontSizePx);
    }

    [Fact]
    public void Compute_EscalaEDpiSeMultiplicam()
    {
        var layout = ClockLayout.Compute(Preset, scale: 2.0, dpi: 120);

        Assert.Equal(2.5, layout.PixelsPerDip);
        Assert.Equal(1060, layout.Width);
    }

    [Fact]
    public void Compute_DataCresceAte110PorCento() // F3-05a
    {
        var layout = ClockLayout.Compute(Preset, scale: 2.0, dpi: 96);

        Assert.Equal(200f, layout.TimeFontSizePx);
        Assert.Equal(22f, layout.DateFontSizePx, 3);
        Assert.Equal(new PixelRect(24, 24, 800, 240), layout.TimeBox);
        Assert.Equal(new PixelRect(24, 272, 800, 33), layout.DateBox); // 30 × 1,1
        Assert.Equal(24 + 240 + 8 + 33 + 24, layout.Height);
    }

    [Fact]
    public void Compute_DataAcompanhaEscalaAte110PorCento_EAbaixoDela() // F3-05a
    {
        Assert.Equal(22f, ClockLayout.Compute(Preset, scale: 1.1, dpi: 96).DateFontSizePx, 3);
        Assert.Equal(10f, ClockLayout.Compute(Preset, scale: 0.5, dpi: 96).DateFontSizePx, 3);
        Assert.Equal(33f, ClockLayout.Compute(Preset, scale: 3.0, dpi: 144).DateFontSizePx, 3); // 20 × 1,1 × 1,5
    }

    [Fact]
    public void Compute_DataAcima_InverteAsLinhas()
    {
        var layout = ClockLayout.Compute(Preset with { DatePlacement = DatePlacement.Above }, 1.0, 96);

        Assert.Equal(new PixelRect(12, 12, 400, 30), layout.DateBox);
        Assert.Equal(new PixelRect(12, 46, 400, 120), layout.TimeBox);
    }

    [Theory]
    [InlineData(0.0, 96u)]
    [InlineData(-1.0, 96u)]
    [InlineData(double.NaN, 96u)]
    [InlineData(1.0, 0u)]
    public void Compute_ParametrosInvalidos_Lanca(double scale, uint dpi) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ClockLayout.Compute(Preset, scale, dpi));

    [Fact]
    public void Presets_IdDesconhecidoCaiNoPadrao()
    {
        Assert.Same(ClockPresets.Default, ClockPresets.Get("nao-existe"));
        Assert.Same(ClockPresets.Default, ClockPresets.Get(null));
        Assert.Equal("ios-bold", ClockPresets.Get("ios-bold").Id);
    }

    [Fact]
    public void Compute_HoraEmpilhada_CaixaDaHoraTemDuasLinhas()
    {
        var layout = ClockLayout.Compute(Preset with { StackedTime = true }, 1.0, 96);

        Assert.Equal(new PixelRect(12, 12, 400, 240), layout.TimeBox);
        Assert.Equal(new PixelRect(12, 256, 400, 30), layout.DateBox);
    }

    [Fact]
    public void Presets_EntreTresECinco_ComIdsUnicos() // F3-30
    {
        Assert.InRange(ClockPresets.All.Count, 3, 5);
        Assert.Equal(ClockPresets.All.Count, ClockPresets.All.Select(p => p.Id).Distinct().Count());
        Assert.Equal(["ios-bold", "thin-large", "stacked", "compact"], ClockPresets.All.Select(p => p.Id));
    }

    [Fact]
    public void Presets_SoFontesDoWindows11() // F3-31
    {
        string[] windows11 = ["Segoe UI Variable Display", "Segoe UI Variable Text"];
        foreach (var preset in ClockPresets.All)
        {
            Assert.Contains(preset.TimeFontFamily, windows11);
            Assert.Contains(preset.DateFontFamily, windows11);
        }
    }

    [Fact]
    public void Presets_TabelaDaSpec()
    {
        Assert.Equal((700, DatePlacement.Below, DateStyle.Long), Shape(ClockPresets.Get("ios-bold")));
        Assert.Equal((300, DatePlacement.Below, DateStyle.WeekdayDayMonth), Shape(ClockPresets.Get("thin-large")));
        Assert.Equal((600, DatePlacement.Below, DateStyle.DayMonthWeekday), Shape(ClockPresets.Get("stacked")));
        Assert.True(ClockPresets.Get("stacked").StackedTime);
        Assert.Equal((600, DatePlacement.Above, DateStyle.WeekdayDay), Shape(ClockPresets.Get("compact")));
        Assert.Equal("Segoe UI Variable Text", ClockPresets.Get("compact").TimeFontFamily);

        static (int, DatePlacement, DateStyle) Shape(ClockPreset p) => (p.TimeFontWeight, p.DatePlacement, p.DateStyle);
    }
}
