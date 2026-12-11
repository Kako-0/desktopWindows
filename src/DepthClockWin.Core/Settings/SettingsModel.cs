using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace DepthClockWin.Core.Settings;

/// <summary>Conteúdo de <c>settings.json</c> (spec 01). Imutável: alterações geram uma nova instância.</summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public const string DefaultPresetId = "ios-bold";

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Monitor alvo; <c>null</c> = monitor principal.</summary>
    public string? MonitorDevicePath { get; init; }

    /// <summary>Preset padrão: vale para wallpapers sem preset próprio (<see cref="WallpaperSettings.PresetId"/>).</summary>
    public string PresetId { get; init; } = DefaultPresetId;

    public TextColorMode TextColor { get; init; } = TextColorMode.Auto;

    public bool StartWithWindows { get; init; } = true;

    /// <summary>Configuração por wallpaper, indexada pelo SHA-256 do arquivo de imagem.</summary>
    public ImmutableDictionary<string, WallpaperSettings> Wallpapers { get; init; } =
        ImmutableDictionary<string, WallpaperSettings>.Empty;

    public static AppSettings Defaults { get; } = new();

    /// <summary>F3-32: preset do wallpaper <paramref name="hash"/>; sem preset próprio (ou sem hash), o global.</summary>
    public string PresetFor(string? hash) =>
        hash is not null && Wallpapers.TryGetValue(hash, out var saved) && !string.IsNullOrWhiteSpace(saved.PresetId)
            ? saved.PresetId
            : PresetId;

    /// <summary>F3-32: grava o preset na entrada do wallpaper, mantendo os demais campos.</summary>
    public AppSettings WithWallpaperPreset(string hash, string presetId) => this with
    {
        Wallpapers = Wallpapers.SetItem(hash, (Wallpapers.GetValueOrDefault(hash) ?? new WallpaperSettings()) with
        {
            PresetId = presetId,
        }),
    };

    /// <summary>
    /// F3-20: grava a posição escolhida pelo usuário (relativa ao monitor, 0..1) e a escala na entrada do
    /// wallpaper, com <c>source = "user"</c>. Os demais campos da entrada (aviso já mostrado) são mantidos.
    /// </summary>
    public AppSettings WithUserPosition(string hash, double x, double y, double scale) => this with
    {
        Wallpapers = Wallpapers.SetItem(hash, (Wallpapers.GetValueOrDefault(hash) ?? new WallpaperSettings()) with
        {
            X = Math.Clamp(x, 0, 1),
            Y = Math.Clamp(y, 0, 1),
            Scale = scale,
            Source = PositionSource.User,
        }),
    };
}

public sealed record WallpaperSettings
{
    /// <summary>
    /// Canto superior esquerdo da caixa do relógio, relativo ao monitor (0..1).
    /// <c>null</c> = sem posição salva (a entrada pode existir só para guardar <see cref="DepthNoticeShown"/>).
    /// </summary>
    public double? X { get; init; }

    /// <inheritdoc cref="X"/>
    public double? Y { get; init; }

    public double Scale { get; init; } = 1.0;

    /// <summary>F3-32: preset deste wallpaper; <c>null</c> = usa o global (<see cref="AppSettings.PresetId"/>).</summary>
    public string? PresetId { get; init; }

    /// <summary>Há posição salva (<see cref="X"/> e <see cref="Y"/> preenchidos).</summary>
    [JsonIgnore]
    public bool HasPosition => X is not null && Y is not null;

    public PositionSource Source { get; init; } = PositionSource.Suggested;

    public bool DepthNoticeShown { get; init; }

    internal bool IsValid() =>
        (X is null || (double.IsFinite(X.Value) && X is >= 0 and <= 1)) &&
        (Y is null || (double.IsFinite(Y.Value) && Y is >= 0 and <= 1)) &&
        double.IsFinite(Scale) && Scale > 0 &&
        (PresetId is null || !string.IsNullOrWhiteSpace(PresetId)) &&
        Enum.IsDefined(Source);
}

[JsonConverter(typeof(JsonStringEnumConverter<TextColorMode>))]
public enum TextColorMode
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("light")] Light,
    [JsonStringEnumMemberName("dark")] Dark,
}

[JsonConverter(typeof(JsonStringEnumConverter<PositionSource>))]
public enum PositionSource
{
    [JsonStringEnumMemberName("suggested")] Suggested,
    [JsonStringEnumMemberName("user")] User,
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
