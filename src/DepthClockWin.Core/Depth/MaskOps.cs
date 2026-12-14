using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Threading;

namespace DepthClockWin.Core.Depth;

/// <summary>Operações sobre mapas e máscaras usadas pelo pipeline e pela composição.</summary>
public static class MaskOps
{
    /// <summary>F2-22: lado maior da máscara salva.</summary>
    public const int MaxMaskSide = 4096;

    /// <summary>Tamanho que cabe em <paramref name="maxSide"/> no lado maior, mantendo a proporção (nunca aumenta).</summary>
    public static (int Width, int Height) FitWithin(int width, int height, int maxSide = MaxMaskSide)
    {
        var longest = Math.Max(width, height);
        if (longest <= maxSide)
        {
            return (width, height);
        }

        var k = (double)maxSide / longest;
        return (Math.Max(1, (int)Math.Round(width * k)), Math.Max(1, (int)Math.Round(height * k)));
    }

    /// <summary>Normaliza para [0, 1] por mínimo/máximo. Mapa constante vira zeros.</summary>
    public static FloatMap Normalize(FloatMap map)
    {
        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        foreach (var v in map.Data)
        {
            if (v < min) min = v;
            if (v > max) max = v;
        }

        var result = new FloatMap(map.Width, map.Height);
        var range = max - min;
        if (!(range > 0) || !float.IsFinite(range))
        {
            return result;
        }

        for (var i = 0; i < map.Data.Length; i++)
        {
            result.Data[i] = (map.Data[i] - min) / range;
        }

        return result;
    }

    /// <summary>Sigmoide elemento a elemento (saídas em logits).</summary>
    public static FloatMap Sigmoid(FloatMap map)
    {
        var result = new FloatMap(map.Width, map.Height);
        for (var i = 0; i < map.Data.Length; i++)
        {
            result.Data[i] = 1f / (1f + MathF.Exp(-map.Data[i]));
        }

        return result;
    }

    /// <summary>1 onde <c>valor &gt; limiar</c>, 0 no resto.</summary>
    public static FloatMap Threshold(FloatMap map, float threshold)
    {
        var result = new FloatMap(map.Width, map.Height);
        for (var i = 0; i < map.Data.Length; i++)
        {
            result.Data[i] = map.Data[i] > threshold ? 1f : 0f;
        }

        return result;
    }

    /// <summary>Redimensiona com interpolação bilinear (centros de pixel alinhados) (F2-31).</summary>
    public static FloatMap ResizeBilinear(FloatMap src, int width, int height)
    {
        var dst = new FloatMap(width, height);
        var sx = (double)src.Width / width;
        var sy = (double)src.Height / height;

        // Pesos horizontais pré-calculados (mesmos para todas as linhas).
        var x0s = new int[width];
        var x1s = new int[width];
        var fxs = new float[width];
        for (var x = 0; x < width; x++)
        {
            var u = Math.Clamp(((x + 0.5) * sx) - 0.5, 0, src.Width - 1);
            x0s[x] = (int)u;
            x1s[x] = Math.Min(x0s[x] + 1, src.Width - 1);
            fxs[x] = (float)(u - x0s[x]);
        }

        Parallel.For(0, height, BelowNormalTaskScheduler.Shared.ParallelOptions, y =>
        {
            var v = Math.Clamp(((y + 0.5) * sy) - 0.5, 0, src.Height - 1);
            var y0 = (int)v;
            var y1 = Math.Min(y0 + 1, src.Height - 1);
            var fy = (float)(v - y0);
            var row0 = y0 * src.Width;
            var row1 = y1 * src.Width;
            var outRow = y * width;
            for (var x = 0; x < width; x++)
            {
                var a = src.Data[row0 + x0s[x]];
                var b = src.Data[row0 + x1s[x]];
                var c = src.Data[row1 + x0s[x]];
                var d = src.Data[row1 + x1s[x]];
                var top = a + ((b - a) * fxs[x]);
                var bottom = c + ((d - c) * fxs[x]);
                dst.Data[outRow + x] = top + ((bottom - top) * fy);
            }
        });

        return dst;
    }

    /// <summary>
    /// Suaviza a borda (feather, F2-31): dois passes de box blur separável com raio
    /// <paramref name="radius"/> (aproxima um gaussiano). Raio 0 devolve uma cópia.
    /// </summary>
    public static FloatMap Feather(FloatMap map, int radius)
    {
        var data = (float[])map.Data.Clone();
        if (radius <= 0)
        {
            return new FloatMap(map.Width, map.Height, data);
        }

        var tmp = new float[data.Length];
        for (var pass = 0; pass < 2; pass++)
        {
            BoxBlurRows(data, tmp, map.Width, map.Height, radius);
            BoxBlurColumns(tmp, data, map.Width, map.Height, radius);
        }

        return new FloatMap(map.Width, map.Height, data);
    }

    private static void BoxBlurRows(float[] src, float[] dst, int width, int height, int r)
    {
        Parallel.For(0, height, BelowNormalTaskScheduler.Shared.ParallelOptions, y =>
        {
            var row = y * width;
            double sum = 0;
            for (var i = -r; i <= r; i++)
            {
                sum += src[row + Math.Clamp(i, 0, width - 1)];
            }

            var norm = 1.0 / ((2 * r) + 1);
            for (var x = 0; x < width; x++)
            {
                dst[row + x] = (float)(sum * norm);
                sum += src[row + Math.Min(x + r + 1, width - 1)] - src[row + Math.Max(x - r, 0)];
            }
        });
    }

    private static void BoxBlurColumns(float[] src, float[] dst, int width, int height, int r)
    {
        Parallel.For(0, width, BelowNormalTaskScheduler.Shared.ParallelOptions, x =>
        {
            double sum = 0;
            for (var i = -r; i <= r; i++)
            {
                sum += src[(Math.Clamp(i, 0, height - 1) * width) + x];
            }

            var norm = 1.0 / ((2 * r) + 1);
            for (var y = 0; y < height; y++)
            {
                dst[(y * width) + x] = (float)(sum * norm);
                sum += src[(Math.Min(y + r + 1, height - 1) * width) + x] - src[(Math.Max(y - r, 0) * width) + x];
            }
        });
    }

    /// <summary>
    /// Componentes conexos (8-vizinhança) dos pixels com <c>valor &gt; limiar</c>.
    /// Retorna a área do maior componente e a área total do primeiro plano.
    /// </summary>
    public static (int Largest, int Total) ForegroundComponents(FloatMap map, float threshold = 0.5f)
    {
        int width = map.Width, height = map.Height;
        var visited = new bool[map.Data.Length];
        var stack = new Stack<int>();
        int largest = 0, total = 0;

        for (var start = 0; start < map.Data.Length; start++)
        {
            if (visited[start] || !(map.Data[start] > threshold))
            {
                continue;
            }

            var area = 0;
            visited[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                area++;
                int x = i % width, y = i / width;
                for (var dy = -1; dy <= 1; dy++)
                {
                    var ny = y + dy;
                    if (ny < 0 || ny >= height) continue;
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = x + dx;
                        if (nx < 0 || nx >= width) continue;
                        var j = (ny * width) + nx;
                        if (!visited[j] && map.Data[j] > threshold)
                        {
                            visited[j] = true;
                            stack.Push(j);
                        }
                    }
                }
            }

            total += area;
            largest = Math.Max(largest, area);
        }

        return (largest, total);
    }

    /// <summary>
    /// Cobertura da máscara no monitor (F2-40): média do alfa na parte da imagem que fica visível
    /// no modo Preencher. 0..1.
    /// </summary>
    public static double CoverageOnMonitor(GrayMap mask, FillMapping fill)
    {
        var (ix0, iy0) = fill.MonitorToImage(0, 0);
        var (ix1, iy1) = fill.MonitorToImage(fill.MonitorWidth, fill.MonitorHeight);
        double kx = (double)mask.Width / fill.ImageWidth, ky = (double)mask.Height / fill.ImageHeight;

        var x0 = Math.Clamp((int)Math.Floor(ix0 * kx), 0, mask.Width - 1);
        var x1 = Math.Clamp((int)Math.Ceiling(ix1 * kx), x0 + 1, mask.Width);
        var y0 = Math.Clamp((int)Math.Floor(iy0 * ky), 0, mask.Height - 1);
        var y1 = Math.Clamp((int)Math.Ceiling(iy1 * ky), y0 + 1, mask.Height);

        long sum = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = y * mask.Width;
            for (var x = x0; x < x1; x++)
            {
                sum += mask.Data[row + x];
            }
        }

        return sum / (255.0 * (x1 - x0) * (y1 - y0));
    }

    /// <summary>
    /// Alfa da máscara para cada pixel de <paramref name="box"/> (coordenadas relativas ao monitor),
    /// amostrado no centro do pixel pelo mapeamento Preencher (F2-10/F2-50). Linha a linha.
    /// </summary>
    public static byte[] SampleOnMonitor(GrayMap mask, FillMapping fill, PixelRect box)
    {
        var result = new byte[box.Width * box.Height];
        double kx = (double)mask.Width / fill.ImageWidth, ky = (double)mask.Height / fill.ImageHeight;
        for (var y = 0; y < box.Height; y++)
        {
            for (var x = 0; x < box.Width; x++)
            {
                var (ix, iy) = fill.MonitorToImage(box.X + x + 0.5, box.Y + y + 0.5);
                result[(y * box.Width) + x] = SampleBilinear(mask, (ix * kx) - 0.5, (iy * ky) - 0.5);
            }
        }

        return result;
    }

    /// <summary>
    /// Oclusão (F3-08): média do alfa (0..1) de <paramref name="plane"/> (<paramref name="width"/> ×
    /// <paramref name="height"/>, linha a linha) dentro de <paramref name="box"/>. A parte da caixa fora
    /// do plano conta como 0. Caixa vazia → 0.
    /// </summary>
    public static double MeanInBox(byte[] plane, int width, int height, PixelRect box)
    {
        if (box.Width <= 0 || box.Height <= 0)
        {
            return 0;
        }

        int x0 = Math.Max(box.X, 0), x1 = Math.Min(box.Right, width);
        int y0 = Math.Max(box.Y, 0), y1 = Math.Min(box.Bottom, height);
        long sum = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = plane.AsSpan((y * width) + x0, Math.Max(x1 - x0, 0));
            foreach (var value in row)
            {
                sum += value;
            }
        }

        return sum / (255.0 * box.Width * box.Height);
    }

    /// <summary>Amostra bilinear em coordenadas de índice de pixel (borda replicada).</summary>
    public static byte SampleBilinear(GrayMap map, double u, double v)
    {
        u = Math.Clamp(u, 0, map.Width - 1);
        v = Math.Clamp(v, 0, map.Height - 1);
        int x0 = (int)u, y0 = (int)v;
        int x1 = Math.Min(x0 + 1, map.Width - 1), y1 = Math.Min(y0 + 1, map.Height - 1);
        double fx = u - x0, fy = v - y0;
        var top = map[x0, y0] + ((map[x1, y0] - map[x0, y0]) * fx);
        var bottom = map[x0, y1] + ((map[x1, y1] - map[x0, y1]) * fx);
        return (byte)Math.Clamp((int)Math.Round(top + ((bottom - top) * fy)), 0, 255);
    }
}
