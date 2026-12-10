using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;

namespace DepthClockWin.Core.Tests;

public sealed class FillMappingTests
{
    [Fact]
    public void ImagemMaisLarga_CortaNasLaterais()
    {
        // 21:9 num monitor 16:9: a altura manda, sobra largura.
        var fill = new FillMapping(3440, 1440, 1920, 1080);

        Assert.Equal(1080.0 / 1440, fill.Scale, 12);
        Assert.Equal((1920 - (3440 * 0.75)) / 2, fill.OffsetX, 9);
        Assert.Equal(0, fill.OffsetY, 9);

        var (x, y) = fill.MonitorToImage(0, 0);
        Assert.Equal(-fill.OffsetX / fill.Scale, x, 9);
        Assert.Equal(0, y, 9);

        // O centro do monitor cai no centro da imagem.
        var (cx, cy) = fill.MonitorToImage(960, 540);
        Assert.Equal(1720, cx, 9);
        Assert.Equal(720, cy, 9);
    }

    [Fact]
    public void ImagemMaisAlta_CortaEmCimaEEmbaixo()
    {
        var fill = new FillMapping(1000, 2000, 1920, 1080);

        Assert.Equal(1.92, fill.Scale, 12);
        Assert.Equal(0, fill.OffsetX, 9);
        Assert.Equal((1080 - 3840) / 2.0, fill.OffsetY, 9);

        var (x, y) = fill.MonitorToImage(1920, 1080);
        Assert.Equal(1000, x, 9);
        Assert.Equal(1000 + (540 / 1.92), y, 9);
    }

    [Fact]
    public void MesmaProporcao_SoEscala()
    {
        var fill = new FillMapping(3840, 2160, 1920, 1080);

        Assert.Equal(0.5, fill.Scale, 12);
        Assert.Equal(0, fill.OffsetX, 9);
        Assert.Equal(0, fill.OffsetY, 9);
        Assert.Equal((1920, 1080), fill.ScaledImageSize);
        Assert.Equal((200.0, 100.0), fill.MonitorToImage(100, 50));
    }

    [Theory]
    [InlineData(3440, 1440, 1920, 1080)]
    [InlineData(1000, 2000, 2560, 1440)]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(800, 600, 3840, 2160)]
    public void IdaEVolta_PreservaOPonto(int iw, int ih, int mw, int mh)
    {
        var fill = new FillMapping(iw, ih, mw, mh);
        var (ix, iy) = fill.MonitorToImage(123.25, 456.5);
        var (mx, my) = fill.ImageToMonitor(ix, iy);
        Assert.Equal(123.25, mx, 9);
        Assert.Equal(456.5, my, 9);
    }

    [Fact]
    public void AmostraNoMonitor_AlinhaComABordaDaMascara()
    {
        // Máscara = metade direita da imagem. Imagem 2x maior que o monitor, mesma proporção.
        var mask = new GrayMap(400, 200);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 200; x < 400; x++)
            {
                mask.Data[(y * 400) + x] = 255;
            }
        }

        var fill = new FillMapping(400, 200, 200, 100);
        var alpha = MaskOps.SampleOnMonitor(mask, fill, new PixelRect(95, 10, 10, 1));

        // Borda da máscara no x = 100 do monitor; erro ≤ 1 px (F2-12).
        Assert.Equal(0, alpha[3]);   // x = 98
        Assert.Equal(255, alpha[6]); // x = 101
        Assert.True(alpha[4] < 128 && alpha[5] > 128, $"transição fora do lugar: {alpha[4]}, {alpha[5]}");
    }

    [Fact]
    public void Cobertura_ConsideraSoAParteVisivel()
    {
        // Imagem 4:3 num monitor 16:9: só a faixa central (vertical) aparece.
        // Máscara cheia só nas faixas de cima e de baixo (cortadas): cobertura ~0.
        var mask = new GrayMap(400, 300);
        for (var y = 0; y < 300; y++)
        {
            var visible = y >= 37 && y < 263; // s = 4: a imagem aparece de y = 37,5 a 262,5
            for (var x = 0; x < 400; x++)
            {
                mask.Data[(y * 400) + x] = visible ? (byte)0 : (byte)255;
            }
        }

        var fill = new FillMapping(400, 300, 1600, 900);
        Assert.True(MaskOps.CoverageOnMonitor(mask, fill) < 0.02);

        Array.Fill(mask.Data, (byte)255);
        Assert.Equal(1.0, MaskOps.CoverageOnMonitor(mask, fill), 6);
    }
}
