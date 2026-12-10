namespace DepthClockWin.Core.Clock;

/// <summary>Onde a caixa do relógio fica no monitor alvo, em coordenadas de tela (pixels físicos).</summary>
public static class ClockPlacement
{
    /// <summary>Margem mínima entre a caixa do relógio e a borda da área de trabalho (F3-06).</summary>
    public const int MinMargin = 8;

    /// <summary>Posição padrão (sem posição salva): centralizado na horizontal, a 12% do topo do monitor.</summary>
    public const double DefaultRelativeTop = 0.12;

    /// <summary>
    /// Canto superior esquerdo da caixa do relógio. <paramref name="relativeX"/>/<paramref name="relativeY"/>
    /// (0..1, relativos ao monitor) vêm do settings; <c>null</c> usa a posição padrão.
    /// O resultado é mantido dentro da área de trabalho, com <see cref="MinMargin"/>.
    /// </summary>
    public static (int X, int Y) Resolve(
        PixelRect monitor, PixelRect workArea, int boxWidth, int boxHeight, double? relativeX, double? relativeY)
    {
        double x = relativeX is { } rx
            ? monitor.X + (rx * monitor.Width)
            : monitor.X + ((monitor.Width - boxWidth) / 2.0);
        double y = relativeY is { } ry
            ? monitor.Y + (ry * monitor.Height)
            : monitor.Y + (DefaultRelativeTop * monitor.Height);

        return (
            Clamp((int)Math.Round(x), workArea.X + MinMargin, workArea.Right - MinMargin - boxWidth),
            Clamp((int)Math.Round(y), workArea.Y + MinMargin, workArea.Bottom - MinMargin - boxHeight));
    }

    // Caixa maior que a área disponível: encosta no início (não lança como Math.Clamp).
    private static int Clamp(int value, int min, int max) => max < min ? min : Math.Clamp(value, min, max);
}
