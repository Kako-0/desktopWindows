using System.Diagnostics;
using DepthClockWin.Core;
using DepthClockWin.Core.Depth;

namespace DepthClockWin.Depth;

/// <summary>Saída completa de uma inferência.</summary>
internal sealed record PipelineOutput(
    DepthAnalysisResult Analysis,
    int ImageWidth,
    int ImageHeight,
    long DepthMs,
    long SubjectMs,
    long TotalMs,
    int WorkerThreads)
{
    public DepthMeta ToMeta(string pipelineVersion) => new()
    {
        PipelineVersion = pipelineVersion,
        ImageWidth = ImageWidth,
        ImageHeight = ImageHeight,
        Winner = Analysis.Winner,
        SubjectConfidence = Analysis.Subject.Value,
        DepthConfidence = Analysis.Depth.Value,
        SubjectMs = SubjectMs,
        DepthMs = DepthMs,
        OffReason = Analysis.OffReason,
        CreatedUtc = DateTime.UtcNow,
    };
}

/// <summary>
/// Pipeline híbrido (F2-30..F2-36): roda profundidade e recorte de sujeito em sequência sobre a mesma
/// imagem e entrega a máscara vencedora. Síncrono: quem chama decide a thread (sempre background).
/// </summary>
internal sealed class DepthPipeline
{
    private readonly AppPaths _paths;

    public DepthPipeline(AppPaths paths, DepthThresholds thresholds)
    {
        _paths = paths;
        Thresholds = thresholds;
    }

    public DepthThresholds Thresholds { get; }

    public string DepthModelPath => Path.Combine(_paths.ModelsDirectory, OnnxModels.DepthFile);

    public string SubjectModelPath => Path.Combine(_paths.ModelsDirectory, OnnxModels.SubjectFile);

    /// <summary>
    /// F2-20: versão do pipeline + identidade dos modelos (tamanho do arquivo). Trocar o modelo de sujeito
    /// pelo outro candidato muda a versão e invalida o cache sem precisar lembrar de incrementar nada.
    /// </summary>
    public string Version => $"{DepthDecision.PipelineVersion}|d{ModelId(DepthModelPath)}|s{ModelId(SubjectModelPath)}";

    public bool ModelsPresent => File.Exists(DepthModelPath) && File.Exists(SubjectModelPath);

    /// <exception cref="OperationCanceledException">Cancelado.</exception>
    /// <exception cref="Exception">Imagem ilegível, modelo ausente ou falha do ONNX Runtime.</exception>
    public PipelineOutput Run(string imagePath, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        using var image = WallpaperImage.Open(imagePath);

        var depthRaw = OnnxModels.RunDepth(DepthModelPath, image, ct, out var depthMs, out var depthThreads);
        var subjectRaw = OnnxModels.RunSubject(SubjectModelPath, image, ct, out var subjectMs, out var subjectThreads);
        ct.ThrowIfCancellationRequested();

        var (maskWidth, maskHeight) = MaskOps.FitWithin(image.Width, image.Height);
        var analysis = DepthAnalysis.Analyze(subjectRaw, depthRaw, maskWidth, maskHeight, Thresholds);
        return new PipelineOutput(analysis, image.Width, image.Height, depthMs, subjectMs, total.ElapsedMilliseconds,
            Math.Max(depthThreads, subjectThreads));
    }

    private static string ModelId(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-";
    }
}
