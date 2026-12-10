using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;
using DepthClockWin.Depth;

namespace DepthClockWin.Editor;

/// <summary>
/// Camadas da prévia do Modo Edição, no tamanho do monitor (F3-07): o wallpaper como o Windows mostra
/// (modo Preencher), a camada da frente (wallpaper × máscara, pré-multiplicada) e o alfa da máscara
/// (para a oclusão, F3-08). Com elas, arrastar só recorta retângulos já prontos: nada é recalculado
/// por quadro.
/// </summary>
internal sealed record EditorBackdrop(int Width, int Height, byte[] Wallpaper, byte[]? Foreground, byte[]? Alpha)
{
    /// <summary>
    /// Monta as camadas a partir do arquivo do wallpaper (NF-21: nada de captura de tela). Roda em
    /// background. Sem imagem legível, devolve <c>null</c>; sem máscara ativa, só o wallpaper.
    /// </summary>
    public static EditorBackdrop? Load(DepthState depth, int monitorWidth, int monitorHeight, CancellationToken cancel)
    {
        if (depth.ImagePath is not { } path)
        {
            return null;
        }

        using var image = WallpaperImage.Open(path);
        var fill = depth.Fill is { } f && f.MonitorWidth == monitorWidth && f.MonitorHeight == monitorHeight
            && f.ImageWidth == image.Width && f.ImageHeight == image.Height
                ? f
                : new FillMapping(image.Width, image.Height, monitorWidth, monitorHeight);

        // Mesmo recorte/escala do Preencher usado no recorte do overlay (F2-52).
        var (scaledWidth, scaledHeight) = fill.ScaledImageSize;
        var ox = (int)Math.Round(fill.OffsetX, MidpointRounding.AwayFromZero);
        var oy = (int)Math.Round(fill.OffsetY, MidpointRounding.AwayFromZero);
        var wallpaper = image.ReadScaledRegion(scaledWidth, scaledHeight, new PixelRect(-ox, -oy, monitorWidth, monitorHeight));
        cancel.ThrowIfCancellationRequested();

        if (depth is not { Status: DepthStatus.Active, Mask: { } mask })
        {
            return new EditorBackdrop(monitorWidth, monitorHeight, wallpaper, null, null);
        }

        var alpha = MaskOps.SampleOnMonitor(mask, fill, new PixelRect(0, 0, monitorWidth, monitorHeight));
        cancel.ThrowIfCancellationRequested();

        var foreground = new byte[wallpaper.Length];
        for (var i = 0; i < alpha.Length; i++)
        {
            int a = alpha[i], p = i * 4;
            foreground[p] = (byte)(((wallpaper[p] * a) + 127) / 255);
            foreground[p + 1] = (byte)(((wallpaper[p + 1] * a) + 127) / 255);
            foreground[p + 2] = (byte)(((wallpaper[p + 2] * a) + 127) / 255);
            foreground[p + 3] = (byte)(((wallpaper[p + 3] * a) + 127) / 255);
        }

        return new EditorBackdrop(monitorWidth, monitorHeight, wallpaper, foreground, alpha);
    }

    /// <summary>F3-08: oclusão da caixa da hora (coordenadas relativas ao monitor), ou <c>null</c> sem máscara.</summary>
    public double? Occlusion(PixelRect timeBox) =>
        Alpha is null ? null : MaskOps.MeanInBox(Alpha, Width, Height, timeBox);
}
