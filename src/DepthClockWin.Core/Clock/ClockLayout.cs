namespace DepthClockWin.Core.Clock;

/// <summary>Retângulo inteiro em pixels físicos.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(PixelRect other) =>
        other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;
}

/// <summary>
/// Caixas do relógio em pixels físicos para um preset, escala e DPI (F1-13). Coordenadas das caixas
/// da hora e da data são relativas ao canto superior esquerdo da caixa do relógio.
/// </summary>
public sealed record ClockLayout(
    ClockPreset Preset,
    double PixelsPerDip,
    int Width,
    int Height,
    PixelRect TimeBox,
    PixelRect DateBox)
{
    public const double BaseDpi = 96.0;

    public float TimeFontSizePx => (float)(Preset.TimeFontSize * PixelsPerDip);

    public float DateFontSizePx => (float)(Preset.DateFontSize * PixelsPerDip);

    public static ClockLayout Compute(ClockPreset preset, double scale, uint dpi)
    {
        if (!double.IsFinite(scale) || scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "escala deve ser positiva");
        }

        if (dpi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), dpi, "DPI deve ser positivo");
        }

        var k = scale * dpi / BaseDpi;
        int Px(double dips) => (int)Math.Round(dips * k, MidpointRounding.AwayFromZero);

        var padding = Px(preset.Padding);
        var contentWidth = Px(preset.ContentWidth);
        var timeHeight = Px(preset.TimeLineHeight);
        var dateHeight = Px(preset.DateLineHeight);
        var gap = Px(preset.Gap);

        PixelRect time, date;
        if (preset.DatePlacement == DatePlacement.Below)
        {
            time = new PixelRect(padding, padding, contentWidth, timeHeight);
            date = new PixelRect(padding, time.Bottom + gap, contentWidth, dateHeight);
        }
        else
        {
            date = new PixelRect(padding, padding, contentWidth, dateHeight);
            time = new PixelRect(padding, date.Bottom + gap, contentWidth, timeHeight);
        }

        var width = contentWidth + (2 * padding);
        var height = Math.Max(time.Bottom, date.Bottom) + padding;
        return new ClockLayout(preset, k, width, height, time, date);
    }
}
