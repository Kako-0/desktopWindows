using System.Globalization;
using System.Text;
using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Logging;
using DepthClockWin.Overlay;

namespace DepthClockWin.Depth;

/// <summary>
/// Modo <c>--calibrate &lt;pasta&gt;</c> (spec 03, "Calibração"): roda o pipeline em cada imagem da pasta
/// e grava em <c>&lt;pasta&gt;\calibration\</c> as máscaras de cada modelo e um <c>calibration.md</c> com
/// <c>Cs</c>, <c>Cd</c>, vencedor, cobertura e tempos. A coluna de veredito fica para o usuário preencher.
/// Não usa o cache e não mexe no settings.
/// </summary>
internal static class Calibration
{
    private const string Component = "Calibração";
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff", ".jxr"];

    public static int Run(string folder, DepthPipeline pipeline, ILog log)
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; // NF-08, como no app

        if (!Directory.Exists(folder))
        {
            log.Error(Component, $"pasta não encontrada: {folder}");
            return 2;
        }

        var output = Path.Combine(folder, "calibration");
        Directory.CreateDirectory(output);
        var monitor = MonitorInfo.Primary().Rect;
        var images = Directory.EnumerateFiles(folder)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var t = pipeline.Thresholds;
        var report = new StringBuilder()
            .AppendLine("# Calibração do pipeline de profundidade")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"* Data: {DateTime.Now:yyyy-MM-dd HH:mm}")
            .AppendLine(CultureInfo.InvariantCulture, $"* Versão do pipeline: `{pipeline.Version}`")
            .AppendLine(CultureInfo.InvariantCulture, $"* Monitor usado na cobertura: {monitor.Width}x{monitor.Height}")
            .AppendLine(CultureInfo.InvariantCulture, $"* Limiares: Cmin={t.MinConfidence}, cobertura {t.MinCoverage:P0}–{t.MaxCoverage:P0}, feather {t.FeatherRadius} px")
            .AppendLine()
            .AppendLine("| Imagem | Cs | decisão | compac. | Cd | separação | nitidez | Vencedor | Cobertura | Resultado | Prof. ms | Sujeito ms | Total ms | Veredito |")
            .AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- | ---: | :--- | ---: | ---: | ---: | :--- |");

        var failures = 0;
        foreach (var image in images)
        {
            var name = Path.GetFileName(image);
            var stem = Path.GetFileNameWithoutExtension(image);
            try
            {
                var result = pipeline.Run(image, CancellationToken.None);
                var a = result.Analysis;
                SavePng(Path.Combine(output, stem + ".subject.png"), GrayMap.FromFloat(a.SubjectAlpha));
                SavePng(Path.Combine(output, stem + ".depth.png"), GrayMap.FromFloat(a.DepthForeground));
                if (a.Mask is not null)
                {
                    SavePng(Path.Combine(output, stem + ".mask.png"), a.Mask);
                }

                // Cobertura do vencedor mesmo quando a confiança não bastou, para ajudar a calibrar.
                var winnerMap = a.Mask ?? GrayMap.FromFloat(a.Winner == DepthWinner.Subject ? a.SubjectAlpha : a.DepthForeground);
                var fill = new FillMapping(result.ImageWidth, result.ImageHeight, monitor.Width, monitor.Height);
                var coverage = MaskOps.CoverageOnMonitor(winnerMap, fill);
                var off = a.OffReason ?? DepthDecision.EvaluatePlacement(coverage, null, t);

                report.AppendLine(CultureInfo.InvariantCulture,
                    $"| {name} | {a.Subject.Value:F3} | {a.Subject.Decision:F3} | {a.Subject.Compactness:F3} | " +
                    $"{a.Depth.Value:F3} | {a.Depth.Separation:F3} | {a.Depth.Sharpness:F3} | {a.Winner} | {coverage:P1} | " +
                    $"{(off is { } r ? r.Code() : "ativo")} | {result.DepthMs} | {result.SubjectMs} | {result.TotalMs} | |");
                log.Info(Component, $"{name}: Cs={a.Subject.Value:F3}, Cd={a.Depth.Value:F3}, vencedor {a.Winner}, cobertura {coverage:P1}, {result.TotalMs} ms");
            }
            catch (Exception ex)
            {
                failures++;
                report.AppendLine(CultureInfo.InvariantCulture, $"| {name} | | | | | | | | | erro: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")} | | | | |");
                log.Error(Component, $"{name}: falhou", ex);
            }
        }

        File.WriteAllText(Path.Combine(output, "calibration.md"), report.ToString());
        log.Info(Component, $"{images.Count} imagens, {failures} falhas; relatório em {output}");
        return failures == 0 ? 0 : 1;
    }

    private static void SavePng(string path, GrayMap map)
    {
        using var stream = File.Create(path);
        GrayPng.Write(stream, map);
    }
}
