namespace DepthClockWin.Core.Clock;

/// <summary>Onde a caixa do relógio fica no monitor alvo, em coordenadas de tela (pixels físicos).</summary>
public static class ClockPlacement
{
    /// <summary>Margem mínima entre a caixa do relógio e a borda da área de trabalho (F3-06).</summary>
    public const int MinMargin = 8;

    /// <summary>
    /// F3-22: sem posição salva (e antes da sugestão da Fase 4), o relógio fica no canto superior
    /// esquerdo, a 5% da largura e da altura do monitor.
    /// </summary>
    public const double DefaultRelativeMargin = 0.05;

    /// <summary>
    /// Canto superior esquerdo da caixa do relógio. <paramref name="relativeX"/>/<paramref name="relativeY"/>
    /// (0..1, relativos ao monitor) vêm do settings; <c>null</c> usa a posição padrão.
    /// O resultado é mantido dentro da área de trabalho, com <see cref="MinMargin"/>.
    /// </summary>
    public static (int X, int Y) Resolve(
        PixelRect monitor, PixelRect workArea, int boxWidth, int boxHeight, double? relativeX, double? relativeY)
    {
        var x = monitor.X + ((relativeX ?? DefaultRelativeMargin) * monitor.Width);
        var y = monitor.Y + ((relativeY ?? DefaultRelativeMargin) * monitor.Height);
        return ClampToWorkArea(workArea, (int)Math.Round(x), (int)Math.Round(y), boxWidth, boxHeight);
    }

    /// <summary>F3-06: a caixa fica dentro da área de trabalho (sem a barra de tarefas), com <see cref="MinMargin"/>.</summary>
    public static (int X, int Y) ClampToWorkArea(PixelRect workArea, int x, int y, int boxWidth, int boxHeight) =>
    (
        Clamp(x, workArea.X + MinMargin, workArea.Right - MinMargin - boxWidth),
        Clamp(y, workArea.Y + MinMargin, workArea.Bottom - MinMargin - boxHeight)
    );

    /// <summary>
    /// F3-20: posição de tela → relativa ao monitor (0..1). Ida e volta por <see cref="Resolve"/> dá o
    /// mesmo pixel: <c>round((x / W) * W) = x</c>.
    /// </summary>
    public static (double X, double Y) ToRelative(PixelRect monitor, int x, int y) =>
    (
        Math.Clamp((double)(x - monitor.X) / monitor.Width, 0, 1),
        Math.Clamp((double)(y - monitor.Y) / monitor.Height, 0, 1)
    );

    // Caixa maior que a área disponível: encosta no início (não lança como Math.Clamp).
    private static int Clamp(int value, int min, int max) => max < min ? min : Math.Clamp(value, min, max);
}
