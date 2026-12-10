namespace DepthClockWin.Core.Clock;

/// <summary>Alça de redimensionamento num canto da caixa do relógio.</summary>
public enum BoxCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// Estado do Modo Edição (F3-04..F3-06), sem Win32: posição da caixa do relógio em pixels de tela e
/// escala. Toda operação mantém a caixa dentro da área de trabalho e a escala entre 50% e 300%.
/// </summary>
public sealed class ClockEditSession
{
    public const double MinScale = 0.5;
    public const double MaxScale = 3.0;

    /// <summary>F3-04: passo da escala (5% do tamanho base do preset).</summary>
    public const double ScaleStep = 0.05;

    /// <summary>F3-04: Shift + setas.</summary>
    public const int LargeStep = 10;

    private readonly Func<double, (int Width, int Height)> _boxSize;

    /// <param name="boxSize">Tamanho da caixa do relógio (pixels) para uma escala.</param>
    public ClockEditSession(
        PixelRect monitor, PixelRect workArea, Func<double, (int Width, int Height)> boxSize, int x, int y, double scale)
    {
        Monitor = monitor;
        WorkArea = workArea;
        _boxSize = boxSize;
        Scale = ClampScale(scale);
        (Width, Height) = _boxSize(Scale);
        (X, Y) = ClockPlacement.ClampToWorkArea(WorkArea, x, y, Width, Height);
    }

    public PixelRect Monitor { get; }

    public PixelRect WorkArea { get; }

    public int X { get; private set; }

    public int Y { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public double Scale { get; private set; }

    /// <summary>Caixa do relógio em coordenadas de tela.</summary>
    public PixelRect Box => new(X, Y, Width, Height);

    /// <summary>Houve alguma mudança desde a abertura.</summary>
    public bool Changed { get; private set; }

    /// <summary>Posição relativa ao monitor para gravar (F3-20).</summary>
    public (double X, double Y) RelativePosition => ClockPlacement.ToRelative(Monitor, X, Y);

    public static double ClampScale(double scale) =>
        double.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : 1.0;

    /// <summary>Move o canto superior esquerdo para (<paramref name="x"/>, <paramref name="y"/>), limitado à área de trabalho.</summary>
    public bool MoveTo(int x, int y)
    {
        var (cx, cy) = ClockPlacement.ClampToWorkArea(WorkArea, x, y, Width, Height);
        if (cx == X && cy == Y)
        {
            return false;
        }

        (X, Y) = (cx, cy);
        Changed = true;
        return true;
    }

    public bool MoveBy(int dx, int dy) => MoveTo(X + dx, Y + dy);

    /// <summary>Dá para aumentar mais (F3-05).</summary>
    public bool CanScaleUp => Scale < MaxScale;

    /// <summary>Dá para diminuir mais (F3-05).</summary>
    public bool CanScaleDown => Scale > MinScale;

    /// <summary>Escala em <paramref name="steps"/> passos de 5% (negativo diminui).</summary>
    public bool ScaleBy(int steps) => ScaleTo(Scale + (steps * ScaleStep));

    /// <summary>
    /// Define a escala (limitada a 50%..300%), mantendo o centro da caixa onde estava; depois limita
    /// à área de trabalho.
    /// </summary>
    public bool ScaleTo(double scale)
    {
        scale = ClampScale(Math.Round(scale, 2));
        if (scale == Scale)
        {
            return false;
        }

        var centerX = X + (Width / 2.0);
        var centerY = Y + (Height / 2.0);
        Scale = scale;
        (Width, Height) = _boxSize(scale);
        (X, Y) = ClockPlacement.ClampToWorkArea(
            WorkArea, (int)Math.Round(centerX - (Width / 2.0)), (int)Math.Round(centerY - (Height / 2.0)), Width, Height);
        Changed = true;
        return true;
    }

    /// <summary>Canto oposto à <paramref name="handle"/>: o ponto que fica fixo ao arrastar a alça.</summary>
    public (int X, int Y) AnchorFor(BoxCorner handle) => handle switch
    {
        BoxCorner.TopLeft => (X + Width, Y + Height),
        BoxCorner.TopRight => (X, Y + Height),
        BoxCorner.BottomLeft => (X + Width, Y),
        _ => (X, Y),
    };

    /// <summary>
    /// Redimensiona pela alça <paramref name="handle"/> até o ponteiro (<paramref name="pointerX"/>,
    /// <paramref name="pointerY"/>), com o canto <paramref name="anchor"/> fixo. A proporção da caixa é
    /// a do preset: vale o eixo que pede a caixa maior (menor escala que cobre os dois). Escala em
    /// passos de 1%, limitada a 50%..300%, e a caixa limitada à área de trabalho. A caixa não é
    /// proporcional à escala (a data para em 110%, F3-05a), por isso a busca usa o próprio tamanho.
    /// </summary>
    public bool ResizeFromCorner(BoxCorner handle, (int X, int Y) anchor, int pointerX, int pointerY)
    {
        var wantWidth = Math.Abs(pointerX - anchor.X);
        var wantHeight = Math.Abs(pointerY - anchor.Y);
        var scale = MaxScale;
        for (var percent = (int)(MinScale * 100); percent <= (int)(MaxScale * 100); percent++)
        {
            var (w, h) = _boxSize(percent / 100.0);
            if (w >= wantWidth && h >= wantHeight)
            {
                scale = percent / 100.0;
                break;
            }
        }

        if (scale == Scale)
        {
            return false;
        }

        Scale = scale;
        (Width, Height) = _boxSize(scale);
        var left = handle is BoxCorner.TopLeft or BoxCorner.BottomLeft;
        var top = handle is BoxCorner.TopLeft or BoxCorner.TopRight;
        (X, Y) = ClockPlacement.ClampToWorkArea(
            WorkArea, left ? anchor.X - Width : anchor.X, top ? anchor.Y - Height : anchor.Y, Width, Height);
        Changed = true;
        return true;
    }
}
