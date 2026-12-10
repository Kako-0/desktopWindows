namespace DepthClockWin.Core.Depth;

/// <summary>Resultado do limiar de Otsu sobre um mapa normalizado em [0, 1].</summary>
/// <param name="Threshold">Limiar; primeiro plano = <c>valor &gt; Threshold</c>.</param>
/// <param name="BetweenClassVariance">Variância entre classes no limiar escolhido.</param>
/// <param name="TotalVariance">Variância total do mapa.</param>
public readonly record struct OtsuResult(float Threshold, double BetweenClassVariance, double TotalVariance)
{
    /// <summary><c>separação</c> (F2-33): variância entre classes ÷ variância total, em [0, 1].</summary>
    public double Separation => TotalVariance > 0 ? Math.Clamp(BetweenClassVariance / TotalVariance, 0, 1) : 0;
}

/// <summary>Confiança do recorte de sujeito (F2-32).</summary>
public readonly record struct SubjectConfidence(double Decision, double Compactness)
{
    /// <summary><c>Cs = decisão × compacidade</c>.</summary>
    public double Value => Decision * Compactness;
}

/// <summary>Confiança da profundidade (F2-33).</summary>
public readonly record struct DepthConfidence(double Separation, double Sharpness, float Threshold)
{
    /// <summary><c>Cd = separação × nitidez</c>.</summary>
    public double Value => Separation * Sharpness;
}

public static class MaskConfidence
{
    private const int Bins = 256;

    /// <summary>
    /// F2-32. <c>decisão</c> = fração de pixels com alfa &lt; 0.1 ou &gt; 0.9;
    /// <c>compacidade</c> = área do maior componente conexo (alfa &gt; 0.5) ÷ área total do primeiro plano
    /// (0 se não houver primeiro plano).
    /// </summary>
    public static SubjectConfidence Subject(FloatMap alpha)
    {
        var decided = 0;
        foreach (var a in alpha.Data)
        {
            if (a < 0.1f || a > 0.9f)
            {
                decided++;
            }
        }

        var (largest, total) = MaskOps.ForegroundComponents(alpha, 0.5f);
        var compactness = total > 0 ? (double)largest / total : 0;
        return new SubjectConfidence((double)decided / alpha.Data.Length, compactness);
    }

    /// <summary>Limiar de Otsu com 256 faixas sobre um mapa em [0, 1].</summary>
    public static OtsuResult Otsu(FloatMap normalized)
    {
        var histogram = new long[Bins];
        foreach (var v in normalized.Data)
        {
            histogram[Math.Clamp((int)(v * Bins), 0, Bins - 1)]++;
        }

        double n = normalized.Data.Length;
        double meanTotal = 0;
        for (var k = 0; k < Bins; k++)
        {
            meanTotal += BinCenter(k) * histogram[k];
        }

        meanTotal /= n;

        double totalVariance = 0;
        for (var k = 0; k < Bins; k++)
        {
            var d = BinCenter(k) - meanTotal;
            totalVariance += d * d * histogram[k];
        }

        totalVariance /= n;

        // Varre os limiares entre faixas; guarda o de maior variância entre classes.
        double w0 = 0, sum0 = 0, best = -1;
        var bestK = 0;
        for (var k = 0; k < Bins - 1; k++)
        {
            w0 += histogram[k] / n;
            sum0 += BinCenter(k) * histogram[k] / n;
            var w1 = 1 - w0;
            if (w0 <= 0 || w1 <= 0)
            {
                continue;
            }

            var mu0 = sum0 / w0;
            var mu1 = (meanTotal - sum0) / w1;
            var between = w0 * w1 * (mu0 - mu1) * (mu0 - mu1);
            if (between > best)
            {
                best = between;
                bestK = k;
            }
        }

        return new OtsuResult((bestK + 1) / (float)Bins, Math.Max(best, 0), totalVariance);
    }

    /// <summary>
    /// F2-33, sobre o mapa de profundidade normalizado em [0, 1] (maior = mais perto).
    /// <c>separação</c> vem do Otsu. <c>nitidez</c> compara o gradiente médio do mapa nos pixels da
    /// borda do limiar (<c>B</c>) com o gradiente médio do mapa inteiro (<c>W</c>):
    /// <c>nitidez = clamp(1 − W / B, 0, 1)</c> — 0 quando a borda não é mais íngreme que a média,
    /// perto de 1 quando o gradiente se concentra na borda.
    /// </summary>
    public static DepthConfidence Depth(FloatMap normalized, OtsuResult otsu)
    {
        int width = normalized.Width, height = normalized.Height;
        double wholeSum = 0, edgeSum = 0;
        long edgeCount = 0;
        var t = otsu.Threshold;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var g = Gradient(normalized, x, y);
                wholeSum += g;

                var fg = normalized[x, y] > t;
                var edge =
                    (x > 0 && normalized[x - 1, y] > t != fg) ||
                    (x < width - 1 && normalized[x + 1, y] > t != fg) ||
                    (y > 0 && normalized[x, y - 1] > t != fg) ||
                    (y < height - 1 && normalized[x, y + 1] > t != fg);
                if (edge)
                {
                    edgeSum += g;
                    edgeCount++;
                }
            }
        }

        var whole = wholeSum / (width * (double)height);
        var edgeMean = edgeCount > 0 ? edgeSum / edgeCount : 0;
        var sharpness = edgeMean > 0 ? Math.Clamp(1 - (whole / edgeMean), 0, 1) : 0;
        return new DepthConfidence(otsu.Separation, sharpness, t);
    }

    private static double BinCenter(int k) => (k + 0.5) / Bins;

    // Magnitude do gradiente por diferenças centrais (borda replicada).
    private static double Gradient(FloatMap m, int x, int y)
    {
        var gx = (m[Math.Min(x + 1, m.Width - 1), y] - m[Math.Max(x - 1, 0), y]) * 0.5;
        var gy = (m[x, Math.Min(y + 1, m.Height - 1)] - m[x, Math.Max(y - 1, 0)]) * 0.5;
        return Math.Sqrt((gx * gx) + (gy * gy));
    }
}
