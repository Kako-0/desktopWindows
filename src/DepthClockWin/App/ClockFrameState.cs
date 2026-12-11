using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Settings;
using DepthClockWin.Depth;

namespace DepthClockWin.App;

/// <summary>
/// Tudo o que o overlay precisa para desenhar um quadro. Imutável e trocado por referência
/// (spec 01, "Regras de thread"): o <see cref="AppController"/> publica, o overlay só lê.
/// </summary>
public sealed record ClockFrameState
{
    /// <summary>Monitor alvo; <c>null</c> = principal.</summary>
    public string? MonitorDevicePath { get; init; }

    /// <summary>Hash do wallpaper do monitor alvo, quando já resolvido.</summary>
    public string? WallpaperHash { get; init; }

    public string PresetId { get; init; } = AppSettings.DefaultPresetId;

    public TextColorMode TextColor { get; init; } = TextColorMode.Auto;

    /// <summary>Canto superior esquerdo da caixa do relógio, relativo ao monitor (0..1).</summary>
    public double X { get; init; }

    /// <inheritdoc cref="X"/>
    public double Y { get; init; }

    public double Scale { get; init; } = 1.0;

    /// <summary><c>false</c>: sem posição salva para o wallpaper; o overlay usa a posição padrão.</summary>
    public bool HasSavedPosition { get; init; }

    /// <summary>Estado do efeito de profundidade (Fase 2).</summary>
    public DepthState Depth { get; init; } = DepthState.Initial;

    /// <summary>Último recorte pronto; o overlay só o usa se a chave bater com a posição atual (F2-51).</summary>
    public Cutout? Cutout { get; init; }

    public static ClockFrameState From(AppSettings settings, string? wallpaperHash)
    {
        var state = new ClockFrameState
        {
            MonitorDevicePath = settings.MonitorDevicePath,
            WallpaperHash = wallpaperHash,
            PresetId = settings.PresetFor(wallpaperHash), // F3-32
            TextColor = settings.TextColor,
        };

        return wallpaperHash is not null && settings.Wallpapers.TryGetValue(wallpaperHash, out var saved) && saved.HasPosition
            ? state with { X = saved.X!.Value, Y = saved.Y!.Value, Scale = ClockEditSession.ClampScale(saved.Scale), HasSavedPosition = true } // F3-05, F3-21
            : state;
    }
}
