using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;

namespace DepthClockWin.Depth;

public enum DepthStatus
{
    /// <summary>Wallpaper ainda não resolvido.</summary>
    Starting,

    /// <summary>Inferência em andamento; relógio sem recorte.</summary>
    Processing,

    /// <summary>Máscara pronta: o recorte é desenhado por cima da hora.</summary>
    Active,

    /// <summary>Efeito desligado para este wallpaper (<see cref="DepthState.OffReason"/>).</summary>
    Off,
}

/// <summary>Estado do efeito de profundidade do monitor alvo. Imutável.</summary>
public sealed record DepthState
{
    public static DepthState Initial { get; } = new();

    public DepthStatus Status { get; init; } = DepthStatus.Starting;

    /// <summary>SHA-256 do wallpaper; <c>null</c> se não foi possível ler.</summary>
    public string? Hash { get; init; }

    public string? ImagePath { get; init; }

    /// <summary>Mapeamento Preencher (imagem → monitor alvo). Preenchido em <see cref="DepthStatus.Active"/>.</summary>
    public FillMapping? Fill { get; init; }

    /// <summary>Máscara no espaço da imagem. Preenchida em <see cref="DepthStatus.Active"/>.</summary>
    public GrayMap? Mask { get; init; }

    public DepthOffReason? OffReason { get; init; }

    /// <summary>A máscara veio do cache (NF-06 mede o efeito só nesse caso).</summary>
    public bool FromCache { get; init; }

    /// <summary>F2-42: texto do estado para o tooltip da bandeja.</summary>
    public string? TrayText => Status switch
    {
        DepthStatus.Processing => "calculando a profundidade…",
        DepthStatus.Off when OffReason is { } reason => $"Profundidade desativada neste wallpaper ({reason.Code()})",
        _ => null,
    };
}

/// <summary>
/// Identifica um recorte (F2-51): wallpaper, tamanho do monitor e caixa do relógio relativa ao monitor.
/// Mudou qualquer um, o recorte é refeito; senão, é reaproveitado a cada minuto.
/// </summary>
public sealed record CutoutKey(string Hash, int MonitorWidth, int MonitorHeight, PixelRect Box);

/// <summary>Pixels do wallpaper × máscara na caixa do relógio, BGRA pré-multiplicado, linha a linha (F2-50).</summary>
/// <param name="Wallpaper">Mesma região do wallpaper sem a máscara (BGRA opaco); só no modo <c>--dump-layers</c>.</param>
/// <param name="Mask">Alfa da máscara na região; só no modo <c>--dump-layers</c>.</param>
public sealed record Cutout(CutoutKey Key, byte[] Pixels, byte[]? Wallpaper = null, byte[]? Mask = null)
{
    public int Width => Key.Box.Width;

    public int Height => Key.Box.Height;
}
