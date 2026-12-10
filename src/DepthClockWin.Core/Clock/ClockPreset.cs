namespace DepthClockWin.Core.Clock;

/// <summary>Posição da data em relação à hora.</summary>
public enum DatePlacement
{
    Below,
    Above,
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

    public required string DateFontFamily { get; init; }

    public required int DateFontWeight { get; init; }

    public required double DateFontSize { get; init; }

    public DatePlacement DatePlacement { get; init; } = DatePlacement.Below;

    /// <summary>Largura do conteúdo (sem a margem).</summary>
    public required double ContentWidth { get; init; }

    /// <summary>Altura da linha da hora. É a altura da caixa da hora.</summary>
    public required double TimeLineHeight { get; init; }

    public required double DateLineHeight { get; init; }

    /// <summary>Espaço entre a linha da hora e a da data.</summary>
    public double Gap { get; init; }

    /// <summary>Margem em volta do conteúdo, dentro da caixa do relógio (cabe a sombra).</summary>
    public double Padding { get; init; }
}

/// <summary>Presets disponíveis. Na Fase 1 só existe o padrão; os demais entram na Fase 3.</summary>
public static class ClockPresets
{
    public static ClockPreset IosBold { get; } = new()
    {
        Id = "ios-bold",
        TimeFontFamily = "Segoe UI Variable Display",
        TimeFontWeight = 700,
        TimeFontSize = 104,
        DateFontFamily = "Segoe UI Variable Text",
        DateFontWeight = 600,
        DateFontSize = 20,
        DatePlacement = DatePlacement.Below,
        ContentWidth = 400,
        TimeLineHeight = 120,
        DateLineHeight = 30,
        Gap = 0,
        Padding = 12,
    };

    public static IReadOnlyList<ClockPreset> All { get; } = [IosBold];

    public static ClockPreset Default => IosBold;

    /// <summary>Preset pelo id; id desconhecido cai no padrão.</summary>
    public static ClockPreset Get(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal)) ?? Default;
}
