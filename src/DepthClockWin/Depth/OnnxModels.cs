using System.Diagnostics;
using DepthClockWin.Core.Depth;
using Microsoft.ML.OnnxRuntime;

namespace DepthClockWin.Depth;

/// <summary>
/// Execução dos dois modelos ONNX em CPU (F2-30, F2-35). Cada chamada cria a sessão, roda e descarta,
/// para a memória voltar ao repouso depois da inferência. As threads do ONNX Runtime ficam abaixo do
/// normal (NF-08, <see cref="InferenceThreads"/>).
/// </summary>
internal static class OnnxModels
{
    public const string DepthFile = "depth_anything_v2_small.onnx";
    public const string SubjectFile = "subject_segmentation.onnx";

    /// <summary>Lado menor da entrada do Depth Anything V2 (múltiplo de 14).</summary>
    public const int DepthShortSide = 518;
    private const int DepthPatch = 14;

    /// <summary>Entrada nativa do modelo de recorte de sujeito.</summary>
    public const int SubjectSize = 1024;

    private static readonly float[] ImageNetMean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] ImageNetStd = [0.229f, 0.224f, 0.225f];
    private static readonly float[] HalfMean = [0.5f, 0.5f, 0.5f];
    private static readonly float[] UnitStd = [1f, 1f, 1f];

    /// <summary>
    /// Depth Anything V2 Small: entrada com o lado menor em 518 px e o maior arredondado para múltiplo
    /// de 14 (ou o tamanho fixo do modelo, se houver). Saída: profundidade relativa inversa (maior = mais perto).
    /// </summary>
    public static FloatMap RunDepth(string modelPath, WallpaperImage image, CancellationToken ct, out long elapsedMs, out int workerThreads) =>
        Run(modelPath, image, ct, out elapsedMs, out workerThreads, (fixedW, fixedH) =>
        {
            if (fixedW > 0 && fixedH > 0)
            {
                return (fixedW, fixedH);
            }

            var k = (double)DepthShortSide / Math.Min(image.Width, image.Height);
            int Round14(double v) => Math.Max(DepthPatch, (int)Math.Round(v / DepthPatch) * DepthPatch);
            return (Round14(image.Width * k), Round14(image.Height * k));
        }, _ => (ImageNetMean, ImageNetStd));

    /// <summary>
    /// Recorte de sujeito (RMBG-1.4 ou BiRefNet-lite), entrada 1024 × 1024. A normalização segue o modelo:
    /// BiRefNet (entrada <c>input_image</c>) usa média/desvio do ImageNet; RMBG-1.4 usa (x − 0.5) / 1.
    /// </summary>
    public static FloatMap RunSubject(string modelPath, WallpaperImage image, CancellationToken ct, out long elapsedMs, out int workerThreads) =>
        Run(modelPath, image, ct, out elapsedMs, out workerThreads,
            (fixedW, fixedH) => (fixedW > 0 ? fixedW : SubjectSize, fixedH > 0 ? fixedH : SubjectSize),
            inputName => inputName == "input_image" ? (ImageNetMean, ImageNetStd) : (HalfMean, UnitStd));

    private static FloatMap Run(
        string modelPath,
        WallpaperImage image,
        CancellationToken ct,
        out long elapsedMs,
        out int workerThreads,
        Func<int, int, (int Width, int Height)> inputSize,
        Func<string, (float[] Mean, float[] Std)> normalization)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException("modelo ausente", modelPath);
        }

        var watch = Stopwatch.StartNew();
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            // Deixa metade dos núcleos livre: a inferência roda com o desktop em uso (NF-08).
            IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2),
        };
        var threadsBefore = InferenceThreads.Snapshot();
        using var session = new InferenceSession(modelPath, options);
        workerThreads = InferenceThreads.LowerNew(threadsBefore); // NF-08: o pool nasce com a sessão

        var inputName = session.InputNames[0];
        var dims = session.InputMetadata[inputName].Dimensions; // [N, 3, H, W]; -1 = dinâmico
        var (width, height) = inputSize(dims.Length == 4 ? dims[3] : -1, dims.Length == 4 ? dims[2] : -1);
        var (mean, std) = normalization(inputName);

        var tensor = ToChw(image.ReadBgra(width, height), width, height, mean, std);
        ct.ThrowIfCancellationRequested();

        using var input = OrtValue.CreateTensorValueFromMemory(tensor, [1, 3, height, width]);
        using var runOptions = new RunOptions();
        using var cancel = ct.Register(() => runOptions.Terminate = true);
        using var outputs = session.Run(runOptions, [inputName], [input], [session.OutputNames[0]]);
        ct.ThrowIfCancellationRequested();

        var output = outputs[0];
        var shape = output.GetTensorTypeAndShape().Shape;
        if (shape.Length < 2)
        {
            throw new InvalidDataException($"saída do modelo com forma inesperada: [{string.Join(", ", shape)}]");
        }

        var outH = (int)shape[^2];
        var outW = (int)shape[^1];
        var data = output.GetTensorDataAsSpan<float>()[..(outW * outH)].ToArray();
        elapsedMs = watch.ElapsedMilliseconds;
        return new FloatMap(outW, outH, data);
    }

    /// <summary>BGRA (linha a linha) → RGB planar normalizado <c>(x / 255 − média) / desvio</c>.</summary>
    private static float[] ToChw(byte[] bgra, int width, int height, float[] mean, float[] std)
    {
        var plane = width * height;
        var tensor = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            var p = i * 4;
            tensor[i] = ((bgra[p + 2] / 255f) - mean[0]) / std[0];
            tensor[plane + i] = ((bgra[p + 1] / 255f) - mean[1]) / std[1];
            tensor[(2 * plane) + i] = ((bgra[p] / 255f) - mean[2]) / std[2];
        }

        return tensor;
    }
}
