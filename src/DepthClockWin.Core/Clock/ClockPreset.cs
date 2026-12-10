namespace DepthClockWin.Core.Clock;

/// <summary>Posição da data em relação à hora.</summary>
public enum DatePlacement
{
    Below,
    Above,
}

/// <summary>Formato da data (F3-30). Os nomes abreviados vêm da cultura do sistema.</summary>
public enum DateStyle
{
    /// <summary>"terça-feira, 9 de dezembro"</summary>
    Long,

    /// <summary>"ter., 9 dez."</summary>
    WeekdayDayMonth,

    /// <summary>"9 dez. · ter."</summary>
    DayMonthWeekday,

    /// <summary>"ter. 9"</summary>
    WeekdayDay,
}

/// <summary>
/// Preset visual do relógio (F3-30). Medidas em DIPs, na escala 1.0. A largura e as alturas das linhas
/// são fixas para que a caixa do relógio não mude de tamanho a cada minuto.
/// </summary>
public sealed record ClockPreset
{
    public required string Id { get; init; }

    public required string TimeFontFamily { get; init; }

    /// <summary>Peso OpenType (100..900).</summary>
    public required int TimeFontWeight { get; init; }

    public required double TimeFontSize { get; init; }

    /// <summary>Hora e minuto em linhas separadas (preset <c>stacked</c>).</summary>
    public bool StackedTime { get; init; }

    public required string DateFontFamily { get; init; }

    public required int DateFontWeight { get; init; }

    public required double DateFontSize { get; init; }

    public DateStyle DateStyle { get; init; } = DateStyle.Long;

    public DatePlacement DatePlacement { get; init; } = DatePlacement.Below;

    /// <summary>Largura do conteúdo (sem a margem).</summary>
    public required double ContentWidth { get; init; }

    /// <summary>Altura de cada linha da hora. A caixa da hora tem uma ou duas linhas (<see cref="StackedTime"/>).</summary>
    public required double TimeLineHeight { get; init; }

    public required double DateLineHeight { get; init; }

    /// <summary>Espaço entre a linha da hora e a da data.</summary>
    public double Gap { get; init; }

    /// <summary>Margem em volta do conteúdo, dentro da caixa do relógio (cabe a sombra).</summary>
    public double Padding { get; init; }

    /// <summary>Linhas da caixa da hora.</summary>
    public int TimeLines => StackedTime ? 2 : 1;
}

/// <summary>
/// Presets fixos (F3-30). Só usam fontes que vêm com o Windows 11 (F3-31): Segoe UI Variable, nas
/// instâncias Display (títulos grandes) e Text (texto pequeno).
/// </summary>
public static class ClockPresets
{
    private const string Display = "Segoe UI Variable Display";
    private const string Text = "Segoe UI Variable Text";

    public static ClockPreset IosBold { get; } = new()
    {
        Id = "ios-bold",
        TimeFontFamily = Display,
        TimeFontWeight = 700,
        TimeFontSize = 104,
        DateFontFamily = Text,
        DateFontWeight = 600,
        DateFontSize = 20,
        DateStyle = DateStyle.Long,
        DatePlacement = DatePlacement.Below,
        ContentWidth = 400,
        TimeLineHeight = 120,
        DateLineHeight = 30,
        Gap = 0,
        Padding = 12,
    };

    public static ClockPreset ThinLarge { get; } = new()
    {
        Id = "thin-large",
        TimeFontFamily = Display,
        TimeFontWeight = 300,
        TimeFontSize = 128,
        DateFontFamily = Text,
        DateFontWeight = 400,
        DateFontSize = 22,
        DateStyle = DateStyle.WeekdayDayMonth,
        DatePlacement = DatePlacement.Below,
        ContentWidth = 440,
        TimeLineHeight = 146,
        DateLineHeight = 32,
        Gap = 0,
        Padding = 12,
    };

    public static ClockPreset Stacked { get; } = new()
    {
        Id = "stacked",
        TimeFontFamily = Display,
        TimeFontWeight = 600,
        TimeFontSize = 112,
        StackedTime = true,
        DateFontFamily = Text,
        DateFontWeight = 600,
        DateFontSize = 20,
        DateStyle = DateStyle.DayMonthWeekday,
        DatePlacement = DatePlacement.Below,
        ContentWidth = 240,
        TimeLineHeight = 112,
        DateLineHeight = 30,
        Gap = 4,
        Padding = 12,
    };

    public static ClockPreset Compact { get; } = new()
    {
        Id = "compact",
        TimeFontFamily = Text,
        TimeFontWeight = 600,
        TimeFontSize = 72,
        DateFontFamily = Text,
        DateFontWeight = 600,
        DateFontSize = 18,
        DateStyle = DateStyle.WeekdayDay,
        DatePlacement = DatePlacement.Above,
        ContentWidth = 240,
        TimeLineHeight = 84,
        DateLineHeight = 26,
        Gap = 0,
        Padding = 12,
    };

    public static IReadOnlyList<ClockPreset> All { get; } = [IosBold, ThinLarge, Stacked, Compact];

    public static ClockPreset Default => IosBold;

    /// <summary>Preset pelo id; id desconhecido cai no padrão.</summary>
    public static ClockPreset Get(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal)) ?? Default;
}
