using DepthClockWin.Core.Settings;

namespace DepthClockWin.App;

/// <summary>
/// Tudo o que o overlay precisa para desenhar um quadro. Imutável e trocado por referência
/// (spec 01, "Regras de thread"): o <see cref="AppController"/> publica, o overlay só lê.
/// Campos de profundidade (recorte/máscara) entram na Fase 2.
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

    public static ClockFrameState From(AppSettings settings, string? wallpaperHash)
    {
        var state = new ClockFrameState
        {
            MonitorDevicePath = settings.MonitorDevicePath,
            WallpaperHash = wallpaperHash,
            PresetId = settings.PresetId,
            TextColor = settings.TextColor,
        };

        return wallpaperHash is not null && settings.Wallpapers.TryGetValue(wallpaperHash, out var saved)
            ? state with { X = saved.X, Y = saved.Y, Scale = saved.Scale, HasSavedPosition = true }
            : state;
    }
}
