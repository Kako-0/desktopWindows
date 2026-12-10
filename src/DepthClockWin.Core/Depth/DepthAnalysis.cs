namespace DepthClockWin.Core.Depth;

/// <summary>Resultado da análise das saídas dos dois modelos.</summary>
/// <param name="Mask">Máscara final no tamanho da máscara (F2-22); <c>null</c> se a confiança não bastou.</param>
/// <param name="SubjectAlpha">Alfa do recorte de sujeito no tamanho do modelo (diagnóstico/calibração).</param>
/// <param name="DepthForeground">Primeiro plano binário da profundidade no tamanho do modelo (diagnóstico/calibração).</param>
public sealed record DepthAnalysisResult(
    SubjectConfidence Subject,
    DepthConfidence Depth,
    DepthWinner Winner,
    DepthOffReason? OffReason,
    GrayMap? Mask,
    FloatMap SubjectAlpha,
    FloatMap DepthForeground)
{
    public double WinnerConfidence => Winner == DepthWinner.Subject ? Subject.Value : Depth.Value;
}

/// <summary>
/// Pós-processamento do pipeline híbrido (F2-30..F2-34), sem ONNX: recebe as saídas cruas dos
/// modelos e devolve confianças, vencedor e máscara final.
/// </summary>
public static class DepthAnalysis
{
    /// <param name="subjectRaw">Saída do modelo de sujeito (alfa em [0, 1] ou logits).</param>
    /// <param name="depthRaw">Saída do Depth Anything V2 (profundidade relativa inversa: maior = mais perto).</param>
    public static DepthAnalysisResult Analyze(
        FloatMap subjectRaw, FloatMap depthRaw, int maskWidth, int maskHeight, DepthThresholds thresholds)
    {
        var alpha = ToAlpha(subjectRaw);
        var subject = MaskConfidence.Subject(alpha);

        var depthNormalized = MaskOps.Normalize(depthRaw);
        var otsu = MaskConfidence.Otsu(depthNormalized);
        var depth = MaskConfidence.Depth(depthNormalized, otsu);
        var depthForeground = MaskOps.Threshold(depthNormalized, otsu.Threshold); // "mais perto que o limiar"

        var winner = DepthDecision.ChooseWinner(subject.Value, depth.Value);
        var winnerConfidence = winner == DepthWinner.Subject ? subject.Value : depth.Value;
        var off = DepthDecision.EvaluateConfidence(winnerConfidence, thresholds);

        GrayMap? mask = null;
        if (off is null)
        {
            var source = winner == DepthWinner.Subject ? alpha : depthForeground;
            var resized = MaskOps.ResizeBilinear(source, maskWidth, maskHeight);
            mask = GrayMap.FromFloat(MaskOps.Feather(resized, thresholds.FeatherRadius));
        }

        return new DepthAnalysisResult(subject, depth, winner, off, mask, alpha, depthForeground);
    }

    /// <summary>Saída já em [0, 1] fica como está; fora disso é tratada como logits (sigmoide).</summary>
    public static FloatMap ToAlpha(FloatMap raw)
    {
        foreach (var v in raw.Data)
        {
            if (v < 0f || v > 1f || !float.IsFinite(v))
            {
                return MaskOps.Sigmoid(raw);
            }
        }

        return raw;
    }
}
