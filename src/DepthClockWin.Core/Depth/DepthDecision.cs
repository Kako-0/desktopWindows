using System.Text.Json.Serialization;

namespace DepthClockWin.Core.Depth;

/// <summary>Motivos para desligar o efeito de profundidade (F2-40, F2-05).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DepthOffReason>))]
public enum DepthOffReason
{
    [JsonStringEnumMemberName("low-confidence")] LowConfidence,
    [JsonStringEnumMemberName("mask-too-small")] MaskTooSmall,
    [JsonStringEnumMemberName("mask-too-large")] MaskTooLarge,
    [JsonStringEnumMemberName("no-readable-position")] NoReadablePosition,
    [JsonStringEnumMemberName("fit-mode-unsupported")] FitModeUnsupported,
    [JsonStringEnumMemberName("inference-failed")] InferenceFailed,
    [JsonStringEnumMemberName("wallpaper-unreadable")] WallpaperUnreadable,
}

/// <summary>Modelo que gerou a máscara.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DepthWinner>))]
public enum DepthWinner
{
    [JsonStringEnumMemberName("subject")] Subject,
    [JsonStringEnumMemberName("depth")] Depth,
}

/// <summary>Limiares do desligamento automático (F2-40). Todos *calibráveis*.</summary>
public sealed record DepthThresholds
{
    public static DepthThresholds Default { get; } = new();

    /// <summary><c>Cmin</c>: confiança vencedora mínima.</summary>
    public double MinConfidence { get; init; } = 0.5;

    /// <summary>Cobertura mínima da máscara no monitor.</summary>
    public double MinCoverage { get; init; } = 0.02;

    /// <summary>Cobertura máxima da máscara no monitor.</summary>
    public double MaxCoverage { get; init; } = 0.60;

    /// <summary>Oclusão máxima da caixa da hora para uma posição contar como legível.</summary>
    public double MaxTimeOcclusion { get; init; } = 0.45;

    /// <summary>Feather da borda da máscara, em pixels no tamanho final (F2-31).</summary>
    public int FeatherRadius { get; init; } = 1;
}

public static class DepthDecision
{
    /// <summary>
    /// Versão do pipeline (F2-20). Incrementar ao mudar modelo, limiares, pós-processamento ou fórmula
    /// de confiança: invalida o cache inteiro.
    /// </summary>
    public const int PipelineVersion = 1;

    /// <summary>F2-34: vence a máscara de maior confiança (empate: recorte de sujeito).</summary>
    public static DepthWinner ChooseWinner(double subjectConfidence, double depthConfidence) =>
        depthConfidence > subjectConfidence ? DepthWinner.Depth : DepthWinner.Subject;

    /// <summary>Regra que depende só da imagem (vai para o cache): confiança mínima.</summary>
    public static DepthOffReason? EvaluateConfidence(double winnerConfidence, DepthThresholds thresholds) =>
        winnerConfidence < thresholds.MinConfidence ? DepthOffReason.LowConfidence : null;

    /// <summary>
    /// Regras que dependem do monitor (F2-40): cobertura e, quando a Fase 4 existir, legibilidade.
    /// <paramref name="minTimeOcclusion"/> = menor oclusão da caixa da hora entre as posições candidatas;
    /// <c>null</c> enquanto não há <c>PositionAdvisor</c> (regra ignorada).
    /// </summary>
    public static DepthOffReason? EvaluatePlacement(double coverage, double? minTimeOcclusion, DepthThresholds thresholds)
    {
        if (coverage < thresholds.MinCoverage)
        {
            return DepthOffReason.MaskTooSmall;
        }

        if (coverage > thresholds.MaxCoverage)
        {
            return DepthOffReason.MaskTooLarge;
        }

        if (minTimeOcclusion is { } occlusion && occlusion > thresholds.MaxTimeOcclusion)
        {
            return DepthOffReason.NoReadablePosition;
        }

        return null;
    }

    /// <summary>Código do motivo como aparece no log, no <c>meta.json</c> e no tooltip.</summary>
    public static string Code(this DepthOffReason reason) => reason switch
    {
        DepthOffReason.LowConfidence => "low-confidence",
        DepthOffReason.MaskTooSmall => "mask-too-small",
        DepthOffReason.MaskTooLarge => "mask-too-large",
        DepthOffReason.NoReadablePosition => "no-readable-position",
        DepthOffReason.FitModeUnsupported => "fit-mode-unsupported",
        DepthOffReason.InferenceFailed => "inference-failed",
        DepthOffReason.WallpaperUnreadable => "wallpaper-unreadable",
        _ => reason.ToString(),
    };

    /// <summary>F2-41: frase em português claro para o aviso.</summary>
    public static string Describe(this DepthOffReason reason) => reason switch
    {
        DepthOffReason.LowConfidence => "o recorte do primeiro plano não ficou confiável.",
        DepthOffReason.MaskTooSmall => "o primeiro plano é pequeno demais para o efeito.",
        DepthOffReason.MaskTooLarge => "o primeiro plano ocupa quase a tela toda.",
        DepthOffReason.NoReadablePosition => "em nenhuma posição a hora ficaria legível.",
        DepthOffReason.FitModeUnsupported => "o wallpaper não está no modo de ajuste Preencher.",
        DepthOffReason.InferenceFailed => "não foi possível analisar a imagem.",
        DepthOffReason.WallpaperUnreadable => "não foi possível ler a imagem do wallpaper.",
        _ => reason.ToString(),
    };

    /// <summary>F2-41: só <c>wallpaper-unreadable</c> não gera aviso.</summary>
    public static bool ShowsNotice(this DepthOffReason reason) => reason != DepthOffReason.WallpaperUnreadable;
}
