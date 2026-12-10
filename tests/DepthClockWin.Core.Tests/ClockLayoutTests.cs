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
}
