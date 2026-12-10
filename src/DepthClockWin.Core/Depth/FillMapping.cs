namespace DepthClockWin.Core.Depth;

/// <summary>
/// Mapeamento do modo Preencher (F2-10): a imagem <c>Iw × Ih</c> é escalada por
/// <c>s = max(Mw / Iw, Mh / Ih)</c> e centralizada no monitor <c>Mw × Mh</c> (pixels físicos).
/// Coordenadas contínuas: o pixel <c>i</c> ocupa o intervalo <c>[i, i + 1)</c>.
/// </summary>
public readonly record struct FillMapping
{
    public FillMapping(int imageWidth, int imageHeight, int monitorWidth, int monitorHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || monitorWidth <= 0 || monitorHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imageWidth), "dimensões devem ser positivas");
        }

        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        MonitorWidth = monitorWidth;
        MonitorHeight = monitorHeight;
        Scale = Math.Max((double)monitorWidth / imageWidth, (double)monitorHeight / imageHeight);
        OffsetX = (monitorWidth - (imageWidth * Scale)) / 2;
        OffsetY = (monitorHeight - (imageHeight * Scale)) / 2;
    }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public int MonitorWidth { get; }

    public int MonitorHeight { get; }

    /// <summary><c>s</c>: fator de escala imagem → monitor.</summary>
    public double Scale { get; }

    /// <summary>Deslocamento da imagem escalada no monitor (≤ 0 no eixo cortado, 0 no outro).</summary>
    public double OffsetX { get; }

    /// <inheritdoc cref="OffsetX"/>
    public double OffsetY { get; }

    /// <summary>Tamanho da imagem escalada por <see cref="Scale"/>, arredondado.</summary>
    public (int Width, int Height) ScaledImageSize =>
        ((int)Math.Round(ImageWidth * Scale), (int)Math.Round(ImageHeight * Scale));

    /// <summary>Ponto do monitor <c>p</c> → ponto da imagem <c>(p − offset) / s</c>.</summary>
    public (double X, double Y) MonitorToImage(double x, double y) =>
        ((x - OffsetX) / Scale, (y - OffsetY) / Scale);

    public (double X, double Y) ImageToMonitor(double x, double y) =>
        ((x * Scale) + OffsetX, (y * Scale) + OffsetY);
}
