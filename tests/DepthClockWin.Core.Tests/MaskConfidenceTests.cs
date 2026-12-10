using DepthClockWin.Core.Depth;

namespace DepthClockWin.Core.Tests;

public sealed class MaskConfidenceTests
{
    private static FloatMap Map(int w, int h, Func<int, int, float> f)
    {
        var map = new FloatMap(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                map[x, y] = f(x, y);
            }
        }

        return map;
    }

    private static bool InCircle(int x, int y, int cx, int cy, int r) => ((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r;

    [Fact]
    public void Sujeito_DiscoNitido_ConfiancaAlta()
    {
        var alpha = Map(100, 100, (x, y) => InCircle(x, y, 50, 50, 25) ? 1f : 0f);

        var c = MaskConfidence.Subject(alpha);

        Assert.Equal(1.0, c.Decision, 9);
        Assert.Equal(1.0, c.Compactness, 9);
        Assert.Equal(1.0, c.Value, 9);
    }

    [Fact]
    public void Sujeito_AlfaIndeciso_DerrubaADecisao()
    {
        var alpha = Map(100, 100, (_, _) => 0.5f);

        Assert.Equal(0.0, MaskConfidence.Subject(alpha).Decision, 9);
    }

    [Fact]
    public void Sujeito_Fragmentado_DerrubaACompacidade()
    {
        // Dois discos: um com área ~3x a do outro.
        var alpha = Map(200, 100, (x, y) => InCircle(x, y, 50, 50, 30) || InCircle(x, y, 150, 50, 17) ? 1f : 0f);

        var c = MaskConfidence.Subject(alpha);

        Assert.Equal(1.0, c.Decision, 9);
        Assert.InRange(c.Compactness, 0.70, 0.80);
        Assert.Equal(c.Decision * c.Compactness, c.Value, 12);
    }

    [Fact]
    public void Sujeito_SemPrimeiroPlano_CompacidadeZero()
    {
        var c = MaskConfidence.Subject(Map(10, 10, (_, _) => 0f));

        Assert.Equal(0, c.Compactness);
        Assert.Equal(0, c.Value);
    }

    [Fact]
    public void Otsu_Bimodal_SeparaAsClasses()
    {
        var map = Map(100, 100, (x, _) => x < 60 ? 0.2f : 0.8f);

        var otsu = MaskConfidence.Otsu(map);

        Assert.InRange(otsu.Threshold, 0.2f, 0.8f);
        Assert.True(otsu.Separation > 0.99, $"separação {otsu.Separation}");
    }

    [Fact]
    public void Otsu_Uniforme_SeparacaoMedia()
    {
        var map = Map(256, 1, (x, _) => (x + 0.5f) / 256f);

        var otsu = MaskConfidence.Otsu(map);

        Assert.InRange(otsu.Threshold, 0.45f, 0.55f);
        Assert.InRange(otsu.Separation, 0.70, 0.80); // distribuição uniforme: 3/4
    }

    [Fact]
    public void Profundidade_DegrauNitido_ConfiancaAlta()
    {
        // Sujeito perto (1) num fundo longe (0), com rampa curta: separação e nitidez altas.
        var map = Map(120, 80, (x, y) => InCircle(x, y, 60, 40, 25) ? 1f : 0f);

        var c = MaskConfidence.Depth(map, MaskConfidence.Otsu(map));

        Assert.True(c.Separation > 0.99);
        Assert.True(c.Sharpness > 0.8, $"nitidez {c.Sharpness}");
        Assert.True(c.Value > 0.8);
    }

    [Fact]
    public void Profundidade_RampaSuave_NitidezBaixa()
    {
        // Gradiente linear (paisagem sem primeiro plano): a borda do limiar não é mais íngreme que o resto.
        var map = Map(120, 80, (x, _) => x / 119f);

        var c = MaskConfidence.Depth(map, MaskConfidence.Otsu(map));

        Assert.True(c.Sharpness < 0.05, $"nitidez {c.Sharpness}");
        Assert.True(c.Value < 0.05);
    }

    [Fact]
    public void Profundidade_MapaConstante_ConfiancaZero()
    {
        var map = Map(50, 50, (_, _) => 0f);

        var c = MaskConfidence.Depth(map, MaskConfidence.Otsu(map));

        Assert.Equal(0, c.Value);
    }
}
