using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;

namespace DepthClockWin.App;

/// <summary>
/// Orquestrador (spec 01): reage a eventos dos componentes, decide o que recalcular e publica o
/// <see cref="ClockFrameState"/>. Os componentes (overlay, bandeja, wallpaper, pipeline, sugestão)
/// são conectados aqui conforme cada fase é implementada.
/// </summary>
public sealed class AppController
{
    private const string Component = "App";

    private readonly SettingsStore _settings;
    private readonly ILog _log;
    private ClockFrameState _frame = new();

    public AppController(SettingsStore settings, ILog log)
    {
        _settings = settings;
        _log = log;
        _settings.Changed += OnSettingsChanged;
    }

    public ClockFrameState Frame => Volatile.Read(ref _frame);

    /// <summary>Novo estado publicado. Assinantes em outras threads devem despachar para a própria thread.</summary>
    public event Action<ClockFrameState>? FrameChanged;

    /// <summary>Passo 1 do fluxo principal: carrega settings e publica o relógio sem efeito.</summary>
    public void Start()
    {
        var settings = _settings.Load();
        Publish(ClockFrameState.From(settings, wallpaperHash: null));
        _log.Info(Component, $"iniciado; preset={settings.PresetId}, wallpapers salvos={settings.Wallpapers.Count}");
    }

    private void OnSettingsChanged(AppSettings settings) =>
        Publish(ClockFrameState.From(settings, Frame.WallpaperHash));

    private void Publish(ClockFrameState state)
    {
        Interlocked.Exchange(ref _frame, state);
        FrameChanged?.Invoke(state);
    }
}
